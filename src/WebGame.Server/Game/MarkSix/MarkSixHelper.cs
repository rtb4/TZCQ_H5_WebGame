using System.Text.Json;

namespace WebGame.Server;

/// <summary>宝彩候选计算与本地公共日历；不做存储、网络或跨账号加锁。</summary>
internal static class MarkSixHelper
{
    /// <summary>读取本地明确授权的初始奖池，缺失或负值时拒绝启动。</summary>
    /// <param name="config">本服固定配置。</param><returns>每期初始奖池。</returns>
    public static long InitialPoolOf(GameConfig config) => Rule(config, "initialPool");

    /// <summary>读取本地明确授权的头奖保底。</summary>
    /// <param name="config">本服固定配置。</param><returns>每注保底灵符。</returns>
    public static long MinimumJackpotOf(GameConfig config) => Rule(config, "minimumJackpot");

    /// <summary>读取本地明确授权的头奖封顶。</summary>
    /// <param name="config">本服固定配置。</param><returns>每注封顶灵符。</returns>
    public static long MaximumJackpotOf(GameConfig config) => Rule(config, "maximumJackpot");

    /// <summary>读取宝彩本地补充规则中的整数参数。</summary>
    /// <param name="config">本服固定配置。</param><param name="name">规则字段。</param>
    /// <returns>经过范围校验的值。</returns>
    private static long Rule(GameConfig config, string name)
    {
        long value = config.RedPacketRules.GetProperty("markSix").GetProperty(name).GetInt64();
        return value >= 0 && value <= BagHelper.MaximumExactInteger ? value :
            throw new InvalidDataException($"灵符宝彩本地规则 {name} 无效。");
    }

    /// <summary>绑定当前公共期，不重置已持有的旧期奖金和票据事实。</summary>
    /// <param name="role">待保存角色候选。</param><param name="draw">公共当前期。</param>
    /// <param name="betEnd">本期投注截止Unix秒。</param>
    public static void Prepare(RoleInfo role, int draw, long betEnd)
    {
        role.Game.MarkSix.CurrentDraw = draw;
        role.Game.MarkSix.BetEndAt = betEnd;
        role.Game.MarkSix.Periods.TryAdd(draw, new MarkSixPeriodRoleInfo());
    }

    /// <summary>取得当前期个人账本，未准备时拒绝消耗任何票据。</summary>
    /// <param name="role">候选角色。</param><returns>可供本次候选修改的账本。</returns>
    public static MarkSixPeriodRoleInfo Current(RoleInfo role) =>
        role.Game.MarkSix.CurrentDraw > 0 &&
        role.Game.MarkSix.Periods.TryGetValue(role.Game.MarkSix.CurrentDraw, out var period) ? period :
        throw new GameplayException("灵符宝彩当前期尚未准备。");

    /// <summary>在开奖日前07:50截止后拒绝下注及加注，不让客户端时间决定资格。</summary>
    /// <param name="role">候选角色及准备过的公共边界。</param>
    public static void RequireBetting(RoleInfo role)
    {
        if (!role.Game.OpenSystems.Contains(1091))
            throw new GameplayException("灵符宝彩尚未开放。");
        if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() >= role.Game.MarkSix.BetEndAt)
            throw new GameplayException("本期灵符宝彩已截止下注，请等待下一期。");
    }

    /// <summary>校验四位数字、剩余注数并扣除每个癞子位的真实道具。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定道具及基础配置。</param>
    /// <param name="numbers">0..9或-1的四位投注。</param>
    public static void Bet(RoleInfo role, GameConfig config, int[] numbers)
    {
        RequireBetting(role);
        MarkSixPeriodRoleInfo period = Current(role);
        JsonElement rule = config.Table("SMarkSixBaseConfig");
        if (numbers.Length != rule.GetProperty("betNums")[0].GetInt32() ||
            numbers.Any(value => value is < -1 or > 9) ||
            numbers.Count(value => value == -1) > rule.GetProperty("betNums")[1].GetInt32())
            throw new GameplayException("宝彩必须选择四位数字，且最多使用三个癞子。");
        if (period.Bets.Count >= (long)rule.GetProperty("baseTicket").GetInt32() + period.ExtraTickets)
            throw new GameplayException("本期宝彩下注次数不足。");
        int jokers = numbers.Count(value => value == -1);
        if (jokers > 0)
            RewardHelper.Consume(role, config,
                [new RewardInfo(1, rule.GetProperty("randItemId").GetInt32(), jokers)]);
        // 投注事实与癞子扣物同次保存，失败不得发布已下注状态。
        period.Bets.Add(new MarkSixBetInfo
        {
            At = checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds()), Numbers = numbers.ToArray()
        });
    }

    /// <summary>消费入口已扣除12055后增加本期注数，跨期不继承未用资格。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定基础配置。</param>
    /// <param name="entry">真实useType95道具配置。</param><param name="count">外层已扣数量。</param>
    public static void UseTicket(RoleInfo role, GameConfig config, JsonElement entry, int count)
    {
        RequireBetting(role);
        if (count <= 0 || entry.GetProperty("id").GetInt32() !=
            config.Table("SMarkSixBaseConfig").GetProperty("addTicket").GetInt32() ||
            entry.GetProperty("useType").GetInt32() != 95 || entry.GetProperty("useArg").GetInt32() != 1)
            throw new GameplayException("宝彩加注券配置无效，物品已保留。");
        MarkSixPeriodRoleInfo period = Current(role);
        period.ExtraTickets = checked(period.ExtraTickets + count);
    }

    /// <summary>将本次实际登录福利灵符奖励的百分之一计入候选贡献，不额外扣除玩家奖励。</summary>
    /// <param name="role">奖励与领取事实所在候选。</param><param name="lingfuReward">本次实际奖励灵符。</param>
    public static void AddLoginContribution(RoleInfo role, GameConfig config, long lingfuReward)
    {
        if (lingfuReward < 0)
            throw new GameplayException("登录福利奖池贡献无效。");
        JsonElement markSix = config.RedPacketRules.GetProperty("markSix");
        long bps = markSix.TryGetProperty("loginContributionBps", out JsonElement item) ? item.GetInt64() : 100;
        if (bps is < 0 or > 10_000) throw new InvalidDataException("登录福利奖池比例无效。");
        role.Game.MarkSix.ContributionTotal = checked(role.Game.MarkSix.ContributionTotal +
            lingfuReward / 10_000 * bps + lingfuReward % 10_000 * bps / 10_000);
    }

    /// <summary>按固定配置领取本期游戏真充达标奖励，一期一次。</summary>
    /// <param name="role">候选角色。</param><param name="config">客户端门槛和奖励。</param>
    /// <returns>本次真实奖励；重复领取返回空数组。</returns>
    public static RewardInfo[] ClaimRecharge(RoleInfo role, GameConfig config)
    {
        RequireBetting(role);
        MarkSixPeriodRoleInfo period = Current(role);
        if (period.RechargeClaimed) return [];
        if (period.RealRecharge < config.Table("SMarkSixBaseConfig").GetProperty("addPay")
                .GetProperty("recharge").GetInt64())
            throw new GameplayException("本期游戏真充尚未达到宝彩奖励门槛。");
        RewardInfo[] rewards = RewardHelper.Read(config.Table("SMarkSixBaseConfig").GetProperty("rechargeRewards"));
        RewardHelper.Apply(role, config, rewards);
        period.RechargeClaimed = true;
        return rewards;
    }

    /// <summary>计算首次或后继开奖，前两期为开服第2/4天，之后每周二四六08:00。</summary>
    /// <param name="config">本服统一开服时间。</param><param name="previous">上期开奖秒；零取首期。</param>
    /// <returns>下期开奖Unix秒。</returns>
    public static long NextDrawAt(GameConfig config, long previous)
    {
        DateTime firstDate = config.ServerOpenTime.ToOffset(TimeSpan.FromHours(8)).Date;
        long second = new DateTimeOffset(firstDate.AddDays(1).AddHours(8), TimeSpan.FromHours(8)).ToUnixTimeSeconds();
        if (previous == 0) return second;
        long fourth = new DateTimeOffset(firstDate.AddDays(3).AddHours(8), TimeSpan.FromHours(8)).ToUnixTimeSeconds();
        if (previous < fourth) return fourth;
        DateTime day = DateTimeOffset.FromUnixTimeSeconds(previous).ToOffset(TimeSpan.FromHours(8)).Date.AddDays(1);
        while (day.DayOfWeek is not (DayOfWeek.Tuesday or DayOfWeek.Thursday or DayOfWeek.Saturday))
            day = day.AddDays(1);
        return new DateTimeOffset(day.AddHours(8), TimeSpan.FromHours(8)).ToUnixTimeSeconds();
    }

    /// <summary>按对应位比较中奖数量，真实消费过的癞子位恒命中。</summary>
    /// <param name="bet">冻结下注。</param><param name="winning">冻结四位开奖号码。</param><returns>命中0..4位。</returns>
    public static int Hits(MarkSixBetInfo bet, int[] winning) =>
        bet.Numbers.Select((value, index) => value == -1 || value == winning[index]).Count(value => value);
}
