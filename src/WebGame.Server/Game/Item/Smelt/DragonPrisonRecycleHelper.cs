using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>镇狱神躯经验转化：盘古装备按ItemRecycleConf第六档折算为七十二号镇狱经验。</summary>
internal static class DragonPrisonRecycleHelper
{
    internal const int RecycleType = 6;
    internal const int ExperienceId = 72;

    /// <summary>在独立角色候选内核对装备归属、折算配置与保护档位，扣除装备并发放镇狱经验。</summary>
    /// <param name="role">尚未提交的角色候选。</param><param name="config">固定客户端配置。</param>
    /// <param name="bag">主背包一或已激活乾坤袋八。</param>
    /// <param name="requests">不超过五十个唯一实例及本次转换数量。</param>
    /// <returns>已发放的镇狱经验，供保存成功后回执。</returns>
    internal static RewardInfo[] Apply(RoleInfo role, GameConfig config, int bag,
        IReadOnlyList<SmeltEntry> requests)
    {
        if (bag is not (1 or 8))
            throw new GameplayException("该容器或炼化类型尚未开放，物品已保留。");
        if (bag == 8 && BagHelper.Capacity(role, config, bag) <= 0)
            throw new GameplayException("乾坤袋尚未激活。");
        JsonElement groups = config.Entry("ItemRecycleSetConfig", RecycleType);
        JsonElement rules = config.Entry("ItemRecycleConf", RecycleType);
        HashSet<long> seen = [];
        List<(ItemInfo Item, int Count)> consumed = [];
        long total = 0;
        foreach (SmeltEntry request in requests)
        {
            if (request.Uid <= 0 || request.Uid > BagHelper.MaximumExactInteger || !seen.Add(request.Uid))
                throw new GameplayException("转化物品编号无效或重复，物品已保留。");
            ItemInfo? item = role.Game.Items.FirstOrDefault(value => value.Uid == request.Uid &&
                value.BagType == bag && value.EquipSlot < 0);
            if (item is null || request.Count <= 0 || request.Count > item.Count)
                throw new GameplayException("转化物品不存在或数量不足。");
            // 只有第六档目录登记的盘古装备才能炼化，其它物品一律保留。
            if (!groups.TryGetProperty(item.ItemId.ToString(CultureInfo.InvariantCulture), out _))
                throw new GameplayException("该装备不能转化为镇狱经验，物品已保留。");
            if (!rules.TryGetProperty(item.ItemId.ToString(CultureInfo.InvariantCulture), out JsonElement rule) ||
                !rule.TryGetProperty("awards", out JsonElement awards) || awards.ValueKind != JsonValueKind.Array)
                throw new GameplayException("转化经验配置缺失，物品已保留。");
            long experience = 0;
            foreach (JsonElement award in awards.EnumerateArray())
                if (TaskConfigCache.Int(award, "type") == 0 && TaskConfigCache.Int(award, "id") == ExperienceId)
                    experience += TaskConfigCache.Int(award, "count");
            if (experience <= 0)
                throw new GameplayException("转化经验配置缺失，物品已保留。");
            total = checked(total + experience * request.Count);
            consumed.Add((item, request.Count));
        }
        if (total <= 0 || total > int.MaxValue)
            throw new GameplayException("转化经验超出客户端范围，物品已保留。");
        // 输入全部通过后再扣装备，材料无法落入时由统一提交链丢弃整个候选。
        foreach ((ItemInfo item, int count) in consumed)
            BagHelper.Remove(role, item.Uid, count);
        RewardInfo[] rewards = [new RewardInfo(0, ExperienceId, total)];
        RewardHelper.Apply(role, config, rewards);
        return rewards;
    }
}
