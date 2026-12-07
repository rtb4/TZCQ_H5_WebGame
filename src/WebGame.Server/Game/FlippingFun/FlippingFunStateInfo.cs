namespace WebGame.Server;

/// <summary>翻翻乐的完整牌局、福运和结算凭据；中奖名单由全服公共实体保存。</summary>
public sealed class FlippingFunStateInfo
{
    /// <summary>已开始的局号；只有真实扣除开局道具才递增。</summary>
    public long Round;
    /// <summary>牌位1..9对应的已翻数值，零表示未翻。</summary>
    public int[] Points = new int[9];
    /// <summary>开局即冻结的抽值顺序，客户端选择牌位不改变已保存的随机序列。</summary>
    public int[] Deck = [];
    /// <summary>本局是否属于福运保底，保底数字序列在开局同次保存。</summary>
    public bool Guaranteed;
    /// <summary>已成功发放本局奖励，重复结算仅返回相同结果。</summary>
    public bool Settled;
    /// <summary>达到或超过十五分但背包未能容纳奖励时保留的待结算状态。</summary>
    public bool AwaitingSettlement;
    /// <summary>累计未中十五分的福运，达到三十时在下一局消耗。</summary>
    public int Blessing;
    /// <summary>本局已经冻结的配置奖励编号，零表示尚未结算。</summary>
    public int RewardId;
    /// <summary>随奖励同次保存的最新公共名单操作键，仅用于确认跨实体提交。</summary>
    public string LastPublicOperation = "";

    /// <summary>深复制牌值和随机顺序，候选失败不污染原局。</summary>
    /// <returns>没有共享可变数组的独立牌局。</returns>
    public FlippingFunStateInfo Clone() => new()
    {
        Round = Round, Points = Points.ToArray(), Deck = Deck.ToArray(), Guaranteed = Guaranteed,
        Settled = Settled, AwaitingSettlement = AwaitingSettlement, Blessing = Blessing, RewardId = RewardId,
        LastPublicOperation = LastPublicOperation
    };

    /// <summary>拒绝重复牌值、不完整牌序或结算凭据损坏，不能把坏档恢复为免费新局。</summary>
    /// <exception cref="InvalidDataException">牌局事实不满足固定九张牌约束。</exception>
    public void Validate()
    {
        if (Round < 0 || Points is not { Length: 9 } || Points.Any(value => value is < 0 or > 9) ||
            Points.Where(value => value > 0).Distinct().Count() != Points.Count(value => value > 0) ||
            Deck is null || Deck.Length is not (0 or 9) ||
            Deck.Length == 9 && !Deck.Order().SequenceEqual(Enumerable.Range(1, 9)) ||
            !Points.Where(value => value > 0).Order().SequenceEqual(
                Deck.Take(Points.Count(value => value > 0)).Order()) ||
            Blessing is < 0 or > 30 || RewardId is < 0 or > 10 ||
            AwaitingSettlement && (Settled || Points.Sum() < 15) ||
            Settled && (AwaitingSettlement || RewardId == 0) ||
            !Settled && RewardId != 0 || Round == 0 && Deck.Length != 0 ||
            LastPublicOperation is null || LastPublicOperation.Length > 80 ||
            LastPublicOperation.Length > 0 && !LastPublicOperation.StartsWith("flipping-fun:", StringComparison.Ordinal))
            throw new InvalidDataException("翻翻乐角色存档无效。");
    }
}
