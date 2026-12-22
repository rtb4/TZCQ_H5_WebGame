using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>普通转生与额外等级的独立事实；只修改外层提交入口拥有的候选角色。</summary>
internal static class RebirthHelper
{
    /// <summary>读取普通转生当前层配置，不以额外转生索引普通成长。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定客户端配置。</param>
    /// <returns>LevelTemplate2的2/1当前层。</returns>
    public static JsonElement Current(RoleInfo role, GameConfig config) =>
        Level(config, role.Game.RebirthLevel);

    /// <summary>按当前层成本提升一次普通转生，未知条件组不能作为满足条件处理。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    public static void Upgrade(RoleInfo role, GameConfig config)
    {
        JsonElement current = Current(role, config);
        _ = Level(config, checked(role.Game.RebirthLevel + 1));
        // 转生层条件与全服统一执行器共用：100层起的三组条件包含剑魂成长(lvLimit 42)
        // 与章节领取(48)，旧实现只认18/21，导致100转后所有组都判不满足而无法继续转生。
        if (current.TryGetProperty("cond", out JsonElement groups) &&
            !GameplayConditionHelper.Satisfied(role, config, groups))
            throw new GameplayException("转生条件未满足，或条件依赖的玩法尚未接通。");
        RewardHelper.Consume(role, config, RewardHelper.Read(current.GetProperty("cost1")));
        role.Game.RebirthLevel++;
    }

    /// <summary>使用已确认的直接转生丹，普通层数与额外转生分别保存。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="entry">ItemConfig原始项。</param><param name="count">本批使用数量。</param>
    public static void UseNormalItem(RoleInfo role, GameConfig config, JsonElement entry, int count)
    {
        int id = entry.GetProperty("id").GetInt32();
        // 281113（唯一礼包发放的“转生提升1转”）useArg=[2,1,100,1]，与281201同结构，
        // 仅上限不同（100转）。文案“超过90转回收”与useArg的100转上限冲突：properyLimit(33)<100
        // 才是客户端真实使用门槛，90转只是旧文案残留，故按useArg权威上限提升，不提前回收。
        if (id is not (281113 or 281201 or 281202))
            throw new GameplayException("该转生丹的超限回收分支尚未确认，物品已保留。");
        JsonElement argument = entry.GetProperty("useArg");
        if (argument.GetArrayLength() != 4 || argument[0].GetInt32() != 2 ||
            argument[1].GetInt32() != 1)
            throw new GameplayException("转生丹成长分支无效，物品已保留。");
        int limit = argument[2].GetInt32(), step = argument[3].GetInt32();
        int total = checked(role.Game.RebirthLevel + role.Game.ExtraRebirthLevel);
        if (step <= 0 || count < 1 || total >= limit ||
            count > ((long)limit - total + step - 1) / step)
            throw new GameplayException("转生已达上限或使用数量超过需要，物品已保留。");
        int gain = (int)Math.Min((long)limit - total, (long)step * count);
        _ = Level(config, checked(role.Game.RebirthLevel + gain));
        role.Game.RebirthLevel += gain;
    }

    /// <summary>增加最终转生额外量，不改变普通转生费用、层数和成长来源。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置，保留统一效果接口。</param>
    /// <param name="entry">类型67道具。</param><param name="count">本批数量。</param>
    public static void UseExtraItem(RoleInfo role, GameConfig config, JsonElement entry, int count)
    {
        _ = config;
        int step = entry.GetProperty("useArg").GetInt32();
        if (step <= 0 || count < 1)
            throw new GameplayException("最终转生参数无效，物品已保留。");
        int gained = checked(step * count);
        int target = checked(role.Game.ExtraRebirthLevel + gained);
        _ = checked(role.Game.RebirthLevel + target);
        role.Game.ExtraRebirthLevel = target;
    }

    /// <summary>保存最终等级道具的额外量，普通经验等级保持独立。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置，保留统一效果接口。</param>
    /// <param name="entry">300198道具原始配置。</param><param name="count">本批数量。</param>
    public static void UseExtraLevel(RoleInfo role, GameConfig config, JsonElement entry, int count)
    {
        _ = config;
        JsonElement argument = entry.GetProperty("useArg");
        if (entry.GetProperty("id").GetInt32() != 300198 || argument.GetArrayLength() != 2)
            throw new GameplayException("最终等级道具分支未确认，物品已保留。");
        int step = argument[0].GetInt32(), limit = argument[1].GetInt32();
        int total = checked(role.Level + role.Game.ExtraLevel);
        if (step <= 0 || count < 1 || total >= limit || role.Level >= limit ||
            count > ((long)limit - role.Level + step - 1) / step)
            throw new GameplayException("最终等级已达使用限制或数量超过需要，物品已保留。");
        // 客户端数量上限按realLevel计算，批次起始property14限制通过后，每颗仍兑现说明中的固定增量。
        int target = checked(role.Game.ExtraLevel + checked(step * count));
        _ = checked(role.Level + target);
        role.Game.ExtraLevel = target;
    }

    /// <summary>展开普通转生当前层属性；同层是总来源，不能逐层累加。</summary>
    /// <param name="role">独立角色。</param><param name="config">固定配置。</param>
    /// <returns>供唯一属性重算入口累加的固定来源，组合属性仅展开一次。</returns>
    public static Dictionary<int, double> GetAttributes(RoleInfo role, GameConfig config)
    {
        JsonElement jobs = Current(role, config).GetProperty("attrs");
        if (!jobs.TryGetProperty(role.Job.ToString(CultureInfo.InvariantCulture), out JsonElement values))
            values = jobs.GetProperty("0");
        Dictionary<int, double> result = [];
        foreach (JsonElement value in values.EnumerateArray())
        {
            int type = value.GetProperty("type").GetInt32();
            double amount = value.GetProperty("value").GetDouble();
            // 179/180是三攻组合值，14/15是双防组合值，不能同时保留组合值再二次展开。
            int[] targets = type switch
            {
                179 => [4, 6, 8], 180 => [5, 7, 9], 14 => [10, 12], 15 => [11, 13], _ => [type]
            };
            foreach (int target in targets)
                result[target] = result.GetValueOrDefault(target) + amount;
        }
        return result;
    }

    /// <summary>取得配置内明确存在的普通转生层。</summary>
    /// <param name="config">固定配置。</param><param name="level">普通层数。</param>
    /// <returns>原始层配置。</returns>
    private static JsonElement Level(GameConfig config, int level)
    {
        if (level < 0 || !config.Entry("LevelTemplate2", 2).GetProperty("1")
                .TryGetProperty(level.ToString(CultureInfo.InvariantCulture), out JsonElement value))
            throw new GameplayException("普通转生等级超出配置。");
        return value;
    }
}
