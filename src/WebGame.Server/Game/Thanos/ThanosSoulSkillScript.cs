using System.Text.Json;

namespace WebGame.Server;

/// <summary>灵魂原石全等级锁链；每秒按目标当前生命汲取，减速按当前等级UI修正。</summary>
internal sealed class ThanosSoulSkillScript : ISkillScript
{
    private long nextTick;
    private long deadline;
    private int drainEffect;

    /// <summary>三秒周期完成或所属施法被停止后为真。</summary>
    public bool IsFinished { get; private set; }

    /// <summary>施加减速并登记准确周期；type6不进入未实现吸血的通用Buff路径。</summary>
    /// <param name="context">包含施法者固定面板及准确目标的上下文。</param>
    /// <returns>只施加真实减速效果，不在开始时提前汲取。</returns>
    public IReadOnlyList<SkillAction> Start(SkillContext context)
    {
        JsonElement entry = context.Config.Table("SkillsConfig").GetProperty(context.SkillId.ToString());
        List<SkillAction> actions = [];
        foreach (JsonElement value in entry.GetProperty("tarEff").EnumerateArray())
        {
            int id = value.GetInt32();
            JsonElement definition = context.Config.Table("EffectsConfig").GetProperty(id.ToString());
            if (CombatEffectHelper.Number(definition, "type") == 6)
            {
                drainEffect = id;
                int interval = Math.Max(1, CombatEffectHelper.Number(definition, "interval", 1000));
                nextTick = checked(context.Now + interval);
                deadline = checked(context.Now + CombatEffectHelper.Number(definition, "duration", 3000));
            }
            else
                actions.Add(new SkillAction { Kind = SkillActionKind.ApplyEffect, EffectId = id,
                    SkillId = context.SkillId, TargetHandle = context.TargetHandle });
        }
        IsFinished = drainEffect == 0;
        return actions;
    }

    /// <summary>补算有效期内每个汲取周期，各跳由执行层重新读取目标当前生命。</summary>
    /// <param name="context">所属施法实例100ms回调快照。</param>
    /// <returns>有效期内到期的独立汲取动作。</returns>
    public IReadOnlyList<SkillAction> Tick(SkillContext context)
    {
        if (IsFinished)
            return [];
        JsonElement effect = context.Config.Table("EffectsConfig").GetProperty(drainEffect.ToString());
        int interval = Math.Max(1, CombatEffectHelper.Number(effect, "interval", 1000));
        List<SkillAction> actions = [];
        while (nextTick <= Math.Min(context.Now, deadline))
        {
            actions.Add(new SkillAction { Kind = SkillActionKind.SoulDrain, SkillId = context.SkillId,
                TargetHandle = context.TargetHandle, EffectId = drainEffect,
                RecoveryRate = CombatEffectHelper.Value(effect.GetProperty("args"), "a") });
            nextTick = checked(nextTick + interval);
        }
        IsFinished = nextTick > deadline;
        return actions;
    }

    /// <summary>锁链周期不因自身伤害命中再次产生周期。</summary>
    /// <param name="context">当前快照。</param><param name="skillEvent">已结算事件。</param>
    /// <returns>空动作集。</returns>
    public IReadOnlyList<SkillAction> OnEvent(SkillContext context, SkillEvent skillEvent) => [];

    /// <summary>主人离场或生命周期停止后取消未来汲取，重复调用无副作用。</summary>
    /// <param name="context">清理快照。</param><returns>空动作集。</returns>
    public IReadOnlyList<SkillAction> Stop(SkillContext context) { IsFinished = true; return []; }
}
