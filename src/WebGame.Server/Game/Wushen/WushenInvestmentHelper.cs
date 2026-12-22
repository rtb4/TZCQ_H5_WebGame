using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 武神特权投资：活动 1810「武神投资」（activityType 8）的四档购买、按日领奖与状态下发。
/// </summary>
/// <remarks>
/// 原服这四档与星域特权投资（1930）同构：前三档按 payId（314 / 310 / 311）真充开通，
/// 第四档是「一键买齐前三档」的合集档（payId 367，388 元，RechargePullConf[367]/1/1810004），
/// 开通后只放第 1 天的一档奖励（83063 / 21280 / 83015 / 83021，带 list 分组展示）。
/// 原服活动窗口是开服第 39~46 天，本服角色个人开服日早已越过该窗口、面板永远打不开，
/// 因此这里改成「武神特权系统 973 已开即可用」的常驻口径，档位、价格、奖励全部仍按原表读取。
/// </remarks>
internal static class WushenInvestmentHelper
{
    /// <summary>活动编号。</summary>
    internal const int Id = 1810;

    /// <summary>活动开放所需的系统号：OpenSystemConfig/973「武神特权」。</summary>
    internal const int ActivitySystem = 973;

    /// <summary>付费档数量；第 4 档是合集档，不能单独购买。</summary>
    private const int PaidTiers = 3;

    /// <summary>购买事实键前缀，值恒为 1。</summary>
    private const string BuyKeyPrefix = "1810:buy:";

    /// <summary>领取事实键：活动号:档位:天。</summary>
    /// <param name="index">投资档位。</param><param name="day">活动第几日。</param>
    /// <returns>领取位图的稳定键。</returns>
    private static string ClaimKey(int index, int day) =>
        string.Create(CultureInfo.InvariantCulture, $"{Id}:{index}:{day}");

    /// <summary>同一活动的四档配置（含合集第四档）。</summary>
    /// <param name="config">固定客户端配置。</param><returns>ActivityType8Config[1810]。</returns>
    private static JsonElement Tiers(GameConfig config)
    {
        if (!config.TryEntry("ActivityType8Config", Id,
                out JsonElement tiers))
            throw new GameplayException("武神特权投资配置缺失。");
        return tiers;
    }

    /// <summary>单档配置行，键为 1~4。</summary>
    /// <param name="config">固定客户端配置。</param><param name="index">投资档位。</param>
    /// <returns>该档的完整配置。</returns>
    private static JsonElement Tier(GameConfig config, int index)
    {
        if (!Tiers(config).TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement tier))
            throw new GameplayException("武神特权投资档位无效。");
        return tier;
    }

    /// <summary>该档配置的天数（前三档 5 天，合集档 1 天）。</summary>
    /// <param name="config">固定客户端配置。</param><param name="index">投资档位。</param>
    /// <returns>配置的奖励天数。</returns>
    private static int Days(GameConfig config, int index) => Tier(config, index).EnumerateObject().Count();

    /// <summary>活动常驻窗口：系统 973 已开且配置存在；原表 39~46 天窗口在本地不可达。</summary>
    /// <param name="role">角色。</param><param name="config">固定客户端配置。</param>
    /// <returns>允许查询、购买与领奖时为真。</returns>
    internal static bool Open(RoleInfo role, GameConfig config) =>
        role.Game.OpenSystems.Contains(ActivitySystem) &&
        config.TryEntry("ActivityType8Config", Id, out _);

    /// <summary>客户端展示用的起止秒；常驻口径取建角时刻到远端。</summary>
    /// <param name="role">持有建角时间的角色。</param><returns>起止 Unix 秒。</returns>
    internal static (int Start, int End) Times(RoleInfo role) =>
        (checked((int)role.PersonalOpenTime.ToUnixTimeSeconds()), int.MaxValue);

    /// <summary>当前算活动第几日：系统 973 在个人开服第 40 天开放，因此老角色直接视作走完 5 天。</summary>
    /// <param name="role">角色。</param><returns>1~5，未到开放日为零。</returns>
    internal static int Day(RoleInfo role) => Math.Clamp(role.PersonalOpenDay, 0, 5);

    /// <summary>判断充值元组是否属于武神特权投资；param 为 1810000+档位（1810004 是合集档）。</summary>
    /// <param name="type">充值类型。</param><param name="param">业务参数。</param>
    /// <returns>属于本活动时为真。</returns>
    internal static bool IsProduct(int type, int param) => type == 1 && param is >= 1810001 and <= 1810004;

    /// <summary>把档位换算成客户端通行的 活动号*1000+档 参数。</summary>
    /// <param name="index">投资档位。</param><returns>充值业务参数。</returns>
    internal static int Param(int index) => checked(Id * 1000 + index);

    /// <summary>该档引用的支付编号；合集档（index 0 或 4）用第四档的 allPayId。</summary>
    /// <param name="config">固定客户端配置。</param><param name="index">投资档位，0 表示合集购买。</param>
    /// <returns>配置里的 payId。</returns>
    internal static int PayId(GameConfig config, int index) => index switch
    {
        >= 1 and <= PaidTiers => RechargePurchaseHelper.Int(Tier(config, index).GetProperty("1"), "payId"),
        0 or 4 => RechargePurchaseHelper.Int(Tier(config, 4).GetProperty("1"), "allPayId"),
        _ => throw new GameplayException("武神特权投资档位无效。")
    };

    /// <summary>解析准确支付编号与价格，避免共用支付编号串入其它玩法。</summary>
    /// <param name="role">角色。</param><param name="config">固定客户端配置。</param><param name="payId">支付编号。</param>
    /// <param name="type">充值类型。</param><param name="param">业务参数。</param>
    /// <returns>经校验的准确商品。</returns>
    internal static RechargePurchaseProduct Resolve(RoleInfo role, GameConfig config, int payId, int type, int param)
    {
        if (!IsProduct(type, param))
            throw new GameplayException("武神特权投资参数无效。");
        int index = param - Id * 1000;
        // 合集档按钮带的是自己那一档的 index(4)，统一归到合集(0)处理。
        if (index == 4)
            index = 0;
        int expectedPay = PayId(config, index);
        if (expectedPay != payId)
            throw new GameplayException("武神特权投资与支付编号不匹配。");
        long rmb = RechargePurchaseHelper.Row(config, "RechargeListConfig", payId)
            .GetProperty("rmb").GetInt64();
        if (rmb is <= 0 or > int.MaxValue)
            throw new GameplayException("武神特权投资价格无效。");
        return new RechargePurchaseProduct(payId, type, param, index, rmb);
    }

    /// <summary>购买前复核开放状态、未购档与合集优惠资格，不预扣抵扣道具。</summary>
    /// <param name="role">角色或候选。</param><param name="config">固定客户端配置。</param>
    /// <param name="product">已核对的准确商品。</param>
    internal static void ValidatePurchase(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        if (!Open(role, config))
            throw new GameplayException("武神特权投资尚未开放。");
        if (product.Index == 0)
        {
            long remaining = Enumerable.Range(1, PaidTiers).Where(index => !Bought(role, index))
                .Sum(index => RechargePurchaseHelper.Row(config, "RechargeListConfig", PayId(config, index))
                    .GetProperty("rmb").GetInt64());
            // 合集只补未购档，价格必须低于剩余单买总额，否则按重复购买拒绝。
            if (remaining <= product.Rmb)
                throw new GameplayException("已购齐前三档投资，当前不满足合集优惠资格。");
        }
        else if (product.Index is < 1 or > PaidTiers || Bought(role, product.Index))
        {
            throw new GameplayException("该武神特权投资已经购买。");
        }
    }

    /// <summary>在统一扣款候选中开通投资并登记不可重购事实；合集档补齐前三档。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定客户端配置。</param>
    /// <param name="product">准确商品。</param>
    internal static void Buy(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        ValidatePurchase(role, config, product);
        foreach (int index in Enumerable.Range(1, PaidTiers)
                     .Where(index => product.Index == 0 || index == product.Index))
        {
            role.Game.Activities.Progress[string.Create(CultureInfo.InvariantCulture, $"{BuyKeyPrefix}{index}")] = 1;
        }
        UIMessage.SendLogger(product.Index == 0
            ? "武神特权投资：合集购买，前三档全部开通。"
            : $"武神特权投资：开通第 {product.Index} 档。");
    }

    /// <summary>付费档是否已开通；合集第四档由前三档共同解锁。</summary>
    /// <param name="role">角色。</param><param name="index">投资档位。</param><returns>允许领取时为真。</returns>
    internal static bool Bought(RoleInfo role, int index) => index switch
    {
        >= 1 and <= PaidTiers => role.Game.Activities.Progress.GetValueOrDefault(
            string.Create(CultureInfo.InvariantCulture, $"{BuyKeyPrefix}{index}")) == 1,
        4 => Enumerable.Range(1, PaidTiers).All(paid => Bought(role, paid)),
        _ => false
    };

    /// <summary>领取某档某一天的奖励，档位与活动日都必须真实满足。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定客户端配置。</param>
    /// <param name="index">投资档位。</param><param name="day">活动第几日。</param>
    internal static void Claim(RoleInfo role, GameConfig config, int index, int day)
    {
        if (!Open(role, config) || index is < 1 or > 4 || day < 1 || day > Day(role) || !Bought(role, index) ||
            !Tier(config, index).TryGetProperty(day.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            !row.TryGetProperty("rewards", out JsonElement rewards))
            throw new GameplayException("该武神特权投资奖励尚未开放。");
        string key = ClaimKey(index, day);
        if (role.Game.Activities.Claimed.Contains(key))
            throw new GameplayException("该武神特权投资奖励已经领取。");
        RewardHelper.Apply(role, config, RechargePurchaseHelper.ReadRewards(role, rewards));
        role.Game.Activities.Claimed.Add(key);
        UIMessage.SendLogger($"武神特权投资：领取第 {index} 档第 {day} 天奖励。");
    }

    /// <summary>编码 type8 的四档购买事实、活动日与领奖位图。</summary>
    /// <param name="role">已提交角色。</param><param name="config">固定客户端配置。</param><param name="writer">正文写入器。</param>
    internal static void WriteState(RoleInfo role, GameConfig config, GameByteWriter writer)
    {
        writer.Int(4);
        int today = Day(role);
        for (int index = 1; index <= 4; index++)
        {
            int days = Days(config, index);
            int mask = Enumerable.Range(1, days)
                .Where(day => role.Game.Activities.Claimed.Contains(ClaimKey(index, day)))
                .Aggregate(0, (bits, day) => bits | (1 << (day - 1)));
            writer.Int(index);
            writer.Int(Bought(role, index) ? 1 : 0);
            // nowDay 是活动第几日，不是购买日；客户端的 getCanGet 用它判断第 N 天是否已开放。
            writer.Int(Math.Clamp(today, 0, days));
            writer.Int(mask);
        }
    }
}
