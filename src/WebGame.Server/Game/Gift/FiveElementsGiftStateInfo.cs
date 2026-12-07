namespace WebGame.Server;

/// <summary>角色私有五行礼包事实；所有档位及抽奖状态随角色候选统一保存。</summary>
public sealed class FiveElementsGiftStateInfo
{
    /// <summary>礼包组号到该组购买、抽奖和奖励状态的映射，组号为客户端1至4。</summary>
    public Dictionary<int, FiveElementsGiftGroupStateInfo> Groups = [];

    /// <summary>深复制各组及其可变抽奖结果，避免候选角色共享集合。</summary>
    /// <returns>完全独立的五行礼包状态副本。</returns>
    public FiveElementsGiftStateInfo Clone() => new()
    {
        Groups = Groups.ToDictionary(pair => pair.Key, pair => pair.Value.Clone())
    };

    /// <summary>拒绝不存在的礼包组、配置档位及非法抽奖次数。</summary>
    public void Validate()
    {
        if (Groups is null || Groups.Count > 4 ||
            Groups.Any(pair => pair.Key is < 1 or > 4 || pair.Value is null))
            throw new InvalidDataException("五行礼包组状态无效。");
        foreach (FiveElementsGiftGroupStateInfo group in Groups.Values)
            group.Validate();
    }
}

/// <summary>单组礼包的客户端 LotteryData 状态。</summary>
public sealed class FiveElementsGiftGroupStateInfo
{
    /// <summary>可用抽奖次数，由已购买礼包配置奖励累加。</summary>
    public int LotteryTime;

    /// <summary>结束时间；-1表示未开放，0表示永久开放，正值为客户端服务器秒截止时间。</summary>
    public double EndTime = -1;

    /// <summary>客户端回流标记，本地没有回流玩法事实时固定为零。</summary>
    public int ComebackMarker;

    /// <summary>额外奖励状态：0未满足，1可领取，2已领取。</summary>
    public int ExtraRewardState;

    /// <summary>已完成抽奖的有序命中项；不是可重抽记录，数组长度同时确定下一抽配置行。</summary>
    public List<int> LotteryIndexHistory = [];

    /// <summary>档位序号到购买事实的字典，值1表示已永久购买。</summary>
    public Dictionary<int, int> Purchased = [];

    /// <summary>深复制有序抽奖结果及档位购买事实。</summary>
    /// <returns>独立的组状态副本。</returns>
    public FiveElementsGiftGroupStateInfo Clone() => new()
    {
        LotteryTime = LotteryTime,
        EndTime = EndTime,
        ComebackMarker = ComebackMarker,
        ExtraRewardState = ExtraRewardState,
        LotteryIndexHistory = [.. LotteryIndexHistory],
        Purchased = new(Purchased)
    };

    /// <summary>检查编码范围及每次购买只赠一次抽奖的终身数量守恒。</summary>
    public void Validate()
    {
        if (LotteryTime < 0 || !double.IsFinite(EndTime) || EndTime < -1 ||
            ComebackMarker is < 0 or > 2 || ExtraRewardState is < 0 or > 2 ||
            LotteryIndexHistory is null || LotteryIndexHistory.Count > 6 ||
            LotteryIndexHistory.Any(index => index is < 1 or > 6) ||
            Purchased is null || Purchased.Count > 6 ||
            Purchased.Any(pair => pair.Key is < 1 or > 6 || pair.Value != 1) ||
            (long)LotteryTime + LotteryIndexHistory.Count != Purchased.Count)
            throw new InvalidDataException("五行礼包组存档字段无效。");
    }
}
