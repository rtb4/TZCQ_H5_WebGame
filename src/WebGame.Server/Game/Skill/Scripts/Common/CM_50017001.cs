namespace WebGame.Server;

/// <summary>通用技能空间黑洞；依据LevelTemplate179空间原石一级UI，只吸引怪物，不改变施法者位置。</summary>
internal sealed class CM_50017001 : ISkillScript
{
    /// <summary>空间黑洞动作立即完成，没有单独Timer。</summary>
    public bool IsFinished { get; private set; }

    /// <summary>请求统一执行层只拉动合法怪物，不修改主人位置。</summary>
    /// <param name="context">本次施法快照。</param><returns>一次吸怪动作。</returns>
    public IReadOnlyList<SkillAction> Start(SkillContext context)
    {
        IsFinished = true;
        return [new SkillAction { Kind = SkillActionKind.AttractMonsters, SkillId = context.SkillId }];
    }

    /// <summary>空间黑洞没有后续周期动作。</summary>
    /// <param name="context">当前快照。</param><returns>空动作集。</returns>
    public IReadOnlyList<SkillAction> Tick(SkillContext context) => [];

    /// <summary>后续事件不能重复拉动同一施法。</summary>
    /// <param name="context">当前快照。</param><param name="skillEvent">已结算事件。</param><returns>空动作集。</returns>
    public IReadOnlyList<SkillAction> OnEvent(SkillContext context, SkillEvent skillEvent) => [];

    /// <summary>重复停止保持幂等，不撤销已经完成的位置变更。</summary>
    /// <param name="context">清理快照。</param><returns>空动作集。</returns>
    public IReadOnlyList<SkillAction> Stop(SkillContext context) { IsFinished = true; return []; }
}
