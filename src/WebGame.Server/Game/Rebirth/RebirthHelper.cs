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
        if (current.TryGetProperty("cond", out JsonElement groups) &&
            !groups.EnumerateArray().Any(group => PassGroup(role, config, group)))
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
        // 281113文案的90转转换与useArg的100转上限不一致，不能只消耗它再随意提升或发奖。
        if (id is not (281201 or 281202))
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
        if (level < 0 || !config.Table("LevelTemplate2").GetProperty("2").GetProperty("1")
                .TryGetProperty(level.ToString(CultureInfo.InvariantCulture), out JsonElement value))
            throw new GameplayException("普通转生等级超出配置。");
        return value;
    }

    /// <summary>组内条件为AND，调用方对组执行OR；不认识的组不会冒充通过。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    /// <param name="group">原始条件组。</param><returns>全部已恢复条件满足时为真。</returns>
    private static bool PassGroup(RoleInfo role, GameConfig config, JsonElement group)
    {
        if (group.ValueKind != JsonValueKind.Array || group.GetArrayLength() == 0)
            return false;
        foreach (JsonElement condition in group.EnumerateArray())
        {
            if (condition.ValueKind != JsonValueKind.Object)
                return false;
            int type = condition.GetProperty("type").GetInt32();
            if (type == 18)
            {
                int slot = condition.GetProperty("id").GetInt32();
                ItemInfo? item = role.Game.Items.SingleOrDefault(value => value.EquipSlot == slot);
                if (item is null || !BagHelper.ItemConfig(config, item.ItemId)
                        .TryGetProperty("itemRank", out JsonElement rank) ||
                    rank.GetInt32() < condition.GetProperty("value").GetInt32())
                    return false;
            }
            else if (type == 21)
            {
                foreach (JsonElement limit in condition.GetProperty("limit").EnumerateArray())
                {
                    int id = limit.GetProperty("id").GetInt32();
                    double? actual = id switch
                    {
                        12 => role.Sex, 14 => checked(role.Level + role.Game.ExtraLevel),
                        171 => role.Level, 29 => role.Job,
                        33 => checked(role.Game.RebirthLevel + role.Game.ExtraRebirthLevel), _ => null
                    };
                    if (actual is null || !Compare(actual.Value, limit.GetProperty("value").GetDouble(),
                            limit.GetProperty("type").GetString()))
                        return false;
                }
            }
            else
                return false;
        }
        return true;
    }

    /// <summary>执行配置声明的比较操作，不把未知操作符解释为大于等于。</summary>
    /// <param name="current">当前事实。</param><param name="required">配置门槛。</param>
    /// <param name="operation">原始比较符。</param><returns>比较结果。</returns>
    private static bool Compare(double current, double required, string? operation) => operation switch
    {
        ">" => current > required, ">=" or "" => current >= required, "<" => current < required,
        "<=" => current <= required, "==" => current == required, "!=" => current != required, _ => false
    };
}
