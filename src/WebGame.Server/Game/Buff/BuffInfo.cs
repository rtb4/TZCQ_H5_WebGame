namespace WebGame.Server;

/// <summary>通用Buff的独立业务类型，不包含既有Combat效果执行状态。</summary>
public enum BuffKind
{
    /// <summary>临时固定值与独立万分比属性贡献。</summary>
    Attribute,
    /// <summary>允许全屏拾取的能力标记。</summary>
    FullScreenPickup,
    /// <summary>额外掉落概率倍率贡献。</summary>
    DropRate
}

/// <summary>通用Buff的真实来源类别。</summary>
public enum BuffSourceKind
{
    /// <summary>已消耗或激活来源道具。</summary>
    Item,
    /// <summary>当前穿戴中的装备实例。</summary>
    Equipment,
    /// <summary>由服务端直接授予的来源。</summary>
    System
}

/// <summary>单条持久化通用Buff事实；不承载技能效果或客户端协议数据。</summary>
public sealed class BuffInfo
{
    /// <summary>同一角色内稳定且唯一的来源键。</summary>
    public string Key = "";
    /// <summary>本条Buff唯一允许的贡献类型。</summary>
    public BuffKind Kind;
    /// <summary>授予Buff的来源类别。</summary>
    public BuffSourceKind SourceKind;
    /// <summary>来源道具编号或准确装备实例UID；系统来源可为零。</summary>
    public long SourceId;
    /// <summary>授予时的UTC Unix毫秒。</summary>
    public long StartedAtUnixMilliseconds;
    /// <summary>UTC Unix毫秒到期时间；零表示无限期。</summary>
    public long ExpiresAtUnixMilliseconds;
    /// <summary>死亡时是否清除此来源。</summary>
    public bool RemoveOnDeath;
    /// <summary>切换地图时是否清除此来源。</summary>
    public bool RemoveOnMapChange;
    /// <summary>断开登录会话时是否清除此来源。</summary>
    public bool RemoveOnLogout;
    /// <summary>减益语义标记，不额外翻转属性数值的显式符号。</summary>
    public bool IsDebuff;
    /// <summary>属性编号到固定值的贡献，目标编号在二至short上限内以匹配属性同步。</summary>
    public Dictionary<int, double> FixedAttributes = [];
    /// <summary>自然增减万分比；5000增加百分之五十，-5000减少百分之五十。</summary>
    public Dictionary<int, double> PercentAttributes = [];
    /// <summary>额外掉率的倍率增量，例如0.05表示额外增加百分之五。</summary>
    public double DropRateBonus;

    /// <summary>深复制单条Buff及其所有可变集合。</summary>
    /// <returns>与本实例完全隔离的副本。</returns>
    public BuffInfo Clone() => new()
    {
        Key = Key, Kind = Kind, SourceKind = SourceKind, SourceId = SourceId,
        StartedAtUnixMilliseconds = StartedAtUnixMilliseconds,
        ExpiresAtUnixMilliseconds = ExpiresAtUnixMilliseconds,
        RemoveOnDeath = RemoveOnDeath, RemoveOnMapChange = RemoveOnMapChange,
        RemoveOnLogout = RemoveOnLogout, IsDebuff = IsDebuff,
        FixedAttributes = new(FixedAttributes), PercentAttributes = new(PercentAttributes),
        DropRateBonus = DropRateBonus
    };
}
