namespace WebGame.Server;

/// <summary>魂兽领域（客户端 BeastAreaCC）的出战位等级、突破等级与出战归属。</summary>
/// <remarks>
/// 原服把“是否解锁”也存成每战位的状态；本服统一把 BeastAreaWarConfig 的 26 个战位全部下发为
/// 已解锁（见 BeastAreaHelper），因此只需持久化养成进度与出战归属，不存解锁位。
/// 领域本身不建独立存档：领域是否“激活”由核心位是否穿了 coreEquipId 决定，属装备事实。
/// </remarks>
public sealed class BeastAreaStateInfo
{
    /// <summary>战位编号到领域等级（BeastAreaLvConfig 的层数），未出现过视为 0 级。</summary>
    public Dictionary<int, int> PosLv = [];

    /// <summary>战位编号到突破等级（BeastAreaBreakthroughConfig 的层数）。</summary>
    public Dictionary<int, int> PosBLv = [];

    /// <summary>战位编号到出战的魂兽领域编号，零表示空位；同一领域只能占一个战位。</summary>
    public Dictionary<int, int> PosArea = [];

    /// <summary>复制全部养成与出战事实，候选计算不影响在线对象。</summary>
    /// <returns>与在线状态隔离的领域状态。</returns>
    public BeastAreaStateInfo Clone() => new()
    {
        PosLv = new(PosLv),
        PosBLv = new(PosBLv),
        PosArea = new(PosArea)
    };

    /// <summary>拒绝越界战位、越界领域编号或负数等级。</summary>
    public void Validate()
    {
        if (PosLv is null || PosBLv is null || PosArea is null)
            throw new InvalidDataException("魂兽领域存档缺少战位字典。");
        if (PosLv.Any(pair => pair.Key is < 1 or > 26 || pair.Value is < 0 or > 1000) ||
            PosBLv.Any(pair => pair.Key is < 1 or > 26 || pair.Value is < 0 or > 1000) ||
            PosArea.Any(pair => pair.Key is < 1 or > 26 || pair.Value is < 0 or > 26) ||
            PosArea.Values.Where(id => id > 0).GroupBy(id => id).Any(group => group.Count() > 1))
            throw new InvalidDataException("魂兽领域存档不满足战位与出战约束。");
    }
}
