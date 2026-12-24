using System.Text.Json;

namespace WebGame.Server;

/// <summary>固定客户端143号国战请求入口，经济变更统一进入角色候选提交。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>以真实生成PB请求类型逐项登记国战协议。</summary>
    private void RegisterCountryWarHandlers()
    {
        RegisterProtobuf(143, 19, Protocol.c2sCountryWarBaseInfo.Parser, QueryCountryWarAsync, rejectUnknownFields: true);
        RegisterProtobuf(143, 20, Protocol.c2sCountryWarSignUP.Parser, ApplyCountryWarAsync, rejectUnknownFields: true);
        RegisterProtobuf(143, 21, Protocol.c2sCountryWarChooseCamp.Parser, ChooseCountryWarAsync, rejectUnknownFields: true);
        RegisterProtobuf(143, 22, Protocol.c2sCountryWarRank.Parser, QueryCountryWarRankAsync, rejectUnknownFields: true);
        RegisterProtobuf(143, 23, Protocol.c2sCountryWarCampRank.Parser, QueryCountryWarCampRankAsync, rejectUnknownFields: true);
        RegisterProtobuf(143, 24, Protocol.c2sReqMapTransform.Parser, TransferCountryWarNpcAsync, rejectUnknownFields: true);
        RegisterProtobuf(143, 25, Protocol.c2sCountryWarReqMapInfo.Parser, QueryCountryWarCitiesAsync, rejectUnknownFields: true);
        RegisterProtobuf(143, 26, Protocol.s2cReqPosReward.Parser, ClaimCountryWarPositionAsync, rejectUnknownFields: true);
        RegisterProtobuf(143, 28, Protocol.c2sCountryWarEventShopReq.Parser, BuyCountryWarEventAsync, rejectUnknownFields: true);
        RegisterProtobuf(143, 29, Protocol.c2sCountryWarChangePos.Parser, AppointCountryWarAsync, rejectUnknownFields: true);
        RegisterProtobuf(143, 30, Protocol.c2sCountryWarLog.Parser, QueryCountryWarLogAsync, rejectUnknownFields: true);
        RegisterProtobuf(143, 32, Protocol.c2sCountryWarSummon.Parser, SummonCountryWarAsync, rejectUnknownFields: true);
        RegisterProtobuf(143, 33, Protocol.c2sCountryWarTransfer.Parser, TransferCountryWarAsync, rejectUnknownFields: true);
        RegisterProtobuf(143, 35, Protocol.c2sCountryWarNotice.Parser, EditCountryWarNoticeAsync, rejectUnknownFields: true);
        RegisterProtobuf(143, 37, Protocol.c2sCountryWarReqNotice.Parser, QueryCountryWarNoticeAsync, rejectUnknownFields: true);
        RegisterProtobuf(143, 38, Protocol.c2sCountryWarActCityTaskReq.Parser, TouchCountryWarTotemAsync, rejectUnknownFields: true);
        RegisterProtobuf(143, 39, Protocol.c2sCountryWarOperation.Parser, ClaimCountryWarNpcAsync, rejectUnknownFields: true);
        RegisterProtobuf(143, 40, Protocol.c2sCountryWarSetPlot.Parser, SetCountryWarGuideAsync, rejectUnknownFields: true);
        RegisterProtobuf(143, 41, Protocol.c2sCountryWarTabRewards.Parser, ClaimCountryWarGiftAsync, rejectUnknownFields: true);
        RegisterProtobuf(143, 42, Protocol.c2sCountryWarFirstBelong.Parser, ClaimCountryWarFirstAsync, rejectUnknownFields: true);
    }

    /// <summary>查询权威赛程及角色国战事实。</summary><param name="session">当前会话。</param><param name="request">空PB。</param><returns>状态发送任务。</returns>
    private async Task QueryCountryWarAsync(ClientSession session, Protocol.c2sCountryWarBaseInfo request)
    {
        await RefreshCountryWarRoleAsync(session);
        await SendCountryWarStateAsync(session, roles.Get(session));
        // 客户端没有任何地方主动请求 143/7，进玩法时把武将表一并推下去，
        // 否则点将出征的阵位卡取不到武将、读 star 直接崩。
        await HandleCountryWarGeneralInfoAsync(session, new Protocol.c2sCountryWarGeneralInfo());
    }

    /// <summary>在登录、角色跨日或赛期变化时恢复个人赛期并补分未选阵营角色。</summary>
    /// <param name="session">持账号门的准确在线会话。</param><returns>必要候选提交完成任务。</returns>
    private async Task RefreshCountryWarRoleAsync(ClientSession session)
    {
        // 赛期与阵营只读判断，未跨期时直接返回，不复制整份角色。
        RoleInfo role = roles.Peek(session); var phase = CountryWarHelper.Phase(role, config);
        if (phase.Season <= 0) return;
        bool seasonStale = role.Game.CountryWar.Season != phase.Season;
        // 边界调度可能尚未取得本次时间片，查询也先确认系统分组再决定是否提交个人阵营。
        bool missingCamp = role.Game.CountryWar.Story > 0 && role.Game.CountryWar.Camp == 0 &&
            (phase.Phase == 3 || CountryWarAssignedCamp(phase.Season, role.ActorId) > 0);
        // 本角色无需修正时按分钟节拍补一次全服快照，避免频繁复制全部国战角色造成周期性长锁。
        if (!seasonStale && !missingCamp && session.RoleTimerTicks % 600 != 0) return;
        await CountryWarSnapshotAsync();
        // 只有个人赛期或阵营确实需要修正时才提交，快照本身不产生角色变更。
        if (seasonStale || missingCamp)
            await CommitGameplayAsync(session, candidate => CountryWarHelper.Prepare(candidate, config));
    }
    /// <summary>报名固定剧本并保存报名奖励。</summary><param name="session">当前会话。</param><param name="request">剧本编号。</param><returns>保存与回执任务。</returns>
    private async Task ApplyCountryWarAsync(ClientSession session, Protocol.c2sCountryWarSignUP request)
    {
        await CommitGameplayAsync(session, role => CountryWarHelper.Apply(role, config, request.StoryId));
        await SendAsync(session, 143, 20, PacketHelper.Result(1));
    }
    /// <summary>选择阵营，人数容量在保存前门内复核。</summary><param name="session">当前会话。</param><param name="request">阵营编号。</param><returns>保存与回执任务。</returns>
    private async Task ChooseCountryWarAsync(ClientSession session, Protocol.c2sCountryWarChooseCamp request)
    {
        await CommitGameplayAsync(session, role => CountryWarHelper.Choose(role, config, request.Camp));
        await SendAsync(session, 143, 21, PacketHelper.Result(1));
    }
    /// <summary>查询当前赛期所有阵营的城池、战力和分数排名。</summary><param name="session">当前会话。</param><param name="request">空PB。</param><returns>排名发送任务。</returns>
    private async Task QueryCountryWarRankAsync(ClientSession session, Protocol.c2sCountryWarRank request)
    {
        RoleInfo role = roles.Get(session); RoleInfo[] all = await CountryWarSnapshotAsync();
        CountryWarStateInfo state = CountryWarHelper.Current(role, config);
        var events = all.SelectMany(value => value.Game.CountryWar.Events).Where(value => value.Season == state.Season &&
            value.Story == Math.Max(1, state.Story) && value.Kind == "capture").ToArray();
        var cities = events.GroupBy(value => value.City).Select(group => group.MaxBy(value => value.Sequence)!).ToArray();
        var camps = Enumerable.Range(1, 7).Select(camp =>
        {
            RoleInfo? king = all.Where(value => value.Game.CountryWar.Season == state.Season &&
                    value.Game.CountryWar.Story == Math.Max(1, state.Story) && value.Game.CountryWar.Camp == camp)
                .FirstOrDefault(value => CountryWarPositionFrom(value, all) == 1);
            int[] owned = cities.Where(value => value.Camp == camp).Select(value => value.City).ToArray();
            long score = CountryWarStore().Read().Seasons.GetValueOrDefault(state.Season)?
                .Days.LastOrDefault()?.Scores.GetValueOrDefault(camp) ?? 0;
            return (Camp: camp, King: king, Count: owned.Length, Score: score, Final: owned.Contains(31451));
        }).OrderByDescending(value => CountryWarStore().Read().Seasons.GetValueOrDefault(state.Season)?.Final is not null && value.Final)
            .ThenByDescending(value => value.Score).ThenByDescending(value => value.Count).ThenBy(value => value.Camp).ToArray();
        await SendAsync(session, 143, 22, PacketHelper.Write(output =>
        {
            foreach (var camp in camps) PacketHelper.Nested(output, 1, PacketHelper.Write(row =>
            {
                PacketHelper.Int(row, 1, camp.Camp); PacketHelper.Text(row, 2, camp.King?.Name ?? "");
                PacketHelper.Double(row, 3, camp.King is null ? 0 : CountryWarHelper.Power(camp.King));
                PacketHelper.Int(row, 4, camp.Count); PacketHelper.Int(row, 5, checked((int)camp.Score)); PacketHelper.Int(row, 6, camp.Final ? 1 : 0);
            }));
        }));
    }

    /// <summary>查询本阵营真实参与者及当前职务。</summary><param name="session">当前会话。</param><param name="request">空PB。</param><returns>排名发送任务。</returns>
    private async Task QueryCountryWarCampRankAsync(ClientSession session, Protocol.c2sCountryWarCampRank request)
    {
        RoleInfo role = roles.Get(session); RoleInfo[] all = await CountryWarSnapshotAsync();
        CountryWarStateInfo state = CountryWarHelper.Current(role, config);
        RoleInfo[] members = all.Where(value => value.Game.CountryWar.Season == state.Season && value.Game.CountryWar.Camp == state.Camp &&
            value.Game.CountryWar.Story == state.Story && state.Camp > 0)
            .OrderByDescending(value => CountryWarHelper.Power(value)).ThenBy(value => value.ActorId).ToArray();
        await SendAsync(session, 143, 23, PacketHelper.Write(output =>
        {
            foreach (RoleInfo member in members) PacketHelper.Nested(output, 1, PacketHelper.Write(row =>
            {
                PacketHelper.Double(row, 1, member.ActorId); PacketHelper.Int(row, 2, member.ServerId);
                PacketHelper.Text(row, 3, member.Name); PacketHelper.Int(row, 4, CountryWarPositionFrom(member, all));
                PacketHelper.Double(row, 5, CountryWarHelper.Power(member));
            }));
        }));
    }

    /// <summary>查询真实城市归属及已分配事件；未分配事件保持零。</summary><param name="session">当前会话。</param><param name="request">空PB。</param><returns>城市信息任务。</returns>
    private Task QueryCountryWarCitiesAsync(ClientSession session, Protocol.c2sCountryWarReqMapInfo request) => SendCountryWarCitiesAsync(session, roles.Get(session));
    /// <summary>提交任命意图，准确权限与对象在共享门内验证。</summary><param name="session">当前会话。</param><param name="request">目标角色及职务。</param><returns>保存与回执任务。</returns>
    private async Task AppointCountryWarAsync(ClientSession session, Protocol.c2sCountryWarChangePos request)
    {
        if (!double.IsFinite(request.Aid) || request.Aid <= 0 || request.Aid > BagHelper.MaximumExactInteger || request.Aid != Math.Truncate(request.Aid))
            throw new GameplayException("国战任命对象无效。");
        await CommitGameplayAsync(session, role =>
        {
            CountryWarStateInfo state = CountryWarHelper.RequireCapture(role, config);
            state.PendingAppointActor = (long)request.Aid; state.PendingAppointPosition = request.Pos;
        });
        await SendAsync(session, 143, 29, PacketHelper.Result(1));
    }

    /// <summary>编辑当前阵营公告，禁止控制字符和超长文本。</summary><param name="session">当前会话。</param><param name="request">公告正文。</param><returns>保存与回执任务。</returns>
    private async Task EditCountryWarNoticeAsync(ClientSession session, Protocol.c2sCountryWarNotice request)
    {
        string text = request.Text.Trim();
        if (text.Length > 200 || text.Any(char.IsControl)) throw new GameplayException("国战公告长度或字符无效。");
        await CommitGameplayAsync(session, role => CountryWarHelper.RequireCapture(role, config).PendingNotice = text);
        await SendAsync(session, 143, 35, PacketHelper.Result(1));
    }

    /// <summary>查询本阵营最近已提交公告。</summary><param name="session">当前会话。</param><param name="request">空PB。</param><returns>公告任务。</returns>
    private async Task QueryCountryWarNoticeAsync(ClientSession session, Protocol.c2sCountryWarReqNotice request)
    {
        RoleInfo role = roles.Get(session); CountryWarStateInfo state = CountryWarHelper.Current(role, config);
        RoleInfo[] all = await CountryWarSnapshotAsync();
        string text = all.SelectMany(value => value.Game.CountryWar.Events).Where(value => value.Kind == "notice" &&
            value.Season == state.Season && value.Story == state.Story && value.Camp == state.Camp)
            .OrderByDescending(value => value.Sequence).FirstOrDefault()?.Text ?? "";
        await SendAsync(session, 143, 37, PacketHelper.Write(output => PacketHelper.Text(output, 1, text)));
    }

    /// <summary>保存按序推进的客户端引导状态。</summary><param name="session">当前会话。</param><param name="request">下一个引导序号。</param><returns>保存任务。</returns>
    private async Task SetCountryWarGuideAsync(ClientSession session, Protocol.c2sCountryWarSetPlot request)
    {
        await CommitGameplayAsync(session, role =>
        {
            CountryWarStateInfo state = CountryWarHelper.RequireCapture(role, config);
            int max = CountryWarHelper.Prop(CountryWarHelper.Row(config, "NationalWarStoryConfig", state.Story), "guideInfoArr").GetArrayLength();
            if (request.Value < state.Guide || request.Value > state.Guide + 1 || request.Value > max)
                throw new GameplayException("国战引导进度无效。");
            state.Guide = request.Value;
        });
        await SendAsync(session, 143, 40, PacketHelper.Result(request.Value));
    }

    /// <summary>读取上一次22:30冻结的前三官职，其余角色只可被皇帝任命大夫或将军。</summary>
    /// <param name="role">目标角色。</param><param name="all">同一时刻全部角色快照。</param><returns>职务编号。</returns>
    private int CountryWarPositionFrom(RoleInfo role, RoleInfo[] all)
    {
        CountryWarStateInfo state = CountryWarHelper.Current(role, config);
        if (state.Camp == 0) return 0;
        int fixedPosition = CountryWarStore().Read().Seasons.GetValueOrDefault(state.Season)?
            .Positions.GetValueOrDefault(role.ActorId) ?? 0;
        if (fixedPosition is >= 1 and <= 3) return fixedPosition;
        var assigned = all.SelectMany(value => value.Game.CountryWar.Events).Where(value => value.Kind == "appoint" &&
            value.Season == state.Season && value.Story == state.Story && value.Camp == state.Camp &&
            value.ActorId == role.ActorId).MaxBy(value => value.Sequence);
        return assigned?.Position is 4 or 5 ? assigned.Position : 6;
    }
}
