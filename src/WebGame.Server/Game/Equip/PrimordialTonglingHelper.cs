using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WebGame.Server;

/// <summary>祖灵通灵套装（122 图腾魂印）：五图腾 128..132 的魂印套装激活、S127/79 全量及属性/技能贡献。</summary>
internal static class PrimordialTonglingHelper
{
    /// <summary>已激活通灵档位的存档键前缀；值固定为 1，与星盘套装 astrolabe:suit: 分开保存。</summary>
    internal const string SuitPrefix = "primordial-tongling:";

    /// <summary>五图腾通灵套装编号范围（PrimordialConfig[1..5].suitType）。</summary>
    internal const int FirstSuitId = 128;
    internal const int LastSuitId = 132;

    /// <summary>皇图霸业系统编号；客户端通灵面板与红点以 isSysOpen(SystemType.Imperial) 为入口门槛。</summary>
    internal const int ImperialSystem = 1104;

    /// <summary>五图腾解封成长类型 240，id 1..5 对应 PrimordialConfig。</summary>
    internal const int TotemActivateType = 240;

    /// <summary>通灵套装技能：生命40%/攻魔道40%、绝防10%/受玩家伤害-6%、真伤12%/对玩家伤害+8%。</summary>
    internal const int LifeSkillId = 1534001;
    internal const int DefenseSkillId = 1534002;
    internal const int TrueDamageSkillId = 1534003;

    private static readonly Regex Markup = new(@"\|C:[^&|]*&T:", RegexOptions.CultureInvariant);
    private static readonly Regex LifeSkill = new(
        @"^生命永久提高(?<life>\d+)%；攻魔道永久提高(?<attack>\d+)%$", RegexOptions.CultureInvariant);
    private static readonly Regex DefenseSkill = new(
        @"^绝对防御永久提高(?<defense>\d+)%；受到玩家的伤害永久降低(?<reduce>\d+)%$",
        RegexOptions.CultureInvariant);
    private static readonly Regex TrueDamageSkill = new(
        @"^真实伤害永久提高(?<trueDamage>\d+)%；对玩家造成的伤害永久提高(?<deal>\d+)%$",
        RegexOptions.CultureInvariant);

    internal static readonly int[] SuitIds = Enumerable.Range(FirstSuitId, LastSuitId - FirstSuitId + 1).ToArray();

    /// <summary>是否为五图腾通灵套装编号。</summary>
    /// <param name="id">套装编号。</param><returns>属于 128..132 时为真。</returns>
    internal static bool IsSuitId(int id) => id is >= FirstSuitId and <= LastSuitId;

    /// <summary>生成与客户端 ZhouTianXingCC 激活数组一致的三元组存档键。</summary>
    /// <param name="id">套装编号。</param><param name="level">魂印品阶门槛 4/5。</param><param name="point">件数门槛 2/4/6/8。</param>
    /// <returns>独立稳定键。</returns>
    internal static string Key(int id, int level, int point) =>
        SuitPrefix + (id * 1000000 + point * 1000 + level).ToString(CultureInfo.InvariantCulture);

    /// <summary>校验客户端 C127/78 请求参数是否为已配置的通灵档位。</summary>
    /// <param name="config">固定客户端配置。</param><param name="id">套装编号。</param><param name="level">品阶门槛。</param><param name="point">件数门槛。</param>
    internal static void ValidateRequest(GameConfig config, int id, int level, int point)
    {
        if (!IsSuitId(id) || !TryRule(config, id, level, point))
            throw new GameplayException("通灵套装激活参数无效。");
    }

    /// <summary>读取角色已保存的通灵激活事实。</summary>
    /// <param name="role">角色事实。</param><param name="id">套装编号。</param><param name="level">品阶门槛。</param><param name="point">件数门槛。</param>
    /// <returns>已激活时为真。</returns>
    internal static bool IsActivated(RoleInfo role, int id, int level, int point) =>
        role.Game.Counters.GetValueOrDefault(Key(id, level, point)) == 1;

    /// <summary>复刻客户端 EquipTypeAttrSystem.getSuitBaseActCount：统计对应 8 槽中品阶达标魂印件数。</summary>
    /// <param name="role">角色穿戴事实。</param><param name="config">固定配置。</param>
    /// <param name="id">通灵套装编号 128..132。</param><param name="level">品阶门槛 4（红品及以上）或 5（金品）。</param>
    /// <returns>满足 itemRank+追加品阶>=level 的已穿戴魂印件数。</returns>
    internal static int ActCount(RoleInfo role, GameConfig config, int id, int level)
    {
        int[] positions = Positions(config, id);
        int count = 0;
        foreach (ItemInfo item in role.Game.Items.Where(item => item.EquipSlot >= 0 &&
                     positions.Contains(item.EquipSlot)))
        {
            JsonElement entry = BagHelper.ItemConfig(config, item.ItemId);
            if (CombatEffectHelper.Number(entry, "itemRank") + AddRank(role, config, item.EquipSlot) >= level)
                count++;
        }
        return count;
    }

    /// <summary>校验通灵档位条件并按客户端红点顺序写入激活事实；已激活直接幂等返回。</summary>
    /// <param name="role">已提交候选角色。</param><param name="config">固定配置。</param>
    /// <param name="id">套装编号。</param><param name="level">品阶门槛。</param><param name="point">件数门槛。</param>
    internal static void Activate(RoleInfo role, GameConfig config, int id, int level, int point)
    {
        ValidateRequest(config, id, level, point);
        if (IsActivated(role, id, level, point))
            return;
        JsonElement target = Rule(config, id, level, point);
        if (CombatEffectHelper.Number(target, "needAct") != 1)
            throw new GameplayException("该通灵档位无需手动激活。");
        if (!role.Game.OpenSystems.Contains(ImperialSystem))
            throw new GameplayException("皇图霸业尚未开启，无法激活通灵套装。");
        int totem = TotemId(config, id);
        if (LevelGrowthHelper.Level(role, TotemActivateType, totem) <= 0)
            throw new GameplayException("请先解封对应祖灵图腾。");
        // 客户端 postTonglingRP 按配置顺序维护 c：前置档位件数不足（c=false）时后续档位红点全部熄灭；
        // 且 onActivateTap 仅允许 canActivate（顺序首个可激活档位）发送 C127/78。
        foreach ((int rowLevel, int rowPoint, JsonElement row) in OrderedRules(config, id))
        {
            bool met = ActCount(role, config, id, rowLevel) >= rowPoint;
            if (rowLevel == level && rowPoint == point)
            {
                if (!met)
                    throw new GameplayException("当前魂印品阶与件数尚未满足该通灵档位。");
                break;
            }
            bool active = CombatEffectHelper.Number(row, "needAct") == 0 || IsActivated(role, id, rowLevel, rowPoint);
            if (!met)
                throw new GameplayException("前置通灵档位魂印条件不足。");
            if (!active)
                throw new GameplayException("请先激活前置通灵档位。");
        }
        role.Game.Counters[Key(id, level, point)] = 1;
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("primordial-tongling", id, 1, role.MapId));
    }

    /// <summary>校验通灵激活存档；键格式、固定配置档位、needAct=1 与对应图腾解封事实必须一致。</summary>
    /// <param name="role">待重算或待保存角色。</param><param name="config">固定配置。</param>
    internal static void Validate(RoleInfo role, GameConfig config)
    {
        foreach ((string key, int value) in role.Game.Counters.Where(pair =>
                     pair.Key.StartsWith(SuitPrefix, StringComparison.Ordinal)))
        {
            if (value != 1 || !int.TryParse(key.AsSpan(SuitPrefix.Length), NumberStyles.None,
                    CultureInfo.InvariantCulture, out int log))
                throw new InvalidDataException("通灵套装激活存档键或数值无效。");
            int id = log / 1000000, point = log % 1000000 / 1000, level = log % 1000;
            JsonElement rule = Rule(config, id, level, point);
            if (CombatEffectHelper.Number(rule, "needAct") != 1)
                throw new InvalidDataException("通灵套装激活存档指向无需激活的档位。");
            if (LevelGrowthHelper.Level(role, TotemActivateType, TotemId(config, id)) <= 0)
                throw new InvalidDataException("通灵套装激活存档缺少对应祖灵图腾解封事实。");
        }
    }

    /// <summary>枚举永久已激活通灵档位，顺序与客户端 127/79 三 int 结构一致。</summary>
    /// <param name="role">角色存档。</param><param name="config">固定档位配置。</param>
    /// <returns>套装编号、品阶门槛与件数门槛。</returns>
    internal static IEnumerable<(int Id, int Level, int Point)> States(RoleInfo role, GameConfig config)
    {
        foreach ((string key, int value) in role.Game.Counters.Where(pair =>
                     pair.Key.StartsWith(SuitPrefix, StringComparison.Ordinal))
                     .OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (value != 1 || !int.TryParse(key.AsSpan(SuitPrefix.Length), NumberStyles.None,
                    CultureInfo.InvariantCulture, out int log))
                throw new InvalidDataException("通灵套装激活存档键或数值无效。");
            int id = log / 1000000, point = log % 1000000 / 1000, level = log % 1000;
            _ = Rule(config, id, level, point);
            yield return (id, level, point);
        }
    }

    /// <summary>当前生效通灵档位属性（已激活且件数仍满足；卸装或掉品阶立即暂停贡献）。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <returns>各生效档位 attrs 原始属性行。</returns>
    internal static IEnumerable<KeyValuePair<int, double>> Attributes(RoleInfo role, GameConfig config) =>
        Effective(role, config).SelectMany(rule => LevelGrowthHelper.Attributes(role, rule));

    /// <summary>当前生效通灵档位的真实技能编号，与 PrimordiaTonglingAttrWin 展示口径一致。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <returns>去重且稳定排序的技能号。</returns>
    internal static int[] SkillIds(RoleInfo role, GameConfig config) => Effective(role, config)
        .Where(rule => rule.TryGetProperty("skills", out _))
        .SelectMany(rule => rule.GetProperty("skills").EnumerateArray())
        .Select(skill => skill.GetInt32()).Distinct().Order().ToArray();

    /// <summary>应用生效通灵套装技能说明中的永久效果；仅在已激活且当前魂印件数仍满足时生效。</summary>
    /// <param name="role">角色事实。</param>
    /// <param name="config">固定配置。</param>
    /// <param name="fixedAttributes">常驻固定属性累计器。</param>
    /// <param name="percent">常驻万分比来源列表。</param>
    /// <param name="finalPercent">最终万分比来源列表；键为目标实际属性号。</param>
    internal static void ApplySkillEffects(RoleInfo role, GameConfig config,
        Dictionary<int, double> fixedAttributes, List<KeyValuePair<int, double>> percent,
        List<KeyValuePair<int, double>> finalPercent)
    {
        foreach (int skill in SkillIds(role, config))
        {
            switch (skill)
            {
                case LifeSkillId:
                {
                    Match match = ParseSkill(config, skill, LifeSkill);
                    RoleAttrHelper.AddSource(fixedAttributes, percent, 54,
                        PercentValue(match.Groups["life"].Value), finalPercent);
                    RoleAttrHelper.AddSource(fixedAttributes, percent, 181,
                        PercentValue(match.Groups["attack"].Value), finalPercent);
                    break;
                }
                case DefenseSkillId:
                {
                    Match match = ParseSkill(config, skill, DefenseSkill);
                    int defense = PercentValue(match.Groups["defense"].Value);
                    // 绝对防御同时由旧属性173与新魂印属性281承载，最终乘区覆盖两者总值。
                    finalPercent.Add(new(173, defense));
                    finalPercent.Add(new(281, defense));
                    // 受到玩家伤害降低沿用现有PK减伤属性94，与PK增伤93在既有伤害入口统一差值结算。
                    RoleAttrHelper.AddSource(fixedAttributes, percent, 94,
                        PercentValue(match.Groups["reduce"].Value), finalPercent);
                    break;
                }
                case TrueDamageSkillId:
                {
                    Match match = ParseSkill(config, skill, TrueDamageSkill);
                    int trueDamage = PercentValue(match.Groups["trueDamage"].Value);
                    // 真实伤害同时由旧172与新魂印属性280承载，最终乘区覆盖两者总值。
                    finalPercent.Add(new(172, trueDamage));
                    finalPercent.Add(new(280, trueDamage));
                    RoleAttrHelper.AddSource(fixedAttributes, percent, 93,
                        PercentValue(match.Groups["deal"].Value), finalPercent);
                    break;
                }
            }
        }
    }

    /// <summary>读取并严格匹配通灵技能说明；缺失或未识别文案拒绝不完整重算。</summary>
    /// <param name="config">固定配置。</param>
    /// <param name="skill">技能编号。</param>
    /// <param name="pattern">对应技能的完整说明模式。</param>
    /// <returns>成功匹配对象。</returns>
    private static Match ParseSkill(GameConfig config, int skill, Regex pattern)
    {
        if (!config.Table("SkillsDescConfig").TryGetProperty(Text(skill), out JsonElement entry) ||
            !entry.TryGetProperty("desc", out JsonElement desc) || desc.ValueKind != JsonValueKind.String)
            throw new InvalidDataException($"通灵技能 {skill} 说明配置缺失。");
        string text = Markup.Replace(desc.GetString() ?? "", "").Replace("|", "", StringComparison.Ordinal);
        Match match = pattern.Match(text);
        if (!match.Success)
            throw new InvalidDataException($"通灵技能 {skill} 说明配置无法识别。");
        return match;
    }

    /// <summary>将技能说明中的整数百分比换算为万分比，严格限制非负且不超过10000%。</summary>
    /// <param name="value">配置文本整数。</param>
    /// <returns>万分比数值。</returns>
    private static int PercentValue(string value)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) ||
            parsed is < 0 or > 10000)
            throw new InvalidDataException("通灵技能百分比数值无效。");
        return parsed * 100;
    }

    /// <summary>按客户端 isSuitEffective 判定生效档位：件数满足且（needAct=0 或已激活）。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <returns>可贡献属性与技能的配置行。</returns>
    private static IEnumerable<JsonElement> Effective(RoleInfo role, GameConfig config)
    {
        foreach (int id in SuitIds)
            foreach ((int level, int point, JsonElement rule) in OrderedRules(config, id))
            {
                if (CombatEffectHelper.Number(rule, "needAct") == 1 && !IsActivated(role, id, level, point))
                    continue;
                if (ActCount(role, config, id, level) < point)
                    continue;
                yield return rule;
            }
    }

    /// <summary>读取该通灵套装按 level、point 升序排列的全部配置档位（客户端 map2Array 顺序）。</summary>
    /// <param name="config">固定配置。</param><param name="id">套装编号。</param>
    /// <returns>品阶门槛、件数门槛与配置行。</returns>
    private static IEnumerable<(int Level, int Point, JsonElement Row)> OrderedRules(GameConfig config, int id)
    {
        if (!IsSuitId(id) || !config.Table("EquipTypeSuitLevelConfig").TryGetProperty(Text(id), out JsonElement levels))
            throw new InvalidDataException($"通灵套装 {id} 档位配置缺失。");
        foreach (JsonProperty level in levels.EnumerateObject()
                     .OrderBy(property => int.Parse(property.Name, CultureInfo.InvariantCulture)))
            foreach (JsonProperty point in level.Value.EnumerateObject()
                         .OrderBy(property => int.Parse(property.Name, CultureInfo.InvariantCulture)))
                yield return (int.Parse(level.Name, CultureInfo.InvariantCulture),
                    int.Parse(point.Name, CultureInfo.InvariantCulture), point.Value);
    }

    /// <summary>读取固定配置行的精准档位；缺失或编号不一致视为坏配置。</summary>
    /// <param name="config">固定配置。</param><param name="id">套装编号。</param><param name="level">品阶门槛。</param><param name="point">件数门槛。</param>
    /// <returns>对应档位配置。</returns>
    private static JsonElement Rule(GameConfig config, int id, int level, int point)
    {
        if (!IsSuitId(id) || level < 1 || point < 1 ||
            !config.Table("EquipTypeSuitLevelConfig").TryGetProperty(Text(id), out JsonElement levels) ||
            !levels.TryGetProperty(Text(level), out JsonElement points) ||
            !points.TryGetProperty(Text(point), out JsonElement row) ||
            CombatEffectHelper.Number(row, "id") != id || CombatEffectHelper.Number(row, "level") != level ||
            CombatEffectHelper.Number(row, "point") != point)
            throw new InvalidDataException($"通灵套装 {id}/{level}/{point} 配置不存在。");
        return row;
    }

    /// <summary>校验配置行是否存在，供请求参数校验使用。</summary>
    /// <param name="config">固定配置。</param><param name="id">套装编号。</param><param name="level">品阶门槛。</param><param name="point">件数门槛。</param>
    /// <returns>存在时为真。</returns>
    private static bool TryRule(GameConfig config, int id, int level, int point)
    {
        try
        {
            _ = Rule(config, id, level, point);
            return true;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>读取 EquipTypeSuitConfig 中该套装的 8 个魂印槽位。</summary>
    /// <param name="config">固定配置。</param><param name="id">套装编号。</param>
    /// <returns>槽位编号数组。</returns>
    private static int[] Positions(GameConfig config, int id)
    {
        if (!config.Table("EquipTypeSuitConfig").TryGetProperty(Text(id), out JsonElement suit) ||
            !suit.TryGetProperty("range", out JsonElement range) || range.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"通灵套装 {id} 槽位范围配置缺失。");
        return range.EnumerateArray().Select(slot => slot.GetInt32()).ToArray();
    }

    /// <summary>读取槽位追加品阶特殊属性（客户端 EquipTypeSlotData.getItemAddRank）；魂印槽无 itemRankAttr 时为0。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param><param name="position">装备槽位。</param>
    /// <returns>追加品阶值。</returns>
    private static int AddRank(RoleInfo role, GameConfig config, int position)
    {
        if (!config.Table("EquipTypeConfig").TryGetProperty(Text(position), out JsonElement slot) ||
            !slot.TryGetProperty("itemRankAttr", out JsonElement attribute) ||
            attribute.ValueKind != JsonValueKind.Number || !attribute.TryGetInt32(out int type) || type <= 0)
            return 0;
        return PrivilegeHelper.SpecialAttributes(role, config).GetValueOrDefault(type);
    }

    /// <summary>由 PrimordialConfig.suitType 反查对应祖灵图腾 id 1..5。</summary>
    /// <param name="config">固定配置。</param><param name="suitId">通灵套装编号。</param>
    /// <returns>祖灵图腾编号。</returns>
    internal static int TotemId(GameConfig config, int suitId)
    {
        foreach (JsonProperty pair in config.Table("PrimordialConfig").EnumerateObject())
            if (CombatEffectHelper.Number(pair.Value, "suitType") == suitId)
                return CombatEffectHelper.Number(pair.Value, "id");
        throw new InvalidDataException($"通灵套装 {suitId} 对应祖灵图腾配置缺失。");
    }

    /// <summary>生成固定文化配置键。</summary>
    /// <param name="value">编号。</param><returns>十进制文本。</returns>
    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);
}
