using System.Globalization;
using System.Text.Json;
using WebGame.Server.RechargePurchaseProtocol;

namespace WebGame.Server;

/// <summary>
/// 特权礼包（PrivilegeGift）系统：
/// - 协议 S27/100 s2cTeQuanGiftInfo{required int32 round=1; repeated teQuanGiftProto teQuanRewards=2; required int32 isBuy=3}；
/// - 客户端 PrivilegeGiftSys.postUpdateInfo 消费 round/isBuy/teQuanRewards；PrivilegeGiftRule.checkShowIcon 条件为 round&gt;0 &amp;&amp; !isBuy；
///   PrivilegeGiftPanel 按 TeQuanGiftConfig[round] 展示奖励并通过 Recharge.showReCharge(payId, RechargeType.PrivilegeGift=30) 购买；
/// - 配置 TeQuanGiftConfig 两轮礼包（round 1 showAttrType=235、round 2 showAttrType=297，payId=202、RechargeListConfig[202].rmb=98）；
/// - 系统号 SystemType.PrivilegeGift=772，OpenSystemConfig[772].openday=29（本地按个人开服日开放）。
/// teQuanRewards 的 activeRewards 是减耗类特权属性累计返还账本（AttrPowerConfig[2][type].reduceItem）；
/// 235/297 的 specAttr[0].type=67 在 AttrPowerConfig[2][67] 无 reduceItem，客户端 getPrivilegeStr 本就返回空，
/// 因此本地不伪造 teQuanRewards 数值，保持空数组。
/// </summary>
internal static class PrivilegeGiftHelper
{
    /// <summary>客户端 SystemType.PrivilegeGift 编号（OpenSystemConfig[772] 特权礼包）。</summary>
    public const int SystemId = 772;

    /// <summary>客户端 RechargeType.PrivilegeGift 枚举值，用于特权礼包直购。</summary>
    public const int RechargeType = 30;

    /// <summary>服务端下发的 s2cTeQuanGiftInfo 消息号（27/100）。</summary>
    public const int Message = 100;

    /// <summary>协议与消费入口说明，供状态诊断展示。</summary>
    public const string Protocol =
        "模块 887750/913267：S27/100(s2cTeQuanGiftInfo){round,teQuanRewards,isBuy}；充值 C27/110+C3/19 type=30；PrivilegeGiftSys/PrivilegeGiftRule/PrivilegeGiftPanel";

    private static readonly HashSet<string> AllowedFields = new(StringComparer.Ordinal)
    {
        "showAttrType", "payId", "round", "contentImg", "rewards"
    };

    private static readonly HashSet<string> AllowedRewardFields = new(StringComparer.Ordinal)
    {
        "id", "type", "count"
    };

    /// <summary>单轮特权礼包的已核对配置事实。</summary>
    internal sealed record GiftRound(int Round, int ShowAttrType, int PayId, long Rmb, JsonElement Rewards);

    /// <summary>当前角色在 S27/100 中应展示的轮次、是否已购完与已购轮次集合。</summary>
    internal sealed record GiftSnapshot(int Round, bool IsBuy, int[] PurchasedRounds);

    /// <summary>读取 OpenSystemConfig[772].openday；配置缺失或无效时返回 -1（保持关闭）。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>开放所需个人开服日；配置无效为 -1。</returns>
    public static int OpenDay(GameConfig config)
    {
        if (!config.Table("OpenSystemConfig").TryGetProperty(
                SystemId.ToString(CultureInfo.InvariantCulture), out JsonElement entry) ||
            !entry.TryGetProperty("openday", out JsonElement day) ||
            day.ValueKind != JsonValueKind.Number || !day.TryGetInt32(out int value) || value < 0)
            return -1;
        return value;
    }

    /// <summary>特权礼包按角色个人开服日开放，同时要求 772 已经由 GameplaySystemHelper 写入 OpenSystems。</summary>
    /// <param name="role">角色或候选。</param>
    /// <param name="config">固定配置。</param>
    /// <returns>可购买与展示礼包时为真。</returns>
    public static bool IsOpen(RoleInfo role, GameConfig config)
    {
        int openDay = OpenDay(config);
        return openDay >= 0 && role.PersonalOpenDay >= openDay &&
            role.Game.OpenSystems.Contains(SystemId);
    }

    /// <summary>
    /// 严格解析 TeQuanGiftConfig：轮次键与 round 字段一致、连续 1..N；payId 存在于 RechargeListConfig 且 rmb&gt;0；
    /// showAttrType 存在于 TeQuanConfig；rewards 非空且仅 type(0/1)/id&gt;0/count&gt;0；未知字段直接阻塞。
    /// </summary>
    /// <param name="config">固定配置。</param>
    /// <returns>按 round 升序的礼包轮次。</returns>
    /// <exception cref="InvalidDataException">配置缺失或含未确认字段。</exception>
    public static List<GiftRound> ParseRounds(GameConfig config)
    {
        JsonElement table = config.Table("TeQuanGiftConfig");
        if (table.ValueKind != JsonValueKind.Object || !table.EnumerateObject().Any())
            throw new InvalidDataException("特权礼包配置 TeQuanGiftConfig 缺失或为空。");
        List<GiftRound> rounds = [];
        foreach (JsonProperty field in table.EnumerateObject())
        {
            if (!int.TryParse(field.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int key) ||
                key <= 0 || field.Value.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("特权礼包配置 round 键或条目无效。");
            JsonElement row = field.Value;
            foreach (JsonProperty value in row.EnumerateObject())
                if (!AllowedFields.Contains(value.Name))
                    throw new InvalidDataException($"特权礼包配置含未核对字段 {value.Name}。");
            int round = Int(row, "round");
            if (round != key)
                throw new InvalidDataException("特权礼包配置 round 字段与键不一致。");
            int showAttrType = Int(row, "showAttrType");
            if (showAttrType <= 0 ||
                !config.Table("TeQuanConfig").TryGetProperty(
                    showAttrType.ToString(CultureInfo.InvariantCulture), out _))
                throw new InvalidDataException("特权礼包关联特权 showAttrType 不存在于 TeQuanConfig。");
            int payId = Int(row, "payId");
            if (payId <= 0 ||
                !config.Table("RechargeListConfig").TryGetProperty(
                    payId.ToString(CultureInfo.InvariantCulture), out JsonElement price) ||
                !price.TryGetProperty("rmb", out JsonElement rmbElement) ||
                rmbElement.ValueKind != JsonValueKind.Number || rmbElement.GetInt64() <= 0)
                throw new InvalidDataException("特权礼包支付编号 payId 不存在于 RechargeListConfig 或价格无效。");
            if (!row.TryGetProperty("rewards", out JsonElement rewards) ||
                rewards.ValueKind != JsonValueKind.Array || rewards.GetArrayLength() == 0)
                throw new InvalidDataException("特权礼包奖励配置缺失或为空。");
            foreach (JsonElement reward in rewards.EnumerateArray())
            {
                if (reward.ValueKind != JsonValueKind.Object ||
                    reward.EnumerateObject().Any(value => !AllowedRewardFields.Contains(value.Name)) ||
                    Int(reward, "type") is not (0 or 1) || Int(reward, "id") <= 0 || Int(reward, "count") <= 0)
                    throw new InvalidDataException("特权礼包奖励字段或数值无效。");
            }
            rounds.Add(new GiftRound(key, showAttrType, payId, rmbElement.GetInt64(), rewards.Clone()));
        }
        rounds.Sort((left, right) => left.Round.CompareTo(right.Round));
        for (int index = 0; index < rounds.Count; index++)
            if (rounds[index].Round != index + 1)
                throw new InvalidDataException("特权礼包轮次必须从 1 开始连续编号。");
        return rounds;
    }

    /// <summary>
    /// 计算当前应下发的 S27/100 状态：未开放时 round=0/isBuy=0；否则取第一个未购轮次（isBuy=0），
    /// 全部轮次已购后保留最后一轮并置 isBuy=1（客户端图标条件 round&gt;0&amp;&amp;!isBuy 不再显示）。
    /// </summary>
    /// <param name="role">角色或候选。</param>
    /// <param name="config">固定配置。</param>
    /// <returns>轮次、购买状态与已购轮次快照。</returns>
    public static GiftSnapshot Read(RoleInfo role, GameConfig config)
    {
        int[] purchased = role.Game.Recharge.PrivilegeGiftRounds.Order().ToArray();
        if (!IsOpen(role, config))
            return new GiftSnapshot(0, false, purchased);
        List<GiftRound> rounds = ParseRounds(config);
        foreach (GiftRound gift in rounds)
            if (!role.Game.Recharge.PrivilegeGiftRounds.Contains(gift.Round))
                return new GiftSnapshot(gift.Round, false, purchased);
        return new GiftSnapshot(rounds[^1].Round, true, purchased);
    }

    /// <summary>构造原生 protobuf S27/100 消息；teQuanRewards 保持空数组，不伪造减耗累计返还数值。</summary>
    /// <param name="role">角色或候选。</param>
    /// <param name="config">固定配置。</param>
    /// <returns>可序列化的 s2cTeQuanGiftInfo 响应。</returns>
    public static TeQuanGiftInfoResponse BuildResponse(RoleInfo role, GameConfig config)
    {
        GiftSnapshot snapshot = Read(role, config);
        // required round 必须赋值，即使为 0 也会随 HasRound 写出字段 1，客户端 decode 不会因缺少 required 报错。
        return new TeQuanGiftInfoResponse { Round = snapshot.Round, IsBuy = snapshot.IsBuy ? 1 : 0 };
    }

    /// <summary>购买前校验：已开放、存在未购轮次且 payId 与当前轮次一致；不修改角色。</summary>
    /// <param name="role">角色或候选。</param>
    /// <param name="config">固定配置。</param>
    /// <param name="payId">客户端请求的支付编号。</param>
    /// <returns>当前可购买轮次。</returns>
    public static GiftRound ValidatePurchase(RoleInfo role, GameConfig config, int payId)
    {
        if (!IsOpen(role, config))
            throw new GameplayException("特权礼包尚未开放。");
        List<GiftRound> rounds = ParseRounds(config);
        GiftRound? next = rounds.FirstOrDefault(gift =>
            !role.Game.Recharge.PrivilegeGiftRounds.Contains(gift.Round));
        if (next is null)
            throw new GameplayException("特权礼包已全部购买，无需重复购买。");
        if (next.PayId != payId)
            throw new GameplayException("特权礼包支付编号与当前轮次不匹配。");
        return next;
    }

    /// <summary>在同一候选内发放当前轮次奖励并记录已购轮次，真充累计由外层统一 AddPurchaseReal。</summary>
    /// <param name="role">独立候选角色。</param>
    /// <param name="config">固定配置。</param>
    /// <param name="payId">通过校验的支付编号。</param>
    public static void Purchase(RoleInfo role, GameConfig config, int payId)
    {
        GiftRound next = ValidatePurchase(role, config, payId);
        RewardHelper.Apply(role, config, RechargePurchaseHelper.ReadRewards(role, next.Rewards));
        if (!role.Game.Recharge.PrivilegeGiftRounds.Add(next.Round))
            throw new GameplayException("特权礼包已全部购买，无需重复购买。");
    }

    /// <summary>存档加载与保存时校验已购轮次均在配置中存在。</summary>
    /// <param name="role">角色存档。</param>
    /// <param name="config">固定配置。</param>
    /// <exception cref="InvalidDataException">已购轮次与配置不一致。</exception>
    public static void Validate(RoleInfo role, GameConfig config)
    {
        List<GiftRound> rounds = ParseRounds(config);
        foreach (int round in role.Game.Recharge.PrivilegeGiftRounds)
            if (round <= 0 || !rounds.Any(gift => gift.Round == round))
                throw new InvalidDataException("角色特权礼包已购轮次不在 TeQuanGiftConfig 中。");
    }

    /// <summary>只读诊断：开放日、轮次配置与协议说明，不接受任何写操作。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>可序列化为 /api/privilege-gift/status 的对象。</returns>
    public static object Status(GameConfig config)
    {
        try
        {
            List<GiftRound> rounds = ParseRounds(config);
            return new
            {
                implemented = true,
                valid = true,
                systemId = SystemId,
                openDay = OpenDay(config),
                rechargeType = RechargeType,
                message = "27/100",
                roundCount = rounds.Count,
                rounds = rounds.Select(gift => new
                {
                    round = gift.Round,
                    showAttrType = gift.ShowAttrType,
                    payId = gift.PayId,
                    rmb = gift.Rmb,
                    rewardCount = gift.Rewards.GetArrayLength()
                }).ToArray(),
                protobuf = "s2cTeQuanGiftInfo{required int32 round=1; repeated teQuanGiftProto teQuanRewards=2; required int32 isBuy=3}",
                roundRule = "未开放 round=0/isBuy=0；开放后取第一个未购轮次；全部已购保留最后一轮 isBuy=1；客户端图标条件 round>0&&!isBuy",
                clients = new[]
                {
                    "PrivilegeGiftSys.postUpdateInfo(round/teQuanRewards/isBuy)",
                    "PrivilegeGiftRule.checkShowIcon(round>0&&!isBuy)",
                    "PrivilegeGiftPanel.updateView(TeQuanGiftConfig[round].rewards/payId)",
                    "PrivilegeGiftPanel.onBuy(Recharge.showReCharge(payId, RechargeType.PrivilegeGift=30))"
                },
                teQuanRewards = new
                {
                    implemented = false,
                    rule = "activeRewards 为减耗特权属性累计返还账本；TeQuanConfig[235/297].specAttr[0].type=67 在 AttrPowerConfig[2][67] 无 reduceItem，客户端 getPrivilegeStr 返回空，本地保持空数组不伪造",
                    pending = "待减耗累计消耗账本系统对齐后接入"
                },
                protocol = Protocol
            };
        }
        catch (Exception ex) when (ex is InvalidDataException or GameplayException)
        {
            return new
            {
                implemented = true,
                valid = false,
                systemId = SystemId,
                openDay = OpenDay(config),
                rechargeType = RechargeType,
                error = ex.Message,
                protocol = Protocol
            };
        }
    }

    /// <summary>读取可选整数，缺席返回零。</summary>
    /// <param name="row">配置对象。</param>
    /// <param name="name">字段名。</param>
    /// <returns>整数或零。</returns>
    private static int Int(JsonElement row, string name) =>
        row.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out int result) ? result : 0;
}
