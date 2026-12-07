namespace WebGame.Server;

/// <summary>宝彩角色行提交和公共实体预留的衔接；公共门内不等待账号门或网络。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>本次公共预留凭据；空键表示只有角色私有状态变化。</summary>
    private sealed record MarkSixReservation(string Key = "");

    /// <summary>DB写入前冻结新增投注及贡献的完整镜像，并将确认键写入同一角色候选。</summary>
    /// <param name="before">账号门下的提交前权威角色。</param><param name="candidate">已完成全部经济计算的候选。</param>
    /// <returns>成功或失败后必须确认或撤销的公共预留。</returns>
    private async Task<MarkSixReservation> MarkSixReserveAsync(RoleInfo before, RoleInfo candidate)
    {
        long recharge = candidate.Game.Recharge.TotalCardAmount - before.Game.Recharge.TotalCardAmount;
        bool newBet = candidate.Game.MarkSix.Periods.Any(pair =>
            pair.Value.Bets.Count != (before.Game.MarkSix.Periods.GetValueOrDefault(pair.Key)?.Bets.Count ?? 0));
        bool ticket = candidate.Game.MarkSix.Periods.Any(pair =>
            pair.Value.ExtraTickets != (before.Game.MarkSix.Periods.GetValueOrDefault(pair.Key)?.ExtraTickets ?? 0));
        bool contribution = candidate.Game.MarkSix.ContributionTotal != before.Game.MarkSix.ContributionTotal;
        if (!newBet && !ticket && !contribution && recharge <= 0)
            return new();
        await markSixGate.WaitAsync().ConfigureAwait(false);
        try
        {
            MarkSixPublicState store = MarkSixStore();
            EnsureMarkSixBoundariesLocked(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            var state = store.Read();
            var period = state.Periods[state.CurrentDraw];
            if (state.Pending.Any(operation => operation.ActorId == candidate.ActorId))
                throw new GameplayException("本角色宝彩提交尚待确认，请稍后重试。");
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            // 开奖边界后的登录福利贡献不能写入已冻结期，避免确认时把已开奖期当作未决投注。
            if (period.DrawAt <= now)
                throw new GameplayException("宝彩开奖正在等待角色存档确认，请稍后重试。");
            if ((newBet || ticket) && (candidate.Game.MarkSix.CurrentDraw != state.CurrentDraw ||
                now >= period.DrawAt - 600))
                throw new GameplayException("宝彩本期已截止下注，物品已保留。");
            // 跨开奖边界后的贡献或真充仍绑定新期，旧期个人领奖和投注事实保持不动。
            if (candidate.Game.MarkSix.CurrentDraw != state.CurrentDraw)
                MarkSixHelper.Prepare(candidate, state.CurrentDraw, period.DrawAt - 600);
            // 真充按本次已提交增量计入实际当前期，普通卡TotalItemAmount完全不参与。
            if (recharge > 0)
            {
                MarkSixHelper.Prepare(candidate, state.CurrentDraw, period.DrawAt - 600);
                var rolePeriod = MarkSixHelper.Current(candidate);
                rolePeriod.RealRecharge = checked(rolePeriod.RealRecharge + recharge);
            }
            if (!newBet && !contribution)
                return new();
            if (candidate.Game.MarkSix.ContributionTotal < before.Game.MarkSix.ContributionTotal)
                throw new InvalidDataException("宝彩贡献不能回退。");
            var operation = new MarkSixPublicState.PendingOperation
            {
                ActorId = candidate.ActorId, Draw = state.CurrentDraw,
                Key = "mark-six:" + Guid.NewGuid().ToString("N"),
                ContributionTotal = candidate.Game.MarkSix.ContributionTotal
            };
            if (newBet)
            {
                var current = candidate.Game.MarkSix.Periods[state.CurrentDraw];
                var prior = state.Periods[state.CurrentDraw].Actors.GetValueOrDefault(candidate.ActorId);
                int oldCount = before.Game.MarkSix.Periods.GetValueOrDefault(state.CurrentDraw)?.Bets.Count ?? 0;
                if (current.Bets.Count != oldCount + 1 || prior is not null && prior.Bets.Count != oldCount)
                    throw new InvalidDataException("宝彩投注镜像与角色行不一致。");
                operation.Actor = new MarkSixPublicState.Actor
                {
                    Name = candidate.Name, Level = ExpHelper.DisplayLevel(candidate), Job = candidate.Job,
                    Rebirth = checked(candidate.Game.RebirthLevel + candidate.Game.ExtraRebirthLevel),
                    Ascension = AscensionHelper.TotalLevel(candidate),
                    Bets = current.Bets.Select(value => value.Clone()).ToList()
                };
            }
            // 公共实体先写pending再写角色行；中断时只以角色LastPublicOperation判断是否提交。
            var publicCandidate = store.Copy();
            publicCandidate.Pending.Add(operation);
            store.Save(publicCandidate);
            candidate.Game.MarkSix.LastPublicOperation = operation.Key;
            return new(operation.Key);
        }
        finally { markSixGate.Release(); }
    }

    /// <summary>数据库明确失败时撤销本次公共预留；保存失败保留恢复日志。</summary>
    /// <param name="reservation">本次预留。</param><returns>预留撤销完成。</returns>
    private async Task MarkSixReleaseAsync(MarkSixReservation reservation)
    {
        if (reservation.Key.Length == 0) return;
        await markSixGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var candidate = MarkSixStore().Copy();
            if (candidate.Pending.RemoveAll(value => value.Key == reservation.Key) > 0)
                MarkSixStore().Save(candidate);
        }
        finally { markSixGate.Release(); }
    }

    /// <summary>数据库成功后确认公共镜像，返回前不发任何网络消息。</summary>
    /// <param name="reservation">本次预留。</param><param name="saved">已经保存的角色候选。</param>
    /// <returns>公共实体图完整保存并确认发布。</returns>
    private async Task MarkSixPublishAsync(MarkSixReservation reservation, RoleInfo saved)
    {
        if (reservation.Key.Length == 0) return;
        await ResolveMarkSixRoleAsync(saved);
        Interlocked.Exchange(ref markSixPublicDirty, 1);
    }

    /// <summary>启动恢复或确认保存后依据权威角色行确认公共实体，不获取账号门。</summary>
    /// <param name="saved">数据库确认过的角色。</param><returns>公共预留恢复完成。</returns>
    private async Task ResolveMarkSixRoleAsync(RoleInfo saved)
    {
        await markSixGate.WaitAsync().ConfigureAwait(false);
        try { MarkSixStore().Resolve(saved); }
        finally { markSixGate.Release(); }
    }

    /// <summary>供现有同步确认保存路径复用的公共实体恢复，不做网络操作或获取账号门。</summary>
    /// <param name="saved">调用方已在账号门下确认的权威角色行。</param>
    private void ResolveMarkSixRole(RoleInfo saved)
    {
        markSixGate.Wait();
        try { MarkSixStore().Resolve(saved); }
        finally { markSixGate.Release(); }
    }
}
