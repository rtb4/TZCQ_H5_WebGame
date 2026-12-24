namespace WebGame.Server;

/// <summary>祖灵问卜（122 图腾魂印抽奖）单条暂存奖励；对应客户端 rewardProto{type, id, count}。</summary>
public sealed class PrimordialDrawRewardInfo
{
    /// <summary>奖励类型：1 物品（PrimordialRwardConfig 全部条目均为 type=1）。</summary>
    public int Type;

    /// <summary>物品编号。</summary>
    public int Id;

    /// <summary>单次抽取获得的数量。</summary>
    public int Count;

    /// <summary>复制暂存奖励，供提交事务与回滚互不影响。</summary>
    /// <returns>独立副本。</returns>
    public PrimordialDrawRewardInfo Clone() => new() { Type = Type, Id = Id, Count = Count };
}

/// <summary>祖灵问卜记录条目；对应客户端 primordialDrawRecordProto{time, actorName, rewards}。</summary>
public sealed class PrimordialDrawLogInfo
{
    /// <summary>抽取时间（UTC Unix 秒）。</summary>
    public int Time;

    /// <summary>抽取角色名。</summary>
    public string ActorName = "";

    /// <summary>本次抽取获得的奖励列表（一次问卜一条）。</summary>
    public List<PrimordialDrawRewardInfo> Rewards = [];

    /// <summary>复制记录及其奖励，供事务候选与回滚互不影响。</summary>
    /// <returns>独立副本。</returns>
    public PrimordialDrawLogInfo Clone() => new()
    {
        Time = Time,
        ActorName = ActorName,
        Rewards = Rewards.Select(reward => reward.Clone()).ToList()
    };
}

/// <summary>
/// 祖灵问卜持久化状态（SmallFunc80 的 C80/223..227）。
/// 客户端 PrimordialTotemSys：poolId=当前祖灵 1..5；rewards=问卜暂存列表（上限 PrimordialBaseConfig.maxBagCount）；
/// 问卜记录分全服（logType=2）与个人（logType=1），每类最多保留最近 100 条。
/// </summary>
public sealed class PrimordialDrawStateInfo
{
    /// <summary>初始祖灵：1=燧人氏；可用轩辕々祈魂符通过 C80/225 提升到更高阶祖灵。</summary>
    public const int InitialPoolId = 1;

    /// <summary>当前祖灵编号 1..5，对应 PrimordialDrawPoolConfig 与 PrimordialRwardConfig 键。</summary>
    public int PoolId = InitialPoolId;

    /// <summary>问卜后暂存的奖励，按抽取顺序排列；C80/227 按 index（1 起）或 0 全部取出。</summary>
    public List<PrimordialDrawRewardInfo> Rewards = [];

    /// <summary>个人问卜记录（logType=1），按时间递增保存。</summary>
    public List<PrimordialDrawLogInfo> PersonalLogs = [];

    /// <summary>全服问卜记录（logType=2），按时间递增保存。</summary>
    public List<PrimordialDrawLogInfo> ServerLogs = [];

    /// <summary>复制全部问卜状态，供提交候选与回滚互不影响。</summary>
    /// <returns>独立副本。</returns>
    public PrimordialDrawStateInfo Clone() => new()
    {
        PoolId = PoolId,
        Rewards = Rewards.Select(reward => reward.Clone()).ToList(),
        PersonalLogs = PersonalLogs.Select(log => log.Clone()).ToList(),
        ServerLogs = ServerLogs.Select(log => log.Clone()).ToList()
    };
}
