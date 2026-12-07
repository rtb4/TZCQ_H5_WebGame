using System.Text.Json;

namespace WebGame.Server;

/// <summary>提供变强PK专属机制的精确资格和属性判定；网络与扣血仍由统一战斗入口执行。</summary>
internal static class StrongerPkMechanicsHelper
{
    /// <summary>识别仙阶实际授予的劫雷分支；该族原表castType1，但UI与tarEff明确作用于被击玩家。</summary>
    /// <param name="id">真实技能号。</param><returns>属于61003技能族时为真。</returns>
    internal static bool IsHeavenThunder(int id) => id is >= 61003001 and <= 61003999;

    /// <summary>读取两名玩家实际完成九重天劫后的仙阶差，不能以飞升经验等级替代仙阶。</summary>
    /// <param name="source">攻击者。</param><param name="target">承受者。</param>
    /// <returns>攻击者减目标的仙阶等级；双方均未登仙时为零。</returns>
    internal static int HeavenDifference(RoleInfo source, RoleInfo target)
    {
        return source.Game.Counters.GetValueOrDefault("heaven-trial:level") -
            target.Game.Counters.GetValueOrDefault("heaven-trial:level");
    }

    /// <summary>读取已激活诛仙剑阵层数；只认可套装实际授予的技能，不以预览等级解锁。</summary>
    /// <param name="role">当前装备角色。</param><param name="config">固定技能和套装配置。</param>
    /// <returns>一至七重；未实际获得诛仙技能时为零。</returns>
    internal static int ZhuxianRank(RoleInfo role, GameConfig config)
    {
        HashSet<int> skills = SkillHelper.AllSkillIds(role, config).ToHashSet();
        for (int rank = 7; rank >= 1; rank--)
            if (skills.Contains(62001000 + rank))
                return rank;
        return 0;
    }

    /// <summary>检查诛仙剑阵是否可压制目标；该规则只针对威望低于施法者的真实玩家。</summary>
    /// <param name="source">攻击者。</param><param name="target">目标。</param>
    /// <param name="config">当前配置。</param><returns>目标威望较低且存在有效剑阵时为真。</returns>
    internal static bool CanZhuxianSuppress(RoleInfo source, RoleInfo target, GameConfig config) =>
        source.ActorId != target.ActorId && ZhuxianRank(source, config) > 0 &&
        source.Game.Attributes.GetValueOrDefault(237) > target.Game.Attributes.GetValueOrDefault(237);

    /// <summary>读取诛仙剑阵UI所述压制时长；固定客户端技能配置是该数值的唯一来源。</summary>
    /// <param name="role">技能来源角色。</param><param name="config">固定技能表。</param>
    /// <returns>当前重数的压制毫秒数；未激活时为零。</returns>
    internal static int ZhuxianSuppressionMilliseconds(RoleInfo role, GameConfig config)
    {
        int rank = ZhuxianRank(role, config);
        if (rank == 0 || !config.Table("SkillsConfig").TryGetProperty(
                (62001000 + rank).ToString(), out JsonElement skill) ||
            !skill.TryGetProperty("tarEff", out JsonElement effects) ||
            effects.ValueKind != JsonValueKind.Array)
            return 0;
        int effectId = effects.EnumerateArray().Select(value => value.GetInt32())
            .FirstOrDefault(value => value >= 62001001 && value <= 62001007);
        return effectId > 0 && config.Table("EffectsConfig").TryGetProperty(
            effectId.ToString(), out JsonElement effect)
            ? Math.Max(0, CombatEffectHelper.Number(effect, "duration"))
            : 0;
    }

    /// <summary>读取仙阶真实伤害增幅，仅供真实玩家PK的真伤分量使用，不放大普伤。</summary>
    /// <param name="source">攻击者。</param><param name="target">玩家目标。</param>
    /// <returns>万分比增幅；目标仙阶不低于攻击者时为零。</returns>
    internal static int HeavenTrueDamageBonus(RoleInfo source, RoleInfo target)
    {
        if (HeavenDifference(source, target) <= 0)
            return 0;
        return (int)Math.Clamp(source.Game.Attributes.GetValueOrDefault(256), 0, int.MaxValue);
    }

    /// <summary>读取已达成仙阶授予的准确技能，零阶和预览规则不生效。</summary>
    /// <param name="role">保存仙阶事实的角色。</param><param name="config">固定仙阶配置。</param>
    /// <returns>通用分支与当前职业分支的去重技能号。</returns>
    internal static IEnumerable<int> HeavenSkillIds(RoleInfo role, GameConfig config)
    {
        int level = role.Game.Counters.GetValueOrDefault("heaven-trial:level");
        if (level <= 0 || !config.Table("HeavenTribulationConfig").TryGetProperty(
                level.ToString(), out JsonElement row) ||
            !row.TryGetProperty("skills", out JsonElement branches))
            yield break;
        HashSet<int> granted = [];
        foreach (string key in new[] { "0", role.Job.ToString() }.Distinct())
            if (branches.TryGetProperty(key, out JsonElement skills) &&
                skills.ValueKind == JsonValueKind.Array)
                foreach (JsonElement skill in skills.EnumerateArray())
                    if (granted.Add(skill.GetInt32()))
                        yield return skill.GetInt32();
    }

    /// <summary>按真实目标类型选择被动自身目标，目标敌人的周身技能不能误判为自身增益。</summary>
    /// <param name="skill">固定技能行。</param><param name="condition">真实被动事件条件。</param>
    /// <returns>死亡自救或配置明确的自身目标时为真。</returns>
    internal static bool TargetsSelf(JsonElement skill, int condition)
    {
        int cast = CombatEffectHelper.Number(skill, "castType", 2);
        int target = CombatEffectHelper.Number(skill, "targetType", 2);
        return condition == 6 || cast == 9 || cast == 3 && (target is 1 or 13 or 15 or 20);
    }

    /// <summary>读取诛仙首刀标记条件；准确标记不存在时允许本次攻击触发，存续期内不重复。</summary>
    /// <param name="context">含目标效果快照的根事件。</param><param name="passive">固定被动行。</param>
    /// <returns>目标尚无本技能明确要求的标记时为真。</returns>
    internal static bool MeetsFirstSwordCondition(SkillContext context, JsonElement passive)
    {
        int marker = CombatEffectHelper.Number(passive, "s1");
        return marker > 0 && context.TargetEffects.GetValueOrDefault(marker) <= 0;
    }

    /// <summary>只保留实际装备授予的最高诛仙重数，避免每个件数门槛同时发动一遍。</summary>
    /// <param name="skills">当前独立来源汇总出的技能号。</param>
    /// <returns>其他技能保持不变，诛仙仅保留最高档的技能集合。</returns>
    internal static IEnumerable<int> HighestZhuxianOnly(IEnumerable<int> skills)
    {
        int[] ids = skills.Distinct().ToArray();
        int highest = ids.Where(id => id is >= 62001001 and <= 62001007)
            .DefaultIfEmpty().Max();
        return ids.Where(id => id is < 62001001 or > 62001007 || id == highest);
    }
}
