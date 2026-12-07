using System.Runtime.CompilerServices;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>使用EquipTreasury真实配置计算80套装备及8大陆的历史收集状态。</summary>
internal static class EquipCollectionHelper
{
    private static readonly ConditionalWeakTable<GameConfig, HashSet<int>> itemCatalogs = new();

    /// <summary>登记新入包图鉴装备，不消耗物品，不反推其他职业或历史获得事实。</summary>
    /// <param name="role">正在修改的候选角色。</param><param name="config">固定配置。</param>
    /// <param name="itemId">实际入包物品编号。</param>
    public static void OnItemGained(RoleInfo role, GameConfig config, int itemId)
    {
        HashSet<int> catalog = itemCatalogs.GetValue(config, BuildItemCatalog);
        if (catalog.Contains(itemId))
            role.Game.Collection.AcquiredItems.Add(itemId);
    }

    /// <summary>建立全部职业性别变体的装备编号集合，仅首次读取配置。</summary>
    /// <param name="config">配置对象。</param><returns>图鉴物品索引。</returns>
    private static HashSet<int> BuildItemCatalog(GameConfig config)
    {
        HashSet<int> result = [];
        foreach (JsonProperty suit in config.Table("EquipTreasurySuitConfig").EnumerateObject())
            foreach (JsonElement entry in suit.Value.GetProperty("suitEquip").EnumerateArray())
                result.Add(entry.ValueKind == JsonValueKind.Number ? entry.GetInt32() :
                    entry.GetProperty("id").GetInt32());
        return result;
    }

    /// <summary>与客户端checkEquip一致，先按职业性别过滤，再确定位图位序。</summary>
    /// <param name="role">当前角色。</param><param name="suit">套装配置。</param>
    /// <returns>客户端当前实际展示的物品编号列表。</returns>
    private static int[] RequiredItems(RoleInfo role, JsonElement suit) =>
        suit.GetProperty("suitEquip").EnumerateArray().Where(entry =>
            entry.ValueKind == JsonValueKind.Number ||
            (!entry.TryGetProperty("job", out JsonElement job) || job.GetInt32() == role.Job) &&
            (!entry.TryGetProperty("sex", out JsonElement sex) || sex.GetInt32() == role.Sex))
        .Select(entry => entry.ValueKind == JsonValueKind.Number ? entry.GetInt32() :
            entry.GetProperty("id").GetInt32()).ToArray();

    /// <summary>生成当前职业性别对应的激活、领奖及装备位图。</summary>
    /// <param name="role">持有历史收集事实的角色。</param><param name="config">固定配置。</param>
    /// <param name="suitId">套装编号。</param><returns>三个客户端整数，激活、领奖和位图。</returns>
    public static (int Active, int Reward, int Bits) State(RoleInfo role, GameConfig config, int suitId)
    {
        if (!config.Table("EquipTreasurySuitConfig").TryGetProperty(suitId.ToString(), out JsonElement suit))
            throw new GameplayException("装备图鉴套装不存在。");
        int[] items = RequiredItems(role, suit);
        if (items.Length is 0 or > 31)
            throw new InvalidDataException("图鉴装备位数超出真实位图范围。");
        int bits = 0;
        for (int index = 0; index < items.Length; index++)
            if (role.Game.Collection.AcquiredItems.Contains(items[index]))
                bits |= 1 << index;
        return (bits == (1 << items.Length) - 1 ? 1 : 0,
            role.Game.Collection.ClaimedSuits.Contains(suitId) ? 1 : 0, bits);
    }

    /// <summary>领取已集齐套装的配置奖励，不删除或扣除收集过的装备。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="suitId">真实套装编号。</param>
    public static void ClaimSuit(RoleInfo role, GameConfig config, int suitId)
    {
        var state = State(role, config, suitId);
        if (state.Active == 0 || state.Reward != 0)
            throw new GameplayException("套装未集齐或奖励已经领取。");
        JsonElement map = config.Table("EquipTreasuryMapConfig").EnumerateObject()
            .Select(entry => entry.Value).FirstOrDefault(entry =>
                entry.GetProperty("suitId").EnumerateArray().Any(id => id.GetInt32() == suitId));
        CheckMapOpen(role, map);
        RewardHelper.Apply(role, config, RewardHelper.Read(config.Table("EquipTreasurySuitConfig")
            .GetProperty(suitId.ToString()).GetProperty("reward")));
        role.Game.Collection.ClaimedSuits.Add(suitId);
    }

    /// <summary>领取大陆全部套装的完成奖励，判定激活而非要求先领取每套奖励。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="mapType">真实图鉴大陆编号。</param>
    public static void ClaimMap(RoleInfo role, GameConfig config, int mapType)
    {
        if (!config.Table("EquipTreasuryMapConfig").TryGetProperty(mapType.ToString(), out JsonElement map))
            throw new GameplayException("图鉴大陆不存在。");
        CheckMapOpen(role, map);
        if (role.Game.Collection.ClaimedMaps.Contains(mapType) ||
            map.GetProperty("suitId").EnumerateArray().Any(id =>
                State(role, config, id.GetInt32()).Active == 0))
            throw new GameplayException("大陆图鉴未集齐或奖励已经领取。");
        RewardHelper.Apply(role, config, RewardHelper.Read(map.GetProperty("reward")));
        role.Game.Collection.ClaimedMaps.Add(mapType);
    }

    /// <summary>使用已有系统开启事实，不因资源齐全而虚开后续大陆。</summary>
    /// <param name="role">角色。</param><param name="map">大陆配置。</param>
    private static void CheckMapOpen(RoleInfo role, JsonElement map)
    {
        if (map.ValueKind != JsonValueKind.Object ||
            map.TryGetProperty("sysId", out JsonElement sys) && sys.GetInt32() > 0 &&
            !role.Game.OpenSystems.Contains(sys.GetInt32()))
            throw new GameplayException("该大陆图鉴尚未开放。");
    }
}
