namespace WebGame.Server;

/// <summary>狂战分支十步82160000，仅消费本分支神话附加182160000。</summary>
internal sealed class WR_82160000 : WR_83160000
{
    /// <summary>狂战十步实际编号。</summary>
    protected override int ResetSkillId => 82160000;
    /// <summary>狂战神话刷新来源。</summary>
    protected override int ResetPassiveSkillId => 182160000;
}
