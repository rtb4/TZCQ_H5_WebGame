namespace WebGame.Server;

/// <summary>
/// 740 次元挖矿 MineCC（PackageID.Mine=49 的 1..5 号原始 int 协议）：
/// 进入 208001/34001 次元矿后下发 S49/1 postInfo（level/mineLv/oreMaxTime/oreEndTime/income/taskList）；
/// C49/1 sendBaseProto(1) 升级矿工：事务内校验 OreWorkerTaskConfig 条件并写 mine:level/mine:mine-lv/mine:ore-end，
/// 成功后重发 S49/1（r205）；
/// 矿脉定时产出（r206）：按 elapsed 与 mine:produced 差值抽取 OreHarvestConfig[mineLv].reward2 矿石进
/// BagType.Mine=11 背包，推送 S49/4 postDropItems + S49/1；
/// C49/2 sendBaseProto(2) 出售（r206）：按 OreRecycleConfig 回收 BagType.Mine 矿石，发奖后依次推送
/// S49/3 postSellResult + S49/5 postAward + S49/1；
/// C1/4 原生退出（r207）：角色在 208001/34001 时返回盟重省 50003/7003，保留矿工与矿石背包进度；
/// 离线/登录即补产与在线任意地图累积产出（r208）：登录事务内补产离线储存矿石（同一套 Advance），在线每秒检查
/// 在任意地图按绝对时间补产，位于 208001/34001 时推送 S49/4+S49/1，非矿场仅提交入 BagType.Mine=11 背包；
/// S49/2 postBarrage 出售弹幕（r209）：出售成功后广播给 208001/34001 同场景在线玩家并回送出售者本人，
/// 客户端 MinePanel.barrage 滚动展示「角色名出售矿石，获得了」+ 奖励图标数量。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>注册 740 次元矿场 MineCC 协议 C49/1（升级矿工）与 C49/2（出售矿石），均为空包。</summary>
    private void RegisterMineHandlers()
    {
        RegisterEmpty(MineHelper.PackageId, 1, UpgradeMineWorkerAsync);
        RegisterEmpty(MineHelper.PackageId, 2, SellMineOreAsync);
    }

    /// <summary>进入 208001/34001 次元矿后推送 S49/1 基础信息（其他地图不推送）。</summary>
    /// <param name="session">当前玩家会话。</param><param name="role">已提交进场的角色快照。</param>
    private async Task SendMineStateAsync(ClientSession session, RoleInfo role)
    {
        if (!MineHelper.IsMap(role.InstanceId, role.MapId)) return;
        await SendMineInfoAsync(session, role);
    }

    /// <summary>发送 S49/1 postInfo 原始小端 int 协议（含 income 待售矿石汇总）。</summary>
    /// <param name="session">当前玩家会话。</param><param name="role">当前角色快照。</param>
    private Task SendMineInfoAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, MineHelper.PackageId, 1, MineHelper.InfoBody(role, config, DateTimeOffset.UtcNow));

    /// <summary>发送 S49/4 postDropItems 原始小端 int 矿石掉落列表（触发 MinePanel.onDropItem 飞入矿石背包）。</summary>
    private Task SendMineDropItemsAsync(ClientSession session, IEnumerable<int> itemIds) =>
        SendAsync(session, MineHelper.PackageId, 4, MineHelper.DropItemsBody(itemIds));

    /// <summary>发送 S49/3 postSellResult 原始小端 int（售出总件数；MinePanel 刷新矿石背包）。</summary>
    private Task SendMineSellResultAsync(ClientSession session, int soldCount) =>
        SendAsync(session, MineHelper.PackageId, 3, MineHelper.SellResultBody(soldCount));

    /// <summary>发送 S49/5 postAward 原始小端 int 奖励列表（type,id,count 每项；客户端排序并打开 OpenBoxAwardWin）。</summary>
    private Task SendMineSellAwardAsync(ClientSession session, IEnumerable<MineHelper.SellReward> rewards) =>
        SendAsync(session, MineHelper.PackageId, 5, MineHelper.AwardBody(rewards));

    /// <summary>发送 S49/2 postBarrage 出售弹幕（r209：角色名 + 回收奖励 id/count 列表，客户端 MineBarrageView 滚动展示）。</summary>
    private Task SendMineBarrageAsync(ClientSession session, string name, IEnumerable<MineHelper.SellReward> rewards) =>
        SendAsync(session, MineHelper.PackageId, 2, MineHelper.BarrageBody(name, rewards));

    /// <summary>
    /// C49/1 升级矿工（空包）：MineHelper.Upgrade 校验活动开放、等级上限与 OreWorkerTaskConfig 当前档任务，
    /// 未达成/满级抛 GameplayException 回滚且无副作用；成功写新等级/矿脉/储存终点并清除 mine:produced，
    /// 下发 S49/1 并记录 r205 日志。
    /// </summary>
    /// <param name="session">当前玩家会话。</param>
    private async Task UpgradeMineWorkerAsync(ClientSession session)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        MineHelper.UpgradeResult? result = null;
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            result = MineHelper.Upgrade(candidate, config, now);
        });
        MineHelper.UpgradeResult upgrade = result!;
        await SendMineInfoAsync(session, after);
        UIMessage.SendLogger(
            $"次元矿场：角色{after.ActorId} 升级矿工 Lv{upgrade.OldLevel}→Lv{upgrade.NewLevel} " +
            $"矿脉Lv{upgrade.OldMineLevel}→Lv{upgrade.NewMineLevel} 储存上限{upgrade.OreMaxTime}s " +
            $"oreEndTime={upgrade.OreEndTime}（r205 C49/1）");
    }

    /// <summary>
    /// C49/2 出售矿石（空包，r206）：MineHelper.Sell 校验系统开放与位于 208001/34001，
    /// 按 OreRecycleConfig 汇总回收 BagType.Mine=11 背包矿石并移除，RewardHelper.Apply 发放灵符/宝箱；
    /// 提交后 r209 先编码 S49/2 postBarrage 弹幕（角色名 + 回收奖励 id/count）并广播给 208001/34001
    /// 同场景其他在线玩家、再回送出售者本人；随后依次回 S49/3 postSellResult、S49/5 postAward（奖励展示）、
    /// S49/1 刷新 income（清空）。
    /// 事务提交提交通知中 SendItemChangesAsync 会同步矿石移除、奖励物品与货币变化。
    /// </summary>
    /// <param name="session">当前玩家会话。</param>
    private async Task SellMineOreAsync(ClientSession session)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        MineHelper.SellResult? result = null;
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            result = MineHelper.Sell(candidate, config, now);
        });
        MineHelper.SellResult sell = result!;
        // r209 S49/2 出售弹幕：先经场景门广播给同场景其他在线玩家（BroadcastSceneAsync 排除 sender 且 SendAsync
        // 跳过离线机器人），再单独回送出售者本人，保证出售者打开 MinePanel 时同样看到自己的出售弹幕。
        await BroadcastSceneAsync(session, (byte)MineHelper.PackageId, 2,
            MineHelper.BarrageBody(after.Name ?? "", sell.Rewards));
        await SendMineBarrageAsync(session, after.Name ?? "", sell.Rewards);
        await SendMineSellResultAsync(session, sell.SoldCount);
        await SendMineSellAwardAsync(session, sell.Rewards);
        await SendMineInfoAsync(session, after);
        UIMessage.SendLogger(
            $"次元矿场：角色{after.ActorId} 出售矿石{sell.SoldCount}件 " +
            $"奖励{string.Join("、", sell.Rewards.Select(reward => $"{reward.Type}:{reward.Id}x{reward.Count}"))}（r206 C49/2）");
        UIMessage.SendLogger(
            $"次元矿场：角色{after.ActorId} 出售弹幕 name={after.Name ?? ""} " +
            $"奖励{string.Join("、", sell.Rewards.Select(reward => $"{reward.Id}x{reward.Count}"))}（r209 S49/2）");
    }

    /// <summary>
    /// 矿脉定时产出推进（r206 矿场内 / r208 扩展到任意地图，每个角色时钟每秒检查）：在线非机器人、系统 740 开放且
    /// MineHelper.HasPending 有待产出时提交 Advance（按绝对时间 elapsed 与储存上限推导，不再要求位于矿场）；
    /// 新产出矿石经提交通知 S3/3/S3/4 入 BagType.Mine=11 背包后，位于 208001/34001 时推送 S49/4 postDropItems + S49/1，
    /// 城镇/其他地图只提交不推送 S49/4（打开矿石背包或进入矿场 S49/1 income 可见），并记录 r208 日志。无待产出时不提交事务。
    /// </summary>
    /// <param name="session">当前玩家会话。</param>
    private async Task AdvanceMineAsync(ClientSession session)
    {
        if (session.RoleTimerTicks % 10 != 0 || session.IsOfflineRobot) return;
        RoleInfo current = roles.Peek(session);
        if (!MineHelper.IsOpen(current, config)) return;
        bool inMine = MineHelper.IsMap(current.InstanceId, current.MapId);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (!MineHelper.HasPending(current, config, now)) return;
        MineHelper.AdvanceResult? result = null;
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            result = MineHelper.Advance(candidate, config, now);
        });
        MineHelper.AdvanceResult advance = result!;
        if (advance.ItemIds.Count == 0) return;
        if (inMine)
        {
            await SendMineDropItemsAsync(session, advance.ItemIds);
            await SendMineInfoAsync(session, after);
            UIMessage.SendLogger(
                $"次元矿场：角色{after.ActorId} 矿脉产出{advance.ItemIds.Count}件矿石 " +
                $"[{string.Join(",", advance.ItemIds)}] 累计已产{advance.NewProduced}（r208 矿场 S49/4）");
            return;
        }
        UIMessage.SendLogger(
            $"次元矿场：角色{after.ActorId} 矿脉离线/城镇补产{advance.ItemIds.Count}件矿石 " +
            $"[{string.Join(",", advance.ItemIds)}] 累计已产{advance.NewProduced}（r208 非矿场静默入矿石背包）");
    }

    /// <summary>
    /// 次元矿场原生退出（C1/4，r207）：角色位于 208001/34001 时，经 DragonDungeonLifecycleHandler 的
    /// C1/4 入口调用本方法，返回盟重省 50003/7003 并清理本轮个人副本怪物（矿场无个人怪物）。
    /// 退出不重置矿工等级/矿脉/储存终点/已产计数/矿石背包，进度按绝对时间保留，重新进入后仍按
    /// elapsed 与 mine:produced 差值续产（与客户端 MineCC.time=clamp(now-(oreEndTime-oreMaxTime),0,oreMaxTime) 一致）；
    /// 城镇或其他副本不匹配时返回 false 交还原有 C1/4 流程。
    /// </summary>
    /// <param name="session">持账号门的会话。</param>
    /// <returns>是否已处理本次退出。</returns>
    private async Task<bool> TryExitMineAsync(ClientSession session)
    {
        RoleInfo before = roles.Get(session);
        if (!MineHelper.IsMap(before.InstanceId, before.MapId)) return false;
        await TransferDragonDungeonAsync(session, config.GetMap(50003, 7003), candidate =>
        {
            if (candidate.Hp <= 0)
            {
                candidate.Hp = candidate.HpMax;
                candidate.Mp = candidate.MpMax;
            }
        });
        UIMessage.SendLogger($"次元矿场退出：角色{before.ActorId} 经原生退出返回盟重省（r207 C1/4）");
        return true;
    }
}
