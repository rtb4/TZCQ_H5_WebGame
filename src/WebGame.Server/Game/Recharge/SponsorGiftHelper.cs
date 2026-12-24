using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 充值窗口「赞助」页签（AddUpConfig[1] 五档赞助礼包）的本服实现。
/// 客户端皮肤脚本 RechargeGiftPanel2Skin_code 把 ui.type 写成1，面板整体沿用
/// RechargeRewardPanel，dataMap[1] 缺失时整页只剩背景图，所以必须先回 S27/40。
/// 档1~4 是"持有盟主令卡 → 激活"：消耗 cost 道具换 reward；
/// 档5 是 payId=311 直购（走 3/19 确认，奖励取 AddUpConfig[1][5].reward）。
/// 原服没有外部支付通道，档1~4 的盟主令卡按累计充值补齐，口径与深海之馈一致。
/// </summary>
internal static class SponsorGiftHelper
{
    /// <summary>AddUpConfig 组号，与客户端「赞助」脚本 ui.type 一致。</summary>
    internal const int GiftType = 1;

    /// <summary>按道具激活的最低档与直购档。</summary>
    internal const int MinCostIndex = 1;

    /// <summary>档5 为直购档，不消耗道具。</summary>
    internal const int DirectIndex = 5;

    /// <summary>ChongZhiBaseConfig.rechargeRatio：1 元 = 1000 厘。</summary>
    private const int RechargeRatio = 1000;

    /// <summary>已按累充额度补过盟主令卡的档位位图。</summary>
    private const string GrantKey = "sponsor:grant";

    /// <summary>已激活档位位图，驱动面板的已领取与累计属性。</summary>
    private const string GotKey = "sponsor:got";

    /// <summary>档位 → 累充门槛（元）；门槛只用于补发盟主令卡，不参与激活判定。</summary>
    private static readonly (int Index, int Rmb, int Card)[] Tiers =
    [
        (1, 30, 272002),
        (2, 98, 272003),
        (3, 198, 270137),
        (4, 328, 270138)
    ];

    /// <summary>档位表只读视图，供客户端配置注入复用同一口径。</summary>
    internal static IReadOnlyList<(int Index, int Rmb, int Card)> TierTable => Tiers;

    /// <summary>累计充值折算成整数元，与深海之馈同口径。</summary>
    /// <param name="role">权威角色或事务候选。</param>
    /// <returns>已确认的累计充值元数。</returns>
    internal static int PaidRmb(RoleInfo role) => HeavenTreasureHelper.RechargeCnt(role) / RechargeRatio;

    /// <summary>读取指定档位配置行，编号越界或缺档直接拒绝。</summary>
    private static JsonElement Row(GameConfig config, int index)
    {
        JsonElement table = config.Table("AddUpConfig");
        if (!table.TryGetProperty(GiftType.ToString(CultureInfo.InvariantCulture), out JsonElement gifts) ||
            gifts.ValueKind != JsonValueKind.Object ||
            !gifts.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object)
            throw new GameplayException("赞助礼包不存在该档位。");
        return row;
    }

    /// <summary>是否存在“已达额度但还没补盟主令卡”的档位。</summary>
    internal static bool Pending(RoleInfo role)
    {
        int paid = PaidRmb(role), granted = role.Game.Counters.GetValueOrDefault(GrantKey);
        foreach ((int Index, int Rmb, int Card) tier in Tiers)
            if (paid >= tier.Rmb && (granted & Bit(tier.Index)) == 0)
                return true;
        return false;
    }

    /// <summary>按累计充值补发盟主令卡；幂等，重复调用不会重复发卡。</summary>
    /// <param name="role">事务候选角色。</param><param name="config">固定配置。</param>
    internal static void Sync(RoleInfo role, GameConfig config)
    {
        int paid = PaidRmb(role), granted = role.Game.Counters.GetValueOrDefault(GrantKey);
        foreach ((int Index, int Rmb, int Card) tier in Tiers)
        {
            if (paid < tier.Rmb || (granted & Bit(tier.Index)) != 0)
                continue;
            RewardHelper.Apply(role, config, [new RewardInfo(1, tier.Card, 1)]);
            granted |= Bit(tier.Index);
            UIMessage.SendLogger($"赞助盟主令补发 档{tier.Index} 卡{tier.Card} 累计充值{paid}元");
        }
        role.Game.Counters[GrantKey] = granted;
    }

    /// <summary>激活档1~4：扣对应盟主令卡，发放该档奖励并记录激活事实。</summary>
    /// <param name="role">事务候选角色。</param><param name="config">固定配置。</param><param name="index">客户端点下的档位。</param>
    internal static void Activate(RoleInfo role, GameConfig config, int index)
    {
        if (index is < MinCostIndex or >= DirectIndex)
            throw new GameplayException("赞助档位参数无效。");
        JsonElement row = Row(config, index);
        int got = role.Game.Counters.GetValueOrDefault(GotKey);
        if ((got & Bit(index)) != 0)
            throw new GameplayException("该档赞助礼包已经激活。");
        // 额度够但卡还没补时先补齐，避免“达标却激活不了”。
        Sync(role, config);
        if (!row.TryGetProperty("cost", out JsonElement cost) || cost.ValueKind != JsonValueKind.Array ||
            cost.GetArrayLength() == 0)
            throw new InvalidDataException("赞助档位缺少盟主令卡消耗配置。");
        if (!row.TryGetProperty("reward", out JsonElement reward) || reward.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("赞助档位缺少奖励配置。");
        // Consume 自带数量校验，卡不足时不改动角色。
        RewardHelper.Consume(role, config, RewardHelper.Read(cost));
        Deliver(role, config, index, reward);
        role.Game.Counters[GotKey] = got | Bit(index);
        UIMessage.SendLogger($"赞助礼包激活 档{index}");
    }

    /// <summary>发放档位奖励：幻武/装扮(useType 37)直接进衣柜，其余落背包。</summary>
    private static void Deliver(RoleInfo role, GameConfig config, int index, JsonElement reward)
    {
        RewardInfo[] rewards = RechargePurchaseHelper.ReadRewards(role, reward);
        if (rewards.Length == 0)
            throw new InvalidDataException("赞助档位奖励为空。");
        foreach (RewardInfo item in rewards)
        {
            // 同一批 AddUp 数据里有不存在的物品号（如深海档1的570010），
            // 不跳过会让整档激活回滚成“物品配置不存在”。
            if (item.Type == 1 && !config.TryEntry("ItemConfig", item.Id, out _))
            {
                UIMessage.SendLogger($"赞助档{index}奖励物品{item.Id}未在ItemConfig中配置，已跳过");
                continue;
            }
            if (item.Type == 1 && DressHelper.IsItem(config, item.Id))
            {
                DressHelper.UseConsumedItem(role, config, BagHelper.ItemConfig(config, item.Id), (int)item.Count);
                continue;
            }
            RewardHelper.Apply(role, config, [item]);
        }
    }

    /// <summary>档5 直购确认后按 AddUpConfig[1][5].reward 发货，购买态走通用直购键。</summary>
    internal static void ConfirmDirect(RoleInfo role, GameConfig config)
    {
        int got = role.Game.Counters.GetValueOrDefault(GotKey);
        if ((got & Bit(DirectIndex)) != 0)
            throw new GameplayException("该档赞助礼包已经激活。");
        Deliver(role, config, DirectIndex, Row(config, DirectIndex).GetProperty("reward"));
        role.Game.Counters[GotKey] = got | Bit(DirectIndex);
        UIMessage.SendLogger("赞助礼包直购到账 档5");
    }

    /// <summary>识别档5 直购商品：type12 且 param=组号*10000+5。</summary>
    internal static bool IsDirect(int type, int param) => type == 12 && param == GiftType * 10000 + DirectIndex;

    /// <summary>档5 直购前核对档位 payId 与是否已购。</summary>
    /// <param name="role">权威角色或独立候选。</param><param name="config">固定配置。</param><param name="payId">客户端商品编号。</param>
    internal static void ValidateDirect(RoleInfo role, GameConfig config, int payId)
    {
        JsonElement row = Row(config, DirectIndex);
        if (RechargePurchaseHelper.Int(row, "payId") != payId)
            throw new GameplayException("赞助直购档位与支付编号不符。");
        if (Got(role, DirectIndex))
            throw new GameplayException("该档赞助礼包已经购买。");
    }

    /// <summary>该档是否已激活（档5 同时要求直购确认已完成）。</summary>
    internal static bool Got(RoleInfo role, int index) =>
        (role.Game.Counters.GetValueOrDefault(GotKey) & Bit(index)) != 0;

    /// <summary>构造 S27/40 的 RechargeRewardData：七int头 + 购买/领取/购买时间三个字典。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <returns>27/40 正文。</returns>
    internal static byte[] StateBody(RoleInfo role, GameConfig config)
    {
        using GameByteWriter writer = new();
        writer.Int(GiftType);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        int got = role.Game.Counters.GetValueOrDefault(GotKey);
        int[] indexes = Enumerable.Range(1, DirectIndex).Where(index => (got & Bit(index)) != 0).ToArray();
        // 档1~4 是"激活即发货"，购买与领取同构，面板据此把按钮切成已领取并累加属性。
        writer.Int(indexes.Length);
        foreach (int index in indexes) { writer.Int(index); writer.Int(1); }
        writer.Int(indexes.Length);
        foreach (int index in indexes) { writer.Int(index); writer.Int(1); }
        writer.Int(0); // 购买时间字典
        return writer.ToArray();
    }

    /// <summary>档位位图掩码。</summary>
    private static int Bit(int index) => 1 << (index - 1);
}
