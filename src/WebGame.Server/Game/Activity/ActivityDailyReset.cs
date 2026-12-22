using System.Globalization;

namespace WebGame.Server;

/// <summary>礼包类活动的每日计数跨日归零，供各 type2/type65 礼包helper共用。</summary>
internal static class ActivityDailyReset
{
    /// <summary>当前 UTC+8 日键，与客户端日切一致。</summary>
    /// <returns>yyyyMMdd 形式的整数日键。</returns>
    internal static int Today() => int.Parse(DateTimeOffset.UtcNow
        .ToOffset(TimeSpan.FromHours(8)).ToString("yyyyMMdd", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    /// <summary>
    /// 跨日时把该活动已记录的每日购买数全部清零，并写入今天的日键。
    /// 必须在写入今天第一次购买之前调用：原实现先写日键再取 <c>Daily()+1</c>，
    /// 日键被改成今天后 <c>Daily()</c> 读到的是昨天残留的计数，买一个档位就会把
    /// 昨天买过的其余档位一起算成今天已买（实机上庆典礼包买第1档后其余礼包全变已购买）。
    /// </summary>
    /// <param name="state">角色活动状态。</param><param name="dayKey">该活动的日键，如 <c>2424:day</c>。</param>
    /// <param name="dailyKeyPrefix">每日计数键前缀，如 <c>2424:</c>；键形如 <c>2424:3:daily</c>。</param>
    /// <returns>本次是否发生了跨日归零。</returns>
    internal static bool Normalize(ActivityStateInfo state, string dayKey, string dailyKeyPrefix)
    {
        if (state.Progress.GetValueOrDefault(dayKey) == Today())
            return false;
        foreach (string key in state.Progress.Keys
                     .Where(key => key.StartsWith(dailyKeyPrefix, StringComparison.Ordinal) &&
                                   key.EndsWith(":daily", StringComparison.Ordinal))
                     .ToArray())
            state.Progress[key] = 0;
        state.Progress[dayKey] = Today();
        return true;
    }
}
