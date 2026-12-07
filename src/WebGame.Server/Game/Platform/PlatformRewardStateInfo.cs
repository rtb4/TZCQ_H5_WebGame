namespace WebGame.Server;

/// <summary>保存平台奖励的领取次数、周期和原生参数，平台身份不在本服模拟。</summary>
public sealed class PlatformRewardStateInfo
{
    /// <summary>配置编号到本周期领取事实的映射。</summary>
    public Dictionary<int, PlatformRewardClaimInfo> Claims = [];

    /// <summary>复制领取事实，候选提交失败时不污染已发布角色。</summary>
    /// <returns>独立的平台奖励状态。</returns>
    public PlatformRewardStateInfo Clone() => new()
    {
        Claims = Claims.ToDictionary(pair => pair.Key, pair => pair.Value.Clone())
    };

    /// <summary>拒绝损坏或超出客户端精确数值范围的平台领取记录。</summary>
    /// <exception cref="InvalidDataException">配置编号、周期、次数或参数非法。</exception>
    public void Validate()
    {
        if (Claims is null || Claims.Any(pair => pair.Key is < 1 or > 211 || pair.Value is null ||
                pair.Value.Count is < 1 or > 1000 || pair.Value.Period < 0 ||
                !double.IsFinite(pair.Value.Param) || Math.Abs(pair.Value.Param) > 9007199254740991d))
            throw new InvalidDataException("平台奖励领取记录无效。");
    }
}

/// <summary>一项平台奖励在当前周期内的累计次数及客户端浮点参数。</summary>
public sealed class PlatformRewardClaimInfo
{
    /// <summary>当前周期已领取次数。</summary>
    public int Count;
    /// <summary>UTC+8自然周期标记；一次性奖励为零。</summary>
    public int Period;
    /// <summary>原生协议随记录返回的可选double参数。</summary>
    public double Param;

    /// <summary>复制领取事实。</summary>
    /// <returns>独立的领取记录。</returns>
    public PlatformRewardClaimInfo Clone() => (PlatformRewardClaimInfo)MemberwiseClone();
}
