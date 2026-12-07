namespace WebGame.Server;

/// <summary>灵魂火符88010000：神话按UI启用鬼火漩涡候选。</summary>
internal sealed class TS_88010000 : CompositeSkillScript
{
    /// <summary>只在真实槽位神话事实存在时切到鬼火分支。</summary>
    protected override bool PreferGodBranch => true;
}
