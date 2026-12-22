using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 跨服副本的两个排行类活动：腾龙遗迹（客户端 WastelandAbyssCC，系统号 133 = PackageID.KfAtkDef）与
/// 龙渊会武（客户端 Fight1V1CC，系统号 92 = PackageID.Fight1V1）。
/// 两者原版都依赖跨区对局：腾龙遗迹要行会按层争夺，龙渊会武要跨服 1v1 匹配。
/// 本服只有一个区、也没有对手，服务端此前对这两个系统号零注册，面板一打开就卡在空数据。
/// 这里按“活动常开、数据中立”下发：面板能正常打开、能进入对应副本打怪，排行与战绩真实为空，
/// 不伪造名次，也不假装有对手。
/// 正文都是客户端自定义二进制（readInt/readInts/readDouble），不是 Protobuf。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>PackageID.Fight1V1：龙渊会武。</summary>
    private const byte Fight1V1SystemId = 92;

    /// <summary>PackageID.KfAtkDef：腾龙遗迹。</summary>
    private const byte WastelandAbyssSystemId = 133;

    /// <summary>绑定龙渊会武与腾龙遗迹的状态查询入口。</summary>
    private void RegisterCrossPlayStateHandlers()
    {
        // Fight1V1CC.initLogin→sendBaseProto(2)；面板打开时会问 5/10/11。
        // 1/3/4 是「进等待场/开始匹配/结算」，由 Fight1V1ArenaHandler 按实战链路接管。
        RegisterBinary(Fight1V1SystemId, 2, (session, _) => SendFight1V1RankAsync(session));
        RegisterBinary(Fight1V1SystemId, 5, SendFight1V1TotalOrClaimAsync);
        RegisterBinary(Fight1V1SystemId, 10, (session, _) => SendFight1V1BloodAsync(session));
        RegisterBinary(Fight1V1SystemId, 11, (session, _) => SendFight1V1PositionAsync(session));
        RegisterFight1V1ArenaHandlers();
        // WastelandAbyssCC：40 状态、41 场景、42 个人战功、44 排行、48 开启天数、49 威望。
        // 133/40 是双向：带 0 是塔内 NPC 的“进入下一层”，带 1 是台子面板的“加入”，把角色真正送进副本。
        RegisterBinary(WastelandAbyssSystemId, 40, SendWastelandStateOrEnterAsync);
        RegisterBinary(WastelandAbyssSystemId, 41, (session, _) => SendWastelandSceneAsync(session));
        // 133/42 是双向：空正文=拉个人战功，带 int index=领取该档积分奖励（客户端 sendWastelandAbyssAward）。
        RegisterBinary(WastelandAbyssSystemId, 42, SendWastelandPlayerInfoOrClaimAsync);
        RegisterBinary(WastelandAbyssSystemId, 43, SendWastelandWorshipAsync);
        RegisterBinary(WastelandAbyssSystemId, 44, (session, _) => SendWastelandRankAsync(session));
        RegisterBinary(WastelandAbyssSystemId, 48, (session, _) => SendWastelandOpenDayAsync(session));
        // 133/49 是双向：空正文=拉日/周威望，带 (type,index)=领取该档累计奖励。
        RegisterBinary(WastelandAbyssSystemId, 49, SendWastelandPrestigeOrClaimAsync);
    }

    /// <summary>龙渊会武等待信息：未在匹配、无已结束对局，结束时刻给面板一个可倒计时的值。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>92/1 发送完成的任务。</returns>
    private Task SendFight1V1WaitAsync(ClientSession session) =>
        SendAsync(session, Fight1V1SystemId, 1, PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, 0);
            PacketHelper.Int(output, 2, 0);
            PacketHelper.Int(output, 3, CrossPlayClock.NextHalfHour());
        }));

    /// <summary>龙渊会武职业榜：本服没有跨服对局，榜位为空。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>92/2 发送完成的任务。</returns>
    private Task SendFight1V1RankAsync(ClientSession session) =>
        SendAsync(session, Fight1V1SystemId, 2, CrossPlayHelper.Ints(0));

    /// <summary>
    /// 92/5 双向：空正文=拉总战绩（开启状态、总场、胜、负、领奖位图），带 (type,index)=领该档奖励。
    /// 客户端 postTotalFightInfo 读 4 个 int 后跟「按类型分组的已领表」。
    /// </summary>
    /// <param name="session">当前会话。</param>
    /// <param name="body">92/5 正文。</param>
    /// <returns>92/5 发送完成的任务。</returns>
    private async Task SendFight1V1TotalOrClaimAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        if (body.Length >= 8)
        {
            int type = BinaryPrimitives.ReadInt32LittleEndian(body);
            int index = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
            string claimKey = $"f1v1:award:{type}:{index}";
            if (role.Game.Counters.GetValueOrDefault(claimKey) > 0)
                throw new GameplayException("该档奖励已领取。");
            IReadOnlyList<RewardInfo> rewards = Fight1V1AwardHelper.Rewards(config, type, index);
            if (rewards.Count == 0)
                throw new GameplayException("该档奖励不存在。");
            role = await CommitGameplayAsync(session, candidate =>
            {
                RewardHelper.Apply(candidate, config, rewards);
                candidate.Game.Counters[claimKey] = 1;
            });
        }
        int wins = (int)role.Game.Counters.GetValueOrDefault(Fight1V1WinKey);
        int loses = (int)role.Game.Counters.GetValueOrDefault(Fight1V1LoseKey);
        await SendAsync(session, Fight1V1SystemId, 5, Fight1V1TotalPacket(role, wins, loses));
    }

    /// <summary>
    /// 编码 92/5 的总战绩：4 个 int（开启状态、总场、胜、负）+ 分组已领位图。
    /// 客户端读的是 awardGetMap[type][1] 这个 double 当**位图**（bitIsOne(mask, idx-1)），
    /// 所以每类只送一条 idx=1、值=已领档位按位或的 double；不送就一直显示可领取。
    /// </summary>
    /// <param name="role">已提交角色。</param>
    /// <param name="wins">胜场。</param>
    /// <param name="loses">负场。</param>
    /// <returns>可直接发送的正文。</returns>
    private static byte[] Fight1V1TotalPacket(RoleInfo role, int wins, int loses)
    {
        SortedDictionary<int, long> masks = [];
        foreach ((string key, int value) in role.Game.Counters)
        {
            if (value <= 0 || !key.StartsWith("f1v1:award:", StringComparison.Ordinal))
                continue;
            string[] parts = key.Split(':');
            if (parts.Length != 4 || !int.TryParse(parts[2], out int type) ||
                !int.TryParse(parts[3], out int index) || index is < 1 or > 62)
                continue;
            masks[type] = masks.GetValueOrDefault(type) | (1L << (index - 1));
        }
        using GameByteWriter writer = new();
        writer.Int(1);
        writer.Int(wins + loses);
        writer.Int(wins);
        writer.Int(loses);
        writer.Int(masks.Count);
        foreach ((int type, long mask) in masks)
        {
            writer.Int(type);
            writer.Int(1);
            writer.Int(1);
            writer.Double(mask);
        }
        return writer.ToArray();
    }

    /// <summary>龙渊会武血战次数：双方都为零。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>92/10 发送完成的任务。</returns>
    private Task SendFight1V1BloodAsync(ClientSession session) =>
        SendAsync(session, Fight1V1SystemId, 10, CrossPlayHelper.Ints(0, 0));

    /// <summary>龙渊会武站位序号：给合法的一号位，避免面板读 undefined。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>92/11 发送完成的任务。</returns>
    private Task SendFight1V1PositionAsync(ClientSession session) =>
        SendAsync(session, Fight1V1SystemId, 11, CrossPlayHelper.Ints(1));

    /// <summary>腾龙遗迹活动状态：本服常开，按客户端 open(2) 下发。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>133/40 发送完成的任务。</returns>
    private Task SendWastelandStateAsync(ClientSession session) =>
        SendAsync(session, WastelandAbyssSystemId, 40, CrossPlayHelper.Ints(2));
    /// <summary>
    /// 133/40 双向入口：正文 0 是塔内下一层、1 是台子面板的加入，都会真正把人送进对应副本；
    /// 空正文只回状态，供登录与面板刷新使用。
    /// </summary>
    /// <param name="session">当前会话。</param><param name="body">133/40 正文，可能带模式位。</param>
    /// <returns>状态回推或入图完成的任务。</returns>
    private async Task SendWastelandStateOrEnterAsync(ClientSession session, byte[] body)
    {
        int mode = WuShenHelper.ReadInt(body);
        RoleInfo role = roles.Get(session);
        UIMessage.SendLogger($"腾龙遗迹：收到 133/40（模式{mode}，正文{body.Length}字节，当前副本{role.InstanceId}）。");
        if (WastelandAbyssHelper.LayerOf(config, role.InstanceId, out int layer, out int fbIdx))
        {
            // 已经在塔内：只有真打掉本台首领才允许往下一层，避免空手冲顶层。
            if (role.Game.Counters.GetValueOrDefault(WastelandAbyssHelper.SceneKey(role.InstanceId)) <= 0)
                throw new GameplayException("先击败本台首领，才能进入下一层。");
            WastelandAbyssHelper.WastelandSlot next = WastelandAbyssHelper.AdvanceSlot(config, layer, fbIdx);
            await EnterWastelandAbyssAsync(session, next);
            return;
        }
        if (mode <= 0)
        {
            await SendWastelandStateAsync(session);
            return;
        }
        WastelandAbyssHelper.WastelandSlot slot = WastelandAbyssHelper.TargetSlot(config, role);
        await EnterWastelandAbyssAsync(session, slot);
    }

    /// <summary>把人送进腾龙遗迹的一个台子副本，并回推活动状态与台子归属。</summary>
    /// <param name="session">当前会话。</param><param name="slot">目标副本、场景与落点。</param>
    /// <returns>入图与回推完成的任务。</returns>
    private async Task EnterWastelandAbyssAsync(ClientSession session, WastelandAbyssHelper.WastelandSlot slot)
    {
        SceneInfo target = config.GetMap(slot.FbId, slot.SceneId);
        await SendWastelandStateAsync(session);
        await TransferSceneAsync(session, target, false, (slot.X, slot.Y));
        await SendWastelandSceneAsync(session);
        UIMessage.SendLogger($"腾龙遗迹：进入副本 {slot.FbId}/{slot.SceneId}，落点 {slot.X},{slot.Y}。");
    }

    /// <summary>腾龙遗迹场景：不覆盖客户端按配置初始化的四层结构，只下发空增量。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>133/41 发送完成的任务。</returns>
    private Task SendWastelandSceneAsync(ClientSession session)
    {
        UIMessage.SendLogger($"腾龙遗迹：下发 133/41 场景增量（副本{roles.Peek(session).InstanceId}）。");
        return SendAsync(session, WastelandAbyssSystemId, 41,
            WastelandAbyssHelper.SceneBody(roles.Get(session), config));
    }

    /// <summary>登录后约1.5秒补推活动状态：登录包里的133/40可能早于客户端模块就绪，丢了会让“前往”恒判未开启。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>补推完成的任务。</returns>
    private async Task AdvanceWastelandStateAsync(ClientSession session)
    {
        long due = session.WastelandStatePushAt;
        if (due == 0 || Environment.TickCount64 < due)
            return;
        session.WastelandStatePushAt = 0;
        await SendWastelandStateAsync(session);
        await SendWastelandSceneAsync(session);
    }

    /// <summary>腾龙遗迹个人战功：本层击杀积分与归属都从零开始，点赞表为空。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>133/42 发送完成的任务。</returns>
    private Task SendWastelandPlayerInfoAsync(ClientSession session) =>
        SendAsync(session, WastelandAbyssSystemId, 42,
            WastelandAbyssHelper.PlayerBody(roles.Get(session), config));

    /// <summary>腾龙遗迹排行：本服单行会占位，按已占领的最高层与积分出榜。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>133/44 发送完成的任务。</returns>
    private Task SendWastelandRankAsync(ClientSession session) =>
        SendAsync(session, WastelandAbyssSystemId, 44,
            WastelandAbyssHelper.RankBody(roles.Get(session), config));

    /// <summary>点赞：每人每日限 worshipCnt 次，给点赞人一条祝福奖励并回推战功与排行。</summary>
    /// <param name="session">当前会话。</param><param name="body">133/43 正文（类型 + 目标编号）。</param>
    /// <returns>点赞保存与回推完成的任务。</returns>
    private async Task SendWastelandWorshipAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        int left = WastelandAbyssHelper.WorshipLeft(role, config);
        if (left <= 0)
            throw new GameplayException("今日点赞次数已用完。");
        RewardInfo[] reward = WastelandAbyssHelper.WorshipReward(config);
        await CommitGameplayAsync(session, candidate =>
        {
            candidate.Game.Counters[WastelandAbyssHelper.WorshipKey] =
                candidate.Game.Counters.GetValueOrDefault(WastelandAbyssHelper.WorshipKey) + 1;
            RewardHelper.Apply(candidate, config, reward);
        });
        await SendWastelandPlayerInfoAsync(session);
        await SendWastelandRankAsync(session);
    }

    /// <summary>跨区混合开放天数：本服没有分区限制，恒为满足条件的 1 天。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>133/48 发送完成的任务。</returns>
    private Task SendWastelandOpenDayAsync(ClientSession session) =>
        SendAsync(session, WastelandAbyssSystemId, 48, CrossPlayHelper.Ints(1));

    /// <summary>威望：日/周威望与领取位图；位图按天、按周各记一份，跨天跨周自然归零。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>133/49 发送完成的任务。</returns>
    private Task SendWastelandPrestigeAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        return SendAsync(session, WastelandAbyssSystemId, 49, CrossPlayHelper.Ints(
            WastelandAbyssHelper.DailyPrestige(role, config),
            WastelandAbyssHelper.DailyState(role, config),
            WastelandAbyssHelper.WeekPrestige(role, config),
            WastelandAbyssHelper.WeekState(role, config)));
    }

    /// <summary>
    /// 133/49 双向入口：正文不足 8 字节只回威望；带 (type,index) 时校验门槛与已领位图后发奖。
    /// type=1 是日累计、2 是周累计，对应 CrossDailyAwardEightConfig 的两张分表。
    /// </summary>
    /// <param name="session">当前会话。</param><param name="body">133/49 正文，可能带 type 与档位。</param>
    /// <returns>领奖与回推完成的任务。</returns>
    private async Task SendWastelandPrestigeOrClaimAsync(ClientSession session, byte[] body)
    {
        if (body.Length < 8)
        {
            await SendWastelandPrestigeAsync(session);
            return;
        }
        int type = WuShenHelper.ReadInt(body);
        int index = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        WastelandAbyssHelper.ReachTier? tier = WastelandAbyssHelper.ReachOf(config, type, index);
        if (tier is null)
            throw new GameplayException("该累计奖励档位不存在。");
        RoleInfo role = roles.Get(session);
        int value = type == 2
            ? WastelandAbyssHelper.WeekPrestige(role, config)
            : WastelandAbyssHelper.DailyPrestige(role, config);
        if (value < tier.ValueLimit)
            throw new GameplayException("威望还不够，领取不了这一档活动奖励。");
        if (WastelandAbyssHelper.ReachClaimed(role, config, type, index))
            throw new GameplayException("这一档活动奖励已经领过了。");
        await CommitGameplayAsync(session, candidate =>
        {
            RewardHelper.Apply(candidate, config, tier.Rewards);
            string key = type == 2
                ? WastelandAbyssHelper.WeekStateKey()
                : WastelandAbyssHelper.DailyStateKey();
            candidate.Game.Counters[key] = candidate.Game.Counters.GetValueOrDefault(key) | (1 << (index - 1));
        });
        UIMessage.SendLogger($"腾龙遗迹：领取{(type == 2 ? "周" : "日")}累计奖励第 {index} 档（{tier.Rewards.Length} 项）。");
        await SendWastelandPrestigeAsync(session);
    }

    /// <summary>个人战功与积分档位领奖：空正文只回状态，带档位序号则先校验积分与已领位图再发奖。</summary>
    /// <param name="session">当前会话。</param><param name="body">133/42 正文，可能携带档位 index。</param>
    /// <returns>状态回推完成的任务。</returns>
    private async Task SendWastelandPlayerInfoOrClaimAsync(ClientSession session, byte[] body)
    {
        int index = WuShenHelper.ReadInt(body);
        if (index <= 0)
        {
            await SendWastelandPlayerInfoAsync(session);
            return;
        }
        RoleInfo role = roles.Get(session);
        WastelandAbyssHelper.ScoreTier? tier = WastelandAbyssHelper.ScoreTierOf(config, index);
        if (tier is null)
            throw new GameplayException("该积分档位不存在。");
        if (role.Game.Counters.GetValueOrDefault(WastelandAbyssHelper.ScoreKey) < tier.Score)
            throw new GameplayException("对抗积分不足，无法领取该档奖励。");
        if (WastelandAbyssHelper.Claimed(role, index))
            throw new GameplayException("该档奖励已领取。");
        await CommitGameplayAsync(session, candidate =>
        {
            RewardHelper.Apply(candidate, config, tier.Rewards);
            // 与客户端 isGotKillScoreReward 同一口径：第 index 档对应位图的第 index-1 位。
            candidate.Game.Counters[WastelandAbyssHelper.KillStateKey] =
                candidate.Game.Counters.GetValueOrDefault(WastelandAbyssHelper.KillStateKey) |
                (1 << (index - 1));
        });
        await SendWastelandPlayerInfoAsync(session);
        await SendWastelandRankAsync(session);
    }

    /// <summary>
    /// 腾龙遗迹本台 BOSS 真实死亡：占领该台、累计对抗积分，并把台子、战功、排行整体回推。
    /// 只认该副本配置里的 eightBossId，小怪与别的副本都不会推进占位。
    /// </summary>
    /// <param name="session">击杀者会话。</param><param name="instanceId">目标所在副本。</param>
    /// <param name="monsterId">目标怪物编号。</param>
    /// <returns>占位保存与回推完成的任务。</returns>
    internal async Task WastelandAbyssBossKilledAsync(ClientSession session, int instanceId, int monsterId)
    {
        if (!WastelandAbyssHelper.MatchScene(config, instanceId, out int bossId) || bossId <= 0 ||
            bossId != monsterId)
            return;
        await CommitGameplayAsync(session, candidate =>
        {
            candidate.Game.Counters[WastelandAbyssHelper.ScoreKey] =
                candidate.Game.Counters.GetValueOrDefault(WastelandAbyssHelper.ScoreKey) +
                WastelandAbyssHelper.BossScore;
            candidate.Game.Counters[WastelandAbyssHelper.SceneKey(instanceId)] = 1;
            // 威望是累计活动奖励的门槛来源：本服没有跨服八日任务，按占台击杀累加日/周两份威望。
            candidate.Game.Counters[WastelandAbyssHelper.DailyPrestigeKey()] =
                WastelandAbyssHelper.DailyPrestige(candidate, config) + WastelandAbyssHelper.BossPrestige;
            candidate.Game.Counters[WastelandAbyssHelper.WeekPrestigeKey()] =
                WastelandAbyssHelper.WeekPrestige(candidate, config) + WastelandAbyssHelper.BossPrestige;
        });
        await SendWastelandSceneAsync(session);
        await SendWastelandPlayerInfoAsync(session);
        await SendWastelandRankAsync(session);
        await SendWastelandPrestigeAsync(session);
        // 龙皇穹（最高层）打完即活动结束：按行会榜第一名结算排行奖励，只结算一次。
        if (WastelandAbyssHelper.LayerOf(config, instanceId, out int layer, out _) &&
            layer >= WastelandAbyssHelper.MaxLayer(config))
            await SettleWastelandAbyssAsync(session);
    }

    /// <summary>
    /// 腾龙遗迹活动结算：占领最高层后按行会榜名次发 CrossAbyssRankConfig 的排行奖励。
    /// 单服只有本行会一条记录，名次固定第一；用 abyss:settled 保证一个轮次只发一次。
    /// </summary>
    /// <param name="session">击杀者会话。</param>
    /// <returns>奖励发放与回推完成的任务。</returns>
    private async Task SettleWastelandAbyssAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        if (role.Game.Counters.GetValueOrDefault(WastelandAbyssHelper.SettledKey) > 0)
            return;
        RewardInfo[] reward = WastelandAbyssHelper.RankRewards(config, 1);
        await CommitGameplayAsync(session, candidate =>
        {
            candidate.Game.Counters[WastelandAbyssHelper.SettledKey] = 1;
            RewardHelper.Apply(candidate, config, reward);
        });
        UIMessage.SendLogger($"腾龙遗迹：占领最高层，结算第 1 名排行奖励 {reward.Length} 项。");
        await SendWastelandSceneAsync(session);
        await SendWastelandPlayerInfoAsync(session);
        await SendWastelandRankAsync(session);
    }


}

/// <summary>跨服玩法下行正文的公共写法。</summary>
internal static class CrossPlayHelper
{
    /// <summary>按顺序写若干个有符号整数。</summary>
    /// <param name="values">要写入的整数。</param>
    /// <returns>正文字节。</returns>
    internal static byte[] Ints(params int[] values)
    {
        using GameByteWriter writer = new();
        foreach (int value in values)
            writer.Int(value);
        return writer.ToArray();
    }

    /// <summary>腾龙遗迹场景正文：场景血量0、剩余时间0、层数为0。</summary>
    /// <returns>正文字节。</returns>
    internal static byte[] SceneEmpty()
    {
        using GameByteWriter writer = new();
        writer.Double(0);
        writer.Int(0);
        writer.Int(0);
        return writer.ToArray();
    }
}

/// <summary>腾龙遗迹的单人行会占位事实：四层共 15 个台子，击杀本台 BOSS 即占领该台，最高占领层数进排行。</summary>
internal static class WastelandAbyssHelper
{
    /// <summary>全部击杀累计的对抗积分。</summary>
    internal const string ScoreKey = "abyss:score";

    /// <summary>每日点赞次数计数。</summary>
    internal const string WorshipKey = "abyss:worship";

    /// <summary>台子占领标记，按 fbId 记录，值为 1 表示已被本行会占领。</summary>
    /// <param name="fbId">副本号。</param>
    /// <returns>计数键。</returns>
    internal static string SceneKey(int fbId) => "abyss:scene:" + fbId.ToString(CultureInfo.InvariantCulture);

    /// <summary>击杀本台 BOSS 的积分；普通小怪只给 1 分，避免刷屏堆分。</summary>
    internal const int BossScore = 50;

    /// <summary>击杀本台 BOSS 增加的威望：日/周各记一次，与对抗积分同值，1~2 台即可摸到最低档。</summary>
    internal const int BossPrestige = 50;

    /// <summary>日威望键：按 UTC+8 日号分桶，跨天自动从零开始。</summary>
    /// <returns>计数键。</returns>
    internal static string DailyPrestigeKey() =>
        "abyss:prest:d:" + ItemUseCountHelper.CurrentDay().ToString(CultureInfo.InvariantCulture);

    /// <summary>日累计奖励领取位图键。</summary>
    /// <returns>计数键。</returns>
    internal static string DailyStateKey() =>
        "abyss:prestd:" + ItemUseCountHelper.CurrentDay().ToString(CultureInfo.InvariantCulture);

    /// <summary>周威望键：按开服周序号分桶，跨周自动从零开始。</summary>
    /// <returns>计数键。</returns>
    internal static string WeekPrestigeKey() =>
        "abyss:prest:w:" + WeekOf().ToString(CultureInfo.InvariantCulture);

    /// <summary>周累计奖励领取位图键。</summary>
    /// <returns>计数键。</returns>
    internal static string WeekStateKey() =>
        "abyss:prestw:" + WeekOf().ToString(CultureInfo.InvariantCulture);

    /// <summary>以 UTC+8 自然周序号作为周分桶键（一年内单调）。</summary>
    /// <returns>周序号。</returns>
    private static int WeekOf()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8));
        return now.Year * 100 + Math.Max(1, (now.DayOfYear - 1) / 7 + 1);
    }

    /// <summary>当天累计威望。</summary>
    /// <param name="role">角色事实。</param>
    /// <param name="config">固定客户端配置（未使用，保持签名一致）。</param>
    /// <returns>威望值。</returns>
    internal static int DailyPrestige(RoleInfo role, GameConfig config) =>
        Math.Max(0, role.Game.Counters.GetValueOrDefault(DailyPrestigeKey()));

    /// <summary>当天累计奖励领取位图。</summary>
    /// <param name="role">角色事实。</param>
    /// <param name="config">固定客户端配置（未使用，保持签名一致）。</param>
    /// <returns>位图。</returns>
    internal static int DailyState(RoleInfo role, GameConfig config) =>
        role.Game.Counters.GetValueOrDefault(DailyStateKey());

    /// <summary>本周累计威望。</summary>
    /// <param name="role">角色事实。</param>
    /// <param name="config">固定客户端配置（未使用，保持签名一致）。</param>
    /// <returns>威望值。</returns>
    internal static int WeekPrestige(RoleInfo role, GameConfig config) =>
        Math.Max(0, role.Game.Counters.GetValueOrDefault(WeekPrestigeKey()));

    /// <summary>本周累计奖励领取位图。</summary>
    /// <param name="role">角色事实。</param>
    /// <param name="config">固定客户端配置（未使用，保持签名一致）。</param>
    /// <returns>位图。</returns>
    internal static int WeekState(RoleInfo role, GameConfig config) =>
        role.Game.Counters.GetValueOrDefault(WeekStateKey());

    /// <summary>CrossDailyAwardEightConfig 的一档累计奖励。</summary>
    /// <param name="Type">1 日累计、2 周累计。</param><param name="Index">档位。</param>
    /// <param name="ValueLimit">需要的威望。</param><param name="Rewards">奖励项。</param>
    internal sealed record ReachTier(int Type, int Index, int ValueLimit, RewardInfo[] Rewards);

    /// <summary>读取某一档累计奖励；奖励取 openDay 区间包含本服开服日的那一组。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="type">1 日累计、2 周累计。</param>
    /// <param name="index">档位。</param>
    /// <returns>档位事实；不存在时为空。</returns>
    internal static ReachTier? ReachOf(GameConfig config, int type, int index)
    {
        if (type is not (1 or 2) || index <= 0)
            return null;
        JsonElement table = config.Table("CrossDailyAwardEightConfig");
        if (!table.TryGetProperty(type.ToString(CultureInfo.InvariantCulture), out JsonElement group) ||
            !group.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row))
            return null;
        int limit = row.TryGetProperty("valueLimit", out JsonElement value) ? value.GetInt32() : 0;
        RewardInfo[] rewards = [];
        if (row.TryGetProperty("awardList", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement entry in list.EnumerateArray())
            {
                if (entry.TryGetProperty("openDay", out JsonElement days) && days.ValueKind == JsonValueKind.Array &&
                    days.GetArrayLength() >= 2 &&
                    (days[0].GetInt32() > config.ServerOpenDay || days[1].GetInt32() < config.ServerOpenDay))
                    continue;
                if (entry.TryGetProperty("rewards", out JsonElement reward))
                    rewards = RewardHelper.Read(reward);
                break;
            }
        }
        return new ReachTier(type, index, Math.Max(0, limit), rewards);
    }

    /// <summary>该档累计奖励是否已领。</summary>
    /// <param name="role">角色事实。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="type">1 日累计、2 周累计。</param>
    /// <param name="index">档位。</param>
    /// <returns>已领为真。</returns>
    internal static bool ReachClaimed(RoleInfo role, GameConfig config, int type, int index)
    {
        if (index is <= 0 or > 31)
            return false;
        int state = type == 2 ? WeekState(role, config) : DailyState(role, config);
        return (state & (1 << (index - 1))) != 0;
    }

    /// <summary>普通击杀积分。</summary>
    internal const int KillScore = 1;

    /// <summary>本服展示名，排行里作为区服名。</summary>
    private const string ServerName = "本服";

    /// <summary>一个台子副本：副本号、场景号与可用落点。</summary>
    /// <param name="FbId">副本号（如 241101）。</param><param name="SceneId">场景号（如 241004）。</param>
    /// <param name="X">落点横坐标。</param><param name="Y">落点纵坐标。</param>
    internal sealed record WastelandSlot(int FbId, int SceneId, int X, int Y);

    /// <summary>按副本号反查所在层与台子序号，判断角色是否已经站在腾龙遗迹里。</summary>
    /// <param name="config">固定客户端配置。</param><param name="instanceId">角色当前副本号。</param>
    /// <param name="layer">输出：所在层。</param><param name="fbIdx">输出：台子序号。</param>
    /// <returns>命中腾龙遗迹副本时返回 true。</returns>
    internal static bool LayerOf(GameConfig config, int instanceId, out int layer, out int fbIdx)
    {
        layer = 0;
        fbIdx = 0;
        if (instanceId <= 0)
            return false;
        foreach (JsonProperty group in config.Table("CrossAbyssFbConfig").EnumerateObject())
        {
            foreach (JsonProperty scene in group.Value.EnumerateObject())
            {
                if (!scene.Value.TryGetProperty("fbId", out JsonElement fb) ||
                    !fb.TryGetInt32(out int id) || id != instanceId)
                    continue;
                layer = scene.Value.TryGetProperty("layer", out JsonElement value) &&
                    value.TryGetInt32(out int parsed) ? parsed :
                    int.TryParse(group.Name, out int name) ? name : 0;
                fbIdx = scene.Value.TryGetProperty("fbIdx", out JsonElement index) &&
                    index.TryGetInt32(out int slot) ? slot : 1;
                return true;
            }
        }
        return false;
    }

    /// <summary>第一层的入场台子：按角色编号固定分配，保证同一角色每次进的都是同一台。</summary>
    /// <param name="config">固定客户端配置。</param><param name="role">角色事实。</param>
    /// <returns>可进入的台子。</returns>
    internal static WastelandSlot EntrySlot(GameConfig config, RoleInfo role)
    {
        int index = (int)(role.ActorId % 8) + 1;
        return SlotAt(config, 1, index) ?? SlotAt(config, 1, 1) ??
            throw new GameplayException("腾龙遗迹第一层没有可用台子。");
    }

    /// <summary>击破本台首领后的下一层台子：同一台子序号，层数加一。</summary>
    /// <param name="config">固定客户端配置。</param><param name="layer">当前层。</param><param name="fbIdx">当前台子序号。</param>
    /// <returns>下一层的台子。</returns>
    internal static WastelandSlot AdvanceSlot(GameConfig config, int layer, int fbIdx)
    {
        JsonElement layers = config.Table("CrossAbyssFbConfig");
        if (!layers.TryGetProperty((layer + 1).ToString(CultureInfo.InvariantCulture), out _))
            throw new GameplayException("已到达最高层，本轮腾龙遗迹到此结束。");
        return SlotAt(config, layer + 1, fbIdx) ?? SlotAt(config, layer + 1, 1) ??
            throw new GameplayException("下一层没有可用台子。");
    }

    /// <summary>取指定层指定台子的副本、场景与落点，落点取该台 enterPos 中第一个可通行格。</summary>
    /// <param name="config">固定客户端配置。</param><param name="layer">层号。</param><param name="fbIdx">台子序号。</param>
    /// <returns>台子事实；配置里没有该层或该台时返回 null。</returns>
    private static WastelandSlot? SlotAt(GameConfig config, int layer, int fbIdx)
    {
        JsonElement layers = config.Table("CrossAbyssFbConfig");
        if (!layers.TryGetProperty(layer.ToString(CultureInfo.InvariantCulture), out JsonElement group))
            return null;
        JsonElement chosen = default;
        bool found = false;
        foreach (JsonProperty scene in group.EnumerateObject())
        {
            if (!found)
            {
                chosen = scene.Value;
                found = true;
            }
            if (scene.Value.TryGetProperty("fbIdx", out JsonElement index) &&
                index.TryGetInt32(out int slot) && slot == fbIdx)
            {
                chosen = scene.Value;
                break;
            }
        }
        if (!found || !chosen.TryGetProperty("fbId", out JsonElement fb) || !fb.TryGetInt32(out int fbId))
            return null;
        int sceneId = chosen.TryGetProperty("sceneId", out JsonElement sid) && sid.TryGetInt32(out int sceneIdx)
            ? sceneIdx : 0;
        if (fbId <= 0 || sceneId <= 0 || !config.IsOpenMap(fbId, sceneId))
            return null;
        if (chosen.TryGetProperty("enterPos", out JsonElement points) && points.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement point in points.EnumerateArray())
            {
                if (point.ValueKind != JsonValueKind.Array || point.GetArrayLength() < 2)
                    continue;
                int x = point[0].GetInt32(), y = point[1].GetInt32();
                if (config.IsWalkable(fbId, sceneId, x, y))
                    return new WastelandSlot(fbId, sceneId, x, y);
            }
        }
        SceneInfo map = config.GetMap(fbId, sceneId);
        (int bx, int by) = map.HasDefaultBorn ? (map.BornX, map.BornY) : MapEntryHelper.RandomEntry(map);
        return new WastelandSlot(fbId, sceneId, bx, by);
    }

    /// <summary>
    /// 当前可供「加入」的台子：塔内取下一层同号台，塔外取第一层分配台。
    /// 客户端只在 mapState=争夺中(1) 且 sceneHl 等于该台 handel 时才显示「加入」按钮，
    /// 所以 133/41 里必须有一台被标成争夺中并回填同一个 handel。
    /// </summary>
    /// <param name="config">固定客户端配置。</param><param name="role">角色事实。</param>
    /// <returns>当前目标台子。</returns>
    internal static WastelandSlot TargetSlot(GameConfig config, RoleInfo role)
    {
        int layer = 0;
        bool inside = LayerOf(config, role.InstanceId, out layer, out _);
        int preferred = inside ? layer + 1 : 1;
        // 优先还没被占领的台子：已经打下来的台子不会再显示「加入」，否则第二轮就彻底没有入口。
        foreach (int candidate in new[] { preferred, inside ? layer : 1, 1 })
        {
            foreach ((int fbId, int fbIdx) in SitesAt(config, candidate))
            {
                if (role.Game.Counters.GetValueOrDefault(SceneKey(fbId)) > 0)
                    continue;
                WastelandSlot? slot = SlotAt(config, candidate, fbIdx);
                if (slot is not null)
                    return slot;
            }
        }
        return EntrySlot(config, role);
    }

    /// <summary>枚举某一层的全部台子编号与台序。</summary>
    /// <param name="config">固定客户端配置。</param><param name="layer">层号。</param>
    /// <returns>按配置顺序的台子。</returns>
    private static IEnumerable<(int FbId, int FbIdx)> SitesAt(GameConfig config, int layer)
    {
        if (!config.TryEntry("CrossAbyssFbConfig", layer, out JsonElement group))
            yield break;
        foreach (JsonProperty scene in group.EnumerateObject())
        {
            int fbId = scene.Value.TryGetProperty("fbId", out JsonElement fb) && fb.TryGetInt32(out int id) ? id : 0;
            int fbIdx = scene.Value.TryGetProperty("fbIdx", out JsonElement idx) && idx.TryGetInt32(out int i) ? i : 0;
            if (fbId > 0 && fbIdx > 0)
                yield return (fbId, fbIdx);
        }
    }

    /// <summary>最高层：CrossAbyssFbConfig 的最后一个层号，本服固定四层（龙皇穹）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>最高层号。</returns>
    internal static int MaxLayer(GameConfig config)
    {
        int max = 0;
        foreach (JsonProperty layer in config.Table("CrossAbyssFbConfig").EnumerateObject())
            if (int.TryParse(layer.Name, out int value) && value > max)
                max = value;
        return max;
    }

    /// <summary>结算标记：占领最高层只结算一次，避免重复发排行奖励。</summary>
    internal const string SettledKey = "abyss:settled";

    /// <summary>按名次取 CrossAbyssRankConfig 的排行奖励（第一个分表即本轮）。</summary>
    /// <param name="config">固定客户端配置。</param><param name="pos">名次。</param>
    /// <returns>该名次区间的奖励项；未命中时为空。</returns>
    internal static RewardInfo[] RankRewards(GameConfig config, int pos)
    {
        foreach (JsonProperty group in config.Table("CrossAbyssRankConfig").EnumerateObject())
        {
            foreach (JsonProperty round in group.Value.EnumerateObject())
            {
                if (!round.Value.TryGetProperty("rewards", out JsonElement list) ||
                    list.ValueKind != JsonValueKind.Array)
                    continue;
                foreach (JsonElement entry in list.EnumerateArray())
                {
                    if (!entry.TryGetProperty("pos", out JsonElement range) || range.GetArrayLength() < 2 ||
                        pos < range[0].GetInt32() || pos > range[1].GetInt32())
                        continue;
                    return entry.TryGetProperty("reward", out JsonElement reward) ? RewardHelper.Read(reward) : [];
                }
            }
            break;
        }
        return [];
    }

    /// <summary>133/41：场景血量、剩余时间与四层台子归属。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定客户端配置。</param>
    /// <returns>正文字节。</returns>
    internal static byte[] SceneBody(RoleInfo role, GameConfig config)
    {
        WastelandSlot target = TargetSlot(config, role);
        using GameByteWriter writer = new();
        writer.Double(target.FbId); // 高亮台子：客户端拿它和台子 handel 比对来决定显不显示「加入」
        writer.Int(0);              // 剩余时间：活动常开
        JsonElement layers = config.Table("CrossAbyssFbConfig");
        writer.Int(layers.EnumerateObject().Count());
        foreach (JsonProperty layer in layers.EnumerateObject())
        {
            int layerId = int.TryParse(layer.Name, out int value) ? value : 0;
            writer.Int(layerId);
            writer.Int(layer.Value.EnumerateObject().Count());
            foreach (JsonProperty scene in layer.Value.EnumerateObject())
                WriteScene(role, writer, scene.Value, target.FbId);
        }
        return writer.ToArray();
    }

    /// <summary>写单个台子：归属、行会名、区服名与五个场景字段。</summary>
    /// <param name="role">角色事实。</param><param name="writer">正文写入器。</param>
    /// <param name="scene">台子配置。</param><param name="targetFbId">当前显示「加入」的台子副本号。</param>
    private static void WriteScene(RoleInfo role, GameByteWriter writer, JsonElement scene, int targetFbId)
    {
        int fbId = scene.TryGetProperty("fbId", out JsonElement fb) && fb.TryGetInt32(out int id) ? id : 0;
        int fbIdx = scene.TryGetProperty("fbIdx", out JsonElement idx) && idx.TryGetInt32(out int i) ? i : 0;
        bool fighting = fbId > 0 && fbId == targetFbId;
        bool occupied = !fighting && fbId > 0 && role.Game.Counters.GetValueOrDefault(SceneKey(fbId)) > 0;
        long guildId = role.Game.Guild.GuildId;
        writer.Double(occupied ? role.ActorId : fighting ? fbId : 0);
        writer.String(occupied ? role.Game.Guild.GuildName : string.Empty);
        writer.Double(occupied ? guildId : 0);
        writer.String(occupied ? ServerName : string.Empty);
        writer.Int(fbIdx);
        writer.Int(occupied ? 2 : fighting ? 1 : 0); // WastelandAbyssMapState：0 未开始、1 争夺中、2 已占领
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
    }

    /// <summary>133/42：对抗积分、已领奖位图与点赞明细（为空）。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定客户端配置。</param>
    /// <returns>正文字节。</returns>
    internal static byte[] PlayerBody(RoleInfo role, GameConfig config)
    {
        using GameByteWriter writer = new();
        writer.Int(Math.Max(0, role.Game.Counters.GetValueOrDefault(ScoreKey)));
        writer.Int(role.Game.Counters.GetValueOrDefault(KillStateKey));
        writer.Int(0);
        return writer.ToArray();
    }

    /// <summary>积分档位领奖位图，第 index 档对应第 index-1 位。</summary>
    internal const string KillStateKey = "abyss:killstate";

    /// <summary>一个积分档位：序号、门槛积分与奖励。</summary>
    /// <param name="Index">档位序号。</param><param name="Score">门槛积分。</param><param name="Rewards">奖励项。</param>
    internal sealed record ScoreTier(int Index, int Score, RewardInfo[] Rewards);

    /// <summary>
    /// 读取当前开服天数对应的积分档位表（CrossAbyssScoreRewardConfig 按 round 分表，openDay 区间包含本服开服日）。
    /// 本服 133/48 恒下发 1，因此取区间包含 1 的那一组。
    /// </summary>
    /// <param name="config">固定客户端配置。</param><param name="index">档位序号。</param>
    /// <returns>命中档位；不存在时为空。</returns>
    internal static ScoreTier? ScoreTierOf(GameConfig config, int index)
    {
        foreach (JsonProperty round in config.Table("CrossAbyssScoreRewardConfig").EnumerateObject())
        {
            if (round.Value.TryGetProperty("openDay", out JsonElement days) && days.GetArrayLength() >= 2 &&
                (days[0].GetInt32() > 1 || days[1].GetInt32() < 1))
                continue;
            if (!round.Value.TryGetProperty("score", out JsonElement scores))
                continue;
            foreach (JsonElement tier in scores.EnumerateArray())
            {
                if (!tier.TryGetProperty("index", out JsonElement idx) || idx.GetInt32() != index)
                    continue;
                int need = tier.TryGetProperty("score", out JsonElement needScore) ? needScore.GetInt32() : 0;
                RewardInfo[] rewards = tier.TryGetProperty("reward", out JsonElement reward)
                    ? RewardHelper.Read(reward) : [];
                return new ScoreTier(index, Math.Max(0, need), rewards);
            }
        }
        return null;
    }

    /// <summary>该档奖励是否已经领过。</summary>
    /// <param name="role">角色事实。</param><param name="index">档位序号。</param>
    /// <returns>已领取为真。</returns>
    internal static bool Claimed(RoleInfo role, int index)
    {
        if (index is <= 0 or > 31)
            return false;
        int state = role.Game.Counters.GetValueOrDefault(KillStateKey);
        return (state & (1 << (index - 1))) != 0;
    }

    /// <summary>133/44：行会榜按最高占领层数、积分榜按对抗积分，各一条本服记录。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定客户端配置。</param>
    /// <returns>正文字节。</returns>
    internal static byte[] RankBody(RoleInfo role, GameConfig config)
    {
        int score = Math.Max(0, role.Game.Counters.GetValueOrDefault(ScoreKey));
        int cleared = ClearedLayer(role, config);
        long guildId = role.Game.Guild.GuildId;
        int groups = (cleared > 0 ? 1 : 0) + (score > 0 ? 1 : 0);
        using GameByteWriter writer = new();
        writer.Int(groups);
        if (cleared > 0)
        {
            writer.Int(1); // WastelandAbyssRankType.guildRank
            writer.Int(1);
            writer.Double(guildId);
            writer.Int(ServerId);
            writer.String(ServerName);
            writer.Int(cleared);
            writer.String(role.Game.Guild.GuildName);
            writer.Int(0);
        }
        if (score > 0)
        {
            writer.Int(2); // WastelandAbyssRankType.scoreRank
            writer.Int(1);
            writer.Double(role.ActorId);
            writer.Int(ServerId);
            writer.String(ServerName);
            writer.Int(score);
            writer.String(role.Name);
            writer.Int(0);
        }
        writer.Int(0); // 行会形象榜：本服无需头像展示
        return writer.ToArray();
    }

    /// <summary>本服区服编号，排行字段需要一个稳定值。</summary>
    private const int ServerId = 1;

    /// <summary>已占领的最高层数；未占领任何台子时为 0。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定客户端配置。</param>
    /// <returns>1~4 或 0。</returns>
    internal static int ClearedLayer(RoleInfo role, GameConfig config)
    {
        int max = 0;
        foreach (JsonProperty layer in config.Table("CrossAbyssFbConfig").EnumerateObject())
        {
            int layerId = int.TryParse(layer.Name, out int value) ? value : 0;
            foreach (JsonProperty scene in layer.Value.EnumerateObject())
            {
                if (!scene.Value.TryGetProperty("fbId", out JsonElement fb) || !fb.TryGetInt32(out int fbId))
                    continue;
                if (role.Game.Counters.GetValueOrDefault(SceneKey(fbId)) > 0)
                    max = Math.Max(max, layerId);
            }
        }
        return max;
    }

    /// <summary>本服台子 BOSS 的生命上限，模板值（29万亿~60万亿）单人打不动。</summary>
    internal const decimal BossHpCap = 40_000_000_000m;

    /// <summary>副本号是否属于腾龙遗迹的战斗台子。</summary>
    /// <param name="config">固定客户端配置。</param><param name="instanceId">副本号。</param>
    /// <returns>属于腾龙遗迹时为真。</returns>
    internal static bool IsFightMap(GameConfig config, int instanceId)
    {
        if (instanceId <= 0)
            return false;
        foreach (JsonProperty layer in config.Table("CrossAbyssFbConfig").EnumerateObject())
        foreach (JsonProperty scene in layer.Value.EnumerateObject())
        {
            if (scene.Value.TryGetProperty("fbId", out JsonElement fb) && fb.TryGetInt32(out int fbId) &&
                fbId == instanceId)
                return true;
        }
        return false;
    }

    /// <summary>判断副本号是否属于腾龙遗迹，并给出该台 BOSS 编号。</summary>
    /// <param name="config">固定客户端配置。</param><param name="instanceId">副本号。</param>
    /// <param name="bossId">该台 BOSS 编号。</param>
    /// <returns>属于腾龙遗迹时为真。</returns>
    internal static bool MatchScene(GameConfig config, int instanceId, out int bossId)
    {
        bossId = 0;
        if (instanceId <= 0)
            return false;
        foreach (JsonProperty layer in config.Table("CrossAbyssFbConfig").EnumerateObject())
        foreach (JsonProperty scene in layer.Value.EnumerateObject())
        {
            if (!scene.Value.TryGetProperty("fbId", out JsonElement fb) || !fb.TryGetInt32(out int fbId) ||
                fbId != instanceId)
                continue;
            bossId = scene.Value.TryGetProperty("eightBossId", out JsonElement boss) &&
                boss.TryGetInt32(out int id) ? id : 0;
            return true;
        }
        return false;
    }

    /// <summary>今日剩余点赞次数。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定客户端配置。</param>
    /// <returns>剩余次数。</returns>
    internal static int WorshipLeft(RoleInfo role, GameConfig config)
    {
        int limit = config.Table("CrossAbyssBaseConfig").TryGetProperty("worshipCnt", out JsonElement value) &&
            value.TryGetInt32(out int count) ? Math.Max(0, count) : 3;
        return Math.Max(0, limit - role.Game.Counters.GetValueOrDefault(WorshipKey));
    }

    /// <summary>点赞奖励，取 CrossAbyssBaseConfig.worshipReward。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>奖励项。</returns>
    internal static RewardInfo[] WorshipReward(GameConfig config) =>
        config.Table("CrossAbyssBaseConfig").TryGetProperty("worshipReward", out JsonElement reward)
            ? RewardHelper.Read(reward) : [];
}

/// <summary>跨服活动的时间口径。</summary>
internal static class CrossPlayClock
{
    /// <summary>下一个半点的时间戳，用于给面板一个稳定的倒计时终点。</summary>
    /// <returns>Unix 秒。</returns>
    internal static int NextHalfHour()
    {
        DateTime now = DateTime.UtcNow;
        DateTime next = now.AddMinutes(30 - now.Minute % 30).AddSeconds(-now.Second);
        return (int)new DateTimeOffset(next).ToUnixTimeSeconds();
    }

    /// <summary>本地日期键，用于「每日一次」的活动结算去重。</summary>
    /// <returns>形如 2026-12-16 的键。</returns>
    internal static string TodayKey() =>
        DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}



