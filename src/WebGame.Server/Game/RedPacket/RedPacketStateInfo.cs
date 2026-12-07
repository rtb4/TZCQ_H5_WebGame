using System.Globalization;

namespace WebGame.Server;

/// <summary>刷怪红包的待开、分组、自然日领取及最近开奖事实，与物品奖励同次保存。</summary>
public sealed class RedPacketStateInfo
{
    /// <summary>每日进度所属的UTC+8自然日，零表示尚未初始化。</summary>
    public int DayKey;
    /// <summary>已经获得但尚未开启的红包数量，上限十个。</summary>
    public int Pending;
    /// <summary>当前自然日已成功开启数量，升级奖励组时不归零。</summary>
    public int DailyOpened;
    /// <summary>当前奖励组已成功开启的累计数量，晋级后重新累计。</summary>
    public int TotalOpened;
    /// <summary>终身已成功开启数量，不因跨日或奖励组晋级清零。</summary>
    public long LifetimeOpened;
    /// <summary>当前BossRedPacketTotalConfig奖励组，一至三。</summary>
    public int RewardGroup = 1;
    /// <summary>当前组第一份累计奖励领取位图，按index2减一取位。</summary>
    public int FirstFlags;
    /// <summary>当前组特权第二份每日奖励领取位图，不包括type2累计奖励。</summary>
    public int SecondFlags;
    /// <summary>前两组永久完成位图，晋级不允许重新领取已完成组的累计奖励。</summary>
    public int CompletedGroups;
    /// <summary>待开数量满十时损失的红包终身累计，仅展示而不补发。</summary>
    public int LostCount;
    /// <summary>通过特殊属性83自动开启的终身数量。</summary>
    public int AutoOpened;
    /// <summary>成功开奖批次的递增编号，用于保存后区分本次通知与历史结果。</summary>
    public long LastOpenSequence;
    /// <summary>最近十批开奖结果，登录不回放；同次手动与自动开奖均保留结果。</summary>
    public List<RedPacketOpenReceipt> RecentOpens = [];

    /// <summary>复制领取与开奖事实，使随机奖励试算不会污染当前在线状态。</summary>
    /// <returns>不共享可变开奖列表的独立副本。</returns>
    public RedPacketStateInfo Clone() => new()
    {
        DayKey = DayKey, Pending = Pending, DailyOpened = DailyOpened, TotalOpened = TotalOpened,
        LifetimeOpened = LifetimeOpened, RewardGroup = RewardGroup, FirstFlags = FirstFlags,
        SecondFlags = SecondFlags, CompletedGroups = CompletedGroups, LostCount = LostCount,
        AutoOpened = AutoOpened, LastOpenSequence = LastOpenSequence,
        RecentOpens = RecentOpens.Select(receipt => receipt.Clone()).ToList()
    };

    /// <summary>拒绝损坏的日期、分组、数量及开奖结果，不将非法存档降级成新红包。</summary>
    /// <exception cref="InvalidDataException">任意持久化字段超出合法范围。</exception>
    public void Validate()
    {
        if (DayKey != 0 && (!DateTime.TryParseExact(DayKey.ToString(CultureInfo.InvariantCulture),
                "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) || DayKey > BladeHelper.Today()) ||
            Pending is < 0 or > 10 || DailyOpened < 0 || TotalOpened < 0 || LifetimeOpened < 0 ||
            DailyOpened > LifetimeOpened || TotalOpened > LifetimeOpened || RewardGroup is < 1 or > 3 ||
            FirstFlags is < 0 or > 63 || SecondFlags is < 0 or > 63 ||
            RewardGroup < 3 && (SecondFlags & 32) != 0 ||
            CompletedGroups != (1 << (RewardGroup - 1)) - 1 || LostCount < 0 ||
            AutoOpened < 0 || AutoOpened > LifetimeOpened || LastOpenSequence < 0 ||
            LastOpenSequence > LifetimeOpened || RecentOpens is null || RecentOpens.Count > 10)
            throw new InvalidDataException("刷怪红包存档数量、日期或奖励组无效。");
        long previous = 0;
        foreach (RedPacketOpenReceipt receipt in RecentOpens)
        {
            if (receipt is null || receipt.Sequence <= previous || receipt.Sequence > LastOpenSequence ||
                receipt.Rewards is null || receipt.Rewards.Count is < 1 or > 10 ||
                receipt.Rewards.Any(reward => reward is null || reward.Type != 1 ||
                    reward.Id <= 0 || reward.Count is < 1 or > 10))
                throw new InvalidDataException("刷怪红包开奖回执无效。");
            previous = receipt.Sequence;
        }
        if ((LastOpenSequence == 0) != (RecentOpens.Count == 0) ||
            RecentOpens.Count > 0 && RecentOpens[^1].Sequence != LastOpenSequence)
            throw new InvalidDataException("刷怪红包开奖序列与最近回执不一致。");
    }
}

/// <summary>一次已保存开奖的物品结果，仅用于准确发送原生领奖动画。</summary>
public sealed class RedPacketOpenReceipt
{
    /// <summary>所属红包状态内的成功开奖批次编号。</summary>
    public long Sequence;
    /// <summary>该批实际发放的物品奖励；不提前使用充值卡或灵符红包。</summary>
    public List<RewardInfo> Rewards = [];

    /// <summary>复制开奖结果列表，奖励记录本身为不可变值。</summary>
    /// <returns>独立的开奖回执。</returns>
    public RedPacketOpenReceipt Clone() => new() { Sequence = Sequence, Rewards = [.. Rewards] };
}
