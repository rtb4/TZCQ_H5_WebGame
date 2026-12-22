using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>混沌之地（五行法阵 · 庚金/青木/癸水/离火/厚土/太阴/极阳七境，各五层）的原服门槛与摆怪规则。</summary>
/// <remarks>
/// 五行·圣魂石(10010)与五行·混沌石(10011)在配置里只出现在这套图（201101~201705）的混沌鬼王
/// 3506xx~3512xx 的 award 中，五行地狱 2001xx 的鬼王奖励里没有。原服入口是 CommonNpcConfig[205..211]
/// 的“混沌之地”房间（BOSS 提醒面板 fIds 已列 205~211）。
/// ScenesConfig[201xxx].cond 是 [[type27 属性下限, type3 开服100天]]：
/// 一/二层只有 type3；三层往上用 103/106/107（对炽炎法师增伤、受寒冰法师减伤、对亡灵术士增伤）
/// 与 485/486（太阴之力、极阳之力）。type3 与本服开服天数冲突（本服第 2 天），这里与五行地狱同一口径
/// 不校验开服天数，其余门槛按角色真实属性比较。
/// </remarks>
internal static class ChaosLandHelper
{
    /// <summary>庚金境一层；七境 × 五层连续编号，最后一层是极阳五层 201705。</summary>
    private const int FirstInstance = 201101, LastInstance = 201705;

    /// <summary>混沌之地前三境（庚金/青木/癸水）本地生命上限：模板是 24 万亿级，单人本服打不动。</summary>
    private const decimal LowTierBossHp = 50_000_000m;

    /// <summary>第四到第五境（离火/厚土）本地生命上限。</summary>
    private const decimal MidTierBossHp = 100_000_000m;

    /// <summary>最后两境（太阴/极阳）本地生命上限。</summary>
    private const decimal HighTierBossHp = 200_000_000m;

    /// <summary>该副本是否属于混沌之地七境五层。</summary>
    /// <param name="instance">副本编号。</param>
    /// <returns>201101~201705 范围内且层号 1~5 时为真。</returns>
    internal static bool IsMap(int instance) =>
        instance is >= FirstInstance and <= LastInstance && instance % 100 is >= 1 and <= 5;

    /// <summary>境序号：庚金=1 … 极阳=7。</summary>
    /// <param name="instance">副本编号。</param>
    /// <returns>1~7。</returns>
    internal static int Family(int instance) => Math.Clamp(instance / 100 % 10 - 1, 1, 7);

    /// <summary>层号：一层=1 … 五层=5。</summary>
    /// <param name="instance">副本编号。</param>
    /// <returns>1~5。</returns>
    internal static int Layer(int instance) => Math.Clamp(instance % 100, 1, 5);

    /// <summary>推进序号：庚金一层=1 … 极阳五层=35。</summary>
    /// <param name="instance">副本编号。</param>
    /// <returns>1~35。</returns>
    internal static int Order(int instance) => (Family(instance) - 1) * 5 + Layer(instance);

    /// <summary>该层本地 BOSS 生命上限。</summary>
    /// <param name="instance">副本编号。</param>
    /// <returns>5000 万 / 1 亿 / 2 亿三档。</returns>
    internal static decimal BossHpCap(int instance)
    {
        int order = Order(instance);
        if (order <= 15) return LowTierBossHp;
        return order <= 25 ? MidTierBossHp : HighTierBossHp;
    }

    /// <summary>读取该层混沌鬼王的模板编号（CommonNpcFbConfig[205..211][层].bossId 第一项）。</summary>
    /// <param name="config">固定客户端配置。</param><param name="instance">副本编号。</param>
    /// <returns>BOSS 模板号；配置缺失时为 0。</returns>
    internal static int BossId(GameConfig config, int instance)
    {
        int npc = 204 + Family(instance);
        if (!config.TryEntry("CommonNpcFbConfig", npc, out JsonElement rooms) ||
            !rooms.TryGetProperty(Layer(instance).ToString(CultureInfo.InvariantCulture), out JsonElement room) ||
            !room.TryGetProperty("bossId", out JsonElement bosses) ||
            bosses.ValueKind != JsonValueKind.Array || bosses.GetArrayLength() == 0 ||
            !bosses[0].TryInt32(out int boss))
            return 0;
        return boss;
    }

    /// <summary>读取该层 type27 的属性下限（103/104/105/106/107/485/486）。</summary>
    /// <param name="config">固定客户端配置。</param><param name="instance">副本编号。</param>
    /// <returns>属性编号到下限的映射；配置缺失时为空。</returns>
    internal static Dictionary<int, double> Thresholds(GameConfig config, int instance)
    {
        Dictionary<int, double> limits = [];
        if (!config.TryEntry("ScenesConfig", instance, out JsonElement scene) ||
            !scene.TryGetProperty("cond", out JsonElement conditions) ||
            conditions.ValueKind != JsonValueKind.Array)
            return limits;
        // cond 是条件组数组 [[条件,…]]，组内条件 AND；逐组展开，兼容直接是条件的写法。
        foreach (JsonElement group in conditions.EnumerateArray())
        {
            JsonElement[] entries = group.ValueKind == JsonValueKind.Array
                ? [.. group.EnumerateArray()] : [group];
            foreach (JsonElement condition in entries)
            {
                if (condition.ValueKind != JsonValueKind.Object ||
                    !condition.TryGetProperty("type", out JsonElement type) ||
                    type.ValueKind != JsonValueKind.Number || type.GetInt32() != 27 ||
                    !condition.TryGetProperty("limit", out JsonElement rows) ||
                    rows.ValueKind != JsonValueKind.Array)
                    continue;
                foreach (JsonElement row in rows.EnumerateArray())
                {
                    if (row.ValueKind != JsonValueKind.Object ||
                        !row.TryGetProperty("id", out JsonElement id) ||
                        id.ValueKind != JsonValueKind.Number ||
                        !row.TryGetProperty("value", out JsonElement value) ||
                        value.ValueKind != JsonValueKind.Number)
                        continue;
                    int attribute = id.GetInt32();
                    limits[attribute] = Math.Max(limits.GetValueOrDefault(attribute), value.GetDouble());
                }
            }
        }
        return limits;
    }

    /// <summary>校验该层门槛：属性下限必须真实达成（开服天数条件除外）。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="map">目标层场景。</param>
    /// <exception cref="GameplayException">属性不足。</exception>
    internal static void ValidateEntry(RoleInfo role, GameConfig config, SceneInfo map)
    {
        Dictionary<int, double> limits = Thresholds(config, map.InstanceId);
        if (limits.Count == 0)
            return;
        List<string> missing = [];
        foreach ((int attribute, double required) in limits.OrderBy(pair => pair.Key))
        {
            if (required <= 0) continue;
            double current = role.Game.Attributes.GetValueOrDefault(attribute);
            if (current >= required) continue;
            missing.Add($"{Name(attribute)} {Math.Floor(current):0}/{Math.Floor(required):0}");
        }
        string name = map.Definition.TryGetProperty("sceneName", out JsonElement title)
            ? title.GetString() ?? "" : "";
        UIMessage.SendLogger($"混沌之地入口校验：角色{role.ActorId} 场景{map.InstanceId}「{name}」" +
            $"需求 {string.Join("/", limits.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}≥{pair.Value:0}"))}" +
            (missing.Count == 0 ? " 通过。" : $" 拒绝：{string.Join("、", missing)}。"));
        if (missing.Count == 0)
            return;
        throw new GameplayException(
            $"进入「{name}」需要属性达标（{string.Join("、", missing)}），可在五行装备与法器上提升。");
    }

    /// <summary>属性编号的原服中文名（AttrPowerConfig 通用组里 485/486 未收录，按混沌之地说明文字命名）。</summary>
    /// <param name="attribute">属性编号。</param>
    /// <returns>如“太阴之力”或“属性 485”。</returns>
    private static string Name(int attribute) => attribute switch
    {
        485 => "太阴之力",
        486 => "极阳之力",
        103 => "对炽炎法师增伤",
        104 => "受炽炎法师减伤",
        105 => "对寒冰法师增伤",
        106 => "受寒冰法师减伤",
        107 => "对亡灵术士增伤",
        _ => $"属性 {attribute}"
    };
}
