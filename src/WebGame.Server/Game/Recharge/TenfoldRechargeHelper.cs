using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 十倍充值（客户端 TenfoldRechargeCC / TenfoldRechargePanel，RechargeType.tenFoldRecharge = 21）。
/// 面板八档一次性购买：档位配置 TenfoldRechargeConfig[id] 里 itemId 是 RechargeListConfig 的支付行，
/// smallGift 是真实奖励；购买态由 S27/79 的单个 int 位图（tenfoldAward）下发，客户端按位隐藏已购档。
/// 之前服务端既没有 21 号类型也没有 27/79，点购买直接落进“该直购业务尚未开放”，整页八档全部点不动。
/// </summary>
internal static class TenfoldRechargeHelper
{
    /// <summary>十倍充值的固定客户端充值类型。</summary>
    internal const int RechargeType = 21;

    /// <summary>十倍充值档位数，与 TenfoldRechargeConfig 的 1~8 一致。</summary>
    private const int TierCount = 8;

    /// <summary>应在 S27/79 下发的购买位图。</summary>
    internal const int AwardMessage = 79;

    /// <summary>购买位图的计数器键（int 位图，位号即档位 id）。</summary>
    internal const string AwardKey = "recharge:tenfold-award";

    /// <summary>面板文案“N元充值”相对单倍元宝的倍数，也是真充计入的倍数。</summary>
    private const int DeclaredFactor = 10;

    /// <summary>判断是否属于十倍充值的八档直购。</summary>
    /// <param name="type">客户端充值类型。</param><param name="param">客户端业务参数（档位 id）。</param>
    /// <returns>是十倍充值档时为 true。</returns>
    internal static bool IsProduct(int type, int param) => type == RechargeType && param is >= 1 and <= TierCount;

    /// <summary>读取档位配置行。</summary>
    /// <param name="config">固定配置。</param><param name="index">档位 id。</param>
    /// <returns>TenfoldRechargeConfig 的该档。</returns>
    internal static JsonElement Row(GameConfig config, int index) =>
        RechargePurchaseHelper.Row(config, "TenfoldRechargeConfig", index);

    /// <summary>读取已购位图，脏值按 0 处理。</summary>
    /// <param name="role">权威角色或独立候选。</param>
    /// <returns>S27/79 应下发的位图。</returns>
    internal static int AwardMark(RoleInfo role) => Math.Max(0, role.Game.Counters.GetValueOrDefault(AwardKey));

    /// <summary>解析档位并把支付行核对到准确 payId。</summary>
    /// <param name="config">固定配置。</param><param name="index">档位 id。</param><param name="payId">客户端支付编号。</param>
    /// <returns>该档配置行。</returns>
    internal static JsonElement Resolve(GameConfig config, int index, int payId)
    {
        JsonElement row = Row(config, index);
        if (row.GetProperty("itemId").GetInt32() != payId)
            throw new GameplayException("十倍充值档位与支付编号不匹配。");
        return row;
    }

    /// <summary>校验该档仍可购买（一次性）。</summary>
    /// <param name="role">权威角色或独立候选。</param><param name="config">固定配置。</param>
    /// <param name="index">档位 id。</param><param name="payId">客户端支付编号。</param>
    internal static void Validate(RoleInfo role, GameConfig config, int index, int payId)
    {
        Resolve(config, index, payId);
        if ((AwardMark(role) & (1 << index)) != 0)
            throw new GameplayException("该十倍充值档位已经购买。");
    }

    /// <summary>在同一候选内发真实奖励、记真充并写购买位。</summary>
    /// <param name="role">账号门内的独立候选。</param><param name="config">固定配置。</param>
    /// <param name="product">已核对的商品。</param>
    internal static void Buy(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        JsonElement row = Resolve(config, product.Index, product.PayId);
        RewardInfo[] rewards = RechargePurchaseHelper.ReadRewards(role, row.GetProperty("smallGift"));
        RewardHelper.Apply(role, config, rewards);
        // 面板显示的“N元充值”是单倍元宝 yb 的十倍；真充与每日累充都按这倍口径记，面板才不会只涨实付金额。
        long declared = checked(RechargePurchaseHelper.Row(config, "RechargeListConfig", product.PayId)
            .GetProperty("yb").GetInt64() * DeclaredFactor);
        RechargeHelper.AddDeclaredReal(role, config, declared, product.Rmb);
        role.Game.Counters[AwardKey] = AwardMark(role) | (1 << product.Index);
    }
}
