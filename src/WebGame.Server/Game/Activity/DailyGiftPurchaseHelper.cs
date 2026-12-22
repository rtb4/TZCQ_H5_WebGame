using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>每日必买type65的真实黄金抵扣购买、每日合集奖励及原生状态。</summary>
internal static class DailyGiftPurchaseHelper
{
    /// <summary>由财神日签入口1563指向、已核对同一礼包结构的活动编号。</summary>
    public static readonly int[] Ids = [173, 176, 177, 178, 179, 180, 181, 204, 376, 377, 378, 839, 840];

    /// <summary>枚举配置里全部符合每日必买结构、但不在手写清单内的活动编号。</summary>
    /// <param name="config">固定配置。</param><returns>升序活动编号。</returns>
    public static int[] StructuralIds(GameConfig config)
    {
        List<int> ids = [];
        JsonElement activityTable = config.Table("ActivityConfig");
        foreach (JsonProperty activity in config.Table("ActivityType65Config").EnumerateObject())
            if (int.TryParse(activity.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) &&
                !Ids.Contains(id) && IsSupported(config, id) &&
                // 必须同时有 ActivityConfig 行：25/7 编码要读它的 activityType/时间窗，
                // 只有礼包档位、没有活动行的编号进列表会在登录初始化里抛 KeyNotFound。
                activityTable.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out _))
                ids.Add(id);
        ids.Sort();
        return ids.ToArray();
    }

    /// <summary>
    /// 识别每日必买活动：ActivityType65Config 里同时带 dailyCnt、allPayId、allPayReward
    /// 且每档都有 payId.1 的才是「每日必买」（四档日购+合集）。
    /// 旧实现只认手写白名单 Ids，万兽荒原/庆典等后来新增的 510/1713/2400/2404/2467~2470/2574/2575
    /// 这些同结构活动全部漏在名单外，面板能打开但四个档位一个都点不动、提示无可购买选项。
    /// 373~375、603~605、633~635、663~665、1903 这类「一次性总购」没有 dailyCnt，
    /// 结构判定会正常排除，不会把总购礼包当每日必买。
    /// </summary>
    /// <param name="config">固定配置。</param><param name="id">活动编号。</param>
    /// <returns>已核对结构的每日必买活动时为true。</returns>
    public static bool IsSupported(GameConfig config, int id)
    {        if (id <= 0)
            return false;
        if (Ids.Contains(id))
            return true;
        if (!config.TryEntry("ActivityType65Config", id, out JsonElement activity) ||
            activity.ValueKind != JsonValueKind.Object)
            return false;
        JsonProperty[] tiers = activity.EnumerateObject().ToArray();
        // Rows() 依赖「恰好四档、index=1..4、dailyCnt=1、rewardLoop=1、无 preIndex/cond」，
        // 结构判定必须与之等价，否则会把半结构活动放进白名单后在校验里抛错。
        if (tiers.Length != 4)
            return false;
        for (int offset = 0; offset < tiers.Length; offset++)
        {
            JsonElement tier = tiers[offset].Value;
            if (tier.ValueKind != JsonValueKind.Object ||
                Int(tier, "index") != offset + 1 || Int(tier, "id") != id ||
                Int(tier, "dailyCnt") != 1 || Int(tier, "rewardLoop") != 1 || Int(tier, "totalCnt") != 0 ||
                tier.TryGetProperty("preIndex", out _) || tier.TryGetProperty("cond", out _) ||
                !tier.TryGetProperty("payId", out JsonElement payId) ||
                payId.ValueKind != JsonValueKind.Object ||
                !payId.TryGetProperty("1", out JsonElement single) ||
                single.ValueKind != JsonValueKind.Number || single.GetInt32() <= 0 ||
                !tier.TryGetProperty("rewards", out JsonElement rewards) ||
                rewards.ValueKind != JsonValueKind.Object)
                return false;
            if (offset == 0 &&
                (!tier.TryGetProperty("allPayId", out JsonElement all) ||
                 all.ValueKind != JsonValueKind.Number || all.GetInt32() <= 0 ||
                 !tier.TryGetProperty("allPayReward", out JsonElement total) ||
                 total.ValueKind != JsonValueKind.Array))
                return false;
        }
        return true;
    }

    /// <summary>从业务配置解析单档或合集的准确支付编号，零号档为128元合集。</summary>
    /// <param name="config">固定配置。</param><param name="id">活动编号。</param>
    /// <param name="index">零号合集或一至四档。</param><returns>真实支付编号。</returns>
    public static int PayId(GameConfig config, int id, int index) => index == 0
        ? Rows(config, id)[0].GetProperty("allPayId").GetInt32()
        : Row(config, id, index).GetProperty("payId").GetProperty("1").GetInt32();

    /// <summary>重新核对活动、配置支付元组、每日次数及合集剩余价格，不提前扣费。</summary>
    /// <param name="role">权威角色或独立候选。</param><param name="config">固定配置。</param>
    /// <param name="product">准确支付商品。</param>
    public static void Validate(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        int id = product.Param / 1000;
        int index = product.Param % 1000;
        if (product.Type != 1 || product.Index != index || !ActivityHelper.IsOpen(role, config, id) ||
            PayId(config, id, index) != product.PayId)
            throw new GameplayException("每日必买商品尚未开放或支付参数不匹配。");
        JsonElement[] rows = Rows(config, id);
        if (index != 0)
        {
            CheckAvailable(role, config, id, Row(config, id, index));
            return;
        }
        if (AllClaimed(role, id))
            throw new GameplayException("每日必买合集奖励今日已经领取。");
        JsonElement[] pending = rows.Where(row => Daily(role, id, Int(row, "index")) == 0).ToArray();
        // 和客户端相同：只补未购档；剩余单档价格低于合集价格时应逐档购买后免费领总奖。
        if (pending.Length == 0)
            throw new GameplayException("各档今日已购，请免费领取合集奖励。");
        long remaining = 0;
        foreach (JsonElement row in pending)
        {
            CheckAvailable(role, config, id, row);
            remaining = checked(remaining + RechargePurchaseHelper.Row(config, "RechargeListConfig",
                PayId(config, id, Int(row, "index"))).GetProperty("rmb").GetInt64());
        }
        if (remaining < product.Rmb)
            throw new GameplayException("剩余礼包总价低于合集价格，请单独购买后领取合集奖励。");
    }

    /// <summary>在同一候选发放单档或未购买合集档并保存次数；扣费和日账由统一购买流程完成。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="product">已经解析的准确商品。</param>
    public static void Buy(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        Validate(role, config, product);
        int id = product.Param / 1000;
        JsonElement[] rows = Rows(config, id);
        JsonElement[] selected = product.Index == 0
            ? rows.Where(row => Daily(role, id, Int(row, "index")) == 0).ToArray()
            : [Row(config, id, product.Index)];
        List<RewardInfo> rewards = [];
        foreach (JsonElement row in selected)
            rewards.AddRange(RechargePurchaseHelper.ReadRewards(role, row.GetProperty("rewards").GetProperty("1")));
        if (product.Index == 0)
            rewards.AddRange(RechargePurchaseHelper.ReadRewards(role, rows[0].GetProperty("allPayReward")));
        RewardHelper.Apply(role, config, rewards);
        NormalizeDay(role, id);
        foreach (JsonElement row in selected)
        {
            int index = Int(row, "index");
            role.Game.Activities.Progress[Key(id, index, "daily")] = 1;
            string total = Key(id, index, "total");
            role.Game.Activities.Progress[total] = checked(role.Game.Activities.Progress.GetValueOrDefault(total) + 1);
        }
        if (product.Index == 0)
            role.Game.Activities.Progress[$"{id}:all"] = 1;
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("activity-purchase", id));
    }

    /// <summary>四档均当日购买后免费领取一次合集附加奖励，不能通过普通领奖绕过单档付款。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="id">每日必买活动。</param><param name="index">客户端零号总奖。</param>
    public static void Claim(RoleInfo role, GameConfig config, int id, int index)
    {
        if (!ActivityHelper.IsOpen(role, config, id) || index != 0)
            throw new GameplayException("请通过每日必买购买按钮完成黄金抵扣。");
        JsonElement[] rows = Rows(config, id);
        if (AllClaimed(role, id))
            return;
        if (rows.Any(row => Daily(role, id, Int(row, "index")) == 0))
            throw new GameplayException("请先购买今日全部礼包。");
        RewardHelper.Apply(role, config, RechargePurchaseHelper.ReadRewards(role, rows[0].GetProperty("allPayReward")));
        NormalizeDay(role, id);
        role.Game.Activities.Progress[$"{id}:all"] = 1;
    }

    /// <summary>按客户端type65解码器编码档数、三int档位记录、合集位和条件奖励分支。</summary>
    /// <param name="role">已提交角色。</param><param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param><param name="writer">S25/7正文。</param>
    public static void WriteState(RoleInfo role, GameConfig config, int id, GameByteWriter writer)
    {
        JsonElement[] rows = Rows(config, id);
        writer.Int(rows.Length);
        foreach (JsonElement row in rows)
        {
            int index = Int(row, "index");
            writer.Int(index);
            writer.Int(Daily(role, id, index));
            writer.Int(role.Game.Activities.Progress.GetValueOrDefault(Key(id, index, "total")));
        }
        writer.Int(AllClaimed(role, id) ? 1 : 0);
        writer.Int(0);
    }

    /// <summary>读取并校验当前已核实的四档固定结构，不把其他条件礼包当成相同商品。</summary>
    /// <param name="config">固定配置。</param><param name="id">活动编号。</param><returns>按真实档号排序的四档。</returns>
    private static JsonElement[] Rows(GameConfig config, int id)
    {
        if (!IsSupported(config, id))
            throw new GameplayException("每日必买活动不存在。");
        JsonElement[] rows = RechargePurchaseHelper.Row(config, "ActivityType65Config", id)
            .EnumerateObject().Select(property => property.Value).OrderBy(row => Int(row, "index")).ToArray();
        if (rows.Length != 4 || rows.Where((row, offset) => Int(row, "id") != id || Int(row, "index") != offset + 1 ||
            Int(row, "dailyCnt") != 1 || Int(row, "rewardLoop") != 1 || Int(row, "totalCnt") != 0 ||
            row.TryGetProperty("preIndex", out _) || row.TryGetProperty("cond", out _) ||
            row.TryGetProperty("condRewards", out _) || row.TryGetProperty("condAllPayRewards", out _)).Any())
            throw new InvalidDataException("每日必买包含尚未核实的礼包配置结构。");
        return rows;
    }

    /// <summary>读取真实的一至四档。</summary><param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param><param name="index">档号。</param><returns>固定配置行。</returns>
    private static JsonElement Row(GameConfig config, int id, int index)
    {
        if (index is < 1 or > 4)
            throw new GameplayException("每日必买档位不存在。");
        return Rows(config, id)[index - 1];
    }

    /// <summary>核对单档开放日、次数和协议累计边界。</summary><param name="role">角色。</param>
    /// <param name="config">活动时间配置。</param><param name="id">活动编号。</param><param name="row">单档配置。</param>
    private static void CheckAvailable(RoleInfo role, GameConfig config, int id, JsonElement row)
    {
        int startDay = int.Parse(RechargePurchaseHelper.Row(config, "ActivityConfig", id)
            .GetProperty("startTime").GetString()!.Split('-')[0], CultureInfo.InvariantCulture);
        int relativeDay = role.PersonalOpenDay - startDay;
        JsonElement range = row.GetProperty("openDay");
        int index = Int(row, "index");
        if (relativeDay < range[0].GetInt32() || relativeDay > range[1].GetInt32() ||
            Daily(role, id, index) >= Int(row, "dailyCnt") ||
            role.Game.Activities.Progress.GetValueOrDefault(Key(id, index, "total")) == int.MaxValue)
            throw new GameplayException("该每日礼包尚未开放或今日已购买。");
    }

    /// <summary>仅在候选发生购买或领奖时切换日键，读状态无需数据库写入。</summary>
    /// <param name="role">独立候选。</param><param name="id">活动编号。</param>
    private static void NormalizeDay(RoleInfo role, int id)
    {
        if (role.Game.Activities.Progress.GetValueOrDefault($"{id}:day") == Day()) return;
        // 仅清每日次数和合集领取位，终身购买数保留用于原生奖励循环显示。
        for (int index = 1; index <= 4; index++) role.Game.Activities.Progress[Key(id, index, "daily")] = 0;
        role.Game.Activities.Progress[$"{id}:all"] = 0;
        role.Game.Activities.Progress[$"{id}:day"] = Day();
    }

    /// <summary>投影当前UTC+8日的购买次数。</summary><param name="role">角色。</param>
    /// <param name="id">活动编号。</param><param name="index">档号。</param><returns>当日购买数。</returns>
    private static int Daily(RoleInfo role, int id, int index) => role.Game.Activities.Progress.GetValueOrDefault($"{id}:day") == Day()
        ? role.Game.Activities.Progress.GetValueOrDefault(Key(id, index, "daily")) : 0;

    /// <summary>投影当日合集领取事实。</summary><param name="role">角色。</param><param name="id">活动编号。</param>
    /// <returns>当日合集已经付费附赠或免费领取时为true。</returns>
    private static bool AllClaimed(RoleInfo role, int id) => role.Game.Activities.Progress.GetValueOrDefault($"{id}:day") == Day() &&
        role.Game.Activities.Progress.GetValueOrDefault($"{id}:all") != 0;

    /// <summary>生成UTC+8日键。</summary><returns>yyyyMMdd整数。</returns>
    private static int Day() => int.Parse(DateTime.UtcNow.AddHours(8).ToString("yyyyMMdd", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    /// <summary>生成活动隔离的档位计数键。</summary><param name="id">活动编号。</param><param name="index">档号。</param>
    /// <param name="kind">计数类型。</param><returns>持久化字典键。</returns>
    private static string Key(int id, int index, string kind) => $"{id}:{index}:{kind}";

    /// <summary>读取可选整数配置。</summary><param name="row">配置行。</param><param name="name">字段。</param><returns>整数，缺席为零。</returns>
    private static int Int(JsonElement row, string name) => RechargePurchaseHelper.Int(row, name);
}
