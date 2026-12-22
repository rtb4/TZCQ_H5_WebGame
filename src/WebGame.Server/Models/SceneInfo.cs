using System.Text.Json;

namespace WebGame.Server;

/// <summary>只读地图与原始区域配置，静态 NPC 由客户端创建。</summary>
public sealed class SceneInfo
{
    /// <summary>按地图文件共享的只读列优先网格数据，最低位为通行标记，不得修改。</summary>
    private readonly byte[] nodes;
    /// <summary>场景编号，与副本编号共同定位当前地图配置。</summary>
    public int SceneId { get; }
    /// <summary>副本编号，与场景编号共同隔离场景实体及战斗状态。</summary>
    public int InstanceId { get; }
    /// <summary>客户端配置中的副本类型，用于入图协议及入口规则判断。</summary>
    public int InstanceType { get; }
    /// <summary>地图资源文件名，例如map20018，不是场景显示名称。</summary>
    public string MapName { get; }
    /// <summary>地图网格列数，横坐标有效范围为0至Columns减1。</summary>
    public int Columns { get; }
    /// <summary>地图网格行数，纵坐标有效范围为0至Rows减1。</summary>
    public int Rows { get; }
    /// <summary>地图文件定义的单格宽度，供客户端坐标换算使用。</summary>
    public int CellWidth { get; }
    /// <summary>地图文件定义的单格高度，供客户端坐标换算使用。</summary>
    public int CellHeight { get; }
    /// <summary>原始born0默认入口的网格横坐标，仅在HasDefaultBorn为真时有效。</summary>
    public int BornX { get; }
    /// <summary>原始born0默认入口的网格纵坐标，仅在HasDefaultBorn为真时有效。</summary>
    public int BornY { get; }
    /// <summary>原始born0是否存在且可通行，缺失时不伪造默认入口。</summary>
    public bool HasDefaultBorn { get; }
    /// <summary>网格至少存在一个可通行格；无born0的普通地图据此开放中心连通区随机入口。</summary>
    public bool HasWalkableCell { get; init; }
    /// <summary>原始场景配置，保留进入条件组及前置场景等信息。</summary>
    public JsonElement Definition { get; }
    /// <summary>原始副本配置，保留公开性及专属玩法类型等信息。</summary>
    public JsonElement InstanceDefinition { get; }
    /// <summary>客户端区域配置，包含静态NPC及传送区域等定义。</summary>
    public JsonElement Area { get; }
    /// <summary>从统一刷新清单加载的怪物刷新配置，不是运行中的怪物实例集合。</summary>
    public List<MonsterSpawn> Spawns { get; } = [];

    /// <summary>保存启动时校验通过的场景数据。</summary>
    /// <param name="sceneId">场景号。</param><param name="instanceId">副本号。</param>
    /// <param name="instanceType">客户端副本类型。</param><param name="mapName">地图文件名。</param>
    /// <param name="columns">列数。</param><param name="rows">行数。</param>
    /// <param name="cellWidth">格宽。</param><param name="cellHeight">格高。</param>
    /// <param name="bornX">出生横坐标。</param><param name="bornY">出生纵坐标。</param>
    /// <param name="nodes">按地图文件共享的只读列优先阻挡，不得修改。</param>
    /// <param name="hasDefaultBorn">原始 born0 存在且可通行；缺失时不伪造坐标。</param>
    /// <param name="area">客户端区域配置。</param>
    /// <param name="definition">包含原始条件组和前置场景的场景配置。</param>
    /// <param name="instanceDefinition">包含公开性和专属类型的副本配置。</param>
    public SceneInfo(int sceneId, int instanceId, int instanceType, string mapName, int columns, int rows,
        int cellWidth, int cellHeight, int bornX, int bornY, byte[] nodes, bool hasDefaultBorn,
        JsonElement area, JsonElement definition, JsonElement instanceDefinition)
    {
        SceneId = sceneId; InstanceId = instanceId; InstanceType = instanceType; MapName = mapName;
        Columns = columns; Rows = rows; CellWidth = cellWidth; CellHeight = cellHeight;
        BornX = bornX; BornY = bornY; this.nodes = nodes; HasDefaultBorn = hasDefaultBorn; Area = area;
        Definition = definition; InstanceDefinition = instanceDefinition;
    }

    /// <summary>按列优先索引判断边界与最低通行位。</summary>
    /// <param name="x">横坐标。</param><param name="y">纵坐标。</param><returns>合法通行格。</returns>
    public bool IsWalkable(int x, int y) =>
        x >= 0 && y >= 0 && x < Columns && y < Rows && (nodes[x * Rows + y] & 1) != 0;
}

/// <summary>具有明确来源的刷新位置；观测布置和原始刷新配置分别标识。</summary>
/// <param name="MonsterId">原始怪物模板号。</param><param name="X">横坐标。</param>
/// <param name="Y">纵坐标。</param><param name="SourceLine">主会话 S0/4 行号。</param>
public sealed record MonsterSpawn(int MonsterId, int X, int Y, int SourceLine)
{
    public string Key { get; init; } = "";
    public string Source { get; init; } = "";
    public string SourceKind { get; init; } = "";
    public int Count { get; init; } = 1;
    public int RespawnSeconds { get; init; } = 15;
    /// <summary>按 UTC+8 整点复活的时刻表（如神龙禁地 11/18 点）；非空时优先于 RespawnSeconds。</summary>
    public int[] RespawnClockHours { get; init; } = [];
    /// <summary>据点类刷新点：原地不动，不游走也不追人，客户端要靠固定坐标判定占领。</summary>
    public bool Stationary { get; init; }
}

/// <summary>有意独立于原服配置的本地最小战斗规则。</summary>
public sealed class CombatRules
{
    public int MonsterAttackIntervalMs { get; set; } = 1500;
    public double DefenseFactor { get; set; } = 0.5;
    public int MinimumDamage { get; set; } = 1;
    public int DropLifetimeSeconds { get; set; } = 120;
    public int DropProtectionSeconds { get; set; } = 60;
    public int PickDistance { get; set; } = 2;
    public int ReviveWaitSeconds { get; set; } = 3;
    /// <summary>瑶池仙境/圣境神女BOSS的本地生命百分比；原版模板60亿+血在本地服要打十几分钟。</summary>
    public int YaochiBossHpPercent { get; set; } = 10;

    /// <summary>拒绝破坏循环或无限制拾取的本地规则。</summary>
    /// <exception cref="InvalidDataException">任一参数超出明确边界。</exception>
    public void Validate()
    {
        if (MonsterAttackIntervalMs is < 500 or > 10000 ||
            !double.IsFinite(DefenseFactor) || DefenseFactor is < 0 or > 1 ||
            MinimumDamage is < 1 or > 100000 || DropLifetimeSeconds is < 1 or > 3600 ||
            DropProtectionSeconds < 0 || DropProtectionSeconds > DropLifetimeSeconds ||
            PickDistance is < 0 or > 5 || ReviveWaitSeconds is < 0 or > 60 ||
            YaochiBossHpPercent is < 1 or > 100)
            throw new InvalidDataException("本地战斗规则超出允许范围。");
    }
}
