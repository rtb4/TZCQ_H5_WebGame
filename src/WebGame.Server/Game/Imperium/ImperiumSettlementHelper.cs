using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 皇图霸业派兵到达结算与 147/22/23/26 真实数据：
/// 派兵记录到达（EndTime&lt;=业务当前时间）后按记录 Troops 累加该阵营与个人在目标城的攻城值
/// （客户端 ImperialCityDispatchItem 文案「预计将获得 {troops} 攻城值」即该值）；
/// 守方攻城值=城池有归属时守方阵营累计攻城值，无归属时 ImperiumMapConfig.initShield
/// （客户端 ImperialSys.getDefenseSiegeValue 同源）；任一非守方阵营累计攻城值超过守方时立即占领
/// （HelpInfoConfig 286/287、客户端 updateOccupyConditionText：任意进攻方联盟攻城值&gt;防守方攻城值），
/// 此刻该阵营个人攻城值最高者自动成为守将（HelpInfoConfig 287）。
/// 轩辕皇城(nodeType=1) 非决战阶段为每日 24 点（UTC+8 当日 00:00 日界）结算：
/// 所有进攻方阵营攻城值总和 &gt; 守方攻城值（有主=守方阵营累计，无主=initShield）时，
/// 攻城值最高的进攻方阵营获得归属并清空皇城攻城数据；否则归属不变且不清空攻城数据
/// （ImperiumBaseConfig.wangzhezhengbaStrArr、客户端 updateOccupyConditionText：
/// 所有进攻方联盟攻城值总和&gt;防守方攻城值）；决战阶段（赛季最后 openFinalAtkDay 天）
/// 与普通城池一致立即占领且不清空攻城数据。联盟共享攻城值累加已实现（allianceHelpStrArr 第2条）：
/// 已结盟的宗主国与藩国按联盟码聚合攻守攻城值（ImperiumAllianceHelper.SiegeKeyOf），最高攻方联盟内
/// 本城累计最高阵营获得归属。路线连接共享与 canAttack 连通性已由 ImperiumMapHelper.CanAttack 接入 147/2 派兵校验
/// （与客户端 ImperialSys.canAttack 同源，未连通 errorCode=8，同盟占领城共享连通源）；士气加成已实现（ImperiumMoraleHelper：攻方生命值 vs 守将生命值 + attackBonus 三段 + 544 特权下限125%，147/27 defenderBonusPct/147/24 moraleValue/到达攻城值同源）；归属加成（占领保护期）已实现（ImperiumBelongHelper：占领后 belongAdd.time=1800 秒保护期内本盟额外士气加成 +belongAdd.add=2000（+20%），belongAddTime=occupyTime+time；皇城/决战阶段无守护加成）；断路保护已实现（ImperiumBreakHelper）；兵力（驻军/兵力补充）系统已实现（ImperiumTroopsHelper：secondRecover=7/分钟自然恢复、limitTroops+581 上限、每日24点清除超限、征兵令、147/1 lastRecoverTime）；皇城个人归属 finalMaxTroops 已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalPersonalRewards，C147/1 幂等邮件投递）；天下共主 finalKing=887 与 txgzRewards 已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalUltimateRewards，C147/1 幂等邮件投递）；赛季排名奖励已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalRankRewards，C147/1 幂等邮件投递）；
/// 终占奖励(finalOverlord/finalVassal)发放已由 ImperiumFinalRewardHelper 实现（赛季结束 EndUnix 后惰性结算 FinalSettles/FinalRewards 快照 + C147/1 系统邮件幂等投递）；
/// 藩国 50% 每日/农田奖励已由 ImperiumDailyRewardHelper/ImperiumFarmRewardHelper 接入（ImperiumAllianceHelper.IsVassalCamp/VassalRewards）；
/// 每次真实归属变化追加 147/16 占城日志（ImperiumZoneLogHelper.RecordOccupy）并持久化于公共实体。
/// 调用方必须持有皇图霸业公共门。
/// </summary>
internal static class ImperiumSettlementHelper
{
    /// <summary>C147/22 c2sImperiumOccupyHistory(nodeId) 与 S147/22 占领历史。</summary>
    public const int OccupyHistoryMessage = 22;

    /// <summary>单次到达记录贡献的攻城值上限（与 Validate 一致）。</summary>
    private const int MaxAttackValue = 10000000;

    /// <summary>占领历史保留上限（与 ImperiumPublicState 校验一致）。</summary>
    private const int MaxConquests = 2000;

    /// <summary>每日 24 点结算（UTC+8 自然日 00:00 日界）的固定间隔秒数。</summary>
    private const int SecondsPerDay = 86400;

    /// <summary>赛季业务时间固定 UTC+8 日历偏移（与客户端 Dates.getTodayZeroSecond 本地零点一致）。</summary>
    private static readonly TimeSpan ChinaOffset = TimeSpan.FromHours(8);

    /// <summary>一次到达结算产生的真实城池事件。</summary>
    internal sealed class SettlementEvent
    {
        public int NodeId;
        public int PreviousOwnerCampId;
        public int NewOwnerCampId;
        public int CampId => NewOwnerCampId;
        public string CampName = "";
        public int OccupyTime;
        public int BelongAddTime;
        public long AutoDefenderActorId;
        public string AutoDefenderName = "";
        public int AttackValue;
    }

    /// <summary>一次结算推进的结果。</summary>
    internal sealed class SettlementResult
    {
        public bool Changed;
        public int SettledCount;
        public List<SettlementEvent> Events = [];
        /// <summary>断路保护推进日志（判定/失去归属/到期清空重算/解除），供调用方记录服务端日志。</summary>
        public List<string> BreakLogs = [];
    }

    /// <summary>
    /// 是否存在需要推进的结算：到达时间已到且尚未结算的当前赛季派兵记录，
    /// 或非决战阶段已跨过尚未结算的皇城每日 24 点日界（不需要读取全服角色）。
    /// </summary>
    /// <param name="state">公共状态副本。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="nowUnix">业务当前 Unix 秒。</param>
    /// <returns>有到期未结算派兵或皇城日界待结算时为 true。</returns>
    public static bool HasDue(ImperiumPublicState.State state, GameConfig config, int nowUnix)
    {
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null)
            return false;
        if (NeedsKingSettlement(state, config, season.Value, nowUnix))
            return true;
        // 断路保护：存在到期/失效断路记录或新的城池-阵营满足断路条件时需要推进并持久化。
        if (ImperiumBreakHelper.HasPending(state, config, season.Value, nowUnix))
            return true;
        if (state.Dispatches.Count == 0)
            return false;
        int seasonId = season.Value.SeasonId;
        HashSet<string> settled = state.Settled.Where(value => value.SeasonId == seasonId)
            .Select(value => value.OperationKey).ToHashSet(StringComparer.Ordinal);
        foreach (ImperiumPublicState.DispatchRecord record in state.Dispatches)
        {
            if (record.SeasonId == seasonId && record.EndTime > 0 && record.EndTime <= nowUnix &&
                !settled.Contains(record.OperationKey))
                return true;
        }
        return false;
    }

    /// <summary>
    /// 皇城非决战阶段是否存在待结算的每日 24 点日界：当前非决战、当前 UTC+8 日界在赛季内，
    /// 且任一皇城最近已结算日界早于当前日界（含从未结算）。
    /// </summary>
    private static bool NeedsKingSettlement(ImperiumPublicState.State state, GameConfig config,
        ImperiumBattlePassHelper.SeasonInfo season, int nowUnix)
    {
        if (IsBattleReady(config, season, nowUnix))
            return false;
        int dayStart = ChinaDayStart(nowUnix);
        if (dayStart < season.StartUnix)
            return false;
        foreach ((int nodeId, JsonElement _) in KingCityNodes(config))
        {
            ImperiumPublicState.KingSettleRecord? record = FindKingSettle(state, season.SeasonId, nodeId);
            if (record is null || record.SettledDay < dayStart)
                return true;
        }
        return false;
    }

    /// <summary>UTC+8 自然日零点（每日 24 点结算日界）对应的 Unix 秒。</summary>
    internal static int ChinaDayStart(int unixSeconds)
    {
        DateTimeOffset local = DateTimeOffset.FromUnixTimeSeconds(unixSeconds).ToOffset(ChinaOffset);
        DateTimeOffset zero = new(local.Year, local.Month, local.Day, 0, 0, 0, ChinaOffset);
        return checked((int)zero.ToUnixTimeSeconds());
    }

    /// <summary>枚举 ImperiumMapConfig 中可取占的轩辕皇城节点（nodeType=1 且 canOccupy=1），按节点编号升序。</summary>
    private static List<(int NodeId, JsonElement Row)> KingCityNodes(GameConfig config)
    {
        List<(int NodeId, JsonElement Row)> result = [];
        foreach (JsonProperty pair in config.Table("ImperiumMapConfig").EnumerateObject())
        {
            if (pair.Value.ValueKind != JsonValueKind.Object ||
                !int.TryParse(pair.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int key) ||
                key <= 0)
                continue;
            int nodeType = Int(pair.Value, "nodeType");
            int canOccupy = Int(pair.Value, "canOccupy");
            if (nodeType != 1 || canOccupy != 1)
                continue;
            int nodeId = Int(pair.Value, "nodeId");
            result.Add((nodeId > 0 ? nodeId : key, pair.Value));
        }
        return result.OrderBy(node => node.NodeId).ToList();
    }

    /// <summary>读取指定赛季/皇城的最近已结算日界记录；不存在返回 null。</summary>
    private static ImperiumPublicState.KingSettleRecord? FindKingSettle(ImperiumPublicState.State state,
        int seasonId, int nodeId) =>
        state.KingSettles.FirstOrDefault(value => value.SeasonId == seasonId && value.NodeId == nodeId);

    /// <summary>写入/更新皇城最近已结算日界（每赛季每皇城一条，只前进不回退）。</summary>
    private static void SetKingSettled(ImperiumPublicState.State state, int seasonId, int nodeId, int settledDay)
    {
        ImperiumPublicState.KingSettleRecord? record = FindKingSettle(state, seasonId, nodeId);
        if (record is null)
        {
            state.KingSettles.Add(new ImperiumPublicState.KingSettleRecord
            {
                SeasonId = seasonId, NodeId = nodeId, SettledDay = settledDay
            });
        }
        else if (settledDay > record.SettledDay)
        {
            record.SettledDay = settledDay;
        }
    }

    /// <summary>
    /// 推进当前赛季到达结算：把全部已到达未结算的派兵记录按到达时间顺序累加到目标城的阵营与个人攻城值，
    /// 并逐条判定归属变化（普通城池/决战阶段皇城即时占领并自动任命守将，非决战皇城仅累积攻城值）；
    /// 非决战阶段按 UTC+8 每日 00:00 日界结算皇城归属（所有进攻方总和 > 守方→最高攻方阵营占领并清空攻城数据）。
    /// 同时清理非当前赛季的旧战斗记录（赛季切换重置，含皇城结算进度 KingSettles）。不修改角色存档，不发放奖励。
    /// </summary>
    /// <param name="state">持公共门的独立候选状态（会就地修改）。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="roles">本服完整角色快照（用于自动守将的角色名/职业/性别/生命值）。</param>
    /// <param name="nowUnix">业务当前 Unix 秒。</param>
    /// <returns>是否修改与事件列表；无变化时 Changed=false 调用方不应保存。</returns>
    public static SettlementResult Advance(ImperiumPublicState.State state, GameConfig config,
        IReadOnlyList<RoleInfo> roles, int nowUnix)
    {
        SettlementResult result = new();
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null)
            return result;
        int seasonId = season.Value.SeasonId;
        int before = state.Cities.Count + state.Attackers.Count + state.History.Count + state.Settled.Count +
            state.ZoneLogs.Count + state.KingSettles.Count + state.AllianceApplies.Count + state.Alliances.Count +
            state.Breaks.Count;
        // 赛季切换：旧赛季的占领/攻城值/历史/已结算键/全服日志/皇城结算进度/联盟申请与关系不再属于当前赛季，
        // 清理以重置新赛季战场（结盟一次性，本赛季不可解除，跨赛季重新申请）。
        state.Cities.RemoveAll(value => value.SeasonId != seasonId);
        state.Attackers.RemoveAll(value => value.SeasonId != seasonId);
        state.History.RemoveAll(value => value.SeasonId != seasonId);
        state.Settled.RemoveAll(value => value.SeasonId != seasonId);
        state.ZoneLogs.RemoveAll(value => value.SeasonId != seasonId);
        state.KingSettles.RemoveAll(value => value.SeasonId != seasonId);
        state.AllianceApplies.RemoveAll(value => value.SeasonId != seasonId);
        state.Alliances.RemoveAll(value => value.SeasonId != seasonId);
        state.Breaks.RemoveAll(value => value.SeasonId != seasonId);
        if (before != state.Cities.Count + state.Attackers.Count + state.History.Count + state.Settled.Count +
                state.ZoneLogs.Count + state.KingSettles.Count + state.AllianceApplies.Count + state.Alliances.Count +
                state.Breaks.Count)
            result.Changed = true;
        HashSet<string> settledKeys = state.Settled.Select(value => value.OperationKey)
            .ToHashSet(StringComparer.Ordinal);
        List<ImperiumPublicState.DispatchRecord> due = state.Dispatches
            .Where(value => value.SeasonId == seasonId && value.EndTime > 0 && value.EndTime <= nowUnix &&
                !settledKeys.Contains(value.OperationKey))
            .OrderBy(value => value.EndTime).ThenBy(value => value.CreatedAt).ThenBy(value => value.ActorId)
            .ThenBy(value => value.OperationKey, StringComparer.Ordinal)
            .ToList();
        int dueIndex = 0;
        // 皇城每日 24 点结算（非决战阶段）：按 UTC+8 日界顺序推进；每个日界先结算到达时间 <= 日界的派兵
        // （普通城池仍按既有规则即时占领，皇城非决战只累积攻城值），再按「所有进攻方阵营攻城值总和 > 守方」
        // 判定皇城归属：攻方中攻城值最高阵营占领并清空皇城攻城数据，否则归属不变且不清空；
        // 每个日界最多结算一次并记录已结算日界（KingSettles）。
        if (!IsBattleReady(config, season.Value, nowUnix))
        {
            int dayStart = ChinaDayStart(nowUnix);
            if (dayStart >= season.Value.StartUnix)
            {
                int seasonFirstDay = ChinaDayStart((int)season.Value.StartUnix) + SecondsPerDay;
                foreach ((int kingNodeId, JsonElement kingRow) in KingCityNodes(config))
                {
                    ImperiumPublicState.KingSettleRecord? settled = FindKingSettle(state, seasonId, kingNodeId);
                    int firstDay = settled is null || settled.SettledDay <= 0
                        ? seasonFirstDay : settled.SettledDay + SecondsPerDay;
                    if (firstDay < seasonFirstDay)
                        firstDay = seasonFirstDay;
                    for (int day = firstDay; day <= dayStart && day < season.Value.EndUnix; day += SecondsPerDay)
                    {
                        if (IsBattleReady(config, season.Value, day))
                            break;
                        while (dueIndex < due.Count && due[dueIndex].EndTime <= day)
                        {
                            SettleDispatch(state, config, roles, season.Value, due[dueIndex], day, result);
                            dueIndex++;
                        }
                        if (ResolveKingCityAtDay(state, config, roles, season.Value, kingNodeId, kingRow, day,
                                result.Events))
                            result.Changed = true;
                        SetKingSettled(state, seasonId, kingNodeId, day);
                        result.Changed = true;
                    }
                }
            }
        }
        // 余下到期派兵记录按到达顺序结算（普通城池/决战阶段皇城即时占领，现有规则）。
        while (dueIndex < due.Count)
        {
            SettleDispatch(state, config, roles, season.Value, due[dueIndex], nowUnix, result);
            dueIndex++;
        }
        // 断路保护推进（ImperiumBreakHelper）：到期清空攻值并按当前城池攻城值重算归属、清除失效记录、
        // 检测新增断路（守方断路立即失去归属/守将、保留攻值；攻方断路保留攻值并失去归属争夺资格）。
        if (ImperiumBreakHelper.Apply(state, config, roles, season.Value, nowUnix, result.Events, result.BreakLogs))
            result.Changed = true;
        // 与 Dispatches 生命周期同步裁剪已结算键，避免公共图无限增长。
        HashSet<string> liveKeys = state.Dispatches.Select(value => value.OperationKey)
            .ToHashSet(StringComparer.Ordinal);
        if (state.Settled.RemoveAll(value => value.SeasonId == seasonId && !liveKeys.Contains(value.OperationKey)) > 0)
            result.Changed = true;
        if (state.History.Count > MaxConquests)
        {
            state.History = state.History.OrderByDescending(value => value.OccupyTime).ThenBy(value => value.NodeId)
                .ThenBy(value => value.CampId).Take(MaxConquests).ToList();
            result.Changed = true;
        }
        return result;
    }

    /// <summary>
    /// 结算一条到达派兵记录：写已结算键、累加/新增个人攻城值，并在给定结算时刻（resolveUnix）按既有规则判定
    /// 普通城池/决战阶段皇城归属（非决战皇城只累积攻城值，由每日 24 点日界结算）。
    /// </summary>
    private static void SettleDispatch(ImperiumPublicState.State state, GameConfig config,
        IReadOnlyList<RoleInfo> roles, ImperiumBattlePassHelper.SeasonInfo season,
        ImperiumPublicState.DispatchRecord record, int resolveUnix, SettlementResult result)
    {
        AddSettled(state, season.SeasonId, record, resolveUnix);
        result.Changed = true;
        result.SettledCount++;
        if (record.CampId <= 0 || !TryOccupiableNode(config, record.NodeId, out _))
            return;
        string name = SafeName(record.Name, record.ActorId);
        int attackValue = ImperiumMoraleHelper.ApplyMorale(record.Troops, record.MoralePct);
        ImperiumPublicState.AttackerRecord? attacker = state.Attackers.FirstOrDefault(value =>
            value.SeasonId == season.SeasonId && value.NodeId == record.NodeId && value.ActorId == record.ActorId);
        if (attacker is null)
        {
            state.Attackers.Add(new ImperiumPublicState.AttackerRecord
            {
                SeasonId = season.SeasonId,
                NodeId = record.NodeId,
                CampId = record.CampId,
                ActorId = record.ActorId,
                Name = name,
                AttackValue = attackValue,
                UpdatedAt = resolveUnix
            });
        }
        else
        {
            attacker.CampId = record.CampId;
            attacker.Name = name;
            attacker.AttackValue = (int)Math.Min(MaxAttackValue, (long)attacker.AttackValue + attackValue);
            attacker.UpdatedAt = resolveUnix;
        }
        ResolveCity(state, config, roles, season, record.NodeId, resolveUnix, result.Events);
    }

    /// <summary>
    /// 皇城非决战阶段每日 24 点日界结算：攻方总攻城值（全部非守方阵营累计之和）> 守方攻城值
    /// （有主=守方阵营累计，无主=initShield）时，攻方中攻城值最高阵营（同值 campId 升序）获得归属
    /// （ImperiumBaseConfig.wangzhezhengbaStrArr、客户端 updateOccupyConditionText），自动守将按既有规则
    /// 从该阵营本城个人攻城值最高者中产生，并清空该城全部攻城数据（Attackers）；
    /// 未超过守方时归属不变且不清空攻城数据。返回是否发生归属变化。
    /// </summary>
    internal static bool ResolveKingCityAtDay(ImperiumPublicState.State state, GameConfig config,
        IReadOnlyList<RoleInfo> roles, ImperiumBattlePassHelper.SeasonInfo season, int nodeId,
        JsonElement row, int dayUnix, List<SettlementEvent> events)
    {
        int initialCamp = Int(row, "initialCampId");
        ImperiumPublicState.CityRecord? city = state.Cities.FirstOrDefault(value =>
            value.SeasonId == season.SeasonId && value.NodeId == nodeId);
        int ownerCampId = city?.OwnerCampId ?? (initialCamp > 0 ? initialCamp : 0);
        Dictionary<int, int> campValues = CampAttackValues(state, season.SeasonId, nodeId);
        // 联盟共享攻城值累加（allianceHelpStrArr 第2条）：攻守双方均按联盟聚合（未结盟阵营聚合键=自身 campId）。
        Dictionary<int, int> allianceValues = AllianceAttackValues(state, season.SeasonId, campValues);
        int ownerKey = ownerCampId > 0
            ? ImperiumAllianceHelper.SiegeKeyOf(state.Alliances, season.SeasonId, ownerCampId) : 0;
        int defense = ownerCampId > 0 ? allianceValues.GetValueOrDefault(ownerKey)
            : Math.Max(0, Int(row, "initShield"));
        List<KeyValuePair<int, int>> attackers = allianceValues
            .Where(pair => pair.Key != ownerKey && pair.Value > 0).ToList();
        long total = attackers.Sum(pair => (long)pair.Value);
        // 断路规则（ImperiumTabConfig[5] 皇城）：攻方被断路时攻城值保留且仍计入攻方总攻城值，
        // 但断路期间该联盟失去争夺归属权资格；归属候选取可达合格攻方联盟中攻城值最高者（同值联盟键升序）。
        Dictionary<int, bool> eligibleCache = [];
        KeyValuePair<int, int> award = attackers
            .Where(pair => ImperiumBreakHelper.AllianceEligible(state, config, season.SeasonId, nodeId, pair.Key,
                eligibleCache))
            .OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key).FirstOrDefault();
        if (award.Key <= 0 || total <= defense)
            return false;
        // 合格攻方最高联盟中本城累计攻城值最高的阵营获得归属（同值 campId 升序；同盟共享占领）。
        int candidateCampId = TopCampOfAlliance(state, config, season.SeasonId, nodeId, award.Key, campValues);
        if (candidateCampId <= 0)
            return false;
        int attackValue = (int)Math.Min(MaxAttackValue, total);
        ApplyOccupation(state, config, roles, season, nodeId, candidateCampId, ownerCampId, dayUnix, attackValue,
            clearAttackers: true, events);
        return true;
    }

    /// <summary>
    /// 逐城判定归属（联盟共享攻城值累加）：守方值=有归属时守方联盟累计攻城值（同盟双方累加），无归属时 initShield；
    /// 其他联盟累计攻城值超过守方时，由最高攻方联盟（同值联盟键升序）中本城累计攻城值最高的阵营获得归属。
    /// 未结盟时联盟键=campId，与原按阵营判定完全等价。
    /// </summary>
    internal static void ResolveCity(ImperiumPublicState.State state, GameConfig config,
        IReadOnlyList<RoleInfo> roles, ImperiumBattlePassHelper.SeasonInfo season, int nodeId, int nowUnix,
        List<SettlementEvent> events)
    {
        if (!TryOccupiableNode(config, nodeId, out JsonElement row))
            return;
        // 皇城非决战阶段（赛季最后 openFinalAtkDay 天之外）为每日 24 点结算，本轮只累积攻城值不改归属。
        if (IsKingCity(row) && !IsBattleReady(config, season, nowUnix))
            return;
        int initialCamp = Int(row, "initialCampId");
        ImperiumPublicState.CityRecord? city = state.Cities.FirstOrDefault(value =>
            value.SeasonId == season.SeasonId && value.NodeId == nodeId);
        int ownerCampId = city?.OwnerCampId ?? (initialCamp > 0 ? initialCamp : 0);
        Dictionary<int, int> campValues = CampAttackValues(state, season.SeasonId, nodeId);
        Dictionary<int, int> allianceValues = AllianceAttackValues(state, season.SeasonId, campValues);
        int ownerKey = ownerCampId > 0
            ? ImperiumAllianceHelper.SiegeKeyOf(state.Alliances, season.SeasonId, ownerCampId) : 0;
        int defense = ownerCampId > 0 ? allianceValues.GetValueOrDefault(ownerKey)
            : Math.Max(0, Int(row, "initShield"));
        // 断路期间失去争夺归属权资格：攻方联盟须存在可达目标城的成员阵营（ImperiumBreakHelper.AllianceEligible），
        // 最高攻方联盟断路时顺延到下一个可达且累计攻城值超过守方的联盟。
        Dictionary<int, bool> eligibleCache = [];
        KeyValuePair<int, int> winner = allianceValues
            .Where(pair => pair.Key != ownerKey && pair.Value > defense &&
                ImperiumBreakHelper.AllianceEligible(state, config, season.SeasonId, nodeId, pair.Key, eligibleCache))
            .OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key)
            .FirstOrDefault();
        if (winner.Key <= 0)
            return;
        int candidateCampId = TopCampOfAlliance(state, config, season.SeasonId, nodeId, winner.Key, campValues);
        if (candidateCampId <= 0)
            return;
        ApplyOccupation(state, config, roles, season, nodeId, candidateCampId, ownerCampId, nowUnix, winner.Value,
            clearAttackers: false, events);
    }

    /// <summary>读取指定赛季/城池各阵营累计到达攻城值（仅 CampId&gt;0 的记录）。</summary>
    private static Dictionary<int, int> CampAttackValues(ImperiumPublicState.State state, int seasonId, int nodeId) =>
        state.Attackers
            .Where(value => value.SeasonId == seasonId && value.NodeId == nodeId && value.CampId > 0)
            .GroupBy(value => value.CampId)
            .ToDictionary(group => group.Key, group => group.Sum(value => value.AttackValue));

    /// <summary>把各阵营累计攻城值按联盟聚合键（已结盟=联盟码，未结盟=campId）累加为每联盟一条。</summary>
    private static Dictionary<int, int> AllianceAttackValues(ImperiumPublicState.State state, int seasonId,
        Dictionary<int, int> campValues)
    {
        Dictionary<int, int> result = [];
        foreach ((int campId, int value) in campValues)
        {
            int key = ImperiumAllianceHelper.SiegeKeyOf(state.Alliances, seasonId, campId);
            result[key] = result.GetValueOrDefault(key) + value;
        }
        return result;
    }

    /// <summary>
    /// 在指定联盟聚合键内，取本城累计攻城值最高且对目标城可达（未断路）的阵营（同值按 campId 升序）；
    /// 未结盟时即该阵营自身；断路盟友不授予城池归属。
    /// </summary>
    private static int TopCampOfAlliance(ImperiumPublicState.State state, GameConfig config, int seasonId, int nodeId,
        int allianceKey, Dictionary<int, int> campValues) =>
        campValues
            .Where(pair => pair.Value > 0 &&
                ImperiumAllianceHelper.SiegeKeyOf(state.Alliances, seasonId, pair.Key) == allianceKey &&
                ImperiumBreakHelper.IsReachable(config, state.Cities, state.Alliances, seasonId, pair.Key, nodeId))
            .OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key)
            .Select(pair => pair.Key)
            .FirstOrDefault();

    /// <summary>
    /// 记录一次真实归属变化：写入/更新 Cities、追加 History、重选自动守将（占领方本城个人攻城值最高勇士，
    /// 同值 ActorId 升序；已是别城守将者顺延）、追加 147/16 占城日志并生成事件；
    /// clearAttackers=true 时在该城自动守将选取完成后清空该城全部攻城数据（皇城每日 24 点结算占领）。
    /// </summary>
    private static void ApplyOccupation(ImperiumPublicState.State state, GameConfig config,
        IReadOnlyList<RoleInfo> roles, ImperiumBattlePassHelper.SeasonInfo season, int nodeId, int candidateCampId,
        int previousOwner, int nowUnix, int attackValue, bool clearAttackers, List<SettlementEvent> events)
    {
        ImperiumPublicState.CityRecord? city = state.Cities.FirstOrDefault(value =>
            value.SeasonId == season.SeasonId && value.NodeId == nodeId);
        // 归属加成（占领保护期）：普通城池非决战阶段占领后 belongAddTime=occupyTime+belongAdd.time；
        // 皇城（nodeType=1）无守护加成、决战阶段取消保护，均写 0（ImperiumBelongHelper）。
        int belongAddTime = ImperiumBelongHelper.ComputeBelongAddTime(config, nodeId,
            IsBattleReady(config, season, nowUnix), nowUnix);
        if (city is null)
        {
            city = new ImperiumPublicState.CityRecord
            {
                SeasonId = season.SeasonId,
                NodeId = nodeId,
                OwnerCampId = candidateCampId,
                OccupyTime = nowUnix,
                BelongAddTime = belongAddTime,
                UpdatedAt = nowUnix
            };
            state.Cities.Add(city);
        }
        else
        {
            city.OwnerCampId = candidateCampId;
            city.OccupyTime = nowUnix;
            city.BelongAddTime = belongAddTime;
            city.UpdatedAt = nowUnix;
        }
        string campName = ImperiumCampHelper.CampName(config, candidateCampId, ImperiumCampHelper.ZoneId);
        state.History.Add(new ImperiumPublicState.ConquestRecord
        {
            SeasonId = season.SeasonId,
            NodeId = nodeId,
            CampId = candidateCampId,
            CampName = campName,
            OccupyTime = nowUnix
        });
        // 成功攻占后，占领方在本城个人攻城值最高的勇士自动成为守将（同值 ActorId 升序；已是别城守将者顺延）。
        // 旧主守将随归属变更失效，若无可任命者则回退配置初始守将。
        state.Defenders.RemoveAll(value => value.SeasonId == season.SeasonId && value.NodeId == nodeId);
        long autoActor = 0;
        string autoName = "";
        foreach (ImperiumPublicState.AttackerRecord attacker in state.Attackers
                     .Where(value => value.SeasonId == season.SeasonId && value.NodeId == nodeId &&
                         value.CampId == candidateCampId)
                     .OrderByDescending(value => value.AttackValue).ThenBy(value => value.ActorId))
        {
            if (state.Defenders.Any(value => value.SeasonId == season.SeasonId &&
                    value.ActorId == attacker.ActorId))
                continue;
            RoleInfo? target = roles.FirstOrDefault(value =>
                value is not null && value.ActorId == attacker.ActorId && !string.IsNullOrWhiteSpace(value.Name));
            if (target is null)
                continue;
            (int _, int _, int targetCampId) = ImperiumCampHelper.Read(target, config);
            if (targetCampId != candidateCampId)
                continue;
            state.Defenders.Add(new ImperiumPublicState.DefenderRecord
            {
                SeasonId = season.SeasonId,
                NodeId = nodeId,
                ActorId = target.ActorId,
                ServerId = target.ServerId > 0 ? target.ServerId : 1,
                Name = target.Name.Trim(),
                Job = target.Job,
                Sex = target.Sex,
                Hp = target.Hp,
                AppointedAt = nowUnix
            });
            autoActor = target.ActorId;
            autoName = target.Name.Trim();
            break;
        }
        // 147/16 占城日志：params=[占领方阵营名,被击败方阵营名(可为空),城池名,自动守将名]，
        // 与客户端 ImperialLogItem.getTemplate 默认模板参数顺序一致；与归属/历史/守将同次公共保存。
        ImperiumZoneLogHelper.RecordOccupy(state, config, season.SeasonId, nowUnix, nodeId, candidateCampId,
            previousOwner, autoName);
        events.Add(new SettlementEvent
        {
            NodeId = nodeId,
            PreviousOwnerCampId = previousOwner,
            NewOwnerCampId = candidateCampId,
            CampName = campName,
            OccupyTime = nowUnix,
            BelongAddTime = belongAddTime,
            AutoDefenderActorId = autoActor,
            AutoDefenderName = autoName,
            AttackValue = attackValue
        });
        // 皇城每日 24 点结算占领成功后清空皇城中的攻城数据（在自动守将选取完成之后执行）。
        if (clearAttackers)
            state.Attackers.RemoveAll(value => value.SeasonId == season.SeasonId && value.NodeId == nodeId);
    }

    /// <summary>记录一条派兵操作键已结算；已存在时忽略。</summary>
    private static void AddSettled(ImperiumPublicState.State state, int seasonId,
        ImperiumPublicState.DispatchRecord record, int nowUnix)
    {
        if (state.Settled.Any(value => string.Equals(value.OperationKey, record.OperationKey, StringComparison.Ordinal)))
            return;
        state.Settled.Add(new ImperiumPublicState.SettledRecord
        {
            SeasonId = seasonId,
            OperationKey = record.OperationKey,
            NodeId = record.NodeId,
            CampId = Math.Clamp(record.CampId, 1, 100),
            ActorId = record.ActorId,
            AttackValue = Math.Clamp(ImperiumMoraleHelper.ApplyMorale(record.Troops, record.MoralePct), 1,
                MaxAttackValue),
            SettledAt = nowUnix
        });
    }

    /// <summary>构建 S147/22 占领历史：仅当前赛季、指定城池的真实归属变化记录，按占领时间倒序。</summary>
    public static ImperiumProtocol.ImperiumOccupyHistoryResponse BuildOccupyHistory(
        ImperiumPublicState.State state, GameConfig config, int nodeId)
    {
        ImperiumProtocol.ImperiumOccupyHistoryResponse response = new();
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null || nodeId <= 0)
            return response;
        foreach (ImperiumPublicState.ConquestRecord record in state.History
                     .Where(value => value.SeasonId == season.Value.SeasonId && value.NodeId == nodeId)
                     .OrderByDescending(value => value.OccupyTime).ThenBy(value => value.CampId))
        {
            response.Records.Add(new ImperiumProtocol.ImperiumOccupyHistoryEntry
            {
                OccupyTime = record.OccupyTime,
                NodeId = record.NodeId,
                CampName = record.CampName
            });
        }
        return response;
    }

    /// <summary>
    /// 构建 S147/23 个人攻城值榜：指定城池当前赛季各玩家累计到达攻城值，按攻城值降序。
    /// playerName 与 147/24 派兵记录同源为「阵营名.角色名」（匹配客户端 ImperialOccupyRankItem.getColor
    /// 对『己方阵营名.』C20/『同盟阵营名.』C67/其他 C49 的前缀判定与 nameLabel 展示）。
    /// </summary>
    public static ImperiumProtocol.ImperiumCityAttackValuesResponse BuildCityAttackValues(
        ImperiumPublicState.State state, GameConfig config, int nodeId)
    {
        ImperiumProtocol.ImperiumCityAttackValuesResponse response = new();
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null || nodeId <= 0)
            return response;
        foreach (ImperiumPublicState.AttackerRecord record in state.Attackers
                     .Where(value => value.SeasonId == season.Value.SeasonId && value.NodeId == nodeId)
                     .OrderByDescending(value => value.AttackValue).ThenBy(value => value.ActorId))
        {
            response.Values.Add(new ImperiumProtocol.ImperiumCityAttackValueEntry
            {
                PlayerName = ImperiumAttackOrderHelper.PlayerName(config, record.CampId, record.Name),
                AttackValue = record.AttackValue
            });
        }
        return response;
    }

    /// <summary>
    /// 构建 S147/26 阵营攻城统计：仅当该城存在真实攻城值或归属变化记录时返回，
    /// 每阵营一条 campName/attackValue/isOwner(守方=1)/campId/connected（1=阵营对城池可达，0=断路）。
    /// </summary>
    public static ImperiumProtocol.ImperiumCityCampAttackStatsResponse BuildCityCampAttackStats(
        ImperiumPublicState.State state, GameConfig config, int nodeId)
    {
        ImperiumProtocol.ImperiumCityCampAttackStatsResponse response = new();
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null || nodeId <= 0 || !TryNode(config, nodeId, out JsonElement row))
            return response;
        ImperiumPublicState.CityRecord? city = state.Cities.FirstOrDefault(value =>
            value.SeasonId == season.Value.SeasonId && value.NodeId == nodeId);
        Dictionary<int, int> campValues = state.Attackers
            .Where(value => value.SeasonId == season.Value.SeasonId && value.NodeId == nodeId && value.CampId > 0)
            .GroupBy(value => value.CampId)
            .ToDictionary(group => group.Key, group => group.Sum(value => value.AttackValue));
        if (city is null && campValues.Count == 0)
            return response;
        int owner = city?.OwnerCampId ?? Math.Max(0, Int(row, "initialCampId"));
        HashSet<int> camps = campValues.Keys.ToHashSet();
        if (owner > 0)
            camps.Add(owner);
        List<(int NodeId, JsonElement Row)> nodes = ImperiumMapHelper.Nodes(config);
        Dictionary<int, List<int>> adjacency = ImperiumBreakHelper.BuildAdjacency(config, nodes);
        foreach (int campId in camps.OrderByDescending(id => id == owner).ThenByDescending(id => campValues.GetValueOrDefault(id))
                     .ThenBy(id => id))
        {
            // 断路保护：connected=0 表示该阵营对城池断路（客户端 ImperialCityCampAttackItem 显示断路标签）。
            bool connected = ImperiumBreakHelper.IsReachable(config, state.Cities, state.Alliances,
                season.Value.SeasonId, campId, nodeId, nodes, adjacency);
            response.Stats.Add(new ImperiumProtocol.ImperiumCityCampAttackStatEntry
            {
                CampName = ImperiumCampHelper.CampName(config, campId, ImperiumCampHelper.ZoneId),
                AttackValue = campValues.GetValueOrDefault(campId),
                IsOwner = campId == owner ? 1 : 0,
                CampId = campId,
                Connected = connected ? 1 : 0
            });
        }
        return response;
    }

    /// <summary>读取城池在 ImperiumMapConfig 中的配置行；不存在返回 false。</summary>
    internal static bool TryNode(GameConfig config, int nodeId, out JsonElement row)
    {
        row = default;
        if (nodeId <= 0)
            return false;
        if (!config.Table("ImperiumMapConfig").TryGetProperty(
                nodeId.ToString(CultureInfo.InvariantCulture), out row) ||
            row.ValueKind != JsonValueKind.Object)
            return false;
        return Int(row, "nodeId") is <= 0 || Int(row, "nodeId") == nodeId;
    }

    /// <summary>判断配置行是否为可派兵占领城池（nodeType 1..8 且 canOccupy=1）。</summary>
    internal static bool TryOccupiableNode(GameConfig config, int nodeId, out JsonElement row)
    {
        if (!TryNode(config, nodeId, out row))
            return false;
        int canOccupy = Int(row, "canOccupy");
        int nodeType = Int(row, "nodeType");
        return canOccupy == 1 && nodeType is >= 1 and <= 8;
    }

    /// <summary>判断配置行是否为轩辕皇城（nodeType=1）。</summary>
    internal static bool IsKingCity(JsonElement row) => Int(row, "nodeType") == 1;

    /// <summary>与客户端 ImperialSys.isBattleReady 一致：赛季最后 openFinalAtkDay 天（含）为决战阶段。</summary>
    public static bool IsBattleReady(GameConfig config, ImperiumBattlePassHelper.SeasonInfo season, int nowUnix)
    {
        if (nowUnix < season.StartUnix || nowUnix >= season.EndUnix)
            return false;
        int finalDays = 0;
        if (config.Table("ImperiumSeasonConfig").TryGetProperty(
                season.SeasonId.ToString(CultureInfo.InvariantCulture), out JsonElement row) &&
            row.ValueKind == JsonValueKind.Object)
            finalDays = Int(row, "openFinalAtkDay");
        if (finalDays <= 0)
            return false;
        return season.EndUnix - nowUnix <= 86400L * finalDays;
    }

    /// <summary>安全角色名：空白时退回“角色{ActorId}”，与派兵记录保存规则一致。</summary>
    private static string SafeName(string? name, long actorId)
    {
        string trimmed = name?.Trim() ?? "";
        return trimmed.Length > 0 ? (trimmed.Length > 120 ? trimmed[..120] : trimmed) : "角色" + actorId;
    }

    /// <summary>读取整数配置字段，缺失或类型不符时返回零。</summary>
    private static int Int(JsonElement row, string name) =>
        row.TryGetProperty(name, out JsonElement value) && value.TryGetInt32(out int result) ? result : 0;

    /// <summary>只读诊断：到达结算与 147/22/23/26 规则、线上依据与未实现项。</summary>
    public static object Status(GameConfig config) => new
    {
        implemented = true,
        protocol = new
        {
            occupyHistory = $"C{ImperiumBattlePassHelper.SystemId}/22 c2sImperiumOccupyHistory(nodeId) -> S{ImperiumBattlePassHelper.SystemId}/22 s2cImperiumOccupyHistory(records: occupyTime,nodeId,campName)",
            cityAttackValues = $"C{ImperiumBattlePassHelper.SystemId}/23 c2sImperiumCityAttackValues(nodeId) -> S{ImperiumBattlePassHelper.SystemId}/23 s2cImperiumCityAttackValues(values: playerName=阵营名.角色名,attackValue)",
            cityCampAttackStats = $"C{ImperiumBattlePassHelper.SystemId}/26 c2sImperiumCityCampAttackStats(nodeId) -> S{ImperiumBattlePassHelper.SystemId}/26 s2cImperiumCityCampAttackStats(stats: campName,attackValue,isOwner,campId,connected)"
        },
        rules = new
        {
            arrival = "派兵公共记录 EndTime<=业务当前时间 即到达并结算（ImperiumBaseConfig.troopsDelay=20 秒）；逐条累加记录 Troops 到该阵营与该玩家在目标城的攻城值；每条 OperationKey 只结算一次（ImperiumPublicInfo.Settled 去重）；聊天/请求触发惰性结算并持久化公共实体",
            attackValue = "单条到达记录贡献攻城值=派出兵力 Troops（costTroops 2000×次数）× 派兵记录士气加成 MoralePct/10000 四舍五入（ImperiumMoraleHelper.ApplyMorale；旧记录 MoralePct=0 按 100%）；同阵营累计=该阵营全部到达记录之和；个人累计按 ActorId",
            morale = "士气加成已实现（ImperiumMoraleHelper）：按派兵角色生命值与目标城守将生命值（ImperiumPublicInfo.Defenders.Hp；无任命守将时按基础 100%）对比，ImperiumBaseConfig.attackBonus 三段（低段/持平/高段，downLimitD1/upLimitD2 封底封顶）线性计算；拥有 150917/TeQuanConfig[544].specAttr 574 时下限提升至 125%；147/27 defenderBonusPct、147/17 城市快照、147/24 moraleValue/troops、147/27 dispatchList.troops 与到达结算同源",
            belongAdd = "归属加成（占领保护期）已实现（ImperiumBelongHelper）：ImperiumBaseConfig.belongAdd={time:1800,add:2000}；普通城池非决战阶段归属变化时 CityRecord.BelongAddTime=occupyTime+time（147/17/27 city.belongAddTime 下发截止 Unix 秒）；保护期内（nowUnix<belongAddTime）城池归属阵营及同盟成员（本盟）147/17/27 defenderBonusPct 与 147/2 派兵记录 MoralePct 在 ImperiumMoraleHelper 基础上额外 +add=2000（+20 个百分点），147/24 moraleValue/troops、dispatchList.troops 与到达结算攻城值同源；敌方/非同盟无加成；轩辕皇城（nodeType=1）无守护加成与决战阶段（最后 openFinalAtkDay 天）[取消保护] 时 belongAddTime=0；到期自动失效；归属变化时重新按新占领时间写入",
            attackOrder = "147/24 派兵记录已由 ImperiumAttackOrderHelper 实现（读取 ImperiumPublicInfo.Dispatches 当前赛季/指定城池真实记录：attackTime=CreatedAt、playerName=阵营名.角色名、moraleValue=记录士气整数百分比、troops=派出兵力按士气折算的攻城值；按 CreatedAt 倒序）；147/23 个人攻城值榜 playerName 已对齐为『阵营名.角色名』（ImperiumAttackOrderHelper.PlayerName，匹配客户端 ImperialOccupyRankItem.getColor 前缀着色）",
            defense = "守方攻城值：城池已有归属时=守方联盟在本城累计攻城值（已结盟=宗主国+藩国双方累加，SiegeKeyOf 聚合，allianceHelpStrArr 第2条『进攻和防守时，宗主国和藩国的攻城值将累加在一起』；未结盟=本阵营累计）；无归属时=ImperiumMapConfig.initShield（与客户端 ImperialSys.getDefenseSiegeValue 一致）",
            occupy = "任一非守方联盟累计攻城值 > 守方攻城值时立即占领（HelpInfoConfig 287/286 与客户端 updateOccupyConditionText『任意进攻方联盟攻城值>防守方攻城值』）；多个达标取联盟累计最高、同值联盟键升序；获得归属的阵营=该联盟内本城累计攻城值最高阵营（同值 campId 升序），同联盟城池共享占领不互攻；归属变化不清空已有攻城值（可反复争夺）",
            kingCity = "轩辕皇城(nodeType=1) 非决战阶段（赛季最后 openFinalAtkDay 天之外）每日 24 点（UTC+8 自然日 00:00 日界）结算归属：到达只累积攻城值；日界结算时所有进攻方联盟攻城值总和 > 守方攻城值（有主=守方联盟累计，无主=ImperiumMapConfig.initShield，皇城 1001 为 200000）→ 攻方中攻城值最高联盟（同值联盟键升序）内本城累计最高阵营占领，自动守将按既有规则从该阵营本城个人攻城值最高者产生，并清空皇城全部攻城数据（Attackers）；总和<=守方则归属不变且不清空攻城数据；决战阶段（赛季最后 openFinalAtkDay 天，含决战起点）与普通城池一致立即占领且不清空攻城数据；已结算日界持久化于 ImperiumPublicInfo.KingSettles（每赛季每皇城一条）",
            autoDefender = "成功攻占后，占领方在本城个人攻城值最高者自动成为守将（HelpInfoConfig 287『攻城值最高的勇士将会自动成为该城池的守将』；同值 ActorId 升序；已是别城守将者顺延）；旧主守将随归属变更移除；角色名/职业/性别/生命值取自全服真实角色快照并写入 ImperiumPublicInfo.Defenders，147/17/27 真实下发",
            history = "归属变化写入 ImperiumPublicInfo.History（赛季/节点/阵营/阵营名/占领时间）供 147/22 查询，并追加 ImperiumPublicInfo.ZoneLogs 占城日志（type=1）供 147/16 查询；赛季切换时清理旧赛季占领/攻城值/历史/结算/日志记录",
            stats = "147/26 仅在该城有真实攻城值或归属变化记录时返回，包含所有有攻城值的阵营与当前守方；connected=1 可达/0 断路（ImperiumBreakHelper.IsReachable）；147/23 返回全部有累计攻城值的真实角色（累计值=按士气折算后的到达攻城值），playerName=阵营名.角色名（无阵营时退回角色名，截断 160 字符）",
            allianceSiege = "联盟共享攻城值累加已实现（allianceHelpStrArr 第2条）：ImperiumAllianceHelper.SiegeKeyOf 将已结盟宗主/藩国映射为同一联盟码（未结盟=自身 campId）；CampAttackValues 按阵营累计后 AllianceAttackValues 按联盟聚合；ResolveCity/ResolveKingCityAtDay 以守方联盟累计为守方值、其他联盟累计为攻方值判定归属，TopCampOfAlliance 选胜出联盟内本城累计最高阵营（同值 campId 升序）写入 Cities/OwnerCampId/History/自动守将/占城日志；147/17/27 的 city.allianceId=城主所属联盟码、campAllianceAttackList 每联盟一条合并值；147/23 个人榜/147/24 派兵记录/147/26 阵营统计仍按个人/阵营真实数据",
            notImplemented = "归属加成(belongAdd/belongAddTime)已实现（ImperiumBelongHelper：占领后 belongAdd.time=1800 秒保护期内本盟额外士气加成 +belongAdd.add=2000（+20%），belongAddTime=occupyTime+time；皇城/决战阶段无守护加成）；断路保护已实现（ImperiumBreakHelper：cityBreakDelay=86400/disconnectTime/147-17/27/2/26/到期清空重算归属/断路派兵返回 errorCode=8），兵力（驻军/兵力补充）系统已实现（ImperiumTroopsHelper：secondRecover=7/分钟自然恢复、limitTroops+581 上限、每日24点清除超限、征兵令、147/1 lastRecoverTime）；士气加成已实现（ImperiumMoraleHelper：攻方生命值 vs 守将生命值 + attackBonus 三段 + 544 特权下限125%，147/27 defenderBonusPct/147/24 moraleValue 与到达攻城值折算同源）；147/24 派兵记录已实现（moraleValue=记录士气百分比、troops=折算后攻城值）；皇城非决战每日 24 点结算已实现（ImperiumPublicInfo.KingSettles 记录已结算日界，ImperiumSettlementHelper.ResolveKingCityAtDay）；147/3..6 联盟申请/同意/拒绝与 147/7 真实联盟视图已由 ImperiumAllianceHelper 实现（宗主/藩国关系存 ImperiumPublicInfo.Alliances，赛季切换清理）；联盟共享攻城值累加已实现；同盟共同占领城池/农田与藩国 50% 每日/农田奖励已实现（ImperiumAllianceHelper.IsVassalCamp/VassalRewards 接入 ImperiumDailyRewardHelper/ImperiumFarmRewardHelper）；领地路线连接共享与 canAttack 连通性已实现（ImperiumMapHelper.CanAttack/HasLink/OwnerOf/IsSameCampOrOwnerless 与客户端 ImperialSys.canAttack 同源，147/2 派兵前置校验未连通返回 errorCode=8，同盟阵营占领城共享路线连接）；终占奖励(finalOverlord/finalVassal)发放已实现（ImperiumFinalRewardHelper：赛季结束 EndUnix 后首次 Imperium 请求惰性结算 FinalSettles/FinalRewards 快照并保存，按本联盟最终占领的 29 个配置城池向参与派兵角色合并 finalOverlord/finalVassal，C147/1 登录经 CommitGameplayAsync 候选内 MailHelper.Add 幂等投递系统邮件 deliveryKey=imperium-final:{seasonId}:{actorId}）；皇城个人归属 finalMaxTroops 已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalPersonalRewards，C147/1 幂等邮件投递）/天下共主 finalKing=887 与 txgzRewards 已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalUltimateRewards，C147/1 幂等邮件投递）/赛季排名奖励已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalRankRewards，C147/1 幂等邮件投递）；联盟聊天频道已实现"
        },
        onlineBasis = "HelpInfoConfig 285/286/287/288/289/290；ImperiumBaseConfig.belongAdd={time:1800,add:2000}、finalBattleStrArr「[取消保护]」、wangzhezhengbaStrArr（轩辕皇城每日 24 点结算规则）、ImperiumSeasonConfig.openFinalAtkDay、ImperiumMapConfig[1001] 轩辕皇城 nodeType=1/initShield=200000/openAtkCityDay=7；ImperiumTabConfig[2]「刚占领时，可获得防守保护期，期间本方可额外获得士气加成」、[5]「皇城归属发生变化后，没有守护加成时间的阶段」；客户端 ImperialSys.getDefenseSiegeValue/getOccupyPercent/isBattleReady、ImperialCityDispatchItem.updateContent、ImperialCityInfoWin.updateOccupyConditionText（皇城非决战：所有进攻方联盟攻城值总和>防守方攻城值；普通/决战：任意进攻方联盟攻城值>防守方攻城值）"
    };
}
