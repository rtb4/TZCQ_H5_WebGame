using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 十二大陆-龙宫好礼（活动49，ActivityConfig.timeType=3、activityType=2、openLevel=662）。
/// 六档用灵符33购买，每档每日限购dayCount次，奖励第一项即龙鳞罗盘360000，
/// 客户端GainItemConfig[1173]把它标注为本活动的唯一产出途径。
/// </summary>
internal static class DragonPalaceGiftHelper
{
    /// <summary>活动编号，也是25/2请求正文里的id。</summary>
    public const int Id = 49;

    /// <summary>入口系统号，与ActivityConfig[49].openLevel一致（662=龙宫秘宝）。</summary>
    public const int OpenSystem = 662;

    /// <summary>进度键前缀，与其他活动隔离。</summary>
    private const string Prefix = "49";

    /// <summary>读取六档配置对象；缺失时返回未定义值。</summary>
    /// <param name="config">固定配置。</param><returns>1至6档配置。</returns>
    public static JsonElement Rows(GameConfig config) =>
        config.TryEntry("ActivityType2Config", Id,
            out JsonElement rows) && rows.ValueKind == JsonValueKind.Object ? rows : default;

    /// <summary>档位数量，客户端type2正文的short前缀与逐档七项必须与之一致。</summary>
    /// <param name="config">固定配置。</param><returns>配置档数。</returns>
    public static int TierCount(GameConfig config)
    {
        JsonElement rows = Rows(config);
        return rows.ValueKind == JsonValueKind.Object ? rows.EnumerateObject().Count() : 0;
    }

    /// <summary>活动是否向该角色开放：已过开服首日且已开启龙宫秘宝系统。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定配置。</param>
    /// <returns>可展示且可购买时为真。</returns>
    public static bool IsOpen(RoleInfo role, GameConfig config) =>
        role.PersonalOpenDay >= 1 && role.Game.OpenSystems.Contains(OpenSystem) && TierCount(config) > 0;

    /// <summary>本活动按UTC+8自然日重复开放，正文起止用于客户端倒计时。</summary>
    /// <param name="role">权威角色。</param><returns>今日零点与明日零点Unix秒。</returns>
    public static (int Start, int End) Times(RoleInfo role)
    {
        _ = role;
        DateTimeOffset today = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8));
        DateTimeOffset origin = new(today.Date, today.Offset);
        return (checked((int)origin.ToUnixTimeSeconds()), checked((int)origin.AddDays(1).ToUnixTimeSeconds()));
    }

    /// <summary>按档位购买：校验每日次数与灵符余额后一次性扣费发奖。</summary>
    /// <param name="role">独立购买候选。</param><param name="config">固定配置。</param>
    /// <param name="index">一基档位号。</param>
    public static void Buy(RoleInfo role, GameConfig config, int index)
    {
        if (!IsOpen(role, config))
            throw new GameplayException("龙宫好礼尚未开放。");
        JsonElement row = Row(config, index);
        if (Int(row, "Id") != Id || Int(row, "index") != index)
            throw new GameplayException("龙宫好礼档位配置无效。");
        int dayCount = Int(row, "dayCount");
        if (dayCount <= 0)
            throw new GameplayException("该档位未配置每日限购次数。");
        if (Daily(role, index) >= dayCount)
            throw new GameplayException("该档位今日购买次数已用完。");
        // count是终身限购（六档均未配置），有值时同样不能超过。
        int lifetimeLimit = Int(row, "count");
        if (lifetimeLimit > 0 && Lifetime(role, index) >= lifetimeLimit)
            throw new GameplayException("该档位已达购买上限。");
        // 第5/6档只配置payId（322/323），属于真实充值档，不能按灵符直购结算。
        if (!row.TryGetProperty("cost", out JsonElement cost))
        {
            if (Int(row, "payId") > 0)
                throw new GameplayException("该档位为充值礼包，请通过充值入口购买。");
            throw new InvalidDataException("龙宫好礼档位缺少可结算的货币消耗。");
        }
        if (Int(cost, "id") <= 0 || Int(cost, "count") <= 0)
            throw new InvalidDataException("龙宫好礼档位缺少可结算的货币消耗。");
        if (!row.TryGetProperty("rewards", out JsonElement rewards) || rewards.ValueKind != JsonValueKind.Array ||
            rewards.GetArrayLength() == 0)
            throw new InvalidDataException("龙宫好礼档位缺少奖励配置。");
        // 先整批扣费再发奖；同一候选内失败会整体回滚，不会只扣钱不发物。
        RewardHelper.Consume(role, config,
            [new RewardInfo(Int(cost, "type"), Int(cost, "id"), Int(cost, "count"))]);
        RewardHelper.Apply(role, config, RewardHelper.Read(rewards));
        ActivityStateInfo state = role.Game.Activities;
        // 先按日键归零再累加：否则跨日后 Daily() 会把昨天的计数当成今天，买一档其余档全部变已购。
        ActivityDailyReset.Normalize(state, $"{Prefix}:day", $"{Prefix}:");
        state.Progress[Key(index, "daily")] = Daily(role, index) + 1;
        state.Progress[Key(index, "total")] = Lifetime(role, index) + 1;
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("activity-purchase", Id));
    }

    /// <summary>编码type2初始正文：档数short，每档终身/本服/全服/全服奖励/砍价/每日/行会七项，再补两项汇总。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定配置。</param>
    /// <param name="writer">S25/7正文写入器。</param>
    public static void WriteState(RoleInfo role, GameConfig config, GameByteWriter writer)
    {
        int tiers = TierCount(config);
        writer.Short((short)tiers);
        for (int index = 1; index <= tiers; index++)
        {
            _ = Row(config, index);
            writer.Int(Lifetime(role, index));
            writer.Int(0);
            writer.Int(0);
            writer.Int(0);
            writer.Int(0);
            writer.Int(Daily(role, index));
            writer.Int(0);
        }
        // 客户端ActivityType2Data.init最后读sumRMB与trueByIndex；本活动六档needRecharge=0，均为零。
        writer.Int(0);
        writer.Int(0);
    }

    /// <summary>编码25/2回执数据：ActivityType2Data.update读short档位与五项购买数。</summary>
    /// <param name="role">已提交角色。</param><param name="config">固定配置。</param>
    /// <param name="writer">回执写入器。</param><param name="index">本次购买档位。</param>
    public static void WriteChange(RoleInfo role, GameConfig config, GameByteWriter writer, int index)
    {
        _ = config;
        writer.Short((short)index);
        writer.Int(Lifetime(role, index));
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
    }

    /// <summary>读取准确档位；配置缺失时拒绝，不返回默认行。</summary>
    /// <param name="config">固定配置。</param><param name="index">一基档位号。</param>
    /// <returns>该档配置对象。</returns>
    private static JsonElement Row(GameConfig config, int index)
    {
        JsonElement rows = Rows(config);
        if (index <= 0 || rows.ValueKind != JsonValueKind.Object ||
            !rows.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object)
            throw new GameplayException("龙宫好礼档位不存在。");
        return row;
    }

    /// <summary>终身购买数，跨日不清零。</summary>
    /// <param name="role">角色事实。</param><param name="index">档位。</param><returns>已购买数量。</returns>
    private static int Lifetime(RoleInfo role, int index) =>
        Math.Max(0, role.Game.Activities.Progress.GetValueOrDefault(Key(index, "total")));

    /// <summary>当日购买数，跨日读取为零，不依赖先写库。</summary>
    /// <param name="role">角色事实。</param><param name="index">档位。</param><returns>今日已购买数量。</returns>
    private static int Daily(RoleInfo role, int index) =>
        role.Game.Activities.Progress.GetValueOrDefault($"{Prefix}:day") == Day()
            ? Math.Max(0, role.Game.Activities.Progress.GetValueOrDefault(Key(index, "daily"))) : 0;

    /// <summary>生成UTC+8自然日持久标识。</summary><returns>yyyyMMdd整数。</returns>
    private static int Day() => int.Parse(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8))
        .ToString("yyyyMMdd", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    /// <summary>本活动独立计数键。</summary><param name="index">档位。</param>
    /// <param name="kind">计数种类。</param><returns>不与18等type2活动冲突的键。</returns>
    private static string Key(int index, string kind) => $"{Prefix}:{index}:{kind}";

    /// <summary>读取可选整数字段。</summary><param name="row">配置行。</param>
    /// <param name="name">字段名。</param><returns>整数，缺席时为零。</returns>
    private static int Int(JsonElement row, string name) =>
        CombatEffectHelper.Number(row, name, 0);
}
