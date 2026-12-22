using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 群雄逐鹿（八荒战场，InstanceConfig 173002 / 场景 12018）的本服承载口径。
/// 客户端面板的"据点"不是城池概念，而是 GuildCrossWarMonsterConfig 里的 14 个占领点：
/// 烽台八座（40801~40808，归属 100 分）、哨塔四座（40809~40812，200 分）、
/// 大殿两座（40813~40814，800 分），坐标就是配置里的 x/y。
/// 原服由跨服进程在图上投放这些点并累计占领时长，本服按同一份配置刷点、同一份配置判定占领时长。
/// </summary>
internal static class ContendersRivalryHelper
{
    /// <summary>群雄逐鹿战场：InstanceConfig 173002 / 场景 12018，type 16 = CROSS_GUILD_BATTLE。</summary>
    public const int BattleFbId = 173002;
    public const int BattleSceneId = 12018;

    /// <summary>跨服入口（KFEntranceCC）与跨服行会战（NewCrossGuildBattle）系统号。</summary>
    public const int EntranceSystemId = 128;
    public const int CrossGuildSystemId = 31;

    /// <summary>跨服攻防（KfAtkDefCC）系统号，屠龙战场共用。</summary>
    public const int AttackSystemId = 133;

    /// <summary>行会积分键，面板"我的积分"直接取 31/3 里本行会的 guildScore。</summary>
    public const string ScoreKey = "kx:score";
    /// <summary>单个据点当日归属键前缀。</summary>
    public const string PointDayKey = "kx:pt:";

    /// <summary>该副本是否群雄逐鹿战场。</summary>
    /// <param name="instanceId">副本号。</param>
    /// <returns>是战场返回 true。</returns>
    public static bool IsBattle(int instanceId) => instanceId == BattleFbId;

    /// <summary>一个占领点：索引、可占领实体、归属后的展示实体、坐标、归属积分、排序。</summary>
    /// <param name="Index">占位序号 1~14，与配置键一致。</param>
    /// <param name="MonsterId">可占领实体模板号 40801~40814。</param>
    /// <param name="BelongMonsterId">已被占领时替换用的模板号 40821~40834。</param>
    /// <param name="X">场景 X。</param>
    /// <param name="Y">场景 Y。</param>
    /// <param name="Score">归属行会获得的积分。</param>
    /// <param name="Sort">面板排序权重。</param>
    public readonly record struct PointRow(int Index, int MonsterId, int BelongMonsterId, int X, int Y, int Score, int Sort, int Grid);

    /// <summary>读取全部 14 个占领点（GuildCrossWarMonsterConfig）。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>按 index 升序的点列表。</returns>
    public static List<PointRow> Points(GameConfig config)
    {
        // 角色时钟每秒都要按坐标比对据点，配置是常驻只读表，解析一次即可。
        if (CachedPoints is not null)
            return CachedPoints;
        List<PointRow> list = [];
        JsonElement table = config.Table("GuildCrossWarMonsterConfig");
        if (table.ValueKind != JsonValueKind.Object)
            return list;
        foreach (JsonProperty entry in table.EnumerateObject())
        {
            JsonElement row = entry.Value;
            if (row.ValueKind != JsonValueKind.Object)
                continue;
            int index = Number(row, "index", 0);
            int monsterId = Number(row, "monsterId", 0);
            if (index <= 0 || monsterId <= 0)
                continue;
            list.Add(new PointRow(index, monsterId, Number(row, "belongMonsterId", 0),
                Number(row, "x", 0), Number(row, "y", 0),
                PointScore(config, monsterId), Number(row, "sort", index),
                PointGrid(config, monsterId)));
        }
        list.Sort((left, right) => left.Sort != right.Sort ? left.Sort.CompareTo(right.Sort)
            : left.Index.CompareTo(right.Index));
        if (list.Count != 0)
            CachedPoints = list;
        return list;
    }

    /// <summary>占领点列表的进程内缓存；配置表在启动时加载，运行期不热更。</summary>
    private static List<PointRow>? CachedPoints;

    /// <summary>战场刷点：14 个占领实体按配置坐标投放，不可击杀（客户端只按坐标站位累计占领）。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>刷新点列表。</returns>
    public static List<MonsterSpawn> Spawns(GameConfig config)
    {
        List<MonsterSpawn> list = [];
        foreach (PointRow point in Points(config))
        {
            list.Add(new MonsterSpawn(point.MonsterId, point.X, point.Y, 0)
            {
                Key = "kx:pt:" + point.Index.ToString(CultureInfo.InvariantCulture),
                Source = "GuildCrossWarMonsterConfig/" + point.Index.ToString(CultureInfo.InvariantCulture),
                SourceKind = "client-config",
                Count = 1,
                RespawnSeconds = 0,
                Stationary = true
            });
        }
        return list;
    }

    /// <summary>归属积分（GuildCrossWarMonsterScoreConfig[monsterId].belongScore），缺失按 100。</summary>
    /// <param name="config">固定配置。</param><param name="monsterId">占领实体模板号。</param>
    /// <returns>积分值。</returns>
    public static int PointScore(GameConfig config, int monsterId)
    {
        JsonElement table = config.Table("GuildCrossWarMonsterScoreConfig");
        string key = monsterId.ToString(CultureInfo.InvariantCulture);
        return table.ValueKind == JsonValueKind.Object && table.TryGetProperty(key, out JsonElement row) &&
               row.ValueKind == JsonValueKind.Object
            ? Number(row, "belongScore", 100)
            : 100;
    }

    /// <summary>据点判定半径（GuildCrossWarMonsterScoreConfig[monsterId].grid，格）。</summary>
    /// <param name="config">固定配置。</param><param name="monsterId">占领实体模板号。</param>
    /// <returns>半径格数，缺失按 6。</returns>
    public static int PointGrid(GameConfig config, int monsterId)
    {
        JsonElement table = config.Table("GuildCrossWarMonsterScoreConfig");
        string key = monsterId.ToString(CultureInfo.InvariantCulture);
        return table.ValueKind == JsonValueKind.Object && table.TryGetProperty(key, out JsonElement row) &&
               row.ValueKind == JsonValueKind.Object
            ? Number(row, "grid", 6)
            : 6;
    }

    /// <summary>单个玩家占领一个据点需要的秒数（GuildCrossWarSuppressConfig[monsterId][玩家数].time）。</summary>
    /// <param name="config">固定配置。</param><param name="monsterId">占领实体模板号。</param>
    /// <returns>需要的秒数，缺失按 30。</returns>
    public static int SuppressSeconds(GameConfig config, int monsterId)
    {
        JsonElement table = config.Table("GuildCrossWarSuppressConfig");
        string key = monsterId.ToString(CultureInfo.InvariantCulture);
        if (table.ValueKind == JsonValueKind.Object && table.TryGetProperty(key, out JsonElement byPlayer) &&
            byPlayer.ValueKind == JsonValueKind.Object &&
            byPlayer.TryGetProperty("1", out JsonElement single) && single.ValueKind == JsonValueKind.Object)
            return Math.Max(3, Number(single, "time", 30));
        return 30;
    }

    /// <summary>按模板号找对应的占领点。</summary>
    /// <param name="config">固定配置。</param><param name="monsterId">占领实体模板号。</param>
    /// <returns>找到返回该点，否则 null。</returns>
    public static PointRow? PointOf(GameConfig config, int monsterId)
    {
        foreach (PointRow point in Points(config))
        {
            if (point.MonsterId == monsterId || point.BelongMonsterId == monsterId)
                return point;
        }
        return null;
    }

    /// <summary>据点当日归属键，避免同一天重复计分。</summary>
    /// <param name="index">占位序号。</param><param name="day">UTC+8 日号。</param>
    /// <returns>计数器键。</returns>
    public static string PointDayKeyOf(int index, int day) =>
        PointDayKey + index.ToString(CultureInfo.InvariantCulture) + ":" + day.ToString(CultureInfo.InvariantCulture);

    /// <summary>行会积分排名奖励（GuildCrossWarScoreRewardConfig[1].rewards），本服行会恒为第 1 名。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>奖励列表。</returns>
    public static IReadOnlyList<RewardInfo> ScoreRewards(GameConfig config) =>
        RowRewards(config.Table("GuildCrossWarScoreRewardConfig"), "1", "rewards");

    /// <summary>城主奖励（GuildCrossWarBaseConfig.leaderRewards），本服角色就是本行会帮主。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>奖励列表。</returns>
    public static IReadOnlyList<RewardInfo> LeaderRewards(GameConfig config)
    {
        if (!config.Table("GuildCrossWarBaseConfig").TryGetProperty("leaderRewards", out JsonElement groups) ||
            groups.ValueKind != JsonValueKind.Array)
            return [];
        // 这一列是 [{openDay:[...],rewards:[...]}] 的分段结构，本服只有一段，直接取第一段。
        foreach (JsonElement group in groups.EnumerateArray())
        {
            if (group.ValueKind == JsonValueKind.Object &&
                group.TryGetProperty("rewards", out JsonElement rewards) &&
                rewards.ValueKind == JsonValueKind.Array)
                return RewardHelper.Read(rewards);
        }
        return [];
    }

    /// <summary>捐献档位序号列表（GuildCrossWarContributionConfig 各行的 index 字段）。</summary>
    /// <remarks>档位不是固定 9 档：本服配置有 15 档，写死 1~9 会让第 10 档以后的领取状态永远回不出来。</remarks>
    /// <param name="config">固定配置。</param>
    /// <returns>升序档位序号。</returns>
    public static List<int> DonateIndexes(GameConfig config)
    {
        List<int> list = [];
        JsonElement table = config.Table("GuildCrossWarContributionConfig");
        if (table.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty entry in table.EnumerateObject())
            {
                if (entry.Value.ValueKind != JsonValueKind.Object)
                    continue;
                int index = Number(entry.Value, "index", 0);
                if (index > 0)
                    list.Add(index);
            }
        }
        list.Sort();
        return list;
    }

    /// <summary>捐献档奖励（GuildCrossWarContributionConfig[index].rewards）。</summary>
    /// <param name="config">固定配置。</param><param name="index">档位序号。</param>
    /// <returns>奖励列表。</returns>
    public static IReadOnlyList<RewardInfo> DonateRewards(GameConfig config, int index) =>
        RowRewards(config.Table("GuildCrossWarContributionConfig"),
            index.ToString(CultureInfo.InvariantCulture), "rewards");

    /// <summary>按档位键读取某行里的奖励数组。</summary>
    /// <remarks>部分表把奖励再包一层 <c>[{openDay:[...],rewards:[...]}]</c> 分段（如行会积分排名奖励），
    /// 直接按 type/id/count 解析会抛 KeyNotFoundException，所以这里统一按分段结构解包。</remarks>
    /// <param name="table">配置表。</param><param name="key">档位键。</param><param name="field">奖励字段名。</param>
    /// <returns>奖励列表，缺失时为空。</returns>
    private static IReadOnlyList<RewardInfo> RowRewards(JsonElement table, string key, string field)
    {
        if (table.ValueKind != JsonValueKind.Object || !table.TryGetProperty(key, out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object || !row.TryGetProperty(field, out JsonElement rewards) ||
            rewards.ValueKind != JsonValueKind.Array)
            return [];
        List<RewardInfo> list = [];
        foreach (JsonElement entry in rewards.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                continue;
            // 分段结构：先看是不是 {openDay, rewards} 包了一层，是就展开内层；
            // 否则这一条本身就是 type/id/count，逐条按同名字段读取。
            if (entry.TryGetProperty("rewards", out JsonElement nested) && nested.ValueKind == JsonValueKind.Array)
                list.AddRange(RewardHelper.Read(nested));
            else if (entry.TryGetProperty("type", out JsonElement type) &&
                     entry.TryGetProperty("id", out JsonElement id) &&
                     entry.TryGetProperty("count", out JsonElement count))
                list.Add(new RewardInfo(type.GetInt32(), id.GetInt32(), count.GetInt64()));
        }
        return list;
    }

    /// <summary>排名奖励当日领取键。</summary>
    /// <param name="day">UTC+8 日号。</param><returns>计数器键。</returns>
    public static string RankAwardKeyOf(int day) =>
        "kx:rank:" + day.ToString(CultureInfo.InvariantCulture);

    /// <summary>城主奖励当日领取键。</summary>
    /// <param name="day">UTC+8 日号。</param><returns>计数器键。</returns>
    public static string TopAwardKeyOf(int day) =>
        "kx:top:" + day.ToString(CultureInfo.InvariantCulture);

    /// <summary>捐献档领取键。</summary>
    /// <param name="index">档位序号。</param><param name="day">UTC+8 日号。</param><returns>计数器键。</returns>
    public static string DonateAwardKeyOf(int index, int day) =>
        "kx:donate:" + index.ToString(CultureInfo.InvariantCulture) + ":" + day.ToString(CultureInfo.InvariantCulture);

    /// <summary>膜拜次数上限（CrossAbyssBaseConfig.worshipCnt，缺失按 3）。</summary>
    /// <remarks>武林盟主页三个台子（杀戮之王/武林盟主/贡献王者）共享这一个额度，
    /// 客户端 remainWorshipCount = worshipCnt - worshipedMap 各项之和。</remarks>
    /// <param name="config">固定配置。</param>
    /// <returns>每周可膜拜次数。</returns>
    public static int WorshipCnt(GameConfig config)
    {
        JsonElement table = config.Table("CrossAbyssBaseConfig");
        return table.ValueKind == JsonValueKind.Object ? Math.Max(1, Number(table, "worshipCnt", 3)) : 3;
    }

    /// <summary>膜拜奖励（CrossAbyssBaseConfig.worshipReward）。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>奖励列表。</returns>
    public static IReadOnlyList<RewardInfo> WorshipRewards(GameConfig config)
    {
        JsonElement table = config.Table("CrossAbyssBaseConfig");
        return table.ValueKind == JsonValueKind.Object &&
               table.TryGetProperty("worshipReward", out JsonElement rewards) &&
               rewards.ValueKind == JsonValueKind.Array
            ? RewardHelper.Read(rewards)
            : [];
    }

    /// <summary>膜拜的周序号（ISO 周 + 年），用于每周重置次数。</summary>
    /// <returns>形如 202651 的周号。</returns>
    public static int WorshipWeek()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8));
        return now.Year * 100 + ISOWeek.GetWeekOfYear(now.Date);
    }

    /// <summary>某个台子（1 杀戮之王 / 2 武林盟主 / 3 贡献王者）本周的膜拜键。</summary>
    /// <param name="type">台子类型。</param><param name="week">周号。</param>
    /// <returns>计数器键。</returns>
    public static string WorshipKeyOf(int type, int week) =>
        "kx:mb:" + type.ToString(CultureInfo.InvariantCulture) + ":" + week.ToString(CultureInfo.InvariantCulture);

    /// <summary>当前 UTC+8 日号，用于按日重置占领归属。</summary>
    /// <returns>1970 起的日序号。</returns>
    public static int Today() =>
        (int)(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).Date - new DateTime(1970, 1, 1)).TotalDays;

    /// <summary>读取整数字段，缺失或类型不符时取默认值。</summary>
    /// <param name="row">配置行。</param><param name="name">字段名。</param><param name="fallback">默认值。</param>
    /// <returns>字段值。</returns>
    private static int Number(JsonElement row, string name, int fallback) =>
        row.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt32()
            : fallback;
}
