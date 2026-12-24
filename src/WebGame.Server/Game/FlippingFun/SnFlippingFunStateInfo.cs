namespace WebGame.Server;

/// <summary>开荒宝库·翻翻乐（SmallFunc80 PB228/229/230）单条发奖记录；随角色存档保存。</summary>
public sealed class SnFlippingFunRecordInfo
{
    /// <summary>领奖 Unix 秒，作为 PB230 keyValueIntString.key。</summary>
    public int Time;
    /// <summary>本局最终累计点数 1..45。</summary>
    public int Sum;
    /// <summary>SNFlippingFunRewardConfig 档位编号 1..10。</summary>
    public int RewardId;
    /// <summary>PB230 展示文本。</summary>
    public string Text = "";

    /// <summary>深复制记录，避免候选结算污染权威角色存档。</summary>
    public SnFlippingFunRecordInfo Clone() => new()
    {
        Time = Time, Sum = Sum, RewardId = RewardId, Text = Text
    };
}

/// <summary>开荒宝库·翻翻乐的九张牌局、冻结牌序、累计结算次数与最近发奖记录。</summary>
public sealed class SnFlippingFunStateInfo
{
    /// <summary>已真实扣除 421110 开荒抽奖券的局数。</summary>
    public long Round;
    /// <summary>牌位 1..9 对应的已翻数值（0 未翻）。</summary>
    public int[] Points = new int[9];
    /// <summary>开局冻结的抽值顺序（1..9 全排列）；空表示尚未开局。</summary>
    public int[] Deck = [];
    /// <summary>本局是否已经成功发放奖励。</summary>
    public bool Settled;
    /// <summary>已冻结结算档位 1..10；0 表示尚未结算。</summary>
    public int RewardId;
    /// <summary>累计成功结算发奖次数，作为 PB228 drawCount 下发。</summary>
    public int DrawCount;
    /// <summary>达到/超过十五点但背包不足时的待结算保留状态。</summary>
    public bool AwaitingSettlement;
    /// <summary>最近最多 15 条真实发奖记录（新记录在前）。</summary>
    public List<SnFlippingFunRecordInfo> Records = [];

    /// <summary>深复制牌值、牌序与记录，候选失败不污染原局。</summary>
    public SnFlippingFunStateInfo Clone() => new()
    {
        Round = Round, Points = Points.ToArray(), Deck = Deck.ToArray(), Settled = Settled,
        RewardId = RewardId, DrawCount = DrawCount, AwaitingSettlement = AwaitingSettlement,
        Records = Records.Select(value => value.Clone()).ToList()
    };

    /// <summary>拒绝损坏牌序、重复牌值、越界档位或过多记录恢复为免费新局。</summary>
    public void Validate()
    {
        int flipped = Points?.Count(value => value > 0) ?? 0;
        if (Round < 0 || Points is not { Length: 9 } || Points.Any(value => value is < 0 or > 9) ||
            Points.Where(value => value > 0).Distinct().Count() != flipped ||
            Deck is null || Deck.Length is not (0 or 9) ||
            Deck.Length == 9 && !Deck.Order().SequenceEqual(Enumerable.Range(1, 9)) ||
            flipped > 0 && (Deck.Length != 9 ||
                !Points.Where(value => value > 0).Order().SequenceEqual(Deck.Take(flipped).Order())) ||
            Round == 0 && Deck.Length != 0 || DrawCount < 0 || RewardId is < 0 or > 10 ||
            Settled && (RewardId == 0 || AwaitingSettlement) ||
            !Settled && RewardId != 0 ||
            AwaitingSettlement && (Settled || Points.Sum() < 15) ||
            Records is null || Records.Count > 15 ||
            Records.Any(value => value is null || value.Time <= 0 || value.Sum is < 1 or > 45 ||
                value.RewardId is < 1 or > 10 || string.IsNullOrEmpty(value.Text) || value.Text.Length > 200))
            throw new InvalidDataException("开荒宝库翻翻乐角色存档无效。");
    }
}
