using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>全量场景、副本关联、共享网格及有来源的本地战斗规则。</summary>
public sealed partial class GameConfig
{
    private readonly Dictionary<(int InstanceId, int SceneId), SceneInfo> maps = [];
    private readonly Dictionary<int, (JsonElement Definition, JsonElement Area, MapGrid Grid)> scenes = [];
    private readonly Dictionary<string, MapGrid> grids = new(StringComparer.Ordinal);
    public CombatRules Combat { get; private set; } = new();
    public JsonElement ExtraDrops { get; private set; }
    // 额外掉落按怪物编号索引一次，避免每次击杀线性扫描整张附加表。
    private readonly object extraDropIndexLock = new();
    private Dictionary<int, List<(int Item, int Count)>>? extraDropsByMonster;
    /// <summary>本地掉落族、概率上限及双爆怪物范围规则。</summary>
    public JsonElement DropRules { get; private set; }
    public IReadOnlyCollection<SceneInfo> Maps => maps.Values;

    /// <summary>按怪物编号返回额外掉落候选，首次访问建立索引后只做字典查找。</summary>
    /// <param name="monsterId">实际死亡怪物编号。</param>
    /// <returns>该怪物的额外掉落列表；没有配置时为空。</returns>
    public IReadOnlyList<(int Item, int Count)> ExtraDropsFor(int monsterId)
    {
        lock (extraDropIndexLock)
        {
            // 索引只构建一次，配置在进程内不可变。
            if (extraDropsByMonster is null)
            {
                Dictionary<int, List<(int Item, int Count)>> index = [];
                foreach (JsonElement extra in ExtraDrops.EnumerateArray())
                {
                    // 保持原有严格读取，缺字段视为配置错误直接抛出。
                    int id = extra.GetProperty("monster").GetInt32();
                    if (!index.TryGetValue(id, out List<(int Item, int Count)>? list))
                        index[id] = list = [];
                    list.Add((extra.GetProperty("item").GetInt32(), extra.GetProperty("count").GetInt32()));
                }
                extraDropsByMonster = index;
            }
            return extraDropsByMonster.TryGetValue(monsterId,
                out List<(int Item, int Count)>? drops) ? drops : Array.Empty<(int Item, int Count)>();
        }
    }

    /// <summary>加载全部网格及场景关联；本地观测配置只补充刷新点，不再充当地图白名单。</summary>
    /// <param name="bundle">已核对固定对象哈希并解压的完整地图包。</param>
    /// <exception cref="InvalidDataException">地图分段、关联或观测刷新点损坏。</exception>
    private void LoadMaps(byte[] bundle)
    {
        JsonElement local = ReadJson(Path.Combine(AppContext.BaseDirectory, "Data", "local-combat-rules.json"));
        Combat = JsonSerializer.Deserialize<CombatRules>(local.GetProperty("rules").GetRawText())
            ?? throw new InvalidDataException("本地战斗规则缺失。");
        Combat.Validate();
        ExtraDrops = local.GetProperty("extraDropCandidates");
        DropRules = local.GetProperty("dropRules");
        JsonElement areas = ReadJson(Path.Combine(settings.ConfigRoot, "ScenesAreaConfig.json"));
        int offset = 0, count = ReadInt(bundle, ref offset);
        if (count is < 1 or > 10000)
            throw new InvalidDataException("地图索引数量异常。");
        Dictionary<string, (int Begin, int End)> index = new(StringComparer.Ordinal);
        for (int item = 0; item < count; item++)
        {
            string name = ReadUtf(bundle, ref offset);
            index.Add(name, (ReadInt(bundle, ref offset), ReadInt(bundle, ref offset)));
        }
        int dataOffset = offset;
        // 每个文件只解压一次；多个场景和副本共享不可变网格，不复制节点数组。
        foreach (var entry in index)
        {
            var part = entry.Value;
            if (part.Begin < 0 || part.End <= part.Begin || (long)dataOffset + part.End > bundle.Length)
                throw new InvalidDataException($"没有有效的地图分段：{entry.Key}");
            byte[] bytes = Inflate(bundle.AsSpan(dataOffset + part.Begin, part.End - part.Begin).ToArray());
            int cursor = 5;
            if (ReadInt(bytes, ref cursor) != 2017 || cursor > bytes.Length - 2)
                throw new InvalidDataException($"地图 {entry.Key} 不是已恢复的 2017 格式。");
            int cellWidth = bytes[cursor++], cellHeight = bytes[cursor++];
            _ = ReadInt(bytes, ref cursor);
            _ = ReadInt(bytes, ref cursor);
            int columns = ReadInt(bytes, ref cursor), rows = ReadInt(bytes, ref cursor);
            long nodeCount = (long)columns * rows;
            if (cellWidth <= 0 || cellHeight <= 0 || columns <= 0 || rows <= 0 ||
                nodeCount > bytes.Length - cursor)
                throw new InvalidDataException($"地图 {entry.Key} 网格越界。");
            grids.Add(entry.Key, new MapGrid(columns, rows, cellWidth, cellHeight,
                bytes.AsSpan(cursor, (int)nodeCount).ToArray()));
        }
        foreach (JsonProperty entry in Table("ScenesConfig").EnumerateObject())
        {
            int sceneId = int.Parse(entry.Name, CultureInfo.InvariantCulture);
            JsonElement definition = entry.Value;
            string name = definition.GetProperty("mapfilename").GetString()!;
            if (!grids.TryGetValue(name, out MapGrid? grid) ||
                !areas.TryGetProperty(entry.Name, out JsonElement area))
                throw new InvalidDataException($"场景 {sceneId} 缺少地图网格或区域配置。");
            scenes.Add(sceneId, (definition, area, grid));
        }
        foreach (JsonProperty entry in Table("InstanceConfig").EnumerateObject())
        {
            int instanceId = int.Parse(entry.Name, CultureInfo.InvariantCulture);
            JsonElement instance = entry.Value;
            // 同一副本的重复场景条目不代表多个实例；不同副本的同一场景必须分别保留。
            foreach (int sceneId in instance.GetProperty("scenes").EnumerateArray()
                         .Select(value => value.GetInt32()).Distinct())
            {
                if (!scenes.TryGetValue(sceneId, out var scene))
                    throw new InvalidDataException($"副本 {instanceId} 引用了不存在的场景 {sceneId}。");
                int bornX = -1, bornY = -1;
                bool hasBorn = false;
                if (scene.Area.TryGetProperty("born", out JsonElement borns))
                    foreach (JsonElement born in borns.EnumerateArray())
                    {
                        if (born.GetProperty("id").GetInt32() != 0) continue;
                        bornX = born.GetProperty("posX").GetInt32();
                        bornY = born.GetProperty("posY").GetInt32();
                        hasBorn = scene.Grid.IsWalkable(bornX, bornY);
                        break;
                    }
                MapGrid grid = scene.Grid;
                // 本轮仅长城36图允许使用已固化的本地入口；其他场景仍保持原始born规则。
                if (SwordWallHelper.IsMap(instanceId, sceneId))
                {
                    (bornX, bornY) = SwordWallHelper.ConfiguredEntry(instanceId, sceneId);
                    hasBorn = grid.IsWalkable(bornX, bornY);
                    if (!hasBorn)
                        throw new InvalidDataException($"剑气长城 {instanceId}/{sceneId} 固化入口不可通行。");
                }
                // 瑶池四层二十图复用五种真实资源，截图进入点仍严格检查客户端阻挡位。
                if (YaochiFairylandHelper.IsMap(instanceId, sceneId))
                {
                    (bornX, bornY) = YaochiFairylandHelper.ConfiguredEntry(this, instanceId, sceneId);
                    hasBorn = grid.IsWalkable(bornX, bornY);
                    if (!hasBorn)
                        throw new InvalidDataException($"瑶池仙境 {instanceId}/{sceneId} 截图入口不可通行。");
                }
                SceneInfo created = new(sceneId, instanceId,
                    instance.GetProperty("type").GetInt32(),
                    scene.Definition.GetProperty("mapfilename").GetString()!, grid.Columns, grid.Rows,
                    grid.CellWidth, grid.CellHeight, bornX, bornY, grid.Nodes, hasBorn,
                    scene.Area, scene.Definition, instance)
                {
                    // 无born0时仅标记是否存在可行走格，实际随机落点在进入时从中心连通区抽取。
                    HasWalkableCell = hasBorn || HasAnyWalkable(grid)
                };
                maps.Add((instanceId, sceneId), created);
            }
        }
        LoadMonsterSpawns();
        WriteMapCoverageReport();
        int direct = maps.Values.Count(map => MapEntryHelper.GetBlockers(this, map).Length == 0);
        UIMessage.SendUIMsg($"全量地图配置：场景 {scenes.Count:N0}，副本 {Table("InstanceConfig").EnumerateObject().Count():N0}，" +
            $"副本场景组合 {maps.Count:N0}，共享网格 {grids.Count:N0}，已接入口 {direct:N0}（含首次转职秘境）。");
        UIMessage.SendUIMsg("地图逐项状态及刷新缺口：Data/map-coverage-report.json。");
    }

    /// <summary>扫描共享网格是否存在任一可通行格，供无born0地图判定随机入口资格。</summary>
    /// <param name="grid">共享只读网格。</param>
    /// <returns>至少存在一个最低位通行格时为true。</returns>
    private static bool HasAnyWalkable(MapGrid grid)
    {
        // 任一通行格即可承载随机入口；不在此处复制或缓存整张连通区。
        for (int x = 0; x < grid.Columns; x++)
            for (int y = 0; y < grid.Rows; y++)
                if (grid.IsWalkable(x, y)) return true;
        return false;
    }

    /// <summary>取得准确副本与场景的数据，不允许同场景不同副本相互覆盖。</summary>
    /// <param name="instanceId">副本编号。</param><param name="sceneId">场景编号。</param>
    /// <returns>已经加载的地图；实际进入资格由 MapEntryHelper 另行验证。</returns>
    public SceneInfo GetMap(int instanceId, int sceneId) =>
        maps.TryGetValue((instanceId, sceneId), out SceneInfo? value)
            ? value : throw new GameplayException("不存在该副本与场景的配置关联。");

    /// <summary>验证配置关联是否存在，不代表角色满足进入资格。</summary>
    /// <param name="instanceId">副本编号。</param><param name="sceneId">场景编号。</param>
    /// <returns>副本与场景确实关联时返回 true。</returns>
    public bool IsOpenMap(int instanceId, int sceneId) => maps.ContainsKey((instanceId, sceneId));

    /// <summary>检查准确副本场景的网格通行位。</summary>
    /// <param name="instanceId">副本编号。</param><param name="sceneId">场景编号。</param>
    /// <param name="x">横坐标。</param><param name="y">纵坐标。</param><returns>合法通行格。</returns>
    public bool IsWalkable(int instanceId, int sceneId, int x, int y) =>
        maps.TryGetValue((instanceId, sceneId), out SceneInfo? value) && value.IsWalkable(x, y);

    /// <summary>写出全量配置及缺口，避免将加载成功误报为所有地图玩法和刷新已完成。</summary>
    /// <remarks>输出到程序目录，绝不改写原始采集配置或对象。</remarks>
    private void WriteMapCoverageReport()
    {
        ILookup<int, SceneInfo> byScene = maps.Values.ToLookup(map => map.SceneId);
        var entries = scenes.OrderBy(entry => entry.Key).Select(entry => new
        {
            sceneId = entry.Key,
            mapName = entry.Value.Definition.GetProperty("mapfilename").GetString(),
            columns = entry.Value.Grid.Columns, rows = entry.Value.Grid.Rows,
            npcCount = AreaCount(entry.Value.Area, "npc"),
            translatorCount = AreaCount(entry.Value.Area, "translator"),
            invalidBorns = entry.Value.Area.TryGetProperty("born", out JsonElement borns)
                ? borns.EnumerateArray().Where(born => !entry.Value.Grid.IsWalkable(
                    born.GetProperty("posX").GetInt32(), born.GetProperty("posY").GetInt32())).ToArray()
                : Array.Empty<JsonElement>(),
            blockers = !byScene.Contains(entry.Key) ? new[] { "没有副本关联，不猜测副本编号" } : Array.Empty<string>(),
            instances = byScene[entry.Key].OrderBy(map => map.InstanceId).Select(map => new
            {
                instanceId = map.InstanceId, instanceType = map.InstanceType,
                hasDefaultBorn = map.HasDefaultBorn,
                bornX = map.HasDefaultBorn ? (int?)map.BornX : null,
                bornY = map.HasDefaultBorn ? (int?)map.BornY : null,
                canEnter = MapEntryHelper.GetBlockers(this, map).Length == 0,
                blockers = MapEntryHelper.GetBlockers(this, map),
                observedSpawns = map.Spawns,
                spawnStatus = map.Spawns.Count > 0 ? "有来源的刷新布置；完整来源见monster-coverage-report.json" :
                    "无已接通刷新点；主城不据此认定缺怪，专项玩法需另行绑定",
                conditions = map.Definition,
                instance = map.InstanceDefinition
            }).ToArray()
        }).ToArray();
        string destination = Path.Combine(AppContext.BaseDirectory, "Data", "map-coverage-report.json");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(new
            {
                generatedAt = DateTimeOffset.UtcNow,
                sceneCount = scenes.Count,
                instanceCount = Table("InstanceConfig").EnumerateObject().Count(),
                instanceSceneCount = maps.Count, gridCount = grids.Count,
                referencedGridCount = scenes.Values.Select(scene =>
                    scene.Definition.GetProperty("mapfilename").GetString()).Distinct().Count(),
                sharedNodeBytes = grids.Values.Sum(grid => (long)grid.Nodes.Length),
                note = "目录包含全量配置。canEnter仅表示普通或首次转职专属入口无静态阻断，仍校验角色资格与前置。" +
                    "三职业首次转职秘境按角色隔离；其他缺born0、私有、跨服及专属副本不伪造生命周期。1/67传送点分支尚未接通。" +
                    "网格齐全不代表切片和动画资源齐全，使用现有受控资源补下载。",
                entries
            }, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, destination, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    /// <summary>统计区域数组，不因未配置某类实体而伪造空实体。</summary>
    /// <param name="area">区域配置。</param><param name="name">数组字段。</param><returns>条目数。</returns>
    private static int AreaCount(JsonElement area, string name) =>
        area.TryGetProperty(name, out JsonElement values) && values.ValueKind == JsonValueKind.Array
            ? values.GetArrayLength() : 0;

    /// <summary>由所有引用同一地图文件的场景共享的只读网格。</summary>
    /// <param name="Columns">列数。</param><param name="Rows">行数。</param>
    /// <param name="CellWidth">格宽。</param><param name="CellHeight">格高。</param>
    /// <param name="Nodes">列优先节点，构造后不修改。</param>
    private sealed record MapGrid(int Columns, int Rows, int CellWidth, int CellHeight, byte[] Nodes)
    {
        /// <summary>按客户端列优先规则验证配置坐标。</summary>
        /// <param name="x">横坐标。</param><param name="y">纵坐标。</param><returns>合法通行格。</returns>
        public bool IsWalkable(int x, int y) =>
            x >= 0 && y >= 0 && x < Columns && y < Rows && (Nodes[x * Rows + y] & 1) != 0;
    }
}
