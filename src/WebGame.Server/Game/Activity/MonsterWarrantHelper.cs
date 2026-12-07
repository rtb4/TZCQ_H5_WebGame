using System.Text.Json;

namespace WebGame.Server;

/// <summary>将首领悬赏目标绑定到配置地图，并复用固定BOSS刷新目录。</summary>
internal static class MonsterWarrantHelper
{
    /// <summary>判断准确副本场景是否配置了首领悬赏目标。</summary>
    /// <param name="config">固定客户端配置。</param><param name="map">准确副本场景。</param>
    /// <returns>该地图属于活动67目标地图时返回true。</returns>
    internal static bool IsMap(GameConfig config, SceneInfo map) =>
        FindBossRows(config, map).Length > 0;

    /// <summary>返回已经启动校验的固定刷新，不在查询或战斗时重新抽取坐标。</summary>
    /// <param name="config">固定客户端配置。</param><param name="map">准确副本场景。</param>
    /// <returns>当前场景已配置的固定刷新；无悬赏目标时返回空列表。</returns>
    internal static IReadOnlyList<MonsterSpawn> Spawns(GameConfig config, SceneInfo map)
        => FindBossRows(config, map).Length == 0 ? [] : map.Spawns;

    /// <summary>在悬赏地图中心连通区随机选择可通行格作为本地野外传送落点，包括已有born0的地图。</summary>
    /// <param name="map">准确副本场景。</param><returns>网格内可通行入口坐标。</returns>
    internal static (int X, int Y) EntryPosition(SceneInfo map)
    {
        List<(int X, int Y)> reachable = ReachableMapCells(map);
        if (reachable.Count == 0)
            throw new GameplayException($"悬赏地图 {map.InstanceId}/{map.SceneId} 没有从地图中心可达的通行格。");
        // 野外传送使用本地随机落点，但始终落在同一个连通区以保证可以到达悬赏BOSS。
        return reachable[Random.Shared.Next(reachable.Count)];
    }

    /// <summary>取得地图中心所在的八邻接通行连通区，供野外随机入口和BOSS刷新共同使用。</summary>
    /// <param name="map">准确副本场景。</param><returns>从中心锚点可达的全部通行坐标。</returns>
    internal static List<(int X, int Y)> ReachableMapCells(SceneInfo map)
    {
        int centerX = map.Columns / 2, centerY = map.Rows / 2;
        (int X, int Y)? anchor = null;
        long bestDistance = long.MaxValue;
        for (int x = 0; x < map.Columns; x++)
            for (int y = 0; y < map.Rows; y++)
            {
                if (!map.IsWalkable(x, y)) continue;
                long distance = (long)(x - centerX) * (x - centerX) +
                    (long)(y - centerY) * (y - centerY);
                if (distance >= bestDistance) continue;
                anchor = (x, y);
                bestDistance = distance;
            }
        if (!anchor.HasValue) return [];
        Queue<(int X, int Y)> pending = new();
        HashSet<(int X, int Y)> reached = [anchor.Value];
        pending.Enqueue(anchor.Value);
        while (pending.TryDequeue(out var point))
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (dx == 0 && dy == 0) continue;
                    (int X, int Y) next = (point.X + dx, point.Y + dy);
                    if (map.IsWalkable(next.X, next.Y) && reached.Add(next))
                        pending.Enqueue(next);
                }
        return [.. reached];
    }

    /// <summary>从活动67目标白名单及至尊BOSS地图配置取得当前场景的目标行。</summary>
    /// <param name="config">固定客户端配置。</param><param name="map">准确副本场景。</param>
    /// <returns>按配置索引排列且场景关联完全匹配的目标行。</returns>
    private static JsonElement[] FindBossRows(GameConfig config, SceneInfo map)
    {
        HashSet<int> targets = OpenServerBenefitsHelper.BountyRules(config)
            .SelectMany(rule => rule.GetProperty("bossId").EnumerateArray())
            .Select(value => value.GetInt32()).ToHashSet();
        return config.Table("NewLeadBossConfig").GetProperty("1").EnumerateObject()
            .Select(property => property.Value)
            .Where(row => row.GetProperty("bossId").EnumerateArray()
                .Any(value => targets.Contains(value.GetInt32())) &&
                row.GetProperty("scene").EnumerateArray().Any(scene =>
                    scene[0].GetInt32() == map.SceneId && scene[1].GetInt32() == map.InstanceId))
            .OrderBy(row => row.GetProperty("index").GetInt32())
            .ToArray();
    }
}
