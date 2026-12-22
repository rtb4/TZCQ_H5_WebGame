using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 剑魂秘境（客户端系统61 SilentFb）：SilentFbConfig 十个层对应副本36801~36810，
/// 场景号与副本号相同；每层怪物来自 SilentFbBossConfig 的固定坐标与模板。
/// 本服按个人副本承载：归属角色独占怪物、层内击杀达标即结算通关奖励。
/// </summary>
internal static class SilentFbHelper
{
    /// <summary>PackageID.SilentFb。</summary>
    internal const int SystemId = 61;
    /// <summary>第一层副本编号，后续层依次加一。</summary>
    internal const int FirstInstance = 36801;
    /// <summary>最后一层副本编号。</summary>
    internal const int LastInstance = 36810;
    /// <summary>SpecialAttrType.silentDaily，用于叠加每日挑战次数。</summary>
    internal const int DailyAttribute = 506;
    /// <summary>SpecialAttrType.silentFbSweep，用于解锁扫荡。</summary>
    internal const int SweepAttribute = 85;

    internal const string DayKey = "silent-fb:day";
    internal const string UsedKey = "silent-fb:used";
    internal const string ActiveKey = "silent-fb:active";
    internal const string ClaimKey = "silent-fb:claim";
    internal const string KilledKey = "silent-fb:killed";
    internal const string DoneKey = "silent-fb:done";
    internal const string ReturnInstanceKey = "silent-fb:return-instance";
    internal const string ReturnSceneKey = "silent-fb:return-scene";
    /// <summary>本层挑战结束后的保留时间，超时由角色时钟按失败退出处理。</summary>
    internal const long ChallengeDurationMs = 20 * 60 * 1000L;

    /// <summary>识别十个剑魂秘境副本，场景必须与副本号一致。</summary>
    /// <param name="instance">副本编号。</param><param name="scene">场景编号。</param>
    /// <returns>属于36801~36810时为真。</returns>
    internal static bool IsMap(int instance, int scene) =>
        instance is >= FirstInstance and <= LastInstance && scene == instance;

    /// <summary>由副本号换算层号。</summary>
    /// <param name="instance">已验证的副本编号。</param><returns>从1开始的层号。</returns>
    internal static int Layer(int instance) => instance - FirstInstance + 1;

    /// <summary>由层号换算副本号。</summary>
    /// <param name="layer">从1开始的层号。</param><returns>配置绑定的副本编号。</returns>
    internal static int Instance(int layer) => FirstInstance + layer - 1;

    /// <summary>通关标记键。</summary>
    /// <param name="layer">层号。</param><returns>持久化计数键。</returns>
    internal static string PassKey(int layer) => $"silent-fb:pass:{layer}";

    /// <summary>读取该层完整配置，并核对配置声明的副本号。</summary>
    /// <param name="config">固定客户端配置。</param><param name="layer">层号。</param>
    /// <returns>SilentFbConfig 的层条目。</returns>
    internal static JsonElement Entry(GameConfig config, int layer)
    {
        if (layer is < 1 or > 10 ||
            !config.TryEntry("SilentFbConfig", layer, out JsonElement entry))
            throw new GameplayException("剑魂秘境层数无效。");
        if (CombatEffectHelper.Number(entry, "fbId") != Instance(layer))
            throw new InvalidDataException($"剑魂秘境第{layer}层的副本号与固定目录不一致。");
        return entry;
    }

    /// <summary>判断该层是否已经通关。</summary>
    /// <param name="role">角色事实。</param><param name="layer">层号。</param><returns>已通关时为真。</returns>
    internal static bool Passed(RoleInfo role, int layer) => role.Game.Counters.GetValueOrDefault(PassKey(layer)) > 0;

    /// <summary>当前正在挑战的层，零表示不在秘境。</summary>
    /// <param name="role">角色事实。</param><returns>层号或零。</returns>
    internal static int ActiveLayer(RoleInfo role) => role.Game.Counters.GetValueOrDefault(ActiveKey);

    /// <summary>本层已击杀数量。</summary>
    /// <param name="role">角色事实。</param><returns>已计入的实体数量。</returns>
    internal static int Killed(RoleInfo role) => role.Game.Counters.GetValueOrDefault(KilledKey);

    /// <summary>该层配置的全部实体数量，作为通关条件。</summary>
    /// <param name="config">固定客户端配置。</param><param name="layer">层号。</param>
    /// <returns>SilentFbBossConfig 的条目数量。</returns>
    internal static int Total(GameConfig config, int layer)
    {
        if (!config.TryEntry("SilentFbBossConfig", layer, out JsonElement rows))
            return 0;
        return rows.EnumerateObject().Count();
    }

    /// <summary>按固定坐标生成该层全部实体，不猜测数量或刷新周期。</summary>
    /// <param name="config">固定客户端配置。</param><param name="map">已解析的秘境场景。</param>
    /// <returns>可运行刷新点；不属于秘境时为空。</returns>
    internal static IReadOnlyList<MonsterSpawn> Spawns(GameConfig config, SceneInfo map)
    {
        if (!IsMap(map.InstanceId, map.SceneId)) return [];
        int layer = Layer(map.InstanceId);
        if (!config.TryEntry("SilentFbBossConfig", layer, out JsonElement rows))
            throw new InvalidDataException($"剑魂秘境第{layer}层缺少怪物配置。");
        List<MonsterSpawn> result = [];
        foreach (JsonProperty item in rows.EnumerateObject())
        {
            JsonElement row = item.Value;
            int monsterId = CombatEffectHelper.Number(row, "monsterId");
            int x = CombatEffectHelper.Number(row, "x");
            int y = CombatEffectHelper.Number(row, "y");
            if (monsterId <= 0 || !config.TryEntry("MonstersConfig", monsterId, out _))
                throw new InvalidDataException($"剑魂秘境第{layer}层的怪物模板 {monsterId} 不存在。");
            _ = MonsterHelper.MaximumHp(config, monsterId);
            (x, y) = NearestWalkable(map, x, y);
            // 秘境是限时清怪，不建立固定重生；通关后重新进入会重建整层实体。
            result.Add(new MonsterSpawn(monsterId, x, y, 0)
            {
                Key = $"silent-fb:{layer}:{item.Name}",
                Source = $"SilentFbBossConfig/{layer}/{item.Name}",
                SourceKind = "client-config", RespawnSeconds = 0
            });
        }
        return result;
    }

    /// <summary>在配置坐标附近寻找可通行格，避免城墙格导致实体落入不可达区域。</summary>
    /// <param name="map">秘境场景。</param><param name="x">配置横坐标。</param><param name="y">配置纵坐标。</param>
    /// <returns>最近的可通行坐标；附近没有可走格时抛错。</returns>
    internal static (int X, int Y) NearestWalkable(SceneInfo map, int x, int y)
    {
        if (map.IsWalkable(x, y)) return (x, y);
        for (int radius = 1; radius <= 6; radius++)
            for (int dx = -radius; dx <= radius; dx++)
                for (int dy = -radius; dy <= radius; dy++)
                {
                    if (Math.Abs(dx) != radius && Math.Abs(dy) != radius) continue;
                    if (map.IsWalkable(x + dx, y + dy)) return (x + dx, y + dy);
                }
        throw new InvalidDataException($"剑魂秘境 {map.InstanceId} 的坐标 {x},{y} 周围没有可通行格。");
    }

    /// <summary>进入秘境时的落点：优先原生出生点，其次第一只怪物附近。</summary>
    /// <param name="config">固定客户端配置。</param><param name="map">秘境场景。</param>
    /// <returns>可通行落点。</returns>
    internal static (int X, int Y) Landing(GameConfig config, SceneInfo map)
    {
        if (map.HasDefaultBorn && map.IsWalkable(map.BornX, map.BornY))
            return (map.BornX, map.BornY);
        IReadOnlyList<MonsterSpawn> spawns = Spawns(config, map);
        return spawns.Count > 0 ? (spawns[0].X, spawns[0].Y) : NearestWalkable(map, map.Columns / 2, map.Rows / 2);
    }

    /// <summary>每日可挑战次数，等于基础次数加真实特殊属性加成。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定客户端配置。</param>
    /// <returns>当日总次数。</returns>
    internal static int DailyLimit(RoleInfo role, GameConfig config) =>
        Math.Max(0, CombatEffectHelper.Number(config.Table("SilentFbBaseConfig"), "count", 1)) +
        Math.Max(0, PrivilegeHelper.SpecialAttributes(role, config).GetValueOrDefault(DailyAttribute));

    /// <summary>是否持有可扫荡特权。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定客户端配置。</param>
    /// <returns>特权大于零时为真。</returns>
    internal static bool CanSweep(RoleInfo role, GameConfig config) =>
        PrivilegeHelper.SpecialAttributes(role, config).GetValueOrDefault(SweepAttribute) > 0;

    /// <summary>按UTC+8自然日重置当日已用次数。</summary>
    /// <param name="role">待修改的角色候选。</param>
    internal static void RefreshDay(RoleInfo role)
    {
        int today = ItemUseCountHelper.CurrentDay();
        if (role.Game.Counters.GetValueOrDefault(DayKey) == today) return;
        role.Game.Counters[DayKey] = today;
        role.Game.Counters[UsedKey] = 0;
    }

    /// <summary>当日已用次数。</summary>
    /// <param name="role">角色事实。</param><returns>已消费的挑战次数。</returns>
    internal static int Used(RoleInfo role) =>
        role.Game.Counters.GetValueOrDefault(DayKey) == ItemUseCountHelper.CurrentDay()
            ? role.Game.Counters.GetValueOrDefault(UsedKey) : 0;

    /// <summary>开始一层挑战：清空本次击杀记录、写入归属层与返回点。</summary>
    /// <param name="role">待修改的角色候选。</param><param name="layer">层号。</param>
    /// <param name="consume">是否消耗当日次数。</param>
    internal static void Begin(RoleInfo role, int layer, bool consume)
    {
        RefreshDay(role);
        if (consume)
            role.Game.Counters[UsedKey] = role.Game.Counters.GetValueOrDefault(UsedKey) + 1;
        role.Game.Counters[ActiveKey] = layer;
        role.Game.Counters[KilledKey] = 0;
        role.Game.Counters[DoneKey] = 0;
        // 挑战编号只用于区分同一层的多次击杀记录，不参与奖励或位置计算。
        role.Game.Counters[ClaimKey] = role.Game.Counters.GetValueOrDefault(ClaimKey) + 1;
    }

    /// <summary>结束挑战并清理本次击杀去重键，通关标记保留。</summary>
    /// <param name="role">待修改的角色候选。</param>
    internal static void End(RoleInfo role)
    {
        role.Game.Counters.Remove(ActiveKey);
        role.Game.Counters.Remove(KilledKey);
        role.Game.Counters.Remove(DoneKey);
        int claim = role.Game.Counters.GetValueOrDefault(ClaimKey);
        string prefix = $"silent-fb:killed:{claim}:";
        foreach (string key in role.Game.Counters.Keys.Where(key =>
                     key.StartsWith(prefix, StringComparison.Ordinal)).ToArray())
            role.Game.Counters.Remove(key);
    }

    /// <summary>记录一次真实击杀；达到该层总数时同事务发放通关奖励。</summary>
    /// <param name="role">击杀者角色候选。</param><param name="config">固定客户端配置。</param>
    /// <param name="instance">死亡实体所在副本。</param><param name="scene">死亡实体所在场景。</param>
    /// <param name="ownerActorId">场景归属；个人副本只结算归属角色。</param>
    /// <param name="spawnKey">稳定刷新点键，用于同一挑战内去重。</param>
    /// <returns>本次击杀是否推进了秘境进度。</returns>
    internal static bool ApplyKill(RoleInfo role, GameConfig config, int instance, int scene,
        long ownerActorId, string spawnKey)
    {
        if (!IsMap(instance, scene)) return false;
        // 个人副本只结算归属角色，其他玩家或共享场景不能推进本层进度。
        if (ownerActorId != role.ActorId) return false;
        int layer = Layer(instance);
        if (ActiveLayer(role) != layer) return false;
        if (role.Game.Counters.GetValueOrDefault(DoneKey) > 0) return false;
        int claim = role.Game.Counters.GetValueOrDefault(ClaimKey);
        string key = $"silent-fb:killed:{claim}:{spawnKey}";
        if (role.Game.Counters.ContainsKey(key)) return false;
        role.Game.Counters[key] = 1;
        int killed = Killed(role) + 1;
        role.Game.Counters[KilledKey] = killed;
        if (killed < Total(config, layer)) return true;
        role.Game.Counters[PassKey(layer)] = 1;
        role.Game.Counters[DoneKey] = 1;
        // 通关奖励与死亡事实同一次提交，避免重复结算或断线后丢失。
        RewardHelper.Apply(role, config, RewardHelper.Read(Entry(config, layer).GetProperty("passReward")));
        return true;
    }

    /// <summary>读取通关奖励用于结果窗口展示。</summary>
    /// <param name="config">固定客户端配置。</param><param name="layer">层号。</param>
    /// <returns>配置声明的奖励数组。</returns>
    internal static RewardInfo[] PassRewards(GameConfig config, int layer) =>
        RewardHelper.Read(Entry(config, layer).GetProperty("passReward"));

    /// <summary>该层每只怪物模板与数量，用于扫荡结果与怪物数下发。</summary>
    /// <param name="config">固定客户端配置。</param><param name="layer">层号。</param>
    /// <returns>按配置顺序的怪模板清单。</returns>
    internal static IReadOnlyList<int> MonsterIds(GameConfig config, int layer)
    {
        if (!config.TryEntry("SilentFbBossConfig", layer, out JsonElement rows))
            return [];
        return rows.EnumerateObject()
            .Select(item => CombatEffectHelper.Number(item.Value, "monsterId"))
            .Where(id => id > 0).ToArray();
    }
}
