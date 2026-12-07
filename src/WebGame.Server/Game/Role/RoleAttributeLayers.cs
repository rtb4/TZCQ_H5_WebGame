namespace WebGame.Server;

/// <summary>保存一个角色属性来源层的固定值及独立百分比来源。</summary>
public sealed class RoleAttributeLayer
{
    /// <summary>按真实属性编号累计的固定属性来源。</summary>
    public Dictionary<int, double> Fixed = [];
    /// <summary>未合并的独立万分比来源，重算时均读取全局固定基数。</summary>
    public List<KeyValuePair<int, double>> Percent = [];
    /// <summary>当前UI明确的最终属性独立乘区，基数为普通百分比结算后的面板。</summary>
    public List<KeyValuePair<int, double>> FinalPercent = [];

    /// <summary>深复制来源层，供候选角色及召唤快照使用。</summary>
    /// <returns>不共享可变集合的属性层副本。</returns>
    public RoleAttributeLayer Clone() => new()
    {
        Fixed = new(Fixed),
        Percent = [.. Percent],
        FinalPercent = [.. FinalPercent]
    };
}

/// <summary>角色基础、装备道具及临时Buff的分层属性运行时快照。</summary>
public sealed class RoleAttributeLayers
{
    /// <summary>等级、永久技能、永久消耗品、转生及转职等角色固有来源。</summary>
    public RoleAttributeLayer Base = new();
    /// <summary>永久激活装扮、穿戴装备、实例属性及其他装备道具常驻来源。</summary>
    public RoleAttributeLayer EquipmentItems = new();
    /// <summary>完整常驻结算面板，不含任何临时技能效果或通用Buff。</summary>
    public Dictionary<int, double> WithoutBuff = [];
    /// <summary>最终面板相对常驻面板的差值，仅供运行时观察。</summary>
    public Dictionary<int, double> Buff = [];

    /// <summary>深复制所有层和面板，避免角色候选与在线对象共享可变状态。</summary>
    /// <returns>完全隔离的属性分层副本。</returns>
    public RoleAttributeLayers Clone() => new()
    {
        Base = Base.Clone(),
        EquipmentItems = EquipmentItems.Clone(),
        WithoutBuff = new(WithoutBuff),
        Buff = new(Buff)
    };
}
