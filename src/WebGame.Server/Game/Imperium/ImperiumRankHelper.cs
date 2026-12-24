using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 皇图霸业 147/19 赛季派兵榜、147/21 阵营最强武力榜与 147/20 阵营成员列表：
/// 全部基于本服真实角色存档（当前赛季 ImperiumTroops.SeasonTroops、权威阵营 ImperiumCamp、
/// 角色名/职业/性别/当前生命/当前可用兵力），只读聚合，不修改任何角色状态、不发放奖励、不伪造占领或任命。
/// 线上主包确认 147 无客户端榜单写入协议，榜单与成员均由服务端权威下发。
/// </summary>
internal static class ImperiumRankHelper
{
    /// <summary>C147/19 c2sImperiumTroopsRank 空请求与 S147/19 赛季派兵榜响应。</summary>
    public const int TroopsRankMessage = 19;

    /// <summary>C147/20 c2sImperiumAllianceMemberList 空请求与 S147/20 成员列表响应。</summary>
    public const int AllianceMemberListMessage = 20;

    /// <summary>C147/21 c2sImperiumSeasonTroopsRank(zoneId,campId) 与 S147/21 阵营最强武力榜响应。</summary>
    public const int SeasonTroopsRankMessage = 21;

    /// <summary>147/21 客户端 ImperialServerStrongWin 固定展示的 1..5 名次数。</summary>
    public const int SeasonTroopsRankLimit = 5;

    /// <summary>ImperiumTroopsRewardsConfig 缺失时的榜单名次上限（配置最大 rank 区间尾 999）。</summary>
    public const int DefaultTroopsRankLimit = 999;

    /// <summary>
    /// 读取 ImperiumTroopsRewardsConfig 各档位 rank 区间尾的最大值，作为 147/19 返回名次上限，
    /// 使客户端 ImperialRankItem 所有名次档位都能在榜单中匹配真实角色。
    /// </summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>正整数名次上限，缺失时回退 999。</returns>
    public static int TroopsRankLimit(GameConfig config)
    {
        int limit = 0;
        try
        {
            foreach (JsonProperty pair in config.Table("ImperiumTroopsRewardsConfig").EnumerateObject())
            {
                if (pair.Value.ValueKind != JsonValueKind.Object ||
                    !pair.Value.TryGetProperty("rank", out JsonElement rank) || rank.ValueKind != JsonValueKind.Array ||
                    rank.GetArrayLength() == 0)
                    continue;
                int max = rank.EnumerateArray().Select(value => value.TryGetInt32(out int parsed) ? parsed : 0).Max();
                limit = Math.Max(limit, max);
            }
        }
        catch (Exception)
        {
            // 配置缺失时按固定主包最大档位 999 回退，不阻断真实排行榜查询。
            return DefaultTroopsRankLimit;
        }
        return limit > 0 ? limit : DefaultTroopsRankLimit;
    }

    /// <summary>
    /// 构建 147/19 赛季派兵榜：仅统计当前赛季内 SeasonTroops&gt;0 的真实角色（含离线角色），
    /// 按赛季派兵累计降序、ActorId 升序稳定排名，rank 从 1 连续递增，最多返回配置最大名次（999）。
    /// 赛季外返回空榜，不创建虚构赛季数据。
    /// </summary>
    /// <param name="source">本服完整角色快照（持久角色合并在线缓存）。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>可直接编码的 S147/19 响应。</returns>
    public static ImperiumProtocol.ImperiumTroopsRankResponse BuildTroopsRank(IReadOnlyList<RoleInfo> source,
        GameConfig config)
    {
        ImperiumProtocol.ImperiumTroopsRankResponse response = new();
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null)
            return response;
        (long ActorId, string Name, string CampName, int SeasonTroops)[] rows = source
            .Where(role => role is not null && role.ActorId > 0 && !string.IsNullOrWhiteSpace(role.Name))
            .Select(role =>
            {
                (int _, int _, int seasonTroops) = ReadStat(role, config);
                (int _, int _, int campId) = ImperiumCampHelper.Read(role, config);
                string campName = ImperiumCampHelper.CampName(config, campId, ImperiumCampHelper.ZoneId);
                return (ActorId: role.ActorId, Name: role.Name.Trim(), CampName: campName, SeasonTroops: seasonTroops);
            })
            .Where(row => row.SeasonTroops > 0 && row.CampName.Length > 0)
            .OrderByDescending(row => row.SeasonTroops)
            .ThenBy(row => row.ActorId)
            .Take(TroopsRankLimit(config))
            .ToArray();
        for (int index = 0; index < rows.Length; index++)
        {
            response.Ranks.Add(new ImperiumProtocol.ImperiumTroopsRankEntry
            {
                Rank = index + 1,
                CampName = rows[index].CampName,
                PlayerName = rows[index].Name,
                SeasonTroops = rows[index].SeasonTroops
            });
        }
        return response;
    }

    /// <summary>
    /// 构建 147/21 阵营最强武力榜：校验请求赛区（zoneId 须等于本服赛区编号）与阵营（1..campCount），
    /// 仅返回该阵营当前赛季真实 SeasonTroops&gt;0 的角色，按赛季派兵累计降序、ActorId 升序取前 5 名，
    /// 名次由客户端 postBattlePassRank 按数组顺序生成；赛季外、赛区或阵营无效返回空榜。
    /// </summary>
    /// <param name="source">本服完整角色快照。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="zoneId">客户端请求的赛区编号。</param>
    /// <param name="campId">客户端请求的阵营编号。</param>
    /// <returns>可直接编码的 S147/21 响应。</returns>
    public static ImperiumProtocol.ImperiumSeasonTroopsRankResponse BuildSeasonTroopsRank(
        IReadOnlyList<RoleInfo> source, GameConfig config, int zoneId, int campId)
    {
        ImperiumProtocol.ImperiumSeasonTroopsRankResponse response = new();
        if (ImperiumBattlePassHelper.CurrentSeason(config) is null)
            return response;
        if (zoneId != ImperiumCampHelper.ZoneId || campId < 1 || campId > ImperiumCampHelper.CampCount(config))
            return response;
        (long ActorId, int ServerId, string Name, int SeasonTroops, int CampId)[] rows = source
            .Where(role => role is not null && role.ActorId > 0 && !string.IsNullOrWhiteSpace(role.Name))
            .Select(role =>
            {
                (int _, int _, int seasonTroops) = ReadStat(role, config);
                (int _, int _, int camp) = ImperiumCampHelper.Read(role, config);
                return (role.ActorId, role.ServerId, Name: role.Name.Trim(), SeasonTroops: seasonTroops, CampId: camp);
            })
            .Where(row => row.CampId == campId && row.SeasonTroops > 0)
            .OrderByDescending(row => row.SeasonTroops)
            .ThenBy(row => row.ActorId)
            .Take(SeasonTroopsRankLimit)
            .ToArray();
        foreach (var row in rows)
        {
            response.Ranks.Add(new ImperiumProtocol.ImperiumSeasonTroopsRankEntry
            {
                Aid = row.ActorId,
                Sid = row.ServerId,
                SeasonTroops = row.SeasonTroops,
                PlayerName = row.Name
            });
        }
        return response;
    }

    /// <summary>
    /// 构建 147/20 成员列表：返回当前角色所在阵营（未结盟）或本阵营与同盟阵营（已结盟，allyCampId>0）的全部真实角色
    /// （含离线角色与自己），按赛季派兵累计降序、ActorId 升序排列。字段均为角色真实存档：
    /// playerName=角色名、troops=当前可用兵力、seasonTroops=赛季派兵累计、aid=ActorId、campId=阵营编号、
    /// campName=阵营名、job=职业、sex=性别、hp=当前生命；pos=ImperiumAppointHelper.ComputePositions 计算的
    /// 真实职位（国王1/总指挥2/藩王3/副指挥4；客户端按职位权重排序）；defenderNodeId=147/8 真实任命的守将城池节点；
    /// allianceId=当前赛季同盟码（未结盟0；客户端 applyAllianceMemberContext 按 allianceId===100*overlord+vassal
    /// 且 campId===vassalCampId 判定藩国成员 isSuzerain=false）；headFrameId/urlIdx 无真实来源保持 0。
    /// </summary>
    /// <param name="source">本服完整角色快照。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="selfCampId">当前角色阵营编号（ImperiumCampHelper.Read 的 campId；0 表示无阵营）。</param>
    /// <param name="positions">ComputePositions 得到的 ActorId→职位映射；null 表示无职位。</param>
    /// <param name="defenders">当前赛季公共实体中的真实守将任命；null 表示无任命。</param>
    /// <param name="allyCampId">当前赛季同盟对端阵营号；0 表示未结盟。</param>
    /// <param name="allianceCode">当前赛季本阵营联盟码；0 表示未结盟。</param>
    /// <returns>可直接编码的 S147/20 响应。</returns>
    public static ImperiumProtocol.ImperiumAllianceMemberListResponse BuildAllianceMembers(
        IReadOnlyList<RoleInfo> source, GameConfig config, int selfCampId,
        IReadOnlyDictionary<long, int>? positions = null,
        IReadOnlyList<ImperiumPublicState.DefenderRecord>? defenders = null,
        int allyCampId = 0, int allianceCode = 0)
    {
        ImperiumProtocol.ImperiumAllianceMemberListResponse response = new();
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null || selfCampId <= 0)
            return response;
        int currentSeason = season.Value.SeasonId;
        (long ActorId, int CampId, string CampName, int Troops, int SeasonTroops, RoleInfo Role)[] rows = source
            .Where(role => role is not null && role.ActorId > 0 && !string.IsNullOrWhiteSpace(role.Name))
            .Select(role =>
            {
                (int _, int troops, int seasonTroops) = ReadStat(role, config);
                (int _, int _, int campId) = ImperiumCampHelper.Read(role, config);
                string campName = ImperiumCampHelper.CampName(config, campId, ImperiumCampHelper.ZoneId);
                return (role.ActorId, CampId: campId, CampName: campName, Troops: troops,
                    SeasonTroops: seasonTroops, Role: role);
            })
            .Where(row => (row.CampId == selfCampId || (allyCampId > 0 && row.CampId == allyCampId)) &&
                row.CampName.Length > 0)
            .OrderByDescending(row => row.SeasonTroops)
            .ThenBy(row => row.ActorId)
            .ToArray();
        foreach (var row in rows)
        {
            ImperiumPublicState.DefenderRecord? defender = defenders?.FirstOrDefault(value =>
                value.SeasonId == currentSeason && value.ActorId == row.ActorId);
            response.Members.Add(new ImperiumProtocol.ImperiumAllianceMemberEntry
            {
                PlayerName = row.Role.Name.Trim(),
                DefenderNodeId = defender?.NodeId ?? 0,
                Troops = row.Troops,
                SeasonTroops = row.SeasonTroops,
                Pos = positions?.GetValueOrDefault(row.ActorId, 0) ?? 0,
                Aid = row.ActorId,
                CampId = row.CampId,
                AllianceId = allyCampId > 0 ? allianceCode : 0,
                CampName = row.CampName,
                Job = row.Role.Job,
                Sex = row.Role.Sex,
                Hp = row.Role.Hp,
                HeadFrameId = 0,
                UrlIdx = 0
            });
        }
        return response;
    }

    /// <summary>只读读取角色当前赛季的真实可用兵力与赛季派兵累计；赛季外或不匹配时返回 0，不修改角色。</summary>
    private static (int SeasonId, int Troops, int SeasonTroops) ReadStat(RoleInfo role, GameConfig config)
    {
        (int seasonId, int troops, _, int seasonTroops) = ImperiumTroopsHelper.ReadProgress(role, config);
        return (seasonId, troops, seasonTroops);
    }

    /// <summary>只读诊断：147/19/20/21 协议契约、真实数据来源、排序与边界规则，不修改任何角色状态。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>可序列化诊断对象。</returns>
    public static object Status(GameConfig config) => new
    {
        implemented = true,
        protocol = new
        {
            troopsRank = $"C{ImperiumBattlePassHelper.SystemId}/{TroopsRankMessage} c2sImperiumTroopsRank(empty) -> " +
                $"S{ImperiumBattlePassHelper.SystemId}/{TroopsRankMessage} s2cImperiumTroopsRank(ranks: rank,campName,playerName,seasonTroops)",
            allianceMemberList = $"C{ImperiumBattlePassHelper.SystemId}/{AllianceMemberListMessage} c2sImperiumAllianceMemberList(empty) -> " +
                $"S{ImperiumBattlePassHelper.SystemId}/{AllianceMemberListMessage} s2cImperiumAllianceMemberList(members: playerName,defenderNodeId,troops,seasonTroops,pos,aid,campId,allianceId,campName,job,sex,hp,headFrameId,urlIdx)",
            seasonTroopsRank = $"C{ImperiumBattlePassHelper.SystemId}/{SeasonTroopsRankMessage} c2sImperiumSeasonTroopsRank(zoneId,campId) -> " +
                $"S{ImperiumBattlePassHelper.SystemId}/{SeasonTroopsRankMessage} s2cImperiumSeasonTroopsRank(ranks: aid,sid,seasonTroops,playerName; occupyCityIds=[])"
        },
        dataSource = "ReadRankingRolesAsync（repository.GetRankingRoles 本服全部持久角色合并在线缓存）；只读，不修改角色存档、不发奖",
        seasonRule = "仅当前赛季（ImperiumBattlePassHelper.CurrentSeason）内真实 ImperiumTroops.SeasonId==当前赛季 的记录参与统计；赛季外或存档赛季不符按 0，147/19/21 返回空榜、147/20 返回空成员",
        troopsRank = new
        {
            implemented = true,
            limit = TroopsRankLimit(config),
            limitSource = "ImperiumTroopsRewardsConfig 各档位 rank 区间最大值（1460 为 999）",
            filter = "SeasonTroops>0 且权威阵营 campId>0；含离线角色；不含无赛季派兵记录的角色",
            sort = "SeasonTroops 降序，同值按 ActorId 升序；rank 从 1 连续递增",
            fields = "rank=名次；campName=ImperiumCampHelper.CampName(角色 campId, zoneId=ServerId)；playerName=角色名；seasonTroops=ImperiumTroops.SeasonTroops（double）"
        },
        seasonTroopsRank = new
        {
            implemented = true,
            limit = SeasonTroopsRankLimit,
            request = "zoneId 必须等于本服赛区编号 ImperiumCampHelper.ZoneId；campId 1..ImperiumBaseConfig.campName 数量；否则返回空 ranks",
            filter = "角色权威 campId==请求 campId 且当前赛季 SeasonTroops>0；含离线角色",
            sort = "SeasonTroops 降序，同值按 ActorId 升序，取前 5；客户端 postBattlePassRank 按数组顺序赋 rank=1..N",
            fields = "aid=ActorId(double)；sid=角色 ServerId；seasonTroops=当前赛季派兵累计（int32）；playerName=角色名；occupyCityIds 保持空（无占领数据，不伪造）"
        },
        allianceMemberList = new
        {
            implemented = true,
            rule = "按当前赛季 ImperiumPublicInfo.Alliances 解析本阵营联盟码与同盟对端阵营：未结盟仅返回本阵营全部真实角色；已结盟返回本阵营与同盟阵营双方成员（含自己与离线角色），allianceId=同盟码（未结盟0）；pos=ImperiumAppointHelper.ComputePositions 真实职位（宗主国：国王1/总指挥2；藩国：藩王3/副指挥4；未结盟：国王1/总指挥2）；defenderNodeId=147/8 真实任命守将城池；headFrameId/urlIdx=0",
            sort = "赛季派兵累计降序，同值按 ActorId 升序（客户端 ImperialAllianceMemberRow.compare 再按职位权重 king>vassalKing>commander>viceCommander>normal 与 dispatchTotal 排序）",
            fields = "playerName=角色名；defenderNodeId=147/8 任命守将城池节点或0；troops=当前赛季可用兵力 ImperiumTroops.Troops；seasonTroops=当前赛季派兵累计；pos=真实职位(0/1/2/3/4)；aid=ActorId；campId=阵营编号；allianceId=当前赛季同盟码(未结盟0)；campName=阵营名；job=职业；sex=性别；hp=角色当前生命 RoleInfo.Hp；headFrameId=0；urlIdx=0"
        },
        notImplemented = "147/24 真实派兵记录已由 ImperiumAttackOrderHelper 实现；147/22 占领历史、147/23 个人攻城值榜（playerName=阵营名.角色名 已对齐客户端 ImperialOccupyRankItem 前缀着色）、147/26 阵营攻城统计已由 ImperiumSettlementHelper 实现；147/11/13/15 奖励领取已实现；147/3..6/9 联盟申请/同意/拒绝/视图已由 ImperiumAllianceHelper 实现（147/7 真实盟约行，藩王/副指挥职位与 147/20 联盟成员已接入；联盟共享攻城值累加已由 SiegeKeyOf + ImperiumMapHelper/ImperiumSettlementHelper 实现；同盟共同占领城池/农田与藩国 50% 每日/农田奖励已由 IsVassalCamp/VassalRewards 接入 147/12/13/14/15；领地路线连接共享与 canAttack 连通性已由 ImperiumMapHelper.CanAttack 接入 147/2 派兵校验，未连通 errorCode=8；终占奖励(finalOverlord/finalVassal)发放已由 ImperiumFinalRewardHelper 实现（赛季结束惰性结算快照 + C147/1 系统邮件投递）；联盟聊天频道已实现）；皇城个人归属 finalMaxTroops 已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalPersonalRewards，C147/1 幂等邮件投递）/天下共主 finalKing=887 与 txgzRewards 已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalUltimateRewards，C147/1 幂等邮件投递）/赛季排名奖励已由 ImperiumFinalRewardHelper 实现（赛季结束 FinalRankRewards 快照 + C147/1 幂等邮件投递）；147/28 posSync 职位公告与 147/8/9 守将任命/罢免已接入"
    };
}
