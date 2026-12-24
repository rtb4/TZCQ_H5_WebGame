using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 成就任务 210011（[支线]悬赏[狼斥候]，type203 完成悬赏任务）1460 配置裁剪核对与只读展示对齐。
/// 线上 9377 1460 config.cfg 的 1637 节不含 HuntTaskConfig/HuntTaskClientConfig/HuntTaskClientGroupConfig，
/// 主包 CustomWinConf 未注册 BountyPanel，MonstersConfig 无“狼斥候”，系统 517 openday=9666 永不开放。
/// 线上成就列表仍下发 210011（state=0/value=0），本地按同一状态下发列表，不伪造可完成事件或奖励。
/// </summary>
public static class LegacyBountyHelper
{
    public const int TaskId = 210011;
    public const int AchievementId = 2100;
    public const int TaskType = 203;
    public const int LegacyParam = 1;
    public const string TaskEventKind = "legacy-bounty";
    public const string VerificationDirectory = "analysis/9377/legacy-bounty210011-r131-20261221/";
    public static readonly string[] MissingTables =
        ["HuntTaskConfig", "HuntTaskClientConfig", "HuntTaskClientGroupConfig"];

    /// <summary>仅 210011 首条遗留悬赏成就：isFirst=1、param=1、target=1、awardList 为空且 autoReceive=1。</summary>
    /// <param name="raw">固定配置中的任务原始记录。</param>
    /// <returns>与 210011 遗留配置完全一致时为真。</returns>
    public static bool IsDisplayOnlyTask(JsonElement raw) =>
        raw.ValueKind == JsonValueKind.Object &&
        TaskConfigCache.Int(raw, "taskId") == TaskId &&
        TaskConfigCache.Int(raw, "achievementId") == AchievementId &&
        TaskConfigCache.Int(raw, "type") == TaskType &&
        TaskConfigCache.Int(raw, "param") == LegacyParam &&
        TaskConfigCache.Int(raw, "target") == 1 &&
        TaskConfigCache.Int(raw, "isFirst", -1) == 1 &&
        TaskConfigCache.Int(raw, "autoReceive", -1) == 1 &&
        raw.TryGetProperty("awardList", out JsonElement awards) &&
        awards.ValueKind == JsonValueKind.Array && awards.GetArrayLength() == 0;

    /// <summary>只读诊断：核对三张缺失表、怪物表、CustomWinConf 与系统 517，并说明本地仅列表下发。</summary>
    /// <param name="config">本地 1460 固定配置。</param>
    /// <returns>可由 GET /api/legacy-bounty/status 直接序列化的诊断对象。</returns>
    public static object Status(GameConfig config)
    {
        JsonElement achievements = config.Table("AchievementTaskConfig");
        JsonElement? raw = null;
        int type203Count = 0;
        List<int> type203TaskIds = [];
        foreach (JsonProperty property in achievements.EnumerateObject())
        {
            JsonElement item = property.Value;
            if (item.ValueKind != JsonValueKind.Object || TaskConfigCache.Int(item, "type") != TaskType)
                continue;
            type203Count++;
            int taskId = TaskConfigCache.Int(item, "taskId");
            if (taskId > 0) type203TaskIds.Add(taskId);
            if (taskId == TaskId) raw = item;
        }
        type203TaskIds.Sort();

        Dictionary<string, bool> tables = MissingTables.ToDictionary(name => name, config.HasTable);
        JsonElement monsters = config.Table("MonstersConfig");
        int monsterCount = 0;
        List<string> wolfScoutMatches = [];
        List<string> wolfNames = [];
        foreach (JsonProperty property in monsters.EnumerateObject())
        {
            monsterCount++;
            JsonElement monster = property.Value;
            if (monster.ValueKind != JsonValueKind.Object ||
                !monster.TryGetProperty("name", out JsonElement nameValue) ||
                nameValue.ValueKind != JsonValueKind.String)
                continue;
            string name = nameValue.GetString() ?? "";
            if (name.Contains("狼斥候", StringComparison.Ordinal))
                wolfScoutMatches.Add($"{property.Name}:{name}");
            else if (name.Contains('狼', StringComparison.Ordinal))
                wolfNames.Add($"{property.Name}:{name}");
        }

        JsonElement openSystems = config.Table("OpenSystemConfig");
        JsonElement? open517 = openSystems.ValueKind == JsonValueKind.Object &&
            openSystems.TryGetProperty("517", out JsonElement entry517) ? entry517 : null;
        int bountyPanelCount = 0;
        if (config.HasTable("CustomWinConf"))
        {
            foreach (JsonProperty group in config.Table("CustomWinConf").EnumerateObject())
            {
                if (group.Value.ValueKind != JsonValueKind.Object) continue;
                foreach (JsonProperty panel in group.Value.EnumerateObject())
                {
                    if (panel.Value.ValueKind == JsonValueKind.Object &&
                        panel.Value.TryGetProperty("cls", out JsonElement cls) &&
                        cls.ValueKind == JsonValueKind.String && cls.GetString() == "BountyPanel")
                        bountyPanelCount++;
                }
            }
        }

        return new
        {
            implemented = true,
            displayAligned = true,
            taskCompletable = false,
            taskId = TaskId,
            achievementId = AchievementId,
            legacyType203 = new
            {
                type = TaskType,
                typeName = "emFinishHuntTask(203)",
                configCount = type203Count,
                firstTaskId = type203TaskIds.FirstOrDefault(),
                lastTaskId = type203TaskIds.LastOrDefault(),
                configuredTaskIds = type203TaskIds
            },
            task = raw is null ? null : new
            {
                exists = true,
                taskId = TaskConfigCache.Int(raw.Value, "taskId"),
                achievementId = TaskConfigCache.Int(raw.Value, "achievementId"),
                type = TaskConfigCache.Int(raw.Value, "type"),
                param = TaskConfigCache.Int(raw.Value, "param"),
                target = TaskConfigCache.Int(raw.Value, "target"),
                isFirst = TaskConfigCache.Int(raw.Value, "isFirst"),
                autoReceive = TaskConfigCache.Int(raw.Value, "autoReceive"),
                name = raw.Value.TryGetProperty("name", out JsonElement n) ? n.GetString() : null,
                desc = raw.Value.TryGetProperty("desc", out JsonElement d) ? d.GetString() : null,
                control = raw.Value.TryGetProperty("control", out JsonElement c) ? c.Clone() : (JsonElement?)null,
                controlTarget = raw.Value.TryGetProperty("controlTarget", out JsonElement ct) ? ct.Clone() : (JsonElement?)null,
                showCond = raw.Value.TryGetProperty("showCond", out JsonElement sc) ? sc.Clone() : (JsonElement?)null,
                awardListEmpty = raw.Value.TryGetProperty("awardList", out JsonElement aw) &&
                    aw.ValueKind == JsonValueKind.Array && aw.GetArrayLength() == 0,
                displayOnlyRule = IsDisplayOnlyTask(raw.Value)
            },
            configTables = tables,
            allMissingTablesAbsent = tables.Values.All(exists => !exists),
            monsters = new
            {
                total = monsterCount,
                wolfScoutMatches,
                wolfScoutPresent = wolfScoutMatches.Count > 0,
                wolfNames
            },
            openSystem517 = open517 is null ? null : new
            {
                id = TaskConfigCache.Int(open517.Value, "id"),
                funName = open517.Value.TryGetProperty("funName", out JsonElement fn) ? fn.GetString() : null,
                openlevel = TaskConfigCache.Int(open517.Value, "openlevel"),
                openday = TaskConfigCache.Int(open517.Value, "openday"),
                openzs = TaskConfigCache.Int(open517.Value, "openzs"),
                opencheck = TaskConfigCache.Int(open517.Value, "opencheck")
            },
            bountyPanel = new
            {
                customWinConfBountyPanelCount = bountyPanelCount,
                registered = bountyPanelCount > 0,
                taskControlTarget = "36,BountyPanel,1,1",
                clientResolver = "GlobalFun.openByPanel/openCheckByPanel(\"BountyPanel\")→getTypeByPanel 遍历 CustomWinConf.cls===\"BountyPanel\"；1460 无条目返回 -1"
            },
            clientContract = new
            {
                globalConfigKeysDeclared = "主包 GlobalConfig.keys 声明 HuntTaskClientConfig:1、HuntTaskClientGroupConfig:1、HuntTaskConfig:2（仅表深度声明，1460 config.cfg 1637 节无对应数据）",
                references = "主包仅 3 处 HuntTask 文本引用：GlobalConfig.keys 声明、MapEnterCondType.BountyTask 条件文案（读 HuntTaskClientConfig）、MapEnterCondType 枚举表；无 HunTask 玩法/面板实现",
                autoReceiveRule = "UserTask 解析 S9/5 或 S9/7 时，配置 autoReceive 为真且 state==canGet(1) 即自动 sendGetAchieve(achievementId,taskId) 走 C9/3",
                deliverRule = "服务端 S9/5 首次全量/后续 S9/7 增量：achievementId=2100、id=210011、state=0、progress=0"
            },
            rules = new
            {
                eventKind = TaskEventKind,
                onEvent = "忽略全部业务事件（不累计进度、不置完成、不伪造击杀）",
                refresh = "progress 恒 0、state 恒 0；与线上抓包 state=0/value=0 一致",
                claim = "C9/3（achievementId=2100, taskId=210011）按未完成拒绝，无奖励（awardList=[]）",
                followUp = "后续 69 条 type203（210012..210080）不符合 210011 精确配置，保持原有缺玩法事件阻塞，不随本项下发"
            },
            onlineBasis = new
            {
                capture = "captures-9377-compare/online-summary.json：ach[0]={id:210011,state:0,value:0}，线上共 10 条成就任务（210011/230081/250002/240001/240006/240007/240009/260001/270000/280001）",
                config = "analysis/9377/decoded-config（1460 config.cfg 解包 1401 张表）无 HuntTask* 文件；config.cfg 1637 节解析无 HuntTask*；1402 本地 decoded-config 同样无 HuntTask*",
                bundle = "captures-9377/objects/2d/2d0e0a348a3b2be0bd842c5793e6ea2d34d503f7e2e267c5f648d043ff19f9f1.js（15,531,416B）",
                reference = "analysis/9377/COMPARE-1460-20261218.md（T08b 210011 记录）、analysis/9377/README-9377.md"
            },
            verification = VerificationDirectory,
            notImplemented = new[]
            {
                "悬赏任务完整玩法：HuntTaskConfig/HuntTaskClientConfig/HuntTaskClientGroupConfig 三表在 1460 config.cfg 与 1402 配置中均不存在，无法还原悬赏轮次/奖励/接取协议",
                "BountyPanel 入口交互：1460 CustomWinConf 666 项无 cls=BountyPanel，主包无独立面板实现，线上点击也只能按缺失面板路径处理",
                "210011 完成推进与奖励：awardList=[]，MonstersConfig 7560 条无“狼斥候”，按线上一致保持 state=0，不伪造完成事件",
                "后续 type203 悬赏成就 210012..210080 及系统 517（openday=9666）保持阻塞"
            }
        };
    }
}
