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
    /// <summary>客户端RechargeType.addUpRecharge的固定枚举值，用于超值特惠礼包直购。</summary>
    public const int AddUpRechargeType = 12;

    /// <summary>客户端RechargeType.tenFoldRecharge的固定枚举值，十倍充值每档仅可充值一次。</summary>
    public const int TenfoldRechargeType = 21;

    /// <summary>客户端RechargeType.TokenRecharge的固定枚举值，充值仙玉按档位首购与复购发奖。</summary>
    public const int TokenRechargeType = 31;

    /// <summary>客户端RechargeType.imperiumBattlePassCC的固定枚举值，用于神威战令高级战令直购。</summary>
    public const int ImperiumBattlePassRechargeType = 40;

    /// <summary>客户端RechargeType.PrivilegeGift的固定枚举值，用于特权礼包直购（S27/100）。</summary>
    public const int PrivilegeGiftRechargeType = 30;

    /// <summary>当前固定配置的直购超值特惠活动类型（MiscConfig.SuperSpecialOfferTypeId，1460为51）。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>AddUpConfig与AddUpBaseConfig里的活动类型编号。</returns>
    public static int SuperSpecialOfferType(GameConfig config) => Int(config.Table("MiscConfig"), "SuperSpecialOfferTypeId");

    /// <summary>解析准确商品元组，未完成的独立玩法显式拒绝，不能仅凭Pull元数据扣款。</summary>
    /// <param name="role">用于判断个人日的权威角色。</param><param name="config">固定业务和支付配置。</param>
    /// <param name="payId">支付编号。</param><param name="type">充值类型。</param><param name="param">业务参数。</param>
    /// <returns>已核对业务配置与支付价格的单件商品。</returns>
    public static RechargePurchaseProduct Resolve(RoleInfo role, GameConfig config, int payId, int type, int param)
    {
        // 客户端神威战令面板调用 showReCharge(advancedPayId, 40) 与特权礼包 showReCharge(payId, 30) 时不传 param，protobuf默认值为0。
        if (payId <= 0 || role.PersonalOpenDay <= 0 ||
            param <= 0 && type is not (ImperiumBattlePassRechargeType or PrivilegeGiftRechargeType))
            throw new GameplayException("购买参数无效或商品尚未开放。");
        if (FlyingSwordCommerceHelper.IsProduct(type, param))
            return FlyingSwordCommerceHelper.Resolve(role, config, payId, type, param);
        JsonElement row;
        int index;
        if (type == 0 && param is >= 1 and <= 6)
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
        else if (type == 1 && Type2DirectPurchaseHelper.IsSupported(param / 1000))
        {
            // 沙城礼包（1188/type2）:展示与购买走充值type1，param=活动号*1000+档位。
            int activityId = param / 1000;
            index = param % 1000;
            if (index <= 0 || !Row(config, "ActivityType2Config", activityId).TryGetProperty(
                    index.ToString(CultureInfo.InvariantCulture), out JsonElement directGift) ||
                directGift.ValueKind != JsonValueKind.Object ||
                !directGift.TryGetProperty("payId", out JsonElement directPay) ||
                directPay.ValueKind != JsonValueKind.Number || directPay.GetInt32() != payId)
                throw new GameplayException("活动直购档位与支付档不匹配。");
            row = Row(config, "RechargeListConfig", payId);
        }
        else if (type == 1 && (Type65Helper.IsSupported(param / 1000) || Type2DailyPurchaseHelper.IsSupported(param / 1000)))
        {
            int activityId = param / 1000;
            index = param % 1000;
            int expected = Type2DailyPurchaseHelper.IsSupported(activityId)
                ? (Row(config, "ActivityType2Config", activityId).TryGetProperty(
                        index.ToString(CultureInfo.InvariantCulture), out JsonElement gift) &&
                    gift.TryGetProperty("payId", out JsonElement directPay) &&
                    directPay.ValueKind == JsonValueKind.Number ? directPay.GetInt32() : 0)
                : Type65Helper.CurrentPayId(role, config, activityId, index);
            if (expected <= 0 || expected != payId)
                throw new GameplayException("活动直购档位与支付档不匹配。");
            row = Row(config, "RechargeListConfig", payId);
        }
        else if (type == 1 && DailyGiftPurchaseHelper.IsSupported(config, param / 1000))
        {
            index = param % 1000;
            if (DailyGiftPurchaseHelper.PayId(config, param / 1000, index) != payId)
                throw new GameplayException("每日必买与支付编号不匹配。");
            row = Row(config, "RechargeListConfig", payId);
        }
        else if (type == 1 && PrivilegeSpecialHelper.IsSupported(param / 1000))
        {
            // 特权专场373（type65 OSATarget65Panel2）：param=373000合集或373002..373005单档，payId取对应配置。
            index = param % 1000;
            if (PrivilegeSpecialHelper.PayId(config, index) != payId)
                throw new GameplayException("特权专场档位与支付编号不匹配。");
            row = Row(config, "RechargeListConfig", payId);
        }
        else if (type == 1 && Type8ReturnHelper.IsSupported(param / 1000))
        {
            // 超倍返利32/1321/1602与福星高照1604（type8）：param=活动号*1000+档位，payId取配置day1行。
            int activityId = param / 1000;
            index = param % 1000;
            if (!Type8ReturnHelper.TryPayId(role, config, activityId, index, out int expected) || expected != payId)
                throw new GameplayException("投资活动档位与支付编号不匹配。");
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
        else if (type == AddUpRechargeType && param > 10000)
        {
            // 客户端showReCharge以1e4*AddUp类型+礼包id作为param；本地开放MiscConfig指定的超值特惠类型与智能辅助礼包(48/118)。
            int addUpType = param / 10000, giftId = param % 10000;
            bool aiAssist = AIAssistHelper.IsAddUpType(addUpType);
            if (aiAssist && giftId != AIAssistHelper.AddUpGiftId)
                throw new GameplayException("智能辅助礼包参数无效。");
            if ((!aiAssist && addUpType != SuperSpecialOfferType(config)) || giftId <= 0 ||
                !Row(config, "AddUpConfig", addUpType).TryGetProperty(
                    giftId.ToString(CultureInfo.InvariantCulture), out row) || Int(row, "payId") != payId)
                throw new GameplayException(aiAssist ? "智能辅助礼包与支付编号不匹配。" : "超值特惠礼包与支付编号不匹配。");
            if (aiAssist)
                AIAssistHelper.ValidatePurchase(config, addUpType, giftId, payId);
            index = giftId;
        }
        else if (type == TenfoldRechargeType && param is >= 1 and <= 8)
        {
            index = param;
            row = Row(config, "TenfoldRechargeConfig", param);
            if (Int(row, "itemId") != payId)
                throw new GameplayException("十倍充值档位与支付编号不匹配。");
        }
        else if (type == TokenRechargeType && param is >= 1 and <= 8)
        {
            index = param;
            row = Row(config, "TokenRechargeConfig", param);
            if (Int(row, "payId") != payId)
                throw new GameplayException("仙玉充值档位与支付编号不匹配。");
        }
        else if (type == ImperiumBattlePassRechargeType)
        {
            if (param != 0)
                throw new GameplayException("高级神威战令购买参数无效。");
            index = 0;
            if (payId != ImperiumBattlePassHelper.AdvancedPayId(config))
                throw new GameplayException("高级神威战令支付编号不匹配。");
            row = Row(config, "RechargeListConfig", payId);
        }
        else if (type == PrivilegeGiftRechargeType)
        {
            // 特权礼包（TeQuanGiftConfig）：客户端 showReCharge(payId, 30) 不传 param，轮次由服务端已购事实确定。
            if (param != 0)
                throw new GameplayException("特权礼包购买参数无效。");
            PrivilegeGiftHelper.GiftRound gift = PrivilegeGiftHelper.ValidatePurchase(role, config, payId);
            index = gift.Round;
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
        if (FlyingSwordCommerceHelper.IsProduct(type, param))
            FlyingSwordCommerceHelper.ValidatePurchase(role, config, product);
        else if (type == 1 && DailyGiftPurchaseHelper.IsSupported(config, param / 1000))
            DailyGiftPurchaseHelper.Validate(role, config, product);
        else if (type == 1 && PrivilegeSpecialHelper.IsSupported(param / 1000))
            PrivilegeSpecialHelper.ValidatePurchase(role, config, param / 1000, product.Index);
        else if (type == 1 && Type65Helper.IsSupported(param / 1000))
            Type65Helper.ValidateDirect(role, config, product.Param, payId);
        else if (type == 1 && Type2DailyPurchaseHelper.IsSupported(param / 1000))
            Type2DailyPurchaseHelper.ValidateDirect(role, config, product);
        else if (type == 1 && Type2DirectPurchaseHelper.IsSupported(product.Param / 1000))
            Type2DirectPurchaseHelper.ValidateDirect(role, config, product);
        else if (type == 1 && Type8ReturnHelper.IsSupported(product.Param / 1000))
            Type8ReturnHelper.ValidatePurchase(role, config, product.Param / 1000, product.Index);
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
        else if (type == AddUpRechargeType)
            ValidateAddUpPurchase(role, config, product);
        else if (type == TenfoldRechargeType && role.Game.Recharge.TenfoldRechargeIds.Contains(product.Index))
            throw new GameplayException("该十倍充值档位已经充值完成。");
        else if (type == ImperiumBattlePassRechargeType)
            ImperiumBattlePassHelper.ValidateAdvancedPurchase(role, config);
        else if (type == PrivilegeGiftRechargeType)
            PrivilegeGiftHelper.ValidatePurchase(role, config, payId);
        return product;
    }

    /// <summary>核对超值特惠礼包的系统开放、未重复购买与前置档位购买事实。</summary>
    /// <param name="role">权威角色或独立候选。</param><param name="config">固定配置。</param>
    /// <param name="product">已解析的超值特惠直购商品。</param>
    private static void ValidateAddUpPurchase(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        int addUpType = product.Param / 10000, giftId = product.Param % 10000;
        // 智能辅助礼包（AddUp类型48普通/118支付宝）：noLimit=1 无重复购买限制，仅核对档位与payId，绑定由Purchase延长。
        if (AIAssistHelper.IsAddUpType(addUpType))
        {
            AIAssistHelper.ValidatePurchase(config, addUpType, giftId, product.PayId);
            return;
        }
        JsonElement basis = Row(config, "AddUpBaseConfig", addUpType);
        int systemId = Int(basis, "sysId");
        if (systemId > 0 && !role.Game.OpenSystems.Contains(systemId))
            throw new GameplayException("超值特惠礼包尚未开放。");
        if (role.Game.Recharge.AddUpBought.TryGetValue(addUpType, out HashSet<int>? bought) && bought.Contains(giftId))
            throw new GameplayException("该特惠礼包已经购买，无需重复购买。");
        JsonElement gift = Row(config, "AddUpConfig", addUpType)
            .GetProperty(giftId.ToString(CultureInfo.InvariantCulture));
        if (!gift.TryGetProperty("preLimit", out JsonElement preLimit))
            return;
        if (preLimit.ValueKind != JsonValueKind.Array)
            throw new GameplayException("超值特惠礼包前置条件配置无效。");
        foreach (JsonElement item in preLimit.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Array || item.GetArrayLength() != 2)
                throw new GameplayException("超值特惠礼包前置条件配置无效。");
            int preType = item[0].GetInt32(), preId = item[1].GetInt32();
            if (!role.Game.Recharge.AddUpBought.TryGetValue(preType, out HashSet<int>? previous) ||
                !previous.Contains(preId))
                throw new GameplayException("请先购买前置特惠礼包。");
        }
    }

    /// <summary>购买超值特惠礼包时在同一候选内交付奖励，并记录购买与交付事实。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="product">已通过抵扣扣款的超值特惠直购商品。</param>
    private static void BuyAddUp(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        ValidateAddUpPurchase(role, config, product);
        int addUpType = product.Param / 10000, giftId = product.Param % 10000;
        if (AIAssistHelper.IsAddUpType(addUpType))
        {
            AIAssistHelper.Purchase(role, config, addUpType, giftId, product.PayId);
            return;
        }
        JsonElement reward = Row(config, "AddUpConfig", addUpType)
            .GetProperty(giftId.ToString(CultureInfo.InvariantCulture)).GetProperty("reward");
        RewardHelper.Apply(role, config, ReadRewards(role, reward));
        if (!role.Game.Recharge.AddUpBought.TryGetValue(addUpType, out HashSet<int>? bought))
            role.Game.Recharge.AddUpBought[addUpType] = bought = [];
        bought.Add(giftId);
        if (!role.Game.Recharge.AddUpClaimed.TryGetValue(addUpType, out HashSet<int>? claimed))
            role.Game.Recharge.AddUpClaimed[addUpType] = claimed = [];
        claimed.Add(giftId);
    }

    /// <summary>十倍充值每档仅一次，按TenfoldRechargeConfig.smallGift完整发货并记录已完成档位。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="product">已确认的十倍充值商品。</param>
    private static void BuyTenfoldRecharge(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        if (role.Game.Recharge.TenfoldRechargeIds.Contains(product.Index))
            throw new GameplayException("该十倍充值档位已经充值完成。");
        JsonElement gift = Row(config, "TenfoldRechargeConfig", product.Index);
        RewardHelper.Apply(role, config, ReadRewards(role, gift.GetProperty("smallGift")));
        role.Game.Recharge.TenfoldRechargeIds.Add(product.Index);
    }

    /// <summary>充值仙玉首购按TokenRechargeAwardConfig发完整首购奖，复购按TokenRechargeConfig.smallGift发货。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="product">已确认的仙玉充值商品。</param>
    private static void BuyTokenRecharge(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        JsonElement row = Row(config, "TokenRechargeConfig", product.Index);
        bool first = role.Game.Recharge.TokenFirstPurchases.Add(product.Index);
        JsonElement rewards = first
            ? FirstRewards(role, config, "TokenRechargeAwardConfig", "TokenRechargeReset", product.PayId)
            : row.GetProperty("smallGift");
        RewardHelper.Apply(role, config, ReadRewards(role, rewards));
    }

    /// <summary>在同一候选内完成内购发货、真充和去重事实，任何异常均由外层丢弃候选。</summary>
    /// <param name="role">账号门内的独立候选。</param><param name="config">固定配置。</param>
    /// <param name="product">检查时建立的商品。</param><param name="itemId">内购模式不使用的兼容参数。</param>
    /// <param name="purchaseKey">本准确会话的一次性购买键。</param><param name="expectedSequence">检查时的已提交序号。</param>
    public static void Buy(RoleInfo role, GameConfig config, RechargePurchaseProduct product, int itemId,
        string purchaseKey, long expectedSequence)
    {
        if (string.IsNullOrEmpty(purchaseKey) || purchaseKey.Length > 200 ||
            expectedSequence < 0 || role.Game.Recharge.PurchaseSequence != expectedSequence ||
            expectedSequence >= BagHelper.MaximumExactInteger)
            throw new GameplayException("购买状态已经变化，请重新确认。");
        RechargePurchaseProduct current = Check(role, config, product.PayId, product.Type, product.Param);
        // 本地内购模式：不校验、不扣除任何抵扣道具，点击档位并确认后直接到账并计入充值额度。
        _ = itemId;
        if (current != product)
            throw new GameplayException("购买商品已变化，请重新确认。");
        if (FlyingSwordCommerceHelper.IsProduct(current.Type, current.Param))
            FlyingSwordCommerceHelper.Buy(role, config, current);
        else if (current.Type == 0)
            BuyNormal(role, config, current);
        else if (current.Type == 1 && DailyGiftPurchaseHelper.IsSupported(config, current.Param / 1000))
            DailyGiftPurchaseHelper.Buy(role, config, current);
        else if (current.Type == 1 && PrivilegeSpecialHelper.IsSupported(current.Param / 1000))
            PrivilegeSpecialHelper.Buy(role, config, current);
        else if (current.Type == 1 && Type65Helper.IsSupported(current.Param / 1000))
            Type65Helper.BuyDirect(role, config, current.Param);
        else if (current.Type == 1 && Type2DailyPurchaseHelper.IsSupported(current.Param / 1000))
            Type2DailyPurchaseHelper.BuyDirect(role, config, current);
        else if (current.Type == 1 && Type2DirectPurchaseHelper.IsSupported(current.Param / 1000))
            Type2DirectPurchaseHelper.BuyDirect(role, config, current);
        else if (current.Type == 1 && Type8ReturnHelper.IsSupported(current.Param / 1000))
            Type8ReturnHelper.Buy(role, config, current.Param / 1000, current.Index);
        else if (current.Type == 1)
            MaterialGiftPurchaseHelper.Buy(role, config, current.Index, current.PayId);
        else if (current.Type == 27)
            BuyGold(role, config, current);
        else if (current.Type == 24)
            FiveElementsGiftHelper.BuyRecharge(role, config, current);
        else if (current.Type == AddUpRechargeType)
            BuyAddUp(role, config, current);
        else if (current.Type == TenfoldRechargeType)
            BuyTenfoldRecharge(role, config, current);
        else if (current.Type == TokenRechargeType)
            BuyTokenRecharge(role, config, current);
        else if (current.Type == ImperiumBattlePassRechargeType)
            ImperiumBattlePassHelper.PurchaseAdvanced(role, config);
        else if (current.Type == PrivilegeGiftRechargeType)
            PrivilegeGiftHelper.Purchase(role, config, current.PayId);
        else
        {
            // reward/reward2是阶梯奖励总览；这里只开通购买事实，实际奖励仍由原80/186逐阶领取。
            role.Game.Claims.Add($"mainland:investment-bought:{current.Index}");
        }
        // 所有直购与充值统一按实付元数计入游戏真充额度（含黄金复购、十倍与仙玉充值）。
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

    /// <summary>黄金首购发完整首购奖，复购仅发等额黄金；两者均由外层统一计入充值额度。</summary>
    /// <param name="role">独立候选。</param><param name="config">配置。</param><param name="product">黄金充值商品。</param>
    private static void BuyGold(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        bool first = role.Game.Recharge.GoldFirstPurchases.Add(product.Index);
        RewardInfo[] rewards = first
            ? ReadRewards(role, FirstRewards(role, config, "GoldRechargeAwardConfig", "goldRechargeReset", product.PayId))
            : [new RewardInfo(1, 270085, product.Rmb)];
        RewardHelper.Apply(role, config, rewards);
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
