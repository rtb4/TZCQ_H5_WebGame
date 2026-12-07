using System.Text.Json;

namespace WebGame.Server;

/// <summary>同类配置组合：type2按截止时间逐段释放，type1按明确条件只选一条分支。</summary>
internal class CompositeSkillScript : ConfiguredSkillScript
{
    private int[] children = [];
    private int next;
    private long nextAt;
    private long targetHandle;
    private int targetX;
    private int targetY;
    protected virtual int IntervalMilliseconds => 100;
    /// <summary>神话说明通过godrevSkill切换零概率首分支的独立机制。</summary>
    protected virtual bool PreferGodBranch => false;
    public override bool IsFinished => Stopped || Started && next >= children.Length;

    /// <summary>保存一次施法目标，组合自身先只执行效果；子技能不独立扣费和设置冷却。</summary>
    /// <param name="context">本次施法输入。</param><returns>父效果和第一段子技能。</returns>
    public override IReadOnlyList<SkillAction> Start(SkillContext context)
    {
        if (Started || Stopped)
            return [];
        Started = true;
        JsonElement definition = context.Config.Table("SkillsConfig").GetProperty(context.SkillId.ToString());
        int[] configured = definition.GetProperty("otherSkills").EnumerateArray().Select(item => item.GetInt32()).ToArray();
        JsonElement args = definition.TryGetProperty("args", out JsonElement value) ? value : default;
        children = Int(args, "type", 1) == 2 ? configured : SelectBranch(context, configured);
        targetHandle = context.TargetHandle;
        targetX = context.TargetX;
        targetY = context.TargetY;
        nextAt = context.Now;
        List<SkillAction> actions = [Resolve(context)];
        actions.AddRange(Tick(context));
        return actions;
    }

    /// <summary>每次回调至多补发一段，避免调度延迟让全部伤害在同一帧爆发。</summary>
    /// <param name="context">当前单调时间。</param><returns>已到期的一段子技能。</returns>
    public override IReadOnlyList<SkillAction> Tick(SkillContext context)
    {
        if (!Started || Stopped || next >= children.Length || context.Now < nextAt)
            return [];
        int child = children[next++];
        // 用户指定未注明的多段间隔统一100毫秒，使用截止值而非全服计数调度。
        nextAt += IntervalMilliseconds;
        return [new SkillAction { Kind = SkillActionKind.CastSkill, SkillId = child,
            TargetHandle = targetHandle, X = targetX, Y = targetY }];
    }

    /// <summary>按配置顺序选择第一条满足条件的分支，保证默认分支不会叠加额外伤害。</summary>
    /// <param name="context">来源和目标效果快照。</param><param name="configured">有序候选。</param>
    /// <returns>唯一选定的编号；没有满足的配置时为空。</returns>
    private int[] SelectBranch(SkillContext context, int[] configured)
    {
        // 这些神话UI通过godrevSkill启用分裂/群吸/鬼火，而原始候选rate为零；
        // 使用真实槽位神话事实启用对应唯一分支，不把全部零概率候选一律放行。
        if (PreferGodBranch && HasGodVersion(context))
            return [configured[0]];
        foreach (int id in configured)
        {
            JsonElement child = context.Config.Table("SkillsConfig").GetProperty(id.ToString());
            if (!child.TryGetProperty("passive", out JsonElement condition))
                return [id];
            int threshold = Int(condition, "s2", 1);
            int effectId = Int(condition, "s1");
            int subCondition = Int(condition, "subCond");
            bool eligible = subCondition switch
            {
                0 => true,
                4 => context.TargetEffects.TryGetValue(effectId, out int stacks) && stacks >= threshold,
                6 => context.Source.Combat.Effects.Values.Any(effect =>
                    effect.Id == effectId && effect.ExpiresAt > context.Now && effect.Stacks >= threshold),
                // 两本准确神技以真实学习事实解锁；其他组合保留各自配置的飞剑数量门槛。
                16 => context.SkillId is 50053000 or 50054000
                    ? context.LearnedSkillIds.Contains(context.SkillId) : context.FlyingSwordCount >= effectId,
                _ => false
            };
            int probability = Int(condition, "rate", 10000);
            if (eligible && probability > 0 && (probability >= 10000 || Random.Shared.Next(10000) < probability))
                return [id];
        }
        return [];
    }

    /// <summary>按真实已学槽位确认当前根技能是否激活神话。</summary>
    /// <param name="context">当前角色与根技能。</param><returns>对应槽位的神话事实存在时为true。</returns>
    private static bool HasGodVersion(SkillContext context)
    {
        foreach (RoleSkillInfo skill in context.Source.Game.Skills.Values)
        {
            if (skill.Level <= 0 || skill.IsGod <= 0 ||
                !SkillHelper.TryLevelConfig(context.Config, skill.Index, skill.Level,
                    context.Source.Job, context.Source.Game.SubJob, out JsonElement entry))
                continue;
            foreach (string field in new[] { "skill", "godskill" })
                if (entry.TryGetProperty(field, out JsonElement ids) && ids.ValueKind == JsonValueKind.Array &&
                    ids.EnumerateArray().Any(id => id.GetInt32() == context.SkillId))
                    return true;
        }
        return false;
    }
}
