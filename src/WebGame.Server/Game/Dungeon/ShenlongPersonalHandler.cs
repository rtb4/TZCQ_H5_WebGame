using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 神龙秘境·个人副本（InstanceConfig 32001 / 场景 31106，map20103）的入场闭环。
/// 客户端 SljdPersonalFbCC 走 PackageID.FBPlayer(50)：11 为次数信息（正文一个 int challengeCount），
/// 12 为挑战（空包 sendBaseProto(12)），13 为结算。此前服务端在 50 上只接管了 50/1 与 50/27，
/// 点“进入地图”发出的 50/12 直接落进“尚未实现 50/12”，实机表现就是点完什么都没发生。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>神龙秘境个人副本号（ShenlongjindiBaseConfig.fbId）。</summary>
    private const int ShenlongPersonalFb = 32001;

    /// <summary>神龙秘境场景号（ScenesConfig[31106]，mapfilename map20103）。</summary>
    private const int ShenlongPersonalScene = 31106;

    /// <summary>【神龙秘境】入场特权号（ItemConfig 301200 的 useArg）。</summary>
    private const int ShenlongEntryPrivilege = 410;

    /// <summary>入场特权对应的特殊属性号（客户端 SpecialAttrType.dragonStEnter）。</summary>
    private const int ShenlongEntryAttribute = 236;

    /// <summary>每日挑战次数与日标识的独立计数前缀，避免和活动进度键冲突。</summary>
    private const string ShenlongCounterPrefix = "shenlong-jindi-personal";

    /// <summary>绑定神龙秘境个人副本的次数查询与挑战入口。</summary>
    private void RegisterShenlongPersonalHandlers()
    {
        RegisterBinary(50, 11, QueryShenlongPersonalAsync);
        RegisterBinary(50, 12, EnterShenlongPersonalAsync);
    }

    /// <summary>客户端主动查询次数时回 50/11。</summary>
    /// <param name="session">持账号门的会话。</param><param name="body">空正文。</param>
    /// <returns>次数回包任务。</returns>
    private Task QueryShenlongPersonalAsync(ClientSession session, byte[] body) =>
        SendShenlongPersonalCountAsync(session, roles.Get(session));

    /// <summary>50/11：正文仅一个 int（今日已挑战次数），登录与挑战后都要推。</summary>
    /// <param name="session">会话。</param><param name="role">权威角色。</param>
    /// <returns>发送完成任务。</returns>
    private async Task SendShenlongPersonalCountAsync(ClientSession session, RoleInfo role)
    {
        using GameByteWriter writer = new();
        writer.Int(ShenlongUsedCount(role));
        await SendAsync(session, 50, 11, writer.ToArray());
    }

    /// <summary>
    /// 50/12：进入神龙秘境个人副本。校验“入场特权 + 今日次数 + 入场门票”，
    /// 门票按 ShenlongjindiBaseConfig.cost（301202×1）真实扣除。
    /// 客户端入口只判次数与 236，不判门票，所以门票不足时必须由服务端给出明确提示。
    /// </summary>
    /// <param name="session">持账号门的会话。</param><param name="body">空包。</param>
    /// <returns>切图与次数同步完成的任务。</returns>
    private async Task EnterShenlongPersonalAsync(ClientSession session, byte[] body)
    {
        if (MainlandTrialIsActive(session))
            throw new GameplayException("渡劫期间不能进入其他副本。");
        RoleInfo role = roles.Get(session);
        // 入场前再补一次：买过装备赞助648档（组100第2档）就视为已赞助神龙秘境。
        // 登录补齐只是其中一条路径，实机上出现过"特权记录没落库、236仍为0"的情况，
        // 这里以购买事实兜底，避免付过钱的角色被卡在门口。
        PullAddUpGiftHelper.EnsureShenlongEntry(role, config);
        bool entitled = PrivilegeHelper.SpecialAttributes(role, config)
                .GetValueOrDefault(ShenlongEntryAttribute) >= 1 ||
            PullAddUpGiftHelper.Bought(role, config, 100, 2);
        UIMessage.SendLogger($"神龙秘境：入场校验 特权236={PrivilegeHelper.SpecialAttributes(role, config).GetValueOrDefault(ShenlongEntryAttribute)} " +
            $"410={PrivilegeHelper.HasActive(role, ShenlongEntryPrivilege)} 已购648档={PullAddUpGiftHelper.Bought(role, config, 100, 2)}");
        if (!entitled)
            throw new GameplayException("尚未获得【神龙秘境】入场特权。");
        int limit = ShenlongDailyLimit();
        if (ShenlongUsedCount(role) >= limit)
            throw new GameplayException("今日神龙秘境挑战次数已用完。");
        RewardInfo[] costs = ShenlongEntryCosts();
        bool ticketMissing = false;
        foreach (IGrouping<int, RewardInfo> ticket in costs.Where(cost => cost.Type == 1).GroupBy(cost => cost.Id))
        {
            long held = role.Game.Items.Where(item => item.EquipSlot < 0 &&
                item.BagType is 1 or 2 or 8 or 19 && item.ItemId == ticket.Key)
                .Sum(item => (long)item.Count);
            if (held < ticket.Sum(cost => cost.Count))
                ticketMissing = true;
        }
        // 301202【神龙秘境】进入门票在固定配置里没有任何产出（商城、掉落、礼包都没有），
        // 只按配置硬扣会把玩法永久锁死；这里给持特权角色每天补一张，账面仍走真实扣除。
        string ticketDayKey = $"shenlong-ticket:{ShenlongDay()}";
        bool grantTicket = ticketMissing && role.Game.Counters.GetValueOrDefault(ticketDayKey) != ShenlongDay();
        if (ticketMissing && !grantTicket)
            throw new GameplayException("缺少【神龙秘境】进入门票，物品已保留。");
        SceneInfo map = config.GetMap(ShenlongPersonalFb, ShenlongPersonalScene);
        (int x, int y) = MapEntryHelper.RandomEntry(map);
        if (!map.IsWalkable(x, y))
            throw new GameplayException("神龙秘境的入口落点不可通行。");
        RoleInfo before = roles.Get(session);
        // 先离场：旧场景实体不能在切图提交期间继续存在。
        await LeaveSceneAsync(session, preserveFollowers: true);
        RoleInfo after;
        try
        {
            after = await CommitGameplayAsync(session, candidate =>
            {
                // 门票与切图同一候选提交：数量不足或落点不可通行时整批丢弃，不会白扣。
                if (grantTicket)
                {
                    foreach (RewardInfo ticket in costs.Where(cost => cost.Type == 1))
                        BagHelper.Add(candidate, config, ticket.Id, (int)ticket.Count, 1, true);
                    candidate.Game.Counters[ticketDayKey] = ShenlongDay();
                }
                RewardHelper.Consume(candidate, config, costs);
                candidate.InstanceId = map.InstanceId;
                candidate.MapId = map.SceneId;
                candidate.X = x;
                candidate.Y = y;
                candidate.Direction = 0;
                BuffHelper.RemoveOnMapChange(candidate);
                candidate.Combat.Effects.Clear();
                candidate.Combat.InstanceId = 0;
                candidate.Combat.MapId = 0;
                ActivityStateInfo state = candidate.Game.Activities;
                state.Progress[$"{ShenlongCounterPrefix}:day"] = ShenlongDay();
                // 写入也按上限封顶：旧档里的超额次数不能继续放大，客户端按“上限−已用”显示会用成负数。
                state.Progress[$"{ShenlongCounterPrefix}:count"] =
                    Math.Min(ShenlongChallengeCount(candidate) + 1, limit);
                RoleAttrHelper.Recalculate(candidate, config);
            });
        }
        catch (SaveUncertainException)
        {
            throw;
        }
        catch
        {
            try { await EnterSceneAsync(session, before); }
            catch { session.Cancel(); }
            throw;
        }
        try
        {
            await CleanupDragonDungeonAsync(session);
            await CleanupStrongerTreasureAsync(session);
            await CleanupAscensionRoadAsync(session);
            CleanupMainlandTrial(session);
            after = roles.Get(session);
            await EnterSceneAsync(session, after);
            await SendPkModeAsync(session, after);
            await SendBasicSkillsAsync(session, after);
            await SendInventoryAsync(session, after);
            await SendItemUseCountsAsync(session, after);
            await SendTasksAsync(session, after);
            await SendShenlongPersonalCountAsync(session, after);
            UIMessage.SendLogger($"神龙秘境：入场完成 {after.InstanceId}/{after.MapId} ({after.X},{after.Y}) " +
                $"今日第{ShenlongUsedCount(after)}次（上限{ShenlongDailyLimit()}）。");
        }
        catch
        {
            // 数据已提交，不能用旧快照补偿；重登会恢复已保存的落点与次数。
            session.Cancel();
            throw;
        }
    }

    /// <summary>今日已挑战次数：日标识不是今天时按零计。</summary>
    /// <param name="role">权威角色。</param><returns>今日次数。</returns>
    private static int ShenlongChallengeCount(RoleInfo role)
    {
        if (role.Game.Activities.Progress.GetValueOrDefault($"{ShenlongCounterPrefix}:day") != ShenlongDay())
            return 0;
        return Math.Max(0, role.Game.Activities.Progress.GetValueOrDefault($"{ShenlongCounterPrefix}:count"));
    }

    /// <summary>
    /// 对外下发的今日已用次数，按每日上限封顶。
    /// 旧版本不校验上限时写进存档的超额值（实机出现过 count=4、上限1 显示“-3/1”）在这里被压回上限。
    /// </summary>
    /// <param name="role">权威角色。</param><returns>0 到每日上限之间的已用次数。</returns>
    private int ShenlongUsedCount(RoleInfo role) => Math.Min(ShenlongChallengeCount(role), ShenlongDailyLimit());

    /// <summary>每日次数取 ShenlongjindiBaseConfig.count，缺配置时按 1 次。</summary>
    /// <returns>每日可挑战次数。</returns>
    private int ShenlongDailyLimit()
    {
        JsonElement table = config.Table("ShenlongjindiBaseConfig");
        return table.TryGetProperty("count", out JsonElement count) && count.TryGetInt32(out int value) && value > 0
            ? value
            : 1;
    }

    /// <summary>入场消耗取 ShenlongjindiBaseConfig.cost（门票 301202×1），缺配置时不额外收费。</summary>
    /// <returns>进入个人副本需要扣除的资源。</returns>
    private RewardInfo[] ShenlongEntryCosts()
    {
        JsonElement table = config.Table("ShenlongjindiBaseConfig");
        return table.TryGetProperty("cost", out JsonElement cost) && cost.ValueKind == JsonValueKind.Array
            ? RewardHelper.Read(cost)
            : [];
    }

    /// <summary>UTC+8 自然日标识，与其它每日计数保持同一口径。</summary>
    /// <returns>yyyyMMdd 整数。</returns>
    private static int ShenlongDay() => int.Parse(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8))
        .ToString("yyyyMMdd", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
}
