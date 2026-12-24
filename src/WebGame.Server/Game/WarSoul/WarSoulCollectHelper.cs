using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 战魂殿遗址（InstanceConfig 32637 / ScenesConfig 113006 / map30324）本地承载与 CollectionCC 采集：
/// 客户端 StoryWin[43] 第二页 goLab(type=4 战士副本) → sendEnterFb(32637,113006,cond=1)；
/// 场景条件 type54(job)=1 仅战士职业；NpcBaseConfig[94108] 战意熔炉位于本图；
/// 进入后按 born0 周边可通行格生成六大神念采集怪 3004001..3004006（WarSoulFurnaceBaseConfig.collectMonsterIds），
/// 通过原生 Guanqia 二进制包 81/83/84/86 采集并产出 311218..311223。
/// </summary>
internal static class WarSoulCollectHelper
{
    public const int FbId = 32637;
    public const int SceneId = 113006;
    /// <summary>客户端 CollectionCC.sysId = PackageID.Guanqia。</summary>
    public const int GuanqiaSystem = 1;

    /// <summary>
    /// 本地采集进度秒数：WarSoulFurnaceBaseConfig/WarSoulCollectConfig 未配置耗时，
    /// CollectionCC 以服务器下发 S84 的 endTime 驱动进度条，这里固定 3 秒便于单人副本快速完成。
    /// </summary>
    public const int CollectSeconds = 3;

    /// <summary>
    /// 六采集怪与神念物品的对应（按 MonstersConfig/ItemConfig 名称逐项核对）：
    /// collectMonsterIds=[3004001..3004004,3004006,3004005] 与 sacrificeItems=[311218..311223] 并非同下标；
    /// 3004005 征天→311223、3004006 逐日→311222，其余按名称顺序一一对应。
    /// </summary>
    public static readonly (int MonsterId, int ItemId, string Name)[] Entries =
    [
        (3004001, 311218, "破军神念"),
        (3004002, 311219, "玄月神念"),
        (3004003, 311220, "不屈神念"),
        (3004004, 311221, "镇岳神念"),
        (3004005, 311223, "征天神念"),
        (3004006, 311222, "逐日神念"),
    ];

    /// <summary>围绕 born0 的优先落点偏移（按切比雪夫网格距离 1..4 内挑选，保证客户端原生采集按钮可达）。</summary>
    private static readonly (int Dx, int Dy)[] RingOffsets =
    [
        (2, 0), (-2, 0), (0, 2), (0, -2), (2, 2), (-2, -2), (2, -2), (-2, 2),
        (1, 0), (-1, 0), (0, 1), (0, -1), (3, 0), (-3, 0), (0, 3), (0, -3),
        (3, 3), (-3, -3), (3, -3), (-3, 3), (4, 0), (-4, 0), (0, 4), (0, -4),
        (1, 1), (-1, -1), (1, -1), (-1, 1), (2, 1), (-2, -1), (1, 2), (-1, -2),
    ];

    /// <summary>是否为本本地承载的战魂殿遗址副本场景。</summary>
    public static bool IsMap(int instanceId, int sceneId) => instanceId == FbId && sceneId == SceneId;

    /// <summary>客户端 MapEnterCondType 54 = job；113006 条件组为 [[{type:54,value:1}]]，仅战士职业可进。</summary>
    public static void ValidateEntry(GameConfig config, RoleInfo role, SceneInfo map, int conditionIndex)
    {
        if (!IsMap(map.InstanceId, map.SceneId) || map.InstanceType != 49)
            throw new GameplayException("战魂殿遗址副本配置不符。");
        if (!map.Definition.TryGetProperty("cond", out JsonElement groups) ||
            groups.ValueKind != JsonValueKind.Array || groups.GetArrayLength() != 1 ||
            conditionIndex != 1)
            throw new GameplayException("地图进入条件组无效。");
        JsonElement group = groups[0];
        if (group.ValueKind != JsonValueKind.Array || group.GetArrayLength() != 1 ||
            !group[0].TryGetProperty("type", out JsonElement type) || type.GetInt32() != 54 ||
            !group[0].TryGetProperty("value", out JsonElement job) || job.GetInt32() != 1)
            throw new GameplayException("战魂殿遗址进入条件配置不符。");
        // 与客户端 StoryWin zhanShiFb 的 getJobType(job)===ZhanShi 校验及 jobLimitTip 一致。
        if (!GameplayConditionHelper.Satisfied(role, config, group))
            throw new GameplayException(JobLimitTip(config));
    }

    /// <summary>读取固定客户端 WarSoulFurnaceBaseConfig.jobLimitTip（仅限战士职业可以进入）。</summary>
    public static string JobLimitTip(GameConfig config) =>
        config.Table("WarSoulFurnaceBaseConfig").TryGetProperty("jobLimitTip", out JsonElement tip) &&
        tip.ValueKind == JsonValueKind.String ? tip.GetString() ?? "仅限战士职业可以进入" : "仅限战士职业可以进入";

    /// <summary>
    /// 为本次进入创建独立的六神念采集场次：采集怪坐标来自 born0 可达连通区的固定环序偏移，
    /// uid 按角色 ActorId 分段生成，避免多人同图相互干扰；每次进入/重登均为新的六点场次。
    /// </summary>
    public static WarSoulCollectSession CreateSession(GameConfig config, SceneInfo map, RoleInfo role)
    {
        ValidateMappings(config);
        IReadOnlyList<(int X, int Y)> points = BuildPoints(map);
        int uidBase = checked((int)((role.ActorId % 100_000_000L) * 10L));
        List<WarSoulCollectPoint> list = [];
        for (int index = 0; index < Entries.Length; index++)
        {
            (int monsterId, int itemId, string name) = Entries[index];
            list.Add(new WarSoulCollectPoint
            {
                Index = index + 1,
                Uid = checked(uidBase + index + 1),
                MonsterId = monsterId,
                ItemId = itemId,
                Name = name,
                X = points[index].X,
                Y = points[index].Y,
            });
        }
        return new WarSoulCollectSession
        {
            ActorId = role.ActorId,
            InstanceId = map.InstanceId,
            SceneId = map.SceneId,
            Points = list,
        };
    }

    /// <summary>核对六采集怪配置、物品配置名称及 WarSoulFurnaceBaseConfig 清单，防止配置漂移时错误配发神念。</summary>
    private static void ValidateMappings(GameConfig config)
    {
        JsonElement monsters = config.Table("MonstersConfig");
        JsonElement items = config.Table("ItemConfig");
        foreach ((int monsterId, int itemId, string name) in Entries)
        {
            if (!monsters.TryGetProperty(monsterId.ToString(CultureInfo.InvariantCulture), out JsonElement monster) ||
                Text(monster, "name") != name)
                throw new InvalidDataException($"战魂殿采集怪 {monsterId} 名称与神念 {name} 不一致。");
            if (!items.TryGetProperty(itemId.ToString(CultureInfo.InvariantCulture), out JsonElement item) ||
                Text(item, "name") != name)
                throw new InvalidDataException($"战魂殿神念物品 {itemId} 名称与 {name} 不一致。");
        }
        JsonElement baseConfig = config.Table("WarSoulFurnaceBaseConfig");
        HashSet<int> configuredMonsters = NumberSet(baseConfig, "collectMonsterIds");
        HashSet<int> configuredItems = NumberSet(baseConfig, "sacrificeItems");
        if (!configuredMonsters.SetEquals(Entries.Select(entry => entry.MonsterId)) ||
            !configuredItems.SetEquals(Entries.Select(entry => entry.ItemId)))
            throw new InvalidDataException("WarSoulFurnaceBaseConfig 采集怪/神念清单与固定映射不一致。");
    }

    /// <summary>
    /// 在 born0 所属八邻接连通区内按 RingOffsets 选六个可通行格（优先 1..4 格，均满足客户端 collectionBtnDis=4）；
    /// 不足时再按距 born0 的网格距离补足，仍不足则拒绝生成未验证采集点。
    /// </summary>
    private static IReadOnlyList<(int X, int Y)> BuildPoints(SceneInfo map)
    {
        if (!map.HasDefaultBorn || !map.IsWalkable(map.BornX, map.BornY))
            throw new InvalidDataException($"战魂殿遗址 {map.InstanceId}/{map.SceneId} 缺少可通行 born0。");
        HashSet<(int X, int Y)> reachable = Flood(map, map.BornX, map.BornY);
        List<(int X, int Y)> chosen = [];
        foreach ((int dx, int dy) in RingOffsets)
        {
            (int X, int Y) point = (map.BornX + dx, map.BornY + dy);
            if (!reachable.Contains(point) || chosen.Contains(point))
                continue;
            chosen.Add(point);
            if (chosen.Count == Entries.Length)
                return chosen;
        }
        IEnumerable<(int X, int Y)> fallback = reachable
            .Where(point => point != (map.BornX, map.BornY))
            .OrderBy(point => Math.Max(Math.Abs(point.X - map.BornX), Math.Abs(point.Y - map.BornY)))
            .ThenBy(point => Math.Abs(point.X - map.BornX) + Math.Abs(point.Y - map.BornY))
            .ThenBy(point => point.X).ThenBy(point => point.Y);
        foreach ((int X, int Y) point in fallback)
        {
            if (chosen.Contains(point))
                continue;
            chosen.Add(point);
            if (chosen.Count == Entries.Length)
                return chosen;
        }
        throw new InvalidDataException($"战魂殿遗址 {map.InstanceId}/{map.SceneId} 可达通行格不足 {Entries.Length} 个。");
    }

    /// <summary>从 born0 做八邻接泛洪，与客户端 AStar 逐格目标检查的通行口径一致。</summary>
    private static HashSet<(int X, int Y)> Flood(SceneInfo map, int startX, int startY)
    {
        HashSet<(int X, int Y)> visited = [(startX, startY)];
        Queue<(int X, int Y)> queue = new();
        queue.Enqueue((startX, startY));
        while (queue.Count > 0)
        {
            (int x, int y) = queue.Dequeue();
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (dx == 0 && dy == 0)
                        continue;
                    (int X, int Y) next = (x + dx, y + dy);
                    if (map.IsWalkable(next.X, next.Y) && visited.Add(next))
                        queue.Enqueue(next);
                }
        }
        return visited;
    }

    private static HashSet<int> NumberSet(JsonElement value, string name)
    {
        HashSet<int> result = [];
        if (!value.TryGetProperty(name, out JsonElement array) || array.ValueKind != JsonValueKind.Array)
            return result;
        foreach (JsonElement entry in array.EnumerateArray())
            if (entry.ValueKind == JsonValueKind.Number && entry.TryGetInt32(out int number))
                result.Add(number);
        return result;
    }

    private static string Text(JsonElement value, string name) =>
        value.TryGetProperty(name, out JsonElement field) && field.ValueKind == JsonValueKind.String
            ? field.GetString() ?? "" : "";
}

/// <summary>单个战魂殿神念采集怪/采集点。</summary>
internal sealed class WarSoulCollectPoint
{
    public int Index { get; init; }
    public int Uid { get; init; }
    public int MonsterId { get; init; }
    public int ItemId { get; init; }
    public string Name { get; init; } = "";
    public int X { get; init; }
    public int Y { get; init; }
}

/// <summary>
/// 一次战魂殿遗址场次（个人归属，每次进入/重登重建）：活跃六点、已采索引与当前采集进度。
/// 状态仅驻留服务端在线内存，不写入角色存档；离开/重登由进入同步发送 S81/S83 重新对齐客户端。
/// </summary>
internal sealed class WarSoulCollectSession
{
    public long ActorId { get; init; }
    public int InstanceId { get; init; }
    public int SceneId { get; init; }
    public object Gate { get; } = new();
    public List<WarSoulCollectPoint> Points { get; init; } = [];
    public HashSet<int> RemovedIndexes { get; } = [];
    public int CurrentUid { get; set; }
    public int CurrentIndex { get; set; } = -1;
    public long CurrentEndUnix { get; set; }
    public int CompletingIndex { get; set; } = -1;

    /// <summary>仍未采集的活跃采集点（按配置顺序）。</summary>
    public IEnumerable<WarSoulCollectPoint> ActivePoints =>
        Points.Where(point => !RemovedIndexes.Contains(point.Index));
}
