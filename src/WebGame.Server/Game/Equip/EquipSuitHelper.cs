using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>装备套装统一判阶；按真实槽位品阶选择每个件数门槛的最高档。</summary>
internal static class EquipSuitHelper
{
    /// <summary>读取当前满足的套装档；低阶镜像不累加，高阶部件可满足低阶门槛。</summary>
    /// <param name="role">实际穿戴角色。</param><param name="config">固定套装和物品表。</param>
    /// <returns>套装id/level/point及其完整规则，供属性和战斗共用。</returns>
    internal static IEnumerable<JsonElement> Active(RoleInfo role, GameConfig config)
    {
        // 套装类型不再写死白名单：原来的 127 个编号只覆盖到常规套装，荒古圣装(103)与
        // 帝皇六件(100~102)、太皇剑(104)以及后续各套全部漏在名单外，导致这些装备
        // 穿上或升阶后一件属性都不计入，表现为“升阶成功但战力不变”。
        // 直接按 EquipTypeSuitConfig 的全部键遍历，两张表都存在的才参与。
        IEnumerable<int> types = config.Table("EquipTypeSuitConfig").EnumerateObject()
            .Select(property => int.TryParse(property.Name, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int type) ? type : 0)
            .Where(type => type > 0).Order();
        foreach (int type in types)
        {
            string key = type.ToString(CultureInfo.InvariantCulture);
            if (!config.Table("EquipTypeSuitConfig").TryGetProperty(key, out JsonElement rules) ||
                !config.Table("EquipTypeSuitLevelConfig").TryGetProperty(key, out JsonElement levels)) continue;
            int[] positions = rules.GetProperty("range").EnumerateArray().Select(value => value.GetInt32()).ToArray();
            int[] ranks = role.Game.Items.Where(item => positions.Contains(item.EquipSlot))
                .Select(item => CombatEffectHelper.Number(BagHelper.ItemConfig(config, item.ItemId), "itemRank"))
                .OrderDescending().ToArray();
            // 龍装套装依据铸龙子装备，普通八奇技不能冒充已铸龙。
            if (CombatEffectHelper.Number(rules, "type") == 2)
                ranks = positions.Select(position => role.Game.Counters.GetValueOrDefault($"dragon-equip:{position}:id"))
                    .Where(id => id > 0).Select(id => CombatEffectHelper.Number(BagHelper.ItemConfig(config, id), "itemRank"))
                    .OrderDescending().ToArray();
            foreach (IGrouping<int, JsonElement> group in levels.EnumerateObject()
                         .SelectMany(level => level.Value.EnumerateObject().Select(pair => pair.Value))
                         .GroupBy(row => CombatEffectHelper.Number(row, "point")))
            {
                int point = group.Key;
                if (point < 1 || point > ranks.Length) continue;
                JsonElement active = group.Where(row => CombatEffectHelper.Number(row, "level") <= ranks[point - 1])
                    .OrderByDescending(row => CombatEffectHelper.Number(row, "level")).FirstOrDefault();
                if (active.ValueKind == JsonValueKind.Object) yield return active;
            }
        }
    }

    /// <summary>返回指定套装已达成的最高档；无point限定时取任意已激活门槛最高阶。</summary>
    /// <param name="role">穿戴事实。</param><param name="config">固定配置。</param>
    /// <param name="id">套装准确编号。</param><param name="point">件数门槛，零表示所有门槛。</param>
    /// <returns>最高有效档或零。</returns>
    internal static int Level(RoleInfo role, GameConfig config, int id, int point = 0) =>
        Active(role, config).Where(row => CombatEffectHelper.Number(row, "id") == id &&
            (point == 0 || CombatEffectHelper.Number(row, "point") == point))
        .Select(row => CombatEffectHelper.Number(row, "level")).DefaultIfEmpty(0).Max();

    /// <summary>套装属性单一来源；始祖105沿已实现模块，避免重复贡献。</summary>
    /// <param name="role">当前角色。</param><param name="config">固定配置。</param>
    /// <returns>各件数门槛当前最高档的原始属性。</returns>
    internal static IEnumerable<KeyValuePair<int, double>> Attributes(RoleInfo role, GameConfig config) =>
        Active(role, config).Where(row => CombatEffectHelper.Number(row, "id") != 105)
            .SelectMany(row => LevelGrowthHelper.Attributes(role, row));

    /// <summary>读取已达成套装真实技能号，不根据名称生成技能ID。</summary>
    /// <param name="role">当前穿戴事实。</param><param name="config">固定套装表。</param>
    /// <returns>去重且稳定排序的当前技能。</returns>
    internal static int[] SkillIds(RoleInfo role, GameConfig config) => Active(role, config)
        .Where(row => row.TryGetProperty("skills", out _)).SelectMany(row => row.GetProperty("skills").EnumerateArray())
        .Select(value => value.GetInt32()).Distinct().Order().ToArray();
}
