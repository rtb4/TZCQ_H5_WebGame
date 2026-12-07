using Google.Protobuf;
using System.Text.Json;
using WebGame.Server.MarkSixProtocol;

namespace WebGame.Server;

/// <summary>固定客户端144号灵符宝彩请求、个人账本与公共开奖状态同步。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>登记客户端实录使用的全部宝彩Protobuf请求。</summary>
    private void RegisterMarkSixHandlers()
    {
        RegisterProtobuf(144, 1, c2sSMarkSixBet.Parser, BetMarkSixAsync, rejectUnknownFields: true);
        RegisterProtobuf(144, 2, c2sSMarkSixHistory.Parser, QueryMarkSixHistoryAsync, rejectUnknownFields: true);
        RegisterProtobuf(144, 4, c2sSMarkSixRedPacket.Parser, QueryMarkSixRedPacketAsync, rejectUnknownFields: true);
        RegisterProtobuf(144, 6, c2sMarkSixData.Parser, QueryMarkSixDataAsync, rejectUnknownFields: true);
        RegisterProtobuf(144, 7, c2sMarkSixPrize.Parser, ClaimMarkSixPrizeAsync, rejectUnknownFields: true);
        RegisterProtobuf(144, 8, c2sMarkSixRecharge.Parser, ClaimMarkSixRechargeAsync, rejectUnknownFields: true);
    }

    /// <summary>验证并提交一次客户端四位投注，只有角色行成功后才返回ret=0。</summary>
    /// <param name="session">已认证在线角色。</param><param name="request">四位数字或已扣癞子位。</param>
    /// <returns>保存与回执任务。</returns>
    private async Task BetMarkSixAsync(ClientSession session, c2sSMarkSixBet request)
    {
        if (request.Nums.Count != 4)
            throw new GameplayException("宝彩投注必须恰好包含四位数字。");
        await CommitGameplayAsync(session, role => MarkSixHelper.Bet(role, config, request.Nums.ToArray()));
        await SendAsync(session, 144, 1, new s2cSMarkSixBet { Ret = 0 }.ToByteArray());
    }

    /// <summary>按客户端缓存上限发送最近开奖记录；显式期次查询仅返回指定一期。</summary>
    /// <param name="session">当前在线角色。</param><param name="request">可选期次。</param>
    /// <returns>历史发送任务。</returns>
    private async Task QueryMarkSixHistoryAsync(ClientSession session, c2sSMarkSixHistory request)
    {
        MarkSixPublicState.State snapshot;
        await markSixGate.WaitAsync().ConfigureAwait(false);
        try { snapshot = MarkSixStore().Read(); }
        finally { markSixGate.Release(); }

        IEnumerable<KeyValuePair<int, MarkSixPublicState.Period>> periods = snapshot.Periods
            .Where(pair => pair.Value.Settled).OrderByDescending(pair => pair.Key);
        if (request.HasDraw)
            periods = periods.Where(pair => pair.Key == request.Draw);
        else
            periods = periods.Take(config.Table("SMarkSixBaseConfig").GetProperty("pastDraw").GetInt32());

        // 客户端只读取每包list[0]，所以每期独立发送，不将历史合并一包。
        foreach ((int draw, MarkSixPublicState.Period period) in periods.OrderBy(pair => pair.Key))
        {
            var response = new s2cSMarkSixHistory();
            response.List.Add(BuildMarkSixBrief(draw, period));
            await SendAsync(session, 144, 2, response.ToByteArray());
        }
    }

    /// <summary>发送固定客户端实际请求的投注、头奖池与充值奖励状态。</summary>
    /// <param name="session">当前在线角色。</param><param name="request">空请求。</param>
    /// <returns>个人状态发送任务。</returns>
    private async Task QueryMarkSixDataAsync(ClientSession session, c2sMarkSixData request) =>
        await SendMarkSixStateAsync(session, roles.Get(session));

    /// <summary>返回实录中未接入界面的贡献统计；该协议在客户端处理函数为空，不触发经济效果。</summary>
    /// <param name="session">当前在线角色。</param><param name="request">空请求。</param>
    /// <returns>兼容性响应发送任务。</returns>
    private async Task QueryMarkSixRedPacketAsync(ClientSession session, c2sSMarkSixRedPacket request)
    {
        RoleInfo role = roles.Get(session);
        long value = role.Game.MarkSix.ContributionTotal;
        int count = checked(role.Game.RedPacketActivities.LoginClaimed.Count +
            role.Game.RedPacketActivities.OnlineLoginClaimed.Count);
        await SendAsync(session, 144, 4, new s2cSMarkSixRedPacketMark
        {
            Cnt = count, Value = value
        }.ToByteArray());
    }

    /// <summary>按角色快照一次领取所有已开奖且尚未领取的期次，不受客户端历史缓存上限影响。</summary>
    /// <param name="session">当前在线角色。</param><param name="request">空请求。</param>
    /// <returns>角色行领奖与结果回执。</returns>
    private async Task ClaimMarkSixPrizeAsync(ClientSession session, c2sMarkSixPrize request)
    {
        RoleInfo role = roles.Get(session);
        MarkSixPublicState.State snapshot;
        await markSixGate.WaitAsync().ConfigureAwait(false);
        try { snapshot = MarkSixStore().Read(); }
        finally { markSixGate.Release(); }

        var due = snapshot.Periods.Where(pair => pair.Value.Settled &&
                pair.Value.Prizes.ContainsKey(role.ActorId) &&
                role.Game.MarkSix.Periods.GetValueOrDefault(pair.Key)?.PrizeClaimed != true)
            .OrderBy(pair => pair.Key).ToArray();
        if (due.Length == 0)
        {
            await SendAsync(session, 144, 7, new s2cMarkSixPrize { Tip = 0 }.ToByteArray());
            return;
        }
        Dictionary<int, List<MarkSixPublicState.Prize>> frozen = due.ToDictionary(
            pair => pair.Key, pair => pair.Value.Prizes[role.ActorId]);
        RewardInfo[] allRewards = frozen.Values.SelectMany(value => value)
            .SelectMany(prize => prize.Rewards.Append(new RewardInfo(0, 33, prize.Lingfu)))
            .Where(reward => reward.Count > 0)
            .GroupBy(reward => (reward.Type, reward.Id))
            .Select(group => new RewardInfo(group.Key.Type, group.Key.Id, checked(group.Sum(item => item.Count))))
            .ToArray();
        RoleInfo saved = await CommitGameplayAsync(session, candidate =>
        {
            foreach ((int draw, List<MarkSixPublicState.Prize> prizes) in frozen)
            {
                MarkSixPeriodRoleInfo personal = candidate.Game.MarkSix.Periods.GetValueOrDefault(draw)
                    ?? throw new GameplayException("宝彩角色投注账本不完整。");
                MarkSixPublicState.Period publicPeriod = snapshot.Periods[draw];
                if (personal.PrizeClaimed || personal.Bets.Count != prizes.Count ||
                    publicPeriod.Actors[role.ActorId].Bets.Count != prizes.Count)
                    throw new GameplayException("宝彩领奖状态已变化，请刷新后重试。");
            }
            RewardHelper.Apply(candidate, config, allRewards);
            foreach (int draw in frozen.Keys)
                candidate.Game.MarkSix.Periods[draw].PrizeClaimed = true;
        });
        var response = new s2cMarkSixPrize { Tip = 1 };
        foreach (RewardInfo reward in allRewards)
        {
            long remaining = reward.Count;
            while (remaining > 0)
            {
                int count = (int)Math.Min(int.MaxValue, remaining);
                response.Rewards.Add(new awardItemProto { Type = reward.Type, Id = reward.Id, Count = count });
                remaining -= count;
            }
        }
        await SendAsync(session, 144, 7, response.ToByteArray());
        await SendMarkSixStateAsync(session, saved);
    }

    /// <summary>将内部long奖励拆为客户端int32条目，避免响应数量溢出。</summary>
    /// <param name="count">已验证的正数奖励。</param><returns>可编码的分段数量。</returns>
    private static IEnumerable<int> SplitRewardCount(long count)
    {
        while (count > 0)
        {
            int part = (int)Math.Min(int.MaxValue, count);
            yield return part;
            count -= part;
        }
    }

    /// <summary>按本期实际游戏真充领取固定奖励并同步领取状态。</summary>
    /// <param name="session">当前在线角色。</param><param name="request">空请求。</param>
    /// <returns>保存与回执任务。</returns>
    private async Task ClaimMarkSixRechargeAsync(ClientSession session, c2sMarkSixRecharge request)
    {
        RewardInfo[] rewards = [];
        RoleInfo saved = await CommitGameplayAsync(session, role =>
            rewards = MarkSixHelper.ClaimRecharge(role, config));
        var response = new s2cMarkSixRecharge { Status = 2,
            Total = MarkSixHelper.Current(saved).RealRecharge };
        foreach (RewardInfo reward in rewards)
            foreach (int count in SplitRewardCount(reward.Count))
                response.Rewards.Add(new awardItemProto { Type = reward.Type, Id = reward.Id, Count = count });
        await SendAsync(session, 144, 8, response.ToByteArray());
        await SendMarkSixStateAsync(session, saved);
    }

    /// <summary>登录或角色变更时发送开奖窗口、投注、兑奖与奖池状态。</summary>
    /// <param name="session">在线目标角色。</param><param name="role">同一时点的角色快照。</param>
    /// <returns>全部同步发送完成。</returns>
    private async Task SendMarkSixStateAsync(ClientSession session, RoleInfo role)
    {
        MarkSixPublicState.State snapshot;
        await markSixGate.WaitAsync().ConfigureAwait(false);
        try { snapshot = MarkSixStore().Read(); }
        finally { markSixGate.Release(); }
        if (snapshot.CurrentDraw <= 0) return;

        MarkSixPublicState.Period current = snapshot.Periods[snapshot.CurrentDraw];
        MarkSixPeriodRoleInfo personal = role.Game.MarkSix.Periods.GetValueOrDefault(snapshot.CurrentDraw)
            ?? new MarkSixPeriodRoleInfo();
        KeyValuePair<int, MarkSixPublicState.Period>? pending = snapshot.Periods
            .Where(pair => pair.Value.Settled && pair.Value.Prizes.ContainsKey(role.ActorId) &&
                role.Game.MarkSix.Periods.GetValueOrDefault(pair.Key)?.PrizeClaimed != true)
            .OrderBy(pair => pair.Key).Select(pair => (KeyValuePair<int, MarkSixPublicState.Period>?)pair)
            .FirstOrDefault();
        int viewDraw = pending?.Key ?? snapshot.CurrentDraw;
        MarkSixPublicState.Period displayPeriod = snapshot.Periods[viewDraw];
        var open = new s2cSMarkSixOpen
        {
            Draw = pending.HasValue ? checked(viewDraw + 1) : snapshot.CurrentDraw,
            StartTime = checked((int)displayPeriod.StartAt),
            BetEnd = checked((int)(displayPeriod.DrawAt - 600)),
            ShowTime = checked((int)displayPeriod.DrawAt)
        };
        await SendAsync(session, 144, 5, open.ToByteArray());

        int freeTickets = Math.Max(0, 3 + personal.ExtraTickets - personal.Bets.Count);
        int prizeState = pending.HasValue ? 1 : 0;
        var data = new s2cMarkSixData { TBetNum = freeTickets, Prize = prizeState, Period = viewDraw };
        if (viewDraw > 0 && role.Game.MarkSix.Periods.TryGetValue(viewDraw, out MarkSixPeriodRoleInfo? viewed))
        {
            MarkSixPublicState.Period viewPeriod = snapshot.Periods[viewDraw];
            for (int index = 0; index < viewed.Bets.Count; index++)
            {
                MarkSixBetInfo bet = viewed.Bets[index];
                var item = new smarksixBetProto { Utc = bet.At };
                item.BetNums.Add(bet.Numbers);
                if (viewPeriod.Settled && viewPeriod.Prizes.TryGetValue(role.ActorId, out List<MarkSixPublicState.Prize>? prizes))
                {
                    item.Hit = prizes[index].Hit;
                    item.Value = prizes[index].Lingfu;
                }
                data.List.Add(item);
            }
        }
        await SendAsync(session, 144, 6, data.ToByteArray());
        await SendAsync(session, 144, 9, new s2cMarkSixPool { Value = current.Pool }.ToByteArray());
        JsonElement baseConfig = config.Table("SMarkSixBaseConfig");
        long threshold = baseConfig.GetProperty("addPay").GetProperty("recharge").GetInt64();
        var recharge = new s2cMarkSixRecharge
        {
            Status = personal.RechargeClaimed ? 2 :
                personal.RealRecharge >= threshold ? 1 : 0,
            Total = personal.RealRecharge
        };
        await SendAsync(session, 144, 8, recharge.ToByteArray());
        await QueryMarkSixHistoryAsync(session, new c2sSMarkSixHistory());
    }

    /// <summary>检测角色投影变化后发送真实投注与共享奖池，不在公共门内写网络。</summary>
    /// <param name="session">目标角色。</param><param name="before">提交前快照。</param>
    /// <param name="after">已提交快照。</param><returns>必要通知完成。</returns>
    private Task SendMarkSixChangesAsync(ClientSession session, RoleInfo before, RoleInfo after) =>
        before.Game.MarkSix.CurrentDraw != after.Game.MarkSix.CurrentDraw ||
        before.Game.MarkSix.ContributionTotal != after.Game.MarkSix.ContributionTotal ||
            !before.Game.MarkSix.Periods.OrderBy(pair => pair.Key).Select(pair =>
            (pair.Key, pair.Value.Bets.Count, pair.Value.ExtraTickets, pair.Value.RealRecharge,
                pair.Value.RechargeClaimed,
                pair.Value.PrizeClaimed)).SequenceEqual(after.Game.MarkSix.Periods.OrderBy(pair => pair.Key)
            .Select(pair => (pair.Key, pair.Value.Bets.Count, pair.Value.ExtraTickets, pair.Value.RealRecharge,
                pair.Value.RechargeClaimed, pair.Value.PrizeClaimed)))
            ? SendMarkSixStateAsync(session, after) : Task.CompletedTask;

    /// <summary>编码一期客户端历史展示所需的开奖号码与角色汇总。</summary>
    /// <param name="draw">期次编号。</param><param name="period">已冻结公共期。</param>
    /// <returns>只含公开历史数据的摘要。</returns>
    private static smarksixBriefProto BuildMarkSixBrief(int draw, MarkSixPublicState.Period period)
    {
        var brief = new smarksixBriefProto { Draw = draw };
        brief.Nums.Add(period.Numbers);
        foreach ((long actorId, MarkSixPublicState.Actor actor) in period.Actors.OrderBy(pair => pair.Key))
        {
            var entry = new smarksixActorProto
            {
                Actorid = actorId, Name = actor.Name, BetNum = actor.Bets.Count,
                Total = period.Prizes.GetValueOrDefault(actorId)?.Sum(prize => prize.Lingfu) ?? 0,
                Lv = actor.Level, Job = actor.Job, ZsLv = actor.Rebirth, TransLv = actor.Ascension
            };
            brief.List.Add(entry);
        }
        return brief;
    }
}
