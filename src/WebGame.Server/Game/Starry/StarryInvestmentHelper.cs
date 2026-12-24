using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 星域特权投资：开服活动 1930「古路必买」（activityType 8）的购买、按日领奖与状态下发。
/// </summary>
/// <remarks>
/// 原服这四档是充值投资：前三档按 payId（314 / 1003 / 310）真充开通，免费第四档要求前三档全买，
/// 每档再按活动第 1~5 天逐日领奖；五张星域特权卡 21293~21297 分别在第 1 天的四档奖励里。
/// 本服原先是在登录时直接补发 21293~21297 各一张（StarryTrailHelper.EnsurePrivilegeCards），
/// 面板五个特权“未买先有”。现在改为走原生充值抵扣购买 + 按日领奖，不再白送。
/// 活动窗口：原服是开服第 74~81 天（7 天），本服开服远未到 74 天，改按角色个人第 1~7 天对齐，
/// 长度与 74→81 一致，保证本地可测且不改变“买了之后逐日领五天”的原服节奏。
/// </remarks>
internal static class StarryInvestmentHelper
{
    /// <summary>活动编号。</summary>
    internal const int Id = 1930;

    /// <summary>活动开放所需的系统号（与其它充值活动一致）。</summary>
    private const int ActivitySystem = 602;

    /// <summary>活动窗口天数，对应原服 74-0:0 ~ 81-0:0。</summary>
    private const int WindowDays = 7;

    /// <summary>购买事实键前缀，值恒为 1。</summary>
    private const string BuyKeyPrefix = "1930:buy:";

    /// <summary>领取事实键：活动号:档位:天。</summary>
    /// <param name="index">投资档位。</param><param name="day">活动第几日。</param>
    /// <returns>领取位图的稳定键。</returns>
    private static string ClaimKey(int index, int day) =>
        string.Create(CultureInfo.InvariantCulture, $"{Id}:{index}:{day}");

    /// <summary>同一活动的四档配置（含免费第四档）。</summary>
    /// <param name="config">固定客户端配置。</param><returns>ActivityType8Config[1930]。</returns>
    private static JsonElement Tiers(GameConfig config)
    {
        if (!config.TryEntry("ActivityType8Config", Id,
                out JsonElement tiers))
            throw new GameplayException("星域特权投资配置缺失。");
        return tiers;
    }

    /// <summary>单档配置行，键为 1~4。</summary>
    /// <param name="config">固定客户端配置。</param><param name="index">投资档位。</param>
    /// <returns>该档的完整配置。</returns>
    private static JsonElement Tier(GameConfig config, int index)
    {
        if (!Tiers(config).TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement tier))
            throw new GameplayException("星域特权投资档位无效。");
        return tier;
    }

    /// <summary>该档配置的天数（第 1~5 天，第四档只有第 1 天）。</summary>
    /// <param name="config">固定客户端配置。</param><param name="index">投资档位。</param>
    /// <returns>配置的奖励天数。</returns>
    private static int Days(GameConfig config, int index) => Tier(config, index).EnumerateObject().Count();

    /// <summary>个人活动时间窗，与配置的 7 天长度一致。</summary>
    /// <param name="role">持有建角时间的角色。</param><returns>起止 Unix 秒。</returns>
    internal static (int Start, int End) Times(RoleInfo role)
    {
        DateTimeOffset origin = new(role.PersonalOpenTime.Date, role.PersonalOpenTime.Offset);
        return (checked((int)origin.ToUnixTimeSeconds()),
            checked((int)origin.AddDays(WindowDays).ToUnixTimeSeconds()));
    }

    /// <summary>当前是活动第几日（个人开服日对齐，建角当天为第 1 天）。</summary>
    /// <param name="role">角色。</param><returns>1~7，未到建角日为零。</returns>
    internal static int Day(RoleInfo role) => Math.Clamp(role.PersonalOpenDay, 0, WindowDays);

    /// <summary>活动是否处于开放窗口。</summary>
    /// <param name="role">角色。</param><param name="config">固定客户端配置。</param>
    /// <returns>允许查询、购买与领奖时为真。</returns>
    internal static bool Open(RoleInfo role, GameConfig config) =>
        role.PersonalOpenDay is >= 1 and <= WindowDays &&
        role.Game.OpenSystems.Contains(ActivitySystem) &&
        config.TryEntry("ActivityType8Config", Id, out _);

    /// <summary>判断充值元组是否属于星域特权投资。param 为 1930000（前三档合集）+ 档位，1930004 是合集支付编号那一档。</summary>
    /// <param name="type">充值类型。</param><param name="param">业务参数。</param>
    /// <returns>属于本活动时为真。</returns>
    internal static bool IsProduct(int type, int param) => type == 1 && param is >= 1930000 and <= 1930004;

    /// <summary>把档位换算成客户端通行的 活动号*1000+档 参数。</summary>
    /// <param name="index">投资档位。</param><returns>充值业务参数。</returns>
    internal static int Param(int index) => checked(Id * 1000 + index);

    /// <summary>该档引用的支付编号；第四档的合集支付编号只用于“一键买齐前三档”。</summary>
    /// <param name="role">角色。</param><param name="config">固定客户端配置。</param><param name="index">投资档位。</param>
    /// <returns>配置里的 payId。</returns>
    internal static int PayId(RoleInfo role, GameConfig config, int index) => index switch
    {
        >= 1 and <= 3 => RechargePurchaseHelper.Int(Tier(config, index).GetProperty("1"), "payId"),
        4 => RechargePurchaseHelper.Int(Tier(config, 4).GetProperty("1"), "allPayId"),
        _ => throw new GameplayException("星域特权投资档位无效。")
    };

    /// <summary>解析准确支付编号与价格，避免共用支付编号串入其它玩法。</summary>
    /// <param name="role">角色。</param><param name="config">固定客户端配置。</param><param name="payId">支付编号。</param>
    /// <param name="type">充值类型。</param><param name="param">业务参数。</param>
    /// <returns>经校验的准确商品。</returns>
    internal static RechargePurchaseProduct Resolve(RoleInfo role, GameConfig config, int payId, int type, int param)
    {
        if (!IsProduct(type, param))
            throw new GameplayException("星域特权投资参数无效。");
        int index = param - Id * 1000;
        // 客户端免费档的“一键买齐”按钮带的是免费档自己的 index(4)，这里统一归到合集(0)。
        if (index == 4)
            index = 0;
        // 合集档(index=0) 引用第四档的 allPayId，其余档位引用自身 payId。
        int expectedPay = PayId(role, config, index == 0 ? 4 : index);
        if (expectedPay != payId)
            throw new GameplayException("星域特权投资与支付编号不匹配。");
        long rmb = RechargePurchaseHelper.Row(config, "RechargeListConfig", payId)
            .GetProperty("rmb").GetInt64();
        if (rmb is <= 0 or > int.MaxValue)
            throw new GameplayException("星域特权投资价格无效。");
        return new RechargePurchaseProduct(payId, type, param, index, rmb);
    }

    /// <summary>购买前复核开放窗口、未购档与合集优惠资格，不预扣抵扣道具。</summary>
    /// <param name="role">角色或候选。</param><param name="config">固定客户端配置。</param>
    /// <param name="product">已核对的准确商品。</param>
    internal static void ValidatePurchase(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        if (!Open(role, config))
            throw new GameplayException("星域特权投资尚未开放或已经结束。");
        if (product.Index == 0)
        {
            long remaining = Enumerable.Range(1, 3).Where(index => !Bought(role, index))
                .Sum(index => RechargePurchaseHelper.Row(config, "RechargeListConfig",
                    RechargePurchaseHelper.Int(Tier(config, index).GetProperty("1"), "payId"))
                    .GetProperty("rmb").GetInt64());
            // 合集只补未购档，价格还必须低于剩余单买总额，否则按重复购买拒绝。
            if (remaining <= product.Rmb)
                throw new GameplayException("已购齐前三档投资，当前不满足合集优惠资格。");
        }
        else if (product.Index is < 1 or > 3 || Bought(role, product.Index))
            throw new GameplayException("该星域特权投资已经购买。");
    }

    /// <summary>在统一扣款候选中开通投资并登记不可重购事实。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定客户端配置。</param>
    /// <param name="product">准确商品。</param>
    internal static void Buy(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        ValidatePurchase(role, config, product);
        foreach (int index in Enumerable.Range(1, 3).Where(index => product.Index == 0 || index == product.Index))
            role.Game.Activities.Progress[string.Create(CultureInfo.InvariantCulture, $"{BuyKeyPrefix}{index}")] = 1;
        UIMessage.SendLogger(product.Index == 0
            ? "星域特权投资：合集购买，前三档全部开通。"
            : $"星域特权投资：开通第 {product.Index} 档。");
    }

    /// <summary>付费档是否已开通；免费第四档由前三档共同解锁。</summary>
    /// <param name="role">角色。</param><param name="index">投资档位。</param><returns>允许领取时为真。</returns>
    internal static bool Bought(RoleInfo role, int index) => index switch
    {
        >= 1 and <= 3 => role.Game.Activities.Progress.GetValueOrDefault(
            string.Create(CultureInfo.InvariantCulture, $"{BuyKeyPrefix}{index}")) == 1,
        4 => Enumerable.Range(1, 3).All(paid => Bought(role, paid)),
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
            throw new GameplayException("该星域特权投资奖励尚未开放。");
        string key = ClaimKey(index, day);
        if (role.Game.Activities.Claimed.Contains(key))
            throw new GameplayException("该星域特权投资奖励已经领取。");
        RewardHelper.Apply(role, config, RechargePurchaseHelper.ReadRewards(role, rewards));
        role.Game.Activities.Claimed.Add(key);
        UIMessage.SendLogger($"星域特权投资：领取第 {index} 档第 {day} 天奖励。");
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
            int mask = Enumerable.Range(1, days).Where(day => role.Game.Activities.Claimed.Contains(ClaimKey(index, day)))
                .Aggregate(0, (bits, day) => bits | (1 << (day - 1)));
            writer.Int(index);
            writer.Int(Bought(role, index) ? 1 : 0);
            // nowDay 是活动第几日，不是购买日；客户端的 getCanGet 用它判断第 N 天是否已开放。
            writer.Int(Math.Clamp(today, 0, days));
            writer.Int(mask);
        }
    }
}
