namespace WebGame.Server;

/// <summary>十步一杀及同类位移；权威落点由执行层校验阻挡及目标当前所在场景。</summary>
internal class WR_83160000 : TeleportSkillScript
{
    private bool refreshed;
    /// <summary>神话刷新对应的主技能，其他复用位移不得借用十步刷新。</summary>
    protected virtual int ResetSkillId => 83160000;
    /// <summary>当前分支必须真实持有的神话附加来源。</summary>
    protected virtual int ResetPassiveSkillId => 183160000;

    /// <summary>神话附加来源存在且本次十步击杀成功后刷新对应组冷却。</summary>
    /// <param name="context">保留的本次施法上下文。</param><param name="skillEvent">实际击杀事件。</param>
    /// <returns>每次施法至多一次清冷却请求。</returns>
    public override IReadOnlyList<SkillAction> OnEvent(SkillContext context, SkillEvent skillEvent)
    {
        if (Stopped || refreshed || skillEvent.SkillId != context.SkillId ||
            !(skillEvent.Kind == SkillEventKind.Kill || skillEvent.Killed))
            return [];
        // 只消费角色真实拥有的神话附加技能，不依据职业或书名免费激活。
        if (context.SkillId != ResetSkillId || !context.LearnedSkillIds.Contains(ResetPassiveSkillId))
            return [];
        refreshed = true;
        return [new SkillAction { Kind = SkillActionKind.ResetCooldown, SkillId = context.SkillId,
            TargetHandle = context.SourceHandle }];
    }
}
