using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 圣魂附体五张圣界（26401~26405）的本地入口：原服是type62私有副本，
/// 通用规则会判“副本类型需专用流程/非公开”阻断，客户端canEnter=false点前往无反应。
/// 这些地图有真实born0、真实刷怪，条件只是肉身成圣/圣魂附体的成长等级，
/// 本地按同一份ScenesConfig条件组校验成长事实后放行进入。
/// </summary>
internal static class HolyRealmMapHelper
{
    /// <summary>判定准确副本与场景是否属于圣界五图。</summary>
    /// <param name="instance">副本编号。</param><param name="scene">场景编号。</param>
    /// <returns>26401~26405自身场景时为true。</returns>
    internal static bool IsMap(int instance, int scene) =>
        instance == scene && scene is >= 26401 and <= 26405;

    /// <summary>校验圣界静态配置：有born0、条件组只含可验证的成长等级。</summary>
    /// <param name="map">已加载的副本场景。</param><returns>静态缺口；空数组表示可放行。</returns>
    internal static string[] GetBlockers(SceneInfo map)
    {
        if (!IsMap(map.InstanceId, map.SceneId))
            return ["不是圣魂圣界地图"];
        if (!map.HasDefaultBorn)
            return ["圣魂圣界缺少可通行born0"];
        if (!map.Definition.TryGetProperty("cond", out JsonElement groups) ||
            groups.ValueKind != JsonValueKind.Array || groups.GetArrayLength() == 0)
            return ["圣魂圣界没有进入条件组"];
        foreach (JsonElement group in groups.EnumerateArray())
        {
            if (group.ValueKind != JsonValueKind.Array)
                return ["圣魂圣界条件组配置无效"];
            foreach (JsonElement condition in group.EnumerateArray())
            {
                if (condition.ValueKind != JsonValueKind.Object ||
                    !condition.TryGetProperty("type", out JsonElement kind) || !kind.TryInt32(out int type) ||
                    type != 42)
                    return ["圣魂圣界含尚未接入的进入条件"];
            }
        }
        return [];
    }

    /// <summary>本次进入某圣界已击杀守护者的持久键；按monsterId位图记录，每个守护者只计一次。</summary>
    /// <param name="fbId">圣界副本号。</param><returns>角色Counters键。</returns>
    private static string KillKey(int fbId) => $"sacred:guardian:{fbId}";

    /// <summary>本次进入的通关结算防重复键；进入圣界时随守护者进度一并清零。</summary>
    internal static string SettledKey(int fbId) => $"sacred:settled:{fbId}";

    /// <summary>读取圣界配置的通关奖励（rewards，marker=bide）。</summary>
    /// <param name="config">固定配置。</param><param name="fbId">圣界副本号。</param>
    /// <returns>配置奖励；未配置时为空数组。</returns>
    internal static RewardInfo[] Rewards(GameConfig config, int fbId)
    {
        if (!config.TryEntry("SacredCondConfig", fbId, out JsonElement entry) ||
            !entry.TryGetProperty("rewards", out JsonElement rewards) ||
            rewards.ValueKind != JsonValueKind.Array)
            return [];
        try { return RewardHelper.Read(rewards); }
        catch (Exception) { return []; }
    }

    /// <summary>读取圣界配置的守护者模板号（monsterData，去重且保持顺序）。</summary>
    /// <param name="config">固定配置。</param><param name="fbId">圣界副本号。</param>
    /// <returns>守护者monsterId列表；未配置时为空。</returns>
    internal static int[] Guardians(GameConfig config, int fbId)
    {
        if (!config.TryEntry("SacredCondConfig", fbId, out JsonElement entry) ||
            !entry.TryGetProperty("monsterData", out JsonElement data) ||
            data.ValueKind != JsonValueKind.Array)
            return [];
        return [.. data.EnumerateArray()
            .Where(row => row.TryGetProperty("monsterId", out _))
            .Select(row => row.GetProperty("monsterId").GetInt32()).Distinct()];
    }

    private static int CountBits(int value)
    {
        int count = 0;
        for (; value != 0; value >>= 1)
            count += value & 1;
        return count;
    }

    /// <summary>进入圣界时清零本次守护者击杀进度。</summary>
    /// <param name="role">切图候选。</param><param name="fbId">圣界副本号。</param>
    internal static void ResetGuardians(RoleInfo role, int fbId)
    {
        role.Game.Counters[KillKey(fbId)] = 0;
        role.Game.Counters.Remove(SettledKey(fbId));
    }

    /// <summary>读取当前已击杀守护者数量。</summary>
    /// <param name="role">权威角色。</param><param name="fbId">圣界副本号。</param>
    /// <returns>已击杀的不同守护者数。</returns>
    internal static int KilledCount(RoleInfo role, int fbId) =>
        CountBits(role.Game.Counters.GetValueOrDefault(KillKey(fbId)));

    /// <summary>
    /// 记录一次守护者击杀；非本圣界守护者或重复击杀返回null，进度不变。
    /// </summary>
    /// <param name="role">击杀候选。</param><param name="config">固定配置。</param>
    /// <param name="fbId">圣界副本号。</param><param name="monsterId">死亡怪物模板号。</param>
    /// <returns>新的（剩余未杀, 总数）；非守护者时为空。</returns>
    internal static (int Remainder, int Total)? ApplyGuardianKill(RoleInfo role, GameConfig config,
        int fbId, int monsterId)
    {
        int[] guardians = Guardians(config, fbId);
        int index = Array.IndexOf(guardians, monsterId);
        if (index < 0 || index >= 31)
            return null;
        string key = KillKey(fbId);
        int mask = role.Game.Counters.GetValueOrDefault(key), bit = 1 << index;
        if ((mask & bit) == 0)
            role.Game.Counters[key] = mask | bit;
        int killed = CountBits(role.Game.Counters.GetValueOrDefault(key));
        return (guardians.Length - killed, guardians.Length);
    }

    /// <summary>按配置成长等级校验进入资格；成长等级来自统一level-system事实。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定配置。</param>
    /// <param name="map">目标圣界地图。</param><param name="conditionIndex">一基条件组；零表示任一满足。</param>
    /// <exception cref="GameplayException">圣魂或肉身成长等级不足。</exception>
    internal static void ValidateEntry(RoleInfo role, GameConfig config, SceneInfo map, int conditionIndex)
    {
        string[] blockers = GetBlockers(map);
        if (blockers.Length != 0)
            throw new GameplayException("圣魂圣界未开放：" + string.Join("；", blockers));
        JsonElement groups = map.Definition.GetProperty("cond");
        if (conditionIndex < 0 || conditionIndex > groups.GetArrayLength())
            throw new GameplayException("圣魂圣界条件组无效。");
        bool passed = conditionIndex == 0
            ? groups.EnumerateArray().Any(group => GameplayConditionHelper.Satisfied(role, config, group))
            : GameplayConditionHelper.Satisfied(role, config, groups[conditionIndex - 1]);
        if (!passed)
            throw new GameplayException("尚未满足进入该圣界的圣魂或肉身成圣成长条件。");
    }
}
