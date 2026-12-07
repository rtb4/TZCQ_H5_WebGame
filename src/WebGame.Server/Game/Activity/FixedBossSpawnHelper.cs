using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>按复用地图模板生成至尊、火龙及领主BOSS的固定本地刷新点。</summary>
internal static class FixedBossSpawnHelper
{
    /// <summary>从可见BOSS配置与复用地图模板推断固定刷新目录。</summary>
    /// <param name="config">固定客户端配置。</param><param name="map">准确副本场景。</param>
    /// <returns>该场景中应覆盖的固定BOSS刷新点。</returns>
    internal static IReadOnlyList<MonsterSpawn> Spawns(GameConfig config, SceneInfo map)
    {
        if (map.InstanceId != map.SceneId ||
            map.InstanceId is not (>= 401001 and <= 401056 or >= 402001 and <= 402036) ||
            !map.InstanceDefinition.TryGetProperty("minMapShowIds", out JsonElement visibleIds) ||
            visibleIds.ValueKind != JsonValueKind.Array)
            return [];

        int[] bossIds = visibleIds.EnumerateArray().Select(value => value.GetInt32())
            .Where(IsTargetBoss).Distinct().Order().ToArray();
        if (bossIds.Length == 0) return [];

        bool fireLand = map.InstanceId is >= 402001 and <= 402036;
        int[] leadIds = bossIds.Where(IsLeadBoss).Order().ToArray();
        HashSet<(int X, int Y)> used = [];
        List<(int X, int Y)> reachable = MonsterWarrantHelper.ReachableMapCells(map);
        if (reachable.Count == 0)
            throw new InvalidDataException($"固定BOSS地图 {map.InstanceId}/{map.SceneId} 没有可达通行格。");
        List<MonsterSpawn> result = [];
        foreach (int bossId in bossIds)
        {
            (int index, JsonElement row) = FindBossConfig(config, bossId);
            (int X, int Y)[] anchors = fireLand
                ? FireLandAnchors(bossId, leadIds)
                : SupremeAnchors(map.SceneId, bossId);
            for (int slot = 0; slot < anchors.Length; slot++)
            {
                (int X, int Y) anchor = anchors[slot];
                (int X, int Y)[] candidates = reachable.Where(value => !used.Contains(value))
                    .OrderBy(value => (long)(value.X - anchor.X) * (value.X - anchor.X) +
                        (long)(value.Y - anchor.Y) * (value.Y - anchor.Y))
                    .ThenBy(value => value.X).ThenBy(value => value.Y).Take(1).ToArray();
                if (candidates.Length == 0)
                    throw new InvalidDataException($"固定BOSS地图 {map.InstanceId}/{map.SceneId} 缺少独立刷新格。");
                (int X, int Y) point = candidates[0];
                used.Add(point);
                result.Add(new MonsterSpawn(bossId, point.X, point.Y, 0)
                {
                    Key = $"fixed-boss:{map.InstanceId}:{map.SceneId}:{bossId}:{slot + 1}",
                    Source = $"NewLeadBossConfig/1/{index}",
                    SourceKind = "local-fixed-map-template-inference",
                    RespawnSeconds = row.TryGetProperty("refeshTime", out JsonElement refresh)
                        ? Math.Max(0, refresh.GetInt32()) : 0
                });
            }
        }
        return result;
    }

    /// <summary>选择至尊地图三类模板中的双刷新区域。</summary>
    /// <param name="sceneId">准确场景号。</param><param name="bossId">BOSS模板号。</param>
    /// <returns>依截图地图布局固定复用的两个坐标锚点。</returns>
    private static (int X, int Y)[] SupremeAnchors(int sceneId, int bossId)
    {
        int template = sceneId % 3;
        if (bossId is >= 130101 and <= 130126)
            return template == 2 ? [(25, 32), (80, 32)] : [(80, 32), (24, 103)];
        return template == 2 ? [(25, 78), (80, 78)] : [(25, 32), (90, 99)];
    }

    /// <summary>选择火龙圣地固定BOSS点及同图领主点。</summary>
    /// <param name="bossId">BOSS模板号。</param><param name="leadIds">该图领主模板号。</param>
    /// <returns>按同一地图资源跨层复用的坐标锚点。</returns>
    private static (int X, int Y)[] FireLandAnchors(int bossId, int[] leadIds)
    {
        // session-20261129-152201-8eb7b082 的 S1/93 在 402003--402006
        // 均确认同一套六点；后续层复用同一张 map10104 网格布局。
        if (bossId is >= 140101 and <= 140134) return [(112, 136), (157, 135)];
        int slot = Array.IndexOf(leadIds, bossId);
        return slot == 0 ? [(53, 33), (111, 70)] : [(153, 35), (48, 141)];
    }

    /// <summary>查找BOSS对应的客户端刷新配置行及稳定目录索引。</summary>
    /// <param name="config">固定客户端配置。</param><param name="bossId">BOSS模板号。</param>
    /// <returns>配置索引和完整配置行。</returns>
    private static (int Index, JsonElement Row) FindBossConfig(GameConfig config, int bossId)
    {
        JsonElement directory = config.Table("NewLeadBossConfig").GetProperty("1");
        foreach (JsonProperty property in directory.EnumerateObject())
        {
            JsonElement row = property.Value;
            if (!row.TryGetProperty("bossId", out JsonElement ids) ||
                !ids.EnumerateArray().Any(value => value.GetInt32() == bossId))
                continue;
            return (int.Parse(property.Name, CultureInfo.InvariantCulture), row);
        }
        throw new InvalidDataException($"缺少BOSS {bossId} 的固定刷新配置。");
    }

    /// <summary>识别本次范围内的至尊、火龙及领主BOSS模板。</summary>
    /// <param name="bossId">怪物模板号。</param><returns>属于固定地图BOSS集合时为真。</returns>
    private static bool IsTargetBoss(int bossId) =>
        bossId is >= 120101 and <= 120186 or >= 130101 and <= 130126 or >= 140101 and <= 140134;

    /// <summary>识别至尊与火龙场景内显示的领主BOSS。</summary>
    /// <param name="bossId">怪物模板号。</param><returns>为领主BOSS时为真。</returns>
    private static bool IsLeadBoss(int bossId) => bossId is >= 120101 and <= 120186;
}
