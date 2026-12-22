namespace WebGame.Server;

/// <summary>行会仓库里的一格：同一物品编号合并成一条，数量累加。</summary>
public sealed class GuildDepotItem
{
    /// <summary>仓库实例编号，写成 double 与客户端 handle 对齐。</summary>
    public long Handle;

    /// <summary>物品编号。</summary>
    public int ItemId;

    /// <summary>当前数量。</summary>
    public int Count;

    /// <summary>最近一次放入的时刻，Unix 秒。</summary>
    public long Time;
}

/// <summary>行会仓库操作记录；OptType 0 取出、1 存放、2 销毁，与客户端语言表一致。</summary>
public sealed class GuildDepotLog
{
    /// <summary>操作类型。</summary>
    public int OptType;

    /// <summary>物品编号；销毁记录按客户端规则把编号放在这一项。</summary>
    public int ItemId;

    /// <summary>操作时刻，Unix 秒。</summary>
    public long Time;

    /// <summary>操作人角色名。</summary>
    public string Name = "";

    /// <summary>涉及数量；销毁记录按客户端规则显示在这里。</summary>
    public int Count;
}

/// <summary>行会红包：一条大表记录，成员逐个抢，记录里保存每人抢到的数额。</summary>
public sealed class GuildRedBag
{
    /// <summary>红包编号，行会内唯一。</summary>
    public int Id;

    /// <summary>发放者角色编号。</summary>
    public long BelongId;

    /// <summary>发放者名称。</summary>
    public string Name = "";

    /// <summary>发放者职业、性别与副职业，客户端头像要用。</summary>
    public int Job;

    /// <summary>发放者性别。</summary>
    public int Sex;

    /// <summary>发放者副职业。</summary>
    public int SubJob;

    /// <summary>来源行会任务档位，对应 GuildTaskConfig。</summary>
    public int TaskId;

    /// <summary>总份数。</summary>
    public int TotalNum;

    /// <summary>剩余份数。</summary>
    public int RemainNum;

    /// <summary>过期时刻，Unix 秒。</summary>
    public int EndTime;

    /// <summary>总金额（元宝）。</summary>
    public int TotalMoney;

    /// <summary>已抢记录，按抢到顺序保存。</summary>
    public List<GuildRedBagRecord> Records = [];
}

/// <summary>红包领取记录，客户端按角色编号判断本人是否已抢。</summary>
public sealed class GuildRedBagRecord
{
    /// <summary>领取角色编号。</summary>
    public long RoleId;

    /// <summary>领取角色名。</summary>
    public string Name = "";

    /// <summary>本次领到的金额。</summary>
    public int Count;
}
