using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>红包窗口内关联活动的真实独立协议入口与保存后同步。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>注册战力抽奖、每日助力、下一轮三个原生请求，不重复注册通用25/2和25/7。</summary>
    private void RegisterRedPacketActivityHandlers()
    {
        RegisterBinary(25, 142, DrawRedPacketPowerAsync);
        RegisterBinary(25, 143, ClaimRedPacketPowerDailyAsync);
        RegisterBinary(25, 144, NextRedPacketPowerTurnAsync);
    }

    /// <summary>按type5八字节和type73/889六字节分别处理真实领奖正文。</summary>
    /// <param name="session">持账号门的当前会话。</param><param name="body">通用C25/2正文。</param>
    /// <returns>角色保存及原生状态恢复完成。</returns>
    private async Task HandleRedPacketActivityRewardAsync(ClientSession session, byte[] body)
    {
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (!RedPacketActivityHelper.IsSupported(id) || body.Length != (id is 1906 or 1908 ? 8 : 6))
            throw new InvalidDataException("红包关联活动领奖正文长度无效。");
        short index = BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(4));
        RoleInfo after = await CommitGameplayAsync(session, role =>
        {
            if (id is 1906 or 1908)
                RedPacketActivityHelper.ClaimLogin(role, config, id, index,
                    BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(6)));
            else if (id == 1907)
                RedPacketPowerDrawHelper.Claim(role, config, index);
            else
                RedPacketActivityHelper.ClaimTarget(role, config, id, index);
        });
        using GameByteWriter writer = new();
        writer.Byte(1);
        writer.Int(id);
        if (id is 1906 or 1908)
        {
            writer.Short(index);
            RedPacketActivityHelper.WriteLoginState(after.Game.RedPacketActivities, id, writer);
        }
        else if (id == 1907)
            _ = RedPacketActivityHelper.WriteState(after, config, id, writer);
        // type889没有update重载，必须另发S25/7全量，不能把三int任务体误塞进基类空update。
        await SendAsync(session, 25, 2, writer.ToArray());
        await SendActivityAsync(session, after, id);
    }

    /// <summary>保存抽中待领奖后发送三int动画结果，重复抽取只恢复同一结果。</summary>
    /// <param name="session">当前会话。</param><param name="body">活动1907的单int。</param>
    /// <returns>保存及S25/142完成。</returns>
    private async Task DrawRedPacketPowerAsync(ClientSession session, byte[] body)
    {
        RequireRedPacketPowerBody(body);
        int index = 0;
        RoleInfo after = await CommitGameplayAsync(session, role => index = RedPacketPowerDrawHelper.Draw(role, config));
        await SendAsync(session, 25, 142, Integers(1907, after.Game.RedPacketActivities.DrawTurn, index));
    }

    /// <summary>领取一次当前业务日每日助力并恢复原生抽奖状态。</summary>
    /// <param name="session">当前会话。</param><param name="body">活动1907的单int。</param>
    /// <returns>保存及S25/7完成。</returns>
    private async Task ClaimRedPacketPowerDailyAsync(ClientSession session, byte[] body)
    {
        RequireRedPacketPowerBody(body);
        RoleInfo role = await CommitGameplayAsync(session, candidate => RedPacketPowerDrawHelper.ClaimDaily(candidate, config));
        await SendActivityAsync(session, role, 1907);
    }

    /// <summary>按全部槽实际领取事实切换下一轮，不凭客户端完成状态重置奖池。</summary>
    /// <param name="session">当前会话。</param><param name="body">活动1907的单int。</param>
    /// <returns>保存及原生完整轮次同步。</returns>
    private async Task NextRedPacketPowerTurnAsync(ClientSession session, byte[] body)
    {
        RequireRedPacketPowerBody(body);
        RoleInfo role = await CommitGameplayAsync(session, candidate => RedPacketPowerDrawHelper.NextTurn(candidate, config));
        await SendActivityAsync(session, role, 1907);
    }

    /// <summary>严格验证三个战力请求共用的真实活动编号和四字节正文。</summary>
    /// <param name="body">原生请求正文。</param>
    private static void RequireRedPacketPowerBody(byte[] body)
    {
        if (body.Length != 4 || BinaryPrimitives.ReadInt32LittleEndian(body) != 1907)
            throw new InvalidDataException("战力抽奖活动参数无效。");
    }

    /// <summary>登录活动全量之前同步独立登录次数；客户端25/5可预建未初始化的数据对象。</summary>
    /// <param name="session">目标会话。</param><param name="role">已保存角色。</param>
    /// <returns>两个S25/5发送完成。</returns>
    private async Task SendRedPacketActivityLoginDaysAsync(ClientSession session, RoleInfo role)
    {
        foreach (int id in new[] { 1906, 1908 })
            if (RedPacketActivityHelper.IsOpen(role, config, id))
                await SendAsync(session, 25, 5, Integers(id, Math.Max(1, role.Game.RedPacketActivities.LoginDays)));
    }

    /// <summary>比较实际编码正文及登录次数，在奖励提交后只推送变更的关联活动。</summary>
    /// <param name="session">当前角色会话。</param><param name="before">提交前快照。</param>
    /// <param name="after">已保存并发布的快照。</param><returns>必要活动通知。</returns>
    private async Task SendRedPacketActivityChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        if (before.Game.RedPacketActivities.LoginDays != after.Game.RedPacketActivities.LoginDays)
            await SendRedPacketActivityLoginDaysAsync(session, after);
        foreach (int id in RedPacketActivityHelper.Ids)
        {
            if (!RedPacketActivityHelper.IsOpen(after, config, id)) continue;
            using GameByteWriter previous = new(), current = new();
            _ = RedPacketActivityHelper.WriteState(before, config, id, previous);
            _ = RedPacketActivityHelper.WriteState(after, config, id, current);
            if (!previous.ToArray().SequenceEqual(current.ToArray()))
                await SendActivityAsync(session, after, id);
        }
    }

    /// <summary>所属真人玩家的一秒时钟只推进缓存，达到在线阈值或跨日时通知，不逐秒写库。</summary>
    /// <param name="session">持账号门的准确在线会话，机器人不得调用。</param>
    /// <returns>缓存推进和必要状态同步完成。</returns>
    private async Task AdvanceRedPacketActivityOnlineAsync(ClientSession session)
    {
        if (session.IsOfflineRobot) return;
        // 跨日会重置每日进度并改变登录天数，需要前后快照做差分；这是每天一次的低频路径。
        RoleInfo current = roles.Peek(session);
        if (current.Game.RedPacketActivities.Day != ItemUseCountHelper.CurrentDay())
        {
            RoleInfo beforeDay = roles.Get(session);
            RoleInfo afterDay = roles.Update(session, role => RedPacketActivityHelper.AdvanceOnline(role, config));
            await SendRedPacketActivityChangesAsync(session, beforeDay, afterDay);
            return;
        }
        int oldSeconds = current.Game.RedPacketActivities.OnlineSeconds;
        // 同日在线秒只是运行时字段，原地推进避免每秒克隆整份角色。
        RoleInfo after = roles.MutateRuntime(session, role => RedPacketActivityHelper.AdvanceOnline(role, config));
        int afterSeconds = after.Game.RedPacketActivities.OnlineSeconds;
        // 只有跨过在线奖励阈值时才下发一条活动状态。
        bool crossed = RedPacketActivityHelper.Rows(config, "ActivityType5Config", 1908)
            .Where(row => row.TryGetProperty("onlineTime", out _)).Any(row =>
            {
                int threshold = row.GetProperty("onlineTime").GetInt32();
                return oldSeconds < threshold && afterSeconds >= threshold;
            });
        if (crossed)
            await SendActivityAsync(session, after, 1908);
    }
}
