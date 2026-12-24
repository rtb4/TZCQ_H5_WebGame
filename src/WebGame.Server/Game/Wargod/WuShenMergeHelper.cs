using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 武神装备“专属打造/一键打造”的合并规则。
/// 客户端 WuShenSys.sendSummonMerge 走 Protobuf 26/20：{index 配方号, optionIds 材料物品号, isInUse 源装备是否穿戴中, isBatch 是否一键}。
/// 配方 SummonEquipMergeConfig[index]：itemId 源装备、costs 固定消耗、optionalCosts 垫材（cnt 件、ids 允许编号）、target 按权重产出。
/// 服务端此前没有 26/20，实机表现为点“打造”毫无反应。
/// </summary>
internal static class WuShenMergeHelper
{
    /// <summary>武神装备专属容器，与客户端 BagType.WuShen 一致。</summary>
    internal const int WuShenBag = 17;

    /// <summary>一次打造的副作用，供调用方决定是否补发装备面板。</summary>
    /// <param name="EquipChanged">源装备原本穿戴、结果已顶替到同一槽位时为真。</param>
    internal readonly record struct MergeOutcome(bool EquipChanged);

    /// <summary>执行一次打造：扣成本与垫材、消耗源装备，并按权重产出新装备。</summary>
    /// <param name="role">事务内独立角色候选。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="index">SummonEquipMergeConfig 配方号。</param>
    /// <param name="optionIds">客户端选中的垫材物品号，按客户端规则必须恰好填满 optionalCosts.cnt。</param>
    /// <param name="inUse">源装备是否为当前穿戴实例。</param>
    /// <returns>是否需要补发装备面板。</returns>
    /// <exception cref="GameplayException">配方、源装备、垫材或货币不满足时抛错，调用方事务整体丢弃。</exception>
    internal static MergeOutcome Merge(RoleInfo role, GameConfig config, int index,
        IReadOnlyList<int> optionIds, bool inUse)
    {
        JsonElement table = config.Table("SummonEquipMergeConfig");
        if (!table.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement recipe))
            throw new GameplayException("该打造配方不存在。");
        int sourceId = recipe.GetProperty("itemId").GetInt32();
        RewardInfo[] costs = ReadRewards(recipe.GetProperty("costs"));
        // 源装备：穿戴中的按槽位取，背包里的只认容器17，与客户端 getBagList 的口径一致。
        ItemInfo? source = inUse
            ? role.Game.Items.FirstOrDefault(item => item.EquipSlot >= 0 && item.ItemId == sourceId)
            : role.Game.Items.FirstOrDefault(item =>
                item.EquipSlot < 0 && item.BagType == WuShenBag && item.ItemId == sourceId);
        if (source is null)
            throw new GameplayException(inUse ? "该武神装备已不在穿戴状态。" : "武神专属背包里没有可打造的这件装备。");
        int equipSlot = source.EquipSlot;
        // 垫材：客户端强制填满 optionalCosts.cnt，编号必须命中允许清单，且不能拿源装备自己顶替。
        List<int> allowed = [];
        int required = 0;
        if (recipe.TryGetProperty("optionalCosts", out JsonElement optional) && optional.ValueKind == JsonValueKind.Object)
        {
            required = optional.TryGetProperty("cnt", out JsonElement count) ? count.GetInt32() : 0;
            if (optional.TryGetProperty("ids", out JsonElement ids) && ids.ValueKind == JsonValueKind.Array)
                allowed.AddRange(ids.EnumerateArray().Select(value => value.GetInt32()));
        }
        List<ItemInfo> materials = [];
        if (required > 0)
        {
            if (optionIds.Count != required)
                throw new GameplayException("请先放入合适的打造材料。");
            foreach (int optionId in optionIds)
            {
                if (!allowed.Contains(optionId))
                    throw new GameplayException("打造材料与配方不符。");
                ItemInfo? material = role.Game.Items.FirstOrDefault(item =>
                    item != source && item.EquipSlot < 0 && item.BagType == WuShenBag &&
                    item.ItemId == optionId && !materials.Contains(item));
                if (material is null)
                    throw new GameplayException("打造材料数量不足。");
                materials.Add(material);
            }
        }
        // 先验证全部成本再落盘，避免半次扣费留在候选快照里。
        RewardHelper.Consume(role, config, costs);
        foreach (ItemInfo material in materials)
            BagHelper.Remove(role, material.Uid, 1);
        HashSet<long> before = role.Game.Items.Select(item => item.Uid).ToHashSet();
        if (inUse)
            role.Game.Items.Remove(source);
        else
            BagHelper.Remove(role, source.Uid, 1);
        // 产出按 target.weight 归一抽取，面板上的百分比就是这份权重。
        JsonElement targets = recipe.GetProperty("target");
        int total = 0;
        foreach (JsonElement target in targets.EnumerateArray())
            total += Math.Max(0, target.TryGetProperty("weight", out JsonElement weight) ? weight.GetInt32() : 0);
        int roll = total > 0 ? Random.Shared.Next(total) : 0;
        JsonElement chosen = targets[0];
        int accumulate = 0;
        foreach (JsonElement target in targets.EnumerateArray())
        {
            accumulate += Math.Max(0, target.TryGetProperty("weight", out JsonElement weight) ? weight.GetInt32() : 0);
            if (roll < accumulate)
            {
                chosen = target;
                break;
            }
        }
        foreach (RewardInfo award in ReadRewards(chosen.GetProperty("awards")))
            RewardHelper.Apply(role, config, [award], WuShenBag);
        // 穿戴中的源装备被消耗后，产出直接顶替原槽位，避免玩家还要手动重穿。
        bool equipChanged = false;
        if (inUse && equipSlot >= 0)
        {
            ItemInfo? equip = role.Game.Items.FirstOrDefault(item =>
                item.EquipSlot < 0 && item.BagType == WuShenBag && !before.Contains(item.Uid));
            if (equip is not null)
            {
                equip.EquipSlot = equipSlot;
                equip.Index = -1;
                equipChanged = true;
            }
        }
        return new MergeOutcome(equipChanged);
    }

    /// <summary>把配置里的 {type,id,count} 列表读成奖励结构。</summary>
    /// <param name="array">奖励数组。</param><returns>独立奖励列表。</returns>
    private static RewardInfo[] ReadRewards(JsonElement array)
    {
        if (array.ValueKind != JsonValueKind.Array)
            return [];
        List<RewardInfo> rewards = [];
        foreach (JsonElement entry in array.EnumerateArray())
            rewards.Add(new RewardInfo(
                entry.TryGetProperty("type", out JsonElement type) ? type.GetInt32() : 1,
                entry.GetProperty("id").GetInt32(),
                entry.TryGetProperty("count", out JsonElement count) ? count.GetInt32() : 1));
        return [.. rewards];
    }
}
