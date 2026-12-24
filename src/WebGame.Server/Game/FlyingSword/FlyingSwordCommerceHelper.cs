using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>飞剑投资、降临和神技礼包的配置与角色私有事实，所有写操作仅修改独立候选。</summary>
internal static class FlyingSwordCommerceHelper
{
    /// <summary>判断充值元组是否属于已核对的飞剑商业入口。</summary>
    /// <param name="type">充值类型。</param><param name="param">业务参数。</param><returns>属于飞剑入口时为真。</returns>
    public static bool IsProduct(int type, int param) =>
        type == 1 && param is >= 578001 and <= 578004 ||
        type == 12 && param is 970001 or 970002 || type == 34 && param is >= 1 and <= 3;

    /// <summary>取得个人第一日至第十日的完整投资时间窗。</summary>
    /// <param name="role">持有建角时间的角色。</param><returns>个人UTC+8零点换算的起止Unix秒。</returns>
    public static (int Start, int End) InvestmentTimes(RoleInfo role)
    {
        DateTimeOffset origin = new(role.PersonalOpenTime.Date, role.PersonalOpenTime.Offset);
        // 本服放宽：活动从个人第1天零点就开，活动日与个人开服日对齐（原来是第3天才开）。
        return (checked((int)origin.ToUnixTimeSeconds()),
            checked((int)origin.AddDays(10).ToUnixTimeSeconds()));
    }

    /// <summary>投资活动当前是第几日：已与个人开服日对齐，建角当天即活动第1天。</summary>
    /// <param name="role">角色。</param><returns>活动第几日，未到建角日为零。</returns>
    public static int InvestmentDay(RoleInfo role) => role.PersonalOpenDay;

    /// <summary>判断角色投资活动是否处于已授权的个人日窗口。</summary>
    /// <param name="role">角色。</param><param name="config">固定配置。</param><returns>允许查询及领取时为真。</returns>
    public static bool InvestmentOpen(RoleInfo role, GameConfig config) =>
        role.PersonalOpenDay is >= 1 and <= 10 && role.Game.OpenSystems.Contains(602) &&
        config.TryEntry("ActivityType8Config", 578, out _);

    /// <summary>判断飞剑降临是否随个人首日及系统955开放。</summary>
    /// <param name="role">角色。</param><returns>允许操作降临礼包时为真。</returns>
    public static bool ArrivalOpen(RoleInfo role) =>
        role.PersonalOpenDay >= 1 && role.Game.OpenSystems.Contains(955);

    /// <summary>解析准确支付编号和业务配置，防止共用98元支付编号串入其他玩法。</summary>
    /// <param name="role">角色。</param><param name="config">配置。</param><param name="payId">支付编号。</param>
    /// <param name="type">充值类型。</param><param name="param">业务参数。</param><returns>经校验的准确商品。</returns>
    public static RechargePurchaseProduct Resolve(RoleInfo role, GameConfig config, int payId, int type, int param)
    {
        if (!IsProduct(type, param))
            throw new GameplayException("飞剑商品参数无效。");
        int index = type == 1 ? param - 578000 : type == 12 ? param - 970000 : param;
        JsonElement row = type == 1 ? InvestmentRows(role, config).GetProperty(index.ToString(CultureInfo.InvariantCulture))
            .GetProperty("1") : type == 12 ? ArrivalRow(config, index) : GiftRow(config, index);
        int expectedPay = RechargePurchaseHelper.Int(row, type == 1 && index == 4 ? "allPayId" : "payId");
        if (expectedPay != payId)
            throw new GameplayException("飞剑商品与支付编号不匹配。");
        long rmb = RechargePurchaseHelper.Row(config, "RechargeListConfig", payId).GetProperty("rmb").GetInt64();
        if (rmb is <= 0 or > int.MaxValue)
            throw new GameplayException("飞剑商品价格无效。");
        return new RechargePurchaseProduct(payId, type, param, index, rmb);
    }

    /// <summary>重新校验投资未购档、合集优惠、降临及神技等级门槛，不预扣抵扣道具。</summary>
    /// <param name="role">角色或候选。</param><param name="config">配置。</param>
    /// <param name="product">已经核对的准确商品。</param>
    public static void ValidatePurchase(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        if (product.Type == 1)
        {
            if (!InvestmentOpen(role, config))
                throw new GameplayException("飞剑投资尚未开放或已经结束。");
            if (product.Index == 4)
            {
                long remaining = Enumerable.Range(1, 3).Where(index => !InvestmentBought(role, index))
                    .Sum(index => RechargePurchaseHelper.Row(config, "RechargeListConfig",
                        RechargePurchaseHelper.Int(InvestmentRows(role, config)
                            .GetProperty(index.ToString(CultureInfo.InvariantCulture)).GetProperty("1"), "payId"))
                        .GetProperty("rmb").GetInt64());
                // 合集只补未购档，而且价格须比剩余单买总额更低。
                if (remaining <= product.Rmb)
                    throw new GameplayException("已购档位无需重复购买，当前不满足飞剑投资合集优惠资格。");
            }
            else if (InvestmentBought(role, product.Index))
                throw new GameplayException("该飞剑投资已经购买。");
        }
        else if (product.Type == 12)
        {
            if (!ArrivalOpen(role) || ArrivalBought(role, product.Index))
                throw new GameplayException("飞剑降临尚未开放或该礼包已经购买。");
        }
        else
        {
            JsonElement row = GiftRow(config, product.Index);
            if (role.PersonalOpenDay < 1 || !role.Game.OpenSystems.Contains(878) ||
                GiftBought(role, product.Index) || row.GetProperty("cond").EnumerateArray().Any(condition =>
                    condition.GetProperty("tasktype").GetInt32() != 437 ||
                    role.Game.FlyingSword.Level < condition.GetProperty("target").GetInt32()))
                throw new GameplayException("飞剑段位不足或神技礼包已经购买。");
        }
    }

    /// <summary>在统一扣款候选中开通投资或按原配置发放降临、神技奖励，同时登记不可重购事实。</summary>
    /// <param name="role">独立候选。</param><param name="config">配置。</param><param name="product">准确商品。</param>
    public static void Buy(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        ValidatePurchase(role, config, product);
        if (product.Type == 1)
        {
            // 首次购买冻结五日/七日分支，后续补购和领奖不得混用两张奖励表。
            role.Game.Activities.Progress.TryAdd("578:variant", role.Game.OpenSystems.Contains(1144) ? 7 : 5);
            foreach (int index in Enumerable.Range(1, 3).Where(index => product.Index == 4 || index == product.Index))
                role.Game.Activities.Progress[$"578:buy:{index}"] = 1;
            return;
        }
        string key = product.Type == 12 ? $"97:buy:{product.Index}" : $"flying:gift:{product.Index}";
        JsonElement row = product.Type == 12 ? ArrivalRow(config, product.Index) : GiftRow(config, product.Index);
        RewardHelper.Apply(role, config, RechargePurchaseHelper.ReadRewards(role,
            row.GetProperty(product.Type == 12 ? "reward" : "rewards")));
        role.Game.Claims.Add(key);
        if (product.Type == 12)
        {
            // 降临界面购买后即显示已购，因此当次交付并同步已领取，领取重传不重复发货。
            role.Game.Claims.Add($"97:get:{product.Index}");
            role.Game.Activities.Progress[$"97:time:{product.Index}"] =
                checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        }
    }

    /// <summary>领取已开放活动日的单档投资奖励，第四档需三付费档均已购买。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="index">投资档位。</param><param name="day">活动第几日。</param>
    public static void ClaimInvestment(RoleInfo role, GameConfig config, int index, int day)
    {
        if (!InvestmentOpen(role, config) || index is < 1 or > 4 || day < 1 ||
            day > InvestmentDay(role) || !InvestmentBought(role, index) ||
            !InvestmentRows(role, config).GetProperty(index.ToString(CultureInfo.InvariantCulture))
                .TryGetProperty(day.ToString(CultureInfo.InvariantCulture), out JsonElement row))
            throw new GameplayException("该飞剑投资奖励尚未开放。");
        string key = $"578:{index}:{day}";
        if (role.Game.Activities.Claimed.Contains(key))
            throw new GameplayException("该飞剑投资奖励已经领取。");
        RewardHelper.Apply(role, config, RechargePurchaseHelper.ReadRewards(role, row.GetProperty("rewards")));
        role.Game.Activities.Claimed.Add(key);
    }

    /// <summary>编码type8的四档购买、活动日及领奖位图，不能把购买日当成活动日。</summary>
    /// <param name="role">已提交角色。</param><param name="config">配置。</param><param name="writer">正文写入器。</param>
    public static void WriteInvestment(RoleInfo role, GameConfig config, GameByteWriter writer)
    {
        writer.Int(4);
        for (int index = 1; index <= 4; index++)
        {
            int days = InvestmentRows(role, config).GetProperty(index.ToString(CultureInfo.InvariantCulture))
                .EnumerateObject().Count();
            int mask = Enumerable.Range(1, days).Where(day =>
                role.Game.Activities.Claimed.Contains($"578:{index}:{day}"))
                .Aggregate(0, (bits, day) => bits | (1 << (day - 1)));
            writer.Int(index);
            writer.Int(InvestmentBought(role, index) ? 1 : 0);
            writer.Int(Math.Clamp(InvestmentDay(role), 0, days));
            writer.Int(mask);
        }
    }

    /// <summary>取得单档购买事实，免费第四档由三档真实购买共同解锁。</summary>
    /// <param name="role">角色。</param><param name="index">一至四档。</param><returns>已经购买或满足免费档资格。</returns>
    public static bool InvestmentBought(RoleInfo role, int index) => index == 4
        ? Enumerable.Range(1, 3).All(current => role.Game.Activities.Progress.GetValueOrDefault($"578:buy:{current}") == 1)
        : index is >= 1 and <= 3 && role.Game.Activities.Progress.GetValueOrDefault($"578:buy:{index}") == 1;

    /// <summary>读取单档或合集的准确支付编号，不允许把免费总档当成免费购买。</summary>
    /// <param name="role">角色。</param><param name="config">配置。</param><param name="index">一至四档。</param>
    /// <returns>配置引用的支付编号。</returns>
    public static int InvestmentPayId(RoleInfo role, GameConfig config, int index)
    {
        if (index is < 1 or > 4)
            throw new GameplayException("飞剑投资档位无效。");
        JsonElement row = InvestmentRows(role, config).GetProperty(index.ToString(CultureInfo.InvariantCulture)).GetProperty("1");
        return RechargePurchaseHelper.Int(row, index == 4 ? "allPayId" : "payId");
    }

    /// <summary>读取降临礼包的真实购买事实。</summary><param name="role">角色。</param>
    /// <param name="index">礼包编号。</param><returns>已购买为真。</returns>
    public static bool ArrivalBought(RoleInfo role, int index) => role.Game.Claims.Contains($"97:buy:{index}");

    /// <summary>读取神技礼包的真实购买事实，不根据是否持有书反推购买。</summary><param name="role">角色。</param>
    /// <param name="index">礼包编号。</param><returns>已购买为真。</returns>
    public static bool GiftBought(RoleInfo role, int index) => role.Game.Claims.Contains($"flying:gift:{index}");

    /// <summary>返回神技礼包的每条真实门槛进度，供81状态包与资格校验使用同一总段位。</summary>
    /// <param name="role">角色。</param><param name="config">配置。</param><param name="index">礼包编号。</param>
    /// <returns>与cond顺序相同的当前进度。</returns>
    public static double[] GiftProgress(RoleInfo role, GameConfig config, int index) =>
        GiftRow(config, index).GetProperty("cond").EnumerateArray()
            .Select(condition => condition.GetProperty("tasktype").GetInt32() == 437
                ? (double)role.Game.FlyingSword.Level : 0).ToArray();

    /// <summary>领取降临的一次性免费灵符，奖励与领取位同候选保存。</summary>
    /// <param name="role">独立候选。</param><param name="config">配置。</param>
    public static void ClaimArrivalFree(RoleInfo role, GameConfig config)
    {
        if (!ArrivalOpen(role) || role.Game.Claims.Contains("97:free"))
            throw new GameplayException("飞剑降临免费奖励尚未开放或已经领取。");
        RewardHelper.Apply(role, config, RechargePurchaseHelper.ReadRewards(role,
            RechargePurchaseHelper.Row(config, "AddUpBaseConfig", 97).GetProperty("freeReward")));
        role.Game.Claims.Add("97:free");
    }

    /// <summary>读取已经选择的五日/七日奖励表，没有购买事实时按系统1144当前开放状态选择。</summary>
    /// <param name="role">角色。</param><param name="config">配置。</param><returns>完整578四档配置。</returns>
    private static JsonElement InvestmentRows(RoleInfo role, GameConfig config) =>
        config.Table(role.Game.Activities.Progress.GetValueOrDefault("578:variant",
            role.Game.OpenSystems.Contains(1144) ? 7 : 5) == 7 ? "ActivityType8_1Config" : "ActivityType8Config")
            .GetProperty("578");

    /// <summary>读取飞剑降临的准确配置行。</summary><param name="config">配置。</param>
    /// <param name="index">礼包编号。</param><returns>完整礼包配置。</returns>
    private static JsonElement ArrivalRow(GameConfig config, int index) =>
        RechargePurchaseHelper.Row(config, "AddUpConfig", 97).GetProperty(index.ToString(CultureInfo.InvariantCulture));

    /// <summary>读取神技礼包的准确配置行。</summary><param name="config">配置。</param>
    /// <param name="index">礼包编号。</param><returns>完整礼包配置。</returns>
    private static JsonElement GiftRow(GameConfig config, int index) =>
        RechargePurchaseHelper.Row(config, "HDWPGiftConfig", index);
}
