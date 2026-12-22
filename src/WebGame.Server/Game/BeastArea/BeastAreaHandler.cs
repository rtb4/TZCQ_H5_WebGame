namespace WebGame.Server;

/// <summary>魂兽领域的 55 系协议：登录全量状态、战位解锁、战位升级与领域出战。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>登记魂兽领域请求；装备(55/4)、技能(55/6)未接通，保持不注册。</summary>
    private void RegisterBeastAreaHandlers()
    {
        RegisterBinary(55, 1, OpenBeastAreaWarPosAsync);
        RegisterBinary(55, 2, UpgradeBeastAreaWarPosAsync);
        RegisterBinary(55, 3, BreakThroughBeastAreaWarPosAsync);
        RegisterBinary(55, 5, DeployBeastAreaAsync);
    }

    /// <summary>处理领域突破（面板上的“升星”）：扣选中魂兽装备与货币，突破星级加一并回执。</summary>
    /// <param name="session">当前会话。</param><param name="body">c2sWarPosBreakthrough{warPos,repeated double uid} 包体。</param>
    /// <returns>候选提交与 55/2、55/1 回执完成的任务。</returns>
    private async Task BreakThroughBeastAreaWarPosAsync(ClientSession session, byte[] body)
    {
        int warPos = ProtoBody.ReadInt32(body, 1);
        long[] uids = [.. ProtoBody.ReadRepeatedDouble(body, 2).Select(value => (long)value)];
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
            BeastAreaHelper.BreakThrough(candidate, config, warPos, uids));
        await SendAsync(session, 55, BeastAreaHelper.WarPosMessage,
            BeastAreaHelper.WarPosMessageBody(role, warPos));
        await SendBeastAreaStateAsync(session, role);
    }

    /// <summary>处理战位解锁；本服全部战位默认解锁，因此只回执现状并补齐字典。</summary>
    /// <param name="session">当前会话。</param><param name="body">c2sWarPosOpen 包体。</param>
    /// <returns>候选提交与 55/2 回执完成的任务。</returns>
    private async Task OpenBeastAreaWarPosAsync(ClientSession session, byte[] body)
    {
        int warPos = ProtoBody.ReadInt32(body, 1);
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
            BeastAreaHelper.Open(candidate, config, warPos));
        await SendAsync(session, 55, BeastAreaHelper.WarPosMessage,
            BeastAreaHelper.WarPosMessageBody(role, warPos));
    }

    /// <summary>处理战位升级：扣 BeastAreaLvConfig 下一级 cost，等级加一并回执该战位。</summary>
    /// <param name="session">当前会话。</param><param name="body">c2sWarPosUpLv 包体。</param>
    /// <returns>候选提交与 55/2 回执完成的任务。</returns>
    private async Task UpgradeBeastAreaWarPosAsync(ClientSession session, byte[] body)
    {
        int warPos = ProtoBody.ReadInt32(body, 1);
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
            BeastAreaHelper.UpLevel(candidate, config, warPos));
        await SendAsync(session, 55, BeastAreaHelper.WarPosMessage,
            BeastAreaHelper.WarPosMessageBody(role, warPos));
    }

    /// <summary>处理领域出战：更新归属后同时刷新该战位与该领域的客户端状态。</summary>
    /// <param name="session">当前会话。</param><param name="body">c2sBeastAreaWar{warPos,id} 包体。</param>
    /// <returns>候选提交与 55/4、55/2 回执完成的任务。</returns>
    private async Task DeployBeastAreaAsync(ClientSession session, byte[] body)
    {
        int warPos = ProtoBody.ReadInt32(body, 1);
        int areaId = ProtoBody.ReadInt32(body, 2);
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
            BeastAreaHelper.Deploy(candidate, config, warPos, areaId));
        await SendAsync(session, 55, BeastAreaHelper.AreaInfoMessage, BeastAreaHelper.AreaInfoBody(role, areaId));
        await SendAsync(session, 55, BeastAreaHelper.WarPosMessage,
            BeastAreaHelper.WarPosMessageBody(role, warPos));
    }

    /// <summary>下发魂兽领域全量状态；登录必发，否则客户端 posMap 为空、所有战位都提示未解锁。</summary>
    /// <param name="session">接收状态的会话。</param><param name="role">权威角色快照。</param>
    /// <returns>55/1 发送任务。</returns>
    private Task SendBeastAreaStateAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, 55, BeastAreaHelper.DataMessage, BeastAreaHelper.DataBody(role, config));
}
