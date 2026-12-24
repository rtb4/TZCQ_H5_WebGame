using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 皇图霸业断路保护（ImperiumBaseConfig.cityBreakDelay=86400 / imperiumCity.disconnectTime）：
/// ImperiumTabConfig[3]「断路：当阵营在某个城池有攻城值，但是该领地与该领地的出生点没有连通时，则该城池判定为断路状态。
/// 在断路状态下，该阵营立即失去该城池的归属权和相关奖励，不可直接对其派兵，攻城值将会保留24小时，到期将清空守方攻城值，
/// 并根据当前城池中的攻城值重新计算归属」。
/// ImperiumTabConfig[5] 轩辕皇城：「守方被断路24小时会清空攻城值；攻方被断路，攻城值保留且仍然可以参与攻方总攻城值的计算，
/// 但断路期间该联盟会失去争夺归属权的资格」。
/// 客户端依据：ImperialSys.isDisconnected(city)=city.disconnectTime&gt;0&amp;&amp;city.disconnectTime&gt;GameServer.serverTimeS；
/// getDisconnectLeftTime=Math.max(0, disconnectTime-serverTimeS)；getLastOccupiedNodeId 跳过断路城；
/// ImperialCityInfoWin.refreshTimedEffects 对断路且本阵营占领城显示 DISCONNECT_EFF=htby_eff_cjbuff_3 与
/// 「断路：{fmtBySec(leftTime)}」；ImperialCityMapView.updateLinks 以 isDisconnected 取消断路城连线；
/// 147/26 阵营攻城统计 connected=0 时客户端显示断路标签（ImperialCityCampAttackStatEntry.connected）。
/// 兵力（驻军/兵力补充）系统已由 ImperiumTroopsHelper 实现（secondRecover=7/分钟自然恢复、limitTroops+581 上限、每日24点清除超限、征兵令、147/1 lastRecoverTime），不在此类伪造。
/// </summary>
internal static class ImperiumBreakHelper
{
    /// <summary>ImperiumBaseConfig.cityBreakDelay 缺失或非正时的回退断路时长（秒；1460 配置 86400=24 小时）。</summary>
    public const int DefaultCityBreakDelay = 86400;

    /// <summary>断路角色：守方/归属方（立即失去归属与相关奖励、攻城值保留24h、到期清空）。</summary>
    public const int RoleOwner = 1;

    /// <summary>断路角色：攻方（不可派兵、攻值保留并继续计入攻方总攻城值、失去归属争夺资格、到期清空）。</summary>
    public const int RoleAttacker = 0;

    /// <summary>读取 ImperiumBaseConfig.cityBreakDelay（缺失/非法/非正回退 86400 并标记 FallbackUsed）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>断路时长秒数、配置是否有效、是否使用回退值。</returns>
    public static (int DelaySeconds, bool ConfigValid, bool FallbackUsed) ReadConfig(GameConfig config)
    {
        int delay = 0;
        try
        {
            JsonElement row = config.Table("ImperiumBaseConfig");
            if (row.ValueKind == JsonValueKind.Object && row.TryGetProperty("cityBreakDelay", out JsonElement value) &&
                value.TryGetInt32(out int parsed))
                delay = parsed;
        }
        catch
        {
            delay = 0;
        }
        if (delay <= 0)
            return (DefaultCityBreakDelay, false, true);
        return (delay, true, false);
    }

    /// <summary>读取 ImperiumMapConfig 全部节点并按节点编号升序返回（与 ImperiumMapHelper.Nodes 同源）。</summary>
    private static List<(int NodeId, JsonElement Row)> Nodes(GameConfig config) =>
        ImperiumMapHelper.Nodes(config);

    /// <summary>读取整数配置字段，缺失或类型不符时返回零。</summary>
    private static int Int(JsonElement row, string name) =>
        row.TryGetProperty(name, out JsonElement value) && value.TryGetInt32(out int result) ? result : 0;

    /// <summary>可派兵占领城池：nodeType 1..8 且 canOccupy=1（与到达结算 TryOccupiableNode 同源）。</summary>
    public static bool IsOccupiable(JsonElement row)
    {
        int nodeType = Int(row, "nodeType");
        return Int(row, "canOccupy") == 1 && nodeType is >= 1 and <= 8;
    }

    /// <summary>该节点是否为阵营固定可通行领地：出生点（nodeType=9，exclusiveCampId/initialCampId=阵营）或专属和平城（nodeType 5..8 且 exclusiveCampId=阵营，和平城不可被抢夺）。</summary>
    private static bool IsFixedCampNode(JsonElement row, int campId)
    {
        int nodeType = Int(row, "nodeType");
        int exclusive = Int(row, "exclusiveCampId");
        if (nodeType == 9)
            return exclusive == campId || Int(row, "initialCampId") == campId;
        if (nodeType is >= 5 and <= 8)
            return exclusive == campId;
        return false;
    }

    /// <summary>由 ImperiumMapLinkConfig 构建无向邻接表（配置边双向对称；仍按双向合并容错）。</summary>
    internal static Dictionary<int, List<int>> BuildAdjacency(GameConfig config, List<(int NodeId, JsonElement Row)> nodes)
    {
        Dictionary<int, HashSet<int>> map = [];
        foreach ((int id, JsonElement _) in nodes)
            map[id] = [];
        JsonElement links = config.Table("ImperiumMapLinkConfig");
        if (links.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty pair in links.EnumerateObject())
            {
                if (!int.TryParse(pair.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int from) ||
                    pair.Value.ValueKind != JsonValueKind.Object)
                    continue;
                foreach (JsonProperty edge in pair.Value.EnumerateObject())
                {
                    if (!int.TryParse(edge.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int to) ||
                        edge.Value.ValueKind != JsonValueKind.Object || from == to)
                        continue;
                    if (!map.TryGetValue(from, out HashSet<int>? fromSet))
                    {
                        fromSet = [];
                        map[from] = fromSet;
                    }
                    if (!map.TryGetValue(to, out HashSet<int>? toSet))
                    {
                        toSet = [];
                        map[to] = toSet;
                    }
                    fromSet.Add(to);
                    toSet.Add(from);
                }
            }
        }
        return map.ToDictionary(pair => pair.Key, pair => pair.Value.OrderBy(value => value).ToList());
    }

    /// <summary>
    /// 阵营连通域（BFS）：起始节点为该阵营出生点与专属和平城（nodeType 5..8 exclusiveCampId=阵营）；
    /// 沿 ImperiumMapLinkConfig 无向边扩展，仅经过归属为该阵营或同盟阵营的已占领城池（初始出生点/专属和平城固定可通行；
    /// 无主普通城不能作为中间节点）。与客户端「领地与该领地的出生点连通」及 allianceHelpStrArr 领地路线连接共享同源。
    /// </summary>
    public static HashSet<int> ConnectedNodes(GameConfig config, IReadOnlyList<ImperiumPublicState.CityRecord>? cities,
        IReadOnlyList<ImperiumPublicState.AllianceRecord>? alliances, int seasonId, int campId,
        List<(int NodeId, JsonElement Row)>? nodes = null, Dictionary<int, List<int>>? adjacency = null)
    {
        HashSet<int> result = [];
        if (config is null || campId <= 0)
            return result;
        nodes ??= Nodes(config);
        adjacency ??= BuildAdjacency(config, nodes);
        Dictionary<int, JsonElement> rows = [];
        foreach ((int id, JsonElement row) in nodes)
            rows[id] = row;
        Queue<int> queue = new();
        foreach ((int id, JsonElement row) in nodes)
        {
            if (IsFixedCampNode(row, campId) && result.Add(id))
                queue.Enqueue(id);
        }
        while (queue.Count > 0)
        {
            int current = queue.Dequeue();
            if (!adjacency.TryGetValue(current, out List<int>? next))
                continue;
            foreach (int neighbor in next)
            {
                if (result.Contains(neighbor) || !rows.TryGetValue(neighbor, out JsonElement nrow))
                    continue;
                bool passable = IsFixedCampNode(nrow, campId);
                if (!passable)
                {
                    int owner = ImperiumMapHelper.OwnerOf(cities, seasonId, neighbor, nrow);
                    passable = owner > 0 && ImperiumAllianceHelper.IsAlliedCamp(alliances, seasonId, campId, owner);
                }
                if (passable && result.Add(neighbor))
                    queue.Enqueue(neighbor);
            }
        }
        return result;
    }

    /// <summary>
    /// 阵营可达域 = 连通域 ∪ 与连通域任一节点在 ImperiumMapLinkConfig 直接相邻的节点（目标城作为端点；
    /// 无主/敌方目标只要邻接己方连通领地即可派兵攻占，不会被判断路；必须逐层经关/墟/主城推进）。
    /// </summary>
    public static HashSet<int> ReachableNodes(GameConfig config, IReadOnlyList<ImperiumPublicState.CityRecord>? cities,
        IReadOnlyList<ImperiumPublicState.AllianceRecord>? alliances, int seasonId, int campId,
        List<(int NodeId, JsonElement Row)>? nodes = null, Dictionary<int, List<int>>? adjacency = null)
    {
        if (config is null || campId <= 0)
            return [];
        nodes ??= Nodes(config);
        adjacency ??= BuildAdjacency(config, nodes);
        HashSet<int> result = ConnectedNodes(config, cities, alliances, seasonId, campId, nodes, adjacency);
        foreach (int id in result.ToArray())
        {
            if (adjacency.TryGetValue(id, out List<int>? next))
                foreach (int neighbor in next)
                    result.Add(neighbor);
        }
        return result;
    }

    /// <summary>指定节点是否在阵营可达域内（已连通或邻接己方连通领地）；用于断路判定/结算资格/147-26 connected。</summary>
    public static bool IsReachable(GameConfig config, IReadOnlyList<ImperiumPublicState.CityRecord>? cities,
        IReadOnlyList<ImperiumPublicState.AllianceRecord>? alliances, int seasonId, int campId, int nodeId,
        List<(int NodeId, JsonElement Row)>? nodes = null, Dictionary<int, List<int>>? adjacency = null) =>
        campId > 0 && nodeId > 0 &&
        ReachableNodes(config, cities, alliances, seasonId, campId, nodes, adjacency).Contains(nodeId);

    /// <summary>
    /// 联盟归属资格：已结盟联盟只要任一成员阵营对目标城可达即有资格（未结盟即自身）；
    /// 断路联盟（全部成员均不可达）在断路期间失去争夺归属权资格（ImperiumTabConfig[5]）。
    /// cache 仅在调用方同一 nodeId 的单次结算内复用。
    /// </summary>
    public static bool AllianceEligible(ImperiumPublicState.State state, GameConfig config, int seasonId, int nodeId,
        int allianceKey, Dictionary<int, bool>? cache = null, List<(int NodeId, JsonElement Row)>? nodes = null,
        Dictionary<int, List<int>>? adjacency = null)
    {
        if (state is null || config is null || allianceKey <= 0 || nodeId <= 0)
            return false;
        for (int camp = 1; camp <= 16; camp++)
        {
            if (ImperiumAllianceHelper.SiegeKeyOf(state.Alliances, seasonId, camp) != allianceKey)
                continue;
            bool connected;
            if (cache is not null && cache.TryGetValue(camp, out bool cached))
                connected = cached;
            else
            {
                connected = IsReachable(config, state.Cities, state.Alliances, seasonId, camp, nodeId, nodes, adjacency);
                if (cache is not null)
                    cache[camp] = connected;
            }
            if (connected)
                return true;
        }
        return false;
    }

    /// <summary>该阵营对目标城当前是否处于断路状态（存在未到期断路记录）：派兵拦截与客户端 disconnectTime 语义同源。</summary>
    public static bool IsCampBroken(ImperiumPublicState.State state, int seasonId, int campId, int nodeId, int nowUnix) =>
        state is not null && seasonId > 0 && campId > 0 && nodeId > 0 &&
        state.Breaks.Any(value => value.SeasonId == seasonId && value.NodeId == nodeId && value.CampId == campId &&
            value.DisconnectTime > nowUnix);

    /// <summary>
    /// 下发给客户端 imperiumCity.disconnectTime 的值：该城全部未到期断路记录截止时间（Unix 秒）取最大，
    /// 无未到期断路为 0；客户端据此 isDisconnected/getDisconnectLeftTime/「断路：xx」/updateLinks。
    /// </summary>
    public static int DisconnectTimeForNode(ImperiumPublicState.State? state, int seasonId, int nodeId, int nowUnix) =>
        state is null ? 0 : DisconnectTimeForNode(state.Breaks, seasonId, nodeId, nowUnix);

    /// <summary>按断路记录列表计算下发给客户端 imperiumCity.disconnectTime 的值（未到期断路最大截止时间，无则 0）。</summary>
    public static int DisconnectTimeForNode(IReadOnlyList<ImperiumPublicState.BreakRecord>? breaks, int seasonId,
        int nodeId, int nowUnix)
    {
        if (breaks is null || seasonId <= 0 || nodeId <= 0)
            return 0;
        int max = 0;
        foreach (ImperiumPublicState.BreakRecord record in breaks)
        {
            if (record.SeasonId == seasonId && record.NodeId == nodeId && record.DisconnectTime > nowUnix &&
                record.DisconnectTime > max)
                max = record.DisconnectTime;
        }
        return max;
    }

    /// <summary>目标城当前有归属或累计攻城值的相关阵营（OwnerOf 优先，其次 Attackers 中累计&gt;0 的 CampId）。</summary>
    private static SortedSet<int> RelatedCamps(ImperiumPublicState.State state, int seasonId, int nodeId,
        JsonElement row)
    {
        SortedSet<int> camps = [];
        int owner = ImperiumMapHelper.OwnerOf(state.Cities, seasonId, nodeId, row);
        if (owner > 0)
            camps.Add(owner);
        foreach (ImperiumPublicState.AttackerRecord attacker in state.Attackers)
        {
            if (attacker.SeasonId == seasonId && attacker.NodeId == nodeId && attacker.CampId > 0 &&
                attacker.AttackValue > 0)
                camps.Add(attacker.CampId);
        }
        return camps;
    }

    /// <summary>
    /// 一条断路记录是否仍然有效：城不可占/已重新连通/攻方不再有攻值且非归属方 → 失效可清除；
    /// 守方断路记录（RoleOwner）即使归属已清除且无攻值仍保留至 24h 到期（到期清空守方攻城值）或重新连通。
    /// </summary>
    private static bool IsRelevant(ImperiumPublicState.State state, GameConfig config,
        ImperiumBattlePassHelper.SeasonInfo season, ImperiumPublicState.BreakRecord record,
        List<(int NodeId, JsonElement Row)> nodes, Dictionary<int, List<int>> adjacency,
        Dictionary<int, JsonElement> rows)
    {
        if (!rows.TryGetValue(record.NodeId, out JsonElement row) || !IsOccupiable(row))
            return false;
        if (IsReachable(config, state.Cities, state.Alliances, season.SeasonId, record.CampId, record.NodeId,
                nodes, adjacency))
            return false;
        if (ImperiumMapHelper.OwnerOf(state.Cities, season.SeasonId, record.NodeId, row) == record.CampId)
            return true;
        if (state.Attackers.Any(value => value.SeasonId == season.SeasonId && value.NodeId == record.NodeId &&
                value.CampId == record.CampId && value.AttackValue > 0))
            return true;
        return record.Role == RoleOwner;
    }

    /// <summary>
    /// 只读判断是否存在需要推进的断路状态变化：有到期断路记录、有失效断路记录、或有新的城/阵营满足断路条件。
    /// 供 ImperiumSettlementHelper.HasDue 在请求时触发 Advance 持久化断路状态。
    /// </summary>
    public static bool HasPending(ImperiumPublicState.State state, GameConfig config,
        ImperiumBattlePassHelper.SeasonInfo season, int nowUnix)
    {
        if (state is null || config is null)
            return false;
        List<(int NodeId, JsonElement Row)> nodes = Nodes(config);
        Dictionary<int, List<int>> adjacency = BuildAdjacency(config, nodes);
        Dictionary<int, JsonElement> rows = nodes.ToDictionary(node => node.NodeId, node => node.Row);
        foreach (ImperiumPublicState.BreakRecord record in state.Breaks)
        {
            if (record.SeasonId != season.SeasonId)
                continue;
            if (record.DisconnectTime <= nowUnix)
                return true;
            if (!IsRelevant(state, config, season, record, nodes, adjacency, rows))
                return true;
        }
        Dictionary<int, HashSet<int>> reachCache = [];
        foreach ((int nodeId, JsonElement row) in nodes)
        {
            if (!IsOccupiable(row))
                continue;
            foreach (int camp in RelatedCamps(state, season.SeasonId, nodeId, row))
            {
                if (state.Breaks.Any(value => value.SeasonId == season.SeasonId && value.NodeId == nodeId &&
                        value.CampId == camp))
                    continue;
                if (!ReachableSet(config, state.Cities, state.Alliances, season.SeasonId, camp, nodes, adjacency,
                        reachCache).Contains(nodeId))
                    return true;
            }
        }
        return false;
    }

    /// <summary>按阵营缓存可达域（单次 HasPending/Detect 遍历内复用）；缺失时计算并写入缓存。</summary>
    private static HashSet<int> ReachableSet(GameConfig config,
        IReadOnlyList<ImperiumPublicState.CityRecord>? cities,
        IReadOnlyList<ImperiumPublicState.AllianceRecord>? alliances, int seasonId, int campId,
        List<(int NodeId, JsonElement Row)> nodes, Dictionary<int, List<int>> adjacency,
        Dictionary<int, HashSet<int>> cache)
    {
        if (cache.TryGetValue(campId, out HashSet<int>? cached))
            return cached;
        HashSet<int> set = ReachableNodes(config, cities, alliances, seasonId, campId, nodes, adjacency);
        cache[campId] = set;
        return set;
    }

    /// <summary>
    /// 在 ImperiumSettlementHelper.Advance 内推进断路保护（调用方持有公共门，state 为独立候选，roles 为全服角色快照）：
    /// (1) 到期断路（DisconnectTime&lt;=now）：移除断路记录，清空该断路阵营在该城的累计攻城值（到期清空守方攻城值/攻方攻值），
    ///     并按当前城池中的攻城值重新计算归属（普通城/决战皇城 ResolveCity；非决战皇城 ResolveKingCityAtDay）；
    /// (2) 清除失效断路记录（重新连通或攻方已无攻值）；
    /// (3) 检测新增断路：城对某阵营（该城归属方或有累计攻城值的攻方）不可达时新增记录；
    ///     守方断路立即失去归属权与相关奖励（移除城市归属记录回退无主、移除守将，每日/农田/终占等按 owner 计算的奖励自动失效），
    ///     累计攻城值保留至到期；守方清除归属会改变连通域，循环迭代至稳定以处理连锁断路。
    /// </summary>
    public static bool Apply(ImperiumPublicState.State state, GameConfig config, IReadOnlyList<RoleInfo> roles,
        ImperiumBattlePassHelper.SeasonInfo season, int nowUnix,
        List<ImperiumSettlementHelper.SettlementEvent> events, List<string> logs)
    {
        if (state is null || config is null)
            return false;
        bool changed = false;
        int delay = ReadConfig(config).DelaySeconds;
        List<(int NodeId, JsonElement Row)> nodes = Nodes(config);
        Dictionary<int, List<int>> adjacency = BuildAdjacency(config, nodes);
        Dictionary<int, JsonElement> rows = nodes.ToDictionary(node => node.NodeId, node => node.Row);
        // (1) 到期断路：清空该断路阵营在目标城的累计攻城值并重新计算归属。
        List<ImperiumPublicState.BreakRecord> due = state.Breaks
            .Where(record => record.SeasonId == season.SeasonId && record.DisconnectTime <= nowUnix)
            .OrderBy(record => record.DisconnectTime).ThenBy(record => record.NodeId).ThenBy(record => record.CampId)
            .ToList();
        SortedSet<int> resolveNodes = [];
        foreach (ImperiumPublicState.BreakRecord record in due)
        {
            state.Breaks.Remove(record);
            int removed = state.Attackers.RemoveAll(value => value.SeasonId == season.SeasonId &&
                value.NodeId == record.NodeId && value.CampId == record.CampId);
            bool ownerRemoved = state.Cities.RemoveAll(value => value.SeasonId == season.SeasonId &&
                value.NodeId == record.NodeId && value.OwnerCampId == record.CampId) > 0;
            if (ownerRemoved)
                state.Defenders.RemoveAll(value => value.SeasonId == season.SeasonId && value.NodeId == record.NodeId);
            resolveNodes.Add(record.NodeId);
            changed = true;
            logs.Add($"断路到期：城池 {record.NodeId} 阵营 {record.CampId}（Role={record.Role}）累计攻城值已清空（{removed} 条），" +
                $"{(ownerRemoved ? "归属记录移除，" : "")}重新计算归属。");
        }
        foreach (int nodeId in resolveNodes)
        {
            if (!rows.TryGetValue(nodeId, out JsonElement row) || !IsOccupiable(row))
                continue;
            if (ImperiumSettlementHelper.IsKingCity(row) &&
                !ImperiumSettlementHelper.IsBattleReady(config, season, nowUnix))
                ImperiumSettlementHelper.ResolveKingCityAtDay(state, config, roles, season, nodeId, row, nowUnix, events);
            else
                ImperiumSettlementHelper.ResolveCity(state, config, roles, season, nodeId, nowUnix, events);
        }
        // (2)(3) 清除失效记录 + 检测新增断路（守方清除归属后重新迭代，处理连锁断路）。
        for (int iteration = 0; iteration < 16; iteration++)
        {
            List<ImperiumPublicState.BreakRecord> stale = state.Breaks
                .Where(record => record.SeasonId == season.SeasonId &&
                    !IsRelevant(state, config, season, record, nodes, adjacency, rows)).ToList();
            foreach (ImperiumPublicState.BreakRecord record in stale)
            {
                state.Breaks.Remove(record);
                changed = true;
                logs.Add($"断路解除：城池 {record.NodeId} 阵营 {record.CampId} 已重新连通或不再满足断路条件。");
            }
            Dictionary<int, HashSet<int>> reachCache = [];
            bool ownerCleared = false;
            foreach ((int nodeId, JsonElement row) in nodes)
            {
                if (!IsOccupiable(row))
                    continue;
                int owner = ImperiumMapHelper.OwnerOf(state.Cities, season.SeasonId, nodeId, row);
                SortedSet<int> camps = RelatedCamps(state, season.SeasonId, nodeId, row);
                foreach (int camp in camps)
                {
                    if (state.Breaks.Any(value => value.SeasonId == season.SeasonId && value.NodeId == nodeId &&
                            value.CampId == camp))
                        continue;
                    if (ReachableSet(config, state.Cities, state.Alliances, season.SeasonId, camp, nodes, adjacency,
                            reachCache).Contains(nodeId))
                        continue;
                    int role = owner == camp ? RoleOwner : RoleAttacker;
                    int deadline = checked(nowUnix + delay);
                    state.Breaks.Add(new ImperiumPublicState.BreakRecord
                    {
                        SeasonId = season.SeasonId, NodeId = nodeId, CampId = camp, Role = role,
                        StartAt = nowUnix, DisconnectTime = deadline
                    });
                    changed = true;
                    logs.Add($"断路判定：城池 {nodeId} 对阵营 {camp} 断路（{(role == RoleOwner ? "守方" : "攻方")}），" +
                        $"截止 {deadline}（cityBreakDelay={delay}）。");
                    if (role == RoleOwner)
                    {
                        // 立即失去城池归属权和相关奖励：移除归属城记录（回退 initialCampId/无主）与守将；
                        // 每日/农田/皇城个人归属等依赖 owner 的奖励随 OwnerOf 自动失效；累计攻城值保留至到期清空。
                        state.Cities.RemoveAll(value => value.SeasonId == season.SeasonId && value.NodeId == nodeId &&
                            value.OwnerCampId == camp);
                        state.Defenders.RemoveAll(value => value.SeasonId == season.SeasonId && value.NodeId == nodeId);
                        ownerCleared = true;
                        changed = true;
                        logs.Add($"断路失去归属：城池 {nodeId} 阵营 {camp} 立即失去归属权和相关奖励（守将失效），" +
                            $"累计攻城值保留 {delay} 秒至 {deadline}。");
                    }
                }
            }
            if (!ownerCleared)
                break;
        }
        return changed;
    }

    /// <summary>只读诊断：cityBreakDelay 配置、断路判定/失归属/到期清空重算规则、客户端协议语义与线上配置依据，不写角色数据。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>可序列化诊断对象。</returns>
    public static object Status(GameConfig config)
    {
        (int delay, bool valid, bool fallback) = ReadConfig(config);
        List<(int NodeId, JsonElement Row)> nodes = Nodes(config);
        int occupiable = nodes.Count(node => IsOccupiable(node.Row));
        return new
        {
            implemented = true,
            config = new
            {
                source = "ImperiumBaseConfig.cityBreakDelay",
                cityBreakDelaySeconds = delay,
                configValid = valid,
                fallbackUsed = fallback,
                occupiableNodes = occupiable,
                bornPoints = Enumerable.Range(1, 16).ToDictionary(camp => camp,
                    camp => nodes.Where(node => Int(node.Row, "nodeType") == 9 &&
                        (Int(node.Row, "exclusiveCampId") == camp || Int(node.Row, "initialCampId") == camp))
                        .Select(node => node.NodeId).FirstOrDefault())
            },
            rules = new
            {
                detection = "当阵营在某个城池有归属或累计攻城值，但该城不在阵营可达域（出生点+专属和平城经同阵营/同盟已占城池的路线连通域，或与其一步相邻的目标端点）时判定断路；无主普通城不可作为中间通路，需逐层经谷→关→墟→主城→皇城推进",
                ownerBreak = "守方(归属阵营)断路：立即失去城池归属权和相关奖励（移除 Cities 归属记录回退无主、移除 Defenders 守将，每日/农田/终占等依赖 owner 的奖励自动失效），累计攻城值保留；147/17/27 disconnectTime 下发截止时间",
                attackerBreak = "攻方断路：不可直接对其派兵（C147/2 返回 errorCode=8 未连通），累计攻城值保留并仍可参与攻方总攻城值计算，但断路期间该联盟失去争夺归属权资格（ResolveCity/ResolveKingCityAtDay 归属候选取可达合格联盟，皇城总攻方值仍含断路攻方）",
                expiry = "到期（now>=disconnectTime=StartAt+cityBreakDelay）清空该断路阵营在该城的累计攻城值，并按当前城池中的攻城值重新计算归属（普通城/决战皇城 ResolveCity；非决战皇城 ResolveKingCityAtDay）",
                release = "阵营重新可达该城（打通路线）或攻方不再拥有攻值且非归属方时断路记录自动解除",
                kingCity = "轩辕皇城非决战：守方断路立即失去归属并保留守方攻值至到期清空；攻方断路攻值保留、仍计入攻方总攻城值，但该联盟无归属争夺资格，由其余可达攻方中最高联盟获得归属（无合格攻方则不占领）",
                persistence = "ImperiumPublicInfo.Breaks 子表（SeasonId/NodeId/CampId/Role/StartAt/DisconnectTime，PublicStateStore 自动建表 imperiumpublicinfo_breaks；每赛季每城每阵营唯一，赛季切换清理）"
            },
            clientContract = new
            {
                field = "imperiumCity.disconnectTime（field9，int32，断路截止 Unix 秒；无未到期断路为 0；同城多条断路取最大截止）",
                isDisconnected = "ImperialSys.isDisconnected(city): city.disconnectTime>0 && city.disconnectTime>GameServer.serverTimeS",
                disconnectLeftTime = "ImperialSys.getDisconnectLeftTime(city): max(0, disconnectTime-serverTimeS)",
                disconnectedTimeLabel = "ImperialCityInfoWin.refreshTimedEffects: 断路且 ownerCampId>0 且本阵营占领时显示 DISCONNECT_EFF=htby_eff_cjbuff_3 与「断路：{fmtBySec(leftTime)}」",
                mapLinks = "ImperialCityMapView.updateLinks: isDisconnected 的节点不绘制己方连线",
                lastOccupied = "ImperialSys.getLastOccupiedNodeId: 跳过断路城选择最近占领的己方城，无则回退出生点",
                campStats = "147/26 imperiumCampAttackStatProto.connected: 0=该阵营对城池断路（客户端显示断路标签），1=连通"
            },
            notImplemented = "兵力（驻军/兵力补充）系统已实现（ImperiumTroopsHelper：secondRecover=7/分钟自然恢复、limitTroops+581 上限、每日24点清除超限、征兵令、147/1 lastRecoverTime）；断路保护已实现（ImperiumBreakHelper：cityBreakDelay=86400/disconnectTime/147-17/27/2/26 与到期清空重算归属）",
            onlineBasis = "ImperiumBaseConfig.cityBreakDelay=86400；ImperiumTabConfig[3]「断路：当阵营在某个城池有攻城值，但是该领地与该领地的出生点没有连通时，则该城池判定为断路状态。在断路状态下，该阵营立即失去该城池的归属权和相关奖励，不可直接对其派兵，攻城值将会保留24小时，到期将清空守方攻城值，并根据当前城池中的攻城值重新计算归属」；ImperiumTabConfig[5]「守方被断路24小时会清空攻城值」「攻方被断路，攻城值保留且仍然可以参与攻方总攻城值的计算，但断路期间该联盟会失去争夺归属权的资格」；ImperiumTabConfig[1]「跨过四城壁垒，方能兵临轩辕皇城」；客户端 bundle ImperialSys.isDisconnected/getDisconnectLeftTime/getLastOccupiedNodeId 与 ImperialCityInfoWin.refreshTimedEffects/ImperialCityMapView.updateLinks；未登录线上 9377 抓包核对实际断路时序"
        };
    }
}
