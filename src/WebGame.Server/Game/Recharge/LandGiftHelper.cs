using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 各大陆礼包（原生 MainLandGiftPanel，系统27的90号）：按 LandGiftConfig 逐大陆用灵符购买或凭累计真充领取。
/// 资格核对大陆前置、原生条件组与单角色一次领取；次数、方式和奖励在同一候选内保存。
/// </summary>
internal static class LandGiftHelper
{
    private const string CountPrefix = "mainland-gift:count:";
    private const string TypePrefix = "mainland-gift:type:";

    private static string CountKey(int index) => CountPrefix + index.ToString(CultureInfo.InvariantCulture);
    private static string TypeKey(int index) => TypePrefix + index.ToString(CultureInfo.InvariantCulture);

    /// <summary>读取准确大陆礼包配置行，不把未知编号降级为默认档位。</summary>
    private static JsonElement Row(GameConfig config, int index) =>
        config.TryEntry("LandGiftConfig", index, out JsonElement row)
            ? row : throw new GameplayException("该大陆礼包不存在。");

    /// <summary>枚举全部档位的权威状态：index、领取方式、已领取次数。</summary>
    public static IEnumerable<(int Index, int BuyType, int BuyCount)> State(RoleInfo role, GameConfig config)
    {
        foreach (JsonProperty property in config.Table("LandGiftConfig").EnumerateObject())
        {
            int index = int.Parse(property.Name, CultureInfo.InvariantCulture);
            yield return (index, role.Game.Counters.GetValueOrDefault(TypeKey(index)),
                role.Game.Counters.GetValueOrDefault(CountKey(index)));
        }
    }

    /// <summary>核对大陆门槛和原生条件组，条件以外层或、内层且解释，未知系统不按通过处理。</summary>
    private static void RequireEligible(RoleInfo role, GameConfig config, JsonElement row)
    {
        // properyLimit 的 EnProp165 读取 mainland:land 真实到访事实，不能由等级或配置猜测。
        if (row.TryGetProperty("properyLimit", out JsonElement limits))
        {
            try { BagHelper.CheckPropertyConditions(role, limits, config); }
            catch (GameplayException)
            {
                string name = row.TryGetProperty("name", out JsonElement label)
                    ? label.GetString() ?? "该" : "该";
                throw new GameplayException($"尚未到达「{name}」对应的大陆，无法领取。");
            }
        }
        if (row.TryGetProperty("cond", out JsonElement conditions) &&
            !GameplayConditionHelper.Satisfied(role, config, conditions))
            throw new GameplayException("当前大陆礼包的前置条件尚未满足。");
    }

    /// <summary>按是否已转职选择奖励数组，再沿用原生职业/性别过滤。</summary>
    private static RewardInfo[] Rewards(RoleInfo role, JsonElement row)
    {
        JsonElement awards = role.Game.SubJob != 0 &&
            row.TryGetProperty("rewards2", out JsonElement changed) ? changed : row.GetProperty("rewards");
        return RechargePurchaseHelper.ReadRewards(role, awards);
    }

    /// <summary>C27/90：方式1扣灵符购买，方式2凭累计真实充值领取；每档只能成功一次。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="index">LandGiftConfig 的一基大陆编号。</param>
    /// <param name="buyType">1 灵符购买；2 真充领取。</param>
    public static void Buy(RoleInfo role, GameConfig config, int index, int buyType)
    {
        JsonElement row = Row(config, index);
        if (buyType is not (1 or 2))
            throw new GameplayException("大陆礼包领取方式无效。");
        if (role.Game.Counters.GetValueOrDefault(CountKey(index)) > 0)
            throw new GameplayException("该大陆礼包已领取。");
        RequireEligible(role, config, row);
        RewardInfo[] rewards = Rewards(role, row);
        if (rewards.Length == 0)
            throw new InvalidDataException("当前职业没有该大陆礼包奖励。");
        if (buyType == 1)
        {
            if (!row.TryGetProperty("cost", out JsonElement cost))
                throw new InvalidDataException("大陆礼包缺少灵符价格配置。");
            RewardInfo[] price = RewardHelper.Read(cost);
            if (price.Length == 0)
                throw new InvalidDataException("大陆礼包价格为空。");
            // 灵符消耗与奖励同事务；余额不足时整个候选被丢弃。
            RewardHelper.Consume(role, config, price);
        }
        else
        {
            // 客户端 getRealRecharge() = allRmb + allRmbCard，本服对应 TotalCardAmount（分）。
            long required = row.TryGetProperty("recharge", out JsonElement value) ? value.GetInt64() : 0;
            if (required <= 0 || role.Game.Recharge.TotalCardAmount < required)
                throw new GameplayException("累计真实充值不足，无法领取该大陆礼包。");
        }
        RewardHelper.Apply(role, config, rewards);
        role.Game.Counters[CountKey(index)] = 1;
        role.Game.Counters[TypeKey(index)] = buyType;
    }
}
