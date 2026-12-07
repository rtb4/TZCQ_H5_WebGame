namespace WebGame.Server;

/// <summary>客户端挂机AI读取的个人方案事实；所有执行动作仍由客户端计时器驱动。</summary>
public sealed class AutoPlayStateInfo
{
    /// <summary>已配置地图方案；键为客户端一基大陆组号，值按客户端次序保存。</summary>
    public List<AutoPlayMapInfo> Maps = [];

    /// <summary>客户端选怪目标，0为全部、1为首领、2为精英。</summary>
    public int TargetType;

    /// <summary>客户端挂机状态编号1..9的持久化整数值。</summary>
    public Dictionary<int, int> Values = [];

    /// <summary>大陆组号到客户端玩法索引及启用值的列表。</summary>
    public Dictionary<int, List<int>> AutoPlayMaps = [];

    /// <summary>索引1..7的定时功能设置。</summary>
    public Dictionary<int, AutoPlaySettingInfo> Settings = [];

    /// <summary>原生离线挂机地图列表；不代表已经产生收益。</summary>
    public List<int> OfflineMaps = [];
    /// <summary>主线挂机开关。</summary>
    public int MainTask;
    /// <summary>首次挂机引导按钮已经点击。</summary>
    public int FirstClick;
    /// <summary>离线挂机自动换图的秒数。</summary>
    public int OfflineChangeTime;

    /// <summary>构建没有可变引用共享的角色候选副本。</summary>
    /// <returns>深拷贝状态。</returns>
    public AutoPlayStateInfo Clone() => new()
    {
        Maps = Maps.Select(value => value.Clone()).ToList(),
        TargetType = TargetType,
        Values = new Dictionary<int, int>(Values),
        AutoPlayMaps = AutoPlayMaps.ToDictionary(pair => pair.Key, pair => new List<int>(pair.Value)),
        Settings = Settings.ToDictionary(pair => pair.Key, pair => pair.Value.Clone()),
        OfflineMaps = new List<int>(OfflineMaps), MainTask = MainTask,
        FirstClick = FirstClick, OfflineChangeTime = OfflineChangeTime
    };
}

/// <summary>一个客户端挂机地图选择项目。</summary>
public sealed class AutoPlayMapInfo
{
    /// <summary>大陆组号，从1开始。</summary>
    public int CaseIndex;
    /// <summary>大陆内地图次序，从1开始。</summary>
    public int MapIndex;
    /// <summary>客户端地图定义序号。</summary>
    public int Index;
    /// <summary>真实场景编号。</summary>
    public int SceneId;
    /// <summary>真实副本编号。</summary>
    public int InstanceId;
    /// <summary>是否首领地图。</summary>
    public int IsLeadBoss;
    /// <summary>使用高度等级地图。</summary>
    public int HeightLevelMap;
    /// <summary>客户端最近离图时间的原生int32字段，仅用于界面冷却展示，不授予服务端传送资格。</summary>
    public int LeaveMapTime;

    /// <summary>复制不可变整数事实。</summary>
    /// <returns>独立对象。</returns>
    public AutoPlayMapInfo Clone() => (AutoPlayMapInfo)MemberwiseClone();
}

/// <summary>挂机单个定时功能开关与值。</summary>
public sealed class AutoPlaySettingInfo
{
    /// <summary>是否启用。</summary>
    public int Use;
    /// <summary>数值设置。</summary>
    public int Value;
    /// <summary>分段时间文本值。</summary>
    public List<string> ValueStrings = [];

    /// <summary>深复制文本列表。</summary>
    /// <returns>独立对象。</returns>
    public AutoPlaySettingInfo Clone() => new()
    {
        Use = Use, Value = Value, ValueStrings = new List<string>(ValueStrings)
    };
}
