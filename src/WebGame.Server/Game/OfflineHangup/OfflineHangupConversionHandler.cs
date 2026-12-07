using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>在同一角色候选中执行离线回收、熔炼及领取，不读取客户端虚拟实例作为奖励。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>按照拾取顺序将配置编号请求解析为真实待领实例，调用现有经济执行器。</summary>
    /// <param name="role">独立角色候选。</param><param name="recycle">普通回收配置编号与正数数量。</param>
    /// <param name="smelt">熔炼配置编号与正数数量。</param><param name="recycled">实际回收件数。</param>
    /// <param name="smelted">实际熔炼件数。</param>
    private void OfflineConvertItems(RoleInfo role, IReadOnlyList<(int ItemId, int Count)> recycle,
        IReadOnlyList<(int ItemId, int Count)> smelt, out int recycled, out int smelted)
    {
        if (recycle.Count > 500 || smelt.Count > 500 ||
            recycle.Concat(smelt).Any(value => value.ItemId <= 0 || value.Count <= 0) ||
            recycle.Select(value => value.ItemId).Distinct().Count() != recycle.Count ||
            smelt.Select(value => value.ItemId).Distinct().Count() != smelt.Count ||
            recycle.Select(value => value.ItemId).Intersect(smelt.Select(value => value.ItemId)).Any())
            throw new GameplayException("离线转换请求存在无效数量、重复或互斥道具。");
        recycled = 0;
        smelted = 0;
        // 转换先固定真实输入UID；转换产物不允许在同一请求中变成第二轮输入。
        List<RecycleEntry> recycling = [];
        List<SmeltEntry> smelting = [];
        foreach ((int itemId, int count) in recycle)
            foreach ((ItemInfo item, int amount) in OfflineInputs(role, itemId, count, false))
            {
                if (!RecycleHelper.CanAutoRecycle(role, config, item))
                    throw new GameplayException("离线回收物品仍受任务、成长或优装保护。");
                recycling.Add(new RecycleEntry(item.Uid, 1, item.ItemId, amount));
                recycled = checked(recycled + amount);
            }
        foreach ((int itemId, int count) in smelt)
            foreach ((ItemInfo item, int amount) in OfflineInputs(role, itemId, count, true))
            {
                if (!CanSmeltOfflineItem(role, item))
                    throw new GameplayException("离线熔炼物品仍受任务或优装保护。");
                smelting.Add(new SmeltEntry(item.Uid, amount));
                smelted = checked(smelted + amount);
            }
        foreach (RecycleEntry[] batch in recycling.Chunk(50))
            RecycleHelper.Apply(role, config, 1, 0, 0, batch, offline: true);
        foreach (SmeltEntry[] batch in smelting.Chunk(50))
            SmeltHelper.Apply(role, config, 1, SmeltHelper.RecycleType, batch, offline: true);
        role.Game.OfflineHangup.RecycledCount = checked(role.Game.OfflineHangup.RecycledCount + recycled);
        role.Game.OfflineHangup.SmeltedCount = checked(role.Game.OfflineHangup.SmeltedCount + smelted);
    }

    /// <summary>解析一个配置编号的待领数量，保护原实例拾取顺序且不拆配额之外的数量。</summary>
    /// <param name="role">候选角色。</param><param name="itemId">真实配置编号。</param>
    /// <param name="count">客户端请求消费的正数数量。</param><param name="smelt">为真时按熔炼保护筛选。</param>
    /// <returns>按拾取顺序排列的真实可消费输入实例。</returns>
    private List<(ItemInfo Item, int Count)> OfflineInputs(RoleInfo role, int itemId, int count, bool smelt)
    {
        List<(ItemInfo, int)> result = [];
        int remaining = count;
        foreach (ItemInfo item in role.Game.OfflineHangup.Items.Where(value => value.ItemId == itemId))
        {
            if (smelt ? !CanSmeltOfflineItem(role, item) :
                !RecycleHelper.CanAutoRecycle(role, config, item)) continue;
            int amount = Math.Min(item.Count, remaining);
            result.Add((item, amount));
            remaining -= amount;
            if (remaining == 0) return result;
        }
        throw new GameplayException("离线待领物品数量不足。");
    }

    /// <summary>机器人按现有特权和逐项选择执行自动转换，仅消费自己的待领区。</summary>
    /// <param name="role">实际秒回调的候选角色。</param><returns>至少执行一次真实转换时为真。</returns>
    private bool AutoConvertOfflineItems(RoleInfo role)
    {
        bool recycle = EffectiveAutoRecycle(role) == 1;
        bool smelt = role.Game.Counters.GetValueOrDefault(SmeltHelper.AutoKey) == 1 &&
            PrivilegeHelper.SpecialAttributes(role, config).GetValueOrDefault(4) >= 1;
        if (!recycle && !smelt) return false;
        bool changed = false;
        // 单秒至多检查现有200格；每件先试算，保护或未开放物品留在待领区。
        foreach (long uid in role.Game.OfflineHangup.Items.Select(item => item.Uid).ToArray())
        {
            ItemInfo? item = role.Game.OfflineHangup.Items.FirstOrDefault(value => value.Uid == uid);
            if (item is null || RecycleHelper.IsProtected(role, config, item)) continue;
            Action<RoleInfo>? convert = null;
            int count = item.Count;
            if (recycle && RecycleHelper.IsSelected(role, config, item.ItemId) &&
                RecycleHelper.CanAutoRecycle(role, config, item))
            {
                convert = candidate =>
                {
                    RecycleHelper.Apply(candidate, config, 1, 0, 0,
                        [new RecycleEntry(item.Uid, 1, item.ItemId, count)], offline: true);
                    candidate.Game.OfflineHangup.RecycledCount =
                        checked(candidate.Game.OfflineHangup.RecycledCount + count);
                };
            }
            else if (smelt && CanSmeltOfflineItem(role, item) && OfflineSmeltSelected(role, item.ItemId))
            {
                convert = candidate =>
                {
                    SmeltHelper.Apply(candidate, config, 1, SmeltHelper.RecycleType,
                        [new SmeltEntry(item.Uid, count)], offline: true);
                    candidate.Game.OfflineHangup.SmeltedCount =
                        checked(candidate.Game.OfflineHangup.SmeltedCount + count);
                };
            }
            if (convert is null) continue;
            // 单件先在隔离副本试算，避免奖励容量失败后留下部分扣物并阻塞其他候选。
            try { convert(role.Clone()); }
            catch (GameplayException) { continue; }
            convert(role);
            changed = true;
        }
        return changed;
    }

    /// <summary>离线熔炼继续保留任务、优装和物品成长条件未满足的实例。</summary>
    /// <param name="role">真实角色和待领事实。</param><param name="item">待领实例。</param>
    /// <returns>全部保护条件允许转换时为真，类别硬条件由现有熔炼执行器最终复验。</returns>
    private bool CanSmeltOfflineItem(RoleInfo role, ItemInfo item)
    {
        if (RecycleHelper.IsProtected(role, config, item)) return false;
        JsonElement definition = BagHelper.ItemConfig(config, item.ItemId);
        return !definition.TryGetProperty("recycleCond", out JsonElement conditions) ||
            GameplayConditionHelper.Satisfied(role, config, conditions);
    }

    /// <summary>读取现有熔炼一基偏好，不因机器人登录创造额外勾选。</summary>
    /// <param name="role">角色持久化设置。</param><param name="itemId">真实道具编号。</param>
    /// <returns>存在已选择且条件满足的熔炼类别时为真。</returns>
    private bool OfflineSmeltSelected(RoleInfo role, int itemId)
    {
        foreach (JsonProperty group in config.Table("PetSwallowConfig").EnumerateObject())
        {
            JsonElement row = group.Value;
            JsonElement items = row.GetProperty("itemList");
            for (int index = 0; index < items.GetArrayLength(); index++)
                if (items[index].GetInt32() == itemId &&
                    role.Game.Counters.GetValueOrDefault(SmeltHelper.ChoicePrefix + group.Name + ":" +
                        (index + 1).ToString(CultureInfo.InvariantCulture)) == 1)
                    return !row.TryGetProperty("cond", out JsonElement conditions) ||
                        GameplayConditionHelper.Satisfied(role, config, conditions);
        }
        return false;
    }
}
