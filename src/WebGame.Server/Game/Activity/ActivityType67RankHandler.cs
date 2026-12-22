using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>充值排行(type67)的榜单单查询与期次结束后的个人奖励补发。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>串行化榜单查询与跨期结算，避免零点在途保存漏发。</summary>
    private readonly SemaphoreSlim activityType67RankGate = new(1, 1);

    /// <summary>注册客户端 ActivityType67CC 使用的单int查询。</summary>
    private void RegisterActivityType67RankHandlers() =>
        RegisterBinary(25, 129, QueryActivityType67RankAsync);

    /// <summary>下发当前期次的充值排行，包含全服（含离线）角色。</summary>
    /// <param name="session">持账号门的当前会话。</param><param name="body">四字节活动号。</param>
    /// <returns>固定S25/129回包发送完成。</returns>
    private async Task QueryActivityType67RankAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("充值排行请求参数长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        RoleInfo role = roles.Get(session);
        if (!ActivityType67Helper.IsOpen(role, config, id))
            throw new GameplayException("该期充值排行尚未开放或已经结束。");
        RoleInfo[] participants = await ReadRankingRolesAsync();
        var rows = ActivityType67Helper.BuildRank(participants, config, id);
        using GameByteWriter writer = new();
        ActivityType67Helper.WriteResponse(writer, rows, role, id);
        await SendAsync(session, 25, 129, writer.ToArray());
    }

    /// <summary>登录与跨日补发本角色所有已结束期次的排行奖励，本期不提前结算。</summary>
    /// <param name="session">已绑定角色且持账号门的准确会话。</param>
    /// <returns>邮件与结算位同次保存。</returns>
    private async Task SettleActivityType67RanksAsync(ClientSession session)
    {
        await activityType67RankGate.WaitAsync(session.InputStop.Token);
        try
        {
            RoleInfo self = roles.Get(session);
            int[] pending = ActivityType67Helper.PendingIds(self, config);
            if (pending.Length == 0)
                return;
            // 榜单读取在状态锁外完成；期次已结束，额度不再变化，名次稳定。
            RoleInfo[] participants = await ReadRankingRolesAsync();
            foreach (int id in pending)
            {
                var rows = ActivityType67Helper.BuildRank(participants, config, id);
                await CommitGameplayAsync(session, role =>
                    ActivityType67Helper.Settle(role, config, id, rows));
            }
        }
        finally { activityType67RankGate.Release(); }
    }
}
