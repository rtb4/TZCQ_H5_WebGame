namespace WebGame.Server;

/// <summary>财神日签角色私有状态；奖项领取、充值次数和恢复结果随角色行保存。</summary>
public sealed class FortuneSignStateInfo
{
    /// <summary>当前奖池批次，固定配置范围为一至二十五轮。</summary>
    public int Round = 1;

    /// <summary>当前大奖选择，按本轮ActivityType888_2Config奖励数组一基编号。</summary>
    public int SelectedBigAward = 1;

    /// <summary>日抽奖资格归属UTC+8业务日，格式为yyyyMMdd。</summary>
    public int DayStamp;

    /// <summary>当日“来财”资格已使用事实。</summary>
    public bool TodayLiteralUsed;

    /// <summary>当日“八方来财”资格已使用事实。</summary>
    public bool TodayPracticalUsed;

    /// <summary>当前轮次已经实际获得的唯一配置索引。</summary>
    public List<int> AwardIndexes = [];

    /// <summary>“来财”最近一次成功开奖对应的轮次，零表示无待恢复结果。</summary>
    public int LiteralResultRound;

    /// <summary>“来财”最近一次开奖索引，重复请求只重放此结果，不重复发奖。</summary>
    public List<int> LiteralResultIndexes = [];

    /// <summary>“八方来财”最近一次成功开奖对应的轮次，零表示无待恢复结果。</summary>
    public int PracticalResultRound;

    /// <summary>“八方来财”最近一次开奖索引，重复请求只重放此结果，不重复发奖。</summary>
    public List<int> PracticalResultIndexes = [];

    /// <summary>复制全部可变索引列表，避免候选保存和在线角色共享奖项状态。</summary>
    /// <returns>相互隔离的财神日签状态。</returns>
    public FortuneSignStateInfo Clone() => new()
    {
        Round = Round,
        SelectedBigAward = SelectedBigAward,
        DayStamp = DayStamp,
        TodayLiteralUsed = TodayLiteralUsed,
        TodayPracticalUsed = TodayPracticalUsed,
        AwardIndexes = [.. AwardIndexes],
        LiteralResultRound = LiteralResultRound,
        LiteralResultIndexes = [.. LiteralResultIndexes],
        PracticalResultRound = PracticalResultRound,
        PracticalResultIndexes = [.. PracticalResultIndexes]
    };

    /// <summary>拒绝越界批次、重复奖励索引及与日使用位不一致的结果事实。</summary>
    /// <exception cref="InvalidDataException">状态不满足固定配置范围或集合约束。</exception>
    public void Validate()
    {
        if (Round is < 1 or > 25 || SelectedBigAward is < 1 or > 3 || DayStamp < 0 ||
            AwardIndexes is null || AwardIndexes.Count > 15 || AwardIndexes.Any(index => index is < 1 or > 15) ||
            AwardIndexes.Distinct().Count() != AwardIndexes.Count ||
            LiteralResultRound is < 0 or > 25 || LiteralResultIndexes is null || LiteralResultIndexes.Count > 15 ||
            LiteralResultIndexes.Any(index => index is < 1 or > 15) ||
            LiteralResultIndexes.Distinct().Count() != LiteralResultIndexes.Count ||
            PracticalResultRound is < 0 or > 25 || PracticalResultIndexes is null || PracticalResultIndexes.Count > 15 ||
            PracticalResultIndexes.Any(index => index is < 1 or > 15) ||
            PracticalResultIndexes.Distinct().Count() != PracticalResultIndexes.Count ||
            (LiteralResultRound == 0) != (LiteralResultIndexes.Count == 0) ||
            (PracticalResultRound == 0) != (PracticalResultIndexes.Count == 0) ||
            LiteralResultRound > 0 && (!TodayLiteralUsed || LiteralResultRound != Round ||
                LiteralResultIndexes.Any(index => !AwardIndexes.Contains(index))) ||
            PracticalResultRound > 0 && (!TodayPracticalUsed || PracticalResultRound != Round ||
                PracticalResultIndexes.Any(index => !AwardIndexes.Contains(index))) ||
            !TodayLiteralUsed && LiteralResultRound != 0 || !TodayPracticalUsed && PracticalResultRound != 0)
            throw new InvalidDataException("财神日签角色状态无效。");
    }
}
