using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 不灭之炎礼包：客户端 DevilBodyGiftWin 读取 MiscConfig.devilBodyGiftType(94)，
/// 从 AddUpConfig[94][1] 取 payId 后走 addUpRecharge(type12, param=94*10000+1) 购买。
/// 服务端此前未接通 type94，RechargeRewardSys.dataMap 没有该礼包状态，
/// 窗口打开即取不到数据、购买检查也被拒绝，表现为“不灭之炎无法购买”。
/// </summary>
internal static class DevilBodyGiftHelper
{
    /// <summary>烈焰魔躯礼包在 AddUpConfig 中的业务类型。</summary>
    public const int GiftType = 94;

    /// <summary>该礼包只有一档，客户端固定 id=1。</summary>
    public const int Index = 1;

    private const string Key = "addup-devil:94:1";

    /// <summary>识别 addUpRecharge 中的不灭之炎商品：type12、param=940001。</summary>
    /// <param name="type">客户端充值类型。</param><param name="param">客户端业务参数。</param>
    /// <returns>属于本礼包时为true。</returns>
    public static bool IsProduct(int type, int param) =>
        type == 12 && param / 10000 == GiftType && param % 10000 == Index;

    /// <summary>读取准确档位配置，缺少档位或类型不符时拒绝。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>AddUpConfig[94][1]节点。</returns>
    private static JsonElement Row(GameConfig config)
    {
        JsonElement group = config.Table("AddUpConfig");
        if (!group.TryGetProperty(GiftType.ToString(CultureInfo.InvariantCulture), out JsonElement gifts) ||
            !gifts.TryGetProperty(Index.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            RechargePurchaseHelper.Int(row, "type") != GiftType)
            throw new GameplayException("不灭之炎礼包档位不存在。");
        return row;
    }

    /// <summary>购买前核对重复购买与属性门槛，不修改角色。</summary>
    /// <param name="role">权威角色或独立候选。</param><param name="config">固定配置。</param>
    public static void Validate(RoleInfo role, GameConfig config)
    {
        if (role.Game.Counters.GetValueOrDefault(Key) != 0)
            throw new GameplayException("不灭之炎礼包已购买。");
        JsonElement row = Row(config);
        if (!row.TryGetProperty("properyLimit", out JsonElement limits) ||
            limits.ValueKind != JsonValueKind.Array)
            return;
        try { BagHelper.CheckPropertyConditions(role, limits, config); }
        catch (GameplayException)
        {
            throw new GameplayException("尚未达到不灭之炎礼包所需条件。");
        }
    }

    /// <summary>在同一候选内发放固定奖励并记录购买事实。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    public static void Buy(RoleInfo role, GameConfig config)
    {
        Validate(role, config);
        JsonElement row = Row(config);
        if (!row.TryGetProperty("reward", out JsonElement reward) ||
            reward.ValueKind != JsonValueKind.Array || reward.GetArrayLength() == 0)
            throw new InvalidDataException("不灭之炎礼包缺少奖励配置。");
        RewardInfo[] rewards = RechargePurchaseHelper.ReadRewards(role, reward);
        if (rewards.Length == 0)
            throw new InvalidDataException("不灭之炎礼包奖励为空。");
        RewardHelper.Apply(role, config, rewards);
        role.Game.Counters[Key] = 1;
    }

    /// <summary>读取客户端 27/40 需要的购买状态。</summary>
    /// <param name="role">权威角色。</param>
    /// <returns>固定单档的已购买标记。</returns>
    public static bool Bought(RoleInfo role) => role.Game.Counters.GetValueOrDefault(Key) != 0;
}
