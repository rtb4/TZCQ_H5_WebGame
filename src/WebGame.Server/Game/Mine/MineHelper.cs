using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WebGame.Server;

/// <summary>
/// 740 次元挖矿 MineCC（PackageID.Mine=49 的 1..5 号原始 int 协议，r205 接入 49/1 与 208001/34001 进入）：
/// 主包 516061 MineCC：regNetMsg(1 postInfo) 读取 int[4] level/mineLv/oreMaxTime/oreEndTime、
/// income 奖励列表、TaskData{id,value(double),state} 任务列表；sendBaseProto(1) 升级矿工、sendBaseProto(2) 出售；
/// S49/2 postBarrage 出售弹幕、S49/3 postSellResult、S49/4 postDropItems 矿石掉落、S49/5 postAward 出售奖励。
/// 本地配置：OreBaseConfig（crossFbId=208001/allRedNum=80/internalRedNum=50/enterReward 4 项）、
/// InstanceConfig[208001] type=43 scenes=[34001] isPublic=1 cross=1、ScenesConfig[34001] map20050 cond 等级>=1；
/// OreWorkerConfig 26 级（specAttrStr 储存上限 00:00:00..24:00:00）、OreWorkerTaskConfig 25 档升级任务、
/// OreHarvestConfig 20 级矿脉（cond 矿工等级解锁门槛，showCond 主界面显示门槛，time=10 秒产出周期，
/// reward2 的 drop 为万分比权重产出 681101..681116 到 BagType.Mine=11 背包）、
/// OreRecycleConfig 26 条矿石/材料回收（681101..681116→灵符 33×50..1000、21160..21171→宝箱 21180..21191）。
/// r205 接入 S49/1 基础信息与 C49/1 矿工升级；r206 接入矿脉定时产出→S49/4 postDropItems、
/// S49/1 income 待售矿石汇总、C49/2 sendBaseProto(2) 出售→S49/3 postSellResult+S49/5 postAward 奖励展示；
/// r207 接入 C1/4 原生退出 208001/34001 返回盟重省（保留矿工/矿脉/储存终点/已产计数/矿石背包）。
/// r208 接入按绝对时间累积产出：登录时补产离线/停机期间储存的矿石，在线任意地图每秒检查补产
/// （位于 208001/34001 推送 S49/4+S49/1，非矿场只提交入 BagType.Mine=11 背包），储存上限按 elapsed clamp。
/// r209 接入 S49/2 postBarrage 出售弹幕：C49/2 出售成功后把「角色名 + 回收奖励列表（id,count）」广播给
/// 208001/34001 同场景在线玩家并回送出售者本人，客户端 MineCC.postBarrage 解析为 MineBarrageData 后由
/// MinePanel.barrage（MineBarrageView/MineBarrageItem）滚动展示「$$出售矿石，获得了」+ 奖励图标数量。
/// r213 接入 OreWorkerTaskConfig tasktype 394（神魔之躯阶数）：按任务 jump/描述映射
/// LevelGrowth 209 烈焰魔躯（jump 1976）/159 神光之躯（jump 1379）/160 弑神之力（jump 1380）分支 1 等级，
/// 使 Lv19→20、Lv21→22、Lv23→24 的 600 阶任务可真实达成并升级。
/// r219 接入 ItemConfig useType=60 矿锄（681201 黑铁/681202 黄铜/681203 白银/681204 黄金，useArg=3600/7200/10800/14400 秒）：
/// 使用后按当前矿脉等级立即产出 useArg 秒对应的 reward2 矿石进 BagType.Mine=11 背包，并随 S3/14 展示获得矿石。
/// enterReward/jump/208002、地图 34001 采集物实体保留在 Status.notImplemented。
/// </summary>
internal static class MineHelper
{
    internal const int PackageId = 49;
    internal const int SystemId = 740;
    internal const int MapInstanceId = 208001;
    internal const int MapSceneId = 34001;
    internal const int MineBagType = 11;
    internal const int DefaultHarvestSeconds = 10;
    internal const string OpenEnvironment = "WEBGAME_MINE_OPEN";
    internal const string LevelKey = "mine:level";
    internal const string MineLevelKey = "mine:mine-lv";
    internal const string OreEndKey = "mine:ore-end";
    /// <summary>当前储存周期已产出矿石次数（每次 OreHarvestConfig[mineLv].time 秒计一次，升级重开周期时清除）。</summary>
    internal const string ProducedKey = "mine:produced";

    internal static JsonElement Table(GameConfig config, string name) => config.Table(name);

    internal static int IntConfig(JsonElement node, string name, int fallback) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out JsonElement value) &&
        value.TryGetInt32(out int number) ? number : fallback;

    internal static string TextConfig(JsonElement node, string name) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    internal static int TableCount(GameConfig config, string name)
    {
        JsonElement table = Table(config, name);
        return table.ValueKind == JsonValueKind.Object ? table.EnumerateObject().Count() : 0;
    }

    internal static JsonElement Row(JsonElement table, int key)
    {
        if (table.ValueKind != JsonValueKind.Object) return default;
        return table.TryGetProperty(key.ToString(CultureInfo.InvariantCulture), out JsonElement row)
            ? row : default;
    }

    /// <summary>与 DimensionLodeHelper.IsOpen 同口径：OpenSystems 含 740；测试可用 WEBGAME_MINE_OPEN 强制开/关。</summary>
    internal static bool IsOpen(RoleInfo role, GameConfig config)
    {
        string? text = Environment.GetEnvironmentVariable(OpenEnvironment)?.Trim();
        if (text == "1") return true;
        if (text == "0") return false;
        return role.Game.OpenSystems.Contains(SystemId);
    }

    internal static bool IsMap(int instanceId, int sceneId) =>
        instanceId == MapInstanceId && sceneId == MapSceneId;

    internal static int Counter(RoleInfo role, string key) => role.Game.Counters.GetValueOrDefault(key);

    private static void SetCounter(RoleInfo role, string key, int value)
    {
        if (value == 0) role.Game.Counters.Remove(key);
        else role.Game.Counters[key] = value;
    }

    /// <summary>矿工等级：Counters mine:level，缺省/越界回落到 Lv1；上限 OreWorkerConfig 26 级。</summary>
    internal static int WorkerLevel(RoleInfo role, GameConfig config)
    {
        int count = Math.Max(1, TableCount(config, "OreWorkerConfig"));
        int level = Counter(role, LevelKey);
        return level < 1 || level > count ? 1 : level;
    }

    /// <summary>解析 OreWorkerConfig[level].specAttrStr 的储存上限 HH:MM:SS（Lv1=00:00:00→0 秒，Lv2=00:15:00→900，Lv26=24:00:00→86400）。</summary>
    internal static int WorkerMaxSeconds(GameConfig config, int level)
    {
        JsonElement worker = Row(Table(config, "OreWorkerConfig"), level);
        string spec = TextConfig(worker, "specAttrStr");
        Match match = Regex.Match(spec, @"(\d{1,2})\s*[:：]\s*(\d{2})\s*[:：]\s*(\d{2})");
        if (!match.Success ||
            !int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int hours) ||
            !int.TryParse(match.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int minutes) ||
            !int.TryParse(match.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int seconds))
            return 0;
        return checked(hours * 3600 + minutes * 60 + seconds);
    }

    /// <summary>按 OreHarvestConfig 各行 cond（矿工等级门槛）取满足 cond&lt;=level 的最高矿脉等级，至少 1 级、最多 20 级。</summary>
    internal static int HarvestLevelForWorker(GameConfig config, int workerLevel)
    {
        JsonElement table = Table(config, "OreHarvestConfig");
        if (table.ValueKind != JsonValueKind.Object) return 1;
        int best = 0;
        foreach (JsonProperty property in table.EnumerateObject())
        {
            if (!int.TryParse(property.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int lv) || lv <= 0)
                continue;
            JsonElement row = property.Value;
            int cond = IntConfig(row, "cond", lv);
            if (cond <= workerLevel && lv > best) best = lv;
        }
        return best < 1 ? 1 : best;
    }

    internal static int MineLevel(RoleInfo role, GameConfig config) =>
        HarvestLevelForWorker(config, WorkerLevel(role, config));

    /// <summary>
    /// 矿石产出计时起点：升级到有储存上限的等级时写入 mine:ore-end=升级时刻+oreMaxTime（对齐客户端 time=now-(oreEndTime-oreMaxTime)）。
    /// 未写入（Lv1 上限 0 或尚未开始产出）时下发 0，客户端 mining.start(false) 保持静止，不伪造产出收益。
    /// </summary>
    internal static int OreEndTime(RoleInfo role, GameConfig config)
    {
        int maxTime = WorkerMaxSeconds(config, WorkerLevel(role, config));
        if (maxTime <= 0) return 0;
        int end = Counter(role, OreEndKey);
        return end > 0 ? end : 0;
    }

    internal sealed record MineTaskItem(int Id, double Value, int State);

    /// <summary>
    /// OreWorkerTaskConfig tasktype 394（神魔之躯阶数任务）映射（r213）：
    /// OreWorkerTaskConfig[19/21/23] 的 jump 1976/1379/1380 且 taskDesc 分别含「烈焰魔躯/神光之躯/弑神之力」，
    /// 与 LevelTypeBaseConfig[209/159/160].name 及 MiscConfig.devilBodyType=209/godBodyType=159/killGodType=160 一致；
    /// 阶数取 LevelGrowthHelper 对应 type 的分支 1 等级（0..1000，S127/1 iLevelAttr.getData(role,type,1)）。
    /// 未匹配的 jump/描述返回 0，任务保持未完成，避免误放行升级。
    /// </summary>
    private static readonly (int Jump, int Type)[] GodBodyTaskTypes = [(1976, 209), (1379, 159), (1380, 160)];

    internal static int GodBodyTaskType(GameConfig config, JsonElement task)
    {
        if (IntConfig(task, "tasktype", 0) != 394) return 0;
        int jump = IntConfig(task, "jump", 0);
        string desc = TextConfig(task, "taskDesc");
        foreach ((int expectedJump, int type) in GodBodyTaskTypes)
        {
            if (jump != expectedJump) continue;
            string name = TextConfig(Row(Table(config, "LevelTypeBaseConfig"), type), "name");
            return name.Length > 0 && desc.Contains(name, StringComparison.Ordinal) ? type : 0;
        }
        return 0;
    }

    /// <summary>
    /// OreWorkerTaskConfig[level] 的 tasktype 映射：8=角色显示等级（ExpHelper.DisplayLevel 对齐 Actor.level）、
    /// 211=转生等级（RebirthLevel+ExtraRebirthLevel）、307=大陆等级（MainlandHelper.DailyMainLandLevel）、
    /// 394=神魔之躯阶数（r213：LevelGrowth 209/159/160 分支 1 等级，按 jump/描述映射）。
    /// 未识别的 394 组合返回 0 使任务保持未完成，避免误放行升级。
    /// </summary>
    internal static double TaskProgress(RoleInfo role, GameConfig config, JsonElement task)
    {
        int type = IntConfig(task, "tasktype", 0);
        if (type == 394)
        {
            int growthType = GodBodyTaskType(config, task);
            return growthType == 0 ? 0 : LevelGrowthHelper.Level(role, growthType, 1);
        }
        return type switch
        {
            8 => ExpHelper.DisplayLevel(role),
            211 => role.Game.RebirthLevel + role.Game.ExtraRebirthLevel,
            307 => MainlandHelper.DailyMainLandLevel(role),
            _ => 0
        };
    }

    internal static List<MineTaskItem> TaskItems(RoleInfo role, GameConfig config)
    {
        List<MineTaskItem> result = [];
        int level = WorkerLevel(role, config);
        JsonElement tasks = Row(Table(config, "OreWorkerTaskConfig"), level);
        if (tasks.ValueKind != JsonValueKind.Object) return result;
        foreach (JsonProperty property in tasks.EnumerateObject())
        {
            JsonElement task = property.Value;
            if (task.ValueKind != JsonValueKind.Object) continue;
            int id = IntConfig(task, "idx", 0);
            int target = IntConfig(task, "target", 0);
            int type = IntConfig(task, "tasktype", 0);
            double value = TaskProgress(role, config, task);
            bool supported = type is 8 or 211 or 307 || type == 394 && GodBodyTaskType(config, task) != 0;
            int state = supported && value >= target ? 1 : 0;
            result.Add(new MineTaskItem(id, value, state));
        }
        return result.OrderBy(item => item.Id).ToList();
    }

    /// <summary>
    /// S49/1 postInfo 原始小端 int 协议（主包 MineCC.postInfo）：
    /// int[4] level/mineLv/oreMaxTime/oreEndTime；int incomeCount + (id,count)对（r206 取 BagType.Mine 背包矿石汇总，
    /// 客户端 MinePriceItem 展示矿石图标与数量）；int taskCount + 每项 TaskData{int id, double value, int state}。
    /// </summary>
    internal static byte[] InfoBody(RoleInfo role, GameConfig config, DateTimeOffset now)
    {
        int level = WorkerLevel(role, config);
        int mineLv = HarvestLevelForWorker(config, level);
        int maxTime = WorkerMaxSeconds(config, level);
        int endTime = OreEndTime(role, config);
        List<MineIncomeItem> income = IncomeItems(role, config);
        List<MineTaskItem> tasks = TaskItems(role, config);
        using GameByteWriter writer = new();
        writer.Int(level);
        writer.Int(mineLv);
        writer.Int(maxTime);
        writer.Int(endTime);
        writer.Int(income.Count);
        foreach (MineIncomeItem entry in income)
        {
            writer.Int(entry.Id);
            writer.Int(entry.Count);
        }
        writer.Int(tasks.Count);
        foreach (MineTaskItem task in tasks)
        {
            writer.Int(task.Id);
            writer.Double(task.Value);
            writer.Int(task.State);
        }
        return writer.ToArray();
    }

    internal sealed record UpgradeResult(int OldLevel, int NewLevel, int OldMineLevel, int NewMineLevel,
        int OreMaxTime, int OreEndTime);

    /// <summary>
    /// C49/1 sendBaseProto(1) 升级矿工：校验系统 740 开放、未满 26 级、OreWorkerTaskConfig[当前等级] 全部任务达成
    /// （对齐客户端 MineUpLevelWin.onTouchTap 任一 state==ing 提示"升级任务未完成，无法升级"）。
    /// 成功：mine:level+1、mine:mine-lv=按新等级解锁矿脉（OreHarvestConfig.cond）、mine:ore-end=now+新等级储存上限（上限 0 清除）。
    /// </summary>
    internal static UpgradeResult Upgrade(RoleInfo role, GameConfig config, DateTimeOffset now)
    {
        if (!IsOpen(role, config))
            throw new GameplayException("次元挖矿活动尚未开放。");
        int count = Math.Max(1, TableCount(config, "OreWorkerConfig"));
        int level = WorkerLevel(role, config);
        if (level >= count)
            throw new GameplayException("矿工已达到最高等级。");
        List<MineTaskItem> tasks = TaskItems(role, config);
        if (tasks.Any(item => item.State != 1))
            throw new GameplayException("升级任务未完成，无法升级。");
        int newLevel = level + 1;
        int oldMineLevel = HarvestLevelForWorker(config, level);
        int newMineLevel = HarvestLevelForWorker(config, newLevel);
        int maxTime = WorkerMaxSeconds(config, newLevel);
        long endUnix = maxTime > 0 ? now.ToUnixTimeSeconds() + maxTime : 0;
        int endTime = endUnix <= 0 ? 0 : (int)Math.Min(int.MaxValue, endUnix);
        role.Game.Counters[LevelKey] = newLevel;
        role.Game.Counters[MineLevelKey] = newMineLevel;
        SetCounter(role, OreEndKey, endTime);
        // 新等级开启新的储存周期，已产出次数清零；旧周期已产出的矿石仍在 BagType.Mine 背包可继续出售。
        role.Game.Counters.Remove(ProducedKey);
        return new UpgradeResult(level, newLevel, oldMineLevel, newMineLevel, maxTime, endTime);
    }

    /// <summary>208001/34001 次元矿进入校验：活动 740 开放 + ScenesConfig[34001] cond 条件（等级>=1，type21 limit id14）。</summary>
    internal static void ValidateEntry(RoleInfo role, GameConfig config, SceneInfo map, int conditionIndex)
    {
        if (!IsOpen(role, config))
            throw new GameplayException("次元挖矿活动尚未开放。");
        JsonElement scene = Row(Table(config, "ScenesConfig"), MapSceneId);
        if (scene.ValueKind != JsonValueKind.Object || !scene.TryGetProperty("cond", out JsonElement groups) ||
            groups.ValueKind != JsonValueKind.Array || groups.GetArrayLength() == 0)
            throw new GameplayException("次元矿场景缺少进入条件配置。");
        bool grouped = groups[0].ValueKind == JsonValueKind.Array;
        if (grouped)
        {
            if (conditionIndex <= 0 || conditionIndex > groups.GetArrayLength() ||
                !GameplayConditionHelper.Satisfied(role, config, groups[conditionIndex - 1]))
                throw new GameplayException("尚未满足进入次元矿的条件。");
        }
        else if (!GameplayConditionHelper.Satisfied(role, config, groups))
        {
            throw new GameplayException("尚未满足进入次元矿的条件。");
        }
    }

    internal sealed record MineIncomeItem(int Id, int Count);

    /// <summary>当前矿场待售矿石汇总（BagType.Mine=11 背包按 itemId 合并数量，按 OreRecycleConfig.sort 升序=贵矿在前）。</summary>
    internal static List<MineIncomeItem> IncomeItems(RoleInfo role, GameConfig config)
    {
        JsonElement recycle = Table(config, "OreRecycleConfig");
        return role.Game.Items
            .Where(item => item.EquipSlot < 0 && item.BagType == MineBagType && item.Count > 0)
            .GroupBy(item => item.ItemId)
            .Select(group => new { Id = group.Key, Count = group.Sum(item => item.Count), Sort = SortOf(recycle, group.Key) })
            .OrderBy(row => row.Sort).ThenBy(row => row.Id)
            .Select(row => new MineIncomeItem(row.Id, row.Count))
            .ToList();
    }

    private static int SortOf(JsonElement recycle, int itemId) =>
        Row(recycle, itemId) is { ValueKind: JsonValueKind.Object } row ? IntConfig(row, "sort", 0) : 0;

    /// <summary>矿脉配置行（OreHarvestConfig[mineLv]）。</summary>
    internal static JsonElement HarvestRow(GameConfig config, int mineLv) =>
        Row(Table(config, "OreHarvestConfig"), mineLv);

    /// <summary>OreHarvestConfig[mineLv].time 产出周期秒（配置 20 级均为 10 秒，缺失保底 10 秒）。</summary>
    internal static int HarvestSeconds(GameConfig config, int mineLv)
    {
        int time = IntConfig(HarvestRow(config, mineLv), "time", DefaultHarvestSeconds);
        return time > 0 ? time : DefaultHarvestSeconds;
    }

    /// <summary>
    /// 当前储存周期已过去的可产出时间：与主包 MineCC.time 同口径 clamp(now-(oreEndTime-oreMaxTime),0,oreMaxTime)。
    /// oreMaxTime=0（Lv1 无储存）或未写 oreEndTime 时为 0，不产出。
    /// </summary>
    internal static int ElapsedSeconds(RoleInfo role, GameConfig config, DateTimeOffset now)
    {
        int level = WorkerLevel(role, config);
        int maxTime = WorkerMaxSeconds(config, level);
        if (maxTime <= 0) return 0;
        int endTime = OreEndTime(role, config);
        if (endTime <= 0) return 0;
        long start = (long)endTime - maxTime;
        long elapsed = now.ToUnixTimeSeconds() - start;
        if (elapsed <= 0) return 0;
        return (int)Math.Min(elapsed, maxTime);
    }

    /// <summary>当前储存储存上限内应已产出的次数（elapsed / OreHarvestConfig[mineLv].time）。</summary>
    internal static int ExpectedProduced(RoleInfo role, GameConfig config, DateTimeOffset now)
    {
        int elapsed = ElapsedSeconds(role, config, now);
        if (elapsed <= 0) return 0;
        return elapsed / HarvestSeconds(config, MineLevel(role, config));
    }

    /// <summary>是否有待发放矿石（登录补产与在线每秒检查共用；无变化不提交事务）。</summary>
    internal static bool HasPending(RoleInfo role, GameConfig config, DateTimeOffset now) =>
        ExpectedProduced(role, config, now) > Math.Max(0, Counter(role, ProducedKey));

    internal sealed record AdvanceResult(int NewProduced, List<int> ItemIds);

    /// <summary>读取 OreHarvestConfig[mineLv].reward2 的矿石候选池（id + drop 万分比权重）与总权重。</summary>
    private static (List<(int Id, int Weight)> Pool, int TotalWeight) OrePool(GameConfig config, int mineLv)
    {
        List<(int Id, int Weight)> pool = [];
        JsonElement harvest = HarvestRow(config, mineLv);
        if (harvest.ValueKind == JsonValueKind.Object && harvest.TryGetProperty("reward2", out JsonElement rewards) &&
            rewards.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement reward in rewards.EnumerateArray())
            {
                int id = IntConfig(reward, "id", 0);
                int weight = IntConfig(reward, "drop", 0);
                if (id > 0 && weight > 0) pool.Add((id, weight));
            }
        }
        return (pool, pool.Sum(entry => entry.Weight));
    }

    /// <summary>按 drop 权重从矿石池抽取一件矿石（行为与 r208 Advance 一致，末项作为数值兜底）。</summary>
    private static int PickOre(List<(int Id, int Weight)> pool, int totalWeight)
    {
        int roll = Random.Shared.Next(totalWeight);
        int picked = pool[^1].Id;
        foreach ((int id, int weight) in pool)
        {
            if (roll < weight) { picked = id; break; }
            roll -= weight;
        }
        return picked;
    }

    /// <summary>
    /// 矿脉产出（r208：按绝对时间累积，不限当前地图，调用方负责开放/在线/登录时机）：
    /// 按 elapsed=clamp(now-(oreEndTime-oreMaxTime),0,oreMaxTime) 推导应在 OreHarvestConfig[mineLv].time 秒
    /// 间隔产出次数（达到储存上限 oreMaxTime 后封顶，不越过周期终点），与 mine:produced 差值逐次按 reward2 的
    /// drop 万分比权重抽取矿石（681101..681116），经 BagHelper.Add 放入 BagType.Mine=11 背包
    /// （矿石堆叠上限 ItemConfig.overlayCount=9999、容器容量 1000 格）；每次产出成功才递增 mine:produced，
    /// 容器/背包不足时停止后续产出，不抛出以保留已产出矿石。未开放时直接返回当前已产计数。
    /// </summary>
    internal static AdvanceResult Advance(RoleInfo role, GameConfig config, DateTimeOffset now)
    {
        List<int> added = [];
        if (!IsOpen(role, config)) return new AdvanceResult(Counter(role, ProducedKey), added);
        int expected = ExpectedProduced(role, config, now);
        int produced = Math.Max(0, Counter(role, ProducedKey));
        if (expected <= produced) return new AdvanceResult(produced, added);
        (List<(int Id, int Weight)> pool, int totalWeight) = OrePool(config, MineLevel(role, config));
        if (pool.Count == 0 || totalWeight <= 0) return new AdvanceResult(produced, added);
        while (produced < expected)
        {
            int picked = PickOre(pool, totalWeight);
            try
            {
                BagHelper.Add(role, config, picked, 1, MineBagType, bind: true);
            }
            catch (GameplayException)
            {
                break;
            }
            produced++;
            added.Add(picked);
        }
        role.Game.Counters[ProducedKey] = produced;
        return new AdvanceResult(produced, added);
    }

    internal const string HoeUseTypeEnvironment = "WEBGAME_MINE_HOE_DISABLE";
    internal const int HoeUseType = 60;
    private static readonly int[] HoeItemIds = [681201, 681202, 681203, 681204];

    /// <summary>
    /// 识别次元矿场矿锄（r219）：ItemConfig useType=60 且 useArg 为秒数，本地配置仅 681201..681204 四条
    /// （黑铁矿锄 3600 / 黄铜矿锄 7200 / 白银矿锄 10800 / 黄金矿锄 14400 秒，desc「立即获得N小时的挖矿收益」）。
    /// 其他 useType=60 道具或参数缺失返回 false，由调用方拒绝并保留物品。
    /// </summary>
    internal static bool IsMiningHoe(GameConfig config, int itemId)
    {
        if (!HoeItemIds.Contains(itemId)) return false;
        if (!config.Table("ItemConfig").TryGetProperty(itemId.ToString(CultureInfo.InvariantCulture), out JsonElement entry))
            return false;
        return IntConfig(entry, "useType", -1) == HoeUseType && IntConfig(entry, "useArg", 0) > 0;
    }

    internal sealed record HoeResult(int MineLevel, int Seconds, int ItemCount, int Produced,
        List<int> ItemIds, Dictionary<int, int> Ores);

    /// <summary>
    /// 使用矿锄（r219 useType=60）：
    /// - 校验系统 740 开放（OpenSystems 含 740 或测试 WEBGAME_MINE_OPEN=1/0）与数量 1..500；
    /// - 收益周期数 = 每件 useArg 秒 / OreHarvestConfig[mineLv].time（配置均为 10 秒，1 小时=360 次，4 小时=1440 次），
    ///   每件独立计算并乘以使用数量；按当前矿脉 Lv 的 reward2 drop 万分比权重逐次抽取矿石入 BagType.Mine=11 背包，
    ///   不推进 mine:produced（额外收益不占用自然储存周期，也不修改 mine:ore-end），矿石容器/堆叠上限与自然产出一致；
    /// - 矿石背包空间不足时抛出 GameplayException，由外层道具候选事务整体回滚（道具消耗、数量次数均不落地）。
    /// </summary>
    internal static HoeResult UseHoe(RoleInfo role, GameConfig config, JsonElement entry, int count)
    {
        if (Environment.GetEnvironmentVariable(HoeUseTypeEnvironment)?.Trim() == "1")
            throw new GameplayException("矿锄使用开关已关闭，物品已保留。");
        if (!IsOpen(role, config))
            throw new GameplayException("次元挖矿活动尚未开放，矿锄已保留。");
        if (count is < 1 or > 500)
            throw new GameplayException("矿锄使用数量无效，物品已保留。");
        if (entry.ValueKind != JsonValueKind.Object || IntConfig(entry, "useType", -1) != HoeUseType ||
            !entry.TryGetProperty("useArg", out JsonElement argument) || !argument.TryGetInt32(out int seconds) ||
            seconds <= 0)
            throw new GameplayException("矿锄配置参数无效，物品已保留。");
        int mineLv = MineLevel(role, config);
        (List<(int Id, int Weight)> pool, int totalWeight) = OrePool(config, mineLv);
        if (pool.Count == 0 || totalWeight <= 0)
            throw new GameplayException("当前矿脉没有可获得的挖矿收益，矿锄已保留。");
        int perItem = seconds / HarvestSeconds(config, mineLv);
        if (perItem <= 0)
            throw new GameplayException("矿锄时长不足一个矿脉产出周期，矿锄已保留。");
        int rounds = checked(perItem * count);
        List<int> added = new(rounds);
        Dictionary<int, int> ores = [];
        for (int index = 0; index < rounds; index++)
        {
            int picked = PickOre(pool, totalWeight);
            try
            {
                BagHelper.Add(role, config, picked, 1, MineBagType, bind: true);
            }
            catch (GameplayException)
            {
                throw new GameplayException("矿石背包空间不足，矿锄已保留。");
            }
            added.Add(picked);
            ores[picked] = ores.GetValueOrDefault(picked) + 1;
        }
        return new HoeResult(mineLv, seconds, count, rounds, added, ores);
    }

    internal sealed record SellReward(int Type, int Id, int Count);

    internal sealed record SellResult(int SoldCount, List<int> SoldItemIds, List<SellReward> Rewards);

    /// <summary>
    /// C49/2 sendBaseProto(2) 出售矿石：扫描 BagType.Mine=11 背包中 OreRecycleConfig 已配置的矿石（681101..681116、
    /// 21160..21171、681113..681116），按 awards（type/id/count）汇总全部回收奖励，移除矿石后经 RewardHelper.Apply 发奖
    /// （灵符 33 进货币、宝箱 21180..21191 进主背包）。没有可出售矿石时拒绝且无副作用。
    /// </summary>
    internal static SellResult Sell(RoleInfo role, GameConfig config, DateTimeOffset now)
    {
        if (!IsOpen(role, config))
            throw new GameplayException("次元挖矿活动尚未开放。");
        if (!IsMap(role.InstanceId, role.MapId))
            throw new GameplayException("只有进入次元矿场后才能出售矿石。");
        JsonElement recycle = Table(config, "OreRecycleConfig");
        Dictionary<(int Type, int Id), int> merged = [];
        List<ItemInfo> sold = [];
        List<int> soldIds = [];
        foreach (ItemInfo item in role.Game.Items.Where(item => item.EquipSlot < 0 && item.BagType == MineBagType && item.Count > 0))
        {
            JsonElement row = Row(recycle, item.ItemId);
            if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("awards", out JsonElement awards) ||
                awards.ValueKind != JsonValueKind.Array)
                continue;
            foreach (JsonElement award in awards.EnumerateArray())
            {
                int type = IntConfig(award, "type", -1);
                int id = IntConfig(award, "id", 0);
                int count = IntConfig(award, "count", 0);
                if ((type is not (0 or 1)) || id <= 0 || count <= 0)
                    throw new GameplayException("矿石回收奖励配置无效。");
                long next = merged.GetValueOrDefault((type, id)) + (long)count * item.Count;
                if (next > int.MaxValue) throw new GameplayException("矿石回收奖励数量过大。");
                merged[(type, id)] = (int)next;
            }
            sold.Add(item);
            for (int i = 0; i < item.Count; i++) soldIds.Add(item.ItemId);
        }
        if (sold.Count == 0)
            throw new GameplayException("没有可出售的矿石。");
        List<SellReward> rewardList = merged.OrderBy(pair => pair.Key.Type).ThenBy(pair => pair.Key.Id)
            .Select(pair => new SellReward(pair.Key.Type, pair.Key.Id, pair.Value)).ToList();
        int soldCount = sold.Sum(item => item.Count);
        foreach (ItemInfo item in sold) role.Game.Items.Remove(item);
        RewardHelper.Apply(role, config, rewardList.Select(reward =>
            new RewardInfo(reward.Type, reward.Id, (long)reward.Count)));
        return new SellResult(soldCount, soldIds, rewardList);
    }

    /// <summary>S49/4 postDropItems 原始小端 int：int count + count 个矿石 itemId（主包 MineCC.postDropItems 读取）。</summary>
    internal static byte[] DropItemsBody(IEnumerable<int> itemIds)
    {
        int[] ids = itemIds.ToArray();
        using GameByteWriter writer = new();
        writer.Int(ids.Length);
        foreach (int id in ids) writer.Int(id);
        return writer.ToArray();
    }

    /// <summary>S49/3 postSellResult 原始小端 int：int（MineCC.postSellResult 仅 readInt，MinePanel 刷新背包）。</summary>
    internal static byte[] SellResultBody(int soldCount)
    {
        using GameByteWriter writer = new();
        writer.Int(soldCount);
        return writer.ToArray();
    }

    /// <summary>
    /// S49/2 postBarrage 出售弹幕（r209，主包 MineCC.postBarrage → new MineBarrageData(t)）：
    /// 原始小端正文先写 String name（GameByteArray.readString：小端 UTF8 长度 + 内容 + 零字节，对齐 GameByteWriter.String），
    /// 再写 int count + 每项 int id,int count（客户端 ConfigFunItem.getGoodsType(id) 推导奖励类型并生成 RewardData，
    /// MineBarrageItem 以「$$出售矿石，获得了」+ MinePriceItem(图标/数量) 和「和」拼接滚动展示）。
    /// </summary>
    internal static byte[] BarrageBody(string name, IEnumerable<SellReward> rewards)
    {
        SellReward[] items = rewards.ToArray();
        using GameByteWriter writer = new();
        writer.String(name ?? "");
        writer.Int(items.Length);
        foreach (SellReward reward in items)
        {
            writer.Int(reward.Id);
            writer.Int(reward.Count);
        }
        return writer.ToArray();
    }

    /// <summary>
    /// S49/5 postAward 原始小端 int：int count + 每项 int type,int id,int count（MineCC.postAward readInts(3) 后
    /// RewardData.create(id,count,type) 并排序打开 OpenBoxAwardWin）。
    /// </summary>
    internal static byte[] AwardBody(IEnumerable<SellReward> rewards)
    {
        SellReward[] items = rewards.ToArray();
        using GameByteWriter writer = new();
        writer.Int(items.Length);
        foreach (SellReward reward in items)
        {
            writer.Int(reward.Type);
            writer.Int(reward.Id);
            writer.Int(reward.Count);
        }
        return writer.ToArray();
    }

    /// <summary>只读诊断摘要：并入 /api/dimension-lode/status 的 mine 节点（GET /api 仍 37 个）。</summary>
    internal static object Status(GameConfig config)
    {
        List<object> hoes = [];
        JsonElement itemTable = Table(config, "ItemConfig");
        if (itemTable.ValueKind == JsonValueKind.Object)
        {
            foreach (int hoeId in HoeItemIds)
            {
                if (!itemTable.TryGetProperty(hoeId.ToString(CultureInfo.InvariantCulture), out JsonElement entry)) continue;
                hoes.Add(new
                {
                    itemId = hoeId,
                    name = TextConfig(entry, "name"),
                    useType = IntConfig(entry, "useType", 0),
                    useArgSeconds = IntConfig(entry, "useArg", 0),
                    hours = IntConfig(entry, "useArg", 0) / 3600,
                    recognized = IsMiningHoe(config, hoeId)
                });
            }
        }
        List<object> harvest = [];
        JsonElement harvestTable = Table(config, "OreHarvestConfig");
        if (harvestTable.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in harvestTable.EnumerateObject()
                         .OrderBy(pair => int.TryParse(pair.Name, out int key) ? key : int.MaxValue))
            {
                JsonElement row = property.Value;
                harvest.Add(new
                {
                    lv = IntConfig(row, "lv", 0),
                    cond = IntConfig(row, "cond", 0),
                    showCond = IntConfig(row, "showCond", 0),
                    time = IntConfig(row, "time", 0),
                    rewardCount = row.TryGetProperty("reward2", out JsonElement rewards) &&
                                  rewards.ValueKind == JsonValueKind.Array ? rewards.GetArrayLength() : 0
                });
            }
        }
        List<object> workers = [];
        JsonElement workerTable = Table(config, "OreWorkerConfig");
        if (workerTable.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in workerTable.EnumerateObject()
                         .OrderBy(pair => int.TryParse(pair.Name, out int key) ? key : int.MaxValue))
            {
                int level = int.TryParse(property.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
                    ? parsed : 0;
                JsonElement row = property.Value;
                workers.Add(new
                {
                    level = IntConfig(row, "lv", level),
                    oreMaxSeconds = WorkerMaxSeconds(config, level),
                    showId = IntConfig(row, "showId", 0),
                    recycleLimit = row.TryGetProperty("recycleLimit", out JsonElement limit) ? limit.Clone() : (JsonElement?)null
                });
            }
        }
        List<object> workerTasks = [];
        JsonElement taskTable = Table(config, "OreWorkerTaskConfig");
        if (taskTable.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in taskTable.EnumerateObject()
                         .OrderBy(pair => int.TryParse(pair.Name, out int key) ? key : int.MaxValue))
            {
                List<object> items = [];
                if (property.Value.ValueKind == JsonValueKind.Object)
                    foreach (JsonProperty task in property.Value.EnumerateObject())
                    {
                        JsonElement row = task.Value;
                        items.Add(new
                        {
                            idx = IntConfig(row, "idx", 0),
                            tasktype = IntConfig(row, "tasktype", 0),
                            target = IntConfig(row, "target", 0),
                            lv = IntConfig(row, "lv", 0),
                            jump = IntConfig(row, "jump", 0),
                            taskDesc = TextConfig(row, "taskDesc")
                        });
                    }
                workerTasks.Add(new
                {
                    level = int.TryParse(property.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int key) ? key : 0,
                    tasks = items
                });
            }
        }
        return new
        {
            systemId = SystemId,
            packageId = PackageId,
            packageName = "Mine",
            clientSystem = "MineCC（regNetMsg 1..5，PackageID.Mine=49；DimensionLodeCC 为同包 6..17）",
            implemented = true,
            map = new
            {
                instanceId = MapInstanceId,
                sceneId = MapSceneId,
                instanceType = 43,
                mapFile = "map20050",
                openCond = "ScenesConfig[34001].cond type21 limit id14(显示等级)>=1 + OpenSystems 含 740",
                enterProtocol = "C1/68 EnterMapAsync(fbId=208001,sceneId=34001,condIndex)"
            },
            openEnvironment = OpenEnvironment,
            config = new
            {
                harvestCount = harvest.Count,
                workerCount = workers.Count,
                workerTaskCount = workerTasks.Count,
                recycleCount = TableCount(config, "OreRecycleConfig"),
                allRedNum = IntConfig(Table(config, "OreBaseConfig"), "allRedNum", 80),
                internalRedNum = IntConfig(Table(config, "OreBaseConfig"), "internalRedNum", 50),
                oreLimit = IntConfig(Table(config, "OreBaseConfig"), "oreLimit", 3),
                enterReward = Table(config, "OreBaseConfig") is { ValueKind: JsonValueKind.Object } baseRow &&
                              baseRow.TryGetProperty("enterReward", out JsonElement enter) ? enter.Clone() : (JsonElement?)null,
                hoeUseType = HoeUseType,
                hoeDisableEnvironment = HoeUseTypeEnvironment,
                hoes,
                harvest,
                workers,
                workerTasks
            },
            protocols = new
            {
                rawInt = true,
                c2s = new[] { 1, 2 },
                implementedC2s = new[] { 1, 2 },
                pendingC2s = Array.Empty<int>(),
                s2c = new[] { 1, 2, 3, 4, 5 },
                implementedS2c = new[] { 1, 2, 3, 4, 5 },
                pendingS2c = Array.Empty<int>(),
                s49_1 = "原始小端 int：level,mineLv,oreMaxTime,oreEndTime；incomeCount + (id,count)*（BagType.Mine 矿石汇总）；taskCount + (id,double value,state)*（state 0=ing 1=canGet）",
                s49_2 = "原始小端正文：String name（小端 UTF8 长度+内容+零字节）+ int count + 每项 int id,count（MineCC.postBarrage→MineBarrageData{name,awards}；MineBarrageItem 展示「name出售矿石，获得了」+ MinePriceItem 图标数量）",
                s49_3 = "原始小端 int：售出矿石总件数（MineCC.postSellResult 仅 readInt，MinePanel 刷新背包）",
                s49_4 = "原始小端 int：int count + count 个矿石 itemId（postDropItems 触发 MinePanel.onDropItem 飞入矿石背包）",
                s49_5 = "原始小端 int：int count + 每项 int type,id,count（postAward 按 RewardData.create 打开 OpenBoxAwardWin）",
                note = "r205 接入 S49/1 与 C49/1；r206 接入 C49/2 出售→S49/3+S49/5、矿脉每 time=10 秒产出→S49/4+BagType.Mine=11 背包与 S49/1 income 待售汇总；r207 接入 C1/4 原生退出 208001/34001 返回盟重省；r208 接入按绝对时间累积（登录离线补产/在线任意地图补产/储存上限 clamp）；r209 接入 S49/2 postBarrage 出售弹幕（同场景广播 + 出售者回送，全部 49/1..5 已实现）；r213 接入 OreWorkerTaskConfig tasktype 394 神魔之躯阶数（LevelGrowth 209/159/160 分支 1 等级），Lv19/21/23→20/22/24 矿工升级任务可达成；r219 接入 ItemConfig useType=60 矿锄（681201..681204，useArg 3600/7200/10800/14400 秒）立即获得当前矿脉产出的矿石。"
            },
            rules = new Dictionary<string, string>
            {
                ["info"] = "进入 208001/34001 或 C49/1 升级成功后下发 S49/1：level 取 Counters mine:level（默认1，上限 OreWorkerConfig 26 级）；mineLv 由 OreHarvestConfig cond<=level 的最高矿脉等级推导（Lv1→1、Lv2→2、Lv7→6、Lv26→20）；oreMaxTime 解析 OreWorkerConfig[level].specAttrStr 储存上限（Lv1=0、Lv2=900、Lv26=86400）；oreEndTime 取 Counters mine:ore-end（升级到上限>0 时写 now+oreMaxTime，否则 0）；income 为 BagType.Mine 背包矿石按 itemId 汇总（按 OreRecycleConfig.sort 升序），空时客户端 getIncome 回退 33×0。",
                ["upgrade"] = "C49/1 sendBaseProto(1) 空包：校验系统740开放、level<26、OreWorkerTaskConfig[level] 全部任务达成（tasktype 8=ExpHelper.DisplayLevel、211=转生、307=MainlandHelper.DailyMainLandLevel、394=神魔之躯阶数 r213：jump 1976/1379/1380→LevelGrowth 209 烈焰魔躯/159 神光之躯/160 弑神之力 分支1等级，taskDesc 须含 LevelTypeBaseConfig.name；未识别的 394 保持 ing 拒绝）；成功后 mine:level+1、mine:mine-lv 重算、mine:ore-end=now+新上限（上限0清除）、mine:produced 清零重开储存周期，重发 S49/1（客户端 MineUpLevelWin 观察 postInfo 刷新并在 mineLv 增大时弹 MineActivationWin）。",
                ["godBodyTask"] = "r213 tasktype 394 神魔之躯阶数：OreWorkerTaskConfig[19][2]/[21][2]/[23][2] 的 jump 1976/1379/1380 与 taskDesc「烈焰魔躯/神光之躯/弑神之力达到600阶」映射到 LevelGrowth type 209/159/160（LevelTypeBaseConfig[209/159/160].name 与 MiscConfig.devilBodyType=209/godBodyType=159/killGodType=160；系统 890/698/699 按大陆>=11/13/14 真实评估），进度取 LevelGrowthHelper.Level(role, type, 1)（即 S127/1 下发的分支 1 等级 0..1000）；S49/1 TaskData.value 为该等级、state=value>=target(600) ? 1 : 0；升级校验使用同一 progress，低于 600 拒绝且无副作用。",
                ["produce"] = "r208 按绝对时间累积（与主包 MineCC.time=clamp(now-(oreEndTime-oreMaxTime),0,oreMaxTime) 同口径）：elapsed=clamp(now-(oreEndTime-oreMaxTime),0,oreMaxTime) 达到储存上限 oreMaxTime 后封顶；应在产出次数=elapsed/OreHarvestConfig[mineLv].time（配置 20 级均为 10 秒）；与 Counters mine:produced 差值逐次按 reward2 的 drop 万分比权重随机抽取矿石 681101..681116，经 BagHelper.Add(itemId,1,BagType.Mine=11) 入矿石背包（overlayCount=9999、容器 BagCapacityConfig[11]=1000 格），成功后递增 mine:produced。在线任意地图（矿场/城镇/其他）非机器人角色每秒检查，有待产出即提交：位于 208001/34001 推送 S49/4 postDropItems + S49/1，非矿场仅提交（S3/3/S3/4 背包差分同步）；容器满时停止。",
                ["offlineProduce"] = "r208 登录补产：选角进入游戏（LoginHandler.EnterGameAsync）提交事务内，若 740 开放（OpenSystems 含 740 或 WEBGAME_MINE_OPEN=1）且 HasPending，则对该角色矿工储存周期执行 MineHelper.Advance，把离线/停机期间按 elapsed 应产出的矿石补入 BagType.Mine=11 背包并在 mine:produced 记账，随后登录全量 S3/1 bag=11 下发；主城/矿场任意位置均可补产，Lv1（oreMaxTime=0）或未写 mine:ore-end 不产，740 关闭（WEBGAME_MINE_OPEN=0 或未开放 740）不补产。",
                ["sell"] = "C49/2 sendBaseProto(2) 空包：校验系统740开放且位于 208001/34001；扫描 BagType.Mine=11 中 OreRecycleConfig 已配置矿石（681101..681116→灵符 33×50..1000、21160..21171→宝箱 21180..21191、681113..681116→灵符 33×600..1000），按 awards 汇总回收奖励、移除全部矿石并 RewardHelper.Apply 发奖；成功后依次推送 S49/3 postSellResult（售出总件数）+ S49/5 postAward（type,id,count 奖励列表，客户端排序展示 OpenBoxAwardWin）+ S49/1（income 清空）；无可出售矿石/不在矿场/未开放时拒绝且无副作用。",
                ["income"] = "S49/1 incomeCount+(id,count) 取 BagType.Mine 背包矿石汇总；红点沿用客户端 isIncomeMax：oreMaxTime>0 && time>=oreMaxTime*OreBaseConfig.allRedNum(80)/100 && level!=1；MineRedPoint.postSell 另用 internalRedNum(50)。",
                ["oreMaxTime"] = "OreWorkerConfig 26 级 specAttrStr 解析：Lv1 00:00:00=0、Lv2 00:15:00=900、Lv3 00:30:00=1800、Lv4 00:45:00=2700、Lv5 01:00:00=3600、Lv6 7200、Lv7 14400、Lv8 21600、Lv9 25200、Lv10 28800、Lv11 32400、Lv12 36000、Lv13 39600、Lv14 43200、Lv15 46800、Lv16 50400、Lv17 54000、Lv18 57600、Lv19 61200、Lv20 64800、Lv21 68400、Lv22 72000、Lv23 75600、Lv24 79200、Lv25 82800、Lv26 86400。",
                ["mineLv"] = "OreHarvestConfig 20 级矿脉 cond 门槛：1,2,3,4,5,7,9,11,13,15,16,17,18,19,20,21,22,23,24,25；showCond 1..21 为客户端 MinePanel/MineShowWin 显示门槛。",
                ["bag"] = "BagType.Mine=11（主包 BagType.Mine=11）仅接受 ItemConfig.bagType=11 矿石（BagHelper.IsMineBagItem），容量 BagCapacityConfig[11].baseSize=1000；登录 SendInventoryAsync 全量下发 S3/1 bag=11，提交差分 S3/3/S3/4/S3/2 按 BagType=11 更新。",
                ["exit"] = "C1/4 原生退出（r207）：角色位于 208001/34001 时经 DragonDungeonLifecycleHandler.ExitDragonDungeonAsync → TryExitMineAsync 返回盟重省 50003/7003（Hp<=0 时按主城复活补齐），保留 mine:level/mine:mine-lv/mine:ore-end/mine:produced 与 BagType.Mine=11 矿石；其他地图 C1/4 仍按既有个人副本/公共地图流程处理。",
                ["barrage"] = "r209 S49/2 postBarrage 出售弹幕：C49/2 出售成功提交后，以 MineHelper.BarrageBody(after.Name, sell.Rewards) 编码「String name + int count + (int id,int count)*」（与主包 GameByteArray.readString 小端 UTF8 长度+零字节、MineBarrageData{name,awards} 及 ConfigFunItem.getGoodsType(id) 推导类型一致），先经 BroadcastSceneAsync 广播给 208001/34001 同场景其他在线玩家（排除离线机器人、sender 由场景群发跳过），再单独发送给出售者会话自身；随后依次推送 S49/3 postSellResult、S49/5 postAward、S49/1。客户端 MineCC.postBarrage 解析后经 MessageCenter 派发，打开 MinePanel 时 MineBarrageView 监听 sys.postBarrage 滚动展示「$$出售矿石，获得了」+ 奖励 MinePriceItem 图标数量（OreBaseConfig.barrageSpeed=10/row=3/rowHeight=15 仅客户端动画参数）。",
                ["hoe"] = "r219 ItemConfig useType=60 矿锄（681201 黑铁矿锄/681202 黄铜矿锄/681203 白银矿锄/681204 黄金矿锄，useArg=3600/7200/10800/14400 秒，desc「立即获得N小时的挖矿收益」）：C3/8 或 C3/14 使用经 ItemUseHelper 分流到 MineHelper.UseHoe，校验系统740开放（WEBGAME_MINE_OPEN=0 或 740 未开放拒绝并保留物品；WEBGAME_MINE_HOE_DISABLE=1 亦可强制拒绝测试）、数量 1..500；收益周期数=useArg/OreHarvestConfig[mineLv].time（10 秒/周期；1h=360、2h=720、3h=1080、4h=1440 件），按当前矿脉等级（OreHarvestConfig cond<=mine:level 推导的 mineLv）reward2 drop 万分比权重逐次抽矿并用 BagHelper.Add(..., BagType.Mine=11, bind=true) 入矿石背包；不推进 mine:produced、不改 mine:ore-end、不扣储存周期；矿石容器满时整笔候选回滚（矿锄不消耗）。使用成功提交后 S3/14 postUseItemBack 以 DisplayRewards 展示获得矿石（type=1,id=矿石,count，不重复入账）；角色位于 208001/34001 时追加推送 S49/1 postInfo 刷新 income；服务端日志 r219。"
            },
            notImplemented = new[]
            {
                "OreBaseConfig.enterReward 4 项（21158/274601/33/1 各1）在主包仅由 DimensionLodeEnterPanel 展示，发放时机无客户端消费证据，未自动发放；jump 跳转/跨服战斗 208002 未实现。",
                "地图 34001 采矿采集物实体与矿石掉落飞入动画（仅 S49/4 发包触发客户端 MinePanel.onDropItem）未实现；S49/2 出售弹幕已在 r209 接入，离线/登录即补产与在线任意地图累积已在 r208 接入，C1/4 原生退出已在 r207 接入；矿锄 useType=60（681201..681204）已在 r219 接入并静音无头实测。"
            },
            onlineBasis = "本地 1460 decoded-config：OreBaseConfig（crossFbId=208001/crossWarId=208002/openDay=2/openMainland=7/allRedNum=80/internalRedNum=50/oreLimit=3/enterReward 4 项/privilegeItems 681210→jump1099/jump 1044等）；InstanceConfig[208001] type=43/cross=1/isPublic=1/scenes=[34001]；ScenesConfig[34001] map20050 cond [[type21 limit id14>=1]]；OreWorkerConfig 26 级（lvName/showId/attr/specAttrStr 储存上限/recycleLimit 33×3000000）；OreWorkerTaskConfig 25 档（1:角色30级；2:角色1000级+转生10；16:主线到11大陆；19:角色15000级+猎魔600；25:主线到15大陆）；OreHarvestConfig 20 矿脉（time=10 秒、reward2 drop 万分比：lv1 681102×6222+681101×3778）；OreRecycleConfig 26 项（681101..681116→灵符 33×50..1000；681113..681116→33×600..1000；21160..21171→宝箱 21180..21191）；BagCapacityConfig[11] baseSize/maxSize=1000；ItemConfig 矿石 bagType=11 overlayCount=9999。同版本主包 MineCC（模块 516061、sysId=PackageID.Mine=49、regNetMsg 1 postInfo/2 postBarrage/3 postSellResult/4 postDropItems/5 postAward、sendBaseProto(1) sendUpLevel/sendBaseProto(2) sendSell、time=clamp(now-(oreEndTime-oreMaxTime),0,oreMaxTime)、getCanUpLv 任一 state==ing 禁止升级、isIncomeMax/time>=oreMaxTime*80% 红点、postInfo 读 income (id,count)、postSellResult 读 1 int、postDropItems 读 count+ids、postAward 读 count+(type,id,count) 并150ms 后按 OreRecycleConfig.sort 打开 OpenBoxAwardWin、postBarrage MineBarrageData{name,count+(id,count)}）；TaskData=id(int)/value(double)/state(int)；MinePanel（updateBag 用 iBag.getItemsByBagType(BagType.Mine=11)、onDropItem 飞入矿石、btnSell→sendSell、incomeList 用 sys.income 为空回退 33×0）/MinePriceItem（imgIcon=data.id, labCount=x data.count）/MineUpLevelWin/MineActivationWin/MineShowWin/MineTab；DimensionLodeEnterPanel.onGoBtn 经 C1/68 sendEnterFb(208001,34001,condIndex) 进入 34001。r206 未登录线上 9377、未写线上、未触碰线上只读 Edge 9237 与驱动日志、未做 CDP 探针。r208 依据：MineCC.time getter 按绝对时间 clamp(now-(oreEndTime-oreMaxTime),0,oreMaxTime)，OreWorkerConfig.specAttrStr 为储存上限而非在线采矿上限，矿工储存进度与玩家所在地图/在线无关。r208 未登录线上 9377、未写线上、未触碰线上只读 Edge 9237 与驱动日志、未做 CDP 探针。r209 依据：同版本主包模块 516061 MineCC.regNetMsg(2, postBarrage)→postBarrage(t){return new MineBarrageData(t)}；199728 MineBarrageData 读 String name=readString()（GameByteArray 模块 572295：readString=readUTF()+position+1，writeString=writeUTF(t)+writeByte(0)，GameByteWriter.String 同格式）后读 int count + 每项 int id,int count 并经 ConfigFunItem.getGoodsType(id) 生成 RewardData；908865/892592 MineBarrageView.createChildren 调用 setBase 读 OreBaseConfig.barrageSpeed=10/rowHeight=15/row=3，observe(this.sys.postBarrage, updateBarrage) 以 3 行滚动池展示；132038 MineBarrageItem.dataChanged 调用 langF(\"$$出售矿石，获得了\", data.name) 并按 data.awards 逐项创建 MinePriceItem（604227：imgIcon=AssetMgr.getItemRes(data.id)、labCount=\"x\"+data.count）并以「和」连接；618680 MinePanel.open 创建 barrage/mining/dialog 子视图并在 close 时 reset，onDropItem/flyToBag 使用 OreBaseConfig.flyPos/distance/dropSpeed/flySpeed 播放矿石飞入。r209 未登录线上 9377、未写线上、未触碰线上只读 Edge 9237 与驱动日志、未做 CDP 探针。r213 依据：本地 1460 decoded-config OreWorkerTaskConfig[19][2]/[21][2]/[23][2] 为 tasktype 394 jump 1976/1379/1380 target 600 lv 19/21/23 taskDesc 烈焰魔躯/神光之躯/弑神之力达到600阶；LevelTypeBaseConfig[209/159/160] name=烈焰魔躯/神光之躯/弑神之力 sysLimit=890/698/699；MiscConfig.devilBodyType=209/godBodyType=159/killGodType=160；LevelTemplate209/159/160 分支 1 含 0..1000 层（level 字段、600 层 attrs 172=255150000/173/34 等）与分支 2..5 的 levelTypeLimit [[209/159/160,1,200/400/800/1000]]；OpenSystemConfig 890 大陆(165)>=11、698>=13、699>=14；同版本主包 899855 GodBodyCC（MiscConfig.godBodyType、getCfg 读 LevelTemplate159[type][t][e]）、508362 KillGodCC（killGodType、LevelTemplate160）、770789 DevilBodyCC（devilBodyType、LevelTemplate209）均经 iLevelAttr.getData(role,type,id) 读取 S127/1 成长等级；主包 516061 MineCC postInfo 读 TaskData{id,value(double),state}、getTaskList 显示 \"value/target\"、getCanUpLv 任一 state==ing 禁止升级、MainTaskTap.dealTapMainTask 按 OreWorkerTaskConfig[i.level][o.id].jump 经 GlobalFun.gainItemTap 跳转。r213 未登录线上 9377、未写线上、未触碰线上只读 Edge 9237 与驱动日志、未做 CDP 探针。r219 依据：本地 1460 decoded-config ItemConfig[681201..681204] 为「黑铁矿锄/黄铜矿锄/白银矿锄/黄金矿锄」，useType=60，useArg=3600/7200/10800/14400（秒），desc「使用后…立即获得1/2/3/4个小时的挖矿收益」，overlayCount=999；同版本主包 ItemUseType 枚举（模块内 e.ItemUseType）无 60 的专属分支，矿锄走客户端通用使用流程 C3/8 sendUseItem(itemId,count,bagType)/C3/14 sendUseItemByUid，由服务端权威发放；S3/14 postUseItemBack 读剩余数+奖励列表并打开 BoxAwardWin（useShowArr / mergeItemRewardDatas）；矿石 bagType=11 只在 BagType.Mine=11 背包显示并可经 C49/2 出售（OreRecycleConfig）；OreHarvestConfig 20 级矿脉 time=10 秒、reward2 drop 万分比决定每次产出矿石。r219 未登录线上 9377、未写线上、未触碰线上只读 Edge 9237 与驱动日志、未做 CDP 探针。",
            verification = "r205：构建 0 错误 10 既有警告；静音无头 Edge 5 阶段 73/73 全绿（A20/B17/C13/D13/E10），208001/34001 进入→S49/1、C49/1 升级 Lv1→Lv2→Lv3、Lv26 满级拒绝、740 未开放拒绝。r206：构建 0 错误 10 既有警告；静音无头 Edge（--headless=new --mute-audio --disable-gpu，CDP 9510，测试端口 9420，每阶段 muted=true/exceptions=[]/consoleErrors=[]/pageErrors=[]/logErrors 仅既有 favicon 404）5 阶段 128/128 全绿：A 30/30（Id1 Lv1：城镇/矿场无矿石 sendSell 均被拒无副作用；进入 208001/34001 S49/1 level1/mineLv1/0/0/income[]/task Lv1 达成；C49/1 Lv1→Lv2 900s、oreEndTime≈now+900、新周期无产出；二次升级拒绝）；B 29/29（fixture Lv2/end=now+880：进入后自动产出 5 件 {681101:2,681102:2,681103:1}，MessageCenter MineCC.postDropItems 收 S49/4 数组、BagType.Mine=11 背包与 S49/1 income 一致；约 10 秒后再新增 681101×1 共 6 件 {681101:3,681102:2,681103:1}；真实 sendSell C49/2 → 奖励 0:33×500（3×50+2×100+1×150），货币 33 74550→75050、OpenBoxAwardWin 捕获 [{type0,id33,count500}]、MineCC.postSellResult 消息到达、bag11/income 清空，再售被拒无副作用）；C 27/27（Id3 fixture Lv7/mineLv6 预置 BagType=11 681101×10+21160×2+681116×1：S49/1 income {21160:2,681101:10,681116:1} 13 件；真实 sendSell → 灵符 33 0→1500 与黄金宝藏箱 21180×2 入主背包，OpenBoxAwardWin 捕获 [{type0,id33,count1500},{type1,id21180,count2}]，bag11/income 清空，再售被拒）；D 26/26（Id1 fixture Lv2/end=now+880/Rebirth10/Level1000：进入产出 5 件 {681101:4,681102:1}；真实 C49/1 Lv2→Lv3 1800s 清除 mine:produced，2 秒内无新产出且保留 5 件矿石；真实 sendSell 售出得 0:33×300、货币 33 75050→75350、OpenBoxAwardWin 匹配）；E 16/16（Id3 WEBGAME_MINE_OPEN=0：C49/2 被拒无副作用，C1/68 208001/34001 被拒保持城镇 50003/7003 状态不变）；服务端 Log_20261223.txt r206 记录：20:36:51 角色1 产出5件、20:36:59 产出1件、20:37:00 出售6件奖励 0:33x500、20:37:10 产出1件、20:37:59 角色3 出售13件奖励 0:33x1500、1:21180x2、20:39:03 角色1 产出5件、20:39:04 升级 Lv3 1800s、20:39:07 出售5件奖励 0:33x300、20:39:15 产出1件；DB phaseB-final Id1 mine{level2,mine-lv2,ore-end1798030259,produced7} bag11{681103:1} 33=75050、phaseC-final Id3 33=1500/21180×2/bag11 空、phaseD-final Id1 mine{level3,mine-lv3,ore-end1798031344,produced1} 33=75350；restore 后 Rows=6/SUM=418917/IdLens 1:103156/2:50312/3:51481/4:56822/5:53373/6:103773/Id1&Id3 StateSha256 同 prepare/mine counters 空/bag11 空/Currencies 60000+74000/Privileges[5,7,391]/PublicTables 0/ConfigPort=18080 SHA 22985C22...；正式服务 WMI 启动（脱离 shell）18080 HTTP 200、GET /api 37/37 200、/api/dimension-lode/status statusOk+mineOk（implementedC2s[1,2]/pendingC2s[]/implementedS2c[1,3,4,5]/pendingS2c[2]/rules 8/notImplemented 4）；证据 analysis/9377/mine-sell-r206-20261223/。限制：未登录线上 9377、未写线上、未触碰线上只读 Edge 9237 与驱动日志、未做 CDP 探针。r207（C1/4 原生退出 208001/34001）：构建 0 错误 10 既有警告 00:02:00.40；静音无头 Edge（--headless=new --mute-audio --disable-gpu，CDP 9510，测试端口 9420，每阶段 muted=true/exceptions=[]/consoleErrors=[]/pageErrors=[]/logErrors 仅既有 favicon 404）3 阶段 60/60 全绿：A 35/35（Id1 fixture Lv2/ore-end=now+880 城镇：城镇 iFb.sendExitFb() C1/4 被拒保持 50003/7003 无副作用；真实 C1/68 进入 208001/34001 cond=1 attempts=1 → S49/1 Lv2/mineLv2/900s/oreEnd≈now+880/task [{1000,1},{0,0}]；自动产出 5 件 {681102:3,681103:2} 且 S49/4 drops=bag11=income；真实 C1/4 → 回城 50003/7003，Lv2/mineLv2/900/oreEnd=1798032121 与 5 件矿石保留；城镇 2.2s 无新增产出；再次 C1/68 进入保持状态并按 elapsed 补产 1 件至 6 件 {681101:1,681102:3,681103:2}；再次 C1/4 退出回城保留 6 件；DB phaseA-final Id1 7003/50003/327/332 mine{level2,mine-lv2,ore-end1798032121,produced6} bag11 6 件）；B 15/15（重启后 Id1 清 bag11 fixture Lv2/ore-end=now+880：进入产出 5 件 {681101:4,681103:1}；真实 C1/4 → 回城 7003/50003 保留 Lv2/mineLv2/900/oreEnd=1798032170/bag11 5 件；城镇 2.2s 无新增；DB phaseB-final 一致 mine{2,2,1798032170,produced5} bag11 5 件）；C 10/10（Id3 fixture 预置位于 208001/34001 且 WEBGAME_MINE_OPEN=0：登录在 34001，关闭期间无自动产出 drops/bag11/income=0；真实 C1/4 仍成功回城 50003/7003；关闭态 C1/68 重新进入被拒保持城镇；DB phaseC-final Id3 7003/50003/327/332 mine{2,2,1798032213} bag11 空）；服务端 Log_20261223.txt r207 记录：21:04:24/21:05:18/21:08:02/21:08:43 角色1 与 21:05:58/21:09:25 角色3「次元矿场退出…（r207 C1/4）」，同段矿脉产出 5/1 件记录；restore 后 Rows=6/SUM=418917/IdLens 1:103156/2:50312/3:51481/4:56822/5:53373/6:103773/Id1&Id3 StateSha256 同 prepare/mine counters 空/bag11 空/ConfigPort=18080/SHA 22985C22.../PublicTables 0/PublicCommit 0；正式服务 WMI 启动（脱离 shell）18080 HTTP 200、GET /api 37/37 200、/api/dimension-lode/status statusOk=true/mineOk=true（rules 9 键含 exit、notImplemented 4 项）；证据 analysis/9377/mine-exit-r207-20261223/。r207 限制：未登录线上 9377、未写线上、未触碰线上只读 Edge 9237 与驱动日志、未做 CDP 探针；城镇 C1/4 按既有一般副本拒绝逻辑且不写成功日志；C1/4 退出瞬间不主动补产，仅重新进入后按 elapsed 续产；矿区无采集物/怪物实体。r208（离线/登录即补产 + 在线任意地图累积 + 储存上限 clamp）：构建 0 错误 10 既有警告；静音无头 Edge（--headless=new --mute-audio --disable-gpu，CDP 9510，测试端口 9420，每阶段 muted=true/exceptions=[]/consoleErrors=[]/pageErrors=[]/logErrors 仅既有 favicon 404）4 阶段 67/67 全绿：A 33/33（Id1 城镇 fixture Lv2/ore-end=now+880：登录即补产 4 件进 BagType.Mine=11 且无 S49/4；城镇在线 11.5s 静默 +2 至 6 件；真实 C1/68 进入 208001/34001 → S49/1 income==bag11=6、oreEndTime=1798033891 保持、drops=0 不重发历史；矿场周期产出 S49/4 至 bag11=7/income=7；真实 C1/4 退出回城保留 7 件；城镇在线 11.5s 再静默 +1 至 8 件且 drops 保持 1；重进 S49/1 income==bag11=8、oreEndTime 保持；再次 C1/4 退出；DB phaseA-final Id1 7003/50003/327/332 mine{level2,mine-lv2,ore-end1798033891,produced8} bag11 8 件 {681101:2,681102:5,681103:1} 货币 60000+74000 不变）；B 14/14（重启后 Id1 位于 208001/34001/10/17 fixture Lv2/ore-end=now+880：登录即补产 3 件且登录 S49/1 income==bag11=5；矿场周期产出 S49/4 至 bag11=6/income=6、oreEndTime=1798033962 保持；真实 C1/4 退出回城保留 6 件；DB phaseB-final Id1 7003/50003/327/332 mine{2,2,1798033962,produced6} bag11 6 件 {681101:2,681102:2,681103:2}）；C 6/6（Id3 城镇 WEBGAME_MINE_OPEN=0 关闭态 Lv2/ore-end=now+880：登录不补产 bag11=0、城镇在线 11s 不累积、C1/68 进入被拒保持城镇；DB phaseC-final Id3 7003/50003/330/327 mine{2,2,1798034010} 无 produced、bag11 空）；D 14/14（Id3 城镇 Lv2/ore-end=now-100 过期 100s：登录按 elapsed clamp 900s 储存上限补产恰好 90 件、城镇在线 11s 不再增加；进入 208001/34001 → S49/1 income==bag11==90、oreEndTime=1798033084<serverTime、2.5s 无新 drops；C1/4 退出保留 90 件；DB phaseD-final Id3 7003/50003/327/332 mine{2,2,1798033084,produced90} bag11 90 件 {681101:26,681102:44,681103:20}）。服务端 Log_20261223.txt r208 记录：21:37:12/21:38:21 角色1 登录离线补产 4/3 件；21:37:21/31/52 角色1 矿脉离线/城镇补产 1 件×3；21:37:41/21:38:23/32/42 角色1 矿场产出 1 件×4；21:39:36 进入地图失败 1/68 次元挖矿活动尚未开放（C 关闭态）；21:40:03 角色3 登录离线补产 90 件；C 关闭态角色3 无补产日志。restore 后 Rows=6/SUM=418917/IdLens 1:103156/2:50312/3:51481/4:56822/5:53373/6:103773/Id1&Id3 StateSha256 同 prepare/mine counters 空/bag11 空/Currencies 60000+74000/ConfigPort=18080/SHA 22985C22.../PublicTables 0/PublicCommit 0/DroppedTables=10；正式服务 WMI 启动（脱离 shell）18080 HTTP 200、GET /api 37/37 200、/api/dimension-lode/status statusOk=true/mineOk=true（rules 10 键含 offlineProduce、notImplemented 4 项）；证据 analysis/9377/mine-offline-r208-20261223/。r208 限制：未登录线上 9377、未写线上、未触碰线上只读 Edge 9237 与驱动日志、未做 CDP 探针；城镇/非矿场在线产出不推送 S49/4/S49/1（仅 S3/3/S3/4 背包差分，重进矿场 S49/1 income 刷新）；登录补产不推送 S49/4；地图 34001 采集物实体与掉落动画仍未实现。r209（S49/2 出售弹幕）：构建 0 错误 10 既有警告；静音无头 Edge（--headless=new --mute-audio --disable-gpu，CDP 9510 主会话 + CDP 9511 同场景 peer 会话，测试端口 9420，每阶段 muted=true/exceptions=[]/consoleErrors=[]/pageErrors=[]/logErrors 仅既有 favicon 404）3 阶段全绿（A 28/28、B 主 22/22 + peer 13/13、C 主 22/22 + peer 6/6；paircheck 10/10 全绿）：A（Id1 城镇 fixture Lv2/ore-end=now+10000 + BagType.Mine=11 681101×3+21160×1：城镇 sendSell 被拒无弹幕无副作用；真实 C1/68 进入 208001/34001 → S49/1 income 4 件==bag11 无自动产出；经真实 CustomWin openCustomUI([329,1]) 打开 MinePanel 后真实 sendSell → S49/2 弹幕 MineBarrageData name=?????185（角色名）、awards 33×150+21180×1，MessageCenter 派发与 MinePanel.barrage（MineBarrageItem 行内/渲染）文本「?????185出售矿石，获得了」+ 和 + x150/x1，MinePanel.updateBag 由 S49/3 postSellResult 触发，S49/5（OpenBoxAwardWin 奖励 [{0,33,150},{1,21180,1}]）/S49/1 income 清空、货币 33 74000→74150、主背包 21180 0→1；二次 sendSell 被拒无新弹幕无副作用）；B（双在线会话 Id1+Id3 同处 208001/34001：Id1 出售 681102×2→33×200，Id1 与同场景 peer Id3 均收到 S49/2（name=?????185、awards 33×200）且双方 MinePanel.barrage 实时 MineBarrageItem 渲染文本「?????185出售矿石，获得了」+ x200，peer 无私有奖励展示/货币/背包/income 变化（boxes=0、33 0→0、bag11/income 0→0））；C（Id1 在 208001/34001 出售 681101×1→33×50 收到自身弹幕「?????185出售矿石，获得了」+ x50，城镇 7003 的 peer Id3 等待 52 秒未收到任何 S49/2/View 更新/渲染）；服务端 Log_20261223.txt 记录 A/B/C 共 3 条 r209 S49/2 弹幕日志（33x150、21180x1 / 33x200 / 33x50）且拒绝请求与 peer 角色3 无成功日志；restore 后 Rows=6/SUM=418917/IdLens 同 prepare/Id1&Id3 StateSha256 同 prepare/mine counters 空/bag11 空/Currencies 60000+74000/ConfigPort=18080/SHA 22985C22.../PublicTables 0/PublicCommit 0/DroppedTables=10；正式服务 WMI 启动（脱离 shell）18080 HTTP 200、GET /api 37/37 200、/api/dimension-lode/status statusOk=true/mineOk=true（implementedS2c[1,2,3,4,5]/pendingS2c[]/rules 11 键含 barrage/notImplemented 3 项）；证据 analysis/9377/mine-barrage-r209-20261223/。限制：未登录线上 9377、未写线上、未触碰线上只读 Edge 9237 与驱动日志、未做 CDP 探针；广播仅同场景在线真人会话（离线机器人由 SendAsync 跳过）；B/C 双会话同步以主会话等待 28 秒 + peer 115 秒窗口实现，未做高并发多角色；地图 34001 采集物实体与掉落飞入动画逐帧检查仍未实现。r213（tasktype 394 神魔之躯阶数）：构建 0 错误 10 既有警告；静音无头 Edge（--headless=new --mute-audio --disable-gpu，CDP 9510，测试端口 9420 临时 config，profile 清理；每阶段 muted=true/exceptions=[]/consoleErrors=[]/pageErrors=[]/logErrors 仅既有 favicon 404）6 阶段 99/99 全绿（A 13/13、B 20/20、C 13/13、D 20/20、E 13/13、F 20/20），phase/db/log/api 56/56，logcheck 7/7：A（Id1 land=11/RoleInfo.Level=15000/mine:level=19/level-system:209:1=599；真实 C9/31 sendTaskData(92) 后 isSysOpen(740/890)=true、698/699=false；真实 C1/68 进入 208001/34001 后 S49/1 Lv19/mineLv14/61200s/oreEnd0、taskList [{1,15000,1},{2,599,0}]、iLevelAttr(209,1).level=599；真实 C49/1 拒绝保持 Lv19 且 taskList/oreEnd 不变）；B（保留 A 存档 209:1=600：S49/1 [{1,15000,1},{2,600,1}]；真实 C49/1 成功 Lv19→20、mineLv15、oreMaxTime64800、oreEndTime≈serverTime+64800、Lv20 任务 [{1,307 大陆 value=11,state0}]；再次 C49/1 因大陆13未达拒绝保持 Lv20）；C（Id3 land=13/RoleInfo.Level=17000/mine:level=21/159:1=599，740/890/698=true/699=false：S49/1 Lv21/mineLv16/68400s/[{1,17000,1},{2,599,0}]、iLevelAttr(159,1)=599；C49/1 拒绝保持 Lv21）；D（保留 C 存档 159:1=600：S49/1 [{1,17000,1},{2,600,1}]；C49/1 成功 Lv21→22、mineLv17、72000s、Lv22 任务 [{1,307 value=13,state0}]；再次因大陆14未达拒绝）；E（Id3 land=14/RoleInfo.Level=19000/mine:level=23/160:1=599，740/890/698/699 全开：S49/1 Lv23/mineLv18/75600s/[{1,19000,1},{2,599,0}]、iLevelAttr(160,1)=599；C49/1 拒绝保持 Lv23）；F（保留 E 存档 160:1=600：S49/1 [{1,19000,1},{2,600,1}]；C49/1 成功 Lv23→24、mineLv19、79200s、Lv24 任务 [{1,20000,value19000,state0},{2,211 转生130,value0,state0}]；再次拒绝保持 Lv24）。服务端 Log_20261224.txt r213 升级日志 3 条（00:59:06 角色1 Lv19→Lv20 64800s、01:00:24 角色3 Lv21→Lv22 72000s、01:01:47 角色3 Lv23→Lv24 79200s；被拒请求无成功日志；logcheck 7/7）。DB phaseA..F-final：Id1 A lv15000/mine.level19/209:1=599/land11/sys740+890；B lv15000/mine.level20/ore-end=1798109946/209:1=600；Id3 C lv17000/mine.level21/159:1=599/land13；D mine.level22/ore-end=1798117223/159:1=600；E lv19000/mine.level23/160:1=599/land14；F mine.level24/ore-end=1798124506/160:1=600；非目标角色与 post-formal baseline 一致，货币(Id1 60000+74000, Id3 空)/物品(32/14)无变化；GET /api 37/37 200、/api/dimension-lode/status 含 rules.godBodyTask、notImplemented 2 项；restore baseline 一致。证据 analysis/9377/mine-task394-r213-verification-20261224.json 与 mine-task394-r213-20261223/。r219（矿锄 useType=60）：静音无头 Edge（--headless=new --mute-audio --disable-gpu，CDP 9510，测试端口 9420 临时 config，WEBGAME_MINE_OPEN=1/0，profile/r219 清理；每阶段 muted=true/exceptions=[]/consoleErrors=[]/pageErrors=[]/logErrors 仅既有 favicon 404）3 阶段：A（Id1 城镇 7003，系统740开放，mine:level=2/mine:mine-lv=2 无 mine:ore-end，背包 681201×1+681202×1+681204×1；真实 iBag.sendUseItem(681201,1,0) → BagType.Mine=11 矿石 +360 件（Lv2 池 681101/681102/681103）、S3/14 BoxAwardWin 展示合计 360、681201 消耗为 0；真实 iBag.sendUseItem(681202,1,0) → +720（累计 1080）、S3/14 合计 720、681202 消耗为 0；mine:produced 未写入、mine:ore-end 未写入；货币 33/1 不变；无库存 681203 被拒无副作用）；B（Id3 位于矿场 208001/34001，mine:level=2/ore-end=now+960（60 秒内自然产出 0），背包 681204×1+681203×2；使用 681204 → +1440 矿石、S3/14 合计 1440、S49/1 income==bag11==1440、oreEndTime 保持；使用 681203×2 → +2160（累计 3600）、S3/14 合计 2160、681203 消耗为 0、S49/1 income==bag11==3600）；C（Id1 城镇，WEBGAME_MINE_OPEN=0：使用 681201 被拒，681201 仍 1、bag11=0、无 S3/14/S49/1、货币不变）；服务端日志 r219 成功 4 条（角色1 681201x1 1小时 360 件、角色1 681202x1 2小时 720 件、角色3 681204x1 4小时 1440 件、角色3 681203x2 3小时 2160 件），被拒请求无成功日志。未登录线上 9377、未写线上、未触碰线上只读 Edge 9237 与驱动日志、未做 CDP 探针。"
        };
    }
}
