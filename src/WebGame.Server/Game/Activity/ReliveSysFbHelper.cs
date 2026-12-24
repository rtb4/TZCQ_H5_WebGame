using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>岁典夺宝（副本 30000）本地最小闭环：配置坐标 BOSS、开放窗口与每日击杀奖励。</summary>
internal static class ReliveSysFbHelper
{
    internal const int FbId = 30000;
    internal const int SceneId = 30000;
    internal const string TableName = "ReliveSysFbBase";
    /// <summary>配置说明中“击败御宝蟾蜍/金鳌赐福/财富龟来后出现在中央广场、可获得海量极品奖励”的主 BOSS 万寿大金龟。</summary>
    internal const int GrandBossId = 273001;
    internal const string TimeOverrideEnvironment = "WEBGAME_RELIVE_SYS_FB_TIME_OVERRIDE";
    /// <summary>仅测试进程使用的日期偏移（天）；正式不设置，令业务日与开放窗口共用 Now() 时钟。</summary>
    internal const string DateOffsetEnvironment = "WEBGAME_RELIVE_SYS_FB_DATE_OFFSET_DAYS";
    /// <summary>角色 Counters 中记录本场岁典夺宝进入时刻（Unix 秒）的键。</summary>
    internal const string EntryCounterKey = "relive-sys-fb:enter";
    private static readonly object DynamicOverrideLock = new();
    private static bool dynamicOverrideActive;
    private static DateTimeOffset dynamicOverrideBase;
    private static DateTimeOffset dynamicOverrideStartedReal;

    /// <summary>识别岁典夺宝副本场景组合。</summary>
    internal static bool IsMap(int instanceId, int sceneId) =>
        instanceId == FbId && sceneId == SceneId;

    /// <summary>识别配置中的岁典夺宝 BOSS 模板。</summary>
    internal static bool IsBoss(int monsterId) => monsterId is >= 273001 and <= 273008;

    /// <summary>识别配置说明中的主 BOSS 万寿大金龟（273001）。</summary>
    internal static bool IsGrandBoss(int monsterId) => monsterId == GrandBossId;

    /// <summary>
    /// 读取当前上海时区时间；仅本地验证可通过环境变量临时覆盖时刻。
    /// 覆盖值末尾带 "+"（如 16:29:40+）时从首次读取起随真实时间流逝，用于验证开放窗口关闭后的强制离场。
    /// </summary>
    internal static DateTimeOffset Now()
    {
        DateTimeOffset real = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8));
        DateTimeOffset result = real;
        string? overrideText = Environment.GetEnvironmentVariable(TimeOverrideEnvironment);
        if (!string.IsNullOrWhiteSpace(overrideText))
        {
            string text = overrideText.Trim();
            bool advancing = text.EndsWith('+');
            if (advancing) text = text[..^1];
            string[] formats = ["hh\\:mm", "h\\:mm", "hh\\:mm\\:ss", "h\\:mm\\:ss"];
            if (TimeSpan.TryParseExact(text, formats, CultureInfo.InvariantCulture, out TimeSpan time) &&
                time >= TimeSpan.Zero && time < TimeSpan.FromDays(1))
            {
                DateTimeOffset start = new(real.Date.Add(time), TimeSpan.FromHours(8));
                if (!advancing) result = start;
                else
                {
                    lock (DynamicOverrideLock)
                    {
                        if (!dynamicOverrideActive || dynamicOverrideBase != start)
                        {
                            dynamicOverrideBase = start;
                            dynamicOverrideStartedReal = DateTimeOffset.UtcNow;
                            dynamicOverrideActive = true;
                        }
                        result = dynamicOverrideBase + (DateTimeOffset.UtcNow - dynamicOverrideStartedReal);
                    }
                }
            }
        }
        int offsetDays = DateOffsetDays();
        return offsetDays == 0 ? result : result.AddDays(offsetDays);
    }

    /// <summary>读取仅测试进程使用的日期偏移（天，-3650..3650）；未设置/非法时为 0。</summary>
    internal static int DateOffsetDays()
    {
        string? text = Environment.GetEnvironmentVariable(DateOffsetEnvironment);
        return int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int days) &&
            days is >= -3650 and <= 3650 ? days : 0;
    }

    /// <summary>统一岁典夺宝业务日（UTC+8 yyyyMMdd），与开放窗口/每日开放时段共用 Now() 时钟。</summary>
    internal static string BusinessDay(DateTimeOffset now) =>
        now.ToOffset(TimeSpan.FromHours(8)).ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    /// <summary>记录本次进入岁典夺宝的时刻（Unix 秒），供副本时限倒计时与超时强制离场使用。</summary>
    internal static void MarkEntry(RoleInfo role, DateTimeOffset? now = null) =>
        role.Game.Counters[EntryCounterKey] = checked((int)(now ?? Now()).ToUnixTimeSeconds());

    /// <summary>清除当前角色的岁典夺宝进入时刻记录。</summary>
    internal static void ClearEntry(RoleInfo role) => role.Game.Counters.Remove(EntryCounterKey);

    /// <summary>读取配置的副本持续时限 fbTime（秒），缺失或非法时按 1800 秒处理。</summary>
    internal static int FbTimeSeconds(GameConfig config) =>
        config.Table(TableName).TryGetProperty("fbTime", out JsonElement fbTime) &&
        fbTime.ValueKind == JsonValueKind.Number && fbTime.TryGetInt32(out int seconds) && seconds > 0
            ? seconds : 1800;

    /// <summary>
    /// 计算岁典夺宝死亡 BOSS 墓碑的展示截止时刻（Unix 秒）。
    /// 客户端 UserFb.postBossReliveData 仅在 leftBlood&lt;=0 且 relieveTime&gt;0 时调用 iEmgr.createTombstone；
    /// 岁典 BOSS 配置 RespawnSeconds=0 不会单独重生，原 Revive=0 会使场景中完全没有原生墓碑。
    /// 这里按真实 UTC+8 当前时刻 + fbTime 作为墓碑保留时限（展示到本场时限结束；清场重建后存活行由客户端 removeTombstone 清除）。
    /// 故意不使用 Now() 的测试时刻覆盖，避免与客户端 GameServer.serverTime（真实时间）错位导致墓碑立即过期。
    /// </summary>
    internal static double TombstoneReviveAtUnix(GameConfig config) =>
        DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).ToUnixTimeSeconds() + FbTimeSeconds(config);

    /// <summary>列出 ReliveSysFbBase.bossInfos 中缺少 boosScenePos 的 BOSS（线上第三组 273005-273008），保持配置顺序。</summary>
    internal static IReadOnlyList<int> MissingPositionBossIds(GameConfig config)
    {
        List<int> ids = [];
        HashSet<int> seen = [];
        if (!config.Table(TableName).TryGetProperty("bossInfos", out JsonElement groups) ||
            groups.ValueKind != JsonValueKind.Array)
            return ids;
        foreach (JsonElement group in groups.EnumerateArray())
        {
            if (group.ValueKind != JsonValueKind.Array) continue;
            foreach (JsonElement boss in group.EnumerateArray())
            {
                if (boss.ValueKind != JsonValueKind.Object ||
                    !boss.TryGetProperty("bossId", out JsonElement idElement) ||
                    !idElement.TryGetInt32(out int bossId) || !IsBoss(bossId)) continue;
                bool hasPosition = boss.TryGetProperty("boosScenePos", out JsonElement position) &&
                    position.ValueKind == JsonValueKind.Array && position.GetArrayLength() >= 2 &&
                    position[0].TryGetInt32(out _) && position[1].TryGetInt32(out _);
                if (!hasPosition && seen.Add(bossId)) ids.Add(bossId);
            }
        }
        return ids;
    }

    /// <summary>
    /// 判断角色是否应被强制移出岁典夺宝：当前不在配置开放窗口内，或进入后已达到 ReliveSysFbBase.fbTime 秒。
    /// 缺少进入记录时不主动踢出（等待进入流程写入），但仍受开放窗口约束。
    /// </summary>
    internal static bool TryForceLeaveReason(GameConfig config, RoleInfo role, DateTimeOffset now,
        out string reason, out int remainingSeconds)
    {
        reason = "";
        remainingSeconds = 0;
        if (!IsMap(role.InstanceId, role.MapId)) return false;
        if (!IsOpen(config, now))
        {
            reason = $"不在开放时段（{WindowText(config)}）";
            return true;
        }
        if (!role.Game.Counters.TryGetValue(EntryCounterKey, out int entered) || entered <= 0)
            return false;
        int remaining = RemainingSeconds(config, role, now);
        if (remaining <= 0)
        {
            reason = $"副本时限 {FbTimeSeconds(config)} 秒已到";
            return true;
        }
        remainingSeconds = remaining;
        return false;
    }

    /// <summary>
    /// 读取岁典夺宝当前剩余秒数（进入时刻 + fbTime - 当前时刻，下限 0）。
    /// 不在岁典夺宝或缺少进入记录时返回 0；供服务端强离与原生 S1/13 倒计时共用同一时间基准。
    /// </summary>
    internal static int RemainingSeconds(GameConfig config, RoleInfo role, DateTimeOffset now)
    {
        if (!IsMap(role.InstanceId, role.MapId)) return 0;
        if (!role.Game.Counters.TryGetValue(EntryCounterKey, out int entered) || entered <= 0) return 0;
        long deadline = (long)entered + FbTimeSeconds(config);
        return (int)Math.Clamp(deadline - now.ToUnixTimeSeconds(), 0, int.MaxValue);
    }

    /// <summary>列出配置声明的每日开放时间段，跨夜时段按闭合语义保留。</summary>
    internal static IReadOnlyList<(TimeSpan Start, TimeSpan End)> OpenWindows(GameConfig config)
    {
        List<(TimeSpan Start, TimeSpan End)> windows = [];
        if (!config.Table(TableName).TryGetProperty("openTime", out JsonElement openTimes) ||
            openTimes.ValueKind != JsonValueKind.Array)
            return windows;
        foreach (JsonElement row in openTimes.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object ||
                !row.TryGetProperty("openTime", out JsonElement open) ||
                !row.TryGetProperty("endTime", out JsonElement end) ||
                open.ValueKind != JsonValueKind.Object || end.ValueKind != JsonValueKind.Object)
                continue;
            TimeSpan start = Clock(open);
            TimeSpan finish = Clock(end);
            if (start == finish) continue;
            windows.Add((start, finish));
        }
        return windows;
    }

    /// <summary>判断给定时刻是否处于任一开放时间段内（结束时刻不含）。</summary>
    internal static bool IsOpen(GameConfig config, DateTimeOffset now)
    {
        TimeSpan time = now.TimeOfDay;
        foreach ((TimeSpan start, TimeSpan end) in OpenWindows(config))
        {
            if (start < end ? time >= start && time < end : time >= start || time < end)
                return true;
        }
        return false;
    }

    /// <summary>按配置开放窗口校验岁典夺宝入场请求。</summary>
    internal static void ValidateEntry(GameConfig config, RoleInfo role, SceneInfo map)
    {
        if (!IsMap(map.InstanceId, map.SceneId)) return;
        if (!IsOpen(config, Now()))
            throw new GameplayException($"岁典夺宝仅在 {WindowText(config)} 开放。");
    }

    /// <summary>把配置开放时间格式化为可展示文本。</summary>
    internal static string WindowText(GameConfig config) => string.Join("、",
        OpenWindows(config).Select(window => $"{ClockText(window.Start)}-{ClockText(window.End)}"));

    /// <summary>读取 BOSS 目录（去重且保持配置顺序）。</summary>
    internal static IReadOnlyList<int> BossIds(GameConfig config)
    {
        List<int> ids = [];
        HashSet<int> seen = [];
        if (!config.Table(TableName).TryGetProperty("bossInfos", out JsonElement groups) ||
            groups.ValueKind != JsonValueKind.Array)
            return ids;
        foreach (JsonElement group in groups.EnumerateArray())
        {
            if (group.ValueKind != JsonValueKind.Array) continue;
            foreach (JsonElement boss in group.EnumerateArray())
            {
                if (boss.ValueKind != JsonValueKind.Object ||
                    !boss.TryGetProperty("bossId", out JsonElement idElement) ||
                    !idElement.TryGetInt32(out int bossId) || !IsBoss(bossId)) continue;
                if (seen.Add(bossId)) ids.Add(bossId);
            }
        }
        return ids;
    }

    /// <summary>
    /// 构建岁典夺宝 BOSS 目录：优先使用 ReliveSysFbBase.bossInfos 的 boosScenePos；
    /// 配置未给出坐标的第三组四只按说明落在地图中央广场附近的可通行格，并避免与他人重叠。
    /// 每场副本生命周期内每个 BOSS 生成一只，死亡后不单独重生，由清场后的下一次入场重建。
    /// </summary>
    internal static IReadOnlyList<MonsterSpawn> Spawns(GameConfig config, SceneInfo map)
    {
        if (!IsMap(map.InstanceId, map.SceneId)) return [];
        if (!config.Table(TableName).TryGetProperty("bossInfos", out JsonElement groups) ||
            groups.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("岁典夺宝配置缺少 bossInfos。");
        HashSet<int> seen = [];
        HashSet<(int X, int Y)> occupied = [];
        List<MonsterSpawn> result = [];
        int fallbackSlot = 0;
        for (int groupIndex = 0; groupIndex < groups.GetArrayLength(); groupIndex++)
        {
            JsonElement group = groups[groupIndex];
            if (group.ValueKind != JsonValueKind.Array) continue;
            for (int bossIndex = 0; bossIndex < group.GetArrayLength(); bossIndex++)
            {
                JsonElement boss = group[bossIndex];
                if (boss.ValueKind != JsonValueKind.Object ||
                    !boss.TryGetProperty("bossId", out JsonElement idElement) ||
                    !idElement.TryGetInt32(out int bossId) || !IsBoss(bossId) || !seen.Add(bossId))
                    continue;
                bool hasPosition = boss.TryGetProperty("boosScenePos", out JsonElement position) &&
                    position.ValueKind == JsonValueKind.Array && position.GetArrayLength() >= 2 &&
                    position[0].TryGetInt32(out _) && position[1].TryGetInt32(out _);
                int anchorX;
                int anchorY;
                if (hasPosition)
                {
                    anchorX = position[0].GetInt32();
                    anchorY = position[1].GetInt32();
                }
                else
                {
                    (anchorX, anchorY) = CentralAnchor(map, fallbackSlot++);
                }
                // 配置坐标不可通行时取最近可通行格；第三组无坐标同样用此规则避免落入阻挡。
                (int X, int Y) point = DragonDungeonHelper.Nearest(map, anchorX, anchorY, occupied);
                occupied.Add(point);
                result.Add(new MonsterSpawn(bossId, point.X, point.Y, 0)
                {
                    Key = $"relive-sys-fb:{map.InstanceId}:{bossId}",
                    Source = hasPosition
                        ? $"ReliveSysFbBase/bossInfos/{groupIndex}/{bossIndex}"
                        : $"ReliveSysFbBase/bossInfos/{groupIndex}/{bossIndex}/local-central-plaza",
                    SourceKind = hasPosition
                        ? "client-config-coordinate"
                        : "client-config-local-central-plaza",
                    Count = 1,
                    RespawnSeconds = 0
                });
            }
        }
        return result;
    }

    /// <summary>读取主 BOSS 每日首杀奖池表（ReliveSysFbBase.reward，16 项）。</summary>
    internal static RewardInfo[] Rewards(GameConfig config) =>
        config.Table(TableName).TryGetProperty("reward", out JsonElement rewards) &&
        rewards.ValueKind == JsonValueKind.Array
            ? RewardHelper.Read(rewards)
            : [];

    /// <summary>
    /// 岁典夺宝主 BOSS 奖池发放：只有击杀万寿大金龟（273001）时，同一角色每个业务日首次击杀
    /// 额外发放一整份 ReliveSysFbBase.reward（16 项）；其余 BOSS 与后续击杀仅走 MonstersConfig.award。
    /// 优先直接入包，背包空间不足时改投系统邮件，领取键与投递键相同避免重复结算。
    /// </summary>
    /// <returns>本次击杀实际发放了奖池时为 true；非主 BOSS 或当日已发放时为 false。</returns>
    internal static bool ApplyKillReward(RoleInfo role, GameConfig config,
        int instanceId, int sceneId, int monsterId, string businessDay)
    {
        if (!IsMap(instanceId, sceneId) || !IsGrandBoss(monsterId)) return false;
        RewardInfo[] rewards = Rewards(config);
        if (rewards.Length == 0) return false;
        string day = businessDay;
        string claim = $"relive-sys-fb:{day}:{monsterId}";
        if (role.Game.Claims.Contains(claim)) return false;
        RoleInfo probe = role.Clone();
        probe.Game.Claims.Add(claim);
        try
        {
            RewardHelper.Apply(probe, config, rewards);
            role.Game = probe.Game;
        }
        catch (GameplayException)
        {
            // 预演失败不修改原候选背包；改由系统邮件承载同一份奖励，仍记录当日首杀键。
            role.Game.Claims.Add(claim);
            string title = "岁典夺宝BOSS奖励";
            MailHelper.Add(role, config, claim, title,
                $"击败岁典夺宝BOSS {monsterId} 的每日首杀奖励，请领取附件。", rewards);
        }
        return true;
    }

    /// <summary>生成只读诊断状态，供本地验证与排错确认窗口、配置坐标与奖励表是否生效。</summary>
    internal static object Status(GameConfig config)
    {
        DateTimeOffset realNow = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8));
        DateTimeOffset effectiveNow = Now();
        DailyLimitActivityHelper.Entry dailyLimit = DailyLimitActivityHelper.BackEarth(config, effectiveNow);
        string? overrideText = Environment.GetEnvironmentVariable(TimeOverrideEnvironment);
        SceneInfo? map = config.IsOpenMap(FbId, SceneId) ? config.GetMap(FbId, SceneId) : null;
        IReadOnlyList<MonsterSpawn> spawns = map is null ? [] : Spawns(config, map);
        IReadOnlyList<int> missingPositionBossIds = MissingPositionBossIds(config);
        return new
        {
            fbId = FbId,
            sceneId = SceneId,
            realNow = realNow.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
            effectiveNow = effectiveNow.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
            overrideTime = string.IsNullOrWhiteSpace(overrideText) ? null : overrideText,
            dateOffsetDays = DateOffsetDays(),
            businessDay = BusinessDay(effectiveNow),
            window = WindowText(config),
            isOpen = IsOpen(config, effectiveNow),
            isOpenRealTime = IsOpen(config, realNow),
            dailyLimit = new
            {
                systemId = 125,
                activityId = dailyLimit.Id,
                state = dailyLimit.State,
                stateName = dailyLimit.State == DailyLimitActivityHelper.StateIng ? "ing" : "end",
                endTime = dailyLimit.EndTimeUnix,
                nextStartTime = dailyLimit.NextStartUnixMs,
                source = "ReliveSysFbBase.openTime"
            },
            fbTimeSeconds = FbTimeSeconds(config),
            forceLeave = new
            {
                onWindowClose = true,
                onFbTimeExpired = true,
                entryCounterKey = EntryCounterKey,
                returnMap = "50003/7003"
            },
            bossIds = BossIds(config),
            spawnCount = spawns.Count,
            spawns = spawns.Select(spawn => new
            {
                monsterId = spawn.MonsterId, x = spawn.X, y = spawn.Y,
                source = spawn.Source, sourceKind = spawn.SourceKind,
                hasConfigPosition = spawn.SourceKind == "client-config-coordinate",
                anchor = spawn.SourceKind == "client-config-local-central-plaza"
                    ? "local-central-plaza" : "config-boosScenePos",
                walkable = map is not null && map.IsWalkable(spawn.X, spawn.Y)
            }),
            anchorDiagnostic = new
            {
                configuredBossIds = spawns.Where(spawn => spawn.SourceKind == "client-config-coordinate")
                    .Select(spawn => spawn.MonsterId).ToArray(),
                localAnchorBossIds = spawns.Where(spawn => spawn.SourceKind != "client-config-coordinate")
                    .Select(spawn => spawn.MonsterId).ToArray(),
                missingPositionBossIds,
                sourceKind = "client-config-local-central-plaza",
                mapCenter = map is null ? null : new { x = map.Columns / 2, y = map.Rows / 2 },
                rule = "第三组 273005-273008 的 ReliveSysFbBase.bossInfos 无 boosScenePos，服务端沿用中央广场候选锚点（地图中心偏移）并经 DragonDungeonHelper.Nearest 取最近可通行且不重叠格；客户端第三组列表项为 OSATarget36BossItem3/4（仅显示实体数量，无前往按钮/坐标依赖），不修改客户端配置。",
                clientSurface = new
                {
                    navView = "NavBackEarthFbView.updateView 仅渲染 bossInfos[0] 与 bossInfos[1]（均有配置坐标）",
                    bossPanel4 = "OSATarget36BossPanel4 list2 使用 OSATarget36BossItem3，只读取 iFb.getEntityNum(fbId,sceneId,bossId)，不读取 boosScenePos",
                    jumpButtonOwners = "仅有配置坐标的第一/二组使用 NavBackEarthFbItem2/NavBackEarthFbItem3 的 jumpBtn"
                }
            },
            tombstone = new
            {
                reviveAtUnix = TombstoneReviveAtUnix(config),
                fixedPerScene = true,
                sceneReviveAtUnixSource = "runtime.scene.tombstoneReviveAtUnix",
                source = "real UTC+8 now + fbTimeSeconds（场次建立时固定一次）",
                note = "S1/93 死亡行（leftBlood=0）输出本场建立时固定的墓碑截止 relieveTime，使客户端 UserFb.postBossReliveData 调用 iEmgr.createTombstone；存活行（leftBlood>0）保持 0 并触发 removeTombstone；岁典 BOSS 不单独重生，墓碑展示到本场时限，清场重建后新场次重设截止时刻并清除旧墓碑。"
            },
            rewardCount = Rewards(config).Length,
            rewardPool = new
            {
                monsterId = GrandBossId,
                timing = "每日每角色首次击杀万寿大金龟（273001）时与 MonstersConfig.award 一并发放",
                dailyReset = "UTC+8 每日 00:00，业务日与开放窗口共用 ReliveSysFbHelper.Now() 时钟",
                claimPrefix = "relive-sys-fb:{yyyyMMdd}:273001",
                rewardCount = Rewards(config).Length,
                mailFallback = true
            },
            concurrency = new
            {
                scope = "公共副本 30000 全场共享一场次；空场后由下一位入场者清理重建",
                locks = "场景成员门(SceneState.Gate) 负责成员进出与 resetPending；战斗门(CombatGate) 负责 Prepare 清理重建、怪物/掉落/墓碑读写与查询",
                rules = new[]
                {
                    "最后一名成员离场时在场景成员门内移除成员并置 resetPending=true，随后在战斗门内二次确认 Members.IsEmpty 才执行空场清理",
                    "并发入场者由战斗门串行：首位入场者清理残场、重建 8 只 BOSS、固定本场墓碑截止时刻并 epoch+1；其余入场者复用同一场次不重复重建",
                    "旧离场清理若看到已有新成员则跳过；若新成员到达前已完成清理，首入者仍按 resetPending 重建",
                    "排队场景事件（S1/93 墓碑快照、S32/102 击杀数）携带排队时场次 epoch，发送前 epoch 不一致则丢弃，避免旧场次事件覆盖新场次"
                },
                runtimeFields = "GET /api/fire-anniversary → runtime.scene.{epoch,resetCount,cleanupCount,staleEventDrops,resetPending,members,memberActorIds,tombstoneReviveAtUnix}",
                notCovered = "未登录线上 9377 对多人并发重置时序抓包核验；按本地 1460 配置与同版本客户端主包实现"
            }
        };
    }

    /// <summary>解析配置时钟字段为当日偏移。</summary>
    private static TimeSpan Clock(JsonElement value)
    {
        int hour = Math.Clamp(Int(value, "hour"), 0, 23);
        int minute = Math.Clamp(Int(value, "min"), 0, 59);
        int second = Math.Clamp(Int(value, "sec"), 0, 59);
        return new TimeSpan(hour, minute, second);
    }

    private static int Int(JsonElement value, string name) =>
        value.TryGetProperty(name, out JsonElement element) &&
        element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out int result) ? result : 0;

    private static string ClockText(TimeSpan value) =>
        $"{(int)value.TotalHours:00}:{value.Minutes:00}";

    /// <summary>第三组 BOSS 无坐标时，在中央广场中心附近的候选锚点依次落位。</summary>
    private static (int X, int Y) CentralAnchor(SceneInfo map, int slot)
    {
        (int Dx, int Dy)[] offsets =
        [
            (0, 0), (14, -10), (-14, -10), (14, 10), (-14, 10),
            (0, -20), (0, 20), (20, 0), (-20, 0)
        ];
        (int Dx, int Dy) offset = offsets[slot % offsets.Length];
        return (map.Columns / 2 + offset.Dx, map.Rows / 2 + offset.Dy);
    }
}
