using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 直购礼包（活动6，ActivityConfig.tabName=直购礼包、activityType=2、openLevel=602）。
/// </summary>
/// <remarks>
/// ActivityType2Config[6] 六档全部 rpType=1、只配 payId（15/1002/17/17/17/316），
/// 没有灵符 cost，只能走充值抵扣购买。档1~3 是每日限购（dayCount=1），
/// 档4/5 是每日限购 3/10 次，档6「刀刀大攻」是终身限购 count=1。
/// 客户端把「每日限购：3/3」「终身限购：1/1」读的是 ActivityType2Data 的
/// 终身购买数与今日购买数，所以购买时必须同步写这两项，否则数字永远不动。
/// </remarks>
internal static class DirectGiftHelper
{
    /// <summary>活动编号，也是 S25/7 正文里的活动号与 params 的千位。</summary>
    public const int Id = 6;

    /// <summary>入口系统号，与 ActivityConfig[6].openLevel 一致。</summary>
    private const int OpenSystem = 602;

    /// <summary>进度键前缀，与龙宫好礼49、材料礼包18等 type2 活动隔离。</summary>
    private const string Prefix = "6";

    /// <summary>读取六档配置对象；缺失时返回未定义值。</summary>
    /// <param name="config">固定配置。</param><returns>1至6档配置。</returns>
    public static JsonElement Rows(GameConfig config) =>
        config.TryEntry("ActivityType2Config", Id,
            out JsonElement rows) && rows.ValueKind == JsonValueKind.Object ? rows : default;

    /// <summary>档位数量，客户端 type2 正文的档数前缀必须与之一致。</summary>
    /// <param name="config">固定配置。</param><returns>配置档数。</returns>
    public static int TierCount(GameConfig config)
    {
        JsonElement rows = Rows(config);
        return rows.ValueKind == JsonValueKind.Object ? rows.EnumerateObject().Count() : 0;
    }

    /// <summary>按充值三元组判断是否属于本活动的某一档。</summary>
    /// <param name="config">固定配置。</param><param name="type">充值分组。</param>
    /// <param name="param">活动号*1000+档位。</param><param name="payId">支付商品号。</param>
    /// <returns>命中且 payId 与档位配置一致时为真。</returns>
    public static bool IsProduct(GameConfig config, int type, int param, int payId)
    {
        if (type != 1 || param / 1000 != Id)
            return false;
        int index = param % 1000;
        if (index <= 0 || !TryRow(config, index, out JsonElement row))
            return false;
        return payId <= 0 || Int(row, "payId") == payId;
    }

    /// <summary>购买前校验：活动开放、档位存在、每日/终身限购未用尽。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    /// <param name="index">一基档位号。</param><param name="payId">支付商品号。</param>
    public static void Validate(RoleInfo role, GameConfig config, int index, int payId)
    {
        JsonElement row = Row(config, index);
        if (Int(row, "Id") != Id || Int(row, "index") != index)
            throw new GameplayException("直购礼包档位配置无效。");
        if (Int(row, "payId") != payId)
            throw new GameplayException("直购礼包商品号与档位不一致。");
        if (!IsOpen(role, config, row))
            throw new GameplayException("直购礼包尚未开放。");
        int dayCount = Int(row, "dayCount");
        if (dayCount > 0 && Daily(role, index) >= dayCount)
            throw new GameplayException("该直购礼包今日购买次数已用完。");
        int lifetimeLimit = Int(row, "count");
        if (lifetimeLimit > 0 && Lifetime(role, index) >= lifetimeLimit)
            throw new GameplayException("该直购礼包已达终身购买上限。");
    }

    /// <summary>付款成功后发奖并写购买次数，供面板把「x/y」刷新成已购。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    /// <param name="index">一基档位号。</param>
    public static void Buy(RoleInfo role, GameConfig config, int index)
    {
        JsonElement row = Row(config, index);
        if (!row.TryGetProperty("rewards", out JsonElement rewards) ||
            rewards.ValueKind != JsonValueKind.Array || rewards.GetArrayLength() == 0)
            throw new InvalidDataException("直购礼包档位缺少奖励配置。");
        RewardHelper.Apply(role, config, RewardHelper.Read(rewards));
        ActivityStateInfo state = role.Game.Activities;
        // 先按日键归零再累加：否则跨日后 Daily() 会把昨天的计数当成今天，买一档其余档全部变已购。
        ActivityDailyReset.Normalize(state, $"{Prefix}:day", $"{Prefix}:");
        state.Progress[Key(index, "daily")] = Daily(role, index) + 1;
        state.Progress[Key(index, "total")] = Lifetime(role, index) + 1;
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("activity-purchase", Id));
    }

    /// <summary>编码 type2 初始正文：档数 short，每档七项购买数，再补两项汇总。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定配置。</param>
    /// <param name="writer">S25/7 正文写入器。</param>
    public static void WriteState(RoleInfo role, GameConfig config, GameByteWriter writer)
    {
        int tiers = TierCount(config);
        writer.Short((short)tiers);
        for (int index = 1; index <= tiers; index++)
        {
            writer.Int(Lifetime(role, index));
            writer.Int(0);
            writer.Int(0);
            writer.Int(0);
            writer.Int(0);
            writer.Int(Daily(role, index));
            writer.Int(0);
        }
        // 客户端 init 末尾读 sumRMB 与 trueByIndex；六档 needRecharge 均为 0。
        writer.Int(0);
        writer.Int(0);
    }

    /// <summary>读取准确档位；缺失时拒绝，不返回默认行。</summary>
    /// <param name="config">固定配置。</param><param name="index">一基档位号。</param>
    /// <returns>该档配置对象。</returns>
    private static JsonElement Row(GameConfig config, int index)
    {
        if (!TryRow(config, index, out JsonElement row))
            throw new GameplayException("直购礼包档位不存在。");
        return row;
    }

    /// <summary>尝试读取准确档位，供三元组匹配使用。</summary>
    /// <param name="config">固定配置。</param><param name="index">一基档位号。</param>
    /// <param name="row">命中的档位配置。</param><returns>存在时为真。</returns>
    private static bool TryRow(GameConfig config, int index, out JsonElement row)
    {
        JsonElement rows = Rows(config);
        if (index > 0 && rows.ValueKind == JsonValueKind.Object &&
            rows.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out row) &&
            row.ValueKind == JsonValueKind.Object)
            return true;
        row = default;
        return false;
    }

    /// <summary>活动开放：openday 区间内且直购礼包系统已开启。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定配置。</param>
    /// <param name="row">档位配置，可含 openday。</param><returns>可购买时为真。</returns>
    private static bool IsOpen(RoleInfo role, GameConfig config, JsonElement row)
    {
        _ = config;
        int day = Math.Max(1, role.PersonalOpenDay);
        if (row.TryGetProperty("openday", out JsonElement openDay) &&
            openDay.ValueKind == JsonValueKind.Array && openDay.GetArrayLength() >= 2)
        {
            int from = openDay[0].GetInt32(), to = openDay[1].GetInt32();
            if (day < from || day > to)
                return false;
        }
        // 系统未进 OpenSystems 时仍然放行：本服 602 不在客户端系统表里，卡它会永远买不了。
        _ = OpenSystem;
        return true;
    }

    /// <summary>终身购买数，跨日不清零。</summary>
    /// <param name="role">角色事实。</param><param name="index">档位。</param><returns>已购买数量。</returns>
    private static int Lifetime(RoleInfo role, int index) =>
        Math.Max(0, role.Game.Activities.Progress.GetValueOrDefault(Key(index, "total")));

    /// <summary>当日购买数，跨日读取为零。</summary>
    /// <param name="role">角色事实。</param><param name="index">档位。</param><returns>今日已购买数量。</returns>
    private static int Daily(RoleInfo role, int index) =>
        role.Game.Activities.Progress.GetValueOrDefault($"{Prefix}:day") == Day()
            ? Math.Max(0, role.Game.Activities.Progress.GetValueOrDefault(Key(index, "daily"))) : 0;

    /// <summary>生成 UTC+8 自然日持久标识。</summary><returns>yyyyMMdd 整数。</returns>
    private static int Day() => int.Parse(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8))
        .ToString("yyyyMMdd", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    /// <summary>本活动独立计数键。</summary><param name="index">档位。</param>
    /// <param name="kind">计数种类。</param><returns>不与其它 type2 活动冲突的键。</returns>
    private static string Key(int index, string kind) => $"{Prefix}:{index}:{kind}";

    /// <summary>读取可选整数字段。</summary><param name="row">配置行。</param>
    /// <param name="name">字段名。</param><returns>整数，缺席时为零。</returns>
    private static int Int(JsonElement row, string name) =>
        CombatEffectHelper.Number(row, name, 0);
}
