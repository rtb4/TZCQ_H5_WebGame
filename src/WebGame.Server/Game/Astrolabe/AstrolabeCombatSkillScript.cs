namespace WebGame.Server;

/// <summary>星盘十二项能力由统一命中公式实时消费，脚本不再施加旧配置目标效果。</summary>
internal sealed class AstrolabeCombatSkillScript : ISkillScript
{
    /// <summary>能力不持有时钟或后续动作，创建时即为完成状态。</summary>
    public bool IsFinished => true;

    /// <summary>命中公式已处理能力，不重复创建伤害或Buff。</summary>
    /// <param name="context">实际能力来源上下文。</param><returns>空动作集。</returns>
    public IReadOnlyList<SkillAction> Start(SkillContext context) => [];

    /// <summary>能力没有周期动作。</summary>
    /// <param name="context">当前上下文。</param><returns>空动作集。</returns>
    public IReadOnlyList<SkillAction> Tick(SkillContext context) => [];

    /// <summary>事件不改变实时生命及控制判定。</summary>
    /// <param name="context">当前上下文。</param><param name="skillEvent">已确认事件。</param>
    /// <returns>空动作集。</returns>
    public IReadOnlyList<SkillAction> OnEvent(SkillContext context, SkillEvent skillEvent) => [];

    /// <summary>移除来源后下一次命中即停止贡献，无残留效果需要撤销。</summary>
    /// <param name="context">清理上下文。</param><returns>空动作集。</returns>
    public IReadOnlyList<SkillAction> Stop(SkillContext context) => [];
}
