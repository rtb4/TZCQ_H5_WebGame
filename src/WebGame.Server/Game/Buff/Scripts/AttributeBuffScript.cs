namespace WebGame.Server;

/// <summary>仅返回属性增益或减益的配置贡献。</summary>
internal sealed class AttributeBuffScript : BuffScript
{
    /// <summary>复制经过校验的属性差值。</summary>
    /// <param name="buff">属性类Buff事实。</param>
    /// <returns>属性贡献副本。</returns>
    public override BuffContribution Contribute(BuffInfo buff)
    {
        BuffContribution result = new();
        foreach ((int type, double value) in buff.FixedAttributes)
            result.FixedAttributes[type] = value;
        foreach ((int type, double value) in buff.PercentAttributes)
            result.PercentAttributes[type] = value;
        return result;
    }
}
