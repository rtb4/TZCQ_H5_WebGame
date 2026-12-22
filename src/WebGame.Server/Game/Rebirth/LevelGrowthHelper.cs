using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>永久属性道具关联的配置成长，复用角色JSON中的准确type/id等级事实。</summary>
internal static class LevelGrowthHelper
{
    internal static readonly int[] Types = [11, 78, 133, 134, 136, 138, 139, 140, 141, 142, 143, 144, 145,
        146, 147, 148, 149, 150, 151, 152, 153, 154, 155, 156, 157, 158, 159, 160, 161,
        28, 162, 163, 164, 165, 167, 168, 169, 170, 171, 172, 173, 174, 175, 176, 179, 180,
        181, 182, 183, 184, 185, 186, 187, 188, 189, 190, 192, 193, 199, 200, 201, 202,
        // 206终极领域(AreaCC/LevelTypeAttrLvType.area)是原生LevelTemplate成长，漏加会让127/2
        // 升级请求落入"该成长分支尚未开放"，登录127/1也不推送等级，界面始终显示未激活。
        203, 204, 206, 207, 208, 209, 227, 228, 230, 231, 232, 233, 256, 257, 258, 259, 260, 261, 265,
        // 196传承记忆（LevelTypeBaseConfig[196].sysLimit=774，LevelTemplate196配置齐全）漏在Types外，
        // 点"传承"升级落入"该成长分支尚未开放"，登录127/1也不推送等级。
        196,
        // 21/22/23是火神神装、火神灌注、雷神神装三套元素成长（ElevateConf类型33的lvArr分别指向
        // [21,1..10]、[22,1]、[23,1..10]，LevelTemplate21/22/23配置齐全且带cost1与levelTypeLimit）。
        // 旧清单漏掉这三个type，激活请求落进"该成长分支尚未开放"，登录127/1也不推送，
        // 火神/雷神神装因此一直显示未激活。
        21, 22, 23,
        // 210~219是"职业天赋"（ElevateConf[123] type33 的 lvArr 恰好覆盖这十个分支，
        // LevelTemplate210..219 与 LevelTypeBaseConfig 全部存在）。旧清单漏掉整段，
        // 职业天赋界面点升级就落进"该成长分支尚未开放"，登录127/1也不推送等级。
        210, 211, 212, 213, 214, 215, 216, 217, 218, 219,
        // 195是「圣魂附体」（封神圣魂附体面板，客户端LevelTypeAttrLvType.holySoulPossession，
        // LevelTemplate195齐全、系统767开放），旧清单漏掉导致点升级报“该成长分支尚未开放”，
        // 登录127/1也不推送，封神界面始终无进度并点击报错。
        // 177/178是「天师咒法」（咒法·大威天龙NPC 92484 openId=711，ElevateConf[103]
        // extParam.type=177）：177六系消耗13431~13436与灵符升级，178咒法之力要求六系各10级。
        // 旧清单漏掉这两支，点升级直接落进"该成长分支尚未开放"，登录127/1也不推等级。
        // 166是「肉身成圣神技」（LevelTypeBaseConfig[166] sysLimit=715）：五个分支分别
        // 消耗21138玄瞳功·碎劫/21139永生咒·镇岳/21140破灭劲/21141缚神咒/21142噬元诀激活，
        // 走标准127/2成长。旧清单漏掉导致道具在肉身成圣界面点激活报"该成长分支尚未开放"。
        // 198是「龙气共鸣」（LevelTypeBaseConfig[198].sysLimit=784，LevelTemplate198齐全，
        // 分支1即“所有部位龍气0重”）。装备龙气面板的“龙气合炼”走这条成长，
        // 旧清单漏掉导致点击恒提示“该成长分支尚未开放”，登录127/1 也不推等级。
        195, 177, 178, 166, 198,
        // 235 tenKStar / 236 tenKAwaken 是「万界神装」的星位与剑甲觉醒（LevelTemplate235/236
        // 配置齐全，posLimit 1464~1473）。旧清单漏掉这两支，点觉醒落进
        // “该成长分支尚未开放”，登录127/1 也不推等级。
        235, 236,
        // 197 是「装备龙气」十孔成长（LevelTypeBaseConfig[197].name=装备龙气，sysLimit=784，
        // LevelTemplate197 带十个部位分支）。装备龙气面板的「龙气合炼」走这条成长，
        // 旧清单只补了 198（龙气共鸣）漏了 197，点合炼恒提示“该成长分支尚未开放”，
        // 登录127/1 也不推等级，界面始终显示未激活。
        197,
        // 226是「兵器谱-铸魂」（LevelTypeBaseConfig[226].sysLimit=748，LevelTemplate226齐全），
        // 222是「秘籍」（斩龙开天/切割屠龙成长，LevelTemplate222齐全）。
        // 两支旧清单都没有，点铸魂/斩龙开天直接落进"该成长分支尚未开放"，登录127/1也不推等级。
        222, 226,
        // 205「元婴温养」（LevelTypeBaseConfig[205].sysLimit=795，LevelTemplate205带分支1的0~50阶）。
        // 旧清单没有205，元婴温养点升级直接落进"该成长分支尚未开放（type=205）"，登录127/1也不推等级。
        205,
        // 114「瞬灭」（LevelTypeBaseConfig[114] name=瞬灭/sysLimit=555/showSuit=1/skillShow=6001，
        // LevelTemplate114 齐全：分支1 是「瞬灭ㄨ万刃界域之刃」0~N 阶，0→1 阶耗 614401×1，
        // 之后每阶再加 300016×50，属性正是面板上的 攻击/魔法/道术/双防/生命 688% 与真实伤害
        // 400000000）。旧清单没有 114，神兵面板点「激活」恒报“该成长分支尚未开放（type=114）”，
        // 登录 127/1 也不推这档等级，界面上永远停在未激活。
        114,
        // 220/221是「龙神·龙脉聚灵」（LevelTypeAttrLvType.NineDragonStrength=220、NineDragonSuit=221，
        // LevelTypeBaseConfig 220/221 与 LevelTemplate220/221 都齐全）。龙神面板的聚灵与套装升级
        // 走通用 sendLevelUp(roleId,type,id,costType)，旧清单漏掉这两支就直接
        // “该成长分支尚未开放”，整套龙神成长点不动。
        220, 221,
        // 2026-12-20 全量补齐：按「LevelTemplate{N} 齐全 + LevelTypeBaseConfig[N].sysLimit 已开」的口径，
        // 把此前漏在白名单外、点一下就报「该成长分支尚未开放（type=N）」的类型一次并入。
        // 逐条核对过：每支都有 level 0 行（登录 127/1 的 Current(0) 不会越界），
        // sysLimit 也在角色 OpenSystems 里（OpenAllSystems=1，角色6 实测 843 个系统为开）。
        // 不纳入的三类：2 转生（RebirthHelper 专线）、223~225 合成试炼（ChangeJobHelper 专线，
        // 已在 127/2 前分流）、194 真假无界（sysLimit=764 在角色存档里未开启，加进来只会把
        // “分支未开放”换成“系统未开启”，对玩家没有收益）。
        // 15 噬魂殿 / 39 风神 / 40 元素灌注 / 24 元素灌注（无系统限制）
        15, 24, 39, 40,
        // 42 分身合击 / 79 坐骑 / 80 血脉传承 / 81 血脉天赋（均无系统限制）
        42, 79, 80, 81,
        // 85~94 神圣光耀十系（生生不息/星辰璀璨/雷霆万钧/寂灭之风/烈阳横空/暴雪茫茫/诅咒幽影/嗜血狂魔/龙啸天下）
        85, 86, 87, 88, 89, 90, 91, 92, 93, 94,
        // 107 兵魂附魔 / 108 变身血脉 / 109 变身幻化 / 110 魂力 / 111 魂环 / 112 幻灵 / 113 幻灵幻化 / 115 噬魂觉醒
        107, 108, 109, 110, 111, 112, 113, 115,
        // 119 步影 / 121 刷怪 / 122 PK / 126 三昧真火（127 天地熔炉原本已在清单内）
        119, 121, 122, 126,
        // 128 钓鱼图鉴 / 129 行会图腾 / 130 图腾觉醒 / 131 血脉神技 / 132 气运 / 135 火龙之心 / 137 神兵
        128, 129, 130, 131, 132, 135, 137,
        // 191 天邢雷罚 / 229 帝器注灵 / 234 帝器注灵套装 / 237 灭霸手套套装 / 238 麻痹戒指铭文
        // / 239 麻痹戒指共鸣 / 262~264 炎烬·紫霄·风陨魂装强化
        191, 229, 234, 237, 238, 239, 262, 263, 264];
    internal static readonly int[] DragonTypes = [146, 155, 163, 167, 179, 180, 228];
    internal static readonly Dictionary<int, int> Systems = new()
    {
        [28] = 331, [78] = 465, [133] = 641, [134] = 650, [156] = 683, [159] = 698, [160] = 699,
        [192] = 763, [193] = 764, [204] = 794, [208] = 878, [209] = 890,
        [146] = 656, [155] = 664, [163] = 704, [165] = 715, [167] = 715, [228] = 990,
        [230] = 1031, [231] = 1031, [232] = 1031, [233] = 1031,
        [257] = 1070, [258] = 1070, [259] = 1070, [260] = 1079, [261] = 1079, [265] = 1133,
        [195] = 767, // 圣魂附体（封神）
        [196] = 774, // 传承记忆（LevelTypeBaseConfig[196].sysLimit=774）
        [166] = 715, // 肉身成圣神技（玄瞳功·碎劫等，sysLimit=715）
        [177] = 711, [178] = 711, // 天师咒法（咒法·大威天龙，OpenSystemConfig[711]）
        // 装备龙气/龙气共鸣（LevelTypeBaseConfig[197/198].sysLimit=784）
        [198] = 784,
        [197] = 784,
        [226] = 748, // 兵器谱-铸魂（LevelTypeBaseConfig[226].sysLimit=748）
        [205] = 795, // 元婴温养（LevelTypeBaseConfig[205].sysLimit=795）
        // 138~141是上古圣体四系（苍天霸体/先天道体/荒古圣体/混沌神体），
        // LevelTypeBaseConfig.sysLimit=653，394类神龙启示录任务按四系等级和计进度。
        [138] = 653, [139] = 653, [140] = 653, [141] = 653
    };

    /// <summary>读取与转职试炼共用的持久等级键，不新增第二份成长状态。</summary>
    /// <param name="role">角色事实。</param><param name="type">配置成长类型。</param>
    /// <param name="id">准确成长分支。</param><returns>当前等级，缺省为零。</returns>
    internal static int Level(RoleInfo role, int type, int id) =>
        role.Game.Counters.GetValueOrDefault($"level-system:{type}:{id}");

    /// <summary>取得真实分支当前配置，损坏等级不能回退为零级重新发放属性。</summary>
    /// <param name="role">候选或已恢复角色。</param><param name="config">固定配置。</param>
    /// <param name="type">已开放类型。</param><param name="id">配置分支。</param>
    /// <returns>当前层配置。</returns>
    internal static JsonElement Current(RoleInfo role, GameConfig config, int type, int id)
    {
        if (!Types.Contains(type) || !Branches(config, type).TryGetProperty(
                id.ToString(CultureInfo.InvariantCulture), out JsonElement levels) ||
            !levels.TryGetProperty(Level(role, type, id).ToString(CultureInfo.InvariantCulture), out JsonElement value))
            throw new InvalidDataException($"成长 {type}/{id} 的等级事实超出固定配置。");
        return value;
    }

    /// <summary>枚举配置实际存在的分支，登录状态与升级入口使用相同目录。</summary>
    /// <param name="config">固定配置。</param><param name="type">已实现的成长类型。</param>
    /// <returns>该类型的id到等级配置。</returns>
    internal static JsonElement Branches(GameConfig config, int type) =>
        config.Table("LevelTemplate" + type).GetProperty(type.ToString(CultureInfo.InvariantCulture));

    /// <summary>判断394类任务param是否是已接通的成长配置ID（type*1000+branch）。</summary>
    /// <param name="config">固定配置。</param><param name="param">任务参数编号。</param>
    /// <returns>类型与分支都有真实成长配置时为true。</returns>
    internal static bool IsLevelParam(GameConfig config, int param) =>
        IsLevelParam(config, param, 1000);

    /// <summary>
    /// 神龙启示录26类任务用七位编码type*10000+branch（如1360001=凡阶神宝1），
    /// 而394/211类用六位type*1000+branch；两种都必须按同一份level-system事实取进度。
    /// </summary>
    /// <param name="config">固定配置。</param><param name="param">任务参数编号。</param>
    /// <returns>七位成长编号且类型与分支真实存在时为true。</returns>
    internal static bool IsWideLevelParam(GameConfig config, int param) =>
        IsLevelParam(config, param, 10000);

    /// <summary>
    /// 判断“统计达到门槛的分支个数”参数：26/398类「激活N个/N阶」用两种宽度编码——
    /// 七位 <c>type*10000+门槛</c>（1360001=凡阶神宝达1阶、1560005=风云兵道达5阶），
    /// 十位 <c>type*10^7+分支*10^4+门槛</c>（1810170001=兵器谱17号达1阶）。
    /// 七位编码里的尾数不是分支号，按分支取等级会读成0或单条分支等级。
    /// </summary>
    /// <param name="config">固定配置。</param><param name="param">任务参数编号。</param>
    /// <returns>类型存在且门槛在该类型等级表里真实存在时为true。</returns>
    internal static bool IsCountParam(GameConfig config, int param) =>
        CountParam(config, param, out _, out _, out _);

    /// <summary>解析“门槛统计”参数的三段编码。</summary>
    /// <param name="config">固定配置。</param><param name="param">任务参数编号。</param>
    /// <param name="type">成长类型。</param><param name="id">分支号，七位编码为0表示全部分支。</param>
    /// <param name="threshold">需要达到的等级/阶数。</param>
    /// <returns>编码合法且配置存在时为true。</returns>
    private static bool CountParam(GameConfig config, int param, out int type, out int id, out int threshold)
    {
        type = id = threshold = 0;
        if (param >= 1_000_000_000)
        {
            type = param / 10_000_000;
            id = param / 10_000 % 1000;
            threshold = param % 10_000;
        }
        else if (param >= 1_000_000)
        {
            type = param / 10_000;
            threshold = param % 10_000;
        }
        else
            return false;
        if (threshold <= 0 || !Types.Contains(type))
            return false;
        if (!config.Table("LevelTemplate" + type.ToString(CultureInfo.InvariantCulture))
                .TryGetProperty(type.ToString(CultureInfo.InvariantCulture), out JsonElement branches) ||
            branches.ValueKind != JsonValueKind.Object)
            return false;
        string level = threshold.ToString(CultureInfo.InvariantCulture);
        if (id > 0)
            return branches.TryGetProperty(id.ToString(CultureInfo.InvariantCulture),
                       out JsonElement one) && one.ValueKind == JsonValueKind.Object &&
                   one.TryGetProperty(level, out _);
        // 七位编码不带分支号：只要该类型任一分支的等级表含该门槛，就按“全部分支达标个数”统计。
        return branches.EnumerateObject().Any(branch =>
            branch.Value.ValueKind == JsonValueKind.Object && branch.Value.TryGetProperty(level, out _));
    }

    /// <summary>统计该参数下达标的分支个数（十位编码为单条分支，达标记1）。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param><param name="param">任务参数编号。</param>
    /// <returns>达标分支数；编码无效时为0。</returns>
    internal static int CountReached(RoleInfo role, GameConfig config, int param)
    {
        if (!CountParam(config, param, out int type, out int id, out int threshold))
            return 0;
        if (id > 0)
            return Level(role, type, id) >= threshold ? 1 : 0;
        return Branches(config, type).EnumerateObject()
            .Count(branch => int.TryParse(branch.Name, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int branchId) && Level(role, type, branchId) >= threshold);
    }

    /// <summary>按六位或七位成长编号读取角色持久等级。</summary>
    /// <param name="role">权威角色。</param><param name="param">任务参数编号。</param>
    /// <returns>对应成长分支当前等级，不是成长编号时为0。</returns>
    internal static int LevelOfParam(RoleInfo role, int param)
    {
        if (param % 1000 > 0 && Types.Contains(param / 1000))
            return Level(role, param / 1000, param % 1000);
        if (param % 10000 > 0 && Types.Contains(param / 10000))
            return Level(role, param / 10000, param % 10000);
        return 0;
    }

    /// <summary>
    /// 九霄雷帝九系神雷的成长类型。每系只有分支1，<c>LevelTemplate{type}[type][1]</c> 是
    /// 按“重数”排列的等级表（0~100），重数即等级；189/190 每重额外给4点修为。
    /// </summary>
    internal static readonly int[] ThunderTypes = [182, 183, 184, 185, 186, 187, 188, 189, 190];

    /// <summary>读某系神雷的重数表；配置缺失时返回 false。</summary>
    /// <param name="config">固定配置。</param><param name="type">182~190。</param>
    /// <param name="levels">该系的“重数→等级配置”对象。</param>
    /// <returns>配置存在时为真。</returns>
    private static bool ThunderLevels(GameConfig config, int type, out JsonElement levels)
    {
        levels = default;
        if (!ThunderTypes.Contains(type)) return false;
        string text = type.ToString(CultureInfo.InvariantCulture);
        if (!config.Table("LevelTemplate" + text).TryGetProperty(text, out JsonElement node) ||
            node.ValueKind != JsonValueKind.Object ||
            !node.TryGetProperty("1", out levels) || levels.ValueKind != JsonValueKind.Object)
            return false;
        return true;
    }

    /// <summary>
    /// 判断神龙启示录99/9的「神雷达到N重」参数：七位 type*10000+重数门槛（1820010=神雷182第10重）。
    /// 这类参数的重数落在等级表里、而不是分支表里，用 <see cref="IsWideLevelParam"/> 判定
    /// 会把 10 当成不存在的分支，导致整条任务被判“未接入”而恒为0进度。
    /// </summary>
    /// <param name="config">固定配置。</param><param name="param">任务参数编号。</param>
    /// <returns>重数门槛在配置里真实存在时为真。</returns>
    internal static bool IsThunderParam(GameConfig config, int param)
    {
        int type = param / 10000, level = param % 10000;
        return level > 0 && ThunderLevels(config, type, out JsonElement levels) &&
            levels.TryGetProperty(level.ToString(CultureInfo.InvariantCulture), out _);
    }

    /// <summary>该系神雷当前重数是否已达到参数指的重数门槛。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param><param name="param">任务参数编号。</param>
    /// <returns>已达标时为真。</returns>
    internal static bool ThunderReached(RoleInfo role, GameConfig config, int param) =>
        IsThunderParam(config, param) && Level(role, param / 10000, 1) >= param % 10000;

    /// <summary>
    /// 雷帝修为：九系神雷当前重数按配置折算的属性690之和（182/183 每重1点，189/190 每重4点）。
    /// 不能直接用重数相加，否则高重数系会被低估。
    /// </summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <returns>当前雷帝修为点数。</returns>
    internal static int Cultivation(RoleInfo role, GameConfig config)
    {
        int total = 0;
        foreach (int type in ThunderTypes)
        {
            int level = Level(role, type, 1);
            if (level <= 0 || !ThunderLevels(config, type, out JsonElement levels) ||
                !levels.TryGetProperty(level.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
                !row.TryGetProperty("attrs", out JsonElement attrs) ||
                !attrs.TryGetProperty("1", out JsonElement list) || list.ValueKind != JsonValueKind.Array)
                continue;
            total += list.EnumerateArray()
                .Where(entry => CombatEffectHelper.Number(entry, "type") == 690)
                .Sum(entry => CombatEffectHelper.Number(entry, "value"));
        }
        return total;
    }

    private static bool IsLevelParam(GameConfig config, int param, int divisor)
    {
        int type = param / divisor, id = param % divisor;
        if (id <= 0 || !Types.Contains(type))
            return false;
        string table = "LevelTemplate" + type.ToString(CultureInfo.InvariantCulture);
        return config.Table(table).TryGetProperty(type.ToString(CultureInfo.InvariantCulture),
                   out JsonElement branches) &&
               branches.ValueKind == JsonValueKind.Object &&
               branches.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out _);
    }

    /// <summary>按任务param读取当前成长等级，不把未知编号降级为零级配置。</summary>
    /// <param name="role">拥有成长事实的角色。</param><param name="param">type*1000+branch编号。</param>
    /// <returns>该分支当前等级。</returns>
    internal static int LevelOf(RoleInfo role, int param) => Level(role, param / 1000, param % 1000);

    /// <summary>校验配置中的全部已保存成长事实，不迁移、不忽略非法的负数或越界分支。</summary>
    /// <param name="role">待重算角色。</param><param name="config">固定配置。</param>
    internal static void Validate(RoleInfo role, GameConfig config)
    {
        foreach ((string key, int value) in role.Game.Counters.Where(pair =>
                     pair.Key.StartsWith("level-system:", StringComparison.Ordinal)))
        {
            string[] parts = key.Split(':');
            if (parts.Length != 3 || !int.TryParse(parts[1], out int type) ||
                !int.TryParse(parts[2], out int id) || value < 0)
                throw new InvalidDataException("成长等级存档键或数值无效。");
            if (Types.Contains(type))
                _ = Current(role, config, type, id);
        }
        AstrolabeHelper.Validate(role, config);
        SweepSkillHelper.Validate(role, config);
    }

    /// <summary>构造真实127/1列表，按已配置分支发送当前层率且不把成长次数逐层相加。</summary>
    /// <param name="role">角色等级事实。</param><param name="config">固定客户端配置。</param>
    /// <returns>各成长type对应的id、level及两种成功率。</returns>
    internal static Dictionary<int, int[]> States(RoleInfo role, GameConfig config)
    {
        Dictionary<int, int[]> result = [];
        foreach (int type in Types)
        {
            List<int> values = [];
            foreach (JsonProperty branch in Branches(config, type).EnumerateObject()
                         .OrderBy(property => int.Parse(property.Name, CultureInfo.InvariantCulture)))
            {
                int id = int.Parse(branch.Name, CultureInfo.InvariantCulture);
                int level = Level(role, type, id);
                JsonElement entry = Current(role, config, type, id);
                var rates = Rates(role, config, entry);
                values.AddRange([id, level, rates.First, 0, rates.Second]);
            }
            result[type] = values.ToArray();
        }
        return result;
    }

    /// <summary>返回两种原始成功率，额外概率读取特殊属性，绝不误用普通PK减伤属性94。</summary>
    /// <param name="role">当前候选。</param><param name="config">固定配置。</param>
    /// <param name="entry">当前成长层配置。</param><returns>万分比cost1/cost2概率。</returns>
    internal static (int First, int Second) Rates(RoleInfo role, GameConfig config, JsonElement entry)
    {
        int type = CombatEffectHelper.Number(entry, "type");
        int extraId = CombatEffectHelper.Number(entry, "rateAdd");
        int extra = extraId == 0 ? 0 : PrivilegeHelper.SpecialAttributes(role, config).GetValueOrDefault(extraId);
        bool guaranteed = PermanentItemRuleHelper.LevelUpgradeAlwaysSucceeds(role, type);
        return (guaranteed ? 10000 :
                Math.Clamp(CombatEffectHelper.Number(entry, "rate", 10000) + extra, 0, 10000),
            entry.TryGetProperty("cost2", out _) ?
                guaranteed ? 10000 :
                    Math.Clamp(CombatEffectHelper.Number(entry, "rate2", 10000) + extra, 0, 10000) : 0);
    }

    /// <summary>按当前层成本尝试一次升级，失败也与扣费同次保存，不虚构失败保底或概率累积。</summary>
    /// <param name="role">失败时整体丢弃的独立角色候选。</param><param name="config">固定配置。</param>
    /// <param name="type">真实成长类型。</param><param name="id">真实配置分支。</param>
    /// <param name="costType">客户端cost1或cost2选择。</param>
    /// <param name="selected">吞噬明确选材；缺省按同部位品阶自动选择。</param><returns>本次是否成功升级。</returns>
    internal static bool Upgrade(RoleInfo role, GameConfig config, int type, int id, int costType,
        IReadOnlyList<(long Uid, int Count)>? selected = null)
    {
        if (!Types.Contains(type) || costType is not (1 or 2) ||
            Systems.TryGetValue(type, out int system) &&
                !role.Game.OpenSystems.Contains(type == 163 && id == 2 ? 705 : system) ||
            type == 179 && !role.Game.OpenSystems.Contains(1081) && !role.Game.OpenSystems.Contains(730))
            throw new GameplayException("该成长入口尚未开启或消耗方式无效。");
        // 乾坤袋只能走配置中的主角色单分支升级，容量随真实成长变化。
        if (type == 227)
            UniverseBagHelper.RequireUpgrade(role, config, id, costType);
        if (type == 208)
        {
            FlyingSwordHelper.RequireOpen(role);
            // 本地服无第五剑的平台授权来源；不能只凭伪造127请求激活。
            if (id is < 1 or > 4 || costType != 1)
                throw new GameplayException("该飞剑分支或激活方式尚未开放。");
        }
        // 配置入口与手写例外共用系统事实，避免只在客户端隐藏入口却允许伪造请求。
        JsonElement baseConfig = config.Entry("LevelTypeBaseConfig", type);
        int sysLimit = CombatEffectHelper.Number(baseConfig, "sysLimit");
        if (sysLimit > 0 && !role.Game.OpenSystems.Contains(sysLimit))
            throw new GameplayException("该成长系统尚未开启。");
        if (baseConfig.TryGetProperty("unLockLimit", out JsonElement unlock))
            RequireLevels(role, unlock);
        // 横扫的官职条件只决定免费路线，不能被通用条件执行器当成付费升级的硬门槛。
        if (type == 134)
            return SweepSkillHelper.Upgrade(role, config, id, costType);
        if (type == 265)
        {
            if (id != 1 || costType != 1) throw new GameplayException("飞升成长分支或消耗方式无效。");
            AscensionHelper.RequireUnlocked(role, config);
        }
        if (type is >= 230 and <= 233)
            AstrolabeHelper.RequireGrowth(role, config, type, id, costType);
        // 创灭先校验准确传承和穿戴，专属天赋交由创灭执行器消费。
        if (type is >= 257 and <= 261)
            CreationGrowthHelper.RequireGrowth(role, config, type, id);
        // 肉身的部位规则由独立模块处理，仍复用同一127等级事实与结果通知。
        if (type == 165)
        {
            if (costType != 1)
                throw new GameplayException("肉身成长没有此种消耗方式。");
            MainlandSupportHelper.UpgradeBodyPart(role, config, id);
            return true;
        }
        JsonElement current = Current(role, config, type, id);
        int nextLevel = checked(Level(role, type, id) + 1);
        if (!Branches(config, type).GetProperty(id.ToString(CultureInfo.InvariantCulture))
                .TryGetProperty(nextLevel.ToString(CultureInfo.InvariantCulture), out JsonElement next))
            throw new GameplayException("该成长已达当前配置上限。");
        if (type == 179 && !ThanosSkillHelper.CanUpgrade(role, config, id, nextLevel))
            throw new GameplayException("该原石的下一层能力尚未具备完整执行条件。");
        RequireUpgrade(role, config, type, id, current, next);
        // 吞噬按真实部位和品阶选择背包实例；明确UID不得改成仅按展示道具号扣除。
        ConsumeDevour(role, config, current, selected);
        string costName = costType == 1 ? "cost1" : "cost2";
        if (!current.TryGetProperty(costName, out JsonElement costs))
            throw new GameplayException("该成长没有此种升级消耗。");
        var rates = Rates(role, config, current);
        int rate = costType == 1 ? rates.First : rates.Second;
        // 专属减耗只作用本系统；不足一份向上取整，免费解锁的零成本不送入支付器。
        double costMultiplier = PermanentItemRuleHelper.LevelCostMultiplier(role, type);
        int specType = CombatEffectHelper.Number(current, "specType");
        int reduction = specType == 0 ? 0 : PrivilegeHelper.SpecialAttributes(role, config).GetValueOrDefault(specType);
        JsonElement reductions = default;
        if (reduction > 0 && config.TryEntry("AttrPowerConfig", 2, out JsonElement specialPower) &&
            specialPower.TryGetProperty(specType.ToString(CultureInfo.InvariantCulture), out JsonElement power))
            power.TryGetProperty("reduceItem", out reductions);
        // 万界觉醒(236)每层都要「万界圣魂」750052×1，而750052只在声望商店40/1出售
        // （500000声望），本服没有任何声望产出，实测点觉醒恒报“道具数量不足”。
        // 本服按“只保留元宝消耗”处理：跳过不可获得的材料项，其余成本与成功率不变。
        IEnumerable<RewardInfo> payable = RewardHelper.Read(costs);
        if (type == 236)
            payable = payable.Where(cost => cost.Id != 750052);
        // 首次合道飞升(265/1 从0级升到1级)免收天衍之气：配置里天衍之气只有「太乙炉炼制」
        // 和「飞升之路」两条来源，而这两处又都要求飞升等级≥1(炼制还得先开飞升)，
        // 全新存档会卡在"需要1000天衍之气但你一份都没有"的死循环里。首级放行后，
        // 太乙炉与飞升之路正常开放，后续每级仍按配置收1000天衍之气。
        if (type == 265 && id == 1 && Level(role, 265, 1) == 0)
            payable = [];
        RewardHelper.Consume(role, config, payable.Select(cost =>
            new RewardInfo(cost.Type, cost.Id, checked((long)Math.Ceiling(cost.Count * costMultiplier *
                (reductions.ValueKind == JsonValueKind.Array && reductions.EnumerateArray().Any(row =>
                    CombatEffectHelper.Number(row, "id") == cost.Id &&
                    CombatEffectHelper.Number(row, "type") == cost.Type) ? Math.Max(0, 1 - reduction / 10000d) : 1)))))
            .Where(cost => cost.Count != 0));
        bool success = Random.Shared.Next(10000) < rate;
        if (success)
        {
            // 打造值属于部位，只扣当前层门槛；须在推进等级前读取成本。
            if (type == 260)
                CreationEquipmentHelper.ConsumeGrowthExperience(role, config, id);
            role.Game.Counters[$"level-system:{type}:{id}"] = nextLevel;
            // 等级与该层解锁道具同次保存，重复升级请求无法再次获得同层奖励。
            if (next.TryGetProperty("rewards", out JsonElement rewards))
                RewardHelper.Apply(role, config, RewardHelper.Read(rewards));
            GameplayEventHelper.OnEvent(role, config, new GameplayEvent("level-growth", type, 1, role.MapId));
        }
        return success;
    }

    /// <summary>识别固定九阶剑魂道具的准确目标等级，不把全部useType6开放成任意成长直升。</summary>
    /// <param name="entry">ItemConfig准确条目。</param><returns>属于已接通的剑魂道具时为真。</returns>
    internal static bool IsTargetItem(JsonElement entry)
    {
        int itemId = CombatEffectHelper.Number(entry, "id");
        return itemId is >= 213301 and <= 213309 && CombatEffectHelper.Number(entry, "useType") == 6 &&
            entry.TryGetProperty("useArg", out JsonElement arguments) && arguments.ValueKind == JsonValueKind.Array &&
            arguments.GetArrayLength() == 1 && arguments[0].ValueKind == JsonValueKind.Array &&
            arguments[0].GetArrayLength() == 3 && arguments[0][0].GetInt32() == 180 &&
            arguments[0][1].GetInt32() == 1 && arguments[0][2].GetInt32() == itemId - 213300;
    }

    /// <summary>识别成长系统直升道具，形如useArg=[[成长类型,分支,目标阶]]，与转生丹的[2,1,转数]区分。</summary>
    /// <param name="entry">ItemConfig准确条目。</param><returns>属于已开放成长类型的直升道具时为真。</returns>
    internal static bool IsJumpItem(JsonElement entry)
    {
        if (CombatEffectHelper.Number(entry, "useType") != 6 ||
            !entry.TryGetProperty("useArg", out JsonElement arguments) ||
            arguments.ValueKind != JsonValueKind.Array || arguments.GetArrayLength() != 1 ||
            arguments[0].ValueKind != JsonValueKind.Array || arguments[0].GetArrayLength() != 3)
            return false;
        int type = arguments[0][0].GetInt32();
        return type != 2 && Types.Contains(type) && arguments[0][1].GetInt32() > 0 &&
            arguments[0][2].GetInt32() > 0;
    }

    /// <summary>
    /// 把单个成长分支直接设到指定档位，供配置形态不规范的直升道具使用。
    /// 21221「肉身成圣直升2阶」在 ItemConfig 里是 useType1 + 无 useArg（普通随机礼包形态），
    /// IsJumpItem 认不出来，实机表现是「点使用没反应/报礼包随机分支」；说明文写的是
    /// 「肉身成圣套装立即提升至2阶」，只能按道具号在服务端补一份[[167,1,2]]口径。
    /// </summary>
    /// <param name="role">失败整体丢弃的角色候选。</param>
    /// <param name="config">固定配置。</param>
    /// <param name="type">成长类型。</param><param name="branch">成长分支。</param><param name="level">目标档位。</param>
    internal static void ForceLevel(RoleInfo role, GameConfig config, int type, int branch, int level)
    {
        if (!Types.Contains(type) ||
            !Branches(config, type).TryGetProperty(branch.ToString(CultureInfo.InvariantCulture),
                out JsonElement levels) ||
            !levels.TryGetProperty(level.ToString(CultureInfo.InvariantCulture), out _))
            throw new GameplayException("该直升档位超出成长配置，物品已保留。");
        if (Systems.TryGetValue(type, out int system) && !role.Game.OpenSystems.Contains(system))
            throw new GameplayException("该成长系统尚未开启。");
        role.Game.Counters[$"level-system:{type}:{branch}"] = level;
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("level-growth", type, 1, role.MapId));
    }

    /// <summary>把成长系统直接提升到配置档位；跨过的中间层不补发奖励，也不扣任何升级成本。</summary>
    /// <param name="role">失败整体丢弃的角色候选。</param>
    /// <param name="config">固定配置。</param>
    /// <param name="entry">已核实物品。</param>
    /// <param name="count">本次使用数量，直升道具只允许一件。</param>
    internal static void UseJumpItem(RoleInfo role, GameConfig config, JsonElement entry, int count)
    {
        if (count != 1 || !IsJumpItem(entry))
            throw new GameplayException("该直升道具的目标成长或使用数量无效，物品已保留。");
        JsonElement target = entry.GetProperty("useArg")[0];
        int type = target[0].GetInt32(), id = target[1].GetInt32(), level = target[2].GetInt32();
        if (!Branches(config, type).TryGetProperty(id.ToString(CultureInfo.InvariantCulture),
                out JsonElement levels) ||
            !levels.TryGetProperty(level.ToString(CultureInfo.InvariantCulture), out _))
            throw new GameplayException("该直升档位超出成长配置，物品已保留。");
        JsonElement baseConfig = config.Entry("LevelTypeBaseConfig", type);
        int sysLimit = CombatEffectHelper.Number(baseConfig, "sysLimit");
        if (Systems.TryGetValue(type, out int system) && !role.Game.OpenSystems.Contains(system) ||
            sysLimit > 0 && !role.Game.OpenSystems.Contains(sysLimit))
            throw new GameplayException("该成长系统尚未开启。");
        if (baseConfig.TryGetProperty("unLockLimit", out JsonElement unlock))
            RequireLevels(role, unlock);
        // 圣魂附体等直升道具在ItemConfig.cond写明前置成长等级（如195>=1），
        // 使用生效前按真实条件校验，避免绕过直升门槛。
        if (entry.TryGetProperty("cond", out JsonElement conditions))
            GameplayConditionHelper.Require(role, config, conditions);
        int totalLimit = CombatEffectHelper.Number(baseConfig, "totalLvLimit");
        if (totalLimit > 0 && level > totalLimit)
            throw new GameplayException("该直升档位超过成长总上限，物品已保留。");
        if (Level(role, type, id) >= level)
        {
            // 道具说明写明：成长等阶已达到或超过该直升档时折算补偿（21124 神光之躯直升200阶 →
            // 100W 灵符；21125/21256 同款；10159/10160/10169 折灵符，280160/280180 折灵符）。
            // 原实现一律抛“当前等阶已达到该直升档位”，实机表现为“使用报错”，
            // 与说明文完全相反。有 recycleRewards 就按它兑现，没有才保留原来的拒绝。
            RewardInfo[] compensation = [];
            if (entry.TryGetProperty("secRecycleRewards", out JsonElement secondary) &&
                secondary.ValueKind == JsonValueKind.Array && secondary.GetArrayLength() > 0)
                compensation = RewardHelper.Read(secondary);
            else if (entry.TryGetProperty("recycleRewards", out JsonElement recycle) &&
                recycle.ValueKind == JsonValueKind.Array && recycle.GetArrayLength() > 0)
                compensation = RewardHelper.Read(recycle);
            if (compensation.Length == 0)
                throw new GameplayException("当前等阶已达到该直升档位，物品已保留。");
            RewardHelper.Apply(role, config, compensation);
            GameplayEventHelper.OnEvent(role, config, new GameplayEvent("item-jump-compensate", type, 1, role.MapId));
            return;
        }
        // 等阶事实与属性重算同次保存；中间层解锁奖励不因跳跃补发。
        role.Game.Counters[$"level-system:{type}:{id}"] = level;
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("level-growth", type, 1, role.MapId));
    }

    /// <summary>使用已由外层扣除的剑魂道具，严格逐阶替换成长来源，不叠加物品展示镜像属性。</summary>
    /// <param name="role">失败整体丢弃的角色候选。</param><param name="config">固定配置。</param>
    /// <param name="entry">已核实物品。</param><param name="count">本次使用数量，剑魂只允许一件。</param>
    internal static void UseTargetItem(RoleInfo role, GameConfig config, JsonElement entry, int count)
    {
        if (count != 1 || !IsTargetItem(entry))
            throw new GameplayException("剑魂道具或使用数量无效。");
        int target = entry.GetProperty("useArg")[0][2].GetInt32();
        if (target != Level(role, 180, 1) + 1)
            throw new GameplayException("请按剑魂当前等阶依次激活，已激活等阶不能重复使用。");
        JsonElement current = Current(role, config, 180, 1);
        JsonElement next = Branches(config, 180).GetProperty("1").GetProperty(target.ToString(CultureInfo.InvariantCulture));
        RewardInfo[] costs = RewardHelper.Read(current.GetProperty("cost1")).ToArray();
        if (costs.Length != 1 || costs[0].Type != 1 || costs[0].Id != CombatEffectHelper.Number(entry, "id") ||
            costs[0].Count != count)
            throw new InvalidDataException("剑魂道具与当前成长成本不一致。");
        if (entry.TryGetProperty("cond", out JsonElement conditions))
            GameplayConditionHelper.Require(role, config, conditions);
        RequireUpgrade(role, config, 180, 1, current, next);
        // 本方法不再次扣物品；学习事实由调用方与原始使用消耗在同一角色快照保存。
        role.Game.Counters["level-system:180:1"] = target;
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("level-growth", 180, 1, role.MapId));
    }

    /// <summary>升级与精确道具激活共用前置和下一层技能校验，所有验证均在支付前执行。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    /// <param name="type">成长类型。</param><param name="id">分支。</param>
    /// <param name="current">升级成本所在层。</param><param name="next">准备获得的下一层。</param>
    private static void RequireUpgrade(RoleInfo role, GameConfig config, int type, int id,
        JsonElement current, JsonElement next)
    {
        if (current.TryGetProperty("levelTypeLimit", out JsonElement requirements))
            RequireLevels(role, requirements);
        BagHelper.CheckPropertyLimits(role, current, config);
        if (current.TryGetProperty("posLimit", out JsonElement position))
        {
            int slot = position.ValueKind == JsonValueKind.Array ? position[role.Job - 1].GetInt32() : position.GetInt32();
            if (!role.Game.Items.Any(item => item.EquipSlot == slot))
                throw new GameplayException("请先穿戴该成长对应部位的装备。");
        }
        if (current.TryGetProperty("taskLimit", out JsonElement tasks) &&
            !GameplayConditionHelper.TaskLimitsSatisfied(role, config, tasks))
            throw new GameplayException("尚未完成该成长的前置任务。");
        JsonElement baseConfig = config.Entry("LevelTypeBaseConfig", type);
        int totalLimit = CombatEffectHelper.Number(baseConfig, "totalLvLimit");
        if (totalLimit > 0 && Branches(config, type).EnumerateObject().Sum(branch =>
                Level(role, type, int.Parse(branch.Name, CultureInfo.InvariantCulture))) >= totalLimit)
            throw new GameplayException("该成长的总分配等级已达上限。");
        if (config.TryEntry("LevelTypeIdConfig", type, out JsonElement ids) &&
            ids.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out JsonElement idConfig) &&
            idConfig.TryGetProperty("unLockLimit", out JsonElement unlock))
            RequireLevels(role, unlock);
        if (type is >= 200 and <= 203 && Level(role, 199, type - 199) <
            config.Table("MiscConfig").GetProperty("ThorBattleBodyCheckLv").GetInt32())
            throw new GameplayException("对应凝体尚未达到炼身开放等级。");
        // 末阶JSON重复了右足并漏掉两部位；UI明确全部部位同阶，按UI补足十个真实前置。
        if (type == 167 && Enumerable.Range(1, 10).Any(part =>
                Level(role, 165, part) < Level(role, type, id) + 1))
            throw new GameplayException("肉身全部十个部位尚未达到套装所需等阶。");
        if (current.TryGetProperty("cond", out JsonElement conditions))
            GameplayConditionHelper.Require(role, config, conditions);
        // 206终极领域的670xxxxx是客户端AreaCC按EnProp.areaSkill表现的领域被动技能
        // (isCountryWar/isCreateDestroy/passive，calcType=13)，不属于普通战斗脚本路径；
        // 与179原石一样只登记等级与属性事实，不能因缺少战斗脚本拒绝激活。
        if (type == 179 || type == 206 || type is >= 257 and <= 261)
            return;
        // 当前层替换的技能必须均有脚本执行路径，不能支付后留下纯显示能力。
        if (next.TryGetProperty("skills", out JsonElement skills))
            foreach (string job in new[] { "0", role.Job.ToString(CultureInfo.InvariantCulture) }.Distinct())
                if (skills.TryGetProperty(job, out JsonElement values) &&
                    values.EnumerateArray().Any(value => !SkillRegistry.CanCreate(value.GetInt32(), config)))
                    throw new GameplayException("下一层技能能力尚未完整接入。");
    }

    /// <summary>读取当前层的普通属性来源，特殊属性category=2留给0/62单独同步。</summary>
    /// <param name="role">已经激活分支的角色。</param><param name="entry">当前层配置。</param>
    /// <returns>按通用和职业顺序排列的原始属性。</returns>
    internal static IEnumerable<KeyValuePair<int, double>> Attributes(RoleInfo role, JsonElement entry)
    {
        if (!entry.TryGetProperty("attrs", out JsonElement attributes) || attributes.ValueKind != JsonValueKind.Object)
            yield break;
        foreach (string key in new[] { "0", role.Job.ToString(CultureInfo.InvariantCulture) }.Distinct())
            if (attributes.TryGetProperty(key, out JsonElement rows))
                foreach (JsonElement row in rows.EnumerateArray())
                    if (CombatEffectHelper.Number(row, "category") != 2)
                        yield return new(CombatEffectHelper.Number(row, "type"),
                            row.GetProperty("value").GetDouble());
    }

    /// <summary>收集火龙成长当前有效的特殊属性，同一specAttr和attrs镜像只采用specAttr。</summary>
    /// <param name="role">角色成长事实。</param><param name="config">固定配置。</param>
    /// <returns>特殊属性编号和值。</returns>
    internal static IEnumerable<KeyValuePair<int, int>> SpecialAttributes(RoleInfo role, GameConfig config)
    {
        foreach (int type in Types.Where(type => !(type >= 257 && type <= 261) && type != 265))
            foreach (JsonProperty branch in Branches(config, type).EnumerateObject())
            {
                int id = int.Parse(branch.Name, CultureInfo.InvariantCulture);
                if (Level(role, type, id) <= 0) continue;
                JsonElement entry = Current(role, config, type, id);
                HashSet<int> explicitTypes = [];
                if (entry.TryGetProperty("specAttr", out JsonElement attributes))
                    foreach (JsonElement row in attributes.EnumerateArray())
                    {
                        int attributeType = CombatEffectHelper.Number(row, "type");
                        explicitTypes.Add(attributeType);
                        yield return new(attributeType, CombatEffectHelper.Number(row, "value"));
                    }
                if (!entry.TryGetProperty("attrs", out JsonElement ordinary))
                    continue;
                // category2只同步到特殊属性；specAttr已提供的同号镜像不能再贡献一次。
                foreach (string job in new[] { "0", role.Job.ToString(CultureInfo.InvariantCulture) }.Distinct())
                    if (ordinary.TryGetProperty(job, out JsonElement rows))
                        foreach (JsonElement row in rows.EnumerateArray())
                            if (CombatEffectHelper.Number(row, "category") == 2 &&
                                !explicitTypes.Contains(CombatEffectHelper.Number(row, "type")))
                                yield return new(CombatEffectHelper.Number(row, "type"),
                                    CombatEffectHelper.Number(row, "value"));
            }
    }

    /// <summary>读取成长当前层技能与最高剑修分身里程碑，升级替换前一层而非永久累积。</summary>
    /// <param name="role">已提交角色。</param><param name="config">固定配置。</param>
    /// <returns>当前有效技能编号。</returns>
    internal static IEnumerable<int> SkillIds(RoleInfo role, GameConfig config)
    {
        foreach (int type in Types.Where(type => type != 179 && (type is < 257 or > 261)))
            foreach (JsonProperty branch in Branches(config, type).EnumerateObject())
            {
                int id = int.Parse(branch.Name, CultureInfo.InvariantCulture);
                if (Level(role, type, id) <= 0) continue;
                JsonElement entry = Current(role, config, type, id);
                if (!entry.TryGetProperty("skills", out JsonElement skills)) continue;
                foreach (string job in new[] { "0", role.Job.ToString(CultureInfo.InvariantCulture) }.Distinct())
                    if (skills.TryGetProperty(job, out JsonElement values))
                        foreach (JsonElement value in values.EnumerateArray())
                            yield return value.GetInt32();
            }
        // UI里程碑才授予分身；24/27/30级逐阶替换，只加入当前最高档技能。
        int cloneSkill = DragonSwordHelper.CloneSkillId(role);
        if (cloneSkill > 0)
            yield return cloneSkill;
        // 原石被动拥有与通用效果不同的UI语义，只从专属执行模块取得能力列表。
        foreach (int skillId in ThanosSkillHelper.GetSkillIds(role, config))
            yield return skillId;
        foreach (JsonElement suit in GrowthSuits(role, config))
            if (suit.TryGetProperty("skill", out JsonElement skills))
                foreach (JsonElement value in skills.EnumerateArray())
                    yield return value.GetInt32();
    }

    /// <summary>按客户端件数门槛选择每组最高共鸣；不同件数组叠加，相同组低阶不重复贡献。</summary>
    /// <param name="role">真实成长事实。</param><param name="config">固定套装配置。</param>
    /// <returns>当前已激活的共鸣配置。</returns>
    internal static IEnumerable<JsonElement> GrowthSuits(RoleInfo role, GameConfig config)
    {
        foreach (int type in Types)
        {
            if (!config.TryEntry("LevelTypeSuitConfig", type, out JsonElement groups))
                continue;
            int[] levels = Branches(config, type).EnumerateObject().Select(branch =>
                Level(role, type, int.Parse(branch.Name, CultureInfo.InvariantCulture))).OrderDescending().ToArray();
            foreach (JsonProperty group in groups.EnumerateObject())
            {
                int number = int.Parse(group.Name, CultureInfo.InvariantCulture);
                if (number < 1 || number > levels.Length || levels[number - 1] <= 0) continue;
                JsonElement active = group.Value.EnumerateObject().Select(pair => pair.Value)
                    .Where(row => CombatEffectHelper.Number(row, "needLv") <= levels[number - 1])
                    .OrderByDescending(row => CombatEffectHelper.Number(row, "needLv")).FirstOrDefault();
                if (active.ValueKind == JsonValueKind.Object) yield return active;
            }
        }
    }

    /// <summary>验证准确的type/id/level三元组前置。</summary>
    /// <param name="role">当前事实。</param><param name="requirements">固定前置列表。</param>
    private static void RequireLevels(RoleInfo role, JsonElement requirements)
    {
        foreach (JsonElement requirement in requirements.EnumerateArray())
            if (requirement.ValueKind != JsonValueKind.Array || requirement.GetArrayLength() != 3 ||
                GameplayConditionHelper.Level(role, requirement[0].GetInt32(), requirement[1].GetInt32()) < requirement[2].GetInt32())
                throw new GameplayException("尚未达到该成长分支的前置等级。");
    }

    /// <summary>消费主背包或乾坤袋中的吞噬材料；选材仍验证部位、品阶、数量且不消费身上装备。</summary>
    /// <param name="role">失败整体丢弃的候选。</param><param name="config">固定配置。</param>
    /// <param name="current">当前成本层。</param><param name="selected">客户端明确选择，空时稳定自动选择。</param>
    private static void ConsumeDevour(RoleInfo role, GameConfig config, JsonElement current,
        IReadOnlyList<(long Uid, int Count)>? selected)
    {
        if (!current.TryGetProperty("cost4", out JsonElement costs) || costs.GetArrayLength() == 0)
        {
            if (selected is { Count: > 0 }) throw new GameplayException("该成长不接受吞噬选材。");
            return;
        }
        int slot = current.GetProperty("posLimit").GetInt32();
        Dictionary<long, int> remaining = selected is { Count: > 0 }
            ? selected.ToDictionary(value => value.Uid, value => value.Count) : [];
        if (remaining.Values.Any(value => value <= 0)) throw new GameplayException("吞噬数量无效。");
        foreach (JsonElement cost in costs.EnumerateArray())
        {
            int required = cost.GetProperty("count").GetInt32(), rank = CombatEffectHelper.Number(cost, "itemRank");
            // 显式UID和自动选材都可来自乾坤袋，仓库和已穿戴实例始终排除。
            foreach (ItemInfo item in role.Game.Items.Where(item => item.BagType is 1 or 8 && item.EquipSlot < 0)
                         .OrderBy(item => item.Uid).ToArray())
            {
                JsonElement entry = BagHelper.ItemConfig(config, item.ItemId);
                JsonElement description = config.Entry("ItemDescConfig", entry.GetProperty("descIndex").GetInt32());
                if (CombatEffectHelper.Number(entry, "itemRank") < rank ||
                    !description.TryGetProperty("pos", out JsonElement positions) ||
                    !positions.EnumerateArray().Any(position => position.GetInt32() == slot)) continue;
                int take = Math.Min(required, remaining.Count > 0 || selected is { Count: > 0 }
                    ? remaining.GetValueOrDefault(item.Uid) : item.Count);
                if (take <= 0 || take > item.Count) continue;
                BagHelper.Remove(role, item.Uid, take);
                if (selected is { Count: > 0 }) remaining[item.Uid] -= take;
                required -= take;
                if (required == 0) break;
            }
            if (required > 0) throw new GameplayException("符合部位与品阶的吞噬材料不足。");
        }
        if (remaining.Values.Any(value => value != 0)) throw new GameplayException("选中的吞噬材料不符合本层消耗。");
    }

    /// <summary>按客户端角色战斗属性条件执行组内AND，未知条件不作为满足处理。</summary>
    /// <param name="role">带完整面板的候选角色。</param><param name="group">一个OR分支。</param>
    /// <returns>组内所有条件已确认且均满足时为true。</returns>
    private static bool PassGroup(RoleInfo role, JsonElement group)
    {
        if (group.ValueKind != JsonValueKind.Array || group.GetArrayLength() == 0)
            return false;
        foreach (JsonElement condition in group.EnumerateArray())
        {
            if (CombatEffectHelper.Number(condition, "type") != 27 ||
                !condition.TryGetProperty("limit", out JsonElement limits))
                return false;
            foreach (JsonElement limit in limits.EnumerateArray())
            {
                int id = limit.GetProperty("id").GetInt32();
                double actual = id == 237 ? role.Game.Currencies
                    .Where(currency => currency.Type == 60).Sum(currency => (double)currency.Amount) :
                    role.Game.Attributes.GetValueOrDefault(id);
                double expected = limit.GetProperty("value").GetDouble();
                bool passed = limit.GetProperty("type").GetString() switch
                {
                    ">=" => actual >= expected, ">" => actual > expected, "<=" => actual <= expected,
                    "<" => actual < expected, "==" => actual == expected, "!=" => actual != expected,
                    _ => false
                };
                if (!passed) return false;
            }
        }
        return true;
    }
}
