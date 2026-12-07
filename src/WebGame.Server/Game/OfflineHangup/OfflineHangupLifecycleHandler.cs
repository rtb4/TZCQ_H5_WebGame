using System.Collections.Concurrent;

namespace WebGame.Server;

/// <summary>持久离线池的准入扫描；扫描不推进战斗，真实动作由角色实例时钟负责。</summary>
public sealed partial class NetworkEngine
{
    private readonly ConcurrentDictionary<int, OfflineHangupInfo> offlineHangupPool = [];
    private readonly ConcurrentDictionary<Guid, OfflineRobotRuntime> offlineRobots = [];
    private CancellationTokenSource? offlineHangupStop;
    private Task offlineHangupScanTask = Task.CompletedTask;

    /// <summary>恢复持久池并启动唯一30秒扫描，不把上次Running状态解释为已执行战斗。</summary>
    /// <param name="cancellationToken">宿主启动取消令牌。</param>
    /// <returns>权威池恢复完成；扫描任务由停止路径观察。</returns>
    private async Task StartOfflineHangupAsync(CancellationToken cancellationToken = default)
    {
        if (offlineHangupStop is not null) throw new InvalidOperationException("离线池已经启动。");
        List<OfflineHangupInfo> restored = await Task.Run(() => repository.GetOfflineHangups(settings.ServerId),
            cancellationToken);
        foreach (OfflineHangupInfo record in restored)
        {
            if (record.AccountId <= 0 || record.ActorId <= 0 || record.Generation < 0 ||
                record.ServerId != settings.ServerId || record.OfflineAtUnixSeconds <= 0 ||
                record.Status is not ("Waiting" or "Running" or "Paused"))
                throw new InvalidDataException("离线机器人池记录无效。");
            PublishOfflineHangup(record);
        }
        offlineHangupStop = new CancellationTokenSource();
        offlineHangupScanTask = RunOfflineHangupScanAsync(offlineHangupStop.Token);
    }

    /// <summary>停止准入并取消所有机器人，在账号门外等待准确会话完成清理。</summary>
    /// <returns>扫描与机器人在途任务全部结束。</returns>
    private async Task StopOfflineHangupAsync()
    {
        CancellationTokenSource? stop = offlineHangupStop;
        if (stop is null) return;
        stop.Cancel();
        List<Exception> failures = [];
        try
        {
            // 扫描故障仍须取消并等待机器人，不能让失败的停止过程遗留角色时钟。
            await CompleteShutdownStepAsync(() => offlineHangupScanTask, failures);
            ClientSession[] robots = connections.Values.Where(session => session.IsOfflineRobot).ToArray();
            foreach (ClientSession session in robots) session.Cancel();
            await CompleteShutdownStepAsync(() => Task.WhenAll(robots.Select(session =>
                EndSessionAsync(session, false))), failures);
        }
        finally
        {
            offlineRobots.Clear();
            offlineHangupPool.Clear();
            stop.Dispose();
            offlineHangupStop = null;
        }
        if (failures.Count > 0)
            throw new AggregateException("离线池停止存在故障，扫描与机器人均已尝试结束。", failures);
    }

    /// <summary>串行扫描候选账号，单账号失败不影响其他账号，取消不产生新准入。</summary>
    /// <param name="token">扫描停止令牌。</param><returns>取消后等待当前准入完成的任务。</returns>
    private async Task RunOfflineHangupScanAsync(CancellationToken token)
    {
        using PeriodicTimer timer = new(TimeSpan.FromSeconds(30));
        try
        {
            do
            {
                foreach (int accountId in offlineHangupPool.Keys.Order())
                {
                    if (token.IsCancellationRequested || stopping) return;
                    try { await TryStartOfflineRobotAsync(accountId, token); }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
                    catch (Exception ex)
                    {
                        UIMessage.SendLogger($"离线账号 {accountId} 准入暂缓：{ex.GetType().Name}，{ex.Message}");
                    }
                }
            } while (await timer.WaitForNextTickAsync(token));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    /// <summary>在账号门内重新核对真人、资格与权威角色，然后创建共享地图中的准确机器人会话。</summary>
    /// <param name="accountId">待检查账号。</param><param name="token">准入取消令牌。</param>
    /// <returns>本次准入和入场完成；没有资格时仅保留等待事实。</returns>
    private async Task TryStartOfflineRobotAsync(int accountId, CancellationToken token)
    {
        ClientSession? created = null;
        bool failed = false;
        SemaphoreSlim gate = AccountGate(accountId);
        await gate.WaitAsync(token);
        try
        {
            if (stopping || token.IsCancellationRequested || accounts.ContainsKey(accountId) ||
                !offlineHangupPool.TryGetValue(accountId, out OfflineHangupInfo? current))
                return;
            // 旧退出联合事务未完成时不能启动下一代；确认后重新读取可能已更新的池代数。
            SaveAccount(accountId);
            if (!offlineHangupPool.TryGetValue(accountId, out current))
                return;
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            // 检查事实同样先落库再发布；没有准确会话的历史Running不代表正在补算战斗。
            current = current.Clone();
            current.LastCheckedAtUnixSeconds = now;
            if (current.Status == "Running") current.Status = "Waiting";
            repository.UpsertOfflineHangup(current);
            PublishOfflineHangup(current);
            if (now - current.OfflineAtUnixSeconds < OfflineHangupHelper.WaitingSeconds) return;
            // DB读取失败不能降级为空角色，缓存中的未保存状态仍具有优先权。
            RoleInfo? role = roles.Merge(accountId, repository.GetRoles(accountId, settings.ServerId))
                .SingleOrDefault(value => value.ActorId == current.ActorId);
            if (role is null || !OfflineHangupHelper.Eligible(role)) return;
            RoleAttrHelper.Recalculate(role, config);
            if (stopping || token.IsCancellationRequested) return;
            bool timeFull = role.Game.OfflineHangup.AccumulatedSeconds >=
                OfflineHangupHelper.MaximumSeconds(role, config);
            if (!timeFull && role.Game.OfflineHangup.Items.Count >= OfflineHangupHelper.Capacity)
            {
                // 恢复的满格收益先按原设置试算；成功仍沿同一角色行提交，不提前发布内存候选。
                RoleInfo probe = role.Clone();
                if (AutoConvertOfflineItems(probe))
                    role = await CommitCountryWarRoleAsync(accountId, role.ActorId,
                        AutoConvertOfflineItemsForCommit);
            }
            if (timeFull || role.Game.OfflineHangup.Items.Count >= OfflineHangupHelper.Capacity)
            {
                current.Status = "Paused";
                repository.UpsertOfflineHangup(current);
                PublishOfflineHangup(current);
                return;
            }
            SceneInfo? map = OfflineHangupHelper.LatestMap(role, config);
            if (map is null) return;
            OfflineHangupInfo running = current.Clone();
            running.Generation = checked(current.Generation + 1);
            running.BatchId = Guid.NewGuid().ToString("N");
            running.Status = "Running";
            running.LastCheckedAtUnixSeconds = now;
            repository.UpsertOfflineHangup(running);
            PublishOfflineHangup(running);
            created = new ClientSession
            {
                AccountId = accountId, ActorId = role.ActorId, Generation = running.Generation,
                LoginAt = now
            };
            // 与真人认证和关服共用短准入锁，任何实例都不能逃过停止快照。
            lock (admission)
            {
                if (stopping || token.IsCancellationRequested || accounts.ContainsKey(accountId))
                    throw new OperationCanceledException("离线准入已取消。");
                accounts[accountId] = created;
                connections[created.Id] = created;
            }
            role = roles.Attach(role, created);
            offlineRobots[created.Id] = new OfflineRobotRuntime();
            await CommitGameplayAsync(created, candidate =>
            {
                candidate.Game.OfflineHangup.BatchId = running.BatchId;
                candidate.Game.OfflineHangup.StartedAtUnixSeconds = now;
                candidate.Game.OfflineHangup.Paused = false;
                candidate.Game.OfflineHangup.PauseReason = "";
                candidate.Game.AutoPlay.OfflineMaps = [map.InstanceId];
            }, notify: false);
            if (role.Hp <= 0)
            {
                SceneInfo town = config.GetMap(50003, 7003);
                await CommitGameplayAsync(created, candidate =>
                {
                    candidate.InstanceId = town.InstanceId; candidate.MapId = town.SceneId;
                    candidate.X = town.BornX; candidate.Y = town.BornY;
                    candidate.Hp = candidate.HpMax; candidate.Mp = candidate.MpMax;
                }, notify: false);
            }
            role = roles.Get(created);
            if (role.InstanceId != map.InstanceId || role.MapId != map.SceneId)
            {
                // Transfer自身负责保存后入场，直接沿普通入口校验后的目标执行。
                await TransferSceneAsync(created, map, false);
            }
            else await EnterSceneAsync(created, role);
            StartRoleTimer(created);
            NotifyOnline();
        }
        catch
        {
            failed = true;
            if (created is not null)
                created.InputStop.Cancel();
            throw;
        }
        finally
        {
            gate.Release();
            // 清理统一入口会等待账号门，释放后再等待，失败准入不能遗留后台清理任务。
            if (failed && created is not null) await FinishFailedOfflineAdmissionAsync(created);
        }
    }

    /// <summary>观察失败准入的清理异常，防止新实例残留在连接或账号缓存。</summary>
    /// <param name="session">准入失败的准确机器人。</param><returns>统一退出完成的任务。</returns>
    private async Task FinishFailedOfflineAdmissionAsync(ClientSession session)
    {
        try { await EndSessionAsync(session, false); }
        catch (Exception ex) { UIMessage.SendLogger($"离线准入清理暂缓：{ex.GetType().Name}，{ex.Message}"); }
    }

    /// <summary>生成真人离线登记候选，由主生命周期与角色行在同一事务保存后再发布。</summary>
    /// <param name="role">刚刚完成真人离线变更的角色候选。</param><returns>新的等待记录。</returns>
    private OfflineHangupInfo RecordOfflineHangup(RoleInfo role) => new()
    {
        ServerId = settings.ServerId, AccountId = role.AccountId, ActorId = role.ActorId,
        OfflineAtUnixSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        Generation = checked(OfflineHangupGeneration(role.AccountId) + 1),
        LastCheckedAtUnixSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
    };

    /// <summary>为准确代数生成机器人退出池候选，不重置真人原离线时间或补算收益。</summary>
    /// <param name="session">准确机器人会话。</param><param name="role">当前已确认角色。</param>
    /// <returns>仍属于本代的更新记录；旧机器人返回空。</returns>
    private OfflineHangupInfo? RecordOfflineRobotStopped(ClientSession session, RoleInfo role)
    {
        offlineRobots.TryRemove(session.Id, out _);
        if (!offlineHangupPool.TryGetValue(session.AccountId, out OfflineHangupInfo? current) ||
            current.Generation != session.Generation) return null;
        OfflineHangupInfo result = current.Clone();
        result.Status = role.Game.OfflineHangup.Paused ? "Paused" : "Waiting";
        result.LastCheckedAtUnixSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return result;
    }

    /// <summary>只发布已经保存成功的池事实，不覆盖更新代数。</summary>
    /// <param name="record">已完成事务的池记录。</param>
    private void PublishOfflineHangup(OfflineHangupInfo record) =>
        offlineHangupPool.AddOrUpdate(record.AccountId, _ => record.Clone(),
            (_, previous) => previous.Generation > record.Generation ? previous : record.Clone());

    /// <summary>真人持账号门删除持久池成功后撤销内存准入资格。</summary>
    /// <param name="accountId">准确真人账号。</param>
    private void RemoveOfflineHangup(int accountId) => offlineHangupPool.TryRemove(accountId, out _);

    /// <summary>读取当前持久池代数，用于真人接管精确删除旧机器人记录。</summary>
    /// <param name="accountId">目标账号。</param><returns>已发布代数，无记录返回零。</returns>
    private long OfflineHangupGeneration(int accountId) =>
        offlineHangupPool.TryGetValue(accountId, out OfflineHangupInfo? record) ? record.Generation : 0;
}
