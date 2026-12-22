namespace WebGame.Server;

/// <summary>万界争锋武将：每个武将的星级、等级、激活奖励事实，以及上阵与武将技能配置。</summary>
public sealed class CountryWarGeneralStateInfo
{
    /// <summary>客户端配置故事编号，与CountryWar.story同步，避免跨赛季读到别的武将表。</summary>
    public int Plan = 1;
    /// <summary>已拥有武将，键为CountryWarGeneralConfig的id。</summary>
    public Dictionary<int, CountryWarGeneralInfo> Generals = [];
    /// <summary>上阵关系，键为CountryWarGeneralPosConfig的pos，值为武将id；缺席表示空位。</summary>
    public Dictionary<int, int> Battle = [];
    /// <summary>武将技能槽设置，键为技能槽序号，值为技能编号；零表示清空。</summary>
    public Dictionary<int, int> Skills = [];

    /// <summary>复制武将、上阵与技能事实。</summary>
    /// <returns>无共享集合的候选状态。</returns>
    public CountryWarGeneralStateInfo Clone()
    {
        CountryWarGeneralStateInfo copy = new() { Plan = Plan };
        foreach (KeyValuePair<int, CountryWarGeneralInfo> pair in Generals)
            copy.Generals[pair.Key] = pair.Value.Clone();
        copy.Battle = new Dictionary<int, int>(Battle);
        copy.Skills = new Dictionary<int, int>(Skills);
        return copy;
    }

    /// <summary>拒绝损坏的武将、星级、等级、上阵与技能事实进入协议。</summary>
    public void Validate()
    {
        if (Plan is < 0 or > 1000 || Generals is null || Generals.Count > 512 || Battle is null ||
            Battle.Count > 32 || Skills is null || Skills.Count > 64)
            throw new InvalidDataException("万界争锋武将存档状态无效。");
        foreach (KeyValuePair<int, CountryWarGeneralInfo> pair in Generals)
        {
            if (pair.Key <= 0 || pair.Value is null || pair.Value.Id != pair.Key ||
                pair.Value.Star is < 0 or > 1000 || pair.Value.Level is < 0 or > 10000)
                throw new InvalidDataException("万界争锋武将存档状态无效。");
        }
        foreach (KeyValuePair<int, int> pair in Battle)
        {
            if (pair.Key <= 0 || pair.Key > 32 || pair.Value < 0 || pair.Value > 0 && !Generals.ContainsKey(pair.Value))
                throw new InvalidDataException("万界争锋武将上阵存档状态无效。");
        }
        foreach (KeyValuePair<int, int> pair in Skills)
        {
            if (pair.Key is < 0 or > 64 || pair.Value < 0)
                throw new InvalidDataException("万界争锋武将技能存档状态无效。");
        }
    }
}

/// <summary>单个万界争锋武将的养成事实。</summary>
public sealed class CountryWarGeneralInfo
{
    /// <summary>CountryWarGeneralConfig的武将编号。</summary>
    public int Id;
    /// <summary>星级，拥有即为1，与CountryWarGeneralStarConfig的star对应。</summary>
    public int Star = 1;
    /// <summary>等级，从零开始，与CountryWarGeneralLevelConfig的level对应。</summary>
    public int Level;
    /// <summary>激活奖励是否已领取，对应协议isGet。</summary>
    public bool IsGet;

    /// <summary>复制养成事实。</summary>
    /// <returns>独立副本。</returns>
    public CountryWarGeneralInfo Clone() => (CountryWarGeneralInfo)MemberwiseClone();
}

/// <summary>万界争锋招募（武将抽卡）的次数、累计奖励与日志事实。</summary>
public sealed class CountryWarDrawStateInfo
{
    /// <summary>本期各档位已抽次数，键为CountryWarDrawConfig的type。</summary>
    public Dictionary<int, int> DrawCount = [];
    /// <summary>各档位累计抽卡次数，用于累计奖励档位判定。</summary>
    public Dictionary<int, int> TotalCount = [];
    /// <summary>已领取的累计奖励，键为type*10000+index。</summary>
    public HashSet<int> ReachClaimed = [];
    /// <summary>各档位是否跳过抽卡动画，键为type。</summary>
    public Dictionary<int, int> JumpState = [];
    /// <summary>本人抽卡记录，仅用于4号协议的展示。</summary>
    public List<CountryWarDrawLogInfo> Logs = [];

    /// <summary>复制抽卡次数与领取事实。</summary>
    /// <returns>无共享集合的候选状态。</returns>
    public CountryWarDrawStateInfo Clone()
    {
        CountryWarDrawStateInfo copy = new()
        {
            DrawCount = new Dictionary<int, int>(DrawCount),
            TotalCount = new Dictionary<int, int>(TotalCount),
            ReachClaimed = new HashSet<int>(ReachClaimed),
            JumpState = new Dictionary<int, int>(JumpState)
        };
        foreach (CountryWarDrawLogInfo log in Logs) copy.Logs.Add(log.Clone());
        return copy;
    }

    /// <summary>拒绝损坏的抽卡次数、领取与日志事实进入协议。</summary>
    public void Validate()
    {
        if (DrawCount is null || DrawCount.Count > 64 || TotalCount is null || TotalCount.Count > 64 ||
            ReachClaimed is null || ReachClaimed.Count > 512 || JumpState is null || JumpState.Count > 64 ||
            Logs is null || Logs.Count > 100)
            throw new InvalidDataException("万界争锋招募存档状态无效。");
        foreach (KeyValuePair<int, int> pair in DrawCount.Concat(TotalCount).Concat(JumpState))
        {
            if (pair.Key is < 0 or > 1000 || pair.Value < 0)
                throw new InvalidDataException("万界争锋招募存档状态无效。");
        }
    }
}

/// <summary>一条本人招募记录，字段与客户端countryWarDrawLogProto一致。</summary>
public sealed class CountryWarDrawLogInfo
{
    /// <summary>记录时间，Unix秒。</summary>
    public long Time;
    /// <summary>角色名快照。</summary>
    public string ActorName = "";
    /// <summary>抽卡档位。</summary>
    public int Type;
    /// <summary>获得的武将或道具编号。</summary>
    public int ItemId;
    /// <summary>数量。</summary>
    public int Count;

    /// <summary>复制记录。</summary>
    /// <returns>独立副本。</returns>
    public CountryWarDrawLogInfo Clone() => (CountryWarDrawLogInfo)MemberwiseClone();
}
