namespace WebGame.Server;

/// <summary>统一分批保存待写角色；玩法时钟不调度周期存档。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>确认同账号的不明提交，再保存最新稳定快照；用于登录交接和断线保存。</summary>
    /// <param name="accountId">已由调用方持有账号门的账号主键。</param>
    private void SaveAccount(int accountId)
    {
        ConfirmAccountSaves(accountId);
        RetryOfflineRegistration(accountId);
        List<Exception> failures = [];
        SaveRoleBatch(roles.Pending(accountId), failures);
        if (failures.Count > 0)
            throw new AggregateException("账号角色未能全部保存，待保存状态已保留。", failures);
    }

    /// <summary>锁定确认账号的不明提交并重载；准确在线角色断开后由客户端重新初始化。</summary>
    /// <param name="accountId">调用方已持有串行门的账号主键。</param>
    private void ConfirmAccountSaves(int accountId)
    {
        foreach (RoleInfo uncertain in roles.Uncertain(accountId))
        {
            RoleInfo confirmed = repository.ConfirmSave(uncertain);
            RoleAttrHelper.Recalculate(confirmed, config);
            // 先按权威角色行确认公共预留，数据库公共实体未发布前不解除角色冻结。
            ResolveFirstAchievementRole(confirmed);
            ResolveMarkSixRole(confirmed);
            ResolveFlippingFunRole(confirmed);
            ResolveMainlandRole(confirmed);
            roles.Confirm(confirmed);
            // 国战的角色投影仍按既有索引恢复；首位公共实体已在解除冻结前确认。
            InvalidateCountryWarCache(confirmed.ActorId);
            // 未发布的帮手不会在存档确认后补生成；释放名额供重登后的合法请求使用。
            ReleaseCountryWarSummonReservations(accountId);
            // 客户端背包可能停留在提交前状态，不能只解冻后继续操作。
            if (accounts.TryGetValue(accountId, out ClientSession? online) && online.ActorId == confirmed.ActorId)
            {
                online.Movement = null;
                online.Cancel();
            }
            UIMessage.SendUIMsg($"角色 {confirmed.ActorId} 已重新读取角色及JSON存档。");
        }
    }

    /// <summary>按批保存角色基础字段与JSON，成功后发布对应正文并确认缓存待保存标记。</summary>
    /// <param name="pending">已持有全部所属账号门的独立快照及缓存版本。</param>
    /// <param name="failures">接收逐角色错误；普通失败保留待保存状态，不中断其他角色。</param>
    private void SaveRoleBatch(List<(RoleInfo Role, long Version)> pending, List<Exception> failures)
    {
        if (pending.Count == 0)
            return;
        IReadOnlyList<(RoleInfo Role, Exception? Error)> results =
            repository.SaveRoles(pending.Select(entry => entry.Role).ToArray());
        for (int index = 0; index < results.Count; index++)
        {
            (RoleInfo role, Exception? error) = results[index];
            if (error is null)
            {
                roles.MarkSaved(role, pending[index].Version);
                if (role.Game.FirstAchievements.LastPublicOperation.Length > 0)
                {
                    try { ResolveFirstAchievementRole(role); }
                    catch (Exception ex)
                    {
                        // 角色行已保存但公共赢家未确认时冻结，下一轮先读回权威行再恢复预留。
                        roles.Freeze(role);
                        if (accounts.TryGetValue(role.AccountId, out ClientSession? session) &&
                            session.ActorId == role.ActorId)
                        {
                            session.Movement = null;
                            session.Cancel();
                        }
                        failures.Add(new InvalidOperationException(
                            $"角色 {role.ActorId} 首杀首获公共状态确认失败。", ex));
                    }
                }
            }
            else
            {
                // 不明提交不能按普通失败重写，后续全局周期仍会确认冻结角色。
                if (error is SaveUncertainException uncertain)
                    roles.Freeze(uncertain.Snapshot);
                failures.Add(new InvalidOperationException($"角色 {role.ActorId} 保存失败：{error.Message}", error));
            }
        }
    }

    /// <summary>统一分小批保存缓存账号，包含断线失败角色及不明提交；与手动和停服保存防重入。</summary>
    /// <param name="cancellationToken">取消后不开始下一批；已开始的数据库操作必须完成并登记结果。</param>
    /// <returns>全部批次处理完成的任务；失败汇总抛出，保留未保存状态供下次重试。</returns>
    public async Task SaveAllAsync(CancellationToken cancellationToken = default)
    {
        await saveGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            List<Exception> failures = [];
            // 小批账号按固定顺序取门，避免一次锁住全服；批次内状态不会被经济事务交叉覆盖。
            // 账号门覆盖快照、数据库结果和缓存发布，按单账号批处理避免冻结整组在线操作。
            foreach (int[] batch in roles.AccountIds().Order().Chunk(1))
            {
                cancellationToken.ThrowIfCancellationRequested();
                List<SemaphoreSlim> held = [];
                try
                {
                    foreach (int accountId in batch)
                    {
                        SemaphoreSlim gate = AccountGate(accountId);
                        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                        held.Add(gate);
                    }
                    cancellationToken.ThrowIfCancellationRequested();
                    // 每批只提交一个工作任务，角色基础字段和JSON使用同一条UPDATE写入。
                    await Task.Run(() =>
                    {
                        List<(RoleInfo Role, long Version)> pending = [];
                        foreach (int accountId in batch)
                        {
                            try
                            {
                                ConfirmAccountSaves(accountId);
                                RetryOfflineRegistration(accountId);
                                if (accounts.TryGetValue(accountId, out ClientSession? session) && session.Ready &&
                                    !session.Superseded && !session.InputStop.IsCancellationRequested &&
                                    !roles.IsFrozen(session))
                                    AdvanceMovement(session);
                                pending.AddRange(roles.Pending(accountId));
                            }
                            catch (Exception ex)
                            {
                                failures.Add(new InvalidOperationException($"账号 {accountId} 存档准备失败。", ex));
                            }
                        }
                        SaveRoleBatch(pending, failures);
                    }).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    failures.Add(ex);
                }
                finally
                {
                    // 取消等待或部分准备失败也必须释放已经取得的门。
                    for (int index = held.Count - 1; index >= 0; index--)
                        held[index].Release();
                }
            }
            if (failures.Count > 0)
                throw new AggregateException("部分角色未能保存，待保存缓存已保留。", failures);
        }
        finally { saveGate.Release(); }
    }
}
