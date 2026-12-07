using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>维护称号激活、成长属性、聊天称号及角色头顶幻化。</summary>
internal static class TitleHelper
{
    /// <summary>清除到期称号，更新限时Buff和成长条目，且不撤销其它来源属性。</summary>
    /// <param name="role">候选或已提交角色。</param><param name="config">固定配置。</param>
    public static void Refresh(RoleInfo role, GameConfig config)
    {
        Prune(role);
        AppearanceConfigCache cache = AppearanceConfigCache.For(config);
        foreach (int id in role.Game.Titles.Activated.Keys)
        {
            if (!cache.Titles.TryGetValue(id, out JsonElement entry))
                throw new InvalidDataException($"角色持有未配置的称号 {id}。");
            _ = AppearanceConfigHelper.Level(config, true, id, role.Game.Titles.Activated[id].Level);
            if (!role.Game.Titles.Growth.TryGetValue(id, out Dictionary<int, AppearanceGrowthInfo>? growth))
                role.Game.Titles.Growth[id] = growth = [];
            AppearanceConfigHelper.InitializeGrowth(config, entry, growth);
        }
        AppearanceConfigHelper.SynchronizeBuffs(role, "title", TemporarySources(role, config));
        role.Game.Titles.Validate();
    }

    /// <summary>删除已到期持有记录与显示状态，历史领取及成长不回退。</summary>
    /// <param name="role">候选角色。</param><returns>状态有变化时为true。</returns>
    public static bool Prune(RoleInfo role)
    {
        TitleStateInfo state = role.Game.Titles;
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        int[] expired = state.Activated.Where(pair =>
            pair.Value.ExpiresAt > 0 && pair.Value.ExpiresAt <= now).Select(pair => pair.Key).ToArray();
        foreach (int id in expired)
        {
            state.Activated.Remove(id);
            state.PermanentActivatedIds.Remove(id);
            if (state.WornTitleId == id) state.WornTitleId = 0;
            if (state.ChatTitleId == id) state.ChatTitleId = 0;
        }
        return expired.Length > 0;
    }

    /// <summary>收集所有永久激活称号属性，不受当前显示的头顶或聊天称号影响。</summary>
    /// <param name="role">角色。</param><param name="config">固定配置。</param>
    /// <returns>保留各单件来源边界的原始属性。</returns>
    public static KeyValuePair<int, double>[] GetAttributes(RoleInfo role, GameConfig config)
    {
        List<KeyValuePair<int, double>> result = [];
        AppearanceConfigCache cache = AppearanceConfigCache.For(config);
        foreach (int id in role.Game.Titles.PermanentActivatedIds.Order())
        {
            if (!role.Game.Titles.Activated.TryGetValue(id, out AppearanceActivationInfo? activation) ||
                !cache.Titles.TryGetValue(id, out JsonElement entry))
                continue;
            result.AddRange(AppearanceConfigHelper.Attributes(role, entry,
                AppearanceConfigHelper.Level(config, true, id, activation.Level), true));
            result.AddRange(AppearanceConfigHelper.GrowthAttributes(role, config, entry,
                role.Game.Titles.Growth.GetValueOrDefault(id)));
            result.AddRange(DressHelper.CollectionAttributes(role, config, entry, true));
        }
        return result.ToArray();
    }

    /// <summary>为限时称号提取原始属性，期限由Buff层管理。</summary>
    /// <param name="role">角色。</param><param name="config">固定配置。</param>
    /// <returns>当前限时称号属性，不提前合并。</returns>
    public static KeyValuePair<int, double>[] GetTemporaryAttributes(RoleInfo role, GameConfig config) =>
        TemporarySources(role, config).SelectMany(source => source.Attributes).ToArray();

    /// <summary>重建有效限时称号的等级属性和到期秒。</summary>
    /// <param name="role">角色。</param><param name="config">固定配置。</param>
    /// <returns>标准Buff的来源描述。</returns>
    private static IEnumerable<(string Key, int Id, long ExpiresAt, KeyValuePair<int, double>[] Attributes)>
        TemporarySources(RoleInfo role, GameConfig config)
    {
        AppearanceConfigCache cache = AppearanceConfigCache.For(config);
        foreach ((int id, AppearanceActivationInfo activation) in role.Game.Titles.Activated
                     .Where(pair => pair.Value.ExpiresAt > 0).OrderBy(pair => pair.Key))
        {
            if (!cache.Titles.TryGetValue(id, out JsonElement entry))
                continue;
            List<KeyValuePair<int, double>> attributes =
                [.. AppearanceConfigHelper.Attributes(role, entry,
                    AppearanceConfigHelper.Level(config, true, id, activation.Level), true)];
            attributes.AddRange(AppearanceConfigHelper.GrowthAttributes(role, config, entry,
                role.Game.Titles.Growth.GetValueOrDefault(id)));
            attributes.AddRange(DressHelper.CollectionAttributes(role, config, entry, true));
            yield return ("base", id, activation.ExpiresAt, attributes.ToArray());
        }
        foreach (var source in DressHelper.TemporarySuitSources(role, config, true))
            yield return source;
    }

    /// <summary>同步限时称号到标准Buff事实，不混入激活永久面板。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    public static void SynchronizeBuffs(RoleInfo role, GameConfig config) =>
        AppearanceConfigHelper.SynchronizeBuffs(role, "title", TemporarySources(role, config));

    /// <summary>当前是否持有有效称号。</summary>
    /// <param name="role">角色。</param><param name="id">TitleConf.Id。</param>
    /// <returns>称号永久或未过期时为true。</returns>
    public static bool IsActive(RoleInfo role, int id) =>
        role.Game.Titles.Activated.TryGetValue(id, out AppearanceActivationInfo? activation) &&
        (activation.ExpiresAt == 0 || activation.ExpiresAt > DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    /// <summary>解析当前激活称号的主动或被动授予技能。</summary>
    /// <param name="role">角色。</param><param name="config">固定配置。</param>
    /// <returns>稳定排序的客户端技能配置编号。</returns>
    public static int[] SkillIds(RoleInfo role, GameConfig config)
    {
        HashSet<int> result = [];
        AppearanceConfigCache cache = AppearanceConfigCache.For(config);
        foreach ((int id, AppearanceActivationInfo activation) in role.Game.Titles.Activated)
        {
            if (!IsActive(role, id) || !cache.Titles.TryGetValue(id, out JsonElement entry))
                continue;
            JsonElement level = AppearanceConfigHelper.Level(config, true, id, activation.Level);
            foreach (int skillId in AppearanceConfigHelper.Skills(role,
                         level.ValueKind == JsonValueKind.Object && level.TryGetProperty("skillId", out _)
                             ? level : entry))
                if (config.Table("SkillsConfig").TryGetProperty(
                        skillId.ToString(CultureInfo.InvariantCulture), out _))
                    result.Add(skillId);
                else
                    throw new InvalidDataException($"称号 {id} 引用了不存在的技能 {skillId}。");
        }
        return result.Order().ToArray();
    }

    /// <summary>当前头顶称号客户端属性行。</summary>
    /// <param name="role">角色。</param><param name="config">称号表。</param>
    /// <returns>EnProp.title=13的值；零代表隐藏。</returns>
    public static KeyValuePair<int, double>[] GetAppearance(RoleInfo role, GameConfig config) =>
        role.Game.Titles.WornTitleId > 0 && IsActive(role, role.Game.Titles.WornTitleId) &&
        AppearanceConfigCache.For(config).Titles.ContainsKey(role.Game.Titles.WornTitleId)
            ? [new(13, role.Game.Titles.WornTitleId)] : [];

    /// <summary>从已发放的称号激活道具按真实useArg.id激活。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    /// <param name="item">已消耗道具配置。</param><param name="count">使用数量。</param>
    public static void UseConsumedItem(RoleInfo role, GameConfig config, JsonElement item, int count)
    {
        AppearanceConfigCache cache = AppearanceConfigCache.For(config);
        int itemId = AppearanceConfigHelper.Int(item, "id");
        if (count != 1 || !cache.Items.TryGetValue(itemId, out var mapping) || !mapping.Title)
            throw new GameplayException("该称号道具参数无效，物品已保留。");
        Activate(role, config, mapping.Id, item);
    }

    /// <summary>验证激活材料并保存称号持有期限；autoWear仅影响首次激活后的显示。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    /// <param name="id">准确TitleConf.Id。</param><param name="sourceItem">真实使用道具或Undefined。</param>
    public static void Activate(RoleInfo role, GameConfig config, int id, JsonElement sourceItem = default)
    {
        AppearanceConfigCache cache = AppearanceConfigCache.For(config);
        if (!cache.Titles.TryGetValue(id, out JsonElement entry))
            throw new GameplayException("称号配置不存在。");
        BagHelper.CheckPropertyLimits(role, entry, config);
        if (IsActive(role, id) && role.Game.Titles.Activated[id].ExpiresAt == 0)
            throw new DuplicateItemException();
        RewardInfo? cost = sourceItem.ValueKind != JsonValueKind.Object &&
            entry.TryGetProperty("activeItemId", out JsonElement costs)
            ? ChooseTitleCost(role, costs) : null;
        if (sourceItem.ValueKind != JsonValueKind.Object && cost is null)
            throw new GameplayException("该称号需要由对应玩法授予。");
        if (sourceItem.ValueKind == JsonValueKind.Object &&
            AppearanceConfigHelper.Int(sourceItem.GetProperty("useArg"), "id") != id)
            throw new GameplayException("称号道具与编号不匹配。");
        if (sourceItem.ValueKind != JsonValueKind.Object && cost is not null)
            sourceItem = BagHelper.ItemConfig(config, cost.Id);
        int duration = AppearanceConfigHelper.Duration(sourceItem, entry, true);
        if (cost is not null)
            RewardHelper.Consume(role, config, [cost]);
        bool first = AppearanceConfigHelper.Activate(role.Game.Titles.Activated,
            role.Game.Titles.PermanentActivatedIds, role.Game.Titles.AcquiredIds, id, duration);
        if (!role.Game.Titles.Growth.TryGetValue(id, out Dictionary<int, AppearanceGrowthInfo>? growth))
            role.Game.Titles.Growth[id] = growth = [];
        AppearanceConfigHelper.InitializeGrowth(config, entry, growth);
        if (first)
            GameplayEventHelper.OnEvent(role, config, new GameplayEvent("title-acquire", id, 1, role.MapId));
        if (AppearanceConfigHelper.Int(entry, "autoWear") > 0)
            role.Game.Titles.WornTitleId = id;
        Refresh(role, config);
    }

    /// <summary>由已完成的服务端成长玩法永久授予称号，不要求或消耗激活道具。</summary>
    /// <param name="role">当前成长候选角色。</param><param name="config">固定称号配置。</param>
    /// <param name="id">成长配置明确授予的TitleConf编号。</param>
    public static void ActivateFromGameplay(RoleInfo role, GameConfig config, int id)
    {
        AppearanceConfigCache cache = AppearanceConfigCache.For(config);
        if (!cache.Titles.TryGetValue(id, out JsonElement entry))
            throw new GameplayException("成长奖励引用的称号配置不存在。");
        BagHelper.CheckPropertyLimits(role, entry, config);
        if (IsActive(role, id) && role.Game.Titles.Activated[id].ExpiresAt == 0)
            return;

        // 成长条件与奖励同一角色候选提交，直接建立永久持有事实，避免虚构道具或重复消费材料。
        bool first = AppearanceConfigHelper.Activate(role.Game.Titles.Activated,
            role.Game.Titles.PermanentActivatedIds, role.Game.Titles.AcquiredIds, id, 0);
        if (!role.Game.Titles.Growth.TryGetValue(id, out Dictionary<int, AppearanceGrowthInfo>? growth))
            role.Game.Titles.Growth[id] = growth = [];
        AppearanceConfigHelper.InitializeGrowth(config, entry, growth);
        if (first)
            GameplayEventHelper.OnEvent(role, config, new GameplayEvent("title-acquire", id, 1, role.MapId));
        if (AppearanceConfigHelper.Int(entry, "autoWear") > 0)
            role.Game.Titles.WornTitleId = id;
        Refresh(role, config);
    }

    /// <summary>按UI可替代道具数组选取主背包或乾坤袋中第一件可用激活物品。</summary>
    /// <param name="role">角色。</param><param name="items">可替代道具编号。</param>
    /// <returns>唯一消耗的准确物品。</returns>
    private static RewardInfo ChooseTitleCost(RoleInfo role, JsonElement items)
    {
        // 按编号扣物可使用乾坤袋；替代方案选择必须包含同一范围。
        foreach (JsonElement value in items.EnumerateArray())
        {
            int id = value.GetInt32();
            if (role.Game.Items.Where(item => item.BagType is 1 or 8 && item.EquipSlot < 0 && item.ItemId == id)
                .Sum(item => (long)item.Count) > 0)
                return new RewardInfo(1, id, 1);
        }
        throw new GameplayException("称号激活道具不足。");
    }

    /// <summary>升级至配置下一层，消耗与等级属性在同一角色候选内生效。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param><param name="id">称号编号。</param>
    public static void LevelUp(RoleInfo role, GameConfig config, int id)
    {
        // 成就称号只能由对应成长目标推进，不能借衣柜材料入口绕过任务与费用。
        if (config.Table("SuperValueTitleConfig").EnumerateObject().Any(group =>
                group.Value.EnumerateObject().Any(level =>
                    AppearanceConfigHelper.Int(level.Value, "titleId") == id)))
            throw new GameplayException("请在对应称号成长页面完成目标后升级。");
        if (!IsActive(role, id) || !config.Table("TitleLevelUpConfig").TryGetProperty(
                id.ToString(CultureInfo.InvariantCulture), out JsonElement levels))
            throw new GameplayException("称号尚未激活或不可升级。");
        int current = role.Game.Titles.Activated[id].Level;
        if (!levels.TryGetProperty(current.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            !levels.TryGetProperty((current + 1).ToString(CultureInfo.InvariantCulture), out _))
            throw new GameplayException("称号已经达到最高等级。");
        if (!row.TryGetProperty("cost", out JsonElement costs))
            throw new GameplayException("称号升级材料配置缺失。");
        RewardHelper.Consume(role, config, [AppearanceConfigHelper.ChooseCost(role, costs)]);
        role.Game.Titles.Activated[id].Level++;
        Refresh(role, config);
    }

    /// <summary>设置角色头顶称号，零仅清理显示且不移除激活和属性。</summary>
    /// <param name="role">候选角色。</param><param name="id">称号编号或零。</param>
    public static void Wear(RoleInfo role, int id)
    {
        if (id != 0 && !IsActive(role, id))
            throw new GameplayException("称号尚未激活或已经到期。");
        role.Game.Titles.WornTitleId = id;
    }

    /// <summary>设置聊天称号；必须满足配置可聊天条件。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param><param name="id">称号编号或零。</param>
    public static void WearChat(RoleInfo role, GameConfig config, int id)
    {
        if (id != 0 && (!IsActive(role, id) ||
            AppearanceConfigHelper.Int(AppearanceConfigCache.For(config).Titles[id], "isCanShowInChat") <= 0))
            throw new GameplayException("称号未激活或不能用于聊天展示。");
        role.Game.Titles.ChatTitleId = id;
    }

    /// <summary>为已激活称号记录可判定的成长事件；未知跨服条件不伪造。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param><param name="gameEvent">权威事件。</param>
    public static void OnEvent(RoleInfo role, GameConfig config, GameplayEvent gameEvent)
    {
        if (gameEvent.Count <= 0)
            return;
        AppearanceConfigCache cache = AppearanceConfigCache.For(config);
        foreach ((int id, Dictionary<int, AppearanceGrowthInfo> growth) in role.Game.Titles.Growth)
        {
            if (!IsActive(role, id) || !cache.Titles.TryGetValue(id, out JsonElement entry))
                continue;
            AppearanceGrowthHelper.OnEvent(role, config, entry, growth, gameEvent);
        }
    }

    /// <summary>兑换一层已经完成的称号属性成长，持久事实和属性同次发布。</summary>
    /// <param name="role">角色候选。</param><param name="config">配置。</param>
    /// <param name="id">称号编号。</param><param name="index">真实模板条目索引。</param>
    public static void ClaimGrowth(RoleInfo role, GameConfig config, int id, int index)
    {
        if (!IsActive(role, id) || !role.Game.Titles.Growth.TryGetValue(id, out var growth) ||
            !growth.TryGetValue(index, out AppearanceGrowthInfo? state))
            throw new GameplayException("该称号没有可兑换的成长。");
        JsonElement entry = AppearanceConfigCache.For(config).Titles[id];
        AppearanceGrowthHelper.ClaimAttribute(AppearanceGrowthHelper.Rule(config,
            AppearanceConfigHelper.Int(entry, "index"), index), state);
    }

    /// <summary>识别已有称号useType2激活道具。</summary>
    /// <param name="config">固定配置。</param><param name="itemId">道具编号。</param>
    /// <returns>已由客户端称号衣柜配置的道具为true。</returns>
    public static bool IsItem(GameConfig config, int itemId) =>
        AppearanceConfigCache.For(config).Items.TryGetValue(itemId, out var item) && item.Title;
}
