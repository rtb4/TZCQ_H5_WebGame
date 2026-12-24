using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>
/// 寻龙大典入口（客户端 KFDigTreasureCC，系统号 133）。
/// 原服整条链路是“宝图给坐标 → 走到坐标挖宝 → 进圣龙宝库 → 密钥开箱”，
/// 本地服此前 62/63/68 全部没有注册，宝图也没有产出，玩家只能看到登录时一条“尚未实现 133/83”。
/// 这里补齐：62 出坐标、63 进宝库并刷箱、64 按洞穴号进宝库、68 开箱扣密钥发奖，其余列表类一律如实回空。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>绑定寻龙大典的全部上行消息。</summary>
    private void RegisterCrossSeekDragonHandlers()
    {
        // 133/62 使用寻龙宝图：扣 1 张宝图并回 133/65 目标坐标。
        RegisterBinary(CrossSeekDragonHelper.SystemId, CrossSeekDragonHelper.OpenMapMsg, CrossSeekDragonOpenMapAsync);
        // 133/63 在坐标上挖宝：把人送进圣龙宝库并下发 133/69 刷箱。
        RegisterBinary(CrossSeekDragonHelper.SystemId, CrossSeekDragonHelper.DigMsg, CrossSeekDragonDigAsync);
        // 133/64 按洞穴号进入宝库：客户端点洞穴气泡时发，同样刷箱。
        RegisterBinary(CrossSeekDragonHelper.SystemId, CrossSeekDragonHelper.EnterCaveMsg, CrossSeekDragonEnterCaveAsync);
        // 133/68 点击宝箱：校验宝库归属、当天未开与密钥数量后发奖。
        RegisterBinary(CrossSeekDragonHelper.SystemId, CrossSeekDragonHelper.OpenBoxMsg, CrossSeekDragonOpenBoxAsync);
        // 133/73 退出圣龙宝库：客户端确认“退出后将无法再次进入”后发，回屠龙战场原寻龙点。
        RegisterBinary(CrossSeekDragonHelper.SystemId, CrossSeekDragonHelper.ExitCaveMsg,
            CrossSeekDragonExitCaveAsync);
        // 133/72 领取宝箱奖励：奖励已在开箱时发放，这里只做空应答。
        RegisterBinary(CrossSeekDragonHelper.SystemId, CrossSeekDragonHelper.BoxRewardMsg,
            (session, _) => Task.CompletedTask);
        // 133/81 关注状态：上行 1 个 int，下行固定 (attention,0)，不额外给引导。
        RegisterBinary(CrossSeekDragonHelper.SystemId, CrossSeekDragonHelper.AttentionMsg,
            CrossSeekDragonAttentionAsync);
        // 133/82 新手引导已读：无回包。
        RegisterBinary(CrossSeekDragonHelper.SystemId, CrossSeekDragonHelper.GuideMsg,
            (session, _) => Task.CompletedTask);
        // 133/83 拉全部洞穴：客户端登录与进图都会发，回 0 条即可，不再刷“尚未实现”。
        RegisterBinary(CrossSeekDragonHelper.SystemId, CrossSeekDragonHelper.AllCaveMsg,
            (session, _) => SendAsync(session, CrossSeekDragonHelper.SystemId,
                CrossSeekDragonHelper.AllCaveMsg, CrossPlayHelper.Ints(0)));
    }

    /// <summary>屠龙战场的专属入口：放行跨服与时间条件，并在当天首次进入时补发寻龙宝图。</summary>
    /// <param name="session">持账号门的当前会话。</param><param name="target">目标副本场景。</param>
    /// <param name="conditionIndex">客户端传入的条件组号。</param>
    /// <returns>是屠龙战场时为真，调用方不再走普通校验。</returns>
    private async Task<bool> TryEnterCrossSeekDragonAsync(ClientSession session, SceneInfo target, int conditionIndex)
    {
        _ = conditionIndex;
        if (!CrossSeekDragonHelper.IsBattleMap(target.InstanceId, target.SceneId)) return false;
        RoleInfo role = roles.Get(session);
        if (role.Hp <= 0) throw new GameplayException("角色死亡后请使用免费回城。");
        if (role.InstanceId != target.InstanceId || role.MapId != target.SceneId)
            await TransferSceneAsync(session, target, false, null);
        // 屠龙战场里点“刺探情报员”弹的是刺探面板，进图时再补一包状态，避免登录包被丢后一片空白。
        await SendCrossSpyInfoAsync(session);
        // 进图时补推跨服开服天数：寻龙大典/龙神系列(OpenSystemConfig 891~898)的开启条件是
        // crossMinOpenDay=15，客户端只拿 133/32 的值比对，缺包就锁成“跨服组所有服务器达到15天”。
        await SendAsync(session, 133, 32, CrossPlayHelper.Ints(Math.Max(1, config.ServerOpenDay)));
        await GrantSeekDragonMapAsync(session);
        return true;
    }

    /// <summary>
    /// 每天进屠龙战场时把寻龙宝图补到 3 张。
    /// 原服宝图来源有三条：寻龙特权礼包（付费）、次元挖矿（329/2）、刺探情报红色情报；
    /// 前两条本地不可用，只剩刺探情报每条 1 张，玩家一天用一次就见底，
    /// 材料获取面板会直接显示「寻龙宝图不足」。按用户确认的口径每日补足 3 张，
    /// 已经持有更多时不回收，只补差额，反复进出战场也不会重复发。
    /// </summary>
    /// <param name="session">当前会话。</param>
    /// <returns>补发完成的任务。</returns>
    private async Task GrantSeekDragonMapAsync(ClientSession session)
    {
        const int daily = 3;
        RoleInfo role = roles.Get(session);
        int day = ItemUseCountHelper.CurrentDay();
        int granted = CrossSeekDragonHelper.GrantedToday(role, day);
        int have = CrossSeekDragonHelper.CountItem(role, CrossSeekDragonHelper.MapItemId);
        // 两个上限同时生效：当天最多补 3 张，且补完手上的不超过 3 张，反复进出战场不会刷宝图。
        int missing = Math.Min(daily - granted, daily - have);
        if (missing <= 0)
            return;
        await CommitGameplayAsync(session, candidate =>
        {
            RewardHelper.Apply(candidate, config, [new RewardInfo(1, CrossSeekDragonHelper.MapItemId, missing)]);
            CrossSeekDragonHelper.MarkGifted(candidate, day, granted + missing);
        });
        UIMessage.SendLogger($"寻龙大典：{role.Name} 进入屠龙战场，补发 {missing} 张寻龙宝图(50001)，" +
            $"今日累计补发 {granted + missing} 张。");
    }

    /// <summary>使用寻龙宝图：扣 1 张宝图，回 133/65 让客户端画出目标点并寻路。</summary>
    /// <param name="session">当前会话。</param><param name="body">正文为宝图道具编号。</param>
    /// <returns>扣物与回推完成的任务。</returns>
    private async Task CrossSeekDragonOpenMapAsync(ClientSession session, byte[] body)
    {
        int itemId = body.Length >= 4
            ? BinaryPrimitives.ReadInt32LittleEndian(body) : CrossSeekDragonHelper.MapItemId;
        RoleInfo role = roles.Get(session);
        if (CrossSeekDragonHelper.CountItem(role, itemId) <= 0)
            throw new GameplayException("背包里没有寻龙宝图。");
        if (!config.IsOpenMap(CrossSeekDragonHelper.BattleInstance, CrossSeekDragonHelper.BattleScene))
            throw new GameplayException("屠龙战场尚未开放。");
        SceneInfo battle = config.GetMap(CrossSeekDragonHelper.BattleInstance, CrossSeekDragonHelper.BattleScene);
        (int X, int Y)? point = CrossSeekDragonHelper.RandomPoint(battle, config);
        if (point is null)
            throw new GameplayException("屠龙战场没有可用的寻龙坐标。");
        await CommitGameplayAsync(session, candidate =>
        {
            RewardHelper.Consume(candidate, config, [new RewardInfo(1, itemId, 1)]);
            CrossSeekDragonHelper.MarkPoint(candidate, point.Value.X, point.Value.Y);
            // 跨服战令「使用N次寻龙宝图」：真正扣掉一张宝图才算用过一次。
            string usedKey = $"seek:map:{ItemUseCountHelper.CurrentDay()}";
            candidate.Game.Counters[usedKey] = candidate.Game.Counters.GetValueOrDefault(usedKey) + 1;
            // 神龙启示录410「使用N次寻龙宝图」是永久任务，读持久累计而不是当日计数。
            candidate.Game.Counters["seek:total"] = candidate.Game.Counters.GetValueOrDefault("seek:total") + 1;
        });
        await SendAsync(session, CrossSeekDragonHelper.SystemId, CrossSeekDragonHelper.TipsMsg,
            CrossSeekDragonHelper.TipsBody(itemId, point.Value.X, point.Value.Y));
        UIMessage.SendLogger($"寻龙大典：{role.Name} 使用宝图 {itemId}，目标坐标 {point.Value.X},{point.Value.Y}。");
    }

    /// <summary>挖宝：把人送进圣龙宝库并下发 133/69，客户端按配置刷出该图全部宝箱。</summary>
    /// <param name="session">当前会话。</param><param name="body">正文为宝图道具编号。</param>
    /// <returns>传送、提交与刷箱完成的任务。</returns>
    private async Task CrossSeekDragonDigAsync(ClientSession session, byte[] body)
    {
        int itemId = body.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(body) : 0;
        int cave = CrossSeekDragonHelper.PickCave();
        await EnterCaveCoreAsync(session, cave, itemId == 0 ? "挖宝" : $"挖宝(宝图{itemId})");
    }

    /// <summary>按洞穴号进入宝库：客户端点洞穴气泡时发 64。</summary>
    /// <param name="session">当前会话。</param><param name="body">正文为洞穴（副本）编号。</param>
    /// <returns>传送与刷箱完成的任务。</returns>
    private async Task CrossSeekDragonEnterCaveAsync(ClientSession session, byte[] body)
    {
        int cave = body.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(body) : 0;
        if (!CrossSeekDragonHelper.IsCaveMap(cave))
            throw new GameplayException("该圣龙宝库尚未开放。");
        await EnterCaveCoreAsync(session, cave, $"洞穴{cave}");
    }

    /// <summary>进入指定宝库并把箱子刷出来；已经在图里时只重刷箱子。</summary>
    /// <param name="session">当前会话。</param><param name="cave">宝库副本编号。</param><param name="reason">日志原因。</param>
    /// <returns>传送、提交与刷箱完成的任务。</returns>
    private async Task EnterCaveCoreAsync(ClientSession session, int cave, string reason)
    {
        if (!config.IsOpenMap(cave, cave))
            throw new GameplayException("该圣龙宝库尚未开放。");
        RoleInfo role = roles.Get(session);
        if (role.Hp <= 0) throw new GameplayException("角色死亡后请使用免费回城。");
        SceneInfo map = config.GetMap(cave, cave);
        await CommitGameplayAsync(session, candidate =>
        {
            CrossSeekDragonHelper.SetCave(candidate, cave);
            // 每次进洞都给一套全新宝箱：清掉上次的开启标记，否则第二次进来看到的是开空的箱子。
            CrossSeekDragonHelper.ClearBoxes(candidate);
        });
        if (role.InstanceId != cave || role.MapId != cave)
            await TransferSceneAsync(session, map, false, MapEntryHelper.RandomEntry(map));
        await SendAsync(session, CrossSeekDragonHelper.SystemId, CrossSeekDragonHelper.BoxFlushMsg,
            CrossPlayHelper.Ints(cave));
        UIMessage.SendLogger($"寻龙大典：{role.Name} {reason} 进入圣龙宝库 {cave}，已下发 133/69 刷箱。");
    }

    /// <summary>开宝箱：核对宝库归属、当天是否已开、密钥数量，扣密钥后按配置发奖并回 133/68。</summary>
    /// <param name="session">当前会话。</param><param name="body">正文为宝箱 NPC 编号。</param>
    /// <returns>提交与回推完成的任务。</returns>
    private async Task CrossSeekDragonOpenBoxAsync(ClientSession session, byte[] body)
    {
        int npcId = body.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(body) : 0;
        RoleInfo role = roles.Get(session);
        if (!CrossSeekDragonHelper.IsCaveMap(role.InstanceId))
            throw new GameplayException("请在圣龙宝库中开启宝箱。");
        int index = CrossSeekDragonHelper.BoxIndex(config, npcId);
        if (index <= 0)
            throw new GameplayException("该宝箱不属于圣龙宝库。");
        int day = ItemUseCountHelper.CurrentDay();
        if (CrossSeekDragonHelper.OpenedDay(role, npcId) == day)
            throw new GameplayException("该宝箱今天已经开启过了。");
        // 面板上的消耗是“今天已开箱数+1”那一档（客户端 KFSlayDragonSeekBoxWin.updateView），
        // 不是这个箱子自己行号的价。之前按箱子行号扣，成本阶梯价一跳就是 90/120，
        // 客户端校验通过、服务端却报“道具数量不足”，表现出来就是最后几个箱子开不了。
        int costRow = CrossSeekDragonHelper.CostRowIndex(config, CrossSeekDragonHelper.OpenedCount(role, day));
        RewardInfo[] cost = CrossSeekDragonHelper.BoxRewards(config, costRow).Cost;
        RewardInfo[] reward = CrossSeekDragonHelper.BoxRewards(config, index).Reward;
        await CommitGameplayAsync(session, candidate =>
        {
            if (cost.Length > 0) RewardHelper.Consume(candidate, config, cost);
            if (reward.Length > 0) RewardHelper.Apply(candidate, config, reward);
            CrossSeekDragonHelper.MarkOpened(candidate, npcId, day);
        });
        await SendAsync(session, CrossSeekDragonHelper.SystemId, CrossSeekDragonHelper.OpenBoxMsg,
            CrossSeekDragonHelper.OpenBoxBody(npcId, index));
        UIMessage.SendLogger($"寻龙大典：{role.Name} 开启宝箱 {npcId}（奖励行 {index}），" +
            $"消耗档位 {costRow}：{string.Join("+", cost.Select(item => $"{item.Id}x{item.Count}"))}。");
    }

    /// <summary>
    /// 退出圣龙宝库（133/73）：客户端确认“退出后将无法再次进入”后发，
    /// 之前没有注册，点了没反应。这里把人送回屠龙战场的寻龙坐标，并补推跨服开服天数。
    /// </summary>
    /// <param name="session">当前会话。</param><param name="body">无正文。</param>
    /// <returns>传送与补推完成的任务。</returns>
    private async Task CrossSeekDragonExitCaveAsync(ClientSession session, byte[] body)
    {
        _ = body;
        RoleInfo role = roles.Get(session);
        // 已经不在宝库里时按幂等处理，避免重复点确认导致二次传送。
        if (!CrossSeekDragonHelper.IsCaveMap(role.InstanceId))
            return;
        int cave = role.InstanceId;
        if (!config.IsOpenMap(CrossSeekDragonHelper.BattleInstance, CrossSeekDragonHelper.BattleScene))
            throw new GameplayException("屠龙战场尚未开放。");
        SceneInfo battle = config.GetMap(CrossSeekDragonHelper.BattleInstance, CrossSeekDragonHelper.BattleScene);
        (int X, int Y)? exit = CrossSeekDragonHelper.LastPoint(role);
        if (exit is null || !battle.IsWalkable(exit.Value.X, exit.Value.Y))
        {
            (int X, int Y) start = CrossSeekDragonHelper.StartPoint(config);
            exit = battle.IsWalkable(start.X, start.Y) ? start : MapEntryHelper.RandomEntry(battle);
        }
        await TransferSceneAsync(session, battle, false, exit);
        await SendAsync(session, 133, 32, CrossPlayHelper.Ints(Math.Max(1, config.ServerOpenDay)));
        UIMessage.SendLogger($"寻龙大典：{role.Name} 退出圣龙宝库 {cave}，" +
            $"回到屠龙战场 {exit.Value.X},{exit.Value.Y}。");
    }

    /// <summary>关注状态回包：正文固定两个 int，第二个是引导位（本服不发引导）。</summary>
    /// <param name="session">当前会话。</param><param name="body">正文为 attention。</param>
    /// <returns>发送完成的任务。</returns>
    private Task CrossSeekDragonAttentionAsync(ClientSession session, byte[] body)
    {
        int attention = body.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(body) : 0;
        return SendAsync(session, CrossSeekDragonHelper.SystemId, CrossSeekDragonHelper.AttentionMsg,
            CrossPlayHelper.Ints(attention, 0));
    }
}
