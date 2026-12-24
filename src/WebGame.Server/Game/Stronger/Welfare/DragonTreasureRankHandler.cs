namespace WebGame.Server;

/// <summary>龙宫每日排行独立查询及已结束日自动补发，复用角色行保存与全服排行读取。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>在账号门之后串行探宝提交与跨日结算，防止零点在途保存漏榜。</summary>
    private readonly SemaphoreSlim dragonTreasureRankGate = new(1, 1);

    /// <summary>显式注册固定客户端ActivityType4CC使用的两int查询。</summary>
    private void RegisterDragonTreasureRankHandlers() =>
        RegisterBinary(25, 3, QueryDragonTreasureRankAsync);

    /// <summary>只处理已确认的龙宫排行活动，不接受该UI不存在的上期请求。</summary>
    /// <param name="session">持账号门的当前会话。</param><param name="body">活动编号与默认零页。</param>
    /// <returns>本服完整成绩计算后的固定S25/3回包。</returns>
    private async Task QueryDragonTreasureRankAsync(ClientSession session, byte[] body)
    {
        int[] values = StrongerInts(body, 2);
        if (values[0] == 11)
        {
            // 土豪排行（type4）复用25/3：本地无其他玩家时返回空的大标排行。
            RoleInfo bannerRole = roles.Get(session);
            if (!ActivityHelper.IsOpen(bannerRole, config, 11))
                throw new GameplayException("该活动尚未开放。");
            using GameByteWriter bannerWriter = new();
            bannerWriter.Int(0); // isDaBiao
            bannerWriter.Int(0); // indexCurrDabiao
            bannerWriter.Int(0); // myRankVal
            bannerWriter.Int(1013); // rankType
            bannerWriter.Int(0); // rows
            await SendAsync(session, 25, 3, bannerWriter.ToArray());
            return;
        }
        if (values[0] is not (48 or 1313) || values[1] != 0)
            throw new GameplayException("龙宫排行活动或查询页无效。");
        RoleInfo role = roles.Get(session);
        StrongerActivityHelper.RequireOpen(role, config, values[0]);
        int day = ItemUseCountHelper.CurrentDay();
        RoleInfo[] participants = await ReadRankingRolesAsync();
        var rows = DragonTreasureRankHelper.BuildRank(participants, config, values[0], day);
        using GameByteWriter writer = new();
        DragonTreasureRankHelper.WriteResponse(writer, rows, role, values[0], day);
        await SendAsync(session, 25, 3, writer.ToArray());
    }

    /// <summary>登录、跨日及背包释放后补发个人所有历史日奖励，当前日榜单不提前结算。</summary>
    /// <param name="session">已绑定角色且持账号门的准确会话。</param>
    /// <returns>奖励和已结算领取位同次保存；背包不足时保留该日事实供下次重试。</returns>
    private async Task SettleDragonTreasureRanksAsync(ClientSession session)
    {
        await dragonTreasureRankGate.WaitAsync(session.InputStop.Token);
        try
        {
            RoleInfo self = roles.Get(session);
            var pending = new[] { 48, 1313 }.SelectMany(id =>
                DragonTreasureRankHelper.PendingDays(self, id).Select(day => (Id: id, Day: day))).ToArray();
            if (pending.Length == 0) return;
            // 查询角色表在状态锁外完成；历史成绩按实际日固定，不受本日新抽取影响。
            RoleInfo[] participants = await ReadRankingRolesAsync();
            foreach ((int id, int day) in pending)
            {
                var rows = DragonTreasureRankHelper.BuildRank(participants, config, id, day);
                try
                {
                    await CommitGameplayAsync(session, role =>
                        DragonTreasureRankHelper.Settle(role, config, id, day, rows));
                }
                catch (GameplayException ex) when (ex.Message == "背包空间不足。")
                {
                    // 奖励未提交时不写领取位，离线和跨日也继续保留该日层数与资格。
                    return;
                }
            }
        }
        finally { dragonTreasureRankGate.Release(); }
    }
}
