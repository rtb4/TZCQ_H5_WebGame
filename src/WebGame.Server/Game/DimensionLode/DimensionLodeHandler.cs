using Google.Protobuf;
using WebGame.Server.DimensionLodeProtocol;

namespace WebGame.Server;

/// <summary>
/// 740 次元挖矿（PackageID.Mine=49，客户端 DimensionLodeCC 333143）协议接入：
/// C49/6 c2sCrossOre → S49/6 s2cCrossOre + S49/8 s2cCrossOreInfo；
/// C49/7 c2sCrossOreLog → S49/7 s2cCrossOreLog（持久化日志）；
/// C49/8 c2sCrossStartOre{lv} → S49/14 s2cCrossOreResult + S49/8 + S49/6；
/// r202 追加：C49/9 c2sCrossOrePlunder{aid} 掠夺 → S49/13 战果 + S49/8 + S49/7 + S49/6，目标在线时推 S49/16；
/// C49/10 c2sCrossOreRevenge{aid,sid,time} 复仇 → S49/13 + S49/8 + S49/7 + S49/6。
/// r203 追加：C49/11 c2sCrossOreReqHelp{time} 求助（无回包，持久化 askHelpCD 冷却）；
/// C49/12 c2sCrossOreLink{aid,time} 检查帮助 → S49/12 s2cCrossOreLineResult{result}；
/// C49/13 c2sCrossOreHelp{aid,sid,name,job,time,helpAid} 帮助战斗 → S49/13 warType=3 + S49/8 + S49/7 + S49/6，
/// 成功时被帮助者在线推 S49/15 s2cCrossOreHeloSuccess{name=帮助者名} + S49/7 + S49/6。
/// r204 追加：C49/8 雇佣接入 517 双倍特权（双倍扣费/双倍奖励/S49/14 specAttr=true/ore+2）与 C0/84→S0/85 取消设置同步；
/// r215 已接入 S49/9 实时伤害推送（三段累计 panel power 序列）；r217 修正复仇 PlunderPlan.ActorSid 并实测 C49/10/C49/13 S49/9；
/// C49/17 诅咒经 r217 主包核对无调用点（怼一下/诅咒按钮实际发 sendRevenge C49/10），真实 1v1 克隆战斗场景未实现；详见 DimensionLodeHelper.Status。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>注册 740 次元挖矿协议 C49/6、7、8、9、10、11、12、13（r201+r202+r203）。</summary>
    private void RegisterDimensionLodeHandlers()
    {
        RegisterEmpty(DimensionLodeHelper.PackageId, 6, QueryDimensionLodeBaseAsync);
        RegisterEmpty(DimensionLodeHelper.PackageId, 7, QueryDimensionLodeLogAsync);
        RegisterProtobuf(DimensionLodeHelper.PackageId, 8, c2sCrossStartOre.Parser, StartDimensionLodeOreAsync,
            rejectUnknownFields: true);
        RegisterProtobuf(DimensionLodeHelper.PackageId, 9, c2sCrossOrePlunder.Parser, PlunderDimensionLodeAsync,
            rejectUnknownFields: true);
        RegisterProtobuf(DimensionLodeHelper.PackageId, 10, c2sCrossOreRevenge.Parser, RevengeDimensionLodeAsync,
            rejectUnknownFields: true);
        RegisterProtobuf(DimensionLodeHelper.PackageId, 11, c2sCrossOreReqHelp.Parser, ReqHelpDimensionLodeAsync,
            rejectUnknownFields: true);
        RegisterProtobuf(DimensionLodeHelper.PackageId, 12, c2sCrossOreLink.Parser, CheckHelpDimensionLodeAsync,
            rejectUnknownFields: true);
        RegisterProtobuf(DimensionLodeHelper.PackageId, 13, c2sCrossOreHelp.Parser, HelpFightDimensionLodeAsync,
            rejectUnknownFields: true);
    }

    /// <summary>C49/6 基地信息：先按 UTC+8 业务日/到期清理维护角色状态（必要时提交），再下发 S49/6 与 S49/8。</summary>
    /// <param name="session">当前会话。</param>
    private async Task QueryDimensionLodeBaseAsync(ClientSession session)
    {
        RoleInfo role = roles.Peek(session);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (DimensionLodeHelper.NeedsMaintenance(role, config, now))
            role = await CommitGameplayAsync(session, candidate =>
                DimensionLodeHelper.Normalize(candidate, config, now));
        await SendDimensionLodeBaseAsync(session, role);
        await SendAsync(session, DimensionLodeHelper.PackageId, 8,
            DimensionLodeHelper.InfoResponse(role).ToByteArray());
    }

    /// <summary>C49/7 日志：下发角色持久化的掠夺/复仇日志（按时间倒序，过期可复仇折算超时）。</summary>
    /// <param name="session">当前会话。</param>
    private async Task QueryDimensionLodeLogAsync(ClientSession session)
    {
        RoleInfo role = roles.Peek(session);
        await SendAsync(session, DimensionLodeHelper.PackageId, 7,
            DimensionLodeHelper.LogResponse(role, config, DateTimeOffset.UtcNow).ToByteArray());
    }

    /// <summary>
    /// C49/8 雇佣矿工：独立候选内校验系统 740 开放/次数上限/无在场矿工/配置消耗，扣 cost 并发放 rewards（双倍时段×2，
    /// 517 双倍特权再×2）与 513/514/515 特权加成；提交成功后推送 S49/14（DigResultPanel，specAttr=517 激活）、
    /// S49/8（已用次数）与 S49/6（全服矿工 specAttr），并写 r201 日志（r204 起记录 517 双倍标记）。
    /// 失败/重复/次数用尽/消耗不足抛 GameplayException 回滚，无奖励与次数副作用。
    /// </summary>
    /// <param name="session">持账号门的会话。</param>
    /// <param name="request">C49/8 请求（lv = CrossOerConfig 矿工档位 1..3）。</param>
    private async Task StartDimensionLodeOreAsync(ClientSession session, c2sCrossStartOre request)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        DimensionLodeHelper.HireResult? result = null;
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            result = DimensionLodeHelper.Hire(candidate, config, request.Lv, now);
        });
        DimensionLodeHelper.HireResult hire = result!;
        await SendAsync(session, DimensionLodeHelper.PackageId, 14,
            DimensionLodeHelper.ResultResponse(hire).ToByteArray());
        await SendAsync(session, DimensionLodeHelper.PackageId, 8,
            DimensionLodeHelper.InfoResponse(after).ToByteArray());
        await SendDimensionLodeBaseAsync(session, after);
        string detail = string.Join("、", hire.Rewards.Select(item => $"{item.Type}:{item.Id}x{item.Count}"));
        string bonus = string.Join("、", hire.PrivilegeRewards.Select(item => $"{item.Type}:{item.Id}x{item.Count}"));
        string bonusText = hire.PrivilegeRewards.Count > 0 ? $" 特权加成{hire.PrivilegeRewards.Count}项 {bonus}" : "";
        UIMessage.SendLogger(
            $"次元挖矿：角色{after.ActorId} 雇佣矿工Lv{hire.WorkerLv} 今日已用挖矿次数" +
            $"{DimensionLodeHelper.Counter(after, DimensionLodeHelper.OreKey)} 奖励{hire.Rewards.Count}项 {detail}" +
            $"{(hire.Double ? " 双倍时段" : "")}{(hire.SpecAttr ? " 特权517双倍消耗" : "")}{bonusText} endTime={hire.EndTime}（r201 C49/8）");
    }

    /// <summary>
    /// C49/9 掠夺：读取全服角色快照与目标矿工，先在目标账号门下提交目标矿工 plunderer 与可复仇日志，
    /// 再提交攻击者每日 plunder 次数/奖励/日志；回 S49/13 战果 + S49/8 + S49/7 + S49/6，目标在线时推 S49/16+S49/7+S49/6。
    /// 失败分支不修改目标角色，仅写攻击者失败日志并回 S49/13 result=0。
    /// </summary>
    /// <param name="session">持账号门的会话。</param>
    /// <param name="request">C49/9 请求（aid = 目标玩家 ActorId）。</param>
    private async Task PlunderDimensionLodeAsync(ClientSession session, c2sCrossOrePlunder request)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        long targetAid = ParseDimensionLodeAid(request.Aid);
        RoleInfo[] roster = await ReadRankingRolesAsync();
        RoleInfo actor = roles.Get(session);
        DimensionLodeHelper.PlunderPlan plan = DimensionLodeHelper.PlanPlunder(actor, roster, config,
            settings.ServerId, targetAid, now);
        RoleInfo? targetAfter = null;
        if (plan.Result == 1)
        {
            RoleInfo target = roster.First(item => item.ActorId == targetAid);
            SemaphoreSlim gate = AccountGate(target.AccountId);
            bool sameAccount = target.AccountId == session.AccountId;
            bool locked = sameAccount || await gate.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            if (!locked) throw new GameplayException("目标玩家正忙，请稍后重试。");
            try
            {
                targetAfter = await CommitDimensionLodeOtherRoleAsync(target.AccountId, target.ActorId, candidate =>
                    DimensionLodeHelper.ApplyPlunderToTarget(candidate, config, plan, now));
            }
            finally
            {
                if (!sameAccount) gate.Release();
            }
        }
        DimensionLodeHelper.PlunderPlan committed = plan;
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            committed = DimensionLodeHelper.ApplyPlunderToActor(candidate, config, plan, now);
        });
        await SendDimensionLodeWarDamageAsync(session, committed.ActorAid, committed.ActorPower,
            committed.TargetAid, committed.TargetPower);
        await SendAsync(session, DimensionLodeHelper.PackageId, 13,
            DimensionLodeHelper.WarResultResponse(committed).ToByteArray());
        await SendAsync(session, DimensionLodeHelper.PackageId, 8,
            DimensionLodeHelper.InfoResponse(after).ToByteArray());
        await SendAsync(session, DimensionLodeHelper.PackageId, 7,
            DimensionLodeHelper.LogResponse(after, config, now).ToByteArray());
        await SendDimensionLodeBaseAsync(session, after);
        string rewardText = string.Join("、", committed.Rewards.Select(item => $"{item.Type}:{item.Id}x{item.Count}"));
        UIMessage.SendLogger(
            $"次元挖矿：角色{after.ActorId} 掠夺目标{committed.TargetAid} 矿工Lv{committed.WorkerLv} " +
            $"结果={(committed.Result == 1 ? "成功" : "失败")} 战力{after.ActorId}:{committed.ActorPower:0}/{committed.TargetAid}:{committed.TargetPower:0} " +
            $"目标双倍={committed.Double} 今日掠夺次数{DimensionLodeHelper.Counter(after, DimensionLodeHelper.PlunderKey)}" +
            $"{(committed.Rewards.Count > 0 ? $" 奖励{committed.Rewards.Count}项 {rewardText}" : "")}（r202 C49/9）");
        if (committed.Result == 1 && targetAfter is not null)
            await PushDimensionLodePlunderNoticeAsync(session, after, targetAfter);
    }

    /// <summary>
    /// C49/10 复仇：事务内匹配自身日志并结算复仇战斗（简化 panel power 比较）；
    /// 回 S49/13 战果 + S49/8 + S49/7 + S49/6。超时/已复仇/不存在/不匹配由 GameplayException 回滚并回失败提示。
    /// </summary>
    /// <param name="session">持账号门的会话。</param>
    /// <param name="request">C49/10 请求（aid/sid/time 对应 S49/7 日志条目）。</param>
    private async Task RevengeDimensionLodeAsync(ClientSession session, c2sCrossOreRevenge request)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        long targetAid = ParseDimensionLodeAid(request.Aid);
        DimensionLodeHelper.PlunderPlan? plan = null;
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            plan = DimensionLodeHelper.Revenge(candidate, config, targetAid, request.Sid, request.Time,
                settings.ServerId, now);
        });
        DimensionLodeHelper.PlunderPlan committed = plan!;
        await SendDimensionLodeWarDamageAsync(session, committed.ActorAid, committed.ActorPower,
            committed.TargetAid, committed.TargetPower);
        await SendAsync(session, DimensionLodeHelper.PackageId, 13,
            DimensionLodeHelper.WarResultResponse(committed).ToByteArray());
        await SendAsync(session, DimensionLodeHelper.PackageId, 8,
            DimensionLodeHelper.InfoResponse(after).ToByteArray());
        await SendAsync(session, DimensionLodeHelper.PackageId, 7,
            DimensionLodeHelper.LogResponse(after, config, now).ToByteArray());
        await SendDimensionLodeBaseAsync(session, after);
        string rewardText = string.Join("、", committed.Rewards.Select(item => $"{item.Type}:{item.Id}x{item.Count}"));
        UIMessage.SendLogger(
            $"次元挖矿：角色{after.ActorId} 复仇目标{committed.TargetAid} 矿工Lv{committed.WorkerLv} " +
            $"结果={(committed.Result == 1 ? "成功" : "失败")} 战力{committed.ActorPower:0}/{committed.TargetPower:0} " +
            $"双倍={committed.Double}" +
            $"{(committed.Rewards.Count > 0 ? $" 奖励{committed.Rewards.Count}项 {rewardText}" : "")}（r202 C49/10）");
    }

    /// <summary>
    /// C49/11 求助：事务内校验系统开放/已加入行会/自身可复仇日志未过期/askHelpCD 冷却并持久化求助时间；
    /// 无 s2c 回包（对齐主包 DimensionLodeCC.sendHelp 与本地 TipsSuc DimensionLode27）。拒绝由 GameplayException 回滚。
    /// </summary>
    /// <param name="session">持账号门的会话。</param>
    /// <param name="request">C49/11 请求（time = S49/7 日志时间）。</param>
    private async Task ReqHelpDimensionLodeAsync(ClientSession session, c2sCrossOreReqHelp request)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        DimensionLodeHelper.AskHelpResult? result = null;
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            result = DimensionLodeHelper.AskHelp(candidate, config, request.Time, now);
        });
        DimensionLodeHelper.AskHelpResult asked = result!;
        UIMessage.SendLogger(
            $"次元挖矿：角色{after.ActorId} 发起求助 日志时间{asked.LogTime:0} 矿工Lv{asked.WorkerLv} " +
            $"双倍={asked.Double} 掠夺者{asked.PlundererAid} 战力{asked.PlundererPower:0} " +
            $"冷却{Math.Max(0, DimensionLodeHelper.AskHelpCD(config))}s（r203 C49/11）");
    }

    /// <summary>
    /// C49/12 检查帮助（只读）：校验非自己/已加入行会/同公会，按求助者日志返回
    /// S49/12 result 1=可帮助、2=已完成复仇、3=已失效；不修改任何角色状态。
    /// </summary>
    /// <param name="session">当前会话。</param>
    /// <param name="request">C49/12 请求（aid = 求助者 ActorId，time = 日志时间）。</param>
    private async Task CheckHelpDimensionLodeAsync(ClientSession session, c2sCrossOreLink request)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        long askHelpAid = ParseDimensionLodeAid(request.Aid);
        RoleInfo[] roster = await ReadRankingRolesAsync();
        RoleInfo actor = roles.Get(session);
        int result = DimensionLodeHelper.CheckHelp(actor, roster, config, askHelpAid, request.Time, now);
        await SendAsync(session, DimensionLodeHelper.PackageId, 12,
            DimensionLodeHelper.LineResultResponse(result).ToByteArray());
        UIMessage.SendLogger(
            $"次元挖矿：角色{actor.ActorId} 检查帮助 求助者{askHelpAid} 日志时间{request.Time:0} 结果{result}（r203 C49/12）");
    }

    /// <summary>
    /// C49/13 帮助战斗：读取全服角色快照，校验同公会/可复仇日志/每日帮助次数后按 panel power 简化结算；
    /// 胜利时先在求助者账号门下提交日志 flag2 与 plunderer 移除，再提交帮助者 help 次数/奖励/日志；
    /// 回 S49/13 warType=3 + S49/8 + S49/7 + S49/6，成功且被帮助者在线时推 S49/15 + S49/7 + S49/6。
    /// 失败分支不修改求助者，仅写帮助者失败日志并消耗一次帮助次数。
    /// </summary>
    /// <param name="session">持账号门的会话。</param>
    /// <param name="request">C49/13 请求（aid=lootAid、sid、name、job、time、helpAid=askHelpAid）。</param>
    private async Task HelpFightDimensionLodeAsync(ClientSession session, c2sCrossOreHelp request)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        long lootAid = ParseDimensionLodeAid(request.Aid);
        long helpAid = ParseDimensionLodeAid(request.HelpAid);
        RoleInfo[] roster = await ReadRankingRolesAsync();
        RoleInfo actor = roles.Get(session);
        DimensionLodeHelper.HelpPlan plan = DimensionLodeHelper.PlanHelp(actor, roster, config,
            lootAid, request.Sid, request.Name ?? "", request.Job, request.Time, helpAid, now);
        RoleInfo? victimAfter = null;
        if (plan.Result == 1)
        {
            RoleInfo victim = roster.First(item => item.ActorId == helpAid);
            SemaphoreSlim gate = AccountGate(victim.AccountId);
            bool sameAccount = victim.AccountId == session.AccountId;
            bool locked = sameAccount || await gate.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            if (!locked) throw new GameplayException("目标玩家正忙，请稍后重试。");
            try
            {
                victimAfter = await CommitDimensionLodeOtherRoleAsync(victim.AccountId, victim.ActorId, candidate =>
                    DimensionLodeHelper.ApplyHelpToVictim(candidate, config, plan, now));
            }
            finally
            {
                if (!sameAccount) gate.Release();
            }
        }
        DimensionLodeHelper.HelpPlan committed = plan;
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            committed = DimensionLodeHelper.ApplyHelpToActor(candidate, config, plan, now);
        });
        await SendDimensionLodeWarDamageAsync(session, committed.ActorAid, committed.ActorPower,
            committed.PlundererAid, committed.PlundererPower);
        await SendAsync(session, DimensionLodeHelper.PackageId, 13,
            DimensionLodeHelper.WarResultResponse(committed).ToByteArray());
        await SendAsync(session, DimensionLodeHelper.PackageId, 8,
            DimensionLodeHelper.InfoResponse(after).ToByteArray());
        await SendAsync(session, DimensionLodeHelper.PackageId, 7,
            DimensionLodeHelper.LogResponse(after, config, now).ToByteArray());
        await SendDimensionLodeBaseAsync(session, after);
        string rewardText = string.Join("、", committed.Rewards.Select(item => $"{item.Type}:{item.Id}x{item.Count}"));
        UIMessage.SendLogger(
            $"次元挖矿：角色{after.ActorId} 帮助{committed.VictimAid}复仇 掠夺者{committed.PlundererAid} " +
            $"矿工Lv{committed.WorkerLv} 结果={(committed.Result == 1 ? "成功" : "失败")} " +
            $"战力{committed.ActorPower:0}/{committed.PlundererPower:0} 双倍={committed.Double} " +
            $"今日帮助次数{committed.HelpTimes}" +
            $"{(committed.Rewards.Count > 0 ? $" 奖励{committed.Rewards.Count}项 {rewardText}" : "")}（r203 C49/13）");
        if (committed.Result == 1 && victimAfter is not null)
            await PushDimensionLodeHelpSuccessAsync(session, after, victimAfter);
    }

    /// <summary>r215 推送 S49/9 实时伤害序列（三段累计 damageProto{aid,damage}），客户端 postFightDamage 写入 damageInfo。</summary>
    private async Task SendDimensionLodeWarDamageAsync(ClientSession session, long actorAid, double actorPower,
        long targetAid, double targetPower)
    {
        foreach (s2cCrossOreWarDamage packet in DimensionLodeHelper.WarDamageSequence(actorAid, actorPower,
            targetAid, targetPower))
        {
            await SendAsync(session, DimensionLodeHelper.PackageId, 9, packet.ToByteArray());
        }
        UIMessage.SendLogger(
            $"次元挖矿：{DimensionLodeHelper.WarDamageSummary(actorAid, actorPower, targetAid, targetPower)}（r215 S49/9）");
    }

    /// <summary>被帮助者在线时推送 S49/15 帮助成功提示（name=帮助者名）、S49/7 更新日志与 S49/6 最新矿工列表。</summary>
    private async Task PushDimensionLodeHelpSuccessAsync(ClientSession actorSession, RoleInfo actor,
        RoleInfo victim)
    {
        ClientSession? victimSession = accounts.Values.FirstOrDefault(value =>
            value.Id != actorSession.Id && value.ActorId == victim.ActorId && value.Ready && !value.Superseded);
        if (victimSession is null) return;
        await SendAsync(victimSession, DimensionLodeHelper.PackageId, 15,
            DimensionLodeHelper.HelpSuccessResponse(actor.Name ?? "").ToByteArray());
        await SendAsync(victimSession, DimensionLodeHelper.PackageId, 7,
            DimensionLodeHelper.LogResponse(victim, config, DateTimeOffset.UtcNow).ToByteArray());
        RoleInfo[] roster = await ReadRankingRolesAsync();
        List<RoleInfo> merged = roster.Where(item => item.ActorId != victim.ActorId &&
            item.ActorId != actor.ActorId).ToList();
        merged.Add(actor);
        merged.Add(victim);
        await SendAsync(victimSession, DimensionLodeHelper.PackageId, 6,
            DimensionLodeHelper.BaseResponse(config, merged, settings.ServerId, DateTimeOffset.UtcNow).ToByteArray());
    }

    /// <summary>协议 aid 为 double，只接受正整数值并转换为角色 ActorId。</summary>
    internal static long ParseDimensionLodeAid(double aid)
    {
        if (!double.IsFinite(aid) || aid <= 0 || aid > long.MaxValue || Math.Abs(aid - Math.Truncate(aid)) > 0.0001)
            throw new GameplayException("目标玩家编号无效。");
        return (long)Math.Round(aid);
    }

    /// <summary>在目标账号门下提交另一角色的次元挖矿状态（在线目标走其会话 CommitGameplayAsync，离线目标直接保存角色行）。</summary>
    private async Task<RoleInfo> CommitDimensionLodeOtherRoleAsync(int accountId, long actorId, Action<RoleInfo> change)
    {
        if (accounts.TryGetValue(accountId, out ClientSession? online) && online.ActorId == actorId &&
            online.Ready && !online.Superseded)
            return await CommitGameplayAsync(online, change);
        ConfirmAccountSaves(accountId);
        RoleInfo role = roles.Merge(accountId, repository.GetRoles(accountId, settings.ServerId))
            .SingleOrDefault(value => value.ActorId == actorId) ??
            throw new GameplayException("目标角色不存在。");
        RoleInfo candidate = role.Clone();
        change(candidate);
        GameplayEventHelper.Refresh(candidate, config);
        RoleAttrHelper.Recalculate(candidate, config);
        try
        {
            await Task.Run(() => repository.SaveRole(candidate));
            roles.PublishOffline(candidate);
        }
        catch (SaveUncertainException ex)
        {
            roles.TrackOfflineUncertain(ex.Snapshot);
            throw;
        }
        return candidate.Clone();
    }

    /// <summary>目标玩家在线时推送 S49/16 掠夺提示、S49/7 更新日志与 S49/6 最新矿工 plunderer 列表。</summary>
    private async Task PushDimensionLodePlunderNoticeAsync(ClientSession actorSession, RoleInfo actor,
        RoleInfo target)
    {
        ClientSession? targetSession = accounts.Values.FirstOrDefault(value =>
            value.Id != actorSession.Id && value.ActorId == target.ActorId && value.Ready && !value.Superseded);
        if (targetSession is null) return;
        await SendAsync(targetSession, DimensionLodeHelper.PackageId, 16,
            new s2cCrossOrePlunderNotice
            {
                WorkerName = target.Name ?? "",
                PlundererName = actor.Name ?? ""
            }.ToByteArray());
        await SendAsync(targetSession, DimensionLodeHelper.PackageId, 7,
            DimensionLodeHelper.LogResponse(target, config, DateTimeOffset.UtcNow).ToByteArray());
        RoleInfo[] roster = await ReadRankingRolesAsync();
        List<RoleInfo> merged = roster.Where(item => item.ActorId != target.ActorId &&
            item.ActorId != actor.ActorId).ToList();
        merged.Add(actor);
        merged.Add(target);
        await SendAsync(targetSession, DimensionLodeHelper.PackageId, 6,
            DimensionLodeHelper.BaseResponse(config, merged, settings.ServerId, DateTimeOffset.UtcNow).ToByteArray());
    }

    /// <summary>切图/入图后按需同步；本轮仅从 C49/6/8/9/10 触发，不接管 34001 矿场地图进入。</summary>
    /// <param name="session">当前会话。</param><param name="role">当前角色快照。</param>
    private async Task SendDimensionLodeBaseAsync(ClientSession session, RoleInfo role)
    {
        RoleInfo[] roster = await ReadRankingRolesAsync();
        List<RoleInfo> merged = roster.Where(item => item.ActorId != role.ActorId).ToList();
        merged.Add(role);
        await SendAsync(session, DimensionLodeHelper.PackageId, 6,
            DimensionLodeHelper.BaseResponse(config, merged, settings.ServerId, DateTimeOffset.UtcNow).ToByteArray());
    }
}
