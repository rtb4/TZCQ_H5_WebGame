using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 沉默庆典「庆典礼包」（活动2403/2424，ActivityConfig.activityType=2、timeType=3）
/// 与绿茵争锋「绿茵献礼」（活动2602，activityType=2、timeType=1）。
/// 都是客户端ActivityType2Data的灵符/直购混合礼包：前几档用灵符33购买，
/// 后续档位带payId，由RechargePullConf的type1直购入口购买。这里维护活动列表状态、
/// 灵符购买的权威校验与计数；直购档的发货仍由RechargePullGiftHelper完成，但购买次数
/// 必须回写本Helper，否则面板寿命/每日限购会一直显示为零。
/// </summary>
internal static class CelebrationGiftHelper
{
    /// <summary>本服接通的庆典礼包活动号。</summary>
    public static readonly int[] Ids = [2403, 2424, 2602];

    /// <summary>绿茵争锋「绿茵献礼」活动号：单档期，不参与2403/2424的49天接档。</summary>
    private const int GreenPitchId = 2602;

    /// <summary>活动入口共用系统号，与ActivityConfig[2403/2424].openLevel一致。</summary>
    private const int OpenSystem = 602;

    /// <summary>接档周期天数：2403 的 startTime 第49天与 2424 的第2天构成同一轮。</summary>
    private const int SlotDays = 49;

    /// <summary>
    /// 2403/2424 是同一个「庆典礼包」页签的两个档期（2424 第2天开档、2403 第49天开档，
    /// endTime 都是下一档开始），原服任一时刻只会出现一个页签。这里按 49 天一轮接档，
    /// 否则客户端会同时渲染两个同名「庆典礼包」页签。
    /// </summary>
    /// <param name="role">角色事实。</param><param name="id">活动编号。</param>
    /// <returns>该档期当前应展示时为真。</returns>
    private static bool InSlot(RoleInfo role, int id)
    {
        // 2602绿茵献礼只有一个档期，原表2026.6.29~7.22是绝对期次，本地按系统602常开。
        if (id == GreenPitchId)
            return true;
        int slot = Math.Max(1, role.PersonalOpenDay) % SlotDays;
        return id == 2403 ? slot == 0 : slot != 0;
    }

    /// <summary>是否为已接通的庆典礼包活动。</summary>
    /// <param name="id">活动编号。</param><returns>2403、2424或2602时为真。</returns>
    public static bool IsSupported(int id) => Array.IndexOf(Ids, id) >= 0;

    /// <summary>角色是否可以读取并购买该庆典活动礼包。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param><returns>档期开放、已过首日、商城系统已开且配置存在时为真。</returns>
    public static bool IsOpen(RoleInfo role, GameConfig config, int id)
    {
        if (!IsSupported(id) || role.PersonalOpenDay < 1 || TierCount(config, id) <= 0 || !InSlot(role, id))
            return false;
        JsonElement entry = config.Entry("ActivityConfig", id);
        if (CombatEffectHelper.Number(entry, "activityType") != 2)
            return false;
        int openLevel = CombatEffectHelper.Number(entry, "openLevel", OpenSystem);
        return openLevel <= 0 || role.Game.OpenSystems.Contains(openLevel);
    }

    /// <summary>按UTC+8自然日循环开放，给客户端一个明确的当日倒计时窗口。</summary>
    /// <param name="role">权威角色。</param><returns>今日零点与明日零点Unix秒。</returns>
    public static (int Start, int End) Times(RoleInfo role)
    {
        _ = role;
        DateTimeOffset today = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8));
        DateTimeOffset origin = new(today.Date, today.Offset);
        return (checked((int)origin.ToUnixTimeSeconds()), checked((int)origin.AddDays(1).ToUnixTimeSeconds()));
    }

    /// <summary>按客户端type2布局写入活动初始状态。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param><param name="writer">S25/7正文写入器。</param>
    public static void WriteState(RoleInfo role, GameConfig config, int id, GameByteWriter writer)
    {
        JsonElement[] rows = OrderedRows(config, id);
        writer.Short((short)Math.Min(rows.Length, short.MaxValue));
        foreach (JsonElement row in rows.Take(short.MaxValue))
        {
            int index = CombatEffectHelper.Number(row, "index");
            writer.Int(Lifetime(role, id, index));
            writer.Int(0); // 本服购买数
            writer.Int(0); // 全服购买数
            writer.Int(0); // 全服奖励领取标记
            writer.Int(0); // 砍价进度
            writer.Int(Daily(role, id, index));
            writer.Int(0); // 行会购买数
        }
        writer.Int(0); // sumRMB：本服灵符档不需要真充累计
        writer.Int(0); // trueByIndex
    }

    /// <summary>按客户端ActivityType2Data.update布局写入25/2购买回执。</summary>
    /// <param name="role">已提交角色。</param><param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param><param name="writer">回执写入器。</param>
    /// <param name="index">本次购买档位。</param>
    public static void WriteChange(RoleInfo role, GameConfig config, int id, GameByteWriter writer, int index)
    {
        // 客户端 ActivityType2Data.update 只读 short 档位 + 5 个 int（终身购买数、本服购买数、
        // 全服购买数、全服奖励标记、砍价进度）。此前多写 1 个 int，尾部多余字段会串到下一段解析。
        writer.Short((short)index);
        writer.Int(Lifetime(role, id, index));
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
    }

    /// <summary>用灵符33购买庆典礼包档位，全部校验与发货在同一事务候选内完成。</summary>
    /// <param name="role">独立购买候选。</param><param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param><param name="index">一基档位号。</param>
    public static void Buy(RoleInfo role, GameConfig config, int id, int index)
    {
        RequireOpen(role, config, id);
        JsonElement row = Row(config, id, index);
        ValidateLimits(role, config, id, row);
        if (!row.TryGetProperty("cost", out JsonElement cost) ||
            CombatEffectHelper.Number(cost, "id") <= 0 ||
            CombatEffectHelper.Number(cost, "count") <= 0)
            throw new GameplayException("该档位为充值礼包，请通过充值入口购买。");
        if (!row.TryGetProperty("rewards", out JsonElement rewards) || rewards.ValueKind != JsonValueKind.Array ||
            rewards.GetArrayLength() == 0)
            throw new InvalidDataException("庆典礼包档位缺少奖励配置。");
        RewardHelper.Consume(role, config, [new RewardInfo(CombatEffectHelper.Number(cost, "type"),
            CombatEffectHelper.Number(cost, "id"), CombatEffectHelper.Number(cost, "count"))]);
        RewardHelper.Apply(role, config, RewardHelper.Read(rewards));
        string giftName = row.TryGetProperty("giftName", out JsonElement name) ? name.GetString() ?? "" : "";
        MarkBought(role, config, id, index, 0);
        // 客户端列表的"购买/已购"完全由25/2回执里的档位购买数驱动，排查购买后不置灰时必须能看到实际档位。
        // 同时打印本服配置里该档位的名字：客户端请求的档位号与本服配置名字对不上时，
        // 说明客户端读的活动表与本服下发不是同一版本，买的东西和显示的东西不是同一档。
        UIMessage.SendLogger($"庆典礼包：灵符档购买 活动{id} 档位{index}（本服配置：{giftName}），" +
            $"累计{Lifetime(role, id, index)}次，今日{Daily(role, id, index)}次。");
    }

    /// <summary>type1直购参数是否命中本服接通的庆典礼包档位。</summary>
    /// <param name="config">固定配置。</param><param name="type">充值分组。</param>
    /// <param name="param">RechargePullConf.params键。</param>
    /// <returns>type1且能还原为2403/2424的实际档位时为真。</returns>
    public static bool IsProduct(GameConfig config, int type, int param) =>
        type == 1 && TryResolve(config, param, out _, out _);

    /// <summary>直购购买前校验活动开放、支付编号、每日与终身限购。</summary>
    /// <param name="role">权威角色或独立候选。</param><param name="config">固定配置。</param>
    /// <param name="param">直购业务参数。</param><param name="payId">支付编号。</param>
    public static void ValidateRechargePurchase(RoleInfo role, GameConfig config, int param, int payId)
    {
        if (!TryResolve(config, param, out int id, out int index))
            return;
        RequireOpen(role, config, id);
        JsonElement row = Row(config, id, index);
        if (CombatEffectHelper.Number(row, "payId") != payId)
            throw new GameplayException("庆典礼包档位与支付编号不匹配。");
        ValidateLimits(role, config, id, row);
    }

    /// <summary>直购发货后回写活动购买次数与累计金额，使客户端可立即刷新按钮状态。</summary>
    /// <param name="role">事务候选角色。</param><param name="config">固定配置。</param>
    /// <param name="param">直购业务参数。</param><param name="payId">支付编号。</param>
    /// <returns>确实命中并回写庆典档位时为真。</returns>
    public static bool MarkRechargePurchase(RoleInfo role, GameConfig config, int param, int payId)
    {
        if (!TryResolve(config, param, out int id, out int index))
            return false;
        JsonElement row = Row(config, id, index);
        if (CombatEffectHelper.Number(row, "payId") != payId)
            return false;
        int rmb = 0;
        if (config.TryEntry("RechargeListConfig", payId,
                out JsonElement price))
            rmb = CombatEffectHelper.Number(price, "rmb");
        MarkBought(role, config, id, index, rmb);
        // 直购与灵符档共用同一份终身/每日计数，回写后打一行便于区分是哪条链路加的次数，
        // 排查“买一个礼包其它礼包也变已购买”时必须能看到实际档位与累计值。
        UIMessage.SendLogger($"庆典礼包：直购档回写 活动{id} 档位{index} 支付{payId} 金额{rmb}，" +
            $"累计{Lifetime(role, id, index)}次，今日{Daily(role, id, index)}次。");
        return true;
    }

    /// <summary>把1000*活动号+档位的直购参数还原为活动与档位。</summary>
    /// <param name="config">固定配置。</param><param name="param">直购参数。</param>
    /// <param name="id">活动编号。</param><param name="index">档位。</param>
    /// <returns>属于已接通活动且档位配置存在时为真。</returns>
    private static bool TryResolve(GameConfig config, int param, out int id, out int index)
    {
        id = 0;
        index = 0;
        if (param < 1000 || param % 1000 <= 0)
            return false;
        int candidate = param / 1000;
        if (!IsSupported(candidate))
            return false;
        JsonElement rows = Rows(config, candidate);
        if (rows.ValueKind != JsonValueKind.Object ||
            !rows.TryGetProperty((param % 1000).ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object || CombatEffectHelper.Number(row, "Id") != candidate ||
            CombatEffectHelper.Number(row, "index") != param % 1000)
            return false;
        id = candidate;
        index = param % 1000;
        return true;
    }

    /// <summary>统一校验每日与终身限购，不检查客户端表现条件。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param><param name="row">档位配置。</param>
    private static void ValidateLimits(RoleInfo role, GameConfig config, int id, JsonElement row)
    {
        _ = config;
        int index = CombatEffectHelper.Number(row, "index");
        int dayCount = CombatEffectHelper.Number(row, "dayCount");
        if (dayCount <= 0)
            throw new GameplayException("该档位未配置每日限购次数。");
        if (Daily(role, id, index) >= dayCount)
            throw new GameplayException("该档位今日购买次数已用完。");
        int lifetimeLimit = CombatEffectHelper.Number(row, "count");
        if (lifetimeLimit > 0 && Lifetime(role, id, index) >= lifetimeLimit)
            throw new GameplayException("该档位已达购买上限。");
    }

    /// <summary>记录一次购买事实；rmb为直购金额，灵符档传0。</summary>
    /// <param name="role">事务候选角色。</param><param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param><param name="index">档位。</param><param name="rmb">真充金额。</param>
    private static void MarkBought(RoleInfo role, GameConfig config, int id, int index, int rmb)
    {
        ActivityStateInfo state = role.Game.Activities;
        // 先按日键归零再累加：否则跨日后 Daily() 会把昨天的计数当成今天，买一档其余档全部变已购。
        ActivityDailyReset.Normalize(state, $"{id}:day", $"{id}:");
        state.Progress[Key(id, index, "daily")] = Daily(role, id, index) + 1;
        state.Progress[Key(id, index, "total")] = Lifetime(role, id, index) + 1;
        if (rmb > 0)
        {
            string rmbKey = $"{id}:rmb";
            state.Progress[rmbKey] = checked(state.Progress.GetValueOrDefault(rmbKey) + rmb);
        }
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("activity-purchase", id));
    }

    /// <summary>拒绝未开放或配置错误的操作，不让灵符购买绕过活动入口。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param>
    private static void RequireOpen(RoleInfo role, GameConfig config, int id)
    {
        if (!IsOpen(role, config, id))
            throw new GameplayException("该礼包活动尚未开放。");
    }

    /// <summary>读取档位对象，不存在时拒绝。</summary>
    /// <param name="config">固定配置。</param><param name="id">活动编号。</param>
    /// <param name="index">一基档位。</param><returns>真实配置行。</returns>
    private static JsonElement Row(GameConfig config, int id, int index)
    {
        if (index <= 0 || !TryRow(config, id, index, out JsonElement row))
            throw new GameplayException("庆典礼包档位不存在。");
        return row;
    }

    private static bool TryRow(GameConfig config, int id, int index, out JsonElement row)
    {
        row = default;
        JsonElement rows = Rows(config, id);
        return rows.ValueKind == JsonValueKind.Object &&
            rows.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out row) &&
            row.ValueKind == JsonValueKind.Object;
    }

    private static JsonElement Rows(GameConfig config, int id) =>
        config.TryEntry("ActivityType2Config", id,
            out JsonElement rows) && rows.ValueKind == JsonValueKind.Object ? rows : default;

    private static JsonElement[] OrderedRows(GameConfig config, int id)
    {
        JsonElement rows = Rows(config, id);
        if (rows.ValueKind != JsonValueKind.Object)
            return [];
        return [.. rows.EnumerateObject().Select(pair => pair.Value)
            .OrderBy(item => CombatEffectHelper.Number(item, "index"))];
    }

    private static int TierCount(GameConfig config, int id) => OrderedRows(config, id).Length;

    private static int Lifetime(RoleInfo role, int id, int index) =>
        Math.Max(0, role.Game.Activities.Progress.GetValueOrDefault(Key(id, index, "total")));

    private static int Daily(RoleInfo role, int id, int index) =>
        role.Game.Activities.Progress.GetValueOrDefault($"{id}:day") == Day()
            ? Math.Max(0, role.Game.Activities.Progress.GetValueOrDefault(Key(id, index, "daily"))) : 0;

    private static int Day() => int.Parse(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8))
        .ToString("yyyyMMdd", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    private static string Key(int id, int index, string kind) =>
        $"{id}:{index}:{kind}";
}
