using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>装扮与称号成长的事件、上限和领取规则；不把同数字的两套任务配置混用。</summary>
internal static class AppearanceGrowthHelper
{
    /// <summary>按旧任务逐项UI说明适配其历史攻防上下限布局，不作用于普通装扮或公共属性表。</summary>
    /// <param name="role">职业角色。</param><param name="attributes">TaskTemplateConfig.taskAttrs。</param>
    /// <param name="level">已经兑换的层数。</param><returns>当前服务端实体属性编号。</returns>
    public static IEnumerable<KeyValuePair<int, double>> TemplateAttributes(RoleInfo role, JsonElement attributes,
        int level) => AppearanceConfigHelper.ReadAttributes(role, attributes, level).Select(pair =>
            new KeyValuePair<int, double>(pair.Key switch
            {
                4 => 4, 117 => 5, 120 => 6, 121 => 7, 118 => 8, 119 => 9,
                5 => 10, 122 => 11, 6 => 12, 123 => 13, _ => pair.Key
            }, pair.Value));

    /// <summary>只为当前持有的外观推进真实事件，保留多次未领取进度。</summary>
    /// <param name="role">角色候选。</param><param name="config">固定配置。</param>
    /// <param name="entry">对应外观配置。</param><param name="growth">已独立初始化的成长事实。</param>
    /// <param name="gameEvent">通过上游玩法验证的事件。</param>
    public static void OnEvent(RoleInfo role, GameConfig config, JsonElement entry,
        Dictionary<int, AppearanceGrowthInfo> growth, GameplayEvent gameEvent)
    {
        int group = AppearanceConfigHelper.Int(entry, "index");
        foreach (AppearanceGrowthInfo state in growth.Values)
        {
            JsonElement rule = Rule(config, group, state.Index);
            if (!Matches(config, rule, gameEvent))
                continue;
            int target = Math.Max(1, AppearanceConfigHelper.Int(rule, "target"));
            int maximum = rule.TryGetProperty("maxCnt", out JsonElement maxNode) ? maxNode.GetInt32() : -1;
            bool modern = state.Index == int.MaxValue;
            bool attributes = rule.TryGetProperty("taskAttrs", out _);
            // 旧属性协议保留累计待兑换进度；奖励任务和现代协议在完成时即累积完成事实。
            long completed = modern || !attributes ? state.TotalFinish : state.Level;
            long available = maximum > 0 ? Math.Max(0, (long)maximum - completed) * target : int.MaxValue;
            long progress = Math.Min(available, Math.Min(int.MaxValue, (long)state.Progress + gameEvent.Count));
            state.Progress = checked((int)progress);
            if (!modern && attributes)
                continue;
            int times = state.Progress / target;
            state.Progress %= target;
            int day = int.Parse(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).ToString(
                "yyyyMMdd", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            if (state.Day != day)
            {
                state.Day = day;
                state.TodayFinish = 0;
            }
            state.TotalFinish = checked(state.TotalFinish + times);
            state.TodayFinish = checked(state.TodayFinish + times);
            if (!attributes)
                state.RewardTimes = checked(state.RewardTimes + times);
        }
    }

    /// <summary>按准确模板索引查找对应成长配置，错误编号直接拒绝。</summary>
    /// <param name="config">固定配置。</param><param name="group">外观index。</param>
    /// <param name="index">旧模板条目索引或现代隔离索引。</param><returns>真实成长规则。</returns>
    public static JsonElement Rule(GameConfig config, int group, int index) =>
        index == int.MaxValue
            ? config.Table("TaskTemplateAddUpConfig").GetProperty(group.ToString(CultureInfo.InvariantCulture))
            : config.Table("TaskTemplateConfig").GetProperty(group.ToString(CultureInfo.InvariantCulture))
                .GetProperty(index.ToString(CultureInfo.InvariantCulture));

    /// <summary>兑换一层明确属性；同一候选保存后才发布，重复请求不能重复兑现。</summary>
    /// <param name="rule">当前准确任务。</param><param name="state">独立成长事实。</param>
    public static void ClaimAttribute(JsonElement rule, AppearanceGrowthInfo state)
    {
        if (!rule.TryGetProperty("taskAttrs", out _))
            throw new GameplayException("该成长条目没有属性奖励。");
        int maximum = rule.TryGetProperty("maxCnt", out JsonElement maxNode) ? maxNode.GetInt32() : -1;
        if (maximum > 0 && state.Level >= maximum)
            throw new GameplayException("该外观成长已经达到上限。");
        if (state.Index == int.MaxValue)
        {
            if (state.Level >= state.TotalFinish)
                throw new GameplayException("该外观没有可升级的成长层数。");
        }
        else
        {
            int target = Math.Max(1, AppearanceConfigHelper.Int(rule, "target"));
            if (state.Progress < target)
                throw new GameplayException("该外观成长进度不足。");
            state.Progress -= target;
            state.TotalFinish = checked(state.TotalFinish + 1);
        }
        state.Level = checked(state.Level + 1);
    }

    /// <summary>领取已实际完成的奖励次数，先清理候选计数再发奖以防奖励事件重入。</summary>
    /// <param name="role">角色候选。</param><param name="config">固定配置。</param>
    /// <param name="rule">准确任务模板。</param><param name="state">待领奖事实。</param>
    public static void ClaimReward(RoleInfo role, GameConfig config, JsonElement rule, AppearanceGrowthInfo state)
    {
        int times = state.RewardTimes;
        if (times <= 0 || !rule.TryGetProperty("rewards", out JsonElement rewards))
            throw new GameplayException("该外观没有可领取的奖励。");
        state.RewardTimes = 0;
        RewardInfo[] values = RewardHelper.Read(rewards).Select(reward =>
            new RewardInfo(reward.Type, reward.Id, checked(reward.Count * times))).ToArray();
        RewardHelper.Apply(role, config, values);
    }

    /// <summary>匹配客户端明确的任务门类；场景玩法必须发布专用事实，不能用limType误当怪物ID。</summary>
    /// <param name="config">准确衣柜配置。</param><param name="rule">任务模板。</param>
    /// <param name="gameEvent">可信事件。</param><returns>所有明确条件成立时为true。</returns>
    private static bool Matches(GameConfig config, JsonElement rule, GameplayEvent gameEvent)
    {
        int type = AppearanceConfigHelper.Int(rule, "tasktype");
        if (type == 327)
        {
            if (gameEvent.Kind == "title-acquire")
                return AppearanceConfigCache.For(config).Titles.ContainsKey(gameEvent.Id);
            return gameEvent.Kind == "dress-acquire" &&
                AppearanceConfigCache.For(config).Dresses.TryGetValue(gameEvent.Id, out JsonElement dress) &&
                AppearanceConfigHelper.Int(dress, "pos") is 1 or 2 or 3 or 6 or 13;
        }
        string expected = type switch
        {
            34 => "guild-war-kill-or-assist", 35 => "guild-war-kill", 36 => "guild-war-death",
            202 => "elite-match-participate", 233 => "equipment-craft", 313 => "cross-contest-participate",
            323 => "faction-war-kill-or-assist", 326 => "cross-guild-war-minute",
            333 => "cloud-field-participate", 344 => "jade-pool-boss-kill", 415 => "burn-pig",
            _ => ""
        };
        // 这些事件仅由对应玩法成功路径发布；尚未实现的玩法不会凭普通击杀误发成长。
        return expected.Length > 0 && gameEvent.Kind == expected;
    }
}
