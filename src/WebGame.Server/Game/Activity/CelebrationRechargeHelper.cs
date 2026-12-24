using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 庆典充值（活动 26 / type7 累计真充档）：本地 1460 ActivityConfig[26]={tabName:"庆典充值",activityType:7,
/// timeType:3,startTime:"2-0:0",endTime:"1-1",openLevel:602,pageSkin:"ActType7Skin1_2"}；
/// ActivityType7Config[26] 九档 type14 target=100000..20000000（当日累计真充，单位元×1000）。
/// 线上 9377 只读实测（2026-12-22 09:56 +08，openDayAddOne=5）：act26 exists=true/open=true/canReward=false，
/// startTime=1797868800/endTime=1797955200（个人当天 00:00~次日 00:00，每日重置），listData 九档：
/// index1..5 num=target（100000..2000000）、index6..9 num=当前当日真充 2577000、totNum=-1、
/// 达成未领 rewardState=[1,0]/sortN=2/isTaskFinsh=1、未达 [0,0]/sortN=1/isTaskFinsh=0。
/// 每日进度以 RechargeHelper.DayRealAmount（UTC+8 业务日）为唯一来源；个人开服第 3 天（2-0:0 偏移 2 天）起每日 00:00 刷新。
/// </summary>
internal static class CelebrationRechargeHelper
{
    public const int ActivityId = 26;
    private const int TargetType = 14;
    private const int FirstDayOffset = 2;
    private const int MaximumIndex = 9;
    private const string DayKey = "26:day";
    private const string ClaimedMaskKey = "26:claimed";

    /// <summary>是否由本模块负责的庆典充值活动。</summary>
    public static bool IsSupported(int id) => id == ActivityId;

    /// <summary>严格校验活动与九档累计真充配置，避免配置异常时静默按默认值运行。</summary>
    private static void ValidateConfig(GameConfig config)
    {
        if (!config.Table("ActivityConfig").TryGetProperty(ActivityId.ToString(CultureInfo.InvariantCulture), out JsonElement entry) ||
            entry.GetProperty("activityType").GetInt32() != 7 ||
            entry.GetProperty("timeType").GetInt32() != 3 ||
            entry.GetProperty("startTime").GetString() != "2-0:0" ||
            entry.GetProperty("endTime").GetString() != "1-1" ||
            entry.GetProperty("openLevel").GetInt32() != 602)
            throw new InvalidDataException("庆典充值活动时间配置无效。");
        JsonElement entries = config.Table("ActivityType7Config").GetProperty(ActivityId.ToString(CultureInfo.InvariantCulture));
        var ordered = entries.EnumerateObject().Select(pair => pair.Value)
            .OrderBy(item => item.GetProperty("index").GetInt32()).ToArray();
        if (ordered.Length != MaximumIndex ||
            !ordered.Select(item => item.GetProperty("index").GetInt32()).SequenceEqual(Enumerable.Range(1, MaximumIndex)) ||
            ordered.Any(item => item.GetProperty("type").GetInt32() != TargetType ||
                item.GetProperty("target").GetInt32() <= 0 ||
                !item.TryGetProperty("reward", out JsonElement reward) || reward.ValueKind != JsonValueKind.Array))
            throw new InvalidDataException("庆典充值档位配置无效。");
    }

    /// <summary>与 RechargeHelper.DayRealAmount 相同的 UTC+8 业务日键。</summary>
    private static int DayStamp()
    {
        DateTime date = DateTime.UtcNow.AddHours(8);
        return date.Year * 10000 + date.Month * 100 + date.Day;
    }

    /// <summary>个人开服第 3 天（2-0:0 偏移 2 天）起每日 UTC+8 00:00~次日 00:00 窗口；未到第 3 天返回未来窗口。</summary>
    public static (int Start, int End) Times(RoleInfo role, GameConfig config)
    {
        ValidateConfig(config);
        DateTimeOffset personal = role.PersonalOpenTime;
        DateTimeOffset origin = new DateTimeOffset(personal.Date, personal.Offset).AddDays(FirstDayOffset);
        DateTimeOffset now = DateTimeOffset.UtcNow.ToOffset(personal.Offset);
        DateTimeOffset today = new DateTimeOffset(now.Date, personal.Offset);
        if (today < origin)
            return (checked((int)origin.ToUnixTimeSeconds()), checked((int)origin.AddDays(1).ToUnixTimeSeconds()));
        return (checked((int)today.ToUnixTimeSeconds()), checked((int)today.AddDays(1).ToUnixTimeSeconds()));
    }

    /// <summary>拒绝未开放或超出每日窗口的领取请求。</summary>
    public static void RequireOpen(RoleInfo role, GameConfig config)
    {
        if (!ActivityHelper.IsOpen(role, config, ActivityId))
            throw new GameplayException("庆典充值活动尚未开放或已经结束。");
    }

    /// <summary>读取当前业务日已领取档位位图（跨日或日期键缺失返回 0，不修改状态）。</summary>
    private static int ClaimedMask(RoleInfo role, int day)
    {
        ActivityStateInfo state = role.Game.Activities;
        if (!state.Progress.TryGetValue(DayKey, out int storedDay) || storedDay != day)
            return 0;
        return state.Progress.GetValueOrDefault(ClaimedMaskKey);
    }

    /// <summary>领取已达当日累计真充门槛的档位，每档每业务日一次并写入标准进度键（26:day/26:claimed）。</summary>
    public static void ClaimTarget(RoleInfo role, GameConfig config, int index)
    {
        RequireOpen(role, config);
        if (index < 1 || index > MaximumIndex ||
            !config.Table("ActivityType7Config").GetProperty(ActivityId.ToString(CultureInfo.InvariantCulture))
                .TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement rule) ||
            rule.GetProperty("type").GetInt32() != TargetType)
            throw new GameplayException("庆典充值档位不存在。");
        int day = DayStamp();
        ActivityStateInfo state = role.Game.Activities;
        if (!state.Progress.TryGetValue(DayKey, out int storedDay) || storedDay != day)
        {
            state.Progress[DayKey] = day;
            state.Progress[ClaimedMaskKey] = 0;
        }
        int mask = state.Progress.GetValueOrDefault(ClaimedMaskKey);
        int bit = 1 << (index - 1);
        if ((mask & bit) != 0)
            throw new GameplayException("该档奖励已经领取。");
        int target = rule.GetProperty("target").GetInt32();
        if (RechargeHelper.DayRealAmount(role) < target)
            throw new GameplayException("今日累计充值尚未达到该档条件。");
        RewardHelper.Apply(role, config, RewardHelper.Read(rule.GetProperty("reward")));
        state.Progress[ClaimedMaskKey] = mask | bit;
    }

    /// <summary>编码 S25/7 type7 正文：与通用 type7 同布局（isUnlockCostReward+档位数+每档 index/进度/领取位/totNum-1/完成位+score/scoreState）。</summary>
    public static short WriteState(RoleInfo role, GameConfig config, GameByteWriter data)
    {
        ValidateConfig(config);
        JsonElement entries = config.Table("ActivityType7Config").GetProperty(ActivityId.ToString(CultureInfo.InvariantCulture));
        JsonElement[] ordered = entries.EnumerateObject().Select(pair => pair.Value)
            .OrderBy(item => item.GetProperty("index").GetInt32()).ToArray();
        long dayAmount = RechargeHelper.DayRealAmount(role);
        int mask = ClaimedMask(role, DayStamp());
        data.Int(0);
        data.Int(ordered.Length);
        foreach (JsonElement item in ordered)
        {
            int index = item.GetProperty("index").GetInt32();
            int target = item.GetProperty("target").GetInt32();
            int progress = (int)Math.Min(target, dayAmount);
            bool claimed = (mask & (1 << (index - 1))) != 0;
            data.Int(index);
            data.Int(progress);
            data.Int(claimed ? 1 : 0);
            data.Int(-1);
            data.Int(progress >= target ? 1 : 0);
        }
        data.Int(0);
        data.Int(0);
        return 7;
    }
}
