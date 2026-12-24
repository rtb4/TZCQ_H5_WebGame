using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace WebGame.Server;

/// <summary>
/// 战魂殿遗址（32637/113006）原生 CollectionCC 采集协议（PackageID.Guanqia=1，非 Protobuf）：
/// 下行 S1/81 全量采集怪(uid,monsterId,x,y)、S1/83 删除 uid、S1/84 (uid,flag,endTime) 进度、S1/86 monsterId 结束提示；
/// 上行 C1/84 uid 开始采集（uid=0 取消，客户端 sendInts(84,uid)）、C1/86 uid 结束采集（客户端 sendEndsCollect）。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>角色在线采集场次，按 ActorId 归属；进入任何地图时先按旧场次下发 S83 清理，再按目标地图重建。</summary>
    private readonly ConcurrentDictionary<long, WarSoulCollectSession> warSoulCollectSessions = new();

    /// <summary>登记 CollectionCC 的采集请求与结束采集；均位于 Guanqia 系统 1，与切图 1/68 同系统。</summary>
    private void RegisterWarSoulCollectHandlers()
    {
        RegisterBinary(WarSoulCollectHelper.GuanqiaSystem, 84, RequestWarSoulCollectAsync);
        RegisterBinary(WarSoulCollectHelper.GuanqiaSystem, 86, EndWarSoulCollectAsync);
    }

    /// <summary>
    /// 进入场景后的采集列表同步（登录/切图/返回原图共用）：先删除本角色旧场次六个 uid（幂等清理客户端上张图残留），
    /// 目标为战魂殿遗址时创建新六点场次，主动下发原生 S1/81 全量并 S1/84(0,0,0) 清空中断标记。
    /// 客户端 CollectionCC 在 doInitCollectionMonData 只追加不清理旧 collectionMap，因此离场删除必须由服务端 S1/83 完成。
    /// </summary>
    private async Task SyncWarSoulCollectSceneAsync(ClientSession session, RoleInfo role)
    {
        if (warSoulCollectSessions.TryRemove(role.ActorId, out WarSoulCollectSession? previous))
        {
            foreach (WarSoulCollectPoint point in previous.Points)
                await SendAsync(session, WarSoulCollectHelper.GuanqiaSystem, 83, Integers(point.Uid));
        }
        if (!WarSoulCollectHelper.IsMap(role.InstanceId, role.MapId) ||
            !config.IsOpenMap(role.InstanceId, role.MapId))
            return;
        SceneInfo map = config.GetMap(role.InstanceId, role.MapId);
        WarSoulCollectSession state = WarSoulCollectHelper.CreateSession(config, map, role);
        warSoulCollectSessions[role.ActorId] = state;
        using GameByteWriter writer = new();
        List<WarSoulCollectPoint> active = state.ActivePoints.ToList();
        writer.Int(active.Count);
        foreach (WarSoulCollectPoint point in active)
        {
            writer.Int(point.Uid);
            writer.Int(point.MonsterId);
            writer.Int(point.X);
            writer.Int(point.Y);
        }
        await SendAsync(session, WarSoulCollectHelper.GuanqiaSystem, 81, writer.ToArray());
        await SendAsync(session, WarSoulCollectHelper.GuanqiaSystem, 84, Integers(0, 0, 0));
    }

    /// <summary>
    /// C1/84：uid=0 取消当前采集并回 S1/84(0,0,0)；uid&gt;0 校验活跃采集点后开始/幂等继续采集，
    /// 回 S1/84(uid,1,endTime)。endTime 为 UTC Unix 秒，客户端 CollectionCC.doReqCollect 存入 curCollectData(uid,endTime)。
    /// </summary>
    private async Task RequestWarSoulCollectAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("采集请求长度无效。");
        int uid = BinaryPrimitives.ReadInt32LittleEndian(body);
        RoleInfo role = roles.Get(session);
        if (!TryGetWarSoulCollectSession(role, out WarSoulCollectSession? state))
            throw new GameplayException("当前场景未找到可采集的神念。");
        if (uid == 0)
        {
            lock (state.Gate)
            {
                state.CurrentUid = 0;
                state.CurrentIndex = -1;
                state.CurrentEndUnix = 0;
            }
            await SendAsync(session, WarSoulCollectHelper.GuanqiaSystem, 84, Integers(0, 0, 0));
            return;
        }
        int endUnix;
        lock (state.Gate)
        {
            if (state.CurrentUid == uid && state.CurrentIndex >= 0)
            {
                // 同一采集请求重发幂等：不延长 deadline，不重复校验。
                endUnix = checked((int)state.CurrentEndUnix);
            }
            else
            {
                WarSoulCollectPoint? point = state.ActivePoints.FirstOrDefault(item => item.Uid == uid);
                if (point is null)
                    throw new GameplayException("当前场景未找到可采集的神念。");
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                state.CurrentUid = uid;
                state.CurrentIndex = point.Index;
                state.CurrentEndUnix = now + WarSoulCollectHelper.CollectSeconds;
                endUnix = checked((int)state.CurrentEndUnix);
            }
        }
        await SendAsync(session, WarSoulCollectHelper.GuanqiaSystem, 84, Integers(uid, 1, endUnix));
    }

    /// <summary>
    /// C1/86：校验当前采集 uid 与 deadline 后，在角色事务内发放对应神念物品（311218..311223 ×1，自动同步背包与获得提示），
    /// 成功后从场次移除该点，下发 S1/83 删除该采集怪并 S1/86 monsterId 触发客户端 WarSoulCollectProPanel 提示。
    /// 事务失败会清除结算占位，保留当前采集点与 deadline 供客户端重试。
    /// </summary>
    private async Task EndWarSoulCollectAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("结束采集请求长度无效。");
        int uid = BinaryPrimitives.ReadInt32LittleEndian(body);
        RoleInfo role = roles.Get(session);
        if (!TryGetWarSoulCollectSession(role, out WarSoulCollectSession? state))
            throw new GameplayException("当前场景无法采集神念。");
        WarSoulCollectPoint point;
        lock (state.Gate)
        {
            if (state.CurrentUid != uid || state.CurrentIndex < 0 || state.CompletingIndex >= 0)
                throw new GameplayException("当前未处于采集状态。");
            point = state.Points.FirstOrDefault(item => item.Index == state.CurrentIndex && item.Uid == uid)
                ?? throw new GameplayException("当前未处于采集状态。");
            if (state.RemovedIndexes.Contains(point.Index))
                throw new GameplayException("当前未处于采集状态。");
            if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() < state.CurrentEndUnix)
                throw new GameplayException("采集尚未完成。");
            state.CompletingIndex = point.Index;
        }
        try
        {
            await CommitGameplayAsync(session, candidate =>
            {
                if (!WarSoulCollectHelper.IsMap(candidate.InstanceId, candidate.MapId))
                    throw new GameplayException("当前场景无法采集神念。");
                RewardHelper.Apply(candidate, config, [new RewardInfo(1, point.ItemId, 1)]);
            });
        }
        catch
        {
            lock (state.Gate)
            {
                if (state.CompletingIndex == point.Index)
                    state.CompletingIndex = -1;
            }
            throw;
        }
        lock (state.Gate)
        {
            state.CompletingIndex = -1;
            state.RemovedIndexes.Add(point.Index);
            if (state.CurrentUid == uid && state.CurrentIndex == point.Index)
            {
                state.CurrentUid = 0;
                state.CurrentIndex = -1;
                state.CurrentEndUnix = 0;
            }
        }
        await SendAsync(session, WarSoulCollectHelper.GuanqiaSystem, 83, Integers(point.Uid));
        await SendAsync(session, WarSoulCollectHelper.GuanqiaSystem, 86, Integers(point.MonsterId));
    }

    /// <summary>读取角色当前战魂殿遗址场次；不在本图、无会话或场次与位置不符时返回 false。</summary>
    private bool TryGetWarSoulCollectSession(RoleInfo role, [NotNullWhen(true)] out WarSoulCollectSession? state)
    {
        state = null;
        if (!WarSoulCollectHelper.IsMap(role.InstanceId, role.MapId))
            return false;
        if (!warSoulCollectSessions.TryGetValue(role.ActorId, out WarSoulCollectSession? found) ||
            found.InstanceId != role.InstanceId || found.SceneId != role.MapId)
            return false;
        state = found;
        return true;
    }
}
