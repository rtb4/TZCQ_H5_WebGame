namespace WebGame.Server;

/// <summary>
/// 每日限次活动（客户端 PackageID.DailyLimitActivity=125）本地状态计算。
/// 岁典夺宝 43 号“重返地球”（DailyLimitActivityId.BackEarth）按 ReliveSysFbBase.openTime 投影，
/// 供原生活动面板 8892 的进入按钮（ActivityType36CC.getActFbOpen）与红点判定消费。
/// </summary>
internal static class DailyLimitActivityHelper
{
    /// <summary>客户端 DailyLimitActivityId.BackEarth（岁典夺宝每日限次活动号）。</summary>
    internal const int BackEarthId = 43;
    /// <summary>客户端 DailyLimitActivityId.CrossTower（735 荡妖除魔跨服推塔每日限次活动号）。</summary>
    internal const int CrossTowerId = 40;
    /// <summary>客户端 DailyLimitActivityStateType.ing。</summary>
    internal const int StateIng = 1;
    /// <summary>客户端 DailyLimitActivityStateType.wait（活动未开启；EndTimeUnix 为下次开启 Unix 秒）。</summary>
    internal const int StateWait = 2;
    /// <summary>客户端 DailyLimitActivityStateType.end。</summary>
    internal const int StateEnd = 3;

    /// <summary>
    /// 单条每日限次活动状态：State 为客户端枚举值（1=进行中、3=已结束）；
    /// EndTimeUnix 为当前开放窗口结束的 Unix 秒（不在窗口内为 0）；NextStartUnixMs 为严格晚于当前时刻的下一次开启毫秒。
    /// </summary>
    internal readonly record struct Entry(int Id, int State, int EndTimeUnix, long NextStartUnixMs);

    /// <summary>
    /// 按当前时刻计算岁典夺宝每日限次状态与下次开启时间；支持 ReliveSysFbHelper.Now 的测试时间覆盖。
    /// 覆盖昨天至明天的窗口，兼容跨夜时段（结束时刻早于开始时刻时顺延到次日）。
    /// </summary>
    internal static Entry BackEarth(GameConfig config, DateTimeOffset now)
    {
        DateTimeOffset localNow = now.ToOffset(TimeSpan.FromHours(8));
        DateTimeOffset dayStart = new(localNow.Year, localNow.Month, localNow.Day, 0, 0, 0, TimeSpan.FromHours(8));
        int endTime = 0;
        long nextStart = 0;
        foreach ((TimeSpan startClock, TimeSpan endClock) in ReliveSysFbHelper.OpenWindows(config))
        {
            if (startClock == endClock) continue;
            for (int offset = -1; offset <= 2; offset++)
            {
                DateTimeOffset start = dayStart.AddDays(offset) + startClock;
                DateTimeOffset end = dayStart.AddDays(offset) + endClock;
                if (endClock < startClock) end = end.AddDays(1);
                if (localNow >= start && localNow < end)
                    endTime = checked((int)end.ToUnixTimeSeconds());
                if (start > localNow)
                {
                    long candidate = start.ToUnixTimeMilliseconds();
                    if (nextStart == 0 || candidate < nextStart) nextStart = candidate;
                }
            }
        }
        int state = endTime > 0 ? StateIng : StateEnd;
        return new Entry(BackEarthId, state, endTime, nextStart);
    }

    /// <summary>
    /// 735 荡妖除魔（活动号 40）每日限次状态：仅当角色 OpenSystems 含 735 时返回条目。
    /// 每日 12:00-12:20（UTC+8），开服第 2 天开放；窗口内 ing，窗口外 wait 且 EndTimeUnix 为下次开启 Unix 秒。
    /// 仅测试进程可用 WEBGAME_CROSSTOWER_OPEN=1/0 强制开/关。
    /// </summary>
    internal static Entry? CrossTower(GameConfig config, RoleInfo? role, DateTimeOffset now) =>
        CrossTowerHelper.DailyLimitEntry(config, role, now);

    /// <summary>活动 40 下次开启 Unix 毫秒；用于 C125/3 响应，不依赖角色是否已开放。</summary>
    internal static long CrossTowerNextStartUnixMs(GameConfig config, DateTimeOffset now) =>
        CrossTowerHelper.NextStartUnixMs(config, now);
}
