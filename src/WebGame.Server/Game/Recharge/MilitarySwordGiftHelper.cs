using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 「军神宝剑礼包」直购（RechargePullConf 的 type12/params=740001，payId 311）。
/// 客户端支付面板走通用充值直购，而 740001 在通用表里没有对应活动档位，
/// 旧流程只按 RechargeListConfig.yb 发通宝，表现为“买完只加元宝、没有军神宝剑”。
/// 真实奖励登记在 AddUpConfig[74][1]（军神赞助 InfinitePrestigeWin1 的奖励行，
/// 含兵器谱 214408、军神之魂 270374 等），这里按同一行发货。
/// </summary>
internal static class MilitarySwordGiftHelper
{
    /// <summary>客户端充值类型（RechargePullConf 分组号）。</summary>
    internal const int RechargeType = 12;

    /// <summary>客户端业务参数，即 RechargePullConf 里该礼包的 params 键。</summary>
    internal const int ProductParam = 740001;

    /// <summary>AddUpConfig 分组号（MilitaryBaseConfig.addUpType 的 type=74）。</summary>
    private const int Group = 74;

    /// <summary>该分组内的档位。</summary>
    private const int Index = 1;

    /// <summary>判断是否为本礼包商品。</summary>
    /// <param name="type">充值类型。</param><param name="param">业务参数。</param>
    /// <returns>命中时为true。</returns>
    internal static bool IsProduct(int type, int param) => type == RechargeType && param == ProductParam;

    /// <summary>读取该礼包的真实奖励行。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>AddUpConfig[74][1] 原始配置行。</returns>
    internal static JsonElement Row(GameConfig config)
    {
        if (!config.TryEntry("AddUpConfig", Group,
                out JsonElement group) || group.ValueKind != JsonValueKind.Object ||
            !group.TryGetProperty(Index.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object ||
            !row.TryGetProperty("reward", out JsonElement reward) || reward.ValueKind != JsonValueKind.Array)
            throw new GameplayException("军神宝剑礼包配置缺失。");
        return row;
    }

    /// <summary>核对支付编号与礼包配置自洽，不改动任何事实。</summary>
    /// <param name="config">固定配置。</param><param name="payId">支付编号。</param>
    internal static void Validate(GameConfig config, int payId)
    {
        JsonElement row = Row(config);
        if (!row.TryGetProperty("payId", out JsonElement configured) ||
            configured.ValueKind != JsonValueKind.Number || configured.GetInt32() != payId)
            throw new GameplayException("军神宝剑礼包与支付编号不匹配。");
    }

    /// <summary>按 AddUpConfig[74][1] 发放真实奖励。</summary>
    /// <param name="role">事务候选角色。</param><param name="config">固定配置。</param>
    internal static void Grant(RoleInfo role, GameConfig config)
    {
        JsonElement row = Row(config);
        RewardHelper.Apply(role, config,
            RechargePurchaseHelper.ReadRewards(role, row.GetProperty("reward")));
    }
}
