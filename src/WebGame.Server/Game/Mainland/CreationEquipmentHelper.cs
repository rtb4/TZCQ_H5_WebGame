using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>创灭神装打造和部位打造值；星级归物品，阶数、品质与打造值归角色部位。</summary>
internal static class CreationEquipmentHelper
{
    /// <summary>读取已保存部位打造值，换装不会丢失同部位的剩余经验。</summary>
    /// <param name="role">角色事实。</param><param name="position">真实神装部位。</param>
    /// <returns>非负打造值，异常存档由统一验证拒绝。</returns>
    internal static int Experience(RoleInfo role, int position) =>
        role.Game.Counters.GetValueOrDefault($"create-destroy-equip:exp:{position}");

    /// <summary>验证神装星级和打造值的持久事实，不把损坏数据清零后重新发放。</summary>
    /// <param name="role">已恢复或准备保存的角色。</param><param name="config">固定配置。</param>
    internal static void Validate(RoleInfo role, GameConfig config)
    {
        foreach (ItemInfo item in role.Game.Items)
            _ = StarMultiplier(config, item);
        const string prefix = "create-destroy-equip:exp:";
        foreach ((string key, int value) in role.Game.Counters.Where(pair =>
                     pair.Key.StartsWith(prefix, StringComparison.Ordinal)))
            if (!int.TryParse(key.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture,
                    out int position) || value < 0 ||
                !config.Table("DualWorldEquipPosConfig").TryGetProperty(
                    position.ToString(CultureInfo.InvariantCulture), out _))
                throw new InvalidDataException("创灭神装打造值事实无效。");
    }

    /// <summary>按金白星配置计算神装本体倍率，升阶和升品属性不能经过此倍率。</summary>
    /// <param name="config">固定星级与神装配置。</param><param name="item">实际神装实例。</param>
    /// <returns>普通物品为1，神装为1加星级万分比；损坏星级直接拒绝。</returns>
    internal static double StarMultiplier(GameConfig config, ItemInfo item)
    {
        bool equipment = config.Table("DualWorldEquipConfig").TryGetProperty(
            item.ItemId.ToString(CultureInfo.InvariantCulture), out _);
        int maximum = equipment
            ? TaskConfigCache.Int(config.Table("DualWorldEquipMiscConfig"), "starCnt") : 0;
        if (item.WhiteStar < 0 || item.GoldStar < 0 || item.WhiteStar + (long)item.GoldStar > maximum)
            throw new InvalidDataException("创灭神装星级事实超出配置。");
        if (!equipment)
            return 1;
        return 1 + (item.WhiteStar * (double)TaskConfigCache.Int(
                config.Table("DualWorldEquipStarConfig").GetProperty("2"), "attrRate") +
            item.GoldStar * (double)TaskConfigCache.Int(
                config.Table("DualWorldEquipStarConfig").GetProperty("3"), "attrRate")) / 10000;
    }

    /// <summary>验证创灭选择和对应部位，不能穿过未选择分支操作另一套神装。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    /// <param name="position">DualWorldEquipPosConfig真实部位。</param><returns>准确部位配置。</returns>
    internal static JsonElement RequirePosition(RoleInfo role, GameConfig config, int position)
    {
        if (!role.Game.OpenSystems.Contains(1079) ||
            !config.Table("DualWorldEquipPosConfig").TryGetProperty(
                position.ToString(CultureInfo.InvariantCulture), out JsonElement row))
            throw new GameplayException("创灭神装尚未开放或部位无效。");
        int choice = role.Game.Counters.GetValueOrDefault("mainland:choice");
        if (choice != 3 && choice != TaskConfigCache.Int(row, "type"))
            throw new GameplayException("尚未解锁该分支的创灭神装。");
        return row;
    }

    /// <summary>按准确配方打造一件神装，全部费用与新物品只修改同一独立候选。</summary>
    /// <param name="role">失败时整体丢弃的候选。</param><param name="config">固定配置。</param>
    /// <param name="itemId">准确神装配置号。</param><returns>新建神装实例，供保存后展示真实结果。</returns>
    internal static ItemInfo Forge(RoleInfo role, GameConfig config, int itemId)
    {
        if (!config.Table("DualWorldEquipConfig").TryGetProperty(
                itemId.ToString(CultureInfo.InvariantCulture), out JsonElement recipe))
            throw new GameplayException("创灭神装打造配方不存在。");
        JsonProperty[] positions = config.Table("DualWorldEquipPosConfig").EnumerateObject()
            .Where(value => TaskConfigCache.Int(value.Value, "equipItemId") == itemId).ToArray();
        if (positions.Length != 1)
            throw new InvalidDataException("创灭神装配方没有唯一对应部位。");
        RequirePosition(role, config, int.Parse(positions[0].Name, CultureInfo.InvariantCulture));
        BagHelper.CheckPropertyLimits(role, BagHelper.ItemConfig(config, itemId), config);
        RewardHelper.Consume(role, config, RewardHelper.Read(recipe.GetProperty("cost")));
        long uid = role.Game.NextItemUid;
        BagHelper.Add(role, config, itemId, 1);
        ItemInfo item = role.Game.Items.Single(value => value.Uid == uid);
        // 本地规则：固定客户端允许零星，但没有打造概率；不假冒原服随机分布。
        item.WhiteStar = 0;
        item.GoldStar = 0;
        return item;
    }

    /// <summary>一次验证全部吞噬实例后按各自部位增加打造值，禁止重复或吞掉穿戴中的神装。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="uids">原生请求一至五十个准确实例号。</param>
    internal static void Devour(RoleInfo role, GameConfig config, IReadOnlyList<long> uids)
    {
        if (uids.Count is < 1 or > 50 || uids.Distinct().Count() != uids.Count)
            throw new GameplayException("吞噬数量无效或重复选择了神装。");
        Dictionary<int, int> added = [];
        List<ItemInfo> consumed = [];
        foreach (long uid in uids)
        {
            ItemInfo? item = role.Game.Items.SingleOrDefault(value => value.Uid == uid);
            if (item is null || item.Count != 1 || item.EquipSlot >= 0 || item.BagType is not (1 or 8) ||
                !config.Table("DualWorldEquipConfig").TryGetProperty(
                    item.ItemId.ToString(CultureInfo.InvariantCulture), out JsonElement equipment))
                throw new GameplayException("只能吞噬背包或神戒空间中未穿戴的创灭神装。");
            JsonProperty[] positions = config.Table("DualWorldEquipPosConfig").EnumerateObject()
                .Where(value => TaskConfigCache.Int(value.Value, "equipItemId") == item.ItemId).ToArray();
            if (positions.Length != 1)
                throw new InvalidDataException("创灭神装没有唯一对应部位。");
            int position = int.Parse(positions[0].Name, CultureInfo.InvariantCulture);
            JsonElement slot = RequirePosition(role, config, position);
            if (!role.Game.Items.Any(value => value.EquipSlot == position && value.Count == 1 &&
                    value.ItemId == TaskConfigCache.Int(slot, "equipItemId")))
                throw new GameplayException("请先穿戴该部位的创灭神装。");
            int id = slot.GetProperty("upLv").GetProperty("id").GetInt32();
            JsonElement levels = config.Table("LevelTemplate260").GetProperty("260")
                .GetProperty(id.ToString(CultureInfo.InvariantCulture));
            if (!levels.TryGetProperty(checked(LevelGrowthHelper.Level(role, 260, id) + 1)
                    .ToString(CultureInfo.InvariantCulture), out _))
                throw new GameplayException("该部位已经满阶，无需继续吞噬。");
            _ = StarMultiplier(config, item);
            int exp = checked(TaskConfigCache.Int(equipment, "exp") +
                item.WhiteStar * TaskConfigCache.Int(config.Table("DualWorldEquipStarConfig").GetProperty("2"), "exp") +
                item.GoldStar * TaskConfigCache.Int(config.Table("DualWorldEquipStarConfig").GetProperty("3"), "exp"));
            if (exp <= 0)
                throw new InvalidDataException("创灭神装吞噬经验配置无效。");
            added[position] = checked(added.GetValueOrDefault(position) + exp);
            consumed.Add(item);
        }
        // 容量与全部来源先校验，保存失败时外层直接丢弃整个候选。
        foreach ((int position, int exp) in added)
            if (Experience(role, position) < 0 || (long)Experience(role, position) + exp > int.MaxValue)
                throw new GameplayException("该部位打造值已达到存储上限。");
        foreach (ItemInfo item in consumed)
            BagHelper.Remove(role, item.Uid, 1);
        foreach ((int position, int exp) in added)
            role.Game.Counters[$"create-destroy-equip:exp:{position}"] = checked(Experience(role, position) + exp);
    }

    /// <summary>成长入口共用实际选择、准确穿戴及当前层打造值条件，避免空槽提前成长。</summary>
    /// <param name="role">候选角色。</param><param name="config">配置。</param>
    /// <param name="type">260升阶或261升品。</param><param name="id">准确成长分支。</param>
    internal static void RequireGrowth(RoleInfo role, GameConfig config, int type, int id)
    {
        if (type is not (260 or 261))
            throw new GameplayException("创灭神装成长类型无效。");
        JsonElement current = LevelGrowthHelper.Current(role, config, type, id);
        int position = TaskConfigCache.Int(current, "posLimit");
        JsonElement slot = RequirePosition(role, config, position);
        if (!role.Game.Items.Any(item => item.EquipSlot == position && item.Count == 1 &&
                item.ItemId == TaskConfigCache.Int(slot, "equipItemId")))
            throw new GameplayException("请先穿戴该部位的创灭神装。");
        if (type == 260 && Experience(role, position) < TaskConfigCache.Int(current, "dwEquipExp"))
            throw new GameplayException("该部位打造值不足。");
    }

    /// <summary>升阶成功前扣当前层门槛，超额打造值留在部位并与升阶事实同次保存。</summary>
    /// <param name="role">尚未推进260等级的独立候选。</param><param name="config">固定配置。</param>
    /// <param name="id">准确260分支。</param>
    internal static void ConsumeGrowthExperience(RoleInfo role, GameConfig config, int id)
    {
        RequireGrowth(role, config, 260, id);
        JsonElement current = LevelGrowthHelper.Current(role, config, 260, id);
        int position = TaskConfigCache.Int(current, "posLimit");
        role.Game.Counters[$"create-destroy-equip:exp:{position}"] =
            checked(Experience(role, position) - TaskConfigCache.Int(current, "dwEquipExp"));
    }
}
