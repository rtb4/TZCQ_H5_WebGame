namespace WebGame.Server;

/// <summary>雷灵分身：UI明确继承5%属性与全部技能，持续十秒。</summary>
internal abstract class LightningCloneSkillScript : ConfiguredSkillScript
{
    /// <summary>对应独立脚本是否为神话雷灵。</summary>
    protected abstract bool IsGod { get; }
    /// <summary>创建普通或神话雷灵；神话提高50%解释为5%乘1.5，切割单独按10%继承。</summary>
    /// <param name="context">角色当前快照。</param><returns>包含准确已学额外数量的有主分身创建动作。</returns>
    public override IReadOnlyList<SkillAction> Start(SkillContext context)
    {
        if (Started || Stopped)
            return [];
        Started = true;
        bool god = IsGod;
        return [new SkillAction
        {
            Kind = SkillActionKind.Summon, SkillId = context.SkillId, TargetHandle = context.SourceHandle,
            X = context.Source.X, Y = context.Source.Y,
            Count = SkillUiRuleHelper.CloneCount(context.Source, context.Config), IsClone = true, InheritSkills = true,
            DurationMilliseconds = god ? 20000 : 10000, AttributeRate = god ? 0.075 : 0.05,
            CuttingRate = god ? 0.1 : 0.05
        }];
    }
}
