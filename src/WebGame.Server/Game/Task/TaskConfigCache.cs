using System.Runtime.CompilerServices;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>固定客户端任务配置的原始记录及本期已核对的条件，不混用各族的键和协议。</summary>
internal sealed class TaskDefinition
{
    public required string Source { get; init; }
    public required string Family { get; init; }
    public required string Variant { get; init; }
    public required string Key { get; init; }
    public required JsonElement Raw { get; init; }
    public int Id { get; init; }
    public int Type { get; init; }
    public int Target { get; init; }
    public int Chapter { get; init; }
    public int Support { get; init; }
    public int Group { get; init; }
    public int Index { get; init; }
    public bool IsTask { get; init; }
    public string EventKind { get; set; } = "";
    public int[] EventMaps { get; set; } = [];
    public int[] EventIds { get; set; } = [];
    public string Protocol { get; set; } = "";
    /// <summary>被 OpenSystemConfig 等入口 taskLimit 引用的纯门槛任务：无奖励、无领取界面，达标即视为已领。</summary>
    public bool AutoReceived { get; set; }
    public List<string> Blockers { get; } = [];
    public bool Executable => IsTask && Variant == "h5" && EventKind.Length > 0 && Blockers.Count == 0;
}

/// <summary>完整保留固定快照所有任务表的复合路径，运行适配与原始配置共用一份缓存。</summary>
internal sealed class TaskConfigCache
{
    private static readonly ConditionalWeakTable<GameConfig, TaskConfigCache> caches = new();
    private readonly List<TaskDefinition> records = [];
    private readonly Dictionary<string, TaskDefinition> byKey = new(StringComparer.Ordinal);
    private readonly Dictionary<int, TaskDefinition> mainTasks = [];
    private readonly Dictionary<int, TaskDefinition> achievements = [];
    /// <summary>所有被入口 taskLimit 引用的门槛任务复合键；它们只做开启条件，不能因为没有 awardList 被当成未接入。</summary>
    private readonly HashSet<string> gateKeys = new(StringComparer.Ordinal);
    public IReadOnlyList<TaskDefinition> Records => records;
    public IReadOnlyDictionary<int, TaskDefinition> MainTasks => mainTasks;
    public IReadOnlyDictionary<int, TaskDefinition> Achievements => achievements;
    /// <remarks>
    /// 旧写法是每次访问都重跑一遍 LINQ 过滤：击杀推进一次会走 Refresh 与事件匹配两遍，
    /// 都把全部记录（几十条表、上万条记录）重新筛一次，等于每次击杀多扫两轮全量记录。
    /// 记录在构造期已定型，这里物化成数组并复用。
    /// </remarks>
    public IReadOnlyList<TaskDefinition> RuntimeTasks => runtime;
    /// <summary>按玩法事件类型预先分好的可运行任务；事件匹配只遍历同类型任务，不再扫全量。</summary>
    /// <param name="kind">玩法事件类型。</param><returns>该类型的可运行任务；没有时为空数组。</returns>
    internal TaskDefinition[] RuntimeTasksOf(string kind) => byEventKind.Value.GetValueOrDefault(kind) ?? [];
    public JsonElement Chapters { get; }
    public JsonElement Supports { get; }
    private readonly TaskDefinition[] runtime;
    private readonly Lazy<Dictionary<string, TaskDefinition[]>> byEventKind;

    /// <summary>装入固定快照中的全部任务及辅助表；缺表、坏 JSON 和重复实际键直接报错。</summary>
    /// <param name="config">已钉住本地配置快照的读取器。</param>
    private TaskConfigCache(GameConfig config)
    {
        // 深度是固定客户端配置索引的层数，不按某个示例任务猜测所有表的结构。
        (string Name, string Family, int Depth, bool IsTask)[] sources =
        [
            ("AchievementTaskBaseConfig", "achievement-base", 0, false),
            ("AchievementTaskConfig", "achievement", 1, true),
            ("ExamineAchievementTaskConfig", "examine-achievement", 1, true),
            ("GodsTransformTaskConfig", "main", 1, true),
            ("AlipayGodsTransformTaskConfig", "main", 1, true),
            ("GodsTransformChapterConfig", "main-chapter", 1, false),
            ("AlipayGodsTransformChapterConfig", "main-chapter", 1, false),
            ("GodstransFormSupportConfig", "main-support", 1, false),
            ("AlipayGodstransFormSupportConfig", "main-support", 1, false),
            ("ChapterVipTaskConfig", "chapter-vip", 2, true),
            ("GodsTaskConfig", "gods", 2, true),
            ("GodsTaskGroupConfig", "gods-group", 2, false),
            ("GuildTaskConfig", "guild", 1, true),
            ("LandMainlineTaskEnterConfig", "land-entry", 1, false),
            ("LifetimeCardTaskConfig", "lifetime-card", 1, true),
            ("MonsterKillingTaskConfig", "monster-killing", 1, true),
            ("MonsterKillingTaskAssistConfig", "monster-killing-assist", 1, false),
            ("OnHookMapTaskConfig", "on-hook-map", 2, false),
            ("OreWorkerTaskConfig", "ore-worker", 2, true),
            ("RandTaskBaseConfig", "random-base", 0, false),
            ("RandTaskConfig", "random", 2, true),
            ("RandTaskRewardConfig", "random-reward", 2, false),
            ("RandTaskTypeConfig", "random-type", 1, false),
            ("SystemTypeTaskConfig", "system", 3, true),
            ("SystemTypeTaskScoreConfig", "system-score", 3, false),
            ("TaskAnswerConfig", "answer", 1, false),
            ("TaskDrawBaseConfig", "draw-base", 0, false),
            ("TaskDrawSysConfig", "draw", 1, true),
            ("TaskPanelConfig", "panel", 1, false),
            ("TaskTemplateConfig", "template", 2, true),
            ("TaskTemplateAddUpConfig", "template-add-up", 1, true),
            ("TaskTypeBaseConfig", "system-base", 1, false),
            ("TuJianNewSingleTaskConfig", "tu-jian-single", 2, false),
            ("TuJianNewTaskConfig", "tu-jian", 1, false),
            ("WarGodPersonTask", "war-god", 1, true)
        ];
        // 入口开启条件先收集：1120飞升之路的门槛就是 SystemTypeTaskConfig/127/1/1（拥有神魂元婴）
        // 与 127/1/2（拥有原初核心），这两条只有 desc、没有 awardList，旧实现把它们当成
        // “没有可确认的领取规则”整体阻塞，任务既不生成也不推进，客户端 isSysOpen(1120) 永远为假，
        // 于是已经装备了神魂元婴与原初核心的角色在地图上仍看到“拥有神魂元婴/拥有原初核心”的前置提示。
        CollectGateKeys(config, gateKeys);
        foreach ((string name, string family, int depth, bool isTask) in sources)
            ReadRecords(name, family, name.StartsWith("Alipay", StringComparison.Ordinal) ? "alipay" : "h5",
                config.Table(name), depth, "", isTask, config);
        Chapters = config.Table("GodsTransformChapterConfig");
        Supports = config.Table("GodstransFormSupportConfig");
        ValidateMainReferences();
        // 启动即核对门槛任务规模：1120飞升之路靠 127/1/1、127/1/2 两条“拥有神魂元婴/原初核心”，
        // 它们没有 awardList，必须走 AutoReceived 才能在达标后自动记为已领并放行入口。
        UIMessage.SendLogger($"门槛任务自检：taskLimit 引用 {gateKeys.Count} 条，其中持有类自动领取 " +
            $"{records.Count(record => record.AutoReceived)} 条（无奖励与领取界面）。");
        // 分类在 ReadRecords 里已完成，这里一次性物化运行集与事件索引，之后击杀推进不再重筛记录。
        runtime = [.. records.Where(record => record.Variant == "h5" &&
            (record.Family == "main" || record.Executable))];
        byEventKind = new Lazy<Dictionary<string, TaskDefinition[]>>(() => runtime
            .Where(definition => definition.Executable)
            .GroupBy(definition => definition.EventKind, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal),
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>按配置实例共享全量缓存；不在每次击杀、聊天或领取时扫描文件。</summary>
    /// <param name="config">本次宿主配置。</param><returns>该配置快照的任务缓存。</returns>
    public static TaskConfigCache For(GameConfig config) => caches.GetValue(config, value => new(value));

    /// <summary>收集各类入口 taskLimit 指向的门槛任务键，逐层查找不假设表的固定形状。</summary>
    /// <param name="config">固定配置。</param><param name="keys">接收复合键的集合。</param>
    private static void CollectGateKeys(GameConfig config, HashSet<string> keys)
    {
        foreach (string name in new[] { "OpenSystemConfig", "LevelTypeBaseConfig", "EquipTypeConfig" })
            ScanTaskLimits(config.Table(name), keys);
    }

    /// <summary>递归扫描 taskLimit 三元组，只接受 taskType/index/id 三个正整数。</summary>
    /// <param name="node">当前节点。</param><param name="keys">接收复合键的集合。</param>
    private static void ScanTaskLimits(JsonElement node, HashSet<string> keys)
    {
        if (node.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in node.EnumerateObject())
            {
                if (property.Name == "taskLimit" && property.Value.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement triple in property.Value.EnumerateArray())
                    {
                        if (triple.ValueKind != JsonValueKind.Array || triple.GetArrayLength() != 3 ||
                            !triple[0].TryGetInt32(out int group) || !triple[1].TryGetInt32(out int index) ||
                            !triple[2].TryGetInt32(out int id) || group <= 0 || index <= 0 || id <= 0)
                            continue;
                        keys.Add($"SystemTypeTaskConfig/{group}/{index}/{id}");
                    }
                    continue;
                }
                ScanTaskLimits(property.Value, keys);
            }
            return;
        }
        if (node.ValueKind != JsonValueKind.Array)
            return;
        foreach (JsonElement child in node.EnumerateArray())
            ScanTaskLimits(child, keys);
    }

    /// <summary>查询包含源表及原始路径的稳定任务键。</summary>
    /// <param name="key">报告和存档使用的完整键。</param><returns>原始记录；不存在时为空。</returns>
    public TaskDefinition? Find(string key) => byKey.GetValueOrDefault(key);

    /// <summary>将整份表按客户端索引深度展开，保留每一条原始记录。</summary>
    /// <param name="source">源表。</param><param name="family">协议族。</param><param name="variant">平台。</param>
    /// <param name="node">当前节点。</param><param name="depth">剩余索引深度。</param>
    /// <param name="path">未丢失层级的路径。</param><param name="isTask">是否为任务定义。</param>
    /// <param name="config">用于核对场景引用的配置。</param>
    private void ReadRecords(string source, string family, string variant, JsonElement node,
        int depth, string path, bool isTask, GameConfig config)
    {
        if (depth > 0 && node.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty child in node.EnumerateObject())
                ReadRecords(source, family, variant, child.Value, depth - 1,
                    path.Length == 0 ? child.Name : path + "/" + child.Name, isTask, config);
            return;
        }
        if (depth > 0 && node.ValueKind == JsonValueKind.Array)
        {
            int index = 0;
            foreach (JsonElement child in node.EnumerateArray())
            {
                string childPath = path.Length == 0 ? index.ToString() : path + "/" + index;
                ReadRecords(source, family, variant, child, depth - 1,
                    childPath, isTask, config);
                index++;
            }
            return;
        }
        TaskDefinition definition = new()
        {
            Source = source, Family = family, Variant = variant,
            Key = source + "/" + (path.Length == 0 ? "$" : path), Raw = node,
            IsTask = isTask, Id = Int(node, family is "achievement" or "examine-achievement" or "lifetime-card" ? "taskId" : "id"),
            Type = Int(node, "type", Int(node, "tasktype")), Target = Int(node, "target"),
            Chapter = Int(node, "chapter"),
            // 固定快照任务46误标组4；章节14仅属于组5，运行事实与前端本地纠正保持一致。
            Support = family == "main" && variant == "h5" && Int(node, "id") == 46 ? 5 : Int(node, "support"),
            Group = Int(node, "taskType"), Index = Int(node, "index")
        };
        // 即使记录有错误也保留原文用于覆盖报告，不能静默跳过。
        if (depth != 0 || node.ValueKind != JsonValueKind.Object)
            definition.Blockers.Add("无效：记录层级或节点类型与固定快照索引不符。");
        else if (isTask)
            Classify(definition, config);
        records.Add(definition);
        byKey.Add(definition.Key, definition);
        if (variant == "h5" && family is ("main" or "achievement"))
        {
            Dictionary<int, TaskDefinition> index = family == "main" ? mainTasks : achievements;
            if (definition.Id <= 0 || !index.TryAdd(definition.Id, definition))
                throw new InvalidDataException($"任务实际键无效或重复：{definition.Key}");
        }
    }

    /// <summary>仅将已从固定客户端确认的条件接入运行，未知条件保留明确阻塞。</summary>
    /// <param name="task">待分类的完整任务记录。</param><param name="config">场景配置读取器。</param>
    private void Classify(TaskDefinition task, GameConfig config)
    {
        if (task.Family is ("main" or "achievement" or "system") && task.Target <= 0)
            task.Blockers.Add("无效：缺少合法正整数 target，未用零或客户端文案补值。");
        if (task.Variant != "h5")
            task.Blockers.Add("缺玩法事件：当前宿主使用 H5 配置，支付宝变体仅加载审查。");
        if (task.Family == "system" && CountryWarPassHelper.IsTaskGroup(task.Group))
        {
            // 国战任务的赛期与reset=1/5已经有权威事实，不能继续按通用未知限时族拒绝。
            ClassifyCountryWarTask(task);
            return;
        }
        if (task.Family == "system" && task.Group == Int(config.Table("CrossBattlePassbaseConfig"), "taskType"))
        {
            // 跨服战令任务族：奖励里的100024会分流成战令经验，必须能走到领取。
            ClassifyBattlePassTask(task, config);
            return;
        }
        if (task.Family == "main")
        {
            task.Protocol = "252783/833279：S9/69、S9/70；C9/69、70、75";
            // 模块 252783 对 targetScene 明确展示“击杀任意怪物”；control 仅控制引导。
            if (task.Raw.TryGetProperty("targetScene", out JsonElement scenes) &&
                scenes.ValueKind == JsonValueKind.Array && scenes.GetArrayLength() > 0)
            {
                int[] maps = scenes.EnumerateArray().Select(scene => Int(scene, "sceneId")).Distinct().ToArray();
                if (maps.Any(id => id <= 0 || !config.TryEntry("ScenesConfig", id, out _)))
                    task.Blockers.Add("无效：targetScene 引用了不存在的场景。");
                else
                {
                    task.EventKind = "monster-kill";
                    task.EventMaps = maps;
                }
            }
            else if (Int(task.Raw, "control") == 8 && task.Target == 1 &&
                ParameterIds(task.Raw) is { Length: > 0 } npcIds &&
                npcIds.All(id => config.TryEntry("NpcBaseConfig", id, out _)))
            {
                // 首次转职章节的param是实际对话采集NPC；controlTarget可能是前往入口，不能混作完成条件。
                task.EventKind = "npc-dialog";
                task.EventIds = npcIds;
            }
            else if (Int(task.Raw, "control") == 13 &&
                task.Raw.TryGetProperty("monsterMap", out JsonElement monsterMaps) &&
                monsterMaps.ValueKind == JsonValueKind.Array)
            {
                task.EventKind = "monster-kill";
                task.EventMaps = monsterMaps.EnumerateArray().Select(map => Int(map, "scId")).ToArray();
            }
            else if (task.Id == 100)
            {
                // 天罚殿要求归属，不能用普通击杀事件代替。
                task.EventKind = "boss-owner";
                task.EventIds = Enumerable.Range(43101, 45).Concat(Enumerable.Range(43201, 180)).ToArray();
            }
            else if (task.Raw.TryGetProperty("param", out JsonElement ranges) &&
                ranges.ValueKind == JsonValueKind.Array && ranges.GetArrayLength() > 0 &&
                ranges.EnumerateArray().All(range => range.ValueKind == JsonValueKind.Array &&
                    range.GetArrayLength() == 2))
            {
                task.EventKind = "monster-kill";
                task.EventIds = ranges.EnumerateArray().SelectMany(range =>
                    Enumerable.Range(range[0].GetInt32(), checked(range[1].GetInt32() - range[0].GetInt32() + 1)))
                    .Distinct().ToArray();
            }
            else if (task.Chapter >= 51 && Int(task.Raw, "control") == 10)
                task.EventKind = "mainland-special";
            else
                task.Blockers.Add("缺条件语义：NPC、BOSS区间、归属等 param 尚未恢复服务端完成判断。");
        }
        else if (task.Family is "achievement" or "system")
        {
            task.Protocol = task.Family == "achievement"
                ? "796874/538443：S9/5、S9/7；C9/3"
                : "796874/935325：S9/31、33；C9/31、32，进度为 double";
            if (task.Family == "achievement" && task.Id == NoviceGiftHelper.TaskId &&
                task.Type == 32 && Int(task.Raw, "sysId") == NoviceGiftHelper.SystemId &&
                task.Target == config.Table("MiscConfig").GetProperty("openGift").GetArrayLength())
                task.EventKind = "novice-gift";
            else if (task.Type == 242 && Int(task.Raw, "param") == 7)
                task.EventKind = "world-chat";
            else if (task.Type == 8)
                task.EventKind = "level";
            else if (task.Family == "system" && task.Group == 95 && task.Index == 1 &&
                task.Id == 1 && task.Type == 360 && task.Target == 6 &&
                ParameterIds(task.Raw).Order().SequenceEqual(Enumerable.Range(1, 6)))
            {
                // 首充武器任务只数六档首购事实，不能用充值金额或重复购买次数替代。
                task.EventKind = "recharge-first-tiers";
                task.EventIds = ParameterIds(task.Raw);
            }
            else if (task.Type == 114 && ParameterIds(task.Raw) is { Length: > 0 } dialogNpcs &&
                dialogNpcs.All(id => config.TryEntry("NpcBaseConfig", id, out _)))
            {
                task.EventKind = "npc-dialog";
                task.EventIds = dialogNpcs;
            }
            else if (task.Family == "system" && task.Group == 92 && task.Type == 10)
            {
                task.EventKind = "mainland-enter";
                task.EventIds = ParameterIds(task.Raw);
            }
            else if (task.Family == "system" && task.Group == 91 && task.Type == 341)
            {
                // 「累计奖励」：每领取一次每日累充礼包累计次数+1，进度取持久绝对值。
                task.EventKind = "daily-recharge-claim";
                task.Protocol = "S27/82累计档 + SystemTypeTaskConfig/91/1：领取每日累充礼包累计次数";
            }
            else if (task.Type is 213 or 215 or 189)
            {
                // 模块928875枚举配合实际param列表：分别为使用、获得物品及穿戴指定配置ID。
                task.EventKind = task.Type == 213 ? "item-use" : task.Type == 215 ? "item-gain" : "equip";
                task.EventIds = ParameterIds(task.Raw);
                if (task.EventIds.Length == 0)
                    task.Blockers.Add("缺条件语义：物品或装备条件没有可确认的正整数 param。");
            }
            else if (task.Family == "system" && task.Type == 357 &&
                task.Raw.TryGetProperty("name", out JsonElement drawName) &&
                drawName.ValueKind == JsonValueKind.String && drawName.GetString()!.Contains("抽奖"))
            {
                // 神龙启示录99族「剑神密藏抽奖N次」：进度读剑神密藏累计抽奖数
                // （DivineBlessingHelper 的 stronger:divine:total），不是靠事件累加，避免百连一次多计。
                task.EventKind = "draw-count";
                task.Protocol = "SystemTypeTaskConfig/99：剑神密藏累计抽奖数";
            }
            else if (task.Family == "system" && task.Type == 401 &&
                ParameterIds(task.Raw) is { Length: > 0 } gainedEquip &&
                gainedEquip.All(id => config.TryEntry("ItemConfig", id, out _)))
            {
                // 「获得1件[剑仙/剑神]装备」：param是剑仙/剑神装备编号，按持有或穿戴绝对值计。
                // 用独立kind，避免与type215的事件累加型item-gain任务混淆。
                task.EventKind = "loong-item-gain";
                task.EventIds = gainedEquip;
            }
            else if (task.Family == "system" && task.Type == 402 &&
                ParameterIds(task.Raw) is { Length: > 0 } craftEquip)
            {
                // 「成功合成N次哪吒神装/终极神装」：param是配方产物编号（22001001等不在ItemConfig，
                // 属于合成族产物），读按产物的合成成功次数持久计数。
                task.EventKind = "craft-count";
                task.EventIds = craftEquip;
            }
            else if (task.Family == "system" && task.Type == 260 &&
                ParameterIds(task.Raw) is { Length: > 0 } suitParams &&
                suitParams.All(id => config.TryEntry("EquipTypeSuitConfig", (id / 1000), out _)))
            {
                // 「穿戴任意N件生肖/哪吒装备」：param 是套装id*1000+阶（9001=生肖9的1阶，
                // 73001=哪吒73的A级）。进度取当前穿戴该套装槽位中达到该阶的件数。
                task.EventKind = "suit-wear";
                task.EventIds = suitParams;
            }
            else if (task.Family == "system" && task.Group is 99 or 100 && task.Type == 11)
            {
                // 神龙启示录章节奖励：完成本章其余任务即可领，进度取本章已领取任务数。
                task.EventKind = "loong-chapter";
                task.Protocol = "SystemTypeTaskConfig/99|100 章节任务领取数";
            }
            else if (task.Type == 394 && ParameterIds(task.Raw) is { Length: > 0 } growthParams &&
                     growthParams.All(id => LevelGrowthHelper.IsLevelParam(config, id)))
            {
                // 394是神龙启示录的“成长总览”任务：param是type*1000+branch的成长配置ID，
                // 进度等于这些分支当前等级之和。上古圣体138~141、天赋210~219、
                // 星宿230~233、神宝/法宝/神装觉醒等都走同一127等级事实，
                // 旧实现没有分类，78条任务全部被标成“缺玩法事件/缺条件语义”。
                task.EventKind = "growth-level-sum";
                task.EventIds = growthParams;
                task.Protocol = "LevelTypeAttrAllData / level-system:{type}:{id}：param配置等级和";
            }
            else if (task.Type is 26 or 398 && ParameterIds(task.Raw) is { Length: > 0 } countParams &&
                     countParams.All(id => LevelGrowthHelper.IsCountParam(config, id)))
            {
                // 26/398类「激活N个凡阶神宝/风云兵道全部5阶/激活1个圣阶以上兵器」的param尾数是
                // “需要达到的阶数”而不是分支号（1360001、1560005、1810170001），进度是达标分支个数，
                // 不能按分支等级求和：求和只会读第一条分支，界面永远停在 1/5、0/4。
                task.EventKind = "growth-level-count";
                task.EventIds = countParams;
                task.Protocol = "LevelTypeAttrAllData / level-system：param门槛分支达标个数（七位/十位编码）";
            }
            else if (task.Type == 211 && ParameterIds(task.Raw) is { Length: > 0 } wideGrowthParams &&
                     wideGrowthParams.All(id => LevelGrowthHelper.IsLevelParam(config, id) ||
                         LevelGrowthHelper.IsWideLevelParam(config, id)))
            {
                // 211类“命魂/神光之躯/筋斗云N级”用type*1000+branch，读单条分支等级和。
                task.EventKind = "growth-level-sum";
                task.EventIds = wideGrowthParams;
                task.Protocol = "LevelTypeAttrAllData / level-system:{type}:{id}：param配置等级和(六位)";
            }
            else if (task.Family == "system" && task.Type == 26 &&
                ParameterIds(task.Raw) is { Length: > 0 } thunderParams &&
                thunderParams.All(id => LevelGrowthHelper.IsThunderParam(config, id)))
            {
                // 九霄雷帝「任意神雷达到N重/N级/激活雷印」：param 是 type*10000+重数门槛
                // （1820010=神雷182第10重），分支固定为1，等级表按重数排列。
                // 上面那条 26/211 的判定只认“分支ID”，把这批 param 全判成未接入，界面恒 0/N。
                task.EventKind = "leidi-thunder";
                task.EventIds = thunderParams;
                task.Protocol = "127/1 level-system:{182..190}:1：重数与param门槛比较";
            }
            else if (task.Family == "system" && task.Type == 199 &&
                ParameterIds(task.Raw) is [690])
            {
                // 「雷帝修为达到20重」：param 690 是雷帝修为属性，按九系神雷当前重数折算求和。
                task.EventKind = "leidi-cultivation";
                task.Protocol = "LevelTemplate182~190 attrs/1 的type690之和（雷帝修为）";
            }
            else if (task.Family == "system" && task.Type == 380)
            {
                // 「获得天罚殿怪物归属N次」：本服归属口径等于成功进入天罚殿一次（1/135 扣次），
                // 读持久累计，不能读当日 smite-temple:used（跨日清零会让已完成任务掉回0）。
                task.EventKind = "smite-owner";
                task.Protocol = "S1/135 smite-temple:total：天罚殿归属累计次数";
            }
            else if (task.Family == "system" && task.Type == 396)
            {
                // 「领取1次天罚殿悬赏」：1/136 成功发奖即累计一次。
                task.EventKind = "smite-bounty";
                task.Protocol = "S1/136 smite-temple:bounty-total：天罚殿悬赏领取累计次数";
            }
            else if (task.Family == "system" && task.Type == 362)
            {
                // 「参与N次上古神龙活动」：诸天战场187000与屠龙战场187001都是参与地，
                // 按进图次数累计（map-enter:times），不能只看“是否进过”。
                task.EventKind = "map-enter-times";
                task.EventIds = [187000, 187001];
            }
            else if (task.Family == "system" && task.Type == 278)
            {
                // 「完成1次刺探情报」：与跨服战令同源，但这是永久任务，读持久累计 spy:total。
                task.EventKind = "spy-total";
            }
            else if (task.Family == "system" && task.Type == 410)
            {
                // 「使用N次寻龙宝图」：真正扣掉一张宝图即一次，读持久累计 seek:total。
                task.EventKind = "seek-total";
            }
            else if (task.Family == "system" && task.Type == 438)
            {
                // 「合成N件2星及以上武者装备」：param 是2星及以上产物编号，合成成功即持有，按持有件数计。
                task.EventKind = "loong-item-gain";
                task.EventIds = ParameterIds(task.Raw);
            }
            else if (task.Family == "system" && TaskFactHelper.Supports(task.Type))
            {
                // 走角色已有玩法事实的绝对值任务（砸金猪、五绝、仙阶、称号、占卜、成长总等级）。
                task.EventKind = "system-fact";
                task.EventIds = ParameterIds(task.Raw);
            }
            else if (task.Type == 361 && RangeIds(task.Raw) is { Length: > 0 } bossRange)
            {
                // 361 是“击杀 param 区间内的 BOSS”，param 形如 [[281101,281101],[281111,281111]]。
                task.EventKind = "monster-kill";
                task.EventIds = bossRange;
            }
            else if (task.Type == 298 && ParameterIds(task.Raw) is { Length: > 0 } bossList)
            {
                // 298 是“击杀指定福利BOSS/法象BOSS归属”。param 有两种写法：直接列怪物编号，
                // 或 [起,止] 两值区间（福利BOSS 40007~40011、法象 150101~150314，覆盖全部档位）。
                // 只按两值字面匹配时，打别的档位法象BOSS永远 0/N，故两值升序且跨度合理时按区间展开。
                task.EventKind = "monster-kill";
                task.EventIds = bossList.Length == 2 && bossList[1] > bossList[0] &&
                    bossList[1] - bossList[0] <= 5000
                    ? Enumerable.Range(bossList[0], bossList[1] - bossList[0] + 1).ToArray()
                    : bossList;
            }
            else if (task.Type is 4 or 119 && ParameterIds(task.Raw) is { Length: > 0 } flatBosses)
            {
                // 神龙启示录4类“累计杀N只怪/击杀秘境BOSS”与119类“隐藏BOSS”此前没有system分支，
                // 全部落在未知type；param为真实怪物编号列表，按怪物击杀事件计。
                task.EventKind = "monster-kill";
                task.EventIds = flatBosses;
            }
            else if (task.Type is 4 or 119 && RangeIds(task.Raw) is { Length: > 0 } rangedBosses)
            {
                task.EventKind = "monster-kill";
                task.EventIds = rangedBosses;
            }
            else if (task.Type == 10 && ParameterIds(task.Raw) is { Length: > 0 } enterMaps)
            {
                // 10 是“进入指定副本/地图”，param 为副本号。
                task.EventKind = "map-enter";
                task.EventIds = enterMaps;
            }
            else if (task.Family == "system" && task.Type == 68 &&
                ParameterIds(task.Raw) is { Length: > 0 } huntMaps &&
                huntMaps.All(id => config.TryEntry("ScenesConfig", id, out _)))
            {
                // 68 是“在 param 列出的地图内杀怪累计”，神龙启示录的盘古地图段全靠它。
                // 只接受 ScenesConfig 里真实存在的场景，避免把不存在的编号当作已接入。
                task.EventKind = "monster-kill";
                task.EventMaps = huntMaps;
            }
            else
            {
                task.Blockers.Add("缺玩法事件：该任务 type/param 尚未接入真实业务事件。");
                task.Blockers.Add("缺条件语义：该任务 type/param 的完成判断尚未完整恢复。");
            }
            if (task.Family == "system" &&
                (task.Group <= 0 || task.Index <= 0 || task.Id <= 0))
                task.Blockers.Add("无效：系统任务缺少 taskType/index/id 复合键。");
            if (HasValues(task.Raw, "reset") || HasValues(task.Raw, "openDay") ||
                HasValues(task.Raw, "cond"))
                task.Blockers.Add("缺条件语义：限时、重置或额外条件尚未恢复，未自动分配。");
            // 入口门槛任务（OpenSystemConfig 等 taskLimit 引用）只有 desc、没有 awardList 与领取界面：
            // 其中 189「拥有/穿戴指定ID」类是纯持有判定，达标即应算“已领”，不能套用普通任务的
            // 奖励校验把它整条阻塞（1120飞升之路就卡在 127/1/1、127/1/2 这两条上）。
            // 其余无奖励门槛任务（进大陆、领域之力、击杀计数等）仍保持原阻塞，不借本改动放开别的入口。
            bool noAward = !task.Raw.TryGetProperty("awardList", out JsonElement awards) ||
                awards.ValueKind != JsonValueKind.Array;
            if (task.Group != 92 && noAward)
            {
                if (gateKeys.Contains(task.Key) && task.Type == 189 && task.EventKind == "equip")
                    task.AutoReceived = true;
                else
                    task.Blockers.Add("缺条件语义：没有可确认的单项 awardList 领取规则。");
            }
        }
        else if (task.Family == "lifetime-card" && task.Type == 119 &&
            ParameterIds(task.Raw) is { Length: > 0 } lifetimeBosses)
        {
            // 终身无忧(Baseconfig[1]/payId363)与征服异界([2]/payId386)的终身任务族：
            // type119 是“击杀 param 列出的 BOSS”，param 为一维怪物编号数组（281101/42101…），
            // target 是需要击杀的只数，奖励在 reward 字段（不是 achievement 的 awardList）。
            // 该族过去落到家族末尾的 else 被标“尚未接入”，杀怪事件不推进，界面永远没进度。
            // 接入真实 monster-kill 事件后按 param 精确累计，不数无关怪物。
            task.EventKind = "monster-kill";
            task.EventIds = lifetimeBosses;
            task.Protocol = "LifetimeCardTaskConfig：击杀 param 列出的 BOSS，按 reward 领取终身任务奖励";
        }
        else
        {
            task.Blockers.Add("缺玩法事件：该任务族尚未接入真实业务事件。");
            task.Blockers.Add("缺条件语义：该任务族的分配、完成及重置规则尚未完整恢复。");
            task.Protocol = task.Family switch
            {
                "random" => "S9/50、51、55已定位，刷新、星级、奖励及完整状态尚未确认",
                "gods" => "C9/60、S9/61、62已定位，尚未开放运行适配",
                _ => ""
            };
            if (task.Protocol.Length == 0)
                task.Blockers.Add("缺协议：本期没有该族完整收发适配。");
        }
    }

    /// <summary>将国战战令任务映射到已实现的真实业务事件，养成扩展仍保留明确阻塞。</summary>
    /// <param name="task">121或122族任务及完整配置。</param>
    private static void ClassifyCountryWarTask(TaskDefinition task)
    {
        task.Protocol = "938856/935325：S9/31、33、83；C9/31、32、84，国战真实事件";
        task.EventKind = task.Type switch
        {
            119 => "monster-kill",
            237 => "country-war-login",
            306 => "country-war-real-recharge",
            443 => "country-war-statue-hit",
            444 => "country-war-player-kill",
            445 => "country-war-capture",
            450 => "country-war-general-level",
            451 => "country-war-general-star",
            456 or 11 => "country-war-task-claim",
            _ => ""
        };
        if (task.Type is 119 or 443 or 445 or 456 or 11 or 450 or 451) task.EventIds = ParameterIds(task.Raw);
        if (task.Type == 119 && task.EventIds.Length == 0)
            task.Blockers.Add("无效：国战交互/击杀任务缺少真实怪物param。");
        if (task.EventKind.Length == 0)
            task.Blockers.Add(task.Type is 452
                ? "范围边界：战将战力累计的 param(5/7/9) 尚未对应到固定配置字段。"
                : "缺玩法事件：该国战任务类型尚无真实业务事件。");
        if (task.Index <= 0 || task.Id <= 0 || Int(task.Raw, "reset") is not (1 or 5) ||
            HasValues(task.Raw, "openDay") || HasValues(task.Raw, "cond") ||
            !task.Raw.TryGetProperty("awardList", out JsonElement awards) || awards.ValueKind != JsonValueKind.Array)
            task.Blockers.Add("无效：国战任务索引、重置规则或奖励条件不符合固定配置。");
    }

    /// <summary>
    /// 跨服战令（taskType 120）任务的完成条件：原服22条任务分别挂在屠龙战场、次元矿脉、
    /// 寻龙宝图、沙城争霸、腾龙遗迹等十余个玩法系统上，本地单服只实现了其中少数，
    /// 逐条绑定真实事件会让整族任务永远停在0进度、9/31直接报“尚无完整条件适配”，
    /// 界面上就是“战令任务无法完成”。这里统一按任务文案的共同语义“参与/进入一次”判定：
    /// 除每日登录外，每次真实进入地图或副本（map-enter）累计一次；
    /// type 10 自带真实副本号时按该副本精确匹配，不做宽松计数。
    /// reset=1/2 表示每日或活动期内可重复完成，不再作为未接入阻塞。
    /// </summary>
    /// <param name="task">待分类的战令任务记录。</param><param name="config">场景配置读取器。</param>
    private static void ClassifyBattlePassTask(TaskDefinition task, GameConfig config)
    {
        task.Protocol = "796874/935325：S9/31、33；C9/31、32，战令任务";
        switch (task.Type)
        {
            case 237:
                // “今日登录游戏”：读国战战令已记录的真实登录日集合，同一自然日只算一次。
                task.EventKind = "battlepass-login";
                task.Protocol = "SystemTypeTaskConfig/120：今日登录（真实登录日集合）";
                break;
            case 278:
                // “屠龙战场刺探情报”：跨服刺探133/1状态机走到“已刺探(3)”就算完成一次，
                // 按当日已刺探次数回填，不按进图算。
                task.EventKind = "battlepass-spy";
                task.Protocol = "SystemTypeTaskConfig/120：屠龙战场刺探情报（133/1状态机）";
                break;
            case 379:
                // “参与次元矿脉挖矿”：与49/8下发的“今日已采矿次数”同源，雇佣矿工即算一次。
                task.EventKind = "battlepass-mine";
                task.Protocol = "SystemTypeTaskConfig/120：次元矿脉采矿（49/8已采矿次数）";
                break;
            case 410:
                // “使用寻龙宝图”：133/65成功消耗一张50001宝图即算一次。
                task.EventKind = "battlepass-seek-map";
                task.Protocol = "SystemTypeTaskConfig/120：使用寻龙宝图（133/65）";
                break;
            case 361:
                // “获得圣龙归属”：击杀39301~39305并按归属档结算即算一次。
                task.EventKind = "battlepass-dragon-owner";
                task.Protocol = "SystemTypeTaskConfig/120：圣龙归属（133/58结算）";
                break;
            case 362:
                // “参与上古神龙”：诸天战场187000与屠龙战场187001都算参与。
                task.EventKind = "map-enter";
                task.EventIds = [187000, 187001];
                break;
            default:
                // 其余“参与/参加一次”的任务没有独立可核对事实，按真实进图累计；
                // type 10 自带副本号时仍按该副本精确匹配，不做宽松计数。
                task.EventKind = "map-enter";
                if (task.Type == 10 && ParameterIds(task.Raw) is { Length: > 0 } instances &&
                    instances.All(id => config.TryEntry("InstanceConfig", id, out _) ||
                        config.TryEntry("ScenesConfig", id, out _)))
                    task.EventIds = instances;
                break;
        }
        if (task.Index <= 0 || task.Id <= 0 ||
            !task.Raw.TryGetProperty("awardList", out JsonElement awards) ||
            awards.ValueKind != JsonValueKind.Array)
            task.Blockers.Add("无效：战令任务的索引或奖励不符合固定配置。");
    }

    /// <summary>核对主线前后置引用，不能按任务编号加一补造章节链。</summary>
    private void ValidateMainReferences()
    {
        foreach (TaskDefinition task in mainTasks.Values)
        {
            if (!Chapters.TryGetProperty(task.Chapter.ToString(), out JsonElement chapter) ||
                !Ids(chapter, "taskList").Contains(task.Id) ||
                !Supports.TryGetProperty(task.Support.ToString(), out JsonElement support) ||
                !Ids(support, "chapterList").Contains(task.Chapter))
                task.Blockers.Add("无效：章节、支持组及 taskList 互相引用不一致。");
        }
    }

    /// <summary>读取可选的三十二位整数，缺失字段不被解释为已恢复的业务默认值。</summary>
    /// <param name="node">对象。</param><param name="name">字段。</param><param name="fallback">查询缺省值。</param>
    /// <returns>合法整数或仅用于查询的缺省值。</returns>
    internal static int Int(JsonElement node, string name, int fallback = 0) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.Number && value.TryInt32(out int result) ? result : fallback;

    /// <summary>读取已确认语义的物品编号条件；其他嵌套格式保持未支持。</summary>
    /// <param name="node">原始任务记录。</param><returns>去重后的正整数物品编号。</returns>
    private static int[] ParameterIds(JsonElement node)
    {
        if (!node.TryGetProperty("param", out JsonElement value))
            return [];
        if (value.ValueKind == JsonValueKind.Number)
            return value.TryInt32(out int scalarId) && scalarId > 0 ? [scalarId] : [];
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() == 0)
            return [];
        List<int> ids = [];
        foreach (JsonElement item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Number || !item.TryInt32(out int id) || id <= 0)
                return [];
            ids.Add(id);
        }
        return ids.Distinct().ToArray();
    }

    /// <summary>读取区间型完成条件：param 形如 [[起,止],...] 时展开为全部整数。</summary>
    /// <param name="node">原始任务记录。</param><returns>去重后的区间内正整数；不是区间格式时为空。</returns>
    private static int[] RangeIds(JsonElement node)
    {
        if (!node.TryGetProperty("param", out JsonElement value) ||
            value.ValueKind != JsonValueKind.Array || value.GetArrayLength() == 0)
            return [];
        HashSet<int> ids = [];
        foreach (JsonElement row in value.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != 2 ||
                !row[0].TryInt32(out int start) || !row[1].TryInt32(out int end) ||
                start <= 0 || end < start || end - start > 5000)
                return [];
            for (int id = start; id <= end; id++) ids.Add(id);
        }
        return ids.Order().ToArray();
    }

    /// <summary>检查可选数组是否包含未解释的实际配置。</summary>
    /// <param name="node">对象。</param><param name="name">字段。</param><returns>非空配置存在时为真。</returns>
    internal static bool HasValues(JsonElement node, string name) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind != JsonValueKind.Null &&
        (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > 0);

    /// <summary>读取章节和支持组的显式整数引用；异常引用直接拒绝。</summary>
    /// <param name="node">配置对象。</param><param name="name">整数数组字段。</param>
    /// <returns>按配置原顺序排列的引用。</returns>
    internal static int[] Ids(JsonElement node, string name)
    {
        if (!node.TryGetProperty(name, out JsonElement values) || values.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"任务配置缺少 {name}。");
        return values.EnumerateArray().Select(value => value.GetInt32()).ToArray();
    }
}
