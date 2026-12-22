namespace WebGame.Server;

/// <summary>国战战令个人进度、赛季资格及免费领取事实，随角色StateJson保存。</summary>
public sealed class CountryWarPassStateInfo
{
    /// <summary>该进度归属的国战赛期；零表示尚未初始化。</summary>
    public int Season;
    /// <summary>客户端配置故事编号。</summary>
    public int Story;
    /// <summary>按配置轮次循环选择的战令轮次。</summary>
    public int Round;
    /// <summary>按服务器开服日和roundDay计算的战令周期，避免复用短国战赛期。</summary>
    public int PassCycle;
    /// <summary>当前战令周期起点Unix秒，按UTC+8服务器开服日计算。</summary>
    public long PassStartTime;
    /// <summary>协议等级，初始1对应UI激活态，客户端显示等级为本值减1。</summary>
    public int Level = 1;
    /// <summary>当前协议等级内累计经验。</summary>
    public int Experience;
    /// <summary>战令周期截止Unix秒，按roundDay计算，不复用国战22:30结算边界。</summary>
    public long EndTime;
    /// <summary>已经领取的免费奖励协议等级。</summary>
    public HashSet<int> FreeClaimed = [];
    /// <summary>统帅令(328元至尊战令)是否已激活；客户端以supremeMark非空视为已购买。</summary>
    public bool SupremeOwned;
    /// <summary>已经领取的统帅令等级，按32级一段编码进协议supremeMark。</summary>
    public HashSet<int> SupremeClaimed = [];
    /// <summary>每日提示标记所属UTC+8日期。</summary>
    public int DayFlagDay;
    /// <summary>当日客户端提示标记0/1，不代表已购买付费战令。</summary>
    public int DayFlag;
    /// <summary>每日任务最后重置的UTC+8业务日期。</summary>
    public int TaskDay;
    /// <summary>本赛期发生过真人入游的UTC+8业务日期，同日重复入游不重复累计。</summary>
    public HashSet<int> LoginDays = [];
    /// <summary>本赛期初始化前已有的游戏真充累计，只统计此后的真实游戏额度增量。</summary>
    public long RealRechargeAtStart;

    /// <summary>复制赛季进度和免费奖励位图事实。</summary>
    /// <returns>无共享集合的候选状态。</returns>
    public CountryWarPassStateInfo Clone() => new()
    {
        Season = Season, Story = Story, Round = Round, PassCycle = PassCycle, PassStartTime = PassStartTime,
        Level = Level, Experience = Experience, EndTime = EndTime, FreeClaimed = new(FreeClaimed),
        SupremeOwned = SupremeOwned, SupremeClaimed = new(SupremeClaimed),
        DayFlagDay = DayFlagDay, DayFlag = DayFlag,
        TaskDay = TaskDay, LoginDays = new(LoginDays), RealRechargeAtStart = RealRechargeAtStart
    };

    /// <summary>限制进度、赛季和奖励等级，拒绝损坏位图进入客户端协议。</summary>
    public void Validate()
    {
        if (Season < 0 || Story is < 0 or > 1000 || Round is < 0 or > 100 ||
            PassCycle < 0 || PassStartTime < 0 || Level is < 1 or > 10000 || Experience < 0 || EndTime < 0 ||
            FreeClaimed is null || FreeClaimed.Count > 1000 || FreeClaimed.Any(level => level < 1 || level > 10000) ||
            SupremeClaimed is null || SupremeClaimed.Count > 1000 ||
            SupremeClaimed.Any(level => level < 1 || level > 10000) ||
            !SupremeOwned && SupremeClaimed.Count > 0 ||
            DayFlagDay < 0 || DayFlag is < 0 or > 1 ||
            TaskDay < 0 || LoginDays is null || LoginDays.Count > 366 || LoginDays.Any(day => day <= 0) ||
            RealRechargeAtStart < 0 || RealRechargeAtStart > BagHelper.MaximumExactInteger ||
            Season == 0 && (Round != 0 || Story != 0 || PassCycle != 0 || PassStartTime != 0 ||
                Level != 1 || Experience != 0 || EndTime != 0))
            throw new InvalidDataException("国战战令存档状态无效。");
    }
}
