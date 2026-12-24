using System.Runtime.CompilerServices;
using Google.Protobuf;

namespace WebGame.Server;

/// <summary>
/// 固定客户端神威战令（9/86 状态、9/87 领取）、皇图霸业赛季基础信息（147/1）、派兵攻城（147/2→147/25）、
/// 页签奖励领取（147/30）、只读地图与单城（147/17/27，合并全服真实派兵 dispatchList、到达结算攻城值/真实归属与守将）、
/// 全服真实赛季派兵榜/阵营最强武力榜/本阵营成员列表（147/19/21/20）、悬赏经验奖励（147/18）、
/// 147/28 国王/总指挥职位公告与 147/8/9 守将任命/罢免、147/22/23/26 真实占领历史/个人攻城值榜/阵营攻城统计、
/// 147/14/15 农田奖励列表与领取（ImperiumFarmRewardHelper），147/16 全服日志（ImperiumZoneLogHelper：
/// 占城/任命/罢免真实日志），147/24 真实派兵记录（ImperiumAttackOrderHelper：当前赛季指定城池真实派兵历史）；
/// 派兵到达结算与自动守将由 ImperiumSettlementHelper 完成。
/// 神威战令未领奖励补发邮件（ImperiumBattlePassBaseConfig.mail=889）：赛季结束或切换后旧赛季
/// 已解锁未领取的免费/已购高级奖励在 C147/1 与 C9/87 提交候选内经 MailHelper.Add 幂等补发。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>各会话已推送的皇图霸业职位公告（S147/28）：新会话首次 C147/1 推当前职位，之后仅在职位变化时再推。</summary>
    private readonly ConditionalWeakTable<ClientSession, StrongBox<int>> imperiumPosNotices = new();

    /// <summary>各会话已输出过的神威战令补发邮件幂等确认日志投递键，避免每次 C147/1 重复打印。</summary>
    private readonly ConditionalWeakTable<ClientSession, HashSet<string>> imperiumBPUnclaimedLogged = new();

    /// <summary>
    /// 登记客户端 C9/87 领取、C147/1 基础信息、C147/2 派兵攻城、C147/30 页签奖励领取、C147/17 地图分页、C147/27 单城信息，
    /// 全服真实排行与本阵营成员 C147/19/21/20，主界面/登录初始化的联盟只读视图 C147/7 与真实每日占领奖励 C147/12/13、
    /// 真实农田奖励 C147/14/15、真实全服日志 C147/16，以及真实派兵记录 C147/24、真实攻城值/阵营统计 C147/23/26。
    /// </summary>
    private void RegisterImperiumBattlePassHandlers()
    {
        RegisterProtobuf(ImperiumBattlePassHelper.TaskSystem, ImperiumBattlePassHelper.ClaimMessage,
            ImperiumBattlePassProtocol.ImperiumBattlePassRewardRequest.Parser,
            HandleImperiumBattlePassClaimAsync, rejectUnknownFields: true);
        RegisterProtobuf(ImperiumBattlePassHelper.SystemId, ImperiumBattlePassHelper.BaseInfoRequestMessage,
            ImperiumProtocol.ImperiumBaseInfoRequest.Parser,
            HandleImperiumBaseInfoAsync, rejectUnknownFields: true);
        RegisterProtobuf(ImperiumBattlePassHelper.SystemId, ImperiumTroopsHelper.DispatchRequestMessage,
            ImperiumProtocol.ImperiumDispatchRequest.Parser,
            HandleImperiumDispatchAsync, rejectUnknownFields: true);
        RegisterProtobuf(ImperiumBattlePassHelper.SystemId, ImperiumMapHelper.MapInfoRequestMessage,
            ImperiumProtocol.ImperiumMapInfoRequest.Parser,
            HandleImperiumMapInfoAsync, rejectUnknownFields: true);
        RegisterProtobuf(ImperiumBattlePassHelper.SystemId, ImperiumMapHelper.CityInfoRequestMessage,
            ImperiumProtocol.ImperiumCityInfoRequest.Parser,
            HandleImperiumCityInfoAsync, rejectUnknownFields: true);
        RegisterProtobuf(ImperiumBattlePassHelper.SystemId, ImperiumAllianceHelper.ApplyAllianceMessage,
            ImperiumProtocol.ImperiumApplyAllianceRequest.Parser,
            HandleImperiumApplyAllianceAsync, rejectUnknownFields: true);
        RegisterProtobuf(ImperiumBattlePassHelper.SystemId, ImperiumAllianceHelper.AcceptAllianceMessage,
            ImperiumProtocol.ImperiumAcceptAllianceRequest.Parser,
            HandleImperiumAcceptAllianceAsync, rejectUnknownFields: true);
        RegisterProtobuf(ImperiumBattlePassHelper.SystemId, ImperiumAllianceHelper.RejectAllianceMessage,
            ImperiumProtocol.ImperiumRejectAllianceRequest.Parser,
            HandleImperiumRejectAllianceAsync, rejectUnknownFields: true);
        RegisterEmpty(ImperiumBattlePassHelper.SystemId, ImperiumMapHelper.AllianceViewMessage,
            HandleImperiumAllianceViewAsync);
        RegisterEmpty(ImperiumBattlePassHelper.SystemId, ImperiumFirstOccupyHelper.FirstOccupyListMessage,
            HandleImperiumFirstOccupyListAsync);
        RegisterProtobuf(ImperiumBattlePassHelper.SystemId, ImperiumFirstOccupyHelper.GetFirstOccupyRewardMessage,
            ImperiumProtocol.ImperiumGetFirstOccupyRewardRequest.Parser,
            HandleImperiumGetFirstOccupyRewardAsync, rejectUnknownFields: true);
        RegisterEmpty(ImperiumBattlePassHelper.SystemId, ImperiumDailyRewardHelper.DailyRewardListMessage,
            HandleImperiumDailyRewardListAsync);
        RegisterProtobuf(ImperiumBattlePassHelper.SystemId, ImperiumDailyRewardHelper.GetDailyRewardMessage,
            ImperiumProtocol.ImperiumGetDailyRewardRequest.Parser,
            HandleImperiumGetDailyRewardAsync, rejectUnknownFields: true);
        RegisterEmpty(ImperiumBattlePassHelper.SystemId, ImperiumFarmRewardHelper.FarmRewardListMessage,
            HandleImperiumFarmRewardListAsync);
        RegisterProtobuf(ImperiumBattlePassHelper.SystemId, ImperiumFarmRewardHelper.GetFarmRewardMessage,
            ImperiumProtocol.ImperiumGetFarmRewardRequest.Parser,
            HandleImperiumGetFarmRewardAsync, rejectUnknownFields: true);
        RegisterEmpty(ImperiumBattlePassHelper.SystemId, ImperiumRankHelper.TroopsRankMessage,
            HandleImperiumTroopsRankAsync);
        RegisterEmpty(ImperiumBattlePassHelper.SystemId, ImperiumRankHelper.AllianceMemberListMessage,
            HandleImperiumAllianceMemberListAsync);
        RegisterProtobuf(ImperiumBattlePassHelper.SystemId, ImperiumRankHelper.SeasonTroopsRankMessage,
            ImperiumProtocol.ImperiumSeasonTroopsRankRequest.Parser,
            HandleImperiumSeasonTroopsRankAsync, rejectUnknownFields: true);
        RegisterEmpty(ImperiumBattlePassHelper.SystemId, ImperiumTroopsHelper.ZoneLogListMessage,
            HandleImperiumZoneLogListAsync);
        RegisterProtobuf(ImperiumBattlePassHelper.SystemId, ImperiumSettlementHelper.OccupyHistoryMessage,
            ImperiumProtocol.ImperiumCityInfoRequest.Parser,
            HandleImperiumOccupyHistoryAsync, rejectUnknownFields: true);
        RegisterProtobuf(ImperiumBattlePassHelper.SystemId, ImperiumTroopsHelper.CityAttackValuesMessage,
            ImperiumProtocol.ImperiumCityInfoRequest.Parser,
            HandleImperiumCityAttackValuesAsync, rejectUnknownFields: true);
        RegisterProtobuf(ImperiumBattlePassHelper.SystemId, ImperiumTroopsHelper.AttackOrderMessage,
            ImperiumProtocol.ImperiumCityInfoRequest.Parser,
            HandleImperiumAttackOrderAsync, rejectUnknownFields: true);
        RegisterProtobuf(ImperiumBattlePassHelper.SystemId, ImperiumTroopsHelper.CityCampAttackStatsMessage,
            ImperiumProtocol.ImperiumCityInfoRequest.Parser,
            HandleImperiumCityCampAttackStatsAsync, rejectUnknownFields: true);
        RegisterProtobuf(ImperiumBattlePassHelper.SystemId, ImperiumTakeRewardHelper.GetExpRewardMessage,
            ImperiumProtocol.ImperiumGetExpRewardRequest.Parser,
            HandleImperiumGetExpRewardAsync, rejectUnknownFields: true);
        RegisterProtobuf(ImperiumBattlePassHelper.SystemId, ImperiumTabRewardHelper.TabRewardMessage,
            ImperiumProtocol.ImperiumGetTabRewardRequest.Parser,
            HandleImperiumTabRewardAsync, rejectUnknownFields: true);
        RegisterProtobuf(ImperiumBattlePassHelper.SystemId, ImperiumAppointHelper.AssignDefenderMessage,
            ImperiumProtocol.ImperiumAssignDefenderRequest.Parser,
            HandleImperiumAssignDefenderAsync, rejectUnknownFields: true);
        RegisterProtobuf(ImperiumBattlePassHelper.SystemId, ImperiumAppointHelper.DismissDefenderMessage,
            ImperiumProtocol.ImperiumDismissDefenderRequest.Parser,
            HandleImperiumDismissDefenderAsync, rejectUnknownFields: true);
    }

    /// <summary>
    /// 在公共门内读取当前赛季已推进到达结算的公共状态快照；存在到达时间已到的派兵记录时，
    /// 读取全服角色快照用于自动守将属性，再在公共门内原子结算并保存公共实体，随后记录日志并广播 S147/25(nodeId)。
    /// 同时处理已结束赛季的终占奖励结算（ImperiumFinalRewardHelper）：赛季结束 EndUnix 后首次请求（赛季内或赛季外）
    /// 先于旧赛季清理计算 FinalSettles/FinalRewards 快照并持久化，日志记录结算摘要。
    /// </summary>
    /// <returns>推进后的公共状态副本、当前赛季编号（赛季外 0）与业务当前 Unix 秒。</returns>
    private async Task<(ImperiumPublicState.State State, int SeasonId, int NowUnix)> AdvanceImperiumSnapshotAsync()
    {
        ImperiumPublicState.State snapshot;
        int seasonId;
        int nowUnix;
        bool settlementDue;
        bool finalDue;
        bool dailyDue;
        int dailyStamp = ImperiumDailyRewardHelper.TodayStamp();
        await imperiumGate.WaitAsync();
        try
        {
            ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
            nowUnix = checked((int)ImperiumBattlePassHelper.Now().ToUnixTimeSeconds());
            seasonId = season?.SeasonId ?? 0;
            snapshot = ImperiumStore().Read();
            settlementDue = seasonId > 0 && ImperiumSettlementHelper.HasDue(snapshot, config, nowUnix);
            finalDue = ImperiumFinalRewardHelper.HasDue(config, snapshot, nowUnix);
            dailyDue = seasonId > 0 && !ImperiumDailyRewardHelper.HasDailySnapshot(snapshot, seasonId, dailyStamp);
            if (!settlementDue && !finalDue && !dailyDue)
                return (snapshot, seasonId, nowUnix);
        }
        finally { imperiumGate.Release(); }
        RoleInfo[] source = await ReadRankingRolesAsync().ConfigureAwait(false);
        List<ImperiumSettlementHelper.SettlementEvent> events = [];
        List<string> breakLogs = [];
        List<(int SeasonId, int WinnerCities, int RewardActors, long PersonalActorId, int PersonalCampId,
            long UltimateActorId, int UltimateCampId, int RankActors)> finalSettled = [];
        int dailyLocked = 0;
        int lockedStamp = 0;
        await imperiumGate.WaitAsync();
        try
        {
            ImperiumPublicState store = ImperiumStore();
            ImperiumPublicState.State candidate = store.Read();
            ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
            nowUnix = checked((int)ImperiumBattlePassHelper.Now().ToUnixTimeSeconds());
            seasonId = season?.SeasonId ?? 0;
            bool changed = false;
            // 终占奖励快照必须在 Advance 清理旧赛季战场/联盟数据之前结算（新赛季首次请求的边界保护）。
            if (ImperiumFinalRewardHelper.HasDue(config, candidate, nowUnix))
            {
                finalSettled = ImperiumFinalRewardHelper.Settle(candidate, config, source, nowUnix);
                if (finalSettled.Count > 0)
                    changed = true;
            }
            if (seasonId > 0)
            {
                ImperiumSettlementHelper.SettlementResult result =
                    ImperiumSettlementHelper.Advance(candidate, config, source, nowUnix);
                if (result.Changed)
                    changed = true;
                events = result.Events;
                breakLogs = result.BreakLogs;
                // 每日占领奖励锁存：先完成已到期派兵到达结算，再固定当日（UTC+8）归属与守将快照。
                lockedStamp = ImperiumDailyRewardHelper.TodayStamp();
                dailyLocked = ImperiumDailyRewardHelper.EnsureDailySnapshot(candidate, config, seasonId, lockedStamp);
                if (dailyLocked > 0)
                    changed = true;
            }
            if (changed)
                store.Save(candidate);
            snapshot = candidate;
        }
        finally { imperiumGate.Release(); }
        if (dailyLocked > 0)
            UIMessage.SendLogger(
                $"皇图霸业每日占领奖励锁存：赛季 {seasonId} 业务日 {lockedStamp} 锁存城池 {dailyLocked} 座（归属阵营与玩家守将快照写入 ImperiumPublicInfo.DailyCities）。");
        foreach ((int settledSeason, int winnerCities, int rewardActors, long personalActor, int personalCamp,
                     long ultimateActor, int ultimateCamp, int rankActors) in finalSettled)
        {
            UIMessage.SendLogger(
                $"皇图霸业终占奖励结算：赛季 {settledSeason} 最终占领城池 {winnerCities} 座，写入参与角色快照 {rewardActors} 名。");
            if (personalActor > 0 && personalCamp > 0)
            {
                string campName = ImperiumCampHelper.CampName(config, personalCamp, ImperiumCampHelper.ZoneId);
                UIMessage.SendLogger(
                    $"皇图霸业皇城个人归属奖励结算：赛季 {settledSeason} 轩辕皇城最终归属阵营 {personalCamp}（{campName}），" +
                    $"赛季派兵最高者角色{personalActor} 获 finalMaxTroops 奖励快照。");
            }
            else
            {
                UIMessage.SendLogger(
                    $"皇图霸业皇城个人归属奖励结算：赛季 {settledSeason} 轩辕皇城无最终归属或无有效派兵最高者，未产生 finalMaxTroops 奖励快照。");
            }
            if (ultimateActor > 0 && ultimateCamp > 0)
            {
                string campName = ImperiumCampHelper.CampName(config, ultimateCamp, ImperiumCampHelper.ZoneId);
                UIMessage.SendLogger(
                    $"皇图霸业天下共主奖励结算：赛季 {settledSeason} 联盟（宗主阵营 {ultimateCamp} {campName}）同时占领四大主城与轩辕皇城，" +
                    $"联盟国王角色{ultimateActor} 获 txgzRewards 奖励快照（finalKing={ImperiumFinalRewardHelper.FinalKing(config)}）。");
            }
            else
            {
                UIMessage.SendLogger(
                    $"皇图霸业天下共主奖励结算：赛季 {settledSeason} 无同一联盟同时占领四大主城与轩辕皇城，未产生天下共主奖励快照。");
            }
            if (rankActors > 0)
            {
                UIMessage.SendLogger(
                    $"皇图霸业赛季排名奖励结算：赛季 {settledSeason} 共 {rankActors} 名角色按个人赛季派兵排名命中档位且总派遣兵力超过 traget，写入 FinalRankRewards 快照。");
            }
            else
            {
                UIMessage.SendLogger(
                    $"皇图霸业赛季排名奖励结算：赛季 {settledSeason} 无名次落档且总派遣兵力超过 traget 的角色，未产生赛季排名奖励快照。");
            }
        }
        foreach (ImperiumSettlementHelper.SettlementEvent item in events)
        {
            UIMessage.SendLogger(
                $"皇图霸业到达结算：城池 {item.NodeId} 归属 {item.PreviousOwnerCampId}->{item.NewOwnerCampId}（{item.CampName}），" +
                $"攻方累计攻城值 {item.AttackValue}，占领时间 {item.OccupyTime}，" +
                $"自动守将 {item.AutoDefenderName}({item.AutoDefenderActorId})。");
        }
        foreach (string line in breakLogs)
            UIMessage.SendLogger("皇图霸业断路保护：" + line);
        foreach (int nodeId in events.Select(value => value.NodeId).Distinct().ToArray())
            await BroadcastImperiumDispatchNoticeAsync(nodeId);
        return (snapshot, seasonId, nowUnix);
    }

    /// <summary>
    /// 响应 C147/10 首占奖励列表：推进到达结算后，按当前赛季本阵营（同阵营）已占领城池 nodeType（1..8）
    /// 与角色 ImperiumFirstOccupyFlag 计算各档位状态（0 未占领/1 可领/2 已领），返回 S147/10。
    /// </summary>
    /// <param name="session">当前角色会话。</param>
    /// <returns>S147/10 发送任务。</returns>
    private async Task HandleImperiumFirstOccupyListAsync(ClientSession session)
    {
        (ImperiumPublicState.State state, _, _) = await AdvanceImperiumSnapshotAsync();
        await SendImperiumFirstOccupyListAsync(session, roles.Get(session), state);
    }

    /// <summary>发送 S147/10 s2cImperiumFirstOccupyList（key=档位 id、value=0/1/2）。</summary>
    /// <param name="session">目标角色会话。</param>
    /// <param name="role">权威角色快照。</param>
    /// <param name="state">推进结算后的公共状态快照。</param>
    /// <returns>S147/10 发送任务。</returns>
    private Task SendImperiumFirstOccupyListAsync(ClientSession session, RoleInfo role,
        ImperiumPublicState.State state)
    {
        ImperiumProtocol.ImperiumFirstOccupyResponse response =
            ImperiumFirstOccupyHelper.BuildList(role, config, state);
        return SendAsync(session, ImperiumBattlePassHelper.SystemId,
            ImperiumFirstOccupyHelper.FirstOccupyListMessage, response.ToByteArray());
    }

    /// <summary>
    /// 响应 C147/11 首占奖励领取：推进到达结算后按权威角色只读校验（赛季/阵营/档位/已占领/未领取），
    /// 通过后在独立候选内按 ImperiumFirstOccupyRewardConfig.rewards 真实发奖并写入 ImperiumFirstOccupyFlag；
    /// 无独立 147/11 下行包，成功或拒绝均重发 S147/10 刷新客户端列表状态。
    /// </summary>
    /// <param name="session">当前角色会话。</param>
    /// <param name="request">城池类型/档位编号请求（nodeType 1..8）。</param>
    /// <returns>校验、提交与列表刷新任务。</returns>
    private async Task HandleImperiumGetFirstOccupyRewardAsync(ClientSession session,
        ImperiumProtocol.ImperiumGetFirstOccupyRewardRequest request)
    {
        (ImperiumPublicState.State state, _, _) = await AdvanceImperiumSnapshotAsync();
        RoleInfo current = roles.Get(session);
        int errorCode = ImperiumFirstOccupyHelper.ErrorCode(current, config, state, request.NodeType);
        if (errorCode != ImperiumFirstOccupyHelper.ErrorNone)
        {
            UIMessage.SendLogger(
                $"皇图霸业首占奖励领取被拒绝：角色{current.ActorId} 类型 {request.NodeType} errorCode={errorCode}。");
            await SendImperiumFirstOccupyListAsync(session, current, state);
            return;
        }
        try
        {
            RoleInfo after = await CommitGameplayAsync(session, candidate =>
                ImperiumFirstOccupyHelper.Claim(candidate, config, state, request.NodeType));
            int flag = ImperiumFirstOccupyHelper.ReadFlag(after);
            UIMessage.SendLogger(
                $"皇图霸业首占奖励：角色{after.ActorId} 领取类型 {request.NodeType} 首占奖励，ImperiumFirstOccupyFlag={flag}。");
            await SendImperiumFirstOccupyListAsync(session, after, state);
        }
        catch (GameplayException)
        {
            RoleInfo latest = roles.Get(session);
            int code = ImperiumFirstOccupyHelper.ErrorCode(latest, config, state, request.NodeType);
            int reported = code != ImperiumFirstOccupyHelper.ErrorNone
                ? code : ImperiumFirstOccupyHelper.ErrorRejected;
            UIMessage.SendLogger(
                $"皇图霸业首占奖励领取被拒绝：角色{latest.ActorId} 类型 {request.NodeType} errorCode={reported}。");
            await SendImperiumFirstOccupyListAsync(session, latest, state);
        }
    }

    /// <summary>
    /// 响应 C147/12 每日占领奖励列表：推进到达结算后，按当前赛季本阵营已占领且配置每日奖励的城池
    /// 与角色今日领取记录计算 canClaim（1 可领/2 已领）及本城玩家守将，返回 S147/12。
    /// </summary>
    /// <param name="session">当前角色会话。</param>
    /// <returns>S147/12 发送任务。</returns>
    private async Task HandleImperiumDailyRewardListAsync(ClientSession session)
    {
        (ImperiumPublicState.State state, _, _) = await AdvanceImperiumSnapshotAsync();
        await SendImperiumDailyRewardListAsync(session, roles.Get(session), state);
    }

    /// <summary>发送 S147/12 s2cImperiumDailyRewardList（nodeId/canClaim/defenderAid/defenderName）。</summary>
    /// <param name="session">目标角色会话。</param>
    /// <param name="role">权威角色快照。</param>
    /// <param name="state">推进结算后的公共状态快照。</param>
    /// <returns>S147/12 发送任务。</returns>
    private Task SendImperiumDailyRewardListAsync(ClientSession session, RoleInfo role,
        ImperiumPublicState.State state)
    {
        ImperiumProtocol.ImperiumDailyRewardListResponse response =
            ImperiumDailyRewardHelper.BuildList(role, config, state);
        return SendAsync(session, ImperiumBattlePassHelper.SystemId,
            ImperiumDailyRewardHelper.DailyRewardListMessage, response.ToByteArray());
    }

    /// <summary>
    /// 响应 C147/13 每日占领奖励领取：推进到达结算后按权威角色只读校验（赛季/阵营/城池配置/今日未领/本阵营已占），
    /// 通过后在独立候选内按 ImperiumMapConfig 的 dayOverlordRewards（守将本人叠加 defenderDailyReward）真实发奖
    /// 并写入角色 ImperiumDailyRewardDate/Nodes；无独立 147/13 下行包，成功或拒绝均重发 S147/12 刷新列表状态。
    /// </summary>
    /// <param name="session">当前角色会话。</param>
    /// <param name="request">城池节点编号请求。</param>
    /// <returns>校验、提交与列表刷新任务。</returns>
    private async Task HandleImperiumGetDailyRewardAsync(ClientSession session,
        ImperiumProtocol.ImperiumGetDailyRewardRequest request)
    {
        (ImperiumPublicState.State state, _, _) = await AdvanceImperiumSnapshotAsync();
        RoleInfo current = roles.Get(session);
        int errorCode = ImperiumDailyRewardHelper.ErrorCode(current, config, state, request.NodeId);
        if (errorCode != ImperiumDailyRewardHelper.ErrorNone)
        {
            UIMessage.SendLogger(
                $"皇图霸业每日占领奖励领取被拒绝：角色{current.ActorId} 城池 {request.NodeId} errorCode={errorCode}。");
            await SendImperiumDailyRewardListAsync(session, current, state);
            return;
        }
        try
        {
            int dailySeasonId = ImperiumBattlePassHelper.CurrentSeason(config)?.SeasonId ?? 0;
            int dailyStamp = ImperiumDailyRewardHelper.TodayStamp();
            bool isDefender = ImperiumDailyRewardHelper.DefenderActorIdForDay(state, dailySeasonId,
                dailyStamp, request.NodeId) == current.ActorId;
            RoleInfo after = await CommitGameplayAsync(session, candidate =>
                ImperiumDailyRewardHelper.Claim(candidate, config, state, request.NodeId));
            UIMessage.SendLogger(
                $"皇图霸业每日占领奖励：角色{after.ActorId} 领取城池 {request.NodeId} 每日奖励（本阵营占领，守将={isDefender}），" +
                $"ImperiumDailyRewardDate={ImperiumDailyRewardHelper.ReadDate(after)}，" +
                $"已领城池=[{string.Join(",", ImperiumDailyRewardHelper.ReadNodes(after))}]。");
            await SendImperiumDailyRewardListAsync(session, after, state);
        }
        catch (GameplayException)
        {
            RoleInfo latest = roles.Get(session);
            int code = ImperiumDailyRewardHelper.ErrorCode(latest, config, state, request.NodeId);
            int reported = code != ImperiumDailyRewardHelper.ErrorNone
                ? code : ImperiumDailyRewardHelper.ErrorRejected;
            UIMessage.SendLogger(
                $"皇图霸业每日占领奖励领取被拒绝：角色{latest.ActorId} 城池 {request.NodeId} errorCode={reported}。");
            await SendImperiumDailyRewardListAsync(session, latest, state);
        }
    }

    /// <summary>
    /// 响应 C147/14 农田奖励列表：推进到达结算后，按当前赛季本阵营已占领的农田关联城池
    /// 与角色今日农田领取记录计算 canClaim（1 可领/2 已领），返回 S147/14。
    /// </summary>
    /// <param name="session">当前角色会话。</param>
    /// <returns>S147/14 发送任务。</returns>
    private async Task HandleImperiumFarmRewardListAsync(ClientSession session)
    {
        (ImperiumPublicState.State state, _, _) = await AdvanceImperiumSnapshotAsync();
        await SendImperiumFarmRewardListAsync(session, roles.Get(session), state);
    }

    /// <summary>发送 S147/14 s2cImperiumFarmRewardList（farmRewardCode=farmId*10000+cityId、canClaim=0/1/2）。</summary>
    /// <param name="session">目标角色会话。</param>
    /// <param name="role">权威角色快照。</param>
    /// <param name="state">推进结算后的公共状态快照。</param>
    /// <returns>S147/14 发送任务。</returns>
    private Task SendImperiumFarmRewardListAsync(ClientSession session, RoleInfo role,
        ImperiumPublicState.State state)
    {
        ImperiumProtocol.ImperiumFarmRewardListResponse response =
            ImperiumFarmRewardHelper.BuildList(role, config, state);
        return SendAsync(session, ImperiumBattlePassHelper.SystemId,
            ImperiumFarmRewardHelper.FarmRewardListMessage, response.ToByteArray());
    }

    /// <summary>
    /// 响应 C147/15 农田奖励领取：推进到达结算后按权威角色只读校验（赛季/阵营/农田配置/本阵营已占关联城池/今日未领），
    /// 通过后在独立候选内按 ImperiumFarmLinkConfig[farmId][cityId].dayOverlord 真实发奖并写入角色
    /// ImperiumFarmRewardDate/Codes；无独立 147/15 下行包，成功或拒绝均重发 S147/14 刷新列表状态。
    /// </summary>
    /// <param name="session">当前角色会话。</param>
    /// <param name="request">农田奖励编码请求（farmId*10000+cityId）。</param>
    /// <returns>校验、提交与列表刷新任务。</returns>
    private async Task HandleImperiumGetFarmRewardAsync(ClientSession session,
        ImperiumProtocol.ImperiumGetFarmRewardRequest request)
    {
        (ImperiumPublicState.State state, _, _) = await AdvanceImperiumSnapshotAsync();
        RoleInfo current = roles.Get(session);
        int errorCode = ImperiumFarmRewardHelper.ErrorCode(current, config, state, request.FarmRewardCode);
        if (errorCode != ImperiumFarmRewardHelper.ErrorNone)
        {
            UIMessage.SendLogger(
                $"皇图霸业农田奖励领取被拒绝：角色{current.ActorId} 农田编码 {request.FarmRewardCode} errorCode={errorCode}。");
            await SendImperiumFarmRewardListAsync(session, current, state);
            return;
        }
        try
        {
            RoleInfo after = await CommitGameplayAsync(session, candidate =>
                ImperiumFarmRewardHelper.Claim(candidate, config, state, request.FarmRewardCode));
            UIMessage.SendLogger(
                $"皇图霸业农田奖励：角色{after.ActorId} 领取农田编码 {request.FarmRewardCode} 每日奖励，" +
                $"ImperiumFarmRewardDate={ImperiumFarmRewardHelper.ReadDate(after)}，" +
                $"已领农田=[{string.Join(",", ImperiumFarmRewardHelper.ReadCodes(after))}]。");
            await SendImperiumFarmRewardListAsync(session, after, state);
        }
        catch (GameplayException)
        {
            RoleInfo latest = roles.Get(session);
            int code = ImperiumFarmRewardHelper.ErrorCode(latest, config, state, request.FarmRewardCode);
            int reported = code != ImperiumFarmRewardHelper.ErrorNone
                ? code : ImperiumFarmRewardHelper.ErrorRejected;
            UIMessage.SendLogger(
                $"皇图霸业农田奖励领取被拒绝：角色{latest.ActorId} 农田编码 {request.FarmRewardCode} errorCode={reported}。");
            await SendImperiumFarmRewardListAsync(session, latest, state);
        }
    }

    /// <summary>
    /// 响应 C147/16：推进到达结算后返回当前赛季真实全服日志（占城 type=1、罢免守将 type=2、任命守将 type=3），
    /// 按业务时间倒序取 ImperiumBaseConfig.worldLogLimit 条；赛季外返回空列表；只读，不修改角色。
    /// </summary>
    /// <param name="session">当前角色会话。</param>
    /// <returns>S147/16 发送任务。</returns>
    private async Task HandleImperiumZoneLogListAsync(ClientSession session)
    {
        (ImperiumPublicState.State state, _, _) = await AdvanceImperiumSnapshotAsync();
        ImperiumProtocol.ImperiumZoneLogListResponse response = ImperiumZoneLogHelper.BuildResponse(state, config);
        await SendAsync(session, ImperiumBattlePassHelper.SystemId,
            ImperiumZoneLogHelper.ZoneLogListMessage, response.ToByteArray());
    }

    /// <summary>响应 C147/22：返回指定城池当前赛季真实占领历史（到达结算占领记录），未知/无数据返回空列表。</summary>
    /// <param name="session">当前角色会话。</param><param name="request">城池节点编号请求。</param>
    /// <returns>S147/22 发送任务。</returns>
    private async Task HandleImperiumOccupyHistoryAsync(ClientSession session,
        ImperiumProtocol.ImperiumCityInfoRequest request)
    {
        (ImperiumPublicState.State state, _, _) = await AdvanceImperiumSnapshotAsync();
        ImperiumProtocol.ImperiumOccupyHistoryResponse response =
            ImperiumSettlementHelper.BuildOccupyHistory(state, config, request.NodeId);
        await SendAsync(session, ImperiumBattlePassHelper.SystemId,
            ImperiumSettlementHelper.OccupyHistoryMessage, response.ToByteArray());
    }

    /// <summary>响应 C147/23：返回指定城池当前赛季各玩家累计到达攻城值榜（playerName=阵营名.角色名，客户端 ImperialOccupyRankPanel 按 attackValue 降序赋 rank）。</summary>
    /// <param name="session">当前角色会话。</param><param name="request">城池节点编号请求。</param>
    /// <returns>S147/23 发送任务。</returns>
    private async Task HandleImperiumCityAttackValuesAsync(ClientSession session,
        ImperiumProtocol.ImperiumCityInfoRequest request)
    {
        (ImperiumPublicState.State state, _, _) = await AdvanceImperiumSnapshotAsync();
        ImperiumProtocol.ImperiumCityAttackValuesResponse response =
            ImperiumSettlementHelper.BuildCityAttackValues(state, config, request.NodeId);
        await SendAsync(session, ImperiumBattlePassHelper.SystemId,
            ImperiumTroopsHelper.CityAttackValuesMessage, response.ToByteArray());
    }

    /// <summary>
    /// 响应 C147/24 派兵记录（攻击令）：先推进到达结算，再返回当前赛季、指定城池真实已确认派兵记录
    /// （attackTime=CreatedAt、playerName=阵营名.角色名、moraleValue=记录士气整数百分比、troops=按士气折算后的攻城值），
    /// 按派兵时间倒序；赛季外/未知节点返回空列表；只读，不修改角色。
    /// </summary>
    /// <param name="session">当前角色会话。</param><param name="request">城池节点编号请求。</param>
    /// <returns>S147/24 发送任务。</returns>
    private async Task HandleImperiumAttackOrderAsync(ClientSession session,
        ImperiumProtocol.ImperiumCityInfoRequest request)
    {
        (ImperiumPublicState.State state, _, int nowUnix) = await AdvanceImperiumSnapshotAsync();
        ImperiumProtocol.ImperiumAttackOrderResponse response =
            ImperiumAttackOrderHelper.BuildResponse(state, config, request.NodeId, nowUnix);
        await SendAsync(session, ImperiumBattlePassHelper.SystemId,
            ImperiumAttackOrderHelper.AttackOrderMessage, response.ToByteArray());
    }

    /// <summary>响应 C147/26：返回指定城池当前赛季各阵营累计攻城值统计（含守方标记与连通标记）。</summary>
    /// <param name="session">当前角色会话。</param><param name="request">城池节点编号请求。</param>
    /// <returns>S147/26 发送任务。</returns>
    private async Task HandleImperiumCityCampAttackStatsAsync(ClientSession session,
        ImperiumProtocol.ImperiumCityInfoRequest request)
    {
        (ImperiumPublicState.State state, _, _) = await AdvanceImperiumSnapshotAsync();
        ImperiumProtocol.ImperiumCityCampAttackStatsResponse response =
            ImperiumSettlementHelper.BuildCityCampAttackStats(state, config, request.NodeId);
        await SendAsync(session, ImperiumBattlePassHelper.SystemId,
            ImperiumTroopsHelper.CityCampAttackStatsMessage, response.ToByteArray());
    }

    /// <summary>
    /// 响应 C147/17：按 offset 分页返回 ImperiumMapConfig 节点真实初始快照与剩余数量，
    /// 并合并全服派兵公共实体中当前赛季、命中节点且未到达的真实派兵记录到 dispatchList；不修改角色状态。
    /// </summary>
    /// <param name="session">当前角色会话。</param><param name="request">客户端分页偏移请求。</param>
    /// <returns>S147/17 发送任务。</returns>
    private async Task HandleImperiumMapInfoAsync(ClientSession session,
        ImperiumProtocol.ImperiumMapInfoRequest request)
    {
        (ImperiumPublicState.State state, int seasonId, int nowUnix) = await AdvanceImperiumSnapshotAsync();
        RoleInfo role = roles.Get(session);
        (int _, int _, int viewerCampId) = ImperiumCampHelper.Read(role, config);
        ImperiumProtocol.ImperiumMapInfoResponse response =
            ImperiumMapHelper.MapInfo(config, request.Offset, state.Dispatches, seasonId, nowUnix, state.Defenders,
                state.Cities, state.Attackers, state.Alliances, role.Hp,
                ImperiumMoraleHelper.HasMoralePrivilege(role, config), viewerCampId, state.Breaks);
        await SendAsync(session, ImperiumBattlePassHelper.SystemId, ImperiumMapHelper.MapInfoResponseMessage,
            response.ToByteArray());
    }

    /// <summary>
    /// 响应 C147/27：返回 ImperiumMapConfig 中指定节点的真实快照并合并该城真实派兵 dispatchList；
    /// 未知节点仅写日志、不下发畸形包。
    /// </summary>
    /// <param name="session">当前角色会话。</param><param name="request">城池节点编号请求。</param>
    /// <returns>S147/27 发送任务或忽略任务。</returns>
    private async Task HandleImperiumCityInfoAsync(ClientSession session,
        ImperiumProtocol.ImperiumCityInfoRequest request)
    {
        (ImperiumPublicState.State state, int seasonId, int nowUnix) = await AdvanceImperiumSnapshotAsync();
        RoleInfo role = roles.Get(session);
        (int _, int _, int viewerCampId) = ImperiumCampHelper.Read(role, config);
        if (!ImperiumMapHelper.TryCityInfo(config, request.NodeId,
                out ImperiumProtocol.ImperiumCityInfoResponse response, state.Dispatches, seasonId, nowUnix,
                state.Defenders, state.Cities, state.Attackers, state.Alliances, role.Hp,
                ImperiumMoraleHelper.HasMoralePrivilege(role, config), viewerCampId, state.Breaks))
        {
            UIMessage.SendLogger($"皇图霸业单城信息请求被忽略：未知城池节点 {request.NodeId}。");
            return;
        }
        await SendAsync(session, ImperiumBattlePassHelper.SystemId, ImperiumMapHelper.CityInfoResponseMessage,
            response.ToByteArray());
    }

    /// <summary>
    /// 响应 C147/19 赛季派兵榜：读取本服全部真实角色（持久角色合并在线缓存），按当前赛季
    /// ImperiumTroops.SeasonTroops 降序生成名次（含离线角色），赛季外返回空榜；只读，不修改角色。
    /// </summary>
    /// <param name="session">当前角色会话。</param>
    /// <returns>S147/19 发送任务。</returns>
    private async Task HandleImperiumTroopsRankAsync(ClientSession session)
    {
        RoleInfo[] source = await ReadRankingRolesAsync().ConfigureAwait(false);
        ImperiumProtocol.ImperiumTroopsRankResponse response = ImperiumRankHelper.BuildTroopsRank(source, config);
        await SendAsync(session, ImperiumBattlePassHelper.SystemId, ImperiumRankHelper.TroopsRankMessage,
            response.ToByteArray());
    }

    /// <summary>
    /// 响应 C147/21 阵营最强武力榜：严格校验请求 zoneId/campId，读取本服全部真实角色并按该阵营当前赛季
    /// SeasonTroops 降序取前 5 名；赛区/阵营无效或赛季外返回空榜；只读，不修改角色。
    /// </summary>
    /// <param name="session">当前角色会话。</param>
    /// <param name="request">客户端赛区编号与阵营编号。</param>
    /// <returns>S147/21 发送任务。</returns>
    private async Task HandleImperiumSeasonTroopsRankAsync(ClientSession session,
        ImperiumProtocol.ImperiumSeasonTroopsRankRequest request)
    {
        RoleInfo[] source = await ReadRankingRolesAsync().ConfigureAwait(false);
        ImperiumProtocol.ImperiumSeasonTroopsRankResponse response =
            ImperiumRankHelper.BuildSeasonTroopsRank(source, config, request.ZoneId, request.CampId);
        await SendAsync(session, ImperiumBattlePassHelper.SystemId, ImperiumRankHelper.SeasonTroopsRankMessage,
            response.ToByteArray());
    }

    /// <summary>
    /// 响应 C147/20 成员列表：读取当前角色所在阵营与当前赛季公共联盟关系，返回本阵营（未结盟）或
    /// 本阵营与同盟阵营双方（已结盟）全部真实角色的成员数据（含离线与自己）；pos 按宗主/藩国职位计算，
    /// allianceId=同盟码；赛季外/无阵营返回空成员；只读，不修改角色。
    /// </summary>
    /// <param name="session">当前角色会话。</param>
    /// <returns>S147/20 发送任务。</returns>
    private async Task HandleImperiumAllianceMemberListAsync(ClientSession session)
    {
        (int _, int _, int selfCampId) = ImperiumCampHelper.Read(roles.Get(session), config);
        (ImperiumPublicState.State state, int seasonId, int _) = await AdvanceImperiumSnapshotAsync();
        RoleInfo[] source = await ReadRankingRolesAsync().ConfigureAwait(false);
        IReadOnlyList<ImperiumPublicState.DefenderRecord> defenders = state.Defenders;
        Dictionary<long, int> positions = ImperiumAppointHelper.ComputePositions(source, config,
            state.Alliances, seasonId);
        int allianceCode = ImperiumAllianceHelper.AllianceCodeOf(state, seasonId, selfCampId);
        int allyCampId = ImperiumAllianceHelper.AllyCampOf(state, seasonId, selfCampId);
        ImperiumProtocol.ImperiumAllianceMemberListResponse response =
            ImperiumRankHelper.BuildAllianceMembers(source, config, selfCampId, positions, defenders,
                allyCampId, allianceCode);
        await SendAsync(session, ImperiumBattlePassHelper.SystemId, ImperiumRankHelper.AllianceMemberListMessage,
            response.ToByteArray());
    }

    /// <summary>
    /// 响应 C147/7 联盟视图：按当前赛季公共实体 ImperiumPublicInfo.Alliances 与全服真实角色赛季派兵第一
    /// 生成 S147/7 selfAllianceCode（未结盟0/结盟=100*宗主+藩国）与候选宗主行（已成立联盟行带藩国号、
    /// 藩国第一角色名、藩国阵营名与藩国当前赛季归属城池统计）；只读，不修改角色。
    /// </summary>
    /// <param name="session">当前角色会话。</param>
    /// <returns>S147/7 发送任务。</returns>
    private async Task HandleImperiumAllianceViewAsync(ClientSession session)
    {
        (int _, int _, int campId) = ImperiumCampHelper.Read(roles.Get(session), config);
        (ImperiumPublicState.State state, int seasonId, int _) = await AdvanceImperiumSnapshotAsync();
        RoleInfo[] source = await ReadRankingRolesAsync().ConfigureAwait(false);
        // 视图请求同时下发本人视角 S147/3 申请列表，保证客户端打开盟约面板/登录恢复 sent/received 申请与红点。
        await SendAsync(session, ImperiumBattlePassHelper.SystemId, ImperiumAllianceHelper.ApplyAllianceMessage,
            ImperiumAllianceHelper.BuildApplyList(state, config, seasonId, campId).ToByteArray());
        ImperiumProtocol.ImperiumAllianceViewResponse response =
            ImperiumAllianceHelper.BuildView(state, config, source, seasonId, campId);
        await SendAsync(session, ImperiumBattlePassHelper.SystemId, ImperiumAllianceHelper.AllianceViewMessage,
            response.ToByteArray());
    }

    /// <summary>
    /// 147/3 申请投靠：校验赛季/赛季日/国王/目标/未结盟/无重复申请后写入公共实体 AllianceApplies，
    /// 成功后向全部在线 147 会话广播各自视角 S147/3 申请列表（sent/received）并回 S147/6 结果；
    /// 失败仅回 S147/6(result=错误码) 不改状态。
    /// </summary>
    /// <param name="session">请求角色会话。</param>
    /// <param name="request">目标宗主国阵营号。</param>
    /// <returns>申请处理与回包任务。</returns>
    private async Task HandleImperiumApplyAllianceAsync(ClientSession session,
        ImperiumProtocol.ImperiumApplyAllianceRequest request)
    {
        RoleInfo requester = roles.Get(session);
        (ImperiumPublicState.State _, int seasonId, int nowUnix) = await AdvanceImperiumSnapshotAsync();
        RoleInfo[] source = await ReadRankingRolesAsync().ConfigureAwait(false);
        int errorCode;
        int requesterCampId = 0;
        await imperiumGate.WaitAsync();
        try
        {
            ImperiumPublicState store = ImperiumStore();
            ImperiumPublicState.State state = store.Read();
            errorCode = ImperiumAllianceHelper.ApplyErrorCode(requester, source, config, state,
                request.TargetCampId, out requesterCampId);
            if (errorCode == ImperiumAllianceHelper.ErrorNone && seasonId > 0)
            {
                ImperiumAllianceHelper.AppendApply(state, seasonId, requesterCampId, request.TargetCampId, nowUnix);
                store.Save(state);
            }
            else if (errorCode == ImperiumAllianceHelper.ErrorNone)
            {
                errorCode = ImperiumAllianceHelper.ErrorNotOpen;
            }
        }
        finally { imperiumGate.Release(); }
        UIMessage.SendLogger(
            $"皇图霸业联盟申请：角色{requester.ActorId} camp{requesterCampId} 向 camp{request.TargetCampId} 申请投靠，" +
            $"result={errorCode}（{ImperiumAllianceHelper.ErrorMessage(errorCode)}）。");
        if (errorCode == ImperiumAllianceHelper.ErrorNone)
            await BroadcastImperiumAllianceApplyListsAsync(seasonId);
        await SendAsync(session, ImperiumBattlePassHelper.SystemId, ImperiumAllianceHelper.AllianceResultMessage,
            new ImperiumProtocol.ImperiumAllianceResultResponse
            {
                Result = errorCode, TargetCampId = request.TargetCampId, ZoneId = ImperiumCampHelper.ZoneId
            }.ToByteArray());
    }

    /// <summary>
    /// 147/4 同意结盟：校验请求方为宗主国国王且存在 applicantCampId→本阵营 的待处理申请、双方未结盟后，
    /// 写入公共实体 Alliances（联盟码=100*宗主+藩国）并清理双方申请；成功后广播 S147/3 与 S147/6
    /// （客户端收到 S147/6 自动请求 147/7 刷新盟约视图与 S147/1 allianceId/职位变化）。
    /// </summary>
    /// <param name="session">请求角色会话。</param>
    /// <param name="request">申请方（未来藩国）阵营号。</param>
    /// <returns>同意处理与回包任务。</returns>
    private async Task HandleImperiumAcceptAllianceAsync(ClientSession session,
        ImperiumProtocol.ImperiumAcceptAllianceRequest request)
    {
        RoleInfo requester = roles.Get(session);
        (ImperiumPublicState.State _, int seasonId, int nowUnix) = await AdvanceImperiumSnapshotAsync();
        RoleInfo[] source = await ReadRankingRolesAsync().ConfigureAwait(false);
        int errorCode;
        int requesterCampId = 0;
        await imperiumGate.WaitAsync();
        try
        {
            ImperiumPublicState store = ImperiumStore();
            ImperiumPublicState.State state = store.Read();
            errorCode = ImperiumAllianceHelper.AcceptErrorCode(requester, source, config, state,
                request.ApplicantCampId, out requesterCampId);
            if (errorCode == ImperiumAllianceHelper.ErrorNone)
            {
                if (seasonId > 0 && ImperiumAllianceHelper.AcceptApply(state, seasonId, request.ApplicantCampId,
                        requesterCampId, nowUnix))
                    store.Save(state);
                else
                    errorCode = ImperiumAllianceHelper.ErrorRejected;
            }
        }
        finally { imperiumGate.Release(); }
        UIMessage.SendLogger(
            $"皇图霸业联盟同意：角色{requester.ActorId} camp{requesterCampId} 同意 camp{request.ApplicantCampId} 投靠，" +
            $"result={errorCode}（{ImperiumAllianceHelper.ErrorMessage(errorCode)}）。");
        if (errorCode == ImperiumAllianceHelper.ErrorNone)
        {
            await BroadcastImperiumAllianceApplyListsAsync(seasonId);
            await BroadcastImperiumAllianceBaseInfosAsync();
        }
        await BroadcastImperiumAllianceResultAsync(errorCode, request.ApplicantCampId);
    }

    /// <summary>
    /// 147/5 拒绝结盟：校验请求方为宗主国国王且存在 applicantCampId→本阵营 的待处理申请后，
    /// 仅移除该申请不产生联盟关系；广播 S147/3 申请列表与 S147/6 结果。
    /// </summary>
    /// <param name="session">请求角色会话。</param>
    /// <param name="request">申请方阵营号。</param>
    /// <returns>拒绝处理与回包任务。</returns>
    private async Task HandleImperiumRejectAllianceAsync(ClientSession session,
        ImperiumProtocol.ImperiumRejectAllianceRequest request)
    {
        RoleInfo requester = roles.Get(session);
        (ImperiumPublicState.State _, int seasonId, int _) = await AdvanceImperiumSnapshotAsync();
        RoleInfo[] source = await ReadRankingRolesAsync().ConfigureAwait(false);
        int errorCode;
        int requesterCampId = 0;
        await imperiumGate.WaitAsync();
        try
        {
            ImperiumPublicState store = ImperiumStore();
            ImperiumPublicState.State state = store.Read();
            errorCode = ImperiumAllianceHelper.RejectErrorCode(requester, source, config, state,
                request.ApplicantCampId, out requesterCampId);
            if (errorCode == ImperiumAllianceHelper.ErrorNone)
            {
                if (seasonId > 0 && ImperiumAllianceHelper.RejectApply(state, seasonId, request.ApplicantCampId,
                        requesterCampId))
                    store.Save(state);
                else
                    errorCode = ImperiumAllianceHelper.ErrorRejected;
            }
        }
        finally { imperiumGate.Release(); }
        UIMessage.SendLogger(
            $"皇图霸业联盟拒绝：角色{requester.ActorId} camp{requesterCampId} 拒绝 camp{request.ApplicantCampId} 的投靠申请，" +
            $"result={errorCode}（{ImperiumAllianceHelper.ErrorMessage(errorCode)}）。");
        if (errorCode == ImperiumAllianceHelper.ErrorNone)
            await BroadcastImperiumAllianceApplyListsAsync(seasonId);
        await BroadcastImperiumAllianceResultAsync(errorCode, request.ApplicantCampId);
    }

    /// <summary>向全部在线且已开放 147 的会话广播各自视角 S147/3 申请列表（sentApplyList/receivedApplyList）。</summary>
    /// <param name="seasonId">当前赛季编号。</param>
    /// <returns>广播完成的任务；单个会话失败只记录日志。</returns>
    private async Task BroadcastImperiumAllianceApplyListsAsync(int seasonId)
    {
        ImperiumPublicState.State snapshot;
        await imperiumGate.WaitAsync();
        try { snapshot = ImperiumStore().Read(); }
        finally { imperiumGate.Release(); }
        ClientSession[] recipients = accounts.Values
            .Where(candidate => !stopping && candidate.Ready && !candidate.Superseded && candidate.ActorId > 0)
            .ToArray();
        foreach (ClientSession recipient in recipients)
        {
            try
            {
                RoleInfo role = roles.Peek(recipient);
                if (!role.Game.OpenSystems.Contains(ImperiumBattlePassHelper.SystemId))
                    continue;
                (int _, int _, int campId) = ImperiumCampHelper.Read(role, config);
                ImperiumProtocol.ImperiumAllianceApplyListResponse response =
                    ImperiumAllianceHelper.BuildApplyList(snapshot, config, seasonId, campId);
                await SendAsync(recipient, ImperiumBattlePassHelper.SystemId,
                    ImperiumAllianceHelper.ApplyAllianceMessage, response.ToByteArray());
            }
            catch (Exception ex)
            {
                UIMessage.SendLogger($"皇图霸业联盟申请列表发送给角色 {recipient.ActorId} 失败：{ex.GetType().Name}。");
            }
        }
    }

    /// <summary>向全部在线且已开放 147 的会话广播 S147/6 联盟操作结果（客户端收到后自动请求 147/7 刷新视图）。</summary>
    /// <param name="result">结果/错误码（0 成功）。</param>
    /// <param name="targetCampId">本次操作关联阵营号。</param>
    /// <returns>广播完成的任务；单个会话失败只记录日志。</returns>
    private async Task BroadcastImperiumAllianceResultAsync(int result, int targetCampId)
    {
        byte[] payload = new ImperiumProtocol.ImperiumAllianceResultResponse
        {
            Result = result, TargetCampId = targetCampId, ZoneId = ImperiumCampHelper.ZoneId
        }.ToByteArray();
        ClientSession[] recipients = accounts.Values
            .Where(candidate => !stopping && candidate.Ready && !candidate.Superseded && candidate.ActorId > 0)
            .ToArray();
        foreach (ClientSession recipient in recipients)
        {
            bool enabled;
            try { enabled = roles.Peek(recipient).Game.OpenSystems.Contains(ImperiumBattlePassHelper.SystemId); }
            catch { continue; }
            if (!enabled)
                continue;
            try
            {
                await SendAsync(recipient, ImperiumBattlePassHelper.SystemId,
                    ImperiumAllianceHelper.AllianceResultMessage, payload);
            }
            catch (Exception ex)
            {
                UIMessage.SendLogger($"皇图霸业联盟结果发送给角色 {recipient.ActorId} 失败：{ex.GetType().Name}。");
            }
        }
    }

    /// <summary>
    /// 结盟成功后向全部在线且已开放 147 的会话重发 S147/1：刷新 allianceId（本阵营同盟码，客户端 postBaseInfo
    /// 同步 selfAllianceCode → getAllyCampId/isSameAllianceCamp）与 pos（宗主国王1/总指挥2、藩国藩王3/副指挥4）。
    /// </summary>
    /// <returns>广播完成的任务；单个会话失败只记录日志。</returns>
    private async Task BroadcastImperiumAllianceBaseInfosAsync()
    {
        ClientSession[] recipients = accounts.Values
            .Where(candidate => !stopping && candidate.Ready && !candidate.Superseded && candidate.ActorId > 0)
            .ToArray();
        foreach (ClientSession recipient in recipients)
        {
            try
            {
                RoleInfo role = roles.Peek(recipient);
                if (!role.Game.OpenSystems.Contains(ImperiumBattlePassHelper.SystemId))
                    continue;
                await SendImperiumBaseInfoAsync(recipient, role);
            }
            catch (Exception ex)
            {
                UIMessage.SendLogger($"皇图霸业联盟基础信息发送给角色 {recipient.ActorId} 失败：{ex.GetType().Name}。");
            }
        }
    }

    /// <summary>
    /// 响应 C147/1：下发配置赛季窗口、角色当前赛季真实兵力/今日与赛季派兵累计，以及服务端权威分配的
    /// 赛区 zoneId 与阵营 campId（赛季内 1..16，持久化于 ImperiumCamp）、真实职位 pos（国王/总指挥）；
    /// 赛季进行中标注 state=1、serverReady=true（协议服务就绪，可响应 147/17/27 地图与 147/2 派兵），
    /// 赛季外为 0/false 且 zoneId/campId/pos 返回 0；不伪造联盟与城池占领状态。
    /// 若当前角色有真实职位（国王/总指挥），随后推送 S147/28 posSync 任命公告（每会话同职位只推一次）。
    /// </summary>
    /// <param name="session">当前角色会话。</param><param name="request">客户端空基础信息请求。</param>
    /// <returns>S147/1 与职位公告发送任务。</returns>
    private async Task HandleImperiumBaseInfoAsync(ClientSession session,
        ImperiumProtocol.ImperiumBaseInfoRequest request)
    {
        // 皇图霸业兵力自然恢复与跨日超限清零：仅在到期时提交一次候选并持久化；
        // 随后的 S147/1 下发最新 troops/lastRecoverTime/dailyTroops（客户端 ImperialReinforceTroopsWin 倒计时同源）。
        RoleInfo current = roles.Get(session);
        if (ImperiumTroopsHelper.RecoveryDue(current, config))
            await CommitGameplayAsync(session, candidate => ImperiumTroopsHelper.Ensure(candidate, config),
                notify: false);
        RoleInfo role = roles.Get(session);
        int position = await SendImperiumBaseInfoAsync(session, role);
        await NotifyImperiumPositionAsync(session, position, role.Name);
        // C147/1 同步后下发本人视角 S147/3 申请列表（sent/received），客户端登录即可恢复待处理结盟申请与红点。
        (ImperiumPublicState.State state, int seasonId, int _) = await AdvanceImperiumSnapshotAsync();
        (int _, int _, int campId) = ImperiumCampHelper.Read(role, config);
        await SendAsync(session, ImperiumBattlePassHelper.SystemId, ImperiumAllianceHelper.ApplyAllianceMessage,
            ImperiumAllianceHelper.BuildApplyList(state, config, seasonId, campId).ToByteArray());
        // 赛季结束终占奖励结算后，当前角色按快照幂等投递系统邮件（UserMail S8/5 自动推送）。
        await DeliverImperiumFinalRewardAsync(session, state);
        // 赛季结束/切换后旧赛季神威战令未领奖励按 ImperiumBattlePassBaseConfig.mail=889 幂等补发系统邮件。
        await DeliverImperiumBattlePassUnclaimedAsync(session);
    }

    /// <summary>
    /// C147/1 之后投递终占奖励系统邮件：公共快照 FinalRewards 中当前角色尚未投递（MailStateInfo.DeliveryKeys 无键）的记录
    /// 在角色候选内通过 MailHelper.Add 幂等入邮箱并保存（提交通知自动下发 S8/5 新邮件）；失败仅记录日志不阻断 S147/1 响应。
    /// </summary>
    /// <param name="session">当前角色会话。</param><param name="state">推进后的公共状态快照。</param>
    /// <returns>投递任务。</returns>
    private async Task DeliverImperiumFinalRewardAsync(ClientSession session, ImperiumPublicState.State state)
    {
        RoleInfo role = roles.Get(session);
        if (!ImperiumFinalRewardHelper.HasUndelivered(role, state))
            return;
        try
        {
            string[] delivered = [];
            RoleInfo after = await CommitGameplayAsync(session, candidate =>
            {
                delivered = ImperiumFinalRewardHelper.Deliver(candidate, config, state);
            });
            foreach (string item in delivered)
            {
                if (item.StartsWith("personal|", StringComparison.Ordinal))
                    UIMessage.SendLogger($"皇图霸业皇城个人归属奖励邮件投递：角色{after.ActorId}（{after.Name}）{item}。");
                else if (item.StartsWith("ultimate|", StringComparison.Ordinal))
                    UIMessage.SendLogger($"皇图霸业天下共主奖励邮件投递：角色{after.ActorId}（{after.Name}）{item}。");
                else if (item.StartsWith("rank|", StringComparison.Ordinal))
                    UIMessage.SendLogger($"皇图霸业赛季排名奖励邮件投递：角色{after.ActorId}（{after.Name}）{item}。");
                else
                    UIMessage.SendLogger($"皇图霸业终占奖励邮件投递：角色{after.ActorId}（{after.Name}）{item}。");
            }
        }
        catch (Exception ex)
        {
            UIMessage.SendLogger(
                $"皇图霸业终占奖励邮件投递失败：角色{role.ActorId}，{ex.GetType().Name}：{ex.Message}。");
        }
    }

    /// <summary>
    /// 响应 C147/2 派兵攻城：先按权威角色只读校验（系统/城池/开放日/次数/阵营/兵力）并返回 S147/2，
    /// 通过后在独立候选内真实扣除兵力、累加今日/赛季派兵累计并写入个人派兵事实；
    /// 校验前先推进到达结算并读取公共状态快照，按 ImperiumMapHelper.CanAttack（与客户端 ImperialSys.canAttack 同源）
    /// 校验路线连通性（目标无主/己方/同盟直接允许；敌方城池须存在己方/同盟/无主连通源，同盟占领城共享路线连接），
    /// 未连通返回 errorCode=8 且不扣兵力；提交流程把派兵记录预留并发布到全服派兵公共实体，通知链自动发 S147/29、S147/1，
    /// 成功后回 S147/2 并广播 S147/25(nodeId) 让在线角色刷新城市 dispatchList；126 type=462 随 Refresh 重算。
    /// </summary>
    /// <param name="session">当前角色会话。</param><param name="request">城池节点编号与派兵次数（1 或 5）。</param>
    /// <returns>派兵校验、提交与结果回包任务。</returns>
    private async Task HandleImperiumDispatchAsync(ClientSession session,
        ImperiumProtocol.ImperiumDispatchRequest request)
    {
        // 先推进到达结算，确保路线连通性依据最新城市归属/联盟关系；再执行只读校验。
        (ImperiumPublicState.State publicState, _, _) = await AdvanceImperiumSnapshotAsync();
        int errorCode = ImperiumTroopsHelper.DispatchErrorCode(roles.Get(session), config,
            request.NodeId, request.DispatchTimes, publicState);
        if (errorCode != ImperiumTroopsHelper.DispatchErrorNone)
        {
            (int _, int _, int rejectedCampId) = ImperiumCampHelper.Read(roles.Get(session), config);
            UIMessage.SendLogger(
                $"皇图霸业派兵被拒绝：角色{session.ActorId}（campId={rejectedCampId}）目标城池 {request.NodeId} 派兵 {request.DispatchTimes} 次，" +
                $"errorCode={errorCode}（{ImperiumTroopsHelper.DispatchErrorMessage(errorCode)}）。");
            await SendImperiumDispatchResultAsync(session, false, errorCode);
            return;
        }
        try
        {
            int cost = checked(ImperiumTroopsHelper.CostPerDispatch(config) * request.DispatchTimes);
            RoleInfo before = roles.Get(session);
            RoleInfo after = await CommitGameplayAsync(session, candidate =>
                ImperiumTroopsHelper.Dispatch(candidate, config, request.NodeId, request.DispatchTimes, publicState));
            (_, _, int dailyTroops, int seasonTroops) = ImperiumTroopsHelper.ReadProgress(after, config);
            (int _, int _, int campId) = ImperiumCampHelper.Read(after, config);
            ImperiumPersonalDispatchInfo? record = after.Game.ImperiumTroops.Dispatches
                .LastOrDefault(value => value.OperationKey == after.Game.ImperiumTroops.LastDispatchOperation);
            int moralePct = record?.MoralePct ?? ImperiumMoraleHelper.BasePct;
            int attackValue = ImperiumMoraleHelper.ApplyMorale(cost, moralePct);
            UIMessage.SendLogger(
                $"皇图霸业派兵：角色{after.ActorId}（{ImperiumCampHelper.CampName(config, campId, after.Game.ImperiumCamp?.ZoneId ?? ImperiumCampHelper.ZoneId)}(campId={campId})）" +
                $" 向城池 {request.NodeId} 派兵 {request.DispatchTimes} 次，" +
                $"消耗兵力 {cost}，士气加成 {ImperiumMoraleHelper.DisplayPercent(moralePct)}%（{moralePct}/10000），预计攻城值 {attackValue}，" +
                $"剩余 {after.Game.ImperiumTroops.Troops}，今日累计 {dailyTroops}，赛季累计 {seasonTroops}，" +
                $"行军到达时间 {record?.EndTime ?? 0}（已写入全服派兵记录）。");
            await NotifyImperiumPositionChangeAsync(session, before, after);
            await SendImperiumDispatchResultAsync(session, true, ImperiumTroopsHelper.DispatchErrorNone);
            await BroadcastImperiumDispatchNoticeAsync(request.NodeId);
        }
        catch (GameplayException)
        {
            // 校验与提交之间状态可能被并发操作改变（如兵力被消耗），重新给出错误码而不是把事务异常抛给客户端。
            int code = ImperiumTroopsHelper.DispatchErrorCode(roles.Get(session), config,
                request.NodeId, request.DispatchTimes, publicState);
            await SendImperiumDispatchResultAsync(session, false,
                code != ImperiumTroopsHelper.DispatchErrorNone ? code : ImperiumTroopsHelper.DispatchErrorRejected);
        }
    }

    /// <summary>发送 S147/25 s2cImperiumDispatchNotice(nodeId) 给全部在线且已开放皇图霸业的会话（含派兵者）。</summary>
    /// <param name="nodeId">本次派兵目标城池节点编号。</param>
    /// <returns>广播完成的任务；单个接收方发送失败只记录日志，不改变已提交的派兵结果。</returns>
    private async Task BroadcastImperiumDispatchNoticeAsync(int nodeId)
    {
        byte[] payload = new ImperiumProtocol.ImperiumDispatchNotice { NodeId = nodeId }.ToByteArray();
        ClientSession[] recipients = accounts.Values
            .Where(candidate => !stopping && candidate.Ready && !candidate.Superseded && candidate.ActorId > 0)
            .ToArray();
        foreach (ClientSession recipient in recipients)
        {
            bool enabled;
            try { enabled = roles.Peek(recipient).Game.OpenSystems.Contains(ImperiumBattlePassHelper.SystemId); }
            catch { continue; }
            if (!enabled)
                continue;
            try
            {
                await SendAsync(recipient, ImperiumBattlePassHelper.SystemId,
                    ImperiumTroopsHelper.DispatchNoticeMessage, payload);
            }
            catch (Exception ex)
            {
                UIMessage.SendLogger($"皇图霸业派兵通知发送给角色 {recipient.ActorId} 失败：{ex.GetType().Name}。");
            }
        }
    }

    /// <summary>发送 S147/2 s2cImperiumDispatch(success,errorCode)。</summary>
    /// <param name="session">目标角色会话。</param><param name="success">是否派兵成功。</param>
    /// <param name="errorCode">DispatchError* 错误码，成功为 0。</param>
    /// <returns>S147/2 发送任务。</returns>
    private Task SendImperiumDispatchResultAsync(ClientSession session, bool success, int errorCode)
    {
        ImperiumProtocol.ImperiumDispatchResult response = new()
        {
            Success = success,
            ErrorCode = errorCode
        };
        return SendAsync(session, ImperiumBattlePassHelper.SystemId,
            ImperiumTroopsHelper.DispatchResultMessage, response.ToByteArray());
    }

    /// <summary>
    /// 构造并发送 S147/1：赛季窗口来自 ImperiumSeasonConfig，troops/dailyTroops/seasonTroops 来自 ImperiumTroopsHelper.ReadProgress，
    /// zoneId/campId 来自 ImperiumCampHelper.Read（赛季内持久化阵营，赛季外 0/0），
    /// pos 来自 ImperiumAppointHelper.PositionOf（全服真实角色快照计算的国王/总指挥职位，赛季外 0）。
    /// </summary>
    /// <param name="session">目标角色会话。</param>
    /// <param name="role">权威角色快照。</param>
    /// <returns>本次下发给客户端的真实职位（pos），供调用方决定是否推送 147/28 公告。</returns>
    private async Task<int> SendImperiumBaseInfoAsync(ClientSession session, RoleInfo role)
    {
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        (int seasonId, int troops, int dailyTroops, int seasonTroops) =
            ImperiumTroopsHelper.ReadProgress(role, config);
        (int _, int zoneId, int campId) = ImperiumCampHelper.Read(role, config);
        RoleInfo[] source = await ReadRankingRolesAsync().ConfigureAwait(false);
        (ImperiumPublicState.State allianceState, int activeSeasonId, int _) = await AdvanceImperiumSnapshotAsync();
        int position = ImperiumAppointHelper.PositionOf(source, config, role.ActorId,
            allianceState.Alliances, activeSeasonId);
        // 赛季进行中协议服务就绪：state=1（客户端 lastState==1 在线开启标记）且 serverReady=true，
        // 并下发真实 zoneId/campId/pos（含联盟藩王3/副指挥4）、allianceId=本阵营联盟码（未结盟0），
        // 使入口图标 checkShowIcon、页签红点 hasUnclaimedTabReward、主界面阵营名、派兵 canAttack 前置、
        // 联盟视图 getAllyCampId 与官职权限原生可达；赛季外 zoneId/campId/pos/allianceId 为 0。
        bool ready = season is not null;
        ImperiumProtocol.ImperiumBaseInfoResponse response = new()
        {
            SeasonId = season?.SeasonId ?? seasonId,
            State = ready ? 1 : 0,
            SeasonStartTime = checked((int)(season?.StartUnix ?? 0)),
            SeasonEndTime = checked((int)(season?.EndUnix ?? 0)),
            ZoneId = zoneId,
            CampId = campId,
            BattleReady = false,
            Troops = troops,
            LastRecoverTime = ImperiumTroopsHelper.ReadRecoverTime(role, config),
            Experience = ImperiumTakeRewardHelper.SeasonExperience(role, config),
            ExpRewardFlag = ImperiumTakeRewardHelper.ExpRewardFlag(role, config),
            DailyTroops = dailyTroops,
            SeasonTroops = seasonTroops,
            AllianceId = ready ? ImperiumAllianceHelper.AllianceCodeOf(allianceState, activeSeasonId, campId) : 0,
            Pos = ready ? position : ImperiumAppointHelper.PositionNormal,
            LastMapReqTime = 0,
            ServerReady = ready,
            TabRewardFlag = ImperiumTabRewardHelper.Read(role)
        };
        await SendAsync(session, ImperiumBattlePassHelper.SystemId,
            ImperiumBattlePassHelper.BaseInfoResponseMessage, response.ToByteArray());
        return response.Pos;
    }

    /// <summary>
    /// 147/8 任命守将：严格校验赛季/职位/城池归属/目标后，在公共门内把守将记录持久化到
    /// ImperiumPublicInfo.Defenders，并广播 S147/25(nodeId) 让在线客户端刷新城市快照；
    /// 无独立下行结果包，失败仅记录日志不改状态。
    /// </summary>
    /// <param name="session">请求角色会话。</param><param name="request">nodeId 与 targetAid。</param>
    /// <returns>任命与广播任务。</returns>
    private async Task HandleImperiumAssignDefenderAsync(ClientSession session,
        ImperiumProtocol.ImperiumAssignDefenderRequest request)
    {
        RoleInfo requester = roles.Get(session);
        (ImperiumPublicState.State _, int seasonId, int _) = await AdvanceImperiumSnapshotAsync();
        RoleInfo[] source = await ReadRankingRolesAsync().ConfigureAwait(false);
        int errorCode;
        long targetActorId = 0;
        await imperiumGate.WaitAsync();
        try
        {
            ImperiumPublicState store = ImperiumStore();
            ImperiumPublicState.State state = store.Read();
            errorCode = ImperiumAppointHelper.AssignErrorCode(requester, source, config, state.Defenders,
                state.Cities, request.NodeId, request.TargetAid, out targetActorId, state.Alliances, seasonId);
            if (errorCode == ImperiumAppointHelper.ErrorNone)
            {
                int nowUnix = checked((int)ImperiumBattlePassHelper.Now().ToUnixTimeSeconds());
                ImperiumPublicState.DefenderRecord record = ImperiumAppointHelper.BuildAssignRecord(
                    source, config, request.NodeId, targetActorId, nowUnix);
                state.Defenders.RemoveAll(value => value.SeasonId != record.SeasonId);
                state.Defenders.Add(record);
                // 147/16 任命守将日志（type=3）：params=[操作者名,被任命者名,城池名]，与守将记录同次公共保存。
                ImperiumZoneLogHelper.RecordAssign(state, config, record.SeasonId, nowUnix, request.NodeId,
                    requester.Name, record.Name);
                store.Save(state);
            }
        }
        finally { imperiumGate.Release(); }
        if (errorCode != ImperiumAppointHelper.ErrorNone)
        {
            UIMessage.SendLogger(
                $"皇图霸业守将任命被拒绝：角色{requester.ActorId} 目标城池 {request.NodeId} 候选人 {request.TargetAid:R}，" +
                $"errorCode={errorCode}（{ImperiumAppointHelper.ErrorMessage(errorCode)}）。");
            return;
        }
        string targetName = source.FirstOrDefault(role => role is not null && role.ActorId == targetActorId)?.Name?.Trim() ?? "";
        UIMessage.SendLogger(
            $"皇图霸业守将任命：角色{requester.ActorId} 任命角色{targetActorId}（{targetName}）为城池 {request.NodeId} 守将。");
        await BroadcastImperiumDispatchNoticeAsync(request.NodeId);
    }

    /// <summary>
    /// 147/9 罢免守将：校验国王/总指挥权限与己方占领城池后移除该城当前赛季守将记录，
    /// 守将回退为 ImperiumMapConfig 初始守将，并广播 S147/25(nodeId) 刷新城市快照。
    /// </summary>
    /// <param name="session">请求角色会话。</param><param name="request">nodeId。</param>
    /// <returns>罢免与广播任务。</returns>
    private async Task HandleImperiumDismissDefenderAsync(ClientSession session,
        ImperiumProtocol.ImperiumDismissDefenderRequest request)
    {
        RoleInfo requester = roles.Get(session);
        (ImperiumPublicState.State _, int seasonId, int _) = await AdvanceImperiumSnapshotAsync();
        RoleInfo[] source = await ReadRankingRolesAsync().ConfigureAwait(false);
        int errorCode;
        string removedName = "";
        await imperiumGate.WaitAsync();
        try
        {
            ImperiumPublicState store = ImperiumStore();
            ImperiumPublicState.State state = store.Read();
            errorCode = ImperiumAppointHelper.DismissErrorCode(requester, source, config, state.Defenders,
                state.Cities, request.NodeId, state.Alliances, seasonId);
            if (errorCode == ImperiumAppointHelper.ErrorNone)
            {
                ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
                int currentSeason = season?.SeasonId ?? 0;
                removedName = state.Defenders.FirstOrDefault(value =>
                    value.SeasonId == currentSeason && value.NodeId == request.NodeId)?.Name ?? "";
                state.Defenders.RemoveAll(value => value.SeasonId == currentSeason && value.NodeId == request.NodeId);
                // 147/16 罢免守将日志（type=2）：params=[操作者名,被罢免者名,城池名]，与守将移除同次公共保存。
                int dismissUnix = checked((int)ImperiumBattlePassHelper.Now().ToUnixTimeSeconds());
                ImperiumZoneLogHelper.RecordDismiss(state, config, currentSeason, dismissUnix, request.NodeId,
                    requester.Name, removedName);
                store.Save(state);
            }
        }
        finally { imperiumGate.Release(); }
        if (errorCode != ImperiumAppointHelper.ErrorNone)
        {
            UIMessage.SendLogger(
                $"皇图霸业守将罢免被拒绝：角色{requester.ActorId} 目标城池 {request.NodeId}，" +
                $"errorCode={errorCode}（{ImperiumAppointHelper.ErrorMessage(errorCode)}）。");
            return;
        }
        UIMessage.SendLogger(
            $"皇图霸业守将罢免：角色{requester.ActorId} 罢免城池 {request.NodeId} 守将（{removedName}），已恢复初始守将。");
        await BroadcastImperiumDispatchNoticeAsync(request.NodeId);
    }

    /// <summary>
    /// 向目标会话推送 S147/28 s2cImperiumPosSync(pos,name)：同会话已推送同一职位时不重复推送；
    /// 新会话（ConditionalWeakTable 无记录）首次遇到真实职位时推送当前职位公告，之后仅在职位变化时再推。
    /// </summary>
    /// <param name="session">接收公告的角色会话。</param>
    /// <param name="pos">当前真实职位（0 表示普通成员不推送）。</param>
    /// <param name="name">角色名（客户端 ImperialAppointNoticeWin.open(pos,name) 展示）。</param>
    /// <returns>推送任务。</returns>
    private async Task NotifyImperiumPositionAsync(ClientSession session, int pos, string name)
    {
        if (pos <= ImperiumAppointHelper.PositionNormal)
            return;
        StrongBox<int> box = imperiumPosNotices.GetValue(session, _ => new StrongBox<int>(0));
        if (box.Value == pos)
            return;
        box.Value = pos;
        string safeName = string.IsNullOrWhiteSpace(name) ? "角色" + session.ActorId : name.Trim();
        ImperiumProtocol.ImperiumPosSync notice = ImperiumAppointHelper.BuildPosSync(pos, safeName);
        try
        {
            await SendAsync(session, ImperiumBattlePassHelper.SystemId,
                ImperiumAppointHelper.PosSyncMessage, notice.ToByteArray());
            UIMessage.SendLogger(
                $"皇图霸业职位公告：角色{session.ActorId}（{safeName}）被任命为{ImperiumAppointHelper.PositionName(pos)}（pos={pos}）。");
        }
        catch (Exception ex)
        {
            box.Value = 0;
            UIMessage.SendLogger($"皇图霸业职位公告发送给角色 {session.ActorId} 失败：{ex.GetType().Name}。");
        }
    }

    /// <summary>
    /// 派兵提交成功后比较本人职位：使用当前全服角色快照与“仅该角色替换为派兵前权威快照”的临时快照
    /// 分别计算 pos，若职位变化且新职位为国王/总指挥则推送 S147/28 公告（派兵只增加本人派兵累计）。
    /// </summary>
    /// <param name="session">派兵角色会话。</param><param name="before">派兵前权威角色。</param>
    /// <param name="after">派兵提交后的权威角色。</param>
    /// <returns>职位变化公告任务。</returns>
    private async Task NotifyImperiumPositionChangeAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        try
        {
            RoleInfo[] source = await ReadRankingRolesAsync().ConfigureAwait(false);
            (ImperiumPublicState.State allianceState, int activeSeasonId, int _) = await AdvanceImperiumSnapshotAsync();
            RoleInfo[] previous = source
                .Select(role => role.ActorId == after.ActorId ? before : role)
                .ToArray();
            int oldPos = ImperiumAppointHelper.PositionOf(previous, config, after.ActorId,
                allianceState.Alliances, activeSeasonId);
            int newPos = ImperiumAppointHelper.PositionOf(source, config, after.ActorId,
                allianceState.Alliances, activeSeasonId);
            if (newPos > ImperiumAppointHelper.PositionNormal && newPos != oldPos)
                await NotifyImperiumPositionAsync(session, newPos, after.Name);
        }
        catch (Exception ex)
        {
            UIMessage.SendLogger($"皇图霸业派兵职位变化计算失败：角色{after.ActorId}，{ex.GetType().Name}。");
        }
    }

    /// <summary>
    /// 响应 C147/30 页签奖励领取：先按权威角色只读校验（147 开放/赛季/页签配置/是否已领）并回 S147/30，
    /// 通过后在独立候选内按 ImperiumTabConfig.rewards 真实发奖并写入 ImperiumTabRewardFlag，
    /// 提交成功后回 S147/30(success=true,errorCode=0,tabId,tabRewardFlag) 并重发 S147/1 同步 field18 tabRewardFlag；
    /// 失败不发放任何奖励、不改变位图。
    /// </summary>
    /// <param name="session">当前角色会话。</param>
    /// <param name="request">页签编号请求。</param>
    /// <returns>页签奖励校验、提交与结果回包任务。</returns>
    private async Task HandleImperiumTabRewardAsync(ClientSession session,
        ImperiumProtocol.ImperiumGetTabRewardRequest request)
    {
        int errorCode = ImperiumTabRewardHelper.ErrorCode(roles.Get(session), config, request.TabId);
        if (errorCode != ImperiumTabRewardHelper.ErrorNone)
        {
            await SendImperiumTabRewardResultAsync(session, false, errorCode, request.TabId,
                ImperiumTabRewardHelper.Read(roles.Get(session)));
            return;
        }
        try
        {
            RoleInfo after = await CommitGameplayAsync(session, candidate =>
                ImperiumTabRewardHelper.Claim(candidate, config, request.TabId));
            int flag = ImperiumTabRewardHelper.Read(after);
            UIMessage.SendLogger(
                $"皇图霸业页签奖励：角色{after.ActorId} 领取页签 {request.TabId} 奖励，tabRewardFlag={flag}。");
            await SendImperiumTabRewardResultAsync(session, true, ImperiumTabRewardHelper.ErrorNone,
                request.TabId, flag);
            await SendImperiumBaseInfoAsync(session, after);
        }
        catch (GameplayException)
        {
            // 校验与提交之间状态可能被并发操作改变（如并发重复领取），重新给出错误码而不是把异常抛给客户端。
            int code = ImperiumTabRewardHelper.ErrorCode(roles.Get(session), config, request.TabId);
            await SendImperiumTabRewardResultAsync(session, false,
                code != ImperiumTabRewardHelper.ErrorNone ? code : ImperiumTabRewardHelper.ErrorRejected,
                request.TabId, ImperiumTabRewardHelper.Read(roles.Get(session)));
        }
    }

    /// <summary>
    /// 响应 C147/18 悬赏经验奖励领取：先按权威角色只读校验（147 开放/赛季/档位配置/累计经验/是否已领）
    /// 并回 S147/18，通过后在独立候选内按 ImperiumTakeRewardsConfig.rewards 真实发奖并写入赛季位图
    /// ExpRewardFlag，提交成功后回 S147/18(success=true,errorCode=0) 并重发 S147/1 同步 experience/expRewardFlag；
    /// 失败不发放任何奖励、不改变位图。
    /// </summary>
    /// <param name="session">当前角色会话。</param>
    /// <param name="request">悬赏经验奖励编号请求（rankId=ImperiumTakeRewardsConfig.id）。</param>
    /// <returns>领取校验、提交与结果回包任务。</returns>
    private async Task HandleImperiumGetExpRewardAsync(ClientSession session,
        ImperiumProtocol.ImperiumGetExpRewardRequest request)
    {
        int errorCode = ImperiumTakeRewardHelper.ErrorCode(roles.Get(session), config, request.RankId);
        if (errorCode != ImperiumTakeRewardHelper.ErrorNone)
        {
            await SendImperiumGetExpRewardResultAsync(session, false, errorCode);
            return;
        }
        try
        {
            RoleInfo after = await CommitGameplayAsync(session, candidate =>
                ImperiumTakeRewardHelper.Claim(candidate, config, request.RankId));
            int experience = ImperiumTakeRewardHelper.SeasonExperience(after, config);
            int flag = ImperiumTakeRewardHelper.ExpRewardFlag(after, config);
            UIMessage.SendLogger(
                $"皇图霸业悬赏经验奖励：角色{after.ActorId} 领取第 {request.RankId} 档奖励，" +
                $"累计经验={experience}，expRewardFlag={flag}。");
            await SendImperiumGetExpRewardResultAsync(session, true, ImperiumTakeRewardHelper.ErrorNone);
            await SendImperiumBaseInfoAsync(session, after);
        }
        catch (GameplayException)
        {
            // 校验与提交之间状态可能被并发操作改变（如重复领取/经验变动），重新给出错误码而不是抛给客户端。
            int code = ImperiumTakeRewardHelper.ErrorCode(roles.Get(session), config, request.RankId);
            await SendImperiumGetExpRewardResultAsync(session, false,
                code != ImperiumTakeRewardHelper.ErrorNone ? code : ImperiumTakeRewardHelper.ErrorRejected);
        }
    }

    /// <summary>发送 S147/18 s2cImperiumGetExpReward(success,errorCode)。</summary>
    /// <param name="session">目标角色会话。</param>
    /// <param name="success">是否领取成功。</param>
    /// <param name="errorCode">Error* 错误码，成功为 0。</param>
    /// <returns>S147/18 发送任务。</returns>
    private Task SendImperiumGetExpRewardResultAsync(ClientSession session, bool success, int errorCode)
    {
        ImperiumProtocol.ImperiumGetExpRewardResponse response = new()
        {
            Success = success,
            ErrorCode = errorCode
        };
        return SendAsync(session, ImperiumBattlePassHelper.SystemId,
            ImperiumTakeRewardHelper.GetExpRewardMessage, response.ToByteArray());
    }

    /// <summary>发送 S147/30 s2cImperiumGetTabReward(success,errorCode,tabId,tabRewardFlag)。</summary>
    /// <param name="session">目标角色会话。</param><param name="success">是否领取成功。</param>
    /// <param name="errorCode">Error* 错误码，成功为 0。</param>
    /// <param name="tabId">本次请求页签编号。</param><param name="tabRewardFlag">当前角色页签奖励位图。</param>
    /// <returns>S147/30 发送任务。</returns>
    private Task SendImperiumTabRewardResultAsync(ClientSession session, bool success, int errorCode,
        int tabId, int tabRewardFlag)
    {
        ImperiumProtocol.ImperiumGetTabRewardResponse response = new()
        {
            Success = success,
            ErrorCode = errorCode,
            TabId = tabId,
            TabRewardFlag = tabRewardFlag
        };
        return SendAsync(session, ImperiumBattlePassHelper.SystemId,
            ImperiumTabRewardHelper.TabRewardMessage, response.ToByteArray());
    }

    /// <summary>保存 C9/87 领取请求并回发完整 S9/86 状态与领取位图。</summary>
    /// <param name="session">当前角色会话。</param><param name="request">轮次与协议等级列表。</param>
    /// <returns>领取提交与状态同步完成的任务。</returns>
    private async Task HandleImperiumBattlePassClaimAsync(ClientSession session,
        ImperiumBattlePassProtocol.ImperiumBattlePassRewardRequest request)
    {
        // 先在独立候选保存旧赛季未领战令奖励补发邮件，避免随后的赛季内领取校验失败回滚该补发。
        await DeliverImperiumBattlePassUnclaimedAsync(session);
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
            ImperiumBattlePassHelper.Claim(candidate, config, request.Round, request.LvList));
        await SendImperiumBattlePassStateAsync(session, role);
    }

    /// <summary>
    /// 神威战令未领奖励补发（ImperiumBattlePassBaseConfig.mail=889）：赛季结束或切换后旧赛季战令
    /// 已解锁未领取的免费奖励与已购高级奖励在独立角色候选内经 MailHelper.Add 幂等投递系统邮件，
    /// 提交后输出投递日志；失败仅记录日志，不阻断 C147/1 / C9/87 响应。
    /// </summary>
    /// <param name="session">当前角色会话。</param>
    /// <returns>投递任务。</returns>
    private async Task DeliverImperiumBattlePassUnclaimedAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        if (ImperiumBattlePassHelper.PreviewUnclaimed(role, config, role.Game.ImperiumBattlePass) is null)
        {
            // Ensure 兜底入口（登录刷新候选等）可能已先行投递并持久化；C147/1/C9/87 首次见到该键时输出幂等确认日志。
            string existingKey = role.Game.Mail is null
                ? ""
                : role.Game.Mail.DeliveryKeys.FirstOrDefault(key =>
                    key.StartsWith(ImperiumBattlePassHelper.UnclaimedMailDeliveryPrefix, StringComparison.Ordinal) &&
                    key.EndsWith(":" + role.ActorId, StringComparison.Ordinal)) ?? "";
            if (existingKey.Length == 0)
                return;
            HashSet<string> logged = imperiumBPUnclaimedLogged.GetOrCreateValue(session);
            if (!logged.Add(existingKey))
                return;
            UIMessage.SendLogger(
                $"皇图霸业神威战令未领奖励补发邮件已投递：角色{role.ActorId}（{role.Name}）mail={ImperiumBattlePassHelper.UnclaimedMailId(config)}|key={existingKey}（前序入口持久化，C147/1/C9/87 幂等确认）。");
            return;
        }
        try
        {
            ImperiumBattlePassHelper.UnclaimedMailSummary? delivered = null;
            RoleInfo after = await CommitGameplayAsync(session, candidate =>
            {
                delivered = ImperiumBattlePassHelper.DeliverUnclaimed(candidate, config,
                    candidate.Game.ImperiumBattlePass);
            });
            if (delivered is { } summary)
            {
                string rewards = string.Join(";", summary.Rewards.Select(reward =>
                    $"{reward.Type},{reward.Id},{reward.Count}"));
                UIMessage.SendLogger(
                    $"皇图霸业神威战令未领奖励补发邮件投递：角色{after.ActorId}（{after.Name}）season={summary.SeasonId}|mail={summary.MailId}|level={summary.Level}/{summary.MaxLevel}|advanced={summary.Advanced}|levels={string.Join(",", summary.Levels)}|rewards={rewards}。");
            }
        }
        catch (Exception ex)
        {
            UIMessage.SendLogger(
                $"皇图霸业神威战令未领奖励补发邮件投递失败：角色{role.ActorId}，{ex.GetType().Name}：{ex.Message}。");
        }
    }

    /// <summary>仅在皇图霸业系统开放且当前有赛季时发送 S9/86 完整状态。</summary>
    /// <param name="session">目标角色会话。</param><param name="role">权威角色快照。</param>
    /// <returns>S9/86 发送任务；未开放或赛季外不发送。</returns>
    private Task SendImperiumBattlePassStateAsync(ClientSession session, RoleInfo role)
    {
        if (!role.Game.OpenSystems.Contains(ImperiumBattlePassHelper.SystemId))
            return Task.CompletedTask;
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null)
            return Task.CompletedTask;
        // 发包只投影状态，不在保存流程外修改缓存中的权威角色。
        ImperiumBattlePassStateInfo state = ImperiumBattlePassHelper.Ensure(role.Clone(), config);
        if (state.SeasonId != season.Value.SeasonId)
            return Task.CompletedTask;
        ImperiumBattlePassProtocol.ImperiumBattlePassInfoResponse response = new()
        {
            Round = state.Round,
            Level = state.Level,
            Exp = state.Experience,
            Advanced = state.Advanced
        };
        foreach (IGrouping<int, int> group in state.FreeClaimed.Order()
                     .GroupBy(level => (level - 1) / 32 + 1))
        {
            long mask = group.Aggregate(0L, (bits, level) => bits | (1L << ((level - 1) % 32)));
            response.FreeMark.Add(new ImperiumBattlePassProtocol.KeyValueIntDouble
                { Key = group.Key, Value = mask });
        }
        foreach (IGrouping<int, int> group in state.AdvancedClaimed.Order()
                     .GroupBy(level => (level - 1) / 32 + 1))
        {
            long mask = group.Aggregate(0L, (bits, level) => bits | (1L << ((level - 1) % 32)));
            response.AdvancedMark.Add(new ImperiumBattlePassProtocol.KeyValueIntDouble
                { Key = group.Key, Value = mask });
        }
        return SendAsync(session, ImperiumBattlePassHelper.TaskSystem,
            ImperiumBattlePassHelper.StatusMessage, response.ToByteArray());
    }

    /// <summary>角色提交后仅在战令状态或系统开放状态变化时重新发送 S9/86。</summary>
    /// <param name="session">当前角色会话。</param><param name="before">保存前角色快照。</param>
    /// <param name="after">保存后角色快照。</param><returns>必要的 S9/86 同步任务。</returns>
    private async Task SendImperiumBattlePassChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        ImperiumBattlePassStateInfo old = before.Game.ImperiumBattlePass;
        ImperiumBattlePassStateInfo current = after.Game.ImperiumBattlePass;
        bool changed = old.SeasonId != current.SeasonId || old.Round != current.Round ||
            old.Level != current.Level || old.Experience != current.Experience ||
            old.Advanced != current.Advanced ||
            !old.FreeClaimed.SetEquals(current.FreeClaimed) ||
            !old.AdvancedClaimed.SetEquals(current.AdvancedClaimed) ||
            before.Game.OpenSystems.Contains(ImperiumBattlePassHelper.SystemId) !=
            after.Game.OpenSystems.Contains(ImperiumBattlePassHelper.SystemId);
        if (changed)
            await SendImperiumBattlePassStateAsync(session, after);
    }

    /// <summary>
    /// 皇图霸业兵力/阵营变化同步：同赛季可用兵力变化发送 S147/29(delta,troops)；
    /// 今日/赛季派兵累计变化或日期戳跨日清零时重发 S147/1；赛季切换或阵营分配变化时重发 S147/1 同步赛季、阵营与兵力。
    /// </summary>
    /// <param name="session">当前角色会话。</param>
    /// <param name="before">提交前角色快照。</param>
    /// <param name="after">提交后角色快照。</param>
    /// <returns>兵力同步完成的任务。</returns>
    private async Task SendImperiumTroopsChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        (int oldSeason, int oldTroops, int oldDaily, int oldSeasonTroops, int oldStamp, int oldRecover) =
            ImperiumTroopsHelper.ReadStored(before);
        (int newSeason, int newTroops, int newDaily, int newSeasonTroops, int newStamp, int newRecover) =
            ImperiumTroopsHelper.ReadStored(after);
        (int oldCampSeason, int oldZone, int oldCamp) = ImperiumCampHelper.ReadStored(before);
        (int newCampSeason, int newZone, int newCamp) = ImperiumCampHelper.ReadStored(after);
        bool campChanged = oldCampSeason != newCampSeason || oldZone != newZone || oldCamp != newCamp;
        bool rewardProgressChanged =
            ImperiumTakeRewardHelper.SeasonExperience(before, config) !=
            ImperiumTakeRewardHelper.SeasonExperience(after, config) ||
            ImperiumTakeRewardHelper.ExpRewardFlag(before, config) !=
            ImperiumTakeRewardHelper.ExpRewardFlag(after, config);
        if (oldSeason != newSeason || campChanged)
        {
            if (after.Game.OpenSystems.Contains(ImperiumBattlePassHelper.SystemId))
                await SendImperiumBaseInfoAsync(session, after);
            return;
        }
        if (!after.Game.OpenSystems.Contains(ImperiumBattlePassHelper.SystemId))
            return;
        if (oldTroops != newTroops)
        {
            using MemoryStream stream = new();
            using (CodedOutputStream output = new(stream))
            {
                // s2cImperiumTroopsChange：field1 int32 delta，field2 int32 troops。
                output.WriteTag(1, WireFormat.WireType.Varint);
                output.WriteInt32(newTroops - oldTroops);
                output.WriteTag(2, WireFormat.WireType.Varint);
                output.WriteInt32(newTroops);
            }
            await SendAsync(session, ImperiumBattlePassHelper.SystemId,
                ImperiumTroopsHelper.TroopsChangeMessage, stream.ToArray());
        }
        if (oldDaily != newDaily || oldSeasonTroops != newSeasonTroops || oldStamp != newStamp ||
            oldRecover != newRecover || rewardProgressChanged)
            await SendImperiumBaseInfoAsync(session, after);
    }
}
