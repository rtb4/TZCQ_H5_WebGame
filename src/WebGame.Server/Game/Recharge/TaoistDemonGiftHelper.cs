using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 天师伏妖道符礼包：客户端 SubdueDemonsBuyItem2 读取 MiscConfig.tianshifuyao1(56)，
/// 从 AddUpConfig[56][1/2] 取 payId/reward 后走 addUpRecharge(type12, param=56*10000+档)。
/// 328 档（payId=311）在 RechargePullConf 的 type12 下没有 560001 条目，导致"无法购买"；
/// 648 档（payId=312）虽然有条目但 Grant 只发元宝，读 AddUpConfig 才能拿到真实道符奖励。
/// </summary>
internal static class TaoistDemonGiftHelper
{
    /// <summary>AddUpConfig 中天师伏妖道符礼包的业务类型。</summary>
    public const int GiftType = 56;

    /// <summary>328 元档的支付编号。</summary>
    private const int PayId328 = 311;

    /// <summary>648 元档的支付编号。</summary>
    private const int PayId648 = 312;

    /// <summary>识别 addUpRecharge 中的天师伏妖道符礼包：type12、param=560001/560002。</summary>
    /// <param name="type">客户端充值类型。</param><param name="param">客户端业务参数。</param>
    /// <returns>属于本礼包时为true。</returns>
    public static bool IsProduct(int type, int param) =>
        type == 12 && param / 10000 == GiftType && param % 10000 is 1 or 2;

    /// <summary>读取准确档位配置，核对 payId 与类型，缺少时拒绝。</summary>
    /// <param name="config">固定配置。</param><param name="payId">支付编号。</param>
    /// <param name="index">档位1或2。</param><returns>AddUpConfig[56][index]节点。</returns>
    private static JsonElement Row(GameConfig config, int payId, int index)
    {
        if (!config.TryEntry("AddUpConfig", GiftType, out JsonElement gifts) ||
            !gifts.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object ||
            RechargePurchaseHelper.Int(row, "type") != GiftType ||
            RechargePurchaseHelper.Int(row, "payId") != payId)
            throw new GameplayException("天师伏妖道符礼包档位不存在。");
        return row;
    }

    /// <summary>按参数还原支付编号：档1为311、档2为312。</summary>
    /// <param name="param">客户端业务参数。</param><returns>支付编号。</returns>
    public static int PayId(int param) => param % 10000 == 1 ? PayId328 : PayId648;

    /// <summary>购买资格校验：档位配置与 payId 必须自洽，不消耗道具。</summary>
    /// <param name="config">固定配置。</param><param name="product">已解析商品。</param>
    public static void Validate(GameConfig config, RechargePurchaseProduct product)
    {
        if (!IsProduct(product.Type, product.Param))
            throw new GameplayException("该道符礼包尚未开放。");
        Row(config, product.PayId, product.Index);
    }

    /// <summary>在同一候选内按 AddUpConfig.reward 发放真实道符奖励。</summary>
    /// <param name="role">事务候选角色。</param><param name="config">固定配置。</param>
    /// <param name="product">已解析商品。</param>
    public static void Grant(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        JsonElement row = Row(config, product.PayId, product.Index);
        if (!row.TryGetProperty("reward", out JsonElement reward) ||
            reward.ValueKind != JsonValueKind.Array || reward.GetArrayLength() == 0)
            throw new InvalidDataException("天师伏妖道符礼包缺少奖励配置。");
        RewardInfo[] rewards = RechargePurchaseHelper.ReadRewards(role, reward);
        if (rewards.Length == 0)
            throw new InvalidDataException("天师伏妖道符礼包奖励为空。");
        RewardHelper.Apply(role, config, rewards);
    }
}
