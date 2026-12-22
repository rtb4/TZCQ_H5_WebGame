using Google.Protobuf;

namespace WebGame.Server;

/// <summary>
/// 封神圣界（PackageID.Sacred=63）通关结算下发。
/// 客户端 SacredFbCC 注册 regPb(3, postSacredResult)，SacredResultData.parse 读取
/// fbId/leftCount/totalCount/rewards，leftCount==0 时自动打开 SacredFbResultWin 结算窗口并退出副本。
/// 守护者全灭由 CombatAttackHandler 检测，服务端在此提交配置奖励并推送结果包。
/// 挑战请求仍由客户端适配层改走已有 1/68 入图，无需注册 63/2。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>守护者全灭时结算一次圣界并发通关结果包，驱动客户端弹结算并退出。</summary>
    /// <param name="session">持账号门的攻击会话。</param>
    /// <param name="fbId">圣界副本号 26401~26405。</param>
    /// <param name="total">守护者总数。</param>
    /// <returns>奖励提交与结果包发送完成的任务。</returns>
    private async Task SettleSacredFbAsync(ClientSession session, int fbId, int total)
    {
        string settledKey = HolyRealmMapHelper.SettledKey(fbId);
        // 幂等只能用入图时清零的 Counters[settledKey]：圣界是可重复每日挑战，
        // 若用 operationKey 会把settled键永久写进 Game.Claims，第二次及以后挑战
        // 被 CommitGameplayAsync 的 Claims.Contains 判重直接跳过，表现为"挑战奖励不发放"。
        // 本场全灭可能由守护者重生后再次击杀触发多次，故在事务内按本次进度键防重复。
        await CommitGameplayAsync(session, role =>
        {
            if (role.Game.Counters.GetValueOrDefault(settledKey) > 0)
                return;
            foreach (RewardInfo reward in HolyRealmMapHelper.Rewards(config, fbId))
                RewardHelper.Apply(role, config, [reward]);
            role.Game.Counters[settledKey] = 1;
        });

        // rewards 留空：客户端 SacredResultData.parse 会自行 concat SacredCondConfig.rewards，
        // 这里再发会重复显示；实际道具已由上面的权威事务发放并同步。
        SacredFbProtocol.s2cSacredResult result = new()
        {
            FbId = fbId,
            LeftCount = 0,
            TotalCount = total
        };
        await SendAsync(session, 63, 3, result.ToByteArray());
        // 原生SacredFbCC通关窗口依赖iTimer三秒后发1/4；本地客户端偶发被界面遮挡时
        // 由服务端角色时钟补一层兜底，只处理仍在本次圣界内的当前连接。
        session.SacredAutoExitAt = Environment.TickCount64 + 4000;
    }

    /// <summary>通关结算后四秒仍未离图时由服务端退出圣界，避免只靠客户端计时器。</summary>
    /// <param name="session">持账号门的当前连接。</param>
    /// <returns>仍在圣界时退出完成的任务。</returns>
    private async Task AdvanceSacredAutoExitAsync(ClientSession session)
    {
        long due = session.SacredAutoExitAt;
        if (due == 0) return;
        if (Environment.TickCount64 < due) return;
        session.SacredAutoExitAt = 0;
        RoleInfo role = roles.Peek(session);
        if (!HolyRealmMapHelper.IsMap(role.InstanceId, role.MapId)) return;
        await ExitDragonDungeonAsync(session);
    }
}
