using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>固定客户端全部已接通合成族的材料、概率、保底及投入执行器，只变更候选角色。</summary>
internal static class CompoundHelper
{
    /// <summary>固定配置中已实现操作业务的全部合成族；旧108觉醒仍由18大陆主线专用入口执行。</summary>
    internal static readonly int[] Types =
    [
        // 89=生肖神相觉醒 [神相]6阶 单页12条（round 78 接入：ZodiacAwakeType.shenxiang=89，无 ComposeConfig/ComposeTabConfig 记录；真实入口 ZodiacShenXiangAwakeningPanel“神相觉醒”，canShow=isSysOpen(SystemType.ZodiacShenXiangAwakening=1068)）：
        //   ItemComposeCostConfig[89][1][1..12] 子鼠..亥猪：costItem=[上一阶[化神]5阶装备400501..400512×1 + 21406 生肖觉醒石×1] + currency={id:33灵符,type:0,count:3000000} → giveItem=400601..400612 [神相]6阶装备（EquipConfig、ItemDescConfig 2211..2222 pos=135..146、itemRank=6）。
        //   全部 baseRate=500/failRate=100（5%起步每败+1%）、failCost=[21406×1+灵符3,000,000] 不含主装备（失败保留主装备实例并扣辅材/灵符）、isWear=1 主实例继承（穿戴槽135..146原位升阶）、day=1、dontCheckBetter=1/ypShow=2 仅展示；
        //   cond=[[{id:135..146,type:18,value:5}]]（槽位已穿戴 itemRank>=5）且 index3..12 前置 [{value:2..6,type:70}]（MapEnterCondType.ShouZuShenShi → 客户端 ShouZuShenShiSys.curChapterId>=value，章节由 S80/196 curlPool 下发，本地默认1并读取 beast-trial:chapter 持久键）；
        //   condTipsImgArr 与 condGroup 顺序对应（type70 缺章节图 + type18 缺品阶图）。系统 1068 OpenSystemConfig openlevel1/openday1/propLimitInfo 物品165>=18/chapterIds[[58,113]]。
        // 122=ComposeTabConfig[0]“合成”图腾魂印 3 页 11 条（round 77 接入：ComposeConfig[122] type1/isJob0/role[0,1]/secTab['红色主印','金色魂印','魂印材料']/unlockCond 等级10000+个人日60/sysId=1104）：
        //   tab1“红色主印”2 条：1/1、1/2 固定 costItem=[150910 [传说]魂珀·碎片×10] + currency={id:33灵符,type:0,count:200000} → 150401 [传说]主魂印·生 / 150402 [传说]主魂印·死（EquipConfig 装备类，itemRank=4，descIndex=581/582 魂印槽位）；
        //   tab2“金色魂印”8 条：2/1、2/2 costItem=[150401/150402×3 + 150908 [远古]混沌神珀×2] + 灵符1,000,000 → 150501/150502 [远古]主魂印·生/死；2/3..2/8 costItem=[150403..150408 [传说]辅魂印·灵/识/命/运/魂/魄×3 + 150908×1] + 灵符500,000 → 150503..150508 [远古]辅魂印（EquipConfig 装备类，itemRank=5，descIndex 583..588）；
        //   tab3“魂印材料”1 条：3/1 costItem=[150911 [远古]神珀·碎片×5] + 灵符500,000 → 150908 [远古]混沌神珀（普通可堆叠物品 overlayCount=9999）。
        //   全部 giveItem 确定、isRed=1，无概率/失败/补材/投资/限购/选材/条件/货币2/随机字段；sysId=1104 经 OpenSystemConfig[1104] 皇图霸业（openlevel=10000/openday=90/openzs=100/propLimitInfo 物品165>=15）与 GameplaySystemHelper 评估，unlockCond 等级10000+个人日60 与客户端 isMeetTypeShowCon 一致。
        // 18=ComposeTabConfig[6]“霸主神装”诸神霸主 9页25条（round 76 接入：ComposeConfig[18] type2/isJob0/role[0,1]/secTab 9项/unlockCond 等级1+个人日99999/无sysId）：
        //   1..8页各3条：诸神·霸主※S(611151..611851)装备升级链，首条同ID×2→SS，次条上一阶+基础S→SSS，末条上一阶+基础S→SR（611152..611854，isWear=1原位继承）；
        //   9/1：20540 诸神·霸主饰品陨铁×50→320911 诸神·霸主※饰品※S·任选（普通物品，无isWear）。全部 day=1/levelLimit=1/isRed=1/giveItem确定，无概率/失败/补材/投资/限购/条件/货币字段。
        //   unlockCond 个人日99999 使客户端合成页隐藏（isMeetTypeShowCon 与页签过滤），服务端保留同门槛；保留 slot SupId 霸主神装升阶继承。
        // 111/123=战魂前置专属合成（无 ComposeConfig/ComposeTabConfig 记录，固定确定合成，无概率/条件/限购/货币字段）：
        //   111 献祭魔鼎：costItem=[311201 [尘封魔器]鼎藏×1 + 311202 鼎角×1 + 311203 鼎心×1 + 311204 鼎足×1] → giveItem=311205 葬天※献祭魔鼎（EquipConfig；ItemDescConfig[571].pos=[1486] 献祭魔鼎槽）；
        //   123 战意熔炉：costItem=[311218 破军神念 + 311219 玄月神念 + 311220 不屈神念 + 311221 镇岳神念 + 311222 逐日神念 + 311223 征天神念 各×1] → giveItem=311224 焚天※战意熔炉（EquipConfig；ItemDescConfig[1357].pos=[1659] 战意熔炉槽）；
        //   WarSoulFurnaceBaseConfig.mergeDingCfg=[123,1,1] 由客户端 WarSoulInlayWin 在六神念全部标记/集齐关闭时调用 CompoundCC.sendCompoundData(role,123,1,1,1)；
        //   系统任务 124/1/1（type402 param111001001）、129/1/1（type402 param123001001）按真实合成计数完成，领取后经 taskLimitOr 开放系统 1095。
        // 3=ComposeTabConfig[2]“元神兑换”神格觉醒·斗战圣魂 1页80条连锁（round 75 接入：ComposeConfig[3] type2/isJob0/role[0,1]/secTab['斗战圣魂']/unlockCond 等级1/个人日1/无sysId）：
        //   ItemComposeCostConfig[3][1][1..80] 每阶 costItem=[上一阶圣魂装备208001..208080×1 + 齐天斗战本源208000×(8..6430递增)] + currency={id:300013传奇币,type:1,count:500..32150000} → giveItem=208002..208081（2..81阶斗战圣魂，EquipConfig 装备、ItemDescConfig[38].pos=[134]、itemRank=2..81）。
        //   全部 isWear=1 主实例继承（穿戴槽134或背包单件均保留 UID 换阶）、limitMerge=1 终身限购1次、day=1/showLevel=1、needNextJump=1 仅客户端自动切下一配方、levelLimit=3/1 仅客户端列表显示；openCond 内层AND（type18 槽134斗战圣魂品阶>=0/20..79，type3 MapEnterCondType.openDay=角色个人开服日>=1(前60条)/2(后40条)）；无概率/失败/补材/投资/随机/隐藏条件/currency2 字段。
        // 94-101=ComposeTabConfig[21]“帝器炼制”（compSkin=DiqiCompoundSkin，全部 sysId=986极道帝器，ComposeConfig.unlockCond 等级1/个人日8）：
        //   94 紫品帝器 200条：固定 costItem 帝晶×10+灵符20000（1阶）..316天阶梯，giveItem 1阶..20阶紫品帝器；useServerDay=986 按 day(1,64,78,...,316) 阶梯开放。
        //   95 橙品帝器 / 96 红品帝器 / 97 金品帝器 / 98 幻彩帝器 / 99 绚彩帝器 各200条：costItem2 二维候选槽（2件前品质帝器装备候选各选1件 + 寰宇/灵符等单候选槽），产物下一品质同阶帝器；chooseCostItemTxt/helpId 仅展示与帮助。
        //   100 帝晶互换 2页各19条：isCompoundSelecte=1/countShow=1 仅客户端数量弹窗与显示，固定 costItem 帝晶→下一阶帝晶，useServerDay=986。
        //   101 源气合成 2条：固定 costItem [极道]万物源气碎片×5+灵符1000000→[极道]万物源气；万物源气碎片×5+灵符500000→万物源气；无 useServerDay/day（ComposeConfig unlockCond 个人日8+sysId986）。
        // 全部 giveItem 确定产物，无概率/失败/补材/投资/限购/条件字段；物品均在本地 ItemConfig/EquipConfig 核对存在（94-99 成本与产物为装备类每实例1件，100/101 为可堆叠普通物品）。
        // 112=ComposeTabConfig[24]“麻痹合成”单页50条连锁（round 73 接入：ComposeConfig[112] type2/isJob0/role[0,1]/unlockCond 等级1/个人日1/无sysId；112/1/1 键 206001×20+300014×5000→1111111 1阶·修罗々麻痹戒指；112/1/2 起每阶 前阶戒指×1+1111111×1+300016×50→下一阶 1111112..1111160；全部 giveItem 确定合成、isWear=1 主实例继承、无 day/openCond/cond/概率/失败/补材/限购/货币字段；openMap 3 条（3/6/10阶 jump2466/2467/2468）仅客户端解锁跳转 desc、needNextJump=1 成功自动切下一配方展示，不阻断执行）。
        // 69/72/74=ComposeTabConfig[16]“[剑神]永恒〆飞剑”3条剑神装备合成（round 72 接入：chooseCostItemTxt仅客户端展示提示，无costItem2选材；69/1/1 等级1/个人日1 扣2041004..2041006+300015×120+灵符28880000→2050108；72/1/2 等级27000/个人日1 扣2041101..2041103+2030109+300015×200+270330×2→2050109；74/1/2 等级1/个人日38 扣2041301..2041303+2030111+300015×300+270330×3→2050110；全部确定合成、无概率/补材/投资字段）。
        // 53/87=ComposeTabConfig[13] 生肖化神“4阶/5阶”各12条（round 71 接入：baseRate+failRate递增概率，53 baseRate=1000/failRate=500、failCost含主材料1件+13451×1+灵符500000，supplement 400301..400312→[280403,320803]；87 baseRate=500/failRate=100、failCost仅13451×3+灵符1500000保主；cond type18槽位135..146已穿戴品阶>=3/4；sysId=713/941需物品165>=15/17）。
        // 59=ComposeTabConfig[14] 无相仙翁“麻痹兑换”4 条（round 70 接入：tab1-3 day=15 消耗206001×1+太初玄金21102×500/500/1000→300015×8/300014×500/21144×1；tab4 无 day、openCond type18 id119 value51（麻痹特戒槽位119穿戴itemRank>=51）消耗206001×20+300014×5000→1111111 修罗麻痹戒指；全部确定合成，ComposeConfig[59] unlockCond 等级1/个人日1）。
        // 8=ComposeTabConfig[7] 宝石页五域 55 条（round 65 接入：costItem+currency+giveItem 确定合成，ComposeConfig[8] unlockCond 等级1/个人日1）。
        // 104=ComposeTabConfig[14] 无相仙翁“仙翁自选”3 条（round 69 接入：costItem 13427+300014，openCond type21 物品165>=15，确定合成）。
        // 105=ComposeTabConfig[14] 无相仙翁“鎏金仙玉”1 条（round 69 接入：300014×100+灵符100,000→300016，day=8/openCond type65 range[15,999]）。
        // 106=ComposeTabConfig[14] 无相仙翁“生肖觉醒”2 条（round 69 接入：tab1 无门槛 616001×200+灵符1,500,000→13451；tab2 openCond 物品165>=18 13451×10+灵符1,000,000→21406）。
        // 114=ComposeTabConfig[14] 无相仙翁“创灭材料”6 条（round 69 接入：openCond type21 物品165>=18，costItem 含货币/物品混合，确定合成）。
        // 75=ComposeTabConfig[17] 紫阳真人“稀有道具”3 条（round 68 接入：283017×3+10020×200→283018×1；281111×1+灵符500,000→283018×1；281104×1+灵符1,000,000→283018×2；全部 day=38 确定合成、无概率/选材/限购/补材/投资，ComposeConfig[75] unlockCond 等级1/个人日38）。
        // 51=ComposeTabConfig[12] 仙环置换双向 8 条（round 67 接入：costItem 仙环+太初玄金21102 确定合成，无 day/openCond/概率/限购，ComposeConfig[51] unlockCond 等级1/个人日1）。
        // 60=ComposeTabConfig[14] 无相仙翁“仙环图纸”3 条（round 66 接入：costItem+灵符 currency+giveItem 确定合成，ComposeConfig[60] unlockCond 等级1/个人日1）。
        // 107=ComposeTabConfig[14] 无相仙翁“充值卡”14 条（round 67 接入：costItem+currency(太初玄金物品21102/元宝1/灵符33)+giveItem 确定合成，无 day/openCond/概率/限购，ComposeConfig[107] unlockCond 等级1/个人日1）。
        3, 5, 6, 8, 18, 19, 22, 30, 31, 32, 34, 35, 36, 37, 38, 39, 40, 41, 43, 44, 45, 47,
        33, 48, 49, 50, 51, 53, 54, 55, 56, 57, 58, 59, 60, 61, 68, 69, 70, 71, 72, 73, 74, 75, 76, 78, 79, 80, 81, 82,
        83, 84, 85, 86, 87, 88, 89, 90, 94, 95, 96, 97, 98, 99, 100, 101, 102, 103, 104, 105, 106, 107, 109, 110, 111, 112, 113, 114,
        122, 123
    ];

    /// <summary>提交后应返回的合成结果及是否替换身上装备。</summary>
    /// <param name="Worn">至少一次将已穿戴主实例直接升级。</param>
    /// <param name="SuccessCount">本次实际成功次数。</param>
    internal sealed record MergeResult(bool Worn, int SuccessCount);

    /// <summary>读取准确三层合成记录，拒绝把同族其他玩法一并开放。</summary>
    /// <param name="config">固定客户端配置。</param><param name="type">合成族。</param>
    /// <param name="tab">二级页。</param><param name="index">配方序号。</param>
    /// <returns>已经确认属于本批范围的完整配方。</returns>
    public static JsonElement Recipe(GameConfig config, int type, int tab, int index)
    {
        if (!Types.Contains(type) || (type is 34 or 109 or 110) && tab != 1 ||
            type == 48 && tab != 3 ||
            type == 48 && index is not (1 or 2) ||
            !config.Table("ItemComposeCostConfig").TryGetProperty(Key(type), out JsonElement tabs) ||
            !tabs.TryGetProperty(Key(tab), out JsonElement recipes) ||
            !recipes.TryGetProperty(Key(index), out JsonElement recipe))
            throw new GameplayException("该合成配方尚未开放。");
        return recipe;
    }

    /// <summary>列出支持族可查询的全部配方，48仅包含共享一次的九五至尊两条途径。</summary>
    /// <param name="config">固定配置。</param><param name="type">合成族。</param>
    /// <returns>按页和序号排序的配方。</returns>
    public static JsonElement[] Recipes(GameConfig config, int type)
    {
        if (!Types.Contains(type))
            throw new GameplayException("该合成系统尚未开放。");
        return QueryRecipes(config, type).Where(recipe => type != 48 ||
            Number(recipe, "tab") == 3 && Number(recipe, "index") is 1 or 2).ToArray();
    }

    /// <summary>枚举固定配置中合法合成族的只读状态目录，登录后台查询不受主动合成白名单限制。</summary>
    /// <param name="config">固定客户端配置。</param><param name="type">请求查询的合成族。</param>
    /// <returns>按页和序号排序的真实配方；本方法不赋予合成或投入资格。</returns>
    public static JsonElement[] QueryRecipes(GameConfig config, int type)
    {
        // 查询目录与主动支付分开；不存在的族仍拒绝，不能对任意编号伪造空成功响应。
        if (type <= 0 || !config.Table("ItemComposeCostConfig").TryGetProperty(Key(type), out JsonElement tabs))
            throw new GameplayException("该合成族不存在。");
        return tabs.EnumerateObject()
            .OrderBy(page => int.Parse(page.Name, CultureInfo.InvariantCulture))
            .SelectMany(page => page.Value.EnumerateObject()
                .OrderBy(pair => int.Parse(pair.Name, CultureInfo.InvariantCulture)).Select(pair => pair.Value)).ToArray();
    }

    /// <summary>从固定产出或配置明确的随机权重选择一次产物，不从展示顺序猜测保底。</summary>
    /// <param name="recipe">固定ItemComposeCostConfig记录。</param>
    /// <returns>本次唯一的资源奖励。</returns>
    private static RewardInfo SelectReward(JsonElement recipe)
    {
        if (recipe.TryGetProperty("giveItem", out JsonElement fixedReward))
            return ReadResource(fixedReward);
        JsonElement[] candidates = recipe.GetProperty("randomShow").EnumerateArray().ToArray();
        if (candidates.Length == 0)
            throw new InvalidDataException("随机合成缺少合法产物。");
        // 原表明确5/95时严格采用；所有候选都未声明权重才采用已批准的本地等权规则。
        bool explicitWeights = candidates.Any(row => row.TryGetProperty("weight", out _));
        long total = candidates.Sum(row => explicitWeights ? Number(row, "weight") : 1L);
        if (total <= 0 || candidates.Any(row => explicitWeights && Number(row, "weight") < 0))
            throw new InvalidDataException("随机合成产物权重无效。");
        long roll = Random.Shared.NextInt64(total);
        foreach (JsonElement candidate in candidates)
        {
            roll -= explicitWeights ? Number(candidate, "weight") : 1;
            if (roll < 0)
                return ReadResource(candidate);
        }
        throw new InvalidDataException("随机合成权重未覆盖抽取结果。");
    }

    /// <summary>核对原生材料选择并生成唯一成本，type88平面costItem2镜像不再次扣除。</summary>
    /// <param name="recipe">完整固定配方。</param><param name="currencyType">客户端费用方案1或2。</param>
    /// <param name="selections">原生一基槽位与候选索引；不接受客户端自行指定成本。</param>
    /// <returns>每次合成的准确材料和货币。</returns>
    private static List<RewardInfo> Costs(JsonElement recipe, int currencyType,
        IReadOnlyDictionary<int, int> selections)
    {
        List<RewardInfo> costs = recipe.TryGetProperty("costItem", out JsonElement items)
            ? RewardHelper.Read(items).ToList() : [];
        bool mirrored = false;
        if (recipe.TryGetProperty("costItem2", out JsonElement secondary))
        {
            JsonElement[] rows = secondary.EnumerateArray().ToArray();
            mirrored = Number(recipe, "comType") == 88 &&
                rows.All(row => row.ValueKind == JsonValueKind.Object) &&
                costs.SequenceEqual(RewardHelper.Read(secondary));
            if (mirrored)
            {
                if (selections.Any(pair => pair.Key < 1 || pair.Key > rows.Length || pair.Value != 1))
                    throw new GameplayException("合成材料槽位或选项无效。");
            }
            else
            {
                // 固定49、103族costItem2每行是一个替代槽；多候选必须使用客户端原生slot/index选择。
                for (int slot = 1; slot <= rows.Length; slot++)
                {
                    RewardInfo[] options = RewardHelper.Read(rows[slot - 1]);
                    if (options.Length == 0)
                        throw new InvalidDataException("合成选材槽没有候选材料。");
                    int selected = selections.GetValueOrDefault(slot, options.Length == 1 ? 1 : 0);
                    if (selected < 1 || selected > options.Length ||
                        options.Length == 1 && selections.ContainsKey(slot) && selected != 1)
                        throw new GameplayException("合成材料选项无效。");
                    costs.Add(options[selected - 1]);
                }
                if (selections.Keys.Any(slot => slot < 1 || slot > rows.Length))
                    throw new GameplayException("合成材料槽位无效。");
            }
        }
        else if (selections.Count != 0)
            throw new GameplayException("该配方没有可选材料。");

        // 费用编号只选择配置中的对应货币，不允许客户端提供资源ID或数量覆盖服务端成本。
        string field = currencyType == 1 ? "currency" : "currency2";
        if (currencyType is not (1 or 2) ||
            currencyType == 2 && !recipe.TryGetProperty(field, out _) && !mirrored)
            throw new GameplayException("该配方没有此种费用方案。");
        // 平面镜像方案没有第二币种时仍支付原货币，不能把选择费用2解释成免除费用1。
        if (currencyType == 2 && mirrored && !recipe.TryGetProperty(field, out _))
            field = "currency";
        if (recipe.TryGetProperty(field, out JsonElement currency))
            costs.Add(ReadResource(currency));
        return costs;
    }

    /// <summary>测试进程专用合成解锁日覆盖；正式进程不设置，保持角色真实个人开服日。</summary>
    internal const string ComposeOpenDayOverrideVariable = "WEBGAME_COMPOSE_OPEN_DAY_OVERRIDE";

    /// <summary>读取合成解锁条件使用的个人开服日；仅测试进程可设置环境变量覆盖（如族18 个人日99999）。</summary>
    /// <param name="role">角色个人开服日事实。</param>
    /// <returns>未设置合法非负覆盖时返回真实 PersonalOpenDay。</returns>
    private static int ComposeOpenDay(RoleInfo role)
    {
        string? overrideText = Environment.GetEnvironmentVariable(ComposeOpenDayOverrideVariable);
        return !string.IsNullOrWhiteSpace(overrideText) &&
               int.TryParse(overrideText, NumberStyles.None, CultureInfo.InvariantCulture, out int overridden) &&
               overridden >= 0
            ? overridden
            : role.PersonalOpenDay;
    }

    /// <summary>按ComposeConfig的角色列表和真实等级、个人日条件核对主角色入口。</summary>
    /// <param name="role">玩家事实。</param><param name="compose">系统类别配置。</param>
    /// <returns>主角色和已配置开放条件均满足。</returns>
    private static bool ComposeRoleAllowed(RoleInfo role, JsonElement compose)
    {
        if (!compose.TryGetProperty("role", out JsonElement allowed) ||
            !allowed.EnumerateArray().Any(value => value.GetInt32() == 0))
            return false;
        return !compose.TryGetProperty("unlockCond", out JsonElement conditions) ||
            conditions.EnumerateArray().All(condition => Number(condition, "type") switch
            {
                1 => ExpHelper.DisplayLevel(role) >= Number(condition, "value"),
                2 => ComposeOpenDay(role) >= Number(condition, "value"),
                _ => false
            });
    }

    /// <summary>读取指定装备的本轮失败次数；不与终身合成次数共用。</summary>
    /// <param name="role">角色事实。</param><param name="type">合成族。</param>
    /// <param name="tab">页。</param><param name="index">配方。</param><returns>本轮失败数。</returns>
    public static int FailCount(RoleInfo role, int type, int tab, int index) =>
        role.Game.Counters.GetValueOrDefault(FailKey(type, tab, index));

    /// <summary>计算本次配置基础成功率并应用明确的剑坯或不朽保底。</summary>
    /// <param name="recipe">固定配方。</param><param name="fails">之前连续失败数。</param>
    /// <returns>万分比成功率。</returns>
    private static int EffectiveRate(JsonElement recipe, int fails)
    {
        if (recipe.TryGetProperty("processGroup", out JsonElement groups) && groups.GetArrayLength() > 0)
        {
            int guaranteed = groups[0].GetProperty("times").GetInt32();
            return fails + 1 >= guaranteed ? 10000 : ProcessRate(Number(recipe, "comType"), Number(recipe, "index"));
        }
        if (recipe.TryGetProperty("nTimesAward", out JsonElement award))
            return fails + 1 >= award.GetProperty("n").GetInt32() ? 10000 : 500;
        int baseRate = Number(recipe, "baseRate");
        return baseRate > 0 ? (int)Math.Min(10000, baseRate + (long)Number(recipe, "failRate") * fails) : 10000;
    }

    /// <summary>读取78族固定配置序号对应的已核实剑坯成功率。</summary>
    /// <param name="type">合成族。</param><param name="index">剑坯阶段。</param><returns>万分比。</returns>
    private static int ProcessRate(int type, int index)
    {
        if (type != 78) return 10000;
        return index switch
        {
            1 or 2 => 10000,
            3 or 4 or 5 or 6 => 5000,
            7 or 8 => 3000,
            9 or 10 => 2000,
            11 => 1500,
            _ => 1000
        };
    }

    /// <summary>按原生supplement的完整成本清单验证原材和替代物，一比一抵扣配置成本。</summary>
    /// <param name="role">当前候选角色，用于核对真实缺口。</param><param name="recipe">当前配方。</param>
    /// <param name="requested">客户端supplement字段。</param><param name="costs">本次总成本。</param>
    /// <returns>经服务端映射验证的整套成本，货币不能替代。</returns>
    private static List<RewardInfo> SupplementCosts(RoleInfo role, JsonElement recipe,
        IReadOnlyList<RewardInfo> requested, IReadOnlyList<RewardInfo> costs)
    {
        if (requested.Count == 0) return costs.ToList();
        if (!recipe.TryGetProperty("supplement", out JsonElement mapping))
            throw new GameplayException("该配方不支持替代材料。");
        Dictionary<(int Type, int Id), long> remaining = requested
            .GroupBy(item => (item.Type, item.Id))
            .ToDictionary(group => group.Key, group => checked(group.Sum(item => item.Count)));
        List<RewardInfo> missing = [];
        Dictionary<int, long> originals = [];
        int primary = recipe.TryGetProperty("costItem", out JsonElement source) && source.GetArrayLength() > 0
            ? source[0].GetProperty("id").GetInt32() : 0;
        // 先预留全部原材，再分配替代物；同一ID兼任别项原材时不能被前一缺口贪婪占用。
        foreach (RewardInfo cost in Consolidate(costs))
        {
            var key = (cost.Type, cost.Id);
            long available = cost.Type == 0 ? cost.Count : role.Game.Items.Where(item => item.ItemId == cost.Id &&
                item.EquipSlot < 0 && item.BagType is 1 or 8).Sum(item => (long)item.Count);
            if (cost.Type == 1 && cost.Id == primary && Number(recipe, "isWear") == 1 &&
                role.Game.Items.Any(item => item.ItemId == primary && item.EquipSlot >= 0))
                available++;
            long original = Math.Min(cost.Count, available);
            if (remaining.GetValueOrDefault(key) < original)
                throw new GameplayException("合成补材必须先使用实际持有的原材料。");
            remaining[key] = remaining.GetValueOrDefault(key) - original;
            if (cost.Type == 1) originals[cost.Id] = original;
            if (original < cost.Count)
                missing.Add(cost with { Count = cost.Count - original });
        }
        foreach (RewardInfo substitute in remaining.Where(pair => pair.Value > 0)
                     .Select(pair => new RewardInfo(pair.Key.Type, pair.Key.Id, pair.Value)))
        {
            long mainBag = role.Game.Items.Where(item => item.EquipSlot < 0 && item.BagType == 1 &&
                item.ItemId == substitute.Id).Sum(item => (long)item.Count);
            if (substitute.Type != 1 ||
                mainBag - Math.Min(mainBag, originals.GetValueOrDefault(substitute.Id)) < substitute.Count)
                throw new GameplayException("替代材料必须来自主背包实际剩余物品。");
        }
        foreach (RewardInfo cost in missing)
        {
            long needed = cost.Count;
            if (cost.Type != 1 || !mapping.TryGetProperty(Key(cost.Id), out JsonElement alternatives))
                throw new GameplayException("合成补材缺少不可替代的成本。");
            foreach (int alternative in alternatives.EnumerateArray().Select(item => item.GetInt32()))
            {
                var key = (Type: 1, Id: alternative);
                long used = Math.Min(needed, remaining.GetValueOrDefault(key));
                needed -= used;
                remaining[key] = remaining.GetValueOrDefault(key) - used;
            }
            if (needed != 0)
                throw new GameplayException("合成替代材料数量不足。");
        }
        if (remaining.Values.Any(count => count != 0))
            throw new GameplayException("合成补材包含额外资源或无效替代物。");
        return requested.ToList();
    }

    /// <summary>判断失败成本是否保留主材料：failCost不含主材料时不删除主实例（87生肖化神5阶等）。</summary>
    /// <param name="recipe">固定配方。</param><returns>失败仅扣辅材货币并保留主材料实例时为真。</returns>
    private static bool FailCostKeepsMain(JsonElement recipe)
    {
        if (!recipe.TryGetProperty("failCost", out JsonElement failCost) ||
            !recipe.TryGetProperty("costItem", out JsonElement items) || items.GetArrayLength() == 0)
            return false;
        RewardInfo? primary = RewardHelper.Read(items).FirstOrDefault(item => item.Type == 1);
        return primary is not null &&
            !RewardHelper.Read(failCost).Any(item => item.Type == 1 && item.Id == primary.Id);
    }

    /// <summary>概率失败按failCost扣费；客户端补材清单基于原成本生成时先验证原成本清单，再按失败成本计算实际支付。</summary>
    /// <param name="role">当前候选角色。</param><param name="recipe">当前配方。</param>
    /// <param name="requested">客户端supplement字段。</param>
    /// <param name="rawCosts">正常成功成本。</param><param name="failure">失败成本。</param>
    /// <returns>本次失败实际支付的完整清单。</returns>
    private static List<RewardInfo> FailureCosts(RoleInfo role, JsonElement recipe,
        IReadOnlyList<RewardInfo> requested, IReadOnlyList<RewardInfo> rawCosts,
        IReadOnlyList<RewardInfo> failure)
    {
        if (requested.Count == 0)
            return failure.ToList();
        try { return SupplementCosts(role, recipe, requested, failure); }
        catch (GameplayException)
        {
            // 客户端勾选补材时按原成本costItem发送完整清单；失败成本可能是原成本的子集（53生肖化神4阶）。
            SupplementCosts(role, recipe, requested, rawCosts);
            return FailurePayment(role, recipe, failure);
        }
    }

    /// <summary>按失败成本计算实际支付清单：原材优先，缺口按配置补材映射从主背包补足。</summary>
    /// <param name="role">当前候选角色。</param><param name="recipe">当前配方。</param>
    /// <param name="failure">失败成本。</param><returns>原材与替代物组成的准确支付清单。</returns>
    private static List<RewardInfo> FailurePayment(RoleInfo role, JsonElement recipe,
        IReadOnlyList<RewardInfo> failure)
    {
        RewardInfo? main = recipe.TryGetProperty("costItem", out JsonElement items) && items.GetArrayLength() > 0
            ? RewardHelper.Read(items).FirstOrDefault(item => item.Type == 1) : null;
        int primary = main?.Id ?? 0;
        JsonElement mapping = recipe.TryGetProperty("supplement", out JsonElement map) ? map : default;
        RewardInfo[] costs = Consolidate(failure);
        Dictionary<int, long> originals = [];
        Dictionary<int, long> reservedMainBag = [];
        List<RewardInfo> missing = [];
        // 先预留全部原材，再分配替代物，与正常补材清单规则一致。
        foreach (RewardInfo cost in costs.Where(item => item.Type == 1))
        {
            long mainBag = role.Game.Items.Where(item => item.EquipSlot < 0 && item.BagType == 1 &&
                item.ItemId == cost.Id).Sum(item => (long)item.Count);
            long available = mainBag + role.Game.Items.Where(item => item.EquipSlot < 0 && item.BagType == 8 &&
                item.ItemId == cost.Id).Sum(item => (long)item.Count);
            if (cost.Id == primary && Number(recipe, "isWear") == 1 &&
                role.Game.Items.Any(item => item.ItemId == primary && item.EquipSlot >= 0))
                available++;
            long original = Math.Min(cost.Count, available);
            if (original > 0)
            {
                originals[cost.Id] = original;
                reservedMainBag[cost.Id] = Math.Min(mainBag, original);
            }
            if (original < cost.Count)
                missing.Add(cost with { Count = cost.Count - original });
        }
        List<RewardInfo> payment = [];
        foreach (RewardInfo cost in costs)
        {
            if (cost.Type == 0)
                payment.Add(cost);
            else if (originals.GetValueOrDefault(cost.Id) is long original && original > 0)
                payment.Add(new RewardInfo(1, cost.Id, original));
        }
        Dictionary<int, long> usedAlternatives = [];
        foreach (RewardInfo need in missing)
        {
            if (need.Type != 1 || mapping.ValueKind != JsonValueKind.Object ||
                !mapping.TryGetProperty(Key(need.Id), out JsonElement alternatives))
                throw new GameplayException("合成补材缺少不可替代的成本。");
            long remaining = need.Count;
            foreach (int alternative in alternatives.EnumerateArray().Select(item => item.GetInt32()))
            {
                long mainBag = role.Game.Items.Where(item => item.EquipSlot < 0 && item.BagType == 1 &&
                    item.ItemId == alternative).Sum(item => (long)item.Count);
                long available = mainBag - reservedMainBag.GetValueOrDefault(alternative) -
                    usedAlternatives.GetValueOrDefault(alternative);
                long used = Math.Min(remaining, Math.Max(0, available));
                if (used <= 0)
                    continue;
                usedAlternatives[alternative] = usedAlternatives.GetValueOrDefault(alternative) + used;
                remaining -= used;
                int existing = payment.FindIndex(item => item.Type == 1 && item.Id == alternative);
                if (existing < 0)
                    payment.Add(new RewardInfo(1, alternative, used));
                else
                    payment[existing] = payment[existing] with { Count = payment[existing].Count + used };
            }
            if (remaining != 0)
                throw new GameplayException("合成替代材料数量不足。");
        }
        return payment;
    }

    /// <summary>从成本中扣除一项明确保留的主实例。</summary>
    /// <param name="costs">可变成本。</param><param name="type">资源类型。</param>
    /// <param name="id">配置编号。</param><param name="count">保留数量。</param>
    private static void RemoveCost(List<RewardInfo> costs, int type, int id, long count)
    {
        int index = costs.FindIndex(item => item.Type == type && item.Id == id);
        if (index < 0) return;
        RewardInfo item = costs[index];
        if (item.Count <= count) costs.RemoveAt(index);
        else costs[index] = item with { Count = item.Count - count };
    }

    /// <summary>依容器规则扣除成本；102星盘道具按实例从bag18取出，其余沿原通用消费路径。</summary>
    /// <param name="role">事务候选。</param><param name="config">固定配置。</param>
    /// <param name="type">合成族。</param><param name="costs">经服务端构造的资源成本。</param>
    private static void ConsumeCosts(RoleInfo role, GameConfig config, int type, IReadOnlyList<RewardInfo> costs)
    {
        if (type != 102)
        {
            RewardHelper.Consume(role, config, costs);
            return;
        }
        RewardInfo[] astrolabe = Consolidate(costs.Where(item => item.Type == 1 &&
            AstrolabeHelper.IsItem(config, item.Id)).ToArray());
        RewardInfo[] ordinary = costs.Where(item => item.Type != 1 ||
            !AstrolabeHelper.IsItem(config, item.Id)).ToArray();
        // 星纹来自专属容器18，星空宝物和货币沿普通容器消费；两组成本不互相覆盖。
        foreach (RewardInfo cost in astrolabe)
            if (role.Game.Items.Where(item => item.EquipSlot < 0 && item.BagType == 18 &&
                item.ItemId == cost.Id).Sum(item => (long)item.Count) < cost.Count)
                throw new GameplayException("星盘材料数量不足。");
        RewardHelper.Consume(role, config, ordinary);
        foreach (RewardInfo cost in astrolabe)
        {
            long remaining = cost.Count;
            foreach (ItemInfo item in role.Game.Items.Where(item => item.EquipSlot < 0 &&
                         item.BagType == 18 && item.ItemId == cost.Id)
                     .OrderBy(item => item.Index).ToArray())
            {
                int amount = (int)Math.Min(remaining, item.Count);
                BagHelper.Remove(role, item.Uid, amount);
                remaining -= amount;
                if (remaining == 0) break;
            }
        }
    }

    /// <summary>概率失败按配置付费；78/79保留主实例，22失败可消费实际穿戴主材料。</summary>
    /// <param name="role">事务候选。</param><param name="config">固定配置。</param>
    /// <param name="recipe">准确配方。</param><param name="costs">已验证成本。</param>
    /// <param name="keepMain">明确本地规则要求保留主装备。</param>
    private static void PayFailure(RoleInfo role, GameConfig config, JsonElement recipe,
        IReadOnlyList<RewardInfo> costs, bool keepMain)
    {
        List<RewardInfo> remaining = costs.ToList();
        RewardInfo? main = recipe.TryGetProperty("costItem", out JsonElement items)
            ? RewardHelper.Read(items).FirstOrDefault(item => item.Type == 1)
            : null;
        ItemInfo? instance = main is null ? null : role.Game.Items.Where(item => item.ItemId == main.Id &&
                item.Count == 1 && (item.EquipSlot >= 0 && Number(recipe, "isWear") == 1 ||
                    keepMain && item.EquipSlot < 0 && item.BagType is 1 or 8))
            .OrderBy(item => item.EquipSlot < 0 ? 1 : 0).ThenBy(item => item.BagType)
            .ThenBy(item => item.Index).ThenBy(item => item.Uid).FirstOrDefault();
        if (keepMain && instance is null)
            throw new GameplayException("主装备不存在。");
        if (instance is null)
            ConsumeCosts(role, config, Number(recipe, "comType"), remaining);
        else
        {
            RemoveCost(remaining, 1, instance.ItemId, 1);
            ConsumeExcluding(role, config, Number(recipe, "comType"), remaining, instance);
            if (!keepMain)
                role.Game.Items.Remove(instance);
        }
    }

    /// <summary>消费辅材时临时排除主实例，防止同ID多件配方优先扣掉需要继承或保留的那件。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="type">合成族。</param><param name="costs">已经扣除一件主实例的成本。</param>
    /// <param name="reserved">本次必须保留的准确实例。</param>
    private static void ConsumeExcluding(RoleInfo role, GameConfig config, int type,
        IReadOnlyList<RewardInfo> costs, ItemInfo reserved)
    {
        int position = role.Game.Items.IndexOf(reserved);
        role.Game.Items.RemoveAt(position);
        try { ConsumeCosts(role, config, type, costs); }
        finally { role.Game.Items.Insert(Math.Min(position, role.Game.Items.Count), reserved); }
    }

    /// <summary>读取固定配置的产物绑定选项；未配置时沿普通合成绑定规则。</summary>
    /// <param name="recipe">配方。</param><returns>应绑定产物。</returns>
    private static bool RewardBound(JsonElement recipe)
    {
        if (recipe.TryGetProperty("giveItem", out JsonElement reward) &&
            reward.TryGetProperty("bindType", out JsonElement binding) && binding.GetInt32() != 1)
            throw new InvalidDataException("合成产物绑定类型没有对应规则。");
        return true;
    }

    /// <summary>生成配方当前连续失败次数键，78/79成功后清零，与终身成功限次分离。</summary>
    /// <param name="type">合成族。</param><param name="tab">页。</param>
    /// <param name="index">配方序号。</param><returns>JSON计数器键。</returns>
    private static string FailKey(int type, int tab, int index) => $"compound:{type}:{tab}:{index}:fail";

    /// <summary>读取标准配置成本总量，重复资源行合并后供容器级完整性检查。</summary>
    /// <param name="costs">资源清单。</param><returns>按类型及编号合并的成本。</returns>
    private static RewardInfo[] Consolidate(IReadOnlyList<RewardInfo> costs) => costs
        .GroupBy(item => (item.Type, item.Id))
        .Select(group => new RewardInfo(group.Key.Type, group.Key.Id, group.Sum(item => item.Count))).ToArray();

    /// <summary>读取原生用于显示保底次数的进度，普通族仍使用成功次数。</summary>
    /// <param name="role">角色事实。</param><param name="type">合成族。</param>
    /// <param name="tab">页。</param><param name="index">配方。</param><returns>客户端进度值。</returns>
    public static int ProgressCount(RoleInfo role, int type, int tab, int index) =>
        type == 78 && tab >= 3 ? FailCount(role, type, tab, index) : Count(role, type, tab, index);

    /// <summary>核对个人日、实际属性、替代条件和配方使用限制，失败不消费材料。</summary>
    /// <param name="role">当前候选角色。</param><param name="config">固定配置。</param>
    /// <param name="recipe">本批配方。</param>
    private static void RequireRecipe(RoleInfo role, GameConfig config, JsonElement recipe)
    {
        int type = Number(recipe, "comType"), tab = Number(recipe, "tab"), index = Number(recipe, "index");
        // useServerDay非零的配方按客户端isMeetGoodShow的getLfMinHdOpenDay(useServerDay)判断day（94-100帝器炼制为986）。
        int useServerDay = Number(recipe, "useServerDay");
        int recipeOpenDay = useServerDay > 0
            ? GameplayCalendarHelper.LfMinHdOpenDay(role, useServerDay)
            : role.PersonalOpenDay;
        if (recipeOpenDay < Math.Max(1, Number(recipe, "day")) ||
            ExpHelper.DisplayLevel(role) < Math.Max(1, Number(recipe, "showLevel")) ||
            role.Game.RebirthLevel + (long)role.Game.ExtraRebirthLevel < Number(recipe, "showZs"))
            throw new GameplayException("尚未达到该合成的开放条件。");
        // 76族没有ComposeConfig类别记录，仍执行配方自己的开放条件；其他族核对其真实UI入口。
        if (config.Table("ComposeConfig").TryGetProperty(Key(type), out JsonElement compose))
        {
            int systemId = Number(compose, "sysId");
            if (!ComposeRoleAllowed(role, compose) || systemId > 0 && !role.Game.OpenSystems.Contains(systemId))
                throw new GameplayException("该合成系统尚未开放。");
        }
        // 89 生肖神相觉醒无 ComposeConfig 记录；客户端 ZodiacShenXiangAwakeningPanel.canShow 与红点均要求 isSysOpen(1068)，
        // 服务端按同一 SystemType.ZodiacShenXiangAwakening=1068 开放状态校验，避免入口关闭时仍可协议提交。
        if (type == 89 && !role.Game.OpenSystems.Contains(1068))
            throw new GameplayException("该合成系统尚未开放。");
        int job = Number(recipe, "isJob");
        if (job != 0 && job != role.Job && job != role.Job * 100 + role.Game.SubJob)
            throw new GameplayException("该合成配方不属于当前职业。");
        BagHelper.CheckPropertyLimits(role, recipe, config);
        if (recipe.TryGetProperty("openCond", out JsonElement conditions))
            GameplayConditionHelper.Require(role, config, conditions);
        // 53/87/89 生肖化神/神相觉醒 cond：type18 要求对应生肖槽位已穿戴品阶（posRank），89 另有 type70 兽祖神试章节。
        if (recipe.TryGetProperty("cond", out JsonElement requiredConditions))
            GameplayConditionHelper.Require(role, config, requiredConditions);
        if (recipe.TryGetProperty("hideCond", out JsonElement hidden) &&
            GameplayConditionHelper.Satisfied(role, config, hidden))
            throw new GameplayException("该合成选项已经失效。");
        int limit = Number(recipe, "limitMerge");
        if (limit > 0 && Count(role, type, tab, index) >= limit)
            throw new GameplayException("该配方合成次数已达上限。");
        if (recipe.TryGetProperty("limitMergeGroup", out JsonElement group) &&
            role.Game.Counters.GetValueOrDefault(GroupKey(group[0].GetInt32())) >= group[1].GetInt32())
            throw new GameplayException("该组共享合成次数已达上限。");
    }

    /// <summary>执行同一配方的完整批次；任一子次失败由外层事务丢弃候选，不部分扣材。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="type">合成族。</param><param name="tab">页。</param><param name="index">配方序号。</param>
    /// <param name="count">本次批量次数，受客户端composeLimit限制。</param>
    /// <param name="currencyType">准确费用方案。</param><param name="selections">已验证形状的原生选材。</param>
    /// <param name="supplements">经过字段校验的客户端完整补材清单；仍需核对配置映射。</param>
    /// <returns>实际成功明细及装备替换结果。</returns>
    public static MergeResult Merge(RoleInfo role, GameConfig config, int type, int tab, int index, int count,
        int currencyType, IReadOnlyDictionary<int, int> selections,
        IReadOnlyList<RewardInfo> supplements)
    {
        JsonElement recipe = Recipe(config, type, tab, index);
        List<RewardInfo> rawCosts = Costs(recipe, currencyType, selections);
        List<RewardInfo> costs = SupplementCosts(role, recipe, supplements, rawCosts);
        int maximum = config.Table("ComposeBaseConfig").GetProperty("composeLimit").GetInt32();
        int recipeMaximum = Number(recipe, "maxCompoundNum");
        if (count < 1 || count > maximum || recipeMaximum > 0 && count > recipeMaximum ||
            supplements.Count != 0 && count != 1 ||
            recipe.TryGetProperty("investment", out _) && (count != 1 || supplements.Count != 0))
            throw new GameplayException("合成次数无效。");
        bool worn = false;
        int successes = 0;
        for (int attempt = 0; attempt < count; attempt++)
        {
            int previousSuccesses = successes;
            // 每次重新验证共享限制，批量请求不能绕过一次性途径。
            RequireRecipe(role, config, recipe);
            if (recipe.TryGetProperty("investment", out JsonElement investments))
            {
                RewardInfo reward = SelectReward(recipe);
                if (reward.Type != 1 || reward.Count != 1)
                    throw new InvalidDataException("本批装备合成产出必须是单件道具。");
                if (Merged(role, type, tab, index))
                    throw new GameplayException("该投入配方已完成，请先重置投入面板。");
                for (int position = 1; position <= investments.GetArrayLength(); position++)
                    if (Invested(role, type, tab, index, position) !=
                        investments[position - 1].GetProperty("count").GetInt32())
                        throw new GameplayException("全部投入后才可合成。");
                RewardHelper.Apply(role, config, [reward]);
                role.Game.Counters[MergedKey(type, tab, index)] = 1;
                successes++;
            }
            else
            {
                bool processGroup = recipe.TryGetProperty("processGroup", out JsonElement groups) &&
                    groups.GetArrayLength() > 0;
                int failed = FailCount(role, type, tab, index);
                int rate = EffectiveRate(recipe, failed);
                bool succeeded = Random.Shared.Next(10000) < rate;
                // 79先判定是否进阶，再直接读取高阶产物；不能在5%成功后再次抽randomShow。
                RewardInfo reward = recipe.TryGetProperty("nTimesAward", out JsonElement guaranteed)
                    ? ReadResource(guaranteed.GetProperty("award")) : SelectReward(recipe);
                bool keepMain = FailCostKeepsMain(recipe) || type is 78 or 79 &&
                    (processGroup || recipe.TryGetProperty("nTimesAward", out _));
                IReadOnlyList<RewardInfo> paid = costs;
                if (!succeeded && recipe.TryGetProperty("failCost", out JsonElement failCost))
                {
                    // 22族failCost是costItem的完整同值替代；货币仍由原字段独立支付。
                    List<RewardInfo> failure = RewardHelper.Read(failCost).ToList();
                    if (recipe.TryGetProperty("currency", out JsonElement currency))
                        failure.Add(ReadResource(currency));
                    paid = failure.SequenceEqual(rawCosts) ? costs :
                        FailureCosts(role, recipe, supplements, rawCosts, failure);
                }
                if (succeeded)
                {
                    // 78/79保留主装备实例；失败只扣配置失败成本与补材。
                    if (reward.Type == 1 && reward.Count == 1 && BagHelper.IsEquipment(config, reward.Id))
                        worn |= MergeEquipment(role, config, recipe, reward.Id, paid);
                    else
                    {
                        ConsumeCosts(role, config, type, paid);
                        RewardHelper.Apply(role, config, [reward], bind: RewardBound(recipe));
                    }
                    role.Game.Counters.Remove(FailKey(type, tab, index));
                    successes++;
                }
                else
                {
                    // failCost为一套完整替代成本，不与正常costItem叠加；78/79明确保留主装备。
                    PayFailure(role, config, recipe, paid, keepMain);
                    role.Game.Counters[FailKey(type, tab, index)] = checked(FailCount(role, type, tab, index) + 1);
                }
            }
            if (successes != previousSuccesses)
                role.Game.Counters[CountKey(type, tab, index)] = checked(Count(role, type, tab, index) + 1);
            string attemptsKey = $"compound:{type}:{tab}:{index}:attempts";
            role.Game.Counters[attemptsKey] = checked(role.Game.Counters.GetValueOrDefault(attemptsKey) + 1);
            if (successes != previousSuccesses && recipe.TryGetProperty("limitMergeGroup", out JsonElement group))
            {
                string key = GroupKey(group[0].GetInt32());
                role.Game.Counters[key] = checked(role.Game.Counters.GetValueOrDefault(key) + 1);
            }
        }
        return new MergeResult(worn, successes);
    }

    /// <summary>消费背包材料或同部位身上材料；身上升级保留UID和实例养成，不临时制造额外背包格。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="recipe">不含investment的配方。</param><param name="outputId">本次确定的产出道具。</param>
    /// <param name="recipeCosts">已验证的单次准确成本；内部复制后才能移除替换装备。</param>
    /// <returns>产出直接替换已穿戴材料时为真。</returns>
    private static bool MergeEquipment(RoleInfo role, GameConfig config, JsonElement recipe, int outputId,
        IReadOnlyList<RewardInfo> recipeCosts)
    {
        List<RewardInfo> costs = recipeCosts.ToList();
        ItemInfo? replacement = null;
        // 新族只允许第一种主材料直接继承；旧龙心材料可能不在首项，保留其既有身上升级途径。
        if (Number(recipe, "isWear") == 1 && BagHelper.IsEquipment(config, outputId))
        {
            int[] outputPositions = Positions(config, outputId);
            int type = Number(recipe, "comType");
            int primary = recipe.TryGetProperty("costItem", out JsonElement source) &&
                source.GetArrayLength() > 0 ? source[0].GetProperty("id").GetInt32() : 0;
            bool legacy = type is 19 or 34 or 39 or 48 or 56 or 57 or 58 or 85 or 88 or 109 or 110;
            if (legacy)
            {
                // 旧族沿用既有规则：只继承槽位上且部位匹配的成本装备，不继承背包实例。
                for (int i = 0; i < costs.Count; i++)
                {
                    RewardInfo cost = costs[i];
                    if (cost.Type != 1 || cost.Count < 1 || !BagHelper.IsEquipment(config, cost.Id))
                        continue;
                    replacement = role.Game.Items.Where(item => item.ItemId == cost.Id &&
                            item.Count == 1 && item.EquipSlot >= 0 && outputPositions.Contains(item.EquipSlot))
                        .OrderBy(item => item.EquipSlot).ThenBy(item => item.Uid).FirstOrDefault();
                    if (replacement is null)
                        continue;
                    RemoveCost(costs, 1, cost.Id, 1);
                    break;
                }
            }
            else
            {
                // 新族 isWear 原位继承：主材候选=首项材料/输出前一阶；18诸神霸主的3/2、3/3配置为基础S在前、
                // 上一阶在后，因此18族允许全部成本装备作为主材，且槽位上已穿戴的主材始终优先继承。
                // 同一 ItemInfo 实例换配置，底座 UID/槽位与霸主神装 SupId 自动保留（不再按 SupId==primary 猜测）。
                int[] candidates = costs.Where(cost => cost.Type == 1 && cost.Count >= 1 &&
                        BagHelper.IsEquipment(config, cost.Id) &&
                        (type == 18 || cost.Id == primary || cost.Id == outputId - 1))
                    .Select(cost => cost.Id).Distinct().ToArray();
                // 1) 槽位上的主材优先原位继承，避免把已融合 SupId 的槽位装备当成本材料消耗而丢失霸主神装。
                replacement = role.Game.Items.Where(item => item.EquipSlot >= 0 &&
                        outputPositions.Contains(item.EquipSlot) && item.Count == 1 &&
                        candidates.Contains(item.ItemId))
                    .OrderBy(item => Array.IndexOf(candidates, item.ItemId))
                    .ThenBy(item => item.EquipSlot).ThenBy(item => item.Uid).FirstOrDefault();
                // 2) 槽位未穿戴主材时，背包中的前一阶主材优先于基础材料（如18/3/2 取 611352 而非 611351）。
                if (replacement is null)
                {
                    int[] bagOrder = candidates.Contains(outputId - 1)
                        ? [outputId - 1, primary] : [primary];
                    replacement = role.Game.Items.Where(item => item.EquipSlot < 0 &&
                            item.BagType is 1 or 8 or 20 && item.Count == 1 &&
                            bagOrder.Contains(item.ItemId))
                        .OrderBy(item => Array.IndexOf(bagOrder, item.ItemId))
                        .ThenBy(item => item.BagType).ThenBy(item => item.Index)
                        .ThenBy(item => item.Uid).FirstOrDefault();
                }
                if (replacement is not null)
                    RemoveCost(costs, 1, replacement.ItemId, 1);
            }
        }
        if (replacement is null)
            ConsumeCosts(role, config, Number(recipe, "comType"), costs);
        else
            ConsumeExcluding(role, config, Number(recipe, "comType"), costs, replacement);
        if (replacement is null)
            BagHelper.Add(role, config, outputId, 1, bind: RewardBound(recipe));
        else
        {
            // 原实例只换配置，不经过卸装/再穿装，不丢失本次角色快照内的实例属性。
            replacement.ItemId = outputId;
            GameplayEventHelper.OnEvent(role, config, new GameplayEvent("item-gain", outputId, 1, role.MapId));
            if (replacement.EquipSlot >= 0)
                GameplayEventHelper.OnEvent(role, config, new GameplayEvent("equip", outputId, 1, role.MapId));
        }
        return replacement is not null && replacement.EquipSlot >= 0;
    }

    /// <summary>向龙魂投入一个准确序号的部分材料；先投全装备，再投材料，最后投入货币。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="type">必须为110。</param><param name="tab">配方页。</param><param name="index">配方序号。</param>
    /// <param name="position">从1起的investment序号。</param><param name="count">本次实际投入量。</param>
    public static void Invest(RoleInfo role, GameConfig config, int type, int tab, int index,
        int position, int count)
    {
        JsonElement recipe = Recipe(config, type, tab, index);
        RequireRecipe(role, config, recipe);
        if (!recipe.TryGetProperty("investment", out JsonElement investments) ||
            position < 1 || position > investments.GetArrayLength() || count <= 0 ||
            Merged(role, type, tab, index))
            throw new GameplayException("投入参数或配方状态无效。");
        JsonElement row = investments[position - 1];
        int current = Invested(role, type, tab, index, position);
        if (count > row.GetProperty("count").GetInt32() - current)
            throw new GameplayException("投入数量超过该项剩余需求。");
        bool equipment = row.GetProperty("type").GetInt32() == 1 &&
            BagHelper.IsEquipment(config, row.GetProperty("id").GetInt32());
        if (!equipment)
        {
            for (int i = 0; i < investments.GetArrayLength(); i++)
            {
                JsonElement prerequisite = investments[i];
                if (prerequisite.GetProperty("type").GetInt32() == 1 &&
                    BagHelper.IsEquipment(config, prerequisite.GetProperty("id").GetInt32()) &&
                    Invested(role, type, tab, index, i + 1) < prerequisite.GetProperty("count").GetInt32())
                    throw new GameplayException("请先投入全部装备材料。");
            }
        }
        if (row.GetProperty("type").GetInt32() == 0)
        {
            // 客户端货币按钮以checkAllIsLastInvest开放，不能越过前面的非装备材料直接付款。
            for (int i = 0; i < investments.GetArrayLength() - 1; i++)
                if (Invested(role, type, tab, index, i + 1) < investments[i].GetProperty("count").GetInt32())
                    throw new GameplayException("请先投入全部前置材料。");
        }
        RewardHelper.Consume(role, config,
            [new RewardInfo(row.GetProperty("type").GetInt32(), row.GetProperty("id").GetInt32(), count)]);
        role.Game.Counters[InvestKey(type, tab, index, position)] = checked(current + count);
    }

    /// <summary>完成合成后开启下一轮投入；清除已消费投入事实，不返还已合成材料、不重置累计次数。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="type">龙魂合成族。</param><param name="tab">页。</param><param name="index">配方序号。</param>
    public static void ResetInvestment(RoleInfo role, GameConfig config, int type, int tab, int index)
    {
        JsonElement recipe = Recipe(config, type, tab, index);
        if (!recipe.TryGetProperty("investment", out JsonElement investments) ||
            !Merged(role, type, tab, index))
            throw new GameplayException("只有已完成的投入合成可以重置。");
        for (int position = 1; position <= investments.GetArrayLength(); position++)
            role.Game.Counters.Remove(InvestKey(type, tab, index, position));
        role.Game.Counters.Remove(MergedKey(type, tab, index));
    }

    /// <summary>读取配方累计成功次数。</summary>
    /// <param name="role">角色事实。</param><param name="type">族。</param><param name="tab">页。</param>
    /// <param name="index">序号。</param><returns>准确次数。</returns>
    public static int Count(RoleInfo role, int type, int tab, int index) =>
        role.Game.Counters.GetValueOrDefault(CountKey(type, tab, index));

    /// <summary>读取当前轮次某项已投入量。</summary>
    /// <param name="role">角色事实。</param><param name="type">族。</param><param name="tab">页。</param>
    /// <param name="index">序号。</param><param name="position">投入序号。</param><returns>投入量。</returns>
    public static int Invested(RoleInfo role, int type, int tab, int index, int position) =>
        role.Game.Counters.GetValueOrDefault(InvestKey(type, tab, index, position));

    /// <summary>判断本轮投入产物是否已经领取。</summary>
    /// <param name="role">角色事实。</param><param name="type">族。</param><param name="tab">页。</param>
    /// <param name="index">序号。</param><returns>本轮已完成为真。</returns>
    public static bool Merged(RoleInfo role, int type, int tab, int index) =>
        role.Game.Counters.GetValueOrDefault(MergedKey(type, tab, index)) != 0;

    /// <summary>校验存档中的合成次数键均指向固定配方，且次数、失败、保底和投入状态非负且有界。</summary>
    /// <param name="role">加载后待验证角色。</param><param name="config">固定配置。</param>
    public static void Validate(RoleInfo role, GameConfig config)
    {
        foreach ((string key, int value) in role.Game.Counters.Where(pair =>
                     pair.Key.StartsWith("compound:", StringComparison.Ordinal)))
        {
            string[] parts = key.Split(':');
            if (parts.Length < 5 || !int.TryParse(parts[1], out int type) ||
                !int.TryParse(parts[2], out int tab) || !int.TryParse(parts[3], out int index) || value < 0)
                throw new InvalidDataException("合成存档键或计数无效。");
            JsonElement recipe;
            try { recipe = Recipe(config, type, tab, index); }
            catch (GameplayException exception)
            {
                throw new InvalidDataException("合成存档引用不存在或未开放的配方。", exception);
            }
            string suffix = string.Join(":", parts.Skip(4));
            if (key != $"compound:{type}:{tab}:{index}:{suffix}")
                throw new InvalidDataException("合成存档编号格式无效。");
            if (suffix is "count" or "attempts" or "fail")
            {
                bool legacy = type is 19 or 34 or 39 or 48 or 56 or 57 or 58 or 85 or 88 or 109 or 110;
                // 旧投入族原来只保存成功与投入，不回填其历史尝试；本次38族从首轮开始完整约束。
                if (!legacy)
                {
                    int attempts = role.Game.Counters.GetValueOrDefault($"compound:{type}:{tab}:{index}:attempts");
                    if ((long)Count(role, type, tab, index) + FailCount(role, type, tab, index) > attempts)
                        throw new InvalidDataException("合成成功及当前失败次数超过尝试总数。");
                }
                int limit = Number(recipe, "limitMerge");
                if (suffix == "count" && limit > 0 && value > limit)
                    throw new InvalidDataException("合成次数超过配方上限。");
                if (suffix == "fail")
                {
                    if (value > 0 && !recipe.TryGetProperty("baseRate", out _) &&
                        !recipe.TryGetProperty("processGroup", out _) && !recipe.TryGetProperty("nTimesAward", out _))
                        throw new InvalidDataException("确定合成配方不允许保存失败次数。");
                    if (recipe.TryGetProperty("processGroup", out JsonElement groups) &&
                        value >= groups[0].GetProperty("times").GetInt32() ||
                        recipe.TryGetProperty("nTimesAward", out JsonElement guaranteed) &&
                        value >= guaranteed.GetProperty("n").GetInt32())
                        throw new InvalidDataException("合成失败进度超过必成次数。");
                    int baseRate = Number(recipe, "baseRate"), addedRate = Number(recipe, "failRate");
                    if (baseRate > 0 && addedRate > 0 &&
                        value > (10000L - baseRate + addedRate - 1) / addedRate)
                        throw new InvalidDataException("合成失败次数超过递增概率必成边界。");
                }
                continue;
            }
            if (suffix == "merged")
            {
                if (value > 1 || !recipe.TryGetProperty("investment", out JsonElement completedRows))
                    throw new InvalidDataException("合成投入完成状态无效。");
                if (value == 1 && (Count(role, type, tab, index) < 1 ||
                    Enumerable.Range(1, completedRows.GetArrayLength()).Any(slot =>
                        Invested(role, type, tab, index, slot) != completedRows[slot - 1].GetProperty("count").GetInt32())))
                    throw new InvalidDataException("合成投入完成但材料事实不完整。");
                continue;
            }
            if (parts.Length == 6 && parts[4] == "invest" &&
                int.TryParse(parts[5], out int position) &&
                recipe.TryGetProperty("investment", out JsonElement investments) &&
                position >= 1 && position <= investments.GetArrayLength() &&
                value <= investments[position - 1].GetProperty("count").GetInt32())
                continue;
            throw new InvalidDataException("合成投入存档位置或配方状态无效。");
        }
        foreach ((string key, int value) in role.Game.Counters.Where(pair =>
                     pair.Key.StartsWith("compound-group:", StringComparison.Ordinal)))
        {
            if (key != GroupKey(2) || value < 0 || value > 1)
                throw new InvalidDataException("合成共享次数存档无效。");
        }
    }

    /// <summary>读取指定道具可穿戴的真实位置。</summary>
    /// <param name="config">固定配置。</param><param name="id">装备编号。</param><returns>部位数组。</returns>
    private static int[] Positions(GameConfig config, int id) => config.Table("ItemDescConfig")
        .GetProperty(Key(BagHelper.ItemConfig(config, id).GetProperty("descIndex").GetInt32()))
        .GetProperty("pos").EnumerateArray().Select(value => value.GetInt32()).ToArray();

    /// <summary>读取可选整数。</summary>
    /// <param name="entry">配置记录。</param><param name="field">字段。</param><returns>缺省零。</returns>
    private static int Number(JsonElement entry, string field) =>
        entry.TryGetProperty(field, out JsonElement value) ? value.GetInt32() : 0;

    /// <summary>读取单项固定资源，不经序列化重新构造配置。</summary>
    /// <param name="entry">type/id/count记录。</param><returns>完整资源项。</returns>
    private static RewardInfo ReadResource(JsonElement entry) => new(
        entry.GetProperty("type").GetInt32(), entry.GetProperty("id").GetInt32(),
        entry.GetProperty("count").GetInt64());

    /// <summary>生成固定文化的JSON键。</summary><param name="value">编号。</param><returns>十进制键。</returns>
    private static string Key(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>生成独立配方累计次数键。</summary>
    /// <param name="type">族。</param><param name="tab">页。</param><param name="index">序号。</param><returns>稳定键。</returns>
    private static string CountKey(int type, int tab, int index) => $"compound:{type}:{tab}:{index}:count";

    /// <summary>生成当前轮次投入键。</summary>
    /// <param name="type">族。</param><param name="tab">页。</param><param name="index">序号。</param>
    /// <param name="position">投入序号。</param><returns>稳定键。</returns>
    private static string InvestKey(int type, int tab, int index, int position) =>
        $"compound:{type}:{tab}:{index}:invest:{position}";

    /// <summary>生成本轮产物完成键。</summary>
    /// <param name="type">族。</param><param name="tab">页。</param><param name="index">序号。</param><returns>稳定键。</returns>
    private static string MergedKey(int type, int tab, int index) => $"compound:{type}:{tab}:{index}:merged";

    /// <summary>生成角色共享途径次数键；九五至尊两条途径共同读取group2。</summary>
    /// <param name="group">配置共享组编号。</param><returns>稳定键。</returns>
    public static string GroupKey(int group) => $"compound-group:{group}";
}
