using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>实现玩家物品落地并把完整实例快照交给场景拾取。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>扣除主包或乾坤袋实例；未绑定可交易物品保存成功后才发布场景地物。</summary>
    /// <param name="session">当前角色会话。</param><param name="bag">来源容器，仅支持1或8。</param>
    /// <param name="uid">真实物品实例编号。</param><param name="count">落地数量。</param>
    /// <returns>候选保存与场景同步完成的任务。</returns>
    private async Task DropPlayerItemAsync(ClientSession session, int bag, long uid, int count)
    {
        RoleInfo before = roles.Get(session);
        if (bag is not (1 or 8))
            throw new GameplayException("仅支持从主背包或乾坤袋丢弃物品。物品已保留。");
        ItemInfo source = before.Game.Items.FirstOrDefault(item => item.Uid == uid && item.BagType == bag &&
            item.EquipSlot < 0) ?? throw new GameplayException("物品不存在，物品已保留。");
        if (count <= 0 || count > source.Count)
            throw new GameplayException("丢弃数量无效，物品已保留。");
        JsonElement entry = BagHelper.ItemConfig(config, source.ItemId);
        JsonElement description = config.Table("ItemDescConfig").GetProperty(
            entry.GetProperty("descIndex").GetInt32().ToString(CultureInfo.InvariantCulture));
        if (description.GetProperty("type").GetInt32() == 74)
            throw new GameplayException("该物品不可丢弃。");
        bool hasDeal = description.TryGetProperty("deal", out JsonElement deals);
        bool canDrop = hasDeal && deals.EnumerateArray().Any(value => value.GetInt32() == 1);
        if (!canDrop && hasDeal && deals.EnumerateArray().Any(value => value.GetInt32() == 7))
            throw new GameplayException("该物品不可销毁。");
        // 客户端安全区按真实区域格校验，不能按地图名或副本类型推断。
        JsonElement area = config.GetMap(before.InstanceId, before.MapId).Area;
        if (area.TryGetProperty("safeArea", out JsonElement safeArea) &&
            safeArea.EnumerateArray().Any(point => point.GetProperty("posX").GetInt32() == before.X &&
                point.GetProperty("posY").GetInt32() == before.Y))
            throw new GameplayException("安全区域内不能丢弃物品。");

        bool publish = canDrop && !source.Bind;
        GroundItemInfo? ground = null;
        if (publish)
        {
            SemaphoreSlim gate = CombatGate(before.InstanceId, before.MapId, SceneOwnerActorId(before));
            await gate.WaitAsync();
            try
            {
                SceneInfo map = config.GetMap(before.InstanceId, before.MapId);
                HashSet<(int X, int Y)> occupied = SceneOccupiedCells(before.InstanceId, before.MapId,
                    SceneOwnerActorId(before));
                (int X, int Y)[] locations = EnumerateDropPositions(map, before.X, before.Y)
                    .Where(position => !occupied.Contains(position)).Take(1).ToArray();
                if (locations.Length == 0)
                    throw new GameplayException("附近没有可用的地面位置，物品已保留。");
                (int X, int Y) location = locations[0];
                ItemInfo payload = source.Clone();
                payload.Count = count;
                ground = new GroundItemInfo
                {
                    Uid = checked((int)Interlocked.Increment(ref nextGroundId)),
                    SceneId = before.MapId, InstanceId = before.InstanceId,
                    SceneOwnerActorId = SceneOwnerActorId(before), ItemId = source.ItemId,
                    X = location.X, Y = location.Y, ActorId = before.ActorId,
                    ProtectUntil = 0,
                    ExpireAt = Environment.TickCount64 + config.Combat.DropLifetimeSeconds * 1000L,
                    Reserved = true, Published = false, SettlementActorId = before.ActorId,
                    Payload = payload
                };
                ground.SettlementClaim = $"player-drop:{combatRunId}:{ground.Uid}";
                if (!TryAddGroundItem(ground))
                    throw new InvalidOperationException("地面物品编号重复。");
                playerDrops.GetOrAdd((ground.InstanceId, ground.SceneId, ground.SceneOwnerActorId), _ => new())
                    [ground.Uid] = ground;
            }
            finally { gate.Release(); }
        }

        try
        {
            await CommitGameplayAsync(session, candidate =>
            {
                if (publish && !candidate.Game.Claims.Add(ground!.SettlementClaim))
                    throw new GameplayException("该丢弃请求已处理。");
                BagHelper.Remove(candidate, uid, count);
            });
        }
        catch (SaveUncertainException)
        {
            // 结果不明时保留全局预留但不发布，避免重试生成第二个地物。
            if (ground is not null) StartPlayerDropExpiry(ground);
            throw;
        }
        catch
        {
            if (ground is not null)
            {
                RemoveGroundItem(ground.Uid);
                if (playerDrops.TryGetValue((ground.InstanceId, ground.SceneId, ground.SceneOwnerActorId),
                    out var drops))
                    drops.TryRemove(ground.Uid, out _);
            }
            throw;
        }
        if (ground is null)
            return;
        SemaphoreSlim publishGate = CombatGate(ground.InstanceId, ground.SceneId, ground.SceneOwnerActorId);
        await publishGate.WaitAsync();
        try
        {
            ground.Published = true;
        }
        finally { publishGate.Release(); }
        try { await BroadcastCombatAsync(before, 1, 72, DropState([ground])); }
        finally
        {
            // 新增通知先于开放拾取，防止并发拾取的删除消息反而先到达客户端。
            await publishGate.WaitAsync();
            try { ground.Reserved = false; }
            finally { publishGate.Release(); }
            StartPlayerDropExpiry(ground);
        }
    }

    /// <summary>登记单个地物生命周期任务，正常完成或取消后移除任务登记。</summary>
    /// <param name="ground">已提交或等待确认的玩家地物。</param>
    private void StartPlayerDropExpiry(GroundItemInfo ground)
    {
        Task expiry = ExpirePlayerDropAsync(ground);
        playerDropExpiryTasks[ground.Uid] = expiry;
        _ = expiry.ContinueWith(completed =>
            playerDropExpiryTasks.TryRemove(ground.Uid, out Task? removed),
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    /// <summary>按原始配置寿命等待单个玩家地物到期，避免依赖怪物时钟或全服扫描。</summary>
    /// <param name="item">已发布地物。</param><returns>到期清理完成的任务。</returns>
    private async Task ExpirePlayerDropAsync(GroundItemInfo item)
    {
        // 只观察自身实例；结果待确认时短周期复验，正常状态直接等待自身截止时间。
        try
        {
            while (!playerDropStop.IsCancellationRequested && groundItems.ContainsKey(item.Uid))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(item.Reserved ? 1000 :
                    Math.Max(1, item.ExpireAt - Environment.TickCount64)), playerDropStop.Token);
                bool removed = false, published = false;
                SemaphoreSlim gate = CombatGate(item.InstanceId, item.SceneId, item.SceneOwnerActorId);
                await gate.WaitAsync(playerDropStop.Token);
                try
                {
                    if (!groundItems.ContainsKey(item.Uid)) return;
                    if (item.SettlementInFlight) continue;
                    if (item.Reserved)
                    {
                        RoleInfo? confirmed = ConfirmedSettlementRole(item.SettlementActorId);
                        if (confirmed is null) continue;
                        bool saved = confirmed.Game.Claims.Contains(item.SettlementClaim);
                        if (!item.Published && saved)
                        {
                            item.Published = true;
                            published = true;
                        }
                        else if (!item.Published || saved)
                            removed = true;
                        else
                            item.Reserved = false;
                    }
                    if ((!item.Reserved || published) && item.ExpireAt <= Environment.TickCount64)
                        removed = true;
                    if (removed)
                    {
                        RemoveGroundItem(item.Uid);
                        if (playerDrops.TryGetValue((item.InstanceId, item.SceneId, item.SceneOwnerActorId), out var drops))
                            drops.TryRemove(item.Uid, out _);
                    }
                }
                finally { gate.Release(); }
                if (removed)
                {
                    if (item.Published)
                        await BroadcastCombatAsync(item.InstanceId, item.SceneId, 1, 73, RemoveDrops([item.Uid]),
                            ownerActorId: item.SceneOwnerActorId);
                    return;
                }
                if (published)
                {
                    try
                    {
                        await BroadcastCombatAsync(item.InstanceId, item.SceneId, 1, 72, DropState([item]),
                            ownerActorId: item.SceneOwnerActorId);
                    }
                    finally
                    {
                        await gate.WaitAsync();
                        try { item.Reserved = false; }
                        finally { gate.Release(); }
                    }
                }
            }
        }
        catch (OperationCanceledException) when (playerDropStop.IsCancellationRequested) { }
    }

    /// <summary>取消并等待全部玩家地物寿命任务，确保停服最终保存后不再触碰状态。</summary>
    /// <returns>所有独立到期任务退出后的完成任务。</returns>
    private async Task StopPlayerDropTasksAsync()
    {
        playerDropStop.Cancel();
        await Task.WhenAll(playerDropExpiryTasks.Values);
    }
}
