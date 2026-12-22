using Google.Protobuf;

namespace WebGame.Server;

/// <summary>万界争锋：招募(143/1..6)与武将(143/7..14)的固定客户端协议。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>登记招募与武将共十三个实际客户端请求。</summary>
    private void RegisterCountryWarGeneralHandlers()
    {
        RegisterProtobuf(143, 1, Protocol.c2sCountryWarDraw.Parser, HandleCountryWarDrawAsync, rejectUnknownFields: true);
        RegisterProtobuf(143, 2, Protocol.c2sCountryWarDrawReach.Parser, HandleCountryWarDrawReachAsync,
            rejectUnknownFields: true);
        RegisterProtobuf(143, 3, Protocol.c2sCountryWarDrawReward.Parser, HandleCountryWarDrawRewardAsync,
            rejectUnknownFields: true);
        RegisterProtobuf(143, 4, Protocol.c2sCountryWarDrawPerosnLog.Parser, HandleCountryWarDrawPersonLogAsync,
            rejectUnknownFields: true);
        RegisterProtobuf(143, 5, Protocol.c2sCountryWarDrawServerLog.Parser, HandleCountryWarDrawServerLogAsync,
            rejectUnknownFields: true);
        RegisterProtobuf(143, 6, Protocol.c2sCountryWarDrawJump.Parser, HandleCountryWarDrawJumpAsync,
            rejectUnknownFields: true);
        RegisterProtobuf(143, 7, Protocol.c2sCountryWarGeneralInfo.Parser, HandleCountryWarGeneralInfoAsync,
            rejectUnknownFields: true);
        RegisterProtobuf(143, 8, Protocol.c2sCountryWarGeneralStar.Parser, HandleCountryWarGeneralStarAsync,
            rejectUnknownFields: true);
        RegisterProtobuf(143, 9, Protocol.c2sCountyraWarGeneralLevel.Parser, HandleCountryWarGeneralLevelAsync,
            rejectUnknownFields: true);
        RegisterProtobuf(143, 10, Protocol.c2sCountryWarGeneralReset.Parser, HandleCountryWarGeneralResetAsync,
            rejectUnknownFields: true);
        RegisterProtobuf(143, 11, Protocol.c2sCountryWarGeneralBattle.Parser, HandleCountryWarGeneralBattleAsync,
            rejectUnknownFields: true);
        RegisterProtobuf(143, 13, Protocol.c2sCountryWarGeneralSkill.Parser, HandleCountryWarGeneralSkillAsync,
            rejectUnknownFields: true);
        RegisterProtobuf(143, 14, Protocol.c2sCountryWarGetActive.Parser, HandleCountryWarActivateAsync,
            rejectUnknownFields: true);
    }

    /// <summary>招募：扣费并逐次抽取，先回结果再补发新武将登记，最后刷新次数与累计奖励。</summary>
    /// <param name="session">当前角色会话。</param><param name="request">档位、货币类型与抽数。</param>
    /// <returns>143/1、143/8、143/2的发送任务。</returns>
    private async Task HandleCountryWarDrawAsync(ClientSession session, Protocol.c2sCountryWarDraw request)
    {
        CountryWarDrawHelper.DrawOutcome outcome = null!;
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
            outcome = CountryWarDrawHelper.Draw(candidate, config, request.Type, request.CostType, request.Count));
        await SendAsync(session, 143, 1, outcome.Result.ToByteArray());
        // 结果包先到，客户端据奖励里的武将道具弹“获得武将”；随后补登记避免再次弹窗。
        foreach (Protocol.countryWarGeneralProto general in outcome.Generals)
        {
            await SendAsync(session, 143, 8,
                new Protocol.s2cCountryWarGeneralStar { Id = general.Id, Star = general.Star, Way = 0 }.ToByteArray());
        }
        await SendAsync(session, 143, 2, CountryWarDrawHelper.Info(role, config).ToByteArray());
    }

    /// <summary>领取累计招募奖励并回发次数状态。</summary>
    /// <param name="session">当前角色会话。</param><param name="request">档位与累计档位。</param>
    /// <returns>143/2的发送任务。</returns>
    private async Task HandleCountryWarDrawReachAsync(ClientSession session, Protocol.c2sCountryWarDrawReach request)
    {
        RoleInfo role = await CommitGameplayAsync(session,
            candidate => CountryWarDrawHelper.ClaimReach(candidate, config, request.Type, request.Index));
        await SendAsync(session, 143, 2, CountryWarDrawHelper.Info(role, config).ToByteArray());
    }

    /// <summary>抽卡奖励已在抽取时即时入账，这里只回发最新次数状态，避免重复发货。</summary>
    /// <param name="session">当前角色会话。</param><param name="request">档位。</param>
    /// <returns>143/2的发送任务。</returns>
    private Task HandleCountryWarDrawRewardAsync(ClientSession session, Protocol.c2sCountryWarDrawReward request)
    {
        RoleInfo role = roles.Get(session);
        return SendAsync(session, 143, 2, CountryWarDrawHelper.Info(role, config).ToByteArray());
    }

    /// <summary>回发本人招募记录。</summary>
    /// <param name="session">当前角色会话。</param><param name="request">档位。</param>
    /// <returns>143/4的发送任务。</returns>
    private Task HandleCountryWarDrawPersonLogAsync(ClientSession session, Protocol.c2sCountryWarDrawPerosnLog request)
    {
        RoleInfo role = roles.Get(session);
        CountryWarDrawStateInfo state = CountryWarDrawHelper.Ensure(role);
        Protocol.s2cCountryWarDrawPersonLog response = new();
        foreach (CountryWarDrawLogInfo log in state.Logs.OrderByDescending(item => item.Time).Take(30))
        {
            response.Log.Add(new Protocol.countryWarDrawLogProto
            {
                Time = (int)log.Time, ActorName = log.ActorName ?? "", Type = log.Type, ItemId = log.ItemId,
                Count = log.Count
            });
        }
        return SendAsync(session, 143, 4, response.ToByteArray());
    }

    /// <summary>全服记录本地单服只有本人，按原生结构回发同样的列表。</summary>
    /// <param name="session">当前角色会话。</param><param name="request">档位。</param>
    /// <returns>143/5的发送任务。</returns>
    private Task HandleCountryWarDrawServerLogAsync(ClientSession session, Protocol.c2sCountryWarDrawServerLog request)
    {
        RoleInfo role = roles.Get(session);
        CountryWarDrawStateInfo state = CountryWarDrawHelper.Ensure(role);
        Protocol.s2cCountryWarDrawServerLog response = new();
        foreach (CountryWarDrawLogInfo log in state.Logs.OrderByDescending(item => item.Time).Take(30))
        {
            response.SuperLog.Add(new Protocol.countryWarDrawLogProto
            {
                Time = (int)log.Time, ActorName = log.ActorName ?? "", Type = log.Type, ItemId = log.ItemId,
                Count = log.Count
            });
        }
        return SendAsync(session, 143, 5, response.ToByteArray());
    }

    /// <summary>保存跳过抽卡动画的本地偏好并回发。</summary>
    /// <param name="session">当前角色会话。</param><param name="request">档位与状态。</param>
    /// <returns>143/6的发送任务。</returns>
    private async Task HandleCountryWarDrawJumpAsync(ClientSession session, Protocol.c2sCountryWarDrawJump request)
    {
        RoleInfo role = await CommitGameplayAsync(session,
            candidate => CountryWarDrawHelper.SetJump(candidate, request.Type, request.State));
        // 临时诊断：确认客户端确实把跳过勾选发上来，避免只看到界面回弹却查不到请求。
        UIMessage.SendLogger($"万界争锋招募跳过 type={request.Type} state={request.State}");
        await SendAsync(session, 143, 6, CountryWarDrawHelper.Jump(role).ToByteArray());
    }

    /// <summary>回发完整武将信息，面板打开即用。</summary>
    /// <param name="session">当前角色会话。</param><param name="_">空请求。</param>
    /// <returns>143/7的发送任务。</returns>
    private Task HandleCountryWarGeneralInfoAsync(ClientSession session, Protocol.c2sCountryWarGeneralInfo _)
    {
        RoleInfo role = roles.Get(session);
        Protocol.s2cCountryWarGeneralInfo response = CountryWarGeneralHelper.Info(role, config);
        UIMessage.SendLogger($"143/7 武将下发：plan={response.StoryId} 条目={response.General.Count} " +
            string.Join("；", response.General.Select(general =>
                $"{general.Id}/{general.Star}/{general.Level}/isGet={general.IsGet}")));
        return SendAsync(session, 143, 7, response.ToByteArray());
    }

    /// <summary>升星并回发星级与总战力。</summary>
    /// <param name="session">当前角色会话。</param><param name="request">武将编号与消耗类型。</param>
    /// <returns>143/8与143/12的发送任务。</returns>
    private async Task HandleCountryWarGeneralStarAsync(ClientSession session, Protocol.c2sCountryWarGeneralStar request)
    {
        int star = 0;
        bool isNew = false;
        UIMessage.SendLogger($"万界争锋升星请求 id={request.Id} costType={request.CostType}");
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
        {
            star = CountryWarGeneralHelper.StarUp(candidate, config, request.Id, request.CostType, out isNew);
            // 战令「战将星级累计」按绝对值取值，升星后要立刻重算任务进度，否则面板仍是旧的 0/N。
            TaskHelper.Refresh(candidate, config);
        });
        // way=1 让客户端弹“获得武将”，只有本次首次合成时才带这个标记。
        await SendAsync(session, 143, 8,
            new Protocol.s2cCountryWarGeneralStar { Id = request.Id, Star = star, Way = isNew ? 1 : 0 }.ToByteArray());
        await SendGeneralPowerAsync(session, role);
    }

    /// <summary>升级并回发等级与总战力。</summary>
    /// <param name="session">当前角色会话。</param><param name="request">武将编号。</param>
    /// <returns>143/9与143/12的发送任务。</returns>
    private async Task HandleCountryWarGeneralLevelAsync(ClientSession session,
        Protocol.c2sCountyraWarGeneralLevel request)
    {
        int level = 0;
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
        {
            level = CountryWarGeneralHelper.LevelUp(candidate, config, request.Id);
            // 战令「战将等级累计」同理：升级后立即重算任务进度。
            TaskHelper.Refresh(candidate, config);
        });
        await SendAsync(session, 143, 9,
            new Protocol.s2cCountryWarGeneralLevel { Id = request.Id, Level = level }.ToByteArray());
        await SendGeneralPowerAsync(session, role);
    }

    /// <summary>重置等级或星级并回发单个武将快照。</summary>
    /// <param name="session">当前角色会话。</param><param name="request">武将编号与重置类型。</param>
    /// <returns>143/10与143/12的发送任务。</returns>
    private async Task HandleCountryWarGeneralResetAsync(ClientSession session,
        Protocol.c2sCountryWarGeneralReset request)
    {
        RoleInfo role = await CommitGameplayAsync(session,
            candidate => CountryWarGeneralHelper.Reset(candidate, config, request.Id, request.ResetType));
        CountryWarGeneralStateInfo state = CountryWarGeneralHelper.Ensure(role, config);
        CountryWarGeneralInfo info = state.Generals[request.Id];
        await SendAsync(session, 143, 10, Single(info).ToByteArray());
        await SendGeneralPowerAsync(session, role);
    }

    /// <summary>上阵或下阵并回发完整阵位列表与总战力。</summary>
    /// <param name="session">当前角色会话。</param><param name="request">阵位与武将编号。</param>
    /// <returns>143/11与143/12的发送任务。</returns>
    private async Task HandleCountryWarGeneralBattleAsync(ClientSession session,
        Protocol.c2sCountryWarGeneralBattle request)
    {
        UIMessage.SendLogger($"万界争锋上阵请求 pos={request.Pos} generalId={request.GeneralId}");
        RoleInfo role = await CommitGameplayAsync(session,
            candidate => CountryWarGeneralHelper.Battle(candidate, config, request.Pos, request.GeneralId));
        await SendGeneralBattleAsync(session, role);
        await SendGeneralPowerAsync(session, role);
        // 客户端全包只有 sendGeneralInfo 的定义、没有任何调用点，143/7 永远不主动发，
        // 点将出征拿不到武将表就会在阵位卡上 null.star 崩；阵位一变就把完整武将表补推一次。
        await HandleCountryWarGeneralInfoAsync(session, new Protocol.c2sCountryWarGeneralInfo());
    }

    /// <summary>保存武将技能槽并回发完整技能列表。</summary>
    /// <param name="session">当前角色会话。</param><param name="request">技能槽与技能编号。</param>
    /// <returns>143/13的发送任务。</returns>
    private async Task HandleCountryWarGeneralSkillAsync(ClientSession session,
        Protocol.c2sCountryWarGeneralSkill request)
    {
        RoleInfo role = await CommitGameplayAsync(session,
            candidate => CountryWarGeneralHelper.SetSkill(candidate, config, request.Key, request.Value));
        await SendGeneralSkillAsync(session, role);
    }

    /// <summary>领取武将激活奖励并回发领取标记。</summary>
    /// <param name="session">当前角色会话。</param><param name="request">武将编号。</param>
    /// <returns>143/14的发送任务。</returns>
    private async Task HandleCountryWarActivateAsync(ClientSession session, Protocol.c2sCountryWarGetActive request)
    {
        UIMessage.SendLogger($"万界争锋激活奖励请求 id={request.Id}");
        RoleInfo role = await CommitGameplayAsync(session,
            candidate => CountryWarGeneralHelper.ClaimActivate(candidate, config, request.Id));
        await SendAsync(session, 143, 14,
            new Protocol.s2cCountryWarActiveReward { Id = request.Id, IsGet = 1 }.ToByteArray());
    }

    /// <summary>按当前上阵回发战位列表，键为阵位、值为武将编号。</summary>
    /// <param name="session">目标会话。</param><param name="role">权威角色。</param>
    /// <returns>143/11的发送任务。</returns>
    private Task SendGeneralBattleAsync(ClientSession session, RoleInfo role)
    {
        CountryWarGeneralStateInfo state = CountryWarGeneralHelper.Ensure(role, config);
        Protocol.s2cCountryWarGeneralBattle response = new();
        foreach (KeyValuePair<int, int> pair in state.Battle.OrderBy(item => item.Key))
            response.BattleList.Add(new Protocol.countryWarKeyValueProto { Key = pair.Key, Value = pair.Value });
        return SendAsync(session, 143, 11, response.ToByteArray());
    }

    /// <summary>按上阵武将属性回发总战力。</summary>
    /// <param name="session">目标会话。</param><param name="role">权威角色。</param>
    /// <returns>143/12的发送任务。</returns>
    private Task SendGeneralPowerAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, 143, 12,
            new Protocol.s2cCountryWarGeneralPower
            {
                TotalPower = (int)Math.Min(int.MaxValue, CountryWarGeneralHelper.TotalPower(role, config))
            }.ToByteArray());

    /// <summary>回发武将技能槽设置。</summary>
    /// <param name="session">目标会话。</param><param name="role">权威角色。</param>
    /// <returns>143/13的发送任务。</returns>
    private Task SendGeneralSkillAsync(ClientSession session, RoleInfo role)
    {
        CountryWarGeneralStateInfo state = CountryWarGeneralHelper.Ensure(role, config);
        Protocol.s2cCountryWarGeneralSkill response = new();
        foreach (KeyValuePair<int, int> pair in state.Skills.OrderBy(item => item.Key))
            response.SkillList.Add(new Protocol.countryWarKeyValueProto { Key = pair.Key, Value = pair.Value });
        return SendAsync(session, 143, 13, response.ToByteArray());
    }

    /// <summary>单个武将快照，客户端143/10按字段general解析。</summary>
    /// <param name="info">武将状态。</param><returns>回包主体。</returns>
    private static Protocol.s2cCountryWarGeneralSingle Single(CountryWarGeneralInfo info) => new()
    {
        General = new Protocol.countryWarGeneralProto
        {
            Id = info.Id, Star = info.Star, Level = info.Level, IsGet = info.IsGet ? 1 : 0
        }
    };
}
