using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 福利BOSS（客户端系统1 Guanqia 的168/172）：WelfareBossConfig 的11层公共副本，
/// 每日次数取自 WelfareBossMiscConfig.dailyCnt，道具10090（useType 78）可追加次数。
/// </summary>
/// <remarks>
/// 客户端 `FuLiBossCC.postInitInfo` 读两个int：leftCount（剩余次数）与 addCount（追加次数）；
/// 面板显示的“已用/总数”= leftCount / (dailyCnt + addCount)。服务端不下发168时 leftCount 恒为0，
/// 点进入只会弹“今日次数不足”，这就是“福利BOSS无次数”的根因。
/// </remarks>
internal static class WelfareBossHelper
{
    /// <summary>PackageID.Guanqia。</summary>
    internal const int SystemId = 1;
    /// <summary>WelfareBossMiscConfig.cntItem：增加福利BOSS次数的道具编号。</summary>
    internal const int CountItemId = 10090;

    internal const string DayKey = "welfare-boss:day";
    internal const string UsedKey = "welfare-boss:used";
    internal const string AddKey = "welfare-boss:add";

    /// <summary>读取某一层配置；层号不存在时抛业务异常。</summary>
    /// <param name="config">固定客户端配置。</param><param name="layer">WelfareBossConfig 主键。</param>
    /// <returns>该层配置对象。</returns>
    internal static JsonElement Row(GameConfig config, int layer)
    {
        if (!config.TryEntry("WelfareBossConfig", layer, out JsonElement row))
            throw new GameplayException("福利BOSS层数无效。");
        return row;
    }

    /// <summary>判断副本与场景是否属于福利BOSS；要求 fbId/sceneId 与请求一致。</summary>
    /// <param name="config">固定客户端配置。</param><param name="instance">副本号。</param><param name="scene">场景号。</param>
    /// <returns>属于福利BOSS副本时为真。</returns>
    internal static bool IsMap(GameConfig config, int instance, int scene)
    {
        if (instance != scene || instance <= 0) return false;
        foreach (JsonProperty item in config.Table("WelfareBossConfig").EnumerateObject())
        {
            if (CombatEffectHelper.Number(item.Value, "fbId") != instance) continue;
            return CombatEffectHelper.Number(item.Value, "sceneId") == scene &&
                CombatEffectHelper.Number(item.Value, "index") > 0;
        }
        return false;
    }

    /// <summary>由副本号换算配置主键。</summary>
    /// <param name="config">固定客户端配置。</param><param name="instance">已验证的副本号。</param>
    /// <returns>WelfareBossConfig 主键。</returns>
    internal static int LayerOf(GameConfig config, int instance)
    {
        foreach (JsonProperty item in config.Table("WelfareBossConfig").EnumerateObject())
            if (CombatEffectHelper.Number(item.Value, "fbId") == instance)
                return CombatEffectHelper.Number(item.Value, "index");
        throw new GameplayException("该副本不是福利BOSS。");
    }

    /// <summary>每日基础次数。</summary>
    /// <param name="config">固定客户端配置。</param><returns>WelfareBossMiscConfig.dailyCnt。</returns>
    internal static int DailyLimit(GameConfig config) =>
        Math.Max(0, CombatEffectHelper.Number(config.Table("WelfareBossMiscConfig"), "dailyCnt", 1));

    /// <summary>按UTC+8自然日重置当日已用次数，追加次数跨日保留。</summary>
    /// <param name="role">待修改的角色候选。</param>
    internal static void RefreshDay(RoleInfo role)
    {
        int today = ItemUseCountHelper.CurrentDay();
        if (role.Game.Counters.GetValueOrDefault(DayKey) == today) return;
        role.Game.Counters[DayKey] = today;
        role.Game.Counters[UsedKey] = 0;
    }

    /// <summary>道具追加的总次数。</summary>
    /// <param name="role">角色事实。</param><returns>已购买/使用的追加次数。</returns>
    internal static int Added(RoleInfo role) =>
        Math.Max(0, role.Game.Counters.GetValueOrDefault(AddKey));

    /// <summary>当日已用次数；跨日按零处理。</summary>
    /// <param name="role">角色事实。</param><returns>已进入副本的次数。</returns>
    internal static int Used(RoleInfo role) =>
        role.Game.Counters.GetValueOrDefault(DayKey) == ItemUseCountHelper.CurrentDay()
            ? Math.Max(0, role.Game.Counters.GetValueOrDefault(UsedKey)) : 0;

    /// <summary>当日剩余次数。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定客户端配置。</param>
    /// <returns>基础次数加追加次数减已用，最低为零。</returns>
    internal static int Left(RoleInfo role, GameConfig config) =>
        Math.Max(0, DailyLimit(config) + Added(role) - Used(role));

    /// <summary>追加一次道具购买的次数。</summary>
    /// <param name="role">待修改的角色候选。</param><param name="count">本次使用数量。</param>
    internal static void AddCount(RoleInfo role, int count)
    {
        if (count <= 0) throw new GameplayException("福利BOSS次数道具数量无效。");
        RefreshDay(role);
        role.Game.Counters[AddKey] = checked(Added(role) + count);
    }

    /// <summary>进入副本前消耗一次当日次数。</summary>
    /// <param name="role">待修改的角色候选。</param><param name="config">固定客户端配置。</param>
    /// <returns>确实扣到次数时为真；次数不足返回假。</returns>
    internal static bool Consume(RoleInfo role, GameConfig config)
    {
        RefreshDay(role);
        if (Left(role, config) <= 0) return false;
        role.Game.Counters[UsedKey] = Used(role) + 1;
        return true;
    }

    /// <summary>该层 BOSS 模板编号。</summary>
    /// <param name="config">固定客户端配置。</param><param name="layer">层号。</param>
    /// <returns>WelfareBossConfig.bossId。</returns>
    internal static int BossId(GameConfig config, int layer) =>
        CombatEffectHelper.Number(Row(config, layer), "bossId");

    /// <summary>按配置在场景内生成一只福利BOSS；公共副本不建立重生周期。</summary>
    /// <param name="config">固定客户端配置。</param><param name="map">已解析的副本场景。</param>
    /// <returns>属于福利BOSS场景时为单只刷新点，否则为空。</returns>
    internal static IReadOnlyList<MonsterSpawn> Spawns(GameConfig config, SceneInfo map)
    {
        if (!IsMap(config, map.InstanceId, map.SceneId)) return [];
        int layer = LayerOf(config, map.InstanceId);
        int monsterId = BossId(config, layer);
        if (monsterId <= 0 || !config.TryEntry("MonstersConfig", monsterId, out _))
            throw new InvalidDataException($"福利BOSS第{layer}层的怪物模板 {monsterId} 不存在。");
        _ = MonsterHelper.MaximumHp(config, monsterId);
        (int x, int y) = Landing(config, map);
        return [new MonsterSpawn(monsterId, x, y, 1)
        {
            Key = $"welfare-boss:{layer}",
            Source = $"WelfareBossConfig/{layer}",
            SourceKind = "client-config",
            RespawnSeconds = 0
        }];
    }

    /// <summary>进入与刷怪共用的落点：优先地图出生点，否则场景中心最近可通行格。</summary>
    /// <param name="config">固定客户端配置。</param><param name="map">目标场景。</param>
    /// <returns>可通行坐标。</returns>
    internal static (int X, int Y) Landing(GameConfig config, SceneInfo map)
    {
        if (map.HasDefaultBorn && map.IsWalkable(map.BornX, map.BornY))
            return (map.BornX, map.BornY);
        return SilentFbHelper.NearestWalkable(map, map.Columns / 2, map.Rows / 2);
    }
}
