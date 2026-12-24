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
    /// <summary>tagName为taskTip_richang的日常任务每天刷新进度与领取状态。</summary>
    public bool Daily { get; set; }
    public string EventKind { get; set; } = "";
    public int[] EventMaps { get; set; } = [];
    public int[] EventIds { get; set; } = [];
    public string Protocol { get; set; } = "";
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
    public IReadOnlyList<TaskDefinition> Records => records;
    public IReadOnlyDictionary<int, TaskDefinition> MainTasks => mainTasks;
    public IReadOnlyDictionary<int, TaskDefinition> Achievements => achievements;
    public IEnumerable<TaskDefinition> RuntimeTasks => records.Where(record =>
        record.Variant == "h5" && (record.Family == "main" || record.Executable));
    public JsonElement Chapters { get; }
    public JsonElement Supports { get; }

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
        foreach ((string name, string family, int depth, bool isTask) in sources)
            ReadRecords(name, family, name.StartsWith("Alipay", StringComparison.Ordinal) ? "alipay" : "h5",
                config.Table(name), depth, "", isTask, config);
        Chapters = config.Table("GodsTransformChapterConfig");
        Supports = config.Table("GodstransFormSupportConfig");
        ValidateMainReferences();
    }

    /// <summary>按配置实例共享全量缓存；不在每次击杀、聊天或领取时扫描文件。</summary>
    /// <param name="config">本次宿主配置。</param><returns>该配置快照的任务缓存。</returns>
    public static TaskConfigCache For(GameConfig config) => caches.GetValue(config, value => new(value));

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
            IsTask = isTask, Daily = node.ValueKind == JsonValueKind.Object &&
                node.TryGetProperty("tagName", out JsonElement tagName) && tagName.ValueKind == JsonValueKind.String &&
                tagName.GetString() == "taskTip_richang",
            Id = Int(node, family is "achievement" or "examine-achievement" ? "taskId" : "id"),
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
    private static void Classify(TaskDefinition task, GameConfig config)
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
        if (task.Family == "system" && task.Group == ImperiumBountyHelper.TaskGroup)
        {
            // 126 皇图霸业悬赏任务按 imperiumOpenDay 赛季日过滤；已接入 306/474/361 真实业务事件。
            ImperiumBountyHelper.Classify(task, config);
            return;
        }
        if (task.Family == "system" && task.Group == ImperiumBountyHelper.DailyTaskGroup)
        {
            // 128 皇图霸业每日任务：5 条派兵累计兵力里程碑（3000/6000/10000/15000/20000）复用 147/2 真实派兵今日累计。
            ImperiumBountyHelper.ClassifyDaily(task, config);
            return;
        }
        if (task.Family == "system" && task.Group == DailyRechargeTaskHelper.TaskGroup)
        {
            // 91 每日充值面板累计充值次数任务（MiscConfig.dayRecharge=[91,1]）：进度取累计成功充值次数 PurchaseSequence。
            DailyRechargeTaskHelper.Classify(task, config);
            return;
        }
        if (task.Family == "system" && task.Group == AIAssistHelper.LoginTaskGroup &&
            task.Index == AIAssistHelper.LoginTaskIndex && task.Id == AIAssistHelper.LoginTaskId)
        {
            // 96/1/1 智能辅助系统（sysId=738）累计登录天数条件任务：无 awardList，仅作为激活条件/面板进度来源。
            if (task.Type == AIAssistHelper.LoginTaskType && task.Target == AIAssistHelper.LoginTaskTarget &&
                Int(task.Raw, "sysId") == AIAssistHelper.SystemId)
            {
                task.EventKind = AIAssistHelper.LoginTaskEventKind;
                task.Protocol = "796874/935325：S9/31、33；C9/31、32，累计登录天数取 RedPacketActivities.LoginDays";
            }
            else
                task.Blockers.Add("无效：智能辅助登录任务 96/1/1 的 type/target/sysId 与已核对配置不符。");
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
                if (maps.Any(id => id <= 0 || !config.Table("ScenesConfig").TryGetProperty(id.ToString(), out _)))
                    task.Blockers.Add("无效：targetScene 引用了不存在的场景。");
                else
                {
                    task.EventKind = "monster-kill";
                    task.EventMaps = maps;
                }
            }
            else if (Int(task.Raw, "control") == 8 && task.Target == 1 &&
                ParameterIds(task.Raw) is { Length: > 0 } npcIds &&
                npcIds.All(id => config.Table("NpcBaseConfig").TryGetProperty(id.ToString(), out _)))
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
            else if (task.Type == 242 && Int(task.Raw, "param") is 7 or 10)
            {
                // 世界频道(param=7)与跨服频道(param=10)发言日常均由真实聊天成功事件推进。
                int channel = Int(task.Raw, "param");
                task.EventKind = channel == 7 ? "world-chat" : "cross-chat";
                task.EventIds = [channel];
            }
            else if (task.Type == 133)
                // 行会支线：加入或创建行会；完成事实由角色权威GuildId重算。
                task.EventKind = "guild-join";
            else if (task.Family == "achievement" && task.Type == 404 && task.Target == 1 &&
                MainLandGiftHelper.IsAwardTask(config, Int(task.Raw, "param")))
            {
                // 成就 type404（emLandGiftAward，如 260001 领取第1大陆礼包）：param 指向 LandGiftConfig，
                // 客户端按 getRealRecharge() >= LandGiftConfig[param].recharge 置可领取。
                task.EventKind = MainLandGiftHelper.TaskEventKind;
                task.EventIds = [Int(task.Raw, "param")];
            }
            else if (task.Family == "achievement" && task.Type == EquipInsureHelper.TaskType &&
                task.Target == 1)
            {
                // 成就 type413（270000 装备投保）：完成一次真实装备投保（EquipInsureHelper 累计成功次数）。
                // 客户端 TaskType 未单独定义 413，任务列表按服务端下发 state/value 显示可领取，领取走 C9/3。
                task.EventKind = EquipInsureHelper.TaskEventKind;
            }
            else if (task.Family == "achievement" && LegacyBountyHelper.IsDisplayOnlyTask(task.Raw))
            {
                // 成就 type203（emFinishHuntTask，210011 悬赏狼斥候）：1460 config.cfg 缺 HuntTask 三表、
                // CustomWinConf 无 BountyPanel、MonstersConfig 无“狼斥候”；线上 9377 仅下发 state=0/value=0 展示。
                // 本地按线上列表下发对齐，不接伪造事件；真实悬赏玩法仍阻塞。
                task.EventKind = LegacyBountyHelper.TaskEventKind;
                task.Protocol = "796874/538443：S9/5、S9/7；C9/3（仅列表停留下发对齐线上，无真实悬赏玩法事件）";
            }
            else if (task.Family == "system" && task.Type == WarSoulTaskHelper.RecipeTaskType &&
                WarSoulTaskHelper.IsRecipeTask(config, task.Type, task.Target, task.Raw))
            {
                // 系统任务 type402（124/1/1 合成献祭魔鼎 param 111001001、129/1/1 激活战意熔炉 param 123001001）：
                // param 编码 type*1000000+tab*1000+index，按真实合成成功计数 compound:{type}:{tab}:{index}:count 重算。
                task.EventKind = WarSoulTaskHelper.RecipeEventKind;
            }
            else if (task.Type == 265)
                // 玩心盒子/紫玩盒子平台支线：本地按已完成处理，可领取（无道具奖励，仅称号/完成事实）。
                task.EventKind = "platform-box";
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
                dialogNpcs.All(id => config.Table("NpcBaseConfig").TryGetProperty(id.ToString(), out _)))
            {
                task.EventKind = "npc-dialog";
                task.EventIds = dialogNpcs;
            }
            else if (task.Family == "system" && task.Group == 92 && task.Type == 10)
            {
                task.EventKind = "mainland-enter";
                task.EventIds = ParameterIds(task.Raw);
            }
            else if (task.Type is 213 or 215 or 189)
            {
                // 模块928875枚举配合实际param列表：分别为使用、获得物品及穿戴指定配置ID。
                task.EventKind = task.Type == 213 ? "item-use" : task.Type == 215 ? "item-gain" : "equip";
                task.EventIds = ParameterIds(task.Raw);
                if (task.EventIds.Length == 0)
                    task.Blockers.Add("缺条件语义：物品或装备条件没有可确认的正整数 param。");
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
            if (task.Group != 92 && (!task.Raw.TryGetProperty("awardList", out JsonElement awards) ||
                awards.ValueKind != JsonValueKind.Array))
                task.Blockers.Add("缺条件语义：没有可确认的单项 awardList 领取规则。");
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
            456 or 11 => "country-war-task-claim",
            _ => ""
        };
        if (task.Type is 119 or 443 or 445 or 456 or 11) task.EventIds = ParameterIds(task.Raw);
        if (task.Type == 119 && task.EventIds.Length == 0)
            task.Blockers.Add("无效：国战交互/击杀任务缺少真实怪物param。");
        if (task.EventKind.Length == 0)
            task.Blockers.Add(task.Type is 450 or 451 or 452
                ? "范围边界：本批未展开完整战将养成，不能伪造其等级、星数或战力。"
                : "缺玩法事件：该国战任务类型尚无真实业务事件。");
        if (task.Index <= 0 || task.Id <= 0 || Int(task.Raw, "reset") is not (1 or 5) ||
            HasValues(task.Raw, "openDay") || HasValues(task.Raw, "cond") ||
            !task.Raw.TryGetProperty("awardList", out JsonElement awards) || awards.ValueKind != JsonValueKind.Array)
            task.Blockers.Add("无效：国战任务索引、重置规则或奖励条件不符合固定配置。");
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
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int result) ? result : fallback;

    /// <summary>读取已确认语义的物品编号条件；其他嵌套格式保持未支持。</summary>
    /// <param name="node">原始任务记录。</param><returns>去重后的正整数物品编号。</returns>
    private static int[] ParameterIds(JsonElement node)
    {
        if (!node.TryGetProperty("param", out JsonElement value))
            return [];
        if (value.ValueKind == JsonValueKind.Number)
            return value.TryGetInt32(out int scalarId) && scalarId > 0 ? [scalarId] : [];
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() == 0)
            return [];
        List<int> ids = [];
        foreach (JsonElement item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out int id) || id <= 0)
                return [];
            ids.Add(id);
        }
        return ids.Distinct().ToArray();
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
