namespace WebGame.Server;

/// <summary>
/// 740 次元挖矿的角色级持久化事实（r202）：掠夺/复仇日志与矿工被掠夺记录。
/// 每日次数/矿工计时仍保存在 Counters，避免改变既有字段含义。
/// </summary>
public sealed class DimensionLodeStateInfo
{
    /// <summary>按时间倒序保留最近 OreBaseConfig.logLimit 条掠夺/复仇日志，供 S49/7 下发。</summary>
    public List<DimensionLodeLogInfo> Logs = [];

    /// <summary>当前矿工被哪些玩家掠夺过（键为掠夺者 ActorId）；矿工到期/重新雇佣时清空。</summary>
    public Dictionary<long, DimensionLodePlundererInfo> Plunderers = [];

    /// <summary>深复制日志与掠夺记录，候选回滚不影响在线角色。</summary>
    public DimensionLodeStateInfo Clone() => new()
    {
        Logs = Logs.Select(item => item.Clone()).ToList(),
        Plunderers = Plunderers.ToDictionary(pair => pair.Key, pair => pair.Value.Clone())
    };
}

/// <summary>S49/7 crossOreLogProto 对应的角色日志事实。</summary>
public sealed class DimensionLodeLogInfo
{
    public double Time;
    public string Text = "";
    /// <summary>1=可复仇（Victim 被掠夺记录）、2=复仇成功、3=超时；0=普通失败/掠夺记录。</summary>
    public int RevengeFlag;
    public long Aid;
    public int Sid;
    public int Job;
    public double Power;
    public string Name = "";
    public int WorkerLv;
    public int Double;

    public DimensionLodeLogInfo Clone() => (DimensionLodeLogInfo)MemberwiseClone();
}

/// <summary>目标矿工的掠夺者条目（S49/6 CrossOreInfo.plunderer 来源）。</summary>
public sealed class DimensionLodePlundererInfo
{
    public int PlunderCnt;
    public int Sid;
    public string Name = "";
    public long Time;

    public DimensionLodePlundererInfo Clone() => (DimensionLodePlundererInfo)MemberwiseClone();
}
