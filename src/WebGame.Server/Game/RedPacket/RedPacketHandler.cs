using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>固定DrawRedPacketCC的查询、开启、累计奖励及保存后差分通知。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>按真实自定义正文注册红包请求，不将原生二进制误作Protobuf。</summary>
    private void RegisterRedPacketHandlers()
    {
        RegisterBinary(80, 120, OpenRedPacketsAsync);
        RegisterBinary(80, 121, ClaimRedPacketRewardAsync);
        RegisterEmpty(80, 122, QueryRedPacketsAsync);
    }

    /// <summary>跨日时先保存自然日事实，再发送固定八int的权威状态。</summary>
    /// <param name="session">准确在线会话。</param><returns>必要保存和S80/122发送完成。</returns>
    private async Task QueryRedPacketsAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        if (role.Game.RedPackets.DayKey != BladeHelper.Today())
            role = await CommitGameplayAsync(session, candidate => RedPacketHelper.Refresh(candidate, config));
        await SendRedPacketStateAsync(session, role);
    }

    /// <summary>验证两个int开启参数，在角色候选中完成随机发物并由统一差分推送开奖结果。</summary>
    /// <param name="session">持账号门的准确会话。</param><param name="body">数量、模式两个小端int。</param>
    /// <returns>奖励保存与原生S80/120、S80/122通知完成。</returns>
    private async Task OpenRedPacketsAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("红包开启请求正文长度无效。");
        int count = BinaryPrimitives.ReadInt32LittleEndian(body);
        int mode = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        long previous = roles.Get(session).Game.RedPackets.LastOpenSequence;
        RoleInfo role = await CommitGameplayAsync(session, candidate => RedPacketHelper.Open(candidate, config, count, mode));
        // 自动请求可能落后于服务端已保存的自动开奖；此时只校正状态，不重放历史奖励。
        if (role.Game.RedPackets.LastOpenSequence == previous)
            await SendRedPacketStateAsync(session, role);
    }

    /// <summary>领取准确当前组条目，固定客户端没有独立S80/121，统一恢复S80/122。</summary>
    /// <param name="session">当前角色会话。</param><param name="body">一个小端奖励条目int。</param>
    /// <returns>奖励保存及累计领取状态恢复完成。</returns>
    private async Task ClaimRedPacketRewardAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("红包累计奖励请求正文长度无效。");
        int index = BinaryPrimitives.ReadInt32LittleEndian(body);
        RoleInfo role = await CommitGameplayAsync(session, candidate => RedPacketHelper.Claim(candidate, config, index));
        await SendRedPacketStateAsync(session, role);
    }

    /// <summary>发送待开、今日数、当前组总数、奖励组、两份位图、终身损失与自动开启八个int。</summary>
    /// <param name="session">接收会话。</param><param name="role">已提交角色事实；日期投影不修改缓存。</param>
    /// <returns>S80/122发送任务。</returns>
    private Task SendRedPacketStateAsync(ClientSession session, RoleInfo role)
    {
        // 登录或零点同步可以读取日投影；此处只清日事实，不能随机发奖。
        RoleInfo projection = role.Clone();
        RedPacketHelper.Refresh(projection, config);
        RedPacketStateInfo state = projection.Game.RedPackets;
        return SendAsync(session, 80, 122, Integers(state.Pending, state.DailyOpened, state.TotalOpened,
            state.RewardGroup, state.FirstFlags, state.SecondFlags, state.LostCount, state.AutoOpened));
    }

    /// <summary>保存成功后先发送本次开奖结果，再发送新状态；登录不使用历史回执回放奖励。</summary>
    /// <param name="session">准确在线会话。</param><param name="before">提交前快照。</param>
    /// <param name="after">保存及发布完成的角色快照。</param><returns>必要开奖动画和状态通知完成。</returns>
    private async Task SendRedPacketChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        RedPacketStateInfo previous = before.Game.RedPackets;
        RedPacketStateInfo state = after.Game.RedPackets;
        if (state.LastOpenSequence > previous.LastOpenSequence)
        {
            RewardInfo[] rewards = state.RecentOpens.Where(receipt => receipt.Sequence > previous.LastOpenSequence)
                .SelectMany(receipt => receipt.Rewards).ToArray();
            using GameByteWriter writer = new();
            writer.Int(rewards.Length);
            foreach (RewardInfo reward in rewards)
            {
                writer.Int(reward.Type);
                writer.Int(reward.Id);
                writer.Int(checked((int)reward.Count));
            }
            await SendAsync(session, 80, 120, writer.ToArray());
        }
        if (previous.DayKey != state.DayKey || previous.Pending != state.Pending ||
            previous.DailyOpened != state.DailyOpened || previous.TotalOpened != state.TotalOpened ||
            previous.RewardGroup != state.RewardGroup || previous.FirstFlags != state.FirstFlags ||
            previous.SecondFlags != state.SecondFlags || previous.LostCount != state.LostCount ||
            previous.AutoOpened != state.AutoOpened)
            await SendRedPacketStateAsync(session, after);
    }
}
