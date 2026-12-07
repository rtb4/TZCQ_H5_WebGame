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
        if (payId <= 0 || param <= 0 || role.PersonalOpenDay <= 0)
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
        else if (type == 1 && DailyGiftPurchaseHelper.IsSupported(param / 1000))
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
        else if (type == 1 && DailyGiftPurchaseHelper.IsSupported(param / 1000))
            DailyGiftPurchaseHelper.Validate(role, config, product);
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
        if (FlyingSwordCommerceHelper.IsProduct(current.Type, current.Param))
            FlyingSwordCommerceHelper.Buy(role, config, current);
        else if (current.Type == 0)
            BuyNormal(role, config, current);
        else if (current.Type == 1 && DailyGiftPurchaseHelper.IsSupported(current.Param / 1000))
            DailyGiftPurchaseHelper.Buy(role, config, current);
        else if (current.Type == 1)
            MaterialGiftPurchaseHelper.Buy(role, config, current.Index, current.PayId);
        else if (current.Type == 27)
            addReal = BuyGold(role, config, current);
        else if (current.Type == 24)
            FiveElementsGiftHelper.BuyRecharge(role, config, current);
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
