using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WebGame.Server;

/// <summary>
/// 猎魔图鉴(354001~)的掉落来源。
/// 权威口径是 <c>TuJianConfig[id]["0"].gainParam[2]</c> 指向的 <c>GainItemConfig</c>：
/// 例如 id124~136 的 gainParam=[13,7014,772]，而 GainItemConfig[772] = {gainWay:[7,"LeadBoss2Panel",0,55]}，
/// 即「55阶以上领主BOSS掉落」。所以图鉴卡不是大陆野怪掉的，而是按
/// <c>NewLeadBossConfig</c> 的 <c>tagLevel</c>（领主BOSS阶数）门槛掉的；
/// desc1 里的「13大陆以上怪物」只是客户端展示文案。
/// 瑶池圣地段（羊88~102）按层数、领主副本段（85~87）按指定阶的领主BOSS 掉落。
/// </summary>
internal static partial class AtlasDropHelper
{
    /// <summary>图鉴条目起始编号；354001 与 TuJianId 71 一一对应，逐条递增。</summary>
    private const int FirstTuJianId = 71;

    /// <summary>图鉴物品起始编号；条目物品编号 = 354001 + (TuJianId - 71)。</summary>
    private const int FirstAtlasItemId = 354001;

    /// <summary>角色已获得的图鉴物品在 Counters 中的键前缀；值为1表示该卡已进过背包。</summary>
    public const string OwnedCounterPrefix = "atlas-item:";

    /// <summary>图鉴物品编号区间上界；超出即不是猎魔图鉴卡。</summary>
    private const int LastAtlasItemId = 354400;

    private static readonly ConcurrentDictionary<GameConfig, AtlasCatalog> catalogs = new();

    private static int atlasLogLines;

    /// <summary>图鉴掉落判定规则。</summary>
    internal enum AtlasRule
    {
        /// <summary>领主BOSS 阶数门槛（GainItemConfig gainWay=[7,"LeadBoss2Panel",_,N]）。</summary>
        LeadBossTier,

        /// <summary>指定领主BOSS（GainItemConfig gainWay=[7,"LeadFuBenPanel",_,index]）。</summary>
        LeadBossIds,

        /// <summary>专属场景层级（瑶池圣地N层）。</summary>
        Scene
    }

    /// <summary>一条图鉴掉落来源。</summary>
    /// <param name="TuJianId">TuJianConfig 主键。</param>
    /// <param name="ItemId">图鉴物品编号。</param>
    /// <param name="Name">图鉴物品名。</param>
    /// <param name="Source">原服获取途径描述（GainItemConfig.des）。</param>
    /// <param name="Rule">判定规则。</param>
    /// <param name="BossTier">领主BOSS 最低阶数；不按阶判定时为 0。</param>
    /// <param name="BossIds">指定领主BOSS 模板号；不指定时为空。</param>
    /// <param name="SceneToken">专属场景名片段；非场景来源为空。</param>
    /// <param name="SceneLayer">专属场景层数；无层数为 0。</param>
    internal sealed record AtlasEntry(int TuJianId, int ItemId, string Name, string Source,
        AtlasRule Rule, int BossTier, int[] BossIds, string SceneToken, int SceneLayer, bool Suit = false);

    /// <summary>解析后的图鉴来源目录与爆率。</summary>
    /// <param name="Entries">全部可掉落条目。</param>
    /// <param name="LeadBossChanceBps">领主BOSS 每次击杀的命中万分比（逐条判定）。</param>
    /// <param name="SceneChanceBps">专属场景每次击杀的命中万分比。</param>
    /// <param name="SceneBossChanceBps">专属场景 BOSS 的命中万分比。</param>
    /// <param name="SuitChanceBps">套装图鉴（精锐兵/骁勇士/五虎将）场景内普通怪的命中万分比。</param>
    /// <param name="SuitBossChanceBps">套装图鉴场景内 BOSS 的命中万分比。</param>
    /// <param name="BossTiers">领主BOSS 模板号 → 阶数。</param>
    internal sealed record AtlasCatalog(AtlasEntry[] Entries, int LeadBossChanceBps,
        int SceneChanceBps, int SceneBossChanceBps, int SuitChanceBps, int SuitBossChanceBps,
        Dictionary<int, int> BossTiers);

    /// <summary>按怪物所在实例与模板号掷图鉴掉落。</summary>
    /// <param name="config">固定配置。</param>
    /// <param name="owner">击杀归属角色；用于排除已经进过背包的图鉴卡。</param>
    /// <param name="instanceId">怪物所在实例编号。</param>
    /// <param name="monsterId">刚确认死亡的怪物模板编号。</param>
    /// <param name="boss">调用方已确认的 BOSS 判定。</param>
    /// <returns>命中的图鉴物品编号列表；未命中返回空列表。</returns>
    public static List<int> RollDrops(GameConfig config, RoleInfo owner, int instanceId, int monsterId, bool boss)
    {
        AtlasCatalog catalog = catalogs.GetOrAdd(config, Build);
        List<int> result = [];
        if (catalog.Entries.Length == 0)
            return result;
        catalog.BossTiers.TryGetValue(monsterId, out int bossTier);
        // 领主BOSS 段只认「各大陆自己的Boss图」：400001~400200 的荒野/大陆场景里
        // minMapShowIds 指定的那只领主BOSS，副本(401xxx/402xxx)复用的同名BOSS不再掉图鉴，
        // 避免一张图连刷一堆卡。
        bool mainlandBossMap = instanceId is >= 400001 and <= 400200;
        string instanceName = InstanceName(config, instanceId);
        HashSet<int> owned = OwnedItems(owner);
        List<AtlasEntry> hits = [];
        foreach (AtlasEntry entry in catalog.Entries)
        {
            // 已经进过背包（或还在背包里）的卡不再进池：图鉴是收集玩法，
            // 重复投递只会占格子，也会把后续卡挤掉。
            if (owned.Contains(entry.ItemId))
                continue;
            int chanceBps;
            switch (entry.Rule)
            {
                case AtlasRule.LeadBossTier:
                    // 领主BOSS 阶数门槛：只有大陆图里该阶及以上的领主BOSS 才进入掉落池。
                    if (!mainlandBossMap || bossTier == 0 || bossTier < entry.BossTier)
                        continue;
                    chanceBps = catalog.LeadBossChanceBps;
                    break;
                case AtlasRule.LeadBossIds:
                    if (!mainlandBossMap || !entry.BossIds.Contains(monsterId))
                        continue;
                    chanceBps = catalog.LeadBossChanceBps;
                    break;
                default:
                    if (!MatchesScene(instanceName, entry))
                        continue;
                    // 套装图鉴（精锐兵 165~172 / 骁勇士 173~177 / 五虎将 178~182）只挂 2~18 只怪，
                    // 按普通场景 1.5% 根本刷不出 8 件套，单独给一档更高的场景爆率。
                    chanceBps = entry.Suit
                        ? boss ? catalog.SuitBossChanceBps : catalog.SuitChanceBps
                        : boss ? catalog.SceneBossChanceBps : catalog.SceneChanceBps;
                    break;
            }
            if (!DropRuleHelper.Roll(chanceBps))
                continue;
            hits.Add(entry);
        }
        if (hits.Count == 0)
            return result;
        // 命中多张时随机取一张。原实现按配置顺序取第一条然后 break：领主BOSS 爆率 100% 时
        // 第一条（354001 赤霄蟠龙）每只必中并立刻终止循环，后面 41 张永远轮不到。
        AtlasEntry hit = hits[FastRandom.GetRandomInt(0, hits.Count - 1)];
        result.Add(hit.ItemId);
        if (Interlocked.Increment(ref atlasLogLines) <= 400)
            UIMessage.SendLogger($"猎魔图鉴掉落：实例{instanceId}({instanceName}) 怪{monsterId}" +
                $"{(bossTier != 0 ? $"(领主{bossTier}阶)" : string.Empty)} " +
                $"命中{hit.ItemId}({hit.Name}) 来源「{hit.Source}」 候选{hits.Count}张 池{owned.Count}已拥有");
        return result;
    }

    /// <summary>判断物品编号是否落在猎魔图鉴卡区间。</summary>
    /// <param name="itemId">物品编号。</param>
    /// <returns>是图鉴卡时为真。</returns>
    public static bool IsAtlasItem(int itemId) => itemId is >= FirstAtlasItemId and <= LastAtlasItemId;

    /// <summary>登记一张已经进入背包的图鉴卡，之后该卡不再参与掉落。</summary>
    /// <param name="role">角色事实。</param>
    /// <param name="itemId">图鉴物品编号。</param>
    public static void MarkOwned(RoleInfo role, int itemId)
    {
        if (!IsAtlasItem(itemId))
            return;
        role.Game.Counters[OwnedCounterPrefix + itemId.ToString(CultureInfo.InvariantCulture)] = 1;
    }

    /// <summary>收集角色已经拥有（进过背包或仍在背包/穿戴中）的图鉴卡编号。</summary>
    /// <param name="role">击杀归属角色。</param>
    /// <returns>已拥有编号集合。</returns>
    private static HashSet<int> OwnedItems(RoleInfo role)
    {
        HashSet<int> owned = [];
        foreach (string key in role.Game.Counters.Keys)
        {
            if (key.Length <= OwnedCounterPrefix.Length ||
                !key.StartsWith(OwnedCounterPrefix, StringComparison.Ordinal))
                continue;
            if (int.TryParse(key.AsSpan(OwnedCounterPrefix.Length), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out int itemId) && IsAtlasItem(itemId))
                owned.Add(itemId);
        }
        // 首次拾取前卡还在背包里，Counters 尚未登记；同时认背包与穿戴事实。
        foreach (ItemInfo item in role.Game.Items)
            if (IsAtlasItem(item.ItemId))
                owned.Add(item.ItemId);
        return owned;
    }

    /// <summary>启动预热：提前解析图鉴目录并打印来源统计，便于确认领主BOSS阶数覆盖。</summary>
    /// <param name="config">固定配置。</param>
    public static void WarmUp(GameConfig config) => catalogs.GetOrAdd(config, Build);

    /// <summary>启动自检：打印解析到的图鉴条目数与各来源的爆率。</summary>
    /// <param name="catalog">已解析的来源目录。</param>
    private static void LogSelfCheck(AtlasCatalog catalog)
    {
        int tierEntries = catalog.Entries.Count(value => value.Rule == AtlasRule.LeadBossTier);
        int idEntries = catalog.Entries.Count(value => value.Rule == AtlasRule.LeadBossIds);
        int sceneEntries = catalog.Entries.Count(value => value.Rule == AtlasRule.Scene);
        int suitEntries = catalog.Entries.Count(value => value.Suit);
        int maxTier = catalog.BossTiers.Count == 0 ? 0 : catalog.BossTiers.Values.Max();
        UIMessage.SendLogger($"猎魔图鉴自检：可掉条目 {catalog.Entries.Length} 件" +
            $"（领主阶{tierEntries}/指定领主{idEntries}/场景{sceneEntries}/其中套装{suitEntries}），" +
            $"领主{PercentText(catalog.LeadBossChanceBps)}，" +
            $"场景{PercentText(catalog.SceneChanceBps)}/BOSS{PercentText(catalog.SceneBossChanceBps)}，" +
            $"套装场景{PercentText(catalog.SuitChanceBps)}/BOSS{PercentText(catalog.SuitBossChanceBps)}，" +
            $"领主BOSS模板 {catalog.BossTiers.Count} 个，最高{maxTier}阶。");

        static string PercentText(int bps) => $"{(bps / 100.0).ToString("0.##", CultureInfo.InvariantCulture)}%";
    }

    /// <summary>读取实例名；缺失时返回空串。</summary>
    private static string InstanceName(GameConfig config, int instanceId) =>
        config.TryEntry("InstanceConfig", instanceId, out JsonElement instance) &&
        instance.TryGetProperty("name", out JsonElement name) && name.ValueKind == JsonValueKind.String
            ? name.GetString() ?? string.Empty
            : string.Empty;

    /// <summary>判断实例名是否命中该图鉴条目的专属场景。</summary>
    private static bool MatchesScene(string instanceName, AtlasEntry entry)
    {
        if (instanceName.Length == 0)
            return false;
        if (!instanceName.Contains(entry.SceneToken, StringComparison.Ordinal))
            return false;
        if (entry.SceneLayer == 0)
            return true;
        return instanceName.Contains(LayerText(entry.SceneLayer), StringComparison.Ordinal);
    }

    /// <summary>层数转中文数字片段，与实例名「·一层」写法一致。</summary>
    private static string LayerText(int layer) => layer switch
    {
        1 => "一层", 2 => "二层", 3 => "三层", 4 => "四层", 5 => "五层",
        6 => "六层", 7 => "七层", 8 => "八层", 9 => "九层", 10 => "十层",
        _ => layer.ToString(CultureInfo.InvariantCulture) + "层"
    };

    /// <summary>解析 TuJianConfig / GainItemConfig / NewLeadBossConfig 并读取本地爆率，结果按配置实例缓存一次。</summary>
    private static AtlasCatalog Build(GameConfig config)
    {
        int leadBossChanceBps = 800;
        int sceneChanceBps = 90;
        int sceneBossChanceBps = 500;
        int suitChanceBps = 500;
        int suitBossChanceBps = 3000;
        if (config.AtlasDropRules.ValueKind == JsonValueKind.Object)
        {
            JsonElement rules = config.AtlasDropRules;
            leadBossChanceBps = ReadInt(rules, "leadBossChanceBps", ReadInt(rules, "bossChanceBps", leadBossChanceBps));
            sceneChanceBps = ReadInt(rules, "sceneChanceBps", sceneChanceBps);
            sceneBossChanceBps = ReadInt(rules, "sceneBossChanceBps", sceneBossChanceBps);
            suitChanceBps = ReadInt(rules, "suitAtlasChanceBps", suitChanceBps);
            suitBossChanceBps = ReadInt(rules, "suitAtlasBossChanceBps", suitBossChanceBps);
        }
        Dictionary<int, int> bossTiers = BossTierMap(config);
        Dictionary<int, int> leadBossRows = LeadBossRowMap(config);
        List<AtlasEntry> entries = [];
        if (config.Table("TuJianConfig").ValueKind != JsonValueKind.Object)
            return new AtlasCatalog([], leadBossChanceBps, sceneChanceBps, sceneBossChanceBps,
                suitChanceBps, suitBossChanceBps, bossTiers);
        JsonElement gainTable = config.Table("GainItemConfig");
        foreach (JsonProperty property in config.Table("TuJianConfig").EnumerateObject())
        {
            if (!int.TryParse(property.Name, NumberStyles.Integer, CultureInfo.InvariantCulture,
                    out int tuJianId) || tuJianId < FirstTuJianId)
                continue;
            if (property.Value.ValueKind != JsonValueKind.Object ||
                !property.Value.TryGetProperty("0", out JsonElement level) ||
                level.ValueKind != JsonValueKind.Object)
                continue;
            int itemId = FirstAtlasItemId + (tuJianId - FirstTuJianId);
            // 物品必须真实存在于 ItemConfig，否则客户端拾取会拒收，直接跳过该条目。
            if (!config.TryEntry("ItemConfig", itemId, out _))
                continue;
            string name = level.TryGetProperty("name", out JsonElement itemName) &&
                itemName.ValueKind == JsonValueKind.String ? itemName.GetString() ?? string.Empty : string.Empty;
            // 套装图鉴三页签（精锐兵814/骁勇士/五虎将）的 suitType 是 8/9/10，独立一档爆率。
            bool suit = level.TryGetProperty("suitType", out JsonElement suitType) &&
                suitType.ValueKind == JsonValueKind.Number && suitType.TryInt32(out int suitKind) &&
                suitKind is 8 or 9 or 10;
            AtlasEntry? entry = ParseEntry(tuJianId, itemId, name, level, gainTable, leadBossRows, suit);
            if (entry is not null)
                entries.Add(entry);
        }
        AtlasCatalog catalog = new([.. entries], leadBossChanceBps, sceneChanceBps, sceneBossChanceBps,
            suitChanceBps, suitBossChanceBps, bossTiers);
        // 首次实战击杀死时会建一次目录，把解析结果打进日志，便于确认哪些来源真的生效。
        LogSelfCheck(catalog);
        return catalog;
    }

    /// <summary>按 TuJianConfig 条目 + GainItemConfig 解析权威掉落规则。</summary>
    private static AtlasEntry? ParseEntry(int tuJianId, int itemId, string name, JsonElement level,
        JsonElement gainTable, Dictionary<int, int> leadBossRows, bool suit)
    {
        if (level.TryGetProperty("gainParam", out JsonElement gainParam) &&
            gainParam.ValueKind == JsonValueKind.Array && gainParam.GetArrayLength() >= 3 &&
            gainParam[2].ValueKind == JsonValueKind.Number &&
            gainTable.ValueKind == JsonValueKind.Object &&
            gainTable.TryGetProperty(gainParam[2].GetInt32().ToString(CultureInfo.InvariantCulture),
                out JsonElement gainRow) && gainRow.ValueKind == JsonValueKind.Object &&
            gainRow.TryGetProperty("gainWay", out JsonElement gainWay) &&
            gainWay.ValueKind == JsonValueKind.Array)
        {
            string des = gainRow.TryGetProperty("des", out JsonElement d) && d.ValueKind == JsonValueKind.String
                ? d.GetString() ?? string.Empty : string.Empty;
            JsonElement second = gainWay.GetArrayLength() > 1 ? gainWay[1] : default;
            if (second.ValueKind == JsonValueKind.String)
            {
                string way = second.GetString() ?? string.Empty;
                if (way == "LeadBoss2Panel" && gainWay.GetArrayLength() >= 4 &&
                    gainWay[3].ValueKind == JsonValueKind.Number)
                    return new AtlasEntry(tuJianId, itemId, name, des, AtlasRule.LeadBossTier,
                        gainWay[3].GetInt32(), [], "", 0, suit);
                if (way == "LeadFuBenPanel" && gainWay.GetArrayLength() >= 4 &&
                    gainWay[3].ValueKind == JsonValueKind.Number &&
                    leadBossRows.TryGetValue(gainWay[3].GetInt32(), out int leadTier) && leadTier > 0)
                    return new AtlasEntry(tuJianId, itemId, name, des, AtlasRule.LeadBossTier,
                        leadTier, [], "", 0, suit);
            }
            else if (second.ValueKind == JsonValueKind.Number && gainWay.GetArrayLength() >= 3 &&
                gainWay[0].ValueKind == JsonValueKind.Number && gainWay[0].GetInt32() == 7 &&
                gainWay[1].GetInt32() == 9 && gainWay[2].ValueKind == JsonValueKind.Number)
            {
                // 瑶池圣地：gainWay=[7,9,层数]，按层数限定场景。
                // 注意别把 [363,6,N]（身上成圣々圣界）也吞进来，否则五虎将会错挂到瑶池圣地。
                return new AtlasEntry(tuJianId, itemId, name, des, AtlasRule.Scene, 0, [], "瑶池圣地",
                    gainWay[2].GetInt32() + 1, suit);
            }
        }
        // 兜底：仍按 desc1 的场景写法解析（盘古々XX / 封神试炼·X层 / 肉身成圣々圣界）。
        string source = level.TryGetProperty("desc1", out JsonElement desc) &&
            desc.ValueKind == JsonValueKind.String ? desc.GetString() ?? string.Empty : string.Empty;
        if (source.Length == 0 || source.EndsWith("礼包", StringComparison.Ordinal) || source == "活动获取")
            return null;
        Match yaochi = YaochiPattern().Match(source);
        if (yaochi.Success)
            return new AtlasEntry(tuJianId, itemId, name, source, AtlasRule.Scene, 0, [], "瑶池圣地",
                int.Parse(yaochi.Groups[1].Value, CultureInfo.InvariantCulture), suit);
        Match fengshen = FengShenPattern().Match(source);
        if (fengshen.Success)
        {
            string tail = fengshen.Groups[2].Value;
            if (tail.EndsWith("层", StringComparison.Ordinal))
            {
                Match layer = LayerPattern().Match(tail);
                int sceneLayer = layer.Success ? ChineseNumber(layer.Groups[1].Value) : 0;
                return new AtlasEntry(tuJianId, itemId, name, source, AtlasRule.Scene, 0, [],
                    fengshen.Groups[1].Value, sceneLayer, suit);
            }
            return new AtlasEntry(tuJianId, itemId, name, source, AtlasRule.Scene, 0, [], tail, 0, suit);
        }
        int split = source.LastIndexOf('々');
        if (split >= 0 && split + 1 < source.Length)
        {
            string token = source[(split + 1)..].TrimEnd('界');
            return token.Length == 0 ? null : new AtlasEntry(tuJianId, itemId, name, source,
                AtlasRule.Scene, 0, [], token, 0, suit);
        }
        return null;
    }

    /// <summary>从 NewLeadBossConfig 读领主BOSS 模板号(120101~120186) → 阶数（tagLevel）。</summary>
    /// <remarks>
    /// 只收「N阶『领主』BOSS」这一族：同表 group2 是尸王/虹魔教主这类普通怪、group3 是法象BOSS，
    /// 至尊(130xxx)/火龙(140xxx) 也不在此表；图鉴只认领主BOSS，其他BOSS与稀有怪一律不进表。
    /// </remarks>
    private static Dictionary<int, int> BossTierMap(GameConfig config)
    {
        Dictionary<int, int> tiers = [];
        if (config.Table("NewLeadBossConfig").ValueKind != JsonValueKind.Object)
            return tiers;
        foreach (JsonProperty group in config.Table("NewLeadBossConfig").EnumerateObject())
        {
            if (group.Value.ValueKind != JsonValueKind.Object)
                continue;
            foreach (JsonProperty row in group.Value.EnumerateObject())
            {
                if (row.Value.ValueKind != JsonValueKind.Object ||
                    !row.Value.TryGetProperty("bossId", out JsonElement ids) ||
                    ids.ValueKind != JsonValueKind.Array ||
                    !row.Value.TryGetProperty("tagLevel", out JsonElement tag) ||
                    tag.ValueKind != JsonValueKind.Number || !tag.TryInt32(out int tier) || tier <= 0)
                    continue;
                foreach (JsonElement id in ids.EnumerateArray())
                {
                    if (id.ValueKind != JsonValueKind.Number || !id.TryInt32(out int bossId) ||
                        bossId is not (>= 120101 and <= 120186))
                        continue;
                    if (!tiers.TryGetValue(bossId, out int old) || tier < old)
                        tiers[bossId] = tier;
                }
            }
        }
        return tiers;
    }

    /// <summary>从 NewLeadBossConfig 第1组读「行号 → 阶数」，供 LeadFuBenPanel 的指定领主行使用。</summary>
    private static Dictionary<int, int> LeadBossRowMap(GameConfig config)
    {
        Dictionary<int, int> rows = [];
        JsonElement table = config.Table("NewLeadBossConfig");
        if (table.ValueKind != JsonValueKind.Object ||
            !table.TryGetProperty("1", out JsonElement group) || group.ValueKind != JsonValueKind.Object)
            return rows;
        foreach (JsonProperty row in group.EnumerateObject())
        {
            if (!int.TryParse(row.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) ||
                row.Value.ValueKind != JsonValueKind.Object ||
                !row.Value.TryGetProperty("tagLevel", out JsonElement tag) ||
                tag.ValueKind != JsonValueKind.Number || !tag.TryInt32(out int tier) || tier <= 0)
                continue;
            rows[index] = tier;
        }
        return rows;
    }

    /// <summary>读取配置对象中的整数字段。</summary>
    private static int ReadInt(JsonElement element, string name, int fallback) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number &&
        value.TryInt32(out int result) ? result : fallback;

    /// <summary>把「一~十九」等中文数字转成整数；无法识别返回 0。</summary>
    private static int ChineseNumber(string text)
    {
        if (text.Length == 0)
            return 0;
        int total = 0;
        int current = 0;
        foreach (char ch in text)
        {
            int digit = ch switch
            {
                '一' => 1, '二' => 2, '三' => 3, '四' => 4, '五' => 5,
                '六' => 6, '七' => 7, '八' => 8, '九' => 9, _ => 0
            };
            if (digit != 0)
                current = digit;
            else if (ch == '十')
                total += (current == 0 ? 1 : current) * 10;
            else
                return 0;
            if (ch == '十')
                current = 0;
        }
        return total + current;
    }

    /// <summary>匹配「瑶池圣地N层」。</summary>
    [GeneratedRegex(@"^瑶池圣地(\d+)层$", RegexOptions.CultureInvariant)]
    private static partial Regex YaochiPattern();

    /// <summary>匹配「封神试炼·X层」「封神战场·XX」。</summary>
    [GeneratedRegex(@"^(封神试炼|封神战场)·(.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex FengShenPattern();

    /// <summary>匹配层数后缀。</summary>
    [GeneratedRegex(@"^([一二三四五六七八九十]+)层$", RegexOptions.CultureInvariant)]
    private static partial Regex LayerPattern();
}
