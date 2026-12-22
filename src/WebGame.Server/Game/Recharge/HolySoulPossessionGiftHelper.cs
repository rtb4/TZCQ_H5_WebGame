using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 圣魂附体礼包：客户端 HolySoulPossessionGiftWin 读取 MiscConfig.holySoulPossessionGift(70)，
/// 使用 AddUpConfig[70][1..4] 的 payId 走 addUpRecharge(type12, param=700001..700004) 购买。
/// 此前四档只命中通用 RechargePullConf，购买后只发元宝、不写购买/领取事实；
/// 27/40 查询 type70 还被白名单拒绝，后续档位 preLimit 读取 getMap 恒不满足，
/// 表现为“激活圣魂购买礼包无法购买”。
/// </summary>
internal static class HolySoulPossessionGiftHelper
{
    /// <summary>圣魂附体礼包在 AddUpConfig 中的业务类型。</summary>
    public const int GiftType = 70;

    /// <summary>四档礼包的最小与最大档位。</summary>
    public const int MinimumIndex = 1;
    public const int MaximumIndex = 4;

    private const string KeyPrefix = "addup-holy-soul:70:";

    private static string Key(int index) => KeyPrefix + index.ToString(CultureInfo.InvariantCulture);

    /// <summary>识别 addUpRecharge 中的圣魂附体礼包商品。</summary>
    /// <param name="type">客户端充值类型。</param><param name="param">客户端业务参数。</param>
    /// <returns>属于本礼包时为true。</returns>
    public static bool IsProduct(int type, int param) =>
        type == 12 && param / 10000 == GiftType && param % 10000 is >= MinimumIndex and <= MaximumIndex;

    /// <summary>从原生param中取礼包档位（一基）。</summary>
    /// <param name="param">客户端业务参数。</param><returns>1至4的档位。</returns>
    public static int Index(int param) => param % 10000;

    /// <summary>读取并校验准确档位配置，未知档位或支付编号不匹配时拒绝。</summary>
    /// <param name="config">固定配置。</param><param name="index">档位。</param>
    /// <param name="payId">支付编号，零表示不校验。</param>
    /// <returns>AddUpConfig[70][index]节点。</returns>
    public static JsonElement ResolveRow(GameConfig config, int index, int payId = 0)
    {
        if (!config.TryEntry("AddUpConfig", GiftType, out JsonElement gifts) ||
            gifts.ValueKind != JsonValueKind.Object ||
            !gifts.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object ||
            RechargePurchaseHelper.Int(row, "type") != GiftType ||
            RechargePurchaseHelper.Int(row, "id") != index ||
            (payId > 0 && RechargePurchaseHelper.Int(row, "payId") != payId))
            throw new GameplayException("圣魂附体礼包档位不存在或支付编号不匹配。");
        return row;
    }

    /// <summary>按档位读取支付编号，供购买检查前核对产品参数。</summary>
    /// <param name="config">固定配置。</param><param name="param">客户端业务参数。</param>
    /// <returns>该档对应的支付编号。</returns>
    public static int PayId(GameConfig config, int param) =>
        RechargePurchaseHelper.Int(ResolveRow(config, Index(param)), "payId");

    /// <summary>读取该档是否已购买，供27/41领取回执核对。</summary>
    /// <param name="role">权威角色。</param><param name="index">档位。</param>
    /// <returns>已购买时为true。</returns>
    public static bool Bought(RoleInfo role, int index) =>
        role.Game.Counters.GetValueOrDefault(Key(index)) != 0;

    /// <summary>购买前核对重复购买和前置档位；不修改角色。</summary>
    /// <param name="role">权威角色或独立候选。</param><param name="config">固定配置。</param>
    /// <param name="product">已解析商品。</param>
    public static void Validate(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        if (!IsProduct(product.Type, product.Param))
            throw new GameplayException("圣魂附体礼包参数无效。");
        int index = Index(product.Param);
        JsonElement row = ResolveRow(config, index, product.PayId);
        if (Bought(role, index))
            throw new GameplayException("该档圣魂附体礼包已购买。");
        // properyLimit的55是“肉身成圣套装(圣龙之魂)阶”，原服用于界面展示；
        // 服务端尚未把该表现属性接入统一条件执行器，不能用未知属性阻断真实购买。
        // 真正的顺序门槛由preLimit给出，和客户端gotStateById读取的领取态一致。
        if (!row.TryGetProperty("preLimit", out JsonElement pre) || pre.ValueKind != JsonValueKind.Array)
            return;
        foreach (JsonElement pair in pre.EnumerateArray())
        {
            if (pair.ValueKind != JsonValueKind.Array || pair.GetArrayLength() != 2 ||
                pair[0].GetInt32() != GiftType)
                throw new InvalidDataException("圣魂附体礼包前置条件配置无效。");
            int previous = pair[1].GetInt32();
            if (previous is < MinimumIndex or > MaximumIndex || !Bought(role, previous))
                throw new GameplayException("请先激活上一阶圣魂附体礼包。");
        }
    }

    /// <summary>在同一候选内发放该档全部奖励并记下购买/领取事实。</summary>
    /// <param name="role">事务候选角色。</param><param name="config">固定配置。</param>
    /// <param name="product">已解析商品。</param>
    public static void Buy(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        Validate(role, config, product);
        JsonElement row = ResolveRow(config, Index(product.Param), product.PayId);
        if (!row.TryGetProperty("multiReward", out JsonElement groups) ||
            groups.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("圣魂附体礼包缺少奖励配置。");
        List<RewardInfo> rewards = [];
        foreach (JsonProperty group in groups.EnumerateObject())
        {
            if (group.Value.ValueKind != JsonValueKind.Array)
                continue;
            foreach (RewardInfo reward in RechargePurchaseHelper.ReadRewards(role, group.Value))
            {
                // type0里既有货币(如33灵符)，也有按物品发放的灵果(300201+)；
                // 与剑魂礼包同口径，只有确实存在于ItemConfig且不是MoneyConfig的编号转成实物。
                if (reward.Type == 0 && reward.Id > 0 &&
                    !config.TryEntry("MoneyConfig", reward.Id, out _) &&
                    config.TryEntry("ItemConfig", reward.Id, out _))
                    rewards.Add(new RewardInfo(1, reward.Id, reward.Count));
                else
                    rewards.Add(reward);
            }
        }
        if (rewards.Count == 0)
            throw new InvalidDataException("圣魂附体礼包奖励为空。");
        RewardHelper.Apply(role, config, rewards);
        role.Game.Counters[Key(Index(product.Param))] = 1;
    }

    /// <summary>枚举客户端27/40需要的购买与领取状态。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <returns>档位与是否已购买。</returns>
    public static IEnumerable<(int Index, bool Bought)> State(RoleInfo role, GameConfig config)
    {
        if (!config.TryEntry("AddUpConfig", GiftType, out JsonElement gifts) ||
            gifts.ValueKind != JsonValueKind.Object)
            yield break;
        foreach (JsonProperty property in gifts.EnumerateObject())
        {
            if (!int.TryParse(property.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int index))
                continue;
            yield return (index, Bought(role, index));
        }
    }
}
