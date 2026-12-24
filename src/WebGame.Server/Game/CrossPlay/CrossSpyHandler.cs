using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>
/// 跨服刺探情报入口（客户端 KfAtkDefCC，系统号 133）。
/// 客户端面板一打开就同步读 <c>spyData.state</c>，而服务端原来对 133/1 零注册，
/// 登录又不推状态，spyData 一直是 undefined，面板直接抛异常、点“接取任务”没有任何反应。
/// 这里按 133/1(type,param) 的四段状态机补齐：接取 → 出情报(可刷新) → 一键刺探 → 交付领奖。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>绑定刺探情报的四个消息号。</summary>
    private void RegisterCrossSpyHandlers()
    {
        // 133/1 双向：上行 (type,param)，下行情报状态；type 0 只查状态。
        RegisterBinary(CrossSpyHelper.SystemId, CrossSpyHelper.InfoMsg, CrossSpyRequestAsync);
        // 133/2 雕像列表：本服只有一个区，没有可刺探的敌方雕像，如实回 0 条。
        RegisterBinary(CrossSpyHelper.SystemId, CrossSpyHelper.StatueMsg,
            (session, _) => SendCrossSpyStatuesAsync(session));
        // 133/5 目标名次：单服没有跨服名次，回 0 让面板按“无排名”显示。
        RegisterBinary(CrossSpyHelper.SystemId, CrossSpyHelper.RankMsg,
            (session, _) => SendCrossSpyTargetRankAsync(session));
    }

    /// <summary>下发刺探情报状态，登录与每次操作后都推一遍。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    internal Task SendCrossSpyInfoAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        return SendAsync(session, CrossSpyHelper.SystemId, CrossSpyHelper.InfoMsg,
            CrossSpyHelper.InfoBody(role, config));
    }

    /// <summary>下发参战区服列表：只有本服，客户端据此走单服口径（“可直接交付任务领奖”）。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    internal Task SendCrossSpyTopListAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        return SendAsync(session, CrossSpyHelper.SystemId, CrossSpyHelper.TopListMsg,
            CrossSpyHelper.TopListBody(role));
    }

    /// <summary>
    /// 登录后约1.5秒补推刺探状态。
    /// 客户端 KfAtkDefCC 只在登录被动收包，登录那一包若早于模块就绪就被丢掉，
    /// spyData 为 undefined，点“刺探情报员”打开的面板读不到数据、界面空白也不报错。
    /// </summary>
    /// <param name="session">当前会话。</param>
    /// <returns>补推完成的任务。</returns>
    private async Task AdvanceCrossSpyStateAsync(ClientSession session)
    {
        long due = session.CrossSpyStatePushAt;
        if (due == 0 || Environment.TickCount64 < due)
            return;
        session.CrossSpyStatePushAt = 0;
        await SendCrossSpyInfoAsync(session);
        await SendCrossSpyTopListAsync(session);
        UIMessage.SendLogger("刺探情报：入场后补推 133/1 与 133/57。");
    }

    /// <summary>雕像列表正文：条数 0，客户端不会画任何敌方雕像。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendCrossSpyStatuesAsync(ClientSession session) =>
        SendAsync(session, CrossSpyHelper.SystemId, CrossSpyHelper.StatueMsg, CrossPlayHelper.Ints(0));

    /// <summary>目标名次正文：单个 int 名次，单服固定 0。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendCrossSpyTargetRankAsync(ClientSession session) =>
        SendAsync(session, CrossSpyHelper.SystemId, CrossSpyHelper.RankMsg, CrossPlayHelper.Ints(0));

    /// <summary>刺探情报主入口：按 (type,param) 推进接取、出情报、刷新、一键刺探与交付。</summary>
    /// <param name="session">当前会话。</param>
    /// <param name="body">正文为两个小端 int：type、param。</param>
    /// <returns>提交与回推完成的任务。</returns>
    private async Task CrossSpyRequestAsync(ClientSession session, byte[] body)
    {
        int type = body.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(body) : 0;
        int param = body.Length >= 8 ? BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4)) : 0;
        RoleInfo role = roles.Get(session);
        CrossSpyHelper.ResetIfNewDay(role);
        UIMessage.SendLogger($"刺探请求 type={type} param={param} 状态={CrossSpyHelper.State(role)} " +
            $"次数={CrossSpyHelper.Used(role)} 品质={CrossSpyHelper.Grade(role)}");
        switch (type)
        {
            case 0:
                await SendCrossSpyInfoAsync(session);
                return;
            case 1:
                await CrossSpyAcceptAsync(session, role);
                return;
            case 2:
                await CrossSpyRollAsync(session, role, param == 1);
                return;
            case 3:
            case 4:
                await CrossSpyDeliverAsync(session, role);
                return;
            default:
                throw new GameplayException("未知的刺探请求。");
        }
    }

    /// <summary>接取刺探任务：每天次数受 CrossAtkDefBaseConfig.spyCount 限制，接取即出情报。</summary>
    /// <remarks>
    /// 客户端 KfSpyAcpAndSmtPanel 在 state=hasGet(1) 时会自行补发 133/1(type=2) 要情报，
    /// 但面板只在开面板/收到 133/1 回包时重绘，回包若停留在 hasGet 就表现为“点了领取没反应”。
    /// 这里接取与出情报放在同一次提交里，直接进入 freShSpy(2)，面板立刻显示情报与“前往刺探”。
    /// </remarks>
    /// <param name="session">当前会话。</param><param name="role">权威角色。</param>
    /// <returns>提交与回推完成的任务。</returns>
    private async Task CrossSpyAcceptAsync(ClientSession session, RoleInfo role)
    {
        if (CrossSpyHelper.State(role) != CrossSpyHelper.StateNone)
        {
            await SendCrossSpyInfoAsync(session);
            return;
        }
        int used = CrossSpyHelper.Used(role), limit = CrossSpyHelper.Limit(config);
        // 历史链路只接取不出情报，面板反复重发 getTask 把当日计数顶到远超上限（实测 522/2）。
        // 超过上限只可能是坏账，按 0 重新计数，否则客户端 leftSpyMaxTime-spyTime<=0 连包都不发。
        if (used > limit)
        {
            UIMessage.SendLogger($"刺探情报：次数异常 {used}/{limit}，按0重计。");
            used = 0;
        }
        if (used >= limit)
            throw new GameplayException("今日刺探任务领取次数不足。");
        int grade = CrossSpyHelper.RollGrade(), statue = Random.Shared.Next(1, 4), next = used + 1;
        await CommitGameplayAsync(session, candidate =>
        {
            // roles.Get 返回的是克隆，入口 ResetIfNewDay 写的日切键不会进权威角色；
            // 提交里必须自己盖日切，否则下一次请求又按“新的一天”把刚接取的状态清回 0（点了永远没反应）。
            candidate.Game.Counters[CrossSpyHelper.DayKey] = ItemUseCountHelper.CurrentDay();
            candidate.Game.Counters[CrossSpyHelper.UsedKey] = next;
            candidate.Game.Counters[CrossSpyHelper.StateKey] = CrossSpyHelper.StateReady;
            candidate.Game.Counters[CrossSpyHelper.GradeKey] = grade;
            candidate.Game.Counters[CrossSpyHelper.StatueKey] = statue;
        });
        UIMessage.SendLogger($"刺探情报：接取第{next}/{limit}次，情报品质{grade}，目标雕像{statue}。");
        await SendCrossSpyInfoAsync(session);
    }

    /// <summary>
    /// 出情报或刷新：接取后的第一次免费给一条情报；之后普通刷新按当前品质 upCost 扣费并重抽品质，
    /// param=1 是一键刺探，按当前品质 cost 扣费后直接进入可交付状态。
    /// </summary>
    /// <param name="session">当前会话。</param><param name="role">权威角色。</param><param name="oneKey">是否一键刺探。</param>
    /// <returns>提交与回推完成的任务。</returns>
    private async Task CrossSpyRollAsync(ClientSession session, RoleInfo role, bool oneKey)
    {
        int state = CrossSpyHelper.State(role);
        if (state == CrossSpyHelper.StateNone)
            throw new GameplayException("请先领取刺探任务。");
        bool firstRoll = state == CrossSpyHelper.StateAccepted;
        int grade = firstRoll ? CrossSpyHelper.RollGrade() : CrossSpyHelper.Grade(role);
        if (grade <= 0) grade = CrossSpyHelper.RollGrade();
        // 一键刺探不再重抽品质，直接刺探手上这条；刷新才会换品质。
        RewardInfo[] cost = oneKey
            ? CrossSpyHelper.Cost(config, grade, "cost")
            : firstRoll ? [] : CrossSpyHelper.Cost(config, grade, "upCost");
        int nextGrade = oneKey || firstRoll ? grade : CrossSpyHelper.RollGrade();
        int statue = Random.Shared.Next(1, 4);
        int nextState = oneKey ? CrossSpyHelper.StateSpied : CrossSpyHelper.StateReady;
        await CommitGameplayAsync(session, candidate =>
        {
            if (cost.Length > 0)
                RewardHelper.Consume(candidate, config, cost);
            candidate.Game.Counters[CrossSpyHelper.DayKey] = ItemUseCountHelper.CurrentDay();
            candidate.Game.Counters[CrossSpyHelper.StateKey] = nextState;
            candidate.Game.Counters[CrossSpyHelper.GradeKey] = nextGrade;
            candidate.Game.Counters[CrossSpyHelper.StatueKey] = statue;
            // 跨服战令「屠龙战场刺探情报N次」：一键刺探真正出情报才算刺探过一次。
            if (nextState == CrossSpyHelper.StateSpied)
            {
                string doneKey = $"spy:done:{ItemUseCountHelper.CurrentDay()}";
                candidate.Game.Counters[doneKey] = candidate.Game.Counters.GetValueOrDefault(doneKey) + 1;
                // 神龙启示录278「完成1次刺探情报」是永久任务，读持久累计而不是当日计数。
                candidate.Game.Counters["spy:total"] = candidate.Game.Counters.GetValueOrDefault("spy:total") + 1;
            }
        });
        await SendCrossSpyInfoAsync(session);
        await SendAsync(session, CrossSpyHelper.SystemId, CrossSpyHelper.RefreshMsg, CrossPlayHelper.Ints(1));
    }

    /// <summary>交付刺探：按当前品质发 openDay 奖励、清空情报，并推结算奖励弹窗。</summary>
    /// <param name="session">当前会话。</param><param name="role">权威角色。</param>
    /// <returns>提交与回推完成的任务。</returns>
    private async Task CrossSpyDeliverAsync(ClientSession session, RoleInfo role)
    {
        if (CrossSpyHelper.State(role) < CrossSpyHelper.StateReady)
            throw new GameplayException("还没有可交付的刺探情报。");
        int grade = Math.Max(1, CrossSpyHelper.Grade(role));
        RewardInfo[] rewards = CrossSpyHelper.Rewards(config, grade);
        await CommitGameplayAsync(session, candidate =>
        {
            if (rewards.Length > 0)
                RewardHelper.Apply(candidate, config, rewards);
            candidate.Game.Counters[CrossSpyHelper.DayKey] = ItemUseCountHelper.CurrentDay();
            candidate.Game.Counters[CrossSpyHelper.StateKey] = CrossSpyHelper.StateNone;
            candidate.Game.Counters[CrossSpyHelper.GradeKey] = 0;
            candidate.Game.Counters[CrossSpyHelper.StatueKey] = 0;
        });
        await SendCrossSpyInfoAsync(session);
        await SendAsync(session, CrossSpyHelper.AwardSystemId, CrossSpyHelper.AwardMessageId,
            CrossSpyHelper.AwardBody(rewards));
    }
}
