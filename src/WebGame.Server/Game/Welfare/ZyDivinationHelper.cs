using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 周易占卜（ZyDivination，S129/10）：按 ZyDivinationDrawConfig 的权重与次数真实扣费抽签，
/// 已抽序号与当前轮次存角色 Counters；一轮十签走完后下一签直接进入下一轮，
/// 只有 resetDay 周期切换才清零重开。奖励来自 ZyDivinationRewardsConfig。
/// </summary>
internal static class ZyDivinationHelper
{
    internal const string Prefix = "zy-divination:";
    private const int DrawsPerRound = 10;

    /// <summary>读取 base 配置并校验本服承载所需的字段齐全。</summary>
    private static JsonElement Base(GameConfig config)
    {
        JsonElement row = config.Table("ZyDivinationBaseConfig");
        if (row.GetProperty("sysId").GetInt32() <= 0 || row.GetProperty("resetDay").GetInt32() <= 0)
            throw new GameplayException("周易占卜配置无效。");
        return row;
    }

    /// <summary>当前周期号：每 resetDay 个业务日推进一轮，同一周期内已抽序号累积。</summary>
    private static int Cycle(RoleInfo role, JsonElement basis)
    {
        int resetDay = Math.Max(1, basis.GetProperty("resetDay").GetInt32());
        int elapsed = Math.Max(0, role.PersonalOpenDay - basis.GetProperty("openDay").GetInt32());
        return elapsed / resetDay;
    }

    /// <summary>配置的最大轮次，直接取 ZyDivinationDrawConfig 的轮数，不再写死。</summary>
    private static int MaxRound(GameConfig config) =>
        config.Table("ZyDivinationDrawConfig").EnumerateObject()
            .Select(property => int.TryParse(property.Name, out int value) ? value : 0)
            .DefaultIfEmpty(1).Max();

    /// <summary>当前周期内已完成的轮次；未开抽或周期切换时为1。</summary>
    private static int CurrentRound(RoleInfo role, GameConfig config, int cycle)
    {
        int limit = MaxRound(config);
        string key = $"{Prefix}round:{role.ServerId}:{cycle}";
        return role.Game.Counters.TryGetValue(key, out int round) && round is >= 1 && round <= limit
            ? round : 1;
    }

    /// <summary>本周期已抽中的奖励序号（drawTimes存1..10，打包成位图）。</summary>
    private static int[] DrawTimes(RoleInfo role, int cycle) => role.Game.Counters.TryGetValue(
        StateKey(role, cycle), out int packed) ? Unpack(packed) : [];

    private static string StateKey(RoleInfo role, int cycle) =>
        $"{Prefix}draws:{role.ServerId}:{cycle}";

    /// <summary>把最多10个1..10序号打包成一个计数（每位4bit）。</summary>
    private static int Pack(IEnumerable<int> draws)
    {
        int packed = 0;
        foreach (int draw in draws)
            if (draw is >= 1 and <= 10) packed |= 1 << (draw - 1);
        return packed;
    }

    private static int[] Unpack(int packed) => Enumerable.Range(1, 10).Where(i => (packed & (1 << (i - 1))) != 0).ToArray();

    /// <summary>执行下一次抽签：核对次数、扣真实道具、按权重决定奖励并落库。</summary>
    /// <returns>本次抽中的奖励序号（1..10）。</returns>
    internal static int Draw(RoleInfo role, GameConfig config)
    {
        JsonElement basis = Base(config);
        int system = basis.GetProperty("sysId").GetInt32();
        if (!role.Game.OpenSystems.Contains(system))
            throw new GameplayException("周易占卜尚未开放。");
        int cycle = Cycle(role, basis);
        int round = CurrentRound(role, config, cycle);
        int[] drawn = DrawTimes(role, cycle);
        if (drawn.Length >= DrawsPerRound)
        {
            // 上一轮十签已齐：这是新一轮的第一签，直接切轮并清空已抽序号。
            // 原始客户端看到drawTimes重新变短即视为换轮，因此把动画留在新轮首签，
            // 不能在第10签回包时提前清空，否则第10签的奖励动画会被客户端吞掉。
            if (round >= MaxRound(config))
                throw new GameplayException("本轮周易占卜已全部完成。");
            round++;
            drawn = [];
            role.Game.Counters[$"{Prefix}round:{role.ServerId}:{cycle}"] = round;
            role.Game.Counters[StateKey(role, cycle)] = 0;
        }
        int next = drawn.Length + 1;
        string key = DrawConfigKey(round, next);
        if (!config.TryEntry("ZyDivinationDrawConfig", round,
                out JsonElement tiers) ||
            !tiers.TryGetProperty(key, out JsonElement tier))
            throw new GameplayException("周易占卜轮次配置无效。");
        if (tier.GetProperty("times").GetInt32() != next)
            throw new GameplayException("周易占卜次数不连续。");
        RewardHelper.Consume(role, config, RewardHelper.Read(tier.GetProperty("cost")));
        // 一轮十签的奖励必须互不相同：客户端findAddedElements按drawTimes集合找新增项，
        // 重复序号会让addNum为空并让动画停住；且原服一轮不重复获得同一格奖励。
        int index = Weighted(tier.GetProperty("weight"), drawn);
        if (!config.TryEntry("ZyDivinationRewardsConfig", round,
                out JsonElement rewards) ||
            !rewards.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement rewardRow))
            throw new GameplayException("周易占卜奖励配置无效。");
        RewardHelper.Apply(role, config, RewardHelper.Read(rewardRow.GetProperty("rewards")));
        role.Game.Counters[StateKey(role, cycle)] = Pack(drawn.Append(index));
        return index;
    }

    /// <summary>
    /// 武王好礼（AddUp组61，即周易占卜重置礼包）购买后重置占卜：
    /// 本周期轮次+1并清空已抽序号，客户端下次进入面板即显示新一轮第一签。
    /// 已在最后一轮时循环回第1轮，避免礼包买了却无轮可进。
    /// </summary>
    /// <param name="role">购买礼包后的权威角色。</param><param name="config">固定配置。</param>
    internal static void ResetRoundAfterGift(RoleInfo role, GameConfig config)
    {
        JsonElement basis = Base(config);
        int cycle = Cycle(role, basis);
        int round = CurrentRound(role, config, cycle);
        int limit = MaxRound(config);
        // 只有已经抽满或进行中的轮次才前进；配置无下一轮时回到第1轮完成一次完整重置。
        int next = round >= limit ? 1 : round + 1;
        role.Game.Counters[$"{Prefix}round:{role.ServerId}:{cycle}"] = next;
        role.Game.Counters[StateKey(role, cycle)] = 0;
    }

    /// <summary>
    /// 读取当前面板状态：重置时刻、本轮已抽序号、当前轮次。
    /// resetTime 只在整条轮次链全部抽满时才有值——客户端 onRequestBtn 的判断是
    /// <c>downTimeG.visible || isClick || 抽</c>，倒计时横幅一显示就把抽签按钮整个吞掉，
    /// 所以中途必须下发 0，否则每次只能抽一下、必须重开面板才能再抽。
    /// </summary>
    internal static (long ResetAt, int[] DrawTimes, int Round) State(RoleInfo role, GameConfig config)
    {
        JsonElement basis = Base(config);
        int cycle = Cycle(role, basis);
        int round = CurrentRound(role, config, cycle);
        int[] drawn = DrawTimes(role, cycle);
        long resetAt = 0;
        // 最后一轮十签抽满才进入周期等待，倒计时到下一周期切换日0点（UTC+8）。
        if (round >= MaxRound(config) && drawn.Length >= DrawsPerRound)
        {
            int resetDay = Math.Max(1, basis.GetProperty("resetDay").GetInt32());
            int elapsedInRound = Math.Max(0, role.PersonalOpenDay - basis.GetProperty("openDay").GetInt32()) % resetDay;
            long daysToReset = resetDay - elapsedInRound;
            resetAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + daysToReset * 86400;
        }
        return (resetAt, drawn, round);
    }

    private static string DrawConfigKey(int round, int times) => times.ToString(CultureInfo.InvariantCulture);

    /// <summary>按weight下标（0基）加权随机，返回1基奖励序号。</summary>
    private static int Weighted(JsonElement weights, int[] drawn)
    {
        int[] values = weights.EnumerateArray().Select(value => Math.Max(0, value.GetInt32())).ToArray();
        HashSet<int> used = drawn.ToHashSet();
        // 优先在本抽权重开放且尚未抽中的奖励中取样；若该抽开放项都已抽过，
        // 才退回本轮剩余奖励，保证十签恰好覆盖十格且不重复。
        int[] candidates = Enumerable.Range(0, values.Length)
            .Where(i => !used.Contains(i + 1) && values[i] > 0).ToArray();
        if (candidates.Length == 0)
            candidates = Enumerable.Range(0, values.Length).Where(i => !used.Contains(i + 1)).ToArray();
        if (candidates.Length == 0)
            throw new GameplayException("本轮周易占卜已全部完成。");
        int total = candidates.Sum(i => Math.Max(1, values[i]));
        int roll = RandomNumberGenerator.GetInt32(total);
        foreach (int i in candidates)
        {
            int weight = Math.Max(1, values[i]);
            if (roll < weight) return i + 1;
            roll -= weight;
        }
        return candidates[^1] + 1;
    }
}
