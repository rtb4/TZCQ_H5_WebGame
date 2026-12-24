using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>岁典夺宝（副本30000）本地规则：开放窗口、BOSS刷新坐标解析与击杀奖励。</summary>
internal static class FireAnniversaryHelper
{
    /// <summary>岁典夺宝副本与场景共用的地图号。</summary>
    internal const int MapId = 30000;

    /// <summary>识别岁典夺宝副本场景。</summary>
    /// <param name="instanceId">副本号。</param><param name="sceneId">场景号。</param>
    /// <returns>属于岁典夺宝 30000 时为 true。</returns>
    internal static bool IsMap(int instanceId, int sceneId) =>
        instanceId == MapId && sceneId == MapId;

    /// <summary>识别岁典夺宝 BOSS/精英模板。</summary>
    /// <param name="monsterId">怪物模板号。</param><returns>位于 273001 至 273008 时为 true。</returns>
    internal static bool IsBoss(int monsterId) => monsterId is >= 273001 and <= 273008;

    /// <summary>读取岁典夺宝固定配置根节点（该表为单对象而非主键映射）。</summary>
    /// <param name="config">固定客户端配置。</param><returns>ReliveSysFbBase 根节点。</returns>
    internal static JsonElement Root(GameConfig config) => config.Table("ReliveSysFbBase");

    /// <summary>按配置 openTime 判断当前 UTC+8 时刻是否处于岁典夺宝开放窗口。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="now">可选测试时刻；空值使用当前 UTC 时间。</param>
    /// <returns>处于 16:00-16:30 或 21:00-21:30 等配置窗口内时为 true。</returns>
    internal static bool IsOpen(GameConfig config, DateTimeOffset? now = null)
    {
        DateTime local = (now ?? ReliveSysFbHelper.Now()).ToOffset(TimeSpan.FromHours(8)).DateTime;
        int current = local.Hour * 3600 + local.Minute * 60 + local.Second;
        JsonElement root = Root(config);
        if (!root.TryGetProperty("openTime", out JsonElement windows) || windows.ValueKind != JsonValueKind.Array)
            return false;
        foreach (JsonElement window in windows.EnumerateArray())
        {
            if (!TryClock(window, "openTime", out int start) || !TryClock(window, "endTime", out int end) ||
                start == end)
                continue;
            if (start < end ? current >= start && current < end : current >= start || current < end)
                return true;
        }
        return false;
    }

    /// <summary>将配置 openTime 数组格式化为可读文本。</summary>
    /// <param name="config">固定客户端配置。</param><returns>形如 16:00-16:30、21:00-21:30 的窗口说明。</returns>
    internal static string OpenWindowText(GameConfig config)
    {
        JsonElement root = Root(config);
        if (!root.TryGetProperty("openTime", out JsonElement windows) || windows.ValueKind != JsonValueKind.Array)
            return "";
        List<string> values = [];
        foreach (JsonElement window in windows.EnumerateArray())
        {
            if (!TryClock(window, "openTime", out int start) || !TryClock(window, "endTime", out int end))
                continue;
            values.Add($"{ClockText(start)}-{ClockText(end)}");
        }
        return string.Join("、", values);
    }

    /// <summary>校验岁典夺宝目前处于开放时间，否则抛出可展示提示。</summary>
    /// <param name="config">固定客户端配置。</param>
    internal static void RequireOpen(GameConfig config)
    {
        if (!IsOpen(config))
            throw new GameplayException($"岁典夺宝在 {OpenWindowText(config)} 开放，当前不在开放时间。");
    }

    /// <summary>解析 monster-spawns.json 中岁典夺宝 12 条 BOSS 条目的唯一可通行坐标。</summary>
    /// <remarks>优先沿用已回写的合法坐标；否则从来源 bossInfos 取坐标；仍缺失的按可达区最远点派生。</remarks>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="map">岁典夺宝准确副本场景。</param>
    /// <param name="source">monster-spawns.json 记录的来源。</param>
    /// <param name="monsterId">怪物模板号。</param>
    /// <param name="x">数据文件中的横坐标。</param>
    /// <param name="y">数据文件中的纵坐标。</param>
    /// <param name="reachableCache">可达格缓存，首次访问时构建。</param>
    /// <param name="used">本图此前条目已经占用的坐标。</param>
    /// <returns>未被占用且可通行的坐标。</returns>
    internal static (int X, int Y) ResolveSpawnCoordinate(GameConfig config, SceneInfo map, string source,
        int monsterId, int x, int y, ref List<(int X, int Y)>? reachableCache, HashSet<(int X, int Y)> used)
    {
        List<(int X, int Y)> reachable = reachableCache ??= MonsterWarrantHelper.ReachableMapCells(map);
        if (reachable.Count == 0)
            throw new InvalidDataException($"岁典夺宝地图 {map.InstanceId}/{map.SceneId} 没有从地图中心可达的通行格。");
        if (map.IsWalkable(x, y) && !used.Contains((x, y)))
        {
            used.Add((x, y));
            return (x, y);
        }
        if (TrySourceCoordinate(config, source, monsterId, out int sourceX, out int sourceY) &&
            map.IsWalkable(sourceX, sourceY) && !used.Contains((sourceX, sourceY)))
        {
            used.Add((sourceX, sourceY));
            return (sourceX, sourceY);
        }
        (int X, int Y) point = ChoosePoint(reachable, used, map);
        used.Add(point);
        return point;
    }

    /// <summary>把 BOSS 模板的 award 列表读取为可直接入包的奖励（击杀即发）；主 BOSS 额外奖池见 ReliveSysFbHelper.ApplyKillReward。</summary>
    /// <param name="config">固定客户端配置。</param><param name="monsterId">BOSS 模板号。</param>
    /// <returns>奖励列表；模板无 award 时为空。</returns>
    internal static List<RewardInfo> Rewards(GameConfig config, int monsterId)
    {
        JsonElement template = config.Entry("MonstersConfig", monsterId);
        if (!template.TryGetProperty("award", out JsonElement awards) || awards.ValueKind != JsonValueKind.Array)
            return [];
        return RewardHelper.Read(awards).ToList();
    }

    /// <summary>从 ReliveSysFbBase/bossInfos/g/i 来源取 boosScenePos 并核对 bossId。</summary>
    private static bool TrySourceCoordinate(GameConfig config, string source, int monsterId,
        out int x, out int y)
    {
        x = 0;
        y = 0;
        const string prefix = "ReliveSysFbBase/bossInfos/";
        if (!source.StartsWith(prefix, StringComparison.Ordinal)) return false;
        string[] parts = source[prefix.Length..].Split('/');
        if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int groupIndex) ||
            !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int itemIndex))
            return false;
        JsonElement root = Root(config);
        if (!root.TryGetProperty("bossInfos", out JsonElement groups) || groups.ValueKind != JsonValueKind.Array ||
            groupIndex < 0 || groupIndex >= groups.GetArrayLength())
            return false;
        JsonElement group = groups[groupIndex];
        if (group.ValueKind != JsonValueKind.Array || itemIndex < 0 || itemIndex >= group.GetArrayLength())
            return false;
        JsonElement boss = group[itemIndex];
        if (!boss.TryGetProperty("bossId", out JsonElement bossId) || !bossId.TryGetInt32(out int id) || id != monsterId ||
            !boss.TryGetProperty("boosScenePos", out JsonElement position) || position.ValueKind != JsonValueKind.Array ||
            position.GetArrayLength() < 2 || !position[0].TryGetInt32(out x) || !position[1].TryGetInt32(out y))
            return false;
        return true;
    }

    /// <summary>在可达通行格中挑选未占用点：无已用点时取地图中心最近点，否则取离已用点最远的候选。</summary>
    private static (int X, int Y) ChoosePoint(List<(int X, int Y)> reachable, HashSet<(int X, int Y)> used,
        SceneInfo map)
    {
        (int X, int Y) best = default;
        long bestDistance = long.MinValue;
        int centerX = map.Columns / 2, centerY = map.Rows / 2;
        foreach ((int X, int Y) candidate in reachable)
        {
            if (used.Contains(candidate)) continue;
            long distance;
            if (used.Count == 0)
            {
                long dx = candidate.X - centerX, dy = candidate.Y - centerY;
                distance = -(dx * dx + dy * dy);
            }
            else
            {
                distance = long.MaxValue;
                foreach ((int X, int Y) other in used)
                {
                    long dx = candidate.X - other.X, dy = candidate.Y - other.Y;
                    long value = dx * dx + dy * dy;
                    if (value < distance) distance = value;
                }
            }
            if (distance > bestDistance ||
                distance == bestDistance && (candidate.X < best.X ||
                    candidate.X == best.X && candidate.Y < best.Y))
            {
                best = candidate;
                bestDistance = distance;
            }
        }
        if (bestDistance == long.MinValue)
            throw new InvalidDataException($"岁典夺宝地图 {map.InstanceId}/{map.SceneId} 可通行格不足以放置全部 BOSS。");
        return best;
    }

    /// <summary>读取 openTime/endTime 的时分秒并转换为当日秒数。</summary>
    private static bool TryClock(JsonElement window, string name, out int seconds)
    {
        seconds = 0;
        if (window.ValueKind != JsonValueKind.Object ||
            !window.TryGetProperty(name, out JsonElement clock) || clock.ValueKind != JsonValueKind.Object)
            return false;
        int hour = Number(clock, "hour"), minute = Number(clock, "min"), second = Number(clock, "sec");
        if (hour is < 0 or > 23 || minute is < 0 or > 59 || second is < 0 or > 59) return false;
        seconds = hour * 3600 + minute * 60 + second;
        return true;
    }

    private static string ClockText(int seconds) =>
        $"{seconds / 3600:D2}:{seconds % 3600 / 60:D2}";

    private static int Number(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out JsonElement property) &&
        property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out int result) ? result : -1;
}
