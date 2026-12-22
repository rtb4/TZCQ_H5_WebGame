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

    /// <summary>同步保存一批角色：立即写库并登记结果；断线保存与手动保存共用。</summary>
    /// <param name="pending">已持有全部所属账号门的独立快照及缓存版本。</param>
    /// <param name="failures">接收逐角色错误；普通失败保留待保存状态，不中断其他角色。</param>
    private void SaveRoleBatch(List<(RoleInfo Role, long Version)> pending, List<Exception> failures)
    {
        if (pending.Count == 0)
            return;
        IReadOnlyList<(RoleInfo Role, Exception? Error)> results =
            repository.SaveRoles(pending.Select(entry => entry.Role).ToArray());
        ApplyRoleSaveResults(pending, results, failures);
    }

    /// <summary>按已完成的数据库写回结果确认缓存版本并处理公共凭据。</summary>
    /// <param name="pending">快照前的角色引用及缓存版本。</param>
    /// <param name="results">数据库逐角色写回结果，顺序与 pending 一致。</param>
    /// <param name="failures">接收逐角色错误；普通失败保留下轮重试。</param>
    private void ApplyRoleSaveResults(List<(RoleInfo Role, long Version)> pending,
        IReadOnlyList<(RoleInfo Role, Exception? Error)> results, List<Exception> failures)
    {
        if (pending.Count == 0)
            return;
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
                {
                    roles.Freeze(uncertain.Snapshot);
                    // 连接刚恢复时立刻读回权威行，把「冻结到下一个周期（最多60秒）」压到一次确认：
                    // 这段冻结期里客户端任何一个请求都只会收到“数据库提交结果尚未确认”。
                    try
                    {
                        ConfirmAccountSaves(role.AccountId);
                        UIMessage.SendLogger($"冻结角色 {role.ActorId} 已立即确认存档。");
                    }
                    catch (Exception confirmError)
                    {
                        UIMessage.SendLogger($"冻结角色 {role.ActorId} 立即确认失败：" +
                            $"{confirmError.GetType().Name} {confirmError.Message}");
                    }
                }
                failures.Add(new InvalidOperationException($"角色 {role.ActorId} 保存失败：{error.Message}", error));
            }
        }
    }

    /// <summary>统一周期写回缓存账号：账号门内只做快照与确认，数据库写入在账号门外执行。</summary>
    /// <param name="cancellationToken">取消后不开始下一账号；已开始的数据库操作必须完成并登记结果。</param>
    /// <returns>全部账号处理完成的任务；失败汇总抛出，保留未保存状态供下次重试。</returns>
    public async Task SaveAllAsync(CancellationToken cancellationToken = default)
    {
        await saveGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            List<Exception> failures = [];
            // 按固定账号顺序逐个快照写回；数据库往返不占用账号门，避免在线玩法等 300ms 级写库。
            foreach (int accountId in roles.AccountIds().Order())
            {
                cancellationToken.ThrowIfCancellationRequested();
                try { await SaveAccountPeriodicAsync(accountId, cancellationToken, failures).ConfigureAwait(false); }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    failures.Add(new InvalidOperationException($"账号 {accountId} 周期写回失败。", ex));
                }
            }
            if (failures.Count > 0)
                throw new AggregateException("部分角色未能保存，待保存缓存已保留。", failures);
        }
        finally { saveGate.Release(); }
    }

    /// <summary>周期写回单个账号：门内快照，门外写库，再回门内按版本确认。</summary>
    /// <param name="accountId">目标账号主键。</param>
    /// <param name="cancellationToken">周期存档取消令牌。</param>
    /// <param name="failures">接收本账号错误，不中断其他账号保存。</param>
    /// <returns>本账号本轮快照写回完成的任务。</returns>
    private async Task SaveAccountPeriodicAsync(int accountId, CancellationToken cancellationToken,
        List<Exception> failures)
    {
        SemaphoreSlim gate = AccountGate(accountId);
        List<(RoleInfo Role, long Version)> pending;
        long gateHeldAt = Environment.TickCount64;
        string saveLabel = $"周期存档 账号{accountId}";
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        MarkAccountGateHolder(saveLabel);
        try
        {
            try
            {
                ConfirmAccountSaves(accountId);
                RetryOfflineRegistration(accountId);
                // 在线且未冻结角色在快照前结算已到期移动时间。
                if (accounts.TryGetValue(accountId, out ClientSession? session) && session.Ready &&
                    !session.Superseded && !session.InputStop.IsCancellationRequested &&
                    !roles.IsFrozen(session))
                    AdvanceMovement(session);
                pending = roles.Pending(accountId);
            }
            catch (Exception ex)
            {
                failures.Add(new InvalidOperationException($"账号 {accountId} 存档准备失败。", ex));
                return;
            }
        }
        finally
        {
            long heldMs = Environment.TickCount64 - gateHeldAt;
            if (heldMs >= 300)
                UIMessage.SendLogger($"周期存档持门 {heldMs}ms：账号{accountId}。");
            ClearAccountGateHolder(saveLabel);
            gate.Release();
        }
        // 没有待保存角色时直接结束，不占用数据库连接。
        if (pending.Count == 0)
            return;
        IReadOnlyList<(RoleInfo Role, Exception? Error)> results;
        try
        {
            // 数据库批量写入放在账号门外：周期存档不再让在线交互等一次 3MB JSON 的落库。
            results = await Task.Run(() => repository.SaveRoles(pending.Select(entry => entry.Role).ToArray()),
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            failures.Add(new InvalidOperationException($"账号 {accountId} 角色批量保存失败。", ex));
            return;
        }
        // 重新进入账号门登记结果；期间到达的新提交由 Version 保护，不会被误标已保存。
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { ApplyRoleSaveResults(pending, results, failures); }
        finally { gate.Release(); }
    }
}
