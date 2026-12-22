using Google.Protobuf;

namespace WebGame.Server;

/// <summary>飞剑系统81的真实字段布局与候选提交入口，不接管已有支付、技能和衣柜协议。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>显式注册飞剑查询和操作；未知消息不会收到伪造空回包。</summary>
    private void RegisterFlyingSwordHandlers()
    {
        RegisterProtobuf(81, 1, Protocol.c2sHiddenWeaponInfo.Parser, QueryFlyingSwordAsync, rejectUnknownFields: true);
        RegisterProtobuf(81, 3, Protocol.c2sHiddenWeaponClaimExp.Parser, ClaimFlyingSwordExperienceAsync, rejectUnknownFields: true);
        RegisterProtobuf(81, 4, Protocol.c2sHiddenWeaponClaimLevel.Parser, ClaimFlyingSwordLevelAsync, rejectUnknownFields: true);
        RegisterProtobuf(81, 5, Protocol.c2sHiddenWeaponUnlock.Parser, UnlockFlyingSwordAsync, rejectUnknownFields: true);
        RegisterProtobuf(81, 7, Protocol.c2sHiddenWeaponAutoExp.Parser, QueryFlyingSwordAutoExperienceAsync, rejectUnknownFields: true);
        RegisterProtobuf(81, 11, Protocol.c2sHiddenWeaponGiftProgress.Parser, QueryFlyingSwordGiftsAsync, rejectUnknownFields: true);
        RegisterProtobuf(81, 12, Protocol.c2sHiddenWeaponAdventureInfo.Parser, QueryFlyingSwordAdventureAsync, rejectUnknownFields: true);
        RegisterProtobuf(81, 14, Protocol.c2sHiddenWeaponAdventureClaim.Parser, ClaimFlyingSwordAdventureAsync, rejectUnknownFields: true);
        RegisterProtobuf(81, 15, Protocol.c2sHiddenWeaponAdventureDraw.Parser, DrawFlyingSwordAdventureAsync, rejectUnknownFields: true);
        RegisterProtobuf(81, 16, Protocol.c2sHiddenWeaponAdventureSelect.Parser, SelectFlyingSwordAdventureAsync, rejectUnknownFields: true);
        RegisterProtobuf(81, 17, Protocol.c2sHiddenWeaponAdventureLock.Parser, LockFlyingSwordAdventureAsync, rejectUnknownFields: true);
        RegisterProtobuf(81, 18, Protocol.c2sHiddenWeaponAdventureReset.Parser, ResetFlyingSwordAdventureAsync, rejectUnknownFields: true);
    }

    /// <summary>查询已提交飞剑状态，不产生奖励或新的随机结果。</summary>
    /// <param name="session">持账号门的当前会话。</param><param name="request">原生空请求。</param>
    /// <returns>完整状态发送任务。</returns>
    private Task QueryFlyingSwordAsync(ClientSession session, Protocol.c2sHiddenWeaponInfo request) =>
        SendFlyingSwordStateAsync(session, roles.Get(session));

    /// <summary>在同一候选中结算经验球、领取统计和新段位。</summary>
    /// <param name="session">持账号门的当前会话。</param><param name="request">球类型及自动领取标记。</param>
    /// <returns>保存及状态同步完成任务。</returns>
    private async Task ClaimFlyingSwordExperienceAsync(ClientSession session, Protocol.c2sHiddenWeaponClaimExp request)
    {
        if (request.IsAuto is not (0 or 1)) throw new GameplayException("飞剑领取标记无效。");
        if (request.Type == 2)
        {
            await ClaimFlyingSwordGuildExperienceAsync(session, request.IsAuto == 1);
            return;
        }
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
            FlyingSwordHelper.ClaimExperience(candidate, config, request.Type, request.IsAuto == 1));
        await SendFlyingSwordCoreAsync(session, role);
    }

    /// <summary>领取行会共享球：先在角色候选里算出可领额度，保存成功后再从行会行扣减同样的量。</summary>
    /// <param name="session">持账号门的当前会话。</param><param name="automatic">是否为自动领取。</param>
    /// <returns>保存、行会扣减与状态同步任务。</returns>
    private async Task ClaimFlyingSwordGuildExperienceAsync(ClientSession session, bool automatic)
    {
        RoleInfo current = roles.Get(session);
        GuildRecord guild = guildStore.ByRole(current.ActorId) ??
            throw new GameplayException("尚未加入行会，无法领取行会共享飞剑经验。");
        long claimed = 0;
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
            claimed = FlyingSwordHelper.ClaimGuildExperience(candidate, config,
                FlyingSwordHelper.GuildBall(candidate, config, guild), automatic));
        if (claimed > 0)
            guildStore.Mutate(guild, record =>
                record.FlyingSwordBallExp = Math.Max(0, record.FlyingSwordBallExp - claimed));
        await SendFlyingSwordCoreAsync(session, role);
        await SendFlyingSwordGuildBallAsync(session, role);
    }

    /// <summary>领取准确段位奖励，重复请求不重复发放物品。</summary>
    /// <param name="session">持账号门的当前会话。</param><param name="request">准确配置段位。</param>
    /// <returns>候选保存及同步任务。</returns>
    private async Task ClaimFlyingSwordLevelAsync(ClientSession session, Protocol.c2sHiddenWeaponClaimLevel request)
    {
        RoleInfo current = roles.Get(session);
        if (!current.Game.FlyingSword.AwardedLevels.Contains(request.Lv))
            current = await CommitGameplayAsync(session, candidate =>
                FlyingSwordHelper.ClaimLevel(candidate, config, request.Lv));
        await SendFlyingSwordCoreAsync(session, current);
    }

    /// <summary>消费剑魄解锁领取权限；已经成功的重传只恢复事实。</summary>
    /// <param name="session">当前会话。</param><param name="request">原生空请求。</param>
    /// <returns>保存和状态发送任务。</returns>
    private async Task UnlockFlyingSwordAsync(ClientSession session, Protocol.c2sHiddenWeaponUnlock request)
    {
        RoleInfo role = roles.Get(session);
        if (!role.Game.FlyingSword.Unlocked)
            role = await CommitGameplayAsync(session, candidate => FlyingSwordHelper.Unlock(candidate, config));
        await SendFlyingSwordCoreAsync(session, role);
    }

    /// <summary>发送当日实际自动领取所得经验，不将提示查询当作领取。</summary>
    /// <param name="session">当前会话。</param><param name="request">原生空查询。</param>
    /// <returns>81/7发送任务。</returns>
    private Task QueryFlyingSwordAutoExperienceAsync(ClientSession session, Protocol.c2sHiddenWeaponAutoExp request) =>
        SendAsync(session, 81, 7, new Protocol.s2cHiddenWeaponAutoExp
        { Exp = roles.Get(session).Game.FlyingSword.AutoClaimedExperience }.ToByteArray());

    /// <summary>按原生负一枚举或准确编号查询神技礼包门槛和购买事实。</summary>
    /// <param name="session">当前会话。</param><param name="request">负一或一至三。</param>
    /// <returns>礼包状态发送任务。</returns>
    private Task QueryFlyingSwordGiftsAsync(ClientSession session, Protocol.c2sHiddenWeaponGiftProgress request) =>
        SendFlyingSwordGiftsAsync(session, roles.Get(session), request.Id);

    /// <summary>查询全部槽位和已经确定的候选；无刷新消费和随机副作用。</summary>
    /// <param name="session">当前会话。</param><param name="request">原生空请求。</param>
    /// <returns>奇遇状态发送任务。</returns>
    private Task QueryFlyingSwordAdventureAsync(ClientSession session, Protocol.c2sHiddenWeaponAdventureInfo request) =>
        SendFlyingSwordAdventureAsync(session, roles.Get(session));

    /// <summary>领取槽位抽取资格；81/14只确认资格，不伪造配置不存在的物品。</summary>
    /// <param name="session">当前会话。</param><param name="request">槽位编号。</param>
    /// <returns>候选保存和领取确认发送任务。</returns>
    private async Task ClaimFlyingSwordAdventureAsync(ClientSession session, Protocol.c2sHiddenWeaponAdventureClaim request)
    {
        await CommitGameplayAsync(session, candidate => FlyingSwordAdventureHelper.ClaimSlot(candidate, config, request.Id));
        await SendAsync(session, 81, 14, new Protocol.s2cHiddenWeaponAdventureClaim { Id = request.Id }.ToByteArray());
    }

    /// <summary>原生op1只查已抽候选，op2才扣费并产生一次新的三选一。</summary>
    /// <param name="session">当前会话。</param><param name="request">槽位与操作。</param>
    /// <returns>保存及候选发送任务。</returns>
    private async Task DrawFlyingSwordAdventureAsync(ClientSession session, Protocol.c2sHiddenWeaponAdventureDraw request)
    {
        if (request.Op is not (1 or 2)) throw new GameplayException("飞剑奇遇操作无效。");
        RoleInfo role = roles.Get(session);
        if (request.Op == 2)
            role = await CommitGameplayAsync(session, candidate => FlyingSwordAdventureHelper.Draw(candidate, config, request.Id));
        await SendFlyingSwordCandidatesAsync(session, role, request.Id, request.Op);
    }

    /// <summary>将客户端一基位置转换为已经持久化的准确奇遇，禁止请求任意库编号。</summary>
    /// <param name="session">当前会话。</param><param name="request">槽位及一基位置。</param>
    /// <returns>选择保存与确认任务。</returns>
    private async Task SelectFlyingSwordAdventureAsync(ClientSession session, Protocol.c2sHiddenWeaponAdventureSelect request)
    {
        int library = 0;
        await CommitGameplayAsync(session, candidate =>
        {
            FlyingSwordAdventureSlotInfo slot = RequireFlyingSwordSlot(candidate, request.Id);
            if (request.Idx < 1 || request.Idx > slot.Candidates.Count)
                throw new GameplayException("飞剑奇遇候选位置无效。");
            library = slot.Candidates[request.Idx - 1].LibId;
            FlyingSwordAdventureHelper.Select(candidate, config, request.Id, library);
        });
        await SendAsync(session, 81, 16, new Protocol.s2cHiddenWeaponAdventureSelect
        { Id = request.Id, Idx = request.Idx, LibId = library }.ToByteArray());
    }

    /// <summary>在账号门及独立候选内切换准确位置锁定，客户端只提供位置不提供授权值。</summary>
    /// <param name="session">当前会话。</param><param name="request">槽位与一基候选位置。</param>
    /// <returns>锁定保存和原生确认任务。</returns>
    private async Task LockFlyingSwordAdventureAsync(ClientSession session, Protocol.c2sHiddenWeaponAdventureLock request)
    {
        bool locked = false;
        int library = 0;
        await CommitGameplayAsync(session, candidate =>
        {
            FlyingSwordAdventureSlotInfo slot = RequireFlyingSwordSlot(candidate, request.Id);
            if (request.Idx < 1 || request.Idx > slot.Candidates.Count)
                throw new GameplayException("飞剑奇遇锁定位置无效。");
            library = slot.Candidates[request.Idx - 1].LibId;
            locked = !slot.Candidates[request.Idx - 1].Locked;
            FlyingSwordAdventureHelper.ToggleLock(candidate, config, request.Id, request.Idx - 1, locked);
        });
        await SendAsync(session, 81, 17, new Protocol.s2cHiddenWeaponAdventureLock
        { Id = request.Id, Idx = request.Idx, LibId = library, IsLock = locked ? 1 : 0 }.ToByteArray());
    }

    /// <summary>支付重置并清除本轮来源，通过全量状态恢复界面；客户端没有81/18回包。</summary>
    /// <param name="session">当前会话。</param><param name="request">原生空请求。</param>
    /// <returns>候选保存及全量恢复任务。</returns>
    private async Task ResetFlyingSwordAdventureAsync(ClientSession session, Protocol.c2sHiddenWeaponAdventureReset request)
    {
        RoleInfo role = await CommitGameplayAsync(session, candidate => FlyingSwordAdventureHelper.Reset(candidate, config));
        await SendFlyingSwordAdventureAsync(session, role);
    }

    /// <summary>读取已验证槽位，异常请求不会创建新槽位。</summary>
    /// <param name="role">角色事实。</param><param name="id">准确编号。</param><returns>现有槽位。</returns>
    private static FlyingSwordAdventureSlotInfo RequireFlyingSwordSlot(RoleInfo role, int id) =>
        role.Game.FlyingSword.Adventure.Slots.TryGetValue(id, out var slot) ? slot :
            throw new GameplayException("飞剑奇遇槽位无效。");

    /// <summary>编码主状态，行会经验统计保留零，fixQg启用修正后的累计经验公式。</summary>
    /// <param name="role">已保存角色。</param><returns>真实81/1消息。</returns>
    private static Protocol.s2cHiddenWeaponInfo FlyingSwordCore(RoleInfo role)
    {
        FlyingSwordStateInfo state = role.Game.FlyingSword;
        Protocol.s2cHiddenWeaponInfo response = new()
        {
            IsExpUnlocked = state.Unlocked ? 1 : 0, SelfBallExp = state.SelfBallExperience,
            Lv = state.Level, Exp = state.Experience, SelfBallGetExp = state.SelfClaimedExperience,
            // 原生overExp为int32，展示限幅不截断实际保存及可领取的长整型经验。
            GuildBallGetExp = state.GuildClaimedExperience,
            OverExp = (int)Math.Min(int.MaxValue, state.OverflowExperience), FixQg = 1
        };
        response.AwardedLvs.Add(state.AwardedLevels.Order());
        return response;
    }

    /// <summary>发送行会共享球当前经验；81/2的exp为int32，超出部分仍在行会行里保留。</summary>
    /// <param name="session">接收会话。</param><param name="role">已保存角色。</param>
    /// <returns>81/2发送任务。</returns>
    private Task SendFlyingSwordGuildBallAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, 81, 2, new Protocol.s2cHiddenWeaponGuildExp
        {
            Exp = checked((int)Math.Min(int.MaxValue,
                FlyingSwordHelper.GuildBall(role, config, guildStore.ByRole(role.ActorId))))
        }.ToByteArray());

    /// <summary>恢复主状态，不在发送期间修改角色事实。</summary>
    /// <param name="session">接收会话。</param><param name="role">已保存角色。</param>
    /// <returns>81/1发送任务。</returns>
    private Task SendFlyingSwordCoreAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, 81, 1, FlyingSwordCore(role).ToByteArray());

    /// <summary>登录恢复主状态、真实零行会球、持续时间、礼包与奇遇。</summary>
    /// <param name="session">接收会话。</param><param name="role">已保存角色。</param>
    /// <returns>全量初始化发送任务。</returns>
    private async Task SendFlyingSwordStateAsync(ClientSession session, RoleInfo role)
    {
        await SendFlyingSwordCoreAsync(session, role);
        await SendFlyingSwordGuildBallAsync(session, role);
        // 仅当秒杀（剑荡）状态仍在有效期内才恢复81/8，过期状态下发会让客户端误播全屏秒杀特效。
        if (role.Game.FlyingSword.SwordDanceEndAt > DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            await SendAsync(session, 81, 8, new Protocol.s2cHiddenWeaponDance
            { EndTime = checked((int)role.Game.FlyingSword.SwordDanceEndAt) }.ToByteArray());
        await SendFlyingSwordGiftsAsync(session, role, -1);
        await SendFlyingSwordAdventureAsync(session, role);
    }

    /// <summary>恢复礼包对象，购买弹窗由新增购买事实的差分单独发送。</summary>
    /// <param name="session">接收会话。</param><param name="role">已保存角色。</param>
    /// <param name="id">负一全量或准确礼包。</param><returns>原生81/11发送任务。</returns>
    private async Task SendFlyingSwordGiftsAsync(ClientSession session, RoleInfo role, int id)
    {
        if (id != -1 && id is not (>= 1 and <= 3))
            throw new GameplayException("飞剑神技礼包编号无效。");
        foreach (int index in id == -1 ? new[] { 1, 2, 3 } : new[] { id })
        {
            int bought = FlyingSwordCommerceHelper.GiftBought(role, index) ? 1 : 0;
            Protocol.s2cHiddenWeaponGiftProgress response = new() { Id = index, BuyCount = bought };
            response.Task.Add(FlyingSwordCommerceHelper.GiftProgress(role, config, index));
            await SendAsync(session, 81, 11, response.ToByteArray());
        }
    }

    /// <summary>编码槽位状态，iGet表示已领取解锁资格。</summary>
    /// <param name="slot">已保存槽位。</param><returns>原生嵌套结构。</returns>
    private static Protocol.hiddenWpPosProto FlyingSwordSlot(FlyingSwordAdventureSlotInfo slot)
    {
        Protocol.hiddenWpPosProto response = new()
        { Id = slot.Id, LibId = slot.LibId, Count = slot.DrawCount, IGet = slot.Unlocked };
        response.TData.Add(slot.TaskProgress);
        return response;
    }

    /// <summary>恢复全部槽位、候选和保底次数，不在重连时刷新随机结果。</summary>
    /// <param name="session">当前会话。</param><param name="role">已保存角色。</param>
    /// <returns>全量奇遇发送任务。</returns>
    private async Task SendFlyingSwordAdventureAsync(ClientSession session, RoleInfo role)
    {
        Protocol.s2cHiddenWeaponAdventureInfo response = new();
        response.DList.Add(role.Game.FlyingSword.Adventure.Slots.OrderBy(pair => pair.Key)
            .Select(pair => FlyingSwordSlot(pair.Value)));
        await SendAsync(session, 81, 12, response.ToByteArray());
        foreach (var slot in role.Game.FlyingSword.Adventure.Slots.Values.OrderBy(slot => slot.Id))
            await SendFlyingSwordCandidatesAsync(session, role, slot.Id, 1);
        await SendAsync(session, 81, 19, new Protocol.s2sHidWPRandCount
        { BigCnt = role.Game.FlyingSword.Adventure.PaidRefreshCount }.ToByteArray());
    }

    /// <summary>编码已经确定的三选一列表，op1恢复不会重新打开选择窗口。</summary>
    /// <param name="session">当前会话。</param><param name="role">已保存角色。</param>
    /// <param name="id">槽位编号。</param><param name="operation">原生查询或刷新。</param>
    /// <returns>81/15发送任务。</returns>
    private Task SendFlyingSwordCandidatesAsync(ClientSession session, RoleInfo role, int id, int operation)
    {
        Protocol.s2cHiddenWeaponAdventureDraw response = new() { Id = id, Op = operation };
        response.TList.Add(RequireFlyingSwordSlot(role, id).Candidates.Select(candidate =>
            new Protocol.hiddenWpCandidateProto { Key = candidate.LibId, Value = candidate.Locked ? 1 : 0 }));
        return SendAsync(session, 81, 15, response.ToByteArray());
    }

    /// <summary>在角色保存确认后发送变化；所有随机事实均来自after。</summary>
    /// <param name="session">接收会话。</param><param name="before">上次发布快照。</param>
    /// <param name="after">已经保存的快照。</param><returns>飞剑差分同步任务。</returns>
    private async Task SendFlyingSwordChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        if (!FlyingSwordCore(before).Equals(FlyingSwordCore(after)))
            await SendFlyingSwordCoreAsync(session, after);
        // 行会共享球由全体成员累计，数值变化随时推送，客户端条不需要等重登。
        if (FlyingSwordHelper.GuildBall(before, config, guildStore.ByRole(before.ActorId)) !=
            FlyingSwordHelper.GuildBall(after, config, guildStore.ByRole(after.ActorId)))
            await SendFlyingSwordGuildBallAsync(session, after);
        if (before.Game.FlyingSword.SwordDanceEndAt != after.Game.FlyingSword.SwordDanceEndAt)
            await SendAsync(session, 81, 8, new Protocol.s2cHiddenWeaponDance
            { EndTime = checked((int)after.Game.FlyingSword.SwordDanceEndAt) }.ToByteArray());
        foreach (var slot in after.Game.FlyingSword.Adventure.Slots.Values)
            if (!before.Game.FlyingSword.Adventure.Slots.TryGetValue(slot.Id, out var prior) ||
                !FlyingSwordSlot(prior).Equals(FlyingSwordSlot(slot)))
                await SendAsync(session, 81, 13, new Protocol.s2cHiddenWeaponAdventureChanged
                { Data = FlyingSwordSlot(slot) }.ToByteArray());
        if (before.Game.FlyingSword.Adventure.PaidRefreshCount != after.Game.FlyingSword.Adventure.PaidRefreshCount)
            await SendAsync(session, 81, 19, new Protocol.s2sHidWPRandCount
            { BigCnt = after.Game.FlyingSword.Adventure.PaidRefreshCount }.ToByteArray());
        if (before.Game.FlyingSword.Level != after.Game.FlyingSword.Level ||
            Enumerable.Range(1, 3).Any(id => FlyingSwordCommerceHelper.GiftBought(before, id) !=
                FlyingSwordCommerceHelper.GiftBought(after, id)))
            await SendFlyingSwordGiftsAsync(session, after, -1);
        // 购买提示仅在新增购买事实时发送，登录与段位升级不反复弹出已买礼包。
        foreach (int id in Enumerable.Range(1, 3).Where(id =>
                     !FlyingSwordCommerceHelper.GiftBought(before, id) && FlyingSwordCommerceHelper.GiftBought(after, id)))
            await SendAsync(session, 81, 10, new Protocol.s2cHiddenWeaponGiftBought
            { Id = id, BuyCount = 1 }.ToByteArray());
    }

    /// <summary>借用已有角色秒时钟每五分钟推进修炼及跨日奖励，无待办时不写库。</summary>
    /// <param name="session">已经持账号门且未冻结的准确会话。</param>
    /// <returns>必要候选保存和同步任务。</returns>
    private async Task AdvanceFlyingSwordTimerAsync(ClientSession session)
    {
        // 到期判断只读权威引用，不复制整份角色。
        RoleInfo role = roles.Peek(session);
        int day = ItemUseCountHelper.CurrentDay();
        if (role.Game.FlyingSword.Day == day &&
            !FlyingSwordAdventureHelper.NeedsAdvance(role, config) &&
            (!FlyingSwordHelper.Active(role, 408) ||
                role.Game.Mail.DeliveryKeys.Contains($"flying-sword:qiyu:{day}")))
            return;
        // Commit先推进旧游标，再处理本日自动领取和邮件；失败保留旧游标供重试。
        await CommitGameplayAsync(session, _ => { });
    }
}
