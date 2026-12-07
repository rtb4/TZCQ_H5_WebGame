namespace WebGame.Server;

/// <summary>神话炎魔重压：父效果创建火雨，三个真实子技能依次践踏。</summary>
internal sealed class WZ_185130000 : CompositeSkillScript
{
    /// <summary>采用用户指定的一百毫秒间隔，火雨寿命由地物执行层管理。</summary>
    protected override int IntervalMilliseconds => 100;
}
