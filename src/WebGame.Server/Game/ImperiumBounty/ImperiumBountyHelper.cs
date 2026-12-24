using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 皇图霸业 126 悬赏任务（BOUNTY_TASK）与 128 每日任务（DAILY_TASK）的配置分类、可见性与已确认事件适配。
/// 126 仅接入有真实业务事实的 306 今日累计真实充值、474 购买8元每日礼包、361 击杀指定怪物与 462 今日派兵攻城累计兵力；
/// 128 的 5 条派兵累计兵力里程碑（3000/6000/10000/15000/20000）复用 147/2 真实派兵今日累计；
/// 其余 type 保留明确阻塞，不伪造占领、活动参与或派兵事件。
/// </summary>
internal static class ImperiumBountyHelper
{
    /// <summary>TaskTypeBaseConfig[126].taskType 对应客户端 ImperialTaskTypes.BOUNTY_TASK。</summary>
    public const int TaskGroup = 126;

    /// <summary>TaskTypeBaseConfig[128].taskType 对应客户端 ImperialTaskTypes.DAILY_TASK（128 皇图霸业每日任务）。</summary>
    public const int DailyTaskGroup = 128;

    /// <summary>TaskTypeBaseConfig[126].sysId 对应客户端 SystemType.Imperial（OpenSystemConfig 1104）。</summary>
    public const int TaskSystemId = 1104;

    /// <summary>今日累计真实充值任务类型（desc 明确“今日累计真实充值 N 元”，target 单位为元×1000）。</summary>
    public const int RealRechargeTodayType = 306;

    /// <summary>购买8元每日礼包任务类型（desc 明确“购买8元每日礼包”，对应 type65 每日必买活动 8 元档/合集）。</summary>
    public const int DailyGiftPurchaseType = 474;

    /// <summary>474 每日礼包任务消费的真实购买事件种类，事件 Id 为购买参数（活动ID×1000+档位）。</summary>
    public const string DailyGiftEventKind = "imperium-daily-gift";

    /// <summary>474 配置 target 固定为 1（单次购买即完成）。</summary>
    public const int DailyGiftTarget = 1;

    /// <summary>击杀指定怪物任务类型（desc 为击杀福利BOSS/体力BOSS/法象BOSS或获得太初圣龙归属，param=[[start,end],...] 怪物编号闭区间）。</summary>
    public const int KillMonsterType = 361;

    /// <summary>361 任务消费的真实业务事件：CombatAttackHandler 死亡确认后发出的 monster-kill（Id=死亡怪物 MonsterId）。</summary>
    public const string KillMonsterEventKind = "monster-kill";

    /// <summary>今日派兵攻城累计兵力任务类型（desc 明确“今日派兵攻城累计兵力”，target=2000 兵力，reset=1）。</summary>
    public const int DispatchTroopsType = 462;

    /// <summary>462 任务的重算型进度来源：ImperiumTroopsHelper.DailyDispatchTroops（147/2 真实派兵消耗的今日累计兵力）。</summary>
    public const string DispatchTroopsEventKind = "imperium-dispatch-today";

    /// <summary>悬赏任务奖励中的霸业兵力道具（客户端 ImperialTaskItemConsts.TROOPS_REWARD_ID）。</summary>
    public const int TroopsRewardItemId = 150913;

    /// <summary>客户端 ImperialTaskRowData.buildShowAwardList 使用的奖励加成特殊属性（awardAdd.specAttr）。</summary>
    public const int AwardAddSpecialAttr = 580;

    /// <summary>客户端 toRMB/充值统计与 RechargeHelper 真充累计使用 1000 倍整数单位。</summary>
    public const int RealRechargeScale = 1000;

    private static readonly TimeSpan ChinaOffset = TimeSpan.FromHours(8);

    /// <summary>读取任务配置的 imperiumOpenDay 两元素赛季日闭区间。</summary>
    /// <param name="raw">126 任务原始配置。</param>
    /// <param name="first">起始赛季日（含）。</param>
    /// <param name="last">结束赛季日（含）。</param>
    /// <returns>配置包含合法正整数两元素区间时为 true。</returns>
    public static bool TryOpenDays(JsonElement raw, out int first, out int last)
    {
        first = 0;
        last = 0;
        if (raw.ValueKind != JsonValueKind.Object ||
            !raw.TryGetProperty("imperiumOpenDay", out JsonElement days) ||
            days.ValueKind != JsonValueKind.Array || days.GetArrayLength() != 2 ||
            days[0].ValueKind != JsonValueKind.Number || !days[0].TryGetInt32(out first) ||
            days[1].ValueKind != JsonValueKind.Number || !days[1].TryGetInt32(out last))
            return false;
        return first >= 1 && last >= first;
    }

    /// <summary>
    /// 计算皇图霸业当前赛季日，与客户端 ImperialSys.getSeasonDay 完全一致：
    /// 赛季开始日零点与当前 UTC+8 零点相差天数加一；不在赛季内返回 0。
    /// </summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>赛季第几日；赛季外为 0。</returns>
    public static int SeasonDay(GameConfig config)
    {
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null)
            return 0;
        DateTimeOffset now = ImperiumBattlePassHelper.Now().ToOffset(ChinaOffset);
        DateTimeOffset start = DateTimeOffset.FromUnixTimeSeconds(season.Value.StartUnix).ToOffset(ChinaOffset);
        int day = checked((int)(now.Date - start.Date).TotalDays + 1);
        return day > 0 ? day : 0;
    }

    /// <summary>
    /// 按客户端 ImperialTaskRowData.isVisibleToday 的 imperiumOpenDay/openWeek 规则判断今日是否可见。
    /// 126 族任务必须配置合法赛季日区间，缺失时不分配。
    /// </summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="raw">126 任务原始配置。</param>
    /// <returns>今日应出现在悬赏列表且可分配时为 true。</returns>
    public static bool IsVisibleToday(GameConfig config, JsonElement raw)
    {
        if (!TryOpenDays(raw, out int first, out int last))
            return false;
        int day = SeasonDay(config);
        if (day <= 0 || day < first || day > last)
            return false;
        if (raw.TryGetProperty("openWeek", out JsonElement weeks) &&
            weeks.ValueKind == JsonValueKind.Array && weeks.GetArrayLength() > 0)
        {
            // 客户端 getDay()：周日为 0 时改成 7，再判断是否在 openWeek 中。
            int weekday = (int)ImperiumBattlePassHelper.Now().DayOfWeek;
            if (weekday == 0)
                weekday = 7;
            bool found = false;
            foreach (JsonElement week in weeks.EnumerateArray())
                if (week.ValueKind == JsonValueKind.Number && week.TryGetInt32(out int value) && value == weekday)
                {
                    found = true;
                    break;
                }
            if (!found)
                return false;
        }
        return true;
    }

    /// <summary>
    /// 将 126 族任务接入任务生命周期：校验 126 专属字段，接入 306 今日真实充值、474 每日礼包与 361 击杀指定怪物，
    /// 其余类型保留明确缺玩法事件阻塞，不进入可执行集合。
    /// </summary>
    /// <param name="task">126 族任务定义。</param>
    /// <param name="config">固定客户端配置，用于核对 361 怪物编号引用。</param>
    public static void Classify(TaskDefinition task, GameConfig config)
    {
        task.Protocol = "796874/935325：S9/31、33；C9/31、32，126 皇图霸业悬赏任务";
        int type = TaskConfigCache.Int(task.Raw, "type");
        int reset = TaskConfigCache.Int(task.Raw, "reset");
        if (task.Group != TaskGroup || task.Index <= 0 || task.Id <= 0)
            task.Blockers.Add("无效：126 皇图霸业悬赏任务缺少 taskType/index/id 复合键。");
        if (!TryOpenDays(task.Raw, out _, out _))
            task.Blockers.Add("无效：126 皇图霸业悬赏任务缺少合法 imperiumOpenDay 两元素赛季日区间。");
        if (reset is not (1 or 2))
            task.Blockers.Add("无效：126 皇图霸业悬赏任务 reset 仅支持 1/2。");
        else if (reset == 2)
            task.Blockers.Add("缺条件语义：126 悬赏任务 reset=2 的重置周期尚未确认。");
        if (!task.Raw.TryGetProperty("awardList", out JsonElement awards) ||
            awards.ValueKind != JsonValueKind.Array || awards.GetArrayLength() == 0)
            task.Blockers.Add("缺条件语义：126 皇图霸业悬赏任务缺少可确认的 awardList。");
        if (task.Raw.TryGetProperty("awardAdd", out JsonElement awardAdd) &&
            (awardAdd.ValueKind != JsonValueKind.Array || awardAdd.EnumerateArray().Any(row =>
                row.ValueKind != JsonValueKind.Object ||
                TaskConfigCache.Int(row, "itemId") <= 0 || TaskConfigCache.Int(row, "specAttr") <= 0)))
            task.Blockers.Add("无效：126 皇图霸业悬赏任务 awardAdd 配置无效。");
        if (type == RealRechargeTodayType)
        {
            if (reset != 1)
                task.Blockers.Add("无效：306 今日累计真实充值任务必须 reset=1 每日重置。");
            // 进度由 RechargeHelper.DayRealAmount（今日真实充值累计，元×1000）直接重算。
            task.EventKind = "imperium-real-recharge-today";
            task.Daily = true;
        }
        else if (type == DailyGiftPurchaseType)
        {
            if (reset != 1)
                task.Blockers.Add("无效：474 购买8元每日礼包任务必须 reset=1 每日重置。");
            if (task.Target != DailyGiftTarget)
                task.Blockers.Add("无效：474 购买8元每日礼包任务 target 必须为 1。");
            if (!TryDailyGiftParams(task.Raw, out int[] buyParams))
                task.Blockers.Add("无效：474 购买8元每日礼包任务缺少合法购买参数 param（活动ID×1000+档位，仅允许档位0合集与档位1八元档）。");
            else
            {
                // 事件来自 DailyGiftPurchaseHelper.Buy 成功后的真实购买参数；0 档合集（含8元档）与 1 档8元档均匹配，2..4 档不计数。
                task.EventKind = DailyGiftEventKind;
                task.EventIds = buyParams;
                task.Daily = true;
            }
        }
        else if (type == KillMonsterType)
        {
            if (reset != 1)
                task.Blockers.Add("无效：361 击杀怪物任务必须 reset=1 每日重置。");
            if (!TryMonsterKillRanges(task.Raw, out (int First, int Last)[] ranges))
                task.Blockers.Add("无效：361 击杀怪物任务缺少合法 param 怪物编号闭区间（[[起始,结束],...]）。");
            else
            {
                int[] monsterIds = ExpandMonsterIds(ranges);
                JsonElement monsters = config.Table("MonstersConfig");
                if (monsterIds.Any(id => !monsters.TryGetProperty(
                        id.ToString(CultureInfo.InvariantCulture), out _)))
                    task.Blockers.Add("无效：361 击杀怪物任务 param 引用了 MonstersConfig 中不存在的怪物。");
                else
                {
                    // 复用真实怪物死亡事实：CombatAttackHandler 在归属确认后发 monster-kill，Id 为死亡怪物编号。
                    task.EventKind = KillMonsterEventKind;
                    task.EventIds = monsterIds;
                    task.Daily = true;
                }
            }
        }
        else if (type == DispatchTroopsType)
        {
            if (reset != 1)
                task.Blockers.Add("无效：462 今日派兵攻城累计兵力任务必须 reset=1 每日重置。");
            if (task.Target <= 0)
                task.Blockers.Add("无效：462 今日派兵攻城累计兵力任务缺少正数 target。");
            else
            {
                // 进度由 ImperiumTroopsHelper.DailyDispatchTroops（147/2 真实派兵消耗的今日累计兵力，与 147/1 dailyTroops 同源）直接重算。
                task.EventKind = DispatchTroopsEventKind;
                task.Daily = true;
            }
        }
        else
        {
            task.Blockers.Add($"缺玩法事件：126 皇图霸业悬赏任务 type={type} 对应玩法尚未接入真实业务事件。");
        }
    }

    /// <summary>
    /// 将 128 皇图霸业每日任务接入任务生命周期：校验复合键、reset=1 与 awardList；
    /// 5 条派兵任务（type=462）复用 ImperiumTroopsHelper.DailyDispatchTroops（147/2 真实派兵今日累计兵力）重算进度，
    /// 其余 type 保留明确阻塞，不伪造玩法事件。客户端 ImperialSys.initZero/ImperialDailyTaskPanel 发送 C9/31(128)，
    /// 由本分类使该组具备可下发任务定义，避免登录请求被“尚无完整条件适配”拒绝。
    /// </summary>
    /// <param name="task">128 族任务定义。</param>
    /// <param name="config">固定客户端配置。</param>
    public static void ClassifyDaily(TaskDefinition task, GameConfig config)
    {
        task.Protocol = "796874/935325：S9/31、33；C9/31、32，128 皇图霸业每日任务";
        int type = TaskConfigCache.Int(task.Raw, "type");
        int reset = TaskConfigCache.Int(task.Raw, "reset");
        if (task.Group != DailyTaskGroup || task.Index <= 0 || task.Id <= 0)
            task.Blockers.Add("无效：128 皇图霸业每日任务缺少 taskType/index/id 复合键。");
        if (reset != 1)
            task.Blockers.Add("无效：128 皇图霸业每日任务 reset 仅支持 1 每日重置。");
        if (!task.Raw.TryGetProperty("awardList", out JsonElement awards) ||
            awards.ValueKind != JsonValueKind.Array || awards.GetArrayLength() == 0)
            task.Blockers.Add("缺条件语义：128 皇图霸业每日任务缺少可确认的 awardList。");
        if (type == DispatchTroopsType)
        {
            if (task.Target <= 0)
                task.Blockers.Add("无效：462 今日派兵攻城累计兵力任务缺少正数 target。");
            else
            {
                // 进度由 ImperiumTroopsHelper.DailyDispatchTroops（147/2 真实派兵消耗的今日累计兵力）重算，与 147/1 dailyTroops 同源。
                task.EventKind = DispatchTroopsEventKind;
                task.Daily = true;
            }
        }
        else
        {
            task.Blockers.Add($"缺玩法事件：128 皇图霸业每日任务 type={type} 对应玩法尚未接入真实业务事件。");
        }
    }

    /// <summary>
    /// 解析 361 击杀怪物任务的 param：非空数组，每项为 [起始,结束] 两元素正整数闭区间且起始小于等于结束；
    /// 单项区间跨度上限 10000（固定配置最大 50）以防御异常配置展开占用内存。
    /// </summary>
    /// <param name="raw">126 任务原始配置。</param>
    /// <param name="ranges">按配置原顺序返回的怪物编号闭区间。</param>
    /// <returns>param 为合法非空怪物区间列表时为 true。</returns>
    public static bool TryMonsterKillRanges(JsonElement raw, out (int First, int Last)[] ranges)
    {
        ranges = [];
        if (raw.ValueKind != JsonValueKind.Object ||
            !raw.TryGetProperty("param", out JsonElement value) ||
            value.ValueKind != JsonValueKind.Array || value.GetArrayLength() == 0)
            return false;
        List<(int First, int Last)> result = new(value.GetArrayLength());
        foreach (JsonElement range in value.EnumerateArray())
        {
            if (range.ValueKind != JsonValueKind.Array || range.GetArrayLength() != 2 ||
                range[0].ValueKind != JsonValueKind.Number || !range[0].TryGetInt32(out int first) ||
                range[1].ValueKind != JsonValueKind.Number || !range[1].TryGetInt32(out int last) ||
                first <= 0 || last < first || (long)last - first > 10000)
                return false;
            result.Add((first, last));
        }
        ranges = result.ToArray();
        return ranges.Length > 0;
    }

    /// <summary>把合法怪物编号闭区间展开为去重升序编号。</summary>
    private static int[] ExpandMonsterIds((int First, int Last)[] ranges)
    {
        SortedSet<int> ids = new();
        foreach ((int first, int last) in ranges)
            for (int id = first; id <= last; id++)
                ids.Add(id);
        return ids.ToArray();
    }

    /// <summary>
    /// 解析 474 购买8元每日礼包任务的 param 列表：每项为 活动ID×1000+档位 的正整数，
    /// 档位仅允许 0（128元合集，含8元档）与 1（8元档），缺失、非法或空列表返回 false。
    /// </summary>
    /// <param name="raw">126 任务原始配置。</param>
    /// <param name="ids">去重升序后的合法购买参数列表。</param>
    /// <returns>param 为合法非空购买参数列表时为 true。</returns>
    public static bool TryDailyGiftParams(JsonElement raw, out int[] ids)
    {
        ids = [];
        if (raw.ValueKind != JsonValueKind.Object ||
            !raw.TryGetProperty("param", out JsonElement value) ||
            value.ValueKind != JsonValueKind.Array || value.GetArrayLength() == 0)
            return false;
        List<int> result = new(value.GetArrayLength());
        foreach (JsonElement item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out int param) ||
                param <= 0 || param / 1000 <= 0 || param % 1000 is not (0 or 1))
                return false;
            if (!result.Contains(param))
                result.Add(param);
        }
        result.Sort();
        ids = result.ToArray();
        return ids.Length > 0;
    }

    /// <summary>
    /// 按客户端 buildShowAwardList 相同规则应用 awardAdd：
    /// r 为奖励 itemId 匹配的 awardAdd 条目所引用特殊属性（0/62 PrivilegeHelper.SpecialAttributes）之和，
    /// r&lt;=0 不变；r&gt;0 时数量为 count + floor(count * r / 10000)。
    /// </summary>
    /// <param name="role">发奖前的候选角色。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="raw">任务原始配置。</param>
    /// <param name="rewards">已解析的 awardList 奖励。</param>
    /// <returns>应用加成后的奖励数组。</returns>
    public static RewardInfo[] ApplyAwardAdd(RoleInfo role, GameConfig config, JsonElement raw,
        RewardInfo[] rewards)
    {
        if (rewards.Length == 0 || !raw.TryGetProperty("awardAdd", out JsonElement adds) ||
            adds.ValueKind != JsonValueKind.Array || adds.GetArrayLength() == 0)
            return rewards;
        Dictionary<int, int> special = PrivilegeHelper.SpecialAttributes(role, config);
        List<RewardInfo> result = new(rewards.Length);
        foreach (RewardInfo reward in rewards)
        {
            long rate = 0;
            foreach (JsonElement add in adds.EnumerateArray())
            {
                if (TaskConfigCache.Int(add, "itemId") != reward.Id)
                    continue;
                int specAttr = TaskConfigCache.Int(add, "specAttr");
                int value = special.GetValueOrDefault(specAttr);
                if (specAttr > 0 && value > 0)
                    rate = checked(rate + value);
            }
            if (rate <= 0)
            {
                result.Add(reward);
                continue;
            }
            long bonus = checked(reward.Count * rate / 10000);
            result.Add(new RewardInfo(reward.Type, reward.Id, checked(reward.Count + bonus)));
        }
        return result.ToArray();
    }

    /// <summary>只读诊断 126 悬赏任务族的配置分类、当前赛季日与今日可见/可执行范围。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>可序列化为 /api/imperium-battle-pass/status bountyTasks 字段的对象。</returns>
    public static object Status(GameConfig config)
    {
        TaskDefinition[] tasks = TaskConfigCache.For(config).Records
            .Where(task => task.Family == "system" && task.Group == TaskGroup)
            .OrderBy(task => task.Id).ToArray();
        int day = SeasonDay(config);
        int[] executableIds = tasks.Where(task => task.Executable).Select(task => task.Id).ToArray();
        int[] visibleIds = tasks.Where(task => task.Variant == "h5" &&
            IsVisibleToday(config, task.Raw)).Select(task => task.Id).ToArray();
        int[] assignedIds = tasks.Where(task => task.Executable &&
            IsVisibleToday(config, task.Raw)).Select(task => task.Id).ToArray();
        var types = tasks.Where(task => task.Variant == "h5")
            .GroupBy(task => TaskConfigCache.Int(task.Raw, "type"))
            .OrderBy(group => group.Key)
            .Select(group => new
            {
                type = group.Key,
                count = group.Count(),
                ids = group.Select(task => task.Id).Order().ToArray(),
                executable = group.Any(task => task.Executable),
                blocker = group.First().Blockers.FirstOrDefault()
            }).ToArray();
        TaskDefinition[] killTasks = tasks.Where(task => task.Variant == "h5" &&
            TaskConfigCache.Int(task.Raw, "type") == KillMonsterType).OrderBy(task => task.Id).ToArray();
        SortedSet<int> killMonsterIds = new();
        foreach (TaskDefinition task in killTasks)
            if (TryMonsterKillRanges(task.Raw, out (int First, int Last)[] killRanges))
                foreach (int id in ExpandMonsterIds(killRanges))
                    killMonsterIds.Add(id);
        List<int> giftParams = [];
        TaskDefinition[] giftTasks = tasks.Where(task => task.Variant == "h5" &&
            TaskConfigCache.Int(task.Raw, "type") == DailyGiftPurchaseType).ToArray();
        TaskDefinition[] dispatchTasks = tasks.Where(task => task.Variant == "h5" &&
            TaskConfigCache.Int(task.Raw, "type") == DispatchTroopsType).OrderBy(task => task.Id).ToArray();
        foreach (TaskDefinition task in giftTasks)
            if (TryDailyGiftParams(task.Raw, out int[] parsed))
                foreach (int param in parsed)
                    if (!giftParams.Contains(param))
                        giftParams.Add(param);
        giftParams.Sort();
        int[] giftActivityIds = giftParams.Select(param => param / 1000).Distinct().Order().ToArray();
        JsonElement type65 = config.Table("ActivityType65Config");
        int[] giftSupportedIds = giftActivityIds.Where(id => DailyGiftPurchaseHelper.IsSupported(config, id)).ToArray();
        int[] giftUnsupportedIds = giftActivityIds.Where(id => !DailyGiftPurchaseHelper.IsSupported(config, id)).ToArray();
        int[] giftMissingConfigIds = giftActivityIds.Where(id =>
            !type65.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out _)).ToArray();
        JsonElement openSystem = config.Table("OpenSystemConfig").TryGetProperty(
            TaskSystemId.ToString(CultureInfo.InvariantCulture), out JsonElement entry) ? entry : default;
        int[] conditionIds = openSystem.ValueKind == JsonValueKind.Object &&
            openSystem.TryGetProperty("propLimitInfo", out JsonElement limits) &&
            limits.ValueKind == JsonValueKind.Array
            ? limits.EnumerateArray().Select(row => TaskConfigCache.Int(row, "id")).ToArray() : [];
        return new
        {
            implemented = true,
            partial = tasks.Any(task => !task.Executable),
            taskGroup = TaskGroup,
            taskSystemId = TaskSystemId,
            taskSystemName = openSystem.ValueKind == JsonValueKind.Object &&
                openSystem.TryGetProperty("funName", out JsonElement name) ? name.GetString() : "",
            openSystemRule = new
            {
                id = TaskSystemId,
                openlevel = TaskConfigCache.Int(openSystem, "openlevel"),
                openday = TaskConfigCache.Int(openSystem, "openday"),
                openzs = TaskConfigCache.Int(openSystem, "openzs"),
                propLimitIds = conditionIds,
                source = "OpenSystemConfig[1104] 真实条件（等级/个人开服日/大陆属性165），不强制开放"
            },
            configTotal = tasks.Count(task => task.Variant == "h5"),
            seasonDay = day,
            openDayRanges = tasks.Where(task => task.Variant == "h5" && TryOpenDays(task.Raw, out _, out _))
                .GroupBy(task =>
                {
                    TryOpenDays(task.Raw, out int first, out int last);
                    return (first, last);
                })
                .OrderBy(group => group.Key.first)
                .Select(group => new
                {
                    first = group.Key.first,
                    last = group.Key.last,
                    ids = group.Select(task => task.Id).Order().ToArray()
                }).ToArray(),
            executableTaskIds = executableIds,
            assignedTaskIdsToday = assignedIds,
            visibleTaskIdsToday = visibleIds,
            types,
            realRechargeToday = new
            {
                type = RealRechargeTodayType,
                unit = "元×1000（与 RechargeHelper.DayRealAmount/TotalCardAmount 一致）",
                progressSource = "RechargeHelper.DayRealAmount(role) 今日真实充值累计，每日按 RechargeInfo.CardDayStamp 自动归零",
                reset = 1
            },
            killMonster = new
            {
                type = KillMonsterType,
                eventKind = KillMonsterEventKind,
                reset = 1,
                monsterIdCount = killMonsterIds.Count,
                tasks = killTasks.Select(task => new
                {
                    id = task.Id,
                    target = task.Target,
                    desc = task.Raw.TryGetProperty("desc", out JsonElement description) &&
                        description.ValueKind == JsonValueKind.String ? description.GetString() : "",
                    openDays = OpenDays(task.Raw),
                    executable = task.Executable,
                    blocker = task.Blockers.FirstOrDefault(),
                    ranges = MonsterRanges(task.Raw),
                    monsterIdCount = MonsterIdCount(task.Raw)
                }).ToArray(),
                source = "CombatAttackHandler 真实怪物死亡确认后触发 GameplayEvent(monster-kill, MonsterId, 1, SceneId)；TaskHelper.OnEvent 按 param 怪物编号闭区间匹配，361 任务 reset=1 每日重置"
            },
            dailyGift = new
            {
                type = DailyGiftPurchaseType,
                eventKind = DailyGiftEventKind,
                target = DailyGiftTarget,
                reset = 1,
                tasks = giftTasks.Select(task => new
                {
                    id = task.Id,
                    openDays = OpenDays(task.Raw),
                    executable = task.Executable,
                    blocker = task.Blockers.FirstOrDefault(),
                    paramCount = DailyGiftParamCount(task.Raw)
                }).ToArray(),
                paramCount = giftParams.Count,
                activityIds = giftActivityIds,
                supportedActivityIds = giftSupportedIds,
                conditionalActivityIds = DailyGiftPurchaseHelper.ConditionalIds,
                conditionalLandLevelConditionType = DailyGiftPurchaseHelper.LandLevelConditionType,
                conditionalRule = "3285..3286..3287..3288 每档 condRewards 与一档 condAllPayRewards 按客户端 LandLv(65) 条件选择第一组满足的 range：角色最高大陆等级 1..14 取 [1,14] 组，15..999 取 [15,999] 组；其余结构仍为固定四档",
                unsupportedActivityIds = giftUnsupportedIds,
                missingConfigActivityIds = giftMissingConfigIds,
                eventParamRule = "购买参数 = 活动ID×1000+档位；仅档位0（128元合集，含8元档）与档位1（8元档 payId=15/rmb=8）计入进度，档位2..4不计数",
                source = "DailyGiftPurchaseHelper.Buy 成功后触发 GameplayEvent(imperium-daily-gift, product.Param, 1)；任务 reset=1 每日重置，活动按 ActivityConfig 个人日历窗口与系统602真实开放"
            },
            dispatchTroops = new
            {
                type = DispatchTroopsType,
                eventKind = DispatchTroopsEventKind,
                reset = 1,
                targetUnit = "兵力（ImperiumBaseConfig.costTroops=2000/次，派兵1次=2000、5次=10000，任务进度封顶 target）",
                tasks = dispatchTasks.Select(task => new
                {
                    id = task.Id,
                    target = task.Target,
                    desc = task.Raw.TryGetProperty("desc", out JsonElement description) &&
                        description.ValueKind == JsonValueKind.String ? description.GetString() : "",
                    openDays = OpenDays(task.Raw),
                    executable = task.Executable,
                    blocker = task.Blockers.FirstOrDefault()
                }).ToArray(),
                source = "ImperiumBattlePassHandler C147/2 派兵成功提交后，经 GameplayEventHelper.Refresh→TaskHelper.Refresh 以 ImperiumTroopsHelper.DailyDispatchTroops(role,config) 重算今日派兵累计兵力（与 147/1 dailyTroops 同源，UTC+8 跨日清零、赛季切换清零）；仅真实扣除兵力成功时累加，失败派兵不计进度"
            },
            awardAdd = new
            {
                specialAttr = AwardAddSpecialAttr,
                itemId = TroopsRewardItemId,
                formula = "count + floor(count * activeSpecialAttr(580) / 10000)",
                source = "PrivilegeHelper.SpecialAttributes 与客户端 0/62 同步；awardAdd.specAttr=580 来自 TeQuanConfig[543] 2000"
            },
            note = "126 悬赏任务已接入 S9/31、S9/33、C9/32 与 imperiumOpenDay 赛季日可见性；当前 type=306 今日累计真实充值 10 条、type=474 购买8元每日礼包 2 条、type=361 击杀指定怪物 10 条与 type=462 今日派兵攻城累计兵力 2 条可执行（474 由 DailyGiftPurchaseHelper 真实购买参数触发，档位 0 合集与档位 1 八元档计入，3285..3302 等 38 个轮换活动已支持，其中 3285..3288 按角色最高大陆等级 LandLv(65) 选择 condRewards/condAllPayRewards 条件组；3367 缺配置未纳入；361 由真实怪物死亡 monster-kill 事件按 param 怪物编号闭区间匹配；462 由 147/2 派兵真实扣除兵力并经 ImperiumTroopsHelper.DailyDispatchTroops 重算今日累计，与 147/1 dailyTroops 同源，跨日清零）；其余 type（228/396/439/473/389/10/362/302/464/330/381）真实玩法事件未接入，保持明确阻塞；reset=2 重置周期未确认。"
        };
    }

    /// <summary>返回任务配置的 imperiumOpenDay 两元素数组；非法或缺失返回空数组供只读诊断序列化。</summary>
    private static int[] OpenDays(JsonElement raw) =>
        TryOpenDays(raw, out int first, out int last) ? [first, last] : [];

    /// <summary>返回 474 任务合法购买参数数量；非法或缺失返回零供只读诊断序列化。</summary>
    private static int DailyGiftParamCount(JsonElement raw) =>
        TryDailyGiftParams(raw, out int[] ids) ? ids.Length : 0;

    /// <summary>返回 361 任务合法怪物编号闭区间；非法或缺失返回空数组供只读诊断序列化。</summary>
    private static int[][] MonsterRanges(JsonElement raw) =>
        TryMonsterKillRanges(raw, out (int First, int Last)[] ranges)
            ? ranges.Select(range => new[] { range.First, range.Last }).ToArray()
            : [];

    /// <summary>返回 361 任务展开去重后的怪物编号数量；非法或缺失返回零。</summary>
    private static int MonsterIdCount(JsonElement raw) =>
        TryMonsterKillRanges(raw, out (int First, int Last)[] ranges)
            ? ExpandMonsterIds(ranges).Length : 0;
}
