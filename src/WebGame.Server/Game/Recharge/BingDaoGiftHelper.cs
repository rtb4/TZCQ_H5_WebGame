using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 风云兵道「兵道觉醒」礼包：RechargePullConf[364] 把四档兵道之灵登记为
/// addUpRecharge(type12, param=53*10000+档)，产品数据在 AddUpConfig[53][1..4]。
/// 服务端此前没有 type12/53 的处理，客户端查询 27/40 拿不到购买态、购买检查直接
/// 被拒绝，表现为“兵道觉醒礼包无法购买”。
/// </summary>
internal static class BingDaoGiftHelper
{
    /// <summary>兵道之灵在 AddUpConfig 中的业务类型。</summary>
    public const int GiftType = 53;

    /// <summary>风/林/火/山四档。</summary>
    public const int MinimumIndex = 1;
    public const int MaximumIndex = 4;

    private const string KeyPrefix = "addup-bingdao:53:";

    private static string Key(int index) => KeyPrefix + index.ToString(CultureInfo.InvariantCulture);

    /// <summary>识别 addUpRecharge 中的兵道之灵商品；四档固定 530001-530004。</summary>
    /// <param name="type">客户端充值类型。</param><param name="param">客户端业务参数。</param>
    /// <returns>属于本礼包时为true。</returns>
    public static bool IsProduct(int type, int param) =>
        type == 12 && param / 10000 == GiftType && param % 10000 is >= MinimumIndex and <= MaximumIndex;

    /// <summary>从原生param中取档位（一基）。</summary>
    /// <param name="param">客户端业务参数。</param><returns>1至4的档位。</returns>
    public static int Index(int param) => param % 10000;

    /// <summary>读取准确档位配置，未知档位不降级为默认商品。</summary>
    /// <param name="config">固定配置。</param><param name="index">档位。</param>
    /// <returns>AddUpConfig[53][index]节点。</returns>
    private static JsonElement Row(GameConfig config, int index)
    {
        JsonElement group = config.Table("AddUpConfig");
        if (!group.TryGetProperty(GiftType.ToString(CultureInfo.InvariantCulture), out JsonElement gifts) ||
            !gifts.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            RechargePurchaseHelper.Int(row, "type") != GiftType)
            throw new GameplayException("兵道觉醒礼包档位不存在。");
        return row;
    }

    /// <summary>购买前核对重复购买与大陆门槛；同一档只发一次，四档互相独立。</summary>
    /// <param name="role">权威角色或独立候选。</param><param name="config">固定配置。</param>
    /// <param name="index">档位。</param>
    public static void Validate(RoleInfo role, GameConfig config, int index)
    {
        JsonElement row = Row(config, index);
        if (role.Game.Counters.GetValueOrDefault(Key(index)) != 0)
            throw new GameplayException("该档兵道觉醒礼包已购买。");
        if (!row.TryGetProperty("properyLimit", out JsonElement limits))
            return;
        try { BagHelper.CheckPropertyConditions(role, limits, config); }
        catch (GameplayException)
        {
            throw new GameplayException("尚未到达该档兵道觉醒礼包所需大陆。");
        }
    }

    /// <summary>在同一候选内重新核对资格、发放本档奖励并记下购买事实。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param><param name="index">档位。</param>
    public static void Buy(RoleInfo role, GameConfig config, int index)
    {
        Validate(role, config, index);
        JsonElement row = Row(config, index);
        if (!row.TryGetProperty("reward", out JsonElement rewards) ||
            rewards.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("兵道觉醒礼包缺少奖励配置。");
        List<RewardInfo> granted = RechargePurchaseHelper.ReadRewards(role, rewards).ToList();
        if (granted.Count == 0)
            throw new InvalidDataException("兵道觉醒礼包奖励为空。");
        RewardHelper.Apply(role, config, granted);
        role.Game.Counters[Key(index)] = 1;
    }

    /// <summary>枚举 27/40 需要的权威购买状态。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <returns>档位与是否已购买。</returns>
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
