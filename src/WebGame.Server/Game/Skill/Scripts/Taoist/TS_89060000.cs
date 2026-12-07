namespace WebGame.Server;

/// <summary>普通亡者复苏89060000：非BOSS怪物击杀，使用99909000幽魂模板。</summary>
internal sealed class TS_89060000 : ReanimateSkillScript
{
    /// <summary>UI未给出精确继承率，本服明确使用10%一般属性。</summary>
    protected override double InheritanceRate => 0.1;
}
