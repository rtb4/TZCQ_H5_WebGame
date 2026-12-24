using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 皇图霸业 147/* 只读地图与空列表协议：
/// 147/17 s2cImperiumMapInfo（ImperiumMapConfig 113 个节点真实初始快照，offset 分页）、
/// 147/27 s2cImperiumCityInfo（单节点快照）、147/7 未结盟视图、147/10/12/14 空列表（真实无数据）；
/// 147/20 成员列表已改为返回本阵营真实角色（ImperiumRankHelper），147/19/21 返回全服真实排行，
/// 147/18 悬赏经验奖励按当前赛季战令累计经验校验并真实发奖（ImperiumTakeRewardHelper）。
/// 城市归属/联盟/攻城值/守将来自 ImperiumPublicInfo 真实结算与联盟关系；CanAttack/HasLink/OwnerOf/IsSameCampOrOwnerless
/// 提供与客户端 ImperialSys.canAttack 同源的路线连通性校验（含联盟领地路线连接共享），供 147/2 派兵前置调用。
/// 领地路线连接共享由 CanAttack/HasLink/OwnerOf/IsSameCampOrOwnerless 提供与客户端同源校验。
/// 士气加成 defenderBonusPct 由 ImperiumMoraleHelper 按攻方角色生命值 vs 守将生命值与 544 特权下限计算，
/// 归属加成（占领保护期）由 ImperiumBelongHelper 在保护期内为本盟叠加 +belongAdd.add 并下发 belongAddTime；
/// 断路保护已由 ImperiumBreakHelper 实现（disconnectTime/147-26 connected/到期清空重算归属）；兵力（驻军/兵力补充）系统已由 ImperiumTroopsHelper 实现（secondRecover=7/分钟、limitTroops+581 上限、每日 24 点清除超限、征兵令、147/1 lastRecoverTime），不在城市快照字段中伪造。
/// </summary>
internal static class ImperiumMapHelper
{
    /// <summary>C147/17 c2sImperiumMapInfo(offset)，地图分页请求。</summary>
    public const int MapInfoRequestMessage = 17;

    /// <summary>S147/17 s2cImperiumMapInfo(cities,leftCount)，地图分页响应。</summary>
    public const int MapInfoResponseMessage = 17;

    /// <summary>C147/27 c2sImperiumCityInfo(nodeId)，单城快照请求。</summary>
    public const int CityInfoRequestMessage = 27;

    /// <summary>S147/27 s2cImperiumCityInfo(city)，单城快照响应。</summary>
    public const int CityInfoResponseMessage = 27;

    /// <summary>C147/7 联盟视图请求与 S147/7 未结盟响应。</summary>
    public const int AllianceViewMessage = 7;

    /// <summary>C147/10 首占奖励列表请求与 S147/10 空列表响应。</summary>
    public const int FirstOccupyListMessage = 10;

    /// <summary>C147/12 每日城池奖励列表请求与 S147/12 空列表响应。</summary>
    public const int DailyRewardListMessage = 12;

    /// <summary>C147/14 农田奖励列表请求与 S147/14 空列表响应。</summary>
    public const int FarmRewardListMessage = 14;

    /// <summary>单页返回的最大城市数；客户端按 leftCount&gt;0 以 offset+cities.length 继续请求。</summary>
    public const int PageSize = 30;

    /// <summary>读取 ImperiumMapConfig 的全部有效节点，按节点编号升序返回。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>节点编号与配置行。</returns>
    public static List<(int NodeId, JsonElement Row)> Nodes(GameConfig config)
    {
        List<(int NodeId, JsonElement Row)> nodes = [];
        foreach (JsonProperty pair in config.Table("ImperiumMapConfig").EnumerateObject())
        {
            if (pair.Value.ValueKind != JsonValueKind.Object ||
                !int.TryParse(pair.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int key) ||
                key <= 0)
                continue;
            int nodeId = Int(pair.Value, "nodeId");
            nodes.Add((nodeId > 0 ? nodeId : key, pair.Value));
        }
        return nodes.OrderBy(node => node.NodeId).ToList();
    }

    /// <summary>
    /// 按 offset 生成 147/17 地图快照分页。offset 单位是节点个数（客户端传入已收到城市数），
    /// 越界返回空页与 leftCount=0 让客户端正常收尾；leftCount 始终为剩余未下发城市数。
    /// 可选的公共派兵记录会按节点合并到对应城市 dispatchList（仅当前赛季且 endTime&gt;now 的记录）。
    /// </summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="offset">客户端请求的起始偏移。</param>
    /// <param name="dispatches">全服已确认派兵记录；null 表示无派兵。</param>
    /// <param name="seasonId">当前皇图霸业赛季编号；0 表示赛季外不显示派兵。</param>
    /// <param name="nowUnix">当前业务时间 Unix 秒。</param>
    /// <returns>可直接编码发送的 S147/17 响应。</returns>
    public static ImperiumProtocol.ImperiumMapInfoResponse MapInfo(GameConfig config, int offset,
        IReadOnlyList<ImperiumPublicState.DispatchRecord>? dispatches = null, int seasonId = 0, int nowUnix = 0,
        IReadOnlyList<ImperiumPublicState.DefenderRecord>? defenders = null,
        IReadOnlyList<ImperiumPublicState.CityRecord>? cities = null,
        IReadOnlyList<ImperiumPublicState.AttackerRecord>? attackers = null,
        IReadOnlyList<ImperiumPublicState.AllianceRecord>? alliances = null,
        double attackerHp = 0, bool moralePrivilege = false, int viewerCampId = 0,
        IReadOnlyList<ImperiumPublicState.BreakRecord>? breaks = null)
    {
        List<(int NodeId, JsonElement Row)> nodes = Nodes(config);
        int start = Math.Min(Math.Max(0, offset), nodes.Count);
        int count = Math.Min(PageSize, nodes.Count - start);
        ImperiumProtocol.ImperiumMapInfoResponse response = new()
        {
            LeftCount = nodes.Count - start - count
        };
        for (int index = start; index < start + count; index++)
            response.Cities.Add(BuildCity(config, nodes[index].NodeId, nodes[index].Row, dispatches, seasonId,
                nowUnix, defenders, cities, attackers, alliances, attackerHp, moralePrivilege, viewerCampId, breaks));
        return response;
    }

    /// <summary>按节点编号构造 147/27 单城快照；节点不存在时返回 false 并不下发畸形响应。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="nodeId">城池节点编号。</param>
    /// <param name="response">可直接编码发送的 S147/27 响应。</param>
    /// <param name="dispatches">全服已确认派兵记录；null 表示无派兵。</param>
    /// <param name="seasonId">当前皇图霸业赛季编号；0 表示赛季外不显示派兵。</param>
    /// <param name="nowUnix">当前业务时间 Unix 秒。</param>
    /// <returns>节点存在于 ImperiumMapConfig 且配置完整时为 true。</returns>
    public static bool TryCityInfo(GameConfig config, int nodeId, out ImperiumProtocol.ImperiumCityInfoResponse response,
        IReadOnlyList<ImperiumPublicState.DispatchRecord>? dispatches = null, int seasonId = 0, int nowUnix = 0,
        IReadOnlyList<ImperiumPublicState.DefenderRecord>? defenders = null,
        IReadOnlyList<ImperiumPublicState.CityRecord>? cities = null,
        IReadOnlyList<ImperiumPublicState.AttackerRecord>? attackers = null,
        IReadOnlyList<ImperiumPublicState.AllianceRecord>? alliances = null,
        double attackerHp = 0, bool moralePrivilege = false, int viewerCampId = 0,
        IReadOnlyList<ImperiumPublicState.BreakRecord>? breaks = null)
    {
        response = new ImperiumProtocol.ImperiumCityInfoResponse();
        if (nodeId <= 0)
            return false;
        foreach ((int id, JsonElement row) in Nodes(config))
        {
            if (id != nodeId)
                continue;
            response.City = BuildCity(config, id, row, dispatches, seasonId, nowUnix, defenders, cities, attackers,
                alliances, attackerHp, moralePrivilege, viewerCampId, breaks);
            return true;
        }
        return false;
    }

    /// <summary>
    /// 判断两个地图节点在 ImperiumMapLinkConfig 是否存在连线（source-&gt;target 键存在即连通）。
    /// 对齐客户端 ImperialSys.getLinkMap(sourceNodeId)[targetNodeId] 的读取方式。
    /// </summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="fromNodeId">连通源节点编号。</param>
    /// <param name="toNodeId">目标城池节点编号。</param>
    /// <returns>配置存在该有向连线时为 true。</returns>
    public static bool HasLink(GameConfig config, int fromNodeId, int toNodeId)
    {
        if (config is null || fromNodeId <= 0 || toNodeId <= 0)
            return false;
        JsonElement links = config.Table("ImperiumMapLinkConfig");
        if (!links.TryGetProperty(fromNodeId.ToString(CultureInfo.InvariantCulture), out JsonElement targets) ||
            targets.ValueKind != JsonValueKind.Object)
            return false;
        return targets.TryGetProperty(toNodeId.ToString(CultureInfo.InvariantCulture), out JsonElement edge) &&
            edge.ValueKind == JsonValueKind.Object;
    }

    /// <summary>
    /// 只读读取节点当前归属：当前赛季 Cities 中已发生归属变化的记录优先（OwnerCampId&gt;0），
    /// 无记录时回退 ImperiumMapConfig.initialCampId（出生点 1801..1816=1..16，其余 0 无主）。
    /// 与 BuildCity 的 ownerCampId 计算同源。
    /// </summary>
    /// <param name="cities">当前赛季城池归属记录；null 表示无记录。</param>
    /// <param name="seasonId">当前赛季编号。</param>
    /// <param name="nodeId">节点编号。</param>
    /// <param name="row">该节点 ImperiumMapConfig 配置行。</param>
    /// <returns>当前归属阵营编号；无主返回 0。</returns>
    public static int OwnerOf(IReadOnlyList<ImperiumPublicState.CityRecord>? cities, int seasonId, int nodeId,
        JsonElement row)
    {
        if (cities is not null && seasonId > 0)
        {
            ImperiumPublicState.CityRecord? city = cities.FirstOrDefault(value =>
                value.NodeId == nodeId && value.SeasonId == seasonId && value.OwnerCampId > 0);
            if (city is not null)
                return city.OwnerCampId;
        }
        return Math.Max(0, Int(row, "initialCampId"));
    }

    /// <summary>
    /// 与客户端 ImperialSys.isSameAllianceCamp 同源：ownerCampId&lt;=0（无主城）对客户端表达式 `!t` 返回 true，
    /// 因而无主城可作为连通源；ownerCampId==campId（同阵营）或已结盟同盟阵营（IsAlliedCamp）返回 true；
    /// ownerCampId&gt;100 时按联盟码匹配（客户端 `t===selfAllianceCode` 语义；本服城市归属仅 1..16，保留同源判断）。
    /// 对应 allianceHelpStrArr 第1条『结盟后，联盟所有已占领的城池，均为共同占领，领地的路线连接共享』。
    /// </summary>
    /// <param name="alliances">当前赛季联盟关系记录；null 表示未结盟。</param>
    /// <param name="seasonId">当前赛季编号。</param>
    /// <param name="campId">当前角色阵营编号。</param>
    /// <param name="ownerCampId">城市当前归属阵营编号（0 无主）。</param>
    /// <returns>与该归属同阵营/同盟或无主时为 true。</returns>
    public static bool IsSameCampOrOwnerless(IReadOnlyList<ImperiumPublicState.AllianceRecord>? alliances,
        int seasonId, int campId, int ownerCampId)
    {
        if (ownerCampId <= 0)
            return true;
        if (campId <= 0)
            return false;
        if (ownerCampId == campId)
            return true;
        if (ownerCampId > 100)
            return ImperiumAllianceHelper.AllianceCodeOf(alliances, seasonId, campId) == ownerCampId;
        return ImperiumAllianceHelper.IsAlliedCamp(alliances, seasonId, campId, ownerCampId);
    }

    /// <summary>
    /// 与客户端 ImperialSys.canAttack(nodeId) 同源的派兵连通性校验：
    /// 节点配置存在且 canOccupy=1、角色 campId&gt;0；目标城当前归属为无主/己方/同盟 → 直接可派兵；
    /// 否则遍历 cityMap 全部节点（ImperiumMapConfig 全部 113 节点，含出生点、农田与不可占领节点，
    /// 归属按 OwnerOf 计算），只要存在一个己方/同盟/无主节点与目标节点在 ImperiumMapLinkConfig 有连线即可派兵。
    /// 已结盟时同盟阵营占领的城池同样作为连通源并可直接攻击（领地路线连接共享）。
    /// </summary>
    /// <param name="cities">当前赛季城池归属记录；null 表示无归属变化。</param>
    /// <param name="alliances">当前赛季联盟关系记录；null 表示未结盟。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="seasonId">当前赛季编号。</param>
    /// <param name="campId">角色当前阵营编号 1..16。</param>
    /// <param name="nodeId">目标城池节点编号。</param>
    /// <returns>按客户端 canAttack 同源规则允许派兵时为 true。</returns>
    public static bool CanAttack(IReadOnlyList<ImperiumPublicState.CityRecord>? cities,
        IReadOnlyList<ImperiumPublicState.AllianceRecord>? alliances, GameConfig config, int seasonId, int campId,
        int nodeId)
    {
        if (config is null || campId <= 0 || nodeId <= 0)
            return false;
        List<(int NodeId, JsonElement Row)> nodes = Nodes(config);
        int targetIndex = -1;
        for (int index = 0; index < nodes.Count; index++)
        {
            if (nodes[index].NodeId == nodeId)
            {
                targetIndex = index;
                break;
            }
        }
        if (targetIndex < 0)
            return false;
        JsonElement targetRow = nodes[targetIndex].Row;
        if (Int(targetRow, "canOccupy") != 1)
            return false;
        int targetOwner = OwnerOf(cities, seasonId, nodeId, targetRow);
        if (IsSameCampOrOwnerless(alliances, seasonId, campId, targetOwner))
            return true;
        foreach ((int sourceId, JsonElement sourceRow) in nodes)
        {
            if (sourceId == nodeId)
                continue;
            int sourceOwner = OwnerOf(cities, seasonId, sourceId, sourceRow);
            if (!IsSameCampOrOwnerless(alliances, seasonId, campId, sourceOwner))
                continue;
            if (HasLink(config, sourceId, nodeId))
                return true;
        }
        return false;
    }

    /// <summary>按推进后的公共状态快照执行 CanAttack（读取 Cities/Alliances 当前赛季记录）。</summary>
    /// <param name="state">公共状态快照。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="seasonId">当前赛季编号。</param>
    /// <param name="campId">角色当前阵营编号 1..16。</param>
    /// <param name="nodeId">目标城池节点编号。</param>
    /// <returns>允许派兵时为 true。</returns>
    public static bool CanAttack(ImperiumPublicState.State? state, GameConfig config, int seasonId, int campId,
        int nodeId) =>
        CanAttack(state?.Cities, state?.Alliances, config, seasonId, campId, nodeId);

    /// <summary>147/7 未结盟真实状态：selfAllianceCode=0，无联盟行。</summary>
    /// <returns>S147/7 响应。</returns>
    public static ImperiumProtocol.ImperiumAllianceViewResponse AllianceView() =>
        new() { SelfAllianceCode = 0 };

    /// <summary>
    /// 由配置与公共结算状态构造城市快照：
    /// ownerCampId = 当前赛季 ImperiumPublicInfo.Cities 的真实归属（到达结算攻占），无记录时回退 ImperiumMapConfig.initialCampId；
    /// allianceId = 城主所属联盟码（已结盟=100*宗主+藩国，未结盟=ownerCampId；客户端 getDefenseSiegeValue 以该键读取守方联盟累计）；
    /// occupyTime = 真实占领时间；campAllianceAttackList = 当前赛季各联盟在本城的累计到达攻城值
    /// （已结盟按联盟码合并宗主国+藩国双方攻城值，未结盟 allianceId=campId；allianceHelpStrArr 第2条）；
    /// initShield/defender 字段来自配置与 ImperiumPublicInfo.Defenders（含到达攻占后自动任命的守将）；
    /// dispatchList 仅包含全服派兵公共实体中当前赛季、命中该节点且尚未到达（endTime&gt;now）的真实派兵记录，
    /// troops 为按 moralePct 折算后的预计攻城值。
    /// defenderBonusPct 为当前请求角色生命值与守将生命值（含 544 特权下限 125%）计算的士气加成，
    /// 保护期内且请求角色属于城池归属阵营/同盟（本盟）时由 ImperiumBelongHelper 叠加 +belongAdd.add；
    /// belongAddTime 为占领保护期截止 Unix 秒（皇城/决战/无归属记录为 0）；disconnectTime（断路）为未到期断路记录截止 Unix 秒（无断路为 0）。
    /// </summary>
    /// <param name="nodeId">节点编号。</param>
    /// <param name="row">ImperiumMapConfig 节点配置。</param>
    /// <param name="dispatches">全服已确认派兵记录。</param>
    /// <param name="seasonId">当前赛季编号。</param>
    /// <param name="nowUnix">当前业务时间 Unix 秒。</param>
    /// <param name="defenders">全服已确认守将记录。</param>
    /// <param name="cities">当前赛季归属变化城池记录。</param>
    /// <param name="attackers">当前赛季个人攻城值记录。</param>
    /// <param name="alliances">当前赛季联盟关系记录。</param>
    /// <returns>城市快照。</returns>
    private static ImperiumProtocol.ImperiumCity BuildCity(GameConfig config, int nodeId, JsonElement row,
        IReadOnlyList<ImperiumPublicState.DispatchRecord>? dispatches, int seasonId, int nowUnix,
        IReadOnlyList<ImperiumPublicState.DefenderRecord>? defenders,
        IReadOnlyList<ImperiumPublicState.CityRecord>? cities,
        IReadOnlyList<ImperiumPublicState.AttackerRecord>? attackers,
        IReadOnlyList<ImperiumPublicState.AllianceRecord>? alliances = null,
        double attackerHp = 0, bool moralePrivilege = false, int viewerCampId = 0,
        IReadOnlyList<ImperiumPublicState.BreakRecord>? breaks = null)
    {
        ImperiumPublicState.CityRecord? city = cities is null || seasonId <= 0 ? null :
            cities.FirstOrDefault(value => value.NodeId == nodeId && value.SeasonId == seasonId);
        int ownerCampId = city is not null && city.OwnerCampId > 0 ? city.OwnerCampId : Int(row, "initialCampId");
        int initShield = Int(row, "initShield");
        ImperiumPublicState.DefenderRecord? defender = defenders is null || seasonId <= 0 ? null :
            defenders.FirstOrDefault(value => value.NodeId == nodeId && value.SeasonId == seasonId);
        // 联盟共享：有主城 allianceId=城主所属联盟码（未结盟=ownerCampId），供客户端 getDefenseSiegeValue/
        // getMaxAttackEntry 按联盟键读取守方与攻方攻城值。
        int ownerAllianceCode = ownerCampId > 0 && seasonId > 0
            ? ImperiumAllianceHelper.AllianceCodeOf(alliances, seasonId, ownerCampId) : 0;
        // 归属加成（占领保护期）：归属变化时写入的 CityRecord.BelongAddTime；无归属记录/皇城/决战阶段为 0。
        int belongAddTime = city?.BelongAddTime ?? 0;
        bool belongCamp = ImperiumBelongHelper.IsBelongCamp(alliances, seasonId, viewerCampId, ownerCampId);
        int baseMoralePct = ImperiumMoraleHelper.CalculatePct(config, attackerHp, defender?.Hp ?? 0,
            moralePrivilege);
        ImperiumProtocol.ImperiumCity citySnapshot = new()
        {
            NodeId = nodeId,
            OwnerCampId = ownerCampId > 0 ? ownerCampId : 0,
            InitShield = Math.Max(0, initShield),
            DefenderAid = defender?.ActorId ?? 0,
            DefenderSid = defender?.ServerId ?? 0,
            DefenderHp = defender?.Hp ?? 0,
            OccupyTime = city?.OccupyTime ?? 0,
            OccupantName = defender?.Name ?? "",
            // 断路保护（ImperiumBreakHelper）：该城未到期断路记录的截止 Unix 秒（无断路为 0）；
            // 客户端 isDisconnected = disconnectTime>0 && disconnectTime>serverTimeS，getDisconnectLeftTime=disconnectTime-now。
            DisconnectTime = ImperiumBreakHelper.DisconnectTimeForNode(breaks, seasonId, nodeId, nowUnix),
            BelongAddTime = belongAddTime,
            AllianceId = ownerCampId > 0 ? (ownerAllianceCode > 0 ? ownerAllianceCode : ownerCampId) : 0,
            DefenderJob = defender?.Job ?? 0,
            DefenderSex = defender?.Sex ?? 0,
            DefenderBonusPct = ImperiumBelongHelper.ApplyBonus(baseMoralePct, config, belongCamp, belongAddTime,
                nowUnix)
        };
        if (attackers is not null && seasonId > 0)
        {
            // 按联盟聚合键（已结盟=联盟码，未结盟=campId）合并同一联盟各阵营的累计攻城值，按联盟键升序下发。
            SortedDictionary<int, int> allianceValues = [];
            foreach (ImperiumPublicState.AttackerRecord attacker in attackers
                         .Where(value => value.NodeId == nodeId && value.SeasonId == seasonId && value.CampId > 0))
            {
                int key = ImperiumAllianceHelper.SiegeKeyOf(alliances, seasonId, attacker.CampId);
                allianceValues[key] = allianceValues.GetValueOrDefault(key) + attacker.AttackValue;
            }
            foreach ((int allianceKey, int value) in allianceValues)
            {
                if (value <= 0)
                    continue;
                citySnapshot.CampAllianceAttackList.Add(new ImperiumProtocol.ImperiumCityAllianceAttack
                {
                    AllianceId = allianceKey,
                    AttackValue = value
                });
            }
        }
        if (dispatches is not null && seasonId > 0)
        {
            foreach (ImperiumPublicState.DispatchRecord entry in dispatches
                         .Where(value => value.NodeId == nodeId && value.SeasonId == seasonId && value.EndTime > nowUnix)
                         .OrderBy(value => value.CreatedAt).ThenBy(value => value.EndTime).ThenBy(value => value.ActorId))
            {
                citySnapshot.DispatchList.Add(new ImperiumProtocol.ImperiumCityDispatchInfo
                {
                    CampId = entry.CampId,
                    Aid = entry.ActorId,
                    Name = entry.Name,
                    Troops = ImperiumMoraleHelper.ApplyMorale(entry.Troops, entry.MoralePct),
                    DispatchTimes = entry.DispatchTimes,
                    EndTime = entry.EndTime
                });
            }
        }
        return citySnapshot;
    }

    /// <summary>读取整数配置字段，缺失或类型不符时返回零。</summary>
    /// <param name="row">配置行。</param><param name="name">字段名。</param>
    /// <returns>整数值或 0。</returns>
    private static int Int(JsonElement row, string name) =>
        row.TryGetProperty(name, out JsonElement value) && value.TryGetInt32(out int result) ? result : 0;

    /// <summary>只读诊断：147/17、147/27 与空列表协议实现状态、分页与节点统计，不修改角色状态。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>可序列化诊断对象。</returns>
    public static object Status(GameConfig config)
    {
        List<(int NodeId, JsonElement Row)> nodes = Nodes(config);
        int[] initialCampNodes = nodes
            .Where(node => Int(node.Row, "initialCampId") > 0)
            .Select(node => node.NodeId).ToArray();
        Dictionary<string, int> typeCounts = nodes
            .GroupBy(node => Int(node.Row, "nodeType"))
            .OrderBy(group => group.Key)
            .ToDictionary(group => group.Key.ToString(CultureInfo.InvariantCulture), group => group.Count());
        return new
        {
            implemented = true,
            protocol = new
            {
                mapInfoRequest = $"C{ImperiumBattlePassHelper.SystemId}/{MapInfoRequestMessage} c2sImperiumMapInfo(offset)",
                mapInfoResponse = $"S{ImperiumBattlePassHelper.SystemId}/{MapInfoResponseMessage} s2cImperiumMapInfo(cities,leftCount)",
                cityInfoRequest = $"C{ImperiumBattlePassHelper.SystemId}/{CityInfoRequestMessage} c2sImperiumCityInfo(nodeId)",
                cityInfoResponse = $"S{ImperiumBattlePassHelper.SystemId}/{CityInfoResponseMessage} s2cImperiumCityInfo(city)",
                allianceView = $"C{ImperiumBattlePassHelper.SystemId}/{AllianceViewMessage} -> S{ImperiumBattlePassHelper.SystemId}/{AllianceViewMessage} selfAllianceCode=本阵营当前赛季同盟码（未结盟0；结盟=100*宗主阵营号+藩国阵营号）,rows=候选宗主行（ImperiumAllianceHelper.BuildView：候选行 overlordCampId/overlordKingName；已成立联盟行带 overlordAllianceCode/vassalCampId/vassalKingName/vassalCampName/cityStats(kingCity/mainCity/city/pass)）",
                allianceApply = $"C{ImperiumBattlePassHelper.SystemId}/{ImperiumAllianceHelper.ApplyAllianceMessage} c2sImperiumApplyAlliance(targetCampId) -> S{ImperiumBattlePassHelper.SystemId}/{ImperiumAllianceHelper.ApplyAllianceMessage} s2cImperiumApplyList(sentApplyList,receivedApplyList,zoneId) + S{ImperiumBattlePassHelper.SystemId}/{ImperiumAllianceHelper.AllianceResultMessage} s2cImperiumAllianceResult(result,targetCampId,zoneId)（国王申请投靠，赛季第 openLeagueDay 天开启）",
                allianceAccept = $"C{ImperiumBattlePassHelper.SystemId}/{ImperiumAllianceHelper.AcceptAllianceMessage} c2sImperiumAcceptAlliance(applicantCampId) -> S{ImperiumBattlePassHelper.SystemId}/{ImperiumAllianceHelper.AllianceResultMessage} s2cImperiumAllianceResult(result,targetCampId,zoneId)（宗主国国王同意，写入 ImperiumPublicInfo.Alliances 并广播 S147/1 刷新 allianceId/pos）",
                allianceReject = $"C{ImperiumBattlePassHelper.SystemId}/{ImperiumAllianceHelper.RejectAllianceMessage} c2sImperiumRejectAlliance(applicantCampId) -> S{ImperiumBattlePassHelper.SystemId}/{ImperiumAllianceHelper.AllianceResultMessage} s2cImperiumAllianceResult(result,targetCampId,zoneId)（宗主国国王拒绝，仅移除申请）",
                firstOccupyList = $"C{ImperiumBattlePassHelper.SystemId}/{ImperiumFirstOccupyHelper.FirstOccupyListMessage} -> S{ImperiumBattlePassHelper.SystemId}/{ImperiumFirstOccupyHelper.FirstOccupyListMessage} firstOccupyList=keyValueProto(key=ImperiumFirstOccupyRewardConfig.id 1..8/城池nodeType, value=0 unavailable/1 claimable/2 claimed；本阵营当前赛季占领该类型城池可领，已领位图 ImperiumFirstOccupyFlag)",
                firstOccupyReward = $"C{ImperiumBattlePassHelper.SystemId}/{ImperiumFirstOccupyHelper.GetFirstOccupyRewardMessage} c2sImperiumGetFirstOccupyReward(nodeType) -> 无独立下行包，按 ImperiumFirstOccupyRewardConfig[id].rewards 真实发奖写位图并重发 S{ImperiumBattlePassHelper.SystemId}/{ImperiumFirstOccupyHelper.FirstOccupyListMessage}",
                dailyRewardList = $"C{ImperiumBattlePassHelper.SystemId}/{DailyRewardListMessage} -> S{ImperiumBattlePassHelper.SystemId}/{DailyRewardListMessage} dailyRewardList=imperiumDailyRewardCityProto(nodeId,canClaim=0/1/2,defenderAid,defenderName)（当前赛季本阵营或同盟阵营共同占领且配置 dayOverlordRewards/dayVassalRewards 的城池；canClaim=今日未领1/已领2）",
                dailyRewardClaim = $"C{ImperiumBattlePassHelper.SystemId}/{ImperiumDailyRewardHelper.GetDailyRewardMessage} c2sImperiumGetDailyReward(nodeId) -> 无独立下行包，宗主国成员/未结盟按 ImperiumMapConfig.dayOverlordRewards、藩国成员按 dayVassalRewards（未配置按 overlord/2 向下取整）真实发奖（本城玩家守将本人叠加 defenderDailyReward）并写 ImperiumDailyRewardDate/Nodes 后重发 S{ImperiumBattlePassHelper.SystemId}/{ImperiumDailyRewardHelper.DailyRewardListMessage}",
                farmRewardList = $"C{ImperiumBattlePassHelper.SystemId}/{ImperiumFarmRewardHelper.FarmRewardListMessage} -> S{ImperiumBattlePassHelper.SystemId}/{ImperiumFarmRewardHelper.FarmRewardListMessage} farmRewardList=imperiumFarmRewardProto(farmRewardCode=farmId*10000+cityId,canClaim=0/1/2)（当前赛季本阵营或同盟阵营共同占领 ImperiumFarmLinkConfig 关联城池的农田条目）",
                farmRewardClaim = $"C{ImperiumBattlePassHelper.SystemId}/{ImperiumFarmRewardHelper.GetFarmRewardMessage} c2sImperiumGetFarmReward(farmRewardCode) -> 无独立下行包，宗主国成员/未结盟按 ImperiumFarmLinkConfig[farmId][cityId].dayOverlord、藩国成员按 dayVassal（未配置按 overlord/2 向下取整）真实发奖并写 ImperiumFarmRewardDate/ImperiumFarmRewardCodes 后重发 S{ImperiumBattlePassHelper.SystemId}/{ImperiumFarmRewardHelper.FarmRewardListMessage}",
                allianceMemberList = $"C{ImperiumBattlePassHelper.SystemId}/{ImperiumRankHelper.AllianceMemberListMessage} -> S{ImperiumBattlePassHelper.SystemId}/{ImperiumRankHelper.AllianceMemberListMessage} members=本阵营真实角色（已结盟合并同盟阵营双方成员；含离线角色；pos=真实职位 国王1/总指挥2/藩王3/副指挥4；allianceId=同盟码，未结盟0；defenderNodeId=147/8 真实任命城池）",
                troopsRank = $"C{ImperiumBattlePassHelper.SystemId}/{ImperiumRankHelper.TroopsRankMessage} -> S{ImperiumBattlePassHelper.SystemId}/{ImperiumRankHelper.TroopsRankMessage} 本服当前赛季 SeasonTroops 真实派兵榜（按累计降序 rank 1..N，上限配置最大名次 999）",
                battlePassRank = $"C{ImperiumBattlePassHelper.SystemId}/{ImperiumRankHelper.SeasonTroopsRankMessage} zoneId,campId -> S{ImperiumBattlePassHelper.SystemId}/{ImperiumRankHelper.SeasonTroopsRankMessage} 指定赛区/阵营真实角色按 SeasonTroops 降序前 5（aid,sid,seasonTroops,playerName）",
                zoneLogList = $"C{ImperiumBattlePassHelper.SystemId}/{ImperiumTroopsHelper.ZoneLogListMessage} -> S{ImperiumBattlePassHelper.SystemId}/{ImperiumTroopsHelper.ZoneLogListMessage} logs=当前赛季真实全服日志（占城 type=1、罢免守将 type=2、任命守将 type=3；按 time 倒序取 ImperiumBaseConfig.worldLogLimit=100 条；ImperiumZoneLogHelper）",
                takeReward = $"C{ImperiumBattlePassHelper.SystemId}/{ImperiumTakeRewardHelper.GetExpRewardMessage} c2sImperiumGetExpReward(rankId) -> S{ImperiumBattlePassHelper.SystemId}/{ImperiumTakeRewardHelper.GetExpRewardMessage} s2cImperiumGetExpReward(success,errorCode)（按 ImperiumTakeRewardsConfig.target 校验 S147/1 field10 experience=当前赛季战令累计经验，发放 rewards 并持久化 field11 expRewardFlag 位图 bit=1<<(id-1)）",
                cityAttackValues = $"C{ImperiumBattlePassHelper.SystemId}/{ImperiumSettlementHelper.OccupyHistoryMessage + 1} c2sImperiumCityAttackValues(nodeId) -> " +
                    $"S{ImperiumBattlePassHelper.SystemId}/{ImperiumSettlementHelper.OccupyHistoryMessage + 1} s2cImperiumCityAttackValues(values: playerName=阵营名.角色名,attackValue=当前赛季该玩家在本城累计到达攻城值)",
                attackOrder = $"C{ImperiumBattlePassHelper.SystemId}/{ImperiumTroopsHelper.AttackOrderMessage} c2sImperiumAttackOrder(nodeId) -> S{ImperiumBattlePassHelper.SystemId}/{ImperiumTroopsHelper.AttackOrderMessage} records=当前赛季该城真实派兵记录（attackTime=CreatedAt,playerName=阵营名.角色名,moraleValue=100,troops=派兵兵力/攻城值；ImperiumAttackOrderHelper）",
                cityCampAttackStats = $"C{ImperiumBattlePassHelper.SystemId}/{ImperiumTroopsHelper.CityCampAttackStatsMessage} nodeId -> " +
                    $"S{ImperiumBattlePassHelper.SystemId}/{ImperiumTroopsHelper.CityCampAttackStatsMessage} stats=真实各阵营累计到达攻城值（campName,attackValue,isOwner,campId,connected=1）",
                occupyHistory = $"C{ImperiumBattlePassHelper.SystemId}/{ImperiumSettlementHelper.OccupyHistoryMessage} c2sImperiumOccupyHistory(nodeId) -> " +
                    $"S{ImperiumBattlePassHelper.SystemId}/{ImperiumSettlementHelper.OccupyHistoryMessage} s2cImperiumOccupyHistory(records: occupyTime,nodeId,campName=真实占领历史)",
                arrivalSettlement = "派兵记录到达(EndTime<=业务当前时间)后自动累加攻城值并判定归属/自动守将；皇城(nodeType=1)非决战阶段每日 24 点(UTC+8 00:00 日界)按『所有进攻方阵营攻城值总和>守方』结算归属并清空皇城攻城数据，已结算日界存 KingSettles（ImperiumSettlementHelper.Advance 请求时惰性推进并持久化公共实体）",
                dispatchNotice = $"S{ImperiumBattlePassHelper.SystemId}/{ImperiumTroopsHelper.DispatchNoticeMessage} nodeId（派兵成功后广播，客户端刷新城市与军队动画）",
                tabReward = $"C{ImperiumBattlePassHelper.SystemId}/{ImperiumTabRewardHelper.TabRewardMessage} c2sImperiumGetTabReward(tabId) -> S{ImperiumBattlePassHelper.SystemId}/{ImperiumTabRewardHelper.TabRewardMessage} s2cImperiumGetTabReward(success,errorCode,tabId,tabRewardFlag)（按 ImperiumTabConfig.rewards 真实发奖并持久化位图，bit=1<<tabId）",
                campAssignment = $"S{ImperiumBattlePassHelper.SystemId}/1 field5 zoneId=ServerId、field6 campId=ImperiumCampHelper 权威分配 1..16（角色存档 ImperiumCamp(SeasonId/ZoneId/CampId) 持久化；赛季外 0/0）",
                assignDefender = $"C{ImperiumBattlePassHelper.SystemId}/{ImperiumAppointHelper.AssignDefenderMessage} c2sImperiumAssignDefender(nodeId,targetAid)（指挥官在己方已占领城池任命同阵营成员为守将，持久化 ImperiumPublicInfo.Defenders；成功后广播 S{ImperiumBattlePassHelper.SystemId}/25）",
                dismissDefender = $"C{ImperiumBattlePassHelper.SystemId}/{ImperiumAppointHelper.DismissDefenderMessage} c2sImperiumDismissDefender(nodeId)（国王/总指挥罢免玩家守将回退配置初始守将；成功后广播 S{ImperiumBattlePassHelper.SystemId}/25）",
                posSync = $"S{ImperiumBattlePassHelper.SystemId}/{ImperiumAppointHelper.PosSyncMessage} s2cImperiumPosSync(pos,name)（国王/总指挥职位公告：新会话首次 C147/1 与派兵致本人职位变化时推送，客户端打开 ImperialAppointNoticeWin）",
                dispatchConnectivity = $"C{ImperiumBattlePassHelper.SystemId}/{ImperiumTroopsHelper.DispatchRequestMessage} 派兵前置路线连通性校验（ImperiumMapHelper.CanAttack 与客户端 ImperialSys.canAttack 同源）：目标可占领且 campId>0；目标城无主/己方/同盟→直接可派兵；否则遍历全部 cityMap 节点，存在己方/同盟/无主节点与目标在 ImperiumMapLinkConfig 有连线才允许；未连通返回 S{ImperiumBattlePassHelper.SystemId}/{ImperiumTroopsHelper.DispatchResultMessage} errorCode={ImperiumTroopsHelper.DispatchErrorNotConnected}（allianceHelpStrArr 第1条领地路线连接共享：同盟阵营占领城同样作为连通源/可直接攻击）"
            },
            mapInfo = new
            {
                pageSize = PageSize,
                nodeCount = nodes.Count,
                pageCount = (nodes.Count + PageSize - 1) / PageSize,
                nodeTypeCounts = typeCounts,
                initialCampOwnerNodeIds = initialCampNodes,
                ownerRule = "ownerCampId = 当前赛季 ImperiumPublicInfo.Cities 中到达结算攻占的真实归属（OwnerCampId/OccupyTime），无记录时回退 ImperiumMapConfig.initialCampId（1801..1816 出生点 1..16）；allianceId=有主城时为城主所属联盟码（已结盟=100*宗主+藩国，未结盟=ownerCampId；客户端 getDefenseSiegeValue 按此读取守方联盟累计）；campAllianceAttackList=当前赛季各联盟累计到达攻城值（已结盟宗主国+藩国合并为同一联盟码一条，未结盟 allianceId=campId；allianceHelpStrArr 第2条『进攻和防守时，宗主国和藩国的攻城值将累加在一起』）",
                initShieldRule = "initShield 取 ImperiumMapConfig.initShield（城池初始攻城值；无归属城池的守方攻城值）",
                dispatchListRule = "dispatchList 合并全服 ImperiumPublicInfo.Dispatches 中当前赛季、命中节点且 endTime>业务当前时间的真实派兵记录：campId=角色当前阵营(1..16), aid=ActorId(double), name=角色名, troops=按派兵记录 moralePct 折算后的到达攻城值（派出兵力 costTroops×次数 × 士气加成/100%，四舍五入；旧记录 0 按 100%）, dispatchTimes=1/5, endTime=CreatedAt+troopsDelay(20s)；到达(EndTime<=now)后由 ImperiumSettlementHelper.Advance 结算累加到攻城值并从列表消失",
                canAttackRule = "路线连接共享与 canAttack 连通性已实现（allianceHelpStrArr 第1条；ImperiumMapHelper.CanAttack 与客户端 ImperialSys.canAttack 同源）：目标无主/己方/同盟可直接派兵；敌方城池须存在己方/同盟/无主节点（含出生点、农田及全部 ImperiumMapConfig 节点，归属=Cities 记录或 initialCampId）与目标存在 ImperiumMapLinkConfig 连线；已结盟时同盟阵营占领城同样作为连通源并可直接攻击；147/2 派兵前置校验未连通返回 errorCode=8",
                defenderRule = "守将字段来自全服 ImperiumPublicInfo.Defenders 中当前赛季、命中节点的真实记录：147/8 任命、到达攻占后自动任命（占领方本城个人攻城值最高者）、147/9 罢免；defenderAid=ActorId(double)、defenderSid=ServerId、defenderHp=角色生命值、defenderJob/Sex、occupantName=角色名；未任命保持 0/空由客户端显示配置初始守将；赛季外不展示",
                emptyFields = "defenderBonusPct（士气加成）已由 ImperiumMoraleHelper 按攻方生命值 vs 守将生命值 + ImperiumBaseConfig.attackBonus 三段 + 544 特权下限125% 计算（无守将/初始守将无生命值配置时按 100%/125%），归属加成（占领保护期）已由 ImperiumBelongHelper 在保护期内且请求角色属于城池归属阵营/同盟（本盟）时叠加 +belongAdd.add=2000（+20%）；belongAddTime（归属加成截止 Unix 秒）=归属变化时 occupyTime+belongAdd.time=occupyTime+1800（无归属记录/皇城 nodeType=1/决战阶段为 0）经 147/17/27 下发；disconnectTime（断路）由 ImperiumBreakHelper 按未到期断路截止时间下发（无断路为 0）；兵力（驻军/兵力补充：secondRecover/limitTroops+581/每日24点清除超限/征兵令/147-1 lastRecoverTime）由 ImperiumTroopsHelper 实现（不在城市快照字段内）；皇城个人归属 finalMaxTroops 已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalPersonalRewards，C147/1 幂等邮件投递）/天下共主 finalKing=887 与 txgzRewards 已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalUltimateRewards，C147/1 幂等邮件投递）/赛季排名奖励已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalRankRewards，C147/1 幂等邮件投递）；终占奖励(finalOverlord/finalVassal)发放已由 ImperiumFinalRewardHelper 实现（赛季结束惰性结算 FinalSettles/FinalRewards 快照 + C147/1 幂等系统邮件投递）；路线连接共享与 canAttack 连通性已实现（ImperiumMapHelper.CanAttack/HasLink/IsSameCampOrOwnerless/OwnerOf）；联盟共享攻城值累加已实现（city.allianceId=城主联盟码，campAllianceAttackList 按联盟码合并同盟双方攻城值）；同盟共同占领城池/农田与藩国 50% 每日/农田奖励已实现（ImperiumAllianceHelper.IsVassalCamp/VassalRewards）"
            },
            baseInfo = new
            {
                state = "赛季进行中时 S147/1 state=1、serverReady=true；赛季外均为 0/false",
                campIdZoneId = "赛季阵营分配已实现：S147/1 field5 zoneId=ServerId、field6 campId=(ActorId-1)%16+1（1..16，持久化 ImperiumCamp），赛季外 0/0；客户端入口图标 checkShowIcon 的 lastState==1&&campId&&zoneId、页签红点 isServerOpenNotCheckTime、主界面阵营名 getCampName(campId,zoneId) 与己方出生点直连和平城 canAttack 前置已原生满足；玩家占领/同盟按真实归属/联盟关系下发；玩家占领后的连通扩张与路线连接共享已由 ImperiumMapHelper.CanAttack 接入 147/2 派兵校验"
            },
            notImplemented = new[]
            {
                "士气加成公式已实现（ImperiumMoraleHelper：攻方生命值 vs 守将生命值、ImperiumBaseConfig.attackBonus 三段、downLimitD1/upLimitD2、544 特权下限125%；147/27 defenderBonusPct、147/24 moraleValue 与到达攻城值折算同源）；归属加成（占领保护期）已实现（ImperiumBelongHelper：belongAdd={time:1800,add:2000}，普通城池非决战阶段归属变化后 belongAddTime=occupyTime+1800 经 147/17/27 下发，保护期内本盟成员额外士气加成 +2000（+20%）并接入 147/2 派兵/147/24/到达结算；皇城与决战阶段无守护加成 belongAddTime=0）；断路保护已实现（ImperiumBreakHelper：cityBreakDelay=86400/disconnectTime/147-17/27/2/26/到期清空重算归属/断路派兵返回 errorCode=8），兵力（驻军/兵力补充）系统已实现（ImperiumTroopsHelper：secondRecover=7/分钟自然恢复、limitTroops+581 上限、每日24点清除超限、征兵令、147/1 lastRecoverTime）",
                "皇城非决战每日 24 点结算已实现：ImperiumSettlementHelper.ResolveKingCityAtDay（UTC+8 日界，攻方总和>守方→最高攻方阵营占领并清空皇城攻城数据，否则不变不清空；已结算日界持久化 KingSettles；决战阶段与普通城池一致即时占领且不清空）",
                "147/3..6 联盟申请/同意/拒绝与 147/7 真实联盟视图、联盟关系持久化（ImperiumPublicInfo.Alliances/AllianceApplies）、藩王(pos=3)/副指挥(pos=4) 职位、S147/1 allianceId 与 147/20 联盟成员/同盟码已由 ImperiumAllianceHelper 实现；联盟共享攻城值累加已实现（SiegeKeyOf 按联盟码聚合 city.allianceId/campAllianceAttackList 与到达结算攻守判定）；同盟共同占领城池/农田与藩国 50% 每日/农田奖励已实现（IsVassalCamp/VassalRewards，147/12/13/14/15）；领地路线连接共享与 canAttack 连通性已实现（ImperiumMapHelper.CanAttack/HasLink/IsSameCampOrOwnerless/OwnerOf 接入 147/2 派兵前置校验，未连通 errorCode=8；同盟阵营占领城共享为连通源）；边界后仍有：皇城个人归属 finalMaxTroops 已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalPersonalRewards，C147/1 幂等邮件投递）/天下共主 finalKing=887 与 txgzRewards 已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalUltimateRewards，C147/1 幂等邮件投递）/士气加成已实现（ImperiumMoraleHelper）/归属加成已实现（ImperiumBelongHelper：保护期 belongAddTime 与 +2000 士气加成，皇城/决战阶段无守护加成）/断路保护已实现（ImperiumBreakHelper）、兵力（驻军/兵力补充）系统已实现（ImperiumTroopsHelper：secondRecover=7/分钟自然恢复、limitTroops+581 上限、每日24点清除超限、征兵令、147/1 lastRecoverTime）、无解除联盟协议（赛季排名奖励已实现：ImperiumFinalRewardHelper 赛季结束写入 FinalRankRewards，C147/1 幂等邮件投递）（本赛季一旦结盟不可解除）；终占奖励(finalOverlord/finalVassal)发放已实现（ImperiumFinalRewardHelper 赛季结束惰性结算快照 + C147/1 系统邮件投递）；联盟聊天频道已实现（ChatHandler channel=15 赛季内已结盟发言+同同盟在线广播）",
                "玩家占领后的连通范围扩张已实现；断路保护已实现（ImperiumBreakHelper）；土地/城池真实排行数据未实现",
                "已接入：147/17/27 真实归属·攻城值·自动/任命守将、147/22/23/26 真实数据、147/10/11 首占奖励列表与领取、147/12/13 每日占领奖励列表与领取、147/14/15 农田奖励列表与领取、147/16 真实全服日志、147/18/19/20/21/28/30、147/8/9、147/2 派兵与到达结算、147/24 真实派兵记录"
            },
            dailyReward = ImperiumDailyRewardHelper.Status(config),
            farmReward = ImperiumFarmRewardHelper.Status(config),
            zoneLog = ImperiumZoneLogHelper.Status(config),
            belongAdd = ImperiumBelongHelper.Status(config)
        };
    }
}
