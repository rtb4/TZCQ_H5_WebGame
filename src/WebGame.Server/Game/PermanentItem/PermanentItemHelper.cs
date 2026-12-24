using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>按固定客户端道具说明保存永久成长来源；只变更调用方的独立候选，不访问网络或数据库。</summary>
internal static class PermanentItemHelper
{
    private static readonly Dictionary<int, (int Type, double Value)[]> FixedRules = CreateRules();
    private static readonly HashSet<int> RandomIds = [119128, 301207, 301208, 301209, 360103, 360116, 360117];
    private static readonly HashSet<int> OnceIds =
    [
        119132, 119133, 300301, 300302, 300303, 300304, 270417, 279916, 279917, 279918, 279919, 279920,
        10091, 10092, 10093, 10094, 10095, 10923, 10924, 10925, 10926, 10927, 10928, 10929,
        10930, 10931, 10932, 10933, 21227, 21228, 21229
    ];

    /// <summary>登记实际配置与UI已经给出完整数值的永久道具，不按模糊名称开放未知物品。</summary>
    /// <returns>真实物品编号到普通属性贡献；专属倍率由规则帮助器消费。</returns>
    private static Dictionary<int, (int Type, double Value)[]> CreateRules()
    {
        Dictionary<int, (int Type, double Value)[]> rules = [];
        // 百分比以万分比存储，每次使用仍作为独立来源交给统一重算。
        foreach ((int id, int percent) in new (int, int)[]
        {
            (119099,40),(119100,50),(119101,5),(119102,10),(119103,15),(119104,20),(119105,25),
            (119106,30),(119129,8),(119146,38),(119157,50),(119158,80),(119171,1),(119172,2),
            (119173,3),(119215,6),(119220,12),(119225,18),(119230,30),(119235,8),(119241,16),
            (119247,24),(119253,40),(119259,10),(119264,20),(119269,30),(119274,50)
        })
            rules[id] = [(181, percent * 100)];
        foreach ((int id, int percent) in new (int, int)[]
        {
            (119107,10),(119108,20),(119109,30),(119110,40),(119111,50),(119130,16),(119148,66),
            (119159,80),(119160,100),(119164,15),(119174,1),(119175,2),(119176,3),(119177,5),
            (119217,6),(119222,12),(119227,18),(119232,30),(119237,8),(119243,16),(119249,24),
            (119255,40),(119261,10),(119266,20),(119271,30),(119276,50)
        })
            rules[id] = [(54, percent * 100)];
        foreach ((int id, int percent) in new (int, int)[]
        {
            (119124,1),(119184,20),(119238,8),(119244,16),(119250,24),(119256,40),(119262,10),
            (119267,20),(119272,30),(119277,50),(300113,100)
        })
            rules[id] = [(69, percent * 100)];
        foreach ((int id, int value) in new (int, int)[]
        {
            (119112,10000),(119113,30000),(119114,50000),(119115,100000),(119116,150000),
            (119117,200000),(119118,300000),(119119,500000),(119120,800000),(119121,1000000),
            (119122,1200000),(119123,2000000),(119137,20000),(119138,600000),(119156,1000),
            (119161,1500000),(119162,2500000),(119163,3000000),(300114,100000),(300115,60000),
            (300116,20000),(300121,200000)
        })
            rules[id] = [(68, value)];
        foreach ((int id, int percent) in new (int, int)[]
        {
            (119125,10),(119126,20),(119127,100),(119178,1),(119179,5),(119180,10),(119183,50),
            (21132,200)
        })
            rules[id] = [(70, percent * 100)];
        // 451105（刀刀爆）是随机buff宝箱开出的15天极品buff，由TeQuan 438限时特权与BuffHelper掉率加成处理；
        // 这里保留空规则仅用于兼容旧存档中已存在的PermanentItems.Uses[451105]，不再贡献永久属性也不开放永久使用。
        rules[451105] = [];
        foreach ((int id, int percent) in new (int, int)[]
        {
            (119147,38),(119216,6),(119221,12),(119226,18),(119231,30),(119236,8),(119242,16),
            (119248,24),(119254,40),(119260,10),(119265,20),(119270,30),(119275,50)
        })
            rules[id] = [(60, percent * 100)];
        rules[119131] = [(181, 2000), (54, 2000)];
        rules[119132] = [(181, 5000), (60, 5000), (54, 5000)];
        rules[119133] = [];
        rules[119151] = Basic(8888, 8888, 3888, 3888, 88888);
        foreach (int id in new[] { 119134, 119135, 119136 })
            rules[id] = Basic(20000, 20000, 10000, 10000, 1200000);
        rules[119165] = Basic(10000, 10000, 10000, 10000, 100000);
        rules[119166] = Basic(100000, 100000, 100000, 100000, 1000000);
        foreach ((int id, int value) in new[] { (119167, 100), (119168, 1000), (119169, 10000) })
            rules[id] = [(181, value), (60, value), (54, value)];
        rules[119181] = [(179, 300), (180, 300)];
        rules[119182] = [(179, 50000), (180, 50000)];
        rules[120001] = [(179, 5000), (180, 10000), (2, 50000), (68, 10000), (70, 500)];
        rules[119152] = [(187, 100), (188, 100)];
        rules[10167] = [(84, 2000)];
        rules[10168] = [(83, 2000)];
        rules[10173] = [(94, 1000)];
        rules[21133] = [(93, 2000)];
        rules[21238] = [(93, 1000), (94, 1000)];
        rules[21260] = [(94, 3000)];
        rules[270417] = [(181, 18800), (60, 18800), (54, 18800)];
        rules[300139] = Basic(1600, 2000, 800, 1000, 12500);
        rules[300148] = Basic(800, 1000, 400, 500, 12500);
        foreach (int id in new[] { 300301, 300302, 300303, 300304 })
            rules[id] = [(181, 3000), (60, 3000), (54, 3000)];
        // 进化券UI明确列固定三攻与生命；不能拿道具展示attrs的切割/比例覆盖当前实际说明。
        foreach (int id in new[] { 10923, 10926, 10929, 10932, 10933 })
            rules[id] = [(179, 88888), (180, 88888), (2, 2888888)];
        foreach (int id in new[] { 10924, 10927, 10930 })
            rules[id] = [(179, 188888), (180, 188888), (2, 5888888)];
        foreach (int id in new[] { 10925, 10928, 10931 })
            rules[id] = [(179, 388888), (180, 388888), (2, 8888888)];
        // 养成专属卡、分类掉率和继承卡只记录来源，由对应消费入口应用。
        foreach (int id in new[]
        {
            10161,10162,10163,10164,10165,10166,10170,10171,10172,12042,12043,
            21126,21127,21128,21129,21130,21131,21257,21258,21259,
            119150,119153,119154,300301,300302,300303,300304,279916,279917,279918,279919,279920,
            10091,10092,10093,10094,10095,21220,21227,21228,21229,270289,270290,270295,301205
        })
            rules.TryAdd(id, []);
        for (int id = 119185; id <= 119214; id++) rules[id] = [];
        foreach (int id in new[]
        {
            119218,119219,119223,119224,119228,119229,119233,119234,119239,119240,
            119245,119246,119251,119252,119257,119258,119263,119268,119273,119278
        })
            rules[id] = [];
        for (int id = 21501001; id <= 21501010; id++) rules[id] = [];
        return rules;
    }

    /// <summary>生成三攻、双防和生命的原始组合属性，避免职业展开发生两次。</summary>
    /// <param name="minimumAttack">三攻下限。</param><param name="maximumAttack">三攻上限。</param>
    /// <param name="minimumDefense">双防下限。</param><param name="maximumDefense">双防上限。</param>
    /// <param name="health">生命上限。</param><returns>尚未展开的固定属性来源。</returns>
    private static (int Type, double Value)[] Basic(double minimumAttack, double maximumAttack,
        double minimumDefense, double maximumDefense, double health) =>
        [(179, minimumAttack), (180, maximumAttack), (14, minimumDefense), (15, maximumDefense), (2, health)];

    /// <summary>确认道具有明确的永久来源规则，额外专属机制由对应消费入口执行。</summary>
    /// <param name="entry">真实ItemConfig条目。</param><returns>可执行本模块来源处理时为真。</returns>
    public static bool IsSupported(JsonElement entry) =>
        entry.TryGetProperty("id", out JsonElement id) &&
        id.GetInt32() != 451105 &&
        (FixedRules.ContainsKey(id.GetInt32()) || RandomIds.Contains(id.GetInt32()));

    /// <summary>供读档校验准确来源编号，不依据客户端提交的道具字段恢复未知奖励。</summary>
    /// <param name="id">真实ItemConfig.id。</param><returns>属于已登记来源时为真。</returns>
    internal static bool IsSupportedId(int id) => FixedRules.ContainsKey(id) || RandomIds.Contains(id);

    /// <summary>供读档校验随机结果只能归属已登记随机丹。</summary>
    /// <param name="id">真实随机丹编号。</param><returns>来源会在使用时抽取属性时为真。</returns>
    internal static bool IsRandomId(int id) => RandomIds.Contains(id);

    /// <summary>在独立候选内记录成功使用事实、随机结果及特权次数，扣物和保存由统一道具入口负责。</summary>
    /// <param name="role">独立角色候选。</param><param name="config">固定客户端配置。</param>
    /// <param name="entry">真实道具配置。</param><param name="count">本批已验证的使用数量。</param>
    public static void Use(RoleInfo role, GameConfig config, JsonElement entry, int count)
    {
        if (!IsSupported(entry) || count is < 1 or > 500)
            throw new GameplayException("该永久道具的使用规则尚未恢复，物品已保留。");
        int id = entry.GetProperty("id").GetInt32();
        // 查询接口不等于玩法可执行；尚无真实飞剑或武神实体时，不能只扣物并留下无效事实。
        if (id is >= 10091 and <= 10095 or 279920)
            throw new GameplayException("飞剑或武神的独立玩法尚未开放，物品已保留。");
        if (id == 301205)
            throw new GameplayException("源气特权对应的五域争霸BOSS范围尚未确认，物品已保留。");
        // 固定属性已知也不能掩盖附加技能尚未执行；当前只有332有完整真实授予映射。
        if (id is >= 10923 and <= 10933 && id != 10924)
            throw new GameplayException("该进化券的独立技能机制尚未恢复，物品已保留。");
        int type = entry.GetProperty("useType").GetInt32();
        if (type is not (38 or 69 or 76))
            throw new GameplayException("永久属性道具类型不匹配，物品已保留。");
        ValidateConditions(role, config, entry);
        int oldCount = role.Game.PermanentItems.Uses.GetValueOrDefault(id);
        int privilegeId = type == 38 ? entry.GetProperty("useArg").GetInt32() : 0;
        // 已使用或已激活的单次永久能力交给统一入口回收灵符；未激活时仍限制每次只能使用一张。
        if (OnceIds.Contains(id) && (oldCount != 0 ||
            privilegeId > 0 && PermanentItemRuleHelper.Count(role, privilegeId) > 0))
            throw new DuplicateItemException();
        if (OnceIds.Contains(id) && count != 1)
            throw new GameplayException("该永久能力只能单次使用，物品已保留。");
        int limit = privilegeId > 0 && config.TryEntry("TeQuanConfig", privilegeId, out JsonElement privilege)
                ? CombatEffectHelper.Number(privilege, "effStackMax") : 0;
        int previous = privilegeId > 0 ? PermanentItemRuleHelper.Count(role, privilegeId) : 0;
        // 超过配置上限的部分统一按1万非流通灵符回收，已接受部分继续生效。
        int accepted = count;
        if (limit > 0 && (long)previous + count > limit)
        {
            accepted = Math.Max(0, limit - previous);
            RewardHelper.Apply(role, config, [new RewardInfo(0, 33, checked(10000L * (count - accepted)))]);
        }
        // 随机候选等概率，数值按整数最小单位抽取；攻击上下限只保留有效组合。
        for (int index = 0; index < accepted && RandomIds.Contains(id); index++)
            role.Game.PermanentItems.Rolls.Add(Roll(id));
        int used = checked(oldCount + accepted);
        if (used > 0) role.Game.PermanentItems.Uses[id] = used;
        if (privilegeId > 0)
        {
            role.Game.Privileges[privilegeId] = new PrivilegeInfo
            {
                Id = privilegeId, Count = checked(previous + accepted), EndTime = 253402300799
            };
            // 法象附赠首次补发与激活、扣物同候选保存；重试或重复激活不能再发历史奖励。
            if (privilegeId is 287 or 288 or 289)
                DragonDungeonHelper.BackfillDharmaPrivilege(role, config, privilegeId);
        }
    }

    /// <summary>验证永久道具自己的复杂条件，未知约束不能因为通用入口放行而被忽略。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="entry">将要消费的准确道具条目。</param>
    public static void ValidateConditions(RoleInfo role, GameConfig config, JsonElement entry)
    {
        BagHelper.CheckPropertyLimits(role, entry, config);
        foreach (string field in new[] { "useCond", "cost", "levelTypeLimit", "levelTypeUp" })
            if (entry.TryGetProperty(field, out _))
                throw new GameplayException($"永久道具的{field}约束尚未确认，物品已保留。");
        if (!entry.TryGetProperty("cond", out JsonElement condition)) return;
        int itemId = entry.GetProperty("id").GetInt32();
        if (itemId is < 279916 or > 279919 || condition.ValueKind != JsonValueKind.Array ||
            condition.GetArrayLength() != 1 || condition[0].ValueKind != JsonValueKind.Array ||
            condition[0].GetArrayLength() != 1 || CombatEffectHelper.Number(condition[0][0], "type") != 33 ||
            CombatEffectHelper.Number(condition[0][0], "id") != 20150000)
            throw new GameplayException("永久道具的激活条件尚未确认，物品已保留。");
        // 高级档已经替换基础分身；任一实际获得的档位均满足原基础能力前置。
        if (!SkillHelper.AllSkillIds(role, config).Any(id => id is >= 20150000 and <= 20150002))
            throw new GameplayException("请先学会龙魂分身，再使用分身觉醒道具。");
    }

    /// <summary>从持久来源重建基础层贡献；随机属性读实际结果，不再次抽取，不直接修改最终面板。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <returns>每个百分比仍保留独立使用来源的原始属性列表。</returns>
    public static KeyValuePair<int, double>[] GetAttributes(RoleInfo role, GameConfig config)
    {
        List<KeyValuePair<int, double>> result = [];
        foreach ((int id, int count) in role.Game.PermanentItems.Uses.OrderBy(pair => pair.Key))
        {
            if (count < 0 || !FixedRules.ContainsKey(id) && !RandomIds.Contains(id))
                throw new InvalidDataException("永久属性来源包含无效物品或次数。");
            if (!FixedRules.TryGetValue(id, out var attributes)) continue;
            for (int index = 0; index < count; index++)
                foreach ((int type, double value) in attributes) result.Add(new(type, value));
        }
        foreach (PermanentItemRollInfo roll in role.Game.PermanentItems.Rolls)
        {
            if (!RandomIds.Contains(roll.ItemId) || role.Game.PermanentItems.Uses.GetValueOrDefault(roll.ItemId) <= 0)
                throw new InvalidDataException("随机永久属性缺少有效来源。");
            foreach ((int type, double value) in roll.Attributes)
            {
                if (type < 2 || !double.IsFinite(value) || value < 0)
                    throw new InvalidDataException("随机永久属性数值无效。");
                result.Add(new(type, value));
            }
        }
        int potential = checked(PermanentItemRuleHelper.Count(role, 257) +
            PermanentItemRuleHelper.Count(role, 318) + PermanentItemRuleHelper.Count(role, 319));
        // 客户端对61号属性固定显示 smartFormat(value/100)，即协议值是点数的100倍；
        // 直接写点数会被除成0.0x，面板就一直显示“潜能：0”。
        if (potential > 0) result.Add(new(61, 100d * potential));
        // 全属性在当前UI语境为三攻、双防和生命；每满1000点衰减一半，不放大掉率或控制数值。
        for (int index = 0; index < potential; index++)
        {
            double value = 100d * Math.Pow(.5, index / 1000);
            result.Add(new(181, value));
            result.Add(new(60, value));
            result.Add(new(54, value));
        }
        _ = config;
        return result.ToArray();
    }

    /// <summary>按准确物品编号生成随机结果；范围为当前UI，攻击上下限在有效整数组合中等概率抽取。</summary>
    /// <param name="id">支持的随机永久丹编号。</param><returns>本次确定且以后不再重抽的来源记录。</returns>
    private static PermanentItemRollInfo Roll(int id)
    {
        PermanentItemRollInfo result = new() { ItemId = id };
        if (id == 119128)
        {
            (int type, double value) = Random.Shared.Next(3) switch
            {
                0 => (181, 100), 1 => (60, 100), _ => (54, 200)
            };
            result.Attributes[type] = value;
            return result;
        }
        (int minimum, int maximum) = id switch
        {
            301207 => (2000, 5000), 301208 => (5000, 10000), 301209 => (10000, 20000),
            360103 => (2500, 7500), 360116 => (1000, 2500), 360117 => (2500, 5000),
            _ => throw new InvalidDataException("未知随机属性道具。")
        };
        foreach (int type in new[] { 55, 56, 57, 58, 59, 54 })
            result.Attributes[type] = Random.Shared.Next(minimum, maximum + 1);
        if (id is 360103 or 360116 or 360117)
        {
            (int minAttack, int maxAttack, int minHealth, int maxHealth, int minCut, int maxCut) =
                id switch
                {
                    360103 => (70000, 140000, 2450000, 4900000, 70000, 140000),
                    360116 => (25000, 50000, 1250000, 2500000, 5000000, 10000000),
                    _ => (50000, 100000, 2500000, 5000000, 10000000, 20000000)
                };
            // UI的上下限范围有重叠；拒绝最小攻击大于最大攻击的组合，避免贡献反向攻击区间。
            int lowerAttack, upperAttack;
            do
            {
                upperAttack = Random.Shared.Next(minAttack, maxAttack + 1);
                lowerAttack = id == 360103
                    ? Random.Shared.Next(56000, 112001) : Random.Shared.Next(minAttack, maxAttack + 1);
            } while (lowerAttack > upperAttack);
            result.Attributes[180] = upperAttack;
            result.Attributes[179] = lowerAttack;
            result.Attributes[2] = Random.Shared.Next(minHealth, maxHealth + 1);
            result.Attributes[68] = Random.Shared.Next(minCut, maxCut + 1);
            result.Attributes[id == 360116 ? 173 : 172] = id switch
            {
                360103 => Random.Shared.Next(67500000, 135000001),
                360116 => Random.Shared.Next(2500000, 5000001),
                _ => Random.Shared.Next(5000000, 10000001)
            };
        }
        return result;
    }
}
