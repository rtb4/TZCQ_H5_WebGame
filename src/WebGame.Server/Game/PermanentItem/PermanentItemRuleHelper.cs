using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>永久道具的来源倍率、养成面板及分类查询；不把来源倍率作为全角色Buff。</summary>
internal static class PermanentItemRuleHelper
{
    /// <summary>取得某个真实TeQuan编号的有效来源次数，永久道具由同次保存的特权状态同步。</summary>
    /// <param name="role">已发布角色或独立候选。</param><param name="privilegeId">TeQuanConfig.id。</param>
    /// <returns>当前有效次数，没有激活时为零。</returns>
    public static int Count(RoleInfo role, int privilegeId) =>
        role.Game.Privileges.TryGetValue(privilegeId, out PrivilegeInfo? value) && PrivilegeHelper.IsActive(value)
            ? Math.Max(0, value.Count) : 0;

    /// <summary>计算当前装备来源倍率；剑甲与兵道仅基础，盘古对指定槽位全部属性来源生效。</summary>
    /// <param name="role">角色事实。</param><param name="slot">准确装备槽位。</param>
    /// <param name="attributeType">该件尚未展开的属性号。</param>
    /// <param name="baseAttribute">是否来自该件的baseAttr；专属与实例属性必须传入false。</param>
    /// <returns>仅该件当前来源的倍率，盘古不包含神魂槽位。</returns>
    public static double EquipmentMultiplier(RoleInfo role, int slot, int attributeType,
        bool baseAttribute = true)
    {
        double factor = baseAttribute && (slot is 0 or 2) && Count(role, 233) > 0 ? 2 : 1;
        if (slot is >= 719 and <= 724 && Count(role, 234) > 0) factor = 3;
        // 兵道四灵的武器加成只放大武器基础，四个已激活来源相加。
        if (baseAttribute && slot == 0 && IsBasic(attributeType))
            factor += .3 * Enumerable.Range(238, 4).Sum(id => Count(role, id));
        return factor;
    }

    /// <summary>取得养成系统单个属性来源的倍率，不波及装备或其他系统。</summary>
    /// <param name="role">角色事实。</param><param name="levelType">真实LevelTemplate类型。</param>
    /// <param name="attributeType">当前原始属性号。</param><param name="sourceId">系统分支编号。</param>
    /// <returns>仅针对当前来源的倍率，所有同来源增幅相加。</returns>
    public static double LevelSourceMultiplier(RoleInfo role, int levelType, int attributeType, int sourceId = 1)
    {
        (int privilege, double bonus) = levelType switch
        {
            78 => (268, .3), 159 => (248, .3), 160 => (249, .3), 192 => (273, .2),
            193 => (274, .2), 204 => (315, .1), 209 => (366, .3), _ => (0, 0)
        };
        double multiplier = 1;
        if (privilege != 0 && IsBasic(attributeType))
            multiplier += Count(role, privilege) * bonus;
        if (levelType == 156 && sourceId is >= 1 and <= 4 && IsBasic(attributeType))
            multiplier += .5 * Count(role, 237 + sourceId);
        if (attributeType == 172)
        {
            (int card, int factor) = levelType switch
            {
                159 => (246, 7), 160 => (247, 7), 192 => (271, 2), 193 => (272, 2),
                204 => (314, 2), 209 => (365, 7), _ => (0, 0)
            };
            if (card != 0) multiplier += Count(role, card) * factor;
        }
        return multiplier;
    }

    /// <summary>从已经升级的专属来源重建属性，零级和未激活分支不提前发放预览奖励。</summary>
    /// <param name="role">按level-system:type:id保存等级的角色。</param><param name="config">固定配置。</param>
    /// <returns>原始属性号及独立来源值，调用方放入基础属性层。</returns>
    public static KeyValuePair<int, double>[] GetLevelAttributes(RoleInfo role, GameConfig config)
    {
        List<KeyValuePair<int, double>> result = [];
        foreach (int type in new[] { 78, 156, 159, 160, 192, 193, 204, 209 })
        {
            JsonElement root = config.Table("LevelTemplate" + type.ToString(CultureInfo.InvariantCulture));
            if (!root.TryGetProperty(type.ToString(CultureInfo.InvariantCulture), out JsonElement branches))
                continue;
            foreach (JsonProperty branch in branches.EnumerateObject())
            {
                int id = int.Parse(branch.Name, CultureInfo.InvariantCulture);
                int level = role.Game.Counters.GetValueOrDefault($"level-system:{type}:{id}");
                if (level <= 0) continue;
                if (!branch.Value.TryGetProperty(level.ToString(CultureInfo.InvariantCulture), out JsonElement entry))
                    throw new InvalidDataException("养成等级没有对应的固定配置。");
                if (entry.TryGetProperty("attrs", out JsonElement attributes))
                {
                    foreach (string key in new[] { "0", role.Job.ToString(CultureInfo.InvariantCulture) }.Distinct())
                    {
                        if (!attributes.TryGetProperty(key, out JsonElement values)) continue;
                        foreach (JsonElement row in values.EnumerateArray())
                        {
                            int attribute = row.GetProperty("type").GetInt32();
                            result.Add(new(attribute, Math.Truncate(row.GetProperty("value").GetDouble() *
                                LevelSourceMultiplier(role, type, attribute, id))));
                        }
                    }
                }
                else
                    AppendUiBranch(result, role, type, id);
            }
        }
        return result.ToArray();
    }

    /// <summary>为没有attrs的已激活分支补足UI明确列出的奖励，不解析未激活预览或无系数机制。</summary>
    /// <param name="result">原始来源列表。</param><param name="role">决定职业攻击类型的角色。</param>
    /// <param name="type">养成类型。</param><param name="id">已激活分支。</param>
    private static void AppendUiBranch(List<KeyValuePair<int, double>> result, RoleInfo role, int type, int id)
    {
        if (type is 159 or 160 or 209 && id is >= 2 and <= 4)
        {
            int percentage = type == 209 ? (id == 4 ? 10000 : 5000) :
                id switch { 2 => 5000, 3 => 10000, _ => 20000 };
            result.Add(new(54 + role.Job, percentage));
            result.Add(new(60, percentage));
            result.Add(new(54, percentage));
        }
        else if (type is 192 or 193 && id is >= 2 and <= 5)
        {
            int critical = type == 192 ? 84 : 83;
            result.Add(new(critical, (id - 1) * 500));
            if (id == 4) result.Add(new(34, 6000000000));
            else if (type == 192) result.Add(new(id == 3 ? 172 : 173, id == 5 ? 1000000000 : 500000000));
            else result.Add(new(id == 3 ? 173 : 172, id == 5 ? 1000000000 : 500000000));
        }
        else if (type == 204 && id is >= 2 and <= 5)
        {
            result.Add(new(94, id switch { 2 => 100, 3 => 200, 4 => 400, _ => 1000 }));
            result.Add(new(id % 2 == 0 ? 208 : 200, id <= 3 ? 500 : 1000));
        }
    }

    /// <summary>计算专属养成升级消耗比例，UI的减免只影响对应系统的成本。</summary>
    /// <param name="role">角色事实。</param><param name="levelType">真实系统类型。</param>
    /// <returns>成本保留比例，最多减至零。</returns>
    public static double LevelCostMultiplier(RoleInfo role, int levelType)
    {
        int id = levelType switch { 159 => 250, 160 => 251, 209 => 367, _ => 0 };
        return id == 0 ? 1 : Math.Max(0, 1 - .2 * Count(role, id));
    }

    /// <summary>读取三种有明确必定成功卡的对应系统成功率，不把特殊属性号混入普通PK属性。</summary>
    /// <param name="role">角色事实。</param><param name="levelType">真实系统类型。</param>
    /// <returns>已激活必定成功卡时为真。</returns>
    public static bool LevelUpgradeAlwaysSucceeds(RoleInfo role, int levelType) =>
        Count(role, levelType switch { 192 => 275, 193 => 276, 204 => 316, _ => 0 }) > 0;

    /// <summary>返回分身继承额外比例，当前四档来源分别为10%、20%、40%和60%，可超过100%。</summary>
    /// <param name="role">主人。</param><returns>小数比例增量。</returns>
    public static double CloneInheritanceBonus(RoleInfo role) =>
        .1 * Count(role, 324) + .2 * Count(role, 325) + .4 * Count(role, 326) + .6 * Count(role, 327);

    /// <summary>返回武神继承额外10%的独立来源。</summary>
    /// <param name="role">主人。</param><returns>小数比例增量。</returns>
    public static double WushenInheritanceBonus(RoleInfo role) => .1 * Count(role, 415);

    /// <summary>确认战意觉醒已激活，允许分身继承主人常驻暴击率与暴击伤害。</summary>
    /// <param name="role">主人。</param><returns>已激活时为真。</returns>
    public static bool CloneInheritsCritical(RoleInfo role) => Count(role, 328) > 0;

    /// <summary>读取飞剑某一神铸阶段的范围提升；实际阶段选取由飞剑入口负责，不视为五柄独立飞剑。</summary>
    /// <param name="role">主人。</param><param name="sourcePrivilegeId">当前神铸阶段对应特权48至52。</param>
    /// <returns>含基础一倍的范围倍率。</returns>
    public static double FlyingSwordRangeMultiplier(RoleInfo role, int sourcePrivilegeId) =>
        sourcePrivilegeId is >= 48 and <= 52 ? 1 + .5 * Count(role, sourcePrivilegeId) : 1;

    /// <summary>读取飞剑某一神铸阶段的切割提升，不在查询中叠加其他阶段。</summary>
    /// <param name="role">主人。</param><param name="sourcePrivilegeId">当前神铸阶段对应特权48至52。</param>
    /// <returns>含基础一倍的切割倍率。</returns>
    public static double FlyingSwordCuttingMultiplier(RoleInfo role, int sourcePrivilegeId) =>
        sourcePrivilegeId is >= 48 and <= 52 ? 1 + Count(role, sourcePrivilegeId) : 1;

    /// <summary>飞剑额外继承攻击5%，只对实际飞剑实例生效。</summary>
    /// <param name="role">主人。</param><returns>小数继承比例增量。</returns>
    public static double FlyingSwordAttackInheritanceBonus(RoleInfo role) => .05 * Count(role, 374);

    /// <summary>飞剑额外继承切割5%和30%，保持两个来源事实独立。</summary>
    /// <param name="role">主人。</param><returns>小数继承比例增量。</returns>
    public static double FlyingSwordCuttingInheritanceBonus(RoleInfo role) =>
        .05 * Count(role, 375) + .3 * Count(role, 376);

    /// <summary>按377至383七种特权累计飞剑固定伤害，不作为人物的通用伤害。</summary>
    /// <param name="role">主人。</param><returns>固定伤害数值。</returns>
    public static double FlyingSwordFixedDamage(RoleInfo role) =>
        1000000d * Count(role, 377) + 2000000d * Count(role, 378) + 3000000d * Count(role, 379) +
        5000000d * Count(role, 380) + 10000000d * Count(role, 381) + 20000000d * Count(role, 382) +
        30000000d * Count(role, 383);

    /// <summary>按奖励真实配置分类累计额外掉率，不重复添加普通面板70已有的杀怪爆率。</summary>
    /// <param name="role">击杀归属角色。</param><param name="config">固定配置。</param>
    /// <param name="reward">本条实际奖励。</param><returns>小数额外概率倍率。</returns>
    public static double DropRateBonus(RoleInfo role, GameConfig config, RewardInfo reward)
    {
        if (reward.Type != 1) return 0;
        double bonus = .01 * Count(role, 258) + .02 * Count(role, 259) + .15 * Count(role, 264);
        if (!config.Table("ItemConfig").TryGetProperty(reward.Id.ToString(CultureInfo.InvariantCulture),
                out JsonElement item)) return bonus;
        int category = -1;
        int[] slots = [];
        if (item.TryGetProperty("descIndex", out JsonElement descriptionId) &&
            config.Table("ItemDescConfig").TryGetProperty(descriptionId.ToString(), out JsonElement description) &&
            description.TryGetProperty("pos", out JsonElement positions))
        {
            slots = positions.EnumerateArray().Select(value => value.GetInt32()).ToArray();
            if (slots.Any(value => value is 0 or 2)) category = 0;
            else if (slots.Any(value => value is 1 or >= 3 and <= 9)) category = 1;
        }
        int useType = CombatEffectHelper.Number(item, "useType");
        if (useType is 4 or 61) category = 2;
        else if (useType is 65 or 67) category = 3;
        else if (useType is 3 or 9 && item.TryGetProperty("useArg", out JsonElement rewards) &&
                 rewards.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement value in rewards.EnumerateArray())
                if (CombatEffectHelper.Number(value, "type") == 0)
                {
                    int currency = CombatEffectHelper.Number(value, "id");
                    if (currency == 2) category = 4;
                    else if (currency == 33) category = 5;
                }
        }
        int[] categoryIds = category switch
        {
            0 => [448,455,461,467,473],
            1 => [449,456,462,468,474],
            2 => [450,457,463,469,475],
            3 => [451,458,464,470,476],
            4 => [452,459,465,471,477],
            5 => [453,460,466,472,478],
            _ => []
        };
        int[] categoryValues = [1000,1500,2000,2500,3000];
        for (int index = 0; index < categoryIds.Length; index++)
            bonus += categoryValues[index] / 10000d * Count(role, categoryIds[index]);
        int group = IsActivationItem(config, 123, reward.Id) ? 0 : -1;
        if (slots.Length > 0)
        {
            // 分类依据准确装备槽；不因道具标题包含某个关键字而扩大掉率适用范围。
            int[][] specialIds =
            [
                [482,487,492,497], [483,488,493,498], [503,509,515,521], [504,510,516,522],
                [527,532,537,542]
            ];
            group = slots.Any(slot => slot is >= 684 and <= 696 or 121) ? 1 :
                slots.Any(slot => slot is >= 881 and <= 887) ? 2 :
                slots.Any(slot => slot is >= 1076 and <= 1089) ? 3 :
                slots.Any(slot => slot is >= 1278 and <= 1285) ? 4 : group;
            int[] rates = [1500,2000,3000,3500];
            if (group >= 0)
                for (int index = 0; index < 4; index++)
                    bonus += rates[index] / 10000d * Count(role, specialIds[group][index]);
            if (slots.Any(slot => slot is >= 870 and <= 880))
                bonus += Count(role, 279);
        }
        if (group == 0 && slots.Length == 0)
            bonus += .15 * Count(role, 482) + .2 * Count(role, 487) +
                .3 * Count(role, 492) + .35 * Count(role, 497);
        if (IsActivationItem(config, 181, reward.Id)) bonus += .2 * Count(role, 270);
        if (reward.Id is 3100008 or 3100009) bonus += Count(role, 412);
        return bonus;
    }

    /// <summary>按系统零级配置的准确激活成本和展示物品归类掉落，不扫描道具名称。</summary>
    /// <param name="config">固定客户端配置。</param><param name="levelType">准确养成系统类型。</param>
    /// <param name="itemId">本次掉落物品。</param><returns>属于该系统激活物品时为真。</returns>
    private static bool IsActivationItem(GameConfig config, int levelType, int itemId)
    {
        string key = levelType.ToString(CultureInfo.InvariantCulture);
        if (!config.Table("LevelTemplate" + key).TryGetProperty(key, out JsonElement root)) return false;
        foreach (JsonProperty branch in root.EnumerateObject())
        {
            if (!branch.Value.TryGetProperty("0", out JsonElement zero)) continue;
            if (CombatEffectHelper.Number(zero, "showItemId") == itemId) return true;
            if (!zero.TryGetProperty("cost1", out JsonElement costs)) continue;
            if (costs.EnumerateArray().Any(cost => CombatEffectHelper.Number(cost, "type") == 1 &&
                CombatEffectHelper.Number(cost, "id") == itemId)) return true;
        }
        return false;
    }

    /// <summary>读取特权明确授予的技能，当前332只追加真实职业分支被动，不替换原主动技能。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定技能表。</param>
    /// <returns>当前激活来源授予、且固定SkillsConfig存在的技能号。</returns>
    public static int[] AdditionalSkillIds(RoleInfo role, GameConfig config)
    {
        if (Count(role, 332) <= 0) return [];
        JsonElement entry = config.Table("TeQuanConfig").GetProperty("332");
        if (!entry.TryGetProperty("skills", out JsonElement skills) ||
            !skills.TryGetProperty((role.Job * 100 + role.Game.SubJob).ToString(
                CultureInfo.InvariantCulture), out JsonElement branch)) return [];
        int[] result = branch.EnumerateArray().Select(value => value.GetInt32()).ToArray();
        foreach (int skill in result)
            _ = config.Table("SkillsConfig").GetProperty(skill.ToString(CultureInfo.InvariantCulture));
        return result;
    }

    /// <summary>限制基础来源增幅的适用范围，不放大暴击率、控制或技能触发数值。</summary>
    /// <param name="type">原始属性号。</param><returns>常规三攻、双防及生命时为真。</returns>
    private static bool IsBasic(int type) => type is >= 2 and <= 15 or 34 or 172 or 173 or 179 or 180;
}
