using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 其余充值类型的直购兜底：按固定客户端 RechargeType 直接读各自业务表取真实奖励，
/// 避免面板能点、服务端在 Resolve 末尾抛「该直购业务尚未开放」或只按 yb 发元宝。
/// 覆盖：限时礼包(2)、充值特权卡(3)、超级切割礼包(7)、连充/限时礼包(10)、
/// 轻松礼包(16)、亿万充值(22)、特权礼包(30)、代币充值(31)、循环充值(39)。
/// </summary>
internal static class MiscRechargeGiftHelper
{
    internal const int LimitTimePacket = 2;
    internal const int PrivilegeCard = 3;
    internal const int SuperCut = 7;
    internal const int ContinuityGift = 10;
    internal const int EasyGift = 16;
    internal const int BillionRecharge = 22;
    internal const int PrivilegeGift = 30;
    internal const int TokenRecharge = 31;
    internal const int CycleRecharge = 39;

    /// <summary>本类型是否由本类接住。</summary>
    /// <param name="type">客户端充值类型。</param>
    internal static bool IsProduct(GameConfig config, int type, int payId)
    {
        if (type is not (LimitTimePacket or PrivilegeCard or SuperCut or ContinuityGift or EasyGift
            or BillionRecharge or PrivilegeGift or TokenRecharge or CycleRecharge))
            return false;
        // 亿倍返利的 1009 档在 BillionsRechargeConfig 里没有行，原逻辑按 ChongZhiBaseConfig
        // billionsPackRewards 发奖，不能被本类抢走，否则会变成「礼包配置不存在」。
        if (type == BillionRecharge)
            return HasPayId(config, "BillionsRechargeConfig", payId);
        return true;
    }

    /// <summary>核对支付编号与业务行一致，返回档位索引；未知档位直接拒绝而不降级。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定配置。</param>
    /// <param name="payId">支付编号。</param><param name="type">充值类型。</param><param name="param">业务参数。</param>
    internal static RechargePurchaseProduct Resolve(RoleInfo role, GameConfig config, int payId, int type, int param)
    {
        int index;
        if (type == ContinuityGift)
        {
            // 面板带档位号时按档位核对，不带时按支付编号定位；两种都取到行才放行。
            ContinuityRow(config, payId, param);
            index = param > 0 ? param : RechargePurchaseHelper.Int(ContinuityRow(config, payId, 0), "id");
        }
        else if (type == CycleRecharge && param > 0)
        {
            // 循环充值 param=1000000*组类型+10000*轮次+档位，必须能定位到真实行才放行。
            const int GroupScale = 1000000;
            const int RoundScale = 10000;
            int groupType = param / GroupScale;
            int round = param % GroupScale / RoundScale;
            int id = param % RoundScale;
            if (groupType <= 0 || round <= 0 || id <= 0 || CycleRow(config, payId, param) is null)
                throw new GameplayException("循环充值档位不存在。");
            index = param;
        }
        else if (type == TokenRecharge)
            index = TokenIndex(config, payId, param);
        else
            index = ByPayId(role, config, type, payId);
        JsonElement price = RechargePurchaseHelper.Row(config, "RechargeListConfig", payId);
        long rmb = price.GetProperty("rmb").GetInt64();
        if (rmb <= 0 || rmb > int.MaxValue)
            throw new GameplayException("商品抵扣价格无效。");
        return new RechargePurchaseProduct(payId, type, param, index, rmb);
    }

    /// <summary>购买前按次数限制校验，重复购买直接拒绝。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定配置。</param><param name="product">已解析商品。</param>
    internal static void Validate(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        int limit = Limit(config, product);
        if (limit > 0 && role.Game.Counters.GetValueOrDefault(Key(product)) >= limit)
            throw new GameplayException("该礼包已购买或次数已用完。");
    }

    /// <summary>按业务表真实奖励发货并记账，真充累计仍由外层统一处理。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param><param name="product">已解析商品。</param>
    internal static void Buy(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        RewardInfo[] rewards = Rewards(role, config, product);
        if (rewards.Length == 0)
            throw new GameplayException("礼包奖励配置为空。");
        // 与其他直购一致：支付档的 yb 是商品本体（元宝），业务表的 reward 是附加内容，
        // 两个都要发，否则亿万充值/特权礼包这类档位会「有道具没元宝」。
        JsonElement price = RechargePurchaseHelper.Row(config, "RechargeListConfig", product.PayId);
        long yb = price.TryGetProperty("yb", out JsonElement ybValue) ? ybValue.GetInt64() : 0;
        if (yb > 0 && yb <= int.MaxValue)
            RewardHelper.Apply(role, config, [new RewardInfo(0, RechargePullGiftHelper.YuanbaoCurrency, (int)yb)]);
        RewardHelper.Apply(role, config, rewards);
        // 无忧礼包 EasyGiftConfig.reward 只是礼包道具本体(615010)，面板上那排月卡/犒赏类
        // 大额奖励写在 extReward1；原服两者一起发，只发 reward 时玩家背包里看不到东西。
        if (product.Type == EasyGift)
        {
            JsonElement easyRow = ScanByPayId(config, "EasyGiftConfig", product.PayId);
            if (easyRow.TryGetProperty("extReward1", out JsonElement extra) &&
                extra.ValueKind == JsonValueKind.Array)
                RewardHelper.Apply(role, config, RechargePurchaseHelper.ReadRewards(role, extra));
        }
        string key = Key(product);
        role.Game.Counters[key] = role.Game.Counters.GetValueOrDefault(key) + 1;
    }

    private static string Key(RechargePurchaseProduct product) =>
        $"misc-recharge:{product.Type}:{product.PayId}:{product.Param}:{product.Index}";

    private static int Limit(GameConfig config, RechargePurchaseProduct product)
    {
        // 代币充值是用代币兑换元宝的常驻商店，不限次数。
        if (product.Type == TokenRecharge)
            return 0;
        if (product.Type == ContinuityGift)
        {
            JsonElement row = ContinuityRow(config, product.PayId, product.Param);
            int times = RechargePurchaseHelper.Int(row, "limitTimes");
            return times > 0 ? times : 1;
        }
        return 1;
    }

    private static RewardInfo[] Rewards(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        JsonElement row;
        switch (product.Type)
        {
            case ContinuityGift:
                row = ContinuityRow(config, product.PayId, product.Param);
                return RechargePurchaseHelper.ReadRewards(role, ArrayOf(row, "rewards"));
            case CycleRecharge:
                row = CycleRow(config, product.PayId, product.Param)
                      ?? throw new GameplayException("循环充值档位不存在。");
                return RechargePurchaseHelper.ReadRewards(role, ArrayOf(row, "reward"));
            case TokenRecharge:
                return RechargePurchaseHelper.ReadRewards(role, TokenAward(config, product.PayId));
            case PrivilegeCard:
                row = ScanByPayId(config, "RechargePrivilegeConfig", product.PayId);
                return RechargePurchaseHelper.ReadRewards(role, ArrayOf(row, "reward"));
            case EasyGift:
                row = ScanByPayId(config, "EasyGiftConfig", product.PayId);
                return RechargePurchaseHelper.ReadRewards(role, ArrayOf(row, "reward"));
            case BillionRecharge:
                row = ScanByPayId(config, "BillionsRechargeConfig", product.PayId);
                return RechargePurchaseHelper.ReadRewards(role, ArrayOf(row, "rewards"));
            case PrivilegeGift:
                return RechargePurchaseHelper.ReadRewards(role,
                    ArrayOf(PrivilegeRow(config, product.PayId, product.Index), "rewards"));
            case LimitTimePacket:
            case SuperCut:
                row = PacketRow(config, product.Type, product.PayId);
                return RechargePurchaseHelper.ReadRewards(role, ArrayOf(row, "rewards"));
            default:
                throw new GameplayException("该直购业务尚未开放。");
        }
    }

    /// <summary>重生数组读取：奖励数组本身就是 JsonElement 数组，直接交给统一读取。</summary>
    private static JsonElement ArrayOf(JsonElement row, string name)
    {
        if (!row.TryGetProperty(name, out JsonElement array) || array.ValueKind != JsonValueKind.Array)
            throw new GameplayException("礼包奖励配置缺失。");
        return array;
    }

    /// <summary>限时礼包按档位号取行；面板未带参数时回退为按支付编号唯一定位。</summary>
    private static JsonElement ContinuityRow(GameConfig config, int payId, int param)
    {
        if (param <= 0)
            return ScanByPayId(config, "TimeLimitGiftConfig", payId);
        JsonElement row = RechargePurchaseHelper.Row(config, "TimeLimitGiftConfig", param);
        if (RechargePurchaseHelper.Int(row, "payId") != payId)
            throw new GameplayException("限时礼包与支付编号不匹配。");
        return row;
    }

    private static JsonElement? CycleRow(GameConfig config, int payId, int param)
    {
        int groupType = param / 1000000;
        int round = param % 1000000 / 10000;
        int id = param % 10000;
        if (groupType <= 0 || round <= 0 || id <= 0)
            return null;
        JsonElement table = config.Table("CycleRechargeConfig");
        if (!table.TryGetProperty(groupType.ToString(CultureInfo.InvariantCulture), out JsonElement byType) ||
            !byType.TryGetProperty(round.ToString(CultureInfo.InvariantCulture), out JsonElement byRound) ||
            !byRound.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out JsonElement row))
            return null;
        if (RechargePurchaseHelper.Int(row, "payId") != payId)
            throw new GameplayException("循环充值与支付编号不匹配。");
        return row;
    }

    private static int TokenIndex(GameConfig config, int payId, int param)
    {
        TokenAward(config, payId);
        return param;
    }

    private static JsonElement TokenAward(GameConfig config, int payId)
    {
        JsonElement table = config.Table("TokenRechargeAwardConfig");
        string key = payId.ToString(CultureInfo.InvariantCulture);
        foreach (JsonProperty group in table.EnumerateObject())
            if (group.Value.ValueKind == JsonValueKind.Object &&
                group.Value.TryGetProperty(key, out JsonElement entry) &&
                entry.TryGetProperty("award", out JsonElement award) &&
                award.ValueKind == JsonValueKind.Array)
                return award;
        throw new GameplayException("代币充值档位尚未配置奖励。");
    }

    private static int ByPayId(RoleInfo role, GameConfig config, int type, int payId) => type switch
    {
        LimitTimePacket => RechargePurchaseHelper.Int(PacketRow(config, type, payId), "id"),
        SuperCut => RechargePurchaseHelper.Int(PacketRow(config, type, payId), "id"),
        PrivilegeCard => RechargePurchaseHelper.Int(ScanByPayId(config, "RechargePrivilegeConfig", payId), "id"),
        EasyGift => RechargePurchaseHelper.Int(ScanByPayId(config, "EasyGiftConfig", payId), "id"),
        BillionRecharge => RechargePurchaseHelper.Int(ScanByPayId(config, "BillionsRechargeConfig", payId), "index"),
        PrivilegeGift => PrivilegeRound(role, config, payId),
        _ => throw new GameplayException("该直购业务尚未开放。")
    };

    /// <summary>特权礼包(30)按轮次顺序解锁：返回第一个尚未购买的轮次，两轮都买过则拒绝。</summary>
    private static int PrivilegeRound(RoleInfo role, GameConfig config, int payId)
    {
        List<int> rounds = [];
        foreach (JsonProperty property in config.Table("TeQuanGiftConfig").EnumerateObject())
            if (property.Value.ValueKind == JsonValueKind.Object &&
                RechargePurchaseHelper.Int(property.Value, "payId") == payId)
                rounds.Add(RechargePurchaseHelper.Int(property.Value, "round"));
        foreach (int round in rounds.Order())
            if (role.Game.Counters.GetValueOrDefault(
                    $"misc-recharge:{PrivilegeGift}:{payId}:0:{round}") == 0)
                return round;
        throw new GameplayException("特权礼包已全部购买。");
    }

    /// <summary>直购礼包表按行的业务类型核对：type2 走「直通2/3层」，type7 走「超级切割」。</summary>
    private static JsonElement PacketRow(GameConfig config, int type, int payId)
    {
        int want = type == SuperCut ? 1 : 2;
        foreach (JsonProperty property in config.Table("RechargePacketConfig").EnumerateObject())
        {
            JsonElement row = property.Value;
            if (row.ValueKind != JsonValueKind.Object ||
                RechargePurchaseHelper.Int(row, "payId") != payId ||
                RechargePurchaseHelper.Int(row, "type") != want)
                continue;
            return row;
        }
        throw new GameplayException("直购礼包配置不存在。");
    }

    /// <summary>特权礼包按轮次取行：同一个 payId 有两轮，不能总取第一轮。</summary>
    private static JsonElement PrivilegeRow(GameConfig config, int payId, int round)
    {
        foreach (JsonProperty property in config.Table("TeQuanGiftConfig").EnumerateObject())
        {
            JsonElement row = property.Value;
            if (row.ValueKind == JsonValueKind.Object &&
                RechargePurchaseHelper.Int(row, "payId") == payId &&
                RechargePurchaseHelper.Int(row, "round") == round)
                return row;
        }
        throw new GameplayException("特权礼包轮次配置不存在。");
    }

    /// <summary>业务表里是否存在该支付编号的行。</summary>
    private static bool HasPayId(GameConfig config, string table, int payId)
    {
        foreach (JsonProperty property in config.Table(table).EnumerateObject())
            if (property.Value.ValueKind == JsonValueKind.Object &&
                property.Value.TryGetProperty("payId", out JsonElement pay) &&
                pay.ValueKind == JsonValueKind.Number &&
                pay.GetInt32() == payId)
                return true;
        return false;
    }

    /// <summary>按 payId 扫描以小表编号/组号为键的业务表，返回命中的行。</summary>
    private static JsonElement ScanByPayId(GameConfig config, string table, int payId)
    {
        foreach (JsonProperty property in config.Table(table).EnumerateObject())
        {
            JsonElement row = property.Value;
            if (row.ValueKind == JsonValueKind.Object &&
                row.TryGetProperty("payId", out JsonElement pay) &&
                pay.ValueKind == JsonValueKind.Number &&
                pay.GetInt32() == payId)
                return row;
        }
        throw new GameplayException("礼包配置不存在或与支付档不匹配。");
    }
}
