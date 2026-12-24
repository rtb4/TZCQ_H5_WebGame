using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using WebGame.Server.CrossTowerProtocol;

namespace WebGame.Server;

/// <summary>
/// 735 荡妖除魔（跨服推塔，客户端 PackageID.CrossTower=94，DailyLimitActivityId.CrossTower=40）。
/// 配置依据：OpenSystemConfig[735]（openlevel=1/openday=2）、DailyLimitActivityConfig[40]（每天 12:00-12:20 开启，
/// 开服第 2 天开放）、CalendarActConfig[7]（荡妖除魔 12:00-12:20，sysId=735）、CrossPushTowerBaseConfig
/// （levelLimit=1000/zsLimit=10/durationTime=1200/nextLayerDelay=5/closeDelay=10/boxOneKeyOpenDay=3）、
/// CrossPushTowerFbConfig（layer 1..3000）、CrossPushTowerBoxConfig（7 档宝箱）、CrossPushTowerRankConfig（6 档）、
/// CrossPushTowerLayerRankConfig（4 档）、CrossPushTowerResetConfig（4 档）。
/// 主包模块 483450 CrossTowerCC（regPb 1/2/6/8/9，sendPb 1/2/3/4/5/7/10）、233014 CrossTowerEnterPanel 与
/// 460501 CrossTowerTreasureBoxPanel（sendOpenBox(index,count,param)；BATCH_OPEN_LIMIT=200/BATCH_OPEN_PACKET_SIZE=20/
/// ONE_KEY_OPEN_MAX_INDEX=5；boxOneKeyOpenDay 控制一键开关可见）。
/// 已实现活动窗口/报名/玩家信息、C94/7 屠魔宝箱开箱→S94/8、S94/9 活动结束提示、
/// 跨日重置、C94/3 本服伤害排行 1..6 名奖励与未上榜参与奖（r199 伤害统计接入）、
/// C94/10 天眷之人掷点、36900 镇魔塔当前层 BOSS 刷新/真实击杀→S94/6（nextLayer/rewards）
/// →层数推进→客户端自动进入下一层、C1/4 原生退出清理；
/// r200 跨服区服排行 S94/2（本地单服以本服当日已报名角色最高层数作为唯一区服榜项 rank=1，
/// 同层取伤害高者为本服传说玩家 legendaryUid/legendaryName）+ 区服排行奖励 C94/4
/// （CrossPushTowerLayerRankConfig[rank].rewards，活动结束本服上榜时全服玩家含未报名均可领，每角色一次）。
/// </summary>
internal static class CrossTowerHelper
{
    internal const int SystemId = 735;
    internal const int DailyLimitId = 40;
    internal const int PackageId = 94;
    internal const int StateWait = 2;
    internal const int StateIng = 1;
    internal const string LayerKey = "cross-tower:layer";
    internal const string SignKey = "cross-tower:sign";
    /// <summary>UTC+8 业务日（yyyyMMdd）：跨日后清理上一场报名/层数/结算/领奖状态。</summary>
    internal const string DayKey = "cross-tower:day";
    /// <summary>本服伤害排行领奖状态：0 未领、1 已领（r199：1..6 名发 CrossPushTowerRankConfig 对应档，未上榜发 noRankRewards）。</summary>
    internal const string RankRewardKey = "cross-tower:rank-reward";
    /// <summary>区服排行领奖状态：0 未领、1 已领（r200 C94/4 发放 CrossPushTowerLayerRankConfig[rank].rewards）。</summary>
    internal const string LayerRankRewardKey = "cross-tower:layer-rank-reward";
    /// <summary>活动结束结算标记：结束瞬间已报名玩家置 1（可领排行奖励）。</summary>
    internal const string EndedKey = "cross-tower:ended";
    /// <summary>活动结束后才报名（参与下一场）标记：置 1 时不得领取本场排行奖励。</summary>
    internal const string LateSignKey = "cross-tower:late";
    /// <summary>本场报名时生成的骰子点数（1..6，r198 天眷之人掷点）；重复报名保留原点数。</summary>
    internal const string DiceKey = "cross-tower:dice";
    /// <summary>天眷之人最高点奖励是否已领取（1 已领）。</summary>
    internal const string RollHighKey = "cross-tower:roll-high";
    /// <summary>天眷之人最低点奖励是否已领取（1 已领）。</summary>
    internal const string RollLowKey = "cross-tower:roll-low";
    /// <summary>本场已报名角色对镇魔塔 BOSS 的实际扣血累计（r199 伤害统计；跨日随 cross-tower:* 清理；天眷同点按伤害高者优先）。</summary>
    internal const string DamageKey = "cross-tower:dmg";
    /// <summary>客户端 CrossTowerTreasureBoxPanel.BATCH_OPEN_LIMIT=200（一键批量最多开启次数，拆包发送）。</summary>
    internal const int BoxBatchOpenLimit = 200;
    /// <summary>客户端 CrossTowerTreasureBoxPanel.BATCH_OPEN_PACKET_SIZE=20（单个 C94/7 包最多开启次数）。</summary>
    internal const int BoxBatchPacketSize = 20;
    /// <summary>客户端 CrossTowerTreasureBoxPanel.ONE_KEY_OPEN_MAX_INDEX=5（仅 1..5 档支持一键开启）。</summary>
    internal const int BoxOneKeyMaxIndex = 5;
    /// <summary>一键拆包包序号 param 合法上限：ceil(200/20)-1=9（客户端倒序 9..0）。</summary>
    internal const int BoxBatchMaxParam = BoxBatchOpenLimit / BoxBatchPacketSize - 1;
    /// <summary>仅测试进程用于强制开放/关闭活动窗口：1 强制开放，0 强制关闭；正式不设置则按配置时段。</summary>
    internal const string OpenEnvironment = "WEBGAME_CROSSTOWER_OPEN";
    /// <summary>仅测试进程用于降低镇魔塔当前层 BOSS 实例生命，验证真实击杀→S94/6→自动进入下一层；正式不设置。</summary>
    internal const string TestHpEnvironment = "WEBGAME_CROSSTOWER_TEST_HP";
    /// <summary>镇魔塔副本类型（InstanceConfig 261501..261600 type=39，客户端 FbType.CrossTower=39）。</summary>
    internal const int FbTypeCrossTower = 39;

    /// <summary>CrossPushTowerBaseConfig 原始配置。</summary>
    internal static JsonElement BaseConfig(GameConfig config) => config.Table("CrossPushTowerBaseConfig");

    /// <summary>下一层进入延迟（CrossPushTowerBaseConfig.nextLayerDelay，本地 1460=5 秒）。</summary>
    internal static int NextLayerDelay(GameConfig config) => IntConfig(BaseConfig(config), "nextLayerDelay", 5);

    /// <summary>测试进程降低当前层 BOSS 实例生命的覆盖值；未设置或非法返回 null。</summary>
    internal static int? TestMonsterHp()
    {
        string? text = Environment.GetEnvironmentVariable(TestHpEnvironment)?.Trim();
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int hp) && hp > 0
            ? hp : null;
    }

    internal static int IntConfig(JsonElement config, string name, int fallback) =>
        config.TryGetProperty(name, out JsonElement value) && value.TryGetInt32(out int number) ? number : fallback;

    internal static long LongConfig(JsonElement config, string name, long fallback) =>
        config.ValueKind == JsonValueKind.Object && config.TryGetProperty(name, out JsonElement value) &&
        value.TryGetInt64(out long number) ? number : fallback;

    internal static int LevelLimit(GameConfig config) => IntConfig(BaseConfig(config), "levelLimit", 1000);

    internal static int ZsLimit(GameConfig config) => IntConfig(BaseConfig(config), "zsLimit", 10);

    internal static int DurationSeconds(GameConfig config) => IntConfig(BaseConfig(config), "durationTime", 1200);

    internal static int LayerCount(GameConfig config) =>
        config.Table("CrossPushTowerFbConfig").EnumerateObject()
            .Select(pair => int.TryParse(pair.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int layer) ? layer : 0)
            .DefaultIfEmpty(0).Max();

    /// <summary>读取活动窗口：优先 CalendarActConfig 中 sysId=735 的条目（id=7，12:00-12:20），其次 DailyLimitActivityConfig[40].timeText。</summary>
    internal static (TimeSpan Start, TimeSpan End)? Window(GameConfig config)
    {
        if (config.Table("CalendarActConfig").ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty pair in config.Table("CalendarActConfig").EnumerateObject())
            {
                JsonElement row = pair.Value;
                if (row.ValueKind != JsonValueKind.Object) continue;
                if (IntConfig(row, "sysId", 0) != SystemId) continue;
                if (row.TryGetProperty("startTime", out JsonElement startText) && row.TryGetProperty("endTime", out JsonElement endText) &&
                    startText.ValueKind == JsonValueKind.String && endText.ValueKind == JsonValueKind.String &&
                    TryClock(startText.GetString(), out TimeSpan start) && TryClock(endText.GetString(), out TimeSpan end) &&
                    start != end)
                    return (start, end);
            }
        }
        if (config.Table("DailyLimitActivityConfig").TryGetProperty(DailyLimitId.ToString(CultureInfo.InvariantCulture), out JsonElement daily) &&
            daily.ValueKind == JsonValueKind.Object &&
            daily.TryGetProperty("timeText", out JsonElement text) && text.ValueKind == JsonValueKind.String)
        {
            Match match = Regex.Match(text.GetString() ?? "", @"(\d{1,2}):(\d{2})-(\d{1,2}):(\d{2})");
            if (match.Success)
            {
                int sh = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                int sm = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
                int eh = int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
                int em = int.Parse(match.Groups[4].Value, CultureInfo.InvariantCulture);
                if (sh is >= 0 and <= 23 && eh is >= 0 and <= 23 && sm is >= 0 and <= 59 && em is >= 0 and <= 59 &&
                    (sh != eh || sm != em))
                    return (new TimeSpan(sh, sm, 0), new TimeSpan(eh, em, 0));
            }
        }
        return null;
    }

    private static bool TryClock(string? text, out TimeSpan clock)
    {
        clock = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string[] parts = text.Trim().Split(':');
        if (parts.Length < 2 || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int hour) ||
            !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int minute) ||
            hour is < 0 or > 23 || minute is < 0 or > 59) return false;
        clock = new TimeSpan(hour, minute, 0);
        return true;
    }

    /// <summary>测试强制窗口状态：1 开放、0 关闭；其余返回 null 表示按真实窗口计算。</summary>
    internal static int? ForceOpen()
    {
        string? text = Environment.GetEnvironmentVariable(OpenEnvironment)?.Trim();
        return text == "1" ? 1 : text == "0" ? 0 : null;
    }

    /// <summary>当前窗口计算快照：是否在窗口、窗口结束 Unix 秒、严格晚于当前时刻的下一次开启毫秒。</summary>
    internal readonly record struct WindowSnapshot(bool InWindow, int EndUnixSeconds, long NextStartUnixMs);

    internal static WindowSnapshot Snapshot(GameConfig config, DateTimeOffset now)
    {
        (TimeSpan Start, TimeSpan End)? window = Window(config);
        if (window is null)
            return new WindowSnapshot(false, 0, 0);
        DateTimeOffset localNow = now.ToOffset(TimeSpan.FromHours(8));
        DateTimeOffset dayStart = new(localNow.Year, localNow.Month, localNow.Day, 0, 0, 0, TimeSpan.FromHours(8));
        bool inWindow = false;
        int endUnix = 0;
        long nextStart = 0;
        for (int offset = -1; offset <= 2; offset++)
        {
            DateTimeOffset start = dayStart.AddDays(offset) + window.Value.Start;
            DateTimeOffset end = dayStart.AddDays(offset) + window.Value.End;
            if (window.Value.End < window.Value.Start) end = end.AddDays(1);
            if (localNow >= start && localNow < end)
            {
                inWindow = true;
                endUnix = checked((int)end.ToUnixTimeSeconds());
            }
            if (start > localNow)
            {
                long candidate = start.ToUnixTimeMilliseconds();
                if (nextStart == 0 || candidate < nextStart) nextStart = candidate;
            }
        }
        return new WindowSnapshot(inWindow, endUnix, nextStart);
    }

    /// <summary>每日限次活动 40 的状态：仅在系统 735 已开放时由 DailyLimitActivity 125/1 下发。</summary>
    internal static DailyLimitActivityHelper.Entry? DailyLimitEntry(GameConfig config, RoleInfo? role, DateTimeOffset now)
    {
        if (role is null || !role.Game.OpenSystems.Contains(SystemId))
            return null;
        WindowSnapshot snapshot = Snapshot(config, now);
        int? force = ForceOpen();
        if (force == 1)
        {
            int end = snapshot.InWindow
                ? snapshot.EndUnixSeconds
                : checked((int)now.ToUnixTimeSeconds() + Math.Max(1, DurationSeconds(config)));
            return new DailyLimitActivityHelper.Entry(DailyLimitId, StateIng, end, snapshot.NextStartUnixMs);
        }
        if (force == 0)
            return new DailyLimitActivityHelper.Entry(DailyLimitId, StateWait,
                NextStartSeconds(snapshot), snapshot.NextStartUnixMs);
        return snapshot.InWindow
            ? new DailyLimitActivityHelper.Entry(DailyLimitId, StateIng, snapshot.EndUnixSeconds, snapshot.NextStartUnixMs)
            : new DailyLimitActivityHelper.Entry(DailyLimitId, StateWait,
                NextStartSeconds(snapshot), snapshot.NextStartUnixMs);
    }

    /// <summary>wait 状态的 endTime 为下次开启 Unix 秒（客户端 CrossTowerCC.getStartTimeStr 用 fmtBySec(endTime) 按日期格式化）；S125/3 另返回 startTime 毫秒。</summary>
    private static int NextStartSeconds(WindowSnapshot snapshot) =>
        snapshot.NextStartUnixMs > 0 ? checked((int)(snapshot.NextStartUnixMs / 1000)) : 0;

    /// <summary>活动当前是否开放（仅用于判断状态/入口；报名按配置允许活动开启前进行）。</summary>
    internal static bool IsOpen(GameConfig config, RoleInfo role, DateTimeOffset? now = null) =>
        DailyLimitEntry(config, role, now ?? DateTimeOffset.UtcNow) is { State: StateIng };

    internal static long NextStartUnixMs(GameConfig config, DateTimeOffset now) => Snapshot(config, now).NextStartUnixMs;

    internal static string WindowText(GameConfig config) => Window(config) is { } window
        ? $"{window.Start:hh\\:mm}-{window.End:hh\\:mm}"
        : "";

    internal static int Layer(RoleInfo role, GameConfig config)
    {
        int limit = Math.Max(1, LayerCount(config));
        return role.Game.Counters.TryGetValue(LayerKey, out int layer) && layer >= 1 && layer <= limit
            ? layer : 1;
    }

    /// <summary>读取 CrossPushTowerFbConfig[layer]（1..3000）并确认结构有效。</summary>
    internal static bool TryLayer(GameConfig config, int layer, out JsonElement entry)
    {
        entry = default;
        if (layer <= 0 || config.Table("CrossPushTowerFbConfig").ValueKind != JsonValueKind.Object ||
            !config.Table("CrossPushTowerFbConfig").TryGetProperty(layer.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object)
            return false;
        entry = row;
        return true;
    }

    /// <summary>该层对应的副本编号 fbId（本地 1460 每 100 层循环 261501..261600）。</summary>
    internal static int FbIdForLayer(GameConfig config, int layer) =>
        TryLayer(config, layer, out JsonElement entry) ? IntConfig(entry, "fbId", 0) : 0;

    /// <summary>该层 BOSS 模板编号（CrossPushTowerFbConfig[layer].bossId，如 layer1=284001/layer2=284002）。</summary>
    internal static int BossIdForLayer(GameConfig config, int layer) =>
        TryLayer(config, layer, out JsonElement entry) ? IntConfig(entry, "bossId", 0) : 0;

    /// <summary>该层 BOSS 配置刷新坐标（posX/posY，本地 1460 为 29,18）。</summary>
    internal static (int X, int Y) BossPosition(GameConfig config, int layer) =>
        TryLayer(config, layer, out JsonElement entry)
            ? (IntConfig(entry, "posX", 0), IntConfig(entry, "posY", 0)) : (0, 0);

    /// <summary>该层通关奖励（CrossPushTowerFbConfig[layer].reward，本地 1460 每层货币 62×50）。</summary>
    internal static RewardInfo[] LayerRewards(GameConfig config, int layer)
    {
        if (!TryLayer(config, layer, out JsonElement entry) ||
            !entry.TryGetProperty("reward", out JsonElement rewards) || rewards.ValueKind != JsonValueKind.Array ||
            rewards.GetArrayLength() == 0)
            throw new GameplayException("镇魔塔层奖励配置无效。");
        return RewardHelper.Read(rewards);
    }

    /// <summary>
    /// 识别镇魔塔副本（InstanceConfig 261501..261600 type=39，scenes=[36900]，客户端 FbType.CrossTower=39）。
    /// 该副本 isPublic=1 为公共场景，按当前层生成单只 BOSS。
    /// </summary>
    internal static bool IsMap(GameConfig config, int instanceId, int sceneId)
    {
        if (instanceId <= 0 || sceneId <= 0 || config.Table("InstanceConfig").ValueKind != JsonValueKind.Object ||
            !config.Table("InstanceConfig").TryGetProperty(instanceId.ToString(CultureInfo.InvariantCulture), out JsonElement instance) ||
            instance.ValueKind != JsonValueKind.Object || IntConfig(instance, "type", 0) != FbTypeCrossTower ||
            !instance.TryGetProperty("scenes", out JsonElement scenes) || scenes.ValueKind != JsonValueKind.Array)
            return false;
        foreach (JsonElement item in scenes.EnumerateArray())
            if (item.TryGetInt32(out int id) && id == sceneId)
                return true;
        return false;
    }

    /// <summary>
    /// 进入镇魔塔的专用校验（对齐 CrossTowerEnterPanel.onGoBtn / CrossTowerCC.goNextLevel）：
    /// 系统 735 开放、活动窗口开启、1000 级/10 转门槛、目标 fbId 与角色当前层对应（防止跳层/回退层）。
    /// </summary>
    internal static void ValidateEntry(RoleInfo role, GameConfig config, SceneInfo map, int conditionIndex)
    {
        if (!IsMap(config, map.InstanceId, map.SceneId))
            throw new GameplayException("目标不是荡妖除魔镇魔塔副本。");
        if (!role.Game.OpenSystems.Contains(SystemId))
            throw new GameplayException("荡妖除魔活动尚未开放。");
        if (!IsOpen(config, role))
            throw new GameplayException("活动未开启。");
        int levelLimit = LevelLimit(config);
        int zsLimit = ZsLimit(config);
        int level = ExpHelper.DisplayLevel(role);
        int rebirth = checked(role.Game.RebirthLevel + role.Game.ExtraRebirthLevel);
        if (level < levelLimit || rebirth < zsLimit)
            throw new GameplayException($"等级达到{levelLimit}转生达到{zsLimit}可参与活动");
        int layer = Layer(role, config);
        if (!TryLayer(config, layer, out JsonElement entry))
            throw new GameplayException("当前层数配置不存在。");
        if (IntConfig(entry, "fbId", 0) != map.InstanceId)
            throw new GameplayException("目标层与当前所在层不匹配。");
        _ = conditionIndex;
    }

    /// <summary>
    /// 镇魔塔当前层 BOSS 刷新：按 CrossPushTowerFbConfig[layer].bossId 与 posX/posY 每层生成 1 只 BOSS，
    /// RespawnSeconds=0 不重生；目标点不可通行时取最近合法格。
    /// </summary>
    internal static IReadOnlyList<MonsterSpawn> Spawns(GameConfig config, int instanceId, int sceneId, int layer,
        SceneInfo map)
    {
        if (!IsMap(config, instanceId, sceneId) || !TryLayer(config, layer, out JsonElement entry))
            return Array.Empty<MonsterSpawn>();
        if (IntConfig(entry, "fbId", 0) != instanceId)
            return Array.Empty<MonsterSpawn>();
        int bossId = IntConfig(entry, "bossId", 0);
        if (bossId <= 0)
            return Array.Empty<MonsterSpawn>();
        int x = IntConfig(entry, "posX", 0);
        int y = IntConfig(entry, "posY", 0);
        if (!map.IsWalkable(x, y))
            (x, y) = DragonDungeonHelper.Nearest(map, x, y);
        return [new MonsterSpawn(bossId, x, y, 0)
        {
            Key = $"cross-tower:{layer}:{instanceId}:{bossId}",
            Source = "cross-tower-config",
            SourceKind = "cross-tower-config",
            Count = 1,
            RespawnSeconds = 0
        }];
    }

    /// <summary>推塔击杀结果：被击杀层、推进后的下一层与实际入包奖励（用于 S94/6 与日志）。</summary>
    internal sealed record CrossTowerKillResult(int Layer, int NextLayer, RewardInfo[] Rewards);

    /// <summary>
    /// 真实击杀镇魔塔当前层 BOSS 的候选内结算：校验目标为当前层配置 BOSS，
    /// 按 CrossPushTowerFbConfig[layer].reward 直接入包（本地每层货币 62×50），层数推进到下一层
    /// （上限 LayerCount=3000 封顶，不越过配置）；失败抛异常由击杀事务回滚。
    /// </summary>
    internal static CrossTowerKillResult? ApplyKill(RoleInfo candidate, GameConfig config, int instanceId, int sceneId,
        int monsterId)
    {
        if (!IsMap(config, instanceId, sceneId)) return null;
        int layer = Layer(candidate, config);
        if (!TryLayer(config, layer, out JsonElement entry)) return null;
        if (IntConfig(entry, "fbId", 0) != instanceId) return null;
        if (monsterId != IntConfig(entry, "bossId", 0)) return null;
        RewardInfo[] rewards = LayerRewards(config, layer);
        RewardHelper.Apply(candidate, config, rewards);
        int max = Math.Max(1, LayerCount(config));
        int next = layer < max ? layer + 1 : max;
        candidate.Game.Counters[LayerKey] = next;
        return new CrossTowerKillResult(layer, next, rewards);
    }

    internal static int SignFlag(RoleInfo role) =>
        role.Game.Counters.TryGetValue(SignKey, out int sign) && sign != 0 ? 1 : 0;

    /// <summary>UTC+8 业务日序号（yyyyMMdd）。</summary>
    internal static int CurrentDayInt(DateTimeOffset? now = null) =>
        int.Parse((now ?? ReliveSysFbHelper.Now()).ToOffset(TimeSpan.FromHours(8))
            .ToString("yyyyMMdd", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    /// <summary>已记录业务日且与当前 UTC+8 自然日不同：需要跨日清理上一场状态。</summary>
    internal static bool NeedsDailyReset(RoleInfo role, DateTimeOffset? now = null) =>
        role.Game.Counters.TryGetValue(DayKey, out int day) && day != 0 && day != CurrentDayInt(now);

    /// <summary>
    /// 跨日重置：首次记录 day；若已有不同业务日则清理上一场报名/层数/结算/领奖等 cross-tower:* 键。
    /// 无 day 的旧数据（r190-r192）只补写当天并保留当日已报名/层数，避免升级丢失。
    /// </summary>
    internal static void EnsureDay(RoleInfo role, DateTimeOffset? now = null)
    {
        int today = CurrentDayInt(now);
        if (role.Game.Counters.TryGetValue(DayKey, out int day) && day != 0)
        {
            if (day == today) return;
            foreach (string key in role.Game.Counters.Keys
                         .Where(name => name.StartsWith("cross-tower:", StringComparison.Ordinal) && name != DayKey)
                         .ToList())
                role.Game.Counters.Remove(key);
        }
        role.Game.Counters[DayKey] = today;
    }

    internal static bool IsEnded(RoleInfo role) =>
        role.Game.Counters.TryGetValue(EndedKey, out int ended) && ended != 0;

    internal static bool IsLateSign(RoleInfo role) =>
        role.Game.Counters.TryGetValue(LateSignKey, out int late) && late != 0;

    /// <summary>
    /// 当日活动是否已经结束：个人开服日已开放 735、未设置测试强制开关，且当前 UTC+8 时刻不早于
    /// CalendarActConfig[sysId=735].endTime（本地 12:20，活动窗口跨夜时不按当日结束处理）。
    /// </summary>
    internal static bool EndedByClock(RoleInfo role, GameConfig config, DateTimeOffset? now = null)
    {
        if (!role.Game.OpenSystems.Contains(SystemId)) return false;
        if (ForceOpen() is not null) return false;
        (TimeSpan Start, TimeSpan End)? window = Window(config);
        if (window is null || window.Value.End < window.Value.Start) return false;
        DateTimeOffset localNow = (now ?? ReliveSysFbHelper.Now()).ToOffset(TimeSpan.FromHours(8));
        DateTimeOffset dayStart = new(localNow.Year, localNow.Month, localNow.Day, 0, 0, 0, TimeSpan.FromHours(8));
        return localNow >= dayStart + window.Value.End;
    }

    /// <summary>只读判断：当前场次已到结束时刻、已报名且不是结束后才报名（late），但尚未写结束结算标记。</summary>
    internal static bool NeedsSettlement(RoleInfo role, GameConfig config, DateTimeOffset? now = null)
    {
        if (NeedsDailyReset(role, now)) return false;
        if (!EndedByClock(role, config, now)) return false;
        if (SignFlag(role) != 1 || IsLateSign(role)) return false;
        return !IsEnded(role);
    }

    /// <summary>
    /// 活动结束结算：UTC+8 业务日清理后，若已到窗口结束时刻且本场已报名（非结束后 late 报名）则置 ended=1，
    /// 使 S94/1 rankReward/layerRankReward 从 -1 变为 0（可领），并支持 C94/3 未上榜参与奖。
    /// 返回是否本次新写入结算标记。
    /// </summary>
    internal static bool Settle(RoleInfo role, GameConfig config, DateTimeOffset? now = null)
    {
        EnsureDay(role, now);
        if (!EndedByClock(role, config, now)) return false;
        if (SignFlag(role) != 1 || IsLateSign(role)) return false;
        if (IsEnded(role)) return false;
        role.Game.Counters[EndedKey] = 1;
        return true;
    }

    /// <summary>C94/1 rankReward：未报名/未结算为 -1；本场结束已报名未领为 0（可领参与奖）；已领为 1。</summary>
    internal static int RankRewardState(RoleInfo role) =>
        SignFlag(role) == 1 && !IsLateSign(role) && IsEnded(role)
            ? (role.Game.Counters.TryGetValue(RankRewardKey, out int claimed) && claimed != 0 ? 1 : 0)
            : -1;

    /// <summary>
    /// C94/1 layerRankReward（r200，对齐 CrossPushTowerBaseConfig.playDesc 第3条「区服奖励根据区服闯关的最高层数排名，
    /// 全服玩家皆可领取」与 CrossTowerCC.isCanGetCrossReward）：系统735开放、非跨日旧数据、活动窗口已结束、
    /// 本区服在当前业务日跨服区服排行上榜时：未领 0（可领）/已领 1；未结束、本服无人上榜、系统未开放或旧数据为 -1。
    /// 不要求本人已报名（全服玩家含未报名均可领），每角色每场一次。
    /// </summary>
    internal static int LayerRankRewardState(RoleInfo role, GameConfig config, IEnumerable<RoleInfo> roster,
        int serverId, string serverName, DateTimeOffset? now = null)
    {
        if (!role.Game.OpenSystems.Contains(SystemId)) return -1;
        if (NeedsDailyReset(role, now)) return -1;
        if (!EndedByClock(role, config, now)) return -1;
        int today = CurrentDayInt(now);
        if (ResolveServerRank(config, roster, serverId, serverName, today) is null) return -1;
        return role.Game.Counters.TryGetValue(LayerRankRewardKey, out int claimed) && claimed != 0 ? 1 : 0;
    }

    /// <summary>CrossPushTowerBaseConfig 中指定奖励数组转为 RewardInfo 列表（noRankRewards/highRollRewards/lowRollRewards）。</summary>
    internal static List<RewardInfo> BaseRewardList(GameConfig config, string name)
    {
        List<RewardInfo> rewards = [];
        if (!BaseConfig(config).TryGetProperty(name, out JsonElement list) || list.ValueKind != JsonValueKind.Array)
            return rewards;
        foreach (JsonElement item in list.EnumerateArray())
        {
            int type = IntConfig(item, "type", -1);
            int id = IntConfig(item, "id", 0);
            long count = LongConfig(item, "count", 0);
            if (type is not (0 or 1) || id <= 0 || count <= 0)
                throw new GameplayException("荡妖除魔奖励配置无效。");
            rewards.Add(new RewardInfo(type, id, count));
        }
        return rewards;
    }

    /// <summary>本服伤害排行条目：名次 1..RankCount（1..6），仅造成有效伤害(&gt;0)的已报名非 late 角色上榜。</summary>
    internal sealed record DamageRankEntry(long Aid, int Job, string Name, int Damage, int Layer, int Rank);

    /// <summary>C94/3 领取结果：Rank=0 表示未上榜领参与奖，Damage 为本场累计伤害，Rewards 为实际发放明细。</summary>
    internal sealed record RankClaimResult(int Rank, long Damage, List<RewardInfo> Rewards);

    /// <summary>CrossPushTowerRankConfig 档数（本地 1460 为 1..6 共 6 档）。</summary>
    internal static int RankCount(GameConfig config) =>
        config.Table("CrossPushTowerRankConfig").ValueKind == JsonValueKind.Object
            ? config.Table("CrossPushTowerRankConfig").EnumerateObject().Count()
            : 0;

    /// <summary>读取 CrossPushTowerRankConfig[rank].rewards 并校验为有效 RewardInfo 列表。</summary>
    internal static List<RewardInfo> RankedRewards(GameConfig config, int rank)
    {
        List<RewardInfo> rewards = [];
        if (rank <= 0 || config.Table("CrossPushTowerRankConfig").ValueKind != JsonValueKind.Object ||
            !config.Table("CrossPushTowerRankConfig").TryGetProperty(rank.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("rewards", out JsonElement list) ||
            list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0)
            throw new GameplayException("本服伤害排行奖励配置无效。");
        foreach (JsonElement item in list.EnumerateArray())
        {
            int type = IntConfig(item, "type", -1);
            int id = IntConfig(item, "id", 0);
            long count = LongConfig(item, "count", 0);
            if (type is not (0 or 1) || id <= 0 || count <= 0)
                throw new GameplayException("本服伤害排行奖励配置无效。");
            rewards.Add(new RewardInfo(type, id, count));
        }
        return rewards;
    }

    /// <summary>只读诊断：6 档本服伤害排行奖励摘要（index/mailId/rewards）。</summary>
    internal static List<object> RankSummaries(GameConfig config)
    {
        List<(int Index, object Row)> rows = [];
        if (config.Table("CrossPushTowerRankConfig").ValueKind != JsonValueKind.Object)
            return [];
        foreach (JsonProperty pair in config.Table("CrossPushTowerRankConfig").EnumerateObject())
        {
            if (!int.TryParse(pair.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) ||
                pair.Value.ValueKind != JsonValueKind.Object)
                continue;
            JsonElement row = pair.Value;
            List<object> rewards = [];
            if (row.TryGetProperty("rewards", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
                foreach (JsonElement item in list.EnumerateArray())
                    rewards.Add(new
                    {
                        type = IntConfig(item, "type", 0),
                        id = IntConfig(item, "id", 0),
                        count = LongConfig(item, "count", 0)
                    });
            rows.Add((index, new
            {
                index,
                mailId = IntConfig(row, "mailId", 0),
                rewards
            }));
        }
        rows.Sort((left, right) => left.Index.CompareTo(right.Index));
        return rows.Select(row => row.Row).ToList();
    }

    /// <summary>
    /// r199 本服伤害排行：筛选本场（day 相同、sign=1、非 late）且本场伤害 &gt;0 的已报名角色，
    /// 按伤害降序、层数降序、aid 升序排列，取前 RankCount(6) 名赋 1..6 名次；伤害 &lt;=0 或第 7 名及以后未上榜。
    /// </summary>
    internal static List<DamageRankEntry> DamageRank(GameConfig config, IEnumerable<RoleInfo> roster, int day)
    {
        int maxRank = RankCount(config);
        List<DamageRankEntry> entries = [];
        if (day == 0 || maxRank <= 0) return entries;
        foreach (RoleInfo item in roster)
        {
            Dictionary<string, int>? counters = item?.Game?.Counters;
            if (counters is null) continue;
            if (!counters.TryGetValue(DayKey, out int itemDay) || itemDay != day) continue;
            if (!counters.TryGetValue(SignKey, out int sign) || sign == 0) continue;
            if (counters.TryGetValue(LateSignKey, out int late) && late != 0) continue;
            if (!counters.TryGetValue(DamageKey, out int damage) || damage <= 0) continue;
            int layer = counters.TryGetValue(LayerKey, out int layerValue) && layerValue > 0 ? layerValue : 1;
            entries.Add(new DamageRankEntry(item!.ActorId, item.Job, item.Name ?? "", damage, layer, 0));
        }
        int rank = 0;
        return entries
            .OrderByDescending(entry => entry.Damage)
            .ThenByDescending(entry => entry.Layer)
            .ThenBy(entry => entry.Aid)
            .Take(maxRank)
            .Select(entry => entry with { Rank = ++rank })
            .ToList();
    }

    /// <summary>镇魔塔 BOSS 刷新标识：CrossTowerHelper.Spawns 生成（Key cross-tower:*、Source cross-tower-config）。</summary>
    internal static bool IsBossSpawn(MonsterSpawn spawn) =>
        spawn is not null && spawn.MonsterId > 0 &&
        spawn.Key.StartsWith("cross-tower:", StringComparison.Ordinal) &&
        string.Equals(spawn.Source, "cross-tower-config", StringComparison.Ordinal);

    /// <summary>r199 伤害累计资格：目标为镇魔塔 BOSS，系统735开放、非跨日旧数据、已报名且非 late。</summary>
    internal static bool CanRecordDamage(RoleInfo role, MonsterSpawn spawn)
    {
        if (!IsBossSpawn(spawn)) return false;
        if (!role.Game.OpenSystems.Contains(SystemId)) return false;
        if (NeedsDailyReset(role)) return false;
        return SignFlag(role) == 1 && !IsLateSign(role);
    }

    /// <summary>
    /// r199 累计本场对镇魔塔 BOSS 的实际扣血伤害（仅已报名非 late 角色、仅 BOSS 刷新、伤害向下取整，
    /// 饱和到 int.MaxValue 避免溢出）；返回本次实际累加的整数值，失败或不符合条件返回 0。
    /// </summary>
    internal static int RecordDamage(RoleInfo role, MonsterSpawn spawn, decimal damage, DateTimeOffset? now = null)
    {
        if (damage <= 0 || !role.Game.OpenSystems.Contains(SystemId)) return 0;
        if (!IsBossSpawn(spawn)) return 0;
        EnsureDay(role, now);
        if (SignFlag(role) != 1 || IsLateSign(role)) return 0;
        int add = damage >= int.MaxValue ? int.MaxValue : decimal.ToInt32(decimal.Floor(damage));
        if (add <= 0) return 0;
        int before = role.Game.Counters.GetValueOrDefault(DamageKey);
        int after = before > int.MaxValue - add ? int.MaxValue : before + add;
        int applied = after - before;
        if (applied <= 0) return 0;
        role.Game.Counters[DamageKey] = after;
        return applied;
    }

    /// <summary>
    /// C94/3 本服伤害排行领奖（r199）：仅本场结束且结束前已报名（ended=1、非 late）的玩家可领一次；
    /// 按本服已报名角色本场对镇魔塔 BOSS 的伤害排行，1..6 名发放 CrossPushTowerRankConfig[rank].rewards
    /// （62×500/450/400/350/300/300 + 270389/270390/270391/270392/270367×1 + 33×500000/450000/400000/350000/300000/300000），
    /// 伤害&lt;=0 或第 7 名及以后未上榜发放 CrossPushTowerBaseConfig.noRankRewards；
    /// 领取后 rankReward=1（S94/1）。失败抛 GameplayException 由事务回滚。
    /// </summary>
    internal static RankClaimResult ClaimRankReward(RoleInfo role, GameConfig config,
        IReadOnlyList<RoleInfo> roster, List<RewardInfo> applied, DateTimeOffset? now = null)
    {
        applied.Clear();
        EnsureDay(role, now);
        if (!role.Game.OpenSystems.Contains(SystemId))
            throw new GameplayException("荡妖除魔活动尚未开放。");
        if (SignFlag(role) != 1)
            throw new GameplayException("您尚未报名本次荡妖除魔活动。");
        Settle(role, config, now);
        if (IsLateSign(role))
            throw new GameplayException("本次报名参与下一场荡妖除魔，暂无可领取的排行奖励。");
        if (!IsEnded(role))
            throw new GameplayException("活动尚未结束，无法领取排行奖励。");
        if (role.Game.Counters.TryGetValue(RankRewardKey, out int claimed) && claimed != 0)
            throw new GameplayException("本服排行奖励已领取。");
        int day = role.Game.Counters.GetValueOrDefault(DayKey);
        List<DamageRankEntry> ranking = DamageRank(config, roster, day);
        DamageRankEntry? entry = ranking.FirstOrDefault(item => item.Aid == role.ActorId);
        int rank = entry?.Rank ?? 0;
        long damage = entry?.Damage ?? role.Game.Counters.GetValueOrDefault(DamageKey);
        List<RewardInfo> rewards = rank > 0
            ? RankedRewards(config, rank)
            : BaseRewardList(config, "noRankRewards");
        RewardHelper.Apply(role, config, rewards);
        applied.AddRange(rewards);
        role.Game.Counters[RankRewardKey] = 1;
        return new RankClaimResult(rank, damage, applied);
    }

    /// <summary>区服排行条目（S94/2 serverRank 项）：rank=1、layer=区服最高层数、legendaryUid/legendaryName=本服传说玩家。</summary>
    internal sealed record ServerRankEntry(int ServerId, string ServerName, int Rank, int Layer, long LegendaryUid,
        string LegendaryName);

    /// <summary>C94/4 区服排行奖励领取结果：Rank 名次、Layer 区服最高层数、Rewards 实际发放明细。</summary>
    internal sealed record ServerRankClaimResult(int Rank, int Layer, List<RewardInfo> Rewards);

    /// <summary>CrossPushTowerLayerRankConfig 档数（本地 1460 为 1..4 共 4 档）。</summary>
    internal static int LayerRankCount(GameConfig config) =>
        config.Table("CrossPushTowerLayerRankConfig").ValueKind == JsonValueKind.Object
            ? config.Table("CrossPushTowerLayerRankConfig").EnumerateObject().Count()
            : 0;

    /// <summary>读取 CrossPushTowerLayerRankConfig[rank].rewards 并校验为有效 RewardInfo 列表。</summary>
    internal static List<RewardInfo> LayerRankRewards(GameConfig config, int rank)
    {
        List<RewardInfo> rewards = [];
        if (rank <= 0 || config.Table("CrossPushTowerLayerRankConfig").ValueKind != JsonValueKind.Object ||
            !config.Table("CrossPushTowerLayerRankConfig").TryGetProperty(rank.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("rewards", out JsonElement list) ||
            list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0)
            throw new GameplayException("区服排行奖励配置无效。");
        foreach (JsonElement item in list.EnumerateArray())
        {
            int type = IntConfig(item, "type", -1);
            int id = IntConfig(item, "id", 0);
            long count = LongConfig(item, "count", 0);
            if (type is not (0 or 1) || id <= 0 || count <= 0)
                throw new GameplayException("区服排行奖励配置无效。");
            rewards.Add(new RewardInfo(type, id, count));
        }
        return rewards;
    }

    /// <summary>只读诊断：CrossPushTowerLayerRankConfig 4 档区服排行奖励摘要（index/title/rewards）。</summary>
    internal static List<object> LayerRankSummaries(GameConfig config)
    {
        List<(int Index, object Row)> rows = [];
        if (config.Table("CrossPushTowerLayerRankConfig").ValueKind != JsonValueKind.Object)
            return [];
        foreach (JsonProperty pair in config.Table("CrossPushTowerLayerRankConfig").EnumerateObject())
        {
            if (!int.TryParse(pair.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) ||
                pair.Value.ValueKind != JsonValueKind.Object)
                continue;
            JsonElement row = pair.Value;
            List<object> rewards = [];
            if (row.TryGetProperty("rewards", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
                foreach (JsonElement item in list.EnumerateArray())
                    rewards.Add(new
                    {
                        type = IntConfig(item, "type", 0),
                        id = IntConfig(item, "id", 0),
                        count = LongConfig(item, "count", 0)
                    });
            rows.Add((index, new
            {
                index,
                title = row.TryGetProperty("title", out JsonElement title) && title.ValueKind == JsonValueKind.String
                    ? title.GetString() : null,
                rewards
            }));
        }
        rows.Sort((left, right) => left.Index.CompareTo(right.Index));
        return rows.Select(row => row.Row).ToList();
    }

    /// <summary>
    /// r200 跨服区服排行（本地单服近似）：对齐 CrossPushTowerBaseConfig.playDesc 第3条「区服奖励根据区服闯关的
    /// 最高层数排名，全服玩家皆可领取」。筛选当前业务日 day 相同、已报名(sign=1)、非 late 的角色，
    /// 取最高层数（default 1）为本服区服层数；同层者按本场伤害 cross-tower:dmg 降序、aid 升序取本服传说玩家
    /// （legendaryUid/legendaryName，同时供 S94/1 legendaryUid 与 S94/2 项使用）。
    /// 本地 1460 仅本服一个区服且无跨服数据源：上榜时以本服作为唯一区服项 rank=1（CrossPushTowerLayerRankConfig 1 档），
    /// 不伪造其他区服；本服当日无人报名时返回 null（S94/2 空列表、区服奖励不可领）。
    /// </summary>
    internal static ServerRankEntry? ResolveServerRank(GameConfig config, IEnumerable<RoleInfo> roster,
        int serverId, string serverName, int day)
    {
        if (day == 0) return null;
        RoleInfo? best = null;
        int bestLayer = 0, bestDamage = 0;
        foreach (RoleInfo item in roster)
        {
            Dictionary<string, int>? counters = item?.Game?.Counters;
            if (counters is null) continue;
            if (!counters.TryGetValue(DayKey, out int itemDay) || itemDay != day) continue;
            if (!counters.TryGetValue(SignKey, out int sign) || sign == 0) continue;
            if (counters.TryGetValue(LateSignKey, out int late) && late != 0) continue;
            int layer = counters.TryGetValue(LayerKey, out int layerValue) && layerValue > 0 ? layerValue : 1;
            int damage = counters.TryGetValue(DamageKey, out int hurt) && hurt > 0 ? hurt : 0;
            bool better = best is null || layer > bestLayer ||
                          (layer == bestLayer && damage > bestDamage) ||
                          (layer == bestLayer && damage == bestDamage && item!.ActorId < best.ActorId);
            if (!better) continue;
            best = item;
            bestLayer = layer;
            bestDamage = damage;
        }
        if (best is null) return null;
        return new ServerRankEntry(serverId, serverName ?? "", 1, bestLayer, best.ActorId, best.Name ?? "");
    }

    /// <summary>构造 S94/2 跨服区服排行响应：上榜时 1 项本服排行（rank=1），否则空列表。</summary>
    internal static PushTowerSrvRankingResponse ServerRanking(GameConfig config, IEnumerable<RoleInfo> roster,
        int serverId, string serverName, int day)
    {
        PushTowerSrvRankingResponse packet = new();
        ServerRankEntry? entry = ResolveServerRank(config, roster, serverId, serverName, day);
        if (entry is null) return packet;
        packet.ServerRank.Add(new PushTowerRank
        {
            ServerId = entry.ServerId,
            ServerName = entry.ServerName,
            Rank = entry.Rank,
            Layer = entry.Layer,
            LegendaryUid = entry.LegendaryUid,
            LegendaryName = entry.LegendaryName
        });
        return packet;
    }

    /// <summary>
    /// C94/4 区服排行奖励领取（r200）：对齐 CrossPushTowerBaseConfig.playDesc 第3条、CrossPushTowerLayerRankConfig
    /// 4 档与 483450 CrossTowerCC.isCanGetCrossReward/sendMyServerReward、289566 CrossTowerAllServerRankPanel、
    /// 662322 CrossTowerAllServerRankItem.onBtnSelf：系统735开放、活动窗口已结束(EndedByClock)、本服上榜可领，
    /// 全服玩家（含未报名）每角色一次发放 CrossPushTowerLayerRankConfig[1].rewards
    /// （270294×1 + 货币62×200 + 货币33×188888；rank1 为本地单服唯一区服项）；领取后 layer-rank-reward=1 并重发 S94/1。
    /// 未结束/系统未开放/本服无人上榜/重复领取抛 GameplayException 由事务回滚，无副作用。
    /// </summary>
    internal static ServerRankClaimResult ClaimServerRankReward(RoleInfo role, GameConfig config,
        IReadOnlyList<RoleInfo> roster, int serverId, string serverName, List<RewardInfo> applied,
        DateTimeOffset? now = null)
    {
        applied.Clear();
        if (!role.Game.OpenSystems.Contains(SystemId))
            throw new GameplayException("荡妖除魔活动尚未开放。");
        EnsureDay(role, now);
        if (!EndedByClock(role, config, now))
            throw new GameplayException("荡妖除魔活动尚未结束，无法领取区服排行奖励。");
        if (role.Game.Counters.TryGetValue(LayerRankRewardKey, out int claimed) && claimed != 0)
            throw new GameplayException("区服排行奖励已领取。");
        int today = CurrentDayInt(now);
        ServerRankEntry entry = ResolveServerRank(config, roster, serverId, serverName, today)
            ?? throw new GameplayException("本服本场未参与荡妖除魔区服排行，无法领取区服排行奖励。");
        List<RewardInfo> rewards = LayerRankRewards(config, entry.Rank);
        RewardHelper.Apply(role, config, rewards);
        applied.AddRange(rewards);
        role.Game.Counters[LayerRankRewardKey] = 1;
        return new ServerRankClaimResult(entry.Rank, entry.Layer, applied);
    }

    /// <summary>C94/10 天眷之人掷点参与者（r198）：aid/job/点数/名称/当前层/伤害与已领标记。</summary>
    internal sealed record RollEntry(long Aid, int Job, int DicePoint, string Name, int Layer, int Damage,
        bool HighClaimed, bool LowClaimed);

    /// <summary>本场天眷结算结果：最高点与最低点（仅一名参与者时两者为同一人）。</summary>
    internal sealed record RollResult(RollEntry? High, RollEntry? Low);

    /// <summary>C94/10 领取结果：本次是否新领最高点/最低点与发放的奖励。</summary>
    internal sealed record RollClaimResult(bool HighClaimedNow, bool LowClaimedNow, List<RewardInfo> Rewards);

    internal static RollResult EmptyRoll() => new(null, null);

    /// <summary>
    /// 按当日场次计算天眷之人：筛选 cross-tower:day=day、已报名(sign=1)、非 late、已投点(1..6)的角色；
    /// 最高点=点数降序（平点取伤害高者：r199 接入 cross-tower:dmg，仍相同按层数降序，再按 aid 升序稳定排序）；
    /// 最低点从其余参与者中点数升序取（同样平点取伤害/层数高者），避免两人同点时最高/最低落在同一人。
    /// </summary>
    internal static RollResult ComputeRoll(IEnumerable<RoleInfo> roster, int day)
    {
        if (day == 0) return EmptyRoll();
        List<RollEntry> entries = [];
        foreach (RoleInfo item in roster)
        {
            Dictionary<string, int>? counters = item?.Game?.Counters;
            if (counters is null) continue;
            if (!counters.TryGetValue(DayKey, out int itemDay) || itemDay != day) continue;
            if (!counters.TryGetValue(SignKey, out int sign) || sign == 0) continue;
            if (counters.TryGetValue(LateSignKey, out int late) && late != 0) continue;
            if (!counters.TryGetValue(DiceKey, out int dice) || dice is < 1 or > 6) continue;
            int layer = counters.TryGetValue(LayerKey, out int layerValue) && layerValue > 0 ? layerValue : 1;
            int damage = counters.TryGetValue(DamageKey, out int hurt) && hurt > 0 ? hurt : 0;
            entries.Add(new RollEntry(item!.ActorId, item.Job, dice, item.Name ?? "", layer, damage,
                counters.TryGetValue(RollHighKey, out int high) && high != 0,
                counters.TryGetValue(RollLowKey, out int low) && low != 0));
        }
        if (entries.Count == 0) return EmptyRoll();
        RollEntry highEntry = entries
            .OrderByDescending(entry => entry.DicePoint)
            .ThenByDescending(entry => entry.Damage)
            .ThenByDescending(entry => entry.Layer)
            .ThenBy(entry => entry.Aid).First();
        RollEntry lowEntry = entries.Where(entry => entry.Aid != highEntry.Aid)
            .OrderBy(entry => entry.DicePoint)
            .ThenByDescending(entry => entry.Damage)
            .ThenByDescending(entry => entry.Layer)
            .ThenBy(entry => entry.Aid)
            .FirstOrDefault() ?? highEntry;
        return new RollResult(highEntry, lowEntry);
    }

    /// <summary>
    /// C94/10 天眷之人领奖（r198）：对齐 CrossTowerRollPanel/RollItem.onGetReward/postRollRP 与
    /// CrossPushTowerBaseConfig.playDesc 第 5 条：仅本场结束(ended=1)、结束前已报名非 late 且为最高点/最低点的玩家可领；
    /// 客户端请求无参数，一次发放该角色有资格且未领的全部掷点奖励（highRollRewards/lowRollRewards），
    /// 写入 cross-tower:roll-high / roll-low 后 S94/1 的 highRollInfo/lowRollInfo.isGet=1；重复/非天眷拒绝无副作用。
    /// </summary>
    internal static RollClaimResult ClaimRollReward(RoleInfo role, GameConfig config,
        IReadOnlyList<RoleInfo> roster, List<RewardInfo> applied, DateTimeOffset? now = null)
    {
        applied.Clear();
        if (!role.Game.OpenSystems.Contains(SystemId))
            throw new GameplayException("荡妖除魔活动尚未开放。");
        EnsureDay(role, now);
        Settle(role, config, now);
        if (SignFlag(role) != 1)
            throw new GameplayException("您尚未报名本次荡妖除魔活动。");
        if (IsLateSign(role))
            throw new GameplayException("本次报名参与下一场荡妖除魔，暂无可领取的掷点奖励。");
        if (!IsEnded(role))
            throw new GameplayException("活动尚未结束，无法领取天眷之人奖励。");
        RollResult roll = ComputeRoll(roster, role.Game.Counters.GetValueOrDefault(DayKey));
        bool isHigh = roll.High is not null && roll.High.Aid == role.ActorId;
        bool isLow = roll.Low is not null && roll.Low.Aid == role.ActorId;
        if (!isHigh && !isLow)
            throw new GameplayException("您不是本场天眷之人，无法领取掷点奖励。");
        bool highClaimed = role.Game.Counters.GetValueOrDefault(RollHighKey) != 0;
        bool lowClaimed = role.Game.Counters.GetValueOrDefault(RollLowKey) != 0;
        bool claimHigh = isHigh && !highClaimed;
        bool claimLow = isLow && !lowClaimed;
        if (!claimHigh && !claimLow)
            throw new GameplayException("天眷之人掷点奖励已领取。");
        List<RewardInfo> rewards = [];
        if (claimHigh)
        {
            rewards.AddRange(BaseRewardList(config, "highRollRewards"));
            role.Game.Counters[RollHighKey] = 1;
        }
        if (claimLow)
        {
            rewards.AddRange(BaseRewardList(config, "lowRollRewards"));
            role.Game.Counters[RollLowKey] = 1;
        }
        RewardHelper.Apply(role, config, rewards);
        applied.AddRange(rewards);
        return new RollClaimResult(claimHigh, claimLow, applied);
    }

    /// <summary>跨日或活动结束结算所需提交判断：C94/1 查询/每秒推进前使用。</summary>
    internal static bool NeedsDayOrSettlement(RoleInfo role, GameConfig config, DateTimeOffset? now = null) =>
        NeedsDailyReset(role, now) || NeedsSettlement(role, config, now);

    /// <summary>校验并持久化报名事实：系统 735 已开放、等级与转生达到 CrossPushTowerBaseConfig 门槛；已报名幂等。</summary>
    /// <remarks>跨日先清理上一场状态；活动窗口结束之后报名视为参与下一场（late=1），不得领取本场排行奖励。</remarks>
    internal static void SignUp(RoleInfo role, GameConfig config)
    {
        if (!role.Game.OpenSystems.Contains(SystemId))
            throw new GameplayException("荡妖除魔活动尚未开放。");
        EnsureDay(role);
        int levelLimit = LevelLimit(config);
        int zsLimit = ZsLimit(config);
        int level = ExpHelper.DisplayLevel(role);
        int rebirth = checked(role.Game.RebirthLevel + role.Game.ExtraRebirthLevel);
        if (level < levelLimit || rebirth < zsLimit)
            throw new GameplayException($"等级达到{levelLimit}转生达到{zsLimit}可参与活动");
        if (SignFlag(role) == 1)
            return;
        role.Game.Counters[SignKey] = 1;
        if (!role.Game.Counters.ContainsKey(DiceKey))
            role.Game.Counters[DiceKey] = RollDice();
        if (EndedByClock(role, config))
            role.Game.Counters[LateSignKey] = 1;
        else
            role.Game.Counters.Remove(LateSignKey);
    }

    /// <summary>r198 天眷之人掷点：报名时投掷 1..6 点（无客户端上报协议，服务端一次投点并持久化到 cross-tower:dice）。</summary>
    internal static int RollDice() => Random.Shared.Next(1, 7);

    /// <summary>CrossPushTowerBoxConfig 宝箱档数（本地 1460 为 1..7 共 7 档）。</summary>
    internal static int BoxCount(GameConfig config) =>
        config.Table("CrossPushTowerBoxConfig").ValueKind == JsonValueKind.Object
            ? config.Table("CrossPushTowerBoxConfig").EnumerateObject().Count()
            : 0;

    /// <summary>CrossPushTowerBaseConfig.boxOneKeyOpenDay（本地 1460=3）：一键开箱在个人开服第 3 天起可用。</summary>
    internal static int BoxOneKeyOpenDay(GameConfig config) =>
        IntConfig(BaseConfig(config), "boxOneKeyOpenDay", 0);

    /// <summary>读取 CrossPushTowerBoxConfig[index] 并确认 cost/reward 结构有效。</summary>
    internal static bool TryBox(GameConfig config, int index, out JsonElement box)
    {
        box = default;
        if (index <= 0 || config.Table("CrossPushTowerBoxConfig").ValueKind != JsonValueKind.Object ||
            !config.Table("CrossPushTowerBoxConfig").TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object)
            return false;
        if (!row.TryGetProperty("cost", out JsonElement cost) || cost.ValueKind != JsonValueKind.Object)
            return false;
        if (!row.TryGetProperty("reward", out JsonElement reward) || reward.ValueKind != JsonValueKind.Array ||
            reward.GetArrayLength() == 0)
            return false;
        box = row;
        return true;
    }

    internal static string BoxName(JsonElement box) =>
        box.TryGetProperty("name", out JsonElement name) && name.ValueKind == JsonValueKind.String
            ? name.GetString() ?? "" : "";

    /// <summary>一键开启资格：对齐 CrossTowerTreasureBoxPanel：箱号 &lt;= 5；boxOneKeyOpenDay &lt;= 0 或开服日 &gt;= 该值（3）。</summary>
    internal static bool CanOneKeyOpen(RoleInfo role, GameConfig config, int index)
    {
        int openDay = BoxOneKeyOpenDay(config);
        return index <= BoxOneKeyMaxIndex && (openDay <= 0 || role.PersonalOpenDay >= openDay);
    }

    /// <summary>箱价：CrossPushTowerBoxConfig[index].cost（type=0 货币 62..68 魔兵..魔祖钥匙，每开 1 次消耗 count 个）。</summary>
    internal static RewardInfo BoxCost(JsonElement box)
    {
        JsonElement cost = box.GetProperty("cost");
        int type = IntConfig(cost, "type", -1);
        int id = IntConfig(cost, "id", 0);
        long count = LongConfig(cost, "count", 0);
        if (type is not (0 or 1) || id <= 0 || count <= 0)
            throw new GameplayException("屠魔宝箱消耗配置无效。");
        return new RewardInfo(type, id, count);
    }

    /// <summary>箱内固定奖励：CrossPushTowerBoxConfig[index].reward 每项乘以开启次数 count（本地无 dropId 掉落表，不追加随机掉落）。</summary>
    internal static List<RewardInfo> BoxRewards(JsonElement box, int count)
    {
        List<RewardInfo> rewards = [];
        foreach (JsonElement item in box.GetProperty("reward").EnumerateArray())
        {
            int type = IntConfig(item, "type", -1);
            int id = IntConfig(item, "id", 0);
            long baseCount = LongConfig(item, "count", 0);
            if (type is not (0 or 1) || id <= 0 || baseCount <= 0)
                throw new GameplayException("屠魔宝箱奖励配置无效。");
            rewards.Add(new RewardInfo(type, id, checked(baseCount * count)));
        }
        return rewards;
    }

    /// <summary>
    /// C94/7 屠魔宝箱开箱：校验系统 735 开放、箱号 1..7、数量 1..200、param 0..9；
    /// 非单开（count!=1 或 param!=0）时必须满足一键条件（箱号&lt;=5、个人开服日&gt;=boxOneKeyOpenDay(3)）、
    /// 单包 count&lt;=20 且 param&gt;0 的包必须是满 20 个（客户端 sendBatchOpen 倒序按每包 20 拆分）。
    /// 按 cost 扣货币并 Apply 固定 reward×count；rewards 输出供 S94/8 回显，失败抛 GameplayException 由事务回滚。
    /// </summary>
    internal static void OpenBox(RoleInfo role, GameConfig config, int index, int count, int param, List<RewardInfo> rewards)
    {
        rewards.Clear();
        if (!role.Game.OpenSystems.Contains(SystemId))
            throw new GameplayException("荡妖除魔活动尚未开放。");
        EnsureDay(role);
        if (!TryBox(config, index, out JsonElement box))
            throw new GameplayException("屠魔宝箱配置不存在。");
        if (count <= 0 || count > BoxBatchOpenLimit)
            throw new GameplayException("宝箱开启数量无效。");
        if (param < 0 || param > BoxBatchMaxParam)
            throw new GameplayException("宝箱开启参数无效。");
        bool batch = count != 1 || param != 0;
        if (batch)
        {
            if (!CanOneKeyOpen(role, config, index))
                throw new GameplayException(index > BoxOneKeyMaxIndex
                    ? "该宝箱不支持一键开启。" : "一键开启功能尚未开放。");
            if (count > BoxBatchPacketSize)
                throw new GameplayException("单次开箱数量超过上限。");
            if (param > 0 && count != BoxBatchPacketSize)
                throw new GameplayException("宝箱开启参数无效。");
        }
        RewardInfo cost = BoxCost(box);
        RewardHelper.Consume(role, config, [new RewardInfo(cost.Type, cost.Id, checked(cost.Count * count))]);
        rewards.AddRange(BoxRewards(box, count));
        RewardHelper.Apply(role, config, rewards);
    }

    /// <summary>只读诊断：7 档宝箱配置摘要（index/name/level/cost/rewards/oneKey 资格）。</summary>
    internal static List<object> BoxSummaries(GameConfig config)
    {
        List<(int Index, object Item)> rows = [];
        if (config.Table("CrossPushTowerBoxConfig").ValueKind != JsonValueKind.Object)
            return [];
        foreach (JsonProperty pair in config.Table("CrossPushTowerBoxConfig").EnumerateObject())
        {
            if (!int.TryParse(pair.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) ||
                pair.Value.ValueKind != JsonValueKind.Object)
                continue;
            JsonElement box = pair.Value;
            JsonElement cost = box.TryGetProperty("cost", out JsonElement costNode) ? costNode : default;
            List<object> rewards = [];
            if (box.TryGetProperty("reward", out JsonElement reward) && reward.ValueKind == JsonValueKind.Array)
                foreach (JsonElement item in reward.EnumerateArray())
                    rewards.Add(new
                    {
                        type = IntConfig(item, "type", 0),
                        id = IntConfig(item, "id", 0),
                        count = LongConfig(item, "count", 0)
                    });
            rows.Add((index, new
            {
                index,
                name = box.TryGetProperty("name", out JsonElement boxName) && boxName.ValueKind == JsonValueKind.String
                    ? boxName.GetString() : null,
                level = IntConfig(box, "level", 0),
                cost = new
                {
                    type = IntConfig(cost, "type", -1),
                    id = IntConfig(cost, "id", 0),
                    count = LongConfig(cost, "count", 0)
                },
                rewards,
                oneKey = index <= BoxOneKeyMaxIndex
            }));
        }
        rows.Sort((left, right) => left.Index.CompareTo(right.Index));
        return rows.Select(row => row.Item).ToList();
    }

    private static PushTowerRoll DefaultRoll() => new()
    {
        Aid = 0,
        Job = 100,
        DicePoint = 0,
        Name = "",
        IsGet = 0
    };

    private static PushTowerRoll ToProtoRoll(RollEntry entry, bool high) => new()
    {
        Aid = entry.Aid,
        Job = entry.Job,
        DicePoint = entry.DicePoint,
        Name = entry.Name,
        IsGet = (high ? entry.HighClaimed : entry.LowClaimed) ? 1 : 0
    };

    /// <summary>
    /// S94/1 玩家信息：真实层/报名；活动结束后已报名且已结算（ended=1、非 late）时
    /// rankReward 0=可领本服伤害排行/参与奖/1=已领；r200：layerRankReward 由 Handler 按 roster 计算
    /// （系统735开放、活动结束且本服上榜：未领 0/已领 1，全服玩家含未报名均可领；否则 -1），
    /// legendaryUid 为当前业务日本服区服排行传说玩家（最高层→伤害高→aid 小；无榜为 0）；
    /// r198：本场已结束(IsEnded)时按 ComputeRoll 结果下发 highRollInfo/lowRollInfo（否则 DefaultRoll 占位，避免客户端空引用）。
    /// </summary>
    internal static PushTowerRoleInfoResponse PlayerInfo(RoleInfo role, GameConfig config, RollResult? roll,
        long legendaryUid, int layerRankReward) => new()
    {
        Layer = Layer(role, config),
        SignFlag = SignFlag(role),
        LayerRankReward = layerRankReward,
        RankReward = RankRewardState(role),
        LegendaryUid = legendaryUid,
        HighRollInfo = roll?.High is { } high ? ToProtoRoll(high, true) : DefaultRoll(),
        LowRollInfo = roll?.Low is { } low ? ToProtoRoll(low, false) : DefaultRoll()
    };

    /// <summary>只读诊断：配置摘要、活动窗口、协议契约与未实现范围。</summary>
    internal static object Status(GameConfig config)
    {
        JsonElement baseConfig = BaseConfig(config);
        JsonElement daily = config.Table("DailyLimitActivityConfig").TryGetProperty(DailyLimitId.ToString(CultureInfo.InvariantCulture), out JsonElement dailyRow)
            ? dailyRow : default;
        List<object> layers = [];
        if (config.Table("CrossPushTowerFbConfig").TryGetProperty("1", out JsonElement firstLayer) && firstLayer.ValueKind == JsonValueKind.Object)
        {
            layers.Add(new
            {
                layer = 1,
                fbId = IntConfig(firstLayer, "fbId", 0),
                sceneId = IntConfig(firstLayer, "sceneId", 0),
                bossId = IntConfig(firstLayer, "bossId", 0),
                posX = IntConfig(firstLayer, "posX", 0),
                posY = IntConfig(firstLayer, "posY", 0)
            });
        }
        int calendarActId = IntConfig(baseConfig, "calendarActId", 0);
        int windowActId = 0;
        if (config.Table("CalendarActConfig").ValueKind == JsonValueKind.Object)
            foreach (JsonProperty pair in config.Table("CalendarActConfig").EnumerateObject())
                if (pair.Value.ValueKind == JsonValueKind.Object && IntConfig(pair.Value, "sysId", 0) == SystemId &&
                    int.TryParse(pair.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id))
                    windowActId = id;
        return new
        {
            systemId = SystemId,
            packageId = "PackageID.CrossTower",
            packageValue = PackageId,
            dailyLimitId = DailyLimitId,
            implemented = true,
            protocols = new
            {
                c2s = new[] { 1, 2, 3, 4, 5, 7, 10 },
                s2c = new[] { 1, 2, 6, 8, 9 },
                implementedC2s = new[] { 1, 2, 3, 4, 5, 7, 10 },
                rejectedC2s = Array.Empty<int>(),
                notImplementedC2s = Array.Empty<int>(),
                implementedS2c = new[] { 1, 2, 6, 8, 9 },
                notImplementedS2c = Array.Empty<int>(),
                note = "主包 483450 CrossTowerCC：C94/1 查询玩家信息→S94/1；C94/2 查询跨服区服排行→S94/2（r200：本地单服以本服为唯一区服项 rank=1，layer=本服当日已报名非 late 角色最高层数，legendaryUid/legendaryName=同层伤害高者/aid 小者；本服当日无人报名时为空列表）；C94/3 本服伤害排行领奖（r199：已报名角色对镇魔塔 BOSS 实际扣血累计 cross-tower:dmg，按伤害降序 1..6 名发 CrossPushTowerRankConfig 对应档，伤害<=0 或第 7 名及以后发 noRankRewards）；C94/4 区服排行奖励领取（r200：活动结束且本服上榜时发放 CrossPushTowerLayerRankConfig[1].rewards 270294×1+货币62×200+33×188888，全服玩家含未报名每角色一次，重复/未结束/本服未上榜拒绝）；C94/5 报名（并投掷 1..6 点持久化 cross-tower:dice）；C94/7 屠魔宝箱开箱→S94/8；C94/10 天眷之人掷点领奖（本场结束已报名角色中最高点/最低点，发 highRollRewards/lowRollRewards 并置 isGet=1，r198；同点按伤害高者优先 r199）；S94/1 highRollInfo/lowRollInfo 下发本场天眷信息、legendaryUid 下发本服传说玩家（r200）；S94/6 推塔当前层 BOSS 击杀奖励（nextLayer/rewards，客户端 postBossKillReward 延时 nextLayerDelay 秒后 goNextLevel 进入下一层 fbId）；S94/9 活动结束提示（postClose：layerRankReward=0、CrossTowerCloseTipWin 倒计时 closeDelay=10 后退出副本并重查；1s 后 delayGainItemTap allServerRankJump）。"
            },
            config = new
            {
                openSystem = new
                {
                    id = SystemId,
                    funName = config.Table("OpenSystemConfig").TryGetProperty(SystemId.ToString(CultureInfo.InvariantCulture), out JsonElement os) && os.ValueKind == JsonValueKind.Object
                        ? (os.TryGetProperty("funName", out JsonElement name) ? name.GetString() : null) : null,
                    openlevel = config.Table("OpenSystemConfig").TryGetProperty(SystemId.ToString(CultureInfo.InvariantCulture), out JsonElement os2) && os2.ValueKind == JsonValueKind.Object
                        ? IntConfig(os2, "openlevel", 0) : 0,
                    openday = config.Table("OpenSystemConfig").TryGetProperty(SystemId.ToString(CultureInfo.InvariantCulture), out JsonElement os3) && os3.ValueKind == JsonValueKind.Object
                        ? IntConfig(os3, "openday", 0) : 0
                },
                dailyLimit = daily.ValueKind == JsonValueKind.Object ? new
                {
                    id = DailyLimitId,
                    name = daily.TryGetProperty("name", out JsonElement dn) ? dn.GetString() : null,
                    sysId = IntConfig(daily, "sysId", 0),
                    timeText = daily.TryGetProperty("timeText", out JsonElement dt) ? dt.GetString() : null
                } : null,
                levelLimit = LevelLimit(config),
                zsLimit = ZsLimit(config),
                durationTime = DurationSeconds(config),
                nextLayerDelay = NextLayerDelay(config),
                closeDelay = IntConfig(baseConfig, "closeDelay", 0),
                bossBattle = new
                {
                    instanceType = FbTypeCrossTower,
                    sceneId = 36900,
                    fbIdRange = "261501..261600",
                    firstLayer = new
                    {
                        layer = 1,
                        fbId = FbIdForLayer(config, 1),
                        bossId = BossIdForLayer(config, 1),
                        posX = BossPosition(config, 1).X,
                        posY = BossPosition(config, 1).Y,
                        reward = LayerRewards(config, 1).Select(r => new { type = r.Type, id = r.Id, count = r.Count })
                    },
                    lastLayer = new
                    {
                        layer = LayerCount(config),
                        fbId = FbIdForLayer(config, LayerCount(config)),
                        bossId = BossIdForLayer(config, LayerCount(config))
                    },
                    testHpEnvironment = TestHpEnvironment,
                    testHpActive = TestMonsterHp() is > 0
                },
                boxOneKeyOpenDay = IntConfig(baseConfig, "boxOneKeyOpenDay", 0),
                noRankMail = IntConfig(baseConfig, "noRankMail", 0),
                layerCount = LayerCount(config),
                boxCount = BoxCount(config),
                boxBatchOpenLimit = BoxBatchOpenLimit,
                boxBatchPacketSize = BoxBatchPacketSize,
                boxOneKeyMaxIndex = BoxOneKeyMaxIndex,
                boxOneKeyOpenDayNote = "对齐 CrossTowerTreasureBoxPanel：一键开关 visible = boxOneKeyOpenDay<=0 || GameServer.openDayAddOne>=boxOneKeyOpenDay；本地 1460 boxOneKeyOpenDay=3，服务端按角色 PersonalOpenDay>=3 判定；仅箱1..5(ONE_KEY_OPEN_MAX_INDEX)可一键开启，最多 200 个并每包 20 个倒序 param 拆分发送 C94/7。",
                boxes = BoxSummaries(config),
                noRankRewards = BaseRewardList(config, "noRankRewards").Select(r => new { type = r.Type, id = r.Id, count = r.Count }),
                highRollRewards = BaseRewardList(config, "highRollRewards").Select(r => new { type = r.Type, id = r.Id, count = r.Count }),
                lowRollRewards = BaseRewardList(config, "lowRollRewards").Select(r => new { type = r.Type, id = r.Id, count = r.Count }),
                rankRewards = RankSummaries(config),
                layerRankRewards = LayerRankSummaries(config),
                serverRank = new
                {
                    mode = "local-single-server",
                    rank = 1,
                    rankSource = "本服当日（UTC+8 yyyyMMdd）已报名(sign=1)非 late 角色快照的最高层数",
                    legendaryRule = "同层取本场伤害 cross-tower:dmg 高者，其次 aid 升序；legendaryUid/legendaryName 同时用于 S94/1 与 S94/2",
                    noRankPolicy = "本服当日无人报名 → S94/2 serverRank 空列表、layerRankReward=-1、C94/4 拒绝",
                    rewardConfig = "CrossPushTowerLayerRankConfig[rank].rewards（本地单服 rank 固定 1 → 270294×1 + 货币62×200 + 货币33×188888）",
                    claimRule = "系统735开放、活动窗口已结束(EndedByClock)且本服上榜；全服玩家(含未报名)每角色每场一次，写 cross-tower:layer-rank-reward=1",
                    claimKey = LayerRankRewardKey,
                    serverIdSource = "settings.ServerId / settings.ServerName（config.ini）"
                },
                damageStat = new
                {
                    key = DamageKey,
                    target = "cross-tower-config 镇魔塔 BOSS 实际扣血（normal+cutting，向下取整）",
                    eligible = "系统735开放、本场已报名(sign=1)且非 late 的角色",
                    reset = "UTC+8 业务日变化时随 cross-tower:* 清理",
                    rankedOnlyPositive = true,
                    rankOrder = "damage desc -> layer desc -> aid asc",
                    rankCount = RankCount(config),
                    noRankPolicy = "伤害<=0 或第 7 名及以后发放 CrossPushTowerBaseConfig.noRankRewards"
                },
                roll = new
                {
                    diceRange = "1..6",
                    diceOnSignUp = true,
                    diceKey = DiceKey,
                    highClaimKey = RollHighKey,
                    lowClaimKey = RollLowKey,
                    damageKey = DamageKey,
                    tieBreak = "dice desc/asc -> damage(cross-tower:dmg, r199 真实累计) desc -> layer desc -> aid asc；最低点从最高点之外的参与者中选取（单人参与为同一人）"
                },
                rankCount = config.Table("CrossPushTowerRankConfig").EnumerateObject().Count(),
                layerRankCount = config.Table("CrossPushTowerLayerRankConfig").EnumerateObject().Count(),
                resetCount = config.Table("CrossPushTowerResetConfig").EnumerateObject().Count(),
                calendarActIdFromBase = calendarActId,
                windowCalendarActId = windowActId,
                calendarActIdNote = "CrossPushTowerBaseConfig.calendarActId=11 指向腾龙遗迹 20:00；荡妖除魔实际每日 12:00-12:20 由 DailyLimitActivityConfig[40].timeText 与 CalendarActConfig[7]（sysId=735）给出，窗口按 sysId=735 条目计算。"
            },
            window = Window(config) is { } window
                ? new { start = window.Start.ToString(@"hh\:mm"), end = window.End.ToString(@"hh\:mm"), timezone = "UTC+8" }
                : null,
            openNow = ForceOpen() == 1,
            openOverrideEnvironment = OpenEnvironment,
            layers,
            rules = new Dictionary<string, string>
            {
                ["signUp"] = "对齐 CrossTowerEnterPanel.onGoBtn：isCanPlay 校验 CrossPushTowerBaseConfig.levelLimit=1000 与 zsLimit=10；活动开启前/外点击报名发送 C94/5；报名成功 signFlag=1 并持久化 Counters cross-tower:sign，重复报名幂等。",
                ["window"] = "每日 12:00-12:20（UTC+8），个人开服日>=2 且 OpenSystems 含 735 时下发 DailyLimitActivity 40；窗口内 state=ing，窗口外 state=wait 且 endTime=下次开启 Unix 秒；测试环境变量 WEBGAME_CROSSTOWER_OPEN=1/0 可强制开/关。",
                ["playerInfo"] = "S94/1 layer 默认 1（Counters cross-tower:layer 持久化）、signFlag 真实报名事实；r199：rankReward 在本场结束已报名非 late 且未领为 0（可领本服伤害排行 1..6 名奖励或未上榜参与奖），领取后为 1，否则 -1；r200：layerRankReward 在系统735开放、非跨日旧数据、活动窗口已结束且本服当日区服排行上榜时为 0（可领），领取后为 1，否则 -1（不要求本人已报名，对齐 playDesc 第3条全服玩家皆可领取与 CrossTowerCC.isCanGetCrossReward）；legendaryUid 为当前业务日本服传说玩家 aid（当日已报名非 late 角色最高层数→同层伤害高→aid 升序；无人报名为 0，对齐 233014 CrossTowerEnterPanel.sendKingInfo/updateKing）；r198：角色已结束(IsEnded)时按本服已报名角色计算并下发 highRollInfo/lowRollInfo（aid/job/dicePoint/name/isGet；无结果为 DefaultRoll 占位确保客户端 postRollRP 不空引用；r199 同点先按伤害高者）。",
                ["serverRank"] = "S94/2 跨服区服排行（r200，对齐 playDesc 第3条「区服奖励根据区服闯关的最高层数排名」与 483450 CrossTowerCC.postCrossServerRank/getCrossRankArr、289566 CrossTowerAllServerRankPanel.getItemObj/updateModel、662322 CrossTowerAllServerRankItem.setRank/onBtnSelf）：本地 1460 仅本服一个区服、无真实跨服数据源；筛选当前业务日 day 相同、已报名(sign=1)、非 late 的角色，取最高层数作为本服区服层数，同层取本场伤害高者（cross-tower:dmg 降序→aid 升序）为传说玩家，返回唯一项 {serverId=settings.ServerId, serverName=settings.ServerName, rank=1, layer, legendaryUid, legendaryName}；客户端按 rank 排序后 rank1 显示本服信息、rank2..4 无 data.info 显示未上榜；本服当日无人报名返回空 serverRank（不伪造其他区服）。",
                ["serverRankReward"] = "C94/4 区服排行奖励（r200，对齐 playDesc 第3条「全服玩家皆可领取」、CrossPushTowerLayerRankConfig 4 档与 483450 CrossTowerCC.isCanGetCrossReward/sendMyServerReward、867642 CrossTowerRedPoint.postCrossServerRP、662322 CrossTowerAllServerRankItem.onBtnSelf）：仅系统735开放、活动窗口已结束(EndedByClock)、本服当日区服排行上榜且当前角色未领时成功，发放 CrossPushTowerLayerRankConfig[rank].rewards（本地单服 rank=1：物品270294×1 + 货币62×200 + 货币33×188888），写 cross-tower:layer-rank-reward=1 并重发 S94/1（layerRankReward 1=已领）；未结束/系统未开放/本服无人上榜/重复领取抛 GameplayException 回滚无副作用。不要求本人已报名，且不改变 signFlag/rankReward。",
                ["openBox"] = "C94/7 对齐 483450 CrossTowerCC.sendOpenBox 与 460501 CrossTowerTreasureBoxPanel：单开 sendOpenBox(index,1,0)；一键开箱仅 index<=5 且 PersonalOpenDay>=boxOneKeyOpenDay(3)，总数<=200 按每包<=20 倒序 param(0..9) 拆包（param>0 的包必须 count=20）。服务端校验系统 735 开放、箱号 1..7、count 1..200、param 0..9 及一键条件后，按 CrossPushTowerBoxConfig[index].cost 扣货币 62..68（魔兵..魔祖钥匙）×count，按 reward 固定 6 项×count 经 RewardHelper.Apply 发放，事务成功推送 S94/8{index,rewards,count,param}（rewards 按 type+id 合并）；拒绝不改任何数据。",
                ["boxRewards"] = "CrossPushTowerBoxConfig 1..7 档：消耗货币 62×30/63×10/64×10/65×20/66×40/67×100/68×200，对应固定 reward 6 项×开启次数（如箱1 270322×1/270327×1/63..66 各×5；箱7 382043/10757/2010101/361201 各×1 + 10081×10 + 201000×20）。配置 dropId 11311..11371 在本地 1460 decoded-config 未找到对应掉落表，本轮只按 reward 固定列表发放、不追加随机掉落；货币 62..68 的获取途径未新增。",
                ["dailyReset"] = "按 UTC+8 自然日记录 Counters cross-tower:day(yyyyMMdd)。跨日首次 C94/1/C94/3/C94/5/C94/7 或在线每秒检查时清理上一场 cross-tower:sign/layer/ended/late/rank-reward/layer-rank-reward（保留 day=今天），报名/层数/领奖恢复初始；无 day 的旧数据仅补写当天并保留当日状态。",
                ["endNotice"] = "S94/9（s2cPushTowerClosePrepare，空正文）对齐 483450 CrossTowerCC.postClose 与 68985 CrossTowerCloseTipWin：活动窗口由 ing→wait 结束瞬间，对已报名玩家先写入 ended=1 并推送 S94/9，再推送 S94/1；客户端 postClose 置 layerRankReward=0，在 CrossTower 地图内打开 CloseTipWin 按 closeDelay=10 秒倒计时，关闭时 sendExitFb/C94/1/Rank 查询，1 秒后 delayGainItemTap(closeDelay+1=11s, allServerRankJump=1558)。离线已报名玩家结束后首次 C94/1 查询补写 ended=1，仅下发可领状态不重放 S94/9。窗口结束后才报名记 late=1，参与下一场且本场不可领奖。",
                ["rankReward"] = "C94/3 本服伤害排行领奖（r199，对齐 CrossPushTowerBaseConfig.playDesc 第4条与 CrossPushTowerRankConfig 1..6 档）：角色在镇魔塔副本对 cross-tower-config BOSS 每次实际扣血（normal+cutting 向下取整）累计到 cross-tower:dmg（仅系统735开放、本场已报名且非 late）；本场结束(ended=1、非 late)后按本服全部已报名非 late 且伤害>0 角色伤害降序→层数降序→aid升序取前 6 名；1..6 名发 CrossPushTowerRankConfig[rank].rewards（62×500/450/400/350/300/300 + 270389/270390/270391/270392/270367/270367×1 + 33×500000/450000/400000/350000/300000/300000），伤害<=0 或第 7 名及以后未上榜发 noRankRewards（货币62×250 + 物品270325×1 + 货币33×250000）；成功后 rank-reward=1 并重发 S94/1（rankReward 1=已领）。S94/1 rankReward：未结束/未报名 -1，可领 0，已领 1。",
                ["damageStat"] = "r199 伤害统计：仅当目标为镇魔塔 BOSS（Spawns Key cross-tower:* / Source cross-tower-config）且造成实际生命扣减 normal+cutting>0 时累计；已报名角色在副本内由主角色/飞剑/战魂等真实命中结算路径均经 CombatAttackHandler.SettleMonsterDamageAsync 统一入口入账（致命击杀在提交候选内入账，非致命命中经 roles.Update 内存待保存候选入账），未报名/late/跨日旧数据不累计；跨日由 EnsureDay 清除 cross-tower:dmg。",
                ["rollReward"] = "C94/10 天眷之人掷点（r198，对齐 CrossPushTowerBaseConfig.playDesc 第5条、highRollRewards/lowRollRewards、358932 CrossTowerRollItem.onGetReward/postRollRP 与 505868 CrossTowerRollPanel）：报名 C94/5 时为角色投掷 1..6 点并持久化 cross-tower:dice（沿用已有点数）；本场结束(ended=1)后按本服已报名非 late 角色计算最高点/最低点（平点取伤害高者：r199 接入 cross-tower:dmg 真实累计，其次层数降序、aid 升序稳定排序），最高/最低不重复取同一人（仅一名参与者除外）；S94/1 下发 highRollInfo/lowRollInfo{aid,job,dicePoint,name,isGet}；C94/10 仅本场结束已报名且为天眷者可领，一次发放有资格且未领的 highRollRewards(272302×1+62×176)/lowRollRewards(272301×1+62×132)，置 cross-tower:roll-high/roll-low=1 后 S94/1 isGet=1；重复领取/非天眷/未结束/未报名/late 拒绝无副作用。",
                ["bossBattle"] = "C1/68 进入 CrossPushTowerFbConfig[当前层].fbId + sceneId=36900（InstanceConfig 261501..261600 type=39 isPublic=1，ScenesAreaConfig born0=(11,39)）对齐 CrossTowerEnterPanel.onGoBtn 与 CrossTowerCC.goNextLevel：校验系统 735 开放、活动窗口开启（测试 WEBGAME_CROSSTOWER_OPEN=1/0 可强制）、1000 级/10 转门槛与目标 fbId 等于当前层配置 fbId；进入后在 36900 按当前层 bossId 与 posX/posY(29,18) 生成 1 只当前层 BOSS（RespawnSeconds=0 不重生），离开场景时清理公共场景怪物。",
                ["bossKill"] = "真实击杀当前层 BOSS 时（CombatAttackHandler 死亡候选内）按 CrossPushTowerFbConfig[layer].reward 直接入包（本地每层货币 62×50），层数 cross-tower:layer 推进到 layer+1（上限 3000 封顶），提交成功后推送 S94/6 {nextLayer, rewards} 与 S94/1；客户端 CrossTowerCC.postBossKillReward 设置 playerInfo.layer=nextLayer、加假掉落、打开 CrossTowerNextLevelWin 并延时 nextLayerDelay=5 秒调用 goNextLevel(nextLayer)→sendEnterFb(下一层 fbId, 36900, condIdx)。C1/4 原生退出返回盟重省 50003/7003 并清理场景怪物。"
            },
            notImplemented = new[]
            {
                "真实多区服跨服数据未接入：本地 1460 仅本服一个区服，S94/2 以本服当日已报名非 late 角色最高层数作为唯一区服项 rank=1（CrossPushTowerLayerRankConfig 1 档），2..4 档由客户端显示未上榜；其他区服不伪造",
                "CrossPushTowerResetConfig 4 档（count 1..4/resetLayer 50/200/300/400）在本地主包未见消费点，跨服跨层重置规则未接入",
                "宝箱配置 dropId 11311..11371 未在 decoded-config 找到掉落表，未实现额外随机掉落；屠魔密钥 63..68 仍仅来自屠魔宝箱 reward，62 另有每层 BOSS 62×50、本服伤害排行 1..6 名 62×500..300/未上榜 62×250、天眷 62×176/132、区服排行 1..4 名 62×200/180/160/150",
                "3000 层封顶后 nextLayer 保持 3000（配置无 3001 层）；复活等待 reliveWait=3 沿用本地通用复活流程，未单独按 FbType.CrossTower 实现"
            },
            onlineBasis = "本地 1460 decoded-config：OpenSystemConfig[735]、DailyLimitActivityConfig[40]、CalendarActConfig[7]、CrossPushTowerBaseConfig（levelLimit=1000/zsLimit=10/durationTime=1200/nextLayerDelay=5/closeDelay=10/boxOneKeyOpenDay=3/noRankRewards/highRollRewards/lowRollRewards/reliveWait=3/allServerRankJump=1558）、CrossPushTowerFbConfig（layer 1..3000，100 个 fbId 261501..261600 每 100 层循环，每层 bossId 284001..287000、posX=29/posY=18、reward 货币62×50、enterPos/targetPos）、InstanceConfig 261501..261600（type=39 isPublic=1 scenes=[36900] minMapShowIds 每 fbId 100 个 BOSS）、ScenesConfig[36900]（map20051，cond type21 id14>=1000）、ScenesAreaConfig[36900] born0=(11,39)、MonstersConfig[284001..287000]（type=10 BOSS）、CrossPushTowerBoxConfig（1..7 档）、CrossPushTowerRankConfig（6 档）、CrossPushTowerLayerRankConfig（4 档）、CrossPushTowerResetConfig（4 档）、MoneyConfig 62..68；主包同版本 483450 CrossTowerCC（postBossKillReward：playerInfo.layer=nextLayer/addFakeDrop/nextLayerDelay 后 goNextLevel/openWin CrossTowerNextLevelWin；goNextLevel：getPassCondIndex(sceneId)→sendEnterFb(fbId,sceneId,cond)；onEnterMap FbType.CrossTower=39 按 targetPos 寻路；postClose/sendMyRankReward/sendMyServerReward/sendGetRollReward）、688122 CrossTowerNextLevelWin、233014 CrossTowerEnterPanel、68985 CrossTowerCloseTipWin、867642 CrossTowerRedPoint、335428 CrossTowerMyServerRankItem、662322 CrossTowerAllServerRankItem、358932 CrossTowerRollItem、505868 CrossTowerRollPanel、976530 CrossTowerTaskView、917647 CrossTowerMyServerRankPanel 与协议清单 94:6 s2cPushTowerBossDropInfo{nextLayer=1,rewards=2}、94:3/4/10、s2cPushTowerClosePrepare；r198 天眷之人掷点依据：CrossPushTowerBaseConfig.playDesc 第5条（天眷之人为本次活动中所投出的最高点和最低点，若点数相同则取伤害高的玩家）、highRollRewards=[272302×1,62×88×2]、lowRollRewards=[272301×1,62×66×2]；483450 CrossTowerCC.postBaseInfo 消费 S94/1 legendaryUid/highRollInfo/lowRollInfo、sendGetRollReward→C94/10（空包）；358932 CrossTowerRollItem.setRollData/onGetReward（aid==actorID && !isGet 可领，奖励展示 high/lowRollRewards）、505868 CrossTowerRollPanel、867642 CrossTowerRedPoint.postRollRP（high/low aid==自己 && !isGet）；主包未出现掷点上报协议，投点由服务端报名时生成 1..6 点持久化。r199 本服伤害排行依据：CrossPushTowerBaseConfig.playDesc 第4条（伤害排名奖励根据本服玩家造成的总伤害进行排名，未上榜的可领取参与奖励）与第5条（同点取伤害高者）、CrossPushTowerRankConfig 6 档（1..6 名各 rewards=[62×500/450/400/350/300/300, 270389/270390/270391/270392/270367/270367×1, 33×500000/450000/400000/350000/300000/300000]，mailId=690）、noRankRewards=[62×250,270325×1,33×250000]；伤害来源为镇魔塔 BOSS 实际扣血 normal+cutting，仅本场已报名非 late 角色累计到 cross-tower:dmg，跨日随 cross-tower:* 清理；主包 917647 CrossTowerMyServerRankPanel/335428 CrossTowerMyServerRankItem 消费 C94/3 与 S94/1 rankReward。r200 跨服区服排行与区服奖励依据：CrossPushTowerBaseConfig.playDesc 第3条「区服奖励根据区服闯关的最高层数排名，全服玩家皆可领取」、CrossPushTowerLayerRankConfig 4 档（1 名 270294×1+62×200+33×188888、2 名 270293×1+62×180+33×168888、3 名 270292×1+62×160+33×128888、4 名 270291×1+62×150+33×88888）；主包 483450 CrossTowerCC.postCrossServerRank（S94/2 serverRank 按 rank 升序）、getCrossRankArr（LayerRankConfig keys 1..4）、isCanGetCrossReward（selfServerID==serverId && 0==playerInfo.layerRankReward）、sendMyServerReward→C94/4 空包、postClose 置 layerRankReward=0、EnterPanel.sendKingInfo/updateKing 消费 S94/1 legendaryUid；289566 CrossTowerAllServerRankPanel（getItemObj(i, crossServerRank[i-1])、updateModel 读 legendaryUid/serverId/legendaryName、onCheckBtn 打开 OtherPlayerWin）、662322 CrossTowerAllServerRankItem（setRank 读 data.rank→LayerRankConfig rewards、info.serverName/legendaryName/layer、onBtnSelf isCanGetCrossReward→sendMyServerReward）、867642 CrossTowerRedPoint.postCrossServerRP（crossServerRank 每项 serverId→isCanGetCrossReward）；协议 94:2 s2cPushTowerSrvRanking{s2cPushTowerSrvRanking.serverRank repeated PushTowerRank{serverId=1,serverName=2,rank=3,layer=4,legendaryUid=5,legendaryName=6}}。未登录线上 9377 抓包。",
            verification = "round 195 静音无头 Edge 实测：登录镇魔塔 261501/36900 按当前层生成 BOSS 284001、真实技能击杀→S94/6{nextLayer=2,rewards=[62×50]}→货币 62 +50→CrossTowerNextLevelWin 打开→5 秒后客户端自动 goNextLevel(2) 进入 261502/36900 并生成 BOSS 284002→C1/4 退出回城清理；城镇 C1/68 旧层/未来层 fbId 拒绝、当前层 fbId 放行；活动关闭时拒绝进入；详见 analysis/9377/crosstower-boss-r195-verification-20261223.json。round 190-194 已实测 DailyLimitActivity 40、C94/1/2/3/4/5/7/10、S94/1/2/8/9 与 SilentFb 61；round 198 天眷之人掷点（S94/1 highRollInfo/lowRollInfo + C94/10 领奖）静音无头实测见 analysis/9377/crosstower-roll-r198-verification-20261223.json；round 199 本服伤害统计/排行 C94/3 1..6 名奖励与未上榜参与奖静音无头实测见 analysis/9377/crosstower-rank-r199-verification-20261223.json；round 200 跨服区服排行 S94/2 + 区服排行奖励 C94/4 + S94/1 legendaryUid（已报名领奖/未报名全服可领/持久化与传说玩家随伤害变化/未结束拒绝/无榜拒绝）静音无头实测见 analysis/9377/crosstower-serverrank-r200-verification-20261223.json。"
        };
    }
}
