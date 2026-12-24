using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>
/// 龙渊会武（客户端 Fight1V1CC，系统号 92）的实战化：原版是跨服 1v1 匹配，
/// 本服只有一个区也没有真人对手，所以把擂台做成“单人对镜像擂台主”：
/// 进入等待场 242001 → 开始匹配（92/3）→ 送进战斗场 242002 并与擂台主交手 →
/// 打完用 92/4 结算，胜/败按 WuShuangYanWuBaseConfig.winreward / losereward 真发奖。
/// 正文一律是客户端自定义二进制（readInt/readInts/readString），不是 Protobuf。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>龙渊会武的等待副本与战斗副本（WuShuangYanWuBaseConfig.waitfubenid / battlefubenid）。</summary>
    private const int Fight1V1WaitFbId = 242001;
    private const int Fight1V1BattleFbId = 242002;

    /// <summary>擂台主的怪物编号，用沙城宫廷法师的模板，血量在 SpawnHp 里按擂台口径压到可打。</summary>
    private const int Fight1V1OpponentMonster = 343003;

    /// <summary>面板上显示的对手名（92/9 正文），不写就是“轮空”。</summary>
    private const string Fight1V1OpponentName = "龙渊擂台主";

    /// <summary>当天已打完的标记与胜场计数键。</summary>
    private const string Fight1V1SettledKey = "f1v1:settled";    private const string Fight1V1WinKey = "f1v1:win";
    private const string Fight1V1LoseKey = "f1v1:lose";
    private const string Fight1V1OpponentDeadKey = "f1v1:opponent";
    /// <summary>本场编号与「已结算到第几场」：擂台主死后会持续挨打，靠它只结算一次。</summary>
    private const string Fight1V1RoundKey = "f1v1:round";
    private const string Fight1V1SettledRoundKey = "f1v1:settled-round";

    /// <summary>绑定龙渊会武的进入等待场、战斗时间窗、结果播报三条链路。</summary>
    private void RegisterFight1V1ArenaHandlers()
    {
        // 92/1 sendEnterWaitFb：面板「进入」→ 进等待场并把人配到擂台；
        // 92/3 sendRankMsg：只回战斗时间窗（排行榜/战斗面板打开时都会问，不能在这里换图）；
        // 92/4 sendRequestReach：面板打开时拉结果，只有真有未播报的结果才回，否则静默。
        RegisterBinary(Fight1V1SystemId, 1, EnterFight1V1WaitAsync);
        RegisterBinary(Fight1V1SystemId, 3, SendFight1V1WindowAsync);
        RegisterBinary(Fight1V1SystemId, 4, SettleFight1V1Async);
    }

    /// <summary>进入等待场：把人送进 242001，回等待信息，并立刻配好对手送进擂台 242002。</summary>
    /// <param name="session">当前会话。</param>
    /// <param name="body">92/1 正文（空）。</param>
    /// <returns>入图与回推完成的任务。</returns>
    private async Task EnterFight1V1WaitAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        // 不再先绕等待场（两次连续换图客户端会卡在读条），直接给等待信息 + 配对手进擂台。
        await SendFight1V1WaitInfoAsync(session, 1);
        await StartFight1V1MatchAsync(session);
    }

    /// <summary>清掉本角色上一场遗留的擂台实体，让进图时按全新一场重建擂台主。</summary>
    /// <param name="ownerActorId">擂台场景归属角色。</param>
    private void ResetFight1V1Arena(long ownerActorId)
    {
        if (!monsters.TryRemove((Fight1V1BattleFbId, Fight1V1BattleFbId, ownerActorId),
                out List<MonsterInfo>? list))
            return;
        foreach (MonsterInfo monster in list)
            foreach (GroundItemInfo item in monster.Drops.ToArray())
                RemoveGroundItem(item.Uid);
        UIMessage.SendLogger($"龙渊会武：重建擂台实体，清掉上一场 {list.Count} 只。");
    }

    /// <summary>战斗时间窗：92/3 的正文是两个 int（开打时刻、结束时刻）。</summary>
    /// <param name="session">当前会话。</param>
    /// <param name="body">92/3 正文。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendFight1V1WindowAsync(ClientSession session, byte[] body)
    {
        int battleSeconds = ConfigInt("WuShuangYanWuBaseConfig", "battletime", 60);
        int waitSeconds = ConfigInt("WuShuangYanWuBaseConfig", "waitfaittime", 3);
        int now = (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return SendAsync(session, Fight1V1SystemId, 3,
            CrossPlayHelper.Ints(now + waitSeconds, now + waitSeconds + battleSeconds));
    }

    /// <summary>把人配到擂台：先推对手信息，再送进 242002，最后补一次战斗时间窗让客户端读秒。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>入图与回推完成的任务。</returns>
    private async Task StartFight1V1MatchAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        int battleSeconds = ConfigInt("WuShuangYanWuBaseConfig", "battletime", 60);
        int waitSeconds = ConfigInt("WuShuangYanWuBaseConfig", "waitfaittime", 3);
        int now = (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        // 92/9 是「对手信息」：面板上的名字默认显示“轮空”，只有这条到了才会换成真实对手。
        using (GameByteWriter writer = new())
        {
            writer.String(Fight1V1OpponentName);
            writer.Int(1);
            writer.Int(0);
            await SendAsync(session, Fight1V1SystemId, 9, writer.ToArray());
        }
        // 场次号与“本场还没结算”必须走候选提交，直接改 role.Game.Counters 会被下一次读档覆盖，
        // 之前就是因此场上号永远读到 0、每点一次面板又弹一次“胜利”。
        role = await CommitGameplayAsync(session, candidate =>
        {
            candidate.Game.Counters[Fight1V1OpponentDeadKey] = 0;
            candidate.Game.Counters[Fight1V1RoundKey] =
                candidate.Game.Counters.GetValueOrDefault(Fight1V1RoundKey) + 1;
        }, notify: false);
        UIMessage.SendLogger($"龙渊会武：进入第{(int)role.Game.Counters.GetValueOrDefault(Fight1V1RoundKey)}场。");
        // 已经在擂台里（结果窗关掉后又点进入）：先回等待场再进，否则同图换图会被当成原地不动，
        // 客户端既不重新加载场景也收不到新怪物，表现就是“匹配到擂台主但进不去战斗空间”。
        if (role.InstanceId == Fight1V1BattleFbId)
        {
            SceneInfo back = config.GetMap(Fight1V1WaitFbId, Fight1V1WaitFbId);
            await TransferSceneAsync(session, back, false, MapEntryHelper.RandomEntry(back));
            await Task.Delay(700);
        }
        // 擂台是「一场一次」的实体：上一场的擂台主已经倒地且 respawn=0，不重建就永远看不到人。
        ResetFight1V1Arena(SceneOwnerActorId(role));
        SceneInfo battle = config.GetMap(Fight1V1BattleFbId, Fight1V1BattleFbId);
        (int x, int y) = MapEntryHelper.RandomEntry(battle);
        await TransferSceneAsync(session, battle, false, (x, y));
        await SendFight1V1PositionAsync(session);
        // 进到擂台后再回战斗时间窗，客户端在 Fight1V1Fight 里才会弹战斗开始读秒。
        await SendAsync(session, Fight1V1SystemId, 3,
            CrossPlayHelper.Ints(now + waitSeconds, now + waitSeconds + battleSeconds));
        UIMessage.SendLogger($"龙渊会武：已配对手 {Fight1V1OpponentName}，送进擂台 {x},{y}。");
    }

    /// <summary>结算：擂台主被打死算胜、角色自己倒了算负，首次结算按配置发奖，重复请求只回同一结果。</summary>
    /// <param name="session">当前会话。</param>
    /// <param name="body">92/4 正文（空）。</param>
    /// <returns>结算与回推完成的任务。</returns>
    private async Task SettleFight1V1Async(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        int round = (int)role.Game.Counters.GetValueOrDefault(Fight1V1RoundKey);
        int settledRound = (int)role.Game.Counters.GetValueOrDefault(Fight1V1SettledRoundKey);
        // 一场只结算一次：擂台主倒地后客户端还会继续挥砍，击杀回调和面板拉取都会再来，
        // 不挡住就会反复弹“胜利”并把人踢出擂台。
        if (round > 0 && settledRound >= round)
            return;
        bool opponentDead = role.Game.Counters.GetValueOrDefault(Fight1V1OpponentDeadKey) > 0;
        bool inArena = role.InstanceId == Fight1V1BattleFbId;
        // 必须人还在擂台上才算本场结果：面板打开时会问一次 92/4，若在城里也回包，
        // 上一局残留的“擂台主已倒”就会立刻弹成“你赢了”。
        if (!inArena || (!opponentDead && role.Hp > 0))
        {
            // 没打完必须静默，一旦回包客户端就会直接弹结果窗。
            return;
        }
        bool win = opponentDead;
        int result = win ? 1 : 0;
        string otherName = Fight1V1OpponentName;
        string winKey = win ? Fight1V1WinKey : Fight1V1LoseKey;
        string settleKey = $"{Fight1V1SettledKey}:{CrossPlayClock.TodayKey()}";
        IReadOnlyList<RewardInfo> rewards = Fight1V1AwardHelper.BaseRewards(config, win ? "winreward" : "losereward");
        // 计数、发奖、封盘必须写在同一个候选提交里：直接改 role.Game.Counters 不落库，下一次读档就回到旧值。
        role = await CommitGameplayAsync(session, candidate =>
        {
            candidate.Game.Counters[winKey] = candidate.Game.Counters.GetValueOrDefault(winKey) + 1;
            candidate.Game.Counters[settleKey] = 1;
            candidate.Game.Counters[Fight1V1OpponentDeadKey] = 0;
            candidate.Game.Counters[Fight1V1SettledRoundKey] = round;
            if (rewards.Count > 0)
                RewardHelper.Apply(candidate, config, rewards);
        });
        UIMessage.SendLogger($"龙渊会武：第{round}场结算 {(win ? "胜" : "负")}（胜{(int)role.Game.Counters.GetValueOrDefault(Fight1V1WinKey)}/负{(int)role.Game.Counters.GetValueOrDefault(Fight1V1LoseKey)}）。");
        using (GameByteWriter writer = new())
        {
            writer.Int(result);
            writer.String(otherName);
            await SendAsync(session, Fight1V1SystemId, 4, writer.ToArray());
        }
        // 结算后立刻把活动进度（参与场次/获胜场次/领奖位图）推给面板。
        await SendFight1V1TotalOrClaimAsync(session, []);
        // 这里不能再把人传走：结果窗一关客户端就会补发 92/1，两边同时换图会把人留在等待场，
        // 表现就是“匹配到擂台主但进不去战斗”。人留在空擂台，下次 92/1 会先回等待场再进。
    }

    /// <summary>回等待信息：92/1 的正文是三个 int（匹配标记、已开打标记、活动结束时刻）。</summary>
    /// <param name="session">当前会话。</param>
    /// <param name="matchSign">匹配标记。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendFight1V1WaitInfoAsync(ClientSession session, int matchSign) =>
        SendAsync(session, Fight1V1SystemId, 1, CrossPlayHelper.Ints(matchSign, 0, CrossPlayClock.NextHalfHour()));

    /// <summary>读一个整型配置项，缺失时用默认值。</summary>
    /// <param name="table">配置表名。</param>
    /// <param name="field">字段名。</param>
    /// <param name="fallback">默认值。</param>
    /// <returns>配置值。</returns>
    private int ConfigInt(string table, string field, int fallback) =>
        config.Table(table).TryGetProperty(field, out System.Text.Json.JsonElement value) &&
        value.ValueKind == System.Text.Json.JsonValueKind.Number ? value.GetInt32() : fallback;
}

/// <summary>龙渊会武擂台（242002）的刷怪与击杀口径。</summary>
internal static class Fight1V1ArenaHelper
{
    /// <summary>擂台主血量上限：单角色三十秒左右能砍掉。</summary>
    public const decimal OpponentHp = 1_500_000m;

    /// <summary>该场景是否是龙渊会武擂台。</summary>
    /// <param name="instanceId">副本号。</param>
    /// <returns>是擂台返回 true。</returns>
    public static bool IsArena(int instanceId) => instanceId == 242002;

    /// <summary>擂台主怪物编号与击杀标记键，供刷怪与击杀回调共用。</summary>
    public const int OpponentMonster = 343003;
    public const string OpponentDeadKey = "f1v1:opponent";

    /// <summary>擂台刷怪：每个进场角色一只擂台主，位置按场景随机可通行点。</summary>
    /// <param name="map">擂台场景。</param>
    /// <returns>刷新点列表。</returns>
    public static List<MonsterSpawn> Spawns(SceneInfo map)
    {
        (int x, int y) = MapEntryHelper.RandomEntry(map);
        return
        [
            new MonsterSpawn(OpponentMonster, x, y, 0)
            {
                Key = "f1v1:opponent",
                Source = "WuShuangYanWuBaseConfig/battlefubenid",
                SourceKind = "client-config",
                Count = 1,
                RespawnSeconds = 0
            }
        ];
    }
}

/// <summary>龙渊会武的奖励取值：单场胜负奖来自 WuShuangYanWuBaseConfig，档位奖来自 WuShuangYanWuRewardConfig。</summary>
internal static class Fight1V1AwardHelper
{
    /// <summary>取单场胜负奖励数组。</summary>
    /// <param name="config">固定配置。</param>
    /// <param name="field">winreward 或 losereward。</param>
    /// <returns>奖励列表，缺失时为空。</returns>
    public static IReadOnlyList<RewardInfo> BaseRewards(GameConfig config, string field) =>
        config.Table("WuShuangYanWuBaseConfig").TryGetProperty(field, out System.Text.Json.JsonElement array) &&
        array.ValueKind == System.Text.Json.JsonValueKind.Array
            ? RewardHelper.Read(array)
            : [];

    /// <summary>取 (type,index) 档位奖励。</summary>
    /// <param name="config">固定配置。</param>
    /// <param name="type">奖励类型 1 参与场次 / 2 获胜场次。</param>
    /// <param name="index">档位序号。</param>
    /// <returns>奖励列表，缺失时为空。</returns>
    public static IReadOnlyList<RewardInfo> Rewards(GameConfig config, int type, int index)
    {
        System.Text.Json.JsonElement table = config.Table("WuShuangYanWuRewardConfig");
        if (!table.TryGetProperty(type.ToString(System.Globalization.CultureInfo.InvariantCulture),
                out System.Text.Json.JsonElement group) ||
            !group.TryGetProperty(index.ToString(System.Globalization.CultureInfo.InvariantCulture),
                out System.Text.Json.JsonElement tier) ||
            !tier.TryGetProperty("rewards", out System.Text.Json.JsonElement array) ||
            array.ValueKind != System.Text.Json.JsonValueKind.Array)
            return [];
        return RewardHelper.Read(array);
    }
}

