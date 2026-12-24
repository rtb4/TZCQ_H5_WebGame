namespace WebGame.Server;

/// <summary>
/// 神剑塔第十层的「拔剑」：把火龙神剑按客户端采集协议下发给玩家，并结算拔剑奖励。
/// </summary>
/// <remarks>
/// 客户端并不认识“剑塔通关”这个包，它只认 CollectionCC（系统号 1 = PackageID.Guanqia）：
/// 1/81 初始化采集物列表（数量 + 逐条 uid/monsterId/x/y）、1/82 新增、1/83 删除；
/// 玩家点采集物 → CollectionCC.moveToCollectionMon 走过去 → sendReqCollect(uid) 发 1/84，
/// 服务端回 1/84 [uid, 1, endTime] 后客户端走进度条，走完 sendEndCollect(uid) 发 1/86，
/// 收到 1/86 才弹出 SwordTowerExitTipsView（“恭喜您已成功拔出火龙神剑，即将退出副本：10s”）。
/// 采集实体完全由客户端按 1/81 的坐标与 MonstersConfig 模板本地创建（isCollection、血量100、不参战），
/// 所以服务端不需要、也不应该把它当普通怪刷出来。
/// </remarks>
public sealed partial class NetworkEngine
{
    /// <summary>登记拔剑的开始(1/84)与结束(1/86)请求。</summary>
    private void RegisterSwordTowerCollectHandlers()
    {
        // 客户端 CollectionCC.sendReqCollect(uid) → C1/84 带 uid。
        RegisterBinary(SwordTowerHelper.CollectionSystemId, 84, StartSwordTowerCollectAsync);
        // 进度条走完 CollectionCC.sendEndCollect(uid) → C1/86，回包即触发拔剑成功窗。
        RegisterBinary(SwordTowerHelper.CollectionSystemId, 86, EndSwordTowerCollectAsync);
    }

    /// <summary>
    /// 处理开始拔剑：核对是不是第十层那把剑、今天有没有已经拔过，然后把结束时刻回给客户端。
    /// 回包第二个字段为 0 时客户端会当成“取消采集”清掉进度，所以必须发 1。
    /// </summary>
    /// <param name="session">当前会话。</param><param name="body">C1/84 正文，首个 int 是采集物 uid。</param>
    /// <returns>1/84 发送完成的任务。</returns>
    private async Task StartSwordTowerCollectAsync(ClientSession session, byte[] body)
    {
        int uid = SwordTowerHelper.FirstInt(body);
        // 系统号 1 的采集协议被神剑塔与万界争锋城池共用；城池那侧已改为“到位即完成”，此处直接拒绝旧 uid。
        if (IsCityCollectUid(uid))
            throw new GameplayException("当前没有可以拔取的神剑。");
        RoleInfo role = roles.Get(session);
        if (!IsSwordTowerSwordScene(role, uid))
            throw new GameplayException("当前没有可以拔取的神剑。");
        if (SwordTowerHelper.HasSword(role))
            throw new GameplayException("您已成功通关，无法再次拔剑。");
        if (role.Hp <= 0)
            throw new GameplayException("角色死亡后不能拔剑。");
        int endTime = checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds() + SwordTowerHelper.SwordCollectSeconds);
        await SendAsync(session, SwordTowerHelper.CollectionSystemId, 84,
            SwordTowerHelper.Ints([uid, 1, endTime]));
    }

    /// <summary>
    /// 处理拔剑完成：发放 SwordTowerBaseConfig.bestReward（火龙神剑 381302）、登记当日已拔剑，
    /// 再依次摘掉采集物、回 1/86 触发成功窗、补 51/1 让面板变成已通关。
    /// </summary>
    /// <param name="session">当前会话。</param><param name="body">C1/86 正文，首个 int 是采集物 uid。</param>
    /// <returns>奖励、1/86、1/83 与 51/1 发送完成的任务。</returns>
    private async Task EndSwordTowerCollectAsync(ClientSession session, byte[] body)
    {
        int uid = SwordTowerHelper.FirstInt(body);
        if (IsCityCollectUid(uid))
        {
            await SendAsync(session, SwordTowerHelper.CollectionSystemId, 86, SwordTowerHelper.Ints([0]));
            return;
        }
        RoleInfo before = roles.Get(session);
        if (!IsSwordTowerSwordScene(before, uid))
            throw new GameplayException("拔剑状态已失效。");
        if (SwordTowerHelper.HasSword(before))
        {
            // 已经拔过：仍然回 1/86，避免客户端进度条卡在满格不动。
            await SendAsync(session, SwordTowerHelper.CollectionSystemId, 86, SwordTowerHelper.Ints([0]));
            return;
        }
        RewardInfo[] rewards = SwordTowerHelper.SwordRewards(config);
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            SwordTowerHelper.MarkSword(candidate);
            RewardHelper.Apply(candidate, config, rewards);
        });
        await SendItemChangesAsync(session, before, after);
        await SendAsync(session, SwordTowerHelper.CollectionSystemId, 86, SwordTowerHelper.Ints([0]));
        await SendAsync(session, SwordTowerHelper.CollectionSystemId, 83, SwordTowerHelper.Ints([uid]));
        (int layer, int score, int sword) = SwordTowerHelper.State(after, config);
        await SendAsync(session, SwordTowerHelper.PackageId, 1, SwordTowerHelper.Ints([layer, score, sword]));
        UIMessage.SendLogger($"神剑塔：第{layer}层拔剑成功，发放 " +
            string.Join('、', rewards.Select(reward => $"{reward.Id}×{reward.Count}")) + "。");
    }

    /// <summary>判断本次采集请求是否指向第十层那把火龙神剑。</summary>
    /// <param name="role">角色事实。</param><param name="uid">采集物编号。</param>
    /// <returns>位于十层且编号匹配时为真。</returns>
    private bool IsSwordTowerSwordScene(RoleInfo role, int uid) =>
        uid == SwordTowerHelper.SwordUid &&
        config.SwordTowerSwordMonsterId != 0 &&
        role.InstanceId == SwordTowerHelper.SwordLayer(config);
}
