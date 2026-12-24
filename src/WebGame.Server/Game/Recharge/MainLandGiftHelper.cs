using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 大陆礼包（LandGiftConfig / 主面板 379 MainLandGiftPanel）与成就任务 260001（type404 emLandGiftAward）。
/// 客户端 Recharge 包：S27/90 postMainLandGift 下发 count 条 (index,buyType,buyCount)；
/// C27/90 sendBuyMainLandGift(index,type) 的 type=1 使用 cost 灵符，type=2 使用累计真实充值门槛 recharge。
/// </summary>
internal static class MainLandGiftHelper
{
    /// <summary>Recharge 包内大陆礼包状态与购买的消息号（客户端 regNetMsg(90,postMainLandGift)/sendInts(90,index,type)）。</summary>
    public const int Message = 90;

    /// <summary>成就任务 type404（emLandGiftAward）的进度来源：真实充值累计达到 LandGiftConfig[param].recharge。</summary>
    public const string TaskEventKind = "land-gift-award";

    /// <summary>每项大陆礼包的持久购买方式键：land-gift:{index}=1（灵符）/2（真实充值），缺失表示未购买。</summary>
    public const string CounterPrefix = "land-gift:";

    /// <summary>读取精确的 LandGiftConfig 配置行。</summary>
    /// <param name="config">固定客户端配置。</param><param name="index">大陆礼包编号（配置 index）。</param><param name="row">配置对象。</param>
    /// <returns>编号存在且为有效对象时为真。</returns>
    public static bool TryConfig(GameConfig config, int index, out JsonElement row)
    {
        row = default;
        return index > 0 && config.Table("LandGiftConfig").TryGetProperty(
            index.ToString(CultureInfo.InvariantCulture), out row) && row.ValueKind == JsonValueKind.Object;
    }

    /// <summary>读取角色已保存的购买方式；零表示尚未购买。</summary>
    /// <param name="role">权威角色。</param><param name="index">大陆礼包编号。</param>
    /// <returns>购买方式 1/2 或零。</returns>
    public static int BuyType(RoleInfo role, int index) =>
        role.Game.Counters.GetValueOrDefault(CounterPrefix + index.ToString(CultureInfo.InvariantCulture));

    /// <summary>配置的真实充值门槛（与客户端 getRealRecharge() 同单位：元×1000）。</summary>
    /// <param name="row">LandGiftConfig 行。</param><returns>正门槛，缺失或非法为零。</returns>
    public static long RequiredRecharge(JsonElement row) =>
        row.TryGetProperty("recharge", out JsonElement value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt64(out long amount) && amount > 0 ? amount : 0;

    /// <summary>
    /// 客户端 getRealRecharge()=allRmb+allRmbCard；本服不伪造外部支付（allRmb=0），
    /// allRmbCard 即 S27/75 第六项 Recharge.TotalCardAmount（元×1000）。
    /// </summary>
    /// <param name="role">权威角色。</param><returns>当前有效累计真实充值。</returns>
    public static long RealRecharge(RoleInfo role) => role.Game.Recharge.TotalCardAmount;

    /// <summary>校验真实充值累计是否达到礼包门槛。</summary>
    /// <param name="role">权威角色。</param><param name="row">LandGiftConfig 行。</param>
    /// <returns>达到门槛时为真。</returns>
    public static bool RechargeQualified(RoleInfo role, JsonElement row)
    {
        long required = RequiredRecharge(row);
        return required > 0 && RealRecharge(role) >= required;
    }

    /// <summary>判断成就任务 type404 的 param 是否指向有效大陆礼包真充门槛。</summary>
    /// <param name="config">固定客户端配置。</param><param name="param">任务配置 param（LandGiftConfig 编号）。</param>
    /// <returns>存在且配置真实充值门槛时真。</returns>
    public static bool IsAwardTask(GameConfig config, int param) =>
        TryConfig(config, param, out JsonElement row) && RequiredRecharge(row) > 0;

    /// <summary>成就任务 type404 完成条件：与客户端 emLandGiftAward 同源，真实充值累计达到礼包 recharge。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定客户端配置。</param><param name="param">任务 param。</param>
    /// <returns>达标时为真。</returns>
    public static bool AwardTaskQualified(RoleInfo role, GameConfig config, int param) =>
        TryConfig(config, param, out JsonElement row) && RechargeQualified(role, row);

    /// <summary>
    /// 校验并购买/领取一项大陆礼包：面板只显示 cond 满足的礼包，购买后隐藏购买按钮（buyCount=1）。
    /// type=1 扣 cost 灵符；type=2 仅校验累计真实充值达到 recharge（不扣真充）。
    /// 奖励按客户端 filterAwardByJobAndSex：未转职使用 rewards，转职（SubJob>0）使用 rewards2，并按职业/性别过滤。
    /// properyLimit 仅为客户端展示限制，MainLandGiftPanel 未用它拦截购买，故不作为服务端拒绝条件。
    /// </summary>
    /// <param name="role">事务候选角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="index">大陆礼包编号。</param><param name="buyType">1 灵符购买 / 2 累计真充购买。</param>
    public static void Buy(RoleInfo role, GameConfig config, int index, int buyType)
    {
        if (!TryConfig(config, index, out JsonElement row))
            throw new GameplayException("大陆礼包不存在。");
        if (BuyType(role, index) != 0)
            throw new GameplayException("该大陆礼包已经领取。");
        if (buyType is not (1 or 2))
            throw new GameplayException("大陆礼包购买方式无效。");
        if (row.TryGetProperty("cond", out JsonElement conditions) &&
            !GameplayConditionHelper.Satisfied(role, config, conditions))
            throw new GameplayException("尚未满足该大陆礼包的开放条件。");
        ValidateRewards(row, index);
        if (buyType == 1)
        {
            if (!row.TryGetProperty("cost", out JsonElement costs) || costs.ValueKind != JsonValueKind.Array ||
                costs.GetArrayLength() == 0)
                throw new InvalidDataException($"大陆礼包 {index} 缺少灵符价格配置。");
            RewardHelper.Consume(role, config, RewardHelper.Read(costs));
        }
        else if (!RechargeQualified(role, row))
            throw new GameplayException("累计真充不足");
        JsonElement awards = role.Game.SubJob > 0 ? row.GetProperty("rewards2") : row.GetProperty("rewards");
        RewardHelper.Apply(role, config, RechargePurchaseHelper.ReadRewards(role, awards));
        role.Game.Counters[CounterPrefix + index.ToString(CultureInfo.InvariantCulture)] = buyType;
    }

    /// <summary>校验配置奖励表存在且为非空数组，避免事务中途缺失字段抛非业务异常。</summary>
    /// <param name="row">LandGiftConfig 行。</param><param name="index">礼包编号。</param>
    private static void ValidateRewards(JsonElement row, int index)
    {
        foreach (string field in new[] { "rewards", "rewards2" })
            if (!row.TryGetProperty(field, out JsonElement awards) || awards.ValueKind != JsonValueKind.Array ||
                awards.GetArrayLength() == 0)
                throw new InvalidDataException($"大陆礼包 {index} 缺少 {field} 奖励配置。");
    }

    /// <summary>编码 S27/90：int count + 每条 (int index, int buyType, int buyCount)，与客户端 postMainLandGift 逐项读取一致。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定客户端配置。</param><returns>完整消息正文。</returns>
    public static byte[] BuildState(RoleInfo role, GameConfig config)
    {
        List<(int Index, int BuyType, int BuyCount)> rows = [];
        foreach (JsonProperty property in config.Table("LandGiftConfig").EnumerateObject())
        {
            if (!int.TryParse(property.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int index) ||
                index <= 0 || property.Value.ValueKind != JsonValueKind.Object)
                continue;
            int saved = BuyType(role, index);
            bool bought = saved is 1 or 2;
            rows.Add((index, bought ? saved : 0, bought ? 1 : 0));
        }
        rows.Sort((left, right) => left.Index.CompareTo(right.Index));
        using GameByteWriter writer = new();
        writer.Int(rows.Count);
        foreach ((int index, int buyType, int buyCount) in rows)
        {
            writer.Int(index);
            writer.Int(buyType);
            writer.Int(buyCount);
        }
        return writer.ToArray();
    }
}
