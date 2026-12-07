namespace WebGame.Server;

/// <summary>生命汲取88090000：神话按UI由单体改为群体吸取。</summary>
internal sealed class TS_88090000 : CompositeSkillScript
{
    /// <summary>神话首分支使用范围效果，普通使用单体候选。</summary>
    protected override bool PreferGodBranch => true;
}
