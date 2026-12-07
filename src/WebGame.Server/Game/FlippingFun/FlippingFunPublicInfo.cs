namespace WebGame.Server;

/// <summary>翻翻乐独立公共实体，中奖名单和预留通过SaveEntity关联子表保存。</summary>
public sealed class FlippingFunPublicInfo : PublicStateInfo
{
    /// <summary>全服最新十五条已经确认发奖的十五点中奖公告。</summary>
    public ListSafe<FlippingFunWinnerInfo> Records = [];
    /// <summary>尚须依据角色权威行确认或撤销的中奖预留。</summary>
    public ListSafe<FlippingFunWinnerInfo> Pending = [];
}

/// <summary>公共中奖记录或预留的关联实体，角色身份和局号确定真实中奖事实。</summary>
public sealed class FlippingFunWinnerInfo
{
    /// <summary>关联子表主键，新快照重建时由SaveEntity重新分配。</summary>
    public int Id;
    /// <summary>该关联列表内的一基顺序，读取后据此还原而不依赖数据库行顺序。</summary>
    public long Sequence;
    /// <summary>准确角色标识，恢复预留时查询对应权威角色行。</summary>
    public long ActorId;
    /// <summary>该角色本次真实中奖局号。</summary>
    public long Round;
    /// <summary>本次领奖候选的Unix秒，作为PB190的获奖时间。</summary>
    public int At;
    /// <summary>本次领奖时的角色名。</summary>
    public string Name = "";
    /// <summary>随角色奖励同次保存的操作键。</summary>
    public string OperationKey = "";
}
