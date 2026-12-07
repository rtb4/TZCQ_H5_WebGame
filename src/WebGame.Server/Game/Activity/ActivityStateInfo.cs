namespace WebGame.Server;

/// <summary>开服目标、礼包及七日登录的角色事实，日计数由所属活动日键单独约束。</summary>
public sealed class ActivityStateInfo
{
    /// <summary>按活动号和条目号保存进度、礼包次数及日键，日计数不覆盖终身事实。</summary>
    public Dictionary<string, int> Progress = [];
    /// <summary>已领取档位的复合键，与奖励在同一角色行保存。</summary>
    public HashSet<string> Claimed = [];
    /// <summary>活动66累计在线秒数，离线不补算。</summary>
    public int OnlineSeconds;
    /// <summary>七日登录已经开放并参与，允许第八天继续兑奖。</summary>
    public bool SevenDayOpened;
    /// <summary>曾在活动开放时达到当日游戏真充门槛，解锁七个天档的提前领取。</summary>
    public bool SevenDayUnlocked;
    /// <summary>七个已开放天档分别累计的在线秒数。</summary>
    public int[] SevenDayOnline = new int[7];
    /// <summary>按日保存已经抽出的数字，负一为尚未领取。</summary>
    public int[] SevenDayDigits = [-1, -1, -1, -1, -1, -1, -1];
    /// <summary>最终灵符大奖已经领取，不与每日固定奖励混淆。</summary>
    public bool SevenDayFinalClaimed;

    /// <summary>复制所有可变容器，候选领奖不会污染当前角色。</summary>
    /// <returns>独立活动事实。</returns>
    public ActivityStateInfo Clone() => new()
    {
        Progress = new(Progress), Claimed = [.. Claimed], OnlineSeconds = OnlineSeconds,
        SevenDayOpened = SevenDayOpened, SevenDayUnlocked = SevenDayUnlocked, SevenDayOnline = [.. SevenDayOnline],
        SevenDayDigits = [.. SevenDayDigits], SevenDayFinalClaimed = SevenDayFinalClaimed
    };

    /// <summary>拒绝损坏的领取或在线事实，不将非法JSON静默当作新活动。</summary>
    /// <exception cref="InvalidDataException">容器、进度或每日数字非法。</exception>
    public void Validate()
    {
        if (Progress is null || Claimed is null || OnlineSeconds < 0 ||
            Progress.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Value < 0) ||
            Claimed.Any(string.IsNullOrWhiteSpace) ||
            SevenDayOnline is null || SevenDayOnline.Length != 7 || SevenDayOnline.Any(value => value < 0) ||
            SevenDayDigits is null || SevenDayDigits.Length != 7 ||
            SevenDayDigits.Any(value => value is < -1 or > 9) ||
            SevenDayFinalClaimed && SevenDayDigits.Any(value => value < 0))
            throw new InvalidDataException("角色活动事实无效。");
    }
}
