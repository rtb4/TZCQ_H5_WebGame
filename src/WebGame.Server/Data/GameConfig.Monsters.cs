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
                // 全部开放模式下这些副本已经允许所有人直接进入，若仍按“生命周期未接通”禁用，
                // 玩家进去只会看到空场；因此改用抓包记录里的真实坐标/数量/重生周期铺怪。
                if (!OpenAllInstances &&
                    (map.InstanceType is not (0 or 20) ||
                    !map.InstanceDefinition.TryGetProperty("isPublic", out JsonElement isPublic) ||
                    isPublic.GetInt32() != 1 ||
                    map.InstanceDefinition.TryGetProperty("cross", out JsonElement cross) && cross.GetInt32() != 0 &&
                    !SwordWallHelper.IsMap(instanceId, sceneId)))
                    blockers.Add("专属、私有或跨服副本生命周期尚未接通");
            }
            if (TryEntry("MonstersConfig", monsterId, out JsonElement template) &&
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
        AddMissingInstanceMonsterSeeds();
        AddPrivateInstanceMonsterSeeds();
        AddFixedBossSpawns();
        // 各大陆BOSS图(珊瑚夜宫400087~400089、逢魔山谷400093一类)在 NewLeadBossConfig/2 里
        // 写明了同图普通怪(夜宫刺客100055/夜宫战士101055)，但这些候选在抓包目录里全是缺坐标禁用，
        // 结果进图只有一只领主BOSS、小怪一只不刷；这里按该表把这批普通怪铺满本图连通区。
        AddWildLeadBossMinionSeeds();
        // 腾龙遗迹的四层台子 BOSS 在抓包目录里全部因“缺坐标/跨服生命周期未接通”被禁用，
        // 本服已开放这些副本，必须按客户端配置的台子坐标补种，否则进去只有空场。
        AddWastelandAbyssBossSeeds();
        // 神龙秘境·个人副本(32001/31106)在客户端配置里有 6 个 BOSS 台子坐标，
        // 但抓包目录里没有任何刷新记录，服务端不补种就是一张空图——玩家买完特权进去只能看见地板。
        AddShenlongPersonalBossSeeds();
        // 寻龙大典：屠龙战场(187001/26001)原服靠玩法动态刷「圣龙九子/太初圣龙」，
        // 本地服没有这条动态链路，图里一只都没有，寻龙只能直接进宝库、拿不到圣龙密钥。
        AddCrossSeekDragonSeeds();
        // 上古神龙五龙(39301~39305)在抓包目录里只有一条 39305（坐标 -1,-1 等于没落点），
        // DemonsBossShowConfig 却要求五只都在屠龙战场台子上，不补就是“面板五格只有一格有目标”。
        AddSlayDragonHolySeeds();
        // 万兽荒原倍率秘境(31001/31002/31003)的 BOSS 410101~410103 在抓包目录里整条被禁用，
        // 秘卷进去只有地板；坐标按场景中心最近可走格补种，生命周期由进图刷新接管。
        AddWildBeastBossSeeds();
        // 西游界第九重天·天庭(37009) 的 InstanceConfig 没有 minMapShowIds，原服靠玩法动态刷
        // 「2 名天庭神佛 + 28 只西游神妖 BOSS」；本服不补种就只落通用小怪占位。
        AddWestJourneyHeavenSeeds();
        // 万界争锋日常任务要采集「战备物资」、膜拜「皇帝雕像」、边城御敌要打「南蛮士兵」，
        // 这三类实体在原服由玩法动态生成，抓包目录和城池标记里都没有刷新点，本服不补种就是空场。
        AddCountryWarSeeds();
        // 121 族「冲锋陷阵1~3」（撼动神像200/600/1000次）统计 type=443 的四座城主雕像，
        // 而本国主城 31401~31407 的城内配置只有传送点和出生点、没有 type=1 图腾，
        // 不补一座就永远计数为 0；每城按皇帝雕像旁的通行格补一座终极城主雕像。
        AddCountryWarStatueSeeds();
        // 家族兜底必须在其余补种之后：只处理仍然一怪都没有的私有副本。
        if (OpenAllInstances)
        {
            AddFamilyFallbackSeeds();
            AddGenericFallbackSeeds();
            // 第十层的火龙神剑是采集物(MonstersConfig.type=18)，必须先摘出刷怪目录再补小怪，
            // 否则它会被当成普通怪刷出来，玩家只能砍它、永远拔不了剑。
            AddSwordTowerSwordSlot();
            // 神剑塔十层在通用兜底之后补：它们 isPublic=1 被通用规则跳过，而玩法必须靠杀怪攒积分。
            AddSwordTowerSeeds();
        }
        AddYaochiFairylandSpawns();
        AddYaochiShrineSpawns();
        // 世界BOSS(302001 混元麒麟 / 302002 玄阴·纯阳麒麟)在抓包目录里整条被禁用（缺坐标、
        // 跨服生命周期未接通），本服开放后进去只有空场，面板的复生倒计时也没有实体可读。
        AddWorldLeaderBossSeeds();
        // 武神殿·个人赛的集结地（26011/260005）原本没有任何刷新点，进去只能站着；
        // 本服没有别的玩家当对手，改为铺三只「法象BOSS」当机器人陪练。
        AddSingleValhallaArenaSeeds();
        // 所有专门补种跑完后仍然一怪没有的副本（379/380 是 isPublic=1，被家族/通用兜底跳过），
        // 统一在这里补场，保证“全部开放”下每张能进的图都有怪可打。
        if (OpenAllInstances)
            AddPublicEmptyInstanceSeeds();
        (int densityMapCount, int densityEntityCount) = ApplyMonsterDensity(densityRules);
        ApplyReliveWait();
        ReportBountySpawnCoverage();
        WriteMonsterCoverageReport(catalog, densityRules, densityMapCount, densityEntityCount);
        int groups = maps.Values.Count(map => map.Spawns.Count > 0);
        int slots = maps.Values.Sum(map => map.Spawns.Sum(spawn => spawn.Count));
        UIMessage.SendUIMsg($"怪物刷新目录：{groups:N0} 个副本场景、{slots:N0} 个实体位置，未启用记录 {disabledRecords:N0} 条。");
        if (densityMapCount > 0)
            UIMessage.SendUIMsg($"普通地图小怪本地布点：{densityMapCount:N0} 张地图，重新分布并新增 {densityEntityCount:N0} 只。");
        UIMessage.SendUIMsg("全量刷怪覆盖与缺口：Data/monster-coverage-report.json。");
        // 全部开放后仍为空场的副本按类型汇总一条，便于继续核对是缺模板还是本就不该有怪。
        // 主城/村庄(type20)按设计不刷怪，单独一行，不与“该有怪却没怪”的战斗副本混在一起。
        SceneInfo[] emptyMaps = [.. maps.Values.Where(map => map.Spawns.Count == 0)];
        static string Summarize(IEnumerable<SceneInfo> items) =>
            string.Join("，", items.GroupBy(map => map.InstanceType).OrderByDescending(group => group.Count())
                .Take(8).Select(group => $"type{group.Key}×{group.Count():N0}"));
        SceneInfo[] emptyTowns = [.. emptyMaps.Where(map => map.InstanceType == 20)];
        SceneInfo[] emptyBattles = [.. emptyMaps.Where(map => map.InstanceType != 20)];
        if (emptyTowns.Length > 0)
            UIMessage.SendUIMsg($"主城/村庄按设计不刷怪 {emptyTowns.Length:N0} 个：{Summarize(emptyTowns)}。");
        if (emptyBattles.Length > 0)
            UIMessage.SendUIMsg($"仍为空场的战斗副本 {emptyBattles.Length:N0} 个：{Summarize(emptyBattles)}。");
        else
            UIMessage.SendUIMsg("战斗副本空场已清零：全部可进入副本均有刷怪点。");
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
            if (monsterIds.Any(id => !TryEntry("MonstersConfig", id, out _)))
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

    /// <summary>
    /// 寻龙大典（CrossSeekDragonConfig）的战场与宝库补种。
    /// 原服节奏是「每日 11/13/15/17/19 点各刷 1 只太初圣龙(610010)」「用寻龙宝图必定发现圣龙九子(610001~610009)」
    /// 「圣龙巢穴/宫殿常驻圣龙护法(610011)，击杀给大量圣龙密钥」。本地服没有这条动态刷怪链路，
    /// 187001 与三张宝库图都是空场，寻龙里既碰不到龙子/圣龙、开箱也没有密钥来源。
    /// 这里按配置补静态刷怪点：九子各 1 只、太初圣龙 1 只（7200 秒≈原服两小时一轮的整点节奏）、
    /// 巢穴与宫殿各 4 只圣龙护法。
    /// </summary>
    private void AddCrossSeekDragonSeeds()
    {
        int seeded = 0;
        if (maps.TryGetValue((187001, 26001), out SceneInfo? battle))
        {
            (int X, int Y)[] cells = SpreadCells(battle, 10);
            for (int index = 0; index < cells.Length; index++)
            {
                int monsterId = index == 9 ? 610010 : 610001 + index;
                if (battle.Spawns.Any(spawn => spawn.MonsterId == monsterId))
                    continue;
                int respawn = monsterId == 610010 ? 7200 : 1800;
                string key = $"cross-seek-dragon:{monsterId}";
                battle.Spawns.Add(new MonsterSpawn(monsterId, cells[index].X, cells[index].Y, 0)
                {
                    Key = key,
                    Source = "CrossSeekDragonConfig",
                    SourceKind = "client-config",
                    Count = 1,
                    RespawnSeconds = respawn
                });
                AddMonsterCoverage(key, 187001, 26001, monsterId, cells[index].X, cells[index].Y, 1, respawn,
                    "CrossSeekDragonConfig", "client-config", true, [],
                    monsterId == 610010
                        ? "太初圣龙：原服每天11/13/15/17/19点各一只，本服按7200秒周期重生"
                        : "圣龙九子：原服用寻龙宝图必定发现，本服常驻并在1800秒后重生");
                seeded++;
            }
        }
        foreach (int cave in (int[])[301002, 301003])
        {
            if (!maps.TryGetValue((cave, cave), out SceneInfo? map))
                continue;
            if (map.Spawns.Any(spawn => spawn.MonsterId == 610011))
                continue;
            (int X, int Y)[] cells = SpreadCells(map, 4);
            foreach ((int X, int Y) cell in cells)
            {
                map.Spawns.Add(new MonsterSpawn(610011, cell.X, cell.Y, 0)
                {
                    Key = $"cross-seek-dragon-guard:{cave}",
                    Source = "CrossSeekDragonConfig/3",
                    SourceKind = "client-config",
                    Count = 1,
                    RespawnSeconds = 300
                });
                AddMonsterCoverage($"cross-seek-dragon-guard:{cave}", cave, cave, 610011, cell.X, cell.Y, 1, 300,
                    "CrossSeekDragonConfig/3", "client-config", true, [],
                    "圣龙护法：原服在巢穴/宫殿常驻，击杀掉落大量圣龙密钥；本服300秒重生");
                seeded++;
            }
        }
        if (seeded > 0)
            UIMessage.SendUIMsg($"寻龙大典：补种圣龙九子/太初圣龙/圣龙护法 {seeded} 只。");
    }

    /// <summary>
    /// 上古神龙五龙补种（屠龙战场 187001/26001）。
    /// 抓包目录里这张图只有一条 <c>39305 寂灭虚龙</c>，而且坐标是 -1,-1（无效落点）；
    /// 而客户端「上古神龙 / 屠龙圣皇」面板按 <c>DemonsBossShowConfig/1~5</c> 画五格：
    /// 39301 无相应龙、39302 焚宇烛龙、39303 太初祖龙、39304 归墟青龙、39305 寂灭虚龙，
    /// 每格都带台子坐标与 16/21 点两班重生。缺四只时面板一半是空的、归属与伤害排名永远产生不了。
    /// 这里按该表的 location 补种，重生交给 resetTime 对应的整点复活。
    /// </summary>
    private void AddSlayDragonHolySeeds()
    {
        if (!maps.TryGetValue((187001, 26001), out SceneInfo? battle))
            return;
        JsonElement table = Table("DemonsBossShowConfig");
        (int X, int Y)[] spare = [];
        int seeded = 0;
        foreach (string key in (string[])["1", "2", "3", "4", "5"])
        {
            if (!table.TryGetProperty(key, out JsonElement show) || show.ValueKind != JsonValueKind.Object ||
                !show.TryGetProperty("monIds", out JsonElement mon) || mon.ValueKind != JsonValueKind.Number)
                continue;
            int monsterId = mon.GetInt32();
            if (monsterId <= 0)
                continue;
            // 原来那条 -1,-1 的占位刷新会被当成“已铺”而漏补，且坐标不是台子位置；
            // 这里统一清掉同号刷新点再按 DemonsBossShowConfig 的台子坐标重建，保持幂等。
            battle.Spawns.RemoveAll(spawn => spawn.MonsterId == monsterId);
            int x = -1, y = -1;
            if (show.TryGetProperty("location", out JsonElement location) &&
                location.ValueKind == JsonValueKind.Array && location.GetArrayLength() >= 2)
            {
                x = location[0].GetInt32();
                y = location[1].GetInt32();
            }
            if (!battle.IsWalkable(x, y))
            {
                if (spare.Length == 0)
                    spare = SpreadCells(battle, 5);
                (x, y) = spare[seeded % Math.Max(1, spare.Length)];
            }
            string seedKey = $"slay-dragon-holy:{monsterId}";
            battle.Spawns.Add(new MonsterSpawn(monsterId, x, y, 0)
            {
                Key = seedKey,
                Source = "DemonsBossShowConfig/" + key,
                SourceKind = "client-config",
                Count = 1,
                RespawnClockHours = [16, 21]
            });
            AddMonsterCoverage(seedKey, 187001, 26001, monsterId, x, y, 1, 21600,
                "DemonsBossShowConfig/" + key, "client-config", true, [],
                "上古神龙：按 DemonsBossShowConfig 台子坐标常驻，每日 16/21 点两班重生");
            seeded++;
        }
        if (seeded > 0)
            UIMessage.SendUIMsg($"上古神龙：屠龙战场补种 {seeded} 只（39301~39305 按台子坐标）。");
    }

    /// <summary>在整图上均匀取若干个互不重合的可走格，用于同图多只 BOSS 的落点。</summary>
    /// <param name="map">目标场景。</param>
    /// <param name="count">需要的位置数量。</param>
    /// <returns>至多 count 个位置；可走格不足时按实际数量返回。</returns>
    private static (int X, int Y)[] SpreadCells(SceneInfo map, int count)
    {
        (int X, int Y)[] cells = MonsterWarrantHelper.ReachableMapCells(map).ToArray();
        if (cells.Length == 0 || count <= 0)
            return [];
        List<(int X, int Y)> picked = [];
        int step = Math.Max(1, cells.Length / count);
        for (int index = 0; index < cells.Length && picked.Count < count; index += step)
            picked.Add(cells[index]);
        for (int index = 0; index < cells.Length && picked.Count < count; index++)
            if (!picked.Contains(cells[index]))
                picked.Add(cells[index]);
        return picked.ToArray();
    }

    /// <summary>
    /// 万兽荒原三档倍率秘境（31001/31002/31003）各补一只 BOSS：410101/410102/410103。
    /// 坐标取场景中心最近的可走格；不做周期重生（RespawnSeconds=0），
    /// 由 EnterSceneAsync 的进图刷新保证“只要进入这个地图就有一只满血BOSS”。
    /// </summary>
    private void AddWildBeastBossSeeds()
    {
        int seeded = 0;
        foreach (int instanceId in (int[])[31001, 31002, 31003])
        {
            if (!maps.TryGetValue((instanceId, instanceId), out SceneInfo? map))
                continue;
            if (!TryEntry("InstanceConfig", instanceId,
                    out JsonElement conf) ||
                !conf.TryGetProperty("minMapShowIds", out JsonElement ids) ||
                ids.ValueKind != JsonValueKind.Array)
                continue;
            foreach (JsonElement value in ids.EnumerateArray())
            {
                int monsterId = value.GetInt32();
                if (map.Spawns.Any(spawn => spawn.MonsterId == monsterId))
                    continue;
                (int x, int y) = BeastArenaCell(map);
                map.Spawns.Add(new MonsterSpawn(monsterId, x, y, 0)
                {
                    Key = $"wild-beast-boss:{instanceId}",
                    Source = $"InstanceConfig/{instanceId}/minMapShowIds",
                    SourceKind = "client-config",
                    Count = 1,
                    RespawnSeconds = 0
                });
                AddMonsterCoverage($"wild-beast-boss:{instanceId}", instanceId, map.SceneId, monsterId, x, y, 1, 0,
                    $"InstanceConfig/{instanceId}/minMapShowIds", "client-config", true, [],
                    "抓包记录缺少刷新坐标，落点取场景中心最近可走格；进图即刷新，无周期重生");
                seeded++;
            }
        }
        if (seeded > 0)
            UIMessage.SendUIMsg($"万兽荒原倍率秘境：按场景中心补种 BOSS {seeded} 只（进图即刷新）。");
    }

    /// <summary>
    /// 万界争锋城池补种：日常任务要采集的战备物资(784007)、要膜拜的皇帝雕像(784006)、
    /// 边城御敌要击杀的南蛮士兵(784005)在原服由玩法动态刷出，抓包目录里没有任何刷新点，本服不补则城池全是空场。
    /// 落点必须跟随任务自己的引导坐标：SystemTypeTaskConfig 121 族 type119 三行的 controlTarget.pos
    /// 给出了每条任务“前往”按钮的准确位置（七座主城各一份），目标刷在别处时任务追踪会到场扑空。
    /// 数量取该任务的 target（物资5、雕像1、士兵10），全部按60秒重生供每日反复完成。
    /// </summary>
    private void AddCountryWarSeeds()
    {
        JsonElement families = Table("SystemTypeTaskConfig");
        if (families.ValueKind != JsonValueKind.Object ||
            !families.TryGetProperty("121", out JsonElement family) || family.ValueKind != JsonValueKind.Object)
            return;
        int seeded = 0;
        Dictionary<int, int> seededByMonster = new();
        foreach (JsonProperty group in family.EnumerateObject())
        {
            if (group.Value.ValueKind != JsonValueKind.Object) continue;
            foreach (JsonProperty task in group.Value.EnumerateObject())
            {
                JsonElement row = task.Value;
                if (row.ValueKind != JsonValueKind.Object ||
                    !row.TryGetProperty("type", out JsonElement kind) || !kind.TryGetInt32(out int type) || type != 119)
                    continue;
                int monsterId = row.TryGetProperty("param", out JsonElement param) ? param.GetInt32() : 0;
                int need = row.TryGetProperty("target", out JsonElement target) ? target.GetInt32() : 0;
                if (monsterId <= 0 || need <= 0 ||
                    !row.TryGetProperty("controlTarget", out JsonElement control) ||
                    !control.TryGetProperty("pos", out JsonElement points) || points.ValueKind != JsonValueKind.Array)
                    continue;
                foreach (JsonElement point in points.EnumerateArray())
                {
                    if (point.ValueKind != JsonValueKind.Object) continue;
                    int fbId = point.TryGetProperty("fbId", out JsonElement fb) ? fb.GetInt32() : 0;
                    int x = point.TryGetProperty("posX", out JsonElement px) ? px.GetInt32() : 0;
                    int y = point.TryGetProperty("posY", out JsonElement py) ? py.GetInt32() : 0;
                    if (fbId <= 0) continue;
                    foreach ((int instanceId, int sceneId) in maps.Keys.Where(key => key.Item1 == fbId).ToArray())
                    {
                        if (!maps.TryGetValue((instanceId, sceneId), out SceneInfo? map)) continue;
                        List<(int X, int Y)> cells;
                        try { cells = MonsterWarrantHelper.ReachableMapCells(map); }
                        catch (Exception error)
                        {
                            UIMessage.SendUIMsg($"万界争锋城池 {instanceId}/{sceneId} 取通行格失败：{error.Message}");
                            continue;
                        }
                        if (cells.Count == 0) continue;
                        // 从全图可走格里挑离任务引导坐标最近的若干格，保证“前往”落地即见目标。
                        (int X, int Y)[] ordered = [.. cells.OrderBy(cell =>
                            (long)(cell.X - x) * (cell.X - x) + (long)(cell.Y - y) * (cell.Y - y))];
                        int added = SeedCountryWarTarget(map, instanceId, monsterId, need, ordered);
                        seeded += added;
                        seededByMonster[monsterId] = seededByMonster.GetValueOrDefault(monsterId) + added;
                    }
                }
            }
        }
        if (seeded > 0)
            UIMessage.SendUIMsg($"万界争锋城池：按任务引导坐标补种皇帝雕像/战备物资/南蛮士兵 {seeded} 处（{string.Join("，", seededByMonster.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}×{pair.Value}"))}）。");
    }

    /// <summary>
    /// 本国主城(31401~31407)补一座终极城主雕像(784008)，作为 121 族「冲锋陷阵」撼动神像的统计目标。
    /// 落点取每城皇帝雕像旁三个身位最近的通行格，避免和膜拜目标重叠。
    /// </summary>
    private void AddCountryWarStatueSeeds()
    {
        const int statue = 784008;
        int seeded = 0;
        foreach ((int instanceId, int sceneId) in maps.Keys.OrderBy(key => key.Item1).ToArray())
        {
            if (instanceId is < 31401 or > 31407) continue;
            if (!maps.TryGetValue((instanceId, sceneId), out SceneInfo? map)) continue;
            if (map.Spawns.Any(spawn => spawn.MonsterId == statue)) continue;
            (int X, int Y) anchor = (map.Columns / 2, map.Rows / 2);
            MonsterSpawn? emperor = map.Spawns
                .FirstOrDefault(spawn => spawn.MonsterId == 784006 && spawn.X >= 0 && spawn.Y >= 0);
            if (emperor != null) anchor = (emperor.X, emperor.Y);
            List<(int X, int Y)> cells;
            try { cells = MonsterWarrantHelper.ReachableMapCells(map); }
            catch (Exception error)
            {
                UIMessage.SendUIMsg($"万界争锋城池 {instanceId}/{sceneId} 取城主雕像落点失败：{error.Message}");
                continue;
            }
            if (cells.Count == 0) continue;
            (int X, int Y) at = cells.OrderBy(cell =>
                (long)(cell.X - anchor.X - 3) * (cell.X - anchor.X - 3) +
                (long)(cell.Y - anchor.Y) * (cell.Y - anchor.Y)).First();
            string key = $"country-war-statue:{instanceId}";
            const int respawn = 30;
            map.Spawns.Add(new MonsterSpawn(statue, at.X, at.Y, 0)
            {
                Key = key, Source = "SystemTypeTaskConfig/121/1/4/statue", SourceKind = "local-layout",
                Count = 1, RespawnSeconds = respawn
            });
            AddMonsterCoverage(key, instanceId, sceneId, statue, at.X, at.Y, 1, respawn,
                "SystemTypeTaskConfig/121/1/4/statue", "local-layout", true, [],
                "本国主城城主雕像，撼动神像任务计数目标");
            seeded++;
            UIMessage.SendUIMsg($"万界争锋城池 {instanceId} 补入城主雕像(784008) @{at.X},{at.Y}。");
        }
        if (seeded > 0)
            UIMessage.SendUIMsg($"万界争锋城池：本国主城补入城主雕像 {seeded} 座（冲锋陷阵撼动神像目标）。");
    }

    /// <summary>在指定场景按离引导坐标由近及远补齐一种国战实体；已有同模板时保持原配置不动。</summary>
    /// <param name="map">目标场景。</param><param name="instanceId">副本编号。</param>
    /// <param name="monsterId">模板编号。</param><param name="count">要补的数量。</param>
    /// <param name="cells">按离任务引导坐标由近及远排序的通行格。</param><returns>实际补入数量。</returns>
    private int SeedCountryWarTarget(SceneInfo map, int instanceId, int monsterId, int count, (int X, int Y)[] cells)
    {
        // 只认已落坐标的刷新点：目录里还留着一批 x/y=-1 的未启用候选记录，
        // 按模板编号去重会把雕像当成“已存在”而整类跳过，城里照样看不到皇帝。
        // 城池里本来就由 InstanceConfig/xxx/minMapShowIds 刷了一个皇帝雕像(784006)，但落点固定(71,64)，
        // 与任务引导坐标(95,60)差二十多格，玩家点“前往”到场自然看不到皇帝。
        // 这里不重复刷第二只，而是把已有那只搬到引导坐标最近的通行格上；离得近的保持原样。
        MonsterSpawn? existing = map.Spawns.FirstOrDefault(spawn => spawn.MonsterId == monsterId && spawn.X >= 0 && spawn.Y >= 0);
        if (existing != null)
        {
            (int nearX, int nearY) = cells[0];
            long far = (long)(existing.X - nearX) * (existing.X - nearX) + (long)(existing.Y - nearY) * (existing.Y - nearY);
            if (far <= 64) return 0;
            int at = map.Spawns.IndexOf(existing);
            map.Spawns[at] = existing with
            {
                X = nearX, Y = nearY, Stationary = true,
                Source = existing.Source + "+country-war-align"
            };
            UIMessage.SendUIMsg($"万界争锋城池 {instanceId} 的 {monsterId} 由 {existing.X},{existing.Y} 对齐到任务引导点 {nearX},{nearY}。");
            return 1;
        }
        const int respawn = 60;
        for (int index = 0; index < count; index++)
        {
            (int x, int y) = cells[Math.Min(index, cells.Length - 1)];
            string key = $"country-war:{instanceId}:{monsterId}:{index}";
            map.Spawns.Add(new MonsterSpawn(monsterId, x, y, 0)
            {
                Key = key, Source = $"SystemTypeTaskConfig/121/{monsterId}", SourceKind = "local-layout",
                Count = 1, RespawnSeconds = respawn
            });
            AddMonsterCoverage(key, instanceId, map.SceneId, monsterId, x, y, 1, respawn,
                $"SystemTypeTaskConfig/121/{monsterId}", "local-layout", true, [],
                $"任务引导坐标旁最近通行格，死亡后{respawn}秒重生");
        }
        return count;
    }

    /// <summary>倍率秘境是斗兽场式单房间，BOSS 落在离场景中心最近的可走格。</summary>
    /// <param name="map">目标场景。</param>
    /// <returns>可用刷怪坐标。</returns>
    private static (int X, int Y) BeastArenaCell(SceneInfo map) =>
        MonsterWarrantHelper.ReachableMapCells(map)
            .OrderBy(point => (long)(point.X - map.Columns / 2) * (point.X - map.Columns / 2) +
                (long)(point.Y - map.Rows / 2) * (point.Y - map.Rows / 2))
            .FirstOrDefault();

    /// <summary>
    /// 腾龙遗迹四层共 15 个台子，每台一只 BOSS（CrossAbyssFbConfig 的 eightBossId），坐标取同一条配置的 pos。
    /// 台子位置不可走时退到离它最近的可走格，保证玩家进层就能打到台子 BOSS。
    /// 重生周期取 600 秒：这是活动 BOSS，不该像小怪那样一分钟满血回来。
    /// </summary>
    private void AddWastelandAbyssBossSeeds()
    {
        int seeded = 0;
        foreach (JsonProperty layer in Table("CrossAbyssFbConfig").EnumerateObject())
        foreach (JsonProperty scene in layer.Value.EnumerateObject())
        {
            JsonElement conf = scene.Value;
            if (!conf.TryGetProperty("fbId", out JsonElement fb) || !fb.TryGetInt32(out int fbId) ||
                !conf.TryGetProperty("sceneId", out JsonElement sc) || !sc.TryGetInt32(out int sceneId) ||
                !conf.TryGetProperty("eightBossId", out JsonElement boss) || !boss.TryGetInt32(out int bossId))
                continue;
            if (!maps.TryGetValue((fbId, sceneId), out SceneInfo? map))
                continue;
            if (map.Spawns.Any(spawn => spawn.MonsterId == bossId))
                continue;
            (int x, int y) = AbyssBossCell(map, conf);
            map.Spawns.Add(new MonsterSpawn(bossId, x, y, 0)
            {
                Key = $"wasteland-abyss-boss:{fbId}",
                Source = $"CrossAbyssFbConfig/{layer.Name}/{scene.Name}",
                SourceKind = "client-config",
                Count = 1,
                RespawnSeconds = 600
            });
            AddMonsterCoverage($"wasteland-abyss-boss:{fbId}", fbId, sceneId, bossId, x, y, 1, 600,
                $"CrossAbyssFbConfig/{layer.Name}/{scene.Name}", "client-config", true, [],
                "台子坐标取自同一配置的pos；死亡后600秒重生，属于本服活动BOSS规则");
            seeded++;
        }
    }

    /// <summary>取台子坐标；不可走时在同图可走格里找离它最近的一格。</summary>    /// <param name="map">台子所在场景。</param><param name="conf">台子配置。</param>
    /// <returns>可用的刷怪坐标。</returns>
    private static (int X, int Y) AbyssBossCell(SceneInfo map, JsonElement conf)
    {
        int px = map.Columns / 2, py = map.Rows / 2;
        if (conf.TryGetProperty("pos", out JsonElement pos) && pos.GetArrayLength() >= 2)
        {
            px = pos[0].GetInt32();
            py = pos[1].GetInt32();
        }
        if (map.IsWalkable(px, py))
            return (px, py);
        (int X, int Y) best = (px, py);
        long bestDistance = long.MaxValue;
        foreach ((int X, int Y) cell in MonsterWarrantHelper.ReachableMapCells(map))
        {
            long distance = (long)(cell.X - px) * (cell.X - px) + (long)(cell.Y - py) * (cell.Y - py);
            if (distance >= bestDistance)
                continue;
            bestDistance = distance;
            best = cell;
        }
        return best;
    }

    /// <summary>
    /// 神龙秘境·个人副本(32001/31106)预置 3 只大爆 BOSS。
    /// 台子坐标取自 ShenlongjindiBossConfig 的 pos（262001~262003 即三只大爆），
    /// 座标不可走时退到同图最近的可走格；重生周期取 1800 秒，
    /// 对应 BaseConfig 的“每日 1 次、每次刷新 3 只”节奏，不给小怪式秒刷。
    /// </summary>
    private void AddShenlongPersonalBossSeeds()
    {
        if (!maps.TryGetValue((32001, 31106), out SceneInfo? map))
            return;
        if (map.Spawns.Count > 0)
            return;
        int seeded = 0;
        foreach (JsonProperty boss in Table("ShenlongjindiBossConfig").EnumerateObject())
        {
            if (seeded >= 3)
                break;
            JsonElement conf = boss.Value;
            if (!conf.TryGetProperty("id", out JsonElement id) || !id.TryGetInt32(out int bossId))
                continue;
            // 只取前三只：BaseConfig 明确“每次刷新 3 只大爆 BOSS”，后三只是另一轮候选。
            if (bossId is < 262001 or > 262003)
                continue;
            (int x, int y) = AbyssBossCell(map, conf);
            string key = $"shenlong-personal-boss:{bossId}";
            map.Spawns.Add(new MonsterSpawn(bossId, x, y, 0)
            {
                Key = key, Source = $"ShenlongjindiBossConfig/{boss.Name}", SourceKind = "client-config",
                Count = 1, RespawnSeconds = 1800
            });
            AddMonsterCoverage(key, map.InstanceId, map.SceneId, bossId, x, y, 1, 1800,
                $"ShenlongjindiBossConfig/{boss.Name}", "client-config", true, [],
                "坐标取自同一配置的pos；神龙秘境每日刷新3只大爆BOSS，本地取1800秒重生");
            seeded++;
        }
    }


    /// <summary>读取觉醒试炼/进阶「前往指定地图杀怪」任务的目标数，按场景号取最大目标。</summary>
    /// <remarks>这些任务 targets 600~10000，是判断 4000xx 副本该铺多少怪的唯一权威依据。</remarks>
    /// <returns>场景号到杀怪目标数的映射；无杀怪任务时为空。</returns>
    private Dictionary<int, int> TrialKillTargets()
    {
        Dictionary<int, int> targets = [];
        foreach (JsonProperty property in Table("GodsTransformTaskConfig").EnumerateObject())
        {
            JsonElement task = property.Value;
            if (!task.TryGetProperty("target", out JsonElement targetNode) ||
                !targetNode.TryInt32(out int target) || target < 100)
                continue;
            if (!task.TryGetProperty("targetScene", out JsonElement scenes) ||
                scenes.ValueKind != JsonValueKind.Array)
                continue;
            foreach (JsonElement scene in scenes.EnumerateArray())
                if (scene.TryGetProperty("sceneId", out JsonElement id) && id.TryInt32(out int sceneId))
                    targets[sceneId] = Math.Max(targets.GetValueOrDefault(sceneId), target);
        }
        return targets;
    }

    /// <remarks>云顶/焚罪/时凝裂谷(400017/400023/400031)、咒怨古冢(400019)、雾隐迷踪(400021)、
    /// 灼魂祭坛(400025)、古神祭坛(400027)与后续七至十一大陆超级打宝副本
    /// (400029/400033/400035/400037/400039/400040)的抓包候选全部因缺少已确认刷新坐标被禁用；
    /// 同系列 400009/400015/400016/400018 已按 100xxx/101xxx 模板正常布点
    /// （副本号尾数与模板号尾数一致，各副本的100xxx/101xxx均为type=11且地图可走格充足）。
    /// 此处按 MonstersConfig 已确认的 type=11 模板补齐两颗本地种子，属于本服本地布点规则，
    /// 不伪造原服观测坐标。
    /// 觉醒试炼/进阶章节(第12章起)要求的 400041/400043/400044/400048~400056 等副本
    /// 也不在任何抓包刷新依据中，导致主线杀怪任务无法完成；因此改为覆盖 400001~400199
    /// 的全部实例副本：有模板就补种子，缺模板的副本(400089~400092 等)跳过而不中断启动。</remarks>
    private void AddMissingInstanceMonsterSeeds()
    {
        // 觉醒试炼/进阶章节(第12章起)的“前往某地图杀怪”任务目标动辄 600~10000 只，
        // 这些 4000xx 副本在抓包目录里没有刷新点，旧实现每图只补 100xxx/101xxx 各 1 只，
        // 15 秒重生也只有 8 只/分钟，实机表现为“进图只有一两只怪，杀怪进度几乎不涨”。
        // 这里按任务 target 反推密度：每 40 只目标一份、单模板 4~30 份，铺满整张连通区。
        Dictionary<int, int> trialTargets = TrialKillTargets();
        foreach (SceneInfo map in maps.Values.Where(value => value.InstanceId == value.SceneId &&
                     value.InstanceId is >= 400001 and <= 400199))
        {
            // 已经有真实或本地小怪种子的地图保持原目录，避免重复铺点。
            if (map.Spawns.Any(spawn => IsSmallMonster(spawn.MonsterId)))
                continue;
            int suffix = map.InstanceId - 400000;   // 400019 → 19
            int[] monsterIds = [100000 + suffix, 101000 + suffix];
            // 缺少已确认模板的副本不进入本地推断，避免用不存在的模板伪造刷怪。
            if (monsterIds.Any(id => !TryEntry("MonstersConfig", id, out _) ||
                    !IsSmallMonster(id)))
                continue;
            if (trialTargets.TryGetValue(map.InstanceId, out int killTarget))
            {
                int copies = Math.Clamp((killTarget + 39) / 40, 4, 30);
                AddRealmDensitySeed(map, [(monsterIds[0], copies, 15), (monsterIds[1], copies, 15)],
                    $"GodsTransformTaskConfig 试炼杀怪 target={killTarget}；MonstersConfig/{monsterIds[0]}/{monsterIds[1]}");
                continue;
            }
            List<(int X, int Y)> reachable = MonsterWarrantHelper.ReachableMapCells(map)
                .OrderBy(point => (long)(point.X - map.Columns / 2) * (point.X - map.Columns / 2) +
                    (long)(point.Y - map.Rows / 2) * (point.Y - map.Rows / 2))
                .Take(monsterIds.Length).ToList();
            if (reachable.Count != monsterIds.Length)
                continue;
            for (int index = 0; index < monsterIds.Length; index++)
            {
                (int x, int y) = reachable[index];
                string key = $"local-instance-seed:{map.InstanceId}:{monsterIds[index]}";
                string source = $"MonstersConfig/{monsterIds[index]}；同系列副本本地补齐";
                map.Spawns.Add(new MonsterSpawn(monsterIds[index], x, y, 0)
                {
                    Key = key, Source = source, SourceKind = "local-instance-template-inference",
                    Count = 1,
                    // 同系列400009/400015/400016/400018抓包记录的重生周期均为15秒。
                    RespawnSeconds = 15
                });
                AddMonsterCoverage(key, map.InstanceId, map.SceneId, monsterIds[index], x, y, 1, 15,
                    source, "local-instance-template-inference", true, [],
                    "同系列副本抓包记录的重生周期为15秒；本地种子沿用该周期");
            }
        }
    }

    /// <summary>
    /// 为封神圣界五图与盘古凭证图补入本地可杀怪种子：原清单的候选因为type62私有或
    /// type18个人副本生命周期未接通全部禁用，玩家进入后地图空无一怪；这些图已由
    /// 本地公共场景承载并放行进入，怪物本体和数量都来自固定配置，只按中心连通区
    /// 可通行格确定本地落点，重生周期沿用同系列本地15秒小怪/60秒BOSS规则。
    /// </summary>
    private void AddPrivateInstanceMonsterSeeds()
    {
        JsonElement sacred = Table("SacredCondConfig");
        for (int instance = 26401; instance <= 26405; instance++)
        {
            SceneInfo? map = maps.Values.FirstOrDefault(value =>
                value.InstanceId == instance && value.SceneId == instance);
            string key = instance.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (map is null || !sacred.TryGetProperty(key, out JsonElement entry) ||
                !entry.TryGetProperty("monsterData", out JsonElement monsters))
                continue;
            // 守护者清单取自 SacredCondConfig.monsterData，但 posX/posY 是原服另一套大图坐标
            // （-13~430 × 1~229），与本图 map20054 的 144×128 网格、48×32 单格尺寸都不重合：
            // 十组坐标逐点核对全部不可通行（九组直接越界），照搬只会把守护者推到图外或吸附到
            // 同一角落，仍然是“全刷在一块”。这里只取怪物本体，落点改由本图中心连通区
            // 等间隔铺开，十只守护者分散在整张圣界图上；重生仍按单次挑战（0 秒）处理。
            int[] guardians = [.. monsters.EnumerateArray()
                .Where(row => row.TryGetProperty("monsterId", out JsonElement node) && node.TryInt32(out _))
                .Select(row => row.GetProperty("monsterId").GetInt32())];
            AddPrivateSeed(map, guardians, 1, 0,
                $"SacredCondConfig/{instance}/monsterData", "local-sacred-seed");
        }
        // 轮回地狱 / 血煞魔狱 / 幽冥鬼域：转生野外图，原服靠动态刷新铺满整张图。
        // 旧实现每张图只按 minMapShowIds 各补 1 份（血煞 8 只、幽冥每层 7 只），且
        // respawn 被 reliveWait 拉成 3 分钟：实机就是「只有几只、全堆在一起、打完空地」。
        // 这里按「小怪多份等距铺满整张图 + BOSS 单独一枚」重建，小怪 15 秒、BOSS 按实例周期。
        (int Instance, (int MonsterId, int Copies, int Respawn)[] Entries)[] tokenMaps =
        [
            // 轮回地狱两层：39041~39043 小怪、39044 精英；39045 赤血魔君在专属层 52003。
            (52001, [(39041, 14, 15), (39042, 14, 15), (39043, 14, 15), (39044, 2, 60)]),
            (52002, [(39051, 14, 15), (39052, 14, 15), (39053, 14, 15), (39054, 2, 60)]),
            (52003, [(39055, 1, 60)]),
            // 血煞魔狱：39061~39064 原住民，39065~39068 四天王各一枚。
            (52004, [(39061, 16, 15), (39062, 16, 15), (39063, 16, 15), (39064, 2, 60),
                     (39065, 1, 60), (39066, 1, 60), (39067, 1, 60), (39068, 1, 60)]),
            (52008, [(39069, 1, 60)]),
            // 幽冥鬼域三层：每层三种幽魂 + 一只精英，再加本层三只 BOSS。
            (52010, [(39081, 12, 15), (39082, 12, 15), (39083, 12, 15), (39084, 2, 60),
                     (39085, 1, 60), (39086, 1, 60), (39087, 1, 60)]),
            (52011, [(39088, 12, 15), (39089, 12, 15), (39090, 12, 15), (39091, 2, 60),
                     (39092, 1, 60), (39093, 1, 60), (39094, 1, 60)]),
            (52012, [(39095, 12, 15), (39096, 12, 15), (39097, 12, 15), (39098, 2, 60),
                     (39099, 1, 60), (39100, 1, 60), (39101, 1, 60)])
        ];
        foreach ((int instance, (int MonsterId, int Copies, int Respawn)[] entries) in tokenMaps)
        {
            SceneInfo? map = maps.Values.FirstOrDefault(value =>
                value.InstanceId == instance && value.SceneId == instance);
            if (map is not null)
                AddRealmDensitySeed(map, entries,
                    $"InstanceConfig/{instance}/minMapShowIds与MonstersConfig");
        }
        // 法象/始祖BOSS：实例公开但cross1，旧规则把客户端目录canEnter置false；
        // 放行后也必须能在目的地见到真实BOSS，故按InstanceConfig.minMapShowIds补种子。
        for (int instance = 403001; instance <= 403020; instance++)
        {
            SceneInfo? map = maps.Values.FirstOrDefault(value =>
                value.InstanceId == instance && value.SceneId == instance);
            if (map is null || !map.InstanceDefinition.TryGetProperty("minMapShowIds", out JsonElement bosses) ||
                bosses.ValueKind != JsonValueKind.Array)
                continue;
            int[] ids = [.. bosses.EnumerateArray()
                .Where(row => row.TryInt32(out _)).Select(row => row.GetInt32())
                .Where(id => TryEntry("MonstersConfig", id, out _))];
            AddPrivateSeed(map, ids, 1, 60,
                $"InstanceConfig/{instance}/minMapShowIds", "local-dharma-boss-seed");
        }
        // 十二大陆之后的高级大陆地图（西游界、至尊BOSS、天穹龙阙/修罗龙渊/淬神龙城、
        // 洪荒山海、镇狱龙殿、创世域/灭界域）原服候选刷怪坐标无效、被判“专属副本生命周期
        // 尚未接通”而全部禁用；这些InstanceConfig都有真实minMapShowIds和已配置怪物模板，
        // 本服按公共场景承载，统一按minMapShowIds补本地种子，落点按连通区可通行格计算。
        AddHighLandMinMapSeeds();
        // 修罗龙渊/阴阳龙庭/淬神龙城/镇狱龙殿/创世域/灭界域的BOSS数量写在各自玩法表里
        // （4/3/4/4/1 只），复活时间也有独立口径；通用补种只会每模板摆 1 只并写死 60 秒，
        // 面板上的「存活 x/4」和「N秒后复活」都对不上，这里按玩法表重摆。
        AddHighlandFamilyBossSeeds();
        // 雷池禁地：InstanceConfig 26601/26611~26614 的 minMapShowIds 都把四只守护兽全列了一遍，
        // 通用补种会给每间房摆上四只（主城也摆），面板与实景的「守护兽数量」必然不对。
        // 这里改成主城不放怪、26611~26614 各摆自己那一只，落点取房间中心最近的通行格。
        AddLeichijindiSeeds();
        // 西游界前八重天按 WestJourneyFbConfig 的 bossIds 与小怪层信息单独铺：
        // 面板「存活情况 X/Y」的 Y 就是 bossIds 的数量，服务端多铺会变成一堆分身。
        AddWestJourneyLayerSeeds();
        // 封神大世界/封神战场/封神试炼的普通怪在 GodWorldMapConfig.smallMonster 里逐图列明，
        // 原来只按 minMapShowIds 补了 BOSS，进图只有几只首领、面板「刷新小怪」全是 0 只。
        AddGodWorldMinionSeeds();
        // 五行地狱五十层同样落在 AddHighLandMinMapSeeds 的等间隔取点里，三只鬼王会被摊到
        // map10310 的角落；这里按层重摆为出生点正前方的“鬼王台”，并统一按 reliveWait 复活。
        AddWuxingHellSeeds();
        // 混沌之地七境五层（201101~201705）在原服由玩法服务按 CommonNpcFbConfig[205..211].bossId
        // 生成混沌鬼王，InstanceConfig 里没有 minMapShowIds，因此上面两条补种都补不到；
        // 五行·圣魂石(10010)/混沌石(10011)只挂在这些鬼王的 award 上，不摆怪就永远不掉。
        AddChaosLandSeeds();
        // 神识幻境36401（InstanceConfig: type0/isPublic1/isAuto1 个人挂机图）的minMapShowIds
        // 列出130129/120165/120166/283111，但本地刷怪候选全禁用且场景无出生点，进图空场不刷怪。
        // 按minMapShowIds补本地种子，群怪用4份密度保证挂机即可战斗。
        AddSingleMinMapSeed(36401, 4);
        // 神龙大陆主线试炼七图（LandMainlineMapEnterConfig 1~7 → 31350~31356）每个 minMapShowIds
        // 只列了双首领（268xx/270xx/271xx），同族的普通怪（type=0，号紧挨双首领）没有任何刷怪
        // 候选，进图就只剩两只首领、整张图空旷，表现为“怪数量不对”。这里按同族小怪模板铺满图。
        AddMainlandTrialSeeds();
        // 武道之巅 31601~31606 的台位怪：monster-spawns.json 里 750 条 WarGodPeakDrop/4300xx 候选
        // 全部是「缺坐标 + 专属副本生命周期未接通」的禁用行，进图空场、面板 5 个台位没有可打的 BOSS，
        // 也就是玩家说的「神牌不刷新」。这里按 WarGodPeakFb 每层的 pos 落点铺台位怪，
        // 复活时刻跟 WarGodPeakBaseConfig.refreshTime 同一张整点表。
        AddWarGodPeakSeeds();
    }

    /// <summary>武道之巅台位怪：WarGodPeakFb 每层 5 台，按 pos 落点并按刷新整点表复活。</summary>
    /// <remarks>
    /// WarGodPeakFb 是「副本号 → 台号 → {index,monId,pos,reward}」两层表（31601~31606 各 5 台，
    /// 共 30 个台位，monId 430001~430030）。原服由玩法服务动态投放，抓包只留下缺坐标的禁用候选，
    /// 本服必须自己摆：坐标直取配置 pos，落点再经可通行格就近校正；复活时间不支持固定秒数，
    /// 改用 WarGodPeakBaseConfig.refreshTime（0~18、22、23 点）作整点刷新，
    /// 这样「神牌」与面板 50/6 的刷新时刻是同一套时间。
    /// </remarks>
    private void AddWarGodPeakSeeds()
    {
        JsonElement floors = Table("WarGodPeakFb");
        if (floors.ValueKind != JsonValueKind.Object)
            return;
        int[] clockHours = WarGodPeakRefreshHours();
        JsonElement monsters = Table("MonstersConfig");
        int mapsSeeded = 0, monstersSeeded = 0;
        foreach (JsonProperty floor in floors.EnumerateObject())
        {
            if (!int.TryParse(floor.Name, out int fbId) || floor.Value.ValueKind != JsonValueKind.Object)
                continue;
            SceneInfo? map = maps.Values.FirstOrDefault(value =>
                value.InstanceId == fbId && value.SceneId == fbId);
            if (map is null)
            {
                UIMessage.SendLogger($"武道之巅台位补种：{fbId} 没有场景，跳过。");
                continue;
            }
            List<(int X, int Y)> cells = MonsterWarrantHelper.ReachableMapCells(map);
            if (cells.Count == 0)
                continue;
            HashSet<(int X, int Y)> used = [.. map.Spawns.Select(spawn => (spawn.X, spawn.Y))];
            int before = map.Spawns.Count;
            foreach (JsonProperty stage in floor.Value.EnumerateObject())
            {
                JsonElement row = stage.Value;
                if (row.ValueKind != JsonValueKind.Object || 
                    !row.TryGetProperty("monId", out JsonElement mon) || !mon.TryGetInt32(out int monId) || monId <= 0)
                    continue;
                if (!monsters.TryGetProperty(monId.ToString(System.Globalization.CultureInfo.InvariantCulture), out _))
                    continue;
                int index = row.TryGetProperty("index", out JsonElement idx) && idx.TryGetInt32(out int parsed)
                    ? Math.Max(1, parsed) : 1;
                int x = 0, y = 0;
                if (row.TryGetProperty("pos", out JsonElement pos) && pos.ValueKind == JsonValueKind.Array)
                {
                    int[] pair = [.. pos.EnumerateArray()
                        .Where(value => value.ValueKind == JsonValueKind.Number).Select(value => value.GetInt32())];
                    if (pair.Length >= 2) { x = pair[0]; y = pair[1]; }
                }
                if (map.Spawns.Any(spawn =>
                        spawn.MonsterId == monId && spawn.Key.StartsWith("local-wargod-peak:", StringComparison.Ordinal)))
                    continue;
                (int X, int Y) point = NearestFree(cells, used, (x, y));
                used.Add(point);
                string key = $"local-wargod-peak:{fbId}:{index}";
                map.Spawns.Add(new MonsterSpawn(monId, point.X, point.Y, 0)
                {
                    Key = key,
                    Source = $"WarGodPeakFb/{fbId}/{index}",
                    SourceKind = "local-wargod-peak-seed",
                    Count = 1,
                    RespawnSeconds = 0,
                    RespawnClockHours = clockHours
                });
                AddMonsterCoverage(key, fbId, fbId, monId, point.X, point.Y, 1, 0,
                    $"WarGodPeakFb/{fbId}/{index}", "local-wargod-peak-seed", true, [],
                    clockHours.Length == 0
                        ? "WarGodPeakBaseConfig.refreshTime 缺失，按一次性投放处理"
                        : $"按 WarGodPeakBaseConfig.refreshTime 整点刷新（{string.Join('/', clockHours)} 点）");
                monstersSeeded++;
            }
            if (map.Spawns.Count == before)
                continue;
            mapsSeeded++;
            UIMessage.SendLogger($"武道之巅台位补种：{fbId} 台位怪 +{map.Spawns.Count - before} 只，" +
                $"整点刷新 [{string.Join(',', clockHours)}]，本图怪物总数 {map.Spawns.Count}。");
        }
        if (mapsSeeded != 0)
            UIMessage.SendLogger($"武道之巅台位补种自检：{mapsSeeded} 层共 {monstersSeeded} 个台位怪。");
    }

    /// <summary>读取 WarGodPeakBaseConfig.refreshTime 的整点小时表，供台位怪按整点刷新。</summary>
    /// <returns>升序小时数组；缺失时为空。</returns>
    private int[] WarGodPeakRefreshHours()
    {
        if (!Table("WarGodPeakBaseConfig").TryGetProperty("refreshTime", out JsonElement rows) ||
            rows.ValueKind != JsonValueKind.Array)
            return [];
        List<int> hours = [];
        foreach (JsonElement row in rows.EnumerateArray())
        {
            if (row.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement cell in row.EnumerateArray())
                {
                    if (cell.ValueKind == JsonValueKind.Number && cell.TryGetInt32(out int hour) &&
                        hour is >= 0 and <= 23)
                    {
                        hours.Add(hour);
                        break;
                    }
                }
            }
            else if (row.ValueKind == JsonValueKind.Number && row.TryGetInt32(out int single) &&
                single is >= 0 and <= 23)
                hours.Add(single);
        }
        return [.. hours.Distinct().Order()];
    }

    /// <summary>西游界前八重天按 WestJourneyFbConfig 逐层铺 BOSS 与小怪，复活周期照配置正文。</summary>
    /// <remarks>
    /// 面板「存活情况 X/Y」由客户端按 <c>WestJourneyFbConfig.bossIds</c> 逐只统计 1/93 回包的
    /// <c>relieveTime</c>，Y 就是 bossIds 条数（芭蕉洞 6、火焰山 8、花果山 2）。旧实现按
    /// <c>InstanceConfig.minMapShowIds</c> 每只铺 4 份、60 秒复活，于是进图是一堆分身、
    /// 面板写 120/360 分钟却一分钟就重刷。这里改为每只 BOSS 恰好一份，复活时间取正文
    /// 的 120 分钟（前五重天）与 360 分钟（跨服三重天）；前五重天另有两只小怪，20 分钟。
    /// </remarks>
    private void AddWestJourneyLayerSeeds()
    {
        JsonElement monsters = Table("MonstersConfig");
        foreach (JsonProperty row in Table("WestJourneyFbConfig").EnumerateObject())
        {
            JsonElement entry = row.Value;
            if (!entry.TryGetProperty("fbId", out JsonElement fb) || !fb.TryInt32(out int fbId) ||
                fbId is < 37001 or > 37008)
                continue;
            int index = entry.TryGetProperty("index", out JsonElement order) && order.TryInt32(out int value)
                ? value : fbId - 37000;
            int sceneId = entry.TryGetProperty("sceneId", out JsonElement scene) && scene.TryInt32(out int id)
                ? id : fbId;
            SceneInfo? map = maps.Values.FirstOrDefault(item =>
                item.InstanceId == fbId && item.SceneId == sceneId);
            if (map is null || !entry.TryGetProperty("bossIds", out JsonElement bossIds) ||
                bossIds.ValueKind != JsonValueKind.Array)
                continue;
            int[] bosses = [.. bossIds.EnumerateArray().Where(item => item.TryInt32(out _))
                .Select(item => item.GetInt32())
                .Where(id => monsters.TryGetProperty(
                    id.ToString(System.Globalization.CultureInfo.InvariantCulture), out _))
                .Distinct()];
            if (bosses.Length == 0)
                continue;
            int bossRespawn = index <= 5 ? 7200 : 21600;
            AddPrivateSeed(map, bosses, 1, bossRespawn,
                $"WestJourneyFbConfig/{row.Name}/bossIds", "local-west-journey-boss-seed");
            // 前五重天的 bossInfo 写明小怪名（翠云山土地公/罗刹侍女一类），
            // 模板就排在 BOSS 族之后，type=0；跨服三重天没有小怪行，不补。
            if (index > 5)
                continue;
            int last = bosses.Max();
            int[] minions = [.. new[] { last + 1, last + 2 }.Where(candidate =>
                monsters.TryGetProperty(candidate.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    out JsonElement template) &&
                template.TryGetProperty("type", out JsonElement type) && type.TryInt32(out int kind) && kind == 0)];
            if (minions.Length > 0)
                AddPrivateSeed(map, minions, 6, 1200,
                    $"WestJourneyFbConfig/{row.Name}/bossInfo小怪", "local-west-journey-minion-seed");
        }
    }

    /// <summary>封神大世界七城与封神试炼七重天按 GodWorldMapConfig.smallMonster 铺普通怪。</summary>
    /// <remarks>
    /// 面板「刷新BOSS / 刷新小怪」和地图上的「x只」徽标都读 UserFb 的 100 号实体数量回包，
    /// 数量来源是场景里真实存在的实体。旧实现只按 minMapShowIds 补了三只首领，
    /// smallMonster 列出的 9~14 只小怪一只都没铺，面板「刷新小怪」永远是 0 只。
    /// 复活周期与首领同用副本 reliveWait（3 分钟）。
    /// </remarks>
    private void AddGodWorldMinionSeeds()
    {
        JsonElement monsters = Table("MonstersConfig");
        int planted = 0;
        List<string> summary = [];
        foreach (JsonProperty row in Table("GodWorldMapConfig").EnumerateObject())
        {
            JsonElement entry = row.Value;
            if (!entry.TryGetProperty("fbId", out JsonElement fb) || !fb.TryInt32(out int fbId) ||
                !entry.TryGetProperty("sceneId", out JsonElement scene) || !scene.TryInt32(out int sceneId))
                continue;
            SceneInfo? map = maps.Values.FirstOrDefault(item =>
                item.InstanceId == fbId && item.SceneId == sceneId);
            if (map is null || !entry.TryGetProperty("smallMonster", out JsonElement small) ||
                small.ValueKind != JsonValueKind.Array)
                continue;
            int[] minions = [.. small.EnumerateArray().Where(item => item.TryInt32(out _))
                .Select(item => item.GetInt32())
                .Where(id => monsters.TryGetProperty(
                    id.ToString(System.Globalization.CultureInfo.InvariantCulture), out _))
                .Distinct()];
            if (minions.Length == 0)
                continue;
            int before = map.Spawns.Count;
            AddPrivateSeed(map, minions, 4, 180,
                $"GodWorldMapConfig/{row.Name}/smallMonster", "local-god-world-minion-seed");
            int added = map.Spawns.Count - before;
            planted += added;
            summary.Add($"{sceneId}({minions.Length}模板/{added}只)");
        }
        if (planted > 0)
            UIMessage.SendLogger($"封神大世界补种小怪：{summary.Count} 张图共 {planted} 只 —— {string.Join("、", summary)}。");
    }

    /// <summary>为单张有minMapShowIds但无本地种子的场景补本地刷怪种子。</summary>
    private void AddSingleMinMapSeed(int instance, int copies)
    {
        JsonElement monsters = Table("MonstersConfig");
        SceneInfo? map = maps.Values.FirstOrDefault(value =>
            value.InstanceId == instance && value.SceneId == instance);
        if (map is null || !map.InstanceDefinition.TryGetProperty("minMapShowIds", out JsonElement ids) ||
            ids.ValueKind != JsonValueKind.Array)
            return;
        int[] valid = [.. ids.EnumerateArray()
            .Where(value => value.TryInt32(out _)).Select(value => value.GetInt32())
            .Where(id => monsters.TryGetProperty(
                id.ToString(System.Globalization.CultureInfo.InvariantCulture), out _))
            .Distinct()];
        if (valid.Length == 0)
            return;
        AddPrivateSeed(map, valid, copies, 60,
            $"InstanceConfig/{instance}/minMapShowIds", "local-single-map-seed");
    }

    /// <summary>十二大陆之后各高级大陆地图族的实例号范围；与AccHighClassConfig的大陆归属一致。</summary>
    private static readonly (int Low, int High)[] HighLandRanges =
    [
        (37001, 37009),   // 西游界九图（含天庭）
        (401021, 401072), // 十二至十八大陆至尊BOSS图
        (31701, 31716),   // 天穹龙阙
        (31801, 31804),   // 修罗龙渊
        (61001, 61004),   // 淬神龙城
        (31901, 31905),   // 洪荒山海
        (40001, 40002),   // 镇狱龙殿
        (70001, 70036),   // 创世域/灭界域
        // 本批放行的传送目标（MapEntryHelper.IsLocalFairyland）：原服跨服/专用结算图，
        // 本服按公共场景承载。放行入口后按InstanceConfig.minMapShowIds补真实BOSS种子，
        // 否则进图空场。九重天劫26300~26308与五行地狱200002无minMapShowIds，补种逻辑自动跳过。
        (187001, 187001), // 屠龙战场
        (199001, 199003), // 神龙禁地三层
        (406001, 406109), // 登仙台
        (405101, 405145), // 天罚殿
        (31051, 31060),   // 体力BOSS万兽荒原六层（minMapShowIds 410001~410030）
        (31001, 31003),   // 万兽秘卷倍率秘境31001/31002/31003（minMapShowIds 410101~410103）
        (31501, 31501),   // 武道之巅入口
        (31601, 31610),   // 武道之巅1~10层（minMapShowIds 430001+）
        // 五行地狱50层的minMapShowIds是3501xx/3502xx…3505xx三组BOSS模板，
        // 苍天神域族26701~26708各自列出6只7811xx守卫；原清单候选全部禁用，
        // 放行入口后不补种子会进空图。
        (200101, 200110), // 五行地狱·葵水十层
        (200201, 200210), // 五行地狱·青木十层
        (200301, 200310), // 五行地狱·离火十层
        (200401, 200410), // 五行地狱·厚土十层
        (200501, 200510), // 五行地狱·庚金十层
        (26701, 26708)    // 苍天神域/先天秘境/荒古禁地/混沌遗迹（本服+跨服）
    ];

    /// <summary>为高阶大陆地图按InstanceConfig.minMapShowIds补本地刷怪种子；只处理真实存在的场景。</summary>
    private void AddHighLandMinMapSeeds()
    {
        // 全部开放模式下所有副本实例都可能被进入，不能再按固定范围补种，否则新放开的图全部空场。
        // InstanceConfig 的每个 minMapShowIds 都对应原服该副本的 BOSS 模板，逐实例补一颗本地种子。
        if (OpenAllInstances)
        {
            foreach (JsonProperty instance in Table("InstanceConfig").EnumerateObject())
                if (int.TryParse(instance.Name, System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out int id))
                    AddMinMapSeed(id);
            return;
        }
        foreach ((int low, int high) in HighLandRanges)
            for (int instance = low; instance <= high; instance++)
                AddMinMapSeed(instance);
    }

    /// <summary>雷池禁地：26611~26614 每间房只摆自己那只守护兽，主城 26601 不摆怪。</summary>
    /// <remarks>
    /// 复活周期取该房 InstanceConfig.reliveWait（3分钟），与面板 S1/16 回包同一口径。
    /// 「极品奖励」里的 [雷帝]々戟魂/甲魂/龙魂/帝魂只挂在这四只守护兽的 award 上，
    /// 每房一只才不会出现“同图四只守护兽、掉落串味、数量对不上”。
    /// </remarks>
    private void AddLeichijindiSeeds()
    {
        int seeded = 0;
        foreach (int fbId in LeichijindiHelper.BossFbIds)
        {
            SceneInfo? map = maps.Values.FirstOrDefault(value =>
                value.InstanceId == fbId && value.SceneId == fbId);
            if (map is null)
            {
                UIMessage.SendLogger($"雷池禁地：{fbId} 没有场景，跳过补种。");
                continue;
            }
            int bossId = LeichijindiHelper.BossId(this, fbId);
            if (bossId <= 0)
                continue;
            int respawn = LeichijindiHelper.RespawnSeconds(this, fbId);
            if (respawn <= 0)
                respawn = 60;
            // map10253 中央是雷池水面/祭台，网格上不可站立；先前按「场景中心最近通行格」取点会落到
            // 池心或隔断区，人走过去既看不到也点不到。改与五行地狱/混沌之地同一口径：
            // 以出生点为准、在该连通可达格里取出生点正前方 8 格，保证进图就能走到怪面前。
            List<(int X, int Y)> cells = MonsterWarrantHelper.ReachableMapCells(map);
            if (cells.Count == 0)
            {
                UIMessage.SendLogger($"雷池禁地：{fbId} 没有可达通行格，跳过补种。");
                continue;
            }
            (int X, int Y)? born = Born(map);
            (int X, int Y) entry = born ?? SilentFbHelper.NearestWalkable(map, map.BornX, map.BornY);
            (int X, int Y) anchor = (entry.X, entry.Y - 8);
            map.Spawns.RemoveAll(spawn => spawn.Key.StartsWith($"local-leichijindi:{fbId}:", StringComparison.Ordinal));
            monsterCoverage.RemoveAll(row => row["instanceId"] is int id && id == fbId &&
                row["sourceKind"] is string kind && kind == "local-leichijindi-seed");
            HashSet<(int X, int Y)> used = [.. map.Spawns.Select(spawn => (spawn.X, spawn.Y))];
            (int x, int y) = NearestFree(cells, used, anchor);
            string key = $"local-leichijindi:{fbId}:{bossId}";
            map.Spawns.Add(new MonsterSpawn(bossId, x, y, 0)
            {
                Key = key, Source = $"LeichijindiConfig/{fbId}/boss",
                SourceKind = "local-leichijindi-seed", Count = 1, RespawnSeconds = respawn,
                RespawnClockHours = []
            });
            AddMonsterCoverage(key, fbId, fbId, bossId, x, y, 1, respawn,
                $"LeichijindiConfig/{fbId}/boss", "local-leichijindi-seed", true, [],
                $"出生点正前方8格最近可达点，死亡后{respawn}秒复活（InstanceConfig.reliveWait）");
            UIMessage.SendLogger($"雷池禁地：{fbId} 守护兽 {bossId} 落点 {x},{y}（出生 {entry.X},{entry.Y}）。");
            seeded++;
        }
        UIMessage.SendUIMsg($"雷池禁地：守护兽补种 {seeded}/4 间（26611~26614 各 1 只，主城 26601 不放怪）。");
    }

    /// <summary>按单个实例的minMapShowIds补本地BOSS种子；无配置或无有效怪物模板时跳过。</summary>
    /// <param name="instance">副本实例号。</param>
    private void AddMinMapSeed(int instance)
    {
        JsonElement monsters = Table("MonstersConfig");
        // 高阶大陆图通常InstanceId==SceneId；本批放行的跨服图(屠龙/神龙禁地/登仙台)
        // 场景号与实例号不同，按实例号兜底取场景，才能补上真实BOSS种子避免空场。
        SceneInfo? map = maps.Values.FirstOrDefault(value =>
            value.InstanceId == instance && value.SceneId == instance) ??
            maps.Values.FirstOrDefault(value => value.InstanceId == instance);
        if (map is null || !map.InstanceDefinition.TryGetProperty("minMapShowIds", out JsonElement ids) ||
            ids.ValueKind != JsonValueKind.Array)
            return;
        int[] valid = [.. ids.EnumerateArray()
            .Where(value => value.TryInt32(out _)).Select(value => value.GetInt32())
            .Where(id => monsters.TryGetProperty(
                id.ToString(System.Globalization.CultureInfo.InvariantCulture), out _))
            .Distinct()];
        if (valid.Length == 0)
            return;
        // BOSS类小数量每怪一只；西游界前八重天由 AddWestJourneyLayerSeeds 按 bossIds 单独铺，
        // 这里必须跳过，否则会再叠一套“每只BOSS四份、60秒复活”的旧种子，
        // 面板显示的数量和正文写的复活时间都对不上。
        if (instance is >= 37001 and <= 37008)
            return;
        // 雷池禁地主城 26601 与四间守护兽房 26611~26614 的 minMapShowIds 都写着四只守护兽，
        // 交给 AddLeichijindiSeeds 按「一房一只」摆，通用补种在这里必须让路。
        if (LeichijindiHelper.IsCenterFb(instance) || LeichijindiHelper.IsBossFb(instance))
            return;
        // 六族BOSS挑战图（修罗龙渊/阴阳龙庭/淬神龙城/镇狱龙殿/创世域/灭界域）由
        // AddHighlandFamilyBossSeeds 按玩法表摆放，数量与复活时间都不走这里的“每模板一只、60秒”。
        if (HighlandBossFamilyHelper.IsMap(instance))
            return;
        int copies = 1;
        // 神龙禁地1~3层(199001~199003)的 MonstersConfig.timePointStr 明确写「11,18点复活」，
        // 不能按通用60秒重生，否则击杀后一分钟就再刷，和面板上的整点时间对不上。
        bool shenlongPrison = instance is >= 199001 and <= 199003;
        AddPrivateSeed(map, valid, copies, shenlongPrison ? 0 : 60,
            $"InstanceConfig/{instance}/minMapShowIds", "local-highland-seed",
            shenlongPrison ? [11, 18] : null);
        if (shenlongPrison)
            UIMessage.SendUIMsg($"神龙禁地{instance - 199000}层：补种BOSS {valid.Length} 只，按11点/18点整点复活。");
    }

    /// <summary>按 NewLeadBossConfig 第2组给各大陆BOSS图补同图普通怪，避免进图只剩一只领主BOSS。</summary>
    /// <remarks>
    /// 该组每一行写着「普通怪模板 + 出现场景」（如珊瑚夜宫 400087~400089 的夜宫刺客100055/夜宫战士101055），
    /// 但 monster-spawns.json 里这些候选全部因缺坐标被禁用，本服必须按表补种才是「一只领主 + 一群小怪」。
    /// 只处理 400001~400200 且 InstanceId==SceneId 的大陆BOSS图；已有同模板刷点的图由密度补种自身跳过。
    /// </remarks>
    private void AddWildLeadBossMinionSeeds()
    {
        JsonElement table = Table("NewLeadBossConfig");
        if (table.ValueKind != JsonValueKind.Object ||
            !table.TryGetProperty("2", out JsonElement group) || group.ValueKind != JsonValueKind.Object)
            return;
        Dictionary<int, List<int>> byInstance = [];
        foreach (JsonProperty row in group.EnumerateObject())
        {
            if (row.Value.ValueKind != JsonValueKind.Object ||
                !row.Value.TryGetProperty("bossId", out JsonElement ids) || ids.ValueKind != JsonValueKind.Array ||
                !row.Value.TryGetProperty("scene", out JsonElement scenes) || scenes.ValueKind != JsonValueKind.Array)
                continue;
            int[] monsterIds = [.. ids.EnumerateArray()
                .Where(value => value.ValueKind == JsonValueKind.Number)
                .Select(value => value.GetInt32())];
            if (monsterIds.Length == 0) continue;
            foreach (JsonElement scene in scenes.EnumerateArray())
            {
                if (scene.ValueKind != JsonValueKind.Array) continue;
                foreach (JsonElement id in scene.EnumerateArray().Take(2))
                {
                    if (id.ValueKind != JsonValueKind.Number || !id.TryGetInt32(out int instanceId))
                        continue;
                    if (instanceId is < 400001 or > 400200) continue;
                    if (!byInstance.TryGetValue(instanceId, out List<int>? list))
                        byInstance[instanceId] = list = [];
                    foreach (int monsterId in monsterIds)
                        if (!list.Contains(monsterId))
                            list.Add(monsterId);
                }
            }
        }
        int mapsSeeded = 0, monstersSeeded = 0;
        foreach (SceneInfo map in maps.Values.Where(value => value.InstanceId == value.SceneId))
        {
            if (!byInstance.TryGetValue(map.InstanceId, out List<int>? monsterIds) || monsterIds.Count == 0)
                continue;
            (int MonsterId, int Copies, int Respawn)[] entries =
                [.. monsterIds.Select(id => (id, 8, 15))];
            int before = map.Spawns.Count;
            AddRealmDensitySeed(map, entries,
                $"NewLeadBossConfig/2 同图普通怪；InstanceConfig/{map.InstanceId}");
            int added = map.Spawns.Count - before;
            if (added == 0) continue;
            mapsSeeded++;
            monstersSeeded += added;
            UIMessage.SendLogger($"荒野小怪补种：{map.InstanceId} 怪[{string.Join(',', monsterIds)}] +{added} 只" +
                $"（本图怪物总数 {map.Spawns.Count}）");
        }
        if (mapsSeeded != 0)
            UIMessage.SendLogger($"荒野小怪补种自检：{mapsSeeded} 张大陆BOSS图补 {monstersSeeded} 只普通怪。");
    }

    /// <summary>
    /// 神龙大陆主线试炼七图的同族普通怪：每图双首领之外再铺一类（神龙宫殿三类）小怪。
    /// </summary>
    /// <remarks>
    /// 依据 MonstersConfig 的命名与编号连续性：双首领 267053/267054『天渊浴火』之后紧接
    /// 267055「天渊弓手」（type=0、lv9999），其余六图同型（267056/267057→267058、
    /// 267059/267060→267061、267062/267063→267064、267065/267066→267067、
    /// 270001/270002→270003、271001/271002→271003~271005）。
    /// 这些 type=0 模板在 monster-spawns/coverage 里从来没有任何候选或观测行，
    /// 即原服由主线玩法服务在这些图里刷的普通怪，本地不补种就永远是空图。
    /// 份数与重生沿用同类大陆图的普通怪口径（每类 8 份、15 秒重生），首领仍是每模板一只。
    /// </remarks>
    private void AddMainlandTrialSeeds()
    {
        int mapsSeeded = 0, monstersSeeded = 0;
        foreach ((int instance, int[] minions) in MainlandTrialMinions)
        {
            SceneInfo? map = maps.Values.FirstOrDefault(value =>
                value.InstanceId == instance && value.SceneId == instance);
            if (map is null)
            {
                UIMessage.SendLogger($"神龙大陆试炼小怪补种：{instance} 没有场景，跳过。");
                continue;
            }
            int before = map.Spawns.Count;
            AddRealmDensitySeed(map, [.. minions.Select(id => (id, 8, 15))],
                $"LandMainlineMapEnterConfig/{instance} 同族普通怪；InstanceConfig/{instance}/minMapShowIds");
            int added = map.Spawns.Count - before;
            if (added == 0)
                continue;
            mapsSeeded++;
            monstersSeeded += added;
            UIMessage.SendLogger($"神龙大陆试炼小怪补种：{instance} 小怪[{string.Join(',', minions)}] " +
                $"+{added} 只，本图怪物总数 {map.Spawns.Count}（首领每模板 1 只、普通怪每类 8 只15秒重生）。");
        }
        if (mapsSeeded != 0)
            UIMessage.SendLogger($"神龙大陆试炼小怪补种自检：{mapsSeeded} 张图共补 {monstersSeeded} 只普通怪。");
    }

    /// <summary>神龙大陆主线试炼七图的普通怪模板（副本号 → 同族 type=0 小怪模板）。</summary>
    private static readonly (int Instance, int[] Minions)[] MainlandTrialMinions =
    [
        (31350, [267055]),                  // 神龙天渊：天渊弓手
        (31351, [267058]),                  // 阴阳禁地：阴妖阳怪
        (31352, [267061]),                  // 修罗战界：持斧骸骨
        (31353, [267064]),                  // 人皇古城：古城刀兵
        (31354, [267067]),                  // 万灵兽域：暮森恶狼
        (31355, [270003]),                  // 九幽地狱：异种狱卒
        (31356, [271003, 271004, 271005])   // 神龙宫殿：双尾麒麟/侍龙虎精/四趾蛟龙
    ];

    /// <summary>五行地狱五十层的三只鬼王改按层摆成“鬼王台”，并统一按 reliveWait 复活。</summary>
    /// <remarks>
    /// 原服 200101~200510 的怪由玩法服务动态生成，抓包目录里没有任何观测坐标；
    /// 旧的等间隔取点把同一层三只鬼王摊到 map10310 的整张图（如一层 49,49/35,38/41,74），
    /// 玩家从出生点(51,78)进去要满图找怪，看起来就是“刷新坐标不对”。
    /// 这里固定在出生点正前方一片台子：中央一只、左右各一只，彼此相距约 7 格，
    /// 落点仍取最近可通行格并去重；复活周期取 InstanceConfig.reliveWait（3 分钟）。
    /// </remarks>
    private void AddWuxingHellSeeds()
    {
        JsonElement monsters = Table("MonstersConfig");
        int placedLayers = 0, placedMonsters = 0;
        foreach ((int low, int high) in WuxingHellRanges)
        {
            (int X, int Y)? familyBorn = null;
            for (int instance = low; instance <= high; instance++)
            {
                SceneInfo? map = maps.Values.FirstOrDefault(value =>
                    value.InstanceId == instance && value.SceneId == instance);
                if (map is null ||
                    !map.InstanceDefinition.TryGetProperty("minMapShowIds", out JsonElement ids) ||
                    ids.ValueKind != JsonValueKind.Array)
                    continue;
                // map10310 的 born0(51,78) 在网格上被判不可通行，hasDefaultBorn 因此为假；
                // 客户端进图仍按 Area.born 落人，锚点必须读原始 born 而不是只看可通行标记。
                // 离火十层 200310 自身没有 born，退回到同族其它层（同一张地图）的出生点。
                (int X, int Y)? born = Born(map) ?? familyBorn;
                if (born is not { } entry)
                    continue;
                familyBorn ??= entry;
                int[] valid = [.. ids.EnumerateArray()
                    .Where(value => value.TryInt32(out _)).Select(value => value.GetInt32())
                    .Where(id => monsters.TryGetProperty(
                        id.ToString(System.Globalization.CultureInfo.InvariantCulture), out _))
                    .Distinct()];
                if (valid.Length == 0)
                    continue;
                List<(int X, int Y)> cells = MonsterWarrantHelper.ReachableMapCells(map);
                if (cells.Count == 0)
                    continue;
                int respawn = (int)CombatEffectHelper.Number(map.InstanceDefinition, "reliveWait") * 60;
                if (respawn <= 0)
                    respawn = 60;
                (int X, int Y)[] anchors =
                    [(entry.X, entry.Y - 8), (entry.X - 7, entry.Y - 6), (entry.X + 7, entry.Y - 6)];
                // 旧的等间隔种子（local-highland-seed 等）先撤掉，否则同层会同时存在四散的鬼王。
                map.Spawns.RemoveAll(spawn => spawn.Key.Contains($":{instance}:", StringComparison.Ordinal) ||
                    spawn.Source.Contains($"/{instance}/", StringComparison.Ordinal));
                monsterCoverage.RemoveAll(row => row["instanceId"] is int id && id == instance &&
                    row["sourceKind"] is string kind && kind.StartsWith("local-", StringComparison.Ordinal));
                HashSet<(int X, int Y)> used = [.. map.Spawns.Select(spawn => (spawn.X, spawn.Y))];
                for (int index = 0; index < valid.Length; index++)
                {
                    (int X, int Y) point = NearestFree(cells, used, anchors[Math.Min(index, anchors.Length - 1)]);
                    used.Add(point);
                    string key = $"local-wuxing-hell:{instance}:{valid[index]}";
                    map.Spawns.Add(new MonsterSpawn(valid[index], point.X, point.Y, 0)
                    {
                        Key = key, Source = $"InstanceConfig/{instance}/minMapShowIds",
                        SourceKind = "local-wuxing-hell-seed", Count = 1, RespawnSeconds = respawn
                    });
                    AddMonsterCoverage(key, instance, instance, valid[index], point.X, point.Y, 1, respawn,
                        $"InstanceConfig/{instance}/minMapShowIds", "local-wuxing-hell-seed", true, [],
                        $"死亡后{respawn}秒重生（InstanceConfig.reliveWait）；三只鬼王以出生点为中心三角布点");
                    placedMonsters++;
                }
                placedLayers++;
            }
        }
        if (placedLayers > 0)
            UIMessage.SendUIMsg($"五行地狱：{placedLayers} 层按出生点重新摆布 {placedMonsters} 只鬼王（重合行时间 3 分钟）。");
    }

    /// <summary>六族BOSS挑战图按各自玩法表摆放BOSS，数量与复活时间由 HighlandBossFamilyHelper 统一给出口径。</summary>
    /// <remarks>
    /// 旧的通用补种对修罗龙渊/淬神龙城/镇狱龙殿只摆 1 只（玩法表写 4 只）、统一 60 秒复活，
    /// 阴阳龙庭三只又被等间隔摊到整张图；面板的「存活 x/4」与实际倒计时都对不上。
    /// 这里逐图撤掉 local-* 旧种子后按玩法表重摆：1 只落出生点正前方，3 只落三角台位，
    /// 4 只落“前中 + 左右 + 后排”的四方台位，落点仍取最近可达通行格并去重。
    /// </remarks>
    private void AddHighlandFamilyBossSeeds()
    {
        JsonElement monsters = Table("MonstersConfig");
        int placedMaps = 0, placedBosses = 0;
        foreach (IGrouping<int, SceneInfo> group in maps.Values
                     .Where(value => HighlandBossFamilyHelper.IsMap(value.InstanceId))
                     .GroupBy(value => value.InstanceId).ToArray())
        {
            int instance = group.Key;
            // 高阶大陆图通常 InstanceId==SceneId；万一登记了多个场景，优先取同号那张图。
            SceneInfo map = group.FirstOrDefault(value => value.SceneId == instance) ?? group.First();
            IReadOnlyList<HighlandBossFamilyHelper.FamilyBoss> bosses =
                HighlandBossFamilyHelper.Bosses(this, instance);
            if (bosses.Count == 0)
                continue;
            int respawn = HighlandBossFamilyHelper.RespawnSeconds(this, instance);
            if (respawn <= 0)
                respawn = 60;
            List<(int X, int Y)> cells = MonsterWarrantHelper.ReachableMapCells(map);
            if (cells.Count == 0)
            {
                UIMessage.SendLogger($"BOSS挑战图：{instance} 没有可达通行格，跳过补种。");
                continue;
            }
            (int X, int Y)? born = Born(map);
            (int X, int Y) entry = born ?? SilentFbHelper.NearestWalkable(map, map.BornX, map.BornY);
            // 先撤通用补种留下的 local-* 种子与对应覆盖行，避免同图既有一只四散的旧BOSS又有新台位。
            map.Spawns.RemoveAll(spawn => spawn.Key.Contains($":{instance}:", StringComparison.Ordinal) ||
                spawn.Source.Contains($"/{instance}/", StringComparison.Ordinal));
            monsterCoverage.RemoveAll(row => row["instanceId"] is int id && id == instance &&
                row["sourceKind"] is string kind && kind.StartsWith("local-", StringComparison.Ordinal));
            HashSet<(int X, int Y)> used = [.. map.Spawns.Select(spawn => (spawn.X, spawn.Y))];
            (int X, int Y)[] anchors = bosses.Count switch
            {
                1 => [(entry.X, entry.Y - 9)],
                3 => [(entry.X, entry.Y - 9), (entry.X - 8, entry.Y - 6), (entry.X + 8, entry.Y - 6)],
                _ => [(entry.X, entry.Y - 10), (entry.X - 9, entry.Y - 6),
                      (entry.X + 9, entry.Y - 6), (entry.X, entry.Y - 18)]
            };
            for (int index = 0; index < bosses.Count; index++)
            {
                HighlandBossFamilyHelper.FamilyBoss boss = bosses[index];
                if (!monsters.TryGetProperty(
                        boss.MonsterId.ToString(System.Globalization.CultureInfo.InvariantCulture), out _))
                    continue;
                (int X, int Y) point = NearestFree(cells, used, anchors[Math.Min(index, anchors.Length - 1)]);
                used.Add(point);
                string key = $"local-highland-family:{instance}:{boss.MonsterId}:{boss.Index}";
                string source = FamilyBossSource(instance);
                map.Spawns.Add(new MonsterSpawn(boss.MonsterId, point.X, point.Y, 0)
                {
                    Key = key, Source = source, SourceKind = "local-highland-family-seed",
                    Count = 1, RespawnSeconds = respawn, RespawnClockHours = []
                });
                AddMonsterCoverage(key, instance, map.SceneId, boss.MonsterId, point.X, point.Y, 1, respawn,
                    source, "local-highland-family-seed", true, [],
                    $"死亡后{respawn}秒复活（{FamilyBossRespawnSource(instance)}）；按玩法表同图 {bosses.Count} 只，以出生点为中心错开布点");
                placedBosses++;
            }
            placedMaps++;
        }
        if (placedMaps > 0)
            UIMessage.SendUIMsg($"BOSS挑战图：{placedMaps} 张图按玩法表重摆 {placedBosses} 只BOSS（修罗龙渊/淬神龙城/镇狱龙殿各4只，阴阳龙庭3只，创世域/灭界域1只）。");
    }

    /// <summary>六族BOSS的配置来源描述，写入覆盖报告便于逐图追溯。</summary>
    /// <param name="instance">副本号。</param>
    /// <returns>该族玩法表路径描述。</returns>
    private static string FamilyBossSource(int instance) => instance switch
    {
        >= 31801 and <= 31804 => $"StunRingFbConfig/{instance}/bossIds",
        >= 52013 and <= 52017 => $"InstanceConfig/{instance}/minMapShowIds + FairylandFbConfig/{instance}/relive",
        >= 61001 and <= 61004 => $"DivineForgeFbConfig/{instance}/monsterIds",
        >= 40001 and <= 40002 => $"HellDivineFbConfig/{instance}/monsterIds",
        _ => $"CreateAndDestroyWorldFbConfig/*/{instance}/monId"
    };

    /// <summary>复活秒数的配置出处描述。</summary>
    /// <param name="instance">副本号。</param>
    /// <returns>复活口径说明。</returns>
    private static string FamilyBossRespawnSource(int instance) =>
        instance is >= 52013 and <= 52017 ? "FairylandFbConfig.relive" : "InstanceConfig.reliveWait";

    /// <summary>读取场景配置里的 born0，允许该格在网格上不可通行；缺失时返回空。</summary>
    /// <param name="map">目标场景。</param>
    /// <returns>原始出生点或空。</returns>
    private static (int X, int Y)? Born(SceneInfo map)
    {
        if (map.HasDefaultBorn)
            return (map.BornX, map.BornY);
        if (!map.Area.TryGetProperty("born", out JsonElement borns) || borns.ValueKind != JsonValueKind.Array)
            return null;
        foreach (JsonElement item in borns.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object ||
                !item.TryGetProperty("id", out JsonElement index) || !index.TryInt32(out int bornId) || bornId != 0 ||
                !item.TryGetProperty("posX", out JsonElement posX) || !posX.TryInt32(out int bornX) ||
                !item.TryGetProperty("posY", out JsonElement posY) || !posY.TryInt32(out int bornY))
                continue;
            return (bornX, bornY);
        }
        return null;
    }

    /// <summary>五行地狱五族各十层的副本区间，与 WuxingHellHelper 的判定保持一致。</summary>
    private static readonly (int Low, int High)[] WuxingHellRanges =
        [(200101, 200110), (200201, 200210), (200301, 200310), (200401, 200410), (200501, 200510)];

    /// <summary>混沌之地七境各五层（庚金/青木/癸水/离火/厚土/太阴/极阳），与 ChaosLandHelper 判定一致。</summary>
    private static readonly (int Low, int High)[] ChaosLandRanges =
        [(201101, 201105), (201201, 201205), (201301, 201305), (201401, 201405),
         (201501, 201505), (201601, 201605), (201701, 201705)];

    /// <summary>混沌之地七境五层按 CommonNpcFbConfig[205..211] 的 bossId 摆一只混沌鬼王。</summary>
    /// <remarks>
    /// InstanceConfig[201xxx] 没有 minMapShowIds，原服由玩法服务按房间配置生成；
    /// 落点取出生点正前方 8 格（与五行地狱鬼王台同一取点口径），复活取 reliveWait。
    /// 五行·圣魂石(10010)/混沌石(10011)只在这些鬼王的 award 里，因此这一层摆怪就是它们的唯一产出。
    /// </remarks>
    private void AddChaosLandSeeds()
    {
        int placedLayers = 0;
        foreach ((int low, int high) in ChaosLandRanges)
        {
            (int X, int Y)? familyBorn = null;
            for (int instance = low; instance <= high; instance++)
            {
                SceneInfo? map = maps.Values.FirstOrDefault(value =>
                    value.InstanceId == instance && value.SceneId == instance);
                if (map is null)
                    continue;
                int boss = ChaosLandHelper.BossId(this, instance);
                if (boss <= 0 || !TryEntry("MonstersConfig", boss, out _))
                    continue;
                (int X, int Y)? born = Born(map) ?? familyBorn;
                if (born is not { } entry)
                    continue;
                familyBorn ??= entry;
                List<(int X, int Y)> cells = MonsterWarrantHelper.ReachableMapCells(map);
                if (cells.Count == 0)
                    continue;
                int respawn = (int)CombatEffectHelper.Number(map.InstanceDefinition, "reliveWait") * 60;
                if (respawn <= 0)
                    respawn = 60;
                map.Spawns.RemoveAll(spawn => spawn.Key.Contains($":{instance}:", StringComparison.Ordinal) ||
                    spawn.Source.Contains($"/{instance}/", StringComparison.Ordinal));
                monsterCoverage.RemoveAll(row => row["instanceId"] is int id && id == instance &&
                    row["sourceKind"] is string kind && kind.StartsWith("local-", StringComparison.Ordinal));
                HashSet<(int X, int Y)> used = [.. map.Spawns.Select(spawn => (spawn.X, spawn.Y))];
                (int X, int Y) point = NearestFree(cells, used, (entry.X, entry.Y - 8));
                string key = $"local-chaos-land:{instance}:{boss}";
                map.Spawns.Add(new MonsterSpawn(boss, point.X, point.Y, 0)
                {
                    Key = key, Source = $"CommonNpcFbConfig/{204 + instance / 100 % 10}/{instance % 100}/bossId",
                    SourceKind = "local-chaos-land-seed", Count = 1, RespawnSeconds = respawn
                });
                AddMonsterCoverage(key, instance, instance, boss, point.X, point.Y, 1, respawn,
                    "CommonNpcFbConfig/bossId", "local-chaos-land-seed", true, [],
                    $"死亡后{respawn}秒重生（InstanceConfig.reliveWait）；出生点正前方 8 格");
                placedLayers++;
            }
        }
        if (placedLayers > 0)
            UIMessage.SendUIMsg($"混沌之地：{placedLayers} 层各摆 1 只混沌鬼王（掉落五行·圣魂石/混沌石）。");
    }

    /// <summary>在连通可通行格中取离目标锚点最近且未被占用的格子。</summary>
    /// <param name="cells">该地图可达通行格。</param><param name="used">已被其它刷新点占用的格子。</param>
    /// <param name="anchor">期望落点。</param><returns>实际落点。</returns>
    private static (int X, int Y) NearestFree(List<(int X, int Y)> cells, HashSet<(int X, int Y)> used, (int X, int Y) anchor)
    {
        (int X, int Y) best = anchor;
        int distance = int.MaxValue;
        foreach ((int X, int Y) cell in cells)
        {
            if (used.Contains(cell))
                continue;
            int current = Math.Abs(cell.X - anchor.X) + Math.Abs(cell.Y - anchor.Y);
            if (current >= distance)
                continue;
            distance = current;
            best = cell;
        }
        return best;
    }

    /// <summary>
    /// 全部开放模式下，为“能进但完全没有刷怪配置”的副本按同类型副本借模板补怪。
    /// </summary>
    /// <remarks>
    /// 法则之路(55)、通天(28)、炼狱(93)、秘境(120)等 800 余个实例在客户端没有
    /// minMapShowIds，原服由各自玩法处理器动态刷怪；本服没有这些处理器，玩家进去就是空场。
    /// 这里不做坐标伪造：怪物模板取自同一 InstanceConfig.type 家族里第一个有 minMapShowIds
    /// 的副本，落点仍由中心连通区可通行格决定，并在覆盖报告里标注来源为本地家族借模板。
    /// 只处理非公开实例，主城/野外等公共场景仍走原有密度布点，避免城里刷怪。
    /// </remarks>
    private void AddFamilyFallbackSeeds()
    {
        Dictionary<int, int[]> families = FamilyFallbackTemplates();
        foreach (SceneInfo map in maps.Values)
        {
            if (map.Spawns.Count > 0 || !map.HasWalkableCell)
                continue;
            // 公共场景(城镇、野外)不借模板，避免主城里凭空出现别家玩法的怪。
            if (!map.InstanceDefinition.TryGetProperty("isPublic", out JsonElement isPublic) ||
                isPublic.GetInt32() == 1)
                continue;
            if (!families.TryGetValue(map.InstanceType, out int[]? ids) || ids is null)
                continue;
            AddPrivateSeed(map, ids, map.InstanceType is 28 or 55 or 93 ? 2 : 1, 60,
                $"InstanceConfig/type{map.InstanceType}/familyTemplate", "local-family-seed");
        }
    }

    /// <summary>
    /// 全部开放模式的最后一道兜底：同类型家族也没有可借模板的私有副本，用通用小怪模板补几只。
    /// </summary>
    /// <remarks>
    /// 通天(28)、法则之路(55)、炼狱(93)等玩法在原服由各自处理器动态刷怪，配置里连
    /// minMapShowIds 都没有，家族借模板也取不到。为了让“全部开放”后每张图都能进去打怪，
    /// 这里用配置里真实存在的最小通用小怪模板补三只，来源标注为本地通用种子，
    /// 属于可替换的占位行为，不冒充原服刷怪配置。
    /// </remarks>
    /// <summary>
    /// 神剑塔十层（38001~38010，type35/cross1/isPublic1）的本地布怪。
    /// 原服靠跨服活动脚本刷怪，抓包目录里没有任何刷新记录，通用兜底又只处理 isPublic!=1 的私有图，
    /// 于是十层全是空塔：进去没有怪可杀，积分永远是 0，而客户端用积分卡“下一层”，整条塔都走不动。
    /// 旧实现给十层统一铺「第一个通用小怪」（100001 尸王 Lv10）×12，等于每层都在砍新手村怪，
    /// 与塔的怪物完全不同。配置里其实有整套专属怪：3001~3009（神塔妖狮…火龙化身，Lv9999、type10）
    /// 对应第 1~9 层，3101（¤火龙神剑¤，type18 采集物）对应第 10 层的拔剑。
    /// 这里按层号取对应模板，第 10 层只放一把剑，再由 AddSwordTowerSwordSlot 转成采集物下发。
    /// </summary>
    private void AddSwordTowerSeeds()
    {
        int[] layers = SwordTowerHelper.Layers(this);
        if (layers.Length == 0)
            return;
        int[] order = [.. layers];
        for (int index = 0; index < order.Length; index++)
        {
            int layer = index + 1;
            int monsterId = layer <= 9 ? 3000 + layer : 3101;
            int copies = layer <= 9 ? 6 : 1;
            foreach (SceneInfo map in maps.Values)
            {
                if (map.InstanceId != order[index] || map.Spawns.Count > 0 || !map.HasWalkableCell)
                    continue;
                AddPrivateSeed(map, [monsterId], copies, 15,
                    $"MonstersConfig/神剑塔第{layer}层专属怪", "local-swordtower-seed");
            }
        }
    }

    /// <summary>神剑塔第十层火龙神剑的采集落点；配置里没有该采集物时为空。</summary>
    internal (int X, int Y)? SwordTowerSwordSlot { get; private set; }

    /// <summary>神剑塔第十层火龙神剑对应的怪物模板编号（MonstersConfig.type=18 的采集物）。</summary>
    internal int SwordTowerSwordMonsterId { get; private set; }

    /// <summary>
    /// 把第十层的火龙神剑从普通刷怪目录里摘出来，改由采集协议(1/81)下发给客户端。
    /// 客户端只有走 CollectionCC 才会把它造成 isCollection 实体：点一下走过去、进度条走完才弹出
    /// “恭喜您已成功拔出火龙神剑”；走普通刷怪通道过去只是一只同名怪，砍死也没有拔剑窗。
    /// 坐标沿用 InstanceConfig.minMapShowIds 种子已算出的落点，不另造位置。
    /// </summary>
    private void AddSwordTowerSwordSlot()
    {
        int[] layers = SwordTowerHelper.Layers(this);
        if (layers.Length == 0)
            return;
        int layer = layers[^1];
        SceneInfo? map = maps.Values.FirstOrDefault(value => value.InstanceId == layer);
        if (map is null)
            return;
        MonsterSpawn? slot = map.Spawns.FirstOrDefault(spawn => IsCollectionMonster(spawn.MonsterId));
        if (slot is null)
            return;
        map.Spawns.Remove(slot);
        SwordTowerSwordSlot = (slot.X, slot.Y);
        SwordTowerSwordMonsterId = slot.MonsterId;
        UIMessage.SendUIMsg($"神剑塔：第十层火龙神剑按采集物下发，落点 {slot.X},{slot.Y}" +
            $"（怪物 {slot.MonsterId}，来源 {slot.Source}）。");
    }

    /// <summary>判断模板是否为客户端采集物（MonstersConfig.type=18 = MonsterType.mtCollection）。</summary>
    /// <param name="monsterId">怪物模板编号。</param>
    /// <returns>是采集物时为真。</returns>
    private bool IsCollectionMonster(int monsterId) =>
        TryEntry("MonstersConfig", monsterId, out JsonElement template) &&
        template.TryGetProperty("type", out JsonElement type) && type.TryInt32(out int kind) && kind == 18;

    /// <summary>供其它模块判断某模板是不是采集物（type=18 的实体只能按 CollectionCC 下发）。</summary>
    /// <param name="monsterId">怪物模板编号。</param>
    /// <returns>是采集物时为真。</returns>
    internal bool IsCollectionTemplate(int monsterId) => IsCollectionMonster(monsterId);

    private void AddGenericFallbackSeeds()
    {
        int[] generic = [];
        for (int id = 100001; id <= 100060 && generic.Length == 0; id++)
            if (IsSmallMonster(id))
                generic = [id];
        if (generic.Length == 0)
            return;
        foreach (SceneInfo map in maps.Values)
        {
            if (map.Spawns.Count > 0 || !map.HasWalkableCell)
                continue;
            if (!map.InstanceDefinition.TryGetProperty("isPublic", out JsonElement isPublic) ||
                isPublic.GetInt32() == 1)
                continue;
            AddPrivateSeed(map, generic, 3, 15,
                "MonstersConfig/通用小怪占位", "local-generic-seed");
        }
    }

    /// <summary>同一 InstanceConfig.type 家族里可借用的可杀模板（取该家族第一个带 minMapShowIds 的实例）。</summary>
    /// <returns>类型编号到模板编号的目录。</returns>
    private Dictionary<int, int[]> FamilyFallbackTemplates()
    {
        Dictionary<int, int[]> families = [];
        foreach (JsonProperty instance in Table("InstanceConfig").EnumerateObject())
        {
            if (!instance.Value.TryGetProperty("type", out JsonElement type) ||
                !instance.Value.TryGetProperty("minMapShowIds", out JsonElement ids) ||
                ids.ValueKind != JsonValueKind.Array)
                continue;
            int family = type.GetInt32();
            if (families.ContainsKey(family))
                continue;
            int[] killable = [.. ids.EnumerateArray()
                .Where(value => value.TryInt32(out _)).Select(value => value.GetInt32())
                .Where(id => IsSmallMonster(id) || IsPlainBoss(id))
                .Distinct()];
            if (killable.Length > 0)
                families[family] = [.. killable.Take(6)];
        }
        return families;
    }

    /// <summary>
    /// 全部开放模式的最后一道补场：所有专门补种跑完后仍然一怪没有、可是走得到人的副本，
    /// 按「同 type 家族模板 → 等级阶梯占位」补成能打的图。
    /// </summary>
    /// <remarks>
    /// 380 个空场里 379 个是 isPublic=1（主城/野外/跨服秘境/圣殿/炼狱/暗域/天帝迷宫…），
    /// 而家族兜底和通用兜底都显式跳过公共实例，专门补种也只覆盖各自玩法的那几张图，
    /// 于是这些图进场只有地板。这里按两条来源补：
    /// 1) 同 type 家族里别的副本已经写明的 minMapShowIds 模板（真实配置来源）；
    /// 2) 配置里 120101~（1阶『领主』BOSS，Lv30 起 10 级一阶）与 100001~（小怪，Lv10 起）
    ///    两条等级阶梯，按场景进入条件里的等级门槛(cond id=14)取同级模板，属本地占位。
    /// 主城/村庄(type20，盟重省/银杏村庄/遗忘之地等)按设计不刷怪，这里不补，报告里单独统计。
    /// </remarks>
    private void AddPublicEmptyInstanceSeeds()
    {
        Dictionary<int, int[]> families = FamilyFallbackTemplates();
        Dictionary<(int Kind, int Level), int> ladder = [];
        foreach (JsonProperty monster in Table("MonstersConfig").EnumerateObject())
        {
            if (!int.TryParse(monster.Name, System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out int monsterId))
                continue;
            if (!monster.Value.TryGetProperty("type", out JsonElement typeElement) ||
                !typeElement.TryInt32(out int kind) || kind is not (10 or 11))
                continue;
            if (!monster.Value.TryGetProperty("level", out JsonElement levelElement) ||
                !levelElement.TryInt32(out int level) || level <= 0)
                continue;
            (int, int) key = (kind, level);
            // 同一等级取编号最小的模板，保证每次启动结果一致。
            if (!ladder.TryGetValue(key, out int existing) || monsterId < existing)
                ladder[key] = monsterId;
        }
        List<int> smallLevels = [.. ladder.Keys.Where(key => key.Kind == 11).Select(key => key.Level).Order()];
        List<int> bossLevels = [.. ladder.Keys.Where(key => key.Kind == 10).Select(key => key.Level).Order()];
        int familyMaps = 0, ladderMaps = 0, skippedMaps = 0;
        foreach (SceneInfo map in maps.Values)
        {
            if (map.Spawns.Count > 0)
                continue;
            if (map.InstanceType == 20)
            {
                skippedMaps++;
                continue;
            }
            if (!map.HasWalkableCell)
                continue;
            if (families.TryGetValue(map.InstanceType, out int[]? ids) && ids is { Length: > 0 })
            {
                AddPrivateSeed(map, ids, 1, 60,
                    $"InstanceConfig/type{map.InstanceType}/familyTemplate", "local-family-seed");
                if (map.Spawns.Count > 0)
                    familyMaps++;
                continue;
            }
            if (smallLevels.Count == 0 || bossLevels.Count == 0)
                continue;
            // 场景进入条件里的等级门槛（cond id=14）；没有门槛的跨服/充值副本按高阶占位。
            int want = SceneEnterLevel(map);
            if (want <= 0)
                want = 999;
            int smallId = ladder[(11, NearestLevel(smallLevels, want))];
            int bossId = ladder[(10, NearestLevel(bossLevels, want))];
            AddPrivateSeed(map, [smallId], 6, 15,
                $"MonstersConfig/等级阶梯小怪(目标等级{want})", "local-ladder-seed");
            AddPrivateSeed(map, [bossId], 1, 120,
                $"MonstersConfig/等级阶梯首领(目标等级{want})", "local-ladder-seed");
            if (map.Spawns.Count > 0)
                ladderMaps++;
        }
        if (familyMaps + ladderMaps > 0 || skippedMaps > 0)
            UIMessage.SendUIMsg($"空场副本补种：家族模板 {familyMaps:N0} 个、等级阶梯占位 {ladderMaps:N0} 个，" +
                $"主城/村庄按设计不刷怪 {skippedMaps:N0} 个。");
    }

    /// <summary>取等级阶梯上与目标最接近的档位（差值相同取低档，避免越级）。</summary>
    private static int NearestLevel(List<int> levels, int target)
    {
        int best = levels[0], delta = Math.Abs(levels[0] - target);
        foreach (int level in levels)
        {
            int current = Math.Abs(level - target);
            if (current < delta)
            {
                best = level;
                delta = current;
            }
        }
        return best;
    }

    /// <summary>读取场景进入条件里的等级门槛（cond 结构 [[{limit:[{id:14,type:&gt;=,value:N}]}]]）。</summary>
    /// <param name="map">副本场景。</param>
    /// <returns>等级门槛；没有等级条件时返回 0。</returns>
    private int SceneEnterLevel(SceneInfo map)
    {
        JsonElement scenes = Table("ScenesConfig");
        if (!scenes.TryGetProperty(map.SceneId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                out JsonElement scene) ||
            !scene.TryGetProperty("cond", out JsonElement cond) || cond.ValueKind != JsonValueKind.Array)
            return 0;
        int level = 0;
        foreach (JsonElement group in cond.EnumerateArray())
        {
            if (group.ValueKind != JsonValueKind.Array)
                continue;
            foreach (JsonElement rule in group.EnumerateArray())
            {
                if (rule.ValueKind != JsonValueKind.Object ||
                    !rule.TryGetProperty("limit", out JsonElement limits) ||
                    limits.ValueKind != JsonValueKind.Array)
                    continue;
                foreach (JsonElement limit in limits.EnumerateArray())
                {
                    if (limit.ValueKind != JsonValueKind.Object ||
                        !limit.TryGetProperty("id", out JsonElement idElement) ||
                        !idElement.TryInt32(out int id) || id != 14 ||
                        !limit.TryGetProperty("value", out JsonElement valueElement) ||
                        !valueElement.TryInt32(out int value))
                        continue;
                    level = Math.Max(level, value);
                }
            }
        }
        return level;
    }

    /// <summary>普通可杀BOSS模板：存在且不属于归属型、守卫型或采集型。</summary>
    /// <param name="monsterId">怪物模板编号。</param>
    /// <returns>可直接套用普通生命周期的BOSS模板。</returns>
    private bool IsPlainBoss(int monsterId)    {
        if (!TryEntry("MonstersConfig", monsterId, out JsonElement template))
            return false;
        return !(template.TryGetProperty("type", out JsonElement type) && type.GetInt32() is 3 or 6 or 12);
    }

    /// <summary>
    /// 西游界第九重天·天庭（37009）：XiYouRealmConfig.belongShow1 指出 119001/119002 是天庭神佛，
    /// MonstersConfig 里 119001~119030 连续排布为 2 只神佛（佛主/道主）加 28 只西游神妖 BOSS。
    /// 该实例没有 minMapShowIds，不补种只会被通用小怪占位，因此按这 30 个真实模板各补一只。
    /// </summary>
    private void AddWestJourneyHeavenSeeds()
    {
        SceneInfo? heaven = maps.Values.FirstOrDefault(map =>
            map.InstanceId == 37009 && map.SceneId == 37009) ??
            maps.Values.FirstOrDefault(map => map.InstanceId == 37009);
        if (heaven is null)
            return;
        JsonElement monsters = Table("MonstersConfig");
        int[] bosses = [.. Enumerable.Range(119001, 30)
            .Where(id => monsters.TryGetProperty(
                id.ToString(System.Globalization.CultureInfo.InvariantCulture), out _))];
        if (bosses.Length == 0)
            return;
        // BOSS 单只、5 分钟重生：活动只有 30 分钟，够打完一轮还能等到第二轮。
        AddPrivateSeed(heaven, bosses, 1, 300,
            "XiYouRealmConfig/belongShow1与MonstersConfig/1190xx", "local-west-journey-heaven-seed");
    }

    /// <summary>按固定模板在连通区可通行格落本地种子，不伪造原服观测坐标。</summary>
    /// <remarks>
    /// 连通区格子按列优先顺序排列，旧实现用 <c>index * 7 + 3</c> 跳跃取点，
    /// 连加七格在空间上往往只挪了一两格，整组怪全挤在同一小片（封神圣界十只守护者
    /// 落在 65~75×66~72，神识幻境四只落在 80~85×91~96），表现为“怪物全刷在一块”。
    /// 这里改为在连通区内等间隔取点，并把同点的多只怪拆成独立刷新点各自的坐标，
    /// 使整批怪尽量铺开。
    /// </remarks>
    private void AddPrivateSeed(SceneInfo map, int[] monsterIds, int count, int respawn,
        string source, string sourceKind, int[]? clockHours = null)
    {
        List<(int X, int Y)> cells = MonsterWarrantHelper.ReachableMapCells(map)
            .Where(point => !map.HasDefaultBorn || point.X != map.BornX || point.Y != map.BornY)
            .ToList();
        if (cells.Count == 0) return;
        int copies = Math.Max(1, count);
        int total = Math.Max(1, monsterIds.Length * copies);
        int slot = 0;
        HashSet<(int X, int Y)> used = [.. map.Spawns.Select(spawn => (spawn.X, spawn.Y))];
        foreach (int monsterId in monsterIds)
        {
            if (!TryEntry("MonstersConfig", monsterId, out _))
                continue;
            string key = $"local-private-seed:{map.InstanceId}:{monsterId}";
            if (map.Spawns.Any(spawn => spawn.Key == key || spawn.MonsterId == monsterId))
                continue;
            int firstX = 0, firstY = 0;
            for (int copy = 0; copy < copies; copy++)
            {
                // 等间隔取点：第 n 个实体落在连通区第 n/total 处，整批铺满整张图。
                int cursor = (int)((long)slot * cells.Count / total) % cells.Count;
                for (int tries = 0; tries < cells.Count && used.Contains(cells[cursor]); tries++)
                    cursor = (cursor + 1) % cells.Count;
                slot++;
                (int x, int y) = cells[cursor];
                used.Add((x, y));
                if (copy == 0) { firstX = x; firstY = y; }
                map.Spawns.Add(new MonsterSpawn(monsterId, x, y, 0)
                {
                    Key = copies == 1 ? key : $"{key}:{copy}",
                    Source = source, SourceKind = sourceKind,
                    Count = 1, RespawnSeconds = respawn,
                    RespawnClockHours = clockHours ?? []
                });
            }
            AddMonsterCoverage(key, map.InstanceId, map.SceneId, monsterId, firstX, firstY, copies, respawn,
                source, sourceKind, true, [],
                respawn == 0 ? "本地圣界守护者单次挑战，重新进入时整组重置" :
                respawn == 60 ? "本地私有图BOSS按60秒重生" : "同系列副本抓包记录的小怪重生周期为15秒");
        }
    }

    /// <summary>转生野外图（轮回地狱/血煞魔狱/幽冥鬼域）按真实密度补种：小怪多份铺满全图，BOSS 单独一枚。</summary>
    /// <remarks>
    /// 旧实现用 AddPrivateSeed 给每张图补「每个模板 1~6 份」，血煞魔狱只有 8 只、幽冥每层只有 7 只，
    /// 且落点按连通区下标等分，肉眼上就是一撮怪堆在中段，其余地图全空。
    /// 这里改成：先按 (Y,X) 行序采集可通行格，再按「第 n 个实体落在 n/total 处」把总量铺满整张图，
    /// 小怪保持 15 秒重生（reliveWait 只作用于该图 BOSS）。
    /// </remarks>
    /// <param name="map">目标副本场景。</param><param name="entries">模板、份数与重生秒数。</param>
    /// <param name="source">覆盖报告的来源说明。</param>
    private void AddRealmDensitySeed(SceneInfo map, (int MonsterId, int Copies, int Respawn)[] entries,
        string source)
    {
        JsonElement monsters = Table("MonstersConfig");
        // 取整张图的最大连通可通行区（不是出生点所在的那一块）：
        // 轮回地狱/血煞/幽冥这类多层地狱图常由多块互不相连的场地拼成，
        // 只从出生点做连通扩散会把所有怪塞进同一块场地，实机就是“全堆在一起”。
        List<(int X, int Y)> cells = LargestWalkableRegion(map);
        if (cells.Count == 0 || entries.Length == 0) return;
        int total = 0;
        foreach ((int _, int copies, int _) in entries)
            total += Math.Max(1, copies);
        HashSet<(int X, int Y)> used = [.. map.Spawns.Select(spawn => (spawn.X, spawn.Y))];
        HashSet<int> occupied = [.. map.Spawns.Select(spawn => spawn.MonsterId)];
        int slot = 0;
        foreach ((int monsterId, int copies, int respawn) in entries)
        {
            if (!monsters.TryGetProperty(monsterId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    out _))
                continue;
            // 同一模板已被其它补种逻辑铺过就跳过，避免同图出现两套生命周期。
            if (!occupied.Add(monsterId)) continue;
            int count = Math.Max(1, copies);
            string key = $"local-realm-seed:{map.InstanceId}:{monsterId}";
            int firstX = 0, firstY = 0;
            for (int copy = 0; copy < count; copy++)
            {
                int cursor = (int)((long)slot * cells.Count / total) % cells.Count;
                for (int tries = 0; tries < cells.Count && used.Contains(cells[cursor]); tries++)
                    cursor = (cursor + 1) % cells.Count;
                slot++;
                (int x, int y) = cells[cursor];
                used.Add((x, y));
                if (copy == 0) { firstX = x; firstY = y; }
                map.Spawns.Add(new MonsterSpawn(monsterId, x, y, 0)
                {
                    Key = count == 1 ? key : $"{key}:{copy}",
                    Source = source, SourceKind = "local-realm-density-seed",
                    Count = 1, RespawnSeconds = respawn
                });
            }
            AddMonsterCoverage(key, map.InstanceId, map.SceneId, monsterId, firstX, firstY, count, respawn,
                source, "local-realm-density-seed", true, [],
                respawn == 60 ? "该图BOSS按InstanceConfig.reliveWait复活" : "同系列抓包记录的小怪重生周期为15秒");
        }
        // 本地补种口径留一条启动日志，实机“只有几只/堆在一起”时可直接核对落点范围。
        MonsterSpawn[] planted = [.. map.Spawns
            .Where(spawn => spawn.SourceKind == "local-realm-density-seed")];
        if (planted.Length > 0)
            UIMessage.SendLogger($"本地密度补种：{map.InstanceId}/{map.SceneId} 可通行格{cells.Count} " +
                $"实体{planted.Length} 范围x{planted.Min(spawn => spawn.X)}~{planted.Max(spawn => spawn.X)} " +
                $"y{planted.Min(spawn => spawn.Y)}~{planted.Max(spawn => spawn.Y)}。");
    }

    /// <summary>取整张地图里节点最多的可通行连通块，按行序返回，供野外图均匀铺怪。</summary>
    /// <param name="map">目标副本场景。</param>
    /// <returns>最大连通块的可通行格；地图完全不可通行时为空。</returns>
    private static List<(int X, int Y)> LargestWalkableRegion(SceneInfo map)
    {
        bool[,] seen = new bool[map.Columns, map.Rows];
        List<(int X, int Y)> best = [];
        Queue<(int X, int Y)> pending = new();
        List<(int X, int Y)> current = [];
        for (int y = 0; y < map.Rows; y++)
            for (int x = 0; x < map.Columns; x++)
            {
                if (seen[x, y] || !map.IsWalkable(x, y)) continue;
                current.Clear();
                pending.Clear();
                pending.Enqueue((x, y));
                seen[x, y] = true;
                while (pending.TryDequeue(out var point))
                {
                    current.Add(point);
                    for (int dx = -1; dx <= 1; dx++)
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            (int X, int Y) next = (point.X + dx, point.Y + dy);
                            if (next.X < 0 || next.Y < 0 || next.X >= map.Columns || next.Y >= map.Rows) continue;
                            if (seen[next.X, next.Y] || !map.IsWalkable(next.X, next.Y)) continue;
                            seen[next.X, next.Y] = true;
                            pending.Enqueue(next);
                        }
                }
                if (current.Count > best.Count) best = [.. current];
            }
        // 出生格不摆怪，避免进图即被围；其余按行序方便等距铺点。
        List<(int X, int Y)> result = [.. best
            .Where(point => !map.HasDefaultBorn || point.X != map.BornX || point.Y != map.BornY)
            .OrderBy(point => point.Y).ThenBy(point => point.X)];
        return result.Count > 0 ? result : best.OrderBy(point => point.Y).ThenBy(point => point.X).ToList();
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
            YaochiShrineHelper.IsMap(map.InstanceId, map.SceneId) ||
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
        if (!TryEntry("MonstersConfig", monsterId, out JsonElement template))
            return false;
        int type = CombatEffectHelper.Number(template, "type");
        return type is 0 or 11;
    }

    /// <summary>按副本配置的复生等待（分钟）恢复副本内怪物的真实重生周期。</summary>
    /// <remarks>
    /// 原服在 InstanceConfig 用 reliveWait 描述该副本击杀后多久重新出现，单位是分钟：
    /// 天罚殿（405101~405145，type 46）、五行地狱（200101~200510，type 102）、诸天战场（187000/187001，
    /// 上古神龙所在，type 108）都是 3 分钟。本地补种和观测清单只携带秒级周期（多为 60 秒），
    /// 导致 BOSS 一分钟就复活，与实机反馈“复活时间只有 1 分钟”一致。这里在同一处补齐，
    /// 公开野图的小怪仍保留快速刷新以免影响练级，只把 BOSS 拉到配置值；覆盖报告同步改写，
    /// 避免报告与实际刷怪周期不一致。
    /// </remarks>
    private void ApplyReliveWait()
    {
        Dictionary<(int Instance, int Scene), (int Seconds, bool PublicField)> rules = [];
        foreach (SceneInfo map in maps.Values)
        {
            int minutes = (int)CombatEffectHelper.Number(map.InstanceDefinition, "reliveWait");
            if (minutes <= 0) continue;
            // 挂机图（isAuto=1 的 type0 公开图，如神识幻境 36401）的怪是要一直刷的：
            // 按 reliveWait=3 分钟放大后，打完四只要空等三分钟，玩家只会觉得“怪的复活时间不对”。
            if (map.InstanceType == 0 &&
                map.InstanceDefinition.TryGetProperty("isAuto", out JsonElement auto) &&
                auto.ValueKind == JsonValueKind.Number && auto.GetInt32() == 1)
                continue;
            // 公开野图（type 0/18/20 且 isPublic=1）只拉长 BOSS，避免小怪刷不动。
            // type18 是轮回地狱/血煞魔狱/幽冥鬼域这类转生野外图，同样有大量小怪，
            // 若一并按 reliveWait 拉到 3 分钟，玩家清完一片就是空图，实机反馈“刷怪不正常”。
            bool publicField = map.InstanceType is 0 or 18 or 20 &&
                map.InstanceDefinition.TryGetProperty("isPublic", out JsonElement isPublic) &&
                isPublic.ValueKind == JsonValueKind.Number && isPublic.GetInt32() == 1;
            rules[(map.InstanceId, map.SceneId)] = (checked(minutes * 60), publicField);
        }
        if (rules.Count == 0) return;

        int adjusted = 0, coverageAdjusted = 0, bossOnlyMaps = rules.Count(rule => rule.Value.PublicField);
        foreach (SceneInfo map in maps.Values)
        {
            if (!rules.TryGetValue((map.InstanceId, map.SceneId), out var rule)) continue;
            for (int index = 0; index < map.Spawns.Count; index++)
            {
                MonsterSpawn spawn = map.Spawns[index];
                if (spawn.RespawnSeconds <= 0 || spawn.RespawnSeconds >= rule.Seconds) continue;
                if (rule.PublicField && IsSmallMonster(spawn.MonsterId)) continue;
                map.Spawns[index] = spawn with { RespawnSeconds = rule.Seconds };
                adjusted++;
            }
        }
        // 覆盖报告用的是补种时记录的旧周期，这里一并改写，报告与实际刷怪口径一致。
        foreach (Dictionary<string, object?> record in monsterCoverage)
        {
            if (record["enabled"] is not true ||
                record["instanceId"] is not int instance || record["sceneId"] is not int scene ||
                !rules.TryGetValue((instance, scene), out var rule) ||
                record["monsterId"] is not int monsterId ||
                record["respawnSeconds"] is not int respawn || respawn <= 0 || respawn >= rule.Seconds)
                continue;
            if (rule.PublicField && IsSmallMonster(monsterId)) continue;
            record["respawnSeconds"] = rule.Seconds;
            record["respawnRule"] = $"按实例 reliveWait={rule.Seconds / 60}分钟复活；原清单周期{respawn}秒";
            coverageAdjusted++;
        }
        UIMessage.SendUIMsg($"复生周期：按副本 reliveWait 调整 {adjusted:N0} 个刷新点、{coverageAdjusted:N0} 条覆盖记录（其中 {bossOnlyMaps:N0} 张公开图仅调整BOSS）。");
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

    /// <summary>补齐瑶池圣地三层的五只广场BOSS，坐标与复活周期全部来自BossPlazeConfig。</summary>
    private void AddYaochiShrineSpawns()
    {
        foreach (SceneInfo map in maps.Values.Where(map => YaochiShrineHelper.IsMap(map.InstanceId, map.SceneId)))
        {
            IReadOnlyList<MonsterSpawn> spawns = YaochiShrineHelper.Spawns(this, map);
            HashSet<int> ids = spawns.Select(spawn => spawn.MonsterId).ToHashSet();
            // 配置固定点替换同模板的零散观测，避免一图出现两只同名BOSS。
            map.Spawns.RemoveAll(spawn => ids.Contains(spawn.MonsterId));
            map.Spawns.AddRange(spawns);
            foreach (MonsterSpawn spawn in spawns)
                AddMonsterCoverage(spawn.Key, map.InstanceId, map.SceneId, spawn.MonsterId,
                    spawn.X, spawn.Y, spawn.Count, spawn.RespawnSeconds, spawn.Source,
                    spawn.SourceKind, true, [],
                    $"BossPlazeConfig说明：瑶池圣地BOSS按{spawn.RespawnSeconds}秒复活");
        }
    }

    /// <summary>按 WorldLeaderFlushConfig 给本服世界BOSS图摆上麒麟，复活周期取 InstanceConfig.reliveWait。</summary>
    /// <remarks>
    /// 302001（本服，1 档）与 302002（跨服同图，2 档）在 monster-spawns.json 里全部是
    /// enabled=false、坐标 -1：原服由跨服进程按 WorldLeaderFlushConfig 动态刷。
    /// 本服已在开放全部副本，不补种就是一进图空场；坐标取配置 posX/posY 最近的未占用通行格。
    /// </remarks>
    private void AddWorldLeaderBossSeeds()
    {
        JsonElement flush = Table("WorldLeaderFlushConfig");
        int placed = 0;
        foreach (JsonProperty group in flush.EnumerateObject())
        {
            if (!int.TryParse(group.Name, out int instance) || group.Value.ValueKind != JsonValueKind.Object)
                continue;
            SceneInfo? map = maps.Values.FirstOrDefault(value =>
                value.InstanceId == instance && value.SceneId == instance);
            if (map is null)
            {
                UIMessage.SendLogger($"世界BOSS：{instance} 没有副本场景，跳过刷怪补种。");
                continue;
            }
            List<(int X, int Y)> cells = MonsterWarrantHelper.ReachableMapCells(map);
            if (cells.Count == 0)
            {
                UIMessage.SendLogger($"世界BOSS：{instance} 没有可达通行格，无法补种。");
                continue;
            }
            int respawn = (int)CombatEffectHelper.Number(map.InstanceDefinition, "reliveWait") * 60;
            if (respawn <= 0)
                respawn = 180;
            HashSet<(int X, int Y)> used = [.. map.Spawns.Select(spawn => (spawn.X, spawn.Y))];
            foreach (JsonProperty tier in group.Value.EnumerateObject())
            {
                JsonElement entry = tier.Value;
                if (entry.ValueKind != JsonValueKind.Object ||
                    !entry.TryGetProperty("bossId", out JsonElement bossValue) ||
                    bossValue.ValueKind != JsonValueKind.Number)
                    continue;
                int boss = bossValue.GetInt32();
                if (!TryEntry("MonstersConfig", boss, out _))
                    continue;
                int index = entry.TryGetProperty("index", out JsonElement indexValue) &&
                    indexValue.ValueKind == JsonValueKind.Number
                    ? indexValue.GetInt32()
                    : int.TryParse(tier.Name, out int parsed) ? parsed : 0;
                int x = entry.TryGetProperty("posX", out JsonElement posX) &&
                    posX.ValueKind == JsonValueKind.Number ? posX.GetInt32() : map.Columns / 2;
                int y = entry.TryGetProperty("posY", out JsonElement posY) &&
                    posY.ValueKind == JsonValueKind.Number ? posY.GetInt32() : map.Rows / 2;
                (int X, int Y) point = NearestFree(cells, used, (x, y));
                used.Add(point);
                string key = $"local-world-leader:{instance}:{index}";
                map.Spawns.RemoveAll(spawn => spawn.Key == key);
                map.Spawns.Add(new MonsterSpawn(boss, point.X, point.Y, 0)
                {
                    Key = key, Source = $"WorldLeaderFlushConfig/{instance}/{index}",
                    SourceKind = "local-world-leader-seed", Count = 1, RespawnSeconds = respawn
                });
                AddMonsterCoverage(key, instance, instance, boss, point.X, point.Y, 1, respawn,
                    $"WorldLeaderFlushConfig/{instance}/{index}", "local-world-leader-seed", true, [],
                    $"死亡后{respawn}秒重生（InstanceConfig.reliveWait）；坐标取配置 posX/posY 最近通行格");
                placed++;
            }
        }
        if (placed > 0)
            UIMessage.SendUIMsg($"世界BOSS：{placed} 只麒麟已按 WorldLeaderFlushConfig 补种，复活周期按副本 reliveWait。");
    }

    /// <summary>武神殿·个人赛集结地铺 3 台机器人陪练（法象BOSS 150126），30 秒回场。</summary>
    /// <remarks>
    /// 26011（InstanceConfig type=125，场景 260005）在抓包目录里没有任何刷新点，
    /// 单人服进「进入赛场」后场上无人可打，这里按出生点铺三台，击杀由 104 自己记数。
    /// </remarks>
    private void AddSingleValhallaArenaSeeds()
    {
        const int instance = 26011;
        const int scene = 260005;
        const int boss = 150126;
        SceneInfo? map = maps.Values.FirstOrDefault(value =>
            value.InstanceId == instance && value.SceneId == scene);
        if (map is null || !TryEntry("MonstersConfig", 150126, out _))
        {
            UIMessage.SendLogger("武神殿·个人：集结地 26011/260005 或陪练模板缺失，跳过补种。");
            return;
        }
        List<(int X, int Y)> cells = MonsterWarrantHelper.ReachableMapCells(map);
        if (cells.Count == 0)
        {
            UIMessage.SendLogger("武神殿·个人：集结地没有可达通行格，跳过陪练补种。");
            return;
        }
        int x = map.BornX, y = map.BornY;
        HashSet<(int X, int Y)> used = [.. map.Spawns.Select(spawn => (spawn.X, spawn.Y))];
        for (int index = 1; index <= 3; index++)
        {
            (int X, int Y) point = NearestFree(cells, used, (x + index * 3, y + index * 2));
            used.Add(point);
            string key = $"single-valhalla-bot:{index}";
            map.Spawns.RemoveAll(spawn => spawn.Key == key);
            map.Spawns.Add(new MonsterSpawn(boss, point.X, point.Y, 0)
            {
                Key = key, Source = "MartialGodBaseConfig/preFbId", SourceKind = "single-valhalla-bot",
                Count = 1, RespawnSeconds = 30
            });
            AddMonsterCoverage(key, instance, scene, boss, point.X, point.Y, 1, 30,
                "MartialGodBaseConfig/preFbId", "single-valhalla-bot", true, [],
                "个人武神殿集结地陪练机器人，30 秒回场");
        }
        UIMessage.SendUIMsg("武神殿·个人：集结地已铺 3 台陪练机器人。");
    }

    /// <summary>用固定场景模板坐标覆盖至尊、火龙及其领主BOSS的观测候选。</summary>
    private void AddFixedBossSpawns()
    {
        int wildMaps = 0, wildSpawns = 0;
        foreach (SceneInfo map in maps.Values)
        {
            IReadOnlyList<MonsterSpawn> inferred = FixedBossSpawnHelper.Spawns(this, map);
            if (inferred.Count == 0) continue;
            if (inferred.Any(spawn => spawn.SourceKind == "local-wild-map-lead-boss-inference"))
            {
                wildMaps++;
                wildSpawns += inferred.Count(spawn => spawn.SourceKind == "local-wild-map-lead-boss-inference");
            }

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
        if (wildMaps != 0)
            UIMessage.SendLogger($"荒野领主BOSS刷新自检：{wildMaps} 张荒野图补 {wildSpawns} 个领主BOSS固定点" +
                "（猎魔图鉴阶数来源）；已有种子的图跳过不覆盖。");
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
        // 报告体积大且只用于诊断；已有报告时跳过重写，避免每次开服额外写入数十MB。
        if (!ShouldWriteCoverageReport(destination)) return;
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
