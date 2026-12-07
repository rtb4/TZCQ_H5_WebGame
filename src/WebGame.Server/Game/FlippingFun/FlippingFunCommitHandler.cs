namespace WebGame.Server;

/// <summary>衔接角色十五点奖励与全服中奖名单；锁顺序始终由账号门进入公共门。</summary>
public sealed partial class NetworkEngine
{
    private readonly SemaphoreSlim flippingFunGate = new(1, 1);
    private FlippingFunPublicState? flippingFunPublic;

    /// <summary>本次待确认中奖预留；空键表示没有新增十五点中奖。</summary>
    private sealed record FlippingFunReservation(string Key = "");

    /// <summary>取得本服数据库公共名单，首次调用不得降级为本地文件或空内存存档。</summary>
    /// <returns>由翻翻乐公共门保护的名单存储。</returns>
    private FlippingFunPublicState FlippingFunStore() =>
        flippingFunPublic ??= new FlippingFunPublicState(settings.ServerId);

    /// <summary>监听前根据权威角色行确认遗留预留，不在公共门内等待任何账号门。</summary>
    /// <returns>全部待确认中奖恢复后完成的任务。</returns>
    private async Task StartFlippingFunAsync()
    {
        long[] actors;
        await flippingFunGate.WaitAsync().ConfigureAwait(false);
        try { actors = FlippingFunStore().Read().Pending.Select(value => value.ActorId).ToArray(); }
        finally { flippingFunGate.Release(); }
        foreach (long actorId in actors)
        {
            // 此时宿主尚未接入玩家；数据库角色恢复在公共门外完成。
            RoleInfo saved = await Task.Run(() => repository.GetRoleForRecovery(actorId, settings.ServerId))
                .ConfigureAwait(false);
            await flippingFunGate.WaitAsync().ConfigureAwait(false);
            try { FlippingFunStore().Resolve(saved); }
            finally { flippingFunGate.Release(); }
        }
    }

    /// <summary>新角色候选产生前确认前一次名单预留，禁止新局覆盖仍待确认的操作凭据。</summary>
    /// <param name="before">账号门下的权威角色；冻结角色须先完成数据库保存确认。</param>
    /// <returns>先前预留确认或撤销完成的任务。</returns>
    private async Task PrepareFlippingFunChangeAsync(RoleInfo before)
    {
        await flippingFunGate.WaitAsync().ConfigureAwait(false);
        try { FlippingFunStore().Resolve(before); }
        finally { flippingFunGate.Release(); }
    }

    /// <summary>只为本次首次成功结算十五点的候选预留公告，再将凭据写入同一角色奖励行。</summary>
    /// <param name="before">变更前权威角色。</param>
    /// <param name="candidate">已包含奖励与结算状态、尚未写角色行的独立候选。</param>
    /// <returns>明确失败时撤销、成功时确认的预留。</returns>
    private async Task<FlippingFunReservation> FlippingFunReserveAsync(RoleInfo before, RoleInfo candidate)
    {
        FlippingFunStateInfo prior = before.Game.FlippingFun;
        FlippingFunStateInfo current = candidate.Game.FlippingFun;
        if (!current.Settled || current.Points.Sum() != 15 ||
            prior.Round == current.Round && prior.Settled)
            return new();
        await flippingFunGate.WaitAsync().ConfigureAwait(false);
        try
        {
            FlippingFunPublicState store = FlippingFunStore();
            FlippingFunPublicState.State state = store.Read();
            if (state.Pending.Any(value => value.ActorId == candidate.ActorId))
                throw new GameplayException("本角色翻翻乐中奖尚待确认，请稍后重试。");
            // 只在真实发奖的候选产生时记录时间和身份；背包不足和普通结算不进入名单。
            FlippingFunPublicState.WinningRecord record = new()
            {
                ActorId = candidate.ActorId, Round = current.Round,
                At = checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
                Name = candidate.Name, Key = "flipping-fun:" + Guid.NewGuid().ToString("N")
            };
            state.Pending.Add(record);
            store.Save(state);
            current.LastPublicOperation = record.Key;
            return new(record.Key);
        }
        finally { flippingFunGate.Release(); }
    }

    /// <summary>角色行明确未提交时撤销本次预留，保存失败则保留数据库恢复事实。</summary>
    /// <param name="reservation">本次持久化预留。</param>
    /// <returns>预留撤销完成的任务。</returns>
    private async Task FlippingFunReleaseAsync(FlippingFunReservation reservation)
    {
        if (reservation.Key.Length == 0) return;
        await flippingFunGate.WaitAsync().ConfigureAwait(false);
        try
        {
            FlippingFunPublicState store = FlippingFunStore();
            FlippingFunPublicState.State state = store.Read();
            if (state.Pending.RemoveAll(value => value.Key == reservation.Key) > 0)
                store.Save(state);
        }
        finally { flippingFunGate.Release(); }
    }

    /// <summary>角色行成功后确认名单；公共保存异常由统一提交流程冻结角色等待恢复。</summary>
    /// <param name="reservation">本次中奖预留。</param>
    /// <param name="saved">已经保存奖励和凭据的权威角色。</param>
    /// <returns>中奖公告持久化完成的任务。</returns>
    private async Task FlippingFunPublishAsync(FlippingFunReservation reservation, RoleInfo saved)
    {
        if (reservation.Key.Length == 0) return;
        await flippingFunGate.WaitAsync().ConfigureAwait(false);
        try { FlippingFunStore().Resolve(saved); }
        finally { flippingFunGate.Release(); }
    }

    /// <summary>统一存档确认角色行后同步恢复名单，公共实体确认前不解除角色冻结。</summary>
    /// <param name="saved">调用方已在账号门下严格确认的权威角色。</param>
    private void ResolveFlippingFunRole(RoleInfo saved)
    {
        flippingFunGate.Wait();
        try { FlippingFunStore().Resolve(saved); }
        finally { flippingFunGate.Release(); }
    }
}
