namespace WebGame.Server;

/// <summary>普通血祭89120000：真实消耗一只主人召唤后恢复5%生命。</summary>
internal sealed class TS_89120000 : NearDeathSkillScript
{
    /// <summary>与神话血祭不同，普通版本要求牺牲召唤。</summary>
    protected override bool RequiresSacrifice => true;
}
