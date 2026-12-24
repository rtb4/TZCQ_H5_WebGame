namespace WebGame.Server;

/// <summary>948 魂兽领域角色级事实（r221；r222 增加幻化领域/领域技能选择）：已解锁战位与展示状态；未解锁战位不写入。</summary>
public sealed class BeastAreaStateInfo
{
    /// <summary>已解锁战位：pos（1..26）-> 状态（lv/bLv/areaId）。</summary>
    public Dictionary<int, BeastAreaWarPosInfo> WarPos = [];

    /// <summary>r222 C55/6 幻化领域编号（EnProp.beastArea=190）；0 表示未手动选择，按客户端默认规则推最高品质全套领域。</summary>
    public int DisplayArea;

    /// <summary>r222 C55/6 当前领域技能编号（EnProp.areaSkill=191）；随幻化领域/突破等级读取 BeastAreaAttrConfig。</summary>
    public int DisplaySkill;

    /// <summary>复制全部战位与展示状态，避免候选与在线对象共享可变集合。</summary>
    /// <returns>独立状态副本。</returns>
    public BeastAreaStateInfo Clone() => new()
    {
        WarPos = WarPos.ToDictionary(pair => pair.Key, pair => pair.Value.Clone()),
        DisplayArea = DisplayArea,
        DisplaySkill = DisplaySkill
    };
}

/// <summary>魂兽领域单个战位的服务端事实，对应 beastAreaWarPosProto{pos,lv,bLv,id}。</summary>
public sealed class BeastAreaWarPosInfo
{
    /// <summary>战位编号 1..26。</summary>
    public int Pos;
    /// <summary>战位等级（r222 C55/2 升级，BeastAreaLvConfig[warPos][lv] 0..1000）。</summary>
    public int Lv;
    /// <summary>战位突破等级（r222 C55/3 突破，BeastAreaBreakthroughConfig[warPos][bLv] 0..50）。</summary>
    public int BLv;
    /// <summary>上阵领域编号（r222 C55/5 上阵）；0 表示未上阵。</summary>
    public int AreaId;

    /// <summary>复制战位状态。</summary>
    /// <returns>独立战位副本。</returns>
    public BeastAreaWarPosInfo Clone() => (BeastAreaWarPosInfo)MemberwiseClone();
}
