namespace WebGame.Server;

/// <summary>基础冰封86120000：保留一滴生命后进入三秒无敌回血，不能提前恢复神话10%。</summary>
internal sealed class WZ_86120000 : NearDeathSkillScript
{
    /// <summary>初次免死只保留一滴，由真实周期效果后续回血。</summary>
    protected override bool KeepsOneHealth => true;
}
