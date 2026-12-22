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
        foreach (TaskDefinition definition in catalog.RuntimeTasks)
        {
            if (!role.Game.Tasks.TryGetValue(definition.Key, out TaskInfo? task))
            {
                task = new TaskInfo { Family = definition.Family, Key = definition.Key, Id = definition.Id };
                role.Game.Tasks.Add(definition.Key, task);
            }
            // 已领取是独立事实，进度刷新不能使其重新进入可领取状态。
            if (role.Game.Claims.Contains(ClaimKey(definition)))
                task.State = definition.EventKind == "novice-gift" ? 3 : 2;
            else if (definition.Executable && IsAssigned(role, config, definition))
            {
                // 等级和穿戴数量来自当前权威事实，不能用事件次数代替绝对条件。
                if (definition.EventKind == "daily-recharge-claim")
                {
                    // 累计领取次数是跨日绝对值；旧档无持久计数时用今日各档已领次数回填，避免从零开始。
                    task.Progress = Math.Min(definition.Target, DailyRechargeClaimTotal(role));
                }
                else if (definition.EventKind == "level")
                    task.Progress = Math.Min(definition.Target, role.Level);
                else if (definition.EventKind == "novice-gift")
                    task.Progress = Math.Min(definition.Target, NoviceGiftHelper.ClaimedCount(role, config));
                else if (definition.EventKind == "recharge-first-tiers")
                    task.Progress = Math.Min(definition.Target,
                        role.Game.Recharge.NormalFirstPurchases.Count(definition.EventIds.Contains));
                else if (definition.EventKind == "equip")
                    task.Progress = Math.Min(definition.Target, role.Game.Items.Count(item =>
                        item.EquipSlot >= 0 && definition.EventIds.Contains(item.ItemId)));
                else if (definition.EventKind == "draw-count")
                    // 神龙启示录「剑神密藏抽奖N次」：读剑神密藏累计抽奖数，百连一次按100计，
                    // 不用事件逐次累加以免因为单包/百连发包差异虚增或漏计。
                    task.Progress = Math.Min(definition.Target, DivineBlessingHelper.Read(role, "total"));
                else if (definition.EventKind == "suit-wear")
                    // 「穿戴N件生肖/哪吒装备」：param 是套装id*1000+阶，按当前穿戴的该套槽位中
                    // 达到对应阶的件数计算；同一 param 取最高可满足门槛。
                    task.Progress = Math.Min(definition.Target, SuitWearCount(role, config, definition.EventIds));
                else if (definition.EventKind is "loong-item-gain" or "craft-count")
                    // 「获得1件剑仙/剑神装备」「合成N次指定神装」：按当前持有或已穿戴的指定装备件数，
                    // 合成成功即持有产物，绝对值语义也不会因为重复领取而虚增。
                    task.Progress = Math.Min(definition.Target, OwnedItemCount(role, definition.EventIds));
                else if (definition.EventKind == "mainland-special")
                    task.Progress = MainlandHelper.TaskProgress(role, config, definition.Chapter,
                        definition.Target);
                else if (definition.EventKind == "mainland-enter")
                {
                    task.Progress = Math.Min(definition.Target, role.Game.Counters.GetValueOrDefault(
                        $"mainland:entered:{definition.Id}"));
                    // 进入大陆任务既没有奖励也没有领取界面，客户端 OpenSystem.checkSysTaskLimit
                    // 要求 isReceive(2)；停在“已完成未领取(1)”会让沉默秘境等入口永久提示
                    // “进入第N大陆开启”，点剑魂秘境直接返回、连窗口都打不开。
                    if (task.Progress >= definition.Target)
                    {
                        task.State = 2;
                        role.Game.Claims.Add(ClaimKey(definition));
                    }
                }
                else if (definition.EventKind == "country-war-login")
                    task.Progress = Math.Min(definition.Target, TaskConfigCache.Int(definition.Raw, "reset") == 1
                        ? role.Game.CountryWarPass.LoginDays.Contains(CountryWarPassHelper.CurrentDay()) ? 1 : 0
                        : role.Game.CountryWarPass.LoginDays.Count);
                else if (definition.EventKind == "battlepass-login")
                {
                    // “今日登录游戏”只有国战赛期才会写LoginDays，本服常年无赛期，
                    // 用当日戳+当日完成标记代替：跨日自动重新置为可完成，同一天不会重复计。
                    int today = CountryWarPassHelper.CurrentDay();
                    if (role.Game.Counters.GetValueOrDefault("battlepass:login:day") != today)
                    {
                        role.Game.Counters["battlepass:login:day"] = today;
                        role.Game.Counters["battlepass:login:done"] = 1;
                    }
                    task.Progress = Math.Min(definition.Target,
                        role.Game.Counters.GetValueOrDefault("battlepass:login:done"));
                }
                else if (definition.EventKind == "loong-chapter")
                    // 神龙启示录章节奖励的进度是本章已领取任务数，不能靠事件累加。
                    task.Progress = Math.Min(definition.Target, LoongChapterDone(role, catalog, definition));
                else if (definition.EventKind == "system-fact")
                    // 神龙启示录里“按当前状态取值”的任务（砸金猪、五绝、仙阶、称号、占卜、成长总等级），
                    // 全部走 TaskFactHelper 一处取值，事件不再累加。
                    task.Progress = Math.Min(definition.Target,
                        TaskFactHelper.Value(role, config, definition.Type, definition.EventIds, definition.Target));
                else if (definition.EventKind == "map-enter-times")
                    // 「参与N次某活动」按持久进图次数累计，跨日不清零。
                    task.Progress = Math.Min(definition.Target, definition.EventIds.Sum(id =>
                        role.Game.Counters.GetValueOrDefault($"map-enter:times:{id}")));
                else if (definition.EventKind == "spy-total")
                    task.Progress = Math.Min(definition.Target,
                        role.Game.Counters.GetValueOrDefault("spy:total"));
                else if (definition.EventKind == "seek-total")
                    task.Progress = Math.Min(definition.Target,
                        role.Game.Counters.GetValueOrDefault("seek:total"));
                else if (definition.EventKind == "growth-level-sum")
                    // 394类任务读param所指成长分支的当前等级和；升级事件只刷新事实，
                    // 不在这里累加，否则重复领取或事件重放会把进度虚增。
                    task.Progress = Math.Min(definition.Target,
                        definition.EventIds.Sum(id => LevelGrowthHelper.LevelOfParam(role, id)));
                else if (definition.EventKind == "growth-level-count")
                    // 26/398类「激活N个/N阶」：进度是param门槛下达标的分支个数，
                    // 不是分支等级之和（求和会永远停在第一条分支的等级）。
                    task.Progress = Math.Min(definition.Target,
                        definition.EventIds.Sum(id => LevelGrowthHelper.CountReached(role, config, id)));
                else if (definition.EventKind == "leidi-thunder")
                    // 「任意神雷达到N重/N级」：param 是重数门槛，按已达标的系别个数计，
                    // 目标为1时即“任意一系达标”，不是把九系重数相加。
                    task.Progress = Math.Min(definition.Target,
                        definition.EventIds.Count(id => LevelGrowthHelper.ThunderReached(role, config, id)));
                else if (definition.EventKind == "leidi-cultivation")
                    // 「雷帝修为达到20重」：九系重数按配置折算的属性690之和。
                    task.Progress = Math.Min(definition.Target, LevelGrowthHelper.Cultivation(role, config));
                else if (definition.EventKind == "smite-owner")
                {
                    // 天罚殿归属累计：本服按成功进入一次计，持久累计不受跨日清零影响。
                    // 当日已扣次或已领悬赏都证明进过，旧档没有累计计数时至少回填到1。
                    int entries = role.Game.Counters.GetValueOrDefault(SmiteTempleHelper.TotalKey);
                    if (SmiteTempleHelper.Used(role) > 0 || SmiteTempleHelper.BountyState(role) == 1)
                        entries = Math.Max(entries, 1);
                    task.Progress = Math.Min(definition.Target, entries);
                }
                else if (definition.EventKind == "smite-bounty")
                {
                    // 悬赏领取累计；当日已领状态下至少按一次回填，兼容旧档没有累计计数的历史领取。
                    int claims = role.Game.Counters.GetValueOrDefault(SmiteTempleHelper.BountyTotalKey);
                    if (SmiteTempleHelper.BountyState(role) == 1) claims = Math.Max(claims, 1);
                    task.Progress = Math.Min(definition.Target, claims);
                }
                else if (definition.EventKind == "boss-owner")
                {
                    // 婴变主线「获得天罚殿BOSS归属 (0/40)」：按真实击杀归属的持久累计取值。
                    // 旧实现只认事件、没有生产方，任务永远停在 0/40。
                    task.Progress = Math.Min(definition.Target, SmiteTempleHelper.BossOwnerTotal(role));
                }
                else if (definition.EventKind == "map-enter")
                {
                    // 「进入N次指定副本」按真实进图事实回填：任务接入前就进过的图、以及进图后重登，
                    // 都不会再显示 0/1（如神龙启示录“进入1次盘古-轮回地狱”）。
                    if (definition.EventIds.Length == 0)
                        // 跨服战令里“参与/参加一次”的任务没有固定副本号，按当日真实切图次数回填。
                        task.Progress = Math.Min(definition.Target, role.Game.Counters.GetValueOrDefault(
                            $"map-enter:any:{ItemUseCountHelper.CurrentDay()}"));
                    else
                    {
                        int visited = definition.EventIds.Count(id =>
                            role.Game.Counters.GetValueOrDefault($"map-enter:{id}") > 0);
                        if (visited > 0 || definition.EventIds.Contains(role.InstanceId))
                            task.Progress = Math.Min(definition.Target, Math.Max(1, visited));
                    }
                }
                else if (definition.EventKind == "battlepass-spy")
                    // 「屠龙战场刺探情报N次」按当日已刺探次数，绝对值语义。
                    task.Progress = Math.Min(definition.Target, role.Game.Counters.GetValueOrDefault(
                        $"spy:done:{ItemUseCountHelper.CurrentDay()}"));
                else if (definition.EventKind == "battlepass-mine")
                    // 「参与次元矿脉挖矿N次」直接用49/8已经下发的今日采矿次数。
                    task.Progress = Math.Min(definition.Target, OreHireHelper.Used(role));
                else if (definition.EventKind == "battlepass-seek-map")
                    // 「使用N次寻龙宝图」按当日成功消耗宝图的次数。
                    task.Progress = Math.Min(definition.Target, role.Game.Counters.GetValueOrDefault(
                        $"seek:map:{ItemUseCountHelper.CurrentDay()}"));
                else if (definition.EventKind == "battlepass-dragon-owner")
                    // 「获得N次圣龙归属」按当日击杀上古神龙并结算归属档的次数。
                    task.Progress = Math.Min(definition.Target, role.Game.Counters.GetValueOrDefault(
                        $"dragon:owner:{ItemUseCountHelper.CurrentDay()}"));
                else if (definition.EventKind == "country-war-general-level")
                    // 「战将等级累计N级」是当前已拥有武将的等级合计（param=generalType 1/2/3），
                    // 属绝对值语义，不能按升级事件次数累加。
                    task.Progress = Math.Min(definition.Target,
                        CountryWarGeneralHelper.TotalLevel(role, config, definition.EventIds));
                else if (definition.EventKind == "country-war-general-star")
                    // 「战将星级累计N星」同理取已拥有武将星级合计。
                    task.Progress = Math.Min(definition.Target,
                        CountryWarGeneralHelper.TotalStar(role, config, definition.EventIds));
                else if (definition.EventKind == "country-war-real-recharge")
                    task.Progress = (int)Math.Min(definition.Target, Math.Max(0,
                        role.Game.Recharge.TotalCardAmount - role.Game.CountryWarPass.RealRechargeAtStart));
                // 「立即完成」用材料跳过的任务进度是持久事实，不能被按事实重算（BOSS归属、进图计数等）改回去。
                if (role.Game.Counters.GetValueOrDefault("task:skip:" + definition.Key) == 1)
                    task.Progress = definition.Target;
                // 进入大陆任务在上面已直接置为已领取，不能被“可领取(1)”覆盖回未领取状态。
                if (definition.EventKind != "mainland-enter")
                    task.State = task.Progress >= definition.Target ? 1 : 0;
                // 纯门槛任务（taskLimit 引用、没有奖励与领取界面）达标即记已领取：
                // 客户端 isSysOpen 与 OpenSystem 的 taskLimit 只认“已领(2)”，停在(1)会让
                // 1120飞升之路这类入口永久锁死，已装备神魂元婴/原初核心的角色也看不到它开。
                if (definition.AutoReceived && task.State == 1)
                {
                    role.Game.Claims.Add(ClaimKey(definition));
                    task.State = 2;
                }
            }
            else if (definition.EventKind == "daily-recharge-claim")
            {
                // 累计领取次数是全服统计事实，不只是解锁资格：未解锁的后续档位也必须带真实累计值。
                // 每日充值面板的“累充次数”直接读该族最后一档的 value，缺值就恒显示0。
                task.Progress = Math.Min(definition.Target, DailyRechargeClaimTotal(role));
                task.State = 0;
            }
            if (definition.Group is 99 or 100 && definition.EventKind == "map-enter" && TaskLogChanged(role, definition, task))
                UIMessage.SendLogger($"神龙进图任务 {definition.Key}：可执行={definition.Executable} " +
                    $"阻塞={definition.Blockers.Count} 可接={IsAssigned(role, config, definition)} " +
                    $"进图计数={definition.EventIds.Sum(id => role.Game.Counters.GetValueOrDefault($"map-enter:{id}"))} " +
                    $"当前实例={role.InstanceId} 进度={task.Progress}/{definition.Target} 状态={task.State}");
            // 九霄雷帝章节（99/9）的雷帝重数、雷帝修为、天罚殿归属/悬赏是零散事实，
            // 留一条可核对日志，避免再次出现“改了但界面仍0/N”时无从判断。
            if (definition.Group is 99 or 100 && definition.EventKind is
                "leidi-thunder" or "leidi-cultivation" or "smite-owner" or "smite-bounty"
                && TaskLogChanged(role, definition, task))
                UIMessage.SendLogger($"雷帝章节任务 {definition.Key}：{definition.EventKind} " +
                    $"可执行={definition.Executable} 可接={IsAssigned(role, config, definition)} " +
                    $"参数={string.Join("|", definition.EventIds)} 进度={task.Progress}/{definition.Target} " +
                    $"状态={task.State}");
            if (definition.EventKind == "boss-owner" && TaskLogChanged(role, definition, task))
                UIMessage.SendLogger($"天罚殿归属任务 {definition.Key}：可接={IsAssigned(role, config, definition)} " +
                    $"归属累计={SmiteTempleHelper.BossOwnerTotal(role)} 进度={task.Progress}/{definition.Target} " +
                    $"状态={task.State}");
            if (definition.Group is 99 or 100 && definition.EventKind == "growth-level-count"
                && TaskLogChanged(role, definition, task))
                UIMessage.SendLogger($"成长计数任务 {definition.Key}：可执行={definition.Executable} " +
                    $"可接={IsAssigned(role, config, definition)} 参数={string.Join("|", definition.EventIds)} " +
                    $"进度={task.Progress}/{definition.Target} 状态={task.State}");
        }
    }

    /// <summary>
    /// 上面的逐条核对日志只在进度/状态真的变了时输出。
    /// 任务刷新是每次击杀整表重算，逐条无条件打印会让一天日志涨到几十万行（2026-12-22 实测 75MB、
    /// 单类 30 万行），日志队列写不过来会持续吃内存并反过来拖慢战斗，表现为“越打越卡”。
    /// </summary>
    /// <param name="role">当前角色。</param><param name="definition">任务定义。</param><param name="task">任务当前进度与状态。</param>
    /// <returns>本次刷新是否需要打印该条核对日志。</returns>
    private static bool TaskLogChanged(RoleInfo role, TaskDefinition definition, TaskInfo task)
    {
        string key = role.ActorId.ToString("X", System.Globalization.CultureInfo.InvariantCulture) + "|" + definition.Key;
        (int Progress, int State) current = (task.Progress, task.State);
        if (taskLogSeen.TryGetValue(key, out (int Progress, int State) seen) && seen == current)
            return false;
        taskLogSeen[key] = current;
        return true;
    }

    /// <summary>每个角色的每条任务上次打印核对日志时的进度与状态。</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (int Progress, int State)>
        taskLogSeen = new();

    /// <summary>
    /// 累计领取每日累充礼包次数；账本尚未补记时用当日各档已领次数作下限。
    /// </summary>
    /// <param name="role">候选或已提交角色。</param><returns>跨日累计领取次数。</returns>
    private static int DailyRechargeClaimTotal(RoleInfo role)
    {
        RechargeInfo state = role.Game.Recharge;
        int total = Math.Max(0, state.DayRechargeClaimTotal);
        // 跨日后当日计数尚未清空时不能计入，否则同一天会被反复累加成两倍。
        if (state.DayRechargeStamp == RechargeHelper.DayStamp())
            total = Math.Max(total, state.DayRechargeClaimCount.Values.Sum());
        return total;
    }

    /// <summary>按当前穿戴统计指定套装达到目标阶的件数。</summary>
    /// <param name="role">当前角色事实。</param><param name="config">固定配置。</param>
    /// <param name="suitParams">套装条件列表，每个为套装id*1000+阶（9001=生肖9的1阶）。</param>
    /// <returns>满足任一条件的穿戴件数（去重按槽位）。</returns>
    private static int SuitWearCount(RoleInfo role, GameConfig config, int[] suitParams)
    {
        var wanted = suitParams.Select(p => (Suit: p / 1000, Level: p % 1000))
            .Where(p => p.Suit > 0).ToArray();
        if (wanted.Length == 0) return 0;
        var suitTable = config.Table("EquipTypeSuitConfig");
        var levelTable = config.Table("EquipTypeSuitLevelConfig");
        int total = 0;
        foreach (var group in wanted.GroupBy(p => p.Suit))
        {
            string key = group.Key.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!suitTable.TryGetProperty(key, out JsonElement suit)) continue;
            int[] slots = suit.GetProperty("range").EnumerateArray().Select(v => v.GetInt32()).ToArray();
            int needLevel = group.Max(p => p.Level);
            if (!levelTable.TryGetProperty(key, out JsonElement levels))
            {
                // 盘古72（血煞鼎/轮回戒）与顺天91（盘古装备2/4/5阶）在本地配置里没有档位表，
                // 旧实现直接跳过，导致“穿戴N件X阶盘古”恒为0。这两套的槽位是独占的，
                // 退化为“该槽位内穿戴件数中装备品阶itemRank达到目标阶的件数”，
                // 与 EquipSuitHelper.Active 读 itemRank 判阶同口径。
                total += role.Game.Items.Count(item => item.EquipSlot >= 0 && slots.Contains(item.EquipSlot) &&
                    CombatEffectHelper.Number(BagHelper.ItemConfig(config, item.ItemId), "itemRank") >= needLevel);
                continue;
            }
            // 目标阶对应的装备编号集合：从档位表里取 level>=needLevel 的行所列装备。
            // 这些任务名为"穿戴N件X级生肖/哪吒装备"，计的是穿戴件数，不要求整套已激活。
            var qualifying = new HashSet<int>();
            foreach (JsonElement tab in levels.EnumerateObject().Select(p => p.Value))
                foreach (JsonElement row in tab.EnumerateObject().Select(p => p.Value))
                {
                    int level = row.TryGetProperty("level", out var lv) ? lv.GetInt32() : 0;
                    if (level < needLevel) continue;
                    if (row.TryGetProperty("equipSuitIdArr", out var arr) && arr.ValueKind == JsonValueKind.Array)
                        foreach (var v in arr.EnumerateArray()) qualifying.Add(v.GetInt32());
                }
            total += role.Game.Items.Count(item => item.EquipSlot >= 0 && slots.Contains(item.EquipSlot) &&
                (qualifying.Count == 0 || qualifying.Contains(item.ItemId)));
        }
        return total;
    }

    /// <summary>按当前持有或穿戴统计指定装备编号的件数。</summary>
    /// <param name="role">当前角色事实。</param><param name="itemIds">装备编号列表。</param>
    /// <returns>匹配的装备实例数。</returns>
    private static int OwnedItemCount(RoleInfo role, int[] itemIds) =>
        itemIds.Length == 0 ? 0 : role.Game.Items.Count(item => itemIds.Contains(item.ItemId));

    /// <summary>统计神龙启示录同一章内已经领取的任务数，作为章节奖励进度。</summary>
    /// <param name="role">角色领取事实。</param><param name="catalog">任务目录。</param>
    /// <param name="definition">当前章节奖励任务。</param>
    /// <returns>本章除章节奖励自身外已领取的任务数量。</returns>
    private static int LoongChapterDone(RoleInfo role, TaskConfigCache catalog, TaskDefinition definition) =>
        catalog.RuntimeTasks.Count(task => task.Family == "system" &&
            task.Group == definition.Group && task.Index == definition.Index && task.Type != 11 &&
            role.Game.Claims.Contains(ClaimKey(task)));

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
        if (gameEvent.Id is >= 784005 and <= 784007)
        {
            foreach (TaskDefinition probeDefinition in catalog.RuntimeTasks.Where(definition =>
                definition.Raw.TryGetProperty("taskType", out JsonElement probeType) &&
                probeType.ValueKind == JsonValueKind.Number && probeType.GetInt32() == 121))
            {
                TaskInfo? probeTask = role.Game.Tasks.GetValueOrDefault(probeDefinition.Key);
                UIMessage.SendLogger($"国战任务诊断 {gameEvent.Kind}/{gameEvent.Id}：{probeDefinition.Key} 可执行={probeDefinition.Executable} " +
                    $"事件类型={probeDefinition.EventKind} 事件号={string.Join("|", probeDefinition.EventIds)} " +
                    $"地图={string.Join("|", probeDefinition.EventMaps)} 已接={IsAssigned(role, config, probeDefinition)} " +
                    $"有记录={probeTask != null} 状态={probeTask?.State.ToString() ?? "-"} 进度={probeTask?.Progress.ToString() ?? "-"}/{probeDefinition.Target}");
            }
        }
        // 只遍历同类事件的任务：索引在 TaskConfigCache 构造期建好（Executable 且 EventKind 相同），
        // 旧写法每次击杀把所有族的数千条任务都重判一遍可执行与事件类型。
        foreach (TaskDefinition definition in catalog.RuntimeTasksOf(gameEvent.Kind))
        {
            if (!IsAssigned(role, config, definition) ||
                !role.Game.Tasks.TryGetValue(definition.Key, out TaskInfo? task) || task.State != 0)
                continue;
            // 章节次序只约束主线；EventMaps 是所有族的真实场景限定，
            // 神龙启示录(99/100)的 type 68“指定地图杀怪”全靠它，
            // 只对 main 生效时这些任务会被标为可执行却永不推进。
            // 职业试炼(燃火神殿400057/炼魂堂400060/熔岩之地400063，sysId=695)同为
            // “在指定地图杀怪”主线：Refresh 只按 sysId/cond 分配任务，没有章节门控，
            // 但这里要求 Chapter==CurrentChapter（觉醒成长线 support6 的章节由其它任务推进，
            // 与试炼章节16常不一致），于是任务被分配却永远不计数。
            // 带 EventMaps 的杀怪任务以真实场景为强约束，不会误计其它主线，故一并跳过章节门控。
            bool mapScopedKill = definition.EventKind == "monster-kill" && definition.EventMaps.Length > 0;
            if (definition.Family == "main" && definition.Chapter != chapter && !mapScopedKill)
                continue;
            if (definition.EventMaps.Length > 0 && !definition.EventMaps.Contains(gameEvent.MapId))
                continue;
            if (definition.EventKind == "world-chat" && gameEvent.Id != 7)
                continue;
            // 绝对值类任务（等级/穿戴/首充/累充领取次数/章节奖励）由Refresh从持久事实计算，事件不再重复累加。
            if (definition.EventKind is "level" or "equip" or "recharge-first-tiers" or
                "daily-recharge-claim" or "loong-chapter" or "draw-count" or "suit-wear" or
                "loong-item-gain" or "craft-count" or "leidi-thunder" or "leidi-cultivation" or
                "smite-owner" or "smite-bounty" or "boss-owner" or "system-fact" or "map-enter-times" or
                "spy-total" or "seek-total")
                continue;
            if (definition.EventIds.Length > 0 && !definition.EventIds.Contains(gameEvent.Id))
                continue;
            // 饱和目标后只改变内存快照；发奖必须另走领取事务。
            task.Progress = (int)Math.Min(definition.Target, Math.Min(int.MaxValue,
                (long)task.Progress + Math.Min(gameEvent.Count, int.MaxValue)));
            if (task.Progress < definition.Target)
                continue;
            // 进入大陆任务无奖励无领取界面，必须当场进入已领取，否则同一次切图后
            // 客户端仍判 isReceive=false，沉默秘境入口继续被本地条件拦下。
            task.State = definition.EventKind == "mainland-enter" ? 2 : 1;
            if (definition.EventKind == "mainland-enter")
                role.Game.Claims.Add(ClaimKey(definition));
        }
    }

    /// <summary>
    /// 按客户端sendFinishByCost(9/74)用配置材料直接完成主线任务。
    /// 仅当任务真实存在于GodsTransformTaskConfig且配置了cost时放行，
    /// 消耗与完成事实必须在同一候选内提交，重复请求不会二次扣材料。
    /// </summary>
    /// <param name="role">事务候选角色。</param><param name="config">固定配置。</param>
    /// <param name="id">客户端传入的主线任务实际编号。</param>
    internal static void FinishByCost(RoleInfo role, GameConfig config, int id)
    {
        TaskConfigCache catalog = TaskConfigCache.For(config);
        if (!catalog.MainTasks.TryGetValue(id, out TaskDefinition? definition) ||
            definition.Variant != "h5" || definition.Source != "GodsTransformTaskConfig")
            throw new GameplayException("该任务未配置材料跳过。");
        if (!definition.Raw.TryGetProperty("cost", out JsonElement costs) ||
            costs.ValueKind != JsonValueKind.Array || costs.GetArrayLength() == 0)
            throw new GameplayException("该任务未配置材料跳过。");
        Refresh(role, config);
        if (role.Game.Claims.Contains(ClaimKey(definition)))
            return;
        if (!IsAssigned(role, config, definition) ||
            !role.Game.Tasks.TryGetValue(definition.Key, out TaskInfo? task))
            throw new GameplayException("任务前置尚未开放。");
        if (task.State == 2 || task.Progress >= definition.Target && task.State == 1)
            return;
        // 与客户端 JobMainTaskItem 的材料足够判断同口径：先完整校验，再实际扣除。
        RewardHelper.Consume(role, config, RewardHelper.Read(costs));
        // 进度由持久事实重算的任务（BOSS归属、进图计数等）必须在同一候选里留下跳过标记，
        // 否则扣完材料后下一次刷新又按事实回到原进度，表现为“扣了道具没完成”。
        role.Game.Counters["task:skip:" + definition.Key] = 1;
        task.Progress = definition.Target;
        task.State = 1;
        UIMessage.SendLogger($"立即完成 {definition.Key}：已扣材料 " +
            string.Join("/", costs.EnumerateArray().Select(cost =>
                CombatEffectHelper.Number(cost, "id") + "×" + CombatEffectHelper.Number(cost, "count"))) +
            $"，进度置 {definition.Target}，进入待领取。");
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
            // 跨服战令taskType 120的任务奖励里100024只转成战令经验，不进背包。
            RewardInfo[] routed = CountryWarPassHelper.IsTaskGroup(group)
                ? CountryWarPassHelper.RouteTaskRewards(role, config, group, rewards) : rewards;
            RewardHelper.Apply(role, config,
                CrossBattlePassHelper.RouteTaskRewards(role, config, group, routed));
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
                    value.TryInt32(out int id) && id == definition.Id) &&
                role.Game.Claims.Contains(ClaimKey(previous)));
        }
        if (definition.Family != "system")
            return true;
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
                // 已领取章节视为已经通过合成门槛：旧存档在试炼合成(type223~225)尚未接通时
                // 领过章节奖励却没有合成事实，若继续按 merge 阻塞会让 CurrentChapter 恒为 0，
                // 表现为“所有章节任务杀怪都不计数”（觉醒试炼600只怪即属此类）。
                if (!MergeFinished(role, chapter))
                    continue;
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
                type.ValueKind != JsonValueKind.Number || !type.TryInt32(out int kind) ||
                !reward.TryGetProperty("id", out JsonElement item) ||
                item.ValueKind != JsonValueKind.Number || !item.TryInt32(out int id) ||
                !reward.TryGetProperty("count", out JsonElement count) ||
                count.ValueKind != JsonValueKind.Number || !count.TryInt64(out long amount) ||
                kind is not (0 or 1) || id < 0 || amount <= 0)
                throw new GameplayException("奖励包含尚未支持或无效的类型，未发放任何部分奖励。");
            result.Add(new RewardInfo(kind, id, amount));
        }
        return result.ToArray();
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
                !definition.IsTask ? "辅助配置" : definition.Executable ? "可运行条件已接入" :
                definition.Blockers.Any(value => value.StartsWith("缺协议")) ? "缺协议" :
                definition.Blockers.Any(value => value.Contains("语义")) ? "缺条件语义" : "缺玩法事件",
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
