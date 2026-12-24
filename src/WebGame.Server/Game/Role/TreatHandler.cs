namespace WebGame.Server;

/// <summary>NpcCC 的 0 系治疗协议：0/53 一键满血、0/54 清除治疗冷却，回执统一走 0/52。</summary>
/// <remarks>
/// 客户端 NpcCC（PackageID.Default）regNetMsg(52)=postInitTreatAndWashData，
/// 正文是三个 int：[treatTime, washTime, usedTreatNum]；
/// 治疗古树等 NPC 的“一键满血”按钮只发 0/53 空正文，血量变化靠 0/8 与 0/24 同步。
/// 服务端此前没有登记 0/53，点按钮没有任何回包，所以表现为“点了不回血”。
/// </remarks>
public sealed partial class NetworkEngine
{
    /// <summary>登记一键治疗与清除治疗冷却。</summary>
    private void RegisterTreatHandlers()
    {
        RegisterEmpty(0, 53, TreatAsync);
        RegisterEmpty(0, 54, CleanTreatCooldownAsync);
    }

    /// <summary>把生命与魔法回满并累计治疗次数，随后回执 0/52 与生命属性。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>候选提交、0/52 与属性通知完成的任务。</returns>
    private async Task TreatAsync(ClientSession session)
    {
        RoleInfo role = await CommitGameplayAsync(session, Treat);
        await SendTreatStateAsync(session, role);
        await NotifyVitalAttributesAsync(session, role);
    }

    /// <summary>清除治疗冷却，只改写冷却时间并回执，不改动生命与治疗次数。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>候选提交与 0/52 回执完成的任务。</returns>
    private async Task CleanTreatCooldownAsync(ClientSession session)
    {
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
            candidate.Game.Counters[WashTreatTimeKey] = 0);
        await SendTreatStateAsync(session, role);
    }

    /// <summary>在候选快照内执行治疗：死亡或已经满血满蓝时不下发变更。</summary>
    /// <param name="role">正在计算的候选角色。</param>
    private static void Treat(RoleInfo role)
    {
        if (role.Hp <= 0)
            throw new GameplayException("角色已死亡，无法接受治疗。");
        if (role.Hp >= role.HpMax && role.Mp >= role.MpMax)
            throw new GameplayException("生命和魔法已经恢复，无需治疗。");
        role.Hp = role.HpMax;
        role.Mp = role.MpMax;
        role.Game.Attributes[0] = role.Hp;
        role.Game.Attributes[1] = role.Mp;
        role.Game.Counters[TreatCountKey] = role.Game.Counters.GetValueOrDefault(TreatCountKey) + 1;
        // 一键满血本身不设冷却；治疗时间写成当前秒，客户端 timeDiff 立即为 0。
        role.Game.Counters[WashTreatTimeKey] = (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }

    /// <summary>下发 0/52 的三个必填 int，客户端据此刷新“治疗/CD”按钮。</summary>
    /// <param name="session">接收连接。</param><param name="role">权威角色快照。</param>
    /// <returns>0/52 发送完成的任务。</returns>
    private Task SendTreatStateAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, 0, 52, Integers(
            role.Game.Counters.GetValueOrDefault(WashTreatTimeKey),
            0,
            role.Game.Counters.GetValueOrDefault(TreatCountKey)));

    /// <summary>治疗时间计数键，对应 0/52 的第一个字段。</summary>
    private const string WashTreatTimeKey = "treat:time";

    /// <summary>累计治疗次数计数键，对应 0/52 的第三个字段。</summary>
    private const string TreatCountKey = "treat:count";
}
