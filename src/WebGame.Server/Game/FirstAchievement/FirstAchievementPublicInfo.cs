namespace WebGame.Server;

/// <summary>首杀首获的全服归属及跨角色提交预留，由实体工具保存关联子表。</summary>
public sealed class FirstAchievementPublicInfo : PublicStateInfo
{
    /// <summary>已经确认角色行提交的唯一目标赢家。</summary>
    public ListSafe<FirstAchievementWinnerInfo> Winners = [];
    /// <summary>角色保存前已经持久化、启动时须先恢复的操作。</summary>
    public ListSafe<FirstAchievementPendingInfo> Pending = [];
}

/// <summary>单个全服首位目标的结构化归属事实。</summary>
public sealed class FirstAchievementWinnerInfo
{
    /// <summary>关联表主键，每次新图保存均重新分配。</summary>
    public int Id;
    /// <summary>首位活动号，仅75或77具有全服归属目录。</summary>
    public int ActivityId;
    /// <summary>装备或怪物的配置目标编号。</summary>
    public int ObjectId;
    /// <summary>客户端首杀1或首获2类型。</summary>
    public int Type;
    /// <summary>客户端目标所属系统分类。</summary>
    public int System;
    /// <summary>唯一赢家的角色编号。</summary>
    public long ActorId;
    /// <summary>取得首位时的角色名。</summary>
    public string Name = "";
    /// <summary>该赢家对应奖励的已提交领取事实。</summary>
    public bool Claimed;
}

/// <summary>同次角色保存涉及的全部首位变化及准确恢复凭据。</summary>
public sealed class FirstAchievementPendingInfo
{
    /// <summary>关联表主键。</summary>
    public int Id;
    /// <summary>必须与角色行同次保存的稳定操作标识。</summary>
    public string OperationKey = "";
    /// <summary>启动恢复时读取的准确角色编号。</summary>
    public long ActorId;
    /// <summary>本操作拟发布的归属或领取状态，不覆盖其他目标。</summary>
    public ListSafe<FirstAchievementWinnerInfo> Changes = [];
}
