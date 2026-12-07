namespace WebGame.Server;

/// <summary>随角色行保存的宝彩下注、资格和领取事实；公共实体不替代角色经济凭据。</summary>
public sealed class MarkSixRoleStateInfo
{
    /// <summary>最近准备的公共期次；零表示尚未初始化。</summary>
    public int CurrentDraw;
    /// <summary>当前期投注截止秒，使用本服UTC+8公共日历。</summary>
    public long BetEndAt;
    /// <summary>按期次隔离的下注和领取事实，跨期不丢失未领取奖金。</summary>
    public Dictionary<int, MarkSixPeriodRoleInfo> Periods = [];
    /// <summary>登录福利累计提供的奖池灵符，单笔奖励向下取整百分之一。</summary>
    public long ContributionTotal;
    /// <summary>最近公共预留操作键，与下注扣物、福利奖励和领奖事实同一行保存。</summary>
    public string LastPublicOperation = "";

    /// <summary>深复制全部期次和下注数字，候选失败不改变已发布账本。</summary>
    /// <returns>完全独立的角色宝彩事实。</returns>
    public MarkSixRoleStateInfo Clone() => new()
    {
        CurrentDraw = CurrentDraw, BetEndAt = BetEndAt, ContributionTotal = ContributionTotal,
        LastPublicOperation = LastPublicOperation,
        Periods = Periods.ToDictionary(pair => pair.Key, pair => pair.Value.Clone())
    };

    /// <summary>校验协议范围、票据数量和四位下注，损坏存档不得恢复为免费资格。</summary>
    /// <exception cref="InvalidDataException">角色宝彩凭据无效。</exception>
    public void Validate()
    {
        if (CurrentDraw < 0 || BetEndAt < 0 || BetEndAt > int.MaxValue ||
            ContributionTotal < 0 || ContributionTotal > BagHelper.MaximumExactInteger ||
            LastPublicOperation is null || LastPublicOperation.Length > 100 || Periods is null ||
            Periods.Any(pair => pair.Key <= 0 || pair.Value is null || pair.Value.ExtraTickets < 0 ||
                pair.Value.RealRecharge < 0 || pair.Value.RealRecharge > BagHelper.MaximumExactInteger ||
                pair.Value.Bets is null || pair.Value.Bets.Count > 3L + pair.Value.ExtraTickets ||
                pair.Value.Bets.Any(bet => !MarkSixBetInfo.IsValid(bet))))
            throw new InvalidDataException("角色灵符宝彩事实无效。");
    }
}

/// <summary>单期个人资格，免费三注之外只接受真实加注券。</summary>
public sealed class MarkSixPeriodRoleInfo
{
    /// <summary>已消费加注券提供的额外注数。</summary>
    public int ExtraTickets;
    /// <summary>本期已提交的四位投注。</summary>
    public List<MarkSixBetInfo> Bets = [];
    /// <summary>本期游戏真充，普通充值卡不计入。</summary>
    public long RealRecharge;
    /// <summary>本期游戏真充奖励已领取。</summary>
    public bool RechargeClaimed;
    /// <summary>本期所有投注奖金已在角色行结算。</summary>
    public bool PrizeClaimed;

    /// <summary>复制一期下注与资格事实。</summary>
    /// <returns>独立账本。</returns>
    public MarkSixPeriodRoleInfo Clone() => new()
    {
        ExtraTickets = ExtraTickets, Bets = Bets.Select(value => value.Clone()).ToList(),
        RealRecharge = RealRecharge, RechargeClaimed = RechargeClaimed, PrizeClaimed = PrizeClaimed
    };
}

/// <summary>个人投注原始数字和时间；-1为已扣除道具的癞子位。</summary>
public sealed class MarkSixBetInfo
{
    /// <summary>投注提交时Unix秒。</summary>
    public int At;
    /// <summary>恰好四位0..9或-1，最多三位癞子。</summary>
    public int[] Numbers = [];

    /// <summary>复制数字数组，公共预留和角色候选不能共享可变数字。</summary>
    /// <returns>独立投注。</returns>
    public MarkSixBetInfo Clone() => new() { At = At, Numbers = Numbers.ToArray() };

    /// <summary>验证一条保存过的下注，不推测或修补损坏数字。</summary>
    /// <param name="bet">角色或公共实体镜像内的投注。</param><returns>数字和时间完整时为true。</returns>
    public static bool IsValid(MarkSixBetInfo? bet) => bet is not null && bet.At > 0 &&
        bet.Numbers is { Length: 4 } && bet.Numbers.All(value => value is >= -1 and <= 9) &&
        bet.Numbers.Count(value => value == -1) <= 3;
}
