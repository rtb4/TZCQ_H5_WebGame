using System.Text.Json;

namespace WebGame.Server;

/// <summary>配置驱动的任务生命周期；只消费服务端已确认事件，不接受客户端自报进度。</summary>
public static class TaskHelper
{
    /// <summary>建立本期可识别任务的持久状态，不把抓包角色状态固定回放为本地存档。</summary>
    /// <param name="role">事务候选角色。</param><param name="config">固定配置快照。</param>
    public static void Refresh(RoleInfo role, GameConfig config)
    {
        CountryWarPassHelper.Ensure(role, config);
        TaskConfigCache catalog = TaskConfigCache.For(config);
        int today = TodayStamp();
        foreach (TaskDefinition definition in catalog.RuntimeTasks)
        {
            if (!role.Game.Tasks.TryGetValue(definition.Key, out TaskInfo? task))
            {
                task = new TaskInfo { Family = definition.Family, Key = definition.Key, Id = definition.Id };
                role.Game.Tasks.Add(definition.Key, task);
            }
            if (definition.Daily && task.DayStamp != today)
            {
                // 跨日重置日常任务进度与可领取状态，并清掉前一日领取事实以便当天重新完成领取。
                task.DayStamp = today;
                task.Progress = 0;
                task.State = 0;
                role.Game.Claims.Remove(ClaimKey(definition));
            }
            // 已领取是独立事实，进度刷新不能使其重新进入可领取状态。
            if (role.Game.Claims.Contains(ClaimKey(definition)))
                task.State = definition.EventKind == "novice-gift" ? 3 : 2;
            else if (definition.Executable && IsAssigned(role, config, definition))
            {
                // 等级和穿戴数量来自当前权威事实，不能用事件次数代替绝对条件。
                if (definition.EventKind == "level")
                    task.Progress = Math.Min(definition.Target, role.Level);
                else if (definition.EventKind == "novice-gift")
                    task.Progress = Math.Min(definition.Target, NoviceGiftHelper.ClaimedCount(role, config));
                else if (definition.EventKind == "recharge-first-tiers")
                    task.Progress = Math.Min(definition.Target,
                        role.Game.Recharge.NormalFirstPurchases.Count(definition.EventIds.Contains));
                else if (definition.EventKind == "equip")
                    task.Progress = Math.Min(definition.Target, role.Game.Items.Count(item =>
                        item.EquipSlot >= 0 && definition.EventIds.Contains(item.ItemId)));
                else if (definition.EventKind == "mainland-special")
                    task.Progress = MainlandHelper.TaskProgress(role, config, definition.Chapter, definition.Target);
                else if (definition.EventKind == "mainland-enter")
                    task.Progress = Math.Min(definition.Target, role.Game.Counters.GetValueOrDefault(
                        $"mainland:entered:{definition.Id}"));
                else if (definition.EventKind == "guild-join")
                    task.Progress = role.Game.GuildId > 0 ? definition.Target : 0;
                else if (definition.EventKind == EquipInsureHelper.TaskEventKind)
                    // 成就 type413（270000 装备投保）：真实成功投保次数（含首次免费投保）。
                    task.Progress = Math.Min(definition.Target, Math.Max(0,
                        role.Game.Counters.GetValueOrDefault(EquipInsureHelper.CounterKey)));
                else if (definition.EventKind == MainLandGiftHelper.TaskEventKind)
                    // 成就 type404（260001 领取第1大陆礼包）：真实充值累计达到 LandGiftConfig[param].recharge。
                    task.Progress = definition.EventIds.Length > 0 &&
                        MainLandGiftHelper.AwardTaskQualified(role, config, definition.EventIds[0])
                            ? definition.Target : 0;
                else if (definition.EventKind == WarSoulTaskHelper.RecipeEventKind)
                    // 系统任务 type402（124/1/1 合成献祭魔鼎、129/1/1 激活战意熔炉）：真实合成成功计数。
                    task.Progress = WarSoulTaskHelper.Progress(role, config, definition);
                else if (definition.EventKind == "platform-box")
                    task.Progress = definition.Target;
                else if (definition.EventKind == LegacyBountyHelper.TaskEventKind)
                    // 210011 悬赏狼斥候（type203 遗留配置）：仅列表展示，进度保持 0，等待真实玩法恢复前不伪造完成。
                    task.Progress = 0;
                else if (definition.EventKind == "country-war-login")
                    task.Progress = Math.Min(definition.Target, TaskConfigCache.Int(definition.Raw, "reset") == 1
                        ? role.Game.CountryWarPass.LoginDays.Contains(CountryWarPassHelper.CurrentDay()) ? 1 : 0
                        : role.Game.CountryWarPass.LoginDays.Count);
                else if (definition.EventKind == "country-war-real-recharge")
                    task.Progress = (int)Math.Min(definition.Target, Math.Max(0,
                        role.Game.Recharge.TotalCardAmount - role.Game.CountryWarPass.RealRechargeAtStart));
                else if (definition.EventKind == "imperium-real-recharge-today")
                    // 126 悬赏 306：与客户端一致的今日真实充值累计（元×1000），跨日由 CardDayStamp 归零。
                    task.Progress = (int)Math.Min(definition.Target, Math.Max(0L,
                        RechargeHelper.DayRealAmount(role)));
                else if (definition.EventKind == "imperium-dispatch-today")
                    // 126 悬赏 462：今日派兵攻城累计兵力（147/2 真实扣除兵力累计，与 147/1 dailyTroops 同源，跨日清零）。
                    task.Progress = (int)Math.Min(definition.Target, Math.Max(0,
                        ImperiumTroopsHelper.DailyDispatchTroops(role, config)));
                else if (definition.EventKind == DailyRechargeTaskHelper.RechargeCountEventKind)
                    // 91 每日充值面板累计次数任务：进度取角色累计成功充值次数（Recharge.PurchaseSequence，永久累计不跨日清零）。
                    task.Progress = DailyRechargeTaskHelper.Progress(role, definition.Target);
                else if (definition.EventKind == AIAssistHelper.LoginTaskEventKind)
                    // 96/1/1 智能辅助登录天数条件：取真人成功入游按个人开服日去重累计的 RedPacketActivities.LoginDays。
                    task.Progress = Math.Min(definition.Target, Math.Max(0, role.Game.RedPacketActivities.LoginDays));
                task.State = task.Progress >= definition.Target ? 1 : 0;
            }
        }
    }

    /// <summary>按任务族、条件和显式章节关系分发事件，未来任务不能提前累计。</summary>
    /// <param name="role">事务候选角色。</param><param name="config">固定配置快照。</param>
    /// <param name="gameEvent">由真实业务成功路径产生的事件。</param>
    public static void OnEvent(RoleInfo role, GameConfig config, GameplayEvent gameEvent)
    {
        if (gameEvent.Count <= 0)
            return;
        Refresh(role, config);
        TaskConfigCache catalog = TaskConfigCache.For(config);
        int chapter = CurrentChapter(role, catalog);
        foreach (TaskDefinition definition in catalog.RuntimeTasks)
        {
            if (!definition.Executable || definition.EventKind != gameEvent.Kind ||
                !IsAssigned(role, config, definition) ||
                !role.Game.Tasks.TryGetValue(definition.Key, out TaskInfo? task) || task.State != 0)
                continue;
            if (definition.Family == "main" &&
                (definition.Chapter != chapter ||
                    definition.EventMaps.Length > 0 && !definition.EventMaps.Contains(gameEvent.MapId)))
                continue;
            if (definition.EventKind is "level" or "equip" or "recharge-first-tiers" or "guild-join" or "platform-box" or "imperium-real-recharge-today" or "imperium-dispatch-today" or DailyRechargeTaskHelper.RechargeCountEventKind or AIAssistHelper.LoginTaskEventKind or MainLandGiftHelper.TaskEventKind or EquipInsureHelper.TaskEventKind or WarSoulTaskHelper.RecipeEventKind or LegacyBountyHelper.TaskEventKind)
                continue;
            if (definition.EventIds.Length > 0 && !definition.EventIds.Contains(gameEvent.Id))
                continue;
            // 饱和目标后只改变内存快照；发奖必须另走领取事务。
            task.Progress = (int)Math.Min(definition.Target, Math.Min(int.MaxValue,
                (long)task.Progress + Math.Min(gameEvent.Count, int.MaxValue)));
            if (task.Progress >= definition.Target)
                task.State = 1;
        }
    }

    /// <summary>校验并领取单项任务奖励；重复请求由同一持久领取键保护。</summary>
    /// <param name="role">事务候选角色。</param><param name="config">固定配置。</param>
    /// <param name="family">main 或 achievement。</param><param name="id">该族实际任务编号。</param>
    /// <param name="group">旧成就实际 achievementId；主线忽略。</param>
    internal static void Claim(RoleInfo role, GameConfig config, string family, int id, int group = 0)
    {
        TaskConfigCache catalog = TaskConfigCache.For(config);
        TaskDefinition? definition = family == "main" ? catalog.MainTasks.GetValueOrDefault(id) :
            catalog.Achievements.GetValueOrDefault(id);
        if (definition is null || !definition.Executable ||
            family == "achievement" && TaskConfigCache.Int(definition.Raw, "achievementId") != group)
            throw new GameplayException("该任务的玩法或协议尚未接入。");
        Refresh(role, config);
        string claim = ClaimKey(definition);
        if (role.Game.Claims.Contains(claim))
            return;
        if (!IsAssigned(role, config, definition))
            throw new GameplayException("任务前置或所属系统尚未开放。");
        TaskInfo task = role.Game.Tasks[definition.Key];
        if (task.State != 1 || task.Progress < definition.Target)
            throw new GameplayException("任务尚未完成。");
        if (family == "main" && definition.Chapter != CurrentChapter(role, catalog))
            throw new GameplayException("当前章节尚未开放。");
        RewardHelper.Apply(role, config, Rewards(definition.Raw,
            family == "main" ? "normalReward" : "awardList", role));
        role.Game.Claims.Add(claim);
        // 领取豪华礼包实录由yetGet(2)进入finish(3)，客户端据此结束首任务引导。
        task.State = definition.EventKind == "novice-gift" ? 3 : 2;
    }

    /// <summary>按完整复合键领取已确认条件的系统任务，奖励与领取事实由宿主一起提交。</summary>
    /// <param name="role">事务候选角色。</param><param name="config">固定配置。</param>
    /// <param name="group">实际 taskType。</param><param name="index">实际分组 index。</param>
    /// <param name="id">该分组实际 id。</param>
    internal static void ClaimSystem(RoleInfo role, GameConfig config, int group, int index, int id)
    {
        TaskDefinition? definition = TaskConfigCache.For(config).Find(
            $"SystemTypeTaskConfig/{group}/{index}/{id}");
        if (definition is null || !definition.Executable || definition.Family != "system")
            throw new GameplayException("该系统任务的条件尚未接入。");
        Refresh(role, config);
        if (role.Game.Claims.Contains(ClaimKey(definition)))
            return;
        if (!IsAssigned(role, config, definition) ||
            !role.Game.Tasks.TryGetValue(definition.Key, out TaskInfo? task) ||
            task.State != 1 || task.Progress < definition.Target)
            throw new GameplayException("该系统任务尚未开放或完成。");
        if (definition.Raw.TryGetProperty("awardList", out _))
        {
            // 特殊时段按客户端完整奖励数组替换；国战经验只改流本任务族，不影响跨服经验物品。
            string field = CountryWarPassHelper.IsTaskGroup(group)
                ? CountryWarPassHelper.TaskRewardField(role, config, definition.Raw) : "awardList";
            RewardInfo[] rewards = Rewards(definition.Raw, field, role);
            // 126 悬赏任务按客户端 buildShowAwardList 相同规则应用 awardAdd 特殊属性 580 加成。
            if (group == ImperiumBountyHelper.TaskGroup)
                rewards = ImperiumBountyHelper.ApplyAwardAdd(role, config, definition.Raw, rewards);
            RewardHelper.Apply(role, config, CountryWarPassHelper.IsTaskGroup(group)
                ? CountryWarPassHelper.RouteTaskRewards(role, config, group, rewards) : rewards);
        }
        role.Game.Claims.Add(ClaimKey(definition));
        task.State = 2;
        if (CountryWarPassHelper.IsTaskGroup(group))
            GameplayEventHelper.OnEvent(role, config,
                new GameplayEvent("country-war-task-claim", checked(group * 100000 + index * 1000 + id),
                    1, role.MapId));
    }

    /// <summary>依据显式首次、后续及系统前置分配任务，不按编号推断后继或自动打开高级系统。</summary>
    /// <param name="role">权威角色事实。</param><param name="config">固定配置。</param>
    /// <param name="definition">有完整条件适配的任务。</param><returns>当前角色已具备该任务资格。</returns>
    internal static bool IsAssigned(RoleInfo role, GameConfig config, TaskDefinition definition)
    {
        int systemId = TaskConfigCache.Int(definition.Raw, "sysId");
        if (systemId > 0 && !role.Game.OpenSystems.Contains(systemId))
            return false;
        TaskConfigCache catalog = TaskConfigCache.For(config);
        // UI的cond与taskCond控制分配及领奖资格，不能只在入口展示时检查。
        foreach (string field in new[] { "cond", "taskCond" })
            if (definition.Raw.TryGetProperty(field, out JsonElement conditions) &&
                !GameplayConditionHelper.Satisfied(role, config, conditions))
                return false;
        if (definition.Family == "achievement")
        {
            if (TaskConfigCache.Int(definition.Raw, "isFirst") == 1)
                return true;
            return catalog.Achievements.Values.Any(previous =>
                previous.Raw.TryGetProperty("nextId", out JsonElement next) &&
                next.ValueKind == JsonValueKind.Array &&
                next.EnumerateArray().Any(value => value.ValueKind == JsonValueKind.Number &&
                    value.TryGetInt32(out int id) && id == definition.Id) &&
                role.Game.Claims.Contains(ClaimKey(previous)));
        }
        if (definition.Family != "system")
            return true;
        // 126 皇图霸业悬赏任务只在当前赛季 imperiumOpenDay 区间内分配与下发。
        if (definition.Group == ImperiumBountyHelper.TaskGroup &&
            !ImperiumBountyHelper.IsVisibleToday(config, definition.Raw))
            return false;
        // 128 皇图霸业每日任务随皇图霸业系统 1104 开放分配（TaskTypeBaseConfig[128] 无 sysId，显式校验）。
        if (definition.Group == ImperiumBountyHelper.DailyTaskGroup &&
            !role.Game.OpenSystems.Contains(ImperiumBountyHelper.TaskSystemId))
            return false;
        JsonElement groups = config.Table("TaskTypeBaseConfig");
        if (groups.TryGetProperty(definition.Group.ToString(), out JsonElement group))
        {
            systemId = TaskConfigCache.Int(group, "sysId");
            bool countryWar = CountryWarPassHelper.IsTaskGroup(definition.Group);
            if (countryWar)
            {
                // 参战资格来自真实报名、分配阵营和当前赛期，打开任务界面不能补出资格。
                var phase = CountryWarHelper.Phase(role, config);
                CountryWarPassStateInfo pass = role.Game.CountryWarPass;
                CountryWarStateInfo war = role.Game.CountryWar;
                if (phase.Phase != 3 || phase.Season != pass.Season || war.Season != pass.Season ||
                    war.Story <= 0 || war.Story != pass.Story || war.Camp <= 0 ||
                    TaskConfigCache.Int(group, "storyId") != war.Story)
                    return false;
            }
            // 其他活动族仍缺少对应权威事实，保持原有明确阻塞。
            if (systemId > 0 && !role.Game.OpenSystems.Contains(systemId) ||
                !countryWar && TaskConfigCache.HasValues(group, "storyId") ||
                TaskConfigCache.HasValues(group, "continueTime"))
                return false;
        }
        if (!definition.Raw.TryGetProperty("preCond", out JsonElement requirements))
            return true;
        if (requirements.ValueKind != JsonValueKind.Array)
            return false;
        foreach (JsonElement previous in requirements.EnumerateArray())
        {
            string key = $"SystemTypeTaskConfig/{TaskConfigCache.Int(previous, "taskType")}/" +
                $"{TaskConfigCache.Int(previous, "index")}/{TaskConfigCache.Int(previous, "id")}";
            // 国战客户端以isReceive解锁后继，已完成未领不能提前累计下一档进度。
            if (catalog.Find(key) is not TaskDefinition prerequisite ||
                !role.Game.Claims.Contains(ClaimKey(prerequisite)) &&
                (CountryWarPassHelper.IsTaskGroup(definition.Group) ||
                    DailyRechargeTaskHelper.RequiresClaimedPrerequisite(definition.Group) ||
                    !role.Game.Tasks.TryGetValue(key, out TaskInfo? previousTask) || previousTask.State < 1))
                return false;
        }
        return true;
    }

    /// <summary>领取显式章节或支持组奖励；不会凭编号推测下一章，也不伪造职业合成。</summary>
    /// <param name="role">事务候选角色。</param><param name="config">固定配置。</param>
    /// <param name="id">章或支持组编号。</param><param name="support">是否领取支持组奖励。</param>
    internal static void ClaimChapter(RoleInfo role, GameConfig config, int id, bool support)
    {
        TaskConfigCache catalog = TaskConfigCache.For(config);
        string key = ChapterClaimKey(id, support);
        if (role.Game.Claims.Contains(key))
            return;
        JsonElement table = support ? catalog.Supports : catalog.Chapters;
        if (!table.TryGetProperty(id.ToString(), out JsonElement definition))
            throw new GameplayException("章节配置不存在。");
        if (support)
        {
            foreach (int chapterId in TaskConfigCache.Ids(definition, "chapterList"))
            {
                // 模块252783.checkCanGetBigSupport只要求小章已领；合成门槛单独约束后续章。
                if (!role.Game.Claims.Contains(ChapterClaimKey(chapterId, false)))
                    throw new GameplayException("支持组章节奖励尚未全部领取。");
            }
        }
        else
        {
            if (CurrentChapter(role, catalog) != id)
                throw new GameplayException("当前章节尚未开放。");
            foreach (int taskId in TaskConfigCache.Ids(definition, "taskList"))
            {
                if (!catalog.MainTasks.TryGetValue(taskId, out TaskDefinition? task) ||
                    !role.Game.Claims.Contains(ClaimKey(task)))
                    throw new GameplayException("请先完成并领取本章全部任务。");
            }
        }
        RewardHelper.Apply(role, config, Rewards(definition, "reward", role));
        role.Game.Claims.Add(key);
    }

    /// <summary>按客户端支持组和 chapterList 顺序找到当前章，合成条件未完成时停留。</summary>
    /// <param name="role">角色事实快照。</param><param name="catalog">完整任务配置。</param>
    /// <returns>当前章；没有可运行章节时为零。</returns>
    internal static int CurrentChapter(RoleInfo role, TaskConfigCache catalog)
    {
        foreach (JsonProperty property in catalog.Supports.EnumerateObject())
        {
            JsonElement support = property.Value;
            int supportId = TaskConfigCache.Int(support, "support");
            if (role.Level < TaskConfigCache.Int(support, "unlockLevel"))
                return 0;
            foreach (int chapterId in TaskConfigCache.Ids(support, "chapterList"))
            {
                JsonElement chapter = catalog.Chapters.GetProperty(chapterId.ToString());
                if (TaskConfigCache.Int(chapter, "openSys") is int systemId &&
                    systemId > 0 && !role.Game.OpenSystems.Contains(systemId))
                    return 0;
                if (!role.Game.Claims.Contains(ChapterClaimKey(chapterId, false)))
                    return chapterId;
                if (!MergeFinished(role, chapter))
                    return 0;
            }
            // 客户端即使遇到空奖励也会单独请求领取，不能自动跳过其领取事实。
            if (!role.Game.Claims.Contains(ChapterClaimKey(supportId, true)))
                return 0;
        }
        return 0;
    }

    /// <summary>检查职业对应的合成等级事实；缺少系统实现时保持阻塞。</summary>
    /// <param name="role">角色事实。</param><param name="chapter">章节配置。</param>
    /// <returns>没有合成要求或全部已由对应玩法完成。</returns>
    private static bool MergeFinished(RoleInfo role, JsonElement chapter)
    {
        if (!chapter.TryGetProperty("merge", out JsonElement requirements) ||
            requirements.ValueKind == JsonValueKind.Array && requirements.GetArrayLength() == 0)
            return true;
        if (requirements.ValueKind != JsonValueKind.Array)
            return false;
        // 客户端getRewardJobArr同时保留基础职业与当前转职，不能转职后丢失试炼合成条件。
        int branch = role.Job * 100 + role.Game.SubJob;
        JsonElement[] selected = requirements.EnumerateArray()
            .Where(value => TaskConfigCache.Int(value, "job") is 0 ||
                TaskConfigCache.Int(value, "job") == role.Job ||
                role.Game.SubJob > 0 && TaskConfigCache.Int(value, "job") == branch).ToArray();
        if (selected.Length == 0)
            return false;
        foreach (JsonElement value in selected)
        {
            string key = $"level-system:{TaskConfigCache.Int(value, "type")}:{TaskConfigCache.Int(value, "id")}";
            if (TaskConfigCache.Int(value, "lv") <= 0 ||
                role.Game.Counters.GetValueOrDefault(key) < TaskConfigCache.Int(value, "lv"))
                return false;
        }
        return true;
    }

    /// <summary>读取配置明确存在的奖励，先校验整组，不按物品名猜测奖励或消耗。</summary>
    /// <param name="definition">任务、章或支持组。</param><param name="field">奖励字段。</param>
    /// <param name="role">提供基础职业、转职和性别的权威角色。</param><returns>整组奖励。</returns>
    private static RewardInfo[] Rewards(JsonElement definition, string field, RoleInfo role)
    {
        if (!definition.TryGetProperty(field, out JsonElement rewards))
            throw new GameplayException("奖励字段缺失，尚不能确认该任务的发奖规则。");
        if (rewards.ValueKind != JsonValueKind.Array)
            throw new GameplayException("该奖励格式尚未接入。");
        List<RewardInfo> result = [];
        foreach (JsonElement reward in rewards.EnumerateArray())
        {
            int forJob = TaskConfigCache.Int(reward, "job");
            // 按前端职业复合编码过滤整组，不能把其他转职或性别的奖励发进当前角色背包。
            if (forJob != 0 && forJob != role.Job &&
                (role.Game.SubJob == 0 || forJob != role.Job * 100 + role.Game.SubJob) ||
                reward.TryGetProperty("sex", out JsonElement sex) && sex.GetInt32() != role.Sex)
                continue;
            if (reward.ValueKind != JsonValueKind.Object ||
                !reward.TryGetProperty("type", out JsonElement type) ||
                type.ValueKind != JsonValueKind.Number || !type.TryGetInt32(out int kind) ||
                !reward.TryGetProperty("id", out JsonElement item) ||
                item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out int id) ||
                !reward.TryGetProperty("count", out JsonElement count) ||
                count.ValueKind != JsonValueKind.Number || !count.TryGetInt64(out long amount) ||
                kind is not (0 or 1) || id < 0 || amount <= 0)
                throw new GameplayException("奖励包含尚未支持或无效的类型，未发放任何部分奖励。");
            result.Add(new RewardInfo(kind, id, amount));
        }
        return result.ToArray();
    }

    /// <summary>按UTC+8业务日生成日常任务刷新的yyyyMMdd数字。</summary>
    internal static int TodayStamp()
    {
        DateTime date = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).Date;
        return checked(date.Year * 10000 + date.Month * 100 + date.Day);
    }

    /// <summary>生成包含源表、平台和完整路径的单项奖励幂等键。</summary>
    /// <param name="definition">实际任务记录。</param><returns>持久领取键。</returns>
    internal static string ClaimKey(TaskDefinition definition) => "task:" + definition.Key;

    /// <summary>生成独立于任务编号的章或支持组领取键。</summary>
    /// <param name="id">实际编号。</param><param name="support">支持组或小章。</param><returns>持久领取键。</returns>
    internal static string ChapterClaimKey(int id, bool support) =>
        (support ? "main-support:h5:" : "main-chapter:h5:") + id;

    /// <summary>生成全量逐条覆盖报告，包含原始记录，不将配置加载等同于所有玩法完成。</summary>
    /// <param name="config">固定配置快照。</param><param name="outputPath">宿主管理的报告绝对路径。</param>
    public static void WriteCoverageReport(GameConfig config, string outputPath)
    {
        TaskConfigCache catalog = TaskConfigCache.For(config);
        // 全量地图下预先归并场景集合，避免每条任务重复遍历全部副本并解析条件。
        HashSet<int> enteredScenes = config.Maps.Where(map => MapEntryHelper.GetBlockers(config, map).Length == 0)
            .Select(map => map.SceneId).ToHashSet();
        HashSet<int> spawnedScenes = config.Maps.Where(map => map.Spawns.Count > 0)
            .Select(map => map.SceneId).ToHashSet();
        var entries = catalog.Records.Select(definition => new
        {
            source = definition.Source, family = definition.Family, variant = definition.Variant,
            key = definition.Key, id = definition.Id, type = definition.Type, target = definition.Target,
            group = definition.Group, index = definition.Index,
            entryKind = definition.IsTask ? "task" : "support",
            status = definition.Blockers.Any(value => value.StartsWith("无效")) ? "无效" :
                !definition.IsTask ? "辅助配置" :
                definition.EventKind == LegacyBountyHelper.TaskEventKind
                    ? "遗留任务仅列表展示（对齐线上 state=0；真实悬赏玩法阻塞，不处理事件）" :
                definition.Executable ? "可运行条件已接入" :
                definition.Blockers.Any(value => value.StartsWith("缺协议")) ? "缺协议" :
                definition.Blockers.Any(value => value.Contains("语义")) ? "缺条件语义" : "缺玩法事件",
            legacyDisplayOnly = definition.EventKind == LegacyBountyHelper.TaskEventKind,
            eventKind = definition.EventKind, eventMaps = definition.EventMaps, eventIds = definition.EventIds,
            protocol = definition.Protocol, blockers = definition.Blockers,
            unopenedScenes = definition.EventMaps.Where(scene =>
                !enteredScenes.Contains(scene)).ToArray(),
            scenesWithoutConfirmedSpawns = definition.EventMaps.Where(scene =>
                !spawnedScenes.Contains(scene)).ToArray(),
            eligibility = "仍须满足原始sysId/preCond/章节/平台和所属活动资格；缺失事实不默认通过。",
            missingGameplayEvent = definition.Blockers.Any(value => value.StartsWith("缺玩法事件")),
            missingConditionSemantics = definition.Blockers.Any(value => value.StartsWith("缺条件语义")),
            missingProtocol = definition.Blockers.Any(value => value.StartsWith("缺协议")),
            invalid = definition.Blockers.Any(value => value.StartsWith("无效")),
            raw = definition.Raw
        }).ToArray();
        string destination = Path.GetFullPath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            // 报告是固定配置审计结果；从未修改原始对象、会话或采集索引。
            File.WriteAllText(temporary, JsonSerializer.Serialize(new
            {
                snapshot = "9589ea2b96a06fcff0190e214b810ad210505ecf9a4909e9cb911628e846cf03",
                generatedAt = DateTimeOffset.UtcNow,
                note = "可运行条件已接入仅表示条件与协议具备处理器，仍受真实系统开放、显式前置及玩法事件限制；主线章节合成事实缺失会阻塞后续。辅助表不计为任务数量。未知字段不默认通过。",
                entries
            }, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, destination, true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }
}
