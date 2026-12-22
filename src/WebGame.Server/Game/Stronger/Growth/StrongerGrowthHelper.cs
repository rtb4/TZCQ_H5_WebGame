using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>变强攻略的超值/成就称号与盘古淬灵；成长事实仍属于角色统一JSON。</summary>
internal static class StrongerGrowthHelper
{
    /// <summary>读取超值称号当前等级，缺省未激活。</summary>
    /// <param name="role">角色。</param><param name="index">准确称号成长编号。</param><returns>已激活等级。</returns>
    internal static int TitleLevel(RoleInfo role, int index) => role.Game.Counters.GetValueOrDefault($"stronger:title:{index}");

    /// <summary>从持久事实计算称号目标；计数类型不与领取操作相互推高。</summary>
    /// <param name="role">真实成长和穿戴事实。</param><param name="config">固定配置。</param>
    /// <param name="index">称号目录编号。</param><returns>当前目标值。</returns>
    internal static int TitleProgress(RoleInfo role, GameConfig config, int index) => index switch
    {
        1 => 0,
        // 原EquipQHSuitPanel以已激活suitLv展示该目标；高级配饰11不属于普通全身强化。
        2 => EquipEnhanceHelper.SuitLevel(role),
        3 => role.Game.Counters.GetValueOrDefault("stronger:pig:total"),
        4 => EquipSuitHelper.Level(role, config, 73, 6),
        5 => LevelGrowthHelper.Level(role, 155, 1),
        6 => Enumerable.Range(148, 5).Count(type => LevelGrowthHelper.Branches(config, type).EnumerateObject().All(branch =>
            !branch.Value.TryGetProperty((LevelGrowthHelper.Level(role, type, int.Parse(branch.Name, CultureInfo.InvariantCulture)) + 1)
                .ToString(CultureInfo.InvariantCulture), out _))),
        _ => 0
    };

    /// <summary>升级超值或成就称号；仅当前目标完成并支付下一层成本后推进一层。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定称号目录。</param><param name="index">准确编号。</param>
    internal static void UpgradeTitle(RoleInfo role, GameConfig config, int index)
    {
        if (!role.Game.OpenSystems.Contains(655)) throw new GameplayException("超值称号尚未开放。");
        int level = TitleLevel(role, index);
        if (!config.TryEntry("SuperValueTitleConfig", index, out JsonElement levels) ||
            !levels.TryGetProperty((level + 1).ToString(CultureInfo.InvariantCulture), out JsonElement next))
            throw new GameplayException("称号已达上限或编号无效。");
        if (CombatEffectHelper.Number(next, "target") > TitleProgress(role, config, index))
            throw new GameplayException("尚未达到该称号的目标。");
        if (next.TryGetProperty("cond", out JsonElement conditions)) GameplayConditionHelper.Require(role, config, conditions);
        if (next.TryGetProperty("cost", out JsonElement costs)) RewardHelper.Consume(role, config, RewardHelper.Read(costs));
        role.Game.Counters[$"stronger:title:{index}"] = level + 1;
        // 成长等级与衣柜等级同次提交，属性只由称号当前档提供，避免两份镜像配置重复贡献。
        int titleId = CombatEffectHelper.Number(next, "titleId");
        if (titleId > 0)
        {
            TitleHelper.ActivateFromGameplay(role, config, titleId);
            role.Game.Titles.Activated[titleId].Level = level + 1;
        }
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("great-title", index, 1, role.MapId));
    }

    /// <summary>执行一次盘古淬灵；按当前次数选择明确成本和成功率，缺类别权重时等权。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定盘古配置。</param>
    /// <returns>原生结果与本次成功类别编号；失败也保留扣费和次数。</returns>
    internal static (int Success, int Type) RefineSpirit(RoleInfo role, GameConfig config)
    {
        JsonElement rules = config.Table("EquipSpiritBaseConfig");
        if (!role.Game.OpenSystems.Contains(CombatEffectHelper.Number(rules, "sysId")))
            throw new GameplayException("盘古淬灵尚未开放。");
        if (rules.TryGetProperty("cond", out JsonElement conditions)) GameplayConditionHelper.Require(role, config, conditions);
        JsonElement[] eligible = config.Table("EquipSpiritAttrConfig").EnumerateObject().Select(pair => pair.Value)
            .Where(row => SpiritRows(row).Any(attr => SpiritValue(role, row, attr) < CombatEffectHelper.Number(attr, "limit"))).ToArray();
        if (eligible.Length == 0) throw new GameplayException("盘古淬灵属性已达上限。");
        int count = role.Game.Counters.GetValueOrDefault("stronger:spirit:count");
        JsonElement[] tiers = config.Table("EquipSpiritCostConfig").EnumerateObject()
            .Select(pair => pair.Value)
            .OrderBy(row => row.GetProperty("count")[0].GetInt32()).ToArray();
        if (tiers.Length == 0) throw new GameplayException("盘古淬灵成本尚未配置。");
        int current = count;
        JsonElement cost = tiers.FirstOrDefault(row =>
            current >= row.GetProperty("count")[0].GetInt32() && current <= row.GetProperty("count")[1].GetInt32());
        // 档位按“当前已淬灵次数”取，与客户端 getSpiritIndex(spiritCount) 完全同口径；
        // 次数表只配到 289 次（最后档 [200,289]），超出后客户端自己回落到第 1 档，
        // 原逻辑直接抛“次数已达配置上限”，导致只满了一项、其它属性没满也再也淬不动。
        // 这里跟随客户端回落口径继续淬灵，成本与成功率与界面显示保持一致。
        if (cost.ValueKind != JsonValueKind.Object)
            cost = tiers[0];
        RewardHelper.Consume(role, config, RewardHelper.Read(cost.GetProperty("cost")));
        role.Game.Counters["stronger:spirit:count"] = checked(count + 1);
        if (Random.Shared.Next(10000) >= CombatEffectHelper.Number(cost, "rate", 10000)) return (0, 0);
        JsonElement selected = eligible[Random.Shared.Next(eligible.Length)];
        foreach (JsonElement attr in SpiritRows(selected))
        {
            string key = SpiritKey(selected, attr);
            role.Game.Counters[key] = Math.Min(CombatEffectHelper.Number(attr, "limit"),
                checked(role.Game.Counters.GetValueOrDefault(key) + CombatEffectHelper.Number(attr, "value")));
        }
        return (1, CombatEffectHelper.Number(selected, "index"));
    }

    /// <summary>收集盘古已淬灵及本源当前档普通属性；称号镜像由衣柜唯一提供。</summary>
    /// <param name="role">真实角色。</param><param name="config">固定配置。</param><returns>原始常驻来源。</returns>
    internal static IEnumerable<KeyValuePair<int, double>> Attributes(RoleInfo role, GameConfig config)
    {
        foreach (JsonElement row in config.Table("EquipSpiritAttrConfig").EnumerateObject().Select(pair => pair.Value))
            if (row.TryGetProperty("attr", out JsonElement attrs))
                foreach (JsonElement attr in attrs.EnumerateArray())
                    yield return new(CombatEffectHelper.Number(attr, "type"), SpiritValue(role, row, attr));
        foreach (var attr in OriginPowerHelper.Attributes(role, config)) yield return attr;
    }

    /// <summary>收集盘古特殊属性，独立于普通属性命名空间。</summary>
    /// <param name="role">真实淬灵事实。</param><param name="config">固定配置。</param>
    /// <returns>特殊属性编号和值。</returns>
    internal static IEnumerable<KeyValuePair<int, int>> SpecialAttributes(RoleInfo role, GameConfig config)
    {
        foreach (JsonElement row in config.Table("EquipSpiritAttrConfig").EnumerateObject().Select(pair => pair.Value))
            if (row.TryGetProperty("sAttr", out JsonElement attrs))
                foreach (JsonElement attr in attrs.EnumerateArray())
                    yield return new(CombatEffectHelper.Number(attr, "type"), SpiritValue(role, row, attr));
    }

    /// <summary>取得一组淬灵实际普通或特殊属性。</summary>
    /// <param name="row">类别配置。</param><returns>准确属性数组。</returns>
    internal static JsonElement.ArrayEnumerator SpiritRows(JsonElement row) =>
        row.GetProperty(row.TryGetProperty("attr", out _) ? "attr" : "sAttr").EnumerateArray();

    /// <summary>读取准确命名空间的淬灵值。</summary>
    /// <param name="role">角色。</param><param name="row">类别配置。</param><param name="attr">属性行。</param>
    /// <returns>已保存的属性值。</returns>
    internal static int SpiritValue(RoleInfo role, JsonElement row, JsonElement attr) =>
        role.Game.Counters.GetValueOrDefault(SpiritKey(row, attr));

    /// <summary>为普通/特殊淬灵生成独立事实键。</summary>
    /// <param name="row">类别配置。</param><param name="attr">属性行。</param><returns>稳定键。</returns>
    private static string SpiritKey(JsonElement row, JsonElement attr) =>
        $"stronger:spirit:{(row.TryGetProperty("attr", out _) ? "attr" : "special")}:{CombatEffectHelper.Number(attr, "type")}";
}
