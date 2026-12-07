using System.Text.Json;

namespace WebGame.Server;

/// <summary>为本服国战业务解析固定配置中的赛期，不依赖原服日历的绝对年份。</summary>
internal static partial class CountryWarHelper
{
    /// <summary>返回赛程阶段及其配置时间；结束后phase为0。</summary>
    /// <param name="role">角色及本服归属。</param><param name="config">本地开服时间配置。</param>
    /// <returns>赛期编号、阶段编号及阶段起止Unix秒。</returns>
    public static (int Season, int Phase, long Start, long End) Phase(RoleInfo role, GameConfig config)
    {
        return role.ServerId <= 0 ? (0, 0, 0, 0) : Phase(config);
    }

    /// <summary>读取本服统一赛程，供场景实例时钟使用，不依赖在线角色。</summary>
    /// <param name="config">本地开服时间与固定赛程配置。</param><returns>赛期、阶段及当前阶段起止Unix秒。</returns>
    public static (int Season, int Phase, long Start, long End) Phase(GameConfig config)
    {
        int season = ScheduledSeason(config, out DateTimeOffset start);
        if (season <= 0) return (0, 0, 0, 0);
        var schedule = Schedule(config, season);
        long applyEnd = schedule.CampStart, campEnd = schedule.WarStart, warEnd = schedule.End;
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return now < applyEnd ? (season, 1, start.ToUnixTimeSeconds(), applyEnd) :
            now < campEnd ? (season, 2, applyEnd, campEnd) :
            now < warEnd ? (season, 3, campEnd, warEnd) : (season, 0, warEnd, warEnd);
    }

    /// <summary>取得指定赛季平移后的完整赛程，末日按UI在22:30结束。</summary>
    /// <param name="config">固定配置及本服开服时间。</param><param name="season">赛季配置编号。</param>
    /// <returns>报名起点、选阵营起点、争夺起点和末日22:30，单位Unix秒。</returns>
    public static (long Start, long CampStart, long WarStart, long End) Schedule(GameConfig config, int season)
    {
        JsonElement row = Row(config, "NationalWarTimeConfig", season);
        if (row.ValueKind != JsonValueKind.Object) return (0, 0, 0, 0);
        JsonElement first = config.Table("NationalWarTimeConfig").EnumerateObject()
            .Select(value => value.Value).MinBy(value => Int(value, "id"));
        DateTimeOffset localOpen = new(config.ServerOpenTime.ToOffset(TimeSpan.FromHours(8)).Date, TimeSpan.FromHours(8));
        DateTimeOffset start = localOpen.AddDays((ConfiguredDate(row).Date - ConfiguredDate(first).Date).TotalDays);
        DateTimeOffset camp = start.AddSeconds(Int(row, "signUpContinue"));
        DateTimeOffset war = camp.AddSeconds(Int(row, "campUpContinue"));
        DateTimeOffset rawEnd = war.AddSeconds(Int(row, "warContinue"));
        // 配置持续时间到下一零点，UI指定在最后一个争夺日22:30冻结最终归属。
        DateTimeOffset end = new(rawEnd.Date.AddDays(-1).AddHours(22).AddMinutes(30), TimeSpan.FromHours(8));
        return (start.ToUnixTimeSeconds(), camp.ToUnixTimeSeconds(), war.ToUnixTimeSeconds(), end.ToUnixTimeSeconds());
    }

    /// <summary>解析当前赛程所属编号和本地平移起点。</summary>
    /// <param name="config">本服时间配置。</param>
    /// <param name="start">赛程起始上海时间。</param><returns>当前赛程编号。</returns>
    private static int ScheduledSeason(GameConfig config, out DateTimeOffset start)
    {
        start = default;
        JsonElement schedule = config.Table("NationalWarTimeConfig");
        JsonElement[] entries = schedule.EnumerateObject().Select(pair => pair.Value)
            .OrderBy(entry => entry.GetProperty("id").GetInt32()).ToArray();
        if (entries.Length == 0) return 0;
        DateTimeOffset first = ConfiguredDate(entries[0]);
        DateTimeOffset localOpen = new DateTimeOffset(config.ServerOpenTime.ToOffset(TimeSpan.FromHours(8)).Date,
            TimeSpan.FromHours(8));
        int season = 0;
        foreach (JsonElement entry in entries)
        {
            DateTimeOffset candidate = localOpen.AddDays((ConfiguredDate(entry).Date - first.Date).TotalDays);
            if (DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)) < candidate) break;
            season = entry.GetProperty("id").GetInt32();
            start = candidate;
        }
        return season;
    }

    /// <summary>以本地配置开服时间平移客户端赛程，并返回当前已经开始的赛期编号。</summary>
    /// <param name="role">角色及其本服区服归属。</param>
    /// <param name="config">包含本地开服时间与固定国战配置的配置对象。</param>
    /// <returns>当前赛期配置ID；赛程开始前返回0。</returns>
    public static int Season(RoleInfo role, GameConfig config)
    {
        (int season, int phase, _, _) = Phase(role, config);
        return phase == 0 ? 0 : season;
    }

    /// <summary>读取赛程行的UTC+8配置日期。</summary>
    /// <param name="entry">单条NationalWarTimeConfig。</param>
    /// <returns>该赛期的上海本地零点。</returns>
    private static DateTimeOffset ConfiguredDate(JsonElement entry) => new DateTimeOffset(
        entry.GetProperty("year").GetInt32(), entry.GetProperty("mouth").GetInt32(),
        entry.GetProperty("day").GetInt32(), 0, 0, 0, TimeSpan.FromHours(8));
}
