using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 充值窗口「豪礼」页签（AddUpConfig[2] 深海之馈·四档飞剑礼包）的本服实现。
/// 原服由支付回调按累充额度发“深海之馈”凭证，玩家在面板里点激活时扣凭证换档位奖励；
/// 本服没有外部支付通道，累充读 Recharge.TotalCardAmount + TotalItemAmount（元×1000），
/// 达标后自动补发对应凭证，激活时再校验额度、扣凭证、发 AddUpConfig[2][档].reward。
/// </summary>
internal static class DeepSeaGiftHelper
{
    /// <summary>AddUpConfig 组号，与客户端「豪礼」脚本 DeepSeaGiftPanel2Skin_code 里的 ui.type 一致。</summary>
    internal const int GiftType = 2;

    /// <summary>ChongZhiBaseConfig.rechargeRatio：1 元 = 1000 厘，与累计充值账本同口径。</summary>
    private const int RechargeRatio = 1000;

    /// <summary>已按累充额度发过凭证的档位位图，避免重登重复发放。</summary>
    private const string GrantKey = "deepsea:grant";

    /// <summary>已经激活的档位位图，驱动面板的“已激活”状态。</summary>
    private const string GotKey = "deepsea:got";

    /// <summary>
    /// 档位表：档位编号 → 累充门槛（元） → 凭证道具。
    /// 档位编号与 AddUpConfig[2] 一一对应（1碧海潮生/2雷霆万钧/3焚城灭界/4忘情夺魄），
    /// 门槛按首充—中额—高额—满档四段设置；调整门槛只需改这里的三列。
    /// </summary>
    private static readonly (int Index, int Rmb, int Voucher)[] Tiers =
    [
        (1, 68, 610403),
        (2, 188, 610404),
        (3, 388, 610405),
        (4, 648, 610406)
    ];

    /// <summary>档位表只读视图，供客户端配置注入与服务端校验共用同一份口径。</summary>
    internal static IReadOnlyList<(int Index, int Rmb, int Voucher)> TierTable => Tiers;

    /// <summary>凭证道具号对应的档位号；非深海凭证返回零。</summary>
    /// <param name="itemId">背包里的凭证道具号。</param>
    internal static int IndexByVoucher(int itemId)
    {
        foreach ((int Index, int Rmb, int Voucher) tier in Tiers)
            if (tier.Voucher == itemId)
                return tier.Index;
        return 0;
    }

    /// <summary>累计充值折算成整数元，向下取整，面板显示的“再充值 N 元”与服务端判定完全一致。</summary>
    /// <param name="role">权威角色或事务候选。</param>
    /// <returns>已确认的累计充值元数。</returns>
    internal static int PaidRmb(RoleInfo role) => HeavenTreasureHelper.RechargeCnt(role) / RechargeRatio;

    /// <summary>查询档位；不存在的编号返回 null 而不是抛异常。</summary>
    private static (int Index, int Rmb, int Voucher)? Find(int index)
    {
        foreach ((int Index, int Rmb, int Voucher) tier in Tiers)
            if (tier.Index == index)
                return tier;
        return null;
    }

    /// <summary>确认档位配置在 AddUpConfig[2] 里真实存在，避免拿不存在的档位发货。</summary>
    private static JsonElement Row(GameConfig config, int index)
    {
        JsonElement table = config.Table("AddUpConfig");
        if (!table.TryGetProperty(GiftType.ToString(CultureInfo.InvariantCulture), out JsonElement gifts) ||
            gifts.ValueKind != JsonValueKind.Object ||
            !gifts.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object)
            throw new GameplayException("深海之馈不存在该档位。");
        return row;
    }

    /// <summary>是否存在“已达额度但还没发凭证”的档位，供查询协议决定是否需要提交一次。</summary>
    /// <param name="role">已提交的权威角色。</param>
    /// <returns>需要补发凭证时为 true。</returns>
    internal static bool Pending(RoleInfo role)
    {
        int paid = PaidRmb(role);
        int granted = role.Game.Counters.GetValueOrDefault(GrantKey);
        foreach ((int Index, int Rmb, int Voucher) tier in Tiers)
            if (paid >= tier.Rmb && (granted & Bit(tier.Index)) == 0)
                return true;
        return false;
    }

    /// <summary>按累计充值补发凭证；重复调用幂等，凭证发放与额度判定在同一候选内完成。</summary>
    /// <param name="role">事务候选角色。</param><param name="config">固定配置。</param>
    internal static void Sync(RoleInfo role, GameConfig config)
    {
        int paid = PaidRmb(role);
        int granted = role.Game.Counters.GetValueOrDefault(GrantKey);
        foreach ((int Index, int Rmb, int Voucher) tier in Tiers)
        {
            if (paid < tier.Rmb || (granted & Bit(tier.Index)) != 0)
                continue;
            // 凭证进普通背包：面板的 cost 展示与激活扣除都按 ItemConfig 610403+ 走。
            RewardHelper.Apply(role, config, [new RewardInfo(1, tier.Voucher, 1)]);
            granted |= Bit(tier.Index);
            UIMessage.SendLogger($"深海之馈累充发放 档{tier.Index} 凭证{tier.Voucher} 累计充值{paid}元");
        }
        role.Game.Counters[GrantKey] = granted;
    }

    /// <summary>激活一档：校验额度、扣凭证、发该档 AddUpConfig 奖励并记录激活事实。</summary>
    /// <param name="role">事务候选角色。</param><param name="config">固定配置。</param><param name="index">客户端点下的档位。</param>
    internal static void Activate(RoleInfo role, GameConfig config, int index, bool consumeVoucher = true)
    {
        (int Index, int Rmb, int Voucher)? tier = Find(index);
        if (tier is null)
            throw new GameplayException("深海之馈不存在该档位。");
        JsonElement row = Row(config, index);
        int got = role.Game.Counters.GetValueOrDefault(GotKey);
        if ((got & Bit(index)) != 0)
            throw new GameplayException("该档深海之馈已经激活。");
        // 额度未达时先补齐可达档位的凭证，再按本档门槛判定，避免玩家先领后充。
        Sync(role, config);
        int paid = PaidRmb(role);
        if (paid < tier.Value.Rmb)
            throw new GameplayException($"累计充值达到 {tier.Value.Rmb} 元后才能激活该档深海之馈。");
        if (!row.TryGetProperty("cost", out JsonElement cost) || cost.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("深海之馈档位缺少凭证消耗配置。");
        if (!row.TryGetProperty("reward", out JsonElement reward) || reward.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("深海之馈档位缺少奖励配置。");
        // Consume 自带数量校验，凭证不足时抛业务异常且不改动角色。
        // 档3/档4 的原生 cost 还挂着【PK伤害】/【PK特权】永久(270229/270230)，那是首充豪礼产出的
        // 另一条线；本服已用累充门槛卡住档位，只扣本档凭证，否则激活永远报“道具不足”。
        RewardInfo[] costs = RewardHelper.Read(cost);
        RewardInfo[] vouchers = costs.Where(value => value.Id == tier.Value.Voucher).ToArray();
        if (vouchers.Length == 0)
            throw new InvalidDataException("深海之馈档位消耗配置缺少本档凭证。");
        if (costs.Length != vouchers.Length)
            UIMessage.SendLogger($"深海之馈档{index}忽略额外消耗 " +
                string.Join(',', costs.Where(value => value.Id != tier.Value.Voucher).Select(value => value.Id)));
        // 背包双击凭证时，源道具已由ItemUseHelper.Use在效果前扣除，这里不能再扣一次。
        if (consumeVoucher)
            RewardHelper.Consume(role, config, vouchers);
        RewardInfo[] rewards = RechargePurchaseHelper.ReadRewards(role, reward);
        if (rewards.Length == 0)
            throw new InvalidDataException("深海之馈档位奖励为空。");
        foreach (RewardInfo item in rewards)
        {
            // 档1的570010（变身天书）在本版ItemConfig根本不存在，直接Apply会抛
            // “物品配置不存在”把整档激活连带扣券一起回滚；缺配置的奖励跳过并记日志。
            if (item.Type == 1 && !config.TryEntry("ItemConfig", item.Id, out _))
            {
                UIMessage.SendLogger($"深海之馈档{index}奖励物品{item.Id}未在ItemConfig中配置，已跳过");
                continue;
            }
            // 每档奖励里的幻武/装扮(useType 37)直接在激活时进衣柜，
            // 与面板"激活"一步到位，不让玩家再回背包点一次“使用”。
            if (item.Type == 1 && DressHelper.IsItem(config, item.Id))
            {
                DressHelper.UseConsumedItem(role, config, BagHelper.ItemConfig(config, item.Id), (int)item.Count);
                UIMessage.SendLogger($"深海之馈装扮激活 物品{item.Id}");
                continue;
            }
            RewardHelper.Apply(role, config, [item]);
        }
        role.Game.Counters[GotKey] = got | Bit(index);
        UIMessage.SendLogger($"深海之馈激活 档{index} 累计充值{paid}元");
    }

    /// <summary>构造 S27/40 的 RechargeRewardData：七int头 + 购买/领取/购买时间三个字典。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <returns>27/40 正文。</returns>
    internal static byte[] StateBody(RoleInfo role, GameConfig config)
    {
        using GameByteWriter writer = new();
        // 七int头：type、recharge(元)、time、startTime、endTime、freeStatus、购买字典长度。
        writer.Int(GiftType);
        writer.Int(PaidRmb(role));
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0); // 本面板没有灵符购买档，购买字典恒为空
        int got = role.Game.Counters.GetValueOrDefault(GotKey);
        int claimed = 0;
        foreach ((int Index, int Rmb, int Voucher) tier in Tiers)
            if ((got & Bit(tier.Index)) != 0 && Row(config, tier.Index).ValueKind == JsonValueKind.Object)
                claimed++;
        writer.Int(claimed); // 领取字典长度：已激活的档位
        foreach ((int Index, int Rmb, int Voucher) tier in Tiers)
        {
            if ((got & Bit(tier.Index)) == 0)
                continue;
            writer.Int(tier.Index);
            writer.Int(1);
        }
        writer.Int(0); // 购买时间字典
        return writer.ToArray();
    }

    /// <summary>档位位图掩码。</summary>
    private static int Bit(int index) => 1 << (index - 1);
}
