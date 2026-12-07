namespace WebGame.Server;

/// <summary>整合离线池与角色行事务、真人优先接管及离线邮件提交。</summary>
public sealed partial class NetworkEngine
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, OfflineHangupInfo>
        pendingOfflineRegistrations = [];

    /// <summary>正常真人离线后，将最终角色正文和等待记录放在同一事务内保存。</summary>
    /// <param name="session">持账号门的准确真人会话。</param>
    /// <param name="role">本次退出的完整角色快照。</param>
    /// <returns>角色行和池记录持久化、缓存发布完成的任务。</returns>
    private async Task SaveOfflineRegistrationAsync(ClientSession session, RoleInfo role)
    {
        OfflineHangupInfo info = pendingOfflineRegistrations.GetOrAdd(role.AccountId,
            _ => RecordOfflineHangup(role));
        try
        {
            await Task.Run(() => repository.SaveRoleAndOfflineHangup(role, info, settings.ServerId, delete: false));
            roles.Publish(session, role);
            PublishOfflineHangup(info);
            pendingOfflineRegistrations.TryRemove(role.AccountId, out _);
        }
        catch (SaveUncertainException ex)
        {
            roles.Freeze(ex.Snapshot);
            throw;
        }
    }

    /// <summary>机器人终止只保存原离线轮次状态，停服及真人接管不重置十分钟等待。</summary>
    /// <param name="session">持账号门的准确机器人会话。</param><param name="role">最终角色快照。</param>
    /// <returns>保留原轮次的联合保存任务；旧代数无权登记新轮次。</returns>
    private async Task SaveOfflineRobotExitAsync(ClientSession session, RoleInfo role)
    {
        OfflineHangupInfo? info = RecordOfflineRobotStopped(session, role);
        if (info is null)
            return;
        pendingOfflineRegistrations[role.AccountId] = info;
        try
        {
            await Task.Run(() => repository.SaveRoleAndOfflineHangup(role, info, settings.ServerId, delete: false));
            roles.Publish(session, role);
            PublishOfflineHangup(info);
            pendingOfflineRegistrations.TryRemove(role.AccountId, out _);
        }
        catch (SaveUncertainException ex)
        {
            roles.Freeze(ex.Snapshot);
            throw;
        }
    }

    /// <summary>真人成功选角后删除准确轮次的持久池，成功后移除内存；未选角时保留原轮次。</summary>
    /// <param name="accountId">调用方已持账号门的真人账号。</param>
    /// <returns>池记录撤销完成的任务。</returns>
    private async Task RemoveOfflineHangupForLoginAsync(int accountId)
    {
        // 先确认角色与历史联合登记，认证失败时仍保留原离线资格供后续重试。
        SaveAccount(accountId);
        // 未知COMMIT可能已登记池但尚未发布内存，因此删除以数据库代数为准。
        OfflineHangupInfo? persisted = await Task.Run(() => repository.GetOfflineHangups(settings.ServerId, accountId)
            .SingleOrDefault(value => value.AccountId == accountId));
        if (persisted is not null)
            await Task.Run(() => repository.DeleteOfflineHangup(settings.ServerId, accountId, persisted.Generation));
        pendingOfflineRegistrations.TryRemove(accountId, out _);
        RemoveOfflineHangup(accountId);
    }

    /// <summary>统一存档在账号门下重试退出联合事务，保存失败仍保留池候选而不丢失准入。</summary>
    /// <param name="accountId">已经确认冻结提交的目标账号。</param>
    private void RetryOfflineRegistration(int accountId)
    {
        if (!pendingOfflineRegistrations.TryGetValue(accountId, out OfflineHangupInfo? info))
            return;
        var pending = roles.Pending(accountId).SingleOrDefault(value => value.Role.ActorId == info.ActorId);
        RoleInfo snapshot = pending.Role ?? roles.Find(info.ActorId) ??
            throw new InvalidDataException("待登记离线池缺少角色快照。");
        try
        {
            repository.SaveRoleAndOfflineHangup(snapshot, info, settings.ServerId, delete: false);
            if (pending.Role is not null)
                roles.MarkSaved(snapshot, pending.Version);
            PublishOfflineHangup(info);
            pendingOfflineRegistrations.TryRemove(accountId, out _);
        }
        catch (SaveUncertainException ex)
        {
            roles.Freeze(ex.Snapshot);
            throw;
        }
    }

    /// <summary>国战投递和赛季清理在账号门下提交一份角色正文，支持尚未上线的参赛者。</summary>
    /// <param name="accountId">已持账号门的目标账号。</param><param name="actorId">准确目标角色。</param>
    /// <param name="change">只变更候选的邮件或清理事实，不等待国战门。</param>
    /// <returns>数据库成功保存并发布后的角色快照。</returns>
    private async Task<RoleInfo> CommitCountryWarRoleAsync(int accountId, long actorId, Action<RoleInfo> change)
    {
        if (accounts.TryGetValue(accountId, out ClientSession? online) && online.ActorId == actorId)
            return await CommitGameplayAsync(online, change);
        ConfirmAccountSaves(accountId);
        RoleInfo role = roles.Merge(accountId, repository.GetRoles(accountId, settings.ServerId))
            .SingleOrDefault(value => value.ActorId == actorId) ??
            throw new InvalidDataException("国战投递目标角色不存在。");
        RoleInfo candidate = role.Clone();
        // 离线邮件或清理也要先结算已到期赛季，避免候选上旧季道具重新发布。
        await PrepareCountryWarChangeAsync(candidate);
        change(candidate);
        ExpireEndedCountryWarItems(candidate);
        GameplayEventHelper.Refresh(candidate, config);
        RoleAttrHelper.Recalculate(candidate, config);
        try
        {
            await Task.Run(() => repository.SaveRole(candidate));
            roles.PublishOffline(candidate);
        }
        catch (SaveUncertainException ex)
        {
            // 离线角色也进入缓存冻结集合，统一存档确认后才能再次投递。
            roles.TrackOfflineUncertain(ex.Snapshot);
            throw;
        }
        return candidate.Clone();
    }
}
