using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 剑魂礼包：客户端 SilenceSoulGiftWin 读取 MiscConfig.silenceSoulGiftType(66)，
/// 使用 AddUpConfig[66] 的 payId 走 addUpRecharge(type12, param=66*10000+阶) 购买。
/// 服务端此前没有 type66/12 的任何处理，导致界面查不到礼包状态、购买检查被拒绝。
/// </summary>
internal static class SwordSoulGiftHelper
{
    /// <summary>剑魂礼包在 AddUpConfig 中的业务类型。</summary>
    public const int GiftType = 66;

    private const string KeyPrefix = "addup-sword:66:";

    private static string Key(int index) => KeyPrefix + index.ToString(CultureInfo.InvariantCulture);

    /// <summary>识别 addUpRecharge 中的剑魂礼包商品；固定九阶对应 213301-213309。</summary>
    public static bool IsProduct(int type, int param) =>
        type == 12 && param / 10000 == GiftType && param % 10000 is >= 1 and <= 9;

    /// <summary>从原生param中取礼包阶数（一基）。</summary>
    public static int Index(int param) => param % 10000;

    /// <summary>读取准确档位配置，未知阶数不降级为默认商品。</summary>
    private static JsonElement Row(GameConfig config, int index)
    {
        JsonElement group = config.Table("AddUpConfig");
        if (!group.TryGetProperty(GiftType.ToString(CultureInfo.InvariantCulture), out JsonElement gifts) ||
            !gifts.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            RechargePurchaseHelper.Int(row, "type") != GiftType)
            throw new GameplayException("剑魂礼包档位不存在。");
        return row;
    }

    /// <summary>购买前重新核对大陆门槛、前置阶数与重复购买；不修改角色。</summary>
    public static void Validate(RoleInfo role, GameConfig config, int index)
    {
        JsonElement row = Row(config, index);
        if (role.Game.Counters.GetValueOrDefault(Key(index)) != 0)
            throw new GameplayException("该阶剑魂礼包已购买。");
        if (row.TryGetProperty("properyLimit", out JsonElement limits))
        {
            try { BagHelper.CheckPropertyConditions(role, limits, config); }
            catch (GameplayException)
            {
                throw new GameplayException("尚未到达该阶剑魂礼包所需大陆。");
            }
        }
        if (!row.TryGetProperty("preLimit", out JsonElement pre) || pre.ValueKind != JsonValueKind.Array)
            return;
        foreach (JsonElement pair in pre.EnumerateArray())
        {
            if (pair.ValueKind != JsonValueKind.Array || pair.GetArrayLength() != 2 ||
                pair[0].GetInt32() != GiftType)
                throw new InvalidDataException("剑魂礼包前置条件配置无效。");
            int previous = pair[1].GetInt32();
            if (previous is < 1 or > 9 || role.Game.Counters.GetValueOrDefault(Key(previous)) == 0)
                throw new GameplayException("请先购买前一阶剑魂礼包。");
        }
    }

    /// <summary>在同一候选内核对资格、发放全部档位奖励并记下购买事实。</summary>
    public static void Buy(RoleInfo role, GameConfig config, int index)
    {
        Validate(role, config, index);
        JsonElement row = Row(config, index);
        if (!row.TryGetProperty("multiReward", out JsonElement groups) ||
            groups.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("剑魂礼包缺少奖励配置。");
        List<RewardInfo> rewards = [];
        foreach (JsonProperty group in groups.EnumerateObject())
        {
            if (group.Value.ValueKind != JsonValueKind.Array)
                continue;
            // ReadRewards沿用原生职业/性别过滤；marker("bide"必得)只是展示标记。
            foreach (RewardInfo reward in RechargePurchaseHelper.ReadRewards(role, group.Value))
            {
                // 配置的type0里既有真货币(如33灵符)，也有按物品发放的灵果(300201+)，按实物入包。
                if (reward.Type == 0 && reward.Id > 0 &&
                    !config.TryEntry("MoneyConfig", reward.Id, out _) &&
                    config.TryEntry("ItemConfig", reward.Id, out _))
                    rewards.Add(new RewardInfo(1, reward.Id, reward.Count));
                else
                    rewards.Add(reward);
            }
        }
        if (rewards.Count == 0)
            throw new InvalidDataException("剑魂礼包奖励为空。");
        RewardHelper.Apply(role, config, rewards);
        role.Game.Counters[Key(index)] = 1;
    }

    /// <summary>枚举客户端 27/40 需要的权威购买状态。</summary>
    public static IEnumerable<(int Index, bool Bought)> State(RoleInfo role, GameConfig config)
    {
        if (!config.TryEntry("AddUpConfig", GiftType, out JsonElement gifts))
            yield break;
        foreach (JsonProperty property in gifts.EnumerateObject())
        {
            if (!int.TryParse(property.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int index))
                continue;
            yield return (index, role.Game.Counters.GetValueOrDefault(Key(index)) != 0);
        }
    }
}
