using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 十二大陆之后BOSS挑战图的刷新口径：修罗龙渊(31801~31804)、阴阳龙庭(52013~52017)、
/// 淬神龙城(61001~61004)、镇狱龙殿(40001~40002)、创世域(70001~70016)、灭界域(70017~70036)。
/// </summary>
/// <remarks>
/// 原服的每图BOSS数量只写在各自的玩法表里，不是 ScenesAreaConfig 的场景刷怪点：
/// <list type="bullet">
/// <item>修罗龙渊 StunRingFbConfig.bossIds、淬神龙城 DivineForgeFbConfig.monsterIds、
/// 镇狱龙殿 HellDivineFbConfig.monsterIds 都写成 4 条，表示同图 4 只BOSS，但不带坐标；</item>
/// <item>阴阳龙庭 FairylandFbConfig 只给通关奖励与 relive(分钟)，BOSS 模板在 InstanceConfig.minMapShowIds，
/// 每层三只；</item>
/// <item>创世域/灭界域 CreateAndDestroyWorldFbConfig[大陆][副本][怪物].monId，每图一只。</item>
/// </list>
/// 旧实现只按 minMapShowIds 每模板补一只、统一 60 秒复活，于是修罗/淬神/镇狱每图只有 1 只（面板写4只），
/// 复活 1 分钟，S1/155 数量查询又对非火龙副本回空包，面板「存活 x/4」恒为 0。
/// 这里把「数量、复活秒数」集中成一份口径，供补种与 S1/155 查询共用。
/// 天穹龙阙 31701~31716 不在此列：它由 DragonDungeonHelper 直接读 DragonGateConfig.bossPos
/// 的官方坐标与 300 秒复活，本来就已正确。
/// </remarks>
internal static class HighlandBossFamilyHelper
{
    /// <summary>单只BOSS的刷新规格。</summary>
    /// <param name="MonsterId">怪物模板编号。</param>
    /// <param name="Index">面板上的顺序（一基）；0 表示按数组顺序。</param>
    internal readonly record struct FamilyBoss(int MonsterId, int Index);

    /// <summary>判断副本号是否属于本六族BOSS挑战图。</summary>
    /// <param name="instance">副本号。</param>
    /// <returns>属于六族之一时为真。</returns>
    internal static bool IsMap(int instance) =>
        instance is >= 31801 and <= 31804 or
            >= 52013 and <= 52017 or
            >= 61001 and <= 61004 or
            >= 40001 and <= 40002 or
            >= 70001 and <= 70036;

    /// <summary>按族与配置算出该图应有的BOSS列表。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="instance">副本号。</param>
    /// <returns>按面板顺序排列的BOSS；族内无配置时为空。</returns>
    internal static IReadOnlyList<FamilyBoss> Bosses(GameConfig config, int instance)
    {
        if (!IsMap(instance))
            return [];
        if (instance is >= 31801 and <= 31804)
            return StunRing(config, instance);
        if (instance is >= 52013 and <= 52017)
            return Fairyland(config, instance);
        if (instance is >= 61001 and <= 61004)
            return MonsterIds(config, "DivineForgeFbConfig", instance, "monsterIds");
        if (instance is >= 40001 and <= 40002)
            return MonsterIds(config, "HellDivineFbConfig", instance, "monsterIds");
        return CreateAndDestroyWorld(config, instance);
    }

    /// <summary>判断某个怪物模板是否属于该图的BOSS清单，供数量查询与掉落口径使用。</summary>
    /// <param name="config">固定客户端配置。</param><param name="instance">副本号。</param>
    /// <param name="monsterId">怪物模板编号。</param><returns>属于该图BOSS时为真。</returns>
    internal static bool IsFamilyBoss(GameConfig config, int instance, int monsterId) =>
        Bosses(config, instance).Any(value => value.MonsterId == monsterId);

    /// <summary>该图BOSS被击杀后的复活秒数。</summary>
    /// <remarks>
    /// 阴阳龙庭 FairylandFbConfig.relive 明确写 4（分钟），换算 240 秒；
    /// 其余六族没有任何复活字段，沿用本服公共副本已核实口径 InstanceConfig.reliveWait（3 分钟 = 180 秒），
    /// 与雷池禁地/五行地狱/混沌之地一致，面板与实际倒计时同一个来源。
    /// </remarks>
    /// <param name="config">固定客户端配置。</param><param name="instance">副本号。</param>
    /// <returns>复活秒数；未配置时为0。</returns>
    internal static int RespawnSeconds(GameConfig config, int instance)
    {
        if (!IsMap(instance))
            return 0;
        if (instance is >= 52013 and <= 52017 &&
            Entry(config, "FairylandFbConfig", instance) is { } fairy)
        {
            int minutes = (int)CombatEffectHelper.Number(fairy, "relive");
            if (minutes > 0)
                return checked(minutes * 60);
        }
        if (Entry(config, "InstanceConfig", instance) is { } row)
        {
            int minutes = (int)CombatEffectHelper.Number(row, "reliveWait");
            if (minutes > 0)
                return checked(minutes * 60);
        }
        return 0;
    }

    /// <summary>修罗龙渊：StunRingFbConfig.bossIds 明确列 4 条，template 相同、顺序 1~4。</summary>
    /// <param name="config">固定客户端配置。</param><param name="instance">副本号31801~31804。</param>
    /// <returns>四只同模板BOSS；缺表时退回 minMapShowIds。</returns>
    private static IReadOnlyList<FamilyBoss> StunRing(GameConfig config, int instance)
    {
        if (Entry(config, "StunRingFbConfig", instance) is not { } row ||
            !row.TryGetProperty("bossIds", out JsonElement ids) ||
            ids.ValueKind != JsonValueKind.Array)
            return MinMapShowIds(config, instance);
        List<FamilyBoss> result = [];
        foreach (JsonElement item in ids.EnumerateArray())
        {
            int bossId = (int)CombatEffectHelper.Number(item, "bossId");
            if (bossId <= 0)
                continue;
            int index = (int)CombatEffectHelper.Number(item, "index", result.Count + 1);
            result.Add(new FamilyBoss(bossId, index));
        }
        return result.Count == 0 ? MinMapShowIds(config, instance) : result;
    }

    /// <summary>阴阳龙庭：FairylandFbConfig 只给奖励与 relive，BOSS 模板在 minMapShowIds，每层三只。</summary>
    /// <param name="config">固定客户端配置。</param><param name="instance">副本号52013~52017。</param>
    /// <returns>按 minMapShowIds 顺序的三只BOSS。</returns>
    private static IReadOnlyList<FamilyBoss> Fairyland(GameConfig config, int instance) =>
        MinMapShowIds(config, instance);

    /// <summary>淬神龙城/镇狱龙殿：玩法表 monsterIds 写成 4 条同模板，即同图四只。</summary>
    /// <param name="config">固定客户端配置。</param><param name="table">玩法表名。</param>
    /// <param name="instance">副本号。</param><param name="field">怪物编号数组字段。</param>
    /// <returns>按数组顺序的BOSS清单。</returns>
    private static IReadOnlyList<FamilyBoss> MonsterIds(GameConfig config, string table, int instance,
        string field)
    {
        if (Entry(config, table, instance) is not { } row ||
            !row.TryGetProperty(field, out JsonElement ids) || ids.ValueKind != JsonValueKind.Array)
            return MinMapShowIds(config, instance);
        List<FamilyBoss> result = [];
        foreach (JsonElement value in ids.EnumerateArray())
        {
            if (!value.TryInt32(out int monsterId) || monsterId <= 0)
                continue;
            result.Add(new FamilyBoss(monsterId, result.Count + 1));
        }
        return result.Count == 0 ? MinMapShowIds(config, instance) : result;
    }

    /// <summary>创世域/灭界域：CreateAndDestroyWorldFbConfig[大陆][副本][怪物].monId，每图一只。</summary>
    /// <param name="config">固定客户端配置。</param><param name="instance">副本号70001~70036。</param>
    /// <returns>该图的单只BOSS；缺表时退回 minMapShowIds。</returns>
    private static IReadOnlyList<FamilyBoss> CreateAndDestroyWorld(GameConfig config, int instance)
    {
        if (config.Table("CreateAndDestroyWorldFbConfig") is { ValueKind: JsonValueKind.Object } table)
        {
            foreach (JsonProperty land in table.EnumerateObject())
            {
                if (land.Value.ValueKind != JsonValueKind.Object)
                    continue;
                string key = instance.ToString(CultureInfo.InvariantCulture);
                if (!land.Value.TryGetProperty(key, out JsonElement fbs) ||
                    fbs.ValueKind != JsonValueKind.Object)
                    continue;
                List<FamilyBoss> result = [];
                foreach (JsonProperty monster in fbs.EnumerateObject())
                {
                    if (monster.Value.ValueKind != JsonValueKind.Object)
                        continue;
                    int monsterId = (int)CombatEffectHelper.Number(monster.Value, "monId");
                    int index = (int)CombatEffectHelper.Number(monster.Value, "index", result.Count + 1);
                    if (monsterId > 0)
                        result.Add(new FamilyBoss(monsterId, index));
                }
                if (result.Count > 0)
                    return result;
            }
        }
        return MinMapShowIds(config, instance);
    }

    /// <summary>按 InstanceConfig.minMapShowIds 兜底取BOSS清单。</summary>
    /// <param name="config">固定客户端配置。</param><param name="instance">副本号。</param>
    /// <returns>去重后的怪物清单。</returns>
    private static IReadOnlyList<FamilyBoss> MinMapShowIds(GameConfig config, int instance)
    {
        if (Entry(config, "InstanceConfig", instance) is not { } row ||
            !row.TryGetProperty("minMapShowIds", out JsonElement ids) ||
            ids.ValueKind != JsonValueKind.Array)
            return [];
        List<FamilyBoss> result = [];
        foreach (JsonElement value in ids.EnumerateArray())
        {
            if (!value.TryInt32(out int monsterId) || monsterId <= 0)
                continue;
            result.Add(new FamilyBoss(monsterId, result.Count + 1));
        }
        return result;
    }

    /// <summary>读取配置表的一行。</summary>
    /// <param name="config">固定客户端配置。</param><param name="table">表名。</param>
    /// <param name="key">行号。</param><returns>该行；缺失时为空。</returns>
    private static JsonElement? Entry(GameConfig config, string table, int key)
    {
        if (!config.Table(table).TryGetProperty(key.ToString(CultureInfo.InvariantCulture),
                out JsonElement row) || row.ValueKind != JsonValueKind.Object)
            return null;
        return row;
    }
}

