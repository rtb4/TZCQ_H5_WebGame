using System.Buffers.Binary;
using System.Collections.Concurrent;

namespace WebGame.Server;

/// <summary>
/// 群雄逐鹿（八荒战场）的协议入口：128 跨服连接、31 活动开关与据点/排行、133 城战阶段。
/// 三个面板状态缺一个，面板就停在"暂未连接跨服"或"当前不在活动期间"，进入按钮点不动。
/// 战场本体是普通 1/68 入图（173002/12018），14 个占领点由 CombatHandler.MonsterSpawns 按配置投放。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>每名玩家当前的占领计时：键为角色编号，值为(据点模板号, 开始毫秒)。</summary>
    private static readonly ConcurrentDictionary<long, (int BossId, long Start, int Awarded)> Occupation = new();

    /// <summary>注册群雄逐鹿依赖的三组消息。</summary>
    private void RegisterContendersRivalryHandlers()
    {
        RegisterBinary(ContendersRivalryHelper.EntranceSystemId, 1, SendCrossEntranceListAsync);
        RegisterBinary(ContendersRivalryHelper.EntranceSystemId, 2, SendCrossEntranceResetAsync);
        RegisterBinary(ContendersRivalryHelper.CrossGuildSystemId, 1, SendCrossGuildMsgAsync);
        RegisterBinary(ContendersRivalryHelper.CrossGuildSystemId, 2, SendCrossGuildDailyAsync);
        RegisterBinary(ContendersRivalryHelper.CrossGuildSystemId, 3, SendCrossGuildRankAsync);
        RegisterBinary(ContendersRivalryHelper.CrossGuildSystemId, 4, SendCrossGuildActStateAsync);
        // 31/5 据点列表：面板"据点"页签与地图导航条都读这份数据，缺包就整页空白。
        RegisterBinary(ContendersRivalryHelper.CrossGuildSystemId, 5, SendCrossFightMonsterAsync);
        // 31/7 我的行会名次。
        RegisterBinary(ContendersRivalryHelper.CrossGuildSystemId, 7, SendCrossGuildMyRankAsync);
        // 31/9 站位上报：客户端每秒把"我正站在哪个据点"发上来，用来累计占领时长。
        RegisterBinary(ContendersRivalryHelper.CrossGuildSystemId, 9, OnInCrossMonsterTimeAsync);
        // 31/10 达标奖励状态。
        RegisterBinary(ContendersRivalryHelper.CrossGuildSystemId, 10, SendCrossGuildReachAsync);
        // 31/11 正在被占领的据点。
        RegisterBinary(ContendersRivalryHelper.CrossGuildSystemId, 11, SendCrossGuildStandAsync);
        RegisterBinary(ContendersRivalryHelper.CrossGuildSystemId, 13, ClaimCrossGuildRankAwardAsync);
        RegisterBinary(ContendersRivalryHelper.CrossGuildSystemId, 14, ClaimCrossGuildTopAwardAsync);
        RegisterBinary(ContendersRivalryHelper.CrossGuildSystemId, 15, ClaimCrossGuildDonateAwardAsync);
        RegisterBinary(ContendersRivalryHelper.CrossGuildSystemId, 16, SendCrossGuildKillRankAsync);
        RegisterBinary(ContendersRivalryHelper.CrossGuildSystemId, 17, SendCrossGuildDonateRankAsync);
        // 31/18 武林盟主"膜拜"：正文是台子类型（1 行会/2 击杀/3 贡献），每周共 3 次。
        RegisterBinary(ContendersRivalryHelper.CrossGuildSystemId, 18, WorshipMartialLeaderAsync);
        RegisterBinary(ContendersRivalryHelper.CrossGuildSystemId, 19, SendCrossGuildMyDonateAsync);
        // 133/1(刺探情报)、133/2(雕像)、133/5(目标名次) 已由 CrossSpyHandler 注册且语义一致，
        // 这里不能再注册，只在 128/1 之后主动补推状态。
        RegisterBinary(ContendersRivalryHelper.AttackSystemId, 3, IgnoreAttackAsync);
        RegisterBinary(ContendersRivalryHelper.AttackSystemId, 9, SendAttackIntegralRankAsync);
        RegisterBinary(ContendersRivalryHelper.AttackSystemId, 15, SendAttackLeaderBloodAsync);
        RegisterBinary(ContendersRivalryHelper.AttackSystemId, 85, IgnoreAttackAsync);
    }

    /// <summary>128/1 跨服连接列表：本服单区，连上即视为已连接。</summary>
    /// <param name="session">当前会话。</param><param name="body">128/1 正文（enterType）。</param>
    /// <returns>回包与状态推送完成的任务。</returns>
    private async Task SendCrossEntranceListAsync(ClientSession session, byte[] body)
    {
        int type = ProtoBody.ReadInt32(body, 1);
        using GameByteWriter writer = new();
        writer.Int(type);
        writer.Int(1);
        writer.Int(1);
        writer.Int(settings.ServerId);
        await SendAsync(session, ContendersRivalryHelper.EntranceSystemId, 1, writer.ToArray());
        await SendCrossEntranceResetAsync(session, []);
        await SendContendersRivalryStateAsync(session);
        await SendCrossFightMonsterAsync(session, []);
    }

    /// <summary>128/2 跨服重置状态：本服不做跨服重置，恒为 0。</summary>
    /// <param name="session">当前会话。</param><param name="body">空正文。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendCrossEntranceResetAsync(ClientSession session, byte[] body) =>
        SendAsync(session, ContendersRivalryHelper.EntranceSystemId, 2, CrossPlayHelper.Ints(0));

    /// <summary>把活动开关、城战阶段、积分的初始状态一次推给客户端。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task SendContendersRivalryStateAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        long endTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + ActDurationSeconds;
        // 31/4：openState=1 才允许点"进入"，endTime 用于面板倒计时。
        await SendAsync(session, ContendersRivalryHelper.CrossGuildSystemId, 4,
            CrossPlayHelper.Ints(1, (int)endTime));
        // 133/14 curActState=1 表示"攻城进行中"，雕像与城主玩法按开战态渲染。
        await SendAsync(session, ContendersRivalryHelper.AttackSystemId, 14, CrossPlayHelper.Ints(1));
        await SendAsync(session, ContendersRivalryHelper.AttackSystemId, 13, CrossPlayHelper.Ints(1, 1));
        await SendAsync(session, ContendersRivalryHelper.AttackSystemId, 12, CrossPlayHelper.Ints(0));
        await SendAsync(session, ContendersRivalryHelper.AttackSystemId, 15, CrossPlayHelper.Ints(100));
        await SendCrossSpyStatuesAsync(session);
        await SendAsync(session, ContendersRivalryHelper.AttackSystemId, 8,
            CrossPlayHelper.Ints(role.Game.Counters.GetValueOrDefault(ContendersRivalryHelper.ScoreKey)));
    }

    /// <summary>31/1 跨服行会战信息：本服只有一个行会，回报本行会自身。</summary>
    /// <param name="session">当前会话。</param><param name="body">空正文。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task SendCrossGuildMsgAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        long guildId = ContendersGuild(role).Id;
        using GameByteWriter writer = new();
        if (guildId == 0)
        {
            writer.Int(0);
        }
        else
        {
            writer.Int(1);
            writer.Double(guildId);
            writer.String(ContendersGuild(role).Name);
            writer.Double(role.ActorId);
            writer.String(role.Name ?? string.Empty);
            writer.Int(settings.ServerId);
            writer.Int(0);
        }
        await SendAsync(session, ContendersRivalryHelper.CrossGuildSystemId, 1, writer.ToArray());
    }

    /// <summary>31/2 每日奖励状态：三档按当日领取记录回填，未领的档位客户端才显示"领取"。</summary>
    /// <param name="session">当前会话。</param><param name="body">空正文。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendCrossGuildDailyAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        int day = ContendersRivalryHelper.Today();
        int rankState = role.Game.Counters.GetValueOrDefault(ContendersRivalryHelper.RankAwardKeyOf(day)) != 0 ? 1 : 0;
        int topState = role.Game.Counters.GetValueOrDefault(ContendersRivalryHelper.TopAwardKeyOf(day)) != 0 ? 1 : 0;
        List<int> claimed = [];
        foreach (int index in ContendersRivalryHelper.DonateIndexes(config))
        {
            if (role.Game.Counters.GetValueOrDefault(ContendersRivalryHelper.DonateAwardKeyOf(index, day)) != 0)
                claimed.Add(index);
        }
        using GameByteWriter writer = new();
        writer.Int(rankState);
        writer.Int(topState);
        writer.Int(claimed.Count);
        foreach (int index in claimed)
            writer.Int(index);
        // 末尾是"膜拜"状态：先给条数，再逐条 (台子类型, 次数)。
        // 客户端 remainWorshipCount 就是把这几项加起来跟 worshipCnt 比，缺这段等于每次都还能膜拜。
        int week = ContendersRivalryHelper.WorshipWeek();
        List<(int Type, int Count)> worshiped = [];
        for (int type = 1; type <= 3; type++)
        {
            int count = role.Game.Counters.GetValueOrDefault(ContendersRivalryHelper.WorshipKeyOf(type, week));
            if (count > 0)
                worshiped.Add((type, count));
        }
        writer.Int(worshiped.Count);
        foreach ((int type, int count) in worshiped)
        {
            writer.Int(type);
            writer.Int(count);
        }
        return SendAsync(session, ContendersRivalryHelper.CrossGuildSystemId, 2, writer.ToArray());
    }

    /// <summary>31/18 武林盟主膜拜：每周 3 次，每次发 CrossAbyssBaseConfig.worshipReward。</summary>
    /// <remarks>客户端只发 sendInts(18, type)，没有对应的下行处理器，
    /// 所以发完奖励必须重推 31/2，按钮下的膜拜次数和红点才会跟着变。</remarks>
    /// <param name="session">当前会话。</param><param name="body">31/18 正文（台子类型）。</param>
    /// <returns>发奖与重推完成的任务。</returns>
    private async Task WorshipMartialLeaderAsync(ClientSession session, byte[] body)
    {
        int type = body.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(body) : 0;
        RoleInfo snapshot = roles.Get(session);
        int week = ContendersRivalryHelper.WorshipWeek();
        int limit = ContendersRivalryHelper.WorshipCnt(config);
        int used = 0;
        for (int index = 1; index <= 3; index++)
            used += snapshot.Game.Counters.GetValueOrDefault(ContendersRivalryHelper.WorshipKeyOf(index, week));
        string key = ContendersRivalryHelper.WorshipKeyOf(type, week);
        IReadOnlyList<RewardInfo> rewards = ContendersRivalryHelper.WorshipRewards(config);
        // 类型越界、该台子本周已膜拜、额度用完，都只回推状态，不再发奖。
        if (type is >= 1 and <= 3 && snapshot.Game.Counters.GetValueOrDefault(key) == 0 && used < limit &&
            rewards.Count != 0)
        {
            RoleInfo role = await CommitGameplayAsync(session, candidate =>
            {
                candidate.Game.Counters[key] = 1;
                RewardHelper.Apply(candidate, config, rewards);
            });
            UIMessage.SendLogger($"群雄逐鹿：{role.Name} 膜拜台子 {type}，发放 {rewards.Count} 项奖励，本周已膜拜 {used + 1}/{limit} 次。");
        }
        await SendCrossGuildDailyAsync(session, []);
    }

    /// <summary>31/13 领取行会积分排名奖励（本服行会恒第 1 名）。</summary>
    /// <param name="session">当前会话。</param><param name="body">空正文。</param>
    /// <returns>发奖与回推完成的任务。</returns>
    private Task ClaimCrossGuildRankAwardAsync(ClientSession session, byte[] body) =>
        ClaimCrossGuildAwardAsync(session, ContendersRivalryHelper.RankAwardKeyOf(ContendersRivalryHelper.Today()),
            ContendersRivalryHelper.ScoreRewards(config), "行会积分排名奖励");

    /// <summary>31/14 领取城主奖励（本服角色即帮主）。</summary>
    /// <param name="session">当前会话。</param><param name="body">空正文。</param>
    /// <returns>发奖与回推完成的任务。</returns>
    private Task ClaimCrossGuildTopAwardAsync(ClientSession session, byte[] body) =>
        ClaimCrossGuildAwardAsync(session, ContendersRivalryHelper.TopAwardKeyOf(ContendersRivalryHelper.Today()),
            ContendersRivalryHelper.LeaderRewards(config), "城主奖励");

    /// <summary>31/15 领取捐献档奖励：正文是档位序号。</summary>
    /// <param name="session">当前会话。</param><param name="body">31/15 正文（档位序号）。</param>
    /// <returns>发奖与回推完成的任务。</returns>
    private Task ClaimCrossGuildDonateAwardAsync(ClientSession session, byte[] body)
    {
        // 客户端 sendGetDonateAward 走 sendInts(15, index)：正文是裸大端/小端 int，没有长度前缀，
        // 用 ProtoBody.ReadInt32 当可变长整型解会永远读成 0，表现就是"点领取没反应"。
        int index = body.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(body) : 0;
        if (index <= 0)
            return SendCrossGuildDailyAsync(session, []);
        return ClaimCrossGuildAwardAsync(session,
            ContendersRivalryHelper.DonateAwardKeyOf(index, ContendersRivalryHelper.Today()),
            ContendersRivalryHelper.DonateRewards(config, index), $"捐献档 {index}");
    }

    /// <summary>按领取键发一次奖励，重复领取直接回状态。</summary>
    /// <param name="session">当前会话。</param><param name="key">当日领取键。</param>
    /// <param name="rewards">奖励列表。</param><param name="label">日志标签。</param>
    /// <returns>发奖与回推完成的任务。</returns>
    private async Task ClaimCrossGuildAwardAsync(ClientSession session, string key,
        IReadOnlyList<RewardInfo> rewards, string label)
    {
        if (roles.Get(session).Game.Counters.GetValueOrDefault(key) == 0 && rewards.Count != 0)
        {
            RoleInfo role = await CommitGameplayAsync(session, candidate =>
            {
                candidate.Game.Counters[key] = 1;
                RewardHelper.Apply(candidate, config, rewards);
            });
            UIMessage.SendLogger($"群雄逐鹿：{role.Name} 领取{label}，共 {rewards.Count} 项。");
        }
        await SendCrossGuildDailyAsync(session, []);
    }

    /// <summary>31/3 行会积分排行：本服单行会，榜上就是自己这条（面板"我的积分"取的就是它）。</summary>
    /// <param name="session">当前会话。</param><param name="body">31/3 正文（类型）。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task SendCrossGuildRankAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        int type = body.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(body) : 1;
        await SendCrossGuildRankEntryAsync(session, role, type);
        // 面板"武林盟主"页签问的是 type=0（走 crossGuildPerRankArr），奖励页与积分显示读 type=1
        // （走 crossGuildRankArr），两边都要有数据，所以另一份固定补推。
        if (type != 1)
            await SendCrossGuildRankEntryAsync(session, role, 1);
    }

    /// <summary>按指定类型回一份行会积分榜，本服单行会就是自己这一条。</summary>
    /// <param name="session">当前会话。</param><param name="role">角色快照。</param><param name="type">榜类型（原样回给客户端）。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task SendCrossGuildRankEntryAsync(ClientSession session, RoleInfo role, int type)
    {
        int score = role.Game.Counters.GetValueOrDefault(ContendersRivalryHelper.ScoreKey);
        long guildId = ContendersGuild(role).Id;
        using GameByteWriter writer = new();
        writer.Int(type);
        writer.Int(guildId == 0 ? 0 : 1);
        if (guildId != 0)
        {
            writer.Double(guildId);
            writer.String(ContendersGuild(role).Name);
            writer.Double(score);
            writer.String(settings.ServerName);
            writer.Int(settings.ServerId);
            // 31/3 的行会数据带一个末尾 double：客户端 parse(...,true) 把它读成 guildLeaderId，
            // 武林盟主（城主）奖励要靠它等于本人编号才会亮"领取"，盟主形象也靠它取模型。
            writer.Double(role.ActorId);
        }
        await SendAsync(session, ContendersRivalryHelper.CrossGuildSystemId, 3, writer.ToArray());
    }

    /// <summary>31/5 据点列表：14 个占领点与当前归属（本服恒为无归属，靠站位累计占领）。</summary>
    /// <param name="session">当前会话。</param><param name="body">空正文。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task SendCrossFightMonsterAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        List<ContendersRivalryHelper.PointRow> points = ContendersRivalryHelper.Points(config);
        long guildId = ContendersGuild(role).Id;
        int day = ContendersRivalryHelper.Today();
        using GameByteWriter writer = new();
        writer.Int(points.Count);
        foreach (ContendersRivalryHelper.PointRow point in points)
        {
            bool owned = guildId != 0 &&
                role.Game.Counters.GetValueOrDefault(ContendersRivalryHelper.PointDayKeyOf(point.Index, day)) != 0;
            writer.Int(point.Index);
            writer.Int(point.MonsterId);
            writer.Double(owned ? guildId : 0);
            writer.String(owned ? ContendersGuild(role).Name : string.Empty);
        }
        await SendAsync(session, ContendersRivalryHelper.CrossGuildSystemId, 5, writer.ToArray());
    }

    /// <summary>31/7 我的行会名次：单行会恒为第一。</summary>
    /// <param name="session">当前会话。</param><param name="body">空正文。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendCrossGuildMyRankAsync(ClientSession session, byte[] body) =>
        SendAsync(session, ContendersRivalryHelper.CrossGuildSystemId, 7, CrossPlayHelper.Ints(1));

    /// <summary>31/9 站位上报：客户端会持续发"我站在哪个据点"，占领计时统一由服务端按坐标判定。</summary>
    /// <param name="session">当前会话。</param><param name="body">31/9 正文（据点模板号）。</param>
    /// <returns>已完成的任务。</returns>
    private Task OnInCrossMonsterTimeAsync(ClientSession session, byte[] body) => Task.CompletedTask;

    /// <summary>每秒按角色坐标判定是否站在据点上并累计占领时长，满压制时间即判归属给分。</summary>
    /// <remarks>客户端的占领进度条依赖服务端每秒下发的 31/9，只靠客户端上报会因取不到点实体而永远不动。</remarks>
    /// <param name="session">当前会话。</param>
    /// <returns>判定、计分与回推完成的任务。</returns>
    private async Task AdvanceContendersOccupationAsync(ClientSession session)
    {
        RoleInfo role = roles.Peek(session);
        if (!ContendersRivalryHelper.IsBattle(role.InstanceId))
        {
            Occupation.TryRemove(role.ActorId, out _);
            PassiveTick.TryRemove(role.ActorId, out _);
            return;
        }
        long now = Environment.TickCount64;
        // 已占领的据点按周期持续产出积分：不要求玩家一直站在点上，占下来就每 20 秒给一次。
        await AwardContendersIncomeAsync(session, role, now);
        ContendersRivalryHelper.PointRow? nearest = null;
        int best = int.MaxValue;
        foreach (ContendersRivalryHelper.PointRow point in ContendersRivalryHelper.Points(config))
        {
            int distance = Math.Max(Math.Abs(role.X - point.X), Math.Abs(role.Y - point.Y));
            // 判定半径取据点自身的 grid（6/7/8 格），站在光效圈边缘也能算占领。
            if (distance > Math.Max(PointStandRadius, point.Grid) || distance >= best)
                continue;
            best = distance;
            nearest = point;
        }
        if (nearest is null)
        {
            Occupation.TryRemove(role.ActorId, out _);
            return;
        }
        ContendersRivalryHelper.PointRow standing = nearest.Value;
        if (!Occupation.TryGetValue(role.ActorId, out (int BossId, long Start, int Awarded) current) ||
            current.BossId != standing.MonsterId)
        {
            current = (standing.MonsterId, now, 0);
            Occupation[role.ActorId] = current;
        }
        int elapsed = (int)Math.Max(0, (now - current.Start) / 1000);
        int need = ContendersRivalryHelper.SuppressSeconds(config, standing.MonsterId);
        // 先站满 need 秒完成占领（占下来的那一刻给一次据点积分）。
        int rounds = elapsed < need ? 0 : 1;
        if (rounds > current.Awarded && ContendersGuild(role).Id != 0)
        {
            await AwardContendersPointAsync(session, standing, 1);
            Occupation[role.ActorId] = (standing.MonsterId, current.Start, rounds);
        }
        using GameByteWriter writer = new();
        writer.Int(standing.MonsterId);
        // 进度条按占领时长走：填满一次即占领成功，已占下的点不再重复填。
        writer.Int(elapsed % Math.Max(1, need));
        writer.Int(1);
        writer.Double(ContendersGuild(role).Id);
        writer.String(ContendersGuild(role).Name);
        writer.String(settings.ServerName);
        await SendAsync(session, ContendersRivalryHelper.CrossGuildSystemId, 9, writer.ToArray());
    }

    /// <summary>上次据点产出结算时刻（毫秒），键为角色编号。</summary>
    private static readonly ConcurrentDictionary<long, long> PassiveTick = new();

    /// <summary>已占领据点的周期产出：每 <see cref="ScorePeriodSeconds"/> 秒按已占点积分的合计加一次。</summary>
    /// <param name="session">当前会话。</param><param name="role">角色快照。</param><param name="now">当前毫秒刻度。</param>
    /// <returns>结算与回推完成的任务。</returns>
    private async Task AwardContendersIncomeAsync(ClientSession session, RoleInfo role, long now)
    {
        if (ContendersGuild(role).Id == 0)
            return;
        if (!PassiveTick.TryGetValue(role.ActorId, out long last))
        {
            // 第一次进入战场只登记起点，避免刚入图就白给一整轮。
            PassiveTick[role.ActorId] = now;
            return;
        }
        if (now - last < ScorePeriodSeconds * 1000L)
            return;
        PassiveTick[role.ActorId] = now;
        int day = ContendersRivalryHelper.Today();
        int ownedScore = 0;
        int ownedCount = 0;
        foreach (ContendersRivalryHelper.PointRow point in ContendersRivalryHelper.Points(config))
        {
            if (role.Game.Counters.GetValueOrDefault(ContendersRivalryHelper.PointDayKeyOf(point.Index, day)) == 0)
                continue;
            ownedScore += point.Score;
            ownedCount++;
        }
        if (ownedCount == 0)
            return;
        await CommitGameplayAsync(session, candidate =>
        {
            candidate.Game.Counters[ContendersRivalryHelper.ScoreKey] =
                candidate.Game.Counters.GetValueOrDefault(ContendersRivalryHelper.ScoreKey) + ownedScore;
        }, notify: false);
        RoleInfo after = roles.Get(session);
        UIMessage.SendLogger($"群雄逐鹿：{after.Name} 据点产出 {ownedCount} 座 +{ownedScore} 分，" +
            $"行会积分 {after.Game.Counters.GetValueOrDefault(ContendersRivalryHelper.ScoreKey)}。");
        await PushContendersScoreAsync(session, after);
    }

    /// <summary>把积分相关面板一次性刷到最新（行会榜、个人积分、贡献档）。</summary>
    /// <param name="session">当前会话。</param><param name="role">角色快照。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task PushContendersScoreAsync(ClientSession session, RoleInfo role)
    {
        await SendCrossGuildRankEntryAsync(session, role, 1);
        await SendAsync(session, ContendersRivalryHelper.AttackSystemId, 8,
            CrossPlayHelper.Ints(role.Game.Counters.GetValueOrDefault(ContendersRivalryHelper.ScoreKey)));
        await SendCrossGuildMyDonateAsync(session, []);
        await SendCrossGuildDailyAsync(session, []);
    }

    /// <summary>占领成功后的加分期（秒）：占住点后每满这个时长再给一次据点积分。</summary>
    private const int ScorePeriodSeconds = 20;

    /// <summary>活动持续时长（秒）：面板倒计时按它起算。</summary>
    private const int ActDurationSeconds = 1800;

    /// <summary>服务端判定站位用的切比雪夫半径（格）；据点网格配置为 6~8，取 3 格足够贴身。</summary>
    private const int PointStandRadius = 3;

    /// <summary>取角色所属行会（编号与名称）。</summary>
    /// <remarks>优先查公共行会记录：角色存档里的 Guild 缓存可能因历史存档为 0，
    /// 直接读缓存会导致"行会正在占领"能显示却永远判不了归属、积分不涨。</remarks>
    /// <param name="role">角色快照。</param>
    /// <returns>行会编号与名称；未入会时编号为 0。</returns>
    private (long Id, string Name) ContendersGuild(RoleInfo role)
    {
        GuildRecord? guild = guildStore.ByRole(role.ActorId);
        if (guild is not null)
            return (guild.GuildId, guild.Name ?? string.Empty);
        return (role.Game.Guild.GuildId, role.Game.Guild.GuildName ?? string.Empty);
    }

    /// <summary>据点结算一次：按份数累加归属积分、标记当日已占、推榜与据点列表。</summary>
    /// <param name="session">当前会话。</param><param name="point">当前站住的据点。</param><param name="rounds">本次结算的份数。</param>
    /// <returns>提交与回推完成的任务。</returns>
    private async Task AwardContendersPointAsync(ClientSession session, ContendersRivalryHelper.PointRow point, int rounds)
    {
        int day = ContendersRivalryHelper.Today();
        string key = ContendersRivalryHelper.PointDayKeyOf(point.Index, day);
        GuildRecord? guild = guildStore.ByRole(roles.Get(session).ActorId);
        await CommitGameplayAsync(session, candidate =>
        {
            candidate.Game.Counters[key] = 1;
            candidate.Game.Counters[ContendersRivalryHelper.ScoreKey] =
                candidate.Game.Counters.GetValueOrDefault(ContendersRivalryHelper.ScoreKey) + point.Score * rounds;
            // 顺手把存档里的行会缓存按公共记录补齐，历史存档里的 GuildId=0 会连带影响别的跨服玩法。
            if (guild is not null && candidate.Game.Guild.GuildId != guild.GuildId)
            {
                candidate.Game.Guild.GuildId = guild.GuildId;
                candidate.Game.Guild.GuildName = guild.Name;
                candidate.Game.Guild.Office = GuildOffice.BangZhu;
            }
        }, notify: false);
        RoleInfo role = roles.Get(session);
        UIMessage.SendLogger($"群雄逐鹿：{role.Name} 占领据点 {point.Index}（{point.MonsterId}）×{rounds}，+" +
            $"{point.Score * rounds} 分，行会积分 {role.Game.Counters.GetValueOrDefault(ContendersRivalryHelper.ScoreKey)}。");
        await SendCrossGuildRankEntryAsync(session, role, 1);
        // 133/8 是客户端读的"个人积分"，入图时只推过一次，之后每次结算都补推，面板数字才会跟着涨。
        await SendAsync(session, ContendersRivalryHelper.AttackSystemId, 8,
            CrossPlayHelper.Ints(role.Game.Counters.GetValueOrDefault(ContendersRivalryHelper.ScoreKey)));
        // 贡献档按积分比较，积分变了要一起刷新，否则奖励页的档位一直停在"未达成"。
        await SendCrossGuildMyDonateAsync(session, []);
        await SendCrossGuildDailyAsync(session, []);
        await SendCrossFightMonsterAsync(session, []);
        await SendCrossGuildStandAsync(session, []);
    }

    /// <summary>31/10 达标奖励状态：未达标。</summary>
    /// <param name="session">当前会话。</param><param name="body">空正文。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendCrossGuildReachAsync(ClientSession session, byte[] body) =>
        SendAsync(session, ContendersRivalryHelper.CrossGuildSystemId, 10, CrossPlayHelper.Ints(0));

    /// <summary>31/11 正在被占领的据点：只有站在点上且未满时长的才列出。</summary>
    /// <param name="session">当前会话。</param><param name="body">空正文。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendCrossGuildStandAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        int bossId = Occupation.TryGetValue(role.ActorId, out (int BossId, long Start, int Awarded) current)
            ? current.BossId
            : 0;
        int day = ContendersRivalryHelper.Today();
        ContendersRivalryHelper.PointRow? point = bossId == 0 ? null : ContendersRivalryHelper.PointOf(config, bossId);
        bool listing = point is not null &&
            role.Game.Counters.GetValueOrDefault(ContendersRivalryHelper.PointDayKeyOf(point.Value.Index, day)) == 0;
        using GameByteWriter writer = new();
        writer.Int(listing ? 1 : 0);
        if (listing)
            writer.Int(point!.Value.MonsterId);
        return SendAsync(session, ContendersRivalryHelper.CrossGuildSystemId, 11, writer.ToArray());
    }

    /// <summary>31/16 击杀排行：本服单人，榜上就是自己的击杀数（本服以攻城积分折算）。</summary>
    /// <param name="session">当前会话。</param><param name="body">空正文。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendCrossGuildKillRankAsync(ClientSession session, byte[] body) =>
        SendContendersPlayerRankAsync(session, 16);

    /// <summary>31/17 捐献排行：本服单人，贡献与攻城积分同源。</summary>
    /// <param name="session">当前会话。</param><param name="body">空正文。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendCrossGuildDonateRankAsync(ClientSession session, byte[] body) =>
        SendContendersPlayerRankAsync(session, 17);

    /// <summary>回一份单条个人榜（击杀/贡献），武林盟主页三列才不会全"虚位以待"。</summary>
    /// <param name="session">当前会话。</param><param name="message">31/16 或 31/17。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendContendersPlayerRankAsync(ClientSession session, byte message)
    {
        RoleInfo role = roles.Get(session);
        long value = role.Game.Counters.GetValueOrDefault(ContendersRivalryHelper.ScoreKey);
        using GameByteWriter writer = new();
        writer.Int(1);
        writer.Double(role.ActorId);
        writer.String(role.Name ?? string.Empty);
        writer.Double(value);
        writer.String(settings.ServerName);
        writer.Int(settings.ServerId);
        return SendAsync(session, ContendersRivalryHelper.CrossGuildSystemId, message, writer.ToArray());
    }

    /// <summary>31/19 我的捐献数：本服把"攻城积分"当作个人贡献，占比固定，靠占点自然累积。</summary>
    /// <remarks>贡献档（100/300/600/1000/1500）由客户端拿 myDonateNum 与配置 contrib 比较，
    /// 恒回 0 会让整列永远显示"未达成"，所以用积分顶替。</remarks>
    /// <param name="session">当前会话。</param><param name="body">空正文。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendCrossGuildMyDonateAsync(ClientSession session, byte[] body) =>
        SendAsync(session, ContendersRivalryHelper.CrossGuildSystemId, 19,
            CrossPlayHelper.Ints(roles.Get(session).Game.Counters
                .GetValueOrDefault(ContendersRivalryHelper.ScoreKey)));

    /// <summary>31/4 活动开启状态：客户端打开面板会主动问一次。</summary>
    /// <param name="session">当前会话。</param><param name="body">空正文。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendCrossGuildActStateAsync(ClientSession session, byte[] body) =>
        SendAsync(session, ContendersRivalryHelper.CrossGuildSystemId, 4,
            CrossPlayHelper.Ints(1, (int)(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + ActDurationSeconds)));

    /// <summary>133/9 入侵积分排行：空榜。</summary>
    /// <param name="session">当前会话。</param><param name="body">空正文。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendAttackIntegralRankAsync(ClientSession session, byte[] body) =>
        SendAsync(session, ContendersRivalryHelper.AttackSystemId, 9, CrossPlayHelper.Ints(0));

    /// <summary>133/15 城主血量：本服城主恒满血。</summary>
    /// <param name="session">当前会话。</param><param name="body">空正文。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendAttackLeaderBloodAsync(ClientSession session, byte[] body) =>
        SendAsync(session, ContendersRivalryHelper.AttackSystemId, 15, CrossPlayHelper.Ints(100));

    /// <summary>不需要处理的上行消息。</summary>
    /// <param name="session">当前会话。</param><param name="body">正文。</param>
    /// <returns>已完成的任务。</returns>
    private Task IgnoreAttackAsync(ClientSession session, byte[] body) => Task.CompletedTask;

    /// <summary>据点实体被击杀时的兜底：占领点本不该死，真被打死也按占领给分，避免点位凭空消失。</summary>
    /// <param name="session">当前会话。</param><param name="instanceId">副本号。</param><param name="monsterId">模板号。</param>
    /// <returns>提交与回推完成的任务。</returns>
    private async Task ContendersRivalryBossKilledAsync(ClientSession session, int instanceId, int monsterId)
    {
        if (!ContendersRivalryHelper.IsBattle(instanceId))
            return;
        ContendersRivalryHelper.PointRow? found = ContendersRivalryHelper.PointOf(config, monsterId);
        if (found is null)
            return;
        await AwardContendersPointAsync(session, found.Value, 1);
    }
}

