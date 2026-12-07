namespace WebGame.Server;

/// <summary>离线机器人池的账号级持久事实；收益和经济状态仍属于角色JSON。</summary>
public sealed class OfflineHangupInfo
{
    /// <summary>角色所属本服编号，与账号共同构成唯一键。</summary>
    public int ServerId;
    /// <summary>真实账号主键。</summary>
    public int AccountId;
    /// <summary>最后离线的角色编号。</summary>
    public long ActorId;
    /// <summary>真人离线UTC秒数；等待时间不计入挂机秒数。</summary>
    public long OfflineAtUnixSeconds;
    /// <summary>每次机器人准入递增的会话代数，用于拒绝旧实例写回。</summary>
    public long Generation;
    /// <summary>当前真实运行批次编号，重启重新创建且不回放旧攻击。</summary>
    public string BatchId = "";
    /// <summary>Waiting、Running或Paused；不会由停服时间推导战斗收益。</summary>
    public string Status = "Waiting";
    /// <summary>最近完成准入检查的UTC秒数。</summary>
    public long LastCheckedAtUnixSeconds;

    /// <summary>复制纯值池记录，数据库和扫描器之间不共享可变对象。</summary>
    /// <returns>独立的账号池记录。</returns>
    public OfflineHangupInfo Clone() => (OfflineHangupInfo)MemberwiseClone();
}
