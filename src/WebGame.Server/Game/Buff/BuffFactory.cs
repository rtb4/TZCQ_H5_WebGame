namespace WebGame.Server;

/// <summary>通用Buff脚本只读取事实并返回贡献，不访问网络、数据库或角色状态。</summary>
public interface IBuffScript
{
    /// <summary>向本次纯计算工作区提供一条Buff的已验证贡献。</summary>
    /// <param name="buff">已验证且当前有效的Buff事实。</param>
    /// <returns>该脚本类型对应的纯贡献。</returns>
    BuffContribution Contribute(BuffInfo buff);
}

/// <summary>通用Buff脚本基类，保留类型明确的纯贡献边界。</summary>
public abstract class BuffScript : IBuffScript
{
    /// <summary>计算对应Buff类型的贡献。</summary>
    /// <param name="buff">已验证的Buff事实。</param>
    /// <returns>无副作用的贡献值。</returns>
    public abstract BuffContribution Contribute(BuffInfo buff);
}

/// <summary>显式按BuffKind构造脚本，不依赖反射或配置猜测。</summary>
public static class BuffFactory
{
    /// <summary>为已验证Buff类型创建对应的纯贡献脚本。</summary>
    /// <param name="kind">准确的通用Buff类型。</param>
    /// <returns>对应脚本；未知类型抛出配置错误。</returns>
    public static IBuffScript Create(BuffKind kind) => kind switch
    {
        BuffKind.Attribute => new AttributeBuffScript(),
        BuffKind.FullScreenPickup => new FullScreenPickupBuffScript(),
        BuffKind.DropRate => new DropRateBuffScript(),
        _ => throw new InvalidDataException("未知通用Buff类型。")
    };
}

/// <summary>通用Buff的一次纯计算结果，不持有角色或配置引用。</summary>
public sealed class BuffContribution
{
    /// <summary>固定属性贡献。</summary>
    public Dictionary<int, double> FixedAttributes { get; } = [];
    /// <summary>独立万分比属性贡献。</summary>
    public Dictionary<int, double> PercentAttributes { get; } = [];
    /// <summary>是否授予全屏拾取能力。</summary>
    public bool FullScreenPickup { get; set; }
    /// <summary>额外掉率倍率增量。</summary>
    public double DropRateBonus { get; set; }
}

