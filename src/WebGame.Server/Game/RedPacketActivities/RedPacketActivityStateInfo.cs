using System.Numerics;

namespace WebGame.Server;

/// <summary>刷怪红包窗口内登录福利、战力抽奖、首领馈赠和大陆达标的持久事实。</summary>
public sealed class RedPacketActivityStateInfo
{
    /// <summary>最近一次日状态归一的UTC+8业务日。</summary>
    public int Day;
    /// <summary>最近一次成功真人入游的UTC+8业务日，机器人不会写入。</summary>
    public int LastRealLoginDay;
    /// <summary>累计真人登录天数，固定客户端最多配置999个登录日。</summary>
    public int LoginDays;
    /// <summary>真人在线累计秒数，跨日和重登均不清零。</summary>
    public int OnlineSeconds;
    /// <summary>1906按实际领取序号保存的永久领取位。</summary>
    public HashSet<int> LoginClaimed = [];
    /// <summary>1908包含前三个在线档及后续登录日的永久领取位。</summary>
    public HashSet<int> OnlineLoginClaimed = [];
    /// <summary>战力抽奖的一基轮次，最大100轮。</summary>
    public int DrawTurn = 1;
    /// <summary>本轮已实际领取的抽奖次数。</summary>
    public int DrawCount;
    /// <summary>本轮已实际领取的11槽位图，抽中待领取不提前置位。</summary>
    public int DrawRecord;
    /// <summary>已保存但尚未由C25/2领取的奖池索引；零表示没有待领奖。</summary>
    public int PendingDrawIndex;
    /// <summary>当前业务日的战力每日助力领取事实。</summary>
    public bool DrawDailyClaimed;
    /// <summary>首领馈赠永久累计积分。</summary>
    public int BossTotalScore;
    /// <summary>当前业务日的首领馈赠积分。</summary>
    public int BossDailyScore;
    /// <summary>首领馈赠永久累计档的领取索引。</summary>
    public HashSet<int> BossTotalClaimed = [];
    /// <summary>首领馈赠永久累计档通过特权213领取的第二份索引。</summary>
    public HashSet<int> BossTotalSecondClaimed = [];
    /// <summary>首领馈赠当前业务日档的领取索引。</summary>
    public HashSet<int> BossDailyClaimed = [];
    /// <summary>首领馈赠当前业务日档通过特权213领取的第二份索引。</summary>
    public HashSet<int> BossDailySecondClaimed = [];
    /// <summary>大陆达标永久领取的配置索引。</summary>
    public HashSet<int> MainlandClaimed = [];

    /// <summary>复制全部活动容器，候选失败时不污染已发布角色。</summary>
    /// <returns>独立活动快照。</returns>
    public RedPacketActivityStateInfo Clone() => new()
    {
        Day = Day, LastRealLoginDay = LastRealLoginDay, LoginDays = LoginDays,
        OnlineSeconds = OnlineSeconds, LoginClaimed = [.. LoginClaimed],
        OnlineLoginClaimed = [.. OnlineLoginClaimed], DrawTurn = DrawTurn,
        DrawCount = DrawCount, DrawRecord = DrawRecord, PendingDrawIndex = PendingDrawIndex,
        DrawDailyClaimed = DrawDailyClaimed, BossTotalScore = BossTotalScore,
        BossDailyScore = BossDailyScore, BossTotalClaimed = [.. BossTotalClaimed],
        BossTotalSecondClaimed = [.. BossTotalSecondClaimed],
        BossDailyClaimed = [.. BossDailyClaimed], BossDailySecondClaimed = [.. BossDailySecondClaimed],
        MainlandClaimed = [.. MainlandClaimed]
    };

    /// <summary>验证领取位、抽奖轮次和已保存结果，不把损坏状态恢复为免费资格。</summary>
    /// <exception cref="InvalidDataException">活动事实结构或数值非法。</exception>
    public void Validate()
    {
        if (Day < 0 || LastRealLoginDay < 0 || LoginDays is < 0 or > 999 || OnlineSeconds < 0 ||
            LoginClaimed is null || LoginClaimed.Any(index => index is < 1 or > 999) ||
            OnlineLoginClaimed is null || OnlineLoginClaimed.Any(index => index is < 1 or > 999) ||
            DrawTurn is < 1 or > 100 || DrawCount is < 0 or > 11 || DrawRecord is < 0 or > 2047 ||
            BitOperations.PopCount((uint)DrawRecord) != DrawCount ||
            PendingDrawIndex is < 0 or > 11 ||
            PendingDrawIndex > 0 && (DrawRecord & (1 << (PendingDrawIndex - 1))) != 0 ||
            BossTotalScore < 0 || BossDailyScore < 0 || BossDailyScore > BossTotalScore ||
            BossTotalClaimed is null || BossTotalClaimed.Any(index => index is < 1 or > 3) ||
            BossTotalSecondClaimed is null || !BossTotalSecondClaimed.IsSubsetOf(BossTotalClaimed) ||
            BossTotalSecondClaimed.Any(index => index is < 1 or > 3) ||
            BossDailyClaimed is null || BossDailyClaimed.Any(index => index is < 4 or > 13) ||
            BossDailySecondClaimed is null || !BossDailySecondClaimed.IsSubsetOf(BossDailyClaimed) ||
            BossDailySecondClaimed.Any(index => index is < 4 or > 13) ||
            MainlandClaimed is null || MainlandClaimed.Any(index => index is < 1 or > 10))
            throw new InvalidDataException("刷怪红包关联活动事实无效。");
    }
}
