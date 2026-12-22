using System.Security.Cryptography;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>依据天命赐福当前UI、真实分类奖池和明确保底保存抽取及兑换事实。</summary>
internal static class DivineBlessingHelper
{
    internal const string Prefix = "stronger:divine:";

    /// <summary>读取永久计数或当前业务日计数，旧日期只在展示时视为零。</summary>
    /// <param name="role">权威角色或独立候选。</param><param name="key">字段名。</param>
    /// <param name="daily">是否每日重置。</param><returns>非负计数。</returns>
    internal static int Read(RoleInfo role, string key, bool daily = false) =>
        daily && role.Game.Counters.GetValueOrDefault(Prefix + "day") != ItemUseCountHelper.CurrentDay()
            ? 0 : Math.Max(0, role.Game.Counters.GetValueOrDefault(Prefix + key));

    /// <summary>旧存档没有百连开关时默认开放，显式关闭后仍尊重玩家选择。</summary>
    /// <param name="role">角色事实。</param><returns>是否显示百连入口。</returns>
    internal static bool HundredEnabled(RoleInfo role) =>
        !role.Game.Counters.TryGetValue(Prefix + "hundred", out int enabled) || enabled != 0;

    /// <summary>按付款来源逐抽核实分档费用，并在同一候选内结算保底、倍率及抽奖积分。</summary>
    /// <param name="role">未发布的角色快照。</param><param name="config">固定配置。</param>
    /// <param name="payType">1为天命卷，2为绑定灵符。</param><param name="count">单抽、十抽或百抽。</param>
    /// <returns>展示奖励和对应倍率特效编号。</returns>
    internal static (RewardInfo[] Rewards, int[] DropIds) Draw(RoleInfo role, GameConfig config, int payType, int count)
    {
        if (payType is not (1 or 2) || count is not (1 or 10 or 100))
            throw new GameplayException("天命赐福抽取方式无效。");
        NormalizeDay(role);
        int today = Read(role, "today", true);
        int maximum = config.Table("FateBlessingBaseConfig").GetProperty("dailyDraw").GetInt32();
        if (today > maximum - count)
            throw new GameplayException("今日天命赐福次数已达到上限。");
        List<RewardInfo> rewards = [];
        List<int> effects = [];
        int lingfu = Read(role, "lingfu", true);
        JsonElement[] tiers = config.Table("FateBlessingSystemConfig").EnumerateObject().Select(p => p.Value)
            .OrderBy(p => p.GetProperty("count").GetInt32()).ToArray();
        JsonElement pool = config.Entry("LotteryTreasureConfig", 38).GetProperty("1");
        for (int i = 0; i < count; i++)
        {
            // 逐次找档位，十抽/百抽跨越100/300次边界时不能沿用整批的旧价格。
            JsonElement tier = tiers.Last(p => p.GetProperty("count").GetInt32() <= lingfu + 1);
            JsonElement cost = tier.GetProperty(payType == 1 ? "cost" : "costTemp");
            RewardHelper.Consume(role, config, [ReadReward(cost)]);
            if (payType == 2) lingfu = checked(lingfu + 1);
            int ordinal = today + i + 1;
            int qualityLimit = ordinal == 4000 ? 1 : ordinal is 1000 or 2000 or 3000 or 5000 ? 2 :
                ordinal is 300 or 500 ? 3 : 4;
            int[] weights = [5, 25, 670, 9300];
            int roll = RandomNumberGenerator.GetInt32(weights.Take(qualityLimit).Sum());
            int quality = 0;
            while (roll >= weights[quality]) roll -= weights[quality++];
            RewardInfo[] candidates = RewardHelper.Read(pool.GetProperty((quality + 1).ToString()).GetProperty("itemArr"));
            RewardInfo prize = candidates[RandomNumberGenerator.GetInt32(candidates.Length)];
            // 配置没有倍率概率；采用已批准的90%/7%/2%/1%，仅放大本次奖品。
            int multiplierRoll = RandomNumberGenerator.GetInt32(100);
            int multiplier = multiplierRoll < 90 ? 1 : multiplierRoll < 97 ? 2 : multiplierRoll < 99 ? 3 : 4;
            rewards.Add(prize with { Count = checked(prize.Count * multiplier) });
            if (multiplier > 1) effects.Add(24055 + multiplier);
            rewards.AddRange(RewardHelper.Read(tier.GetProperty("rewards")));
        }
        RewardHelper.Apply(role, config, rewards);
        role.Game.Counters[Prefix + "today"] = checked(today + count);
        role.Game.Counters[Prefix + "lingfu"] = lingfu;
        role.Game.Counters[Prefix + "total"] = checked(Read(role, "total") + count);
        return (rewards.GroupBy(p => (p.Type, p.Id)).Select(g => new RewardInfo(g.Key.Type, g.Key.Id,
            checked(g.Sum(p => p.Count)))).ToArray(), effects.ToArray());
    }

    /// <summary>领取累计抽取阶段奖励，位图和奖励同次保存。</summary>
    /// <param name="role">独立角色快照。</param><param name="config">固定配置。</param><param name="index">真实阶段编号。</param>
    internal static void Claim(RoleInfo role, GameConfig config, int index)
    {
        if (index is < 1 or > 31 || !config.TryEntry("FateBlessingReachConfig", index, out JsonElement rule))
            throw new GameplayException("天命赐福阶段不存在。");
        int bit = 1 << (index - 1);
        int mask = Read(role, "reward");
        if ((mask & bit) != 0 || Read(role, "total") < rule.GetProperty("reachCount").GetInt32())
            throw new GameplayException("累计抽取次数不足或奖励已领取。");
        RewardHelper.Apply(role, config, RewardHelper.Read(rule.GetProperty("rewards")));
        role.Game.Counters[Prefix + "reward"] = mask | bit;
    }

    /// <summary>按配置的每日或终身限购兑换，整批成本与奖励由角色保存统一提交。</summary>
    /// <param name="role">独立角色快照。</param><param name="config">固定配置。</param>
    /// <param name="index">商品配置编号。</param><param name="count">本次购买数量。</param>
    internal static void Exchange(RoleInfo role, GameConfig config, int index, int count)
    {
        if (count is < 1 or > 9999 || !config.TryEntry("FateBlessingPointConfig", index, out JsonElement rule))
            throw new GameplayException("天命兑换商品或数量无效。");
        NormalizeDay(role);
        int used = Bought(role, rule);
        int period = rule.GetProperty("limitType").GetInt32();
        if (period != 0 && used > rule.GetProperty("limitCount").GetInt32() - count)
            throw new GameplayException("天命兑换次数不足。");
        RewardHelper.Consume(role, config, RewardHelper.Read(rule.GetProperty("costs"))
            .Select(p => p with { Count = checked(p.Count * count) }));
        RewardHelper.Apply(role, config, RewardHelper.Read(rule.GetProperty("rewards"))
            .Select(p => p with { Count = checked(p.Count * count) }));
        role.Game.Counters[Prefix + (period == 1 ? "daily-shop:" : "shop:") + index] = checked(used + count);
    }

    /// <summary>读取商品周期计数，客户端枚举Day=1、Lifelong=3。</summary>
    /// <param name="role">角色事实。</param><param name="rule">商品配置。</param><returns>当前周期已兑换数量。</returns>
    internal static int Bought(RoleInfo role, JsonElement rule) => Read(role,
        (rule.GetProperty("limitType").GetInt32() == 1 ? "daily-shop:" : "shop:") + rule.GetProperty("index").GetInt32(),
        rule.GetProperty("limitType").GetInt32() == 1);

    /// <summary>仅在候选中替换每日字段，永久累计与领取记录不被清空。</summary>
    /// <param name="role">未发布角色快照。</param>
    private static void NormalizeDay(RoleInfo role)
    {
        int day = ItemUseCountHelper.CurrentDay();
        if (role.Game.Counters.GetValueOrDefault(Prefix + "day") == day) return;
        foreach (string key in role.Game.Counters.Keys.Where(k => k.StartsWith(Prefix + "daily-shop:", StringComparison.Ordinal)).ToArray())
            role.Game.Counters.Remove(key);
        role.Game.Counters[Prefix + "day"] = day;
        role.Game.Counters[Prefix + "today"] = 0;
        role.Game.Counters[Prefix + "lingfu"] = 0;
    }

    /// <summary>读取单条实际成本，不从奖励预览推导扣费。</summary>
    /// <param name="value">type/id/count对象。</param><returns>真实资源项。</returns>
    internal static RewardInfo ReadReward(JsonElement value) => new(value.GetProperty("type").GetInt32(),
        value.GetProperty("id").GetInt32(), value.GetProperty("count").GetInt64());
}
