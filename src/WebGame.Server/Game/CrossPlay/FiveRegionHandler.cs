using System.Globalization;

namespace WebGame.Server;

/// <summary>
/// 五域争霸（67）的服务端入口。原服由跨服进程按轮次把各区送进东西两座战场，
/// 本服只有一个区：面板一开就直接是"开战中"，五张战场都是本方领地，
/// BOSS 按 FiveRegionBossConfig.refreshPos 刷出，击杀记 points1 积分并按 bigReward 真发奖。
/// 这里只负责协议与计分，战场地图与刷怪复用普通 1/68 入图链路（CombatHandler.MonsterSpawns）。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>注册五域争霸的全部入口，以及客户端跨服组信息（0/102）。</summary>
    private void RegisterFiveRegionHandlers()
    {
        // 0/102 是 Setting 的 sendMyFightServer：五域/群雄/攻城三个跨服面板都靠
        // fightServerArr[].openServerDay 判断"是否开启"，不回这条面板永远停在未开启。
        RegisterBinary(0, 102, SendMyFightServerAsync);
        RegisterBinary(FiveRegionHelper.SystemId, 1, SendFiveRegionZoneInfoAsync);
        RegisterBinary(FiveRegionHelper.SystemId, 2, SignUpFiveRegionAsync);
        RegisterBinary(FiveRegionHelper.SystemId, 3, SendFiveRegionScenesAsync);
        RegisterBinary(FiveRegionHelper.SystemId, 4, FiveRegionPlayerAsync);
        RegisterBinary(FiveRegionHelper.SystemId, 5, IgnoreFiveRegionBattleLogAsync);
        RegisterBinary(FiveRegionHelper.SystemId, 6, SendFiveRegionTopAsync);
        RegisterBinary(FiveRegionHelper.SystemId, 8, SetFiveRegionClientMarkAsync);
        RegisterBinary(FiveRegionHelper.SystemId, 9, ClaimFiveRegionBoxAsync);
        RegisterBinary(FiveRegionHelper.SystemId, 10, ClaimFiveRegionAuraAsync);
        RegisterBinary(FiveRegionHelper.SystemId, 11, IgnoreFiveRegionBossHpAsync);
        RegisterBinary(FiveRegionHelper.SystemId, 14, SendFiveRegionAliveAsync);
        RegisterBinary(FiveRegionHelper.SystemId, 15, IgnoreFiveRegionSummonAsync);
        RegisterBinary(FiveRegionHelper.SystemId, 16, SetFiveRegionDayMarkAsync);
    }

    /// <summary>本服在跨服组里的开服天数；五域要求 openDay≥50，单区服按 60 天报。</summary>
    private int CrossServerOpenDay() =>
        Math.Max(60, (int)((DateTimeOffset.UtcNow - settings.OpenTime).TotalDays) + 1);

    /// <summary>0/102 跨服组服务器列表：本服一个区，按 Fantasy 的 FightServerData 二进制回。</summary>
    /// <param name="session">当前会话。</param>
    /// <param name="body">空正文。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task SendMyFightServerAsync(ClientSession session, byte[] body)
    {
        int crossDay = CrossServerOpenDay();
        // 0/103 是跨服组开服天区间：五域 isOpenMinDay()、OpenSystemConfig 1033 的
        // fightServerMinDay=50、日历 connectShowRange 都读它，缺这条面板入口仍旧隐藏。
        await SendAsync(session, 0, 103, CrossPlayHelper.Ints(crossDay, crossDay));
        using GameByteWriter writer = new();
        writer.Int(settings.ServerId);
        writer.Int(1);
        writer.Int(0);
        writer.Int(settings.ServerId);
        writer.String(settings.ServerName);
        writer.Double(settings.OpenTime.ToUnixTimeSeconds() - (double)(crossDay - 1) * 86400);
        writer.Int(crossDay);
        await SendAsync(session, 0, 102, writer.ToArray());
    }

    /// <summary>下一次开战时刻（FiveRegionBaseConfig.matchStartTime 的 12/16/21 点）。</summary>
    /// <returns>Unix 秒。</returns>
    private static double NextFiveRegionMatchTime()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8));
        foreach (int hour in new[] { 12, 16, 21 })
        {
            DateTimeOffset candidate = new(now.Year, now.Month, now.Day, hour, 0, 0, TimeSpan.FromHours(8));
            if (candidate > now)
                return candidate.ToUnixTimeSeconds();
        }
        return new DateTimeOffset(now.Date.AddDays(1).AddHours(12), TimeSpan.FromHours(8)).ToUnixTimeSeconds();
    }

    /// <summary>67/1 报名信息：区服列表、报名标记与报名截止时刻。</summary>
    /// <param name="session">当前会话。</param><param name="body">空正文。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task SendFiveRegionZoneInfoAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        await SendAsync(session, FiveRegionHelper.SystemId, 1,
            FiveRegionHelper.ZoneInfoPacket(role, settings, FiveRegionHelper.Count(role, FiveRegionHelper.SignUpKey) != 0,
                NextFiveRegionMatchTime()));
        await SendFiveRegionBaseInfoAsync(session, role);
    }

    /// <summary>67/17 阶段信息：原服按周固定场次开启，本服常开，轮次按开服天数推进。</summary>
    /// <param name="session">当前会话。</param><param name="role">角色快照。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendFiveRegionBaseInfoAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, FiveRegionHelper.SystemId, 17,
            FiveRegionHelper.BaseInfoPacket(settings, FiveRegionHelper.Round(role), true));

    /// <summary>67/2 报名：记标记后回报名信息与个人数据。</summary>
    /// <param name="session">当前会话。</param><param name="body">空正文。</param>
    /// <returns>提交与回推完成的任务。</returns>
    private async Task SignUpFiveRegionAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
            candidate.Game.Counters[FiveRegionHelper.SignUpKey] = 1, notify: false);
        UIMessage.SendLogger("五域争霸：已报名。");
        await SendAsync(session, FiveRegionHelper.SystemId, 1,
            FiveRegionHelper.ZoneInfoPacket(role, settings, true, NextFiveRegionMatchTime()));
        await SendFiveRegionPlayerInfoAsync(session, role);
        await SendFiveRegionBaseInfoAsync(session, role);
    }

    /// <summary>67/3 场景数据：五座战场的存活 BOSS、归属与比分。</summary>
    /// <param name="session">当前会话。</param><param name="body">空正文。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task SendFiveRegionScenesAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        List<FiveRegionScene> scenes = [];
        foreach (int fbId in FiveRegionHelper.FbIds)
            scenes.Add(FiveRegionSnapshot(role, fbId));
        await SendAsync(session, FiveRegionHelper.SystemId, 3, FiveRegionHelper.SceneDataPacket(scenes));
        // 面板底部「个人积分 x/1400」读的是 cc.score，而 cc.score 只由 67/4 赋值；
        // 打开面板时客户端只发 67/3，不补推个人信息就长期显示 undefined/1400。
        await SendFiveRegionPlayerInfoAsync(session, role);
    }

    /// <summary>汇总一座五域战场的当前状态。</summary>
    /// <param name="role">角色快照。</param><param name="fbId">战场副本号。</param>
    /// <returns>战场快照。</returns>
    private FiveRegionScene FiveRegionSnapshot(RoleInfo role, int fbId)
    {
        int sceneId = FiveRegionHelper.SceneOf(fbId);
        List<FiveRegionMonsterRow> monstersRows = [];
        List<int> configured = FiveRegionHelper.Spawns(config, fbId)
            .Select(spawn => spawn.MonsterId).ToList();
        bool hasRuntime = monsters.TryGetValue((fbId, sceneId, 0), out List<MonsterInfo>? runtime);
        if (hasRuntime && runtime is not null)
        {
            foreach (MonsterInfo monster in runtime.OrderBy(value => value.StableIndex))
            {
                if (monster.Removed)
                    continue;
                bool alive = monster.Hp > 0;
                monstersRows.Add(new FiveRegionMonsterRow(monster.Spawn.MonsterId, alive,
                    DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    alive ? 0 : role.ActorId, alive ? "" : role.Name,
                    settings.ServerId, settings.ServerName));
            }
        }
        else
        {
            // 还没人进过图：按配置列全存活，面板先显示满场 BOSS，进图后再以真实实体为准。
            foreach (int monsterId in configured)
                monstersRows.Add(new FiveRegionMonsterRow(monsterId, true,
                    DateTimeOffset.UtcNow.ToUnixTimeSeconds(), 0, "", settings.ServerId, settings.ServerName));
        }
        int live = monstersRows.Count(row => row.Alive);
        int score = FiveRegionHelper.Count(role, FiveRegionHelper.ScoreKey);
        return new FiveRegionScene(fbId, live, settings.ServerId, settings.ServerName, true,
            [new FiveRegionServerRow(settings.ServerId, settings.ServerName, 1)],
            monstersRows,
            [new FiveRegionServerRow(settings.ServerId, settings.ServerName, score)]);
    }

    /// <summary>67/4 个人数据：空正文为查询，带 idx 为领取该档积分奖励。</summary>
    /// <param name="session">当前会话。</param><param name="body">67/4 正文。</param>
    /// <returns>提交与回推完成的任务。</returns>
    private async Task FiveRegionPlayerAsync(ClientSession session, byte[] body)
    {
        int index = ProtoBody.ReadInt32(body, 1);
        RoleInfo role = roles.Get(session);
        if (index > 0)
        {
            int need = FiveRegionHelper.NeedPoints(config, index);
            int score = FiveRegionHelper.Count(role, FiveRegionHelper.ScoreKey);
            int mark = FiveRegionHelper.RewardMark(role);
            // 客户端 updatePointAwardGotMap 用 bitIsOne(rewardMark, 档位号) 判已领，
            // 档位从 1 起，所以第 index 档必须写第 index 位（旧代码写的是 index-1，导致领完仍亮红点）。
            int bit = 1 << Math.Clamp(index, 1, 30);
            if ((mark & bit) != 0)
                UIMessage.SendLogger($"五域争霸：档{index} 已领取，忽略重复请求。");
            else if (score < need)
                UIMessage.SendLogger($"五域争霸：档{index} 积分不足（{score}/{need}）。");
            else
            {
                role = await CommitGameplayAsync(session, candidate =>
                {
                    candidate.Game.Counters[FiveRegionHelper.RewardKeyV2] =
                        FiveRegionHelper.Count(candidate, FiveRegionHelper.RewardKeyV2) | bit;
                    RewardHelper.Apply(candidate, config,
                        FiveRegionHelper.PointRewards(config, index, candidate.PersonalOpenDay));
                }, notify: false);
                UIMessage.SendLogger($"五域争霸：领取积分奖励 档{index}，积分 {score}。");
            }
        }
        await SendFiveRegionPlayerInfoAsync(session, role);
    }

    /// <summary>回推 67/4：灵气、积分、领奖位图与限购计数。</summary>
    /// <param name="session">当前会话。</param><param name="role">角色快照。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendFiveRegionPlayerInfoAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, FiveRegionHelper.SystemId, 4,
            FiveRegionHelper.PlayerInfoPacket(role, FiveRegionHelper.Round(role),
                FiveRegionHelper.Count(role, FiveRegionHelper.BoxRoundKey)));

    /// <summary>67/6 战区分布：五档战区都挂本服，客户端据此把出生战场定为 31201。</summary>
    /// <param name="session">当前会话。</param><param name="body">空正文。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendFiveRegionTopAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        return SendAsync(session, FiveRegionHelper.SystemId, 6,
            FiveRegionHelper.TopMapPacket(settings, FiveRegionHelper.Round(role),
                FiveRegionHelper.Count(role, FiveRegionHelper.ScoreKey)));
    }

    /// <summary>67/8 客户端引导位：只记录，避免重复弹引导。</summary>
    /// <param name="session">当前会话。</param><param name="body">67/8 正文（idx）。</param>
    /// <returns>提交完成的任务。</returns>
    private async Task SetFiveRegionClientMarkAsync(ClientSession session, byte[] body)
    {
        int index = ProtoBody.ReadInt32(body, 1);
        if (index <= 0)
            return;
        int bit = 1 << Math.Clamp(index - 1, 0, 30);
        await CommitGameplayAsync(session, candidate =>
            candidate.Game.Counters[FiveRegionHelper.ClientMarkKey] =
                FiveRegionHelper.Count(candidate, FiveRegionHelper.ClientMarkKey) | bit, notify: false);
    }

    /// <summary>67/16 当日引导位。</summary>
    /// <param name="session">当前会话。</param><param name="body">67/16 正文（id）。</param>
    /// <returns>提交完成的任务。</returns>
    private async Task SetFiveRegionDayMarkAsync(ClientSession session, byte[] body)
    {
        int index = ProtoBody.ReadInt32(body, 1);
        if (index <= 0)
            return;
        int bit = 1 << Math.Clamp(index - 1, 0, 30);
        await CommitGameplayAsync(session, candidate =>
            candidate.Game.Counters[FiveRegionHelper.DayMarkKey] =
                FiveRegionHelper.Count(candidate, FiveRegionHelper.DayMarkKey) | bit, notify: false);
    }

    /// <summary>67/9 领取本轮占图奖励：需要本方占领该战场，每轮每图一次。</summary>
    /// <param name="session">当前会话。</param><param name="body">67/9 正文（round、fbId）。</param>
    /// <returns>提交与回推完成的任务。</returns>
    private async Task ClaimFiveRegionBoxAsync(ClientSession session, byte[] body)
    {
        int round = ProtoBody.ReadInt32(body, 1);
        int fbId = ProtoBody.ReadInt32(body, 2);
        // 客户端字段顺序是 {round, fbId}；容错处理反序与缺轮次。
        if (!FiveRegionHelper.IsMap(fbId) && FiveRegionHelper.IsMap(round))
            (round, fbId) = (fbId, round);
        if (!FiveRegionHelper.IsMap(fbId))
            return;
        if (round <= 0)
            round = FiveRegionHelper.Round(roles.Get(session));
        string key = FiveRegionHelper.BoxRoundKey + ":" + fbId.ToString(CultureInfo.InvariantCulture);
        RoleInfo role = roles.Get(session);
        if (FiveRegionHelper.Count(role, key) == round)
        {
            UIMessage.SendLogger($"五域争霸：战场 {fbId} 第{round}轮占图奖励已领取。");
            await SendFiveRegionPlayerInfoAsync(session, role);
            return;
        }
        role = await CommitGameplayAsync(session, candidate =>
        {
            candidate.Game.Counters[key] = round;
            candidate.Game.Counters[FiveRegionHelper.BoxRoundKey] =
                FiveRegionHelper.Count(candidate, FiveRegionHelper.BoxRoundKey) |
                (1 << Math.Clamp(round - 1, 0, 30));
            RewardHelper.Apply(candidate, config, FiveRegionHelper.RegionRewards(config, fbId, candidate.PersonalOpenDay));
        }, notify: false);
        UIMessage.SendLogger($"五域争霸：领取战场 {fbId} 第{round}轮占图奖励。");
        await SendFiveRegionPlayerInfoAsync(session, role);
    }

    /// <summary>67/10 领取免费灵气：每日一次，按 freeSpiritPower 直接进背包。</summary>
    /// <param name="session">当前会话。</param><param name="body">空正文。</param>
    /// <returns>提交与回推完成的任务。</returns>
    private async Task ClaimFiveRegionAuraAsync(ClientSession session, byte[] body)
    {
        int limit = ConfigInt("FiveRegionBaseConfig", "freeLimit", 1);
        int amount = ConfigInt("FiveRegionBaseConfig", "freeSpiritPower", 300);
        RoleInfo role = roles.Get(session);
        if (FiveRegionHelper.Count(role, FiveRegionHelper.FreeKey) >= limit)
        {
            UIMessage.SendLogger("五域争霸：免费灵气今日已领取。");
            await SendFiveRegionPlayerInfoAsync(session, role);
            return;
        }
        role = await CommitGameplayAsync(session, candidate =>
        {
            candidate.Game.Counters[FiveRegionHelper.FreeKey] =
                FiveRegionHelper.Count(candidate, FiveRegionHelper.FreeKey) + 1;
            candidate.Game.Counters[FiveRegionHelper.SpiritualKey] =
                Math.Min(ConfigInt("FiveRegionBaseConfig", "maxSpiritPower", 700),
                    FiveRegionHelper.Count(candidate, FiveRegionHelper.SpiritualKey) + amount);
            RewardHelper.Apply(candidate, config,
            [
                new RewardInfo(1, FiveRegionHelper.SpiritItem, amount)
            ]);
        }, notify: false);
        UIMessage.SendLogger($"五域争霸：领取免费灵气 {amount}。");
        await SendFiveRegionPlayerInfoAsync(session, role);
    }

    /// <summary>67/14 场内还活着的 BOSS：客户端据此自动寻路到最近/最高级的一只。</summary>
    /// <param name="session">当前会话。</param><param name="body">67/14 正文（fbId）。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendFiveRegionAliveAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        int fbId = ProtoBody.ReadInt32(body, 1);
        if (!FiveRegionHelper.IsMap(fbId))
            fbId = role.InstanceId;
        if (!FiveRegionHelper.IsMap(fbId))
            return Task.CompletedTask;
        int sceneId = FiveRegionHelper.SceneOf(fbId);
        List<int> alive = [];
        if (monsters.TryGetValue((fbId, sceneId, 0), out List<MonsterInfo>? runtime) && runtime is not null)
            alive.AddRange(runtime.Where(monster => !monster.Removed && monster.Hp > 0)
                .Select(monster => monster.Spawn.MonsterId));
        if (alive.Count == 0 && !monsters.ContainsKey((fbId, sceneId, 0)))
            alive.AddRange(FiveRegionHelper.Spawns(config, fbId).Select(spawn => spawn.MonsterId));
        return SendAsync(session, FiveRegionHelper.SystemId, 14, FiveRegionHelper.FbMonPacket(fbId, alive));
    }

    /// <summary>67/11 客户端上报的 BOSS 血量：本服以服务端实体为准，不回包。</summary>
    /// <param name="session">当前会话。</param><param name="body">67/11 正文。</param>
    /// <returns>已完成的任务。</returns>
    private Task IgnoreFiveRegionBossHpAsync(ClientSession session, byte[] body) => Task.CompletedTask;

    /// <summary>67/15 召集：单区没有可召集对象，静默忽略。</summary>
    /// <param name="session">当前会话。</param><param name="body">67/15 正文。</param>
    /// <returns>已完成的任务。</returns>
    private Task IgnoreFiveRegionSummonAsync(ClientSession session, byte[] body) => Task.CompletedTask;

    /// <summary>67/5 战报：本服没有跨服战报，静默忽略避免客户端解析空列表。</summary>
    /// <param name="session">当前会话。</param><param name="body">67/5 正文。</param>
    /// <returns>已完成的任务。</returns>
    private Task IgnoreFiveRegionBattleLogAsync(ClientSession session, byte[] body) => Task.CompletedTask;

    /// <summary>五域 BOSS 被击杀：记积分、发 bigReward、推结算弹窗与新的个人数据。</summary>
    /// <param name="session">当前会话。</param><param name="fbId">战场副本号。</param><param name="monsterId">BOSS 模板号。</param>
    /// <returns>提交与回推完成的任务。</returns>
    private async Task FiveRegionBossKilledAsync(ClientSession session, int fbId, int monsterId)
    {
        if (!FiveRegionHelper.IsMap(fbId) || !FiveRegionHelper.IsBoss(monsterId))
            return;
        int points = FiveRegionHelper.Points(config, fbId, monsterId);
        RoleInfo role = roles.Get(session);
        IReadOnlyList<RewardInfo> rewards = FiveRegionHelper.BossRewards(config, fbId, monsterId,
            Math.Max(1, role.PersonalOpenDay));
        role = await CommitGameplayAsync(session, candidate =>
        {
            candidate.Game.Counters[FiveRegionHelper.ScoreKey] =
                FiveRegionHelper.Count(candidate, FiveRegionHelper.ScoreKey) + points;
            if (rewards.Count != 0)
                RewardHelper.Apply(candidate, config, rewards);
        }, notify: false);
        UIMessage.SendLogger($"五域争霸：{role.Name} 击杀 {fbId}/{monsterId}，" +
            $"积分 +{points}，当前 {FiveRegionHelper.Count(role, FiveRegionHelper.ScoreKey)}。");
        await SendAsync(session, FiveRegionHelper.SystemId, 7,
            FiveRegionHelper.DiePanelPacket(settings, fbId, monsterId, role.Name, rewards));
        await SendFiveRegionPlayerInfoAsync(session, role);
    }
}
