namespace WebGame.Server;

/// <summary>恢复原生 MineCC 的灵符矿洞协议：C49/1 升级、C49/2 出售、S49/1 状态。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>矿洞请求均为 sendBaseProto 的空正文；状态在登录、升级、出售及在线周期推送。</summary>
    private void RegisterMineHandlers()
    {
        RegisterEmpty(49, 1, UpgradeMineAsync);
        RegisterEmpty(49, 2, SellMineAsync);
    }

    private static long MineNow() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>登录时把累计起点固定为当前时刻并落库，之后跨重登与离线均可推导收入。</summary>
    private async Task<RoleInfo> EnsureMineStartedAsync(ClientSession session)
    {
        long now = MineNow();
        RoleInfo current = roles.Get(session);
        if (MineHelper.HasValidStart(current, now))
            return current;
        return await CommitGameplayAsync(session, role => MineHelper.EnsureStarted(role, now),
            notify: false);
    }

    /// <summary>C49/1：完成当前等级任务后升级矿工，同事务兑现已累计灵符。</summary>
    private async Task UpgradeMineAsync(ClientSession session)
    {
        long now = MineNow();
        long income = 0;
        await CommitGameplayAsync(session, role => income = MineHelper.Upgrade(role, config, now));
        RoleInfo role = roles.Get(session);
        await SendMineStateAsync(session, role, now);
        if (income > 0)
            await SendMineBarrageAsync(session, role, income);
    }

    /// <summary>C49/2：出售累计灵符，按客户端 postSellResult/postBarrage 顺序回应。</summary>
    private async Task SellMineAsync(ClientSession session)
    {
        long now = MineNow();
        long income = 0;
        await CommitGameplayAsync(session, role => income = MineHelper.Sell(role, config, now));
        RoleInfo role = roles.Get(session);
        await SendAsync(session, 49, 3, Integers(1));
        if (income > 0)
            await SendMineBarrageAsync(session, role, income);
        await SendMineStateAsync(session, role, now);
    }

    /// <summary>按 MineCC.postInfo 的布局发送 S49/1：4个状态int、收入列表、任务列表。</summary>
    private Task SendMineStateAsync(ClientSession session, RoleInfo role, long? now = null)
    {
        MineHelper.MineState state = MineHelper.State(role, config, now ?? MineNow());
        using GameByteWriter writer = new();
        writer.Int(state.Level);
        writer.Int(state.HarvestLevel);
        writer.Int(state.MaxSeconds);
        writer.Int(state.EndTime);
        // 收入以灵符（货币33）汇总；矿石逐次掉落属于未证实的原服事实，不伪造条目。
        if (state.Income > 0)
        {
            writer.Int(1);
            writer.Int(33);
            writer.Int(checked((int)Math.Min(state.Income, int.MaxValue)));
        }
        else writer.Int(0);
        writer.Int(state.Tasks.Length);
        foreach (MineHelper.MineTask task in state.Tasks)
        {
            writer.Int(task.Id);
            writer.Double(task.Value);
            writer.Int(task.State);
        }
        return SendAsync(session, 49, 1, writer.ToArray());
    }

    /// <summary>按 MineBarrageData 的 string + 奖励列表布局发送出售飘字。</summary>
    private Task SendMineBarrageAsync(ClientSession session, RoleInfo role, long income)
    {
        using GameByteWriter writer = new();
        writer.String(role.Name);
        writer.Int(1);
        writer.Int(33);
        writer.Int(checked((int)Math.Min(income, int.MaxValue)));
        return SendAsync(session, 49, 2, writer.ToArray());
    }
}
