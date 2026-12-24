namespace WebGame.Server;

/// <summary>阴阳觉醒（旧称盘古神装觉醒）的 4 系 142/143/144 协议。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>登记阴阳觉醒请求；登录时客户端 initLogin 会自己发 4/142 取全量。</summary>
    private void RegisterTwinAwakingHandlers()
    {
        RegisterEmpty(TwinAwakingHelper.SystemId, TwinAwakingHelper.InfoMessage,
            session => SendTwinAwakingInfoAsync(session, roles.Get(session)));
        RegisterBinary(TwinAwakingHelper.SystemId, TwinAwakingHelper.AwakeMessage, AwakeTwinAsync);
        RegisterBinary(TwinAwakingHelper.SystemId, TwinAwakingHelper.InputMessage, InputTwinAsync);
    }

    /// <summary>回执全部部位的太阴/太阳觉醒状态与材料投入位图。</summary>
    /// <param name="session">当前会话。</param><param name="role">已加载角色。</param>
    /// <returns>4/142 发送完成的任务。</returns>
    private async Task SendTwinAwakingInfoAsync(ClientSession session, RoleInfo role)
    {
        // 早期位图按 bit(1起段号) 写入，客户端按 bit(0起) 读，会显示成“段2已投入、段1未投入”。
        // 这里在第一次取全量时把旧数据右移一位归一，之后按新口径读写。
        if (TwinAwakingHelper.NeedsMarkMigration(role))
            role = await CommitGameplayAsync(session, candidate =>
                TwinAwakingHelper.MigrateMarks(candidate, config));
        await SendAsync(session, TwinAwakingHelper.SystemId, TwinAwakingHelper.InfoMessage,
            TwinAwakingHelper.InfoBody(role, config));
    }

    /// <summary>处理觉醒：扣齐未投入的材料、记录觉醒并回执该部位该侧。</summary>
    /// <param name="session">当前会话。</param>
    /// <param name="body">c2sTwinAwaking{pos=1,side=2} 包体。</param>
    /// <returns>候选提交与 4/143 回执完成的任务。</returns>
    private async Task AwakeTwinAsync(ClientSession session, byte[] body)
    {
        int pos = ProtoBody.ReadInt32(body, 1);
        int side = ProtoBody.ReadInt32(body, 2);
        await CommitGameplayAsync(session, candidate =>
            TwinAwakingHelper.Awake(candidate, config, pos, side));
        await SendAsync(session, TwinAwakingHelper.SystemId, TwinAwakingHelper.AwakeMessage,
            TwinAwakingHelper.AwakeBody(pos, side));
    }

    /// <summary>处理单段材料投入：扣除该段成本并回执最新位图。</summary>
    /// <param name="session">当前会话。</param>
    /// <param name="body">c2sTwinAwakingInput{pos=1,side=2,index=3} 包体。</param>
    /// <returns>候选提交与 4/144 回执完成的任务。</returns>
    private async Task InputTwinAsync(ClientSession session, byte[] body)
    {
        int pos = ProtoBody.ReadInt32(body, 1);
        int side = ProtoBody.ReadInt32(body, 2);
        int index = ProtoBody.ReadInt32(body, 3);
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
            TwinAwakingHelper.Input(candidate, config, pos, side, index));
        await SendAsync(session, TwinAwakingHelper.SystemId, TwinAwakingHelper.InputMessage,
            TwinAwakingHelper.InputBody(pos, side, index, TwinAwakingHelper.InputMark(role, pos, side)));
    }
}
