namespace WebGame.Server;

/// <summary>衔接皇图霸业 147/2 派兵角色存档与全服派兵公共实体；锁顺序始终由账号门进入公共门。</summary>
public sealed partial class NetworkEngine
{
    private readonly SemaphoreSlim imperiumGate = new(1, 1);
    private ImperiumPublicState? imperiumPublic;

    /// <summary>本次 147/2 派兵待确认预留的操作键；空键表示没有新增派兵。</summary>
    private sealed record ImperiumReservation(string Key = "");

    /// <summary>取得本服皇图霸业派兵公共实体，首次调用严格读取数据库并初始化空图。</summary>
    /// <returns>由皇图霸业公共门保护的派兵记录存储。</returns>
    private ImperiumPublicState ImperiumStore() =>
        imperiumPublic ??= new ImperiumPublicState(settings.ServerId);

    /// <summary>监听前根据权威角色行确认遗留派兵预留，不在公共门内等待账号门。</summary>
    /// <returns>全部待确认派兵恢复后完成的任务。</returns>
    private async Task StartImperiumAsync()
    {
        long[] actors;
        await imperiumGate.WaitAsync().ConfigureAwait(false);
        try
        {
            actors = ImperiumStore().Read().Pending.Select(value => value.ActorId).Distinct().ToArray();
        }
        finally { imperiumGate.Release(); }
        foreach (long actorId in actors)
        {
            // 此时宿主尚未接入玩家；数据库角色恢复在公共门外完成。
            RoleInfo saved = await Task.Run(() => repository.GetRoleForRecovery(actorId, settings.ServerId))
                .ConfigureAwait(false);
            await imperiumGate.WaitAsync().ConfigureAwait(false);
            try { ImperiumStore().Resolve(saved); }
            finally { imperiumGate.Release(); }
        }
    }

    /// <summary>新角色候选产生前确认同角色旧的派兵预留，避免覆盖仍待确认的操作凭据。</summary>
    /// <param name="before">账号门下的权威角色。</param>
    /// <returns>旧派兵预留确认或撤销完成的任务。</returns>
    private async Task PrepareImperiumChangeAsync(RoleInfo before)
    {
        await imperiumGate.WaitAsync().ConfigureAwait(false);
        try { ImperiumStore().Resolve(before); }
        finally { imperiumGate.Release(); }
    }

    /// <summary>仅为本次产生的新派兵记录写入公共预留，再与角色扣兵同一行保存。</summary>
    /// <param name="before">变更前权威角色。</param><param name="candidate">已包含 147/2 派兵扣兵的候选角色。</param>
    /// <returns>持久化预留键；没有新增派兵时为空键。</returns>
    private async Task<ImperiumReservation> ImperiumReserveAsync(RoleInfo before, RoleInfo candidate)
    {
        await imperiumGate.WaitAsync().ConfigureAwait(false);
        try
        {
            string key = ImperiumStore().Reserve(before, candidate,
                checked((int)ImperiumBattlePassHelper.Now().ToUnixTimeSeconds()));
            return new ImperiumReservation(key);
        }
        finally { imperiumGate.Release(); }
    }

    /// <summary>角色行明确未提交时撤销本次派兵预留。</summary>
    /// <param name="reservation">本次持久化预留。</param>
    /// <returns>预留撤销完成的任务。</returns>
    private async Task ImperiumReleaseAsync(ImperiumReservation reservation)
    {
        if (reservation.Key.Length == 0)
            return;
        await imperiumGate.WaitAsync().ConfigureAwait(false);
        try { ImperiumStore().Release(reservation.Key); }
        finally { imperiumGate.Release(); }
    }

    /// <summary>角色行保存成功后确认派兵记录进入公开派兵列表。</summary>
    /// <param name="reservation">本次持久化预留。</param><param name="saved">已经保存角色行的权威角色。</param>
    /// <returns>公共状态确认完成的任务。</returns>
    private async Task ImperiumPublishAsync(ImperiumReservation reservation, RoleInfo saved)
    {
        if (reservation.Key.Length == 0)
            return;
        await imperiumGate.WaitAsync().ConfigureAwait(false);
        try { ImperiumStore().Resolve(saved); }
        finally { imperiumGate.Release(); }
    }

    /// <summary>统一存档确认或重载角色行后同步恢复派兵公共预留。</summary>
    /// <param name="saved">已在账号门下确认的权威角色。</param>
    private void ResolveImperiumRole(RoleInfo saved)
    {
        imperiumGate.Wait();
        try { ImperiumStore().Resolve(saved); }
        finally { imperiumGate.Release(); }
    }
}
