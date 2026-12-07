using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>始祖法相八件套的属性、特殊属性与附体压制规则。</summary>
internal static class DragonAncestralHelper
{
    private const int SuitId = 105;
    private static readonly int[] Positions = [1296, 1297, 1298, 1299, 1300, 1301, 1302, 1303];

    /// <summary>按实际穿戴的始祖法相装备计算已激活最高套装阶，未集齐八件时返回零。</summary>
    /// <param name="role">角色穿戴事实。</param><param name="config">固定客户端配置。</param>
    /// <returns>套装105最高激活阶；未激活时为零。</returns>
    internal static int SuitLevel(RoleInfo role, GameConfig config)
    {
        ItemInfo[] worn = role.Game.Items.Where(item => Positions.Contains(item.EquipSlot)).ToArray();
        if (worn.Length != Positions.Length ||
            worn.Select(item => item.EquipSlot).Distinct().Count() != Positions.Length)
            return 0;

        JsonElement levels = config.Table("EquipTypeSuitLevelConfig");
        if (!levels.TryGetProperty(SuitId.ToString(CultureInfo.InvariantCulture), out JsonElement suitLevels))
            return 0;

        // 配置阶数只读一次；战斗倍率也使用此入口，避免每个候选套装档重复查询装备表。
        JsonElement items = config.Table("ItemConfig");
        int[] ranks = worn.Select(item => items.GetProperty(item.ItemId.ToString(CultureInfo.InvariantCulture))
            .GetProperty("itemRank").GetInt32()).ToArray();
        int highest = 0;
        foreach (JsonProperty row in suitLevels.EnumerateObject())
        {
            JsonElement entry = row.Value.GetProperty("8");
            int point = entry.GetProperty("point").GetInt32();
            int level = entry.GetProperty("level").GetInt32();
            // 客户端按各套装槽的itemRank筛选满足该档的件数；始祖槽没有额外阶数加成配置。
            int count = ranks.Count(rank => rank >= level);
            if (count >= point && level > highest)
                highest = level;
        }
        return highest;
    }

    /// <summary>判断角色是否实际穿齐始祖法相八件套。</summary>
    /// <param name="role">角色穿戴事实。</param><param name="config">固定客户端配置。</param>
    /// <returns>八件均穿戴且激活至少一阶套装时为真。</returns>
    internal static bool HasFullSet(RoleInfo role, GameConfig config) => SuitLevel(role, config) > 0;

    /// <summary>读取最高激活套装档的普通属性，不重复添加EquipConfig单件baseAttr。</summary>
    /// <param name="role">角色穿戴事实。</param><param name="config">固定客户端配置。</param>
    /// <returns>最高激活档的原始属性来源。</returns>
    internal static KeyValuePair<int, double>[] Attributes(RoleInfo role, GameConfig config)
    {
        int level = SuitLevel(role, config);
        if (level == 0)
            return [];
        return LevelGrowthHelper.Attributes(role, FindLevel(config, level)).ToArray();
    }

    /// <summary>收集始祖八个已穿戴部位的装备特殊属性，预览或背包装备不生效。</summary>
    /// <param name="role">角色穿戴事实。</param><param name="config">固定客户端配置。</param>
    /// <returns>特殊属性编号及其总值。</returns>
    internal static Dictionary<int, int> SpecialAttributes(RoleInfo role, GameConfig config)
    {
        Dictionary<int, int> result = [];
        foreach (ItemInfo item in role.Game.Items.Where(item => Positions.Contains(item.EquipSlot))
                     .OrderBy(item => item.EquipSlot).ThenBy(item => item.Uid))
        {
            JsonElement entry = config.Table("EquipConfig")
                .GetProperty(item.ItemId.ToString(CultureInfo.InvariantCulture));
            if (!entry.TryGetProperty("specAttr", out JsonElement attributes))
                continue;
            foreach (JsonElement row in attributes.EnumerateArray())
            {
                int type = row.GetProperty("type").GetInt32();
                int value = row.GetProperty("value").GetInt32();
                result[type] = checked(result.GetValueOrDefault(type) + value);
            }
        }
        return result;
    }

    /// <summary>在法象附体的玩家对战中分别返回攻击增伤与受击减伤倍率。</summary>
    /// <param name="source">真实玩家攻击来源。</param><param name="target">真实玩家目标。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>来源增伤和目标受伤倍率；未满足条件时分别为一。</returns>
    internal static (decimal Outgoing, decimal Incoming) Multipliers(
        RoleInfo source, RoleInfo target, GameConfig config)
    {
        int sourceLevel = SuitLevel(source, config);
        int targetLevel = SuitLevel(target, config);
        bool sourceAttached = HasActiveDharmic(source);
        bool targetAttached = HasActiveDharmic(target);
        return (
            sourceAttached && sourceLevel > targetLevel ? 1.1m : 1m,
            targetAttached && targetLevel > sourceLevel ? .9m : 1m);
    }

    /// <summary>读取指定始祖套装档位配置。</summary>
    /// <param name="config">固定客户端配置。</param><param name="level">有效套装档位。</param>
    /// <returns>对应档位配置；配置缺失时按固定数据错误抛出。</returns>
    private static JsonElement FindLevel(GameConfig config, int level) =>
        config.Table("EquipTypeSuitLevelConfig").GetProperty(SuitId.ToString(CultureInfo.InvariantCulture))
            .GetProperty(level.ToString(CultureInfo.InvariantCulture)).GetProperty("8");

    /// <summary>仅在法象附体Buff仍有效时允许始祖套装压制。</summary>
    /// <param name="role">附体状态所属角色。</param><returns>存在未过期附体实例时为真。</returns>
    private static bool HasActiveDharmic(RoleInfo role) =>
        role.Game.Buffs.TryGetValue(DragonDharmicHelper.Key, out BuffInfo? buff) &&
        (buff.ExpiresAtUnixMilliseconds == 0 ||
         buff.ExpiresAtUnixMilliseconds > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
}
