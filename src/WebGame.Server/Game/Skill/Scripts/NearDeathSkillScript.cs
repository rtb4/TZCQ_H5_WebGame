namespace WebGame.Server;

/// <summary>濒死被动必须在死亡确认前执行；恢复与真实效果按一次权威动作顺序提交。</summary>
internal class NearDeathSkillScript : ConfiguredSkillScript
{
    /// <summary>普通血祭在恢复前必须消耗一只召唤。</summary>
    protected virtual bool RequiresSacrifice => false;
    /// <summary>基础冰封只在初次免死时保留一滴生命。</summary>
    protected virtual bool KeepsOneHealth => false;
    /// <summary>必要时先消耗召唤，再按passive.p2恢复生命并施加持续效果。</summary>
    /// <param name="context">濒死角色的候选快照。</param><returns>恢复及状态动作。</returns>
    public override IReadOnlyList<SkillAction> Start(SkillContext context)
    {
        if (Started || Stopped)
            return [];
        Started = true;
        if (RequiresSacrifice && context.OwnedSummonCount <= 0)
            return [];
        List<SkillAction> actions = [];
        if (RequiresSacrifice)
            actions.Add(new SkillAction { Kind = SkillActionKind.SacrificeSummon, SkillId = context.SkillId,
                TargetHandle = context.SourceHandle });
        int recovery = Int(context.Config.Table("SkillsConfig").GetProperty(context.SkillId.ToString())
            .GetProperty("passive"), "p2");
        // 基础冰封仅保留一滴生命以进入无敌回血过程，不把p2=1当作完整回复。
        actions.Add(new SkillAction { Kind = SkillActionKind.Heal, SkillId = context.SkillId,
            TargetHandle = context.SourceHandle, RecoveryRate = KeepsOneHealth ? 0 : recovery / 10000d,
            RecoveryMinimum = 1 });
        actions.Add(Resolve(context));
        return actions;
    }
}
