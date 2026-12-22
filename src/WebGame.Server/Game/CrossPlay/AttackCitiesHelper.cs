using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 攻城夺宝（PackageID 41 / CrossAttackCitiesCC，面板 404-6「攻城夺宝」）的本服承载口径。
/// 面板是纯数据界面：城市来自 GuildAtkDefCityConfig（6 座），每座城市下的据点来自
/// GuildAtkDefCityConfig[indexList] 指向 GuildAtkDefFBConfig 的行；挑战直接按配置发奖，不进战斗副本。
/// </summary>
internal static class AttackCitiesHelper
{
    /// <summary>攻城夺宝系统号（客户端 PackageID.CrossAttackCities）。</summary>
    public const int SystemId = 41;

    /// <summary>据点剩余星数计数器前缀（ac:star:城市:据点）。</summary>
    public const string StarKeyPrefix = "ac:star:";
    /// <summary>当日报名键前缀。</summary>
    public const string SignKeyPrefix = "ac:sign:";
    /// <summary>当日城池奖励领取键前缀。</summary>
    public const string CityKeyPrefix = "ac:city:";
    /// <summary>当日据点宝箱领取键前缀。</summary>
    public const string SiteBoxKeyPrefix = "ac:sbox:";
    /// <summary>当日全图攻破胜利奖励键前缀。</summary>
    public const string WinKeyPrefix = "ac:win:";
    /// <summary>当日已用进攻次数键前缀。</summary>
    public const string AtkKeyPrefix = "ac:atk:";

    /// <summary>一座城：编号、名字、下辖据点编号列表。</summary>
    /// <param name="Id">城池编号。</param><param name="Name">城池名。</param><param name="Sites">据点编号。</param>
    public readonly record struct CityRow(int Id, string Name, List<int> Sites);

    /// <summary>读取全部城池（GuildAtkDefCityConfig）。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>按编号升序的城池列表。</returns>
    public static List<CityRow> Cities(GameConfig config)
    {
        List<CityRow> list = [];
        JsonElement table = config.Table("GuildAtkDefCityConfig");
        if (table.ValueKind != JsonValueKind.Object)
            return list;
        foreach (JsonProperty entry in table.EnumerateObject())
        {
            JsonElement row = entry.Value;
            if (row.ValueKind != JsonValueKind.Object)
                continue;
            int id = Int(row, "id", 0);
            if (id <= 0)
                continue;
            List<int> sites = [];
            if (row.TryGetProperty("indexList", out JsonElement arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in arr.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out int site) && site > 0)
                        sites.Add(site);
                }
            }
            list.Add(new CityRow(id, Str(row, "cityName"), sites));
        }
        list.Sort((left, right) => left.Id.CompareTo(right.Id));
        return list;
    }

    /// <summary>读一座城的配置行（GuildAtkDefCityConfig[cityId]）。</summary>
    /// <param name="config">固定配置。</param><param name="cityId">城池编号。</param>
    /// <returns>配置行；缺失返回空 JsonElement。</returns>
    public static JsonElement CityRowOf(GameConfig config, int cityId)
    {
        JsonElement table = config.Table("GuildAtkDefCityConfig");
        return table.ValueKind == JsonValueKind.Object &&
               table.TryGetProperty(cityId.ToString(CultureInfo.InvariantCulture), out JsonElement row)
            ? row
            : default;
    }

    /// <summary>一座城内会出现宝箱图标的全部编号：treasurePos 的层号 + treasureList 的宝箱号。</summary>
    /// <param name="config">固定配置。</param><param name="cityId">城池编号。</param>
    /// <returns>去重后的编号列表。</returns>
    public static List<int> BoxIds(GameConfig config, int cityId)
    {
        List<int> ids = [];
        JsonElement row = CityRowOf(config, cityId);
        if (row.ValueKind != JsonValueKind.Object)
            return ids;
        if (row.TryGetProperty("treasurePos", out JsonElement pos) && pos.ValueKind == JsonValueKind.Object)
            foreach (JsonProperty entry in pos.EnumerateObject())
                if (int.TryParse(entry.Name, out int stage) && stage > 0 && !ids.Contains(stage))
                    ids.Add(stage);
        if (row.TryGetProperty("treasureList", out JsonElement list) && list.ValueKind == JsonValueKind.Object)
            foreach (JsonProperty entry in list.EnumerateObject())
                if (entry.Value.ValueKind == JsonValueKind.Array)
                    foreach (JsonElement item in entry.Value.EnumerateArray())
                        if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out int id) && id > 0 &&
                            !ids.Contains(id))
                            ids.Add(id);
        return ids;
    }

    /// <summary>据点配置行（GuildAtkDefFBConfig[siteId]）。</summary>
    /// <param name="config">固定配置。</param><param name="siteId">据点编号。</param>
    /// <returns>配置行；缺失返回空 JsonElement。</returns>
    public static JsonElement SiteRow(GameConfig config, int siteId)    {
        JsonElement table = config.Table("GuildAtkDefFBConfig");
        return table.ValueKind == JsonValueKind.Object &&
               table.TryGetProperty(siteId.ToString(CultureInfo.InvariantCulture), out JsonElement row)
            ? row
            : default;
    }

    /// <summary>据点初始星数：怪物据点取 count，其余取 GuildAtkDefBaseConfig.maxStar。</summary>
    /// <param name="config">固定配置。</param><param name="siteId">据点编号。</param>
    /// <returns>初始星数。</returns>
    public static int MaxStars(GameConfig config, int siteId)
    {
        JsonElement row = SiteRow(config, siteId);
        if (row.ValueKind == JsonValueKind.Object)
        {
            int count = Int(row, "count", 0);
            if (count > 0)
                return count;
        }
        return Int(config.Table("GuildAtkDefBaseConfig"), "maxStar", 3);
    }

    /// <summary>据点当前剩余星数（未打过按初始星数）。</summary>
    /// <param name="role">角色。</param><param name="config">固定配置。</param>
    /// <param name="cityId">城池编号。</param><param name="siteId">据点编号。</param>
    /// <returns>剩余星数。</returns>
    public static int RemainingStars(RoleInfo role, GameConfig config, int cityId, int siteId) =>
        (int)role.Game.Counters.GetValueOrDefault(StarKey(cityId, siteId), MaxStars(config, siteId));

    /// <summary>据点剩余星数的计数器键。</summary>
    /// <param name="cityId">城池编号。</param><param name="siteId">据点编号。</param>
    /// <returns>计数器键。</returns>
    public static string StarKey(int cityId, int siteId) =>
        StarKeyPrefix + cityId.ToString(CultureInfo.InvariantCulture) + ":" +
        siteId.ToString(CultureInfo.InvariantCulture);

    /// <summary>怪物名（MonstersConfig[monsterId].name）。</summary>
    /// <param name="config">固定配置。</param><param name="monsterId">怪物模板号。</param>
    /// <returns>名字，缺失为空。</returns>
    public static string MonsterName(GameConfig config, int monsterId)
    {
        JsonElement table = config.Table("MonstersConfig");
        return table.ValueKind == JsonValueKind.Object &&
               table.TryGetProperty(monsterId.ToString(CultureInfo.InvariantCulture), out JsonElement row) &&
               row.ValueKind == JsonValueKind.Object
            ? Str(row, "name")
            : string.Empty;
    }

    /// <summary>读某个配置行里的一段奖励数组（字段结构为 {type,id,count} 或 [{openDay,rewards}]）。</summary>
    /// <param name="row">配置行。</param><param name="field">字段名。</param>
    /// <returns>奖励列表。</returns>
    public static List<RewardInfo> Rewards(JsonElement row, string field)
    {
        List<RewardInfo> list = [];
        if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty(field, out JsonElement arr) ||
            arr.ValueKind != JsonValueKind.Array)
            return list;
        foreach (JsonElement entry in arr.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                continue;
            if (entry.TryGetProperty("rewards", out JsonElement nested) && nested.ValueKind == JsonValueKind.Array)
            {
                list.AddRange(RewardHelper.Read(nested));
                continue;
            }
            if (entry.TryGetProperty("type", out JsonElement type) && entry.TryGetProperty("id", out JsonElement id) &&
                entry.TryGetProperty("count", out JsonElement count))
                list.Add(new RewardInfo(type.GetInt32(), id.GetInt32(), count.GetInt64()));
        }
        return list;
    }

    /// <summary>当前 UTC+8 日号。</summary>
    /// <returns>日号。</returns>
    public static int Today() => DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).DayOfYear +
        1000 * DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).Year;

    /// <summary>读整数字段。</summary>
    /// <param name="row">配置行。</param><param name="name">字段名。</param><param name="fallback">默认值。</param>
    /// <returns>字段值。</returns>
    public static int Int(JsonElement row, string name, int fallback) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int result)
            ? result
            : fallback;

    /// <summary>读整数字段（支持单独数字）。</summary>
    /// <param name="row">配置行。</param><param name="name">字段名。</param><param name="fallback">默认值。</param>
    /// <returns>字段值。</returns>
    public static long Long(JsonElement row, string name, long fallback) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long result)
            ? result
            : fallback;

    /// <summary>读字符串字段。</summary>
    /// <param name="row">配置行。</param><param name="name">字段名。</param>
    /// <returns>字段值，缺失为空串。</returns>
    public static string Str(JsonElement row, string name) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
}
