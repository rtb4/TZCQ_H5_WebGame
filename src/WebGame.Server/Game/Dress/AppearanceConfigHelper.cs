using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WebGame.Server;

/// <summary>固定客户端衣柜配置索引，收集规则与角色可变事实分离。</summary>
internal sealed class AppearanceConfigCache
{
    private static readonly ConditionalWeakTable<GameConfig, AppearanceConfigCache> Caches = new();
    /// <summary>装扮配置按准确ID索引。</summary>
    public readonly Dictionary<int, JsonElement> Dresses;
    /// <summary>称号配置按准确ID索引。</summary>
    public readonly Dictionary<int, JsonElement> Titles;
    /// <summary>携带useArg准确外观ID的道具索引，不从名称推测。</summary>
    public readonly Dictionary<int, (bool Title, int Id)> Items = [];
    /// <summary>坐骑道具（jumpUse.type=8,jump=562）到pos=15坐骑装扮的索引，只收录唯一可判定的映射。</summary>
    public readonly Dictionary<int, int> MountItems = [];

    /// <summary>一次性索引衣柜、称号及真实使用道具，不在角色时钟中扫描全部物品。</summary>
    /// <param name="config">已钉住版本的配置。</param>
    private AppearanceConfigCache(GameConfig config)
    {
        Dresses = config.Table("ZhuangBanId").EnumerateObject()
            .ToDictionary(pair => int.Parse(pair.Name, CultureInfo.InvariantCulture), pair => pair.Value);
        Titles = config.Table("TitleConf").EnumerateObject()
            .ToDictionary(pair => int.Parse(pair.Name, CultureInfo.InvariantCulture), pair => pair.Value);
        foreach (JsonProperty pair in config.Table("ItemConfig").EnumerateObject())
        {
            JsonElement item = pair.Value;
            int useType = AppearanceConfigHelper.Int(item, "useType");
            if (useType is not (2 or 36 or 37 or 43) ||
                !item.TryGetProperty("useArg", out JsonElement argument) ||
                argument.ValueKind != JsonValueKind.Object)
                continue;
            int id = AppearanceConfigHelper.Int(argument, "id");
            if ((useType == 2 ? Titles : Dresses).ContainsKey(id))
                Items.Add(int.Parse(pair.Name, CultureInfo.InvariantCulture), (useType == 2, id));
        }
        // 坐骑道具：useType=0，靠 jumpUse 打开坐骑面板(MountPanel,562)，id 是 MountConfig 坐骑编号。
        // 客户端这批编号（如22~26）在 MountConfig 缺项时连界面都跳不过去，只能由服务端按装扮激活。
        foreach (JsonProperty pair in config.Table("ItemConfig").EnumerateObject())
        {
            JsonElement item = pair.Value;
            if (!item.TryGetProperty("jumpUse", out JsonElement jump) || jump.ValueKind != JsonValueKind.Object ||
                AppearanceConfigHelper.Int(jump, "type") != 8 || AppearanceConfigHelper.Int(jump, "jump") != 562)
                continue;
            int dress = MountDress(config, AppearanceConfigHelper.Int(jump, "id"),
                AppearanceConfigHelper.String(item, "name"));
            if (dress > 0)
                MountItems[int.Parse(pair.Name, CultureInfo.InvariantCulture)] = dress;
        }
    }

    /// <summary>把坐骑编号解析为唯一的pos=15装扮；先按MountConfig外观资源，再按去掉标签的坐骑名。</summary>
    /// <param name="config">固定配置。</param><param name="mountId">MountConfig编号。</param>
    /// <param name="itemName">道具名称。</param><returns>唯一命中的装扮编号，零表示无法判定。</returns>
    private int MountDress(GameConfig config, int mountId, string itemName)
    {
        if (config.TryEntry("MountConfig", mountId, out JsonElement mount) &&
            AppearanceConfigHelper.String(mount, "mountFile") is { Length: > 0 } resource)
        {
            int[] byResource = Dresses.Where(pair => AppearanceConfigHelper.Int(pair.Value, "pos") == 15 &&
                AppearanceConfigHelper.String(pair.Value, "res") == resource)
                .Select(pair => pair.Key).ToArray();
            if (byResource.Length == 1)
                return byResource[0];
        }
        string key = NormalizeMountName(itemName);
        if (key.Length == 0)
            return 0;
        int[] byName = Dresses.Where(pair => AppearanceConfigHelper.Int(pair.Value, "pos") == 15 &&
            NormalizeMountName(AppearanceConfigHelper.String(pair.Value, "name")) == key)
            .Select(pair => pair.Key).ToArray();
        return byName.Length == 1 ? byName[0] : 0;
    }

    /// <summary>去掉【神明】这类标签与δ前缀，仅用于同名坐骑的唯一比对。</summary>
    /// <param name="name">道具或装扮名称。</param><returns>归一化名称。</returns>
    private static string NormalizeMountName(string name) => string.IsNullOrEmpty(name) ? ""
        : Regex.Replace(name, "[【\\[][^】\\]]*[】\\]]", "").Replace("δ", "").Replace(" ", "")
            .Replace("\u3000", "").Trim();

    /// <summary>取得随宿主配置共享的不可变索引。</summary>
    /// <param name="config">固定配置。</param><returns>本配置对应的索引。</returns>
    public static AppearanceConfigCache For(GameConfig config) => Caches.GetValue(config, value => new(value));
}

/// <summary>装扮与称号共用的配置读取、原始属性贡献及限时Buff同步。</summary>
internal static class AppearanceConfigHelper
{
    /// <summary>读取可选整数；仅缺字段为零，错误类型不能降级。</summary>
    /// <param name="entry">配置记录。</param><param name="field">准确字段。</param>
    /// <returns>字段值或零。</returns>
    public static int Int(JsonElement entry, string field) =>
        entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(field, out JsonElement value)
            ? value.GetInt32() : 0;

    /// <summary>读取可选字符串；缺字段或类型不符返回空串。</summary>
    /// <param name="entry">配置记录。</param><param name="field">准确字段。</param>
    /// <returns>字段字符串或空串。</returns>
    public static string String(JsonElement entry, string field) =>
        entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(field, out JsonElement value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    /// <summary>读取准确等级；不可升级的初始等级使用基础配置，非法已支付等级直接拒绝。</summary>
    /// <param name="config">固定配置。</param><param name="title">是否称号。</param>
    /// <param name="id">外观编号。</param><param name="level">当前已支付等级。</param>
    /// <returns>等级配置，缺项为Undefined。</returns>
    public static JsonElement Level(GameConfig config, bool title, int id, int level)
    {
        // 等级表以万计，改用主键索引；直接 TryGetProperty 是线性扫描，属性重算会累积上百毫秒。
        if (!config.TryEntry(title ? "TitleLevelUpConfig" : "ZhuangBanLevelUp", id, out JsonElement group))
        {
            if (level != 1)
                throw new InvalidDataException($"不可升级外观 {id} 的等级 {level} 无效。");
            return default;
        }
        // 等级事实不能静默降回初始配置，避免坏存档获得不一致的属性和技能。
        if (!group.TryGetProperty(level.ToString(CultureInfo.InvariantCulture), out JsonElement row))
            throw new InvalidDataException($"外观 {id} 的等级 {level} 未配置。");
        return row;
    }

    /// <summary>读取当前等级的公开属性说明，UI明确数值优先于旧配置缺项。</summary>
    /// <param name="role">当前角色职业。</param><param name="entry">初始记录。</param>
    /// <param name="level">当前等级记录。</param><param name="title">初始称号使用attrs字段。</param>
    /// <returns>未提前合并或放大的独立原始来源。</returns>
    public static KeyValuePair<int, double>[] Attributes(RoleInfo role, JsonElement entry,
        JsonElement level = default, bool title = false)
    {
        JsonElement effective = level.ValueKind == JsonValueKind.Object &&
            level.TryGetProperty("attr", out _) ? level : entry;
        KeyValuePair<int, double>[] original = effective.TryGetProperty(
            title && effective.Equals(entry) ? "attrs" : "attr", out JsonElement raw)
            ? ReadAttributes(role, raw) : [];
        List<KeyValuePair<int, double>> visible = [];
        JsonElement descriptions = level.ValueKind == JsonValueKind.Object &&
            level.TryGetProperty("titleAttr", out _) ? level : entry;
        // UI覆盖同一目标的配置值，仍保留仅在attr里声明的战斗和掉落字段。
        if (descriptions.TryGetProperty("titleAttr", out JsonElement sections) &&
            sections.ValueKind == JsonValueKind.Array && sections.GetArrayLength() > 0)
        {
            foreach (JsonElement section in sections.EnumerateArray())
                if (section.TryGetProperty("content", out JsonElement content))
                    visible.AddRange(ReadAttributes(role, content));
        }
        if (visible.Count == 0)
            return original;
        KeyValuePair<int, double>[] declared = visible.SelectMany(AtomicAttributes).ToArray();
        HashSet<int> overridden = declared.Select(pair => pair.Key).ToHashSet();
        return original.SelectMany(AtomicAttributes).Where(pair => !overridden.Contains(pair.Key))
            .Concat(declared).ToArray();
    }

    /// <summary>把组合固定或比例属性拆为等价原始行，以便UI仅覆盖自己明确描述的目标。</summary>
    /// <param name="attribute">一条配置属性。</param><returns>不改变逐来源取整结果的等价属性行。</returns>
    private static IEnumerable<KeyValuePair<int, double>> AtomicAttributes(KeyValuePair<int, double> attribute)
    {
        int[] targets = attribute.Key switch
        {
            16 => [4, 5], 17 => [6, 7], 18 => [8, 9], 19 => [10, 11], 20 => [12, 13],
            21 => [10, 11, 12, 13], 179 => [4, 6, 8], 180 => [5, 7, 9],
            14 => [10, 12], 15 => [11, 13], 60 => [58, 59], 181 => [55, 56, 57],
            654 => [54, 55, 56, 57, 58, 59], 206 => [204, 205],
            207 => [200, 201, 202, 203, 204, 205], 208 => [201, 202, 203], _ => [attribute.Key]
        };
        return targets.Select(type => new KeyValuePair<int, double>(type, attribute.Value));
    }

    /// <summary>按客户端getAttrWithRoleId追加职业与公共分支，数组保持逐条来源。</summary>
    /// <param name="role">当前角色。</param><param name="node">属性数组或0/职业索引。</param>
    /// <param name="factor">显式成长层数或有符号差分倍数。</param>
    /// <returns>未提前合并的原始属性。</returns>
    public static KeyValuePair<int, double>[] ReadAttributes(RoleInfo role, JsonElement node, double factor = 1)
    {
        List<KeyValuePair<int, double>> result = [];
        if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement row in node.EnumerateArray())
            {
                int type = row.GetProperty("type").GetInt32();
                double value = row.GetProperty("value").GetDouble() * factor;
                if (type <= 0 || !double.IsFinite(value))
                    throw new InvalidDataException("装扮属性配置编号或数值无效。");
                result.Add(new(type, value));
            }
        }
        else if (node.ValueKind == JsonValueKind.Object)
            foreach (string key in new[] { role.Job.ToString(CultureInfo.InvariantCulture), "0" }.Distinct())
                if (node.TryGetProperty(key, out JsonElement branch))
                    result.AddRange(ReadAttributes(role, branch, factor));
        return result.ToArray();
    }

    /// <summary>按配置选择当前职业及公共技能，禁止将预览等级技能提前授予。</summary>
    /// <param name="role">角色职业。</param><param name="entry">准确当前配置。</param>
    /// <returns>真实SkillsConfig编号。</returns>
    public static IEnumerable<int> Skills(RoleInfo role, JsonElement entry)
    {
        if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("skillId", out JsonElement node))
            yield break;
        if (node.ValueKind == JsonValueKind.Object)
        {
            foreach (string key in new[] { "0", role.Job.ToString(CultureInfo.InvariantCulture) }.Distinct())
                if (node.TryGetProperty(key, out JsonElement values))
                    foreach (JsonElement value in values.EnumerateArray())
                        yield return value.GetInt32();
        }
        else if (node.ValueKind == JsonValueKind.Array)
            foreach (JsonElement value in node.EnumerateArray())
                yield return value.GetInt32();
    }

    /// <summary>为幻化或激活验证角色限制；不从说明名称推断职业。</summary>
    /// <param name="role">候选角色。</param><param name="config">解析实穿装备品阶的固定配置。</param>
    /// <param name="entry">准确装扮配置。</param>
    public static void Check(RoleInfo role, GameConfig config, JsonElement entry)
    {
        // 装扮与物品共用真实表现属性条件，不把装备品阶缺少配置当作条件不支持。
        BagHelper.CheckPropertyLimits(role, entry, config);
        int job = Int(entry, "roletype");
        if (job > 0 && job != role.Job)
            throw new GameplayException("该装扮不属于当前职业。");
    }

    /// <summary>选择UI展示的第一种足额激活材料，配置cost数组各项为替代方案；主背包和乾坤袋可用。</summary>
    /// <param name="role">未扣费候选。</param><param name="costs">替代成本列表。</param>
    /// <returns>准确的一种物品成本。</returns>
    public static RewardInfo ChooseCost(RoleInfo role, JsonElement costs)
    {
        // 选材统计与统一扣物器保持相同容器范围，仓库材料不能垫付激活。
        foreach (RewardInfo cost in RewardHelper.Read(costs))
            // 快捷容器与客户端getGoodsCount一致，装扮材料放在快捷栏时也能激活。
            if (cost.Type == 1 && cost.Count > 0 && role.Game.Items.Where(item =>
                    item.BagType is 1 or 2 or 8 && item.EquipSlot < 0 && item.ItemId == cost.Id)
                    .Sum(item => (long)item.Count) >= cost.Count)
                return cost;
        throw new GameplayException("装扮激活材料不足。");
    }

    /// <summary>取道具显式期限，缺少期限才使用外观配置期限。</summary>
    /// <param name="item">真正消耗的物品，允许Undefined。</param><param name="entry">外观配置。</param>
    /// <param name="title">是否使用称号keepTime字段。</param><returns>零为永久，否则为秒。</returns>
    public static int Duration(JsonElement item, JsonElement entry, bool title = false)
    {
        if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("useArg", out JsonElement argument) &&
            argument.ValueKind == JsonValueKind.Object && argument.TryGetProperty("time", out JsonElement time))
            return time.GetInt32();
        return Int(entry, title ? "keepTime" : "invalidtime");
    }

    /// <summary>创建或续期已验证外观事实；永久激活重复请求不消耗材料。</summary>
    /// <param name="activated">外观持有集合。</param><param name="permanent">永久清单。</param>
    /// <param name="acquired">历史唯一获得清单。</param><param name="id">准确编号。</param>
    /// <param name="duration">本次激活时长，零为永久。</param>
    /// <returns>本角色首次获得此编号时为true。</returns>
    public static bool Activate(Dictionary<int, AppearanceActivationInfo> activated, HashSet<int> permanent,
        HashSet<int> acquired, int id, int duration)
    {
        if (duration < 0)
            throw new InvalidDataException("外观激活期限不可为负。");
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (activated.TryGetValue(id, out AppearanceActivationInfo? state) &&
            (state.ExpiresAt == 0 || state.ExpiresAt > now))
        {
            if (state.ExpiresAt == 0)
                throw new GameplayException("该外观已经永久激活。");
            state.ExpiresAt = duration == 0 ? 0 : checked(Math.Max(now, state.ExpiresAt) + duration);
        }
        else
        {
            state = new AppearanceActivationInfo
            {
                Id = id, ActivatedAt = now, ExpiresAt = duration == 0 ? 0 : checked(now + duration)
            };
            activated[id] = state;
        }
        if (state.ExpiresAt == 0)
            permanent.Add(id);
        return acquired.Add(id);
    }

    /// <summary>按独立原始属性行同步限时Buff，不在衣柜中累加缓存面板。</summary>
    /// <param name="role">候选角色。</param><param name="prefix">dress或title来源前缀。</param>
    /// <param name="sources">来源、期限及未提前合并的属性行。</param>
    public static void SynchronizeBuffs(RoleInfo role, string prefix,
        IEnumerable<(string Key, int Id, long ExpiresAt, KeyValuePair<int, double>[] Attributes)> sources)
    {
        HashSet<string> wanted = [];
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        foreach ((string sourceKey, int id, long expiresAt, KeyValuePair<int, double>[] attributes) in sources)
            for (int index = 0; index < attributes.Length; index++)
            {
                string key = $"{prefix}:{id}:{sourceKey}:{index}";
                wanted.Add(key);
                Dictionary<int, double> fixedValues = [];
                List<KeyValuePair<int, double>> percent = [];
                RoleAttrHelper.AddSource(fixedValues, percent, attributes[index].Key, attributes[index].Value);
                BuffInfo buff = new()
                {
                    Key = key, Kind = BuffKind.Attribute, SourceKind = BuffSourceKind.System, SourceId = id,
                    StartedAtUnixMilliseconds = Math.Min(now, checked(expiresAt * 1000 - 1)),
                    ExpiresAtUnixMilliseconds = checked(expiresAt * 1000),
                    FixedAttributes = fixedValues, PercentAttributes = percent.ToDictionary(pair => pair.Key,
                        pair => pair.Value)
                };
                // 同键可因升星或续时改变贡献，直接替换本候选的来源，不让幂等Add吞掉更新。
                if (!role.Game.Buffs.TryGetValue(key, out BuffInfo? old) ||
                    old.ExpiresAtUnixMilliseconds != buff.ExpiresAtUnixMilliseconds ||
                    !old.FixedAttributes.OrderBy(pair => pair.Key).SequenceEqual(fixedValues.OrderBy(pair => pair.Key)) ||
                    !old.PercentAttributes.OrderBy(pair => pair.Key).SequenceEqual(
                        buff.PercentAttributes.OrderBy(pair => pair.Key)))
                    role.Game.Buffs[key] = buff;
            }
        foreach (string key in role.Game.Buffs.Keys.Where(key =>
                     key.StartsWith(prefix + ":", StringComparison.Ordinal) && !wanted.Contains(key)).ToArray())
            role.Game.Buffs.Remove(key);
    }

    /// <summary>为已激活外观初始化对应配置的成长条目，不将未知玩法提前算作已完成。</summary>
    /// <param name="config">固定配置。</param><param name="entry">外观初始配置。</param>
    /// <param name="growth">外观独立成长字典。</param>
    public static void InitializeGrowth(GameConfig config, JsonElement entry,
        Dictionary<int, AppearanceGrowthInfo> growth)
    {
        int group = Int(entry, "index");
        if (group <= 0)
            return;
        if (config.TryEntry("TaskTemplateConfig", group,
                out JsonElement templates))
            foreach (JsonProperty pair in templates.EnumerateObject())
            {
                int index = Int(pair.Value, "index");
                growth.TryAdd(index, new AppearanceGrowthInfo { Index = index });
            }
        // AddUp与Template使用不同索引空间，存档用Int32最大值隔离现代累计任务。
        if (!config.TryEntry("TaskTemplateConfig", group, out _) &&
            config.TryEntry("TaskTemplateAddUpConfig", group,
                out _))
            growth.TryAdd(int.MaxValue, new AppearanceGrowthInfo { Index = int.MaxValue });
    }

    /// <summary>从已兑换层数重建成长属性，期限外观的成长随其有效来源结算。</summary>
    /// <param name="role">当前角色。</param><param name="config">固定配置。</param>
    /// <param name="entry">外观初始配置。</param><param name="growth">已保存成长。</param>
    /// <returns>未提前结算的成长属性行。</returns>
    public static IEnumerable<KeyValuePair<int, double>> GrowthAttributes(RoleInfo role, GameConfig config,
        JsonElement entry, Dictionary<int, AppearanceGrowthInfo>? growth)
    {
        if (growth is null)
            yield break;
        int group = Int(entry, "index");
        foreach (AppearanceGrowthInfo state in growth.Values.Where(state => state.Level > 0).OrderBy(state => state.Index))
        {
            JsonElement row = default;
            if (state.Index == int.MaxValue)
                config.TryEntry("TaskTemplateAddUpConfig", group, out row);
            else if (config.TryEntry("TaskTemplateConfig", group, out JsonElement templates))
                templates.TryGetProperty(state.Index.ToString(CultureInfo.InvariantCulture), out row);
            if (row.ValueKind == JsonValueKind.Object && row.TryGetProperty("taskAttrs", out JsonElement attributes))
                foreach (KeyValuePair<int, double> attribute in state.Index == int.MaxValue
                             ? ReadAttributes(role, attributes, state.Level)
                             : AppearanceGrowthHelper.TemplateAttributes(role, attributes, state.Level))
                    yield return attribute;
        }
    }
}
