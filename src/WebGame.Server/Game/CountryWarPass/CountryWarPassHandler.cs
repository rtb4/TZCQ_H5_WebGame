using Google.Protobuf;

namespace WebGame.Server;

/// <summary>固定客户端国战战令系统9的状态、免费领取与每日提示协议。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>登记战令领取和日标记两个实际客户端请求。</summary>
    private void RegisterCountryWarPassHandlers()
    {
        RegisterProtobuf(9, 84, CountryWarPassProtocol.CountryWarPassExpRewardRequest.Parser,
            HandleCountryWarPassClaimAsync, rejectUnknownFields: true);
        RegisterProtobuf(9, 85, CountryWarPassProtocol.CountryWarPassClientSetRequest.Parser,
            HandleCountryWarPassDayFlagAsync, rejectUnknownFields: true);
    }

    /// <summary>保存免费奖励及其奖励资源后回发完整位图。</summary>
    /// <param name="session">当前角色会话。</param><param name="request">round与等级列表。</param>
    /// <returns>同角色行领奖提交与S9/83状态。</returns>
    private async Task HandleCountryWarPassClaimAsync(ClientSession session,
        CountryWarPassProtocol.CountryWarPassExpRewardRequest request)
    {
        UIMessage.SendLogger($"9/84 战令领奖请求：round={request.Round} 等级={string.Join(",", request.LvList)}");
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
            CountryWarPassHelper.Claim(candidate, config, request.Round, request.LvList));
        await SendCountryWarPassStateAsync(session, role);
    }

    /// <summary>保存客户端每日提示状态并按原生字段回执。</summary>
    /// <param name="session">当前角色会话。</param><param name="request">必填dayFlag。</param>
    /// <returns>角色事实提交及S9/85。</returns>
    private async Task HandleCountryWarPassDayFlagAsync(ClientSession session,
        CountryWarPassProtocol.CountryWarPassClientSetRequest request)
    {
        RoleInfo role = await CommitGameplayAsync(session,
            candidate => CountryWarPassHelper.SetDayFlag(candidate, request.DayFlag));
        await SendAsync(session, 9, 85,
            new CountryWarPassProtocol.CountryWarPassClientSetResponse { DayFlag = role.Game.CountryWarPass.DayFlag }
                .ToByteArray());
    }

    /// <summary>发送完整战令状态，freeMark使用客户端32等级一段的位图编码。</summary>
    /// <param name="session">目标角色会话。</param><param name="role">权威角色。</param>
    /// <returns>S9/83发送任务。</returns>
    private Task SendCountryWarPassStateAsync(ClientSession session, RoleInfo role)
    {
        // 系统226尚未开放时不下发S9/83，避免客户端仅凭战令状态提前显示入口和红点。
        if (!role.Game.OpenSystems.Contains(226))
            return Task.CompletedTask;
        // 发包只投影状态，不能在保存流程外修改缓存中的权威角色。
        CountryWarPassStateInfo state = CountryWarPassHelper.Ensure(role.Clone(), config);
        CountryWarPassProtocol.CountryWarPassInfoResponse response = new()
        {
            Round = state.Round == 0 ? 1 : state.Round,
            Level = state.Season == 0 ? 1 : state.Level,
            Exp = state.Season == 0 ? 0 : state.Experience,
            EndTime = state.EndTime,
            StoryId = state.Story == 0 ? 1 : state.Story
        };
        foreach (IGrouping<int, int> group in state.FreeClaimed.Order()
                     .GroupBy(level => (level - 1) / 32 + 1))
        {
            long mask = group.Aggregate(0L, (bits, level) => bits | (1L << ((level - 1) % 32)));
            response.FreeMark.Add(new CountryWarPassProtocol.CountryWarPassKeyValueIntDouble
                { Key = group.Key, Value = mask });
        }
        // 至尊/统帅令位图同freeMark分段：客户端以supremeMark非空判定isBuySupreme。
        foreach (IGrouping<int, int> group in state.SupremeClaimed.Order()
                     .GroupBy(level => (level - 1) / 32 + 1))
        {
            long mask = group.Aggregate(0L, (bits, level) => bits | (1L << ((level - 1) % 32)));
            response.SupremeMark.Add(new CountryWarPassProtocol.CountryWarPassKeyValueIntDouble
                { Key = group.Key, Value = mask });
        }
        return SendAsync(session, 9, 83, response.ToByteArray());
    }

    /// <summary>保存后仅在战令事实变化时同步，客户端位图会整体替换旧状态。</summary>
    /// <param name="session">当前角色。</param><param name="before">保存前角色快照。</param>
    /// <param name="after">保存后角色快照。</param><returns>必要的S9/83及S9/85状态发送。</returns>
    private async Task SendCountryWarPassChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        CountryWarPassStateInfo old = before.Game.CountryWarPass;
        if (!after.Game.OpenSystems.Contains(226))
            return;
        CountryWarPassStateInfo current = CountryWarPassHelper.Ensure(after.Clone(), config);
        if (old.Season != current.Season || old.Story != current.Story || old.Round != current.Round ||
            old.PassCycle != current.PassCycle || old.PassStartTime != current.PassStartTime ||
            old.Level != current.Level || old.Experience != current.Experience || old.EndTime != current.EndTime ||
            !old.FreeClaimed.SetEquals(current.FreeClaimed) ||
            old.SupremeOwned != current.SupremeOwned ||
            !old.SupremeClaimed.SetEquals(current.SupremeClaimed) ||
            !before.Game.OpenSystems.Contains(226))
            await SendCountryWarPassStateAsync(session, after);
        if (old.DayFlagDay != current.DayFlagDay || old.DayFlag != current.DayFlag)
            await SendAsync(session, 9, 85,
                new CountryWarPassProtocol.CountryWarPassClientSetResponse { DayFlag = current.DayFlag }.ToByteArray());
    }
}
