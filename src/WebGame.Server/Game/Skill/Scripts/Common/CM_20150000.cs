namespace WebGame.Server;

/// <summary>龙卫分身术：使用对应技能书UI的35%、50%、70%继承，不套用雷灵数值。</summary>
internal sealed class CM_20150000 : ConfiguredSkillScript
{
    /// <summary>按实际已学编号与一气化三清数量创建继承全部技能、忽略防御的独立分身。</summary>
    /// <param name="context">本次角色快照。</param><returns>持续八、十或十二秒的分身动作。</returns>
    public override IReadOnlyList<SkillAction> Start(SkillContext context)
    {
        if (Started || Stopped)
            return [];
        Started = true;
        double rate = context.SkillId switch { 20150000 => 0.35, 20150001 => 0.5, 20150002 => 0.7,
            _ => throw new InvalidDataException("龙卫分身技能编号未登记。") };
        // 剑修UI和实际技能args.a均给出8/10/12秒，重复施放不能把分身变为永久实体。
        int seconds = context.SkillId switch { 20150000 => 8, 20150001 => 10, _ => 12 };
        return [new SkillAction
        {
            Kind = SkillActionKind.Summon, SkillId = context.SkillId, TargetHandle = context.SourceHandle,
            X = context.Source.X, Y = context.Source.Y,
            Count = SkillUiRuleHelper.CloneCount(context.Source, context.Config), IsClone = true, InheritSkills = true,
            IgnoreDefense = true, AttributeRate = rate, CuttingRate = rate, DurationMilliseconds = seconds * 1000
        }];
    }
}
