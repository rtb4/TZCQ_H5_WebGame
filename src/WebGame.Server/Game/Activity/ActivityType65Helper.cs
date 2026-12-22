using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>开服特惠一类type65货币/物品购买礼包，按当天价格与奖励组结算，不复用每日必买的四档黄金结构。</summary>
internal static class ActivityType65Helper
{
    /// <summary>识别除每日必买之外、至少有一档配置了非空cost的type65活动。</summary>
    /// <param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param>
    /// <returns>可由C25/2货币购买分支处理时为true。</returns>
    public static bool IsSupported(GameConfig config, int id)
    {
        // 每日必买走充值抵扣与自己的四档校验，不能在这里重复结算。
        if (DailyGiftPurchaseHelper.IsSupported(config, id))
            return false;
        if (!config.TryEntry("ActivityType65Config", id, out JsonElement rows) ||
            rows.ValueKind != JsonValueKind.Object)
            return false;
        // 纯充值礼包（只有payId没有cost）由充值流程处理，避免客户端误点到服务端拒绝。
        return rows.EnumerateObject().Any(property => property.Value.ValueKind == JsonValueKind.Object &&
            property.Value.TryGetProperty("cost", out JsonElement cost) && cost.ValueKind == JsonValueKind.Object &&
            cost.EnumerateObject().Any(group => group.Value.ValueKind == JsonValueKind.Array &&
                group.Value.GetArrayLength() > 0));
    }

    /// <summary>按客户端type65解码器编码档数、每档日/终身次数、合集位与条件奖励分支。</summary>
    /// <param name="role">已提交角色。</param>
    /// <param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param>
    /// <param name="writer">S25/7正文。</param>
    public static void WriteState(RoleInfo role, GameConfig config, int id, GameByteWriter writer)
    {
        JsonElement[] rows = Rows(config, id);
        writer.Int(rows.Length);
        foreach (JsonElement row in rows)
        {
            int index = Int(row, "index");
            writer.Int(index);
            writer.Int(Daily(role, id, index));
            writer.Int(role.Game.Activities.Progress.GetValueOrDefault(TotalKey(id, index)));
        }
        writer.Int(0);
        writer.Int(0);
    }

    /// <summary>校验当天价格、每日与终身次数后扣费发奖并记录次数。</summary>
    /// <param name="role">独立候选角色。</param>
    /// <param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param>
    /// <param name="index">客户端一基档位。</param>
    /// <exception cref="GameplayException">活动未开放、档位不存在或价格与次数不满足。</exception>
    public static void Buy(RoleInfo role, GameConfig config, int id, int index)
    {
        if (!IsSupported(config, id) || !ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("该活动尚未开放或已经结束。");
        JsonElement row = Rows(config, id).FirstOrDefault(item => Int(item, "index") == index);
        if (row.ValueKind != JsonValueKind.Object)
            throw new GameplayException("该礼包档位不存在。");
        int totalCnt = Int(row, "totalCnt");
        int dailyCnt = Int(row, "dailyCnt");
        NormalizeDay(role, config, id);
        int total = role.Game.Activities.Progress.GetValueOrDefault(TotalKey(id, index));
        if (totalCnt > 0 && total >= totalCnt)
            throw new GameplayException("该礼包已经达到购买上限。");
        int daily = Daily(role, id, index);
        if (dailyCnt > 0 && daily >= dailyCnt)
            throw new GameplayException("该礼包今日购买次数已经用尽。");
        // 开服特惠按个人开服日给出不同价格与奖励，未配置当天档时退回第1天默认档。
        JsonElement cost = DayEntry(row, "cost", role.PersonalOpenDay);
        if (!HasPaidGroup(cost))
            throw new GameplayException(row.TryGetProperty("payId", out _)
                ? "该礼包需要充值购买。" : "该礼包当前没有可用的购买价格。");
        ConsumeItems(role, config, cost);
        GrantItems(role, config, DayEntry(row, "rewards", role.PersonalOpenDay));
        role.Game.Activities.Progress[DailyKey(id, index)] = checked(daily + 1);
        role.Game.Activities.Progress[TotalKey(id, index)] = checked(total + 1);
    }

    /// <summary>读取活动全部档位，按客户端显示顺序排序。</summary>
    /// <param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param>
    /// <returns>一基档位数组。</returns>
    private static JsonElement[] Rows(GameConfig config, int id)
    {
        if (!config.TryEntry("ActivityType65Config", id, out JsonElement rows) ||
            rows.ValueKind != JsonValueKind.Object)
            throw new GameplayException("礼包活动配置不存在。");
        JsonElement[] values = rows.EnumerateObject().Select(property => property.Value)
            .Where(row => row.ValueKind == JsonValueKind.Object)
            .OrderBy(row => Int(row, "index")).ToArray();
        if (values.Length == 0 || values.Any(row => Int(row, "index") <= 0))
            throw new InvalidDataException("礼包活动缺少有效档位。");
        return values;
    }

    /// <summary>取当天奖励/价格数组；没有当天档时使用第1天默认档，最后才用0号免费档。</summary>
    /// <param name="row">档位配置。</param>
    /// <param name="name">cost或rewards。</param>
    /// <param name="day">个人开服日。</param>
    /// <returns>命中的对象或Undefined。</returns>
    private static JsonElement DayEntry(JsonElement row, string name, int day)
    {
        if (!row.TryGetProperty(name, out JsonElement groups) || groups.ValueKind != JsonValueKind.Object)
            return default;
        if (groups.TryGetProperty(day.ToString(CultureInfo.InvariantCulture), out JsonElement exact) &&
            exact.ValueKind == JsonValueKind.Array)
            return exact;
        if (groups.TryGetProperty("1", out JsonElement first) && first.ValueKind == JsonValueKind.Array)
            return first;
        return groups.TryGetProperty("0", out JsonElement free) && free.ValueKind == JsonValueKind.Array
            ? free : default;
    }

    /// <summary>判断当天价格数组是否有实际内容，空数组视为免费档。</summary>
    /// <param name="group">cost当天数组。</param>
    /// <returns>存在收费项时为true。</returns>
    private static bool HasPaidGroup(JsonElement group) =>
        group.ValueKind == JsonValueKind.Array && group.GetArrayLength() > 0;

    /// <summary>按当天价格数组扣费，货币与物品由统一消耗入口校验余额。</summary>
    /// <param name="role">独立候选。</param>
    /// <param name="config">固定配置。</param>
    /// <param name="group">cost当天数组。</param>
    private static void ConsumeItems(RoleInfo role, GameConfig config, JsonElement group)
    {
        if (group.ValueKind != JsonValueKind.Array || group.GetArrayLength() == 0)
            return;
        RewardInfo[] costs = RechargePurchaseHelper.ReadRewards(role, group);
        if (costs.Length > 0)
            RewardHelper.Consume(role, config, costs);
    }

    /// <summary>按当天奖励数组发奖，list字段仅用于客户端展示分组。</summary>
    /// <param name="role">独立候选。</param>
    /// <param name="config">固定配置。</param>
    /// <param name="group">rewards当天数组。</param>
    private static void GrantItems(RoleInfo role, GameConfig config, JsonElement group)
    {
        if (group.ValueKind != JsonValueKind.Array || group.GetArrayLength() == 0)
            return;
        RewardInfo[] rewards = RechargePurchaseHelper.ReadRewards(role, group);
        if (rewards.Length > 0)
            RewardHelper.Apply(role, config, rewards);
    }

    /// <summary>仅在发生购买时切换日键，读取状态不产生数据库写入。</summary>
    /// <param name="role">独立候选。</param>
    /// <param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param>
    private static void NormalizeDay(RoleInfo role, GameConfig config, int id)
    {
        if (role.Game.Activities.Progress.GetValueOrDefault($"{id}:day") == Day())
            return;
        // 只清每日次数，终身购买数保留给客户端累计显示。
        foreach (JsonElement row in Rows(config, id))
            role.Game.Activities.Progress[DailyKey(id, Int(row, "index"))] = 0;
        role.Game.Activities.Progress[$"{id}:day"] = Day();
    }

    /// <summary>投影当前UTC+8日的购买次数。</summary>
    /// <param name="role">角色。</param>
    /// <param name="id">活动编号。</param>
    /// <param name="index">档位。</param>
    /// <returns>当日购买数。</returns>
    private static int Daily(RoleInfo role, int id, int index) =>
        role.Game.Activities.Progress.GetValueOrDefault($"{id}:day") == Day()
            ? role.Game.Activities.Progress.GetValueOrDefault(DailyKey(id, index)) : 0;

    /// <summary>生成每日次数键。</summary>
    internal static string DailyKey(int id, int index) => $"{id}:{index}:daily";

    /// <summary>生成终身次数键。</summary>
    internal static string TotalKey(int id, int index) => $"{id}:{index}:total";

    /// <summary>生成UTC+8日键。</summary>
    /// <returns>yyyyMMdd整数。</returns>
    internal static int Day() => int.Parse(DateTime.UtcNow.AddHours(8)
        .ToString("yyyyMMdd", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    /// <summary>对外读取今日已购次数，供其它购买入口复用同一份计数。</summary>
    /// <param name="role">角色。</param><param name="id">活动编号。</param><param name="index">档位。</param>
    /// <returns>当日已购数量。</returns>
    public static int PurchasedDaily(RoleInfo role, int id, int index) => Daily(role, id, index);

    /// <summary>对外读取终身已购次数。</summary>
    /// <param name="role">角色。</param><param name="id">活动编号。</param><param name="index">档位。</param>
    /// <returns>累计购买数量。</returns>
    public static int PurchasedTotal(RoleInfo role, int id, int index) =>
        role.Game.Activities.Progress.GetValueOrDefault(TotalKey(id, index));

    /// <summary>记一次购买：日切后同时累加今日与终身次数，供S25/7「x/y」显示。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param><param name="index">档位。</param>
    public static void Record(RoleInfo role, GameConfig config, int id, int index)
    {
        NormalizeDay(role, config, id);
        int daily = Daily(role, id, index);
        int total = role.Game.Activities.Progress.GetValueOrDefault(TotalKey(id, index));
        role.Game.Activities.Progress[DailyKey(id, index)] = checked(daily + 1);
        role.Game.Activities.Progress[TotalKey(id, index)] = checked(total + 1);
    }

    /// <summary>读取可选整数配置。</summary>
    /// <param name="row">配置行。</param>
    /// <param name="name">字段。</param>
    /// <returns>整数，缺席为零。</returns>
    private static int Int(JsonElement row, string name) => RechargePurchaseHelper.Int(row, name);
}
