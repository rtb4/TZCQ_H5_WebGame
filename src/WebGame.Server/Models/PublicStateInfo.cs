namespace WebGame.Server;

/// <summary>公共玩法实体图的根字段，各明细由SaveEntity自动生成关联表。</summary>
public abstract class PublicStateInfo
{
    /// <summary>SaveEntity首次插入后回填的数据库主键。</summary>
    public int Id;
    /// <summary>实体所属单服。</summary>
    public int ServerId;
    /// <summary>本次实体图提交标识，用于保存后严格读回确认。</summary>
    public string CommitKey = "";
}

/// <summary>完整关联图验证后的发布指针；不含嵌套成员，可用单行实体原子确认。</summary>
public sealed class PublicStateCommitInfo
{
    /// <summary>数据库主键。</summary>
    public int Id;
    /// <summary>所属服务器。</summary>
    public int ServerId;
    /// <summary>代码固定的公共根实体类型名。</summary>
    public string StateKind = "";
    /// <summary>已经完整保存并核验的根实体编号。</summary>
    public int SnapshotId;
    /// <summary>与根实体一致的提交凭据。</summary>
    public string CommitKey = "";
    /// <summary>完整关联图的结构摘要，启动查回时验证子行没有缺失或被部分改写。</summary>
    public string GraphHash = "";
}
