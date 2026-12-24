namespace WebGame.Server;

/// <summary>
/// 万兽秘卷（710000/710001/710002）的切入链：秘卷没有任何useType/jumpUse字段，
/// 客户端只负责发3/8使用包，进图必须由服务端完成。此前服务端只扣卷不切图，
/// 实机表现为“点一下相当于在当前地图原地进入”，永远进不到31001/31002/31003。
/// 这里沿用旅行石的先离场再原子提交位置的方式，保证扣卷与落点同一次保存。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>秘卷使用后要进入的万兽荒原倍率秘境，档位来自ItemConfig.useArg[1]。</summary>
    private static readonly Dictionary<int, int> BeastScrollInstances = new()
    {
        [710000] = 31001, // 10倍爆率万兽秘卷
        [710001] = 31002, // 40倍爆率万兽秘卷
        [710002] = 31003  // 100倍爆率万兽秘卷
    };

    /// <summary>是否为万兽秘卷的使用入口商品。</summary>
    /// <param name="itemId">真实道具编号。</param>
    /// <returns>属于三档秘卷时返回true。</returns>
    private static bool IsBeastScroll(int itemId) => BeastScrollInstances.ContainsKey(itemId);

    /// <summary>扣除秘卷并把角色送入对应倍率秘境，离场、提交、入场与同步沿用既有链路。</summary>
    /// <param name="session">持有账号门的准确会话。</param>
    /// <param name="request">已解码的使用请求，只允许单档且没有自选项。</param>
    /// <returns>位置、道具、场景与背包同步全部完成的任务。</returns>
    private async Task UseBeastScrollAsync(ClientSession session, ItemUseRequest request)
    {
        int instanceId = BeastScrollInstances[request.ItemId];
        UIMessage.SendLogger($"万兽秘卷：收到使用请求 物品{request.ItemId} 目标实例{instanceId} 数量{request.Count}。");
        if (!config.IsOpenMap(instanceId, instanceId))
            throw new GameplayException("万兽秘境的场景尚未载入，物品已保留。");
        SceneInfo target = config.GetMap(instanceId, instanceId);
        (int x, int y) = MapEntryHelper.RandomEntry(target);
        if (!target.IsWalkable(x, y))
            throw new GameplayException("万兽秘境的入口落点不可通行，物品已保留。");
        RoleInfo before = roles.Get(session);
        // 先离场：旧场景实体不能在切图提交期间继续存在，也不能让失败请求留下双份实体。
        await LeaveSceneAsync(session, preserveFollowers: true);
        RoleInfo after;
        try
        {
            // 扣卷与落点同一候选保存，避免出现“卷没了但还在原地图”的半成品状态。
            after = await CommitGameplayAsync(session, candidate =>
            {
                itemUses.Use(candidate, request);
                candidate.InstanceId = target.InstanceId;
                candidate.MapId = target.SceneId;
                candidate.X = x;
                candidate.Y = y;
                candidate.Direction = 0;
                BuffHelper.RemoveOnMapChange(candidate);
                candidate.Combat.Effects.Clear();
                candidate.Combat.InstanceId = 0;
                candidate.Combat.MapId = 0;
                RoleAttrHelper.Recalculate(candidate, config);
            });
        }
        catch (SaveUncertainException)
        {
            throw;
        }
        catch
        {
            try { await EnterSceneAsync(session, before); }
            catch { session.Cancel(); }
            throw;
        }
        try
        {
            UIMessage.SendLogger($"万兽秘卷：扣卷并落点 {after.InstanceId}/{after.MapId} ({after.X},{after.Y})，开始入场。");
            await CleanupDragonDungeonAsync(session);
            await CleanupStrongerTreasureAsync(session);
            await CleanupAscensionRoadAsync(session);
            CleanupMainlandTrial(session);
            after = roles.Get(session);
            await EnterSceneAsync(session, after);
            await SendPkModeAsync(session, after);
            await SendBasicSkillsAsync(session, after);
            // 离场期间Ready=false，背包差异不会自动推送，入场后重发权威容器与使用次数。
            await SendInventoryAsync(session, after);
            await SendItemUseCountsAsync(session, after);
            await SendTasksAsync(session, after);
            UIMessage.SendLogger($"万兽秘卷：入场同步完成 {after.InstanceId}/{after.MapId}。");
        }
        catch
        {
            // 数据已提交，不能用旧快照补偿；重登会恢复已保存的落点与道具数量。
            session.Cancel();
            throw;
        }
    }
}
