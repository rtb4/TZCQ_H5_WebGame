namespace WebGame.Server;

/// <summary>亡者复苏以真实被动模板创建有主幽魂，不把死亡怪物对象直接复用为召唤。</summary>
internal abstract class ReanimateSkillScript : ConfiguredSkillScript
{
    /// <summary>本服根据UI“部分属性/更高伤害”确定的普通或神话继承比例。</summary>
    protected abstract double InheritanceRate { get; }

    /// <summary>消费已由击杀事件和怪物分类验证的亡者复苏。</summary>
    /// <param name="context">主人快照及死亡目标坐标。</param><returns>独立幽魂召唤动作。</returns>
    public override IReadOnlyList<SkillAction> Start(SkillContext context)
    {
        if (Started || Stopped)
            return [];
        Started = true;
        var passive = context.Config.Table("SkillsConfig").GetProperty(context.SkillId.ToString()).GetProperty("passive");
        int limit = Int(passive, "p4");
        // p4同时限定当前主人有效幽魂数量，击杀暴发不能无界生成实体。
        if (context.OwnedSummonCount >= limit)
            return [];
        return [new SkillAction
        {
            Kind = SkillActionKind.Summon, SkillId = context.SkillId, TargetHandle = context.SourceHandle,
            SummonTemplateId = Int(passive, "p3"), Count = 1, MaximumOwnedCount = limit,
            X = context.TargetX, Y = context.TargetY, AttributeRate = InheritanceRate,
            CuttingRate = 0.02, DurationMilliseconds = 0
        }];
    }
}
