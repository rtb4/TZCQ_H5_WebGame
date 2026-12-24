using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using WebGame.Server.DimensionLodeProtocol;

namespace WebGame.Server;

/// <summary>
/// 740 次元挖矿（客户端 PackageID.Mine=49，主包模块 333143 DimensionLodeCC）。
/// 配置依据：OpenSystemConfig[740]（openlevel=1/openday=1/openday2=2/taskLimit [[92,1,7]]）、
/// OreBaseConfig（oreLimit=3/plunderLimit=2/plunderCnt=1/plunderWorkerLimit=2/helpLimit=3/
/// lootTimeLimit=60/fightTime=60/openDay=2/openMainland=7/crossFbId=208001/crossWarId=208002/pos 60 点/
/// enterReward 4 项/playDesc 第4条「每天12：20-14：20点，21：00-23：00点为双倍时间，期间采矿可获得双倍奖励」）、
/// CrossOerConfig 3 档矿工（1 天魔矿工 npcId=92530 cost=货币33×30000 rewards=274602×5+33×50000+1×500000 time=900；
/// 2 星王矿工 npcId=92531 cost=33×100000 rewards=274602×10+33×150000+1×1500000；
/// 3 神龙矿工 npcId=92532 cost=270123×1 rewards=21158×1+274601×1+33×300000；15 天档追加 50001×1；
/// successRewards/helpRewards/plunderRewards 各档备掠夺/复仇/帮助结算）。
/// 主包协议：C49/6 c2sCrossOre→S49/6 s2cCrossOre{oerInfo,doubleFlag}、C49/7 c2sCrossOreLog→S49/7 s2cCrossOreLog{log[]}、
/// C49/8 c2sCrossStartOre{lv}→S49/14 s2cCrossOreResult{workerLv,reward,revenge,specAttr}、S49/8 s2cCrossOreInfo{ore,plunder,help}。
/// 主包消费：DimensionLodeCC.postBaseInfo/postLogInfo/postTimesInfo/postHireResult；DimensionLodeEnterPanel/HirePanel 打开时
/// sendBaseData+sendLog；DigResultPanel 展示 S49/14 workerReward 并关闭后 sendBaseData；
/// getMergeReward 按 TaskTemplateAddUpConfig specId 513/514/515 展示特权加成，
/// isHaveHireTimes = hireTimes &lt; oreLimit + getSpecialAttrByType(dimensionLodeAddTime=516)，
/// isDoubleTime 由 S49/6 doubleFlag 与 playDesc 第4条决定。
/// 本轮实现基础闭环：开放/跨日重置/过期矿工清理 + C49/6 基地信息、C49/7 日志、C49/8 雇佣→S49/14 + S49/8 推送；
/// r202 追加：C49/9 掠夺→S49/13/S49/16、C49/10 复仇→S49/13、S49/7 持久化日志与矿工 plunderer 记录。
/// r203 追加：C49/11 求助（行会/可复仇日志/askHelpCD 冷却）、C49/12 检查帮助→S49/12 lineResult（1 可帮助/2 已完成复仇/3 已失效）、
/// C49/13 帮助战斗→S49/13 warType=3（helpRewards 按日志 double 翻倍、每日 helpLimit 次数、成功置日志 flag2 并移除受害者 plunderer、
/// 在线被帮助者推 S49/15 helpSuccess）。
/// r204 追加：TeQuanConfig[286].specAttr 517（dimensionLodeDouble）双倍特权 —— 对齐主包 DimensionLodeCC.isShowDoubleCost
/// （getSpecialAttrByType(517)>0 && !iSetting.checkCancelSpecialAttr(517) && oreLimit+516-hireTimes>=2），
/// 激活时 C49/8 双倍扣费（DayGrouped(cost)×2）、双倍发奖（DayGrouped(rewards)×(双倍时段2×特权2)）、
/// S49/14 specAttr=true（DigResultPanel 将 reward 拆半展示为基础+特权额外）、ore 次数+2、矿工 S49/6 specAttr=true；
/// 客户端雇佣面板 doubleCb 通过 C0/84 两 int（id=517,cancelled=0/1）持久化到 CancelledSpecialAttributes 并回 S0/85。
/// C49/17 诅咒保持未注册（r217 核实：主包 DimensionLodeCC.sendCurse 无调用点，日志/雇佣/战果面板的
/// “怼一下/诅咒”按钮均调用 sendRevenge C49/10 并本地打开 DimensionLodeCurseResultWin 预览 successRewards）；
/// 同包 208001/34001 矿场 MineCC 49/1..5 已在 r205-r209 接入（r209 补齐 S49/2 postBarrage 出售弹幕）。
/// r215 追加 S49/9 实时伤害推送；r217 修正复仇 PlunderPlan.ActorSid 误填 actor.Job 为服务端 serverId，
/// 并补齐 C49/10 复仇 / C49/13 帮助战斗（成功/失败）S49/9 实时伤害无头实测。
/// </summary>
internal static class DimensionLodeHelper
{
    internal const int SystemId = 740;
    internal const int PackageId = 49;
    internal const string OpenEnvironment = "WEBGAME_DIMENSIONLODE_OPEN";
    internal const string DoubleEnvironment = "WEBGAME_DIMENSIONLODE_DOUBLE";
    /// <summary>仅测试用：覆盖 OreBaseConfig.lootTimeLimit（正常不设置）。</summary>
    internal const string LootTimeEnvironment = "WEBGAME_DIMENSIONLODE_LOOTTIME";

    internal const string DayKey = "dimension-lode:day";
    internal const string OreKey = "dimension-lode:ore";
    internal const string PlunderKey = "dimension-lode:plunder";
    internal const string HelpKey = "dimension-lode:help";
    internal const string MinerLvKey = "dimension-lode:miner-lv";
    internal const string MinerEndKey = "dimension-lode:miner-end";
    internal const string MinerDoubleKey = "dimension-lode:miner-double";
    internal const string MinerSpecKey = "dimension-lode:miner-spec";
    /// <summary>求助冷却持久化前缀：dimension-lode:ask-help:{日志时间秒} = 上次求助 Unix 秒。</summary>
    internal const string AskHelpKeyPrefix = "dimension-lode:ask-help:";

    /// <summary>TeQuanConfig[282..284].specAttr 513/514/515，TaskTemplateAddUpConfig[1..3] 对应额外奖励。</summary>
    internal static readonly int[] BonusSpecialAttrs = [513, 514, 515];
    internal const int AddTimeSpecialAttr = 516;
    internal const int DoubleSpecialAttr = 517;

    internal static JsonElement Base(GameConfig config) => config.Table("OreBaseConfig");

    internal static int IntConfig(JsonElement node, string name, int fallback) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out JsonElement value) &&
        value.TryGetInt32(out int number) ? number : fallback;

    internal static long LongConfig(JsonElement node, string name, long fallback) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out JsonElement value) &&
        value.TryGetInt64(out long number) ? number : fallback;

    internal static int StringArrayInt(JsonElement array, int index, int fallback) =>
        array.ValueKind == JsonValueKind.Array && index >= 0 && index < array.GetArrayLength() &&
        array[index].TryGetInt32(out int number) ? number : fallback;

    internal static int OreLimit(GameConfig config) => IntConfig(Base(config), "oreLimit", 3);
    internal static int PlunderLimit(GameConfig config) => IntConfig(Base(config), "plunderLimit", 2);
    internal static int HelpLimit(GameConfig config) => IntConfig(Base(config), "helpLimit", 3);
    internal static int PlunderCnt(GameConfig config) => IntConfig(Base(config), "plunderCnt", 1);
    internal static int PlunderWorkerLimit(GameConfig config) => IntConfig(Base(config), "plunderWorkerLimit", 2);
    internal static int LootTimeLimit(GameConfig config)
    {
        string? text = Environment.GetEnvironmentVariable(LootTimeEnvironment)?.Trim();
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int forced) && forced > 0)
            return forced;
        return IntConfig(Base(config), "lootTimeLimit", 60);
    }
    internal static int FightTime(GameConfig config) => IntConfig(Base(config), "fightTime", 60);
    internal static int LogLimit(GameConfig config) => IntConfig(Base(config), "logLimit", 30);
    internal static int AskHelpCD(GameConfig config) => IntConfig(Base(config), "askHelpCD", 60);
    internal static int CurseCD(GameConfig config) => IntConfig(Base(config), "curseCD", 60);

    internal static string AskHelpKey(double logTime) =>
        AskHelpKeyPrefix + ((long)Math.Round(logTime)).ToString(CultureInfo.InvariantCulture);

    internal static int Counter(RoleInfo role, string key) => role.Game.Counters.GetValueOrDefault(key);

    /// <summary>角色持久化的次元挖矿日志/掠夺记录；旧存档缺失时初始化为空。</summary>
    internal static DimensionLodeStateInfo Lode(RoleInfo role)
    {
        role.Game.DimensionLode ??= new DimensionLodeStateInfo();
        return role.Game.DimensionLode;
    }

    internal static void SetCounter(RoleInfo role, string key, int value)
    {
        if (value == 0) role.Game.Counters.Remove(key);
        else role.Game.Counters[key] = value;
    }

    /// <summary>UTC+8 业务日 yyyyMMdd。</summary>
    internal static int DayInt(DateTimeOffset now)
    {
        DateTimeOffset local = now.ToOffset(TimeSpan.FromHours(8));
        return local.Year * 10000 + local.Month * 100 + local.Day;
    }

    /// <summary>测试强制开/关：1 强制开放、0 强制关闭；其余返回 null 按角色 OpenSystems。</summary>
    internal static bool? ForceOpen()
    {
        string? text = Environment.GetEnvironmentVariable(OpenEnvironment)?.Trim();
        return text == "1" ? true : text == "0" ? false : null;
    }

    internal static bool IsOpen(RoleInfo role, GameConfig config)
    {
        if (ForceOpen() is bool forced) return forced;
        return role.Game.OpenSystems.Contains(SystemId);
    }

    /// <summary>解析 OreBaseConfig.playDesc 第4条双倍时间段；失败回退 12:20-14:20、21:00-23:00。</summary>
    internal static (TimeSpan Start, TimeSpan End)[] DoubleWindows(GameConfig config)
    {
        List<(TimeSpan Start, TimeSpan End)> windows = [];
        if (Base(config) is { ValueKind: JsonValueKind.Object } root &&
            root.TryGetProperty("playDesc", out JsonElement desc) && desc.ValueKind == JsonValueKind.String)
        {
            string text = desc.GetString() ?? "";
            foreach (Match match in Regex.Matches(text, @"(\d{1,2})\s*[:：]\s*(\d{2})\s*[-–—~]\s*(\d{1,2})\s*[:：]\s*(\d{2})"))
            {
                if (!int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int sh) ||
                    !int.TryParse(match.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int sm) ||
                    !int.TryParse(match.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int eh) ||
                    !int.TryParse(match.Groups[4].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int em))
                    continue;
                if (sh is < 0 or > 23 || eh is < 0 or > 23 || sm is < 0 or > 59 || em is < 0 or > 59 ||
                    (sh == eh && sm == em))
                    continue;
                TimeSpan start = new(sh, sm, 0), end = new(eh, em, 0);
                if (end < start) end = end.Add(TimeSpan.FromDays(1));
                if (!windows.Contains((start, end)))
                    windows.Add((start, end));
            }
        }
        if (windows.Count == 0)
            windows.AddRange([(new TimeSpan(12, 20, 0), new TimeSpan(14, 20, 0)),
                (new TimeSpan(21, 0, 0), new TimeSpan(23, 0, 0))]);
        return windows.ToArray();
    }

    internal static bool IsDoubleTime(GameConfig config, DateTimeOffset? now = null)
    {
        string? text = Environment.GetEnvironmentVariable(DoubleEnvironment)?.Trim();
        if (text == "1") return true;
        if (text == "0") return false;
        DateTimeOffset local = (now ?? DateTimeOffset.UtcNow).ToOffset(TimeSpan.FromHours(8));
        TimeSpan time = local.TimeOfDay;
        foreach ((TimeSpan start, TimeSpan end) in DoubleWindows(config))
        {
            if (time >= start && time < end) return true;
        }
        return false;
    }

    internal static int Special(RoleInfo role, GameConfig config, int type) =>
        PrivilegeHelper.SpecialAttributes(role, config).GetValueOrDefault(type);

    /// <summary>
    /// 读取角色战斗力（客户端 SubRoles.getAtk 同语义）；离线快照未带已重算面板时在独立副本上重算，不改动快照本身。
    /// </summary>
    internal static double PowerOf(RoleInfo role, GameConfig config)
    {
        int attribute = role.Job switch { 1 => 5, 2 => 7, 3 => 9, _ => 5 };
        if (role.Game.Attributes.GetValueOrDefault(attribute) > 0)
            return RoleAttrHelper.GetPower(role);
        try
        {
            RoleInfo copy = role.Clone();
            RoleAttrHelper.Recalculate(copy, config);
            return RoleAttrHelper.GetPower(copy);
        }
        catch
        {
            return role.Game.Attributes.GetValueOrDefault(attribute);
        }
    }

    internal static List<RewardInfo> ParseRewards(JsonElement array)
    {
        List<RewardInfo> rewards = [];
        if (array.ValueKind != JsonValueKind.Array) return rewards;
        foreach (JsonElement item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            int type = IntConfig(item, "type", -1);
            int id = IntConfig(item, "id", 0);
            long count = LongConfig(item, "count", 0);
            if (type is not (0 or 1) || id <= 0 || count <= 0)
                throw new GameplayException("次元挖矿奖励配置无效。");
            rewards.Add(new RewardInfo(type, id, count));
        }
        return rewards;
    }

    internal static bool TryWorker(GameConfig config, int lv, out JsonElement worker)
    {
        worker = default;
        if (lv <= 0) return false;
        JsonElement table = config.Table("CrossOerConfig");
        if (table.ValueKind != JsonValueKind.Object ||
            !table.TryGetProperty(lv.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object)
            return false;
        if (!row.TryGetProperty("id", out JsonElement id) || !id.TryGetInt32(out int idValue) || idValue != lv)
            return false;
        if (!row.TryGetProperty("time", out JsonElement time) || !time.TryGetInt32(out int timeValue) || timeValue <= 0)
            return false;
        if (!row.TryGetProperty("cost", out _) || !row.TryGetProperty("rewards", out _))
            return false;
        worker = row;
        return true;
    }

    /// <summary>对齐客户端 DimensionLodeCC.getRewardsByDay / getCost：按个人开服日匹配 openDay 区间，fallback 最后一档。</summary>
    internal static List<RewardInfo> DayGrouped(GameConfig config, JsonElement worker, string field, int day)
    {
        List<RewardInfo> result = [];
        if (!worker.TryGetProperty(field, out JsonElement groups) || groups.ValueKind != JsonValueKind.Array)
            return result;
        JsonElement? last = null;
        foreach (JsonElement group in groups.EnumerateArray())
        {
            if (group.ValueKind != JsonValueKind.Object) continue;
            last = group;
            if (!group.TryGetProperty("openDay", out JsonElement range) || range.ValueKind != JsonValueKind.Array ||
                range.GetArrayLength() < 2)
                continue;
            int from = StringArrayInt(range, 0, int.MinValue);
            int to = StringArrayInt(range, 1, int.MaxValue);
            if (day < from || day > to) continue;
            if (group.TryGetProperty("rewards", out JsonElement rewards))
                return ParseRewards(rewards);
            return result;
        }
        if (last is { } fallback && fallback.TryGetProperty("rewards", out JsonElement fallbackRewards))
            return ParseRewards(fallbackRewards);
        return result;
    }

    internal static int WorkerTime(JsonElement worker) => IntConfig(worker, "time", 900);

    /// <summary>矿工显示坐标：按 ActorId 稳定取 OreBaseConfig.pos 中一个合法矿石点 [x,y,dir]。</summary>
    internal static (int X, int Y) MinerPosition(GameConfig config, long actorId)
    {
        if (Base(config).TryGetProperty("pos", out JsonElement pos) && pos.ValueKind == JsonValueKind.Array &&
            pos.GetArrayLength() > 0)
        {
            int index = (int)(Math.Abs(actorId) % pos.GetArrayLength());
            JsonElement point = pos[index];
            if (point.ValueKind == JsonValueKind.Array && point.GetArrayLength() >= 2 &&
                point[0].TryGetInt32(out int x) && point[1].TryGetInt32(out int y))
                return (x, y);
        }
        return (0, 0);
    }

    internal static void ClearMiner(RoleInfo role)
    {
        role.Game.Counters.Remove(MinerLvKey);
        role.Game.Counters.Remove(MinerEndKey);
        role.Game.Counters.Remove(MinerDoubleKey);
        role.Game.Counters.Remove(MinerSpecKey);
        // 矿工到期/重新雇佣后，旧矿工的被掠夺记录随之失效；历史日志保留。
        Lode(role).Plunderers.Clear();
    }

    /// <summary>矿工是否仍在挖矿且配置档位合法。</summary>
    internal static bool TryActiveMiner(RoleInfo role, GameConfig config, DateTimeOffset now, out int lv, out long end)
    {
        lv = Counter(role, MinerLvKey);
        end = Counter(role, MinerEndKey);
        return lv > 0 && end > now.ToUnixTimeSeconds() && TryWorker(config, lv, out _);
    }

    /// <summary>复仇有效期（秒）：CrossOerConfig[workerLv].time，对齐 DimensionLodeCC.isHaveRevengeLog。</summary>
    internal static int RevengeWindow(GameConfig config, int workerLv) =>
        TryWorker(config, workerLv, out JsonElement worker) ? WorkerTime(worker) : 900;

    internal static List<RewardInfo> DoubleIf(List<RewardInfo> rewards, int doubleFlag) =>
        doubleFlag > 0
            ? rewards.Select(item => new RewardInfo(item.Type, item.Id, checked(item.Count * 2))).ToList()
            : rewards;

    /// <summary>追加角色日志并按时间倒序保留 OreBaseConfig.logLimit 条。</summary>
    internal static void AddLog(RoleInfo role, GameConfig config, DimensionLodeLogInfo entry)
    {
        DimensionLodeStateInfo state = Lode(role);
        state.Logs.Add(entry);
        int limit = Math.Max(1, LogLimit(config));
        state.Logs = state.Logs.OrderByDescending(item => item.Time).Take(limit).ToList();
    }

    /// <summary>跨日重置每日已用次数（ore/plunder/help），保留仍在计时中的矿工；到期矿工清理。</summary>
    internal static void Normalize(RoleInfo role, GameConfig config, DateTimeOffset? now = null)
    {
        DateTimeOffset current = now ?? DateTimeOffset.UtcNow;
        int today = DayInt(current);
        if (Counter(role, DayKey) != today)
        {
            SetCounter(role, DayKey, today);
            SetCounter(role, OreKey, 0);
            SetCounter(role, PlunderKey, 0);
            SetCounter(role, HelpKey, 0);
        }
        long nowUnix = current.ToUnixTimeSeconds();
        int lv = Counter(role, MinerLvKey);
        long end = Counter(role, MinerEndKey);
        if (lv > 0 && end <= nowUnix) ClearMiner(role);
        if (lv <= 0) ClearMiner(role);
    }

    internal static bool NeedsMaintenance(RoleInfo role, GameConfig config, DateTimeOffset? now = null)
    {
        DateTimeOffset current = now ?? DateTimeOffset.UtcNow;
        if (Counter(role, DayKey) != DayInt(current)) return true;
        int lv = Counter(role, MinerLvKey);
        long end = Counter(role, MinerEndKey);
        return lv <= 0 ? (Counter(role, MinerEndKey) != 0 || Counter(role, MinerDoubleKey) != 0 ||
                         Counter(role, MinerSpecKey) != 0) : end <= current.ToUnixTimeSeconds();
    }

    internal static bool HasActiveMiner(RoleInfo role, DateTimeOffset now, GameConfig config)
    {
        int lv = Counter(role, MinerLvKey);
        return lv > 0 && TryWorker(config, lv, out _) && Counter(role, MinerEndKey) > now.ToUnixTimeSeconds();
    }

    internal sealed record HireResult(int WorkerLv, List<RewardInfo> Rewards, List<RewardInfo> PrivilegeRewards,
        bool Double, bool SpecAttr, long EndTime);

    /// <summary>
    /// TeQuanConfig[286].specAttr 517（dimensionLodeDouble）是否生效双倍消耗/双倍奖励：
    /// 对齐主包 DimensionLodeCC.isShowDoubleCost —— 拥有 517 且未被 C84 取消、且剩余雇佣次数(oreLimit+516-hireTimes)>=2。
    /// </summary>
    internal static bool DoublePrivilegeActive(RoleInfo role, GameConfig config)
    {
        if (Special(role, config, DoubleSpecialAttr) <= 0) return false;
        if (role.Game.CancelledSpecialAttributes.Contains(DoubleSpecialAttr)) return false;
        int used = Counter(role, OreKey);
        int limit = OreLimit(config) + Math.Max(0, Special(role, config, AddTimeSpecialAttr));
        return limit - used >= 2;
    }

    /// <summary>
    /// C49/8 雇佣矿工：校验系统开放/矿工档位/无在场矿工/每日次数上限（oreLimit+516），扣 cost、
    /// 发 rewards（双倍时段×2，517 双倍特权再×2，可叠加）与 513/514/515 特权加成，写入矿工状态；
    /// 517 激活时消耗与奖励均翻倍、占用 2 次挖矿机会、S49/14 specAttr=true 且矿工 S49/6 specAttr=true。
    /// </summary>
    internal static HireResult Hire(RoleInfo role, GameConfig config, int lv, DateTimeOffset? now = null)
    {
        DateTimeOffset current = now ?? DateTimeOffset.UtcNow;
        if (!IsOpen(role, config))
            throw new GameplayException("次元挖矿尚未开放。");
        Normalize(role, config, current);
        if (!TryWorker(config, lv, out JsonElement worker))
            throw new GameplayException("矿工配置不存在。");
        long nowUnix = current.ToUnixTimeSeconds();
        if (HasActiveMiner(role, current, config))
            throw new GameplayException("当前已有矿工正在挖矿。");
        int used = Counter(role, OreKey);
        int limit = OreLimit(config) + Math.Max(0, Special(role, config, AddTimeSpecialAttr));
        if (used >= limit)
            throw new GameplayException("今日挖矿次数已用完。");
        int day = Math.Max(1, role.PersonalOpenDay);
        bool privilegeDouble = DoublePrivilegeActive(role, config);
        List<RewardInfo> baseCost = DayGrouped(config, worker, "cost", day);
        if (baseCost.Count == 0)
            throw new GameplayException("矿工消耗配置无效。");
        List<RewardInfo> cost = privilegeDouble
            ? baseCost.Select(item => new RewardInfo(item.Type, item.Id, checked(item.Count * 2))).ToList()
            : baseCost;
        RewardHelper.Consume(role, config, cost);
        bool isDouble = IsDoubleTime(config, current);
        List<RewardInfo> baseRewards = DayGrouped(config, worker, "rewards", day);
        if (baseRewards.Count == 0)
            throw new GameplayException("矿工奖励配置无效。");
        int multiplier = (isDouble ? 2 : 1) * (privilegeDouble ? 2 : 1);
        List<RewardInfo> rewards = multiplier > 1
            ? baseRewards.Select(item => new RewardInfo(item.Type, item.Id, checked(item.Count * multiplier))).ToList()
            : baseRewards;
        RewardHelper.Apply(role, config, rewards);
        List<RewardInfo> privilegeRewards = [];
        foreach (int specId in BonusSpecialAttrs)
        {
            if (Special(role, config, specId) <= 0) continue;
            privilegeRewards.AddRange(TaskAddUpRewards(config, specId));
        }
        if (privilegeRewards.Count > 0)
            RewardHelper.Apply(role, config, privilegeRewards);
        int time = WorkerTime(worker);
        long endTime = Math.Min(int.MaxValue, nowUnix + time);
        SetCounter(role, OreKey, used + (privilegeDouble ? 2 : 1));
        SetCounter(role, MinerLvKey, lv);
        SetCounter(role, MinerEndKey, (int)endTime);
        SetCounter(role, MinerDoubleKey, isDouble ? 1 : 0);
        SetCounter(role, MinerSpecKey, privilegeDouble ? 1 : 0);
        Lode(role).Plunderers.Clear();
        return new HireResult(lv, rewards, privilegeRewards, isDouble, privilegeDouble, endTime);
    }

    internal static List<RewardInfo> TaskAddUpRewards(GameConfig config, int specId)
    {
        List<RewardInfo> rewards = [];
        JsonElement table = config.Table("TaskTemplateAddUpConfig");
        if (table.ValueKind != JsonValueKind.Object) return rewards;
        foreach (JsonProperty pair in table.EnumerateObject())
        {
            if (pair.Value.ValueKind != JsonValueKind.Object) continue;
            if (IntConfig(pair.Value, "specId", 0) != specId) continue;
            if (pair.Value.TryGetProperty("rewards", out JsonElement items))
                rewards.AddRange(ParseRewards(items));
        }
        return rewards;
    }

    /// <summary>S49/6 基地信息：本服所有角色仍在计时中的矿工（oerInfo）+ 当前双倍时段标记。</summary>
    internal static s2cCrossOre BaseResponse(GameConfig config, IReadOnlyList<RoleInfo> roster, int serverId,
        DateTimeOffset? now = null)
    {
        DateTimeOffset current = now ?? DateTimeOffset.UtcNow;
        long nowUnix = current.ToUnixTimeSeconds();
        s2cCrossOre response = new() { DoubleFlag = IsDoubleTime(config, current) ? 1 : 0 };
        foreach (RoleInfo role in roster.OrderBy(item => item.ActorId))
        {
            int lv = Counter(role, MinerLvKey);
            long end = Counter(role, MinerEndKey);
            if (lv <= 0 || end <= nowUnix || !TryWorker(config, lv, out _)) continue;
            (int x, int y) = MinerPosition(config, role.ActorId);
            CrossOreInfo info = new()
            {
                Lv = lv,
                War = 0,
                EndTime = end,
                X = x,
                Y = y,
                Name = role.Name ?? "",
                Aid = role.ActorId,
                Sid = serverId,
                Job = role.Job,
                GuildName = role.Game.GuildName ?? "",
                Power = PowerOf(role, config),
                DoubleFlag = Counter(role, MinerDoubleKey) > 0 ? 1 : 0,
                SpecAttr = Counter(role, MinerSpecKey) > 0
            };
            foreach (KeyValuePair<long, DimensionLodePlundererInfo> pair in Lode(role).Plunderers
                .Where(pair => pair.Value.PlunderCnt > 0).OrderBy(pair => pair.Key))
            {
                info.Plunderer.Add(new CrossOrePlunderer
                {
                    Aid = pair.Key,
                    Sid = pair.Value.Sid,
                    Name = pair.Value.Name ?? "",
                    PlunderCnt = pair.Value.PlunderCnt
                });
            }
            response.OerInfo.Add(info);
        }
        return response;
    }

    /// <summary>S49/8 已用次数：ore=hireTimes、plunder=lootTimes、help=helpTimes，对齐 DimensionLodeCC.postTimesInfo。</summary>
    internal static s2cCrossOreInfo InfoResponse(RoleInfo role) => new()
    {
        Ore = Counter(role, OreKey),
        Plunder = Counter(role, PlunderKey),
        Help = Counter(role, HelpKey)
    };

    /// <summary>S49/7 日志：最近 OreBaseConfig.logLimit 条掠夺/复仇日志，按时间倒序；过期可复仇记录显示为超时(3)。</summary>
    internal static s2cCrossOreLog LogResponse(RoleInfo role, GameConfig config, DateTimeOffset? now = null)
    {
        long nowUnix = (now ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        s2cCrossOreLog response = new();
        foreach (DimensionLodeLogInfo log in Lode(role).Logs.OrderByDescending(item => item.Time)
            .Take(Math.Max(1, LogLimit(config))))
        {
            int flag = log.RevengeFlag;
            if (flag == 1 && nowUnix - (long)log.Time > RevengeWindow(config, log.WorkerLv)) flag = 3;
            response.Log.Add(new CrossOreLog
            {
                Time = log.Time,
                Text = log.Text ?? "",
                RevengeFlag = flag,
                Aid = log.Aid,
                Sid = log.Sid,
                Job = log.Job,
                Power = log.Power,
                Name = log.Name ?? "",
                WorkerLv = log.WorkerLv,
                Double = log.Double
            });
        }
        return response;
    }

    /// <summary>s2cCrossOreWarResult 下发内容：warType 1=掠夺 2=复仇 3=帮助；result 1=成功 0=失败；double 为奖励翻倍来源。</summary>
    internal static s2cCrossOreWarResult WarResultResponse(PlunderPlan plan) => new()
    {
        WarType = plan.WarType,
        Result = plan.Result,
        Name = plan.Name ?? "",
        WorkerLv = plan.WorkerLv,
        Double = plan.Double
    };

    /// <summary>帮助战斗战果 S49/13（warType=3，客户端 postFightResult 走 DimensionLodeRevengeResultPanel 帮助分支）。</summary>
    internal static s2cCrossOreWarResult WarResultResponse(HelpPlan plan) => new()
    {
        WarType = plan.WarType,
        Result = plan.Result,
        Name = plan.Name ?? "",
        WorkerLv = plan.WorkerLv,
        Double = plan.Double
    };

    /// <summary>S49/12 检查帮助结果：1=可帮助（客户端打开 DimensionLodeHelpRevengeWin）、2=已完成复仇、3=已失效。</summary>
    internal static s2cCrossOreLineResult LineResultResponse(int result) => new() { Result = result };

    /// <summary>
    /// r215 S49/9 实时伤害序列：对齐主包 damageProto{aid,damage} 与 s2cCrossOreWarDamage{repeated damage}，
    /// 客户端 postFightDamage 逐项写 damageInfo[aid]，DimensionLodeFightView.updateAtk 刷新血条。
    /// 本地无真实克隆战斗逐技能伤害，按双方权威 panel power 分三段累计推送（第三段等于总战力），最终值与 S49/13 胜负口径一致。
    /// </summary>
    internal static s2cCrossOreWarDamage[] WarDamageSequence(long actorAid, double actorPower, long targetAid,
        double targetPower, int segments = 3)
    {
        int count = Math.Max(1, segments);
        s2cCrossOreWarDamage[] packets = new s2cCrossOreWarDamage[count];
        for (int index = 1; index <= count; index++)
        {
            double ratio = (double)index / count;
            s2cCrossOreWarDamage packet = new();
            packet.Damage.Add(new damageProto { Aid = actorAid, Damage = Math.Round(Math.Max(0, actorPower) * ratio, 2) });
            packet.Damage.Add(new damageProto { Aid = targetAid, Damage = Math.Round(Math.Max(0, targetPower) * ratio, 2) });
            packets[index - 1] = packet;
        }
        return packets;
    }

    internal static string WarDamageSummary(long actorAid, double actorPower, long targetAid, double targetPower) =>
        $"S49/9实时伤害 攻击者{actorAid}={Math.Max(0, actorPower):0} 目标{targetAid}={Math.Max(0, targetPower):0} 3段累计";

    /// <summary>S49/15 帮助成功提示：name=帮助者角色名，客户端 postHelpSuccessTips 写入 helpName 并弹 NoticeBubble。</summary>
    internal static s2cCrossOreHeloSuccess HelpSuccessResponse(string helperName) => new() { Name = helperName ?? "" };

    internal sealed record PlunderPlan(
        int WarType, int Result, string Name, int WorkerLv, int Double,
        long ActorAid, int ActorAccountId, string ActorName, int ActorJob, int ActorSid, double ActorPower,
        long TargetAid, int TargetSid, string TargetName, int TargetJob, double TargetPower, int TargetDouble,
        List<RewardInfo> Rewards);

    /// <summary>
    /// C49/9 掠夺计划：校验开放/目标矿工/顶级矿工不可掠夺/剩余时长≥lootTimeLimit/每日掠夺次数/目标被掠夺上限/同矿工不可重复。
    /// 战斗结果按本地简化模型：双方角色 panel power 高者胜（对齐 lootRuleTxt 第1条“总伤害高于对方为掠夺成功”）。
    /// 胜利时每日 plunder+1，奖励为 CrossOerConfig[目标矿工品级].plunderRewards，目标矿工处于双倍时段雇佣则翻倍。
    /// </summary>
    internal static PlunderPlan PlanPlunder(RoleInfo actor, IReadOnlyList<RoleInfo> roster, GameConfig config, int serverId,
        long targetAid, DateTimeOffset now)
    {
        if (!IsOpen(actor, config)) throw new GameplayException("次元挖矿尚未开放。");
        Normalize(actor, config, now);
        if (targetAid <= 0 || targetAid == actor.ActorId)
            throw new GameplayException("不能掠夺自己的矿工。");
        RoleInfo target = roster.FirstOrDefault(item => item.ActorId == targetAid) ??
            throw new GameplayException("目标玩家不存在。");
        if (!TryActiveMiner(target, config, now, out int workerLv, out long endTime))
            throw new GameplayException("目标玩家没有正在挖矿的矿工。");
        if (workerLv >= 3)
            throw new GameplayException("顶级矿工不可被掠夺。");
        long nowUnix = now.ToUnixTimeSeconds();
        if (endTime - nowUnix < LootTimeLimit(config))
            throw new GameplayException("矿工剩余挖矿时间不足，无法掠夺。");
        int used = Counter(actor, PlunderKey);
        if (used >= PlunderLimit(config))
            throw new GameplayException("今日掠夺次数已用完。");
        DimensionLodeStateInfo targetState = Lode(target);
        int plundered = targetState.Plunderers.Values.Sum(item => item.PlunderCnt);
        if (plundered >= PlunderWorkerLimit(config))
            throw new GameplayException("该矿工被掠夺次数已达上限。");
        if (targetState.Plunderers.TryGetValue(actor.ActorId, out DimensionLodePlundererInfo? mine) &&
            mine.PlunderCnt >= PlunderCnt(config))
            throw new GameplayException("不可重复掠夺同一矿工。");
        int targetDouble = Counter(target, MinerDoubleKey) > 0 ? 1 : 0;
        double actorPower = PowerOf(actor, config);
        double targetPower = PowerOf(target, config);
        bool win = actorPower >= targetPower;
        List<RewardInfo> rewards = [];
        if (win)
        {
            TryWorker(config, workerLv, out JsonElement worker);
            rewards = DoubleIf(DayGrouped(config, worker, "plunderRewards", Math.Max(1, actor.PersonalOpenDay)), targetDouble);
        }
        return new PlunderPlan(1, win ? 1 : 0, target.Name ?? "", workerLv, targetDouble,
            actor.ActorId, actor.AccountId, actor.Name ?? "", actor.Job, serverId, actorPower,
            target.ActorId, serverId, target.Name ?? "", target.Job, targetPower, targetDouble, rewards);
    }

    /// <summary>将胜利掠夺写入目标角色：重新校验目标矿工条件，追加被掠夺者条目与可复仇日志(revengeFlag=1)。</summary>
    internal static void ApplyPlunderToTarget(RoleInfo target, GameConfig config, PlunderPlan plan, DateTimeOffset now)
    {
        if (!TryActiveMiner(target, config, now, out int workerLv, out long endTime))
            throw new GameplayException("目标玩家矿工已结束。");
        if (workerLv >= 3) throw new GameplayException("顶级矿工不可被掠夺。");
        long nowUnix = now.ToUnixTimeSeconds();
        if (endTime - nowUnix < LootTimeLimit(config))
            throw new GameplayException("矿工剩余挖矿时间不足，无法掠夺。");
        DimensionLodeStateInfo state = Lode(target);
        if (state.Plunderers.Values.Sum(item => item.PlunderCnt) >= PlunderWorkerLimit(config))
            throw new GameplayException("该矿工被掠夺次数已达上限。");
        state.Plunderers.TryGetValue(plan.ActorAid, out DimensionLodePlundererInfo? existing);
        if (existing is not null && existing.PlunderCnt >= PlunderCnt(config))
            throw new GameplayException("不可重复掠夺同一矿工。");
        state.Plunderers[plan.ActorAid] = new DimensionLodePlundererInfo
        {
            PlunderCnt = (existing?.PlunderCnt ?? 0) + 1,
            Sid = plan.ActorSid,
            Name = plan.ActorName,
            Time = nowUnix
        };
        AddLog(target, config, new DimensionLodeLogInfo
        {
            Time = nowUnix,
            Text = $"玩家{plan.ActorName}掠夺了你的矿工，可怼一下。",
            RevengeFlag = 1,
            Aid = plan.ActorAid,
            Sid = plan.ActorSid,
            Job = plan.ActorJob,
            Power = plan.ActorPower,
            Name = plan.ActorName,
            WorkerLv = plan.WorkerLv,
            Double = plan.Double
        });
    }

    /// <summary>将掠夺结果写入攻击者角色：胜利扣每日次数并发 plunderRewards，追加攻击者日志（失败不扣次数、无奖励）。</summary>
    internal static PlunderPlan ApplyPlunderToActor(RoleInfo actor, GameConfig config, PlunderPlan plan, DateTimeOffset now)
    {
        Normalize(actor, config, now);
        long nowUnix = now.ToUnixTimeSeconds();
        if (plan.Result == 1)
        {
            if (Counter(actor, PlunderKey) >= PlunderLimit(config))
                throw new GameplayException("今日掠夺次数已用完。");
            SetCounter(actor, PlunderKey, Counter(actor, PlunderKey) + 1);
            if (plan.Rewards.Count > 0) RewardHelper.Apply(actor, config, plan.Rewards);
        }
        AddLog(actor, config, new DimensionLodeLogInfo
        {
            Time = nowUnix,
            Text = plan.Result == 1
                ? $"你掠夺了{plan.TargetName}的矿工成功。"
                : $"你掠夺{plan.TargetName}的矿工失败。",
            RevengeFlag = 0,
            Aid = plan.TargetAid,
            Sid = plan.TargetSid,
            Job = plan.TargetJob,
            Power = plan.TargetPower,
            Name = plan.TargetName,
            WorkerLv = plan.WorkerLv,
            Double = plan.Double
        });
        return plan;
    }

    /// <summary>
    /// C49/10 复仇：校验自身日志中 aid/sid/time 完全匹配的 revengeFlag=1 记录且未超过 CrossOerConfig[workerLv].time；
    /// 超时记录置 revengeFlag=3 并拒绝。本地简化战斗：自身 panel power >= 日志掠夺者 power 为成功；
    /// 成功发 successRewards（double>0 翻倍）、日志置 2、从自身矿工 plunderer 列表移除该掠夺者；失败无奖励且保留可复仇状态。
    /// r217：ActorSid 改为传入 serverId（原先误填 actor.Job）。
    /// </summary>
    internal static PlunderPlan Revenge(RoleInfo actor, GameConfig config, long targetAid, int targetSid, double logTime,
        int serverId, DateTimeOffset now)
    {
        if (!IsOpen(actor, config)) throw new GameplayException("次元挖矿尚未开放。");
        Normalize(actor, config, now);
        DimensionLodeStateInfo state = Lode(actor);
        long nowUnix = now.ToUnixTimeSeconds();
        DimensionLodeLogInfo? entry = state.Logs.FirstOrDefault(log =>
            Math.Abs(log.Time - logTime) < 0.001 && log.Aid == targetAid);
        if (entry is null) throw new GameplayException("没有可复仇的记录。");
        if (entry.Sid != targetSid) throw new GameplayException("复仇目标区服不一致。");
        if (entry.RevengeFlag == 2) throw new GameplayException("该次掠夺已复仇。");
        if (entry.RevengeFlag == 3) throw new GameplayException("复仇已超时。");
        if (entry.RevengeFlag != 1) throw new GameplayException("没有可复仇的记录。");
        if (nowUnix - (long)entry.Time > RevengeWindow(config, entry.WorkerLv))
        {
            entry.RevengeFlag = 3;
            throw new GameplayException("复仇已超时。");
        }
        double actorPower = PowerOf(actor, config);
        bool win = actorPower >= entry.Power;
        List<RewardInfo> rewards = [];
        if (win)
        {
            if (!TryWorker(config, entry.WorkerLv, out JsonElement worker))
                throw new GameplayException("复仇矿工配置不存在。");
            rewards = DoubleIf(DayGrouped(config, worker, "successRewards", Math.Max(1, actor.PersonalOpenDay)), entry.Double);
            RewardHelper.Apply(actor, config, rewards);
            entry.RevengeFlag = 2;
            state.Plunderers.Remove(targetAid);
        }
        return new PlunderPlan(2, win ? 1 : 0, entry.Name ?? "", entry.WorkerLv, entry.Double,
            actor.ActorId, actor.AccountId, actor.Name ?? "", actor.Job, serverId, actorPower,
            targetAid, entry.Sid, entry.Name ?? "", entry.Job, entry.Power, entry.Double, rewards);
    }

    internal sealed record AskHelpResult(double LogTime, int WorkerLv, int Double, string PlundererName,
        long PlundererAid, double PlundererPower, long AskedAt);

    /// <summary>
    /// C49/11 求助：校验系统开放/已加入行会/自身存在可复仇日志(revengeFlag=1 且未超过 CrossOerConfig[workerLv].time)，
    /// 按日志时间持久化 askHelpCD(60s) 冷却；成功仅记录求助时间（客户端本地提示“已发送请求至行会聊天频道”），
    /// 日志保持可复仇状态供同公会成员 C49/12/C49/13 帮助或本人 C49/10 复仇。
    /// </summary>
    internal static AskHelpResult AskHelp(RoleInfo role, GameConfig config, double logTime, DateTimeOffset now)
    {
        if (!IsOpen(role, config)) throw new GameplayException("次元挖矿尚未开放。");
        Normalize(role, config, now);
        if (role.Game.GuildId <= 0) throw new GameplayException("需要先加入行会。");
        DimensionLodeStateInfo state = Lode(role);
        DimensionLodeLogInfo? entry = state.Logs.FirstOrDefault(log => Math.Abs(log.Time - logTime) < 0.001);
        if (entry is null) throw new GameplayException("没有可求助的记录。");
        if (entry.RevengeFlag == 2) throw new GameplayException("该次掠夺已复仇。");
        if (entry.RevengeFlag == 3) throw new GameplayException("求助已失效。");
        if (entry.RevengeFlag != 1) throw new GameplayException("没有可求助的记录。");
        long nowUnix = now.ToUnixTimeSeconds();
        if (nowUnix - (long)entry.Time > RevengeWindow(config, entry.WorkerLv))
            throw new GameplayException("求助已失效。");
        string key = AskHelpKey(entry.Time);
        int last = Counter(role, key);
        int cd = Math.Max(0, AskHelpCD(config));
        if (last > 0 && nowUnix - last < cd)
            throw new GameplayException($"剩余{cd - (nowUnix - last)}秒，可再次操作！");
        SetCounter(role, key, (int)nowUnix);
        return new AskHelpResult(entry.Time, entry.WorkerLv, entry.Double, entry.Name ?? "", entry.Aid,
            entry.Power, nowUnix);
    }

    /// <summary>
    /// C49/12 检查帮助（只读）：返回 1=可帮助、2=已完成复仇、3=已失效。
    /// 校验系统开放/非自己/帮助者已加入行会/与求助者同公会；求助者不存在或日志不存在/超时/非可复仇返回 3。
    /// </summary>
    internal static int CheckHelp(RoleInfo actor, IReadOnlyList<RoleInfo> roster, GameConfig config,
        long askHelpAid, double logTime, DateTimeOffset now)
    {
        if (!IsOpen(actor, config)) throw new GameplayException("次元挖矿尚未开放。");
        if (askHelpAid <= 0) throw new GameplayException("求助玩家编号无效。");
        if (askHelpAid == actor.ActorId) throw new GameplayException("无法帮助自己复仇。");
        if (actor.Game.GuildId <= 0) throw new GameplayException("需要先加入行会。");
        RoleInfo? victim = roster.FirstOrDefault(item => item.ActorId == askHelpAid);
        if (victim is null) return 3;
        if (victim.Game.GuildId != actor.Game.GuildId) throw new GameplayException("只能帮助同公会成员。");
        DimensionLodeLogInfo? entry = Lode(victim).Logs.FirstOrDefault(log => Math.Abs(log.Time - logTime) < 0.001);
        if (entry is null) return 3;
        if (entry.RevengeFlag == 2) return 2;
        if (entry.RevengeFlag != 1) return 3;
        long nowUnix = now.ToUnixTimeSeconds();
        if (nowUnix - (long)entry.Time > RevengeWindow(config, entry.WorkerLv)) return 3;
        return 1;
    }

    internal sealed record HelpPlan(
        int WarType, int Result, string Name, int WorkerLv, int Double,
        long ActorAid, int ActorAccountId, string ActorName, int ActorJob, double ActorPower,
        long VictimAid, string VictimName, long PlundererAid, int PlundererSid, int PlundererJob,
        double PlundererPower, int HelpTimes, List<RewardInfo> Rewards, double LogTime);

    /// <summary>
    /// C49/13 帮助战斗计划：校验系统开放/非自己/aid==helpAid/同公会/求助日志可复仇未过期/每日帮助次数&lt;helpLimit；
    /// 本地简化战斗按帮助者 panel power ≥ 日志掠夺者 power 判胜（对齐 helpRevengeRuleTxt 总伤害高于对方为帮助复仇成功），
    /// 胜利奖励 CrossOerConfig[workerLv].helpRewards（日志 double>0 翻倍）。不修改任何角色状态。
    /// </summary>
    internal static HelpPlan PlanHelp(RoleInfo actor, IReadOnlyList<RoleInfo> roster, GameConfig config,
        long lootAid, int lootSid, string lootName, int lootJob, double logTime, long helpAid, DateTimeOffset now)
    {
        if (!IsOpen(actor, config)) throw new GameplayException("次元挖矿尚未开放。");
        if (lootAid <= 0 || helpAid <= 0) throw new GameplayException("求助玩家编号无效。");
        if (lootAid != helpAid) throw new GameplayException("求助信息不一致。");
        if (helpAid == actor.ActorId || lootAid == actor.ActorId)
            throw new GameplayException("无法帮助自己复仇。");
        if (actor.Game.GuildId <= 0) throw new GameplayException("需要先加入行会。");
        RoleInfo victim = roster.FirstOrDefault(item => item.ActorId == helpAid) ??
            throw new GameplayException("求助玩家不存在。");
        if (victim.Game.GuildId != actor.Game.GuildId) throw new GameplayException("只能帮助同公会成员。");
        DimensionLodeLogInfo? entry = Lode(victim).Logs.FirstOrDefault(log => Math.Abs(log.Time - logTime) < 0.001);
        if (entry is null) throw new GameplayException("求助记录不存在。");
        if (entry.RevengeFlag == 2) throw new GameplayException("已完成复仇，无需前往。");
        if (entry.RevengeFlag != 1) throw new GameplayException("求助已失效。");
        long nowUnix = now.ToUnixTimeSeconds();
        if (nowUnix - (long)entry.Time > RevengeWindow(config, entry.WorkerLv))
            throw new GameplayException("求助已失效。");
        int used = Counter(actor, DayKey) == DayInt(now) ? Counter(actor, HelpKey) : 0;
        if (used >= HelpLimit(config)) throw new GameplayException("今日帮助次数已用完。");
        double actorPower = PowerOf(actor, config);
        bool win = actorPower >= entry.Power;
        List<RewardInfo> rewards = [];
        if (win)
        {
            if (!TryWorker(config, entry.WorkerLv, out JsonElement worker))
                throw new GameplayException("帮助矿工配置不存在。");
            rewards = DoubleIf(DayGrouped(config, worker, "helpRewards", Math.Max(1, actor.PersonalOpenDay)),
                entry.Double);
        }
        return new HelpPlan(3, win ? 1 : 0, entry.Name ?? "", entry.WorkerLv, entry.Double,
            actor.ActorId, actor.AccountId, actor.Name ?? "", actor.Job, actorPower,
            victim.ActorId, victim.Name ?? "", entry.Aid, entry.Sid, entry.Job, entry.Power,
            used, rewards, entry.Time);
    }

    /// <summary>帮助成功时写入被帮助者（受害者）：重新校验日志仍可复仇未过期，置 revengeFlag=2 并移除该掠夺者 plunderer 记录。</summary>
    internal static void ApplyHelpToVictim(RoleInfo victim, GameConfig config, HelpPlan plan, DateTimeOffset now)
    {
        DimensionLodeStateInfo state = Lode(victim);
        DimensionLodeLogInfo? entry = state.Logs.FirstOrDefault(log => Math.Abs(log.Time - plan.LogTime) < 0.001);
        if (entry is null) throw new GameplayException("求助记录不存在。");
        if (entry.RevengeFlag == 2) throw new GameplayException("已完成复仇，无需前往。");
        if (entry.RevengeFlag != 1) throw new GameplayException("求助已失效。");
        long nowUnix = now.ToUnixTimeSeconds();
        if (nowUnix - (long)entry.Time > RevengeWindow(config, entry.WorkerLv))
            throw new GameplayException("求助已失效。");
        entry.RevengeFlag = 2;
        state.Plunderers.Remove(entry.Aid);
    }

    /// <summary>
    /// 将帮助战斗结果写入帮助者：每日 help 次数+1（无论胜负），胜利发 helpRewards（double 翻倍），
    /// 追加帮助者日志（revengeFlag=0 普通日志，记录被帮助对象/掠夺者信息）。次数上限/跨日由 Normalize 重新校验。
    /// </summary>
    internal static HelpPlan ApplyHelpToActor(RoleInfo actor, GameConfig config, HelpPlan plan, DateTimeOffset now)
    {
        Normalize(actor, config, now);
        int used = Counter(actor, HelpKey);
        if (used >= HelpLimit(config)) throw new GameplayException("今日帮助次数已用完。");
        SetCounter(actor, HelpKey, used + 1);
        if (plan.Result == 1 && plan.Rewards.Count > 0)
            RewardHelper.Apply(actor, config, plan.Rewards);
        long nowUnix = now.ToUnixTimeSeconds();
        AddLog(actor, config, new DimensionLodeLogInfo
        {
            Time = nowUnix,
            Text = plan.Result == 1
                ? $"你帮助{plan.VictimName}复仇成功，击败了{plan.Name}。"
                : $"你帮助{plan.VictimName}复仇失败，{plan.Name}太强了。",
            RevengeFlag = 0,
            Aid = plan.PlundererAid,
            Sid = plan.PlundererSid,
            Job = plan.PlundererJob,
            Power = plan.PlundererPower,
            Name = plan.Name,
            WorkerLv = plan.WorkerLv,
            Double = plan.Double
        });
        return plan with { HelpTimes = used + 1 };
    }

    /// <summary>S49/14 雇佣结果：workerLv/reward/revenger[]/specAttr，客户端 postHireResult 打开 DimensionLodeDigResultPanel。</summary>
    internal static s2cCrossOreResult ResultResponse(HireResult result)
    {
        s2cCrossOreResult response = new() { WorkerLv = result.WorkerLv, SpecAttr = result.SpecAttr };
        foreach (RewardInfo reward in result.Rewards)
        {
            response.Reward.Add(new RewardProto
            {
                Type = reward.Type, Id = reward.Id, Count = checked((int)reward.Count)
            });
        }
        return response;
    }

    internal static List<object> GroupSummaries(JsonElement worker, string field)
    {
        List<object> rows = [];
        if (!worker.TryGetProperty(field, out JsonElement groups) || groups.ValueKind != JsonValueKind.Array)
            return rows;
        foreach (JsonElement group in groups.EnumerateArray())
        {
            if (group.ValueKind != JsonValueKind.Object) continue;
            if (!group.TryGetProperty("openDay", out JsonElement range) || range.ValueKind != JsonValueKind.Array)
                continue;
            int from = StringArrayInt(range, 0, 0);
            int to = StringArrayInt(range, 1, 9999);
            List<object> rewards = [];
            if (group.TryGetProperty("rewards", out JsonElement items) && items.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in items.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    rewards.Add(new
                    {
                        type = IntConfig(item, "type", 0),
                        id = IntConfig(item, "id", 0),
                        count = LongConfig(item, "count", 0)
                    });
                }
            }
            rows.Add(new { openDay = new[] { from, to }, rewards });
        }
        return rows;
    }

    internal static List<object> WorkerSummaries(GameConfig config)
    {
        List<object> rows = [];
        JsonElement table = config.Table("CrossOerConfig");
        if (table.ValueKind != JsonValueKind.Object) return rows;
        foreach (JsonProperty pair in table.EnumerateObject()
            .Where(pair => int.TryParse(pair.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            .OrderBy(pair => int.Parse(pair.Name, CultureInfo.InvariantCulture)))
        {
            JsonElement row = pair.Value;
            if (row.ValueKind != JsonValueKind.Object) continue;
            rows.Add(new
            {
                lv = IntConfig(row, "id", 0),
                name = row.TryGetProperty("nameTxt", out JsonElement name) && name.ValueKind == JsonValueKind.String
                    ? name.GetString() : "",
                npcId = IntConfig(row, "npcId", 0),
                time = IntConfig(row, "time", 0),
                cost = GroupSummaries(row, "cost"),
                rewards = GroupSummaries(row, "rewards"),
                successRewards = GroupSummaries(row, "successRewards"),
                helpRewards = GroupSummaries(row, "helpRewards"),
                plunderRewards = GroupSummaries(row, "plunderRewards")
            });
        }
        return rows;
    }

    internal static int TableCount(GameConfig config, string table) =>
        config.Table(table).ValueKind == JsonValueKind.Object ? config.Table(table).EnumerateObject().Count() : 0;

    internal static object Status(GameConfig config)
    {
        JsonElement root = Base(config);
        List<object> openSystem = [];
        if (config.Table("OpenSystemConfig").TryGetProperty("740", out JsonElement open))
        {
            openSystem.Add(new
            {
                id = IntConfig(open, "id", 740),
                funName = open.TryGetProperty("funName", out JsonElement name) && name.ValueKind == JsonValueKind.String
                    ? name.GetString() : "",
                openlevel = IntConfig(open, "openlevel", 0),
                openday = IntConfig(open, "openday", 0),
                openday2 = IntConfig(open, "openday2", 0),
                taskLimit = open.TryGetProperty("taskLimit", out JsonElement limit) ? limit.Clone() : (JsonElement?)null
            });
        }
        (TimeSpan Start, TimeSpan End)[] windows = DoubleWindows(config);
        return new
        {
            systemId = SystemId,
            packageId = PackageId,
            packageName = "Mine",
            packageValue = "PackageID.Mine=49",
            system = "次元挖矿",
            implemented = true,
            openRule = new
            {
                roleOpenSystems = "role.Game.OpenSystems.Contains(740)（GameplaySystemHelper.Refresh 按 OpenSystemConfig[740] 计算）",
                openSystem,
                oreBaseOpenDay = IntConfig(root, "openDay", 0),
                oreBaseOpenMainland = IntConfig(root, "openMainland", 0),
                clientIsSysOpen = "DimensionLodeCC.isSysOpen: GameServer.openDayAddOne>=OreBaseConfig.openDay(2) 或 mainland>=openMainland(7)",
                env = OpenEnvironment
            },
            time = new
            {
                doubleWindows = windows.Select(window => new
                {
                    start = window.Start.ToString(@"hh\:mm", CultureInfo.InvariantCulture),
                    end = window.End.ToString(@"hh\:mm", CultureInfo.InvariantCulture)
                }).ToArray(),
                doubleRule = "OreBaseConfig.playDesc 第4条：每天 12：20-14：20 点、21：00-23：00 点为双倍时间，期间采矿获得双倍奖励（S49/6 doubleFlag=1）",
                doubleNow = IsDoubleTime(config),
                env = DoubleEnvironment
            },
            limits = new
            {
                oreLimit = OreLimit(config),
                plunderLimit = PlunderLimit(config),
                plunderCnt = PlunderCnt(config),
                plunderWorkerLimit = PlunderWorkerLimit(config),
                helpLimit = HelpLimit(config),
                askHelpCD = AskHelpCD(config),
                curseCD = CurseCD(config),
                lootTimeLimit = LootTimeLimit(config),
                fightTime = FightTime(config),
                logLimit = LogLimit(config),
                addTimeSpecialAttr = AddTimeSpecialAttr,
                doubleSpecialAttr = DoubleSpecialAttr
            },
            config = new
            {
                crossFbId = IntConfig(root, "crossFbId", 0),
                crossWarId = IntConfig(root, "crossWarId", 0),
                actId = IntConfig(root, "actId", 0),
                posCount = root.TryGetProperty("pos", out JsonElement pos) && pos.ValueKind == JsonValueKind.Array
                    ? pos.GetArrayLength() : 0,
                enterReward = root.TryGetProperty("enterReward", out JsonElement enter) &&
                    enter.ValueKind == JsonValueKind.Array
                    ? enter.EnumerateArray().Select(item => new
                    {
                        type = IntConfig(item, "type", 0), id = IntConfig(item, "id", 0), count = LongConfig(item, "count", 0)
                    }).ToArray() : [],
                workerCount = WorkerSummaries(config).Count,
                workers = WorkerSummaries(config),
                harvestCount = TableCount(config, "OreHarvestConfig"),
                oreWorkerCount = TableCount(config, "OreWorkerConfig"),
                oreWorkerTaskCount = TableCount(config, "OreWorkerTaskConfig"),
                oreRecycleCount = TableCount(config, "OreRecycleConfig")
            },
            protocols = new
            {
                c2s = new[] { 6, 7, 8, 9, 10, 11, 12, 13 },
                s2c = new[] { 6, 7, 8, 9, 12, 13, 14, 15, 16 },
                implementedC2s = new[] { 6, 7, 8, 9, 10, 11, 12, 13 },
                implementedS2c = new[] { 6, 7, 8, 9, 12, 13, 14, 15, 16 },
                pendingC2s = new[] { 17 },
                pendingS2c = Array.Empty<int>(),
                note = "r217：C49/10 复仇与 C49/13 帮助战斗（成功/失败）S49/9 实时伤害已静音无头实测；r217 核实主包“怼一下/诅咒”按钮（DimensionLogItem.onCurse / DimensionLodeHirePanel.goRevenge / DimensionLodeDigResultItem.onRevengeLab）均调用 sendRevenge(C49/10) 并本地打开 DimensionLodeCurseResultWin（预览 CrossOerConfig.successRewards），DimensionLodeCC.sendCurse(C49/17) 无调用点，C49/17 保持不注册；r215 已接入 S49/9（damageProto{aid,damage} 三段累计 panel power，C49/9/C49/10/C49/13 结算前先推 S49/9 再推 S49/13）；原 r203/r204 已接入 C49/6..13 与 C0/84→S0/85；真实1v1克隆战斗场景仍未实现。"
            },
            rules = new
            {
                hire = "C49/8 c2sCrossStartOre{lv}：lv∈CrossOerConfig(1..3)，OpenSystems 含 740，当前无未到期矿工，每日已用 ore 次数<oreLimit(3)+SpecialAttr516；517 双倍特权激活（拥有 517 且未 C84 取消且剩余次数>=2）时按主包 isShowDoubleCost 扣 DayGrouped(cost)×2、发 DayGrouped(rewards)×(双倍时段2×特权2)、ore 次数+2、miner-spec=1、S49/14 specAttr=true；否则扣单倍 cost、发单倍(双倍时段×2)奖励、ore+1、miner-spec=0、SpecAttr=false；写 dimension-lode:miner-lv/end/double/spec 并回 S49/14+S49/8+S49/6。",
                baseInfo = "C49/6 → S49/6{oerInfo,doubleFlag}：oerInfo 汇总本服全部角色 endTime>now 的矿工（lv/x/y/name/aid/sid/job/guildName/power/doubleFlag/specAttr），坐标取 OreBaseConfig.pos[ActorId%posCount]，doubleFlag=当前是否双倍时段。",
                logInfo = "C49/7 → S49/7{log[]}：角色持久化最近 logLimit(30) 条掠夺/复仇日志，按 time 倒序下发；revengeFlag 1=可复仇 2=复仇成功 3=超时（读取时按 CrossOerConfig[workerLv].time 过期折算为 3），0=普通攻击日志。",
                timesInfo = "S49/8{ore,plunder,help}=今日已用雇佣/掠夺/帮助次数，对齐 DimensionLodeCC.postTimesInfo（hireTimes/lootTimes/helpTimes）与 isHaveHireTimes。",
                plunder = "C49/9 c2sCrossOrePlunder{aid} → S49/13 s2cCrossOreWarResult{warType=1,result,name,workerLv,double} + S49/8 + S49/7 + S49/6：校验系统开放、目标player矿井活跃、矿工品级1/2（3 神龙矿工顶级不可掠夺）、剩余时长≥lootTimeLimit(60)、每日 plunder<plunderLimit(2)、目标被掠夺总数<plunderWorkerLimit(2)、同一掠夺者对同一矿工 plunderCnt<plunderCnt(1)；本地简化战斗按双方 panel power（高者胜，对应 lootRuleTxt 总伤害高于对方）；胜利扣除 plunder+1 并发 CrossOerConfig[目标矿工品级].plunderRewards（目标矿工 doubleFlag>0 翻倍）、目标矿工 plunderer 追加掠夺者、目标与攻击者各写一条日志；失败不扣次数无奖励，仅写攻击者失败日志。",
                revenge = "C49/10 c2sCrossOreRevenge{aid,sid,time} → S49/9 实时伤害 + S49/13 warType=2 + S49/8 + S49/7 + S49/6：匹配自身日志中 Aid/Sid/Time 且 revengeFlag=1 的记录，时间差>CrossOerConfig[workerLv].time(900) 置超时3并拒绝；简化战斗按自身 panel power ≥ 日志掠夺者 power 判胜；成功发 CrossOerConfig[workerLv].successRewards（日志 double>0 翻倍）、日志置2、本人矿工 plunderer 移除该掠夺者；失败无奖励并保留可复仇状态，已成功/超时/不存在/区服不符拒绝。r217 修正 PlunderPlan.ActorSid=serverId（原误填 actor.Job，S49/13 未消费该字段）。",
                curse = "C49/17 c2sCrossOrePlunderProfanity{time} 不注册：r217 核对主包 DimensionLodeCC.sendCurse(C49/17) 无调用点；日志 DimensionLodeLogItem.onCurse（mod-529134，revengeFlag=1 时显示 curseLab/curseRp）、DimensionLodeHirePanel.goRevenge（mod-808356）、DimensionLodeDigResultItem.onRevengeLab（mod-587452）均调用 sendRevenge(aid,sid,time) 即 C49/10，并本地打开 DimensionLodeCurseResultWin(workerLv,name) 预览 CrossOerConfig[workerLv].successRewards；服务端复仇成功奖励按日志 double>0 翻倍（与 DimensionLodeRevengeWin/RuleView/RevengeResultPanel 的 double 展示一致），CurseResultWin 文案 DimensionLode50 仅提示找回部分奖励。C49/10 已覆盖该入口，不另造 C49/17。",
                helpAsk = "C49/11 c2sCrossOreReqHelp{time}（无 s2c 回包，对齐 DimensionLodeCC.sendHelp 与 postCheckHelpResult 无 11 回包）：校验系统开放、角色已加入行会(GuildId>0，对齐 onHelp 检查 iGuild.guildID 与 Lang.DimensionLode25)、自身日志 Time 匹配且 revengeFlag=1 未超过 CrossOerConfig[workerLv].time；按日志时间持久化 dimension-lode:ask-help:{time秒}=Unix 秒，askHelpCD(60s) 内重复求助拒绝（对齐 lastAskHelpTime 与 Lang.DimensionLode49）；成功仅记录求助时间，日志保持可复仇供同公会成员帮助或本人复仇。",
                helpCheck = "C49/12 c2sCrossOreLink{aid=askHelpAid,time} → S49/12 s2cCrossOreLineResult{result}：校验系统开放/非自己(Lang.DimensionLode3)/帮助者已加入行会/与求助者同公会；求助者不存在或日志不存在/超时/非 flag1 返回 3(已失效 Lang.DimensionLode16)，日志 revengeFlag=2 返回 2(已完成复仇 Lang.DimensionLode15)，可帮助返回 1（客户端 postCheckHelpResult 打开 DimensionLodeHelpRevengeWin 并传入 goBtnData）。",
                helpFight = "C49/13 c2sCrossOreHelp{aid=lootAid,sid,name,job,time,helpAid=askHelpAid} → S49/9 实时伤害(帮助者 vs 掠夺者) + S49/13 warType=3 + S49/8 + S49/7 + S49/6：校验系统开放/非自己(Lang.DimensionLode48)/aid==helpAid/同公会/求助日志 flag1 未过期/每日 help<helpLimit(3)；简化战斗按帮助者 panel power ≥ 日志掠夺者 power 判胜；无论胜负 help 次数+1 并写帮助者日志(flag0)；胜利发 CrossOerConfig[workerLv].helpRewards（日志 double>0 翻倍），被帮助者日志置2并移除该掠夺者 plunderer；失败无奖励且被帮助者状态不变。r217 静音无头实测成功/失败两路径。",
                helpNotice = "S49/15 s2cCrossOreHeloSuccess{name=帮助者名}：帮助战斗胜利后若被帮助者账号在线（Ready 且未被替换）推送，同时补推 S49/7 与 S49/6；离线被帮助者仅持久化日志 flag2 与 plunderer 清理，下次登录 C49/7/C49/6 可见。",
                plunderNotice = "S49/16 s2cCrossOrePlunderNotice{workerName,plundererName}：掠夺胜利后若目标账号在线（Ready 且未被替换）推送，名称取被掠夺矿工主人与掠夺者角色名；离线目标仅持久化日志与 plunderer，下次登录 C49/6/C49/7 可见。",
                plunderBattle = "本地无跨角色 1v1 克隆战斗回放，双方使用服务器权威 panel power 对比立即结算（离线角色快照先在独立副本 RoleAttrHelper.Recalculate 重算后取战力）；r215 已在 C49/9/C49/10/C49/13 结算前按三段累计推送 S49/9 s2cCrossOreWarDamage{damage:[damageProto{aid,damage}]}（最终值=双方 panel power，客户端 postFightDamage 写 damageInfo[aid] 并触发 updateAtk）；真实1v1克隆角色实体场景仍为立即结算替代。lootTimeLimit 仅测试进程可用 WEBGAME_DIMENSIONLODE_LOOTTIME 强制覆盖。",
                realtimeDamage = "r215 S49/9 s2cCrossOreWarDamage：主包 damageProto{required double aid=1, required double damage=2} 与 s2cCrossOreWarDamage{repeated damageProto damage=1}；DimensionLodeCC.regPb(9, postFightDamage) 逐项写 damageInfo[n.aid]=n，DimensionLodeFightView.updateAtk→updateTimingHp 刷新血条。本服务在掠夺(actor vs target)/复仇(actor vs 掠夺者)/帮助战斗(帮助者 vs 掠夺者)事务提交后、S49/13 之前推送 3 条 S49/9，每段伤害按 panel power×i/3 累计（第3段=总战力），并写 r215 日志；不改结算胜负、奖励与 DB 状态。r217 静音无头实测 C49/9（r215）、C49/10 复仇成功/失败、C49/13 帮助成功/失败：damageInfo 最终值均等于双方 panel power/日志掠夺者 power，先 S49/9 后 S49/13。",
                crossRoleCommit = "掠夺同时写入目标角色（plunderer+日志）与攻击者角色（次数+奖励+日志）：先以目标账号门提交目标角色，再以当前会话 CommitGameplayAsync 提交攻击者；两行非单一数据库事务，极端保存失败可能只落一侧，按快照重查可恢复。",
                dailyReset = "UTC+8 yyyyMMdd 跨日清 ore/plunder/help，保留未到期矿工与日志；矿工到期（endTime<=now）或重新雇佣清理 miner-* 与 plunderer 记录，保留历史日志。",
                doubleTime = "OreBaseConfig.playDesc 第4条 12:20-14:20、21:00-23:00 双倍；测试进程可用 WEBGAME_DIMENSIONLODE_DOUBLE=1/0 强制。",
                privilegeAddTime = "TeQuanConfig[285].specAttr 516：oreLimit+SpecialAttr(516) 提升每日雇佣上限，对齐 CC.isHaveHireTimes。",
                privilegeBonus = "TeQuanConfig[282..284].specAttr 513/514/515 + TaskTemplateAddUpConfig[1..3] rewards（33×100000 / 274602×20 / 300014×30）在雇佣时额外发放；S49/14 reward 仅含基础奖励，客户端 DigResultPanel.getMergeReward 本地展示追加项。",
                privilegeDouble = "TeQuanConfig[286].specAttr 517（dimensionLodeDouble，value=2）：主包 DimensionLodeCC.isShowDoubleCost = getSpecialAttrByType(517)>0 && !iSetting.checkCancelSpecialAttr(517) && oreLimit+516-hireTimes>=2；激活时 C49/8 扣 DayGrouped(cost)×2、发 DayGrouped(rewards)×(双倍时段2×特权2)、ore+2、S49/14 specAttr=true（DigResultPanel isPrivilegeDouble 将 reward 拆半显示为基础列+特权额外列 priAddList）、矿工 S49/6 specAttr=true。",
                privilegeDoubleCancel = "C0/84（客户端 iSetting.sendCancelSpecialAttr(type,flag) 两 int：id=517、cancelled 0 恢复/1 取消）→ 持久化角色 CancelledSpecialAttributes → 回 S0/85{count,[]取消属性列表}，对齐主包 Setting.postCancelSpecialAttr→clSpecialAttr 与 DimensionLodeHirePanel.doubleCb；id 仅允许 528（法象）与 517（次元挖矿）；恢复后雇佣面板 isShowDoubleCost 即时重算。",
                minerPosition = "OreBaseConfig.pos 60 个 [x,y,dir] 点，按 ActorId 稳定取模；客户端 getMinerDir 据 pos 推断朝向。",
                mineInfo = "r205/r206/r208：同包 49/1..5 属 MineCC 矿场（非 DimensionLodeCC）。S49/1 原始小端 int：level,mineLv,oreMaxTime,oreEndTime；incomeCount+(id,count)*（r206 为 BagType.Mine=11 背包矿石汇总）；taskCount+TaskData{id,double value,state}*。level 取 Counters mine:level（默认1/上限26）；mineLv 由 OreHarvestConfig cond<=level 最高矿脉推导；oreMaxTime 解析 OreWorkerConfig[level].specAttrStr 储存上限；r208 改为按绝对时间 elapsed=clamp(now-(oreEndTime-oreMaxTime),0,oreMaxTime) 与 OreHarvestConfig[mineLv].time=10 秒累积产出（登录即补产离线矿石、在线任意地图每秒补产，矿场推送 S49/4 postDropItems + S49/1，非矿场静默入矿石背包；储存上限封顶），reward2 drop 万分比抽取 681101..681116 入 BagType.Mine=11 背包（容量 BagCapacityConfig[11]=1000、overlay 9999）。",
                mineUpgrade = "r205/r206/r209：C49/1 sendBaseProto(1) 空包升级矿工：校验系统740开放、未满级、OreWorkerTaskConfig[level] 全部任务达成（8=ExpHelper.DisplayLevel/211=转生/307=大陆/394=神魔之躯阶数 r213：jump 1976/1379/1380→LevelGrowth 209/159/160 分支1等级，未识别保持 ing）；成功 mine:level+1、mine:mine-lv 重算、mine:ore-end=now+新储存上限、清除 mine:produced 重开周期并重发 S49/1。C49/2 sendBaseProto(2) 空包出售：扫描 BagType.Mine=11 中 OreRecycleConfig 已配置矿石（681101..681116→灵符 33×50..1000、21160..21171→宝箱 21180..21191），汇总 awards 移除矿石后 RewardHelper.Apply 发奖；r209 出售成功先广播 S49/2 postBarrage 出售弹幕（String name + count+(id,count)*）给 208001/34001 同场景其他在线玩家并回送出售者，依次推 S49/3 postSellResult（售出总件数）+S49/5 postAward（type,id,count 奖励列表）+S49/1（income 清空）。"
            },
            notImplemented = new[]
            {
                "C49/17 c2sCrossOrePlunderProfanity{time} 诅咒保持不注册（r217 主包核对：sendCurse 无调用点；日志/雇佣/战果面板“怼一下/诅咒”按钮均调用 sendRevenge C49/10 并本地打开 DimensionLodeCurseResultWin 预览 successRewards，C49/10 已覆盖）；r215 已接入并 r217 补齐 C49/9/C49/10/C49/13 实测的 S49/9 实时伤害序列（三段累计 panel power），真实1v1克隆角色实体战斗场景/逐技能伤害未实现（当前按 panel power 立即结算）。",
                "C49/11 求助成功后的行会聊天频道链接广播（ChatLinkEnum.DimensionLodeHelp 文本编码）未接入：本地行会聊天 S37/26 仅支持纯文本 content，本轮仅持久化求助时间与 askHelpCD 冷却，C49/12/C49/13 按日志与同公会校验。",
                "r209 已接入 MineCC S49/2 postBarrage 出售弹幕（C49/2 出售成功先以 BroadcastSceneAsync 广播给 208001/34001 同场景其他在线玩家并回送出售者本人，随后 S49/3+S49/5+S49/1）；r208 已接入离线/登录即补产与在线任意地图累积（LoginHandler 登录事务内补产离线储存矿石进 BagType.Mine=11、AdvanceMineAsync 任意地图按绝对时间 elapsed 补产、矿场推送 S49/4+S49/1、储存上限 clamp）；r207 已接入 C1/4 原生退出 208001/34001→盟重省 50003/7003；r206 已接入 C49/2 出售→S49/3+S49/5、OreHarvestConfig.time=10 与 reward2 万分比产出→S49/4、BagType.Mine=11 矿石背包与 S49/1 income 待售汇总（r205 已接入 208001/34001 进入、S49/1 与 C49/1 矿工升级）；r213 已接入 tasktype 394 神魔之躯阶数（LevelGrowth 209 烈焰魔躯/159 神光之躯/160 弑神之力）；剩余 enterReward/jump/208002、地图 34001 采矿采集物与掉落动画未接入（详见 mine.notImplemented）。",
                "513/514/515 加成（r201）、516 次数上限（r201）与 517 双倍特权（r204）均经 fixture 特权 282..286 验证（非充值获取，未用真实充值特权账号）；进入奖励 OreBaseConfig.enterReward、jump 1044/1560/1561/1562/1566/1982/2100 界面跳转与跨服矿场 208002 战斗地图未实现。"
            },
            onlineBasis = "本地 1460 decoded-config OreBaseConfig（playDesc 第1条顶级矿工不可被掠夺、第2条不可重复掠夺同一矿工、第3条被掠夺可怼一下拿回奖励、第4条双倍时段；lootRuleTxt/revengeRuleTxt/helpRevengeRuleTxt；plunderLimit=2/plunderCnt=1/plunderWorkerLimit=2/lootTimeLimit=60/helpLimit=3/askHelpCD=60/curseCD=60/logLimit=30/fightTime=60）/CrossOerConfig 3 档（rewards/successRewards/helpRewards/plunderRewards/time=900；helpRewards lv1 274602×1+33×10000+1×100000、lv2 274602×2+33×30000+1×300000、lv3 274602×5+33×60000+1×600000）/OreHarvestConfig/OreWorkerConfig/OreWorkerTaskConfig/OreRecycleConfig/OpenSystemConfig[740]/TeQuanConfig[282..286]/TaskTemplateAddUpConfig[1..3]；同版本主包 333143 DimensionLodeCC（regPb 6/7/8/9/12/13/14/15/16，sendLoot C49/9、sendRevenge C49/10、sendHelp C49/11{time}、sendCheckHelp C49/12{aid,time}、sendHelpFight C49/13{aid,sid,name,job,time,helpAid}，postCheckHelpResult result 1 打开 DimensionLodeHelpRevengeWin/2 TipsSuc DimensionLode15/3 TipsSuc DimensionLode16，postFightResult→LootResultPanel/RevengeResultPanel，postHelpSuccessTips→helpName+NoticeBubble DimensionHelpSuccess，postLogInfo/postTimesInfo/postBaseInfo、postLootTips）、269881、808356、413543、683717、2165、292679、557024 DimensionLodeLootItem、529134 DimensionLogItem（onHelp 检查行会/askHelpCD 60s/sendHelp）、267507 DimensionLodeLogWin、491355 DimensionLodeFightView、86455 DimensionLodeHelpRevengeWin（helpData lootAid/lootSid/lootName/lootJob/time/power/askHelpAid/workerLv/isDouble，onGoBtn 非自己→sendHelpFight）、546984 DimensionLodeRevengeWin、587452 DimensionLodeDigResultItem、359131 DimensionLodeRevengeResultPanel（warType=3 帮助分支展示 helpRewards 与 double 翻倍、isHelpLimit(true) 隐藏奖励）、990922 DimensionLodeLootResultPanel、268217 DimensionLodeCurseResultWin、614310 DimensionLodeRuleView、474152 GlobalFun.linkHandle ChatLinkEnum.DimensionLodeHelp（goBtnData 赋值+sendCheckHelp）、协议表 mod-169746 与 mod-425935（49 包 c2sCrossOreReqHelp{time}/c2sCrossOreLink{aid,time}/s2cCrossOreLineResult{result}/c2sCrossOreHelp{aid,sid,name,job,time,helpAid}/s2cCrossOreHeloSuccess{name} 字段号与 required 对齐）；r215 S49/9 依据：主包 clt2srv.damageProto{required double aid=1, required double damage=2} 与 s2cCrossOreWarDamage{repeated damageProto damage=1}，DimensionLodeCC.regPb(9, postFightDamage) 写 damageInfo[aid]，DimensionLodeFightView.updateAtk 刷新血条；r204 517 双倍特权依据：TeQuanConfig[286].specAttr 517 value=2、DimensionLodeCC.isShowDoubleCost/getDoubleCost/getCostObj（cost×2）/isTipBestMiner、DimensionLodeHirePanel.updateCost/onHireBtn/doubleCb（setDoubleCbState→iSetting.sendCancelSpecialAttr(517,selected?0:1)）、DimensionLodeDigResultPanel.open(workerLv,reward,revenge,specAttr) isPrivilegeDouble 将 reward 拆半为基础列+priAddList 特权额外列、Setting.sendCancelSpecialAttr→C0/84 两 int + postCancelSpecialAttr→S0/85。r217 C49/17 核对依据：主包 529134 DimensionLogItem.onCurse（revengeFlag=1 显示 curseLab/curseRp，点击 sendRevenge 并 openWin DimensionLodeCurseResultWin(workerLv,name)）、808356 DimensionLodeHirePanel.goRevenge（sendRevenge+CurseResultWin）、587452 DimensionLodeDigResultItem.onRevengeLab（关闭 DigResultPanel+sendRevenge+CurseResultWin）、268217 DimensionLodeCurseResultWin（display CrossOerConfig[workerLv].successRewards、Lang DimensionLode50）、333143 DimensionLodeCC.sendCurse(C49/17) 无调用点；359131 DimensionLodeRevengeResultPanel 帮助/复仇结果按 double>0 展示翻倍奖励。未登录线上 9377、未写线上、未做 CDP 探针。",
            verification = "r217：修正 C49/10 复仇 PlunderPlan.ActorSid=serverId（原误填 actor.Job；S49/13 未消费该字段）；静音无头 4 阶段实测（A 复仇成功/ B 帮助成功/ C 帮助失败/ D 复仇失败）S49/9 实时伤害 damageInfo 最终等于双方 panel power/日志掠夺者 power，先 S49/9 后 S49/13；A 奖励 lv2 successRewards×double=1：33+120000/1+1200000/274602+8，日志 flag2 且 plunderer 移除；D 失败无奖励保留 flag1 与 plunderer；B 帮助成功 lv2 helpRewards 单倍：33+30000/1+300000/274602+2，help+1，被帮助者日志 flag2 且 plunderer 移除；C 帮助失败无奖励 help+1，被帮助者保持 flag1；详见 analysis/9377/dimensionlode-war-help-r217-20261224/；" +
                "r215：S49/9 实时伤害序列（damageProto{aid,damage} 三段累计 panel power）已接入 C49/9 掠夺/C49/10 复仇/C49/13 帮助战斗结算前，客户端 dimensionLodeCC.damageInfo[aid] 最终等于双方 panel power；真实1v1克隆战斗仍为立即结算替代；" +
                "r205：构建 0 错误（见 DEPLOY-LOCAL.md），静音无头 Edge（--mute-audio）实测 208001/34001 进入→S49/1 解析（level=1/mineLv=1/oreMaxTime=0/oreEndTime=0/income=[]/taskList Lv1 角色等级30 ing）、C49/1 条件不足拒绝无副作用、fixture 转生10 后 C49/1 连续升级 Lv1→Lv2→Lv3、满级 Lv26 拒绝、740 未开放进入被拒与重启持久化；r206：构建 0 错误 10 既有警告，静音无头 Edge 5 阶段 128/128 全绿（A30/B29/C27/D26/E16）：C49/2 出售→S49/3+S49/5（C 阶段 13 件预置矿石→灵符 1500+黄金宝藏箱 21180×2，OpenBoxAwardWin 奖励列表匹配）、矿脉 10 秒产出→S49/4（B 阶段 5→6 件再 10 秒 +1）、BagType.Mine=11 背包与 S49/1 income 汇总、Lv2→Lv3 重置产出周期保留矿石；restore 后 Rows=6/SUM=418917/IdLens 同 prepare/Id1&Id3 StateSha256 同 prepare/mine counters 空/bag11 空/Currencies 60000+74000/PublicTables 0/ConfigPort=18080 SHA 22985C22...；正式服务 WMI 启动（脱离 shell）18080 HTTP 200、GET /api 37/37 200、/api/dimension-lode/status statusOk+mineOk（implementedC2s[1,2]/implementedS2c[1,3,4,5]/pendingS2c[2]/rules 8/notImplemented 4）；证据 analysis/9377/mine-sell-r206-20261223/。限制：未登录线上 9377、未触碰 Edge 9237 与驱动日志、未做 CDP 探针。r207（C1/4 原生退出 208001/34001）：构建 0 错误 10 既有警告 00:02:00.40，静音无头 Edge 3 阶段 60/60 全绿（A35/B15/C10）：城镇 C1/4 被拒无副作用；矿场内真实 iFb.sendExitFb() C1/4 返回盟重省 50003/7003，Lv2/mineLv2/900/oreEnd 与 BagType.Mine=11 矿石（A 5→补产 6 件、B 5 件）保留；城镇 2.2s 不产出；再次进入按 elapsed 续产（A 5→6 件 {681101:1,681102:3,681103:2}）；Id3 预置 34001 在 WEBGAME_MINE_OPEN=0 关闭态仍能经 C1/4 退出且不卡死，关闭态 C1/68 再进入被拒；restore 后 Rows=6/SUM=418917/StateSha256 同 prepare/mine counters 空/bag11 空/ConfigPort=18080 SHA 22985C22...；正式服务 WMI 启动 18080 HTTP 200、GET /api 37/37 200、/api/dimension-lode/status statusOk=true/mineOk=true（rules 9 键含 exit、notImplemented 4 项）；证据 analysis/9377/mine-exit-r207-20261223/。r208 登录即补产：MineCC 按绝对时间累积（登录事务内补产离线矿石、在线任意地图每秒补产、矿场 S49/4+S49/1、非矿场静默入 BagType.Mine=11、elapsed clamp 到 oreMaxTime 储存上限）；构建 0 错误 10 既有警告；静音无头 Edge 4 阶段 67/67 全绿（A 33/33 城镇登录补产 4 件+城镇在线静默累积 6→8 件+矿场 S49/4 产出/退出/重进 income==bag11 同步、B 14/14 矿场位置登录补产+S49/1 同步+矿场产出、C 6/6 关闭态不补产不累积且进入被拒、D 14/14 过期 clamp 储存上限 90 件）；restore baseline 一致、正式服务 WMI 启动 18080 HTTP 200、GET /api 37/37 200、statusOk=true/mineOk=true；证据 analysis/9377/mine-offline-r208-20261223/。r209（S49/2 出售弹幕）：MineHelper.BarrageBody（String name + int count + (id,count)*）对齐主包 MineBarrageData；MineHandler.SellMineOreAsync 出售成功后 BroadcastSceneAsync(49/2) 广播同场景其他在线玩家 + 回送出售者，再依次 S49/3/S49/5/S49/1；静音无头三阶段全绿（A 28/28 单会话城镇拒绝+进入出售+弹幕对象/MinePanel.barrage UI 渲染+重复出售拒绝；B 主 22/22 + peer 13/13 双在线会话同处 34001 双方收到 33×200 弹幕且 peer 无私有奖励/货币/背包变化；C 主 22/22 + peer 6/6 出售者收到 33×50、城镇 peer 无弹幕；paircheck 10/10）+ 日志校验 6/6（含 3 条 r209 S49/2 弹幕日志）；restore baseline 一致、正式服务 18080 HTTP 200、GET /api 37/37 200、statusOk=true/mineOk=true（implementedS2c[1,2,3,4,5]/pendingS2c[]/rules 11 键含 barrage/notImplemented 3 项）；证据 analysis/9377/mine-barrage-r209-20261223/。",
            mine = MineHelper.Status(config)
        };
    }
}
