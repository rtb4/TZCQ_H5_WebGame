using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 唯一礼包（原生OnlyGifCC，系统27的76/77/78）：按RechargeUniqueGiftConfig逐档免费领取或灵符购买。
/// 免费资格读取当日游戏真充，购买资格读取本服灵符余额；购买与免费次数按UTC+8自然日归零，
/// 次数、当前档位与奖励同事务保存。
/// </summary>
internal static class UniqueGiftHelper
{
    private const string PayKey = "unique-gift:pay";
    private const string FreeKey = "unique-gift:free";
    private const string TierKey = "unique-gift:tier";
    private const string DayKey = "unique-gift:day";

    /// <summary>购买与免费次数按本服UTC+8自然日归零，旧存档首次进入直接使用新日账。</summary>
    /// <param name="role">权威角色或事务候选。</param>
    private static void NormalizeDaily(RoleInfo role)
    {
        int today = DayStamp();
        if (role.Game.Counters.GetValueOrDefault(DayKey) == today)
            return;
        role.Game.Counters[DayKey] = today;
        role.Game.Counters[PayKey] = 0;
        role.Game.Counters[FreeKey] = 0;
    }

    /// <summary>与充值模块一致的UTC+8业务日戳。</summary>
    /// <returns>yyyyMMdd形式的整数。</returns>
    private static int DayStamp()
    {
        DateTime date = DateTime.UtcNow.AddHours(8);
        return date.Year * 10000 + date.Month * 100 + date.Day;
    }

    /// <summary>读取按当前转生/等级/开服日匹配的唯一档位模板。</summary>
    /// <param name="rows">按数组顺序排列的候选行。</param><param name="role">权威角色或事务候选。</param>
    /// <param name="positiveConf">只接受 conf&gt;0 的行，与客户端 getRecharge 一致。</param>
    private static JsonElement SelectRow(JsonElement rows, RoleInfo role, bool positiveConf = false)
    {
        JsonElement selected = default;
        for (int index = 0; index < rows.GetArrayLength(); index++)
        {
            JsonElement row = rows[index];
            if (row.ValueKind != JsonValueKind.Object ||
                role.PersonalOpenDay < RowInt(row, "openDay") ||
                RebirthLevel(role) < RowInt(row, "zsLv") ||
                role.Level < RowInt(row, "lv"))
                continue;
            if (positiveConf && RowInt(row, "conf") <= 0)
                continue;
            // 客户端按数组顺序覆盖，后来且门槛更高的一行生效。
            selected = row;
        }
        return selected;
    }

    /// <summary>读取合成转生等级，与特权及人口系统一致使用普通加最终转生。</summary>
    private static int RebirthLevel(RoleInfo role) =>
        checked(role.Game.RebirthLevel + role.Game.ExtraRebirthLevel);

    private static int RowInt(JsonElement row, string name) =>
        row.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt32() : 0;

    /// <summary>当前生效的唯一礼包档位，超过配置档数时固定在最后一档。</summary>
    private static JsonElement CurrentTier(RoleInfo role, GameConfig config)
    {
        JsonElement tiers = config.Table("RechargeUniqueGiftConfig");
        int tier = Math.Max(1, role.Game.Counters.GetValueOrDefault(TierKey));
        while (true)
        {
            string key = tier.ToString(CultureInfo.InvariantCulture);
            if (tiers.TryGetProperty(key, out JsonElement found))
                return found;
            if (tier > 1)
            {
                tier--;
                continue;
            }
            throw new InvalidDataException("唯一礼包配置中没有可用档位。");
        }
    }

    /// <summary>推进到下一档并递增档位计数，领取成功后同事务保存。</summary>
    private static void Advance(RoleInfo role, GameConfig config)
    {
        JsonElement tiers = config.Table("RechargeUniqueGiftConfig");
        int tier = Math.Max(1, role.Game.Counters.GetValueOrDefault(TierKey));
        if (tiers.TryGetProperty((tier + 1).ToString(CultureInfo.InvariantCulture), out _))
            role.Game.Counters[TierKey] = tier + 1;
    }

    /// <summary>读取按当前等级匹配的档位次数上限。</summary>
    private static int Limit(RoleInfo role, GameConfig config, string field)
    {
        JsonElement rows = config.Table("ChongZhiBaseConfig").GetProperty(field);
        JsonElement row = SelectRow(rows, role);
        return row.ValueKind == JsonValueKind.Undefined ? -1 : RowInt(row, "conf");
    }

    /// <summary>构造S27/76的六个权威状态整数。</summary>
    public static int[] State(RoleInfo role, GameConfig config)
    {
        NormalizeDaily(role);
        int pay = role.Game.Counters.GetValueOrDefault(PayKey);
        int free = role.Game.Counters.GetValueOrDefault(FreeKey);
        int tier = Math.Max(1, role.Game.Counters.GetValueOrDefault(TierKey));
        return
        [
            pay, free, tier - 1, 1,
            Limit(role, config, "uniqueGiftBuyLimit"),
            Limit(role, config, "uniqueGiftTotalLimit")
        ];
    }

    /// <summary>可免费领取次数：当日真充达到档位门槛的整数倍，扣除已免费次数。</summary>
    public static int FreeAvailable(RoleInfo role, GameConfig config)
    {
        NormalizeDaily(role);
        JsonElement tier = CurrentTier(role, config);
        int total = Limit(role, config, "uniqueGiftTotalLimit");
        int pay = role.Game.Counters.GetValueOrDefault(PayKey);
        int free = role.Game.Counters.GetValueOrDefault(FreeKey);
        if (total > -1 && free + pay >= total)
            return 0;
        // 门槛与当日真充同为元宝口径：每累计充值 conf 元宝（=conf/1000 元）可免费领一次。
        long threshold = RechargeThreshold(role, config, tier);
        if (threshold <= 0)
            return 0;
        long earned = RechargeHelper.DayRealAmount(role);
        long available = earned / threshold - free;
        // 可领次数还要受本档总次数上限约束，面板显示的剩余次数即为 total-(free+pay)。
        if (total > -1)
            available = Math.Min(available, total - (long)free - pay);
        return available > 0 ? checked((int)Math.Min(available, int.MaxValue)) : 0;
    }

    /// <summary>
    /// 读取当前档位的真充门槛（元宝），与客户端 OnlyGifCC.getRecharge 同口径。
    /// </summary>
    /// <remarks>
    /// 客户端 `getRecharge(pfRecharge,1)` 要求 `conf &gt; 0` 并按数组顺序取最后一个匹配行，
    /// 面板上“真实充值10元”是 `conf/1000`，因此 conf 单位就是元宝（与 S27/75 的
    /// dayRmb/dayRmbCard 一致），不能当成分再除100；第2档带一行 `conf:0` 的高转生配置，
    /// 若不过滤会让门槛变成0，免费领取永远失败。
    /// </remarks>
    private static long RechargeThreshold(RoleInfo role, GameConfig config, JsonElement tier)
    {
        if (!tier.TryGetProperty("pfRecharge", out JsonElement platform))
            return 0;
        JsonElement row = SelectRow(platform, role, true);
        return row.ValueKind == JsonValueKind.Undefined ? 0 : RowInt(row, "conf");
    }

    /// <summary>按当前档位与等级解析完整购买成本，与客户端isConsumeEnough同源。</summary>
    private static RewardInfo[] BuyCost(RoleInfo role, GameConfig config)
    {
        JsonElement tier = CurrentTier(role, config);
        if (!tier.TryGetProperty("cost", out JsonElement rows))
            return [];
        JsonElement row = SelectRow(rows, role);
        if (row.ValueKind == JsonValueKind.Undefined || !row.TryGetProperty("cost", out JsonElement costs))
            return [];
        return RewardHelper.Read(costs);
    }

    /// <summary>读取当前档位按职业/性别过滤后的奖励。</summary>
    private static RewardInfo[] Rewards(RoleInfo role, GameConfig config)
    {
        JsonElement tier = CurrentTier(role, config);
        if (!tier.TryGetProperty("rewards", out JsonElement rows))
            throw new InvalidDataException("唯一礼包档位缺少奖励配置。");
        JsonElement row = SelectRow(rows, role);
        if (row.ValueKind == JsonValueKind.Undefined || !row.TryGetProperty("rewards", out JsonElement rewards))
            return [];
        return RechargePurchaseHelper.ReadRewards(role, rewards);
    }

    /// <summary>C77：扣除灵符购买一档并发出奖励。</summary>
    public static void Buy(RoleInfo role, GameConfig config)
    {
        NormalizeDaily(role);
        int pay = role.Game.Counters.GetValueOrDefault(PayKey);
        int free = role.Game.Counters.GetValueOrDefault(FreeKey);
        int buyLimit = Limit(role, config, "uniqueGiftBuyLimit");
        int totalLimit = Limit(role, config, "uniqueGiftTotalLimit");
        if (buyLimit > -1 && pay >= buyLimit || totalLimit > -1 && free + pay >= totalLimit)
            throw new GameplayException("唯一礼包已购买到上限。");
        RewardInfo[] cost = BuyCost(role, config);
        if (cost.Length == 0)
            throw new GameplayException("唯一礼包购买价格无效。");
        RewardInfo[] rewards = Rewards(role, config);
        if (rewards.Length == 0)
            throw new InvalidDataException("当前职业没有唯一礼包奖励。");
        // 先验证并扣除灵符成本，再发奖；任一项失败由外层聚合事务整体丢弃。
        RewardHelper.Consume(role, config, cost);
        RewardHelper.Apply(role, config, rewards);
        role.Game.Counters[PayKey] = checked(pay + 1);
        Advance(role, config);
    }

    /// <summary>C78：按当日真充免费领取一档并发出奖励。</summary>
    public static void ClaimFree(RoleInfo role, GameConfig config)
    {
        NormalizeDaily(role);
        if (FreeAvailable(role, config) <= 0)
            throw new GameplayException("当日真实充值未达到唯一礼包免费领取条件。");
        RewardInfo[] rewards = Rewards(role, config);
        if (rewards.Length == 0)
            throw new InvalidDataException("当前职业没有唯一礼包奖励。");
        RewardHelper.Apply(role, config, rewards);
        role.Game.Counters[FreeKey] = checked(role.Game.Counters.GetValueOrDefault(FreeKey) + 1);
        Advance(role, config);
    }
}
