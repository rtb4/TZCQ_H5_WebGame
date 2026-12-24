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
    // 套装标记索引与残表补齐同样只建立一次，供每次击杀做少量字典查找。
    private readonly object equipMarkerLock = new();
    private Dictionary<string, List<int>>? equipMarkerByMarker;
    // 战鼓(2050NN)/治疗宝珠(2070NN)按阶位编号与套装同阶，补齐时按 base+阶位 定位。
    private static readonly int[] AccessoryBaseIds = [205000, 207000];
    /// <summary>本地掉落族、概率上限及双爆怪物范围规则。</summary>
    public JsonElement DropRules { get; private set; }
    /// <summary>猎魔图鉴(354001~354112)本地掉落爆率；未配置时使用代码默认值。</summary>
    public JsonElement AtlasDropRules { get; private set; }
    /// <summary>按原服必给处理的副本材料编号（五行·圣魂石 10010、混沌石 10011 等）。</summary>
    public HashSet<int> MaterialDropItems { get; private set; } = [];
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

    /// <summary>启动自检：打印低阶与高阶残表补齐的真实结果，确认战鼓与治疗宝珠进入候选。</summary>
    public void LogEquipSetSelfCheck()
    {
        (int Item, int Count)[][] samples =
        [
            [(1000041, 1), (1000042, 1), (1000053, 1), (1000056, 1)],
            [(1000133, 1), (1000136, 1)],
            [(1000131, 1)],
            // 尸王100001原表：寒霜/破军各2件 + 16阶复活戒指 → 战鼓宝珠应出16阶。
            [(1000721, 1), (1000722, 1), (1000733, 1), (1000736, 1), (204016, 1)],
            // 22阶戒指怪(281101额外掉落)：20X099 占位应换成具体阶，不能原样掉「20阶及以上」。
            [(204099, 1), (205020, 1), (207020, 1)]
        ];
        foreach ((int Item, int Count)[] sample in samples)
        {
            IReadOnlyList<(int Item, int Count)> filled = CompleteEquipSets(sample);
            UIMessage.SendLogger($"套装补齐自检：[{string.Join(',', sample.Select(value => value.Item))}] → " +
                $"{filled.Count} 件 [{string.Join(',', filled.Select(value => value.Item))}]");
        }
    }

    /// <summary>同一套装备已列出两件以上时，把该套其余部位补进掉落候选。</summary>
    /// <remarks>
    /// 原始 MonstersConfig.award 对新手/野外怪常只写同套装备的少数部位：尸王(100001)与
    /// 爬行僵尸(101001)只写 1000041 寒霜斩、1000042 寒霜甲、1000053 破军盔、1000056 破军戒，
    /// 玩家实机表现就是“这套装的镯/链/靴/腰永远不爆”。同一套（名字【】前缀 + itemRank）
    /// 在候选里出现两次以上时，说明这只是整套部位表的残表，补齐该套全部可穿戴部位；
    /// 抽取仍按同一族掷一次，件数不变，只让缺失部位有产出机会。
    /// 不能用 marker 分组：marker 的 jie_N 是阶位（jie_4 下有 106 件各套装备），会把整阶装备混进来。
    /// </remarks>
    /// <param name="candidates">怪物 award 与本地额外掉落合并后的候选。</param>
    /// <returns>补齐整套部位后的候选；没有残表时原样返回。</returns>
    public IReadOnlyList<(int Item, int Count)> CompleteEquipSets(IReadOnlyList<(int Item, int Count)> candidates)
    {
        if (candidates.Count == 0) return candidates;
        Dictionary<string, int> counts = new(StringComparer.Ordinal);
        // 套装部件的阶位（【套装名】+itemRank）：只用于决定要不要补同套另外几件。
        HashSet<int> setRanks = [];
        // 战鼓/治疗宝珠的阶位跟“复活戒指”同一把尺子（同怪的2040NN与2050NN/2070NN同阶，
        // 已核对21阶怪 R21/D21/B21），跟套装部件的itemRank不是一把尺子：
        // 掉16阶复活戒指的怪(100035)，套装是【九天】72阶/【凌霄】73阶。
        // 所以首饰阶位优先取候选里的2040NN，套装阶位只在 ≤25 阶时兜底。
        HashSet<int> accessoryRanks = [];
        int maxSetRank = 0;
        bool lateAccessory = false;
        foreach ((int item, _) in candidates)
        {
            if (item is >= 204001 and <= 204099)
            {
                int ringRank = item - 204000;
                if (ringRank is >= 1 and <= 25) accessoryRanks.Add(ringRank);
                else lateAccessory = true;
                continue;
            }
            string setKey = EquipSetKey(item);
            if (setKey.Length == 0) continue;
            counts[setKey] = counts.GetValueOrDefault(setKey) + 1;
            int present = SetKeyRank(setKey);
            if (present is >= 1 and <= 25) setRanks.Add(present);
            if (present > maxSetRank) maxSetRank = present;
        }
        List<string> incomplete = [.. counts.Where(value => value.Value >= 2).Select(value => value.Key)];
        Dictionary<string, List<int>> index = incomplete.Count == 0 ? [] : EquipSetIndex();
        HashSet<int> exists = [.. candidates.Select(value => value.Item)];
        List<(int Item, int Count)> result = [.. candidates];
        foreach (string setKey in incomplete)
            foreach (int item in index.GetValueOrDefault(setKey) ?? [])
                if (exists.Add(item))
                    result.Add((item, 1));
        // 战鼓(2050NN)与治疗宝珠(2070NN)是同一阶位的第 9/10 件装备：表里只在 10/20/21/23 阶
        // 写过几件，其余阶位一件都没有，实机就是“镯链靴腰补上了，但战鼓和治疗宝珠 6 阶以后不爆”。
        // 没有复活戒指可参照的怪（尸王、麒麟、白虎这类低阶）才用套装阶位兜底。
        foreach (int rank in accessoryRanks)
            foreach (int baseId in AccessoryBaseIds)
            {
                int accessory = baseId + rank;
                if (BagHelper.IsEquipment(this, accessory) && exists.Add(accessory))
                    result.Add((accessory, 1));
            }
        if (accessoryRanks.Count == 0)
            foreach (int rank in setRanks)
                foreach (int baseId in AccessoryBaseIds)
                {
                    int accessory = baseId + rank;
                    if (BagHelper.IsEquipment(this, accessory) && exists.Add(accessory))
                        result.Add((accessory, 1));
                }
        // 20X099「20阶及以上战鼓/治疗宝珠」是原表给觉醒材料(LevelTemplate154.cost4)留的占位，
        // 属性与名字都按 20 阶写死，直接当掉落发出去，玩家看到的就是「20阶及以上战鼓」。
        // 四大特装原表只到 25 阶(204025/205025/206025/207025)，所以 25 阶以上一律封顶 25 阶；
        // 21~25 阶的图按该图自身阶位落成具体阶，不再出现「20阶及以上」这种名字。
        int heavyRank = 0;
        if (accessoryRanks.Count > 0) heavyRank = accessoryRanks.Max();
        else if (setRanks.Count > 0) heavyRank = setRanks.Max();
        else if (maxSetRank > 25) heavyRank = 25;
        if (lateAccessory && heavyRank == 0) heavyRank = 25;
        if (heavyRank > 0)
            foreach (int baseId in AccessoryBaseIds)
            {
                int accessory = baseId + heavyRank;
                if (BagHelper.IsEquipment(this, accessory) && exists.Add(accessory))
                    result.Add((accessory, 1));
            }
        // 候选里若已带 20X099 占位（原表或本地补表写的），同样换成具体阶的同族装备。
        if (heavyRank > 0)
            for (int slot = 0; slot < result.Count; slot++)
            {
                int item = result[slot].Item;
                if (item is < 204099 or > 207099 || item % 100 != 99) continue;
                int baseId = item - 99;
                if (baseId is 204000 or 205000 or 206000 or 207000)
                    result[slot] = (baseId + heavyRank, result[slot].Count);
            }
        return result;
    }

    /// <summary>从「【寒霜】|4」里取出阶位数字。</summary>
    /// <param name="setKey">套装键。</param><returns>阶位；解析失败返回 0。</returns>
    private static int SetKeyRank(string setKey)
    {
        int bar = setKey.LastIndexOf('|');
        return bar < 0 || !int.TryParse(setKey.AsSpan(bar + 1), NumberStyles.None,
            CultureInfo.InvariantCulture, out int rank) ? 0 : rank;
    }

    /// <summary>读取装备所属整套的键；散件、非装备或命名不带【】时返回空串。</summary>
    /// <param name="itemId">物品配置编号。</param><returns>套装键。</returns>
    private string EquipSetKey(int itemId)
    {
        // 击杀热路径：走 EquipConfig/ItemConfig 的主键索引，避免在 2 万条配置里线性扫描。
        if (!BagHelper.IsEquipment(this, itemId) || !TryEntry("ItemConfig", itemId, out JsonElement item) ||
            !item.TryGetProperty("name", out JsonElement nameValue) || nameValue.ValueKind != JsonValueKind.String)
            return string.Empty;
        int rank = item.TryGetProperty("itemRank", out JsonElement rankValue) && rankValue.TryInt32(out int value)
            ? value : 0;
        return SetKeyOf(nameValue.GetString() ?? string.Empty, rank);
    }

    /// <summary>把「【寒霜】仙王·斩」收敛为「【寒霜】|4」，同套八个部位共用同一键。</summary>
    /// <param name="name">物品全名。</param><param name="rank">装备阶位。</param><returns>套装键。</returns>
    private static string SetKeyOf(string name, int rank)
    {
        if (name.Length < 3 || name[0] != '【') return string.Empty;
        int close = name.IndexOf('】', 1);
        return close < 1
            ? string.Empty
            : string.Concat(name.AsSpan(0, close + 1), "|", rank.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>建立套装键到整套装备编号的索引，只在首次出现残表时扫描一次。</summary>
    /// <returns>套装键到装备编号的只读索引。</returns>
    private Dictionary<string, List<int>> EquipSetIndex()
    {
        lock (equipMarkerLock)
        {
            if (equipMarkerByMarker is not null) return equipMarkerByMarker;
            Dictionary<string, List<int>> index = new(StringComparer.Ordinal);
            foreach (JsonProperty row in Table("ItemConfig").EnumerateObject())
            {
                if (!int.TryParse(row.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int itemId) ||
                    !row.Value.TryGetProperty("name", out JsonElement nameValue) ||
                    nameValue.ValueKind != JsonValueKind.String ||
                    !row.Value.TryGetProperty("itemRank", out JsonElement rankValue) ||
                    !rankValue.TryInt32(out int rank) || !BagHelper.IsEquipment(this, itemId))
                    continue;
                string setKey = SetKeyOf(nameValue.GetString() ?? string.Empty, rank);
                if (setKey.Length == 0) continue;
                if (!index.TryGetValue(setKey, out List<int>? list)) index[setKey] = list = [];
                list.Add(itemId);
            }
            equipMarkerByMarker = index;
            return index;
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
        // 副本材料（五行·圣魂石 10010 / 混沌石 10011）在 MonstersConfig.award 里是 rewardType1 的
        // 实体奖励，原服每只混沌鬼王必给；本地掉落引擎把非装备物品一律归 otherRare(1bps)，
        // 会把它们压成“永远不掉”。这里给一份显式材料清单，命中后走 material 族按必掉算。
        MaterialDropItems = local.TryGetProperty("materialDropItems", out JsonElement materials) &&
            materials.ValueKind == JsonValueKind.Array
            ? [.. materials.EnumerateArray().Where(value => value.TryInt32(out _)).Select(value => value.GetInt32())]
            : [];
        // 猎魔图鉴在本服单独补一条掉落轮次，爆率允许本地调整；旧规则文件没有该键时按默认值。
        AtlasDropRules = local.TryGetProperty("atlasDropRules", out JsonElement atlasDrops) &&
            atlasDrops.ValueKind == JsonValueKind.Object ? atlasDrops : default;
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
                // 神龙幻境31004与多BOSS31005自身Area.born为空，但分别复用map20094/map20095；
                // 封神大世界36601~36607复用map10127、36620复用map10233，同资源公开场景有真实born0。
                // 缺born的个人副本/封神公共图继承该真实坐标并在本图网格校验，不按地图中心伪造入口，
                // 否则客户端读hasDefaultBorn=false会弹“缺少明确的出生点”。
                if (!hasBorn && (DragonDungeonHelper.IsPrivateMap(sceneId) || HolyWorldBorn.IsMap(sceneId)))
                    (bornX, bornY, hasBorn) = SharedResourceBorn(sceneId,
                        scene.Definition.GetProperty("mapfilename").GetString()!, scene.Grid, scenes);
                MapGrid grid = scene.Grid;
                // 无born0且没有可继承真实born的场景（封神主图36600、天道龙魂殿/天宫龙阙31701~31716、
                // 洪荒山海31901~31905、瑶池圣地/修罗战域261401~261404、飞升之路32001~32007 等）统一按本图
                // 网格中心最近通行格兜底：只有存在可通行格才会落到此处，坐标仍以本图网格复核。
                // 否则进图侧 Anchor 直接抛“该地图缺少明确的出生点”，整张图连验证都进不去。
                if (!hasBorn)
                    (bornX, bornY, hasBorn) = HolyWorldBorn.CenterWalkable(
                        grid.Columns, grid.Rows, grid.IsWalkable);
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

    /// <summary>从同一地图资源的其它场景继承真实born0，仅用于自身没有出生点的个人副本。</summary>
    /// <remarks>坐标必须来自已加载的ScenesAreaConfig并且在本图网格可通行；没有可验证来源时继续按缺born处理。</remarks>
    /// <param name="sceneId">当前缺born的个人副本场景。</param><param name="resource">当前地图资源文件名。</param>
    /// <param name="grid">当前场景实际共享的网格。</param><param name="scenes">全部已加载场景目录。</param>
    /// <returns>继承的真实born0坐标及是否可用。</returns>
    private static (int X, int Y, bool Valid) SharedResourceBorn(int sceneId, string resource, MapGrid grid,
        Dictionary<int, (JsonElement Definition, JsonElement Area, MapGrid Grid)> scenes)
    {
        foreach ((int sibling, var candidate) in scenes.OrderBy(entry => entry.Key))
        {
            if (sibling == sceneId ||
                !candidate.Definition.TryGetProperty("mapfilename", out JsonElement file) ||
                !string.Equals(file.GetString(), resource, StringComparison.Ordinal))
                continue;
            if (!candidate.Area.TryGetProperty("born", out JsonElement borns) ||
                borns.ValueKind != JsonValueKind.Array)
                continue;
            foreach (JsonElement born in borns.EnumerateArray())
            {
                if (born.ValueKind != JsonValueKind.Object ||
                    !born.TryGetProperty("id", out JsonElement id) || id.GetInt32() != 0 ||
                    !born.TryGetProperty("posX", out JsonElement x) ||
                    !born.TryGetProperty("posY", out JsonElement y))
                    continue;
                int px = x.GetInt32(), py = y.GetInt32();
                if (grid.IsWalkable(px, py)) return (px, py, true);
            }
        }
        return (-1, -1, false);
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
        string destination = Path.Combine(AppContext.BaseDirectory, "Data", "map-coverage-report.json");
        // 报告体积大且只用于诊断；已有报告时跳过重写，避免每次开服额外写入数十MB。
        if (!ShouldWriteCoverageReport(destination)) return;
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
