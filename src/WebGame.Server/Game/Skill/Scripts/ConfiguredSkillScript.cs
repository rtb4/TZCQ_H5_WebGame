using System.Text.Json;

namespace WebGame.Server;

/// <summary>明确配置的原子技能；效果和伤害仍由既有战斗执行器统一结算。</summary>
internal class ConfiguredSkillScript : ISkillScript
{
    protected bool Started;
    protected bool Stopped;
    public virtual bool IsFinished => Started || Stopped;

    /// <summary>开始一次原子技能，不把飘字分段当成重复总伤害。</summary>
    /// <param name="context">权威输入。</param><returns>一次结算动作。</returns>
    public virtual IReadOnlyList<SkillAction> Start(SkillContext context)
    {
        if (Started || Stopped)
            return [];
        Started = true;
        return [Resolve(context)];
    }

    /// <summary>原子技能没有延时步骤。</summary><param name="context">当前输入。</param><returns>空动作。</returns>
    public virtual IReadOnlyList<SkillAction> Tick(SkillContext context) => [];

    /// <summary>原子技能不额外响应事件。</summary><param name="context">当前输入。</param>
    /// <param name="skillEvent">已结算事件。</param><returns>空动作。</returns>
    public virtual IReadOnlyList<SkillAction> OnEvent(SkillContext context, SkillEvent skillEvent) => [];

    /// <summary>取消本实例，之后不再产生动作。</summary><param name="context">当前输入。</param><returns>空动作。</returns>
    public virtual IReadOnlyList<SkillAction> Stop(SkillContext context)
    {
        Stopped = true;
        return [];
    }

    /// <summary>创建原子结算请求。</summary><param name="context">本次目标。</param><returns>不含二次扣费的动作。</returns>
    protected static SkillAction Resolve(SkillContext context) => new()
    {
        Kind = SkillActionKind.ResolveSkill, SkillId = context.SkillId,
        TargetHandle = context.TargetHandle, X = context.TargetX, Y = context.TargetY
    };

    /// <summary>读取可缺省的整数配置。</summary><param name="entry">配置节点。</param>
    /// <param name="name">字段名。</param><param name="fallback">缺省值。</param><returns>字段值。</returns>
    internal static int Int(JsonElement entry, string name, int fallback = 0) =>
        entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(name, out JsonElement value) &&
        value.TryGetInt32(out int result) ? result : fallback;
}
