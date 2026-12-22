using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>仅开放本批已有业务处理的系统，使用客户端的等级、转生、所属日历与表现条件。</summary>
internal static class GameplaySystemHelper
{
    /// <summary>
    /// 「进阶」面板右侧成长页签对应的系统编号（LevelTypeBaseConfig.sysLimit）：
    /// 烈焰魔躯、神光之躯、弑神之力、修真、修假、寒冰血脉、鸿蒙剑气、不灭金身、不灭龙魂、天魔杀气。
    /// 这些系统的原表门槛是表现属性165（当前大陆）>=N，必须逐个到条件才开放。
    /// </summary>
    private static readonly HashSet<int> AdvancedTabSystems = [890, 698, 699, 763, 764, 794, 641, 875, 876, 680];

    /// <summary>
    /// 「锻造」面板右侧页签对应的系统编号：装备龙气784、装备刻印714、斗盾淬炼660、终极吞噬661、
    /// 装备强化677（饰品强化共用该页签）、宝石241、幸运448。这些也按原表门槛逐个开放。
    /// </summary>
    private static readonly HashSet<int> ForgeTabSystems = [784, 714, 660, 661, 677, 241, 448];

    /// <summary>战令系统号：OpenSystemConfig[226] 原表要求 35 级，统帅令直购挂在它的开放状态上。</summary>
    private const int WarOrderSystem = 226;

    /// <summary>按固定配置核对所需系统，不将未知活动或高级玩法批量置为开启。</summary>
    /// <param name="role">候选角色及个人日历。</param><param name="config">只读配置及全服例外日历。</param>
    public static void Refresh(RoleInfo role, GameConfig config)
    {
        HashSet<int> required = [1054, 1143, 277, 643, 944, 558, 247, 424, 468, 958,
            656, 664, 704, 705, 706, 788, 990, 996, 1004, 1064, 1097, 1098, 1099,
            679, 708, 700, 714, 752, 730, 715, 991, 1070, 1081, 1063, 1065, 1079,
            602, 648, 653, 655, 662, 672, 677, 680, 702, 707, 708, 709, 719, 726,
            274, 727, 728, 729, 746, 748, 753, 754, 755, 756, 757, 758, 759, 760, 761,
            226, 710, 807, 936, 937, 938, 1008, 1120,
            744, 723, 854, 892, 878, 955, 940, 988, 742, 942, 1091, 1092,
            // 924仙玉回收的OpenSystemConfig写死表现属性165>=10（第10大陆），本地跳大陆后
            // 道具表的仙玉页物品能回收，但RequireXianYuItem会先因系统未开报"仙玉回收系统尚未开放"。
            // 735荡妖除魔是DailyLimitActivityConfig[40]与日历第7项的入口sysId，openday2门槛
            // 让本地报名后无法参加。两者一并纳入白名单并按个人首日开放。
            924, 735,
            // 974乾坤袋背包：OpenSystemConfig写死openday18，但required清单过去漏掉该系统，
            // Refresh不会加入OpenSystems，导致双击乾坤袋道具270143激活时 UniverseBagHelper
            // .RequireUpgrade 报"乾坤袋尚未开启"。纳入白名单并按配置个人开服日放行。
            974,
            // 装备槽位657/852依赖角色开放状态，缺少刷新会使客户端显示入口却无法穿戴。
            // 645为刀荡乾坤，漏加会让客户端入口可点但激活被服务端拒绝。
            // 910为加官进爵，遗漏会让27/94原生入口始终关闭；
            // 572为灵符矿洞，缺少开放状态会让客户端矿工升级与任务入口始终关闭。
            // 875不灭金身、876不灭龙魂的成长用sysLimit读取开放状态，漏加会让这两个入口
            // 即使大陆和材料达标也被LevelGrowthHelper.Upgrade以"该成长系统尚未开启"拒绝。
            // 651通关特权是RechargeWelfareGiftConfig[1].openId，漏加会让客户端isSysOpen(651)
            // 始终为假，购买入口与特权礼包图标都被隐藏。
            // 798领域神通是LevelTypeBaseConfig[206].sysLimit，漏加会让终极领域(AreaCC)
            // 的isSysOpen(798)与AreaRedPoint始终关闭，且升级被以"该成长系统尚未开启"拒绝。
            // 2活动功能是MainIconConf[49]"开服活动"按钮(main_btn_kaifuhuodong,windowType [41])
            // 的sysId；漏加时客户端checkSysCond恒假，主界面入口整体不出现，
            // 玩家表现为"开服活动等相关活动没有点击入口"。41组1号即ActPanel(arg 9)。
            // 619活动日历指向缺失的CustomWinConf[358]，1039今日活动依赖未接的OnTimeActivity，
            // 两者暂不开启，避免出现点了没有内容的空入口。
            // 245"合成"是MainIconConf[3](main_btn_hecheng,windowType [2])的sysId，漏加会让
            // 合成入口整体不生成、背包里的合成页无法进入，玩家表现为"合成功能无法使用"。
            // 241"宝石"是OpenSystemConfig宝石(openlevel100)的sysId；宝石合成已在
            // CompoundHelper的8族接通，漏加会让宝石界面的合成/镶嵌入口不可用。
            // 773"限时活动日历"是MainIconConf[252]窗口404第4页签(CalendarShowPanel)的limitSysId，
            // 也是本服“活动日历”入口读取的系统号；不开放时页签与日历入口整体消失。
            // 537瑶池圣境/743瑶池圣地/842瑶池仙境是三个副本入口的openId，客户端
            // DragonDomainMapItem与RuneLandFloorItem用isSysOpen(openId)判定地图锁定；
            // 这三个系统此前未列入白名单，等级转生条件虽满足也恒显示锁定而无法进入。
            642, 645, 657, 696, 733, 852, 910, 572, 875, 876, 651, 798, 2, 245, 241, 773, 537, 743, 842,
            // 741“沉默秘境”即剑魂秘境（SilentFb，协议系统61）的 OpenSystemConfig 条目，
            // 客户端首领面板的入口按钮走 GainItemConfig[1567].sysId=741；该条目未开放时
            // 只弹“进入第10大陆开启沉默秘境”，连窗口都不打开。门槛是 taskLimit[[92,1,10]]。
            741,
            // 神龙启示录(LoongTheRevelation)的章节页签按 OpenSystemConfig[811..820/912/1024]
            // 与主宰页签[929/930/932/933/936/937/938]判定 isSysOpen；这些条目只是章节入口，
            // 门槛全是1级/个人开服日，不进白名单时14章页签整体灰掉、任务也不会下发。
            811, 812, 813, 814, 815, 816, 817, 818, 819, 820, 912, 1024,
            929, 930, 932, 933, 936, 937, 938,
            // 821~830 是各章章节奖励任务的 showSysId，getMaxTabCfg 要求 sysId 与
            // showSysId 同时 isSysOpen；漏掉时整章不会被选中，面板显示为空。
            821, 822, 823, 824, 825, 826, 827, 828, 829, 830,
            // 739"技能纹章"是EquipTypeConfig 760~779(fnopenLimit=739)的功能门槛，
            // 客户端checkPosOpen对760~779逐个isSysOpen(739)；该条目未开放时，
            // 背包里使用火龙铭纹等纹章装备只会弹"技能纹章孔位暂未解锁"。
            // 907"职业天赋"是ElevateConf[123]的开放系统，漏加时入口图标与红点都不生成。
            // 695"职业神兵任务立即完成"是GodsTransformTaskConfig觉醒进阶任务的sysId，
            // 客户端按OpenSystemConfig[695]显示材料跳过按钮；服务端白名单漏掉时
            // TaskHelper.FinishByCost会被IsAssigned拒绝并提示"任务前置尚未开放"。
            // 712"天道祖师"是EquipTypeConfig 740~747八件天道祖师装备槽的fnopenLimit，
            // 也是ComposeConfig[104]天道祖师合成的入口系统；漏加时装备槽客户端恒关闭，
            // 表现为“盘古里的天道祖师装备无法装备”。
            // 920「封神大世界」原服要求第15大陆表现属性，本地跳大陆后地图条件永远不满足；
            // 地图与刷怪已按本地公共图放行，入口系统也要同步开放。
            // 636是CalendarActConfig[3]「世界BOSS」的sysId：OpenSystemConfig[636]写死
            // openlevel=100/idType=1，本地日历入口恒不满足，活动可看见但点参与被拦。
            739, 907, 695, 712, 920, 636,
            // 18"行会功能"是MainIconConf[6](main_btn_hanghui,iconRuleCls=GuildRule)与[191]
            // (玩法图标GuildPlayInterfaceRule)的sysId；OpenSystemConfig[18]虽是openday1/80级，
            // 但过去required清单漏掉该系统，Refresh不会放入OpenSystems，客户端isSysOpen(18)
            // 恒假导致主界面行会按钮整体不生成，表现为"不显示行会按钮"。
            // 713"生肖化神"是ZodiacBloodlineAwakeningPanel.canShow的isSysOpen编号，也是
            // ZodiacAwakeType.bloodline血脉觉醒面板入口；OpenSystemConfig[713]写死
            // 表现属性165>=15(第15大陆)，本地跳大陆后条件恒不满足，点击血脉觉醒被客户端
            // 拦下并提示"该合成系统尚未开放"。纳入白名单后按个人条件开放入口。
            18, 713,
            // 本批入口：660斗盾淬炼(原openday1本应开,漏在白名单外)、632活动预告/必爆神宝
            // (原openlevel120)、890烈焰魔躯/698神光之躯/699弑神之力(表现属性165>=11/13/14)、
            // 746异界征途与741沉默鸿钧秘境(taskLimit第15/10大陆)、以及世界地图大世界
            // 851/932圣体遗迹、926/933西游大世界、927/934五行地狱(openday或表现属性门槛)。
            // 本地服主线跳大陆且等级节奏不同，这些门槛恒不满足，入口被客户端isSysOpen隐藏或
            // 点「参与/前往」报「该任务依赖的玩法尚未开放」/「敬请期待」。统一按个人首日放行。
            660, 632, 890, 698, 699, 746, 741, 851, 932, 926, 933, 927, 934,
            // 本批入口系统：这些条目过去完全漏在required白名单外，Refresh不会处理，
            // 客户端isSysOpen恒假导致入口整体隐藏或点"前往/参与"被拦。
            // 跨服战令992(openday18)、武道之巅979(openTaskId任务门槛)、圣体神兵850(openday30)、
            // 圣体遗迹810(openday30)、登仙台766/天罚殿762(openday20+表现属性165>=13)、
            // 魂兽领域948(openday10)、军神赞助1006(openday8)、天帝宝库778(openday10)、
            // 传承记忆770(chapterIds第28章)、屠龙战场385(openday8)。
            // 本地服为主跳大陆节奏(大陆16/开服第50天)，openday与165门槛均满足；
            // 979/770的openTaskId/chapterIds另走首日例外，与653/811等同类入口一致。
            992, 979, 850, 810, 766, 762, 948, 1006, 778, 770, 385,
            // 317荣誉商店(openlevel100/openday3)、768登仙台与787天帝宝库的同玩法影子ID、
            // 925圣体遗迹影子ID、1111体力药水(lv3000/openday25)：均漏在白名单外导致入口隐藏；
            // 角色等级25860/第50天满足其门槛。776火龙赐福高级openday61本地第50天不满足，暂不纳入。
            317, 768, 787, 925, 1111];
        // 变强攻略子系统必须走同一套大陆、个人日历、装备及任务门槛，不能仅因handler存在而开放。
        required.UnionWith(LevelGrowthHelper.Systems.Values);
        foreach (JsonProperty map in config.Table("EquipTreasuryMapConfig").EnumerateObject())
            if (map.Value.TryGetProperty("sysId", out JsonElement id))
                required.Add(id.GetInt32());
        JsonElement systems = config.Table("OpenSystemConfig");
        // 694“沙城争霸”曾随跨服活动窗口一起开放，本地活动日历改用773作为入口，
        // 保留694会让窗口404里的沙城争霸捐赠/新地图页签重新出现，故从旧存档中清除。
        role.Game.OpenSystems.Remove(694);
        // 全部开放模式（GameSetting/OpenAllSystems=1）：原服各玩法的开启门槛是大陆章节、任务编号
        // 与表现属性165，本服主线跳大陆且节奏不同，逐条条件校验会让大量入口在客户端 isSysOpen 处
        // 整体隐藏、或点“前往/参与”只弹条件提示。这里直接把 OpenSystemConfig 的全部系统号置为已开启，
        // 0/68 下发的 serverOpenList 随之完整，客户端所有玩法图标与页签都会出现。
        if (config.OpenAllSystems)
        {
            foreach (JsonProperty system in systems.EnumerateObject())
            {
                if (!int.TryParse(system.Name, NumberStyles.Integer, CultureInfo.InvariantCulture,
                        out int opened))
                    continue;
                // 飞升三入口不能跟着全开点亮：1120飞升之路/1133飞升等级要求等级30000且
                // taskLimit 127/1/1、127/1/2 已领，1137合道飞升要求第49章任务100已领。
                // 其它入口全开是为了让本地复刻能进各个玩法，飞升却是“做完飞升任务才该出现”的
                // 阶段标志，一起全开会让新建1级角色一进主界面就挂着飞升图标和红点。
                if (opened is 1120 or 1133 or 1137 && !AscensionEntryOpen(role, config, opened, system.Value))
                {
                    role.Game.OpenSystems.Remove(opened);
                    continue;
                }
                // 1139「天地法身」同理不能全开：OpenSystemConfig[1139] 的门槛是
                // openday2=90（开服第90天）或 taskLimit 127/1/1、127/1/2 已领（合道飞升）。
                // 之前跟着全开，导致新建角色一进服"终身特权"里至尊法身（MainIconConf[551]，
                // 该格自身没有条件，只看天地法身系统是否开放）和整套法身一次性全部放出来。
                // 已投入的老号（有 fashen: 存档或买过至尊礼包）不受影响，仍保持开放。
                if (opened == 1139 && !CelestialDharmakayaEntryOpen(role, config, system.Value))
                {
                    role.Game.OpenSystems.Remove(opened);
                    continue;
                }
                // 平台专属系统（OpenSystemConfig 带 pf 平台白名单）不跟着全开：它们只在对应
                // 渠道（鲁大师/Flash/顺网/爱奇艺/易乐玩/2345/ku25 等）的客户端里成立，本地服没有
                // 平台身份，点亮后活动大厅会多出「鲁大师福利/Flash福利/顺网平台福利…」整排页签，
                // 点进去既没有平台数据也没有可领奖励。这里统一关闭，按用户要求只保留真正能玩的玩法。
                // 1090「9377渠道主线」与848「自动装备」是功能链而非福利入口，保留。
                if (IsPlatformOnlySystem(opened, system.Value))
                {
                    role.Game.OpenSystems.Remove(opened);
                    continue;
                }
                // 「进阶」面板右侧十个成长页签（LevelTypeBaseConfig 的 sysLimit）也不跟着全开：
                // 890烈焰魔躯、698神光之躯、699弑神之力、763修真、764修假、794寒冰血脉、
                // 641鸿蒙剑气、875不灭金身、876不灭龙魂、680天魔杀气，原表都按表现属性165
                // （当前大陆）卡进度（>=1/2/11/13/14/16/17）。之前一起全开，新号在第4大陆
                // 就能把整排页签全部点开升级。这里改回逐个到条件才开放。
                if (AdvancedTabSystems.Contains(opened) && !MeetsConditions(role, config, system.Value, []))
                {
                    role.Game.OpenSystems.Remove(opened);
                    continue;
                }
                // 「锻造」面板右侧页签同理不能跟着全开：784装备龙气原表是个人开服第36天，
                // 448幸运写死 openlevel/openday/opensz 9666（等于原服从不放），
                // 241宝石要求100级，714装备刻印与677装备强化/饰品强化写1级。
                // 一起全开会让新号一进界面就看到整排锻造页签。
                if (ForgeTabSystems.Contains(opened) && !MeetsConditions(role, config, system.Value, []))
                {
                    role.Game.OpenSystems.Remove(opened);
                    continue;
                }
                // 226「战令」原表门槛是 35 级，之前跟着全开，一级新号也能直接打开战令面板
                // 并花 328 元买统帅令。战令属于阶段性付费内容，必须按真实等级条件开放。
                if (opened == WarOrderSystem && !MeetsConditions(role, config, system.Value, []))
                {
                    role.Game.OpenSystems.Remove(opened);
                    continue;
                }
                role.Game.OpenSystems.Add(opened);
            }
            return;
        }
        foreach (int id in required)
        {
            if (!systems.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out JsonElement system))
                continue;
            // 穿戴门槛和互斥入口会改变；只重建本模块负责的编号，不保留已经失效的入口。
            if (MeetsConditions(role, config, system, []))
                role.Game.OpenSystems.Add(id);
            else
                role.Game.OpenSystems.Remove(id);
        }
    }

    /// <summary>判断系统是否只在特定渠道客户端成立（OpenSystemConfig.pf 平台白名单）。</summary>
    /// <param name="systemId">系统编号。</param><param name="entry">OpenSystemConfig原文。</param>
    /// <returns>需要本地强制关闭时返回 true。</returns>
    private static bool IsPlatformOnlySystem(int systemId, JsonElement entry)
    {
        // 9377渠道主线(1090)是任务链、自动装备(848)是功能开关，不按福利入口处理。
        if (systemId is 1090 or 848)
            return false;
        if (!entry.TryGetProperty("pf", out JsonElement platforms) ||
            platforms.ValueKind != JsonValueKind.Array || platforms.GetArrayLength() == 0)
            return false;
        // pf 里出现 -1 表示全平台可用（如951转职大使），这类不能关。
        foreach (JsonElement platform in platforms.EnumerateArray())
            if (platform.TryGetInt32(out int value) && value == -1)
                return false;
        return true;
    }

    /// <summary>判断飞升系入口是否应显示：配置条件满足，或玩家已在合道飞升面板真点过“飞升”。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <param name="systemId">1120飞升之路、1133飞升等级、1137合道飞升。</param>
    /// <param name="entry">该系统的OpenSystemConfig原文。</param>
    /// <returns>应当保持开启时返回 true。</returns>
    private static bool AscensionEntryOpen(RoleInfo role, GameConfig config, int systemId, JsonElement entry) =>
        role.Game.Claims.Contains("system-click:" + systemId) ||
        MeetsConditions(role, config, entry, []);

    /// <summary>
    /// 判断天地法身（1139）是否应开放：按原表 openday2=90 或合道飞升任务，
    /// 但已经真正投入法身的角色（有 fashen: 存档、买过至尊礼包、点过入口）一律保持开放，
    /// 避免补上条件后把老号已经激活的法身和出战位一并锁死。
    /// </summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <param name="entry">OpenSystemConfig[1139] 原文。</param>
    /// <returns>应当保持开启时返回 true。</returns>
    private static bool CelestialDharmakayaEntryOpen(RoleInfo role, GameConfig config, JsonElement entry) =>
        role.Game.Claims.Contains("system-click:1139") ||
        role.Game.Counters.Keys.Any(key => key.StartsWith("fashen:", StringComparison.Ordinal)) ||
        DharmakayaGiftHelper.Bought(role, config) ||
        MeetsConditions(role, config, entry, []);

    /// <summary>仅判断已知开启字段，未知有值条件保持关闭，避免跳过任务或平台资格。</summary>
    /// <param name="role">角色事实及个人日历。</param><param name="config">固定全服日历。</param>
    /// <param name="entry">OpenSystemConfig原始条目。</param><param name="path">当前互斥检查路径，防止坏配置递归。</param>
    /// <returns>所有已配置条件均可验证且通过。</returns>
    private static bool MeetsConditions(RoleInfo role, GameConfig config, JsonElement entry, HashSet<int> path)
    {
        int systemId = Number(entry, "id");
        // 经确认的本地服入口均从个人第一日开放，原服9666与分服白名单不适用。
        if (systemId is 878 or 955)
            return role.PersonalOpenDay >= 1;
        // 739技能纹章的原服门槛是SystemTypeTaskConfig 92/1/7「进入第7大陆」，
        // 本地服主线可跳过大陆顺序，按该任务卡孔位会让20个纹章孔永久灰色；
        // 与878/955同一处理：个人第一日起开放装备孔位功能。
        if (systemId == 739)
            return role.PersonalOpenDay >= 1;
        // 767「圣魂附体」(封神成长195)原服门槛是任务92/1/15「进入第15大陆」，
        // 本地服主线跳大陆后该任务恒未完成，成长分支195会一直报尚未开放。
        if (systemId == 767)
            return role.PersonalOpenDay >= 1;
        // 653「上古圣体」(138~141四系成长)原服门槛是表现属性165>=10「第10大陆」，
        // 本地服主线跳大陆后该表现条件恒不满足，点面板升级会被sysLimit拒绝，
        // 神龙启示录394类四系等级任务也永远拿不到进度。与767同样按个人首日开放。
        if (systemId == 653)
            return role.PersonalOpenDay >= 1;
        // 811「神龙启示录1章」的394成长类任务sysId同样写死第10大陆表现条件；
        // 653已开但任务分配仍会被811挡住，四系等级和永远停在0。与653同按个人首日开放。
        if (systemId == 811)
            return role.PersonalOpenDay >= 1;
        // 920「封神大世界」与653/811同理：节点条件写死第15大陆，本地服按个人首日开放。
        if (systemId == 920)
            return role.PersonalOpenDay >= 1;
        // 924仙玉回收写死165>=10，735荡妖除魔写死openday2；本地跳大陆后表现属性门槛恒不满足，
        // 导致仙玉回收报"系统尚未开放"、荡妖除魔报名后无法参加。与653/920同按个人首日开放。
        // 875不灭金身/876不灭龙魂已改为按真实大陆进度(165>=1/2)开放，不再进这个例外。
        if (systemId is 924 or 735)
            return role.PersonalOpenDay >= 1;
        // 636「世界BOSS」是活动日历第3项的入口系统，原服等级100+idType分组
        // 与本地开放节奏无关；按个人首日开放后日历“参与”按钮才可用。
        if (systemId == 636)
            return role.PersonalOpenDay >= 1;
        // 18「行会功能」写死openlevel=80，713「生肖化神/血脉觉醒」写死表现属性165>=15(第15大陆)；
        // 本地服主线跳大陆且等级节奏不同，主界面行会按钮与血脉觉醒面板会被isSysOpen恒假隐藏。
        // 与其他入口例外一致按个人首日开放，避免"不显示行会按钮"/"血脉觉醒尚未开放"。
        if (systemId is 18 or 713)
            return role.PersonalOpenDay >= 1;
        // 795「元婴」是 LevelTypeBaseConfig[205].sysLimit（元婴温养成长），OpenSystemConfig 写死
        // chapterIds=[[40,0]]「第40章任务全部领取」；本地主线跳章后第40章任务从未分配，
        // 入口能点、点升级却被 LevelGrowthHelper 以"该成长系统尚未开启"拒绝。与653/920同按个人首日开放。
        if (systemId == 795)
            return role.PersonalOpenDay >= 1;
        // 本批入口的本地服例外：660斗盾淬炼、632活动预告，
        // 746异界征途与741沉默鸿钧秘境(taskLimit锁第15/10大陆)，世界地图大世界
        // 851/932/926/933/927/934(openday21~30或表现属性165>=10~12)。
        // 与上面18/713同因：本地跳大陆，原门槛恒不满足，按个人首日放行入口。
        // 890烈焰魔躯/698神光之躯/699弑神之力已改为按真实大陆进度(165>=11/13/14)开放。
        if (systemId is 660 or 632 or 746 or 741 or
            851 or 932 or 926 or 933 or 927 or 934)
            return role.PersonalOpenDay >= 1;
        // 979武道之巅写死openTaskId[40,2900,290003]、770传承记忆要求第28章任务全领取、
        // 774传承记忆成长(sysLimit)要求第25章全领取，本地服主线跳大陆后这些章节任务未分配，
        // 入口会恒灰且玩法无法进入；按个人首日放行。
        if (systemId is 979 or 770 or 774)
            return role.PersonalOpenDay >= 1;
        if (!path.Add(systemId))
            return false;
        int mutualId = Number(entry, "mutualId");
        if (mutualId > 0 && config.TryEntry("OpenSystemConfig", mutualId, out JsonElement mutual) &&
            Number(mutual, "mutualId") != systemId &&
            MeetsConditions(role, config, mutual, new HashSet<int>(path)))
            return false;
        // 前后端共用明确例外编号；普通成长入口不因晚建角直接跳过前期阶段。
        int day = GameplayCalendarHelper.SystemOpenDay(role, config, systemId);
        // 固定主包checkSysOpen2是独立或条件，先于普通等级及judge检查。
        if (AlternativeSatisfied(role, config, entry, day))
            return true;
        bool upper = Number(entry, "than") != 0;
        if (Number(entry, "judge") == 1 ||
            !Compare(ExpHelper.DisplayLevel(role), Number(entry, "openlevel"), upper) ||
            !Compare(role.Game.RebirthLevel + (long)role.Game.ExtraRebirthLevel, Number(entry, "openzs"), upper) ||
            !Compare(day, Number(entry, "openday"), upper) ||
            Number(entry, "closeDay") > 0 && day <= Number(entry, "closeDay") ||
            Number(entry, "opendayEnd") > 0 && day >= Number(entry, "opendayEnd"))
            return false;
        // OpenSystem.checkChangeJob只检查实际分支；mainTaskIndex则等待指定成就已领取。
        if (Number(entry, "isChangeJob") != 0 && role.Game.SubJob == 0)
            return false;
        int achievementIndex = Number(entry, "mainTaskIndex");
        if (achievementIndex > 0)
        {
            if (!config.TryEntry("AchievementTaskConfig", achievementIndex, out _) ||
                !role.Game.Claims.Contains("task:AchievementTaskConfig/" + achievementIndex))
                return false;
        }
        // 阶段入口改按角色个人开服日；平台、合服及特殊活动资格仍需权威事实，不能猜测后开放。
        foreach (string field in new[] { "taskId", "task", "preSysId", "recharge", "vipLevel",
                     "pf", "mainTask", "mergeSerDay", "idType", "serverCheck", "rangeSid",
                     "serverLimit", "hideServer", "hideLoginType", "wdParams", "crossMinOpenDay",
                     "fightServerMinDay", "openServers", "closeTaskId", "openTaskId", "actWuShenIds",
                     "landPreheatId", "actId" })
            if (HasValue(entry, field))
                return false;
        if (entry.TryGetProperty("propLimitInfo", out JsonElement limits))
        {
            if (limits.ValueKind != JsonValueKind.Array)
                return false;
            try { BagHelper.CheckPropertyConditions(role, limits, config); }
            catch (GameplayException) { return false; }
        }
        if (entry.TryGetProperty("taskLimit", out JsonElement tasks) &&
            !TasksReceived(role, config, tasks))
            return false;
        if (entry.TryGetProperty("roleEquipRank", out JsonElement ranks) &&
            (ranks.ValueKind != JsonValueKind.Array || ranks.EnumerateArray().Any(row =>
                row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != 3 ||
                row[0].GetInt32() != 0 ||
                GameplayConditionHelper.EquippedRank(role, config, row[1].GetInt32()) < row[2].GetInt32())))
            return false;
        // 周天星盘(1031)和三档星盘礼包(1025~1028)的 levelTypeLimit 要求星盘升级(232)，
        // 而232只能在星盘面板里成长，形成“未开放→无法成长→永不开放”的死循环，
        // 于是星盘与星盘合成本地服恒灰。这些入口按个人开服日直接放行，等级要求交给面板内部判定。
        if (systemId is 1031 or 1025 or 1026 or 1027 or 1028)
            return true;
        if (entry.TryGetProperty("levelTypeLimit", out JsonElement levels) &&
            (levels.ValueKind != JsonValueKind.Array || levels.EnumerateArray().Any(row =>
                row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != 3 ||
                GameplayConditionHelper.Level(role, row[0].GetInt32(), row[1].GetInt32()) < row[2].GetInt32())))
            return false;
        if (entry.TryGetProperty("chapterIds", out JsonElement chapters) && !ChaptersReceived(role, config, chapters))
            return false;
        return true;
    }

    /// <summary>恢复客户端的备用开启路径；个人天数、指定章节与大陆领取条件同时满足才放行。</summary>
    /// <param name="role">真实角色。</param><param name="config">固定配置。</param>
    /// <param name="entry">系统条目。</param><param name="day">该系统所属日历。</param><returns>备用路径已配置且满足。</returns>
    private static bool AlternativeSatisfied(RoleInfo role, GameConfig config, JsonElement entry, int day)
    {
        if (!HasValue(entry, "openday2") && !HasValue(entry, "chapterIds2") && !HasValue(entry, "land"))
            return false;
        if (day < Number(entry, "openday2") ||
            entry.TryGetProperty("chapterIds2", out JsonElement chapters) && !ChaptersReceived(role, config, chapters))
            return false;
        int land = Number(entry, "land");
        return land <= 0 || TaskConfigCache.For(config).Records.Any(task =>
            task.Family == "system" && task.Variant == "h5" && task.Group == 92 && task.Id == land &&
            Received(role, task));
    }

    /// <summary>按真实GodsTransformTaskConfig查询章节；客户端isFinish只认已经领取，不认待领取。</summary>
    /// <param name="role">角色领取事实。</param><param name="config">固定任务目录。</param>
    /// <param name="chapters">章号与任务号列表，任务号零表示全章。</param><returns>全部指定任务已经领取。</returns>
    private static bool ChaptersReceived(RoleInfo role, GameConfig config, JsonElement chapters)
    {
        if (chapters.ValueKind != JsonValueKind.Array)
            return false;
        foreach (JsonElement row in chapters.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != 2)
                return false;
            int chapter = row[0].GetInt32(), id = row[1].GetInt32();
            TaskDefinition[] tasks = TaskConfigCache.For(config).MainTasks.Values.Where(task =>
                task.Chapter == chapter && (id == 0 || task.Id == id)).ToArray();
            // 不存在的任务引用不能通过空集合的全部满足判定。
            if (tasks.Length == 0 || tasks.Any(task => !Received(role, task)))
                return false;
        }
        return true;
    }

    /// <summary>按客户端UserTask.isReceive验证系统任务复合键，避免完成但未领时提前开启后续玩法。</summary>
    /// <param name="role">角色事实。</param><param name="config">任务目录。</param>
    /// <param name="triples">taskType/index/id列表。</param><returns>每项任务已领取。</returns>
    private static bool TasksReceived(RoleInfo role, GameConfig config, JsonElement triples)
    {
        if (triples.ValueKind != JsonValueKind.Array)
            return false;
        foreach (JsonElement triple in triples.EnumerateArray())
        {
            if (triple.ValueKind != JsonValueKind.Array || triple.GetArrayLength() != 3 ||
                TaskConfigCache.For(config).Find(
                    $"SystemTypeTaskConfig/{triple[0].GetInt32()}/{triple[1].GetInt32()}/{triple[2].GetInt32()}")
                    is not TaskDefinition task || !Received(role, task))
                return false;
        }
        return true;
    }

    /// <summary>从同一份领取事实读取任务是否已领，不创建额外前置标记。</summary>
    /// <param name="role">角色事实。</param><param name="task">准确任务。</param><returns>已领取时为真。</returns>
    private static bool Received(RoleInfo role, TaskDefinition task) =>
        role.Game.Claims.Contains(TaskHelper.ClaimKey(task)) ||
        role.Game.Tasks.TryGetValue(task.Key, out TaskInfo? state) && state.State >= 2;

    /// <summary>按客户端than恢复上下界比较。</summary>
    /// <param name="actual">实际值。</param><param name="expected">门槛。</param>
    /// <param name="upper">是否采用小于等于。</param><returns>比较结果。</returns>
    private static bool Compare(long actual, int expected, bool upper) => upper ? actual <= expected : actual >= expected;

    /// <summary>判断未解释字段是否含有真实条件，空数组与零不阻塞入口。</summary>
    /// <param name="entry">系统原始条目。</param><param name="name">字段。</param><returns>存在有意义的值时为真。</returns>
    private static bool HasValue(JsonElement entry, string name) =>
        entry.TryGetProperty(name, out JsonElement value) && value.ValueKind != JsonValueKind.Null &&
        (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > 0) &&
        (value.ValueKind != JsonValueKind.Number || value.GetDouble() != 0) &&
        (value.ValueKind != JsonValueKind.String || !string.IsNullOrEmpty(value.GetString()));

    /// <summary>读取开启条件的缺省零值。</summary>
    /// <param name="entry">原始配置。</param><param name="name">条件字段。</param><returns>已配置整数或零。</returns>
    private static int Number(JsonElement entry, string name) =>
        entry.TryGetProperty(name, out JsonElement value) ? value.GetInt32() : 0;
}
