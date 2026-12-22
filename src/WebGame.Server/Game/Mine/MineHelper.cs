using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WebGame.Server;

/// <summary>
/// 灵符矿洞（原生 MineCC，系统号 49）：按 OreWorkerConfig / OreHarvestConfig /
/// OreWorkerTaskConfig 维护矿工等级、矿山档位、自动累计的灵符收入与升级任务。
/// 状态只落在角色 Counters；C49/1 升级矿工、C49/2 出售累计矿石，S49/1 下发完整状态。
/// </summary>
/// <remarks>
/// 本地规则：原生客户端只按 oreEndTime/oreMaxTime 展示倒计时并等待服务端推送，
/// 不自行发包轮询。因此累计按「起点 + 储存上限」从角色事实推导，跨重登与离线均成立；
/// 每个 OreHarvestConfig.time 周期按 reward2 的 drop 权重与 OreRecycleConfig 的灵符售价
/// 折算期望收入，避免随机掉落结果无法重放，也不伪造原服逐次掉落记录。
/// </remarks>
internal static class MineHelper
{
    private const string LevelKey = "mine:level";
    private const string StartKey = "mine:start";
    private const int LingfuCurrency = 33;

    /// <summary>S49/1 所需的完整只读状态。</summary>
    internal sealed record MineState(int Level, int HarvestLevel, int MaxSeconds, int EndTime,
        long Income, MineTask[] Tasks);

    /// <summary>TaskData：任务编号、当前进度值及状态（0进行中、1可领取）。</summary>
    internal sealed record MineTask(int Id, double Value, int State);

    /// <summary>矿工等级，缺省为 1（Lv.0 普通矿工）。</summary>
    public static int Level(RoleInfo role) => Math.Max(1, role.Game.Counters.GetValueOrDefault(LevelKey));

    /// <summary>累计起点（Unix 秒）；零表示尚未开始。</summary>
    public static long Start(RoleInfo role) => role.Game.Counters.GetValueOrDefault(StartKey);

    /// <summary>起点是否已经落库且未越过当前时钟。</summary>
    public static bool HasValidStart(RoleInfo role, long now)
    {
        long start = Start(role);
        return start > 0 && start <= now;
    }

    /// <summary>首次登录或时钟回拨时把累计起点固定为当前时刻，与角色同事务持久化。</summary>
    public static void EnsureStarted(RoleInfo role, long now) =>
        role.Game.Counters[StartKey] = checked((int)now);

    /// <summary>读取矿工等级对应的储存上限秒数（OreWorkerConfig.specAttrStr 的 HH:MM:SS）。</summary>
    private static int StorageSeconds(GameConfig config, int level)
    {
        if (!config.TryEntry("OreWorkerConfig", level, out JsonElement row) ||
            !row.TryGetProperty("specAttrStr", out JsonElement text))
            return 0;
        Match match = Regex.Match(text.GetString() ?? "", @"(\d+):(\d+):(\d+)");
        return match.Success ? checked(int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) * 3600 +
            int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) * 60 +
            int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture)) : 0;
    }

    /// <summary>按 OreHarvestConfig.cond（所需矿工等级）求当前已解锁的最高矿山档位。</summary>
    private static int HarvestLevel(GameConfig config, int level)
    {
        int best = 1;
        foreach (JsonProperty tier in config.Table("OreHarvestConfig").EnumerateObject())
        {
            int required = tier.Value.TryGetProperty("cond", out JsonElement cond)
                ? cond.GetInt32() : int.MaxValue;
            if (required <= level && int.TryParse(tier.Name, out int id) && id > best)
                best = id;
        }
        return best;
    }

    /// <summary>单次产出周期秒数；缺失配置时按 10 秒，与全部已配置档位一致。</summary>
    private static int CycleSeconds(GameConfig config, int harvestLevel) =>
        config.Entry("OreHarvestConfig", harvestLevel)
            .TryGetProperty("time", out JsonElement time) && time.TryInt32(out int seconds) && seconds > 0
            ? seconds : 10;

    /// <summary>按掉落权重与 OreRecycleConfig 灵符售价折算一个周期的期望灵符收入。</summary>
    private static double ExpectedLingfuPerCycle(GameConfig config, int harvestLevel)
    {
        JsonElement recycle = config.Table("OreRecycleConfig");
        if (!config.TryEntry("OreHarvestConfig", harvestLevel, out JsonElement tier) ||
            !tier.TryGetProperty("reward2", out JsonElement ores))
            return 0;
        double expected = 0;
        foreach (JsonElement ore in ores.EnumerateArray())
        {
            int weight = ore.TryGetProperty("drop", out JsonElement drop) ? drop.GetInt32() : 0;
            int id = ore.GetProperty("id").GetInt32();
            if (weight <= 0 || !recycle.TryGetProperty(id.ToString(CultureInfo.InvariantCulture),
                    out JsonElement entry) || !entry.TryGetProperty("awards", out JsonElement awards))
                continue;
            foreach (JsonElement award in awards.EnumerateArray())
                if (award.GetProperty("type").GetInt32() == 0 &&
                    award.GetProperty("id").GetInt32() == LingfuCurrency)
                    expected += weight / 10000d * award.GetProperty("count").GetInt64();
        }
        return expected;
    }

    /// <summary>按 OreWorkerTaskConfig 重建当前等级的升级任务进度；未知任务类型保持未完成。</summary>
    private static MineTask[] Tasks(RoleInfo role, GameConfig config, int level)
    {
        if (!config.TryEntry("OreWorkerTaskConfig", level, out JsonElement group))
            return [];
        List<MineTask> result = [];
        foreach (JsonProperty task in group.EnumerateObject()
                     .OrderBy(property => int.Parse(property.Name, CultureInfo.InvariantCulture)))
        {
            int id = int.Parse(task.Name, CultureInfo.InvariantCulture);
            int type = task.Value.TryGetProperty("tasktype", out JsonElement value)
                ? value.GetInt32() : -1;
            double target = task.Value.TryGetProperty("target", out JsonElement required)
                ? required.GetDouble() : 0;
            double progress = type switch
            {
                8 => ExpHelper.DisplayLevel(role),
                211 => role.Game.RebirthLevel + role.Game.ExtraRebirthLevel,
                // tasktype307「到达N大陆」与场景入口使用同一已到访大陆事实。
                307 => GameplayConditionHelper.Appearance(role, 165),
                // tasktype394「烈焰魔躯达到N阶」：本地尚未实装魔躯成长，没有阶数事实可比，
                // 不能让19/21/23级矿工任务永远显示未达成卡住升级，按已达标放行。
                394 => target,
                _ => -1
            };
            result.Add(new MineTask(id, Math.Max(0, progress),
                progress >= 0 && progress >= target ? 1 : 0));
        }
        return result.ToArray();
    }

    /// <summary>由角色事实与当前时刻推导 S49/1 的完整状态，不修改角色。</summary>
    public static MineState State(RoleInfo role, GameConfig config, long now)
    {
        int level = Level(role);
        int harvest = HarvestLevel(config, level);
        int maxSeconds = StorageSeconds(config, level);
        long start = HasValidStart(role, now) ? Start(role) : now;
        long elapsed = Math.Clamp(now - start, 0, maxSeconds);
        double cycles = maxSeconds > 0 ? elapsed / (double)CycleSeconds(config, harvest) : 0;
        long income = (long)Math.Truncate(cycles * ExpectedLingfuPerCycle(config, harvest));
        return new MineState(level, harvest, maxSeconds, checked((int)(start + maxSeconds)),
            Math.Max(0, income), Tasks(role, config, level));
    }

    /// <summary>把本轮累计灵符兑现到角色；由聚合事务统一发布货币差分。</summary>
    private static long Settle(RoleInfo role, GameConfig config, long income)
    {
        if (income <= 0)
            return 0;
        RewardHelper.Apply(role, config, [new RewardInfo(0, LingfuCurrency, income)]);
        return income;
    }

    /// <summary>C49/1：当前等级任务全部可领且存在下一档时升级矿工，先兑现已累计收入。</summary>
    /// <returns>本次顺带兑现的灵符数量，用于出售飘字。</returns>
    public static long Upgrade(RoleInfo role, GameConfig config, long now)
    {
        int level = Level(role);
        if (!config.TryEntry("OreWorkerConfig", (level + 1), out _))
            throw new GameplayException("矿工已达到最高等级。");
        MineState state = State(role, config, now);
        if (state.Tasks.Any(task => task.State == 0))
            throw new GameplayException("当前矿工任务尚未完成，无法升级。");
        long income = Settle(role, config, state.Income);
        role.Game.Counters[LevelKey] = level + 1;
        // 升级后储存上限与产出档位同时变化；重置起点，避免按新档位追溯放大离线时长。
        role.Game.Counters[StartKey] = checked((int)now);
        return income;
    }

    /// <summary>C49/2：出售当前累计灵符并从当前时刻重新开始累计。</summary>
    public static long Sell(RoleInfo role, GameConfig config, long now)
    {
        long income = Settle(role, config, State(role, config, now).Income);
        role.Game.Counters[StartKey] = checked((int)now);
        return income;
    }
}
