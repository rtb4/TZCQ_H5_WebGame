using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 钜惠工资（活动 41 / type63 每日累充档位抽取工资位数字）：本地 1460 ActivityConfig[41]={tabName:"钜惠工资",
/// activityType:63,timeType:3,startTime:"2-0:0",endTime:"1-1",openLevel:602}；
/// ActivityBtnConfig[41]={type:63,classify:22,sort:51,activityType:1}；ActivityType63Config[41] 五档
/// index 1..5 recharge=0/20000/198000/588000/2000000（元×1000）。
/// 线上 9377 只读实测（2026-12-22 10:28 +08，openDayAddOne=5）：act41 exists=true/open=true，
/// startTime=1797868800/endTime=1797955200（个人当天 00:00~次日 00:00，每日重置），receivedReward=1，
/// listData 五档 posNum=index、receiveNum=6/5/8/6/5（已领工资位数字），canReward=false/hasCompletedAllDraws=true。
/// 客户端主包 ActivityType63Data.init 读取 receivedReward(int)+count(int)+每档(posNum int, receiveNum int)，
/// receiveNum=-1 表示未领、0..9 为已抽工资位；ActivityType63Data.canReward 以
/// getRechargeToday()=dayRmb+dayRmbCard+dayRmbItem 对比档位 recharge；ActivityType63CC.sendWages→C25/125{int id}
/// 抽取下一个达标未领档位；OSATarget63Panel.getAward→C25/2{int id, short 0} 在五档全部领取后领取
/// 拼接数字×10000（客户端 total+"0000"，Discount2 元宝）的工资。工资位数字概率在本地按既有七日登录
/// 授权规则取 0..9 等概率（未对原服抓包验证概率分布）。
/// </summary>
internal static class WagesRewardHelper
{
    public const int ActivityId = 41;
    private const int MaximumIndex = 5;
    private const int FirstDayOffset = 2;
    private const int WagesUnitMultiplier = 10000;
    private const int CurrencyYuanbao = 1;
    private const string DayKey = "41:day";
    private const string ClaimedMaskKey = "41:claimed";
    private const string TotalClaimedKey = "41:reward";

    /// <summary>是否由本模块负责的钜惠工资活动。</summary>
    public static bool IsSupported(int id) => id == ActivityId;

    /// <summary>严格校验活动时间配置与五档递增累充门槛，避免配置异常时静默按默认值运行。</summary>
    private static void ValidateConfig(GameConfig config)
    {
        if (!config.Table("ActivityConfig").TryGetProperty(ActivityId.ToString(CultureInfo.InvariantCulture), out JsonElement entry) ||
            entry.GetProperty("activityType").GetInt32() != 63 ||
            entry.GetProperty("timeType").GetInt32() != 3 ||
            entry.GetProperty("startTime").GetString() != "2-0:0" ||
            entry.GetProperty("endTime").GetString() != "1-1" ||
            entry.GetProperty("openLevel").GetInt32() != 602)
            throw new InvalidDataException("钜惠工资活动时间配置无效。");
        JsonElement[] tiers = OrderedTiers(config);
        if (tiers.Length != MaximumIndex ||
            !tiers.Select(item => item.GetProperty("index").GetInt32()).SequenceEqual(Enumerable.Range(1, MaximumIndex)) ||
            tiers.Any(item => item.GetProperty("recharge").GetInt32() < 0) ||
            tiers[0].GetProperty("recharge").GetInt32() != 0 ||
            tiers.Skip(1).Any(item => item.GetProperty("recharge").GetInt32() <= 0))
            throw new InvalidDataException("钜惠工资档位配置无效。");
    }

    /// <summary>按 index 升序读取五档累充工资位配置。</summary>
    private static JsonElement[] OrderedTiers(GameConfig config) =>
        config.Table("ActivityType63Config").GetProperty(ActivityId.ToString(CultureInfo.InvariantCulture))
            .EnumerateObject().Select(pair => pair.Value)
            .OrderBy(item => item.GetProperty("index").GetInt32()).ToArray();

    /// <summary>本服 UTC+8 业务日戳（yyyyMMdd），用于每日工资位与领取状态重置。</summary>
    private static int DayStamp()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8));
        return now.Year * 10000 + now.Month * 100 + now.Day;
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
    private static void RequireOpen(RoleInfo role, GameConfig config)
    {
        if (!ActivityHelper.IsOpen(role, config, ActivityId))
            throw new GameplayException("钜惠工资活动尚未开放或已经结束。");
    }

    /// <summary>当前业务日累计充值额度（对应客户端 getRechargeToday=dayRmb+dayRmbCard+dayRmbItem；本地 dayRmb 恒 0）。</summary>
    public static long TodayRecharge(RoleInfo role) =>
        RechargeHelper.DayRealAmount(role) + RechargeHelper.DayAmount(role);

    /// <summary>进度中的日键是否等于今天（跨日或缺失时所有当日工资位视为清零，不修改保存状态）。</summary>
    private static bool IsCurrentDay(RoleInfo role) =>
        role.Game.Activities.Progress.TryGetValue(DayKey, out int storedDay) && storedDay == DayStamp();

    private static string DigitKey(int index) => $"41:d{index}";

    /// <summary>当日已领取档位位图（跨日返回 0）。</summary>
    private static int ClaimedMask(RoleInfo role) =>
        IsCurrentDay(role) ? role.Game.Activities.Progress.GetValueOrDefault(ClaimedMaskKey) : 0;

    /// <summary>当日全部档位领取后是否已领取元宝总工资。</summary>
    private static bool TotalClaimed(RoleInfo role) =>
        IsCurrentDay(role) && role.Game.Activities.Progress.GetValueOrDefault(TotalClaimedKey) == 1;

    /// <summary>某档已抽取的工资位数字 0..9（未领或跨日返回 0，调用方以位图区分）。</summary>
    private static int Digit(RoleInfo role, int index) =>
        IsCurrentDay(role) ? role.Game.Activities.Progress.GetValueOrDefault(DigitKey(index)) : 0;

    /// <summary>跨日后的首次领取重置当日位图、总工资标记与五档数字。</summary>
    private static void ResetToToday(RoleInfo role)
    {
        ActivityStateInfo state = role.Game.Activities;
        state.Progress[DayKey] = DayStamp();
        state.Progress[ClaimedMaskKey] = 0;
        state.Progress[TotalClaimedKey] = 0;
        for (int index = 1; index <= MaximumIndex; index++)
            state.Progress[DigitKey(index)] = 0;
    }

    /// <summary>按 1..5 顺序拼接已抽取的工资位数字并乘 10000（客户端 total+"0000" 元宝）。</summary>
    private static long TotalWages(RoleInfo role, JsonElement[] tiers)
    {
        long total = 0;
        foreach (JsonElement tier in tiers)
        {
            int index = tier.GetProperty("index").GetInt32();
            total = checked(total * 10 + Digit(role, index));
        }
        return checked(total * WagesUnitMultiplier);
    }

    /// <summary>
    /// 领取下一个达标且未领取的档位工资位数字（C25/125，正文仅活动号）。
    /// 每档每日一次，跨日重置；未达门槛与客户端 Lang.Discount1 同文案拒绝。
    /// </summary>
    public static void ClaimTier(RoleInfo role, GameConfig config)
    {
        RequireOpen(role, config);
        JsonElement[] tiers = OrderedTiers(config);
        int mask = ClaimedMask(role);
        JsonElement? next = null;
        foreach (JsonElement tier in tiers)
        {
            int index = tier.GetProperty("index").GetInt32();
            if ((mask & (1 << (index - 1))) == 0)
            {
                next = tier;
                break;
            }
        }
        if (next is null)
            throw new GameplayException("今日工资已全部领取。");
        int tierIndex = next.Value.GetProperty("index").GetInt32();
        int threshold = next.Value.GetProperty("recharge").GetInt32();
        if (TodayRecharge(role) < threshold)
            throw new GameplayException("不满足抽取条件");
        if (!IsCurrentDay(role))
            ResetToToday(role);
        ActivityStateInfo state = role.Game.Activities;
        int digit = RandomNumberGenerator.GetInt32(10);
        state.Progress[DigitKey(tierIndex)] = digit;
        state.Progress[ClaimedMaskKey] = state.Progress.GetValueOrDefault(ClaimedMaskKey) | (1 << (tierIndex - 1));
    }

    /// <summary>
    /// 五档全部领取后领取拼接数字×10000 元宝总工资（C25/2 index=0）；每日一次，零数字不发空奖。
    /// </summary>
    public static void ClaimTotal(RoleInfo role, GameConfig config)
    {
        RequireOpen(role, config);
        JsonElement[] tiers = OrderedTiers(config);
        int mask = ClaimedMask(role);
        int allMask = 0;
        foreach (JsonElement tier in tiers)
            allMask |= 1 << (tier.GetProperty("index").GetInt32() - 1);
        if ((mask & allMask) != allMask)
            throw new GameplayException("尚未领取全部工资档位。");
        if (TotalClaimed(role))
            throw new GameplayException("今日工资已经领取。");
        long amount = TotalWages(role, tiers);
        if (amount > 0)
            RewardHelper.Apply(role, config, [new RewardInfo(0, CurrencyYuanbao, amount)]);
        role.Game.Activities.Progress[TotalClaimedKey] = 1;
    }

    /// <summary>
    /// 编码 S25/7 type63 正文：receivedReward(int) + 档数(int) + 每档(posNum=index int, receiveNum int)；
    /// 未领取档位 receiveNum=-1，已领取档位为抽取的 0..9 工资位数字（对齐线上只读 listData）。
    /// </summary>
    public static short WriteState(RoleInfo role, GameConfig config, GameByteWriter data)
    {
        ValidateConfig(config);
        JsonElement[] tiers = OrderedTiers(config);
        bool current = IsCurrentDay(role);
        int mask = current ? role.Game.Activities.Progress.GetValueOrDefault(ClaimedMaskKey) : 0;
        data.Int(TotalClaimed(role) ? 1 : 0);
        data.Int(tiers.Length);
        foreach (JsonElement tier in tiers)
        {
            int index = tier.GetProperty("index").GetInt32();
            bool claimed = (mask & (1 << (index - 1))) != 0;
            data.Int(index);
            data.Int(claimed ? Digit(role, index) : -1);
        }
        return 63;
    }
}
