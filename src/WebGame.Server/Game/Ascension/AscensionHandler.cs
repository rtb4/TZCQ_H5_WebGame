using Google.Protobuf;
using WebGame.Server.AscensionRoadProtocol;

namespace WebGame.Server;

/// <summary>固定客户端飞升和太乙炉强类型协议入口。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>按AscensionLevelCC及TaiyiFurnaceCC注册实际请求，不改变原生编号。</summary>
    private void RegisterAscensionHandlers()
    {
        RegisterProtobuf(127, 81, Protocol.c2sTranscendenceLvInfo.Parser, QueryAscensionAsync, rejectUnknownFields: true);
        RegisterProtobuf(80, 205, Protocol.c2sTaiYiDivineFurnaceInfo.Parser, QueryAscensionFurnaceAsync, rejectUnknownFields: true);
        RegisterProtobuf(80, 206, Protocol.c2sTaiYiDivineFurnaceRefine.Parser, RefineAscensionAsync, rejectUnknownFields: true);
        RegisterProtobuf(80, 216, Protocol.c2sAscensionLevelReward.Parser, ClaimAscensionRewardAsync, rejectUnknownFields: true);
        RegisterAscensionRoadHandlers();
        RegisterCelestialDharmakayaHandlers();
    }

    /// <summary>按固定主包的146系统请求编号接入飞升之路已具备事实来源的操作。</summary>
    private void RegisterAscensionRoadHandlers()
    {
        RegisterProtobuf(146, 1, c2sAscensionRoadInfo.Parser, QueryAscensionRoadAsync, rejectUnknownFields: true);
        RegisterProtobuf(146, 2, c2sAscensionRoadChallenge.Parser, ChallengeAscensionRoadAsync, rejectUnknownFields: true);
        RegisterProtobuf(146, 3, c2sAscensionRoadSelectSkill.Parser, SelectAscensionRoadSkillAsync, rejectUnknownFields: true);
        RegisterProtobuf(146, 6, c2sAscensionRoadSweep.Parser, SweepAscensionRoadAsync, rejectUnknownFields: true);
        RegisterProtobuf(146, 7, c2sAscensionRoadRank.Parser, QueryAscensionRoadRankAsync, rejectUnknownFields: true);
    }

    /// <summary>返回角色真实路线通关、失败冷却及当日扫荡余数。</summary>
    /// <param name="session">当前角色会话。</param><param name="request">客户端空查询。</param>
    /// <returns>飞升之路状态响应任务。</returns>
    private async Task QueryAscensionRoadAsync(ClientSession session, c2sAscensionRoadInfo request)
    {
        RoleInfo role = roles.Get(session);
        if (role.Game.AscensionRoad.ProgressDay != ItemUseCountHelper.CurrentDay())
            role = await CommitGameplayAsync(session, AscensionRoadHelper.RefreshDay);
        await SendAscensionRoadInfoAsync(session, role);
    }

    /// <summary>发送已经提交的路线状态，查询及挑战结算共享同一真实数据源。</summary>
    /// <param name="session">当前会话。</param><param name="role">已提交角色快照。</param>
    /// <returns>146/1发送完成任务。</returns>
    private Task SendAscensionRoadInfoAsync(ClientSession session, RoleInfo role)
    {
        s2cAscensionRoadInfo response = new()
        {
            // 原生按钮将该值作为Unix秒截止时间，与GameServer.serverTimeS相减显示剩余冷却。
            Cd = checked((int)Math.Clamp((role.Game.AscensionRoad.CooldownUntilUnixMilliseconds + 999) / 1000,
                0, int.MaxValue)),
            SweepCnt = AscensionRoadHelper.SweepRemaining(role, config),
            FailCount = role.Game.AscensionRoad.FailCount
        };
        response.Roads.AddRange(AscensionRoadHelper.Progress(role, config).Select(progress =>
            new ascensionRoadProgressProto { RoadId = progress.RoadId, Layer = progress.Layer }));
        return SendAsync(session, 146, 1, response.ToByteArray());
    }

    /// <summary>在角色私有场景内创建真实挑战，资格与位置同次保存。</summary>
    /// <param name="session">当前角色会话。</param><param name="request">客户端路线编号。</param>
    /// <returns>独立场景和首轮强化候选通知任务。</returns>
    private Task ChallengeAscensionRoadAsync(ClientSession session, c2sAscensionRoadChallenge request) =>
        EnterAscensionRoadAsync(session, request.RoadId);

    /// <summary>只提交已发出的强化候选，成功保存后才发布技能池及对应波次。</summary>
    /// <param name="session">当前角色会话。</param><param name="request">客户端候选强化编号。</param>
    /// <returns>候选保存及阶段通知任务。</returns>
    private async Task SelectAscensionRoadSkillAsync(ClientSession session, c2sAscensionRoadSelectSkill request)
    {
        RequireAscensionRoadRuntime(session);
        RoleInfo after = await CommitGameplayAsync(session,
            role => AscensionRoadHelper.SelectEnhancement(role, config, request.EnhanceIndex));
        await SendBasicSkillsAsync(session, after);
        await AdvanceAscensionRoadAsync(session);
    }

    /// <summary>按已保存的路线进度领取一次扫荡奖励并与次数在同一角色JSON提交。</summary>
    /// <param name="session">当前角色会话。</param><param name="request">准确路线编号。</param>
    /// <returns>保存与原生扫荡结果通知任务。</returns>
    private async Task SweepAscensionRoadAsync(ClientSession session, c2sAscensionRoadSweep request)
    {
        byte[] responseBytes = [];
        await CommitGameplayAsync(session, role =>
        {
            RewardInfo[] rewards = AscensionRoadHelper.Sweep(role, config, request.RoadId);
            s2cAscensionRoadSweep response = new()
            {
                RoadId = request.RoadId,
                Layer = role.Game.AscensionRoad.PreviousDayProgress.GetValueOrDefault(request.RoadId)
            };
            response.Rewards.AddRange(rewards.Select(reward => new ascensionRoadRewardProto
            {
                Type = reward.Type,
                Id = reward.Id,
                Count = checked((int)reward.Count)
            }));
            // 先完成协议范围校验，再提交会消耗次数并发奖的候选。
            responseBytes = response.ToByteArray();
        });
        await SendAsync(session, 146, 6, responseBytes);
        await SendAscensionRoadInfoAsync(session, roles.Get(session));
    }

    /// <summary>查询包含离线角色的本服真实最高通关榜；同层按角色编号稳定排序。</summary>
    /// <param name="session">当前角色会话。</param><param name="request">客户端路线编号。</param>
    /// <returns>146/7本服排行任务。</returns>
    private async Task QueryAscensionRoadRankAsync(ClientSession session, c2sAscensionRoadRank request)
    {
        if (request.RoadId is < 1 or > 6)
            throw new GameplayException("飞升之路编号无效。");
        RoleInfo own = roles.Get(session);
        if (!own.Game.OpenSystems.Contains(1120))
            throw new GameplayException("飞升之路尚未开放。");
        RoleInfo[] ranked = (await ReadRankingRolesAsync())
            .Where(role => role.Game.AscensionRoad.Progress.GetValueOrDefault(request.RoadId) > 0)
            .OrderByDescending(role => role.Game.AscensionRoad.Progress.GetValueOrDefault(request.RoadId))
            .ThenBy(role => role.ActorId).ToArray();
        s2cAscensionRoadRank response = new()
        {
            RoadId = request.RoadId, MyRank = Array.FindIndex(ranked, role => role.ActorId == own.ActorId) + 1
        };
        foreach ((RoleInfo role, int index) in ranked.Take(100).Select((role, index) => (role, index)))
            response.Ranks.Add(new ascensionRoadRankProto
            {
                Rank = index + 1, ActorId = role.ActorId, ServerId = role.ServerId,
                ActorName = role.Name, GuildName = "",
                Layer = role.Game.AscensionRoad.Progress.GetValueOrDefault(request.RoadId),
                CreateRealm = LevelGrowthHelper.Level(role, 257, 1),
                DestroyRealm = LevelGrowthHelper.Level(role, 257, 2)
            });
        await SendAsync(session, 146, 7, response.ToByteArray());
    }

    /// <summary>查询基础加额外的总飞升级。</summary>
    /// <param name="session">角色会话。</param><param name="request">原生空查询。</param><returns>总等级发送任务。</returns>
    private Task QueryAscensionAsync(ClientSession session, Protocol.c2sTranscendenceLvInfo request) =>
        SendAscensionLevelAsync(session, roles.Get(session));

    /// <summary>查询当日炉次数及已领里程碑。</summary>
    /// <param name="session">角色会话。</param><param name="request">原生空查询。</param><returns>炉状态发送任务。</returns>
    private Task QueryAscensionFurnaceAsync(ClientSession session, Protocol.c2sTaiYiDivineFurnaceInfo request) =>
        SendAscensionFurnaceAsync(session, roles.Get(session));

    /// <summary>同次保存批量炼制，再返回原生所选材料和实际产物供动画使用。</summary>
    /// <param name="session">持账号门会话。</param><param name="request">原生材料索引列表。</param><returns>提交和结果通知任务。</returns>
    private async Task RefineAscensionAsync(ClientSession session, Protocol.c2sTaiYiDivineFurnaceRefine request)
    {
        RewardInfo[] rewards = [];
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
            rewards = AscensionHelper.Refine(candidate, config, request.IndexList));
        await SendAsync(session, 80, 206, PacketHelper.Write(output =>
        {
            foreach (int index in request.IndexList) PacketHelper.Int(output, 1, index);
            PacketHelper.Int(output, 2, AscensionHelper.FurnaceUsed(role));
            foreach (RewardInfo reward in rewards)
                PacketHelper.Nested(output, 3, PacketHelper.Write(item =>
                {
                    PacketHelper.Int(item, 1, reward.Type);
                    PacketHelper.Int(item, 2, reward.Id);
                    PacketHelper.Int(item, 3, checked((int)reward.Count));
                }));
        }));
    }

    /// <summary>保存准确奖励领取事实后通知客户端，重复请求不能重复发放。</summary>
    /// <param name="session">持账号门会话。</param><param name="request">原生奖励索引。</param><returns>保存和领取通知任务。</returns>
    private async Task ClaimAscensionRewardAsync(ClientSession session, Protocol.c2sAscensionLevelReward request)
    {
        await CommitGameplayAsync(session, role => AscensionHelper.ClaimReward(role, config, request.Index));
        await SendAsync(session, 80, 216, new Protocol.s2cAscensionLevelReward { Index = request.Index }.ToByteArray());
    }

    /// <summary>发送原生总飞升级，实体表现另由统一PropertyState发送。</summary>
    /// <param name="session">目标会话。</param><param name="role">权威角色。</param><returns>总等级发送任务。</returns>
    private Task SendAscensionLevelAsync(ClientSession session, RoleInfo role) => SendAsync(session, 127, 81,
        new Protocol.s2cTranscendenceLvInfo { Level = AscensionHelper.TotalLevel(role) }.ToByteArray());

    /// <summary>恢复炉次数和已领取真实奖励，展示项仍由客户端按等级判断。</summary>
    /// <param name="session">目标会话。</param><param name="role">权威角色。</param><returns>炉状态发送任务。</returns>
    private Task SendAscensionFurnaceAsync(ClientSession session, RoleInfo role)
    {
        Protocol.s2cTaiYiDivineFurnaceInfo state = new()
        { UseCount = AscensionHelper.FurnaceUsed(role), MaxCount = AscensionHelper.DailyFurnaceLimit };
        state.RewardedIndexes.Add(config.Table("AscensionLevelRewardConfig").EnumerateObject()
            .Select(row => int.Parse(row.Name, System.Globalization.CultureInfo.InvariantCulture))
            .Where(index => role.Game.Claims.Contains("ascension:reward:" + index)).Order());
        return SendAsync(session, 80, 205, state.ToByteArray());
    }

    /// <summary>登录及跨日恢复飞升总量、太乙炉与飞升之路状态，不生成新的挑战事实。</summary>
    /// <param name="session">当前会话。</param><param name="role">已完成日快照刷新的角色。</param>
    /// <returns>完整飞升状态发送任务。</returns>
    private async Task SendAscensionStateAsync(ClientSession session, RoleInfo role)
    {
        await SendAscensionLevelAsync(session, role);
        await SendAscensionFurnaceAsync(session, role);
        await SendAscensionRoadInfoAsync(session, role);
    }

    /// <summary>在保存后推送飞升变动，保持等级、额外转换和客户端面板一致。</summary>
    /// <param name="session">目标会话。</param><param name="before">提交前。</param><param name="after">提交后。</param>
    /// <returns>必要差分发送任务。</returns>
    private async Task SendAscensionChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        if (AscensionHelper.TotalLevel(before) != AscensionHelper.TotalLevel(after))
            await SendAscensionLevelAsync(session, after);
        if (AscensionHelper.FurnaceUsed(before) != AscensionHelper.FurnaceUsed(after))
            await SendAscensionFurnaceAsync(session, after);
    }
}
