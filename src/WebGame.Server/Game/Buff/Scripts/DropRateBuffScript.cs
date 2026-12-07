namespace WebGame.Server;

/// <summary>仅返回掉率增量，不负责候选掉落抽取。</summary>
internal sealed class DropRateBuffScript : BuffScript
{
    /// <summary>返回已验证的额外掉率倍率。</summary>
    /// <param name="buff">掉率Buff事实。</param>
    /// <returns>仅包含掉率增量的贡献。</returns>
    public override BuffContribution Contribute(BuffInfo buff) =>
        new() { DropRateBonus = buff.DropRateBonus };
}
