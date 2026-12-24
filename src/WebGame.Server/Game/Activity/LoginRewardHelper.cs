using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 开服第3~7天登录奖励（type7，classify22 沉默庆典）：
/// 本地 1460 同时存在两条同构配置——活动 19（ActivityConfig[19]）与活动 2580（ActivityConfig[2580]，线上 9377 今日开放 id）：
/// 均为 timeType=3、startTime=2-0:0、endTime=4-4，ActivityType7Config 四档 type=237 target=1..4（奖励逐项一致）。
/// 线上 9377 同配置活动 2580（2-0:0~4-4）实测 S25/7 startTime=开服第3天00:00、endTime=+4天（第7天00:00），
/// num 为活动窗口内已登录天数、isTaskFinsh=num>=target、rewardState bit0 为已领取。
/// 两条活动各自独立登记登录天数位图与已领取键，互不共享进度/领取事实。
/// </summary>
internal static class LoginRewardHelper
{
    /// <summary>本地 1460 主登录奖励活动号（兼容既有状态与测试）。</summary>
    public const int ActivityId = 19;

    /// <summary>线上 9377 同构登录奖励活动号（ActivityConfig[2580]，线上 day6 开放）。</summary>
    public const int OnlineActivityId = 2580;

    /// <summary>本模块负责的全部登录奖励活动号（19 与 2580 配置同构、状态独立）。</summary>
    public static readonly int[] ActivityIds = [ActivityId, OnlineActivityId];

    private const int TargetType = 237;
    private const int FirstDayOffset = 2; // 2-0:0：个人开服第3天00:00开启
    private const int WindowDays = 4;     // 线上同配置活动2580实测 +4天：个人第3~6天，第7天00:00关闭

    /// <summary>是否由本模块负责登录奖励活动。</summary>
    public static bool IsSupported(int id) => Array.IndexOf(ActivityIds, id) >= 0;

    /// <summary>每个活动独立的登录天数位图键，避免 19 与 2580 共享进度。</summary>
    private static string LoginMaskKey(int id) => $"login-reward:{id}:days";

    /// <summary>严格校验 1460 配置形状，避免时间或档位类型不符时静默按默认值运行。</summary>
    private static void ValidateConfig(GameConfig config, int id)
    {
        if (!config.Table("ActivityConfig").TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out JsonElement entry) ||
            entry.GetProperty("activityType").GetInt32() != 7 || entry.GetProperty("timeType").GetInt32() != 3 ||
            entry.GetProperty("startTime").GetString() != "2-0:0" || entry.GetProperty("endTime").GetString() != "4-4")
            throw new InvalidDataException($"登录奖励活动{id}时间配置无效。");
        JsonElement entries = config.Table("ActivityType7Config").GetProperty(id.ToString(CultureInfo.InvariantCulture));
        int[] indexes = entries.EnumerateObject().Select(pair => pair.Value).OrderBy(item => item.GetProperty("index").GetInt32())
            .Select(item => item.GetProperty("index").GetInt32()).ToArray();
        if (indexes.Length != 4 || !indexes.SequenceEqual([1, 2, 3, 4]) ||
            entries.EnumerateObject().Any(pair => pair.Value.GetProperty("type").GetInt32() != TargetType ||
                pair.Value.GetProperty("target").GetInt32() < 1))
            throw new InvalidDataException($"登录奖励活动{id}档位配置无效。");
    }

    /// <summary>个人开服第3天00:00至第7天00:00，共4个完整个人日窗口。</summary>
    public static (int Start, int End) Times(RoleInfo role, GameConfig config, int id)
    {
        ValidateConfig(config, id);
        DateTimeOffset personal = role.PersonalOpenTime;
        DateTimeOffset origin = new(personal.Date, personal.Offset);
        return (checked((int)origin.AddDays(FirstDayOffset).ToUnixTimeSeconds()),
            checked((int)origin.AddDays(FirstDayOffset + WindowDays).ToUnixTimeSeconds()));
    }

    /// <summary>真人成功入游时按个人开服日登记一次窗口内登录事实，同日重登幂等；19 与 2580 各自独立登记。</summary>
    public static void OnRealLogin(RoleInfo role, GameConfig config)
    {
        int day = role.PersonalOpenDay;
        int index = day - (FirstDayOffset + 1);
        if (index < 0 || index >= WindowDays) return;
        Dictionary<string, int> progress = role.Game.Activities.Progress;
        foreach (int id in ActivityIds)
        {
            ValidateConfig(config, id);
            string key = LoginMaskKey(id);
            progress[key] = progress.GetValueOrDefault(key) | (1 << index);
        }
    }

    /// <summary>活动窗口内已登录的不同个人日数量，最多4天。</summary>
    public static int LoginDays(RoleInfo role, GameConfig config, int id)
    {
        ValidateConfig(config, id);
        int mask = role.Game.Activities.Progress.GetValueOrDefault(LoginMaskKey(id)) & ((1 << WindowDays) - 1);
        return BitOperations.PopCount((uint)mask);
    }

    /// <summary>领取已达累计登录天数的档位，每档仅一次并写入该活动独立的标准已领取键。</summary>
    public static void ClaimTarget(RoleInfo role, GameConfig config, int id, int index)
    {
        RequireOpen(role, config, id);
        if (!config.Table("ActivityType7Config").GetProperty(id.ToString(CultureInfo.InvariantCulture))
                .TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement rule) ||
            rule.GetProperty("type").GetInt32() != TargetType)
            throw new GameplayException("登录奖励档位不存在。");
        string key = ActivityHelper.Key(id, index);
        int target = rule.GetProperty("target").GetInt32();
        if (role.Game.Activities.Claimed.Contains(key) || LoginDays(role, config, id) < target)
            throw new GameplayException("累计登录天数不足或奖励已经领取。");
        RewardHelper.Apply(role, config, RewardHelper.Read(rule.GetProperty("reward")));
        role.Game.Activities.Claimed.Add(key);
        UIMessage.SendLogger($"登录奖励领取：角色{role.ActorId}（{role.Name}）活动{id}第{index}档（{rule.GetProperty("name").GetString()}）（r186 登录奖励）。");
    }

    /// <summary>编码 S25/7 type7 正文：isUnlockCostReward + 档位数 + 每档(index,进度,领取位,总次数-1,完成位) + score/scoreState。</summary>
    public static short WriteState(RoleInfo role, GameConfig config, int id, GameByteWriter data)
    {
        ValidateConfig(config, id);
        JsonElement entries = config.Table("ActivityType7Config").GetProperty(id.ToString(CultureInfo.InvariantCulture));
        JsonElement[] ordered = entries.EnumerateObject().Select(pair => pair.Value)
            .OrderBy(item => item.GetProperty("index").GetInt32()).ToArray();
        int days = LoginDays(role, config, id);
        data.Int(0);
        data.Int(ordered.Length);
        foreach (JsonElement item in ordered)
        {
            int index = item.GetProperty("index").GetInt32();
            int target = item.GetProperty("target").GetInt32();
            int progress = Math.Min(target, days);
            bool claimed = role.Game.Activities.Claimed.Contains(ActivityHelper.Key(id, index));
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

    /// <summary>拒绝未开放或已过窗口的领取请求。</summary>
    public static void RequireOpen(RoleInfo role, GameConfig config, int id)
    {
        if (!ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("登录奖励活动尚未开放或已经结束。");
    }
}
