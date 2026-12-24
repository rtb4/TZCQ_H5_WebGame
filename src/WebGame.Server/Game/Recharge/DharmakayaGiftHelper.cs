using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 天地法身「狂雷帝尊」至尊礼包（客户端 CelestialDharmakayaGiftWin，RechargeRewardSys 的 AddUp113）。
/// 商品价格在 AddUpConfig[113][1].payId=1012（1998元），奖励同档 reward：
/// 22002×1、22001×1、22150×1（金装法典）、270330×20（元宝充值卡）、元宝 19980000。
/// 客户端点购买走 showReCharge(payId, RechargeType.addUpRecharge=12, 10000*113+1=1130001)。
/// 之前 type12/param1130001 没有专属分支，落进 RechargePullConf 的通用直购兜底只按
/// RechargeListConfig.yb 发 199.8 万元宝，礼包里的法身道具一件都没到。
/// </summary>
internal static class DharmakayaGiftHelper
{
    /// <summary>AddUp 组号（客户端 this.type = 113）。</summary>
    public const int GiftType = 113;

    /// <summary>本礼包只有一档。</summary>
    public const int Index = 1;

    /// <summary>客户端 RechargeType.addUpRecharge。</summary>
    public const int RechargeType = 12;

    /// <summary>购买事实键。</summary>
    private static string Key() => $"addup:{GiftType}:{Index}";

    /// <summary>读取 AddUpConfig[113][1] 配置行。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>配置对象。</returns>
    private static JsonElement Row(GameConfig config) => config.Entry("AddUpConfig", GiftType)
        .GetProperty(Index.ToString(CultureInfo.InvariantCulture));

    /// <summary>支付编号（1012，1998元）。</summary>
    /// <param name="config">固定配置。</param><returns>RechargeListConfig 编号。</returns>
    public static int PayId(GameConfig config) => Row(config).GetProperty("payId").GetInt32();

    /// <summary>是否本礼包的商品元组（type12 + 1130001）。</summary>
    /// <param name="type">充值类型。</param><param name="param">业务参数。</param>
    /// <returns>命中返回 true。</returns>
    public static bool IsProduct(int type, int param) =>
        type == RechargeType && param / 10000 == GiftType && param % 10000 == Index;

    /// <summary>是否已经买过。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <returns>已购买返回 true。</returns>
    public static bool Bought(RoleInfo role, GameConfig config) =>
        role.Game.Counters.GetValueOrDefault(Key()) != 0;

    /// <summary>核对支付编号与限购一次。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param><param name="payId">支付编号。</param>
    public static void Validate(RoleInfo role, GameConfig config, int payId)
    {
        // 天地法身（1139）有开服天数/飞升门槛，未开放时至尊法身礼包不能卖，
        // 否则会先发完全部奖励再在 Activate 处抛错，留下半成品。
        if (!role.Game.OpenSystems.Contains(1139))
            throw new GameplayException("天地法身尚未开放，至尊法身礼包暂不可购买。");
        if (payId != PayId(config))
            throw new GameplayException("天地法身礼包支付编号不匹配。");
        if (Bought(role, config))
            throw new GameplayException("天地法身礼包已购买。");
    }

    /// <summary>解析商品：价格取 RechargeListConfig 的 rmb，奖励只在 AddUpConfig 里。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <param name="payId">支付编号。</param><param name="type">充值类型。</param><param name="param">业务参数。</param>
    /// <returns>可结算商品。</returns>
    public static RechargePurchaseProduct Resolve(RoleInfo role, GameConfig config, int payId, int type, int param)
    {
        Validate(role, config, payId);
        JsonElement price = RechargePurchaseHelper.Row(config, "RechargeListConfig", payId);
        return new RechargePurchaseProduct(payId, type, param, Index, price.GetProperty("rmb").GetInt64());
    }

    /// <summary>发放礼包真实奖励并写入购买事实。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    public static void Buy(RoleInfo role, GameConfig config)
    {
        Validate(role, config, PayId(config));
        JsonElement row = Row(config);
        if (!row.TryGetProperty("reward", out JsonElement reward) ||
            reward.ValueKind != JsonValueKind.Array || reward.GetArrayLength() == 0)
            throw new InvalidDataException("天地法身礼包缺少奖励配置。");
        RewardInfo[] rewards = RechargePurchaseHelper.ReadRewards(role, reward);
        if (rewards.Length == 0)
            throw new InvalidDataException("天地法身礼包奖励为空。");
        RewardHelper.Apply(role, config, rewards);
        // 礼包卖的是一整套狂雷帝尊（22150）：原服买完就能上新出战位，
        // 所以这里直接把该法身激活到一星，不必等玩家再双击道具。
        foreach (RewardInfo info in rewards)
        {
            if (info.Type != 1)
                continue;
            int faShenId = CelestialDharmakayaHelper.ItemFaShenId(config, info.Id);
            if (faShenId > 0)
                CelestialDharmakayaHelper.Activate(role, config, faShenId);
        }
        role.Game.Counters[Key()] = 1;
    }

    /// <summary>构造 S27/40 的 RechargeRewardData：七int头 + 购买/领取/时间三个字典。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <returns>27/40 正文。</returns>
    public static byte[] StateBody(RoleInfo role, GameConfig config)
    {
        using GameByteWriter writer = new();
        // 七int头：type、recharge、time、startTime、endTime、freeStatus、购买字典长度。
        writer.Int(GiftType);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        bool bought = Bought(role, config);
        writer.Int(bought ? 1 : 0);
        if (bought)
        {
            writer.Int(Index);
            writer.Int(1);
        }
        writer.Int(0); // 领取字典
        writer.Int(0); // 购买时间字典
        return writer.ToArray();
    }
}
