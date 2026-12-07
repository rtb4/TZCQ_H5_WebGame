namespace WebGame.Server;

/// <summary>道士圣言力量的火符恢复；UI来源SkillLevelConfig 10/1/3/2，神话恢复翻倍。</summary>
internal sealed class TS_87080000 : ConfiguredSkillScript
{
    /// <summary>按准确已学分支启用固定恢复，不将calc2当成对敌伤害。</summary>
    /// <param name="context">火符真实命中后的独立上下文。</param><returns>一次自身恢复，未学习时为空。</returns>
    public override IReadOnlyList<SkillAction> Start(SkillContext context)
    {
        if (Started || Stopped)
            return [];
        Started = true;
        if (!SkillUiRuleHelper.Has(context.Source, context.Config, 10, 3, 2))
            return [];
        decimal amount = (decimal)CombatEffectHelper.Value(context.Config.Table("SkillsConfig")
            .GetProperty(context.SkillId.ToString()).GetProperty("args"), "b");
        if (SkillUiRuleHelper.Has(context.Source, context.Config, 10, 3, 2, true))
            amount *= 2;
        return [new SkillAction { Kind = SkillActionKind.Heal, TargetHandle = context.SourceHandle,
            RecoveryAmount = Math.Max(0, amount) }];
    }
}
