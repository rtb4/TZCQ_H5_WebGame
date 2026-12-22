using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 充值抽奖礼包（客户端 RechargePullConf 的直购档，如「龙宫秘宝超值礼包5/6」）。
/// 这类礼包只声明 payId、params 与名称，明细道具不在任何客户端配置里，
/// 因此本服按「只发元宝」承载：购买成功后按 RechargeListConfig.yb 发放通宝（货币1）。
/// </summary>
/// <remarks>
/// 客户端点击购买走 c2sRechargePurchase：type=1、param=RechargePullConf 的 params 键
/// （龙宫秘宝礼包5 = 49005，礼包6 = 49006，另一期 = 1314005）。
/// 此前 Resolve 的 type=1 只认材料礼包、开服特惠与每日必买，
/// 这一档直接落到「该直购业务尚未开放」，表现为礼包点不动。
/// </remarks>
internal static class RechargePullGiftHelper
{
    /// <summary>通宝货币编号，与角色工具的「发放元宝」同口径。</summary>
    internal const int YuanbaoCurrency = 1;

    /// <summary>按支付编号、类型与参数精确确认是 RechargePullConf 的直购档。</summary>
    /// <remarks>
    /// 除 type=1 的龙宫/庆典/伏妖道符外，RechargePullConf 还承载 type=12 神光之躯/弑神之力/
    /// 伏魔鼎直升、type=20 终身无忧卡、type=26 鬼域伏魔鼎直购，这些档的 params 键为0。
    /// 旧实现固定 type=1 且拒绝 param<=0，导致上述礼包全部落到「购买参数无效或商品尚未开放」。
    /// 现按 payId/type/param 三元组直接查配置中对应分组，param=0 也是合法 params 键。
    /// </remarks>
    /// <param name="config">固定客户端配置。</param><param name="payId">支付编号。</param>
    /// <param name="type">充值类型，取配置对应分组号。</param><param name="param">业务参数即 params 键。</param>
    /// <returns>命中且 type/payId 自洽时为真。</returns>
    internal static bool TryMatch(GameConfig config, int payId, int type, int param)
    {
        if (payId <= 0 || type <= 0 || param < 0)
            return false;
        if (!config.TryEntry("RechargePullConf", payId, out JsonElement byPay))
            return false;
        if (!byPay.TryGetProperty(type.ToString(CultureInfo.InvariantCulture), out JsonElement group) ||
            group.ValueKind != JsonValueKind.Object)
            return false;
        if (!group.TryGetProperty(param.ToString(CultureInfo.InvariantCulture), out JsonElement entry))
            return false;
        return CombatEffectHelper.Number(entry, "type") == type &&
            CombatEffectHelper.Number(entry, "payId") == payId;
    }

    /// <summary>判断 type/param 是否命中 RechargePullConf 的直购档，不校验支付编号。</summary>
    /// <param name="config">固定客户端配置。</param><param name="type">充值类型。</param><param name="param">业务参数。</param>
    /// <returns>存在对应直购档时为真。</returns>
    internal static bool IsProduct(GameConfig config, int type, int param)
    {
        if (type <= 0 || param < 0)
            return false;
        string group = type.ToString(CultureInfo.InvariantCulture);
        string key = param.ToString(CultureInfo.InvariantCulture);
        foreach (JsonProperty pay in config.Table("RechargePullConf").EnumerateObject())
            if (pay.Value.ValueKind == JsonValueKind.Object &&
                pay.Value.TryGetProperty(group, out JsonElement tiers) &&
                tiers.ValueKind == JsonValueKind.Object && tiers.TryGetProperty(key, out _))
                return true;
        return false;
    }

    /// <summary>直购档的购买资格校验：价格与档位配置必须可结算，不再套用材料礼包规则。</summary>
    /// <param name="config">固定客户端配置。</param><param name="product">已解析商品。</param>
    internal static void ValidatePurchase(GameConfig config, RechargePurchaseProduct product)
    {
        if (!IsProduct(config, product.Type, product.Param))
            throw new GameplayException("该直购礼包尚未开放。");
        if (!config.TryEntry("RechargeListConfig", product.PayId, out JsonElement price) ||
            CombatEffectHelper.Number(price, "yb") <= 0)
            throw new GameplayException("礼包支付档或元宝配置无效。");
    }

    /// <summary>
    /// 终身卡（1终身无忧363/2征服异界386）的购买奖励取 LifetimeCardBaseConfig.buyReward，
    /// 而不是只发通宝；payId 直接从配置读取，避免只认第一张卡导致征服异界188档只发元宝。
    /// </summary>
    private static bool IsLifetimeCardPayId(GameConfig config, int payId)
    {
        foreach (JsonProperty property in config.Table("LifetimeCardBaseConfig").EnumerateObject())
            if (property.Value.ValueKind == JsonValueKind.Object &&
                CombatEffectHelper.Number(property.Value, "payId") == payId)
                return true;
        return false;
    }

    /// <summary>
    /// 鬼域伏魔鼎直购的支付编号；购买奖励取 DevourExpBaseConfig.showAward 与 itemId。
    /// </summary>
    private const int GhostCauldronPayId = 323;

    /// <summary>直购档按原活动档位发实体奖励，并保留配置金额对应的通宝。</summary>
    /// <param name="role">事务候选角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="payId">支付编号。</param><param name="param">业务参数，形如1000*活动号+档位。</param>
    /// <param name="type">充值分组；伏魔鼎直购只有type26/param0，龙宫第6档虽然payId同为323但不能发伏魔鼎。</param>
    internal static void Grant(RoleInfo role, GameConfig config, int payId, int param, int type)
    {
        if (!config.TryEntry("RechargeListConfig", payId, out JsonElement price))
            throw new GameplayException("礼包支付档不存在。");
        long yb = CombatEffectHelper.Number(price, "yb");
        if (yb <= 0 || yb > int.MaxValue)
            throw new GameplayException("礼包元宝配置无效。");
        RewardHelper.Apply(role, config, [new RewardInfo(0, YuanbaoCurrency, (int)yb)]);
        // 参数可还原到 ActivityType2Config 的真实档位时，按原档位rewards发货；
        // 龙宫秘宝礼包5/6（49005/49006/1314005）的龙鳞罗盘360000就来自这里，
        // 只发元宝会让"龙宫秘宝"活动永远拿不到罗盘，表现为活动可买但没有产物。
        if (TryTierRewards(config, param, out RewardInfo[] rewards))
            RewardHelper.Apply(role, config, rewards);
        // 沉默庆典2403/2424的payId档奖励同样来自ActivityType2Config，但活动面板的
        // 终身/每日购买数必须单独回写，否则直购成功后按钮状态仍显示未购买。
        CelebrationGiftHelper.MarkRechargePurchase(role, config, param, payId);
        // 火龙任务礼包82第1档(82001)同样按ActivityType2Config发货，购买事实要回写，
        // 否则活动面板与81第16档「买3档火龙任务礼包」永远读不到这一档。
        FireDragonPackHelper.MarkRechargePurchase(role, config, param, payId);
        // 龙墟配套礼包1652必买特惠/1656龙墟直购：rewards 已由上面的 TryTierRewards 发放，
        // 这里补发配置在 upRewards 的秘龙诏令360111并回写购买数（1656买满八档后自动清零重来）。
        TreasureShopHelper.MarkRechargePurchase(role, config, param, payId);
        // 试炼令礼包1501黄金献礼/2416冥界献礼：rewards 已由 TryTierRewards 发放，这里回写购买数。
        TrialTokenGiftHelper.MarkRechargePurchase(role, config, param, payId);
        // 终身卡（type20/param0）：1终身无忧payId363、2征服异界payId386，实体奖励在
        // LifetimeCardBaseConfig.buyReward；购买只发元宝会让玩家拿不到卡与每日特权。
        if (IsLifetimeCardPayId(config, payId) && TryLifetimeCardRewards(config, payId, out RewardInfo[] cardRewards))
        {
            RewardHelper.Apply(role, config, cardRewards);
            // 记录终身卡购买事实：S27/73 的 lifeIsBuy/otherWorldIsBuy 与终身任务领奖资格都读它。
            LifeCardHelper.MarkBought(role, config, payId);
        }
        // 鬼域伏魔鼎直购仅type26/param0：龙宫好礼第6档payId同为323但type1/param49006，
        // 若只按payId判断会把龙宫「传说秘宝礼包」也误发伏魔鼎。
        if (payId == GhostCauldronPayId && type == 26 && param == 0 &&
            TryGhostCauldronRewards(config, out RewardInfo[] cauldronRewards))
            RewardHelper.Apply(role, config, cauldronRewards);
        // 亿倍返利(type22/param0/payId1009)：原生 BillionRebatePanel 走
        // Recharge.ins().showReCharge(billionsPayId, RechargeType.billionRecharge=22)，
        // 真实奖励在 ChongZhiBaseConfig.billionsPackRewards（382039/1260037/10081等）。
        // 上一批误按 type12/param590001 接到 AddUp59，但客户端实际走 type22，
        // 因此这里补 type22 分支；只发元宝会让开服亿倍返利活动永远拿不到打包产物。
        if (payId == BillionRebatePayId && type == 22 && TryBillionRebateRewards(config, out RewardInfo[] billionRewards))
            RewardHelper.Apply(role, config, billionRewards);
        // 截图近似配置：这批直购礼包的明细道具不在任何本地配置里（RechargeListConfig只有金额、
        // RechargePullConf无rewards、param前缀在ActivityType2Config不存在），原服由支付回调发道具。
        // 本地服按用户提供的奖励预览截图近似补发明细道具；数值图标（38888/48888等）是元宝数额，
        // 已由上方的 yb 发放，不重复。映射表见 ScreenshotGiftRewards，可按需调整道具ID与数量。
        if (TryScreenshotGiftRewards(payId, type, param, out RewardInfo[] screenshotRewards))
            RewardHelper.Apply(role, config, screenshotRewards);
    }

    /// <summary>
    /// 按用户提供的奖励预览截图，对明细不在本地配置里的直购礼包近似补发实体道具。
    /// 键为 (payId, type, param) 三元组；值为截图可辨认的成长/功能道具（Type=1）。
    /// 说明：截图图标上的 38888/48888/8880元/6480元 等数字是元宝或充值额度的数值展示，
    /// 元宝已由 Grant 顶部的 yb 按 RechargeListConfig 发放，这里不重复发货币；
    /// 只补发有明确道具形态的物品（羽毛、神羽、渡劫符、军神令、神装箱等）。
    /// 道具ID与数量是按截图近似选取，可在 ScreenshotGiftRewards 直接调整。
    /// </summary>
    private static readonly Dictionary<(int PayId, int Type, int Param), RewardInfo[]> ScreenshotGiftRewards = new()
    {
        // 渡劫秘典③ 198元（payId1015/type29/param37003）：截图=宝石×10 + 两张数值卡。
        [(1015, 29, 37003)] = [new(1, 320001, 10)],                       // 渡劫破妄符×10
        // 渡劫秘典④ 328元（payId1016/type29/param37004）：截图=宝箱 + 两张数值卡。
        [(1016, 29, 37004)] = [new(1, 270297, 1)],                        // 渡劫飞升卡×1
        // 渡劫秘典⑤ 648元（payId1017/type29/param37005）：截图=蓝珠×20 + 天罡神装 + 8880元。
        [(1017, 29, 37005)] = [new(1, 381553, 20), new(1, 270383, 1)],    // 九天神羽×20 + 8880元充值卡×1
        // 军神赞助 328元（payId376/type36/param6）：截图=攻击/切割/爆率/威望四项特权图标。
        [(376, 36, 6)] = [new(1, 380169, 1), new(1, 270270, 1)],          // 军神之魂×1 + 军神威压×1
    };

    /// <summary>按支付三元组查截图近似配置的实体奖励。</summary>
    /// <param name="payId">支付编号。</param><param name="type">充值类型。</param>
    /// <param name="param">业务参数。</param><param name="rewards">该档补发的实体道具。</param>
    /// <returns>命中且配置非空时为真。</returns>
    private static bool TryScreenshotGiftRewards(int payId, int type, int param, out RewardInfo[] rewards)
    {
        if (ScreenshotGiftRewards.TryGetValue((payId, type, param), out RewardInfo[]? configured) &&
            configured.Length > 0)
        {
            rewards = configured;
            return true;
        }
        rewards = [];
        return false;
    }

    /// <summary>亿倍返利直购的支付编号，与 ChongZhiBaseConfig.billionsPayId 一致。</summary>
    private const int BillionRebatePayId = 1009;

    /// <summary>读取亿倍返利打包奖励：ChongZhiBaseConfig.billionsPackRewards。</summary>
    private static bool TryBillionRebateRewards(GameConfig config, out RewardInfo[] rewards)
    {
        rewards = [];
        JsonElement basis = config.Table("ChongZhiBaseConfig");
        if (basis.TryGetProperty("billionsPayId", out JsonElement pay) && pay.GetInt32() != BillionRebatePayId)
            return false;
        if (!basis.TryGetProperty("billionsPackRewards", out JsonElement items) ||
            items.ValueKind != JsonValueKind.Array)
            return false;
        rewards = RewardHelper.Read(items);
        return rewards.Length > 0;
    }

    /// <summary>按支付编号匹配终身无忧卡档位的 buReward/buyReward。</summary>
    /// <param name="config">固定配置。</param><param name="payId">支付编号。</param>
    /// <param name="rewards">该卡实体购买奖励。</param>
    /// <returns>配置存在且有奖励时为真。</returns>
    private static bool TryLifetimeCardRewards(GameConfig config, int payId, out RewardInfo[] rewards)
    {
        rewards = [];
        // LifetimeCardBaseConfig 以 cardType 为键（1/2），实际支付编号在每行的 payId 字段。
        foreach (JsonProperty property in config.Table("LifetimeCardBaseConfig").EnumerateObject())
            if (property.Value.ValueKind == JsonValueKind.Object &&
                CombatEffectHelper.Number(property.Value, "payId") == payId &&
                property.Value.TryGetProperty("buyReward", out JsonElement items) &&
                items.ValueKind == JsonValueKind.Array)
            {
                rewards = RewardHelper.Read(items);
                return rewards.Length > 0;
            }
        return false;
    }

    /// <summary>读取鬼域伏魔鼎直购的实体奖励：配套奖励来自 showAward，本体来自 itemId。</summary>
    /// <param name="config">固定配置。</param><param name="rewards">伏魔鼎本体及其配套道具。</param>
    /// <returns>配置存在且有奖励时为真。</returns>
    private static bool TryGhostCauldronRewards(GameConfig config, out RewardInfo[] rewards)
    {
        rewards = [];
        JsonElement misc = config.Table("DevourExpBaseConfig");
        if (!misc.TryGetProperty("showAward", out JsonElement items) ||
            items.ValueKind != JsonValueKind.Array)
            return false;
        List<RewardInfo> list = [.. RewardHelper.Read(items)];
        // showAward只列出吞噬加成卡、无限储存卡等配套物，不含作为功能本体的伏魔鼎；
        // 漏发itemId会让98元直购拿到全部附加道具却始终没有伏魔鼎，无法开启吞噬。
        int cauldron = (int)CombatEffectHelper.Number(misc, "itemId");
        if (cauldron > 0 && !list.Any(reward => reward.Type == 1 && reward.Id == cauldron))
            list.Add(new RewardInfo(1, cauldron, 1));
        rewards = [.. list];
        return rewards.Length > 0;
    }

    /// <summary>把1000*活动号+档位还原为type2活动档位奖励。</summary>
    /// <param name="config">固定客户端配置。</param><param name="param">业务参数。</param>
    /// <param name="rewards">该档位真实奖励。</param>
    /// <returns>参数命中存在的type2活动档时为真。</returns>
    internal static bool TryTierRewards(GameConfig config, int param, out RewardInfo[] rewards)
    {
        rewards = [];
        if (param < 1000)
            return false;
        int activity = param / 1000, index = param % 1000;
        if (index <= 0 ||
            !config.TryEntry("ActivityType2Config", activity, out JsonElement tiers) ||
            tiers.ValueKind != JsonValueKind.Object ||
            !tiers.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object ||
            !row.TryGetProperty("rewards", out JsonElement rows) ||
            rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() == 0)
            return false;
        rewards = RewardHelper.Read(rows);
        return rewards.Length > 0;
    }
}
