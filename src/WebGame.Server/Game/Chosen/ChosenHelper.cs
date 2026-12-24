using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>天选之人（80号SmallFunc系统）：三轮定时抽选、排行与补领的状态和协议编码。</summary>
internal static class ChosenHelper
{
    /// <summary>TheChosenOne*Config的顶层活动号。</summary>
    public const int ActivityId = 1;

    /// <summary>开区后首轮延迟秒数（配置说明为开区30分钟后开启第一轮）。</summary>
    private const int FirstRoundDelaySeconds = 1800;

    /// <summary>取配置中的轮次编号（按数值升序）。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>轮次编号数组。</returns>
    public static int[] Rounds(GameConfig config) =>
        config.Table("TheChosenOneJoinConfig").GetProperty(ActivityId.ToString(CultureInfo.InvariantCulture))
            .EnumerateObject()
            .Select(pair => int.TryParse(pair.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int round) ? round : 0)
            .Where(round => round > 0).OrderBy(round => round).ToArray();

    /// <summary>取指定轮次开始Unix秒（建角时间+30分钟，再按前序轮次时长累加）。</summary>
    /// <param name="role">角色。</param><param name="config">固定配置。</param><param name="round">轮次编号。</param>
    /// <returns>轮次开始时间。</returns>
    public static long RoundStart(RoleInfo role, GameConfig config, int round)
    {
        JsonElement times = config.Table("TheChosenOneMiscConfig").GetProperty("roundTimes");
        long start = role.PersonalOpenTime.ToUnixTimeSeconds() + FirstRoundDelaySeconds;
        for (int current = 1; current < round; current++)
        {
            int duration = current - 1 < times.GetArrayLength()
                ? times[current - 1].GetInt32() : FirstRoundDelaySeconds;
            start += Math.Max(0, duration);
        }
        return start;
    }

    /// <summary>取指定轮次的持续秒数。</summary>
    /// <param name="config">固定配置。</param><param name="round">轮次编号。</param>
    /// <returns>持续秒数。</returns>
    public static int RoundDuration(GameConfig config, int round)
    {
        JsonElement times = config.Table("TheChosenOneMiscConfig").GetProperty("roundTimes");
        int index = round - 1;
        return index >= 0 && index < times.GetArrayLength() ? Math.Max(0, times[index].GetInt32()) : 0;
    }

    /// <summary>判断轮次是否处于进行中（与客户端isRoundState的inProgress边界一致）。</summary>
    /// <param name="role">角色。</param><param name="config">固定配置。</param><param name="round">轮次编号。</param>
    /// <returns>进行中为true。</returns>
    public static bool IsRoundActive(RoleInfo role, GameConfig config, int round)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        long start = RoundStart(role, config, round);
        return now >= start && now <= start + RoundDuration(config, round);
    }

    /// <summary>判断轮次是否已经结束（可补领时间窗口）。</summary>
    /// <param name="role">角色。</param><param name="config">固定配置。</param><param name="round">轮次编号。</param>
    /// <returns>已结束为true。</returns>
    public static bool IsRoundEnded(RoleInfo role, GameConfig config, int round)
    {
        long end = RoundStart(role, config, round) + RoundDuration(config, round);
        return DateTimeOffset.UtcNow.ToUnixTimeSeconds() > end;
    }

    /// <summary>读取指定轮次的抽选数值，未抽取时返回-1。</summary>
    /// <param name="role">角色。</param><param name="round">轮次编号。</param>
    /// <returns>已抽数值或-1。</returns>
    public static int Count(RoleInfo role, int round) =>
        role.Game.Counters.TryGetValue(CountKey(round), out int count) ? count : -1;

    /// <summary>读取累计真实充值（千分之一元单位）。</summary>
    /// <param name="role">角色。</param>
    /// <returns>累计真实充值。</returns>
    public static long RealRecharge(RoleInfo role) =>
        checked(role.Game.Recharge.TotalItemAmount + role.Game.Recharge.TotalCardAmount);

    /// <summary>获取充值比例（1元对应的内部单位），用于和客户端toRMB保持一致。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>充值比例。</returns>
    private static int RechargeRatio(GameConfig config) =>
        Math.Max(1, config.Table("ChongZhiBaseConfig").GetProperty("rechargeRatio").GetInt32());

    /// <summary>取配置口径的累计真充元数（S80/141 accRecharge字段）。</summary>
    /// <param name="role">角色。</param><param name="config">固定配置。</param>
    /// <returns>累计真充元数。</returns>
    public static int AccRecharge(RoleInfo role, GameConfig config) =>
        (int)Math.Min(int.MaxValue, Math.Max(0, RealRecharge(role) / RechargeRatio(config)));

    /// <summary>判断指定充值档是否达标（addUp限时首充或累计真充门槛）。</summary>
    /// <param name="role">角色。</param><param name="config">固定配置。</param><param name="tier">条件档位1或2。</param>
    /// <returns>达标为true。</returns>
    public static bool CheckRecharge(RoleInfo role, GameConfig config, int tier)
    {
        if (!config.Table("TheChosenOneCondConfig").GetProperty(ActivityId.ToString(CultureInfo.InvariantCulture))
                .TryGetProperty(tier.ToString(CultureInfo.InvariantCulture), out JsonElement condition))
            return false;
        if (condition.TryGetProperty("addUp", out JsonElement addUp) && addUp.ValueKind == JsonValueKind.Array &&
            addUp.GetArrayLength() >= 2)
        {
            int type = addUp[0].GetInt32(), id = addUp[1].GetInt32();
            if (role.Game.Recharge.AddUpBought.TryGetValue(type, out HashSet<int>? bought) && bought.Contains(id))
                return true;
        }
        long recharge = condition.GetProperty("recharge").GetInt64();
        return RealRecharge(role) >= checked(recharge * RechargeRatio(config));
    }

    /// <summary>编码S80/141初始化状态：活动号、累计真充与每轮时间/抽选/领取位图。</summary>
    /// <param name="writer">响应写入器。</param><param name="role">角色状态。</param><param name="config">固定配置。</param>
    public static void WriteInit(GameByteWriter writer, RoleInfo role, GameConfig config)
    {
        int[] rounds = Rounds(config);
        writer.Int(ActivityId);
        writer.Int(AccRecharge(role, config));
        writer.Int(rounds.Length);
        foreach (int round in rounds)
        {
            writer.Int(round);
            writer.Int(checked((int)Math.Min(int.MaxValue, RoundStart(role, config, round))));
            writer.Int(Count(role, round));
            writer.Int(role.Game.Counters.GetValueOrDefault(RGetKey(round)));
            writer.Int(role.Game.Counters.GetValueOrDefault(KGetKey(round)));
        }
    }

    /// <summary>执行C80/142抽选：校验进行中、未抽与累计真充达标，发奖并保存随机数值。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    /// <param name="actId">活动号。</param><param name="round">轮次编号。</param>
    /// <returns>本次抽到的数值。</returns>
    public static int Draw(RoleInfo role, GameConfig config, int actId, int round)
    {
        RequireActivity(actId, config, round);
        if (role.PersonalOpenDay < 1)
            throw new GameplayException("天选之人活动尚未开放。");
        if (!IsRoundActive(role, config, round))
            throw new GameplayException("当前不在天选之人活动进行时间内。");
        if (Count(role, round) >= 0)
            throw new GameplayException("本轮天选之人已经抽取，不能重复抽取。");
        if (!CheckRecharge(role, config, 1))
            throw new GameplayException("累计真充未达到抽取条件。");
        int value = RandomNumberGenerator.GetInt32(0, 10000);
        JsonElement join = JoinRow(config, round);
        int rget = role.Game.Counters.GetValueOrDefault(RGetKey(round));
        RewardHelper.Apply(role, config, RewardHelper.Read(join.GetProperty("1").GetProperty("award")));
        rget |= 1;
        if ((rget & 2) == 0 && CheckRecharge(role, config, 2))
        {
            RewardHelper.Apply(role, config, RewardHelper.Read(join.GetProperty("2").GetProperty("award")));
            rget |= 2;
        }
        role.Game.Counters[CountKey(round)] = value;
        role.Game.Counters[RGetKey(round)] = rget;
        return value;
    }

    /// <summary>编码S80/143排行：本地单人展示自己已抽数值为第一名，未抽为空榜。</summary>
    /// <param name="writer">响应写入器。</param><param name="role">角色状态。</param><param name="config">固定配置。</param>
    /// <param name="actId">活动号。</param><param name="round">轮次编号。</param>
    public static void WriteRank(GameByteWriter writer, RoleInfo role, GameConfig config, int actId, int round)
    {
        RequireActivity(actId, config, round);
        int count = Count(role, round);
        writer.Int(ActivityId);
        writer.Int(round);
        if (count < 0)
        {
            writer.Int(0);
            return;
        }
        writer.Int(1);
        writer.Int(1);
        writer.Int(count);
        writer.Double(role.ActorId);
        writer.String(role.Name);
    }

    /// <summary>执行C80/144补领结算：轮次结束后按充值达标补发抽选奖励与排名奖励，并返回最新位图。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    /// <param name="actId">活动号。</param><param name="round">轮次编号。</param>
    /// <returns>充值领取位图、排名领取位图与新领标志。</returns>
    public static (int RechargeState, int RankState, bool Changed) Settle(RoleInfo role, GameConfig config, int actId, int round)
    {
        RequireActivity(actId, config, round);
        if (role.PersonalOpenDay < 1)
            throw new GameplayException("天选之人活动尚未开放。");
        if (!IsRoundEnded(role, config, round))
            throw new GameplayException("本轮天选之人活动尚未结束，不能补领。");
        int oldRecharge = role.Game.Counters.GetValueOrDefault(RGetKey(round));
        int oldRank = role.Game.Counters.GetValueOrDefault(KGetKey(round));
        int rechargeState = oldRecharge, rankState = oldRank;
        JsonElement join = JoinRow(config, round);
        bool drawn = Count(role, round) >= 0;
        if (!drawn)
        {
            if ((rechargeState & 1) == 0 && CheckRecharge(role, config, 1))
            {
                RewardHelper.Apply(role, config, RewardHelper.Read(join.GetProperty("1").GetProperty("award")));
                rechargeState |= 1;
            }
            if ((rechargeState & 2) == 0 && CheckRecharge(role, config, 2))
            {
                RewardHelper.Apply(role, config, RewardHelper.Read(join.GetProperty("2").GetProperty("award")));
                rechargeState |= 2;
            }
        }
        else
        {
            if ((rechargeState & 2) == 0 && CheckRecharge(role, config, 2))
            {
                RewardHelper.Apply(role, config, RewardHelper.Read(join.GetProperty("2").GetProperty("award")));
                rechargeState |= 2;
            }
            JsonElement rankRow = config.Table("TheChosenOneAwardConfig")
                .GetProperty(ActivityId.ToString(CultureInfo.InvariantCulture))
                .GetProperty(round.ToString(CultureInfo.InvariantCulture))
                .GetProperty("1");
            if ((rankState & 1) == 0 && CheckRecharge(role, config, 1))
            {
                RewardHelper.Apply(role, config, RewardHelper.Read(rankRow.GetProperty("1").GetProperty("award")));
                rankState |= 1;
            }
            if ((rankState & 2) == 0 && CheckRecharge(role, config, 2))
            {
                RewardHelper.Apply(role, config, RewardHelper.Read(rankRow.GetProperty("2").GetProperty("award")));
                rankState |= 2;
            }
        }
        role.Game.Counters[RGetKey(round)] = rechargeState;
        role.Game.Counters[KGetKey(round)] = rankState;
        return (rechargeState, rankState, rechargeState != oldRecharge || rankState != oldRank);
    }

    /// <summary>校验活动号和轮次存在。</summary>
    /// <param name="actId">请求中的活动号。</param><param name="config">固定配置。</param><param name="round">轮次编号。</param>
    private static void RequireActivity(int actId, GameConfig config, int round)
    {
        if (actId != ActivityId || round <= 0 || !Rounds(config).Contains(round))
            throw new GameplayException("天选之人活动或轮次无效。");
    }

    /// <summary>读取指定轮次的加入奖励配置（idx1抽选奖励/idx2额外奖励）。</summary>
    /// <param name="config">固定配置。</param><param name="round">轮次编号。</param>
    /// <returns>轮次配置节点。</returns>
    private static JsonElement JoinRow(GameConfig config, int round) =>
        config.Table("TheChosenOneJoinConfig").GetProperty(ActivityId.ToString(CultureInfo.InvariantCulture))
            .GetProperty(round.ToString(CultureInfo.InvariantCulture));

    private static string CountKey(int round) => $"chosen:count:{round}";
    private static string RGetKey(int round) => $"chosen:rget:{round}";
    private static string KGetKey(int round) => $"chosen:kgget:{round}";
}
