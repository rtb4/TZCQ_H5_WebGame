using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 皇图霸业 147 官职与城池守将任命：
/// 147/28 s2cImperiumPosSync{pos,name} 职位公告、147/8 c2sImperiumAssignDefender{nodeId,targetAid}
/// 任命守将、147/9 c2sImperiumDismissDefender{nodeId} 罢免守将。
/// 职位严格按 ImperiumBaseConfig.allianceHelpStrArr 线上规则从真实存档计算（不伪造）：
/// 未结盟时本阵营当前赛季派兵第一为国王(pos=1)，除国王外昨日派兵第一为总指挥(pos=2)；
/// 藩王(pos=3)/副指挥(pos=4) 依赖结盟（藩国国王/昨日第一），未结盟时不产生（联盟关系见 ImperiumAllianceHelper）。
/// 守将仅允许在本阵营已占领城池（ownerCampId=ImperiumMapConfig.initialCampId 且等于角色阵营）由
/// 指挥官（国王/藩王/总指挥/副指挥）任命同阵营有赛季派兵累计的成员，国王或总指挥可罢免为初始守将；
/// 守将真实持久化于全服 ImperiumPublicInfo.Defenders，并通过 147/17/27/20 下发。
/// </summary>
internal static class ImperiumAppointHelper
{
    /// <summary>C147/8 c2sImperiumAssignDefender(nodeId,targetAid) 任命守将。</summary>
    public const int AssignDefenderMessage = 8;

    /// <summary>C147/9 c2sImperiumDismissDefender(nodeId) 罢免守将。</summary>
    public const int DismissDefenderMessage = 9;

    /// <summary>S147/28 s2cImperiumPosSync(pos,name) 职位公告。</summary>
    public const int PosSyncMessage = 28;

    /// <summary>职位枚举与客户端 ImperialMemberPosition 一致。</summary>
    public const int PositionNormal = 0;
    public const int PositionKing = 1;
    public const int PositionCommander = 2;
    public const int PositionVassalKing = 3;
    public const int PositionViceCommander = 4;

    /// <summary>守将任命校验结果（无下行结果包，仅服务端日志与状态变化）。</summary>
    public const int ErrorNone = 0;
    public const int ErrorNotOpen = 1;
    public const int ErrorNoPermission = 2;
    public const int ErrorInvalidNode = 3;
    public const int ErrorNodeNotOwned = 4;
    public const int ErrorInvalidTarget = 5;
    public const int ErrorDefenderUnavailable = 6;
    public const int ErrorNoDefender = 7;
    public const int ErrorRejected = 8;

    /// <summary>double 精确整数上限（2^53 - 1，与客户端 aid double 约定一致）。</summary>
    private const long MaxExactAid = 9007199254740991L;

    /// <summary>职位中文名（与 ImperiumBaseConfig.appointNoticeStrArr 对应）。</summary>
    /// <param name="pos">职位枚举。</param>
    /// <returns>中文职位名。</returns>
    public static string PositionName(int pos) => pos switch
    {
        PositionKing => "国王",
        PositionCommander => "总指挥",
        PositionVassalKing => "藩王",
        PositionViceCommander => "副指挥",
        _ => "普通成员"
    };

    /// <summary>守将任命/罢免校验结果说明（仅写入服务端日志，客户端无结果协议）。</summary>
    /// <param name="errorCode">Error* 错误码。</param>
    /// <returns>中文原因。</returns>
    public static string ErrorMessage(int errorCode) => errorCode switch
    {
        ErrorNone => "成功。",
        ErrorNotOpen => "皇图霸业尚未开放或当前没有进行中的赛季。",
        ErrorNoPermission => "当前角色没有任命/罢免守将的官职权限。",
        ErrorInvalidNode => "城池节点不存在。",
        ErrorNodeNotOwned => "只能在本阵营已占领的城池任命/罢免守将。",
        ErrorInvalidTarget => "任命目标无效（须为本阵营有赛季派兵累计的真实成员）。",
        ErrorDefenderUnavailable => "目标已是城池守将或该城池已有守将，请先罢免后再任命。",
        ErrorNoDefender => "该城池当前没有玩家任命的守将（初始守将不可罢免）。",
        _ => "守将请求未通过校验。"
    };

    /// <summary>官职是否为指挥官（客户端 isCommander：国王/藩王/总指挥/副指挥可任命守将）。</summary>
    /// <param name="pos">职位枚举。</param>
    /// <returns>是否可任命。</returns>
    public static bool IsCommander(int pos) =>
        pos is PositionKing or PositionCommander or PositionVassalKing or PositionViceCommander;

    /// <summary>官职是否可罢免守将（客户端 isSelfKing() || isSelfCommander()）。</summary>
    /// <param name="pos">职位枚举。</param>
    /// <returns>是否可罢免。</returns>
    public static bool CanDismiss(int pos) => pos is PositionKing or PositionCommander;

    /// <summary>
    /// 按真实角色快照计算当前赛季职位：逐阵营先取当前赛季派兵累计（SeasonTroops）最高且 &gt;0 者为第一，
    /// 再取除第一外昨日派兵累计（YesterdayDispatchTroops）最高且 &gt;0 者为昨日第一；同值按 ActorId 升序稳定确定。
    /// 未结盟：第一=国王(pos=1)、昨日第一=总指挥(pos=2)；
    /// 已结盟（alliances）：宗主国第一=国王(1)/昨日第一=总指挥(2)，藩国第一=藩王(3)/昨日第一=副指挥(4)
    /// （线上依据 ImperiumBaseConfig.allianceHelpStrArr 第4条：宗主国和藩国各自赛季派兵第一成为国王和藩王，
    /// 昨日各自派兵第一成为总指挥和副指挥）。赛季外返回空表。
    /// </summary>
    /// <param name="source">本服完整角色快照（持久角色合并在线缓存）。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="alliances">当前赛季公共联盟关系；null 表示未结盟。</param>
    /// <param name="seasonId">当前赛季编号；0 表示取配置当前赛季。</param>
    /// <returns>ActorId 到职位枚举的映射。</returns>
    public static Dictionary<long, int> ComputePositions(IReadOnlyList<RoleInfo> source, GameConfig config,
        IReadOnlyList<ImperiumPublicState.AllianceRecord>? alliances = null, int seasonId = 0)
    {
        Dictionary<long, int> result = [];
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null)
            return result;
        int currentSeason = seasonId > 0 ? seasonId : season.Value.SeasonId;
        HashSet<int> vassalCamps = alliances is null
            ? []
            : alliances.Where(value => value.SeasonId == currentSeason).Select(value => value.VassalCampId).ToHashSet();
        List<(long ActorId, int CampId, int SeasonTroops, int YesterdayTroops)> rows = [];
        foreach (RoleInfo? role in source)
        {
            if (role is null || role.ActorId <= 0 || string.IsNullOrWhiteSpace(role.Name))
                continue;
            (int _, int _, int _, int seasonTroops) = ImperiumTroopsHelper.ReadProgress(role, config);
            int yesterday = ImperiumTroopsHelper.YesterdayDispatchTroops(role, config);
            if (seasonTroops <= 0 && yesterday <= 0)
                continue;
            (int _, int _, int campId) = ImperiumCampHelper.Read(role, config);
            if (campId <= 0)
                continue;
            rows.Add((role.ActorId, campId, seasonTroops, yesterday));
        }
        foreach (IGrouping<int, (long ActorId, int CampId, int SeasonTroops, int YesterdayTroops)> group
                     in rows.GroupBy(row => row.CampId))
        {
            bool isVassal = vassalCamps.Contains(group.Key);
            (long ActorId, int CampId, int SeasonTroops, int YesterdayTroops)? king = group
                .Where(row => row.SeasonTroops > 0)
                .OrderByDescending(row => row.SeasonTroops).ThenBy(row => row.ActorId)
                .Select(row => ((long ActorId, int CampId, int SeasonTroops, int YesterdayTroops)?)row)
                .FirstOrDefault();
            if (king is not null)
                result[king.Value.ActorId] = isVassal ? PositionVassalKing : PositionKing;
            long kingActorId = king?.ActorId ?? 0;
            (long ActorId, int CampId, int SeasonTroops, int YesterdayTroops)? commander = group
                .Where(row => row.ActorId != kingActorId && row.YesterdayTroops > 0)
                .OrderByDescending(row => row.YesterdayTroops).ThenBy(row => row.ActorId)
                .Select(row => ((long ActorId, int CampId, int SeasonTroops, int YesterdayTroops)?)row)
                .FirstOrDefault();
            if (commander is not null)
                result[commander.Value.ActorId] = isVassal ? PositionViceCommander : PositionCommander;
        }
        return result;
    }

    /// <summary>读取指定角色在当前快照中的职位；不存在返回 0。</summary>
    /// <param name="source">本服完整角色快照。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="actorId">目标角色持久编号。</param>
    /// <param name="alliances">当前赛季公共联盟关系；null 表示未结盟。</param>
    /// <param name="seasonId">当前赛季编号；0 表示取配置当前赛季。</param>
    /// <returns>职位枚举 0..4。</returns>
    public static int PositionOf(IReadOnlyList<RoleInfo> source, GameConfig config, long actorId,
        IReadOnlyList<ImperiumPublicState.AllianceRecord>? alliances = null, int seasonId = 0) =>
        ComputePositions(source, config, alliances, seasonId).GetValueOrDefault(actorId, PositionNormal);

    /// <summary>
    /// 解析城池当前真实归属阵营：优先当前赛季 ImperiumPublicInfo.Cities 中到达结算攻占记录（OwnerCampId），
    /// 无记录时回退 ImperiumMapConfig.initialCampId（1801..1816 出生点）。
    /// </summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="cities">当前赛季公共占领城池记录；null 表示仅按配置初始归属。</param>
    /// <param name="seasonId">当前赛季编号；查询公共归属记录时使用。</param>
    /// <param name="nodeId">城池节点编号。</param>
    /// <param name="ownerCampId">输出归属阵营；无主或不存在为 0。</param>
    /// <returns>节点存在于 ImperiumMapConfig 时为 true。</returns>
    public static bool ResolveOwnerCampId(GameConfig config, IReadOnlyList<ImperiumPublicState.CityRecord>? cities,
        int seasonId, int nodeId, out int ownerCampId)
    {
        ownerCampId = 0;
        if (nodeId <= 0)
            return false;
        JsonElement map = config.Table("ImperiumMapConfig");
        if (!map.TryGetProperty(nodeId.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object)
            return false;
        ImperiumPublicState.CityRecord? city = cities?.FirstOrDefault(value =>
            value.SeasonId == seasonId && value.NodeId == nodeId && value.OwnerCampId > 0);
        if (city is not null)
        {
            ownerCampId = city.OwnerCampId;
            return true;
        }
        ownerCampId = row.TryGetProperty("initialCampId", out JsonElement owner) &&
            owner.TryGetInt32(out int parsed) && parsed > 0 ? parsed : 0;
        return true;
    }

    /// <summary>读取城池的配置初始归属阵营（不结合公共攻占记录，用于无赛季上下文时的静态诊断）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="nodeId">城池节点编号。</param>
    /// <param name="ownerCampId">输出配置 initialCampId；无主或不存在为 0。</param>
    /// <returns>节点存在于 ImperiumMapConfig 时为 true。</returns>
    public static bool TryNodeOwnerCampId(GameConfig config, int nodeId, out int ownerCampId) =>
        ResolveOwnerCampId(config, null, 0, nodeId, out ownerCampId);

    /// <summary>将客户端 double targetAid 解析为精确角色持久编号；非有限/负数/小数/超出 2^53-1 返回 false。</summary>
    /// <param name="value">客户端协议中的 targetAid。</param>
    /// <param name="actorId">解析出的角色持久编号。</param>
    /// <returns>是否为合法编号。</returns>
    public static bool TryResolveTargetAid(double value, out long actorId)
    {
        actorId = 0;
        if (!double.IsFinite(value) || value < 1 || value > MaxExactAid || Math.Floor(value) != value)
            return false;
        actorId = (long)value;
        return true;
    }

    /// <summary>校验 147 赛季与系统开放。请求角色或候选角色均可只读校验。</summary>
    private static bool IsOpen(RoleInfo role, GameConfig config) =>
        role is not null && role.Game.OpenSystems.Contains(ImperiumBattlePassHelper.SystemId) &&
        ImperiumBattlePassHelper.CurrentSeason(config) is not null;

    /// <summary>
    /// 只读校验 147/8 守将任命：赛季/系统开放、请求者为指挥官、城池属于本阵营已占领、
    /// 目标为同阵营有当前赛季派兵累计的真实成员、目标与城池均尚无守将。
    /// </summary>
    /// <param name="requester">请求角色（权威角色）。</param>
    /// <param name="source">本服完整角色快照。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="defenders">当前公共实体中已确认的守将任命。</param>
    /// <param name="nodeId">目标城池节点编号。</param>
    /// <param name="targetAidValue">客户端请求的 targetAid（double）。</param>
    /// <param name="targetActorId">解析出的目标角色持久编号。</param>
    /// <returns>Error* 错误码，0 表示通过。</returns>
    public static int AssignErrorCode(RoleInfo requester, IReadOnlyList<RoleInfo> source, GameConfig config,
        IReadOnlyList<ImperiumPublicState.DefenderRecord> defenders,
        IReadOnlyList<ImperiumPublicState.CityRecord> cities, int nodeId, double targetAidValue,
        out long targetActorId,
        IReadOnlyList<ImperiumPublicState.AllianceRecord>? alliances = null, int seasonId = 0)
    {
        targetActorId = 0;
        if (!IsOpen(requester, config))
            return ErrorNotOpen;
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null)
            return ErrorNotOpen;
        int currentSeason = seasonId > 0 ? seasonId : season.Value.SeasonId;
        (int _, int _, int requesterCampId) = ImperiumCampHelper.Read(requester, config);
        if (requesterCampId <= 0)
            return ErrorNoPermission;
        int requesterPos = PositionOf(source, config, requester.ActorId, alliances, currentSeason);
        if (!IsCommander(requesterPos))
            return ErrorNoPermission;
        int requesterCamp = requesterCampId;
        if (!ResolveOwnerCampId(config, cities, currentSeason, nodeId, out int ownerCampId))
            return ErrorInvalidNode;
        // 同盟后宗主国与藩国共享城池归属（allianceHelpStrArr『联盟所有已占领城池均为共同占领』），
        // 城池属于本阵营或同盟阵营时均可任命守将（客户端 isSelfOccupied 使用 isSameAllianceCamp）。
        if (ownerCampId <= 0 || !ImperiumAllianceHelper.IsAlliedCamp(alliances, currentSeason, requesterCamp, ownerCampId))
            return ErrorNodeNotOwned;
        if (!TryResolveTargetAid(targetAidValue, out long targetActorIdValue))
            return ErrorInvalidTarget;
        RoleInfo? target = source.FirstOrDefault(role => role is not null && role.ActorId == targetActorIdValue);
        if (target is null || string.IsNullOrWhiteSpace(target.Name))
            return ErrorInvalidTarget;
        (int _, int _, int targetCampId) = ImperiumCampHelper.Read(target, config);
        (int _, int _, int _, int seasonTroops) = ImperiumTroopsHelper.ReadProgress(target, config);
        // 与客户端 collectSelfCampDispatches 候选一致：同阵营或同盟阵营且赛季派兵累计 >0。
        if (seasonTroops <= 0 ||
            !ImperiumAllianceHelper.IsAlliedCamp(alliances, currentSeason, requesterCamp, targetCampId))
            return ErrorInvalidTarget;
        if (defenders.Any(value => value.SeasonId == currentSeason &&
                (value.NodeId == nodeId || value.ActorId == targetActorIdValue)))
            return ErrorDefenderUnavailable;
        targetActorId = targetActorIdValue;
        return ErrorNone;
    }

    /// <summary>
    /// 只读校验 147/9 守将罢免：赛季/系统开放、请求者为国王或总指挥、城池属于本阵营已占领、
    /// 该城池当前存在玩家任命的守将（初始守将不可罢免）。
    /// </summary>
    /// <param name="requester">请求角色（权威角色）。</param>
    /// <param name="source">本服完整角色快照。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="defenders">当前公共实体中已确认的守将任命。</param>
    /// <param name="nodeId">目标城池节点编号。</param>
    /// <returns>Error* 错误码，0 表示通过。</returns>
    public static int DismissErrorCode(RoleInfo requester, IReadOnlyList<RoleInfo> source, GameConfig config,
        IReadOnlyList<ImperiumPublicState.DefenderRecord> defenders,
        IReadOnlyList<ImperiumPublicState.CityRecord> cities, int nodeId,
        IReadOnlyList<ImperiumPublicState.AllianceRecord>? alliances = null, int seasonId = 0)
    {
        if (!IsOpen(requester, config))
            return ErrorNotOpen;
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null)
            return ErrorNotOpen;
        int currentSeason = seasonId > 0 ? seasonId : season.Value.SeasonId;
        (int _, int _, int requesterCamp) = ImperiumCampHelper.Read(requester, config);
        if (requesterCamp <= 0)
            return ErrorNoPermission;
        if (!CanDismiss(PositionOf(source, config, requester.ActorId, alliances, currentSeason)))
            return ErrorNoPermission;
        if (!ResolveOwnerCampId(config, cities, currentSeason, nodeId, out int ownerCampId))
            return ErrorInvalidNode;
        if (ownerCampId <= 0 || !ImperiumAllianceHelper.IsAlliedCamp(alliances, currentSeason, requesterCamp, ownerCampId))
            return ErrorNodeNotOwned;
        if (!defenders.Any(value => value.SeasonId == currentSeason && value.NodeId == nodeId))
            return ErrorNoDefender;
        return ErrorNone;
    }

    /// <summary>
    /// 按真实目标角色快照构造一条守将任命记录：ServerId/Name/Job/Sex/Hp 均取目标角色在线或离线存档真实值。
    /// 调用前须已通过 AssignErrorCode。
    /// </summary>
    /// <param name="source">本服完整角色快照。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="nodeId">目标城池节点编号。</param>
    /// <param name="targetActorId">目标角色持久编号。</param>
    /// <param name="nowUnix">当前业务时间 Unix 秒。</param>
    /// <returns>可直接写入公共选举的守将记录。</returns>
    public static ImperiumPublicState.DefenderRecord BuildAssignRecord(IReadOnlyList<RoleInfo> source,
        GameConfig config, int nodeId, long targetActorId, int nowUnix)
    {
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config) ??
            throw new GameplayException("皇图霸业尚未开放或当前没有进行中的赛季。");
        RoleInfo target = source.FirstOrDefault(role => role is not null && role.ActorId == targetActorId) ??
            throw new GameplayException("守将任命目标不存在。");
        return new ImperiumPublicState.DefenderRecord
        {
            SeasonId = season.Value.SeasonId,
            NodeId = nodeId,
            ActorId = target.ActorId,
            ServerId = target.ServerId > 0 ? target.ServerId : 1,
            Name = target.Name.Trim(),
            Job = target.Job,
            Sex = target.Sex,
            Hp = target.Hp,
            AppointedAt = nowUnix
        };
    }

    /// <summary>构造 S147/28 s2cImperiumPosSync(pos,name)。</summary>
    /// <param name="pos">职位枚举 1..4。</param>
    /// <param name="name">被任命角色名。</param>
    /// <returns>可直接编码发送的协议消息。</returns>
    public static ImperiumProtocol.ImperiumPosSync BuildPosSync(int pos, string name) =>
        new() { Pos = pos, Name = name ?? "" };

    /// <summary>只读诊断：147/8/9/28 协议契约、官职规则与守将数据源，不修改角色状态。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>可序列化诊断对象。</returns>
    public static object Status(GameConfig config) => new
    {
        implemented = true,
        protocol = new
        {
            assignDefender = $"C{ImperiumBattlePassHelper.SystemId}/{AssignDefenderMessage} c2sImperiumAssignDefender(nodeId,targetAid) -> 无独立下行包，成功后广播 S{ImperiumBattlePassHelper.SystemId}/25(nodeId) 并更新 S{ImperiumBattlePassHelper.SystemId}/27 城市快照",
            dismissDefender = $"C{ImperiumBattlePassHelper.SystemId}/{DismissDefenderMessage} c2sImperiumDismissDefender(nodeId) -> 无独立下行包，成功后广播 S{ImperiumBattlePassHelper.SystemId}/25(nodeId) 并更新 S{ImperiumBattlePassHelper.SystemId}/27 城市快照",
            posSync = $"S{ImperiumBattlePassHelper.SystemId}/{PosSyncMessage} s2cImperiumPosSync(pos,name)（客户端 postAppointNotice -> ImperialAppointNoticeWin 显示 ImperiumBaseConfig.appointNoticeStrArr[pos]；新会话首次 C147/1 与派兵导致本人职位变化时推送）"
        },
        positionEnum = new Dictionary<string, int>
        {
            ["normal"] = PositionNormal, ["king"] = PositionKing, ["commander"] = PositionCommander,
            ["vassalKing"] = PositionVassalKing, ["viceCommander"] = PositionViceCommander
        },
        rules = new
        {
            king = "各阵营当前赛季 ImperiumTroops.SeasonTroops>0 最高者为国王(pos=1)，同值按 ActorId 升序；线上依据 ImperiumBaseConfig.allianceHelpStrArr『宗主国和藩国各自赛季派兵第一名的玩家将成为其国王和藩王』（未结盟时即本阵营第一）",
            commander = "同阵营除国王外昨日派兵累计 ImperiumTroops.YesterdayTroops>0 最高者为总指挥(pos=2)，同值按 ActorId 升序；昨日累计由 Ensure 跨 UTC+8 自然日从 DailyTroops 滚动保存；线上依据 allianceHelpStrArr『昨日各自派兵第一的玩家将成为总指挥和副指挥』",
            vassal = "藩王(pos=3)/副指挥(pos=4) 来自当前赛季公共联盟关系 ImperiumPublicInfo.Alliances：藩国阵营赛季派兵第一=藩王(3)、昨日派兵第一=副指挥(4)；宗主国仍为国王(1)/总指挥(2)；未结盟时不产生；联盟结盟关系通过 147/3..7 ImperiumAllianceHelper 实现，赛季切换清理",
            authorization = "任命守将需请求者职位为国王/藩王/总指挥/副指挥（客户端 isCommander）；罢免需国王或总指挥（客户端 isSelfKing()||isSelfCommander()）；城池归属与目标成员按同阵营或同盟阵营判断（ImperiumAllianceHelper.IsAlliedCamp）",
            defender = "守将只能由本阵营或同盟阵营玩家在己方/同盟已占领城池任命：当前赛季 ImperiumPublicInfo.Cities 中到达结算攻占归属的城池，或 ImperiumMapConfig.initialCampId 的 1801..1816 出生点；目标须为同阵营或同盟阵营且有赛季派兵累计的真实角色；每城最多一名、每名成员最多守一城；到达攻占后自动任命占领方本城个人攻城值最高者为守将（ImperiumSettlementHelper），罢免后回到配置初始守将（defenderAid=0 等）；沿用全服公共实体 ImperiumPublicInfo.Defenders 持久化，当前赛季外不展示",
            storage = "ImperiumPublicInfo.Defenders(SeasonId,NodeId,ActorId,ServerId,Name,Job,Sex,Hp,AppointedAt)；占领归属 ImperiumPublicInfo.Cities(SeasonId,NodeId,OwnerCampId,OccupyTime,UpdatedAt)；147/8/9 成功后同次公共保存追加 ImperiumPublicInfo.ZoneLogs 日志（type=3 任命/type=2 罢免，ImperiumZoneLogHelper）供 147/16 下发"
        },
        clientContract = "S147/1 field15 pos=当前角色真实职位；S147/20 成员 pos=真实职位、defenderNodeId=所守城池；S147/17/27 城市 defenderAid/defenderSid/defenderHp/defenderJob/defenderSex/occupantName 为真实任命数据",
        notImplemented = "皇城个人归属奖励 finalMaxTroops 已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalPersonalRewards，C147/1 幂等邮件投递）/天下共主 finalKing=887 与 txgzRewards 已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalUltimateRewards，C147/1 幂等邮件投递）/赛季排名奖励已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalRankRewards，C147/1 幂等邮件投递）；终占奖励(finalOverlord/finalVassal)发放已实现（ImperiumFinalRewardHelper 赛季结束惰性结算快照 + C147/1 系统邮件投递）；联盟聊天频道已实现（ChatHandler channel=15 赛季内已结盟发言+同同盟在线广播）；士气加成已实现（ImperiumMoraleHelper：攻方生命值 vs 守将生命值 + attackBonus 三段 + 544 特权下限125%，147/27/24/到达结算同源）/归属加成已实现（ImperiumBelongHelper：belongAdd={time:1800,add:2000}，占领保护期内本盟额外士气加成 +20%，belongAddTime 下发，皇城/决战阶段无守护加成）/断路保护（路线连接共享与 canAttack 连通性已实现：ImperiumMapHelper.CanAttack 接入 147/2 派兵校验，未连通 errorCode=8，同盟占领城共享连通源；联盟共享攻城值累加已实现：ImperiumAllianceHelper.SiegeKeyOf + ImperiumMapHelper/ImperiumSettlementHelper；同盟共同占领与藩国 50% 每日/农田奖励已实现：ImperiumAllianceHelper.IsVassalCamp/VassalRewards；皇城非决战每日 24 点结算已实现：ImperiumSettlementHelper.ResolveKingCityAtDay）"
    };
}
