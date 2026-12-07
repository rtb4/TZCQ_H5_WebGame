namespace WebGame.Server;

/// <summary>单服大陆公共实体；各项公共事实以强类型明细表保存。</summary>
public sealed class MainlandPublicInfo : PublicStateInfo
{
    /// <summary>四龙柱已经确认的公共进度。</summary>
    public ListSafe<MainlandPillarProgressInfo> Progress = [];
    /// <summary>待依据角色保存事实确认的贡献预留。</summary>
    public ListSafe<MainlandPendingInfo> Pending = [];
    /// <summary>按发生顺序保留的最近贡献记录。</summary>
    public ListSafe<MainlandContributionInfo> Contributions = [];
    /// <summary>已经真实进入十八大陆的去重角色。</summary>
    public ListSafe<MainlandEnteredActorInfo> EnteredActors = [];
}

/// <summary>一根龙柱的已确认公共进度行。</summary>
public sealed class MainlandPillarProgressInfo
{
    /// <summary>数据库主键，由实体保存器生成。</summary>
    public int Id;
    /// <summary>主实体内的稳定行顺序。</summary>
    public int Sequence;
    /// <summary>客户端配置中的龙柱编号。</summary>
    public int PillarId;
    /// <summary>已经确认扣材并提交的贡献总数。</summary>
    public int Count;
}

/// <summary>角色经济提交与公共进度之间的待确认操作行。</summary>
public sealed class MainlandPendingInfo
{
    /// <summary>数据库主键，由实体保存器生成。</summary>
    public int Id;
    /// <summary>操作在本次公共快照中的原始顺序。</summary>
    public int Sequence;
    /// <summary>提交贡献的角色标识。</summary>
    public long ActorId;
    /// <summary>客户端配置中的龙柱编号。</summary>
    public int PillarId;
    /// <summary>已预留且等待角色事实确认的贡献数量。</summary>
    public int Count;
    /// <summary>提交贡献时的角色姓名。</summary>
    public string Name = "";
    /// <summary>与角色Claims一起保存的幂等操作键。</summary>
    public string OperationKey = "";
}

/// <summary>客户端最近贡献榜中的一条公共记录。</summary>
public sealed class MainlandContributionInfo
{
    /// <summary>数据库主键，由实体保存器生成。</summary>
    public int Id;
    /// <summary>榜单记录从旧到新的原始顺序。</summary>
    public int Sequence;
    /// <summary>客户端配置中的龙柱编号。</summary>
    public int PillarId;
    /// <summary>贡献时的角色姓名。</summary>
    public string Name = "";
    /// <summary>本次确认的贡献数量。</summary>
    public int Count;
}

/// <summary>十八大陆真实进入角色的公共去重明细。</summary>
public sealed class MainlandEnteredActorInfo
{
    /// <summary>数据库主键，由实体保存器生成。</summary>
    public int Id;
    /// <summary>主实体内按角色标识排序的稳定顺序。</summary>
    public int Sequence;
    /// <summary>已经保存真实到访事实的角色标识。</summary>
    public long ActorId;
}
