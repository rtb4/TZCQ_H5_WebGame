using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 皇图霸业 147/3..7 联盟结盟（投靠/同意/拒绝/结果/视图）：
/// 147/3 c2sImperiumApplyAlliance{targetCampId}：申请方国王向目标阵营申请投靠（成为藩国）；
/// 147/4 c2sImperiumAcceptAlliance{applicantCampId}：目标阵营国王同意，双方结盟（目标为宗主国）；
/// 147/5 c2sImperiumRejectAlliance{applicantCampId}：目标阵营国王拒绝申请；
/// S147/3 s2cImperiumApplyList：本阵营当前赛季 sentApplyList / receivedApplyList（申请后广播刷新）；
/// S147/6 s2cImperiumAllianceResult{result,targetCampId,zoneId}：操作结果（客户端收到后自动发送 C147/7）；
/// S147/7 s2cImperiumAllianceView{selfAllianceCode,rows}：真实联盟视图（候选宗主行 + 已成立联盟行）。
/// 线上依据 ImperiumBaseConfig.allianceCreateStrArr：赛季第 4 天（openLeagueDay=4）开启结盟，任意两阵营可结盟；
/// 未结盟阵营国王可主动申请投靠其他阵营成为其藩国；收到请求的阵营国王同意后结盟并成为宗主国；
/// 一旦形成结盟本赛季无法解除（关系按赛季持久化，赛季切换清理）。allianceHelpStrArr：宗主国与藩国各自赛季
/// 派兵第一成为国王/藩王，昨日各自派兵第一成为总指挥/副指挥（ImperiumAppointHelper.ComputePositions）。
/// 联盟码 = 100*宗主阵营号 + 藩国阵营号（与客户端 applyAllianceMemberContext 公式及 overlordCampOf 约定一致）。
/// 联盟共享攻城值累加（allianceHelpStrArr 第2条『进攻和防守时，宗主国和藩国的攻城值将累加在一起』）：
/// SiegeKeyOf 把已结盟两阵营映射为同一联盟码，ImperiumMapHelper.BuildCity 的 campAllianceAttackList 合并为
/// 每个联盟一条、city.allianceId=城主所属联盟码；ImperiumSettlementHelper.ResolveCity/ResolveKingCityAtDay
/// 按联盟累计值判定守方/攻方归属。
/// 藩国 50% 奖励（allianceHelpStrArr 第5条『宗主国成员领取全额每日、终占、农田奖励；藩国成员可领取 50% 的上述奖励』）：
/// IsVassalCamp 判定角色阵营为藩国成员；每日占领奖励 147/12/13 与农田奖励 147/14/15 的
/// 可领城池/农田按 IsAlliedCamp 共享（同盟双方共同占领），藩国成员发放配置 dayVassalRewards/dayVassal，
/// 宗主国成员及未结盟阵营发放全额 dayOverlordRewards/dayOverlord；VassalRewards 在未配置藩国数值时按 50% 向下取整回退。
/// 领地路线连接共享与 canAttack 连通性（allianceHelpStrArr 第1条『结盟后，联盟所有已占领的城池，均为共同占领，
/// 领地的路线连接共享』）：ImperiumMapHelper.CanAttack/HasLink/OwnerOf/IsSameCampOrOwnerless 与客户端
/// ImperialSys.canAttack 同源；已结盟时同盟阵营占领城按 IsAlliedCamp 计入己方连通源并可直接攻击，
/// 147/2 派兵前置校验未连通返回 DispatchErrorNotConnected(8)。
/// 联盟聊天频道（allianceHelpStrArr 第3条『新增【联盟】聊天频道，方便联盟成员沟通战术』）：
/// ChatHandler 支持 C30/1 channel=15/S30/1 广播，赛季内已结盟可发言且仅广播给同一联盟在线角色；
/// 联盟集结/进攻防守/取消集结富文本指令（ImperiumCommandChatHelper 严格匹配客户端 sendCommandChat 三条模板，
/// ImperiumTabConfig[4] 国王/总指挥/藩王/副指挥可发布，频道内原样广播由客户端 ImperialSys.onCampChatMessage 消费）已实现。
/// 终占奖励(finalOverlord/finalVassal)发放已由 ImperiumFinalRewardHelper 实现（赛季结束惰性结算 FinalSettles/FinalRewards 快照 + C147/1 幂等系统邮件投递，宗主国全额/藩国成员配置 50% 档）。
/// 已实现：皇城个人归属 finalMaxTroops（ImperiumFinalRewardHelper 赛季结束写入 FinalPersonalRewards，C147/1 幂等邮件投递）、天下共主 finalKing=887/txzRewards 已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalUltimateRewards，C147/1 幂等邮件投递）、士气加成（ImperiumMoraleHelper）、归属加成（ImperiumBelongHelper：占领保护期 1800 秒内本盟额外士气加成 +2000（+20%），belongAddTime 下发，皇城/决战阶段无守护加成）；断路保护（ImperiumBreakHelper）、兵力（驻军/兵力补充）系统（ImperiumTroopsHelper：secondRecover=7/分钟自然恢复、limitTroops+581 上限、每日24点清除超限、征兵令、147/1 lastRecoverTime）已实现；赛季排名奖励已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalRankRewards，C147/1 幂等邮件投递）。
/// </summary>
internal static class ImperiumAllianceHelper
{
    /// <summary>C147/3 c2sImperiumApplyAlliance(targetCampId) 申请投靠。</summary>
    public const int ApplyAllianceMessage = 3;

    /// <summary>C147/4 c2sImperiumAcceptAlliance(applicantCampId) 同意结盟。</summary>
    public const int AcceptAllianceMessage = 4;

    /// <summary>C147/5 c2sImperiumRejectAlliance(applicantCampId) 拒绝结盟。</summary>
    public const int RejectAllianceMessage = 5;

    /// <summary>S147/6 s2cImperiumAllianceResult(result,targetCampId,zoneId) 操作结果。</summary>
    public const int AllianceResultMessage = 6;

    /// <summary>C147/7 空请求 / S147/7 联盟视图（与 ImperiumMapHelper.AllianceViewMessage 一致）。</summary>
    public const int AllianceViewMessage = ImperiumMapHelper.AllianceViewMessage;

    /// <summary>联盟操作结果/错误码（写入 S147/6 result；0 成功）。</summary>
    public const int ErrorNone = 0;
    public const int ErrorNotOpen = 1;
    public const int ErrorLeagueDay = 2;
    public const int ErrorNoPermission = 3;
    public const int ErrorInvalidTarget = 4;
    public const int ErrorAlreadyAllied = 5;
    public const int ErrorAlreadyApplied = 6;
    public const int ErrorNoApplication = 7;
    public const int ErrorRejected = 8;

    /// <summary>缺省结盟开放赛季日（1460 配置 ImperiumBaseConfig.openLeagueDay=4）。</summary>
    private const int DefaultLeagueDay = 4;

    /// <summary>读取 ImperiumBaseConfig.openLeagueDay（缺失/非正时回退 4）；返回值 0 表示不限制。</summary>
    public static int LeagueDay(GameConfig config)
    {
        if (config.Table("ImperiumBaseConfig").TryGetProperty("openLeagueDay", out JsonElement value) &&
            value.TryGetInt32(out int parsed))
            return Math.Max(0, parsed);
        return DefaultLeagueDay;
    }

    /// <summary>联盟操作错误码中文说明（仅写入服务端日志；客户端 S147/6 仅消费 result 触发刷新）。</summary>
    public static string ErrorMessage(int errorCode) => errorCode switch
    {
        ErrorNone => "成功。",
        ErrorNotOpen => "皇图霸业尚未开放或当前没有进行中的赛季。",
        ErrorLeagueDay => $"赛季开启后 {LeagueDayFallback()} 天后可结盟。",
        ErrorNoPermission => "只有本阵营【国王】可以发起或处理结盟申请。",
        ErrorInvalidTarget => "目标阵营无效。",
        ErrorAlreadyAllied => "本方或目标阵营已结盟（本赛季无法解除或再次结盟）。",
        ErrorAlreadyApplied => "已存在相同或相反的待处理结盟申请。",
        ErrorNoApplication => "未找到对应的待处理结盟申请。",
        _ => "结盟操作未通过校验。"
    };

    private static int LeagueDayFallback() => DefaultLeagueDay;

    /// <summary>当前赛季某阵营的联盟码；未结盟返回 0。</summary>
    public static int AllianceCodeOf(ImperiumPublicState.State state, int seasonId, int campId) =>
        AllianceCodeOf(state?.Alliances, seasonId, campId);

    /// <summary>当前赛季某阵营的联盟码（按联盟关系列表读取）；未结盟返回 0。</summary>
    public static int AllianceCodeOf(IReadOnlyList<ImperiumPublicState.AllianceRecord>? alliances,
        int seasonId, int campId)
    {
        if (alliances is null || seasonId <= 0 || campId <= 0)
            return 0;
        return alliances.FirstOrDefault(value =>
            value.SeasonId == seasonId && (value.OverlordCampId == campId || value.VassalCampId == campId))?.AllianceCode ?? 0;
    }

    /// <summary>
    /// 攻城值聚合键：已结盟阵营返回联盟码（100*宗主+藩国，两阵营合并为同一条目），
    /// 未结盟阵营返回自身 campId（与客户端 getAllianceAttackValue(city, selfAllianceCode>0?selfAllianceCode:campId)/
    /// getDefenseSiegeValue(city, city.allianceId) 一致）。
    /// </summary>
    public static int SiegeKeyOf(IReadOnlyList<ImperiumPublicState.AllianceRecord>? alliances,
        int seasonId, int campId)
    {
        int code = AllianceCodeOf(alliances, seasonId, campId);
        return code > 0 ? code : campId;
    }

    /// <summary>当前赛季某阵营的同盟对端阵营号（宗主国返回藩国号；藩国返回宗主国号）；未结盟返回 0。</summary>
    public static int AllyCampOf(ImperiumPublicState.State state, int seasonId, int campId)
    {
        if (state is null || seasonId <= 0 || campId <= 0)
            return 0;
        ImperiumPublicState.AllianceRecord? relation = state.Alliances.FirstOrDefault(value =>
            value.SeasonId == seasonId && (value.OverlordCampId == campId || value.VassalCampId == campId));
        if (relation is null)
            return 0;
        return relation.OverlordCampId == campId ? relation.VassalCampId : relation.OverlordCampId;
    }

    /// <summary>当前赛季某阵营参与的一对一联盟关系（宗主或藩国）；未结盟返回 null。</summary>
    public static ImperiumPublicState.AllianceRecord? AllianceOf(
        IReadOnlyList<ImperiumPublicState.AllianceRecord>? alliances, int seasonId, int campId)
    {
        if (alliances is null || seasonId <= 0 || campId <= 0)
            return null;
        return alliances.FirstOrDefault(value => value.SeasonId == seasonId &&
            (value.OverlordCampId == campId || value.VassalCampId == campId));
    }

    /// <summary>当前赛季某阵营是否为藩国成员（存在有效联盟关系且 VassalCampId==campId）。</summary>
    public static bool IsVassalCamp(IReadOnlyList<ImperiumPublicState.AllianceRecord>? alliances,
        int seasonId, int campId)
    {
        ImperiumPublicState.AllianceRecord? relation = AllianceOf(alliances, seasonId, campId);
        return relation is not null && relation.VassalCampId == campId && relation.OverlordCampId > 0;
    }

    /// <summary>
    /// 藩国成员 50% 奖励（ImperiumBaseConfig.allianceHelpStrArr 第5条『藩国成员可领取 50% 的上述奖励』）：
    /// 配置提供 dayVassal/dayVassalRewards 时直接使用配置数值；未配置时按 dayOverlord 逐项 count/2 向下取整（0 项丢弃）。
    /// </summary>
    public static RewardInfo[] VassalRewards(RewardInfo[] overlord, RewardInfo[] configuredVassal)
    {
        if (configuredVassal.Length > 0)
            return configuredVassal;
        return overlord.Select(reward => new RewardInfo(reward.Type, reward.Id, reward.Count / 2))
            .Where(reward => reward.Count > 0).ToArray();
    }

    /// <summary>判断两个阵营当前赛季是否同阵营或已结盟（含自身）。</summary>
    public static bool IsAlliedCamp(IReadOnlyList<ImperiumPublicState.AllianceRecord>? alliances,
        int seasonId, int campA, int campB)
    {
        if (campA <= 0 || campB <= 0)
            return false;
        if (campA == campB)
            return true;
        if (alliances is null || seasonId <= 0)
            return false;
        return alliances.Any(value => value.SeasonId == seasonId &&
            ((value.OverlordCampId == campA && value.VassalCampId == campB) ||
             (value.OverlordCampId == campB && value.VassalCampId == campA)));
    }

    /// <summary>按当前赛季解析各阵营赛季派兵第一名角色名（国王/藩王名；无赛季派兵记录为空字符串）。</summary>
    public static Dictionary<int, string> FirstRoleNames(IReadOnlyList<RoleInfo> source, GameConfig config, int seasonId)
    {
        Dictionary<int, (int SeasonTroops, long ActorId, string Name)> best = [];
        if (source is null || seasonId <= 0)
            return [];
        foreach (RoleInfo? role in source)
        {
            if (role is null || role.ActorId <= 0 || string.IsNullOrWhiteSpace(role.Name))
                continue;
            (int roleSeasonId, int _, int _, int seasonTroops) = ImperiumTroopsHelper.ReadProgress(role, config);
            if (roleSeasonId != seasonId || seasonTroops <= 0)
                continue;
            (int _, int _, int campId) = ImperiumCampHelper.Read(role, config);
            if (campId <= 0)
                continue;
            if (best.TryGetValue(campId, out (int SeasonTroops, long ActorId, string Name) current) &&
                (current.SeasonTroops > seasonTroops ||
                 (current.SeasonTroops == seasonTroops && current.ActorId < role.ActorId)))
                continue;
            best[campId] = (seasonTroops, role.ActorId, role.Name.Trim());
        }
        return best.ToDictionary(pair => pair.Key, pair => pair.Value.Name);
    }

    /// <summary>构建 S147/3：当前赛季本阵营发出的申请（sentApplyList）与收到的申请（receivedApplyList）。</summary>
    public static ImperiumProtocol.ImperiumAllianceApplyListResponse BuildApplyList(
        ImperiumPublicState.State state, GameConfig config, int seasonId, int campId)
    {
        ImperiumProtocol.ImperiumAllianceApplyListResponse response = new()
        {
            ZoneId = ImperiumCampHelper.ZoneId
        };
        if (state is null || seasonId <= 0 || campId <= 0)
            return response;
        foreach (ImperiumPublicState.AllianceApplyRecord record in state.AllianceApplies
                     .Where(value => value.SeasonId == seasonId)
                     .OrderBy(value => value.CreatedAt).ThenBy(value => value.ApplicantCampId)
                     .ThenBy(value => value.TargetCampId))
        {
            ImperiumProtocol.ImperiumAllianceApplyEntry entry = new()
            {
                ApplicantCampId = record.ApplicantCampId,
                TargetCampId = record.TargetCampId
            };
            if (record.ApplicantCampId == campId)
                response.SentApplyList.Add(entry);
            if (record.TargetCampId == campId)
                response.ReceivedApplyList.Add(entry);
        }
        return response;
    }

    /// <summary>
    /// 构建 S147/7：selfAllianceCode=本阵营同盟码（未结盟0）；
    /// rows=全部可作为宗主国的阵营行（按阵营号升序，已是藩国的阵营不再作为独立候选行），
    /// 未结盟行 overlordCampId=阵营号、overlordKingName=该阵营第一角色名、其余为 0/空/全 0 统计；
    /// 已成立联盟行 extra：overlordAllianceCode=100*宗主+藩国、vassalCampId=藩国号、vassalKingName=藩国第一角色名、
    /// vassalCampName=藩国阵营名、cityStats=藩国当前赛季归属城池按 nodeType 统计（皇城1/主城2/城3/关4）。
    /// </summary>
    public static ImperiumProtocol.ImperiumAllianceViewResponse BuildView(
        ImperiumPublicState.State state, GameConfig config, IReadOnlyList<RoleInfo> source, int seasonId, int campId)
    {
        ImperiumProtocol.ImperiumAllianceViewResponse response = new()
        {
            SelfAllianceCode = state is null ? 0 : AllianceCodeOf(state, seasonId, campId)
        };
        if (state is null || seasonId <= 0 || campId <= 0)
            return response;
        int campCount = ImperiumCampHelper.CampCount(config);
        if (campCount <= 0)
            return response;
        Dictionary<int, string> firstNames = FirstRoleNames(source, config, seasonId);
        HashSet<int> vassalCamps = state.Alliances.Where(value => value.SeasonId == seasonId)
            .Select(value => value.VassalCampId).ToHashSet();
        for (int camp = 1; camp <= campCount; camp++)
        {
            if (vassalCamps.Contains(camp))
                continue;
            ImperiumPublicState.AllianceRecord? relation = state.Alliances.FirstOrDefault(value =>
                value.SeasonId == seasonId && value.OverlordCampId == camp);
            ImperiumProtocol.ImperiumAllianceViewRow row = new()
            {
                OverlordCampId = camp,
                OverlordAllianceCode = relation?.AllianceCode ?? 0,
                OverlordKingName = firstNames.GetValueOrDefault(camp, ""),
                VassalCampId = relation?.VassalCampId ?? 0,
                VassalKingName = relation is null ? "" : firstNames.GetValueOrDefault(relation.VassalCampId, ""),
                CityStats = BuildCityStats(state, config, seasonId, relation?.VassalCampId ?? 0),
                VassalCampName = relation is null
                    ? ""
                    : ImperiumCampHelper.CampName(config, relation.VassalCampId, ImperiumCampHelper.ZoneId)
            };
            response.Rows.Add(row);
        }
        return response;
    }

    /// <summary>统计指定阵营当前赛季归属城池（公共占领记录优先，缺省配置 initialCampId）按 nodeType 分类数量。</summary>
    private static ImperiumProtocol.ImperiumAllianceCampCityStats BuildCityStats(
        ImperiumPublicState.State state, GameConfig config, int seasonId, int campId)
    {
        // proto2 required 标量必须显式赋值（触发 Has 位），否则全 0 统计会编码成空消息导致客户端缺少 required 字段。
        ImperiumProtocol.ImperiumAllianceCampCityStats stats = new()
        {
            KingCity = 0,
            MainCity = 0,
            City = 0,
            Pass = 0
        };
        if (seasonId <= 0 || campId <= 0)
            return stats;
        Dictionary<int, int> owned = state.Cities.Where(value => value.SeasonId == seasonId && value.OwnerCampId > 0)
            .GroupBy(value => value.NodeId).ToDictionary(group => group.Key, group => group.Last().OwnerCampId);
        foreach ((int nodeId, JsonElement row) in ImperiumMapHelper.Nodes(config))
        {
            int owner = owned.TryGetValue(nodeId, out int currentOwner) && currentOwner > 0
                ? currentOwner
                : Int(row, "initialCampId");
            if (owner != campId)
                continue;
            switch (Int(row, "nodeType"))
            {
                case 1: stats.KingCity++; break;
                case 2: stats.MainCity++; break;
                case 3: stats.City++; break;
                case 4: stats.Pass++; break;
            }
        }
        return stats;
    }

    /// <summary>147/3 申请投靠只读校验：赛季/系统开放、赛季日>=openLeagueDay、请求者为国王、目标合法、双方未结盟、无重复/反向申请。</summary>
    public static int ApplyErrorCode(RoleInfo requester, IReadOnlyList<RoleInfo> source, GameConfig config,
        ImperiumPublicState.State state, int targetCampId, out int requesterCampId)
    {
        requesterCampId = 0;
        if (requester is null || !requester.Game.OpenSystems.Contains(ImperiumBattlePassHelper.SystemId))
            return ErrorNotOpen;
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null)
            return ErrorNotOpen;
        if (!LeagueDayOpen(config))
            return ErrorLeagueDay;
        (int _, int _, int campId) = ImperiumCampHelper.Read(requester, config);
        requesterCampId = campId;
        if (campId <= 0)
            return ErrorNoPermission;
        if (ImperiumAppointHelper.PositionOf(source, config, requester.ActorId, state.Alliances,
                season.Value.SeasonId) != ImperiumAppointHelper.PositionKing)
            return ErrorNoPermission;
        int campCount = ImperiumCampHelper.CampCount(config);
        if (targetCampId < 1 || targetCampId > campCount || targetCampId == campId)
            return ErrorInvalidTarget;
        int seasonId = season.Value.SeasonId;
        if (AllianceCodeOf(state, seasonId, campId) > 0 || AllianceCodeOf(state, seasonId, targetCampId) > 0)
            return ErrorAlreadyAllied;
        if (state.AllianceApplies.Any(value => value.SeasonId == seasonId &&
                ((value.ApplicantCampId == campId && value.TargetCampId == targetCampId) ||
                 (value.ApplicantCampId == targetCampId && value.TargetCampId == campId))))
            return ErrorAlreadyApplied;
        return ErrorNone;
    }

    /// <summary>147/4 同意结盟只读校验：开放/赛季日、请求者为国王、存在 applicantCampId→本阵营的申请、双方未结盟。</summary>
    public static int AcceptErrorCode(RoleInfo requester, IReadOnlyList<RoleInfo> source, GameConfig config,
        ImperiumPublicState.State state, int applicantCampId, out int requesterCampId)
    {
        requesterCampId = 0;
        if (requester is null || !requester.Game.OpenSystems.Contains(ImperiumBattlePassHelper.SystemId))
            return ErrorNotOpen;
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null)
            return ErrorNotOpen;
        if (!LeagueDayOpen(config))
            return ErrorLeagueDay;
        (int _, int _, int campId) = ImperiumCampHelper.Read(requester, config);
        requesterCampId = campId;
        if (campId <= 0)
            return ErrorNoPermission;
        if (ImperiumAppointHelper.PositionOf(source, config, requester.ActorId, state.Alliances,
                season.Value.SeasonId) != ImperiumAppointHelper.PositionKing)
            return ErrorNoPermission;
        int campCount = ImperiumCampHelper.CampCount(config);
        if (applicantCampId < 1 || applicantCampId > campCount || applicantCampId == campId)
            return ErrorInvalidTarget;
        int seasonId = season.Value.SeasonId;
        if (!state.AllianceApplies.Any(value => value.SeasonId == seasonId &&
                value.ApplicantCampId == applicantCampId && value.TargetCampId == campId))
            return ErrorNoApplication;
        if (AllianceCodeOf(state, seasonId, campId) > 0 ||
            AllianceCodeOf(state, seasonId, applicantCampId) > 0)
            return ErrorAlreadyAllied;
        return ErrorNone;
    }

    /// <summary>147/5 拒绝结盟只读校验：开放/赛季日、请求者为国王、存在 applicantCampId→本阵营的申请。</summary>
    public static int RejectErrorCode(RoleInfo requester, IReadOnlyList<RoleInfo> source, GameConfig config,
        ImperiumPublicState.State state, int applicantCampId, out int requesterCampId)
    {
        requesterCampId = 0;
        if (requester is null || !requester.Game.OpenSystems.Contains(ImperiumBattlePassHelper.SystemId))
            return ErrorNotOpen;
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null)
            return ErrorNotOpen;
        if (!LeagueDayOpen(config))
            return ErrorLeagueDay;
        (int _, int _, int campId) = ImperiumCampHelper.Read(requester, config);
        requesterCampId = campId;
        if (campId <= 0)
            return ErrorNoPermission;
        if (ImperiumAppointHelper.PositionOf(source, config, requester.ActorId, state.Alliances,
                season.Value.SeasonId) != ImperiumAppointHelper.PositionKing)
            return ErrorNoPermission;
        int campCount = ImperiumCampHelper.CampCount(config);
        if (applicantCampId < 1 || applicantCampId > campCount || applicantCampId == campId)
            return ErrorInvalidTarget;
        int seasonId = season.Value.SeasonId;
        if (!state.AllianceApplies.Any(value => value.SeasonId == seasonId &&
                value.ApplicantCampId == applicantCampId && value.TargetCampId == campId))
            return ErrorNoApplication;
        return ErrorNone;
    }

    /// <summary>写入一条待处理申请（同赛季同方向已存在时不重复写入）。</summary>
    public static void AppendApply(ImperiumPublicState.State state, int seasonId, int applicantCampId,
        int targetCampId, int nowUnix)
    {
        if (state.AllianceApplies.Any(value => value.SeasonId == seasonId &&
                value.ApplicantCampId == applicantCampId && value.TargetCampId == targetCampId))
            return;
        state.AllianceApplies.Add(new ImperiumPublicState.AllianceApplyRecord
        {
            SeasonId = seasonId,
            ApplicantCampId = applicantCampId,
            TargetCampId = targetCampId,
            CreatedAt = nowUnix
        });
    }

    /// <summary>同意申请：移除双方全部待处理申请（申请方↔宗主国），写入一对一联盟关系（联盟码=100*宗主+藩国）。</summary>
    public static bool AcceptApply(ImperiumPublicState.State state, int seasonId, int applicantCampId,
        int overlordCampId, int nowUnix)
    {
        state.AllianceApplies.RemoveAll(value => value.SeasonId == seasonId &&
            (value.ApplicantCampId == applicantCampId || value.TargetCampId == applicantCampId ||
             value.ApplicantCampId == overlordCampId || value.TargetCampId == overlordCampId));
        if (state.Alliances.Any(value => value.SeasonId == seasonId &&
                (value.OverlordCampId == overlordCampId || value.VassalCampId == overlordCampId ||
                 value.OverlordCampId == applicantCampId || value.VassalCampId == applicantCampId)))
            return false;
        state.Alliances.Add(new ImperiumPublicState.AllianceRecord
        {
            SeasonId = seasonId,
            OverlordCampId = overlordCampId,
            VassalCampId = applicantCampId,
            AllianceCode = 100 * overlordCampId + applicantCampId,
            CreatedAt = nowUnix
        });
        return true;
    }

    /// <summary>拒绝申请：仅移除该条待处理申请，不产生联盟关系。</summary>
    public static bool RejectApply(ImperiumPublicState.State state, int seasonId, int applicantCampId, int targetCampId) =>
        state.AllianceApplies.RemoveAll(value => value.SeasonId == seasonId &&
            value.ApplicantCampId == applicantCampId && value.TargetCampId == targetCampId) > 0;

    /// <summary>赛季第 openLeagueDay 天是否已到（openLeagueDay<=0 不限制；赛季外 false）。</summary>
    public static bool LeagueDayOpen(GameConfig config)
    {
        if (ImperiumBattlePassHelper.CurrentSeason(config) is null)
            return false;
        int day = LeagueDay(config);
        return day <= 0 || ImperiumBountyHelper.SeasonDay(config) >= day;
    }

    /// <summary>读取整数配置字段，缺失或类型不符时返回零。</summary>
    private static int Int(JsonElement row, string name) =>
        row.TryGetProperty(name, out JsonElement value) && value.TryGetInt32(out int result) ? result : 0;

    /// <summary>只读诊断：147/3..7 联盟协议、规则与未实现项。</summary>
    public static object Status(GameConfig config) => new
    {
        implemented = true,
        protocol = new
        {
            applyAlliance = $"C{ImperiumBattlePassHelper.SystemId}/{ApplyAllianceMessage} c2sImperiumApplyAlliance(targetCampId) -> S{ImperiumBattlePassHelper.SystemId}/{ApplyAllianceMessage} s2cImperiumApplyList(sentApplyList,receivedApplyList,zoneId) + S{ImperiumBattlePassHelper.SystemId}/{AllianceResultMessage} s2cImperiumAllianceResult(result,targetCampId,zoneId)",
            acceptAlliance = $"C{ImperiumBattlePassHelper.SystemId}/{AcceptAllianceMessage} c2sImperiumAcceptAlliance(applicantCampId) -> S{ImperiumBattlePassHelper.SystemId}/{AllianceResultMessage} s2cImperiumAllianceResult(result,targetCampId,zoneId)（客户端随后自动 C{ImperiumBattlePassHelper.SystemId}/{AllianceViewMessage} 刷新视图）",
            rejectAlliance = $"C{ImperiumBattlePassHelper.SystemId}/{RejectAllianceMessage} c2sImperiumRejectAlliance(applicantCampId) -> S{ImperiumBattlePassHelper.SystemId}/{AllianceResultMessage} s2cImperiumAllianceResult(result,targetCampId,zoneId)",
            allianceView = $"C{ImperiumBattlePassHelper.SystemId}/{AllianceViewMessage} c2sImperiumAllianceView(empty) -> S{ImperiumBattlePassHelper.SystemId}/{AllianceViewMessage} s2cImperiumAllianceView(selfAllianceCode,rows: overlordCampId,overlordAllianceCode,overlordKingName,vassalCampId,vassalKingName,cityStats(kingCity/mainCity/city/pass),vassalCampName)"
        },
        rules = new
        {
            open = $"赛季进行中且赛季日>=ImperiumBaseConfig.openLeagueDay（配置={LeagueDay(config)}，客户端 getSeasonDay()<openLeagueDay 拒绝）；赛季外返回空列表/空视图",
            apply = "申请方必须为当前阵营赛季派兵第一（国王 pos=1）；目标阵营 1..16 且非己方；双方均未结盟；无同向或反向待处理申请",
            accept = "处理方必须为当前阵营赛季派兵第一（国王 pos=1）；必须存在 applicantCampId→本阵营 的待处理申请；双方均未结盟；接受后移除双方全部待处理申请并写入联盟关系",
            reject = "处理方必须为国王且存在对应待处理申请；仅移除申请不产生关系",
            noBreak = "一旦形成结盟本赛季无法解除（无解除协议），关系按角色 SeasonId 保存并随 ImperiumSettlementHelper.Advance 赛季切换清理旧赛季 Alliances/AllianceApplies",
            allianceCode = "AllianceCode=100*OverlordCampId+VassalCampId；S147/1 field14 allianceId=本阵营联盟码（未结盟0）；S147/20 成员 allianceId=本阵营联盟码（未结盟0），客户端 applyAllianceMemberContext 以 allianceId===100*overlord+vassal && campId===vassalCampId 区分藩国成员（isSuzerain=false）",
            positions = "宗主国赛季派兵第一=国王(pos=1)、昨日派兵第一=总指挥(pos=2)；藩国赛季派兵第一=藩王(pos=3)、昨日派兵第一=副指挥(pos=4)（ImperiumAppointHelper.ComputePositions，线上依据 allianceHelpStrArr 第4条）",
            view = "rows 按候选宗主国阵营号 1..16 升序：未结盟行 overlordCampId=阵营号/overlordKingName=该阵营赛季派兵第一角色名/其余0空；已成立联盟行（宗主行）overlordAllianceCode=联盟码、vassalCampId=藩国号、vassalKingName=藩国第一角色名、vassalCampName=藩国阵营名、cityStats=藩国当前赛季归属城池按 nodeType 统计（1皇城/2主城/3城/4关，1801..1816出生点与农田不计）；已是藩国的阵营不再作为独立候选行（避免第三方再次申请）",
            storage = "ImperiumPublicInfo.AllianceApplies(SeasonId,ApplicantCampId,TargetCampId,CreatedAt) 与 ImperiumPublicInfo.Alliances(SeasonId,OverlordCampId,VassalCampId,AllianceCode,CreatedAt)；ImperiumPublicState 读写/复制/保存/Validate/赛季清理；C147/1 与 C147/7 响应附带推送本人视角 S147/3 申请列表，Apply/Accept/Reject 成功广播 S147/3，Accept/Reject 广播 S147/6，Accept 成功重推全部在线 S147/1（刷新 allianceId/pos）",
            siegeSharing = "联盟共享攻城值累加（allianceHelpStrArr 第2条『进攻和防守时，宗主国和藩国的攻城值将累加在一起』）：SiegeKeyOf=已结盟返回 AllianceCode(100*宗主+藩国)/未结盟返回 campId；ImperiumMapHelper.BuildCity 的 city.allianceId=城主所属联盟码（未结盟=ownerCampId），campAllianceAttackList 按 SiegeKeyOf 聚合成每联盟一条（同盟双方个人/阵营攻城值相加）；ImperiumSettlementHelper.ResolveCity/ResolveKingCityAtDay 的守方值=守方联盟累计（无主=initShield）、攻方=其他联盟累计，攻方最高联盟超过守方时由该联盟内本城累计贡献最高的阵营（同值 campId 升序）获得归属（同盟共享占领，不互攻自身联盟城池）；个人榜 147/23/派兵记录 147/24/阵营统计 147/26 仍按个人/阵营真实数据",
            vassalReward50 = "藩国成员 50% 奖励（allianceHelpStrArr 第5条『宗主国成员领取全额每日、终占、农田奖励；藩国成员可领取 50% 的上述奖励』）：IsVassalCamp=当前赛季联盟关系中 VassalCampId==本阵营；每日占领奖励 147/12/13 与农田奖励 147/14/15 的可领城池/农田按 IsAlliedCamp 共享（同盟双方城池共同占领），藩国成员实发 dayVassalRewards/dayVassal（配置数值，未配置时按 dayOverlord 逐项 /2 向下取整回退），宗主国成员与未结盟阵营实发全额 dayOverlordRewards/dayOverlord；每日占领奖励守将本人仍叠加 defenderDailyReward；终占奖励 finalOverlord/finalVassal 发放已由 ImperiumFinalRewardHelper 实现（赛季结束 EndUnix 后惰性结算 FinalSettles/FinalRewards 快照：本联盟最终占领的 29 个配置城池逐城按角色身份取 finalOverlord/finalVassal 并合并，C147/1 登录时经系统邮件幂等投递 DeliveryKey=imperium-final:{seasonId}:{actorId}）；昨日镇守锁存未实现",
            routeSharing = "领地路线连接共享与 canAttack 连通性（allianceHelpStrArr 第1条）：ImperiumMapHelper.CanAttack 与客户端 ImperialSys.canAttack 同源；目标无主/己方/同盟直接允许派兵，敌方城池须存在己方/同盟/无主节点（含出生点/农田/全部 ImperiumMapConfig 节点，归属=Cities/initialCampId）与目标存在 ImperiumMapLinkConfig 连线；已结盟时同盟阵营占领城（IsAlliedCamp）同样作为连通源并可直接攻击；147/2 派兵前置校验未连通返回 errorCode=8（DispatchErrorNotConnected）且不扣兵力；个人占领后的连通扩张由此按真实归属动态生效",
            allianceChat = "联盟聊天频道（allianceHelpStrArr 第3条『新增【联盟】聊天频道，方便联盟成员沟通战术』；ChatChannelConfig[15] channelName=联盟/sysId=355/channel=15/cls=ChatImperialPanel）：ChatHandler 的 C30/1 开放 channel=15；发言前 AdvanceImperiumSnapshotAsync 取当前赛季公共联盟快照，要求进行中赛季且角色 OpenSystems 含 1104、AllianceCodeOf>0，否则提示「皇图霸业尚未开放，无法在联盟频道发言。」/「加入联盟后才可在联盟频道发言。」且不提交事件不广播；S30/1 的 4×int 追加 imperialCampId/imperialAllianceId/imperialPos/imperialZone（世界/跨服为0），与客户端 ChatMessageInfo.setChatInfo 完整布局一致；仅向 AllianceCodeOf 与发言者相同的在线准确所有者广播（宗主国与藩国双向），非同盟/离线不接收；含 &E:16,<enc>,<type>&T: 的文本按集结指令严格模板解析与指挥官权限校验后原样广播",
            allianceCommand = "联盟集结/进攻防守/取消集结富文本指令（ImperiumTabConfig[4]『国王/总指挥/藩王/副指挥可对目标领地发布[进攻集结]或[防守集结]的战斗指令』；客户端 ImperialSys.sendCommandChat/onCampChatMessage/cancelRallyCommand；ChatLinkEnum.ImperialCityJump=16；ImperialCommandType SHOUT=1/RALLY=2/CANCEL_RALLY=3）：ImperiumCommandChatHelper 严格匹配客户端三条完整模板（含 ImperiumMapConfig.nodeName 与 ImperialChatCodec a..j 节点编码），目标节点须存在且 canOccupy=1；ChatHandler 在 CommitGameplayAsync 候选内校验职位 IsCommander（pos1..4），非指挥官提示「只有【国王】【藩王】【总指挥】【副指挥】可以进行喊话/集结。」、非法格式提示「联盟集结指令格式无效。」均不提交事件不广播；成功后同联盟在线广播，客户端解析更新 rallyAttackNodeId/defenseNodeId/shoutOutRecords（CANCEL_RALLY 清除对应 RALLY 记录），日志「皇图霸业联盟频道集结指令：...」"
        },
        clientContract = "S147/3 sentApplyList/receivedApplyList 驱动 ImperialAllianceSignItem 的 sent/received 操作；S147/6 触发 postAllianceResult 后客户端自动 sendAllianceView；S147/7 selfAllianceCode 写入 ImperialSys.selfAllianceCode（getAllyCampId/getSelfAllianceRow/isSameAllianceCamp/getAllyCampIdOf 依赖）；S147/1 allianceId 同时写入 selfAllianceCode（postBaseInfo 覆盖）；S147/20 allianceId/pos 驱动联盟成员面板与藩国标识；147/17/27 city.allianceId + campAllianceAttackList 驱动 getDefenseSiegeValue/getMaxAttackEntry/getOccupyPercent/getOccupyAttackSiegeValue/getAllianceAttackValue；ImperialFarmlandInfoWin.isVassal/getRewards 按 selfAllianceCode+campId 取 dayVassal/dayOverlord；ImperialFirstOccupyRewardBuilder.buildData 按 isSameAllianceCamp(ownerCampId) 展示共同占领城池；ImperialSys.canAttack 依赖 cityMap(147/17 全量) + ImperiumMapLinkConfig 连线 + isSameAllianceCamp(ownerCampId)，服务端 ImperiumMapHelper.CanAttack 逐条同源复刻；联盟聊天 S30/1 channel=15 驱动 ChatSys.chatData[ChatPanelType.Imperial=11] 与 ChatImperialPanel，ChatPlayerData 按 imperialPos 显示 chat_htby_pos{1..4} 职位图标，insertChatMsg 调用 ImperialSys.onCampChatMessage 解析集结指令并更新本地集结目标/防守目标/喊话记录；ImperialCityInfoWin.onShoutOut/onGather 按指挥官权限经 sys.sendCommandChat(1/2) 生成固定模板，取消集结经 cancelRallyCommand 发 CANCEL_RALLY(3)",
        notImplemented = "终占奖励(finalOverlord/finalVassal)发放已实现（ImperiumFinalRewardHelper：赛季结束 EndUnix 后首次 Imperium 请求惰性结算 FinalSettles/FinalRewards 快照，按本联盟最终占领城池向参与派兵角色合并 finalOverlord（宗主国全额）/finalVassal（藩国 50% 档），C147/1 登录经 CommitGameplayAsync 候选内 MailHelper.Add 幂等投递系统邮件，客户端 UserMail 系统 8 可领取）；皇城个人归属 finalMaxTroops 已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalPersonalRewards，C147/1 幂等邮件投递）/天下共主 finalKing=887 与 txgzRewards 已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalUltimateRewards，C147/1 幂等邮件投递）/士气加成已实现（ImperiumMoraleHelper：攻方生命值 vs 守将生命值 + attackBonus 三段 + 544 特权下限125%）/归属加成已实现（ImperiumBelongHelper：占领保护期 1800 秒内本盟额外士气加成 +2000（+20%），belongAddTime 下发，皇城/决战阶段无守护加成）/断路保护已实现（ImperiumBreakHelper），兵力（驻军/兵力补充）系统已实现（ImperiumTroopsHelper：secondRecover=7/分钟自然恢复、limitTroops+581 上限、每日24点清除超限、征兵令、147/1 lastRecoverTime）（赛季排名奖励已实现：ImperiumFinalRewardHelper 赛季结束写入 FinalRankRewards，C147/1 幂等邮件投递）；联盟聊天频道与联盟集结/进攻防守/取消集结富文本指令已实现（ChatHandler C30/1 channel=15 赛季内已结盟发言 + 同联盟在线广播 + imperial 4×int 布局补齐 + ImperiumCommandChatHelper 严格模板解析与指挥官权限校验）；路线连接共享与 canAttack 连通性已由 ImperiumMapHelper.CanAttack 接入 147/2 派兵校验（未连通 errorCode=8）；玩家占领后连通扩张随真实城市归属动态生效"
    };
}
