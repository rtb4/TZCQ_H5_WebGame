using System.Text.Json;

namespace WebGame.Server;

/// <summary>把全量来源清单转为经过网格、模板和规则校验的统一刷新目录。</summary>
public sealed partial class GameConfig
{
    private readonly List<Dictionary<string, object?>> monsterCoverage = [];

    /// <summary>明确标记为本地规则的普通公开地图小怪布点参数。</summary>
    private sealed record MonsterDensityRules(bool Enabled, int MinStep, int MaxStep,
        int MinComponentWalkableCells, int MaxGeneratedEntitiesPerMap, int Seed);

    /// <summary>加载独立刷新清单，所有地图共用同一套来源、数量及逐点周期校验。</summary>
    /// <remarks>全部无效或未启用记录保留在覆盖报告，不静默猜坐标、数量和周期。</remarks>
    private void LoadMonsterSpawns()
    {
        string sourcePath = Path.Combine(AppContext.BaseDirectory, "Data", "monster-spawns.json");
        JsonElement catalog = ReadJson(sourcePath);
        if (catalog.GetProperty("version").GetInt32() != 1)
            throw new InvalidDataException("怪物刷新清单版本不支持。");
        MonsterDensityRules densityRules = ReadMonsterDensityRules();
        HashSet<string> keys = new(StringComparer.Ordinal);
        Dictionary<(int InstanceId, int SceneId), int> counts = [];
        int disabledRecords = 0;
        foreach (JsonElement entry in catalog.GetProperty("entries").EnumerateArray())
        {
            string key = entry.GetProperty("key").GetString() ?? "";
            if (key.Length == 0 || !keys.Add(key))
                throw new InvalidDataException($"刷新点标识为空或重复：{key}。");
            int instanceId = entry.GetProperty("instanceId").GetInt32();
            int sceneId = entry.GetProperty("sceneId").GetInt32();
            int monsterId = entry.GetProperty("monsterId").GetInt32();
            int x = entry.GetProperty("x").GetInt32(), y = entry.GetProperty("y").GetInt32();
            int count = entry.GetProperty("count").GetInt32();
            int respawn = entry.GetProperty("respawnSeconds").GetInt32();
            bool enabled = entry.GetProperty("enabled").GetBoolean();
            string source = entry.GetProperty("source").GetString() ?? "";
            string kind = entry.GetProperty("sourceKind").GetString() ?? "";
            List<string> blockers = [];
            if (entry.TryGetProperty("blockers", out JsonElement reasons))
                blockers.AddRange(reasons.EnumerateArray().Select(value => value.GetString() ?? "未知阻断"));
            if (!enabled) blockers.Add("来源记录未启用");
            if (source.Length == 0 || kind.Length == 0)
                blockers.Add("缺少可审查的数据来源或来源类型");
            if (count is < 1 or > 1000 || respawn is < 0 or > 604800)
                blockers.Add("数量或重生秒数超出有效范围");
            maps.TryGetValue((instanceId, sceneId), out SceneInfo? map);
            if (map is null)
                blockers.Add("副本与场景没有配置关联");
            else
            {
                if (!map.IsWalkable(x, y))
                    blockers.Add("观测或配置位置不在可通行网格");
                // 专属与跨服候选保留证据，但不能套用普通公共场景的单份运行状态。
                if (map.InstanceType is not (0 or 20) ||
                    !map.InstanceDefinition.TryGetProperty("isPublic", out JsonElement isPublic) ||
                    isPublic.GetInt32() != 1 ||
                    map.InstanceDefinition.TryGetProperty("cross", out JsonElement cross) && cross.GetInt32() != 0 &&
                    !SwordWallHelper.IsMap(instanceId, sceneId))
                    blockers.Add("专属、私有或跨服副本生命周期尚未接通");
            }
            if (Table("MonstersConfig").TryGetProperty(monsterId.ToString(), out JsonElement template) &&
                template.TryGetProperty("type", out JsonElement type) && type.GetInt32() is 3 or 6 or 12)
                blockers.Add("归属型模板或守卫不能套用普通可杀怪生命周期");
            try { _ = MonsterHelper.MaximumHp(this, monsterId); }
            catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or KeyNotFoundException)
            {
                blockers.Add(ex.Message);
            }
            // 单地图上限是本地保护边界；绝不截断一组数量后声称已完整加载。
            var pair = (instanceId, sceneId);
            int previous = counts.GetValueOrDefault(pair);
            if (blockers.Count == 0 && (long)previous + count > 10000)
                blockers.Add("该副本场景超过本地10000实体上限");
            if (blockers.Count == 0)
            {
                counts[pair] = previous + count;
                map!.Spawns.Add(new MonsterSpawn(monsterId, x, y, 0)
                {
                    Key = key, Source = source, SourceKind = kind,
                    Count = count, RespawnSeconds = respawn
                });
            }
            else disabledRecords++;
            AddMonsterCoverage(key, instanceId, sceneId, monsterId, x, y, count, respawn,
                source, kind, blockers.Count == 0, blockers,
                respawn == 0 ? "本次地图运行仅生成一次" :
                    $"死亡后{respawn}秒重生；规则来源见清单说明，观察记录不证明原服周期");
        }
        AddFireLandMonsterSeeds();
        AddFixedBossSpawns();
        AddYaochiFairylandSpawns();
        AddReliveSysFbSpawns();
        AddSwordTowerSwordSlot();
        (int densityMapCount, int densityEntityCount) = ApplyMonsterDensity(densityRules);
        ReportBountySpawnCoverage();
        WriteMonsterCoverageReport(catalog, densityRules, densityMapCount, densityEntityCount);
        int groups = maps.Values.Count(map => map.Spawns.Count > 0);
        int slots = maps.Values.Sum(map => map.Spawns.Sum(spawn => spawn.Count));
        UIMessage.SendUIMsg($"怪物刷新目录：{groups:N0} 个副本场景、{slots:N0} 个实体位置，未启用记录 {disabledRecords:N0} 条。");
        if (densityMapCount > 0)
            UIMessage.SendUIMsg($"普通地图小怪本地布点：{densityMapCount:N0} 张地图，重新分布并新增 {densityEntityCount:N0} 只。");
        UIMessage.SendUIMsg("全量刷怪覆盖与缺口：Data/monster-coverage-report.json。");
    }

    /// <summary>为火龙圣地各层补入可验证的小怪模板种子，供统一密度算法铺满可走区域。</summary>
    /// <remarks>402003--402006 的模板来自抓包；其余层按同一客户端编号序列补齐，属于本服本地布点规则。</remarks>
    private void AddFireLandMonsterSeeds()
    {
        foreach (SceneInfo map in maps.Values.Where(value => value.InstanceId == value.SceneId &&
                     value.InstanceId is >= 402001 and <= 402036))
        {
            if (map.Spawns.Any(spawn => IsSmallMonster(spawn.MonsterId)))
                continue;

            int pairStart = 100007 + (map.InstanceId - 402001) * 2;
            int[] monsterIds = [pairStart, pairStart + 1];
            if (monsterIds.Any(id => !Table("MonstersConfig").TryGetProperty(id.ToString(), out _)))
                throw new InvalidDataException($"火龙圣地 {map.InstanceId} 缺少小怪模板 {pairStart}/{pairStart + 1}。");

            List<(int X, int Y)> reachable = MonsterWarrantHelper.ReachableMapCells(map)
                .OrderBy(point => (long)(point.X - map.Columns / 2) * (point.X - map.Columns / 2) +
                    (long)(point.Y - map.Rows / 2) * (point.Y - map.Rows / 2))
                .Take(2).ToList();
            if (reachable.Count != 2)
                throw new InvalidDataException($"火龙圣地 {map.InstanceId} 没有两个可用小怪种子格。");

            for (int index = 0; index < monsterIds.Length; index++)
            {
                (int x, int y) = reachable[index];
                map.Spawns.Add(new MonsterSpawn(monsterIds[index], x, y, 0)
                {
                    Key = $"fire-land-seed:{map.InstanceId}:{monsterIds[index]}",
                    Source = "session-20261129-152201-8eb7b082/402003-402006;MonstersConfig sequential pair",
                    SourceKind = "local-fire-land-template-inference",
                    Count = 1,
                    RespawnSeconds = 15
                });
                AddMonsterCoverage($"fire-land-seed:{map.InstanceId}:{monsterIds[index]}",
                    map.InstanceId, map.SceneId, monsterIds[index], x, y, 1, 15,
                    "session-20261129-152201-8eb7b082/402003-402006;MonstersConfig sequential pair",
                    "local-fire-land-template-inference", true, [],
                    "402003--402006抓包确认模板；其他层按同一编号序列本地补齐，死亡后15秒重生");
            }
        }
    }

    /// <summary>读取并校验本地随机步长布点规则，不把本地密度冒称客户端刷新配置。</summary>
    /// <returns>已验证的布点参数；关闭时仍保留其余参数校验。</returns>
    private static MonsterDensityRules ReadMonsterDensityRules()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Data", "local-monster-density-rules.json");
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
        JsonElement root = document.RootElement;
        if (root.GetProperty("version").GetInt32() != 1)
            throw new InvalidDataException("本地怪物密度规则版本不支持。");
        MonsterDensityRules rules = new(root.GetProperty("enabled").GetBoolean(),
            root.GetProperty("minStep").GetInt32(), root.GetProperty("maxStep").GetInt32(),
            root.GetProperty("minComponentWalkableCells").GetInt32(),
            root.GetProperty("maxGeneratedEntitiesPerMap").GetInt32(), root.GetProperty("seed").GetInt32());
        if (rules.MinStep is < 2 or > 10 || rules.MaxStep < rules.MinStep || rules.MaxStep > 10 ||
            rules.MinComponentWalkableCells is < 1 or > 100000 ||
            rules.MaxGeneratedEntitiesPerMap is < 1 or > 9999)
            throw new InvalidDataException("本地怪物密度规则超出允许范围。");
        return rules;
    }

    /// <summary>批量重排已有普通小怪并均匀扩展已证实有小怪模板的公开地图。</summary>
    /// <param name="rules">本地步长及实体保护参数。</param>
    /// <returns>实际布点地图数及新增小怪数；跳过地图保持原目录不变。</returns>
    private (int MapCount, int AddedEntities) ApplyMonsterDensity(MonsterDensityRules rules)
    {
        if (!rules.Enabled) return (0, 0);
        HashSet<int> countryWarCities = CountryWarHelper.Cities(this, 1).ToHashSet();
        int mapCount = 0, addedEntities = 0;
        foreach (SceneInfo map in maps.Values)
        {
            if (!CanApplyMonsterDensity(map, countryWarCities)) continue;
            MonsterSpawn[] existingSmall = map.Spawns.Where(spawn => IsSmallMonster(spawn.MonsterId)).ToArray();
            if (existingSmall.Length == 0) continue;

            int originalSmallCount = checked(existingSmall.Sum(spawn => spawn.Count));
            HashSet<(int X, int Y)> anchors = existingSmall
                .Select(spawn => (spawn.X, spawn.Y)).ToHashSet();
            if (map.HasDefaultBorn) anchors.Add((map.BornX, map.BornY));
            List<List<(int X, int Y)>> components = WalkableComponents(map, anchors,
                rules.MinComponentWalkableCells);
            if (components.Count == 0) continue;

            int seed = unchecked(map.InstanceId * 397 ^ map.SceneId * 31 ^ rules.Seed);
            Random random = new(seed);
            HashSet<(int X, int Y)> bossCells = map.Spawns
                .Where(spawn => !IsSmallMonster(spawn.MonsterId))
                .Select(spawn => (spawn.X, spawn.Y)).ToHashSet();
            List<(int X, int Y)> points = GenerateMonsterDensityPoints(map, components,
                bossCells, rules, random);
            int existingCount = checked(map.Spawns.Sum(spawn => spawn.Count));
            if (points.Count < originalSmallCount || points.Count > rules.MaxGeneratedEntitiesPerMap ||
                (long)existingCount - originalSmallCount + points.Count > 10000)
                continue;

            // 基础小怪按既有模板和周期保量重排；新增点按现有模板占比随机选择。
            List<MonsterSpawn> templatePool = existingSmall
                .SelectMany(spawn => Enumerable.Repeat(spawn, spawn.Count)).ToList();
            Shuffle(templatePool, random);
            List<MonsterSpawn> replacement = [];
            HashSet<string> replacedKeys = new(StringComparer.Ordinal);
            int pointIndex = 0, generatedIndex = 0;
            foreach (MonsterSpawn spawn in map.Spawns)
            {
                if (!IsSmallMonster(spawn.MonsterId))
                {
                    replacement.Add(spawn);
                    continue;
                }
                replacedKeys.Add(spawn.Key);
                for (int count = 0; count < spawn.Count; count++)
                {
                    MonsterSpawn template = templatePool[pointIndex];
                    replacement.Add(CreateDensitySpawn(map, template, points[pointIndex], generatedIndex++));
                    pointIndex++;
                }
            }
            while (pointIndex < points.Count)
            {
                MonsterSpawn template = templatePool[random.Next(templatePool.Count)];
                replacement.Add(CreateDensitySpawn(map, template, points[pointIndex], generatedIndex++));
                pointIndex++;
            }

            // 原小怪槽位逐实体等量替换、额外小怪追加在末尾，保留每个既有BOSS的稳定索引。
            map.Spawns.Clear();
            map.Spawns.AddRange(replacement);
            MarkDensityReplacedCoverage(replacedKeys);
            foreach (MonsterSpawn spawn in replacement.Where(spawn =>
                         spawn.SourceKind == "local-random-grid-step"))
                AddMonsterCoverage(spawn.Key, map.InstanceId, map.SceneId, spawn.MonsterId,
                    spawn.X, spawn.Y, spawn.Count, spawn.RespawnSeconds, spawn.Source,
                    spawn.SourceKind, true, [],
                    $"本地随机布点；重生周期沿用模板来源的{spawn.RespawnSeconds}秒规则");
            mapCount++;
            addedEntities = checked(addedEntities + points.Count - originalSmallCount);
        }
        return (mapCount, addedEntities);
    }

    /// <summary>限定普通可进入公开地图；无born0时允许以已有小怪点锚定布点连通区。</summary>
    /// <param name="map">准确副本场景。</param><param name="countryWarCities">国战城市目录。</param>
    /// <returns>可以应用本地小怪密度规则时为真。</returns>
    private bool CanApplyMonsterDensity(SceneInfo map, HashSet<int> countryWarCities)
    {
        if (map.InstanceType is not (0 or 20) ||
            !map.InstanceDefinition.TryGetProperty("isPublic", out JsonElement isPublic) ||
            isPublic.GetInt32() != 1 ||
            // 普通公开地图缺省 cross 等同于非跨服；只有显式非零时才排除密度铺怪。
            (map.InstanceDefinition.TryGetProperty("cross", out JsonElement cross) && cross.GetInt32() != 0) ||
            SwordWallHelper.IsMap(map.InstanceId, map.SceneId) ||
            YaochiFairylandHelper.IsMap(map.InstanceId, map.SceneId) ||
            MonsterWarrantHelper.IsMap(this, map) || countryWarCities.Contains(map.InstanceId) ||
            StrongerTreasureMapHelper.IsRecommendedFairylandMap(this, map.InstanceId, map.SceneId) ||
            StrongerWorldMapHelper.IsMap(map.InstanceId, map.SceneId) ||
            StrongerWorldMapHelper.IsJourney(map.InstanceId, map.SceneId) ||
            DragonDungeonHelper.IsMap(map.InstanceId, map.SceneId))
            return false;
        return MapEntryHelper.GetBlockers(this, map).Length == 0;
    }

    /// <summary>仅使用普通怪和精英怪模板布点，未知类别及战斗链中的BOSS类别保持原样。</summary>
    /// <param name="monsterId">怪物模板编号。</param><returns>属于普通怪或非BOSS精英怪时为真。</returns>
    private bool IsSmallMonster(int monsterId)
    {
        if (!Table("MonstersConfig").TryGetProperty(monsterId.ToString(), out JsonElement template))
            return false;
        int type = CombatEffectHelper.Number(template, "type");
        return type is 0 or 11;
    }

    /// <summary>从每个有入口或既有小怪锚点的八邻接可走连通区生成均匀随机步长位置。</summary>
    /// <param name="map">只读地图网格。</param><param name="anchors">出生点与已知小怪锚点。</param>
    /// <param name="minimumCells">可参与布点的连通区最少格数。</param>
    /// <returns>包含有效锚点且达到面积下限的可走格连通区。</returns>
    private static List<List<(int X, int Y)>> WalkableComponents(SceneInfo map,
        HashSet<(int X, int Y)> anchors, int minimumCells)
    {
        HashSet<(int X, int Y)> visited = [];
        List<List<(int X, int Y)>> components = [];
        for (int x = 0; x < map.Columns; x++)
            for (int y = 0; y < map.Rows; y++)
            {
                (int X, int Y) start = (x, y);
                if (!map.IsWalkable(x, y) || !visited.Add(start)) continue;
                Queue<(int X, int Y)> pending = new();
                List<(int X, int Y)> cells = [];
                bool anchored = anchors.Contains(start);
                pending.Enqueue(start);
                while (pending.TryDequeue(out var point))
                {
                    cells.Add(point);
                    for (int dx = -1; dx <= 1; dx++)
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            (int X, int Y) next = (point.X + dx, point.Y + dy);
                            if (!map.IsWalkable(next.X, next.Y) || !visited.Add(next)) continue;
                            anchored |= anchors.Contains(next);
                            pending.Enqueue(next);
                        }
                }
                if (anchored && cells.Count >= minimumCells) components.Add(cells);
            }
        return components;
    }

    /// <summary>在可达组件内按每轴随机5至7格步长布点，墙格附近最多搜索三个格的合法位置。</summary>
    /// <param name="map">只读地图网格。</param><param name="components">可用连通区。</param>
    /// <param name="reserved">BOSS与其他非小怪占位。</param><param name="rules">密度参数。</param>
    /// <param name="random">按准确地图和固定规则种子建立的随机数流。</param>
    /// <returns>去重、可走且至少达到最小坐标间距的布点。</returns>
    private static List<(int X, int Y)> GenerateMonsterDensityPoints(SceneInfo map,
        List<List<(int X, int Y)>> components, HashSet<(int X, int Y)> reserved,
        MonsterDensityRules rules, Random random)
    {
        List<(int X, int Y)> points = [];
        HashSet<(int X, int Y)> occupied = new(reserved);
        foreach (List<(int X, int Y)> component in components)
        {
            HashSet<(int X, int Y)> cells = component.ToHashSet();
            int minX = component.Min(point => point.X), maxX = component.Max(point => point.X);
            int minY = component.Min(point => point.Y), maxY = component.Max(point => point.Y);
            int x = minX + random.Next(Math.Min(rules.MaxStep, maxX - minX + 1));
            while (x <= maxX)
            {
                int y = minY + random.Next(Math.Min(rules.MaxStep, maxY - minY + 1));
                while (y <= maxY)
                {
                    if (TryPlaceDensityPoint(map, cells, occupied, x, y, rules.MinStep,
                            rules.MaxStep / 2, random, out var point))
                    {
                        occupied.Add(point);
                        points.Add(point);
                        if (points.Count > rules.MaxGeneratedEntitiesPerMap)
                            return points;
                    }
                    y += random.Next(rules.MinStep, rules.MaxStep + 1);
                }
                x += random.Next(rules.MinStep, rules.MaxStep + 1);
            }
        }
        return points;
    }

    /// <summary>把格点吸附到附近可走格；吸附后仍校验最小间距及既有BOSS占位。</summary>
    /// <param name="map">地图网格。</param><param name="component">目标连通区。</param>
    /// <param name="occupied">已占用小怪点和非小怪原点。</param><param name="x">期望横坐标。</param>
    /// <param name="y">期望纵坐标。</param><param name="minimumStep">布点最小切比雪夫间距。</param>
    /// <param name="searchRadius">阻挡格吸附搜索半径。</param><param name="random">地图随机数流。</param>
    /// <param name="point">成功时的可走格。</param><returns>找到合法格时为真。</returns>
    private static bool TryPlaceDensityPoint(SceneInfo map, HashSet<(int X, int Y)> component,
        HashSet<(int X, int Y)> occupied, int x, int y, int minimumStep, int searchRadius,
        Random random, out (int X, int Y) point)
    {
        for (int radius = 0; radius <= searchRadius; radius++)
        {
            List<(int X, int Y)> candidates = [];
            for (int px = x - radius; px <= x + radius; px++)
                for (int py = y - radius; py <= y + radius; py++)
                {
                    if (Math.Max(Math.Abs(px - x), Math.Abs(py - y)) != radius ||
                        !map.IsWalkable(px, py) || !component.Contains((px, py))) continue;
                    bool tooClose = false;
                    for (int ox = px - minimumStep + 1; ox < px + minimumStep && !tooClose; ox++)
                        for (int oy = py - minimumStep + 1; oy < py + minimumStep; oy++)
                            if (occupied.Contains((ox, oy))) { tooClose = true; break; }
                    if (!tooClose) candidates.Add((px, py));
                }
            if (candidates.Count == 0) continue;
            point = candidates[random.Next(candidates.Count)];
            return true;
        }
        point = default;
        return false;
    }

    /// <summary>按地图随机数流打乱模板权重池，保留基线小怪的模板与刷新周期总量。</summary>
    /// <param name="values">按原有实体数量展开的模板池。</param><param name="random">当前地图随机数流。</param>
    private static void Shuffle(List<MonsterSpawn> values, Random random)
    {
        for (int index = values.Count - 1; index > 0; index--)
        {
            int other = random.Next(index + 1);
            (values[index], values[other]) = (values[other], values[index]);
        }
    }

    /// <summary>将可走格转换为一个独立本地实体，并保留已核实模板对应的重生周期。</summary>
    /// <param name="map">准确地图。</param><param name="template">有来源的小怪模板行。</param>
    /// <param name="point">新的合法坐标。</param><param name="index">本图唯一布点序号。</param>
    /// <returns>数量为一且来源明确的本地布点。</returns>
    private static MonsterSpawn CreateDensitySpawn(SceneInfo map, MonsterSpawn template,
        (int X, int Y) point, int index) => new(template.MonsterId, point.X, point.Y, 0)
    {
        Key = $"local-density:{map.InstanceId}:{map.SceneId}:{index:D5}",
        Source = $"local-monster-density-rules.json;模板来源：{template.Source}",
        SourceKind = "local-random-grid-step",
        Count = 1,
        RespawnSeconds = template.RespawnSeconds
    };

    /// <summary>在运行覆盖报告中标记被本地铺点替换的原小怪坐标，保留原始清单供审计。</summary>
    /// <param name="keys">发生位置替换的原始刷新点键。</param>
    private void MarkDensityReplacedCoverage(HashSet<string> keys)
    {
        foreach (Dictionary<string, object?> row in monsterCoverage)
        {
            if (row.GetValueOrDefault("key") is not string key || !keys.Contains(key) ||
                row.GetValueOrDefault("enabled") is not true) continue;
            row["enabled"] = false;
            if (row.GetValueOrDefault("blockers") is List<string> blockers)
                blockers.Add("原始小怪坐标由本地5至7格随机步长布点替换；原始来源仍保留在monster-spawns.json");
            row["runtimeDisposition"] = "replaced-by-local-density-layout";
        }
    }

    /// <summary>将来源、阻断状态及运行坐标写入统一怪物覆盖报告。</summary>
    /// <param name="key">刷新点唯一键。</param><param name="instanceId">副本编号。</param>
    /// <param name="sceneId">场景编号。</param><param name="monsterId">怪物模板编号。</param>
    /// <param name="x">横坐标。</param><param name="y">纵坐标。</param><param name="count">实体数量。</param>
    /// <param name="respawn">重生秒数。</param><param name="source">来源声明。</param>
    /// <param name="sourceKind">来源类型。</param><param name="enabled">是否进入当前运行目录。</param>
    /// <param name="blockers">未启用原因。</param><param name="respawnRule">重生规则说明。</param>
    private void AddMonsterCoverage(string key, int instanceId, int sceneId, int monsterId,
        int x, int y, int count, int respawn, string source, string sourceKind, bool enabled,
        List<string> blockers, string respawnRule)
    {
        monsterCoverage.Add(new Dictionary<string, object?>
        {
            ["key"] = key, ["instanceId"] = instanceId, ["sceneId"] = sceneId,
            ["monsterId"] = monsterId, ["x"] = x, ["y"] = y, ["count"] = count,
            ["respawnSeconds"] = respawn, ["source"] = source, ["sourceKind"] = sourceKind,
            ["enabled"] = enabled, ["blockers"] = blockers, ["respawnRule"] = respawnRule
        });
    }

    /// <summary>补齐瑶池四层二十图的五只神女BOSS，固定目录供战斗和动态小地图共同使用。</summary>
    private void AddYaochiFairylandSpawns()
    {
        foreach (SceneInfo map in maps.Values.Where(map => YaochiFairylandHelper.IsMap(map.InstanceId, map.SceneId)))
        {
            IReadOnlyList<MonsterSpawn> spawns = YaochiFairylandHelper.Spawns(this, map);
            HashSet<int> ids = spawns.Select(spawn => spawn.MonsterId).ToHashSet();
            // 真实小地图快照替换同模板的零散观测，不生成重复BOSS。
            map.Spawns.RemoveAll(spawn => ids.Contains(spawn.MonsterId));
            map.Spawns.AddRange(spawns);
            foreach (MonsterSpawn spawn in spawns)
                AddMonsterCoverage(spawn.Key, map.InstanceId, map.SceneId, spawn.MonsterId,
                    spawn.X, spawn.Y, spawn.Count, spawn.RespawnSeconds, spawn.Source,
                    spawn.SourceKind, true, [],
                    "CommonNpcConfig[593..596]说明：瑶池神兽死亡后1小时刷新");
        }
    }

    /// <summary>用固定场景模板坐标覆盖至尊、火龙及其领主BOSS的观测候选。</summary>
    private void AddFixedBossSpawns()
    {
        foreach (SceneInfo map in maps.Values)
        {
            IReadOnlyList<MonsterSpawn> inferred = FixedBossSpawnHelper.Spawns(this, map);
            if (inferred.Count == 0) continue;

            HashSet<int> ids = inferred.Select(spawn => spawn.MonsterId).ToHashSet();
            // 同一地图模板的固定点替换不完整快照，避免旧点与新点重复生成。
            map.Spawns.RemoveAll(spawn => ids.Contains(spawn.MonsterId));
            map.Spawns.AddRange(inferred);
            foreach (MonsterSpawn spawn in inferred)
                AddMonsterCoverage(spawn.Key, map.InstanceId, map.SceneId, spawn.MonsterId,
                    spawn.X, spawn.Y, spawn.Count, spawn.RespawnSeconds, spawn.Source,
                    spawn.SourceKind, true, [],
                    $"固定地图模板坐标复用，配置周期{spawn.RespawnSeconds}秒");
        }
    }

    /// <summary>为岁典夺宝（副本30000）启用本地生命周期 BOSS 目录，去重原清单中的重复禁用候选。</summary>
    private void AddReliveSysFbSpawns()
    {
        foreach (SceneInfo map in maps.Values.Where(map =>
                     ReliveSysFbHelper.IsMap(map.InstanceId, map.SceneId)))
        {
            IReadOnlyList<MonsterSpawn> spawns = ReliveSysFbHelper.Spawns(this, map);
            if (spawns.Count == 0) continue;
            // 原 monster-spawns.json 中 12 条 273001-273008 候选全部禁用且含 4 条重复扫描；
            // 这里统一替换为 ReliveSysFbBase.bossInfos 去重后的 8 只 BOSS，原始清单保留供审计。
            HashSet<int> replaced = spawns.Select(spawn => spawn.MonsterId).ToHashSet();
            map.Spawns.RemoveAll(spawn => replaced.Contains(spawn.MonsterId));
            map.Spawns.AddRange(spawns);
            foreach (MonsterSpawn spawn in spawns)
                AddMonsterCoverage(spawn.Key, map.InstanceId, map.SceneId, spawn.MonsterId,
                    spawn.X, spawn.Y, spawn.Count, spawn.RespawnSeconds, spawn.Source,
                    spawn.SourceKind, true, [],
                    "岁典夺宝本地生命周期：每场副本每只BOSS生成一次；死亡后不单独重生，清场后的下一次入场重建");
            UIMessage.SendUIMsg($"岁典夺宝BOSS目录：场景 {map.InstanceId}/{map.SceneId} 启用 {spawns.Count} 只BOSS（273001-273008）。");
        }
    }

    /// <summary>启动时核对悬赏档位的可运行刷新与普通地图入口；缺失时告警但不关闭活动。</summary>
    /// <remarks>只读取已经通过模板、网格和生命周期校验的刷新；地图关联本身不代表已有可运行怪物。</remarks>
    private void ReportBountySpawnCoverage()
    {
        JsonElement[] rules = OpenServerBenefitsHelper.BountyRules(this);
        bool allCovered = rules.Length > 0;
        foreach (JsonElement rule in rules)
        {
            HashSet<int> bosses = rule.GetProperty("bossId").EnumerateArray()
                .Select(value => value.GetInt32()).ToHashSet();
            HashSet<int> types = rule.GetProperty("fbType").EnumerateArray()
                .Select(value => value.GetInt32()).ToHashSet();
            // 悬赏需要反复击杀；一次性实体、不可进入地图或错误副本类型都不能算作覆盖。
            bool covered = maps.Values.Any(map => types.Contains(map.InstanceType) &&
                MonsterWarrantHelper.Spawns(this, map).Any(spawn => bosses.Contains(spawn.MonsterId) &&
                    spawn.Count > 0 && spawn.RespawnSeconds > 0) &&
                MapEntryHelper.GetBlockers(this, map).Length == 0);
            if (covered) continue;
            allCovered = false;
            UIMessage.SendUIMsg($"首领悬赏67第{rule.GetProperty("index").GetInt32()}档缺少可进入且持续刷新的目标" +
                $"（{string.Join(",", bosses.Order())}），活动仍开放但该档可能无法推进；请核对 Data/monster-coverage-report.json。");
        }
        if (!allCovered)
            UIMessage.SendUIMsg("首领悬赏67刷怪覆盖存在缺口；此项仅为诊断告警，不影响活动下发、查询或领奖。");
    }

    /// <summary>生成所有副本场景的刷怪状态，并区分来源目录和本地密度布点。</summary>
    /// <param name="catalog">带来源声明的刷新目录。</param>
    /// <param name="densityRules">本地密度规则及固定随机种子。</param>
    /// <param name="densityMapCount">实际应用密度规则的地图数。</param>
    /// <param name="densityEntityCount">相对原清单净新增的小怪数。</param>
    private void WriteMonsterCoverageReport(JsonElement catalog, MonsterDensityRules densityRules,
        int densityMapCount, int densityEntityCount)
    {
        string destination = Path.Combine(AppContext.BaseDirectory, "Data", "monster-coverage-report.json");
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.WriteAllText(temporary, JsonSerializer.Serialize(new
            {
                generatedAt = DateTimeOffset.UtcNow,
                note = catalog.TryGetProperty("note", out JsonElement note) ? note.GetString() : "",
                ruleFile = "Data/monster-spawns.json",
                densityRule = new
                {
                    file = "Data/local-monster-density-rules.json",
                    enabled = densityRules.Enabled,
                    minStep = densityRules.MinStep,
                    maxStep = densityRules.MaxStep,
                    minComponentWalkableCells = densityRules.MinComponentWalkableCells,
                    maxGeneratedEntitiesPerMap = densityRules.MaxGeneratedEntitiesPerMap,
                    seed = densityRules.Seed,
                    appliedMapCount = densityMapCount,
                    addedSmallMonsterCount = densityEntityCount,
                    generatedSmallMonsterCount = maps.Values.Sum(map => map.Spawns
                        .Where(spawn => spawn.SourceKind == "local-random-grid-step").Sum(spawn => spawn.Count)),
                    note = "明确的本地规则：沿用已有小怪模板及重生周期，在出生点/原小怪锚定的可走连通区按随机5至7格步长铺点；不代表原服刷怪配置。"
                },
                mapCount = maps.Count,
                configuredMapCount = maps.Values.Count(map => map.Spawns.Count > 0),
                slotCount = maps.Values.Sum(map => map.Spawns.Sum(spawn => spawn.Count)),
                entries = monsterCoverage,
                maps = maps.Values.OrderBy(map => map.InstanceId).ThenBy(map => map.SceneId).Select(map => new
                {
                    instanceId = map.InstanceId, sceneId = map.SceneId, map.MapName,
                    slotCount = map.Spawns.Sum(spawn => spawn.Count),
                    localDensityMonsterCount = map.Spawns.Where(spawn =>
                        spawn.SourceKind == "local-random-grid-step").Sum(spawn => spawn.Count),
                    status = map.Spawns.Count > 0 ? "具有可运行的有来源布置" : "没有可运行刷新依据",
                    note = "无刷新依据不等于原服无怪；主城和专属玩法需结合真实机制判断。",
                    sources = map.Spawns.Select(spawn => spawn.Source).Distinct(),
                    spawns = map.Spawns
                })
            }, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, destination, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
