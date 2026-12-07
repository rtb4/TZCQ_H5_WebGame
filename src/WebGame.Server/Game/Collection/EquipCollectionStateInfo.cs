namespace WebGame.Server;

/// <summary>装备图鉴以历史获得物品编号为事实，丢弃和穿脱不会撤销收集。</summary>
public sealed class EquipCollectionStateInfo
{
    /// <summary>本功能接通后实际进入背包的图鉴装备编号，不扫描历史存档补齐。</summary>
    public HashSet<int> AcquiredItems = [];
    /// <summary>已经领取奖励的套装编号。</summary>
    public HashSet<int> ClaimedSuits = [];
    /// <summary>已经领取奖励的大陆编号。</summary>
    public HashSet<int> ClaimedMaps = [];

    /// <summary>复制全部收集与领取集合。</summary>
    /// <returns>独立的图鉴快照。</returns>
    public EquipCollectionStateInfo Clone() => new()
    {
        AcquiredItems = [.. AcquiredItems], ClaimedSuits = [.. ClaimedSuits],
        ClaimedMaps = [.. ClaimedMaps]
    };

    /// <summary>校验存档中的集合及正数编号。</summary>
    /// <exception cref="InvalidDataException">集合缺失或编号非法。</exception>
    public void Validate()
    {
        if (AcquiredItems is null || ClaimedSuits is null || ClaimedMaps is null ||
            AcquiredItems.Any(id => id <= 0) || ClaimedSuits.Any(id => id <= 0) ||
            ClaimedMaps.Any(id => id <= 0))
            throw new InvalidDataException("角色装备图鉴事实无效。");
    }
}
