namespace WebGame.Server;

/// <summary>
/// 跨服战令（客户端 BattlePassCC，系统9的S2C/C2S 82）的个人进度：轮次、等级、经验、
/// 两个付费档位资格与三档奖励领取事实，随角色StateJson保存。
/// </summary>
public sealed class CrossBattlePassStateInfo
{
    /// <summary>按服务器开服日和roundDay计算的30天战令周期，零表示尚未初始化。</summary>
    public int PassCycle;
    /// <summary>CrossBattlePassConfig的一级键，当前配置为1~8轮。</summary>
    public int Round;
    /// <summary>协议等级，配置等级1对应第一档奖励。</summary>
    public int Level = 1;
    /// <summary>当前等级内累计经验，成本取该等级配置的exp。</summary>
    public int Experience;
    /// <summary>本轮截止Unix秒，按roundDay在UTC+8日界计算。</summary>
    public long EndTime;
    /// <summary>付费档位位图：1=高级战令，2=至尊战令；至尊同时置高级位。</summary>
    public int Bought;
    /// <summary>已领取的免费奖励等级。</summary>
    public HashSet<int> FreeClaimed = [];
    /// <summary>已领取的高级战令奖励等级。</summary>
    public HashSet<int> AdvancedClaimed = [];
    /// <summary>已领取的至尊战令奖励等级。</summary>
    public HashSet<int> SupremeClaimed = [];

    /// <summary>复制进度与三档领取位图，避免候选与权威共享集合。</summary>
    /// <returns>无共享集合的状态副本。</returns>
    public CrossBattlePassStateInfo Clone() => new()
    {
        PassCycle = PassCycle, Round = Round, Level = Level, Experience = Experience, EndTime = EndTime,
        Bought = Bought, FreeClaimed = new(FreeClaimed), AdvancedClaimed = new(AdvancedClaimed),
        SupremeClaimed = new(SupremeClaimed)
    };

    /// <summary>限制等级、周期与奖励等级，拒绝损坏位图进入客户端协议。</summary>
    public void Validate()
    {
        if (PassCycle < 0 || Round is < 0 or > 100 || Level is < 1 or > 10000 || Experience < 0 || EndTime < 0 ||
            Bought is < 0 or > 3 || FreeClaimed is null || AdvancedClaimed is null || SupremeClaimed is null ||
            FreeClaimed.Count > 1000 || AdvancedClaimed.Count > 1000 || SupremeClaimed.Count > 1000 ||
            FreeClaimed.Any(level => level < 1 || level > 10000) ||
            AdvancedClaimed.Any(level => level < 1 || level > 10000) ||
            SupremeClaimed.Any(level => level < 1 || level > 10000) ||
            PassCycle == 0 && (Round != 0 || Level != 1 || Experience != 0 || EndTime != 0 || Bought != 0 ||
                FreeClaimed.Count > 0 || AdvancedClaimed.Count > 0 || SupremeClaimed.Count > 0))
            throw new InvalidDataException("跨服战令存档状态无效。");
    }
}
