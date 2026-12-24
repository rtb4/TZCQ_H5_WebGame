using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 黄金献礼1501 / 冥界献礼2416：十二宫配套的试炼令礼包，是黄金试炼令360106
/// 与冥王试炼令360118 在原表里唯一的购买渠道（ActivityType2Config 里的五档礼包）。
/// 档1 是灵符(33)直购档，档2~5 是 payId 充值档，全档按 dayCount 每日限购。
/// </summary>
/// <remarks>
/// 档1 原表 cost 999999 灵符、送 360106/360118×10，每日 10 次；
/// 档2~5 分别 payId 12/17/311/312，param 1501002~1501005、2416002~2416005
/// 已在 RechargePullConf 登记，由充值直购发货，这里只补购买数回写。
/// </remarks>
internal static class TrialTokenGiftHelper
{
    /// <summary>本批接通的试炼令礼包：1501黄金献礼、2416冥界献礼。</summary>
    internal static readonly int[] Ids = [1501, 2416];

    /// <summary>入口系统号，与 ActivityBtnConfig.openLevel 一致。</summary>
    private const int OpenSystem = 602;

    /// <summary>与其它 type2 活动隔离的计数键前缀。</summary>
    private const string Prefix = "trial-gift";

    /// <summary>是否为试炼令礼包活动。</summary>
    /// <param name="id">活动编号。</param><returns>1501或2416时为真。</returns>
    internal static bool IsSupported(int id) => Array.IndexOf(Ids, id) >= 0;

    /// <summary>读取该活动的 ActivityType2Config 档位表；缺失时返回未定义值。</summary>
    /// <param name="config">固定配置。</param><param name="id">活动编号。</param><returns>1..N档配置对象。</returns>
    internal static JsonElement Rows(GameConfig config, int id) =>
        config.TryEntry("ActivityType2Config", id,
            out JsonElement rows) && rows.ValueKind == JsonValueKind.Object ? rows : default;

    /// <summary>档位数量，客户端 type2 正文的档数 short 必须与之一致。</summary>
    /// <param name="config">固定配置。</param><param name="id">活动编号。</param><returns>配置档数。</returns>
    internal static int TierCount(GameConfig config, int id)
    {
        JsonElement rows = Rows(config, id);
        return rows.ValueKind == JsonValueKind.Object ? rows.EnumerateObject().Count() : 0;
    }

    /// <summary>活动是否向该角色开放：已过开服首日、系统602已开且配置存在。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定配置。</param><param name="id">活动编号。</param>
    /// <returns>可展示且可购买时为真。</returns>
    internal static bool IsOpen(RoleInfo role, GameConfig config, int id) =>
        IsSupported(id) && role.PersonalOpenDay >= 1 && TierCount(config, id) > 0 &&
        role.Game.OpenSystems.Contains(OpenSystem);

    /// <summary>按 UTC+8 自然日重复开放，正文起止用于客户端倒计时。</summary>
    /// <param name="role">权威角色。</param><returns>今日零点与明日零点 Unix 秒。</returns>
    internal static (int Start, int End) Times(RoleInfo role)
    {
        _ = role;
        DateTimeOffset today = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8));
        DateTimeOffset origin = new(today.Date, today.Offset);
        return (checked((int)origin.ToUnixTimeSeconds()), checked((int)origin.AddDays(1).ToUnixTimeSeconds()));
    }

    /// <summary>按档位购买灵符档；payId 充值档拒绝在此结算。</summary>
    /// <param name="role">独立购买候选。</param><param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param><param name="index">一基档位号。</param>
    internal static void Buy(RoleInfo role, GameConfig config, int id, int index)
    {
        if (!IsOpen(role, config, id))
            throw new GameplayException("该试炼令礼包尚未开放。");
        JsonElement row = Row(config, id, index);
        ValidateLimits(role, id, row, index);
        if (!row.TryGetProperty("cost", out JsonElement cost) || cost.ValueKind != JsonValueKind.Object)
        {
            if (CombatEffectHelper.Number(row, "payId", 0) > 0)
                throw new GameplayException("该档位为充值礼包，请通过充值入口购买。");
            throw new InvalidDataException("试炼令礼包档位缺少可结算的货币消耗。");
        }
        int currency = CombatEffectHelper.Number(cost, "id", 0);
        int amount = CombatEffectHelper.Number(cost, "count", 0);
        if (currency <= 0 || amount <= 0)
            throw new InvalidDataException("试炼令礼包档位缺少可结算的货币消耗。");
        if (!row.TryGetProperty("rewards", out JsonElement rewards) || rewards.ValueKind != JsonValueKind.Array ||
            rewards.GetArrayLength() == 0)
            throw new InvalidDataException("试炼令礼包档位缺少奖励配置。");
        // 先整批扣费再发奖，同一候选内失败整体回滚。
        RewardHelper.Consume(role, config,
            [new RewardInfo(CombatEffectHelper.Number(cost, "type", 0), currency, amount)]);
        RewardHelper.Apply(role, config, RewardHelper.Read(rewards));
        Record(role, config, id, index);
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("activity-purchase", id));
    }

    /// <summary>充值档购买校验：按 param 还原活动与档位，核对 payId 与限购，买满直接拒绝。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定配置。</param>
    /// <param name="param">业务参数，形如1000*活动号+档位。</param><param name="payId">支付编号。</param>
    internal static void ValidateRechargePurchase(RoleInfo role, GameConfig config, int param, int payId)
    {
        if (!TryTier(config, param, payId, out int id, out int index, out JsonElement row))
            return;
        if (!IsOpen(role, config, id))
            throw new GameplayException("该试炼令礼包尚未开放。");
        ValidateLimits(role, id, row, index);
    }

    /// <summary>充值档发货后回写购买数，面板按钮状态才会变灰。</summary>
    /// <param name="role">事务候选角色。</param><param name="config">固定配置。</param>
    /// <param name="param">业务参数，形如1000*活动号+档位。</param><param name="payId">支付编号。</param>
    internal static void MarkRechargePurchase(RoleInfo role, GameConfig config, int param, int payId)
    {
        if (!TryTier(config, param, payId, out int id, out int index, out _))
            return;
        Record(role, config, id, index);
    }

    /// <summary>编码 type2 初始正文：档数 short + 每档七项 + 末尾两项汇总。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param><param name="writer">S25/7 正文写入器。</param>
    internal static void WriteState(RoleInfo role, GameConfig config, int id, GameByteWriter writer)
    {
        int tiers = TierCount(config, id);
        writer.Short((short)tiers);
        for (int index = 1; index <= tiers; index++)
        {
            writer.Int(Lifetime(role, id, index));
            writer.Int(0);
            writer.Int(0);
            writer.Int(0);
            writer.Int(0);
            writer.Int(Daily(role, id, index));
            writer.Int(0);
        }
        writer.Int(0);
        writer.Int(0);
    }

    /// <summary>编码 25/2 回执：short 档位 + 五项购买数。</summary>
    /// <param name="role">已提交角色。</param><param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param><param name="writer">回执写入器。</param><param name="index">本次购买档位。</param>
    internal static void WriteChange(RoleInfo role, GameConfig config, int id, GameByteWriter writer, int index)
    {
        _ = config;
        writer.Short((short)index);
        writer.Int(Lifetime(role, id, index));
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
    }

    /// <summary>累计一次购买：写当日标识、当日数、终身数。</summary>
    /// <param name="role">事务候选角色。</param><param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param><param name="index">档位。</param>
    private static void Record(RoleInfo role, GameConfig config, int id, int index)
    {
        _ = config;
        ActivityStateInfo state = role.Game.Activities;
        // 先按日键归零再累加：否则跨日后 Daily() 会把昨天的计数当成今天，买一档其余档全部变已购。
        ActivityDailyReset.Normalize(state, DayKey(id), $"{Prefix}:{id}:");
        state.Progress[Key(id, index, "daily")] = Daily(role, id, index) + 1;
        state.Progress[Key(id, index, "total")] = Lifetime(role, id, index) + 1;
    }

    /// <summary>按 param 还原活动号、档位与配置行，payId 不自洽时返回假。</summary>
    /// <param name="config">固定配置。</param><param name="param">业务参数。</param><param name="payId">支付编号。</param>
    /// <param name="id">还原出的活动号。</param><param name="index">还原出的档位。</param><param name="row">档位配置。</param>
    /// <returns>命中本活动档位且 payId 一致时为真。</returns>
    private static bool TryTier(GameConfig config, int param, int payId, out int id, out int index, out JsonElement row)
    {
        row = default;
        id = param / 1000;
        index = param % 1000;
        if (!IsSupported(id) || index <= 0)
            return false;
        JsonElement rows = Rows(config, id);
        if (rows.ValueKind != JsonValueKind.Object ||
            !rows.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out row) ||
            row.ValueKind != JsonValueKind.Object)
            return false;
        return CombatEffectHelper.Number(row, "payId", 0) == payId;
    }

    /// <summary>校验每日限购 dayCount 与终身限购 count。</summary>
    /// <param name="role">权威角色。</param><param name="id">活动编号。</param>
    /// <param name="row">档位配置。</param><param name="index">档位。</param>
    private static void ValidateLimits(RoleInfo role, int id, JsonElement row, int index)
    {
        int dayCount = CombatEffectHelper.Number(row, "dayCount", 0);
        if (dayCount > 0 && Daily(role, id, index) >= dayCount)
            throw new GameplayException("该档位今日购买次数已用完。");
        int lifetimeLimit = CombatEffectHelper.Number(row, "count", 0);
        if (lifetimeLimit > 0 && Lifetime(role, id, index) >= lifetimeLimit)
            throw new GameplayException("该档位已达购买上限。");
    }

    /// <summary>读取准确档位；配置缺失时拒绝，不返回默认行。</summary>
    /// <param name="config">固定配置。</param><param name="id">活动编号。</param><param name="index">一基档位号。</param>
    /// <returns>该档配置对象。</returns>
    private static JsonElement Row(GameConfig config, int id, int index)
    {
        JsonElement rows = Rows(config, id);
        if (index <= 0 || rows.ValueKind != JsonValueKind.Object ||
            !rows.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object)
            throw new GameplayException("试炼令礼包档位不存在。");
        return row;
    }

    /// <summary>终身购买数，跨日不清零。</summary>
    private static int Lifetime(RoleInfo role, int id, int index) =>
        Math.Max(0, role.Game.Activities.Progress.GetValueOrDefault(Key(id, index, "total")));

    /// <summary>当日购买数，跨日读取为零，不依赖先写库。</summary>
    private static int Daily(RoleInfo role, int id, int index) =>
        role.Game.Activities.Progress.GetValueOrDefault(DayKey(id)) == Day()
            ? Math.Max(0, role.Game.Activities.Progress.GetValueOrDefault(Key(id, index, "daily"))) : 0;

    /// <summary>生成 UTC+8 自然日持久标识。</summary><returns>yyyyMMdd 整数。</returns>
    private static int Day() => int.Parse(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8))
        .ToString("yyyyMMdd", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    private static string DayKey(int id) => $"{Prefix}:{id}:day";

    private static string Key(int id, int index, string kind) => $"{Prefix}:{id}:{index}:{kind}";
}
