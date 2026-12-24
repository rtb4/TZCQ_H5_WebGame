using Google.Protobuf;
using WebGame.Server.CrossTowerProtocol;

namespace WebGame.Server;

/// <summary>
/// 735 荡妖除魔（PackageID.CrossTower=94）协议入口：C94/1 玩家信息、C94/2 跨服区服排行（r200 本地单服本服榜项）、
/// C94/5 报名、C94/7 屠魔宝箱开箱→S94/8 宝箱奖励、C94/3 本服伤害排行 1..6 名奖励/未上榜参与奖（r199）、
/// C94/4 区服排行奖励领取（r200 CrossPushTowerLayerRankConfig[1] 全服玩家可领）、C94/10 天眷之人掷点领奖、
/// 活动结束 S94/9 推送与跨日重置、36900 镇魔塔 BOSS 击杀 S94/6→层数推进、C1/4 退出清理。
/// 对齐主包 483450 CrossTowerCC、688122 CrossTowerNextLevelWin、233014 CrossTowerEnterPanel、
/// 68985 CrossTowerCloseTipWin、289566 CrossTowerAllServerRankPanel、662322 CrossTowerAllServerRankItem、
/// 867642 CrossTowerRedPoint 与 460501 CrossTowerTreasureBoxPanel。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>注册 C94/1、2、3、4、5、7、10（C94/2 跨服区服排行；C94/3 本服伤害排行/参与奖；C94/4 区服排行奖励领取 r200）。</summary>
    private void RegisterCrossTowerHandlers()
    {
        RegisterEmpty(CrossTowerHelper.PackageId, 1, QueryCrossTowerRoleInfoAsync);
        RegisterEmpty(CrossTowerHelper.PackageId, 2, QueryCrossTowerServerRankAsync);
        RegisterEmpty(CrossTowerHelper.PackageId, 3, ClaimCrossTowerRankRewardAsync);
        RegisterEmpty(CrossTowerHelper.PackageId, 4, ClaimCrossTowerServerRankRewardAsync);
        RegisterEmpty(CrossTowerHelper.PackageId, 5, SignUpCrossTowerAsync);
        RegisterProtobuf(CrossTowerHelper.PackageId, 7, c2sPushTowerOpenBox.Parser, OpenCrossTowerBoxAsync,
            rejectUnknownFields: true);
        RegisterEmpty(CrossTowerHelper.PackageId, 10, ClaimCrossTowerRollRewardAsync);
    }

    /// <summary>
    /// 响应 C94/1：跨日首次查询提交清理上一场状态；活动结束已报名未写结算则补写 ended=1；
    /// 随后返回真实层/报名/领奖可领状态，不伪造排行数据。
    /// </summary>
    private async Task QueryCrossTowerRoleInfoAsync(ClientSession session)
    {
        RoleInfo role = roles.Peek(session);
        if (CrossTowerHelper.NeedsDayOrSettlement(role, config))
            role = await CommitGameplayAsync(session, candidate =>
            {
                CrossTowerHelper.EnsureDay(candidate);
                CrossTowerHelper.Settle(candidate, config);
            });
        await SendCrossTowerRoleInfoAsync(session, role);
    }

    /// <summary>
    /// 响应 C94/2（r200）：读取本服角色快照，按当前 UTC+8 业务日已报名(sign=1)非 late 角色的最高层数生成
    /// 本服跨服区服排行项（rank=1、legendaryUid/legendaryName=同层伤害高者/aid 小者），发送 S94/2 serverRank；
    /// 本服当日无人报名时返回空列表（不伪造其他区服）。
    /// </summary>
    private async Task QueryCrossTowerServerRankAsync(ClientSession session)
    {
        RoleInfo[] roster = await ReadRankingRolesAsync();
        int today = CrossTowerHelper.CurrentDayInt();
        PushTowerSrvRankingResponse packet = CrossTowerHelper.ServerRanking(
            config, roster, settings.ServerId, settings.ServerName, today);
        await SendAsync(session, CrossTowerHelper.PackageId, 2, packet.ToByteArray());
    }

    /// <summary>响应 C94/5：跨日清理/等级/转生校验并持久化报名标记（活动结束后报名记 late=1 参与下一场），成功后重发 S94/1。</summary>
    private async Task SignUpCrossTowerAsync(ClientSession session)
    {
        RoleInfo before = roles.Get(session);
        RoleInfo after = await CommitGameplayAsync(session, role => CrossTowerHelper.SignUp(role, config));
        bool newDay = before.Game.Counters.GetValueOrDefault(CrossTowerHelper.DayKey) !=
            after.Game.Counters.GetValueOrDefault(CrossTowerHelper.DayKey);
        if ((CrossTowerHelper.SignFlag(before) == 0 || newDay) && CrossTowerHelper.SignFlag(after) == 1)
            UIMessage.SendLogger($"荡妖除魔报名成功：角色{session.ActorId} 第{CrossTowerHelper.Layer(after, config)}层 signFlag=1 late={CrossTowerHelper.IsLateSign(after)}（r193 C94/5，对齐 r190 流程）");
        await SendCrossTowerRoleInfoAsync(session, after);
    }

    /// <summary>
    /// C94/3 本服伤害排行领奖（r199）：读取本服角色快照并按当前伤害累计事务内计算 1..6 名奖励或未上榜参与奖；
    /// 事务成功后重发 S94/1（rankReward=1）并写 r199 日志；重复/未结束/未报名/结束后报名拒绝且无副作用。
    /// </summary>
    private async Task ClaimCrossTowerRankRewardAsync(ClientSession session)
    {
        RoleInfo[] roster = await ReadRankingRolesAsync();
        List<RewardInfo> applied = [];
        CrossTowerHelper.RankClaimResult? result = null;
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            List<RoleInfo> merged = roster.Where(item => item.ActorId != candidate.ActorId).ToList();
            merged.Add(candidate);
            applied.Clear();
            result = CrossTowerHelper.ClaimRankReward(candidate, config, merged, applied);
        });
        await SendCrossTowerRoleInfoAsync(session, after);
        string detail = string.Join("、", applied.Select(value => $"{value.Type}:{value.Id}x{value.Count}"));
        string rankText = result is { Rank: > 0 } ? $"第{result.Rank}名" : "未上榜参与奖";
        UIMessage.SendLogger(
            $"荡妖除魔本服排行领奖：角色{after.ActorId} {rankText} 伤害{result?.Damage ?? 0} 奖励{applied.Count}项 {detail}（r199 C94/3）");
    }

    /// <summary>
    /// C94/4 区服排行奖励领取（r200）：读取本服角色快照，事务内按当前业务日本服区服排行项名次
    /// （本地单服 rank=1）发放 CrossPushTowerLayerRankConfig[rank].rewards（270294×1 + 货币62×200 + 33×188888），
    /// 全服玩家含未报名每角色一次；提交成功后重发 S94/1（layerRankReward=1）并写 r200 日志；
    /// 未结束/系统未开放/本服无人上榜/重复领取拒绝且无副作用。
    /// </summary>
    private async Task ClaimCrossTowerServerRankRewardAsync(ClientSession session)
    {
        RoleInfo[] roster = await ReadRankingRolesAsync();
        List<RewardInfo> applied = [];
        CrossTowerHelper.ServerRankClaimResult? result = null;
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            List<RoleInfo> merged = roster.Where(item => item.ActorId != candidate.ActorId).ToList();
            merged.Add(candidate);
            applied.Clear();
            result = CrossTowerHelper.ClaimServerRankReward(candidate, config, merged, settings.ServerId,
                settings.ServerName, applied);
        });
        await SendCrossTowerRoleInfoAsync(session, after);
        string detail = string.Join("、", applied.Select(value => $"{value.Type}:{value.Id}x{value.Count}"));
        UIMessage.SendLogger(
            $"荡妖除魔区服排行领奖：角色{after.ActorId} 第{result?.Rank ?? 0}名 区服最高{result?.Layer ?? 0}层 奖励{applied.Count}项 {detail}（r200 C94/4）");
    }

    /// <summary>C94/10 天眷之人掷点领奖（r198）：读取本服已报名角色快照，事务内校验并发放最高/最低点奖励，
    /// 成功后重发 S94/1（isGet=1）并写 r198 日志；重复/非天眷/未结束/未报名/late 拒绝且无副作用。</summary>
    private async Task ClaimCrossTowerRollRewardAsync(ClientSession session)
    {
        RoleInfo[] roster = await ReadRankingRolesAsync();
        List<RewardInfo> applied = [];
        CrossTowerHelper.RollClaimResult? result = null;
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            List<RoleInfo> merged = roster.Where(item => item.ActorId != candidate.ActorId).ToList();
            merged.Add(candidate);
            result = CrossTowerHelper.ClaimRollReward(candidate, config, merged, applied);
        });
        await SendCrossTowerRoleInfoAsync(session, after);
        string detail = string.Join("、", applied.Select(value => $"{value.Type}:{value.Id}x{value.Count}"));
        string which = result is null ? "" : string.Join("+", new[]
        {
            result.HighClaimedNow ? "最高点" : "", result.LowClaimedNow ? "最低点" : ""
        }.Where(value => value.Length > 0));
        UIMessage.SendLogger($"荡妖除魔天眷之人领奖：角色{after.ActorId} {which} {applied.Count}项 {detail}（r198 C94/10）");
    }

    /// <summary>
    /// 活动窗口由 ing→wait 结束瞬间对已报名玩家调用（调用方已提交 Settle）：
    /// 推送 S94/9 空消息（s2cPushTowerClosePrepare，客户端 CrossTowerCC.postClose / CrossTowerCloseTipWin 倒计时 closeDelay=10 秒）
    /// 后再推送 S94/1 可领状态并写 r193 日志。
    /// </summary>
    private async Task SendCrossTowerClosedAsync(ClientSession session, RoleInfo role)
    {
        await SendAsync(session, CrossTowerHelper.PackageId, 9, []);
        await SendCrossTowerRoleInfoAsync(session, role);
        int layerRankState = CrossTowerHelper.LayerRankRewardState(role, config, new[] { role }, settings.ServerId,
            settings.ServerName);
        UIMessage.SendLogger($"荡妖除魔活动结束：角色{role.ActorId} 第{CrossTowerHelper.Layer(role, config)}层 推送 S94/9 空包 + S94/1 rankReward={CrossTowerHelper.RankRewardState(role)} layerRankReward={layerRankState}（r193 S94/9，r200 区服排行奖励）");
    }

    /// <summary>
    /// 发送 S94/1（PushTowerRoleInfoResponse）玩家信息：读取本服角色快照合并当前角色，
    /// r198 本场已结束时计算天眷最高/最低点；r200 按当前业务日计算本服区服排行传说玩家 legendaryUid
    /// 与 layerRankReward 可领状态（活动结束且本服上榜时全服玩家含未报名均可领）。
    /// </summary>
    private async Task SendCrossTowerRoleInfoAsync(ClientSession session, RoleInfo role)
    {
        RoleInfo[] roster = await ReadRankingRolesAsync();
        List<RoleInfo> merged = roster.Where(item => item.ActorId != role.ActorId).ToList();
        merged.Add(role);
        CrossTowerHelper.RollResult roll = CrossTowerHelper.EmptyRoll();
        if (CrossTowerHelper.IsEnded(role))
        {
            int day = role.Game.Counters.GetValueOrDefault(CrossTowerHelper.DayKey);
            roll = CrossTowerHelper.ComputeRoll(merged, day);
        }
        int today = CrossTowerHelper.CurrentDayInt();
        CrossTowerHelper.ServerRankEntry? serverRank = CrossTowerHelper.ResolveServerRank(
            config, merged, settings.ServerId, settings.ServerName, today);
        int layerRankReward = CrossTowerHelper.LayerRankRewardState(role, config, merged, settings.ServerId,
            settings.ServerName);
        long legendaryUid = serverRank?.LegendaryUid ?? 0;
        await SendAsync(session, CrossTowerHelper.PackageId, 1,
            CrossTowerHelper.PlayerInfo(role, config, roll, legendaryUid, layerRankReward).ToByteArray());
    }

    /// <summary>进入任意场景后同步 735 状态：位于镇魔塔 261501..261600/36900 时补发 S94/1（含当前层）。</summary>
    /// <param name="session">当前就绪会话。</param>
    /// <param name="role">已完成入场的角色快照。</param>
    private async Task SendCrossTowerStateAsync(ClientSession session, RoleInfo role)
    {
        if (CrossTowerHelper.IsMap(config, role.InstanceId, role.MapId))
            await SendCrossTowerRoleInfoAsync(session, role);
    }

    /// <summary>
    /// 真实击杀镇魔塔当前层 BOSS 提交成功后推送 S94/6（nextLayer/rewards）与 S94/1，并写 r195 日志。
    /// 客户端 CrossTowerCC.postBossKillReward 设置 playerInfo.layer=nextLayer、加假掉落、打开
    /// CrossTowerNextLevelWin，并在 nextLayerDelay(5) 秒后 goNextLevel(nextLayer) 进入下一层 fbId。
    /// </summary>
    /// <param name="session">持账号门的击杀会话。</param>
    /// <param name="role">已提交击杀进度的角色快照。</param>
    /// <param name="result">候选内计算的击杀结果。</param>
    private async Task SendCrossTowerBossDropAsync(ClientSession session, RoleInfo role,
        CrossTowerHelper.CrossTowerKillResult result)
    {
        PushTowerBossDropInfoResponse packet = new() { NextLayer = result.NextLayer };
        foreach (RewardInfo reward in result.Rewards)
            packet.Rewards.Add(new RewardProto
            {
                Type = reward.Type, Id = reward.Id, Count = checked((int)reward.Count)
            });
        await SendAsync(session, CrossTowerHelper.PackageId, 6, packet.ToByteArray());
        await SendCrossTowerRoleInfoAsync(session, role);
        string detail = string.Join("、", result.Rewards.Select(value => $"{value.Type}:{value.Id}x{value.Count}"));
        UIMessage.SendLogger(
            $"荡妖除魔推塔：角色{role.ActorId} 击杀第{result.Layer}层BOSS 晋升第{result.NextLayer}层 " +
            $"奖励{result.Rewards.Length}项 {detail}（r195 S94/6）");
    }

    /// <summary>原生 C1/4 退出副本：位于镇魔塔时返回盟重省 50003/7003 并清理公共场景怪物，返回是否接管。</summary>
    /// <param name="session">持账号门的会话。</param>
    /// <returns>是否属于荡妖除魔退出。</returns>
    private async Task<bool> TryExitCrossTowerAsync(ClientSession session)
    {
        RoleInfo before = roles.Get(session);
        if (!CrossTowerHelper.IsMap(config, before.InstanceId, before.MapId)) return false;
        await TransferDragonDungeonAsync(session, config.GetMap(50003, 7003), candidate =>
        {
            if (candidate.Hp <= 0)
            {
                candidate.Hp = candidate.HpMax;
                candidate.Mp = candidate.MpMax;
            }
        });
        UIMessage.SendLogger(
            $"荡妖除魔退出：角色{before.ActorId} 第{CrossTowerHelper.Layer(before, config)}层 经原生退出返回盟重省（r195 C1/4）");
        return true;
    }

    /// <summary>
    /// 切图离开镇魔塔后清理公共场景（2615xx/36900）当前 BOSS 与掉落：仅当该场景已无其他在线成员时清理，
    /// 避免误删其他玩家正在挑战的 BOSS；随后首个入场者按当前层重新生成。
    /// </summary>
    /// <param name="session">持账号门的会话。</param>
    /// <param name="before">切图前角色快照。</param>
    private async Task CleanupCrossTowerAsync(ClientSession session, RoleInfo before)
    {
        if (!CrossTowerHelper.IsMap(config, before.InstanceId, before.MapId)) return;
        RoleInfo? after = roles.Find(session.ActorId);
        if (after is not null && after.InstanceId == before.InstanceId && after.MapId == before.MapId) return;
        SceneState group = SceneGroup(before.InstanceId, before.MapId, 0);
        if (!group.Members.IsEmpty) return;
        (int InstanceId, int SceneId, long OwnerActorId) key = (before.InstanceId, before.MapId, 0);
        SemaphoreSlim gate = CombatGate(before.InstanceId, before.MapId, 0);
        await gate.WaitAsync();
        try { RemoveCrossTowerMonstersLocked(key); }
        finally { gate.Release(); }
    }

    /// <summary>
    /// C94/7 屠魔宝箱开箱：在角色事务内校验并扣除对应钥匙（货币 62..68）×count，按 CrossPushTowerBoxConfig[index].reward
    /// 发放固定奖励×count；成功后推送 S94/8（index/rewards/count/param 回显）并写 r192 日志。失败由事务回滚且无日志。
    /// </summary>
    private async Task OpenCrossTowerBoxAsync(ClientSession session, c2sPushTowerOpenBox request)
    {
        int index = request.Index;
        int count = request.Count;
        int param = request.Param;
        List<RewardInfo> applied = [];
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            applied.Clear();
            CrossTowerHelper.OpenBox(candidate, config, index, count, param, applied);
        });
        PushTowerBoxRewardResponse response = new() { Index = index, Count = count, Param = param };
        foreach (IGrouping<(int Type, int Id), RewardInfo> group in applied.GroupBy(value => (value.Type, value.Id)))
            response.Rewards.Add(new RewardProto
            {
                Type = group.Key.Type,
                Id = group.Key.Id,
                Count = checked((int)group.Sum(value => value.Count))
            });
        await SendAsync(session, CrossTowerHelper.PackageId, 8, response.ToByteArray());
        UIMessage.SendLogger(
            $"荡妖除魔开箱：角色{after.ActorId} 宝箱{index} x{count} param={param} 奖励{response.Rewards.Count}项（r192 C94/7）");
    }
}
