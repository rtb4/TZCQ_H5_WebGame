using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 封神圣界（PackageID.Sacred=63）挑战次数与「首次挑战」事实。
/// 客户端 SacredFbCC 用 regPb(1) 收 Count/Challenges：红点判定 SacredBaseConfig.count - Count > 0，
/// 首次挑战标记读 Challenges 列表。服务端此前从未下发 S63/1，Count 恒为 0、Challenges 恒为空，
/// 实机表现就是「买了圣魂也永远显示没次数、首次挑战完成了也不计」。
/// 次数口径：SacredBaseConfig.count 为每日基础次数，按 UTC+8 自然日重置；
/// Challenges 记录当日已挑战过的圣界副本号，供客户端判断首通奖励。
/// </summary>
internal static class SacredFbHelper
{
    /// <summary>圣界五图（肉身成圣々圣界 ~ 八九玄虚々圣界）。</summary>
    internal static bool IsFb(int fbId) => fbId is >= 26401 and <= 26405;

    private const string DayKey = "sacred:day";
    private const string UsedKey = "sacred:used";
    private const string ChallengeKey = "sacred:challenged";

    /// <summary>每日总次数，取 SacredBaseConfig.count（原表为 1 次/日）。</summary>
    /// <param name="config">固定配置。</param><returns>当日可用总次数。</returns>
    internal static int DailyCount(GameConfig config)
    {
        if (!config.Table("SacredBaseConfig").TryGetProperty("count", out JsonElement count) ||
            !count.TryInt32(out int value) || value <= 0)
            return 1;
        return value;
    }

    /// <summary>按 UTC+8 自然日重置当日已用次数与挑战记录。</summary>
    /// <param name="role">待修改的角色候选。</param>
    internal static void RefreshDay(RoleInfo role)
    {
        int today = ItemUseCountHelper.CurrentDay();
        if (role.Game.Counters.GetValueOrDefault(DayKey) == today) return;
        role.Game.Counters[DayKey] = today;
        role.Game.Counters[UsedKey] = 0;
        role.Game.Counters.Remove(ChallengeKey);
    }

    /// <summary>当日已用次数。</summary>
    /// <param name="role">角色事实。</param><returns>当日已消费次数。</returns>
    internal static int Used(RoleInfo role) =>
        role.Game.Counters.GetValueOrDefault(DayKey) == ItemUseCountHelper.CurrentDay()
            ? role.Game.Counters.GetValueOrDefault(UsedKey) : 0;

    /// <summary>当日剩余次数。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <returns>不小于零的剩余次数。</returns>
    internal static int Left(RoleInfo role, GameConfig config) =>
        Math.Max(0, DailyCount(config) - Used(role));

    /// <summary>当日已挑战过的圣界副本号，写入客户端 Challenges 字段。</summary>
    /// <param name="role">角色事实。</param><returns>副本号列表，未挑战时为空。</returns>
    internal static List<int> Challenges(RoleInfo role)
    {
        List<int> result = [];
        if (role.Game.Counters.GetValueOrDefault(DayKey) != ItemUseCountHelper.CurrentDay() ||
            !role.Game.Counters.TryGetValue(ChallengeKey, out int mask))
            return result;
        for (int index = 0; index < 5; index++)
        {
            if ((mask & 1 << index) == 0) continue;
            result.Add(26401 + index);
        }
        return result;
    }

    /// <summary>真正进入圣界时扣一次当日次数并登记挑战记录；次数用尽抛业务异常整体回滚切图。</summary>
    /// <param name="role">切图候选（失败整体丢弃）。</param>
    /// <param name="config">固定配置。</param>
    /// <param name="fbId">目标圣界副本号。</param>
    internal static void BeginChallenge(RoleInfo role, GameConfig config, int fbId)
    {
        if (!IsFb(fbId)) return;
        RefreshDay(role);
        if (Left(role, config) <= 0)
            throw new GameplayException("今日圣界挑战次数已用完。");
        role.Game.Counters[UsedKey] = Used(role) + 1;
        int bit = 1 << (fbId - 26401);
        role.Game.Counters[ChallengeKey] = role.Game.Counters.GetValueOrDefault(ChallengeKey) | bit;
    }

    /// <summary>构造 S63/1 状态包：Count=当日剩余次数，Challenges=当日已挑战副本号。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <returns>可直接下发的协议对象。</returns>
    internal static SacredFbProtocol.s2cSacredInfo Info(RoleInfo role, GameConfig config)
    {
        SacredFbProtocol.s2cSacredInfo info = new() { Count = Left(role, config) };
        info.Challenges.AddRange(Challenges(role));
        return info;
    }

    /// <summary>日志用文本：剩余/总数。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <returns>「剩余/总数」文本。</returns>
    internal static string Summary(RoleInfo role, GameConfig config) =>
        Left(role, config).ToString(CultureInfo.InvariantCulture) + "/" +
        DailyCount(config).ToString(CultureInfo.InvariantCulture);
}
