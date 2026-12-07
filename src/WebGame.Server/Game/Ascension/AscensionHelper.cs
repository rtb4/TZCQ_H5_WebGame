using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>飞升基础成长、额外等级和太乙炉，全部事实随角色JSON原子保存。</summary>
internal static class AscensionHelper
{
    internal const string ExtraLevelKey = "ascension:extra-level";
    private const string UnlockedClaim = "ascension:unlocked";
    // 固定客户端仅提供每日剩余展示，未提供上限；本服规则为每天20份炼制材料。
    internal const int DailyFurnaceLimit = 20;

    /// <summary>读取原生265成长的基础飞升级，与普通经验等级分开。</summary>
    /// <param name="role">角色事实。</param><returns>基础飞升级。</returns>
    internal static int BaseLevel(RoleInfo role) => LevelGrowthHelper.Level(role, 265, 1);

    /// <summary>汇总两种飞升级，额外量只从自己的存档键读取。</summary>
    /// <param name="role">已刷新额外等级的角色。</param><returns>总飞升级。</returns>
    internal static int TotalLevel(RoleInfo role) => checked(BaseLevel(role) + role.Game.Counters.GetValueOrDefault(ExtraLevelKey));

    /// <summary>验证首次飞升的三项UI前置；激活后不因卸下前置装备撤销永久成长。</summary>
    /// <param name="role">尚未扣费的角色候选。</param><param name="config">固定配置。</param>
    internal static void RequireUnlocked(RoleInfo role, GameConfig config)
    {
        if (BaseLevel(role) > 0 || role.Game.Claims.Contains(UnlockedClaim)) return;
        JsonElement entry = config.Table("AscensionLevelBaseConfig");
        foreach (string field in new[] { "taskCond1", "taskCond2", "taskCond3" })
            GameplayConditionHelper.Require(role, config, entry.GetProperty(field));
        role.Game.Claims.Add(UnlockedClaim);
    }

    /// <summary>重建超过35000级的永久角色等级转换量，排除可卸装备等级和Buff。</summary>
    /// <param name="role">独立候选。</param><param name="config">额外飞升上限配置。</param>
    internal static void Refresh(RoleInfo role, GameConfig config)
    {
        int extra = BaseLevel(role) > 0 || role.Game.Claims.Contains(UnlockedClaim)
            ? (int)Math.Clamp((long)role.Level + role.Game.ExtraLevel - 35000, 0,
                config.Table("AscensionLevelBaseConfig").GetProperty("exTraMaxLevel").GetInt32()) : 0;
        role.Game.Counters[ExtraLevelKey] = extra;
    }

    /// <summary>按客户端面板分别读取基础当前层和额外等级属性，禁止套总等级重复贡献。</summary>
    /// <param name="role">已刷新飞升事实的角色。</param><param name="config">固定配置。</param>
    /// <returns>两份明确常驻属性。</returns>
    internal static IEnumerable<KeyValuePair<int, double>> Attributes(RoleInfo role, GameConfig config)
    {
        if (BaseLevel(role) > 0)
            foreach (var attribute in LevelGrowthHelper.Attributes(role, LevelGrowthHelper.Current(role, config, 265, 1)))
                yield return attribute;
        int extra = role.Game.Counters.GetValueOrDefault(ExtraLevelKey);
        if (extra > 0 && config.Table("AscensionLevelConfig").TryGetProperty(extra.ToString(CultureInfo.InvariantCulture), out JsonElement row))
            foreach (var attribute in LevelGrowthHelper.Attributes(role, row)) yield return attribute;
    }

    /// <summary>按UTC+8自然日读取炼制次数，不在查询中修改角色。</summary>
    /// <param name="role">角色存档。</param><returns>当日已用份数。</returns>
    internal static int FurnaceUsed(RoleInfo role) => role.Game.Counters.GetValueOrDefault("ascension:furnace-day") == ItemUseCountHelper.CurrentDay()
        ? role.Game.Counters.GetValueOrDefault("ascension:furnace-used") : 0;

    /// <summary>校验并炼制所选不同材料，各项消耗、产物及次数在同一候选内完成。</summary>
    /// <param name="role">保存失败整体丢弃的候选。</param><param name="config">固定材料表。</param>
    /// <param name="indexes">原生客户端选择索引。</param><returns>实际炼制产物。</returns>
    internal static RewardInfo[] Refine(RoleInfo role, GameConfig config, IReadOnlyList<int> indexes)
    {
        if (!role.Game.OpenSystems.Contains(1133) || BaseLevel(role) == 0)
            throw new GameplayException("请先开启飞升。");
        if (indexes.Count == 0 || indexes.Count > DailyFurnaceLimit || indexes.Distinct().Count() != indexes.Count)
            throw new GameplayException("炼制材料选择无效。");
        int used = FurnaceUsed(role);
        if (used > DailyFurnaceLimit - indexes.Count) throw new GameplayException("今日炼制次数不足。");
        List<RewardInfo> costs = [], rewards = [];
        foreach (int index in indexes)
        {
            if (!config.Table("TaiyiDivineFurnaceConf").TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row))
                throw new GameplayException("炼制材料不存在。");
            costs.Add(new(1, row.GetProperty("itemId").GetInt32(), row.GetProperty("itemCount").GetInt32()));
            rewards.AddRange(RewardHelper.Read(row.GetProperty("rewards")));
        }
        RewardHelper.Consume(role, config, costs);
        RewardInfo[] result = rewards.GroupBy(value => (value.Type, value.Id))
            .Select(group => new RewardInfo(group.Key.Type, group.Key.Id, group.Sum(value => value.Count))).ToArray();
        RewardHelper.Apply(role, config, result);
        role.Game.Counters["ascension:furnace-day"] = ItemUseCountHelper.CurrentDay();
        role.Game.Counters["ascension:furnace-used"] = used + indexes.Count;
        return result;
    }

    /// <summary>领取真实里程碑奖励，展示解锁项不当成可重复领取物品。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定奖励表。</param><param name="index">原生奖励索引。</param>
    internal static void ClaimReward(RoleInfo role, GameConfig config, int index)
    {
        if (!config.Table("AscensionLevelRewardConfig").TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.GetProperty("rewardType").GetInt32() != 2 || TotalLevel(role) < row.GetProperty("level").GetInt32())
            throw new GameplayException("尚不能领取该飞升奖励。");
        if (!role.Game.Claims.Add("ascension:reward:" + index)) throw new GameplayException("该飞升奖励已经领取。");
        // 职业奖励只选择本职业，通用项照常发放，任何背包失败由外层整体丢弃。
        RewardHelper.Apply(role, config, row.GetProperty("rewards").EnumerateArray()
            .Where(item => !item.TryGetProperty("job", out JsonElement job) || job.GetInt32() == role.Job)
            .Select(item => new RewardInfo(item.GetProperty("type").GetInt32(), item.GetProperty("id").GetInt32(), item.GetProperty("count").GetInt64())));
    }
}
