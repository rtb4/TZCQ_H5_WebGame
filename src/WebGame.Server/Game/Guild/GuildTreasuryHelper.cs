using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 行会宝库（37 系统）：C37/60 抽取宝库珍品 → S37/60 本周已抽记录 + S37/61 本周已抽次数；
/// C37/62 领取每日宝库密卷 → S37/62 今日剩余领取次数与职位档位。
/// 对齐本地 1460 decoded-config 与同版本客户端主包：
/// - GuildConfig.guildActRewardTime=[6,7]：周六/周日开放抽取（客户端 isTreasuryTime 以 serverTime 星期 1..7 判区间）；
/// - GuildConfig.guildActRewardItem=10059（宝库密卷）：每次抽取消耗 2^treasuryTimes 个（客户端 priceIcon 按 2^treasuryTimes）；
/// - GuildTreasurePoolConfig：按 openDayAddOne &gt;= openDay 且 guildLv &gt;= guildLv 从后往前取第一个池（客户端 getMinimumReward 同规则），
///   池内 item{id,type,rate,count} 按 rate 权重不重复抽取，type0 货币/type1 道具经 RewardHelper.Apply 入账；
/// - GuilDailyRewardConfig[fareJob]：每日一次宝库密卷（cnt=1；成员1/精英1/堂主2/护法2/长老2/副会长3/会长4 个 10059）；
/// - HelpInfoConfig[90]：每日可领宝库密卷以当天零点时职位状态为准；周末打乱顺序开启奖励抽取；行会宝库每周一 0:00 清空。
/// 宝库密卷 10059 在本地 1460 与线上 9377 的 ItemConfig 均无定义（r158 只读探针线上 ItemConfig[10059]=NO_ROW），
/// 无法作为背包道具经 BagHelper 发放/扣除；本地以角色 StateJson.Counters guild-treasury:seal 作为宝库密卷余额实现领取/消耗闭环。
/// 本周已抽记录与次数保存在进程内存 GuildTreasuryStore（按行会编号隔离，跨周首次访问按周键清零）；
/// 角色宝库密卷余额、每日领取事实与当日职位快照保存在角色 StateJson.Counters（不新增数据库列）。
/// </summary>
internal static class GuildTreasuryHelper
{
    public const string PoolTable = "GuildTreasurePoolConfig";
    public const string DailyTable = "GuilDailyRewardConfig";
    public const int DefaultRewardItem = 10059;

    /// <summary>角色每日宝库密卷已领取业务日（yyyyMMdd，UTC+8）。</summary>
    public const string FareDayCounter = "guild-treasury:fare-day";

    /// <summary>角色当日宝库密卷职位档位快照（GuilDailyRewardConfig 索引 0..6，对齐 GuildLang.office）。</summary>
    public const string FareJobCounter = "guild-treasury:fare-job";

    /// <summary>角色当日职位快照所属业务日（yyyyMMdd，UTC+8）。</summary>
    public const string FareJobDayCounter = "guild-treasury:fare-job-day";

    /// <summary>角色宝库密卷（GuildConfig.guildActRewardItem=10059）虚拟余额；ItemConfig 无 10059 定义，不进入背包。</summary>
    public const string SealCounter = "guild-treasury:seal";

    private static readonly TimeSpan ChinaOffset = TimeSpan.FromHours(8);

    /// <summary>GuildTreasurePoolConfig 单项奖励：id 奖励编号、type 0 货币/1 道具、rate 权重、count 数量。</summary>
    internal readonly record struct PoolItem(int Id, int Type, int Rate, int Count);

    /// <summary>GuildTreasurePoolConfig 单个奖池：sysId、开放条件 openDay/guildLv 与 5 项奖励。</summary>
    internal sealed record Pool(int SysId, int OpenDay, int GuildLv, PoolItem[] Items);

    /// <summary>GuilDailyRewardConfig 单档每日宝库密卷：job 职位索引、cnt 每日次数、weekCnt 周累计、items 奖励。</summary>
    internal sealed record DailyRow(int Job, int DayCount, int WeekCount, RewardInfo[] Items);

    /// <summary>读取 GuildConfig.guildActRewardTime（缺省 [6,7]：周六/周日）。</summary>
    public static int[] RewardWeekdays(GameConfig config)
    {
        int[] days = GuildHelper.GuildConfigInts(config, "guildActRewardTime");
        if (days.Length < 2 || days[0] < 1 || days[1] > 7 || days[0] > days[1])
            return [6, 7];
        return [days[0], days[1]];
    }

    /// <summary>读取 GuildConfig.guildActRewardItem（宝库密卷道具编号，缺省 10059）。</summary>
    public static int RewardItemId(GameConfig config)
    {
        int id = GuildHelper.GuildConfigInt(config, "guildActRewardItem", DefaultRewardItem);
        return id > 0 ? id : DefaultRewardItem;
    }

    /// <summary>客户端 isTreasuryTime 的星期编号：周一=1..周六=6、周日=7。</summary>
    public static int DayNumber(DateTimeOffset now)
    {
        DateTimeOffset local = now.ToOffset(ChinaOffset);
        int day = (int)local.DayOfWeek;
        return day == 0 ? 7 : day;
    }

    /// <summary>是否处于宝库可抽取星期（GuildConfig.guildActRewardTime 闭区间）。</summary>
    public static bool IsRewardWeekday(GameConfig config, DateTimeOffset now)
    {
        int[] days = RewardWeekdays(config);
        int day = DayNumber(now);
        return days[0] <= day && day <= days[1];
    }

    /// <summary>当前业务日（UTC+8 yyyyMMdd）。</summary>
    public static int BusinessDay(DateTimeOffset now) => int.Parse(now.ToOffset(ChinaOffset)
        .ToString("yyyyMMdd", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    /// <summary>当前业务周键：UTC+8 当周周一的 yyyyMMdd（周一 0:00 起切换到新周，行会宝库随周清空）。</summary>
    public static string WeekKey(DateTimeOffset now)
    {
        DateTimeOffset local = now.ToOffset(ChinaOffset);
        int offset = ((int)local.DayOfWeek + 6) % 7;
        return local.AddDays(-offset).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
    }

    /// <summary>读取 GuilDailyRewardConfig 全部档位，按职位索引升序。</summary>
    public static DailyRow[] DailyRows(GameConfig config)
    {
        JsonElement table = config.Table(DailyTable);
        if (table.ValueKind != JsonValueKind.Object)
            return [];
        List<DailyRow> rows = [];
        foreach (JsonProperty pair in table.EnumerateObject())
        {
            if (pair.Value.ValueKind != JsonValueKind.Object ||
                !int.TryParse(pair.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int job))
                continue;
            DailyRow row = ReadDailyRow(job, pair.Value);
            if (row.Job >= 0 && row.DayCount > 0 && row.Items.Length > 0)
                rows.Add(row);
        }
        rows.Sort((left, right) => left.Job.CompareTo(right.Job));
        return [.. rows];
    }

    private static DailyRow ReadDailyRow(int job, JsonElement row)
    {
        static int Int(JsonElement element, string name, int fallback = 0) =>
            element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number
                ? value.GetInt32()
                : fallback;
        int dayCount = Int(row, "cnt", 0);
        int weekCount = Int(row, "weekCnt", 0);
        RewardInfo[] items = row.TryGetProperty("item", out JsonElement array) && array.ValueKind == JsonValueKind.Array
            ? RewardHelper.Read(array)
            : [];
        return new DailyRow(job, dayCount, weekCount, items);
    }

    /// <summary>按职位索引查找每日宝库密卷配置；不存在或无效返回 false。</summary>
    public static bool TryDailyRow(GameConfig config, int job, out DailyRow row)
    {
        row = null!;
        if (job is < 0 or > 6)
            return false;
        JsonElement table = config.Table(DailyTable);
        if (table.ValueKind != JsonValueKind.Object ||
            !table.TryGetProperty(job.ToString(CultureInfo.InvariantCulture), out JsonElement element) ||
            element.ValueKind != JsonValueKind.Object)
            return false;
        DailyRow parsed = ReadDailyRow(job, element);
        if (parsed.DayCount <= 0 || parsed.Items.Length == 0 ||
            parsed.Items.Any(item => item.Type is not (0 or 1) || item.Id <= 0 || item.Count <= 0))
            return false;
        row = parsed;
        return true;
    }

    /// <summary>读取角色宝库密卷虚拟余额（guild-treasury:seal，非负）。</summary>
    public static int SealBalance(RoleInfo role) => Math.Max(0, role.Game.Counters.GetValueOrDefault(SealCounter));

    /// <summary>每日密卷配置中匹配 GuildConfig.guildActRewardItem（10059，type=1）的数量；不匹配返回 0。</summary>
    public static int DailySealCount(GameConfig config, DailyRow row)
    {
        int itemId = RewardItemId(config);
        long total = row.Items.Where(item => item.Type == 1 && item.Id == itemId).Sum(item => item.Count);
        return total is > 0 and <= int.MaxValue ? (int)total : 0;
    }

    /// <summary>读取 GuildTreasurePoolConfig 全部奖池，按 sysId 升序。</summary>
    public static Pool[] Pools(GameConfig config)
    {
        static int IntOf(JsonElement element, string name, int fallback = 0) =>
            element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number
                ? value.GetInt32()
                : fallback;
        JsonElement table = config.Table(PoolTable);
        if (table.ValueKind != JsonValueKind.Object)
            return [];
        List<Pool> pools = [];
        foreach (JsonProperty pair in table.EnumerateObject())
        {
            if (pair.Value.ValueKind != JsonValueKind.Object)
                continue;
            JsonElement element = pair.Value;
            int sysId = element.TryGetProperty("sysId", out JsonElement sys) && sys.ValueKind == JsonValueKind.Number
                ? sys.GetInt32()
                : int.TryParse(pair.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int keyId) ? keyId : 0;
            int openDay = element.TryGetProperty("openDay", out JsonElement open) && open.ValueKind == JsonValueKind.Number
                ? open.GetInt32()
                : 0;
            int guildLv = element.TryGetProperty("guildLv", out JsonElement lv) && lv.ValueKind == JsonValueKind.Number
                ? lv.GetInt32()
                : 0;
            List<PoolItem> items = [];
            if (element.TryGetProperty("item", out JsonElement array) && array.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement entry in array.EnumerateArray())
                {
                    if (entry.ValueKind != JsonValueKind.Object)
                        continue;
                    int id = IntOf(entry, "id", 0);
                    int type = IntOf(entry, "type", 0);
                    int rate = IntOf(entry, "rate", 0);
                    int count = IntOf(entry, "count", 0);
                    if (sysId > 0 && id > 0 && type is 0 or 1 && count > 0 && rate >= 0)
                        items.Add(new PoolItem(id, type, rate, count));
                }
            }
            if (sysId > 0 && items.Count > 0)
                pools.Add(new Pool(sysId, Math.Max(0, openDay), Math.Max(0, guildLv), [.. items]));
        }
        pools.Sort((left, right) => left.SysId.CompareTo(right.SysId));
        return [.. pools];
    }

    /// <summary>
    /// 与客户端 Guild.getMinimumReward 相同的奖池选择：从后往前取第一个
    /// openDayAddOne &gt;= openDay 且 guildLv &gt;= guildLv 的池；无匹配返回空。
    /// </summary>
    public static Pool? SelectPool(GameConfig config, int openDayAddOne, int guildLv)
    {
        Pool[] pools = Pools(config);
        for (int index = pools.Length - 1; index >= 0; index--)
            if (openDayAddOne >= pools[index].OpenDay && guildLv >= pools[index].GuildLv)
                return pools[index];
        return null;
    }

    /// <summary>今日宝库密卷剩余可领取次数（1 可领 / 0 今日已领取）。</summary>
    public static int FareTimes(RoleInfo role, DateTimeOffset now)
    {
        int today = BusinessDay(now);
        return role.Game.Counters.TryGetValue(FareDayCounter, out int fareDay) && fareDay == today ? 0 : 1;
    }

    /// <summary>当日宝库密卷职位档位快照：当日已记录则取记录值，否则取 fallbackOffice（当前职位）。</summary>
    public static int FareJob(RoleInfo role, int fallbackOffice, DateTimeOffset now)
    {
        int today = BusinessDay(now);
        if (role.Game.Counters.TryGetValue(FareJobDayCounter, out int day) && day == today &&
            role.Game.Counters.TryGetValue(FareJobCounter, out int job) && job is >= 0 and <= 6)
            return job;
        return fallbackOffice is >= 0 and <= 6 ? fallbackOffice : 0;
    }

    /// <summary>编码 S37/60 本周已抽记录：int count + count×(int itemId, string name, int count)。</summary>
    public static void WriteTreasureData(GameByteWriter writer, GuildTreasuryRecord[] records)
    {
        writer.Int(records.Length);
        foreach (GuildTreasuryRecord record in records)
        {
            writer.Int(record.ItemId);
            writer.String(record.Name);
            writer.Int(record.Count);
        }
    }

    /// <summary>编码 S37/62：2 ints(fareTimes, fareJob)（客户端 postGetFareTimes 读 ints(2)）。</summary>
    public static void WriteFareTimes(GameByteWriter writer, int fareTimes, int fareJob)
    {
        writer.Int(fareTimes);
        writer.Int(fareJob);
    }
}
