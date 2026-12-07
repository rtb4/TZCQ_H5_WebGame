namespace WebGame.Server;

/// <summary>战士嗜血狂击的暴击恢复；UI来源SkillLevelConfig 7/1/1/2，神话恢复翻倍。</summary>
internal sealed class WR_82051000 : ConfiguredSkillScript
{
    /// <summary>恢复配置物攻百分比生命，不走伤害、切割或命中事件路径。</summary>
    /// <param name="context">通过真实暴击条件后的来源快照。</param><returns>一次自身恢复动作。</returns>
    public override IReadOnlyList<SkillAction> Start(SkillContext context)
    {
        if (Started || Stopped)
            return [];
        Started = true;
        var args = context.Config.Table("SkillsConfig").GetProperty(context.SkillId.ToString()).GetProperty("args");
        decimal attack = (decimal)CombatEffectHelper.Attribute(context.Source.Game.Attributes,
            Int(args, "attr", 4), context.Source.Job);
        decimal rate = (decimal)CombatEffectHelper.Value(args, "a");
        if (SkillUiRuleHelper.Has(context.Source, context.Config, 7, 1, 2, true))
            rate *= 2;
        return [new SkillAction { Kind = SkillActionKind.Heal, TargetHandle = context.SourceHandle,
            RecoveryAmount = decimal.Floor(Math.Max(0, attack * rate)) }];
    }
}
