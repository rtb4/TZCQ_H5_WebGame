using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>五行地狱五十层（葵水/青木/离火/厚土/庚金各十层）的原服门槛校验。</summary>
/// <remarks>
/// ScenesConfig[2001xx..2005xx].cond 里 type27 的门槛就是五行之力下限
/// （801庚金/802青木/803癸水/804离火/805厚土），逐族逐层抬高：葵水一层全零，庚金十层到 262000。
/// 五行之力由 WuxingPowerHelper 按已穿戴五行装备的物品说明累加后写入角色属性，
/// 因此这里直接读同一份属性比较，和客户端 type27 判定完全同源，不再用“穿戴件数”近似。
/// cond 并列的 type3“开服30天”不校验：本服开服不足 30 天且新号第 1 天就要能进。
/// </remarks>
internal static class WuxingHellHelper
{
    /// <summary>五行装备的十二个穿戴部位（EquipTypeConfig 227~238，青木之盔…阳极之神甲）。</summary>
    private const int FirstElementSlot = 227, LastElementSlot = 238;

    /// <summary>前 10 层（葵水一族）本地生命上限：原服配置是 34.3 万亿，单人本服打不动。</summary>
    private const decimal FirstFamilyBossHp = 3_000_000m;

    /// <summary>11~30 层（青木/离火）本地生命上限。</summary>
    private const decimal SecondFamilyBossHp = 10_000_000m;

    /// <summary>31~50 层（厚土/庚金）本地生命上限。</summary>
    private const decimal LastFamilyBossHp = 30_000_000m;

    /// <summary>是否五行地狱五十层中的一层；200002 是总览图，不参与层门槛。</summary>
    /// <param name="instance">副本编号。</param>
    /// <returns>属于葵水/青木/离火/厚土/庚金各十层时为真。</returns>
    internal static bool IsMap(int instance) => instance is >= 200101 and <= 200510;

    /// <summary>已穿戴的五行装备件数。</summary>
    /// <param name="role">权威角色。</param>
    /// <returns>227~238 十二个部位上的装备数量。</returns>
    internal static int WornPieces(RoleInfo role) => WuxingPowerHelper.WornPieces(role);

    /// <summary>该层推进序号：葵水一层=1 … 庚金十层=50。</summary>
    /// <param name="instance">副本编号。</param>
    /// <returns>1~50。</returns>
    internal static int Order(int instance)
    {
        int family = instance / 100 % 10;      // 200101→1(葵水) … 200501→5(庚金)
        int layer = instance % 100;            // 1~10
        return Math.Clamp((family - 1) * 10 + layer, 1, 50);
    }

    /// <summary>该层的本地 BOSS 生命上限：按推进序号分三档，避免单人砍 34 万亿。</summary>
    /// <param name="instance">副本编号。</param>
    /// <returns>生命上限。</returns>
    internal static decimal BossHpCap(int instance)
    {
        int order = Order(instance);
        if (order <= 10) return FirstFamilyBossHp;
        return order <= 30 ? SecondFamilyBossHp : LastFamilyBossHp;
    }

    /// <summary>读取该层 type27 门槛里的五行之力下限。</summary>
    /// <param name="config">固定客户端配置。</param><param name="instance">副本编号。</param>
    /// <returns>下标 801~805 的下限；配置缺失时全零。</returns>
    internal static Dictionary<int, double> Thresholds(GameConfig config, int instance)
    {
        Dictionary<int, double> limits = [];
        if (!config.TryEntry("ScenesConfig", instance,
                out JsonElement scene) ||
            !scene.TryGetProperty("cond", out JsonElement conditions) ||
            conditions.ValueKind != JsonValueKind.Array)
            return limits;
        // ScenesConfig 的 cond 是“条件组数组”，标准形态是 [[条件,条件],…]：
        // 2001xx 每层只有一组 [[type27 五行之力, type3 开服30天]]。
        // 这里逐组展开，组内条件同时也要兼容直接是条件的单一形态，避免把数组当对象读。
        foreach (JsonElement group in conditions.EnumerateArray())
        {
            JsonElement[] entries = group.ValueKind == JsonValueKind.Array
                ? [.. group.EnumerateArray()] : [group];
            foreach (JsonElement condition in entries)
            {
                if (condition.ValueKind != JsonValueKind.Object) continue;
                if (!condition.TryGetProperty("type", out JsonElement type) ||
                    type.ValueKind != JsonValueKind.Number || type.GetInt32() != 27)
                    continue;
                if (!condition.TryGetProperty("limit", out JsonElement rows) ||
                    rows.ValueKind != JsonValueKind.Array)
                    continue;
                foreach (JsonElement row in rows.EnumerateArray())
                {
                    if (row.ValueKind != JsonValueKind.Object ||
                        !row.TryGetProperty("id", out JsonElement id) ||
                        id.ValueKind != JsonValueKind.Number) continue;
                    int attribute = id.GetInt32();
                    if (attribute is < WuxingPowerHelper.FirstElement or > WuxingPowerHelper.LastElement) continue;
                    if (!row.TryGetProperty("value", out JsonElement value) ||
                        value.ValueKind != JsonValueKind.Number) continue;
                    limits[attribute] = Math.Max(limits.GetValueOrDefault(attribute), value.GetDouble());
                }
            }
        }
        return limits;
    }

    /// <summary>校验该层门槛：五行之力必须达到 type27 下限。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="map">目标层场景。</param>
    /// <exception cref="GameplayException">五行之力不足。</exception>
    internal static void ValidateEntry(RoleInfo role, GameConfig config, SceneInfo map)
    {
        Dictionary<int, double> limits = Thresholds(config, map.InstanceId);
        if (limits.Count == 0)
            return;
        double[] power = WuxingPowerHelper.Power(role, config);
        List<string> missing = [];
        foreach ((int attribute, double required) in limits.OrderBy(pair => pair.Key))
        {
            if (required <= 0) continue;
            double current = power[attribute - WuxingPowerHelper.FirstElement];
            if (current >= required) continue;
            missing.Add($"{ElementName(attribute)} {Math.Floor(current):0}/{Math.Floor(required):0}");
        }
        string name = map.Definition.TryGetProperty("sceneName", out JsonElement title)
            ? title.GetString() ?? "" : "";
        UIMessage.SendLogger($"五行地狱入口校验：角色{role.ActorId} 场景{map.InstanceId}「{name}」" +
            $"需求 {string.Join("/", limits.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}≥{pair.Value:0}"))}" +
            $" 当前 {string.Join("/", power.Select(value => $"{value:0}"))}" +
            (missing.Count == 0 ? " 通过。" : $" 拒绝：{string.Join("、", missing)}。"));
        if (missing.Count == 0)
            return;
        throw new GameplayException(
            $"进入「{name}」需要五行之力达标（{string.Join("、", missing)}），可在装备面板穿戴五行装备提升。");
    }

    /// <summary>五行之力的中文名，取 AttrPowerConfig 的原服名。</summary>
    /// <param name="attribute">801~805。</param>
    /// <returns>如“庚金之力”。</returns>
    private static string ElementName(int attribute) => attribute switch
    {
        801 => "庚金之力",
        802 => "青木之力",
        803 => "癸水之力",
        804 => "离火之力",
        _ => "厚土之力"
    };
}
