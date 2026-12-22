using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>由固定业务表解析的单件直购，不接受客户端提供金额或产物。</summary>
/// <param name="PayId">准确支付配置编号。</param>
/// <param name="Type">固定客户端充值类型。</param>
/// <param name="Param">固定客户端业务参数。</param>
/// <param name="Index">所属业务配置档位。</param>
/// <param name="Rmb">按单种抵扣道具支付的整数元数。</param>
internal sealed record RechargePurchaseProduct(int PayId, int Type, int Param, int Index, long Rmb);

/// <summary>统一解析普通充值、材料礼包、黄金充值、投资及特殊礼包商品，所有经济变更只修改候选。</summary>
internal static class RechargePurchaseHelper
{
    /// <summary>解析准确商品元组，未完成的独立玩法显式拒绝，不能仅凭Pull元数据扣款。</summary>
    /// <param name="role">用于判断个人日的权威角色。</param><param name="config">固定业务和支付配置。</param>
    /// <param name="payId">支付编号。</param><param name="type">充值类型。</param><param name="param">业务参数。</param>
    /// <returns>已核对业务配置与支付价格的单件商品。</returns>
    public static RechargePurchaseProduct Resolve(RoleInfo role, GameConfig config, int payId, int type, int param)
    {
        if (payId <= 0 || role.PersonalOpenDay <= 0)
            throw new GameplayException("购买参数无效或商品尚未开放。");
        // 跨服战令两档在 RechargePullConf 记为 type33/params0，原生面板就走这条路；
        // 必须先于所有直购兜底识别，否则会被 RechargePullGiftHelper 当普通直购只发元宝。
        if (type == CrossBattlePassHelper.RechargeType)
            return CrossBattlePassHelper.Resolve(role, config, payId);
        // 五域豪礼(RechargeType35，FiveRegionGiftWin)：param 固定0，支付编号=giftPrice(1003,50元)，
        // 真实奖励在 FiveRegionBaseConfig.giftReward。必须早于 param<=0 的拒绝和通用直购兜底，
        // 否则要么直接判“参数无效”，要么按 RechargeListConfig.yb 只发5万元宝。
        if (FiveRegionGiftHelper.IsProduct(type, param))
        {
            FiveRegionGiftHelper.Validate(role, config, payId);
            return new RechargePurchaseProduct(payId, type, param, FiveRegionGiftHelper.Index,
                Row(config, "RechargeListConfig", payId).GetProperty("rmb").GetInt64());
        }
        // 天地法身「狂雷帝尊」礼包（type12/param1130001）：1998元，真实奖励在 AddUpConfig[113][1]。
        // 不先接住就会落到 RechargePullConf 通用直购，只按 RechargeListConfig.yb 发199.8万元宝。
        if (DharmakayaGiftHelper.IsProduct(type, param))
            return DharmakayaGiftHelper.Resolve(role, config, payId, type, param);
        // 帝器「觉醒赞助」礼包（type12/param1030001、1030002）：真实奖励在 AddUpConfig[103][1..2]。
        // 不先接住会落到 RechargePullConf 通用直购，只按 yb 发元宝，觉醒材料与帝器自选箱全丢。
        if (DiqiAwakeGiftHelper.IsProduct(type, param))
            return DiqiAwakeGiftHelper.Resolve(role, config, payId, type, param);
        // 限时礼包(2)、充值特权卡(3)、超级切割礼包(7)、连充礼包(10)、轻松礼包(16)、
        // 亿万充值(22)、特权礼包(30)、代币充值(31)、循环充值(39)：这些类型的参数多为0或业务号，
        // 既不在 RechargePullConf 直购里也没有专属 helper，必须先按各自业务表接住，
        // 否则会在末尾抛「该直购业务尚未开放」（循环充值/轻松礼包/充值特权卡全部点不动）。
        if (MiscRechargeGiftHelper.IsProduct(config, type, payId))
            return MiscRechargeGiftHelper.Resolve(role, config, payId, type, param);
        // 天师道符(311/312)、终身无忧卡(363)、鬼域伏魔鼎(323)等直购档的 params 键为0；
        // 不能因 param<=0 一律拒绝，只有 RechargePullConf 三元组确实命中时才放行零参数。
        bool pullDirect = param == 0 && RechargePullGiftHelper.TryMatch(config, payId, type, param);
        if (param <= 0 && !pullDirect)
            throw new GameplayException("购买参数无效或商品尚未开放。");
        if (FlyingSwordCommerceHelper.IsProduct(type, param))
            return FlyingSwordCommerceHelper.Resolve(role, config, payId, type, param);
        // 星域特权投资(1930)四档：type1/param 1930000+档，前三档按各自 payId 真充开通。
        if (StarryInvestmentHelper.IsProduct(type, param))
            return StarryInvestmentHelper.Resolve(role, config, payId, type, param);
        // 武神特权投资(1810)四档：type1/param 1810001~1810004，前三档按各自 payId 真充，
        // 第四档是 payId 367 的「一键买齐前三档」合集档。
        if (WushenInvestmentHelper.IsProduct(type, param))
            return WushenInvestmentHelper.Resolve(role, config, payId, type, param);
        JsonElement row;
        int index;
        if (pullDirect)
        {
            // RechargePullConf 直购零参数档，支付编号由三元组核对，档位索引即 params。
            index = param;
            row = Row(config, "RechargeListConfig", payId);
        }
        else if (type == 0 && param is >= 1 and <= 6)
        {
            index = param;
            row = Row(config, "RechargeItemsConfig", index);
            if (Int(row, "itemId") != payId)
                throw new GameplayException("充值档位与支付编号不匹配。");
        }
        else if (type == 1 && param / 1000 == 18 && param % 1000 is >= 1 and <= 5)
        {
            index = param % 1000;
            row = Row(config, "ActivityType2Config", 18).GetProperty(index.ToString(CultureInfo.InvariantCulture));
            if (Int(row, "payId") != payId)
                throw new GameplayException("材料礼包与支付编号不匹配。");
        }
        else if (type == 1 && DailyGiftPurchaseHelper.IsSupported(config, param / 1000))
        {
            index = param % 1000;
            if (DailyGiftPurchaseHelper.PayId(config, param / 1000, index) != payId)
                throw new GameplayException("每日必买与支付编号不匹配。");
            row = Row(config, "RechargeListConfig", payId);
        }
        else if (type == 27 && param is >= 1 and <= 8)
        {
            index = param;
            row = Row(config, "GoldRechargeConfig", index);
            if (Int(row, "payId") != payId)
                throw new GameplayException("黄金充值档位与支付编号不匹配。");
        }
        else if (type == 38 && param is >= 1 and <= 4)
        {
            index = param;
            row = Row(config, "LandMainlineInvestGiftConfig", index);
            if (Int(row, "payId") != payId)
                throw new GameplayException("大陆投资与支付编号不匹配。");
        }
        else if (type == 24 && param / 1000 is >= 1 and <= 4 && param % 1000 is >= 0 and <= 6)
        {
            int groupId = param / 1000;
            index = groupId;
            JsonElement typeConfig = Row(config, "FiveElementsTypeConfig", groupId);
            if (param % 1000 == 0)
            {
                if (Int(typeConfig, "bundleId") != payId)
                    throw new GameplayException("五行礼包合购与支付编号不匹配。");
            }
            else
            {
                JsonElement gift = Row(config, "FiveElementsGiftConfig", groupId)
                    .GetProperty((param % 1000).ToString(CultureInfo.InvariantCulture));
                if (Int(gift, "buyType") != 3 || Int(gift, "payId") != payId)
                    throw new GameplayException("五行礼包档位与支付编号不匹配。");
            }
            row = Row(config, "RechargeListConfig", payId);
        }
        else if (DragonPrivilegeGiftHelper.IsProduct(type, param))
        {
            // 寻龙特权三档(AddUp76/77/78)：真实奖励是 21261~21265 特权卡，
            // 不先识别会落到通用直购只按 yb 发元宝，五个特权格子永远激活不了。
            index = DragonPrivilegeGiftHelper.Index;
            DragonPrivilegeGiftHelper.Validate(role, config, DragonPrivilegeGiftHelper.Group(param), payId);
            row = Row(config, "RechargeListConfig", payId);
        }
        else if (SwordSoulGiftHelper.IsProduct(type, param))
        {
            index = SwordSoulGiftHelper.Index(param);
            JsonElement gift = Row(config, "AddUpConfig", SwordSoulGiftHelper.GiftType)
                .GetProperty(index.ToString(CultureInfo.InvariantCulture));
            if (Int(gift, "payId") != payId)
                throw new GameplayException("剑魂礼包与支付编号不匹配。");
            row = gift;
        }
        else if (WelfareGiftHelper.IsProduct(type, param))
        {
            index = WelfareGiftHelper.Index;
            JsonElement gift = Row(config, "RechargeWelfareGiftConfig", index);
            if (Int(gift, "payId") != payId || Int(gift, "openId") != WelfareGiftHelper.SystemId)
                throw new GameplayException("通关特权礼包与支付编号不匹配。");
            row = Row(config, "RechargeListConfig", payId);
        }
        else if (DevilBodyGiftHelper.IsProduct(type, param))
        {
            index = DevilBodyGiftHelper.Index;
            JsonElement gift = Row(config, "AddUpConfig", DevilBodyGiftHelper.GiftType)
                .GetProperty(index.ToString(CultureInfo.InvariantCulture));
            if (Int(gift, "payId") != payId)
                throw new GameplayException("不灭之炎礼包与支付编号不匹配。");
            row = gift;
        }
        else if (BingDaoGiftHelper.IsProduct(type, param))
        {
            index = BingDaoGiftHelper.Index(param);
            JsonElement gift = Row(config, "AddUpConfig", BingDaoGiftHelper.GiftType)
                .GetProperty(index.ToString(CultureInfo.InvariantCulture));
            if (Int(gift, "payId") != payId)
                throw new GameplayException("兵道觉醒礼包与支付编号不匹配。");
            row = gift;
        }
        else if (AiAssistHelper.IsProduct(type, param))
        {
            // 智能辅助30元绑定：param=10000*分组+1，普通端48、支付宝端118，配置在AddUpConfig。
            index = 1;
            JsonElement gift = AiAssistHelper.Gift(config, AiAssistHelper.ConfigType(param));
            if (Int(gift, "payId") != payId)
                throw new GameplayException("智能辅助绑定与支付编号不匹配。");
            row = gift;
        }
        else if (TaoistDemonGiftHelper.IsProduct(type, param))
        {
            // 天师伏妖道符礼包：param=560001/560002，配置在 AddUpConfig[56]。
            // 328 档在 RechargePullConf 的 type12 下没有 560001 条目，必须先于此解析，
            // 否则落到末尾抛「该直购业务尚未开放」，表现为328元礼包无法购买。
            index = param % 10000;
            if (TaoistDemonGiftHelper.PayId(param) != payId)
                throw new GameplayException("天师伏妖道符礼包与支付编号不匹配。");
            row = Row(config, "RechargeListConfig", payId);
        }
        else if (HolySoulPossessionGiftHelper.IsProduct(type, param))
        {
            // 圣魂四档同样登记在RechargePullConf，但真实奖励和购买态在AddUpConfig[70]；
            // 必须先于通用直购命中，后续Check/Buy才能走同一专属档位。
            index = HolySoulPossessionGiftHelper.Index(param);
            row = HolySoulPossessionGiftHelper.ResolveRow(config, index, payId);
        }
        else if (GodWordKingGiftHelper.IsProduct(type, param))
        {
            // 幸运金锤(param=570001)必须按AddUpConfig[57][1]核对payId并走专属发货，
            // 否则通用直购只加元宝、dataMap[57]也没有购买态。
            index = GodWordKingGiftHelper.Index;
            JsonElement gift = GodWordKingGiftHelper.Row(config);
            if (Int(gift, "payId") != payId)
                throw new GameplayException("幸运金锤礼包与支付编号不匹配。");
            row = gift;
        }
        else if (SponsorGiftHelper.IsDirect(type, param))
        {
            // 「赞助」档5(param=10005, payId=311)：真实奖励在 AddUpConfig[1][5].reward，
            // 不先识别就会落到通用直购只发元宝，dataMap[1] 也读不到已购买态。
            index = SponsorGiftHelper.DirectIndex;
            SponsorGiftHelper.ValidateDirect(role, config, payId);
            row = Row(config, "RechargeListConfig", payId);
        }
        else if (PullAddUpGiftHelper.IsProduct(type, param))
        {
            // 神光/弑神契约(54/55)、亿倍返利(59)、武王好礼(61)：真实奖励在AddUpConfig，
            // 必须先于通用直购命中，否则Resolve虽过但Buy只发元宝、客户端也读不到购买态。
            int group = PullAddUpGiftHelper.Group(param);
            index = PullAddUpGiftHelper.Index(param);
            row = PullAddUpGiftHelper.Row(config, group, index, payId);
        }
        else if (MilitarySwordGiftHelper.IsProduct(type, param))
        {
            // 军神宝剑礼包(740001)在 RechargePullConf 里有档位，但真实奖励在 AddUpConfig[74][1]。
            // 不先于通用直购识别时只会按 RechargeListConfig.yb 发元宝。
            index = 1;
            MilitarySwordGiftHelper.Validate(config, payId);
            row = Row(config, "RechargeListConfig", payId);
        }
        else if (ThunderCalamityGiftHelper.IsProduct(config, type, param))
        {
            // 渡劫秘典③④⑤(param=1000*37+档位)、飞升符文礼包③(param=42003)：
            // 这些档只有 payId 没有 costInfo，真实奖励在 LimitStoreConfig 的 goods。
            // 必须排在通用直购之前，否则会被 RechargePullConf 的 type29 兜底只发元宝。
            index = param % 1000;
            ThunderCalamityGiftHelper.Resolve(config, payId, param);
            row = Row(config, "RechargeListConfig", payId);
        }
        else if (FiveElementsGiftHelper.IsProduct(config, type, param, payId))
        {
            // 五行/灭霸礼包(type24，param=1000*组号+档位)整组也登记在 RechargePullConf[payId][24]，
            // 不先识别就会被通用直购当普通档按 yb 只发元宝，表现为“买完只到账元宝、档位奖励没发”。
            index = param % 1000;
            row = Row(config, "RechargeListConfig", payId);
        }
        else if (CountryWarPassHelper.IsSupremeProduct(config, type, param, payId))
        {
            // 国战战令至尊「统帅令」328元(type37, payId=389)：389 档同时登记在 RechargePullConf[389][37][0]，
            // 不先识别就会被通用直购按 yb 只发 328000 元宝，表现为“328元开通统帅令只到账元宝”。
            index = 0;
            row = Row(config, "RechargeListConfig", payId);
        }
        else if (RechargePullGiftHelper.TryMatch(config, payId, type, param))
        {
            // RechargePullConf 直购（龙宫秘宝超值礼包5/6 等）：param 就是配置里的 params 键。
            // 必须排在开服特惠之前：49005 这类值也会被「1000*活动+档位」误解释成活动49第5档。
            index = param;
            row = Row(config, "RechargeListConfig", payId);
        }
        else if (HolyEquipShopHelper.IsProduct(type, param))
        {
            // 荒古宝阁「荒古特惠」八档(RechargeType=32)：真实奖励在 HolyEquipDrawShopConfig，
            // 必须先于通用直购命中，否则只会发元宝、面板也读不到限购态。
            // 1~7 档都带「荒古·探宝令 82204」，即道具抽奖的令来源。
            index = param;
            HolyEquipShopHelper.Resolve(role, config, payId, index);
            row = Row(config, "RechargeListConfig", payId);
        }
        else if (TenfoldRechargeHelper.IsProduct(type, param))
        {
            // 十倍充值八档(RechargeType=21)：真实奖励在 TenfoldRechargeConfig，支付行由 itemId 指向。
            // 不识别时会落到末尾“该直购业务尚未开放”，面板八个档位全部点不动。
            index = param;
            TenfoldRechargeHelper.Resolve(config, index, payId);
            row = Row(config, "RechargeListConfig", payId);
        }
        else if (OpeningSpecialGiftHelper.IsProduct(type, param))
        {
            // 开服特惠(1)/直购礼包(7)：ActivityType65Config，param=1000*活动+档位。
            // 此前type1只认材料礼包18和已接通的每日必买活动，7号活动被拒，
            // 表现为“直购礼包1/直购礼包2/刀刀大攻无法购买”。
            index = OpeningSpecialGiftHelper.Index(param);
            OpeningSpecialGiftHelper.ValidatePayId(config, OpeningSpecialGiftHelper.Activity(param), index, payId);
            row = Row(config, "RechargeListConfig", payId);
        }
        else
            throw new GameplayException("该直购业务尚未开放。");
        JsonElement price = Row(config, "RechargeListConfig", payId);
        long rmb = price.GetProperty("rmb").GetInt64();
        if (rmb <= 0 || rmb > int.MaxValue)
            throw new GameplayException("商品抵扣价格无效。");
        return new RechargePurchaseProduct(payId, type, param, index, rmb);
    }

    /// <summary>在检查或最终购买时重新核对资格，不预扣道具或记录已购买。</summary>
    /// <param name="role">权威角色或独立候选。</param><param name="config">固定配置。</param>
    /// <param name="payId">支付编号。</param><param name="type">充值类型。</param><param name="param">业务参数。</param>
    /// <returns>当前仍可购买的准确商品；余额由会话检查和最终扣除单独核对。</returns>
    public static RechargePurchaseProduct Check(RoleInfo role, GameConfig config, int payId, int type, int param)
    {
        RechargePurchaseProduct product = Resolve(role, config, payId, type, param);
        // 限时礼包/特权卡/连充/轻松礼包/亿万充值/特权礼包/代币充值/循环充值按各自次数限制校验，
        // 必须先于下面按 type 分派的专属校验，否则重复购买无人拦截。
        if (MiscRechargeGiftHelper.IsProduct(config, product.Type, product.PayId))
        {
            MiscRechargeGiftHelper.Validate(role, config, product);
            return product;
        }
        // 寻龙特权三档(AddUp76/77/78)同时登记在 RechargePullConf[313][12]/[1003][12]/[362][12]，
        // 必须最先校验：否则通用直购校验放行后，Buy 阶段只发元宝、特权卡永远到不了账。
        if (DragonPrivilegeGiftHelper.IsProduct(type, param))
            DragonPrivilegeGiftHelper.Validate(role, config,
                DragonPrivilegeGiftHelper.Group(param), payId);
        if (type == CrossBattlePassHelper.RechargeType)
            CrossBattlePassHelper.ValidatePurchase(role, config, payId);
        // 五域豪礼限购一次（giftLimit），重复购买直接拒绝，避免面板刷新后仍能扣款。
        if (FiveRegionGiftHelper.IsProduct(type, param))
            FiveRegionGiftHelper.Validate(role, config, payId);
        // 天地法身礼包限购一次，重复购买直接拒绝。
        if (DharmakayaGiftHelper.IsProduct(type, param))
            DharmakayaGiftHelper.Validate(role, config, payId);
        // 帝器觉醒礼包两档各自限购一次，重复购买直接拒绝。
        if (DiqiAwakeGiftHelper.IsProduct(type, param))
            DiqiAwakeGiftHelper.Validate(role, config, DiqiAwakeGiftHelper.Index(param), payId);
        if (TenfoldRechargeHelper.IsProduct(type, param))
            // 十倍充值八档都是一次性，重复购买可直接拒绝，避免面板刷新后仍能扣款。
            TenfoldRechargeHelper.Validate(role, config, product.Index, product.PayId);
        // 荒古特惠礼包按“期次+档位”限购，必须早于其它直购分支校验，否则可无限重复购买。
        if (HolyEquipShopHelper.IsProduct(type, param))
            HolyEquipShopHelper.Validate(role, config, product);
        // 渡劫秘典礼包共用渡劫商店的每日限购。
        if (ThunderCalamityGiftHelper.IsProduct(config, type, param))
            ThunderCalamityGiftHelper.Validate(role, config, product);
        if (FlyingSwordCommerceHelper.IsProduct(type, param))
            FlyingSwordCommerceHelper.ValidatePurchase(role, config, product);
        else if (StarryInvestmentHelper.IsProduct(type, param))
            StarryInvestmentHelper.ValidatePurchase(role, config, product);
        else if (WushenInvestmentHelper.IsProduct(type, param))
            WushenInvestmentHelper.ValidatePurchase(role, config, product);
        // 每日必买必须排在 RechargePullConf 之前：其 param=活动号*1000+档（如173001）
        // 同时也在 RechargePullConf 里有同名档，若让后者抢先校验，购买虽通过却在
        // Buy 阶段走只发元宝的通用直购，表现为“每日必买买完只加元宝没有物品”。
        else if (type == 1 && DailyGiftPurchaseHelper.IsSupported(config, param / 1000))
            DailyGiftPurchaseHelper.Validate(role, config, product);
        else if (TaoistDemonGiftHelper.IsProduct(type, param))
            // 天师伏妖道符礼包必须先于 RechargePullConf：328 档在后者没有 560001 条目。
            TaoistDemonGiftHelper.Validate(config, product);
        else if (HolySoulPossessionGiftHelper.IsProduct(type, param))
            // 圣魂附体必须早于通用直购：四档同时存在于RechargePullConf，
            // 否则通用校验绕过后购买态和前置档位永远不生效。
            HolySoulPossessionGiftHelper.Validate(role, config, product);
        else if (GodWordKingGiftHelper.IsProduct(type, param))
            GodWordKingGiftHelper.Validate(role, config);
        else if (SponsorGiftHelper.IsDirect(type, param))
            // 「赞助」档5：按 AddUpConfig[1][5].payId 核对并限制重复购买。
            SponsorGiftHelper.ValidateDirect(role, config, payId);
        else if (PullAddUpGiftHelper.IsProduct(type, param))
            // 契约/武王/亿倍返利必须早于通用直购校验，重复购买与档位核对走AddUp事实。
            PullAddUpGiftHelper.Validate(role, config, PullAddUpGiftHelper.Group(param),
                PullAddUpGiftHelper.Index(param), payId);
        else if (MilitarySwordGiftHelper.IsProduct(type, param))
            MilitarySwordGiftHelper.Validate(config, payId);
        else if (product.Type == 1 && product.Param / 1000 == FireDragonPackHelper.Id)
            // 火龙任务礼包82第1档(payId 313/param 82001)：终身限购1次，已买满直接拒绝。
            FireDragonPackHelper.ValidateRechargePurchase(role, config, product.Param, product.PayId);
        else if (product.Type == 1 && TreasureShopHelper.IsSupported(product.Param / 1000))
            // 龙墟配套礼包1652档1(1652001)/1656八档：按活动侧每日/终身限购校验，避免重复扣款。
            TreasureShopHelper.ValidateRechargePurchase(role, config, product.Param, product.PayId);
        else if (product.Type == 1 && TrialTokenGiftHelper.IsSupported(product.Param / 1000))
            // 试炼令礼包1501/2416的充值档(1501002~1501005、2416002~2416005)：按活动侧每日限购校验。
            TrialTokenGiftHelper.ValidateRechargePurchase(role, config, product.Param, product.PayId);
        else if (CelebrationGiftHelper.IsProduct(config, type, param))
            // 沉默庆典礼包payId档同时登记在ActivityType2Config与RechargePullConf；
            // 通用直购校验不核对活动每日/终身限购，必须由活动侧先校验并回写次数。
            CelebrationGiftHelper.ValidateRechargePurchase(role, config, param, payId);
        else if (FiveElementsGiftHelper.IsProduct(config, type, param, product.PayId))
            // 五行/灭霸礼包必须先于通用直购校验：整组同时登记在 RechargePullConf[payId][24]，
            // 否则购买态落不到 FiveElementsGift.Groups，表现为“只到账元宝”。
            FiveElementsGiftHelper.ValidateRecharge(role, config, product);
        else if (CountryWarPassHelper.IsSupremeProduct(config, type, param, payId))
            // 统帅令必须先于通用直购校验：389 同时登记在 RechargePullConf[389][37]，
            // 否则通用校验会放过后在发货阶段只加元宝，且付费战令位永远激活不了。
            CountryWarPassHelper.ValidateSupremePurchase(role, config);
        else if (DirectGiftHelper.IsProduct(config, type, param, payId))
            // 直购礼包6（6001~6006）整组也登记在 RechargePullConf[payId][1]，
            // 必须先按活动每日/终身限购校验，否则面板「x/y」永远不会变化。
            DirectGiftHelper.Validate(role, config, param % 1000, payId);
        else if (RechargePullGiftHelper.TryMatch(config, payId, type, param))
            // RechargePullConf 直购档（龙宫秘宝5/6、终身无忧、伏魔鼎、契约、天师道符）。
            // 用带 payId 的三元组精确匹配，避免只凭 type+param 误命中其它业务的同名档。
            RechargePullGiftHelper.ValidatePurchase(config, product);
        else if (OpeningSpecialGiftHelper.IsProduct(type, param))
            OpeningSpecialGiftHelper.Validate(role, config,
                OpeningSpecialGiftHelper.Activity(param), OpeningSpecialGiftHelper.Index(param));
        else if (type == 1)
            MaterialGiftPurchaseHelper.Validate(role, config, product.Index, payId);
        else if (type == 27)
        {
            JsonElement basis = config.Table("ChongZhiBaseConfig");
            if (role.PersonalOpenDay < Int(basis, "goldRechargeOpenDay") ||
                Math.Max(1, role.Game.Counters.GetValueOrDefault("mainland:land")) < Int(basis, "goldRechargeMainland"))
                throw new GameplayException("黄金充值尚未开放。");
        }
        else if (type == 38 &&
            (!MainlandSupportHelper.InvestmentUnlocked(role, config, product.Index) ||
             role.Game.Claims.Contains($"mainland:investment-bought:{product.Index}")))
            throw new GameplayException("该大陆投资尚未开放或已经购买。");
        else if (type == 24)
            FiveElementsGiftHelper.ValidateRecharge(role, config, product);
        else if (SwordSoulGiftHelper.IsProduct(type, param))
            SwordSoulGiftHelper.Validate(role, config, product.Index);
        else if (WelfareGiftHelper.IsProduct(type, param))
            WelfareGiftHelper.Validate(role, config);
        else if (DevilBodyGiftHelper.IsProduct(type, param))
            DevilBodyGiftHelper.Validate(role, config);
        else if (BingDaoGiftHelper.IsProduct(type, param))
            BingDaoGiftHelper.Validate(role, config, product.Index);
        else if (AiAssistHelper.IsProduct(type, param))
        {
            // 续费上限来自 TeQuanMiscConfig.renewLimit；达到上限后客户端本就不再显示购买按钮。
            int limit = Int(config.Table("TeQuanMiscConfig"), "renewLimit");
            if (limit > 0 && AiAssistHelper.RenewCount(role) >= limit)
                throw new GameplayException("智能辅助绑定已达续费上限。");
        }
        return product;
    }

    /// <summary>在同一候选内完成抵扣、发货、真充和去重事实，任何异常均由外层丢弃候选。</summary>
    /// <param name="role">账号门内的独立候选。</param><param name="config">固定配置。</param>
    /// <param name="product">检查时建立的商品。</param><param name="itemId">确认窗口中的单种抵扣道具。</param>
    /// <param name="purchaseKey">本准确会话的一次性购买键。</param><param name="expectedSequence">检查时的已提交序号。</param>
    public static void Buy(RoleInfo role, GameConfig config, RechargePurchaseProduct product, int itemId,
        string purchaseKey, long expectedSequence)
    {
        if (string.IsNullOrEmpty(purchaseKey) || purchaseKey.Length > 200 ||
            expectedSequence < 0 || role.Game.Recharge.PurchaseSequence != expectedSequence ||
            expectedSequence >= BagHelper.MaximumExactInteger)
            throw new GameplayException("购买状态已经变化，请重新确认。");
        RechargePurchaseProduct current = Check(role, config, product.PayId, product.Type, product.Param);
        if (current != product || !VoucherHelper.IsVoucher(itemId))
            throw new GameplayException("购买商品或抵扣道具已变化，请重新确认。");
        // 确认后不得静默换币；余额变化时重新打开窗口，避免扣除玩家未确认的道具。
        if (VoucherHelper.Select(role, current.Rmb) != itemId)
            throw new GameplayException("抵扣道具余额已变化，请重新确认。");
        VoucherHelper.Consume(role, config, itemId, current.Rmb);
        bool addReal = true;
        // 限时礼包/特权卡/超级切割/连充/轻松礼包/亿万充值/特权礼包/代币充值/循环充值：
        // 按各自业务表发真实奖励并记购买次数，不能落到下面只加元宝的通用直购兜底。
        if (MiscRechargeGiftHelper.IsProduct(config, current.Type, current.PayId))
            MiscRechargeGiftHelper.Buy(role, config, current);
        // 寻龙特权三档必须最早接住：RechargePullConf 里同参数登记为普通直购，
        // 落到下面任何通用分支都只会按 yb 加元宝，21261~21265 特权卡不会发放。
        if (DragonPrivilegeGiftHelper.IsProduct(current.Type, current.Param))
            DragonPrivilegeGiftHelper.Buy(role, config,
                DragonPrivilegeGiftHelper.Group(current.Param), current.PayId);
        // 十倍充值八档按 TenfoldRechargeConfig 真实发奖，并自行记入十倍真充，不能走末尾只加实付金额的兜底。
        else if (TenfoldRechargeHelper.IsProduct(current.Type, current.Param))
        {
            TenfoldRechargeHelper.Buy(role, config, current);
            addReal = false;
        }
        // 跨服战令购买只做“激活战令档位 + 至尊直升十级”，不再走任何直购只发元宝的兜底。
        else if (current.Type == CrossBattlePassHelper.RechargeType)
            CrossBattlePassHelper.Buy(role, config, current.PayId);
        // 荒古特惠礼包按 HolyEquipDrawShopConfig 发真实奖励（含荒古·探宝令），不能落到只加元宝的通用兜底。
        else if (HolyEquipShopHelper.IsProduct(current.Type, current.Param))
            HolyEquipShopHelper.Buy(role, config, current);
        // 渡劫秘典三档按 LimitStoreConfig[37] 真实发奖，不能落进只发元宝的通用直购兜底。
        else if (ThunderCalamityGiftHelper.IsProduct(config, current.Type, current.Param))
            ThunderCalamityGiftHelper.Buy(role, config, current);
        else if (FlyingSwordCommerceHelper.IsProduct(current.Type, current.Param))
            FlyingSwordCommerceHelper.Buy(role, config, current);
        else if (StarryInvestmentHelper.IsProduct(current.Type, current.Param))
            StarryInvestmentHelper.Buy(role, config, current);
        else if (WushenInvestmentHelper.IsProduct(current.Type, current.Param))
            WushenInvestmentHelper.Buy(role, config, current);
        else if (current.Type == 0)
            BuyNormal(role, config, current);
        // 开服特惠直购与每日必买同为type1，必须先于通用材料礼包18分支判定，
        // 否则param=7001/7002/7006会落进MaterialGiftPurchaseHelper.Row被当成仙玉礼包档位拒绝。
        else if (OpeningSpecialGiftHelper.IsProduct(current.Type, current.Param))
            OpeningSpecialGiftHelper.Buy(role, config,
                OpeningSpecialGiftHelper.Activity(current.Param), OpeningSpecialGiftHelper.Index(current.Param));
        // 每日必买必须先于 RechargePullConf 发货：否则 param=173xxx 被通用直购抢走只发元宝。
        else if (current.Type == 1 && DailyGiftPurchaseHelper.IsSupported(config, current.Param / 1000))
            DailyGiftPurchaseHelper.Buy(role, config, current);
        // 天师伏妖道符礼包按 AddUpConfig[56] 发真实道符，必须早于通用 RechargePullConf 兜底。
        else if (TaoistDemonGiftHelper.IsProduct(current.Type, current.Param))
            TaoistDemonGiftHelper.Grant(role, config, current);
        // RechargePullConf 直购档（龙宫好礼史诗/传说、终身无忧、伏魔鼎、契约、天师道符）。
        // Check 已按 RechargePullGiftHelper 校验通过，但发货分支不能先命中 type==1 的材料礼包18，
        // 否则拿 index=49005 去查 ActivityType2Config[18] 的1~5档，报“充值仙玉礼包不存在”。
        else if (HolySoulPossessionGiftHelper.IsProduct(current.Type, current.Param))
            // 圣魂附体四档同时在通用直购表，必须先走AddUp70真实发货并写购买态。
            HolySoulPossessionGiftHelper.Buy(role, config, current);
        else if (GodWordKingGiftHelper.IsProduct(current.Type, current.Param))
            GodWordKingGiftHelper.Buy(role, config);
        // 「赞助」档5直购确认后按 AddUpConfig[1][5].reward 真实发货，不能只加元宝。
        else if (SponsorGiftHelper.IsDirect(current.Type, current.Param))
            SponsorGiftHelper.ConfirmDirect(role, config);
        else if (PullAddUpGiftHelper.IsProduct(current.Type, current.Param))
            // 契约/武王/亿倍返利按AddUpConfig真实奖励发货并写购买态，须早于通用直购只发元宝的兜底。
            PullAddUpGiftHelper.Buy(role, config, PullAddUpGiftHelper.Group(current.Param),
                PullAddUpGiftHelper.Index(current.Param), current.PayId);
        else if (MilitarySwordGiftHelper.IsProduct(current.Type, current.Param))
            // 军神宝剑礼包按 AddUpConfig[74][1] 发货，不能落到通用直购只加元宝。
            MilitarySwordGiftHelper.Grant(role, config);
        else if (current.Type == 38)
            // 冲刺投资（唤醒天创/量世/噬灭/无界）只写购买事实，奖励由 80/186 逐阶领取。
            // 390~393 四档在 RechargePullConf 里也登记了 type38 三元组，若不先处理会被通用直购兜底当成
            // “只发元宝”档：表现为买完只到账元宝、面板不解锁、至尊犒赏永远领不到。
            role.Game.Claims.Add($"mainland:investment-bought:{current.Index}");
        else if (FiveRegionGiftHelper.IsProduct(current.Type, current.Param))
            // 五域豪礼按 FiveRegionBaseConfig.giftReward 发真实道具与188.8万元宝，
            // 不能落到通用直购只按 RechargeListConfig.yb 发5万元宝。
            // 必须排在 RechargePullGiftHelper 之前：RechargePullConf[1003][35][0] 登记了
            // 「五域体力礼包」，通用直购会先命中并只发元宝。
            FiveRegionGiftHelper.Buy(role, config);
        else if (DharmakayaGiftHelper.IsProduct(current.Type, current.Param))
            // 天地法身礼包按 AddUpConfig[113][1].reward 发法身道具与1998万元宝。
            // 必须排在 RechargePullGiftHelper 之前：RechargePullConf[1012][12][1130001]
            // 就是「至尊法身」，否则会被通用直购当成只发 yb 的档。
            DharmakayaGiftHelper.Buy(role, config);
        else if (DiqiAwakeGiftHelper.IsProduct(current.Type, current.Param))
            // 帝器觉醒礼包按 AddUpConfig[103][档位].reward 发觉醒材料与帝器自选箱，
            // 必须排在 RechargePullGiftHelper 之前，否则被通用直购当成只发元宝的档。
            DiqiAwakeGiftHelper.Buy(role, config, DiqiAwakeGiftHelper.Index(current.Param));
        else if (FiveElementsGiftHelper.IsProduct(config, current.Type, current.Param, current.PayId))
            // 五行/灭霸礼包(type24)必须早于通用直购发货：整组登记在 RechargePullConf[payId][24]，
            // 落到 RechargePullGiftHelper 就只按 yb 发元宝，档位奖励和抽奖次数全丢。
            FiveElementsGiftHelper.BuyRecharge(role, config, current);
        else if (CountryWarPassHelper.IsSupremeProduct(config, current.Type, current.Param, current.PayId))
            // 统帅令按 CountryWarBattlePassConfig 至尊档直升10级并发奖，不能落到通用直购只发元宝。
            CountryWarPassHelper.BuySupreme(role, config);
        // 剑魂九阶、通关特权、不灭之炎、兵道觉醒、智能辅助同属 type12 的 AddUpConfig 专项档，
        // 它们的 params 也整组登记在 RechargePullConf 里（如 660001 既是「沉默剑魂礼包1」
        // 又是 payId361 的一个 params 键）。这一步必须先于下面的通用直购：否则 68 元剑魂礼包
        // 会落进 RechargePullGiftHelper.Grant，只按 RechargeListConfig.yb 加元宝，
        // 将臣剑魂法宝、额外赠送的 400+68 材料全部丢失——表现就是“购买后只发元宝”。
        else if (SwordSoulGiftHelper.IsProduct(current.Type, current.Param))
            SwordSoulGiftHelper.Buy(role, config, current.Index);
        else if (WelfareGiftHelper.IsProduct(current.Type, current.Param))
            WelfareGiftHelper.Grant(role, config);
        else if (DevilBodyGiftHelper.IsProduct(current.Type, current.Param))
            DevilBodyGiftHelper.Buy(role, config);
        else if (BingDaoGiftHelper.IsProduct(current.Type, current.Param))
            BingDaoGiftHelper.Buy(role, config, current.Index);
        else if (AiAssistHelper.IsProduct(current.Type, current.Param))
            AiAssistHelper.Grant(role, config, AiAssistHelper.ConfigType(current.Param));
        else if (DirectGiftHelper.IsProduct(config, current.Type, current.Param, current.PayId))
            // 直购礼包6发奖并写今日/终身购买数，面板「x/y」才会变化；
            // 必须早于 RechargePullGiftHelper.Grant，那段只发奖不记账。
            DirectGiftHelper.Buy(role, config, current.Param % 1000);
        else if (RechargePullGiftHelper.TryMatch(config, current.PayId, current.Type, current.Param))
            // RechargePullConf 直购按 params（1000*活动号+档位）回查 ActivityType2Config 真实档位发货。
            RechargePullGiftHelper.Grant(role, config, current.PayId, current.Param, current.Type);
        else if (current.Type == 1)
            MaterialGiftPurchaseHelper.Buy(role, config, current.Index, current.PayId);
        else if (current.Type == 27)
            addReal = BuyGold(role, config, current);
        else if (current.Type == 24)
            FiveElementsGiftHelper.BuyRecharge(role, config, current);
        else if (RechargePullGiftHelper.TryMatch(config, current.PayId, current.Type, current.Param))
            // RechargePullConf 直购按 params（1000*活动号+档位）回查 ActivityType2Config 真实档位发货。
            RechargePullGiftHelper.Grant(role, config, current.PayId, current.Param, current.Type);
        // 开服特惠/直购礼包已在type1分组前处理，与其他直购一样由末尾统一计入真充与每日累充。
        else
        {
            // reward/reward2是阶梯奖励总览；这里只开通购买事实，实际奖励仍由原80/186逐阶领取。
            role.Game.Claims.Add($"mainland:investment-bought:{current.Index}");
        }
        if (addReal)
            RechargeHelper.AddPurchaseReal(role, config, current.Rmb);
        role.Game.Recharge.PurchaseSequence = expectedSequence + 1;
        role.Game.Recharge.LastPurchaseKey = purchaseKey;
    }

    /// <summary>按UI首购配置或复购smallGift发货，不把展示amount、award额外解释为基础货币。</summary>
    /// <param name="role">独立候选。</param><param name="config">配置。</param><param name="product">普通充值商品。</param>
    private static void BuyNormal(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        JsonElement row = Row(config, "RechargeItemsConfig", product.Index);
        bool first = role.Game.Recharge.NormalFirstPurchases.Add(product.Index);
        JsonElement rewards = first
            ? FirstRewards(role, config, "RechargeAwardConfig", "rechargeReset", product.PayId)
            : row.GetProperty("smallGift");
        RewardHelper.Apply(role, config, ReadRewards(role, rewards));
        if (!first)
            return;
        // 档位首充豪礼：ItemConfig[270276]（【防御9】永久）的获取途径就是“档位首充豪礼”，
        // 首购300元档与首购奖同批进背包，玩家自行使用即激活特权89，无需再猜别的入口。
        int extraItem = FirstExtraItem(product.Index);
        if (extraItem > 0)
            RewardHelper.Apply(role, config, [new RewardInfo(1, extraItem, 1)]);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        // 上一档首次购买激活下一档的限时赠送；持久化截止，重登和复购不续期。
        if (product.Index is 4 or 5)
        {
            int next = product.Index + 1;
            JsonElement nextRow = Row(config, "RechargeItemsConfig", next);
            if (!role.Game.Recharge.NormalFirstPurchases.Contains(next) &&
                !role.Game.Recharge.NormalLimitGifts.ContainsKey(next))
                role.Game.Recharge.NormalLimitGifts[next] = new RechargeLimitGiftInfo
                {
                    EndAtUnixSeconds = checked(now + Int(nextRow, "limitTime"))
                };
        }
        if (role.Game.Recharge.NormalLimitGifts.TryGetValue(product.Index, out RechargeLimitGiftInfo? gift) &&
            !gift.Claimed && now < gift.EndAtUnixSeconds && row.TryGetProperty("limitAwards", out JsonElement extra))
        {
            // 限时免费附加与到期后的灵符购买共用同一领取位，不能两条入口各领一次。
            RewardHelper.Apply(role, config, ReadRewards(role, extra));
            gift.Claimed = true;
        }
    }

    /// <summary>首充档位额外道具来自本地已确认规则，键是RechargeItemsConfig编号。</summary>
    /// <param name="index">普通充值档位编号。</param>
    /// <returns>需要同批发放的道具编号，未登记时为零。</returns>
    private static int FirstExtraItem(int index) =>
        PrivilegeHelper.Rules.TryGetProperty("firstRechargeExtraItems", out JsonElement extras) &&
        extras.ValueKind == JsonValueKind.Object &&
        extras.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement item) &&
        item.ValueKind == JsonValueKind.Number
            ? item.GetInt32()
            : 0;

    /// <summary>黄金首购完整发奖并计真充，复购仅按明确规则返等额黄金且不再计真充。</summary>
    /// <param name="role">独立候选。</param><param name="config">配置。</param><param name="product">黄金充值商品。</param>
    /// <returns>首次购买时为true。</returns>
    private static bool BuyGold(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        bool first = role.Game.Recharge.GoldFirstPurchases.Add(product.Index);
        RewardInfo[] rewards = first
            ? ReadRewards(role, FirstRewards(role, config, "GoldRechargeAwardConfig", "goldRechargeReset", product.PayId))
            : [new RewardInfo(1, 270085, product.Rmb)];
        RewardHelper.Apply(role, config, rewards);
        return first;
    }

    /// <summary>读取个人周期的首购奖励；固定不存在下一周期时与UI一致取最后配置周期。</summary>
    /// <param name="role">含个人日及区服号的角色。</param><param name="config">配置。</param>
    /// <param name="table">首购奖励表。</param><param name="resetField">基础配置周期字段。</param><param name="payId">支付编号。</param>
    /// <returns>按本区服分支选择的完整奖励数组。</returns>
    private static JsonElement FirstRewards(RoleInfo role, GameConfig config, string table, string resetField, int payId)
    {
        int reset = Int(config.Table("ChongZhiBaseConfig"), resetField);
        if (reset <= 0)
            throw new GameplayException("首购周期配置无效。");
        int cycle = checked((int)(((long)role.PersonalOpenDay + reset - 1) / reset));
        JsonElement root = config.Table(table);
        JsonElement rows = root.TryGetProperty(cycle.ToString(CultureInfo.InvariantCulture), out JsonElement current)
            ? current : root.EnumerateObject().OrderBy(field => int.Parse(field.Name, CultureInfo.InvariantCulture)).Last().Value;
        JsonElement reward = rows.GetProperty(payId.ToString(CultureInfo.InvariantCulture));
        if (reward.TryGetProperty("rangeSid", out JsonElement ranges) &&
            ranges.EnumerateArray().Any(range => InServerRanges(role.ServerId, range.GetProperty("srv").GetString() ?? "")) &&
            reward.TryGetProperty("pfAward", out JsonElement platform))
            return platform;
        return reward.GetProperty("award");
    }

    /// <summary>按明确的区服区间选择平台首购分支，不执行外部平台支付。</summary>
    /// <param name="serverId">角色区服号。</param><param name="ranges">逗号分隔的单号或起止区间。</param>
    /// <returns>当前区服在任一区间内时为true。</returns>
    private static bool InServerRanges(int serverId, string ranges)
    {
        foreach (string part in ranges.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] bounds = part.Split('-');
            if (!int.TryParse(bounds[0], NumberStyles.None, CultureInfo.InvariantCulture, out int lower) ||
                bounds.Length > 2 || bounds.Length == 2 &&
                !int.TryParse(bounds[1], NumberStyles.None, CultureInfo.InvariantCulture, out _))
                throw new GameplayException("首购区服分支配置无效。");
            int upper = bounds.Length == 1 ? lower : int.Parse(bounds[1], CultureInfo.InvariantCulture);
            if (serverId >= lower && serverId <= upper)
                return true;
        }
        return false;
    }

    /// <summary>按UI职业和性别过滤实际奖励，保留真实物品及货币类型。</summary>
    /// <param name="role">奖励所属角色。</param><param name="array">type/id/count奖励数组。</param>
    /// <returns>当前职业及性别适用的奖励。</returns>
    internal static RewardInfo[] ReadRewards(RoleInfo role, JsonElement array) =>
        array.EnumerateArray().Where(entry =>
            (!entry.TryGetProperty("job", out JsonElement job) || job.GetInt32() == 0 ||
                job.GetInt32() == role.Job || job.GetInt32() == role.Job * 100 + role.Game.SubJob) &&
            (!entry.TryGetProperty("sex", out JsonElement sex) || sex.GetInt32() == role.Sex))
        .Select(entry => new RewardInfo(entry.GetProperty("type").GetInt32(),
            entry.GetProperty("id").GetInt32(), entry.GetProperty("count").GetInt64())).ToArray();

    /// <summary>读取准确的一基业务配置行，不把未知编号降级为默认商品。</summary>
    /// <param name="config">配置缓存。</param><param name="table">表名。</param><param name="index">准确编号。</param>
    /// <returns>原配置行。</returns>
    internal static JsonElement Row(GameConfig config, string table, int index)
    {
        if (!config.Table(table).TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row))
            throw new GameplayException("商品配置不存在。");
        return row;
    }

    /// <summary>读取可选整数，缺席为零供明确门槛使用。</summary>
    /// <param name="row">配置对象。</param><param name="name">字段名。</param><returns>整数或零。</returns>
    internal static int Int(JsonElement row, string name) =>
        row.TryGetProperty(name, out JsonElement value) ? value.GetInt32() : 0;
}
