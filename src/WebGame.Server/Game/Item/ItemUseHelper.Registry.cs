namespace WebGame.Server;

using System.Security.Cryptography;
using System.Text.Json;

/// <summary>道具使用类型注册及专属系统保留入口。</summary>
internal sealed partial class ItemUseHelper
{
    //常用道具记录：
    // 10150 388w灵符+神兽内丹
    // 270085 黄金

    /// <summary>为固定快照的全部76种类型显式登记分支，再绑定已经核实的通用效果。</summary>
    private void RegisterEffects()
    {
        // 预留项只说明接入位置；补玩法时替换同一注册项，不能凭名称直接发放属性或货币。
        foreach ((int type, string name) in new (int, string)[]
        {
            (0, "材料、展示和系统入口"), (1, "随机礼包"), (2, "称号激活"),
            (3, "固定资源奖励及专属系统"), (4, "目标等级与经验转换"),
            (5, "经验或随机技能书"), (6, "养成系统直升"),
            (7, "自选礼包"), (8, "系统解锁"), (9, "固定奖励及专属入口"),
            (20, "技能觉醒"), (21, "伙伴与红颜"), (24, "神祇部件与变身"),
            (26, "技能学习"), (27, "药品效果与冷却"), (28, "传送与回城"),
            (29, "拾取精灵"), (30, "会员与渡劫"), (33, "神祇激活"),
            (34, "组队与行会召唤"), (35, "未鉴定装备"), (36, "跟宠激活"),
            (37, "坐骑与装扮"), (38, "特权"), (42, "跨服争霸"),
            (43, "专属外观"), (44, "离线挂机"), (45, "专属副本"),
            (46, "精英赛"), (48, "特殊宝箱"), (49, "魔族材料"),
            (50, "仙环直升"), (52, "行会与全服红包"), (53, "步影直升"),
            (54, "墓碑BOSS召唤"), (56, "副本次数"), (58, "灵符专属奖励"),
            (59, "至尊外观与签名"), (60, "矿工与矿锄"), (61, "等级增量"),
            (62, "通天之路"), (63, "真实充值"), (64, "大陆直飞"),
            (65, "转生"), (66, "矿洞特权"), (67, "最终转生"),
            (68, "白嫖会员"), (69, "养成丹药"), (71, "法象个人BOSS"),
            (72, "法象高级BOSS"), (73, "怪物图鉴"), (74, "魔盒与乾坤袋"),
            (75, "鬼域与古器"), (76, "专属成长丹药"), (77, "古器直升"),
            (78, "福利BOSS次数"), (79, "大陆任务"), (80, "登仙台神魂"),
            (81, "天罚殿"), (82, "登仙台个人副本"), (83, "轩辕剑魄"),
            (84, "飞剑经验"), (86, "神话技能"), (87, "兽魂与兽骨"),
            (88, "专属体力"), (89, "跨服战令"), (90, "圣龙传送"),
            (91, "五域灵力"), (92, "不灭战魂"), (93, "国战武将"),
            (94, "国战战令"), (95, "宝彩加注"), (96, "国战兵力"),
            (97, "创灭龙魂"), (98, "专属战令经验"), (99, "拾取体验特权"),
            (100, "皇图霸业战令经验")
        })
            handlers.Add(type, new ItemUseRegistration(name, null));

        Register(1, UseRandomGift);
        Register(3, UseFixedGift);
        Register(4, UseTargetLevel);
        Register(5, UseExperience);
        Register(6, UseRebirthOrGrowthJump);
        Register(7, UseOptionalGift);
        Register(8, UseSystemOpen);
        Register(9, UseFixedGift);
        Register(27, context => ItemMedicineHelper.Use(context.Role, config, context.Entry, context.Request.Count));
        Register(28, context => ItemTravelHelper.Apply(context.Role, config, context.Entry, context.Request.Count));
        Register(38, UsePrivilege);
        Register(61, UseLevelIncrement);
        Register(63, context => RechargeHelper.UseItem(context.Role, config, context.Entry, context.Request.Count));
        Register(65, context => RebirthHelper.UseNormalItem(context.Role, config, context.Entry, context.Request.Count));
        Register(67, context => RebirthHelper.UseExtraItem(context.Role, config, context.Entry, context.Request.Count));
        Register(69, context => GrowthPillHelper.Use(context.Role, config, context.Entry, context.Request.Count));
        Register(74, UseRandomGift);
        // 10090福利BOSS次数徽帜：每次使用给当日额度+1，不发放其他资源。
        Register(78, context => WelfareBossHelper.AddCount(context.Role, context.Request.Count));
        // 跨服战令经验道具：useArg 首项是每件提供的战令经验，按实际使用数量累计。
        Register(89, UseCrossBattlePassExperience);
        // 特殊宝箱：12060 走翻翻乐表，274601 随机宝石按1/2/3级宝石随机，其余道具仍按原校验拒绝。
        Register(48, UseSpecialBox);
        Register(95, context => MarkSixHelper.UseTicket(context.Role, config,
            context.Entry, context.Request.Count));
        // 国战武将道具：useArg 给出剧本、武将编号与重复获得的碎片转化，首次使用直接登记武将。
        Register(93, UseCountryWarGeneral);
        // 10098「登仙台·个人专属」：入场由1/134服务端自动扣，双击道具只给引导，避免“分支已预留”红字。
        Register(82, UseAscentPlatformToken);
        // 10096「天罚殿挑战券」：每次使用给当日归属次数+1，面板1/135 的剩余次数同源。
        Register(81, context => SmiteTempleHelper.AddCount(context.Role, context.Request.Count));
    }

    /// <summary>使用国战武将道具：首次获得该武将，之后每个都转成 useArg.rewards 指定的碎片。</summary>
    /// <param name="context">本次候选角色与原始道具参数。</param>
    private void UseCountryWarGeneral(ItemUseContext context)
    {
        if (!context.Entry.TryGetProperty("useArg", out JsonElement argument) ||
            argument.ValueKind != JsonValueKind.Object ||
            !argument.TryGetProperty("plan", out JsonElement plan) ||
            !argument.TryGetProperty("generalId", out JsonElement generalId))
            throw new GameplayException("该武将道具的配置不完整。");
        int planId = plan.GetInt32();
        int id = generalId.GetInt32();
        JsonElement shards = argument.TryGetProperty("rewards", out JsonElement rewards) ? rewards : default;
        // 碎片和整卡同为 useType93，但碎片没有 rewards；碎片只能走武将界面按 50 个合成，不能单独使用。
        if (shards.ValueKind != JsonValueKind.Array || shards.GetArrayLength() == 0)
            throw new GameplayException("谋士碎片请在万界争锋武将界面合成。");
        for (int index = 0; index < context.Request.Count; index++)
        {
            if (CountryWarGeneralHelper.Grant(context.Role, config, planId, id))
                continue;
            context.Rewards.AddRange(RewardHelper.Read(shards));
        }
    }

    /// <summary>肉身成圣套装直升2阶（21221）。</summary>
    private const int BodySaintJumpItem = 21221;

    /// <summary>神宵至尊宝鉴随机箱（10759）：awardPreview 十张神宵至尊卡等概率抽一件。</summary>
    private const int ShenxiaoBoxItem = 10759;

    /// <summary>
    /// 21221 使用口径：成长类型167（肉身成圣套装）提到2阶，并按说明文补 1200 封神々圣之本源(300032)
    /// 与 2000 仙玉(300014)。已达2阶时按说明文语义只保留物品并提示，不做静默折算。
    /// </summary>
    /// <param name="context">本次候选角色与原始道具参数。</param>
    private void UseBodySaintJump(ItemUseContext context)
    {
        if (context.Request.Count != 1)
            throw new GameplayException("肉身成圣直升道具一次只能使用一件，物品已保留。");
        if (LevelGrowthHelper.Level(context.Role, 167, 1) >= 2)
            throw new GameplayException("肉身成圣套装已达到2阶，物品已保留。");
        LevelGrowthHelper.ForceLevel(context.Role, config, 167, 1, 2);
        context.Rewards.Add(new RewardInfo(1, 300032, 1200));
        context.Rewards.Add(new RewardInfo(1, 300014, 2000));
        UIMessage.SendLogger("肉身成圣：套装已提升至2阶，并获得1200圣之本源、2000仙玉。");
    }

    /// <summary>按useArg首项分流转生丹([2,1,转数])与成长直升([成长类型,分支,目标阶])，避免整体误判。</summary>
    /// <param name="context">本次候选角色与原始道具参数。</param>
    private void UseRebirthOrGrowthJump(ItemUseContext context)
    {
        if (LevelGrowthHelper.IsJumpItem(context.Entry))
        {
            LevelGrowthHelper.UseJumpItem(context.Role, config, context.Entry, context.Request.Count);
            return;
        }
        ChangeJobHelper.UseTargetRebirth(context.Role, config, context.Entry, context.Request.Count);
    }

    /// <summary>
    /// useType48「特殊宝箱」按道具号分流：12060 是翻翻乐宝箱（保底+额外概率），
    /// 274601 随机宝石按 ItemConfig 描述发「1/2/3级宝石随机」道具（274651~274653，概率 50%/30%/20%）。
    /// 未核实的同类型道具不静默发奖，继续抛翻翻乐校验错误，避免凭空产出。
    /// </summary>
    /// <param name="context">本次候选角色与原始道具参数。</param>
    private void UseSpecialBox(ItemUseContext context)
    {
        if (context.Entry.GetProperty("id").GetInt32() == RandomGemId)
        {
            context.Rewards.AddRange(RandomGemRewards(context.Request.Count));
            return;
        }
        // 龙族宝箱(100011)虽然也是 useType48，但它不是翻翻乐：说明写的是
        // 5%随机圣兵/15%随机神兵/30%随机灵兵/50%兵器碎片，必须按自己的档位抽，
        // 否则会掉进翻翻乐校验并报“翻翻乐宝箱配置无效”，实机就是“龙族宝箱打开失败”。
        if (TryUseDragonChest(context))
            return;
        // 不朽装备宝箱（219000/219007）：ItemConfig 说明是“30%获得1重不朽装备、
        // 70%获得不朽装备玄晶”，awardPreview 正好是 8 件 1 重不朽装备 + 2 种玄晶。
        // 之前没分流，和龙族宝箱一样掉进翻翻乐校验，实机报“翻翻乐宝箱配置无效”。
        if (TryUseUndyingEquipBox(context))
            return;
        // 周年累充「流光宝箱」271906：useType48/useArg60、descIndex114，配置里既没有翻翻乐权重
        // （FlippingFunBaseConfig 只认 12060），也没有盲盒/奇遇箱的抽取表，全服表里没有任何
        // 一行以 useArg=60 为键。原生双击落到翻翻乐校验，日志实录「请求被拒绝 3/14：翻翻乐宝箱配置无效」，
        // 玩家侧表现就是点「使用」没反应、箱子不会被扣。按 ItemConfig 自带的 awardPreview 十一项
        // （绑定黄金×88/38/18/8、2026元灵符红包×1、炽热龙晶×10/8/5、灵符×168888/88888/66666）
        // 等概率抽一件，多开按份数各掷一次，和本服其余「预览箱」同一口径。
        if (PreviewRollBoxIds.Contains(context.Entry.GetProperty("id").GetInt32()))
        {
            if (!ItemGiftHelper.TryResolvePreview(config, context.Entry, out ItemRandomRule? rule,
                    out string previewReason))
                throw new GameplayException($"流光宝箱的奖励清单不完整：{previewReason}物品已保留。");
            context.Rewards.AddRange(ItemGiftHelper.Roll(rule!, context.Request.Count));
            return;
        }
        context.Rewards.AddRange(FlippingFunHelper.BoxRewards(config, context.Entry, context.Request.Count));
    }

    /// <summary>按 awardPreview 等概率抽一件的 useType48 宝箱（无任何抽取权重表）。</summary>
    /// <remarks>83087 武神装备随机箱：useType48/useArg50，全服没有任何以 50 为键的抽取表，
    /// 说明是「以下极品武神神装自选中随机获得一件」，awardPreview 正好是武宗3星(83048)、
    /// 武宗4星(83049)、武宗5星(83050)、武神专属5星(83051)四件自选箱，按等概率抽一件；
    /// 抽到的自选箱本身是 useType7，可继续正常使用。</remarks>
    private static readonly int[] PreviewRollBoxIds = [271906, 83087];

    /// <summary>不朽装备宝箱的道具号：219000（useArg49，大陆冲刺）与 219007（useArg59，主线投资）。</summary>
    private static readonly int[] UndyingEquipBoxIds = [219000, 219007];

    /// <summary>1 重不朽装备八件：斩、甲、盔、链、镯、戒、带、靴。</summary>
    private static readonly int[] UndyingEquipPieces =
        [1001411, 1001412, 1001413, 1001414, 1001415, 1001416, 1001417, 1001418];

    /// <summary>不朽装备玄晶：11136升阶剑甲、11137升阶饰品；配置未给两者比例，按等概率。</summary>
    private static readonly int[] UndyingCrystals = [11136, 11137];

    /// <summary>
    /// 不朽装备宝箱：按 ItemConfig[219000/219007] 的描述抽取，
    /// 30% 从八件 1 重不朽装备里等概率取一件，70% 从两种不朽玄晶里等概率取一件。
    /// </summary>
    /// <param name="context">已扣数量的候选上下文。</param>
    /// <returns>识别为不朽装备宝箱并已抽取时为真。</returns>
    private static bool TryUseUndyingEquipBox(ItemUseContext context)
    {
        if (!UndyingEquipBoxIds.Contains(context.Entry.GetProperty("id").GetInt32()))
            return false;
        Dictionary<int, int> gained = [];
        for (int index = 0; index < context.Request.Count; index++)
        {
            int itemId = RandomNumberGenerator.GetInt32(10000) < 3000
                ? UndyingEquipPieces[RandomNumberGenerator.GetInt32(UndyingEquipPieces.Length)]
                : UndyingCrystals[RandomNumberGenerator.GetInt32(UndyingCrystals.Length)];
            gained[itemId] = gained.GetValueOrDefault(itemId) + 1;
        }
        context.Rewards.AddRange(gained.Select(pair => new RewardInfo(1, pair.Key, pair.Value)));
        return true;
    }

    /// <summary>随机宝石道具号，与 ItemConfig[274601] 的 useType48/useArg34 一一对应。</summary>
    private const int RandomGemId = 274601;

    /// <summary>
    /// 摇宝石：等级档 1/2/3级按 50%/30%/20%（ItemConfig[274601] 描述口径），
    /// 家族（火/水/金/木/土）等概率，落地成真实宝石道具 274000+家族*100+等级，
    /// 与 §122 镶嵌读取的宝石族完全一致，避免只发「随机道具」再接一层解析。
    /// </summary>
    /// <param name="count">已扣数量。</param><param name="fixedLevel">1..3 时固定该等级，0 表示按 50/30/20 摇。</param>
    /// <returns>合并后的宝石奖励。</returns>
    internal static RewardInfo[] RandomGemRewards(int count, int fixedLevel = 0)
    {
        ReadOnlySpan<int> levelWeight = [5000, 3000, 2000];
        Dictionary<int, int> gained = [];
        for (int index = 0; index < count; index++)
        {
            int level = fixedLevel;
            if (level is < 1 or > 3)
            {
                int roll = RandomNumberGenerator.GetInt32(10000), cursor = 0;
                level = 1;
                for (int tier = 0; tier < levelWeight.Length; tier++)
                {
                    cursor += levelWeight[tier];
                    if (roll < cursor || tier == levelWeight.Length - 1) { level = tier + 1; break; }
                }
            }
            int family = RandomNumberGenerator.GetInt32(1, 6);
            int itemId = 274000 + family * 100 + level;
            gained[itemId] = gained.GetValueOrDefault(itemId) + 1;
        }
        return [.. gained.Select(pair => new RewardInfo(1, pair.Key, pair.Value))];
    }

    /// <summary>宝石随机道具（274651~274653）固定等级，家族等概率，走真实宝石发放。</summary>
    /// <param name="context">已进入随机礼包分支的上下文。</param>
    /// <returns>识别为宝石随机道具并已抽取时为真。</returns>
    private static bool TryUseGemRandom(ItemUseContext context)
    {
        int level = context.Request.ItemId switch
        {
            274651 => 1,
            274652 => 2,
            274653 => 3,
            _ => 0
        };
        if (level == 0) return false;
        context.Rewards.AddRange(RandomGemRewards(context.Request.Count, level));
        return true;
    }

    /// <summary>将预留类型替换成已核实处理函数，保留原始类型名和明确的一对一分发关系。</summary>
    /// <param name="type">真实ItemConfig.useType。</param><param name="effect">只变更候选的效果处理。</param>
    private void Register(int type, Action<ItemUseContext> effect) =>
        handlers[type] = new ItemUseRegistration(handlers[type].Name, effect);

    /// <summary>登仙台个人专属令：入场次数由面板1/134在服务端扣，双击道具只做引导，不消耗物品。</summary>
    /// <param name="context">本次候选角色与原始道具参数。</param>
    private static void UseAscentPlatformToken(ItemUseContext context) =>
        throw new GameplayException("请在登仙台面板选择层数后点击「前往击杀」，个人专属令会在入场时自动消耗。");

    /// <summary>跨服战令经验卡：读取useArg首项作为每件经验，按件数累加到战令经验。</summary>
    /// <param name="context">本次候选角色与原始道具参数。</param>
    private void UseCrossBattlePassExperience(ItemUseContext context)
    {
        // ItemConfig 里 100024「战令经验」的 useArg 是裸数字 1，21271 直升卡是 1000；
        // 旧实现只认数组，于是每件都被判“数值配置缺失”，客户端自动使用又每 2 秒重试。
        int amount = context.Entry.TryGetProperty("useArg", out JsonElement argument)
            ? argument.ValueKind switch
            {
                JsonValueKind.Number => argument.GetInt32(),
                JsonValueKind.Array when argument.GetArrayLength() > 0 &&
                    argument[0].ValueKind == JsonValueKind.Number => argument[0].GetInt32(),
                _ => 0
            }
            : 0;
        if (amount <= 0)
            throw new GameplayException("战令经验卡的数值配置缺失，物品已保留。");
        CrossBattlePassHelper.AddExperience(context.Role, config,
            checked((long)amount * context.Request.Count));
    }
}
