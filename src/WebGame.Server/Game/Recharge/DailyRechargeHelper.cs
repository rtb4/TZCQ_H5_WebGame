using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 每日累充(DayRechargeCC / RechargeDailyConfig)的当日额度判断与领取。
/// 状态 S27/82：int条数，每条int档位id、int可领取次数；领取 C27/83：int档位id。
/// </summary>
/// <remarks>
/// 客户端面板"今日累充：$$元"取 S27/75 的 dayRmb+dayRmbCard+dayRmbItem 再除以充值比例，
/// 因此三者与档位 recharge(单位元) 比较时必须先换算成元宝，否则永远达不到档位。
/// 每档可领取次数=今日额度整除该档recharge，再减去今日已领次数，
/// 即"每累计充值recharge元增加一次领取"，不再是一次性0/1。
/// </remarks>
internal static class DailyRechargeHelper
{
    /// <summary>列出今天应当显示给客户端的三档及各自可领取次数；读取不写角色。</summary>
    /// <param name="role">权威角色或独立候选。</param><param name="config">固定客户端配置。</param>
    /// <returns>按配置顺序排列的档位标识与可领取次数。</returns>
    public static (int Id, int Count)[] State(RoleInfo role, GameConfig config)
    {
        int day = Math.Max(1, role.PersonalOpenDay);
        long today = TodayAmount(role);
        RechargeInfo state = role.Game.Recharge;
        bool fresh = state.DayRechargeStamp == DayStamp();
        List<(int, int)> rows = [];
        foreach (JsonProperty tier in config.Table("RechargeDailyConfig").EnumerateObject())
        {
            if (!TryActiveTier(tier.Value, day, out JsonElement current))
                continue;
            int id = int.Parse(tier.Name, CultureInfo.InvariantCulture);
            // 客户端只显示 dayRange[0] 已到的档位；未到日期的档位不下发零次数。
            if (day < DayRange(current, 0))
                continue;
            int claimed = fresh ? state.DayRechargeClaimCount.GetValueOrDefault(id) : 0;
            rows.Add((id, Eligible(today, current, claimed)));
        }
        return rows.ToArray();
    }

    /// <summary>领取指定档位一次今日奖励；额度不足该档一次时拒绝。</summary>
    /// <param name="role">失败时整体丢弃的候选角色。</param>
    /// <param name="config">固定客户端档位与物品配置。</param>
    /// <param name="id">RechargeDailyConfig的档位编号。</param>
    /// <returns>确实发奖时为true。</returns>
    public static bool Claim(RoleInfo role, GameConfig config, int id)
    {
        int day = Math.Max(1, role.PersonalOpenDay);
        if (id <= 0 || !config.TryEntry("RechargeDailyConfig", id, out JsonElement group))
            throw new GameplayException("每日累充档位不存在。");
        if (!TryActiveTier(group, day, out JsonElement tier) || day < DayRange(tier, 0))
            throw new GameplayException("该每日累充档位尚未开放。");
        Normalize(role.Game.Recharge);
        RechargeInfo state = role.Game.Recharge;
        int claimed = state.DayRechargeClaimCount.GetValueOrDefault(id);
        if (Eligible(TodayAmount(role), tier, claimed) <= 0)
            throw new GameplayException("今日累充未达到该档位的一次领取额度，或可领取次数已用尽。");
        JsonElement rewards = tier.GetProperty("rewards");
        RewardHelper.Apply(role, config, RewardHelper.Read(rewards));
        state.DayRechargeClaimCount[id] = claimed + 1;
        // 「累计奖励」taskType91(type341)按累计领取礼包次数推进，跨日不清零。
        state.DayRechargeClaimTotal = checked(state.DayRechargeClaimTotal + 1);
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("daily-recharge-claim", id, 1, role.MapId));
        return true;
    }

    /// <summary>今日额度可领取次数：每充值档位recharge元一次，扣除已领次数。</summary>
    /// <param name="today">今日累计充值(元宝)。</param>
    /// <param name="tier">RechargeDailyConfig单档。</param>
    /// <param name="claimed">今日该档已领取次数。</param>
    /// <returns>剩余可领取次数，零表示不可领取。</returns>
    private static int Eligible(long today, JsonElement tier, int claimed)
    {
        long requirement = Requirement(tier);
        if (requirement <= 0)
            return 0;
        long remain = today / requirement - claimed;
        return remain <= 0 ? 0 : checked((int)Math.Min(remain, int.MaxValue));
    }

    /// <summary>今日累计充值(元宝)，与客户端显示的 dayRmb+dayRmbCard+dayRmbItem 同口径。</summary>
    /// <param name="role">候选或已提交角色。</param><returns>今日已确认的充值额度。</returns>
    private static long TodayAmount(RoleInfo role) =>
        checked(RechargeHelper.DayRealAmount(role) + RechargeHelper.DayAmount(role));

    /// <summary>档位门槛换算成元宝(1元=1000元宝)，与充值账本单位一致。</summary>
    /// <param name="tier">RechargeDailyConfig单档。</param><returns>该档需要的元宝数。</returns>
    private static long Requirement(JsonElement tier) =>
        checked((long)CombatEffectHelper.Number(tier, "recharge") * 1000);

    /// <summary>按个人开服日选择当前生效的档位配置；同一档位的日区间可能拆成多段。</summary>
    /// <param name="group">某个档位的全部日区间配置。</param>
    /// <param name="day">当前个人开服日。</param>
    /// <returns>存在可用配置时为true，并输出命中的那一档。</returns>
    private static bool TryActiveTier(JsonElement group, int day, out JsonElement tier)
    {
        tier = default;
        if (group.ValueKind != JsonValueKind.Object)
            return false;
        JsonElement fallback = default;
        foreach (JsonProperty row in group.EnumerateObject())
        {
            if (row.Value.ValueKind != JsonValueKind.Object)
                continue;
            if (fallback.ValueKind == JsonValueKind.Undefined)
                fallback = row.Value;
            if (day >= DayRange(row.Value, 0) && day <= DayRange(row.Value, 1))
            {
                tier = row.Value;
                return true;
            }
        }
        tier = fallback;
        return tier.ValueKind == JsonValueKind.Object;
    }

    /// <summary>读取dayRange的首尾；缺失时视为不限日期。</summary>
    /// <param name="tier">单档配置。</param><param name="index">0为起始日，1为结束日。</param>
    /// <returns>边界日，缺省时起始为1、结束为9999。</returns>
    private static int DayRange(JsonElement tier, int index)
    {
        if (!tier.TryGetProperty("dayRange", out JsonElement range) ||
            range.ValueKind != JsonValueKind.Array || range.GetArrayLength() <= index)
            return index == 0 ? 1 : 9999;
        return range[index].GetInt32();
    }

    /// <summary>把跨日的领取记录清空，并记下今天的日期。</summary>
    /// <param name="state">同一候选内的充值记录。</param>
    private static void Normalize(RechargeInfo state)
    {
        int today = DayStamp();
        if (state.DayRechargeStamp == today)
            return;
        state.DayRechargeStamp = today;
        state.DayRechargeClaimCount.Clear();
    }

    /// <summary>与RechargeHelper相同的UTC+8业务日戳。</summary>
    /// <returns>yyyyMMdd形式的整数。</returns>
    private static int DayStamp()
    {
        DateTime date = DateTime.UtcNow.AddHours(8);
        return date.Year * 10000 + date.Month * 100 + date.Day;
    }
}
