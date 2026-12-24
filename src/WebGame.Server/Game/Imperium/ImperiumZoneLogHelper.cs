using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 皇图霸业 147/16 全服日志：记录真实发生的城池归属变化（type=1 占城）、
/// 147/9 罢免守将（type=2）与 147/8 任命守将（type=3），持久化于全服公共实体 ImperiumPublicInfo.ZoneLogs。
/// 客户端 ImperialSys.sendZoneLogList -> C147/16、postZoneLogList 读取 logs[{type,time,params[]}]
/// 按 time 降序排序并截取 ImperiumBaseConfig.worldLogLimit(100) 条；
/// ImperialLogItem.getTemplate 文案：type=2 params=[操作者,被罢免者,城池]「X罢免了Y的Z守将职位」；
/// type=3 params=[操作者,被任命者,城池]「X任命Y为Z的守将职位，望不负所托，浴血奋战！」；
/// 其他 type params=[占领方阵营名,被击败方阵营名(可空),城池名,自动守将名]
/// 「X击败了Y，成功占领了Z，V在本次进攻中贡献卓越，成为本城守将」/「X成功占领了Z，V在本次进攻中贡献卓越，成为本城守将」。
/// </summary>
internal static class ImperiumZoneLogHelper
{
    /// <summary>C147/16 c2sImperiumZoneLogList 与 S147/16 s2cImperiumZoneLogList。</summary>
    public const int ZoneLogListMessage = 16;

    /// <summary>客户端 ImperialLogItem.getTemplate 日志类型：占城（走默认模板）。</summary>
    public const int LogTypeOccupy = 1;

    /// <summary>客户端 ImperialLogItem.getTemplate 日志类型：罢免守将。</summary>
    public const int LogTypeDismiss = 2;

    /// <summary>客户端 ImperialLogItem.getTemplate 日志类型：任命守将。</summary>
    public const int LogTypeAssign = 3;

    /// <summary>单个日志参数最大字符数（与公共实体校验一致）。</summary>
    public const int MaxParamLength = 120;

    /// <summary>params 分隔符（单元分隔符，角色名/城池名不含控制字符）。</summary>
    private const char Separator = '\u001F';

    /// <summary>ImperiumBaseConfig.worldLogLimit 缺失时的默认下发上限（1460 配置为 100）。</summary>
    private const int DefaultWorldLogLimit = 100;

    /// <summary>校验日志类型与参数结构：type=1 需 4 段，type=2/3 需 3 段，每段不超过 120 字符。</summary>
    /// <param name="type">日志类型。</param>
    /// <param name="paramsText">以 '\u001F' 分隔的参数文本。</param>
    /// <returns>结构合法为 true。</returns>
    public static bool IsValidLog(int type, string? paramsText)
    {
        if (type is < LogTypeOccupy or > LogTypeAssign || string.IsNullOrEmpty(paramsText))
            return false;
        string[] parts = paramsText.Split(Separator);
        int expected = type == LogTypeOccupy ? 4 : 3;
        return parts.Length == expected && parts.All(part => part.Length <= MaxParamLength);
    }

    /// <summary>
    /// 追加一条当前赛季日志：自动移除旧赛季记录、分配同赛季递增序号 Seq，并在超过存储上限时保留最新记录。
    /// </summary>
    /// <param name="state">持公共门的独立公共状态候选（会就地修改）。</param>
    /// <param name="seasonId">当前赛季编号。</param>
    /// <param name="type">日志类型 LogType*。</param>
    /// <param name="time">业务当前 Unix 秒。</param>
    /// <param name="parameters">按客户端模板顺序的参数（type=1 4 个，type=2/3 3 个）。</param>
    public static void Append(ImperiumPublicState.State state, int seasonId, int type, int time,
        params string[] parameters)
    {
        if (state is null)
            throw new ArgumentNullException(nameof(state));
        if (seasonId <= 0 || time <= 0 || type is < LogTypeOccupy or > LogTypeAssign)
            throw new ArgumentOutOfRangeException(nameof(type), "皇图霸业日志赛季/时间/类型无效。");
        int expected = type == LogTypeOccupy ? 4 : 3;
        if (parameters is null || parameters.Length != expected)
            throw new ArgumentException("皇图霸业日志参数数量与类型不匹配。", nameof(parameters));
        state.ZoneLogs.RemoveAll(value => value.SeasonId != seasonId);
        int seq = 1;
        foreach (ImperiumPublicState.ZoneLogRecord record in state.ZoneLogs)
            seq = Math.Max(seq, record.Seq + 1);
        string[] parts = parameters.Select(Sanitize).ToArray();
        state.ZoneLogs.Add(new ImperiumPublicState.ZoneLogRecord
        {
            SeasonId = seasonId,
            LogType = type,
            LogTime = time,
            Seq = seq,
            Params = string.Join(Separator, parts)
        });
        if (state.ZoneLogs.Count > ImperiumPublicState.MaxZoneLogs)
        {
            state.ZoneLogs = state.ZoneLogs
                .OrderByDescending(value => value.LogTime).ThenByDescending(value => value.Seq)
                .Take(ImperiumPublicState.MaxZoneLogs)
                .OrderBy(value => value.Seq).ToList();
        }
    }

    /// <summary>记录一次真实占城日志（type=1）：占领方阵营名/被击败方阵营名/城池名/自动守将名。</summary>
    /// <param name="state">公共状态候选。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="seasonId">当前赛季编号。</param>
    /// <param name="time">占领业务时间（Unix 秒）。</param>
    /// <param name="nodeId">城池节点编号。</param>
    /// <param name="winnerCampId">占领方阵营编号。</param>
    /// <param name="previousOwnerCampId">原归属阵营编号（无主为 0）。</param>
    /// <param name="autoDefenderName">自动任命的守将名（无自动守将为空字符串）。</param>
    public static void RecordOccupy(ImperiumPublicState.State state, GameConfig config, int seasonId, int time,
        int nodeId, int winnerCampId, int previousOwnerCampId, string? autoDefenderName)
    {
        string winner = ImperiumCampHelper.CampName(config, winnerCampId, ImperiumCampHelper.ZoneId);
        string loser = previousOwnerCampId > 0 && previousOwnerCampId != winnerCampId
            ? ImperiumCampHelper.CampName(config, previousOwnerCampId, ImperiumCampHelper.ZoneId)
            : "";
        Append(state, seasonId, LogTypeOccupy, time, winner, loser, CityName(config, nodeId), autoDefenderName ?? "");
    }

    /// <summary>记录一次 147/8 真实任命守将日志（type=3）：操作者名/被任命者名/城池名。</summary>
    public static void RecordAssign(ImperiumPublicState.State state, GameConfig config, int seasonId, int time,
        int nodeId, string? operatorName, string? targetName) =>
        Append(state, seasonId, LogTypeAssign, time, operatorName ?? "", targetName ?? "", CityName(config, nodeId));

    /// <summary>记录一次 147/9 真实罢免守将日志（type=2）：操作者名/被罢免者名/城池名。</summary>
    public static void RecordDismiss(ImperiumPublicState.State state, GameConfig config, int seasonId, int time,
        int nodeId, string? operatorName, string? removedName) =>
        Append(state, seasonId, LogTypeDismiss, time, operatorName ?? "", removedName ?? "", CityName(config, nodeId));

    /// <summary>
    /// 构建 S147/16 s2cImperiumZoneLogList：仅当前赛季日志，按业务时间倒序（同秒按追加序号倒序），
    /// 最多下发 ImperiumBaseConfig.worldLogLimit（默认 100）条；赛季外返回空列表。
    /// </summary>
    /// <param name="state">推进到达结算后的公共状态快照。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>S147/16 响应。</returns>
    public static ImperiumProtocol.ImperiumZoneLogListResponse BuildResponse(ImperiumPublicState.State state,
        GameConfig config)
    {
        ImperiumProtocol.ImperiumZoneLogListResponse response = new();
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null || state is null)
            return response;
        int limit = WorldLogLimit(config);
        foreach (ImperiumPublicState.ZoneLogRecord record in state.ZoneLogs
                     .Where(value => value.SeasonId == season.Value.SeasonId)
                     .OrderByDescending(value => value.LogTime).ThenByDescending(value => value.Seq)
                     .Take(limit))
        {
            ImperiumProtocol.ImperiumZoneLogEntry entry = new()
            {
                Type = record.LogType,
                Time = record.LogTime
            };
            foreach (string part in record.Params.Split(Separator))
                entry.Params.Add(part);
            response.Logs.Add(entry);
        }
        return response;
    }

    /// <summary>读取 ImperiumBaseConfig.worldLogLimit（缺少或非法时回退 100，范围 1..1000）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>下发日志上限。</returns>
    public static int WorldLogLimit(GameConfig config)
    {
        if (config.Table("ImperiumBaseConfig").TryGetProperty("worldLogLimit", out JsonElement value) &&
            value.TryGetInt32(out int limit) && limit > 0)
            return Math.Min(limit, ImperiumPublicState.MaxZoneLogs);
        return DefaultWorldLogLimit;
    }

    /// <summary>读取 ImperiumMapConfig[nodeId].nodeName（缺失或非法时为空字符串）。</summary>
    private static string CityName(GameConfig config, int nodeId)
    {
        if (nodeId <= 0)
            return "";
        JsonElement map = config.Table("ImperiumMapConfig");
        if (!map.TryGetProperty(nodeId.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("nodeName", out JsonElement name) ||
            name.ValueKind != JsonValueKind.String)
            return "";
        return name.GetString() ?? "";
    }

    /// <summary>规范化日志参数：去除分隔符/控制字符与首尾空白，超长截断到 120 字符。</summary>
    private static string Sanitize(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return "";
        char[] buffer = value.Trim().Select(character => character == Separator || char.IsControl(character) ? ' ' : character)
            .ToArray();
        string text = new string(buffer).Trim();
        return text.Length > MaxParamLength ? text[..MaxParamLength] : text;
    }

    /// <summary>只读诊断：147/16 协议契约、日志类型与数据源。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>可序列化诊断对象。</returns>
    public static object Status(GameConfig config) => new
    {
        implemented = true,
        protocol = $"C{ImperiumBattlePassHelper.SystemId}/{ZoneLogListMessage} c2sImperiumZoneLogList(空) -> " +
            $"S{ImperiumBattlePassHelper.SystemId}/{ZoneLogListMessage} s2cImperiumZoneLogList{{repeated imperiumZoneLogProto logs=1}}；" +
            "元素 type(1) int32、time(2) double Unix 秒、params(3) repeated string",
        types = new Dictionary<string, string>
        {
            ["1"] = "占城日志：params=[占领方阵营名,被击败方阵营名(无主/同阵营为空),城池名,自动守将名]",
            ["2"] = "罢免守将（147/9 成功）：params=[操作者名,被罢免守将名,城池名]",
            ["3"] = "任命守将（147/8 成功）：params=[操作者名,被任命守将名,城池名]"
        },
        source = "ImperiumPublicInfo.ZoneLogs(SeasonId,LogType,LogTime,Seq,Params)；占城由 ImperiumSettlementHelper.ResolveCity 追加，任命/罢免由 147/8/9 Handler 成功后追加；赛季切换时清理旧赛季记录",
        limit = $"按业务时间倒序取前 ImperiumBaseConfig.worldLogLimit={WorldLogLimit(config)} 条（客户端 postZoneLogList 同样按 time 降序并截取该配置）",
        seasonFilter = "仅返回当前赛季日志；赛季外返回空列表",
        clientConsumers = "ImperialSys.sendZoneLogList/postZoneLogList/zoneLogs；ImperialLogWin.open 主动请求并监听 postZoneLogList；ImperialLogItem.getTemplate 按 type/params 渲染"
    };
}
