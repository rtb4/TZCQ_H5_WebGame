namespace WebGame.Server;

/// <summary>
/// 天罚殿的登录状态推送、悬赏领取与专属入场。协议全部取自固定客户端系统1（Guanqia）：
/// 下行135（剩余次数/悬赏层/悬赏状态）、上行136（领取悬赏）。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>绑定天罚殿的悬赏领取入口。</summary>
    private void RegisterSmiteTempleHandlers()
    {
        // TianFaDianCC.sendBountyAward → sendPb(136, {})，空包不携带层号。
        RegisterEmpty(1, SmiteTempleHelper.BountyMessage, ClaimSmiteTempleBountyAsync);
    }

    /// <summary>下发剩余次数与悬赏层状态；客户端面板 updateList 依赖该包才有的 tianFaDianData。</summary>
    /// <param name="session">当前会话。</param><param name="role">已提交角色。</param>
    /// <returns>1/135 发送完成的任务。</returns>
    private Task SendSmiteTempleStateAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, SmiteTempleHelper.SystemId, SmiteTempleHelper.InfoMessage,
            SmiteTempleHelper.Info(role, config));

    /// <summary>领取当日悬赏并按层配置入包，随后回推状态使按钮变为已领取。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>1/136 及随后状态推送完成的任务。</returns>
    private async Task ClaimSmiteTempleBountyAsync(ClientSession session)
    {
        await CommitGameplayAsync(session, role =>
        {
            SmiteTempleHelper.ClaimBounty(role, config);
            // 悬赏计数是神龙启示录99/9「领取1次天罚殿悬赏」的事实来源，同事务内刷新任务。
            TaskHelper.Refresh(role, config);
        });
        await SendSmiteTempleStateAsync(session, roles.Get(session));
    }

    /// <summary>天罚殿专属入场：复验层号与当日次数，扣次后按公共副本传送。</summary>
    /// <param name="session">持账号门的会话。</param><param name="target">目标场景。</param>
    /// <param name="condition">客户端条件组编号。</param>
    /// <returns>属于天罚殿并已完成入场时为真。</returns>
    private async Task<bool> TryEnterSmiteTempleAsync(ClientSession session, SceneInfo target, int condition)
    {
        int layer = SmiteTempleHelper.LayerOf(config, target.InstanceId);
        if (layer <= 0 || !SmiteTempleHelper.IsMap(config, target.InstanceId, target.SceneId))
            return false;
        RoleInfo before = roles.Get(session);
        MapEntryHelper.ValidateEntry(config, before, target, condition);
        // 已在该层时由通用同图逻辑处理，不能重复扣次数。
        if (before.InstanceId == target.InstanceId && before.MapId == target.SceneId)
            return false;
        await CommitGameplayAsync(session, candidate =>
        {
            if (!SmiteTempleHelper.Consume(candidate, config, layer))
                throw new GameplayException("今日天罚殿归属次数不足。");
            // 归属累计是99/9「获得1次天罚殿BOSS归属」的事实来源，扣次后同事务回填进度。
            TaskHelper.Refresh(candidate, config);
        });
        await TransferSceneAsync(session, target, false, SmiteTempleHelper.Landing(target));
        await SendSmiteTempleStateAsync(session, roles.Get(session));
        return true;
    }
}
