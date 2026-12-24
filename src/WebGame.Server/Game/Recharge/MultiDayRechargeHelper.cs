using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 开服活动"每日充值"(OSATarget0Panel4 / MultiDayRechargeConfig / Recharge.postMuchDayRecReward)
/// 的本日累计充值额度、连充天数与领取。客户端状态为 S27/12：int mRecNum, byte mReward,
/// short mDayNum；领取为 C27/11(sendBaseProto(11)，无正文)。
/// </summary>
internal static class MultiDayRechargeHelper
{
    /// <summary>读取登录与差异通知使用的权威三元组；按业务日惰性归零当日累计，不写角色。</summary>
    /// <remarks>额度单位与 MultiDayRechargeConfig.num 一致，均为元宝(1元=1000元宝)。</remarks>
    /// <param name="role">当前角色快照。</param>
    /// <returns>本日累计额度、当日已领标记、当前连充天数。</returns>
    public static (int RecNum, int Reward, int DayNum) State(RoleInfo role)
    {
        RechargeInfo state = role.Game.Recharge;
        bool sameDay = state.MultiDayStamp == DayStamp();
        return (sameDay ? (int)Math.Min(state.MultiDayRecNum, int.MaxValue) : 0,
            sameDay ? state.MultiDayReward : 0, Math.Max(1, state.MultiDayNum));
    }

    /// <summary>把一次成功充值计入本日累计；跨日先归零，新充值重新开放当前档领取。</summary>
    /// <param name="role">同一提交内的候选角色。</param>
    /// <param name="yb">本次充值折合的元宝数(1元=1000元宝)，不能传元数。</param>
    public static void Add(RoleInfo role, long yb)
    {
        RechargeInfo state = role.Game.Recharge;
        Normalize(state);
        if (yb > 0)
            state.MultiDayRecNum = checked(state.MultiDayRecNum + yb);
        state.MultiDayReward = 0;
    }

    /// <summary>领取当前连充档位奖励并推进到下一档。</summary>
    /// <param name="role">同一提交内的候选角色。</param>
    /// <param name="config">固定配置。</param>
    /// <returns>确实发奖并推进档位时为真。</returns>
    public static bool Claim(RoleInfo role, GameConfig config)
    {
        RechargeInfo state = role.Game.Recharge;
        Normalize(state);
        JsonElement table = config.Table("MultiDayRechargeConfig");
        if (!table.TryGetProperty(state.MultiDayNum.ToString(CultureInfo.InvariantCulture), out JsonElement tier))
            return false;
        int need = CombatEffectHelper.Number(tier, "num");
        if (state.MultiDayReward != 0 || need <= 0 || state.MultiDayRecNum < need)
            return false;
        JsonElement awards = tier.GetProperty("awardList");
        int openDay = Math.Max(1, role.PersonalOpenDay);
        // 客户端按openDayAddOne取不超过当前开服日的最大档位，没有更早档时取最小档。
        JsonElement chosen = awards.EnumerateObject()
            .Where(entry => int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int day)
                && day <= openDay)
            .OrderByDescending(entry => int.Parse(entry.Name, CultureInfo.InvariantCulture))
            .Select(entry => entry.Value).FirstOrDefault();
        if (chosen.ValueKind != JsonValueKind.Array)
            chosen = awards.EnumerateObject()
                .OrderBy(entry => int.Parse(entry.Name, CultureInfo.InvariantCulture)).First().Value;
        RewardHelper.Apply(role, config, RewardHelper.Read(chosen));
        state.MultiDayReward = 1;
        state.MultiDayRecNum = 0;
        state.MultiDayNum += 1;
        return true;
    }

    /// <summary>把跨日的当日累计与领取标记归零，并初始化连充天数。</summary>
    /// <param name="state">同一候选内的充值记录。</param>
    private static void Normalize(RechargeInfo state)
    {
        if (state.MultiDayNum < 1)
            state.MultiDayNum = 1;
        int today = DayStamp();
        if (state.MultiDayStamp != today)
        {
            state.MultiDayStamp = today;
            state.MultiDayRecNum = 0;
            state.MultiDayReward = 0;
        }
    }

    /// <summary>与RechargeHelper相同的UTC+8业务日戳。</summary>
    /// <returns>yyyyMMdd形式的整数。</returns>
    private static int DayStamp()
    {
        DateTime date = DateTime.UtcNow.AddHours(8);
        return date.Year * 10000 + date.Month * 100 + date.Day;
    }
}
