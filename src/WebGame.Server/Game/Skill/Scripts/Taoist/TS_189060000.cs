namespace WebGame.Server;

/// <summary>神话亡者复苏189060000：允许BOSS怪物，使用99919000幽魂模板。</summary>
internal sealed class TS_189060000 : ReanimateSkillScript
{
    /// <summary>本服神话使用20%一般属性，切割继承仍由UI限定2%。</summary>
    protected override double InheritanceRate => 0.2;
}
