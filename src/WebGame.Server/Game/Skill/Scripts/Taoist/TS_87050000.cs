namespace WebGame.Server;

/// <summary>天罚符87050000：普通三符总伤害，神话按UI切换分裂火符分支。</summary>
internal sealed class TS_87050000 : CompositeSkillScript
{
    /// <summary>神话启用配置中零概率的分裂候选，仍仅结算一个分支。</summary>
    protected override bool PreferGodBranch => true;
}
