namespace WebGame.Server;

/// <summary>
/// 单服沉默首爆公共实体（r197）：保存全服首爆各装备项的前 N 名玩家与领奖状态。
/// 个人首爆/回收次数/免费黄金额度按角色存档 Counters 保存，此处只保存跨角色共享事实。
/// 每次修改由 PublicStateStore 重建全新关联图并发布指针，旧图不原地修改。
/// </summary>
public sealed class SilentFirstPublicInfo : PublicStateInfo
{
    /// <summary>全服首爆上榜玩家（每次发布重建，Id 均为零）</summary>
    public ListSafe<SilentFirstMemberRecordInfo> Members = [];
}

/// <summary>全服首爆上榜记录：同一 itemId 同一 actorId 仅一条，按 Sequence 保持上榜顺序</summary>
public sealed class SilentFirstMemberRecordInfo
{
    /// <summary>数据库主键，由实体保存器生成</summary>
    public int Id;
    /// <summary>主实体内的稳定行顺序（= 加入榜单顺序）</summary>
    public int Sequence;
    /// <summary>首爆装备配置编号（SilentFirstGlobalConfig 的 key，2040501..2041303）</summary>
    public int ItemId;
    /// <summary>角色标识（协议 aid=double，整数精度内）</summary>
    public long ActorId;
    /// <summary>角色姓名（协议 name）</summary>
    public string Name = "";
    /// <summary>可领取状态：1=可领取（未领取），0=已领取；协议 status=true 表示可领取，对齐客户端 getServerFirstState 与 isServerFirstCanGet（r197 反转修正）</summary>
    public int Status;
}
