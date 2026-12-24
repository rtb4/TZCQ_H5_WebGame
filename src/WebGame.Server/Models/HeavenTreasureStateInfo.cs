namespace WebGame.Server;

/// <summary>天帝宝库（客户端 EmperorArmoryCC / HeavenTreasureConfig）的已领取档位与展示字段。</summary>
/// <remarks>
/// 原服由支付回调驱动“累计充值额度”增长；本服没有真实支付通道，额度由角色已有的
/// 充值累计（RechargeStateInfo.TotalCardAmount + TotalItemAmount）换算得到，
/// 因此只需要持久化“哪些档已领”以及客户端面板要求的展示字段。
/// </remarks>
public sealed class HeavenTreasureStateInfo
{
    /// <summary>已领取的 HeavenTreasureConfig.index，重复领取必须被拒绝。</summary>
    public HashSet<int> Claimed = [];

    /// <summary>客户端 doubleValue：原服双倍档位计数，本服不售卖双倍，恒为零。</summary>
    public int DoubleValue;

    /// <summary>宝库开启时间（UTC Unix 秒），面板倒计时与“已开启”判定使用。</summary>
    public int OpenTime;

    /// <summary>复制领取事实，候选计算不能修改在线角色持有的集合。</summary>
    /// <returns>与在线状态隔离的宝库状态。</returns>
    public HeavenTreasureStateInfo Clone() => new()
    {
        Claimed = [.. Claimed],
        DoubleValue = DoubleValue,
        OpenTime = OpenTime
    };

    /// <summary>拒绝越界档位、负数展示字段或损坏的时间戳。</summary>
    public void Validate()
    {
        if (Claimed is null || Claimed.Count > 45 || Claimed.Any(index => index is < 1 or > 45) ||
            DoubleValue < 0 || OpenTime < 0)
            throw new InvalidDataException("天帝宝库存档不满足档位与展示字段约束。");
    }
}
