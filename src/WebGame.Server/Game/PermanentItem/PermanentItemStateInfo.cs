namespace WebGame.Server;

/// <summary>永久消耗品的来源事实；不保存已结算面板，不与装备、技能或临时Buff共享可变对象。</summary>
public sealed class PermanentItemStateInfo
{
    /// <summary>按真实物品编号保存成功使用次数，包含一次性激活事实。</summary>
    public Dictionary<int, int> Uses = [];

    /// <summary>随机丹每次实际抽到的属性，百分比保留各次来源边界以便独立取整。</summary>
    public List<PermanentItemRollInfo> Rolls = [];

    /// <summary>深复制来源记录和所有随机属性，候选保存失败不能污染在线角色。</summary>
    /// <returns>与原状态没有共享可变集合的副本。</returns>
    public PermanentItemStateInfo Clone() => new()
    {
        Uses = new(Uses), Rolls = Rolls.Select(value => value.Clone()).ToList()
    };

    /// <summary>读档时拒绝损坏的次数、随机来源和非有限属性，不静默修复或从最终面板反推。</summary>
    /// <exception cref="InvalidDataException">来源结构或数值不合法。</exception>
    public void Validate()
    {
        if (Uses is null || Rolls is null ||
            Uses.Any(pair => !PermanentItemHelper.IsSupportedId(pair.Key) || pair.Value <= 0))
            throw new InvalidDataException("永久道具来源存档无效。");
        Dictionary<int, int> counts = [];
        foreach (PermanentItemRollInfo? roll in Rolls)
        {
            if (roll is null || !PermanentItemHelper.IsRandomId(roll.ItemId) ||
                roll.Attributes is null || roll.Attributes.Count == 0 ||
                roll.Attributes.Any(pair => pair.Key < 2 || !double.IsFinite(pair.Value) || pair.Value < 0))
                throw new InvalidDataException("随机永久属性存档无效。");
            counts[roll.ItemId] = checked(counts.GetValueOrDefault(roll.ItemId) + 1);
        }
        if (counts.Any(pair => Uses.GetValueOrDefault(pair.Key) != pair.Value) ||
            Uses.Any(pair => PermanentItemHelper.IsRandomId(pair.Key) &&
                counts.GetValueOrDefault(pair.Key) != pair.Value))
            throw new InvalidDataException("随机永久属性记录与使用次数不一致。");
    }
}

/// <summary>一件随机永久道具在使用时确定的结果，重登与换装不得重抽。</summary>
public sealed class PermanentItemRollInfo
{
    /// <summary>生成本次随机结果的真实ItemConfig.id。</summary>
    public int ItemId;

    /// <summary>本次实际抽取的原始属性编号及值，尚未展开组合属性或计算百分比。</summary>
    public Dictionary<int, double> Attributes = [];

    /// <summary>复制一次抽取结果，防止事务候选与已发布角色共享属性字典。</summary>
    /// <returns>独立随机记录。</returns>
    public PermanentItemRollInfo Clone() => new() { ItemId = ItemId, Attributes = new(Attributes) };
}
