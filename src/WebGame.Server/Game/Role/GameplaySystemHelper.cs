using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>仅开放本批已有业务处理的系统，使用客户端的等级、转生、所属日历与表现条件。</summary>
internal static class GameplaySystemHelper
{
    /// <summary>按固定配置核对所需系统，不将未知活动或高级玩法批量置为开启。</summary>
    /// <param name="role">候选角色及个人日历。</param><param name="config">只读配置及全服例外日历。</param>
    public static void Refresh(RoleInfo role, GameConfig config)
    {
        HashSet<int> required = [1054, 1143, 277, 643, 944, 558, 247, 424, 468, 958,
            656, 664, 704, 705, 706, 788, 990, 996, 1004, 1064, 1097, 1098, 1099,
            679, 708, 700, 714, 752, 730, 715, 991, 1070, 1081, 1063, 1065, 1079,
            602, 648, 653, 655, 662, 672, 677, 680, 702, 707, 708, 709, 719, 726,
            274, 727, 728, 729, 746, 748, 753, 754, 755, 756, 757, 758, 759, 760, 761,
            226, 710, 807, 936, 937, 938, 1008, 1120,
            744, 723, 854, 892, 878, 955, 940, 988, 742, 942, 1091, 1092,
            // 装备槽位657/852依赖角色开放状态，缺少刷新会使客户端显示入口却无法穿戴。
            // 645为刀荡乾坤，漏加会让客户端入口可点但激活被服务端拒绝。
            // 910为加官进爵，遗漏会让27/94原生入口始终关闭。
            642, 645, 657, 696, 733, 852, 910,
            // 1460超值特惠/限时首充入口系统658（openlevel=1），未开放时主界面图标不会出现。
            658,
            // 1460十倍充值入口系统601：原配置用9666哨兵交由特殊平台开放，本地按个人首日开放。
            601,
            // 本地补全主界面活动与平台入口：活动功能2、行会18、开服活动602、天选之人630、
            // 跨服聊天任务731、平台福利900、微端登陆905、三端认证906、游戏大厅946、今日活动1039。
            2, 18, 602, 630, 731, 900, 905, 906, 946, 1039,
            // 1460线上对照补全：转职大使951（查看职业介绍支线）、玩心557/紫玩769（平台盒子支线）。
            951, 557, 769, 571, 588, 737,
            // 1460特权礼包入口系统772：OpenSystemConfig[772].openday=29，按个人开服日控制主界面图标资格。
            772,
            // 生肖化神系统713/941：OpenSystemConfig[713]物品165>=15、[941]物品165>=17，按真实大陆进度评估。
            713, 941,
            // 智能辅助系统738（SystemType.aiAssistant）：OpenSystemConfig[738] openlevel=1/openday=2/taskLimit=[[92,1,7]]，按真实条件评估。
            // 极道帝器系统986（SystemType：帝器炼制94-101的ComposeConfig.sysId）：OpenSystemConfig[986] openlevel=1/openday=50/fightServerMinDay=50。
            // 客户端另要求S0/105下发lfMinHdOpenDayMap[986]>=50；本地无跨服，映射值按个人开服日等价（见GameplayCalendarHelper.LfMinHdOpenDaySystems）。
            986, AIAssistHelper.SystemId,
            // 至尊装备系统497（CustomWinConf[257] SuperiorEquipPanel 的 limitSysId）：OpenSystemConfig[497] 至尊装备 openlevel=80/openday=1/openzs=0。
            // 对应客户端霸主神装(SuperiorEquip)融合/拆分入口；实际融合资格由EquipConfig.type=2至尊装备与槽位基础装备决定。
            497,
            // 生肖神相觉醒系统1068（SystemType.ZodiacShenXiangAwakening）：ComposeConfig[89][神相]6阶 生肖神相觉醒的真实入口，
            // 客户端 ZodiacShenXiangAwakeningPanel.canShow 与 ZodiacAwakeRedPoint 均要求 isSysOpen(1068)；
            // OpenSystemConfig[1068] funName=生肖神相觉醒/openlevel=1/openday=1/propLimitInfo物品165>=18/chapterIds[[58,113]]，按真实大陆与主线58-113领取评估。
            1068,
            // 开服第3天日历 12 必爆神宝（系统 749 必爆圣器：openlevel=60/openday=3，按角色个人开服日）
            // 与 2 沙城争霸（系统 338 逐鹿皇城：openlevel=100/openday=3，server-calendar-rules 归全服日历）：
            // 线上 9377 day3 只读实测 isSysOpen(749)=isSysOpen(338)=true 且 CalendarCC.getOnTimeActivityList 含 12/2；
            // 本地仅对齐系统开放资格与日历/预览入口，实际 BOSS 刷新与攻城玩法仍在后续怪物刷新/BOSS/按天活动项处理。
            // 装备投保系统923（CustomWinConf[1/12] NewInsurePanel，OpenSystemConfig[923] funName=装备投保：
            // openlevel=0/openday=1/propLimitInfo 大陆>=10/taskLimit [[92,1,10]] 进入第10大陆），按真实大陆与任务领取评估；
            // 对应成就 270000 装备投保（type413，showCond 系统923）与 C4/125/126 投保/自动续保。
            // 献祭魔鼎系统1095（WarSoulFurnaceBaseConfig.sysOpenId）：OpenSystemConfig[1095] openlevel=1/openday=1/
            // taskLimitOr [[124,1,1],[129,1,1]]（合成献祭魔鼎 111/1/1 或激活战意熔炉 123/1/1 任一系统任务已领取），
            // 按真实任务领取事实评估，不强制开放。
            923, WarSoulTaskHelper.SystemId,
            749, 338,
            // 开服第6天日历限时玩法入口（round 187 线上 9377 只读探针：openDayAddOne=6，13 项日历活动
            // 的 sysId/sysId2 全部 isSysOpen=true 且 checkCalendarActVisible=true）：
            // 632 活动预告（openlevel=120/openday=1，CalendarCC.updateCalendar 预告弹窗检查 isSysOpen(sysId2)）、
            // 666 神剑塔（60级/1天）、718 沉默深渊一层（1级/3天/大陆>=10）、735 荡妖除魔（1级/2天）、
            // 740 次元挖矿（1级/1天/系统任务92-1-7已领取）、871 猎魔图鉴（1级/1天/大陆>=10）、
            // 1130 重返蓝星-周年庆（1级/1天/actId=8892 岁典夺宝活动开放）。
            // 仅按 OpenSystemConfig 真实条件评估系统开放资格与日历/预告入口，不伪造对应 BOSS/挖矿/副本玩法。
            632, 666, 718, 735, 740, 871, 1130,
            // 猎魔图鉴各子页签系统（r210）：客户端 HuanMoAtlasCC.getTabData(2) 按 TuJianTabConfig[2][1..7].sysId
            // 逐个 isSysOpen 过滤；OpenSystemConfig 869/871/908/870/874 均 openlevel=1/openday=1，
            // 仅 propLimitInfo 大陆(165)>=1/10/11/13/15，按真实大陆进度评估，不强制开放其他玩法。
            869, 870, 874, 908,
            // 855 沉默首爆（OpenSystemConfig[855] openlevel=1/openday=1；主包 SilenceFirstCC.isSysOpen
            // 先查 isSysOpen(SystemType.SilenceFirst=855)，再按 openDay=4 或大陆>=10 判定入口，r197）。
            855,
            // r221 魂兽领域（OpenSystemConfig[948] funName=魂兽领域/openlevel=1/openday=10）；
            // 未列入 required 时 Refresh 不会评估该入口，客户端 isSysOpen(948)=false 且装备/战位全部被拒。
            948,
            // r227 天地法身系统1139（OpenSystemConfig[1139] funName=天地法身/openlevel=1/openday=1/
            // taskLimit [[127,1,1],[127,1,2]]/openday2=90）：未列入 required 时 Refresh 从不评估，
            // 角色 OpenSystems 永远无 1139，客户端 isSysOpen(1139)=false 且 C145/1..4 全部被
            // CelestialDharmakayaHelper.RequireFaShen 拒绝；按配置真实条件（系统任务 127/1/1 神魂元婴 +
            // 127/1/2 原初核心已领取，或个人开服日达到 openday2=90 的备用路径）开放，不强制开启。
            1139,
        // local-20261222 分支新增系统开放评估（仅加入 required，真实门槛仍由 MeetsConditions 按 OpenSystemConfig 判定）。
        241, 245, 317, 385, 537, 572, 636, 651, 660, 695, 698, 699, 712, 739, 741, 743, 762, 766, 768, 770, 773, 778, 787, 798, 810,
        811, 812, 813, 814, 815, 816, 817, 818, 819, 820, 821, 822, 823, 824, 825, 826, 827, 828, 829, 830, 842, 850, 851, 875, 876,
        890, 907, 912, 920, 924, 925, 926, 927, 929, 930, 932, 933, 934, 974, 979, 992, 1006, 1024, 1111];
        // 变强攻略子系统必须走同一套大陆、个人日历、装备及任务门槛，不能仅因handler存在而开放。
        // 126 皇图霸业悬赏任务所属系统 1104：按 OpenSystemConfig[1104] 的真实条件评估，不强制开放。
        required.Add(ImperiumBountyHelper.TaskSystemId);
        required.UnionWith(LevelGrowthHelper.Systems.Values);
        foreach (JsonProperty map in config.Table("EquipTreasuryMapConfig").EnumerateObject())
            if (map.Value.TryGetProperty("sysId", out JsonElement id))
                required.Add(id.GetInt32());
        JsonElement systems = config.Table("OpenSystemConfig");
        foreach (int id in required)
        {
            if (!systems.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out JsonElement system))
                continue;
            // 穿戴门槛和互斥入口会改变；只重建本模块负责的编号，不保留已经失效的入口。
            if (MeetsConditions(role, config, system, []))
                role.Game.OpenSystems.Add(id);
            else
                role.Game.OpenSystems.Remove(id);
        }
        // 皇图霸业(147)在 OpenSystemConfig 中没有独立条目，仅按 ImperiumSeasonConfig 的赛季窗口开放
        // 赛季基础信息与神威战令协议；联盟/攻城/战场等未实现子玩法不据此伪造。
        if (ImperiumBattlePassHelper.IsSeasonOpen(config))
            role.Game.OpenSystems.Add(ImperiumBattlePassHelper.SystemId);
        else
            role.Game.OpenSystems.Remove(ImperiumBattlePassHelper.SystemId);
    }

    /// <summary>仅判断已知开启字段，未知有值条件保持关闭，避免跳过任务或平台资格。</summary>
    /// <param name="role">角色事实及个人日历。</param><param name="config">固定全服日历。</param>
    /// <param name="entry">OpenSystemConfig原始条目。</param><param name="path">当前互斥检查路径，防止坏配置递归。</param>
    /// <returns>所有已配置条件均可验证且通过。</returns>
    private static bool MeetsConditions(RoleInfo role, GameConfig config, JsonElement entry, HashSet<int> path)
    {
        int systemId = Number(entry, "id");
        // 经确认的本地服入口均从个人第一日开放，原服9666哨兵、平台白名单与渠道分服条件不适用。
        if (systemId is 878 or 955 or 601 or 2 or 18 or 602 or 630 or 731 or 900 or 905 or 906 or 946 or 1039
            or 951 or 557 or 769 or 571 or 588 or 662 or 737)
            return role.PersonalOpenDay >= 1;
        if (!path.Add(systemId))
            return false;
        // 1402 的 mutualId 是单个数字，1460 改为数组（可配置多个互斥系统）；沿用客户端逐项判断语义。
        foreach (int mutualId in MutualIds(entry))
        {
            if (config.Table("OpenSystemConfig").TryGetProperty(
                    mutualId.ToString(CultureInfo.InvariantCulture), out JsonElement mutual) &&
                !MutualIds(mutual).Contains(systemId) &&
                MeetsConditions(role, config, mutual, new HashSet<int>(path)))
                return false;
        }
        // 前后端共用明确例外编号；普通成长入口不因晚建角直接跳过前期阶段。
        int day = GameplayCalendarHelper.SystemOpenDay(role, config, systemId);
        // 固定主包checkSysOpen2是独立或条件，先于普通等级及judge检查。
        if (AlternativeSatisfied(role, config, entry, day))
            return true;
        bool upper = Number(entry, "than") != 0;
        if (Number(entry, "judge") == 1 ||
            !Compare(ExpHelper.DisplayLevel(role), Number(entry, "openlevel"), upper) ||
            !Compare(role.Game.RebirthLevel + (long)role.Game.ExtraRebirthLevel, Number(entry, "openzs"), upper) ||
            !Compare(day, Number(entry, "openday"), upper) ||
            Number(entry, "closeDay") > 0 && day <= Number(entry, "closeDay") ||
            Number(entry, "opendayEnd") > 0 && day >= Number(entry, "opendayEnd"))
            return false;
        // OpenSystem.checkChangeJob只检查实际分支；mainTaskIndex则等待指定成就已领取。
        if (Number(entry, "isChangeJob") != 0 && role.Game.SubJob == 0)
            return false;
        int achievementIndex = Number(entry, "mainTaskIndex");
        if (achievementIndex > 0)
        {
            if (!config.TryEntry("AchievementTaskConfig", achievementIndex, out _) ||
                !role.Game.Claims.Contains("task:AchievementTaskConfig/" + achievementIndex))
                return false;
        }
        // 阶段入口改按角色个人开服日；平台、合服及特殊活动资格仍需权威事实，不能猜测后开放。
        foreach (string field in new[] { "taskId", "task", "preSysId", "recharge", "vipLevel",
                     "pf", "mainTask", "mergeSerDay", "idType", "serverCheck", "rangeSid",
                     "serverLimit", "hideServer", "hideLoginType", "wdParams", "crossMinOpenDay",
                     "openServers", "closeTaskId", "openTaskId", "actWuShenIds",
                     "landPreheatId" })
            if (HasValue(entry, field))
                return false;
        // 客户端 OpenSystem.checkSysOpen：系统 actId 存在时要求对应活动 isOpenAct(actId)；
        // 1460 仅 1130 重返蓝星-周年庆声明 actId=8892（岁典夺宝常驻页签），按真实活动开放判定。
        if (entry.TryGetProperty("actId", out JsonElement actId) &&
            (!actId.TryGetInt32(out int activityId) || activityId <= 0 || !ActivityHelper.IsOpen(role, config, activityId)))
            return false;
        // 客户端checkFightServerMinDay用getOpenSysLfMinHdOpenDay(id)>=fightServerMinDay判定；
        // 本地仅986下发S0/105映射（个人开服日等价），未下发映射的系统仍保持关闭。
        int fightServerMinDay = Number(entry, "fightServerMinDay");
        if (fightServerMinDay > 0 &&
            GameplayCalendarHelper.OpenSystemLfMinHdOpenDay(role, systemId) < fightServerMinDay)
            return false;
        if (entry.TryGetProperty("propLimitInfo", out JsonElement limits))
        {
            if (limits.ValueKind != JsonValueKind.Array)
                return false;
            try { BagHelper.CheckPropertyConditions(role, limits, config); }
            catch (GameplayException) { return false; }
        }
        if (entry.TryGetProperty("taskLimit", out JsonElement tasks) &&
            !TasksReceived(role, config, tasks))
            return false;
        // 客户端 checkSysTaskLimitOr：任一列出的系统任务已领取即满足（1095 献祭魔鼎 124/1/1 或 129/1/1）。
        if (entry.TryGetProperty("taskLimitOr", out JsonElement anyTasks) &&
            !WarSoulTaskHelper.AnyTaskReceived(role, config, anyTasks))
            return false;
        if (entry.TryGetProperty("roleEquipRank", out JsonElement ranks) &&
            (ranks.ValueKind != JsonValueKind.Array || ranks.EnumerateArray().Any(row =>
                row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != 3 ||
                row[0].GetInt32() != 0 ||
                GameplayConditionHelper.EquippedRank(role, config, row[1].GetInt32()) < row[2].GetInt32())))
            return false;
        if (entry.TryGetProperty("levelTypeLimit", out JsonElement levels) &&
            (levels.ValueKind != JsonValueKind.Array || levels.EnumerateArray().Any(row =>
                row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != 3 ||
                GameplayConditionHelper.Level(role, row[0].GetInt32(), row[1].GetInt32()) < row[2].GetInt32())))
            return false;
        if (entry.TryGetProperty("chapterIds", out JsonElement chapters) && !ChaptersReceived(role, config, chapters))
            return false;
        return true;
    }

    /// <summary>恢复客户端的备用开启路径；个人天数、指定章节与大陆领取条件同时满足才放行。</summary>
    /// <param name="role">真实角色。</param><param name="config">固定配置。</param>
    /// <param name="entry">系统条目。</param><param name="day">该系统所属日历。</param><returns>备用路径已配置且满足。</returns>
    private static bool AlternativeSatisfied(RoleInfo role, GameConfig config, JsonElement entry, int day)
    {
        if (!HasValue(entry, "openday2") && !HasValue(entry, "chapterIds2") && !HasValue(entry, "land"))
            return false;
        if (day < Number(entry, "openday2") ||
            entry.TryGetProperty("chapterIds2", out JsonElement chapters) && !ChaptersReceived(role, config, chapters))
            return false;
        int land = Number(entry, "land");
        return land <= 0 || TaskConfigCache.For(config).Records.Any(task =>
            task.Family == "system" && task.Variant == "h5" && task.Group == 92 && task.Id == land &&
            Received(role, task));
    }

    /// <summary>按真实GodsTransformTaskConfig查询章节；客户端isFinish只认已经领取，不认待领取。</summary>
    /// <param name="role">角色领取事实。</param><param name="config">固定任务目录。</param>
    /// <param name="chapters">章号与任务号列表，任务号零表示全章。</param><returns>全部指定任务已经领取。</returns>
    private static bool ChaptersReceived(RoleInfo role, GameConfig config, JsonElement chapters)
    {
        if (chapters.ValueKind != JsonValueKind.Array)
            return false;
        foreach (JsonElement row in chapters.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != 2)
                return false;
            int chapter = row[0].GetInt32(), id = row[1].GetInt32();
            TaskDefinition[] tasks = TaskConfigCache.For(config).MainTasks.Values.Where(task =>
                task.Chapter == chapter && (id == 0 || task.Id == id)).ToArray();
            // 不存在的任务引用不能通过空集合的全部满足判定。
            if (tasks.Length == 0 || tasks.Any(task => !Received(role, task)))
                return false;
        }
        return true;
    }

    /// <summary>按客户端UserTask.isReceive验证系统任务复合键，避免完成但未领时提前开启后续玩法。</summary>
    /// <param name="role">角色事实。</param><param name="config">任务目录。</param>
    /// <param name="triples">taskType/index/id列表。</param><returns>每项任务已领取。</returns>
    private static bool TasksReceived(RoleInfo role, GameConfig config, JsonElement triples)
    {
        if (triples.ValueKind != JsonValueKind.Array)
            return false;
        foreach (JsonElement triple in triples.EnumerateArray())
        {
            if (triple.ValueKind != JsonValueKind.Array || triple.GetArrayLength() != 3 ||
                TaskConfigCache.For(config).Find(
                    $"SystemTypeTaskConfig/{triple[0].GetInt32()}/{triple[1].GetInt32()}/{triple[2].GetInt32()}")
                    is not TaskDefinition task || !Received(role, task))
                return false;
        }
        return true;
    }

    /// <summary>从同一份领取事实读取任务是否已领，不创建额外前置标记。</summary>
    /// <param name="role">角色事实。</param><param name="task">准确任务。</param><returns>已领取时为真。</returns>
    private static bool Received(RoleInfo role, TaskDefinition task) =>
        role.Game.Claims.Contains(TaskHelper.ClaimKey(task)) ||
        role.Game.Tasks.TryGetValue(task.Key, out TaskInfo? state) && state.State >= 2;

    /// <summary>按客户端than恢复上下界比较。</summary>
    /// <param name="actual">实际值。</param><param name="expected">门槛。</param>
    /// <param name="upper">是否采用小于等于。</param><returns>比较结果。</returns>
    private static bool Compare(long actual, int expected, bool upper) => upper ? actual <= expected : actual >= expected;

    /// <summary>判断未解释字段是否含有真实条件，空数组与零不阻塞入口。</summary>
    /// <param name="entry">系统原始条目。</param><param name="name">字段。</param><returns>存在有意义的值时为真。</returns>
    private static bool HasValue(JsonElement entry, string name) =>
        entry.TryGetProperty(name, out JsonElement value) && value.ValueKind != JsonValueKind.Null &&
        (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > 0) &&
        (value.ValueKind != JsonValueKind.Number || value.GetDouble() != 0) &&
        (value.ValueKind != JsonValueKind.String || !string.IsNullOrEmpty(value.GetString()));

    /// <summary>读取开启条件的缺省零值。</summary>
    /// <param name="entry">原始配置。</param><param name="name">条件字段。</param><returns>已配置整数或零。</returns>
    private static int Number(JsonElement entry, string name) =>
        entry.TryGetProperty(name, out JsonElement value) ? value.GetInt32() : 0;

    /// <summary>读取互斥系统编号列表，兼容 1402 的数字与 1460 的数组两种配置形态。</summary>
    /// <param name="entry">原始配置。</param><returns>大于零的互斥系统编号。</returns>
    private static int[] MutualIds(JsonElement entry)
    {
        if (!entry.TryGetProperty("mutualId", out JsonElement value))
            return [];
        if (value.ValueKind == JsonValueKind.Number)
            return value.TryGetInt32(out int single) && single > 0 ? [single] : [];
        if (value.ValueKind == JsonValueKind.Array)
        {
            List<int> ids = [];
            foreach (JsonElement item in value.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out int id) && id > 0)
                    ids.Add(id);
            }
            return ids.ToArray();
        }
        return [];
    }
}
