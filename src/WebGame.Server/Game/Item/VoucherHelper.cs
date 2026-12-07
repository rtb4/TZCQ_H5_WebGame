namespace WebGame.Server;

/// <summary>黄金直购共用的三币选择及扣除规则，只消费主背包和乾坤袋。</summary>
internal static class VoucherHelper
{
    /// <summary>按客户端显示顺序提供只读抵扣币种，禁止混币凑款。</summary>
    internal static IReadOnlyList<int> ItemIds { get; } = Array.AsReadOnly(new[] { 270092, 270085, 270086 });

    /// <summary>判断物品是否是允许抵扣的绑定黄金、黄金或如意宝钱。</summary>
    /// <param name="itemId">真实物品配置编号。</param><returns>属于三种抵扣道具时为true。</returns>
    internal static bool IsVoucher(int itemId) => ItemIds.Contains(itemId);

    /// <summary>读取可消费容器中的单种抵扣道具数量，仓库和离线待领区不参与。</summary>
    /// <param name="role">权威角色或独立候选。</param><param name="itemId">允许抵扣的配置编号。</param>
    /// <returns>可用数量；非抵扣道具返回零。</returns>
    internal static long Count(RoleInfo role, int itemId) => IsVoucher(itemId)
        ? role.Game.Items.Where(item => item.ItemId == itemId && item.EquipSlot < 0 &&
            item.BagType is 1 or 8).Sum(item => (long)item.Count) : 0;

    /// <summary>选择按优先级第一种足额道具，三种道具均不足时给出统一提示。</summary>
    /// <param name="role">含当前余额的角色快照。</param><param name="amount">整笔购买所需正整数元数。</param>
    /// <returns>唯一实际扣除的物品编号。</returns>
    internal static int Select(RoleInfo role, long amount)
    {
        if (amount <= 0 || amount > int.MaxValue)
            throw new GameplayException("抵扣金额无效。");
        foreach (int itemId in ItemIds)
            if (Count(role, itemId) >= amount)
                return itemId;
        throw new GameplayException("可用于抵扣的黄金数量不足");
    }

    /// <summary>先核对币种和余额再在候选内扣除，保存及通知由调用方统一完成。</summary>
    /// <param name="role">失败时整体丢弃的独立候选。</param><param name="config">固定物品配置。</param>
    /// <param name="itemId">确认窗口选择的抵扣道具。</param><param name="amount">整笔正整数元数。</param>
    internal static void Consume(RoleInfo role, GameConfig config, int itemId, long amount)
    {
        if (!IsVoucher(itemId) || amount <= 0 || amount > int.MaxValue)
            throw new GameplayException("抵扣道具或金额无效。");
        _ = BagHelper.ItemConfig(config, itemId);
        // 扣费只发生于提交候选，不能在检查或打开确认窗口时提前扣除。
        if (Count(role, itemId) < amount)
            throw new GameplayException("可用于抵扣的黄金数量不足");
        BagHelper.RemoveById(role, itemId, (int)amount);
    }
}
