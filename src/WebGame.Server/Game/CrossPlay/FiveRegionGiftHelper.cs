using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 五域豪礼（客户端 RechargeType.FiveRegionGift = 35，FiveRegionGiftWin）。
/// 商品价格在 FiveRegionBaseConfig.giftPrice（1003，50元），奖励写在 FiveRegionBaseConfig.giftReward：
/// 3100009×2、灵力 11142×5、500元充值卡 270329×1、元宝 1888888、五域道具 220000×1000。
/// 限购在 giftLimit（1次），购买态由 67/4 个人信息的 giftLimit 字段驱动，客户端据此隐藏购买按钮。
/// 之前 type35 落到 RechargePullConf 的通用直购兜底，只按 RechargeListConfig.yb 发 5 万元宝，
/// 表现为“购买后只发元宝”，礼包里的道具一件都没到。
/// </summary>
internal static class FiveRegionGiftHelper
{
    /// <summary>固定客户端充值类型。</summary>
    public const int RechargeType = 35;

    /// <summary>本礼包只有一档。</summary>
    public const int Index = 1;

    /// <summary>读取 FiveRegionBaseConfig 配置行。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>配置对象。</returns>
    private static JsonElement Base(GameConfig config) => config.Table("FiveRegionBaseConfig");

    /// <summary>支付编号（giftPrice=1003）。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>RechargeListConfig 编号。</returns>
    public static int PayId(GameConfig config) => Base(config).GetProperty("giftPrice").GetInt32();

    /// <summary>限购次数（giftLimit）。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>最大购买次数。</returns>
    public static int Limit(GameConfig config) =>
        Base(config).TryGetProperty("giftLimit", out JsonElement limit) ? Math.Max(1, limit.GetInt32()) : 1;

    /// <summary>是否本礼包的充值类型。</summary>
    /// <param name="type">充值类型。</param>
    /// <param name="param">业务参数；本礼包不使用。</param>
    /// <returns>命中返回 true。</returns>
    public static bool IsProduct(int type, int param) => type == RechargeType;

    /// <summary>是否已经买过（67/4 的 giftLimit 字段读同一个计数）。</summary>
    /// <param name="role">角色事实。</param>
    /// <param name="config">固定配置。</param>
    /// <returns>已购满返回 true。</returns>
    public static bool Bought(RoleInfo role, GameConfig config) =>
        FiveRegionHelper.Count(role, FiveRegionHelper.GiftKey) >= Limit(config);

    /// <summary>核对支付编号与限购。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param><param name="payId">支付编号。</param>
    public static void Validate(RoleInfo role, GameConfig config, int payId)
    {
        if (payId != PayId(config))
            throw new GameplayException("五域豪礼支付编号不匹配。");
        if (Bought(role, config))
            throw new GameplayException("五域豪礼已达限购次数。");
    }

    /// <summary>按个人日区间发礼包真实奖励，并写入限购计数。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    public static void Buy(RoleInfo role, GameConfig config)
    {
        Validate(role, config, PayId(config));
        // giftReward 是「档位数组」：[{openDay:[起,止], rewards:[...]}]，不是单个对象。
        // 上一版按对象取 openDay/rewards，JsonElement 在 Array 上取属性会抛
        // InvalidOperationException，3/19 直接处理失败，客户端弹“购买结果尚未确认”。
        JsonElement tiers = Base(config).GetProperty("giftReward");
        if (tiers.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("五域豪礼奖励配置结构异常。");
        bool granted = false;
        foreach (JsonElement tier in tiers.EnumerateArray())
        {
            if (tier.ValueKind != JsonValueKind.Object || !Opened(role, tier) ||
                !tier.TryGetProperty("rewards", out JsonElement rewards))
                continue;
            RewardHelper.Apply(role, config, RechargePurchaseHelper.ReadRewards(role, rewards));
            granted = true;
            break;
        }
        if (!granted)
            throw new GameplayException("五域豪礼当前不在可购买时间。");
        role.Game.Counters[FiveRegionHelper.GiftKey] =
            FiveRegionHelper.Count(role, FiveRegionHelper.GiftKey) + 1;
    }

    /// <summary>礼包档位是否在个人开服天数区间内。</summary>
    /// <param name="role">角色事实。</param><param name="gift">giftReward记录。</param>
    /// <returns>个人日落在 openDay 区间内为真。</returns>
    private static bool Opened(RoleInfo role, JsonElement gift)
    {
        if (!gift.TryGetProperty("openDay", out JsonElement range) ||
            range.ValueKind != JsonValueKind.Array || range.GetArrayLength() < 2)
            return true;
        int day = Math.Max(1, role.PersonalOpenDay);
        return day >= range[0].GetInt32() && day <= range[1].GetInt32();
    }
}
