using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 限购商店里“只有 payId、没有 costInfo”的人民币直购档，统一按 LimitStoreConfig 的 goods 真实发货。
/// </summary>
/// <remarks>
/// 客户端这些面板点购买时调用 Recharge.showReCharge(payId, RechargeType, 1000*商店号+档位)：
/// 九重天劫「渡劫秘典」③④⑤是商店 37 的第 3~5 档，飞升「符文礼包③」是商店 42 的第 3 档
/// （payId361、每日限购 200、goods=至尊符文随机/天衍造化丹×3/仙玉×588/680元充值卡）。
/// 这类档在 RechargePullConf 里也只登记了名称，若不在这里按商店 goods 发货，
/// 就会落到通用直购兜底只发 RechargeListConfig.yb（68元=68000元宝），
/// 表现为“购买后只发元宝、礼包里的道具一件没到”。
/// 限购与已购次数完全交给 ShopHelper，与同商店用灵符/道具购买的档共用同一套周期额度。
/// </remarks>
internal static class ThunderCalamityGiftHelper
{
    /// <summary>客户端 RechargeType.ThunderCalamity；旧客户端曾发 29，一并兼容。</summary>
    internal const int RechargeType = 62;

    /// <summary>兼容历史占用 29 的旧客户端（渡劫秘典、符文礼包都走 29）。</summary>
    internal const int LegacyRechargeType = 29;

    /// <summary>
    /// 识别 payId 直购档；param=1000*商店号+档位，且该档必须有 payId、无 costInfo。
    /// </summary>
    /// <remarks>
    /// 庆典商店 41 的档位同时有 payId 与 costInfo（庆典币 500009 兑换），
    /// 属于商店内道具兑换而非人民币直购，这里必须排除，否则会被抢走改发 goods。
    /// </remarks>
    /// <param name="config">固定客户端配置。</param><param name="type">充值类型。</param><param name="param">业务参数。</param>
    /// <returns>属于本业务。</returns>
    internal static bool IsProduct(GameConfig config, int type, int param) =>
        (type == RechargeType || type == LegacyRechargeType) &&
        param / 1000 > 0 && param % 1000 > 0 &&
        TryRow(config, param, out JsonElement row) && Number(row, "payId", 0) > 0 && !HasCost(row);

    /// <summary>读取 param 对应的限购商店档位。</summary>
    /// <param name="config">固定客户端配置。</param><param name="param">业务参数。</param><param name="row">商店档位行。</param>
    /// <returns>档位存在时为真。</returns>
    private static bool TryRow(GameConfig config, int param, out JsonElement row)
    {
        row = ShopHelper.Find(config, param / 1000, param % 1000);
        return row.ValueKind == JsonValueKind.Object;
    }

    /// <summary>判断档位是否带商店成本（带成本的档走道具兑换，不属于本直购）。</summary>
    /// <param name="row">商店档位行。</param><returns>带非空 costInfo 时为真。</returns>
    private static bool HasCost(JsonElement row) =>
        row.TryGetProperty("costInfo", out JsonElement cost) &&
        cost.ValueKind == JsonValueKind.Array && cost.GetArrayLength() > 0;

    /// <summary>核对支付编号与商店档位一致。</summary>
    /// <param name="config">固定客户端配置。</param><param name="payId">支付编号。</param><param name="param">业务参数。</param>
    /// <returns>商品行。</returns>
    internal static JsonElement Resolve(GameConfig config, int payId, int param)
    {
        if (!TryRow(config, param, out JsonElement row))
            throw new GameplayException("该直购礼包档位不存在。");
        if (Number(row, "payId", 0) != payId)
            throw new GameplayException("礼包档位与支付编号不匹配。");
        return row;
    }

    /// <summary>核对本周期剩余额度。</summary>
    /// <param name="role">权威角色或独立候选。</param><param name="config">固定客户端配置。</param>
    /// <param name="product">已检查的商品。</param>
    internal static void Validate(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        JsonElement row = Resolve(config, product.PayId, product.Param);
        JsonElement limit = row.TryGetProperty("limitInfo", out JsonElement info) ? info : default;
        int limitType = Number(limit, "type", 0), max = Number(limit, "count", 0);
        if (limitType != 0 && max > 0 && ShopHelper.Bought(role, config, row) >= max)
            throw new GameplayException("该档礼包本周期已售完。");
    }

    /// <summary>
    /// 按 LimitStoreConfig 档位的 goods 真实发货，并记入商店限购次数。
    /// 这些档只有 payId 没有 costInfo，不能走 ShopHelper.Buy（会抛“商店成本或商品配置缺失”），
    /// 价格已由 RechargePurchaseHelper 按黄金 1:1 抵扣，这里只发奖与记次数。
    /// </summary>
    /// <param name="role">事务内的角色候选。</param><param name="config">固定客户端配置。</param>
    /// <param name="product">已检查的商品。</param>
    internal static void Buy(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        JsonElement row = Resolve(config, product.PayId, product.Param);
        if (!row.TryGetProperty("goods", out JsonElement goods) || goods.ValueKind != JsonValueKind.Array)
            throw new GameplayException("该直购礼包奖励配置缺失。");
        RewardHelper.Apply(role, config, RewardHelper.Read(goods));
        ShopHelper.Record(role, config, row, 1);
    }

    /// <summary>读取对象字段中的整数。</summary>
    /// <param name="entry">配置对象。</param><param name="field">字段名。</param><param name="fallback">缺失默认值。</param>
    /// <returns>整数配置值。</returns>
    private static int Number(JsonElement entry, string field, int fallback) =>
        entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(field, out JsonElement value) &&
        value.TryInt32(out int number) ? number : fallback;
}
