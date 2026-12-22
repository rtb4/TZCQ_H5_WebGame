using System.Text.Json;

namespace WebGame.Server;

/// <summary>每日福利活动独立入口，查询及领取继续复用活动模块的通用封包。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>按真实C25/126打开指定龙宫格子。</summary>
    /// <param name="session">当前会话。</param><param name="body">活动编号、格子编号。</param><returns>保存及活动状态同步。</returns>
    private async Task DrawDragonTreasureAsync(ClientSession session, byte[] body)
    {
        int[] values = StrongerInts(body, 2);
        // 统一榜单门跨越存档发布，零点结算不能漏掉已经开始的旧日抽取。
        await dragonTreasureRankGate.WaitAsync(session.InputStop.Token);
        bool compassExpired = false;
        try
        {
            await CommitGameplayAsync(session, role => compassExpired =
                StrongerActivityHelper.DrawDragon(role, config, values[0], values[1]));
        }
        finally { dragonTreasureRankGate.Release(); }
        // 零点清理跨日会把龙鳞罗盘从存档删掉，但原生增量同步只跟随本次抽取；
        // 不补一次整袋差分，客户端会继续显示昨天的罗盘数量并误报“道具数量不足”。
        if (compassExpired)
            foreach (int bag in new[] { 1, 2, 8 })
                await SendBagAsync(session, roles.Get(session), bag);
    }

    /// <summary>配置没有手动免费换轮，十二次抽完仅允许等待每日零点刷新。</summary>
    /// <param name="session">当前会话。</param><param name="body">活动编号。</param><returns>当前真实轮状态。</returns>
    private Task ResetGoldenPigRoundAsync(ClientSession session, byte[] body)
    {
        int id = StrongerInts(body, 1)[0];
        if (id is not (42 or 43)) throw new GameplayException("金猪活动编号无效。");
        StrongerActivityHelper.RequireOpen(roles.Get(session), config, id);
        return SendActivityAsync(session, roles.Get(session), id);
    }

    /// <summary>通用25/2在确定54布局后调用，回包正文为完整轮、次数和位置列表。</summary>
    /// <param name="session">当前会话。</param><param name="id">真实活动编号。</param><param name="box">位置。</param>
    /// <returns>保存及原生领奖通知。</returns>
    private async Task DrawGoldenPigAsync(ClientSession session, int id, int box)
    {
        RoleInfo after = await CommitGameplayAsync(session, role => StrongerActivityHelper.DrawPig(role, config, id, box));
        using GameByteWriter writer = new();
        writer.Byte(1); writer.Int(id);
        _ = StrongerActivityHelper.WriteState(after, config, id, writer);
        await SendAsync(session, 25, 2, writer.ToArray());
    }

    /// <summary>龙宫层数目标的领取与25/2类型7回执。</summary>
    /// <param name="session">当前会话。</param><param name="id">目标活动。</param><param name="index">配置索引。</param>
    /// <returns>保存及面板同步。</returns>
    private async Task ClaimDragonTreasureTargetAsync(ClientSession session, int id, short index)
    {
        await CommitGameplayAsync(session, role => StrongerActivityHelper.ClaimDragonTarget(role, config, id, index));
        using GameByteWriter writer = new();
        writer.Byte(1); writer.Int(id); writer.Short(index);
        await SendAsync(session, 25, 2, writer.ToArray());
    }

    /// <summary>按真实type43的short索引及short数量兑换龙宫积分商品。</summary>
    /// <param name="session">当前会话。</param><param name="index">商品索引。</param><param name="count">购买数量。</param>
    /// <returns>保存和剩余限购回执。</returns>
    private async Task ExchangeDragonTreasureAsync(ClientSession session, short index, short count)
    {
        int remaining = 0;
        await CommitGameplayAsync(session, role =>
        {
            StrongerActivityHelper.RequireOpen(role, config, 50);
            StrongerActivityHelper.NormalizeDay(role);
            if (count is < 1 or > 9999 || !config.Entry("ActivityType43Config", 50)
                .TryGetProperty(index.ToString(), out JsonElement rule)) throw new GameplayException("龙宫兑换商品无效。");
            if (rule.TryGetProperty("showC", out JsonElement conditions) &&
                !GameplayConditionHelper.Satisfied(role, config, conditions)) throw new GameplayException("龙宫商品条件尚未满足。");
            int period = rule.GetProperty("limit").GetProperty("type").GetInt32();
            string key = period == 1 ? "stronger:dragon-shop:" + index : StrongerActivityHelper.Prefix + "shop:" + index;
            int used = role.Game.Counters.GetValueOrDefault(key);
            int maximum = rule.GetProperty("limit").GetProperty("count").GetInt32();
            if (used > maximum - count) throw new GameplayException("龙宫商品限购次数不足。");
            RewardHelper.Consume(role, config, RewardHelper.Read(rule.GetProperty("costInfo")).Select(p => p with { Count = checked(p.Count * count) }));
            RewardHelper.Apply(role, config, RewardHelper.Read(rule.GetProperty("goods")).Select(p => p with { Count = checked(p.Count * count) }));
            role.Game.Counters[key] = checked(used + count);
            remaining = maximum - used - count;
        });
        using GameByteWriter writer = new();
        writer.Byte(1); writer.Int(50); writer.Short(index); writer.Int(remaining);
        await SendAsync(session, 25, 2, writer.ToArray());
    }

    /// <summary>按金猪和龙宫事实差分刷新活动，避免重复发送未变化的完整状态。</summary>
    /// <param name="session">当前角色会话。</param><param name="before">提交前角色快照。</param>
    /// <param name="after">已保存角色快照。</param><returns>必要的活动状态更新。</returns>
    private async Task SendStrongerActivityChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        string[] changed = before.Game.Counters.Keys.Concat(after.Game.Counters.Keys).Distinct(StringComparer.Ordinal)
            .Where(key => before.Game.Counters.GetValueOrDefault(key) != after.Game.Counters.GetValueOrDefault(key))
            .ToArray();
        HashSet<int> ids = [];
        foreach (int id in new[] { 42, 43, 46, 47, 1311, 1312 })
            if (changed.Any(key => key.StartsWith(StrongerActivityHelper.Prefix + id + ":", StringComparison.Ordinal)))
                ids.Add(id);
        if (changed.Any(key => key.StartsWith("stronger:dragon-shop:", StringComparison.Ordinal) ||
                              key.StartsWith(StrongerActivityHelper.Prefix + "shop:", StringComparison.Ordinal)))
            ids.Add(50);
        // 抽取同时影响龙宫层目标，目标进度由对应宝藏事实推导，不另存一份计数。
        if (ids.Contains(46)) ids.Add(47);
        if (ids.Contains(1311)) ids.Add(1312);
        foreach (int id in ids.Order())
            if (StrongerActivityHelper.IsOpen(after, config, id))
                await SendActivityAsync(session, after, id);
    }
}
