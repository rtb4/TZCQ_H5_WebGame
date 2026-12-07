using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>装扮称号混合套装与明确收集成长，按真实激活及星级重建。</summary>
internal static partial class DressHelper
{
    /// <summary>按UI指定收集类别计算addUpAttrs；历史首次激活清单确保续时不增加件数。</summary>
    /// <param name="role">角色。</param><param name="config">固定配置。</param>
    /// <param name="entry">当前有效外观。</param><param name="title">称号按称号总数，时装按角色衣服总数。</param>
    /// <returns>未提前合并的永久或限时来源原始属性。</returns>
    public static IEnumerable<KeyValuePair<int, double>> CollectionAttributes(RoleInfo role, GameConfig config,
        JsonElement entry, bool title = false)
    {
        if (!entry.TryGetProperty("addUpAttrs", out JsonElement attrs))
            return [];
        AppearanceConfigCache cache = AppearanceConfigCache.For(config);
        int count = title ? role.Game.Titles.AcquiredIds.Count : role.Game.Dress.AcquiredIds.Count(id =>
            cache.Dresses.TryGetValue(id, out JsonElement collected) &&
            AppearanceConfigHelper.Int(collected, "pos") == 1);
        int maximum = AppearanceConfigHelper.Int(entry, "addUpLimit");
        if (maximum >= 0)
            count = Math.Min(maximum, count);
        KeyValuePair<int, double>[] values = AppearanceConfigHelper.ReadAttributes(role, attrs, count);
        int id = AppearanceConfigHelper.Int(entry, title ? "Id" : "id");
        // 这三件growDesc明确为职业攻击成长；局部适配历史布局，不重解释普通属性117等编号。
        if (title ? id is 70 or 117 : id == 52)
            return values.Where(pair => pair.Value != 0).Select(pair => new KeyValuePair<int, double>(
                pair.Key switch { 117 => 5, 121 => 7, 119 => 9, _ => pair.Key }, pair.Value));
        return values;
    }

    /// <summary>收集永久激活成员达成的最高星级套装，不按幻化状态或预览星级计算。</summary>
    /// <param name="role">角色。</param><param name="config">固定配置。</param>
    /// <param name="permanentOnly">true只计算常驻来源。</param>
    /// <returns>各件数门槛的唯一最高可用星级属性。</returns>
    private static IEnumerable<KeyValuePair<int, double>> SuitAttributes(RoleInfo role, GameConfig config,
        bool permanentOnly) => SuitRules(role, config, permanentOnly).SelectMany(rule =>
            rule.Rule.TryGetProperty("attr", out JsonElement attrs)
                ? AppearanceConfigHelper.ReadAttributes(role, attrs) : []);

    /// <summary>枚举真实达成的套装规则，供属性与已确认特殊战斗行为共同使用。</summary>
    /// <param name="role">角色。</param><param name="config">配置。</param>
    /// <param name="permanentOnly">只使用永久成员时为true。</param>
    /// <returns>套装类型、件数阈值与最高有效星级配置。</returns>
    public static IEnumerable<(int Type, int Count, JsonElement Rule)> SuitRules(RoleInfo role, GameConfig config,
        bool permanentOnly = false)
    {
        JsonElement rules = config.Table("zbTitleSuitAttrConfig");
        foreach (JsonProperty suitPair in config.Table("zbTitleSuitConfig").EnumerateObject())
        {
            if (!rules.TryGetProperty(suitPair.Name, out JsonElement thresholds))
                continue;
            JsonElement suit = suitPair.Value.GetProperty("suit");
            List<int> levels = [];
            foreach (JsonElement value in suit[0].EnumerateArray())
                if (role.Game.Dress.Activated.TryGetValue(value.GetInt32(), out AppearanceActivationInfo? state) &&
                    IsActive(role, value.GetInt32()) && (!permanentOnly || state.ExpiresAt == 0))
                    levels.Add(state.Level);
            foreach (JsonElement value in suit[1].EnumerateArray())
                if (role.Game.Titles.Activated.TryGetValue(value.GetInt32(), out AppearanceActivationInfo? state) &&
                    TitleHelper.IsActive(role, value.GetInt32()) && (!permanentOnly || state.ExpiresAt == 0))
                    levels.Add(state.Level);
            // 每个件数门槛只取已实际达成的最高星级，同门槛旧星级不重复追加。
            foreach (JsonProperty threshold in thresholds.EnumerateObject())
            {
                JsonElement selected = default;
                foreach (JsonElement row in threshold.Value.EnumerateObject().Select(pair => pair.Value)
                             .OrderBy(row => AppearanceConfigHelper.Int(row, "lv")))
                {
                    int count = AppearanceConfigHelper.Int(row, "cnt");
                    int level = AppearanceConfigHelper.Int(row, "lv");
                    if (count > 0 && levels.Count(current => current >= level) >= count)
                        selected = row;
                }
                if (selected.ValueKind == JsonValueKind.Object)
                    yield return (int.Parse(suitPair.Name, CultureInfo.InvariantCulture),
                        int.Parse(threshold.Name, CultureInfo.InvariantCulture), selected);
            }
        }
    }

    /// <summary>将限时成员补足的套装增量归入其所属Buff前缀，常驻套装不重复进入临时层。</summary>
    /// <param name="role">角色。</param><param name="config">固定配置。</param>
    /// <param name="titleSource">仅返回应由称号Buff维护的来源。</param>
    /// <returns>真实来源、最早相关期限与全额减常驻的独立原始属性行。</returns>
    public static IEnumerable<(string Key, int Id, long ExpiresAt, KeyValuePair<int, double>[] Attributes)>
        TemporarySuitSources(RoleInfo role, GameConfig config, bool titleSource)
    {
        Dictionary<(int, int), JsonElement> permanent = SuitRules(role, config, true)
            .ToDictionary(rule => (rule.Type, rule.Count), rule => rule.Rule);
        foreach (var full in SuitRules(role, config))
        {
            if (permanent.TryGetValue((full.Type, full.Count), out JsonElement old) &&
                AppearanceConfigHelper.Int(old, "lv") == AppearanceConfigHelper.Int(full.Rule, "lv"))
                continue;
            JsonElement suit = config.Table("zbTitleSuitConfig").GetProperty(
                full.Type.ToString(CultureInfo.InvariantCulture)).GetProperty("suit");
            List<(bool Title, AppearanceActivationInfo State)> temporary = [];
            foreach (JsonElement id in suit[0].EnumerateArray())
                if (role.Game.Dress.Activated.TryGetValue(id.GetInt32(), out var state) &&
                    state.ExpiresAt > 0 && IsActive(role, id.GetInt32()))
                    temporary.Add((false, state));
            foreach (JsonElement id in suit[1].EnumerateArray())
                if (role.Game.Titles.Activated.TryGetValue(id.GetInt32(), out var state) &&
                    state.ExpiresAt > 0 && TitleHelper.IsActive(role, id.GetInt32()))
                    temporary.Add((true, state));
            if (temporary.Count == 0)
                continue;
            var owner = temporary.OrderBy(pair => pair.State.ExpiresAt)
                .ThenBy(pair => pair.Title).ThenBy(pair => pair.State.Id).First();
            if (owner.Title != titleSource)
                continue;
            List<KeyValuePair<int, double>> attributes = [];
            if (full.Rule.TryGetProperty("attr", out JsonElement attrs))
                attributes.AddRange(AppearanceConfigHelper.ReadAttributes(role, attrs));
            // 保留正负两条百分比来源，以便取整严格等于完整套装贡献减旧贡献。
            if (old.ValueKind == JsonValueKind.Object && old.TryGetProperty("attr", out JsonElement oldAttrs))
                attributes.AddRange(AppearanceConfigHelper.ReadAttributes(role, oldAttrs, -1));
            yield return ($"suit:{full.Type}:{full.Count}", owner.State.Id,
                owner.State.ExpiresAt, attributes.ToArray());
        }
    }
}
