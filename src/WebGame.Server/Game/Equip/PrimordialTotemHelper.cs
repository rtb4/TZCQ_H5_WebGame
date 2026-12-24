using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>祖灵图腾（122 图腾魂印）成长类型 240..255：解封、强化、升阶与血祭的专属校验和升阶随机属性。</summary>
internal static class PrimordialTotemHelper
{
    /// <summary>解封类型 240，id 1..5 对应 PrimordialConfig 五图腾。</summary>
    internal const int ActivateType = 240;

    /// <summary>首个图腾 id；客户端 PrimordialTotemSys.initLogin 对 240/1 自动发送首次免费解封。</summary>
    internal const int FirstTotemId = 1;

    /// <summary>皇图霸业系统编号；客户端图腾面板与红点以 isSysOpen(SystemType.Imperial) 为入口门槛。</summary>
    internal const int ImperialSystem = 1104;

    /// <summary>五图腾解封 id 上限。</summary>
    internal const int MaxTotemId = 5;

    /// <summary>每个图腾 8 个魂印槽位，241..255 每个成长类型分支 id 1..8 对应 posType 索引。</summary>
    internal const int MaxBranchId = 8;

    /// <summary>升阶（LevelTemplate 242/245/248/251/254）最高 10 级，每级点亮一条 LevelTypeRandAttrConfig 属性。</summary>
    internal const int MaxRandLevel = 10;

    /// <summary>10 条升阶随机属性的位掩码上限（bit0..bit9）。</summary>
    internal const int MaxRandMask = (1 << MaxRandLevel) - 1;

    /// <summary>LevelTypeBaseConfig[240..255] 的全部成长类型。</summary>
    internal static readonly int[] GrowthTypes = Enumerable.Range(ActivateType, 16).ToArray();

    /// <summary>升阶类型：帝江、九婴、穷奇、乘黄、烛龙。客户端 EquipTypeAttrSystem 的 C127/80 只查询这五个类型。</summary>
    internal static readonly int[] UpgradeTypes = [242, 245, 248, 251, 254];

    /// <summary>升阶分支 id 1..8。</summary>
    internal static readonly int[] BranchIds = Enumerable.Range(1, MaxBranchId).ToArray();

    /// <summary>是否为祖灵图腾 240..255 成长类型。</summary>
    /// <param name="type">成长类型。</param><returns>属于 240..255 时为真。</returns>
    internal static bool IsGrowthType(int type) => type is >= ActivateType and <= 255;

    /// <summary>是否为五图腾升阶类型。</summary>
    /// <param name="type">成长类型。</param><returns>属于 242/245/248/251/254 时为真。</returns>
    internal static bool IsUpgradeType(int type) => UpgradeTypes.Contains(type);

    /// <summary>生成本地升阶随机属性位掩码的计数键；与 level-system 等级事实同存档。</summary>
    /// <param name="type">升阶类型。</param><param name="id">槽位索引 1..8。</param><returns>独立稳定键。</returns>
    internal static string RandKey(int type, int id) => $"primordial-rand:{type}:{id}";

    /// <summary>校验祖灵图腾升级入口：240/1 与客户端登录自动解封对齐免系统门槛，其余需皇图霸业 1104 开放；
    /// 并按客户端 PrimordialTabPanel 依次解封及仅对已解封图腾开放成长页签的规则校验前置。</summary>
    /// <param name="role">候选角色事实。</param><param name="config">固定客户端配置。</param>
    /// <param name="type">成长类型 240..255。</param><param name="id">分支 id。</param><param name="costType">客户端消耗方式。</param>
    internal static void RequireAccess(RoleInfo role, GameConfig config, int type, int id, int costType)
    {
        if (!IsGrowthType(type) || costType != 1)
            throw new GameplayException("祖灵图腾成长方式无效。");
        int maxId = type == ActivateType ? MaxTotemId : MaxBranchId;
        if (id < 1 || id > maxId ||
            !LevelGrowthHelper.Branches(config, type).TryGetProperty(Text(id), out _))
            throw new GameplayException("祖灵图腾分支无效。");
        // 客户端 PrimordialTotemSys.initLogin 在登录后收到 240 列表即自动请求 240/1 cost1，配置为空成本；
        // 若这里强制 1104 开放会让未开皇图霸业的角色每次登录报错，故首个图腾解封与客户端行为保持一致。
        if (type == ActivateType && id == FirstTotemId)
            return;
        if (!role.Game.OpenSystems.Contains(ImperialSystem))
            throw new GameplayException("皇图霸业尚未开启，无法提升祖灵图腾。");
        if (type == ActivateType)
        {
            // 客户端 PrimordialTabPanel.getUnlockableTotemIndex/isUnlockableTotem/canSelectTotem 只允许
            // 配置顺序中第一个未解封图腾解封；HelpInfoConfig[278]"部分图腾需要先解封上一个图腾后，方可依次解封"。
            if (id > FirstTotemId && LevelGrowthHelper.Level(role, ActivateType, id - 1) <= 0)
                throw new GameplayException("请先按顺序解封前一个祖灵图腾。");
            return;
        }
        // 客户端 getActivateData/isTotemActivated 仅对已解封图腾展示强化(241/244/...)、升阶(242/245/...)与
        // 血祭(243/246/...)页签；对应关系取 PrimordialConfig[totemId].levelType 固定配置。
        int totemId = TotemIdOfType(config, type);
        if (LevelGrowthHelper.Level(role, ActivateType, totemId) <= 0)
            throw new GameplayException("请先解封对应的祖灵图腾。");
    }

    /// <summary>按 PrimordialConfig[totemId].levelType 反查 241..255 成长类型所属的图腾编号。</summary>
    /// <param name="config">固定客户端配置。</param><param name="type">成长类型 241..255。</param>
    /// <returns>图腾编号 1..5。</returns>
    private static int TotemIdOfType(GameConfig config, int type)
    {
        JsonElement totems = config.Table("PrimordialConfig");
        foreach (JsonProperty totem in totems.EnumerateObject())
        {
            if (!int.TryParse(totem.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int totemId) ||
                totemId is < FirstTotemId or > MaxTotemId ||
                !totem.Value.TryGetProperty("levelType", out JsonElement levelTypes) ||
                levelTypes.ValueKind != JsonValueKind.Array ||
                !totem.Value.TryGetProperty("id", out JsonElement declared) ||
                !declared.TryGetInt32(out int declaredId) || declaredId != totemId)
                throw new InvalidDataException("祖灵图腾配置缺少标准成长类型映射。");
            if (levelTypes.EnumerateArray().Any(value => value.TryGetInt32(out int mapped) && mapped == type))
                return totemId;
        }
        throw new InvalidDataException("祖灵图腾成长类型未映射到固定配置图腾。");
    }

    /// <summary>校验升阶随机属性存档；键格式、类型、位范围和点亮数量必须与当前等级一致。</summary>
    /// <param name="role">待重算或待保存角色。</param><param name="config">固定客户端配置。</param>
    internal static void Validate(RoleInfo role, GameConfig config)
    {
        foreach ((string key, int value) in role.Game.Counters.Where(pair =>
                     pair.Key.StartsWith("primordial-rand:", StringComparison.Ordinal)))
        {
            string[] parts = key.Split(':');
            if (parts.Length != 3 || !int.TryParse(parts[1], out int type) || !int.TryParse(parts[2], out int id) ||
                !IsUpgradeType(type) || id < 1 || id > MaxBranchId || value < 0 || value > MaxRandMask)
                throw new InvalidDataException("祖灵图腾升阶随机属性存档键或数值无效。");
            int level = LevelGrowthHelper.Level(role, type, id);
            if (level is < 0 or > MaxRandLevel || BitOperations.PopCount((uint)value) != level)
                throw new InvalidDataException("祖灵图腾升阶随机属性数量与等级不一致。");
            JsonElement entries = RandEntries(config, type, id);
            for (int index = 1; index <= MaxRandLevel; index++)
                if ((value & (1 << (index - 1))) != 0 && !entries.TryGetProperty(Text(index), out _))
                    throw new InvalidDataException("祖灵图腾升阶随机属性编号不在固定配置中。");
        }
    }

    /// <summary>升阶成功时按新等级层 randAttrWeight 从尚未点亮的固定属性中随机点亮一条并写入同一候选存档。</summary>
    /// <param name="role">升级事务候选角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="type">成长类型。</param><param name="id">槽位索引。</param><param name="level">升级后的新等级。</param>
    /// <returns>本次新点亮的属性编号；非升阶类型返回 0。</returns>
    internal static int OnUpgraded(RoleInfo role, GameConfig config, int type, int id, int level)
    {
        if (!IsUpgradeType(type))
            return 0;
        if (level is < 1 or > MaxRandLevel)
            throw new InvalidDataException("祖灵图腾升阶等级超出固定配置。");
        JsonElement levels = LevelGrowthHelper.Branches(config, type).GetProperty(Text(id));
        if (!levels.TryGetProperty(Text(level), out JsonElement next) ||
            !next.TryGetProperty("randAttrWeight", out JsonElement weightRows))
            throw new InvalidDataException("祖灵图腾升阶随机属性权重缺失。");
        int[] weights = weightRows.EnumerateArray().Select(row => row.GetInt32()).ToArray();
        int mask = role.Game.Counters.GetValueOrDefault(RandKey(type, id));
        if (mask < 0 || mask > MaxRandMask)
            throw new InvalidDataException("祖灵图腾升阶随机属性存档无效。");
        List<(int Index, int Weight)> candidates = [];
        foreach (JsonProperty entry in RandEntries(config, type, id).EnumerateObject())
        {
            if (!int.TryParse(entry.Name, out int index) || index < 1 || index > MaxRandLevel ||
                !entry.Value.TryGetProperty("index", out JsonElement declared) || declared.GetInt32() != index)
                throw new InvalidDataException("祖灵图腾升阶随机属性配置编号无效。");
            if ((mask & (1 << (index - 1))) != 0)
                continue;
            int weight = index <= weights.Length ? weights[index - 1] : 0;
            if (weight > 0)
                candidates.Add((index, weight));
        }
        if (candidates.Count == 0)
            throw new InvalidDataException("祖灵图腾升阶随机属性没有可用候选。");
        int total = candidates.Sum(row => row.Weight);
        int roll = Random.Shared.Next(total);
        int chosen = 0;
        foreach ((int Index, int Weight) row in candidates.OrderBy(row => row.Index))
        {
            if (roll < row.Weight)
            {
                chosen = row.Index;
                break;
            }
            roll -= row.Weight;
        }
        if (chosen == 0)
            throw new InvalidDataException("祖灵图腾升阶随机属性抽取失败。");
        role.Game.Counters[RandKey(type, id)] = mask | (1 << (chosen - 1));
        return chosen;
    }

    /// <summary>读取已点亮的升阶属性编号（升序），供 S127/80 与属性重算使用。</summary>
    /// <param name="role">角色事实。</param><param name="type">升阶类型。</param><param name="id">槽位索引。</param>
    /// <returns>已点亮编号数组。</returns>
    internal static int[] RandIndexes(RoleInfo role, int type, int id)
    {
        if (!IsUpgradeType(type) || id < 1 || id > MaxBranchId)
            return [];
        int mask = role.Game.Counters.GetValueOrDefault(RandKey(type, id));
        if (mask < 0 || mask > MaxRandMask)
            throw new InvalidDataException("祖灵图腾升阶随机属性存档无效。");
        return Enumerable.Range(1, MaxRandLevel).Where(index => (mask & (1 << (index - 1))) != 0).ToArray();
    }

    /// <summary>读取已点亮升阶随机属性的当前属性来源，叠加到祖灵图腾常驻属性。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定客户端配置。</param>
    /// <param name="type">成长类型。</param><param name="id">分支索引。</param><returns>已点亮属性的原始键值。</returns>
    internal static IEnumerable<KeyValuePair<int, double>> RandAttributes(RoleInfo role, GameConfig config,
        int type, int id)
    {
        if (!IsUpgradeType(type))
            yield break;
        int[] indexes = RandIndexes(role, type, id);
        if (indexes.Length == 0)
            yield break;
        JsonElement entries = RandEntries(config, type, id);
        foreach (int index in indexes)
            foreach (KeyValuePair<int, double> attribute in LevelGrowthHelper.Attributes(role,
                         entries.GetProperty(Text(index))))
                yield return attribute;
    }

    /// <summary>读取升阶随机属性配置的指定类型与分支条目。</summary>
    /// <param name="config">固定客户端配置。</param><param name="type">升阶类型。</param><param name="id">分支索引。</param>
    /// <returns>编号到属性条目的配置对象。</returns>
    private static JsonElement RandEntries(GameConfig config, int type, int id)
    {
        if (!config.Table("LevelTypeRandAttrConfig").TryGetProperty(Text(type), out JsonElement types) ||
            !types.TryGetProperty(Text(id), out JsonElement entries))
            throw new InvalidDataException("祖灵图腾升阶随机属性配置缺失。");
        return entries;
    }

    /// <summary>生成固定文化配置键。</summary>
    /// <param name="value">编号。</param><returns>十进制文本。</returns>
    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);
}
