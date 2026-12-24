using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 招财进宝（type69，活动182；客户端 OSATarget69Panel / ActivityType69CC / ActivityType69Data / ActType69AwardWin）。
/// 规则依据 HelpInfoConfig[174]：活动期间投入 88 黄金（270085）进聚宝盆，存入时间仅持续一天；
/// 封存至活动最后一天（rewardDays=1，客户端 endDay()&lt;=1）可多倍领取黄金：
/// 1.2/1.5/2.0/2.3/2.6/3.2 倍 = 108/128/168/198/228/288 黄金 = 本金 88 + ActivityType69_1Config[182] 六档奖励 20/40/80/110/140/200。
/// 协议：ActivityType69CC.sendPush → BaseSystem.sendInts(134, 活动号) → C25/134{int id}；
/// 领奖 iActivity.sendReward(id,0) → C25/2{int id, short index=0}；
/// 回执 S25/2 = byte(1)+int(id)+short(抽中档位1..6)，客户端 ActivityType69Data.update 读 short 打开 ActType69AwardWin；
/// S25/7 正文 = int pushState + int rewardState（ActivityType69Data.init readInts(2)）。
/// </summary>
internal static class Type69Helper
{
    /// <summary>招财进宝活动编号（ActivityConfig[182]：招财进宝，3-0:0~7-0:0，timeType=0，openLevel=602）。</summary>
    public const int ActivityId = 182;

    /// <summary>C25/134 投入子协议号（ActivityType69CC.sendPush → BaseSystem.sendInts(134, id)）。</summary>
    public const int PushMessage = 134;

    /// <summary>是否为已核实的招财进宝活动（1917 为 timeType=1 绝对日期场，不在个人开服日历内，不接入）。</summary>
    public static bool IsSupported(int id) => id == ActivityId;

    private static int Int(JsonElement row, string name) => row.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int result) ? result : 0;

    private static JsonElement Config(GameConfig config, int id) =>
        config.Table("ActivityType69Config").GetProperty(id.ToString(CultureInfo.InvariantCulture));

    /// <summary>读取 ActivityType69_1Config[id] 中带奖励的有效档位并按 index 升序。</summary>
    private static JsonElement[] TierRows(GameConfig config, int id)
    {
        if (!config.Table("ActivityType69_1Config").TryGetProperty(id.ToString(CultureInfo.InvariantCulture),
                out JsonElement tiers) || tiers.ValueKind != JsonValueKind.Object)
            return [];
        return tiers.EnumerateObject().Select(pair => pair.Value)
            .Where(row => row.ValueKind == JsonValueKind.Object &&
                row.TryGetProperty("rewards", out JsonElement rewards) && rewards.ValueKind == JsonValueKind.Array &&
                rewards.GetArrayLength() > 0)
            .OrderBy(row => Int(row, "index")).ToArray();
    }

    private static RewardInfo[] DepositItems(GameConfig config, int id) =>
        Config(config, id).TryGetProperty("deposit", out JsonElement deposit) && deposit.ValueKind == JsonValueKind.Array
            ? RewardHelper.Read(deposit) : [];

    private static int PushFlag(RoleInfo role, int id) => role.Game.Counters.GetValueOrDefault($"act69:push:{id}");
    private static int RewardFlag(RoleInfo role, int id) => role.Game.Counters.GetValueOrDefault($"act69:reward:{id}");

    /// <summary>已抽中并领取的奖励档位，0 为尚未领取。</summary>
    public static int StoredTier(RoleInfo role, int id) => role.Game.Counters.GetValueOrDefault($"act69:index:{id}");

    /// <summary>对齐客户端 Dates.curDayByTimeS：当前时间与给定Unix秒的绝对差按天向上取整（最小1）。</summary>
    public static int DayDistance(long nowUnix, long pointUnix) =>
        Math.Max(1, checked((int)Math.Ceiling(Math.Abs(nowUnix - pointUnix) / 86400.0)));

    private static long NowUnix() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>编码 S25/7 type69 正文：pushState int + rewardState int。</summary>
    public static void WriteState(GameByteWriter writer, RoleInfo role, int id)
    {
        writer.Int(PushFlag(role, id) != 0 ? 1 : 0);
        writer.Int(RewardFlag(role, id) != 0 ? 1 : 0);
    }

    /// <summary>处理 C25/134 招财进宝投入：活动首日（startDay&lt;=depositDays）且未投入/未领取时扣 deposit 一次。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param><param name="id">活动编号。</param>
    public static void Push(RoleInfo role, GameConfig config, int id)
    {
        if (!IsSupported(id) || !ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("该活动尚未开放或已经结束。");
        if (PushFlag(role, id) != 0 || RewardFlag(role, id) != 0)
            throw new GameplayException("招财进宝已经投入过黄金，无法重复投入。");
        (int start, _) = ActivityHelper.Times(role, config, id);
        long now = NowUnix();
        int depositDays = Math.Max(1, Int(Config(config, id), "depositDays"));
        if (now < start || DayDistance(now, start) > depositDays)
            throw new GameplayException("招财进宝存入时间已结束。");
        RewardInfo[] deposit = DepositItems(config, id);
        if (deposit.Length == 0)
            throw new GameplayException("招财进宝存入配置缺失。");
        RewardHelper.Consume(role, config, deposit);
        role.Game.Counters[$"act69:push:{id}"] = 1;
        role.Game.Counters[$"act69:pushtime:{id}"] = checked((int)now);
        UIMessage.SendLogger($"招财进宝存入：角色{role.ActorId}（{role.Name}）活动{id}投入 " +
            string.Join("+", deposit.Select(item => $"{item.Count}×{item.Id}")) + "，pushState=1，等待活动最后1天领取。");
    }

    /// <summary>处理 C25/2 招财进宝领奖：活动最后一天（endDay&lt;=rewardDays）从配置档位随机一档，连本金一起发放。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param><param name="id">活动编号。</param>
    /// <returns>抽中的奖励档位（1..6），供 S25/2 回执与 ActType69AwardWin 展示。</returns>
    public static int Claim(RoleInfo role, GameConfig config, int id)
    {
        if (!IsSupported(id) || !ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("该活动尚未开放或已经结束。");
        if (RewardFlag(role, id) != 0)
            throw new GameplayException("招财进宝奖励已经领取。");
        if (PushFlag(role, id) == 0)
            throw new GameplayException("尚未投入黄金，无法领取招财进宝奖励。");
        (_, int end) = ActivityHelper.Times(role, config, id);
        long now = NowUnix();
        int rewardDays = Math.Max(1, Int(Config(config, id), "rewardDays"));
        if (DayDistance(now, end) > rewardDays)
            throw new GameplayException("未到领取时间。");
        JsonElement[] tiers = TierRows(config, id);
        if (tiers.Length == 0)
            throw new GameplayException("招财进宝奖励档位配置缺失。");
        JsonElement tier = tiers[RandomNumberGenerator.GetInt32(tiers.Length)];
        int tierIndex = Int(tier, "index");
        RewardInfo[] tierRewards = RewardHelper.Read(tier.GetProperty("rewards"));
        RewardInfo[] deposit = DepositItems(config, id);
        if (deposit.Length == 0)
            throw new GameplayException("招财进宝本金配置缺失。");
        // 对齐 HelpInfoConfig[174]：领取倍率 1.2~3.2 倍，即返还本金 88 + 档位奖励 20/40/80/110/140/200 = 108..288 黄金。
        RewardInfo[] payout = [.. deposit, .. tierRewards];
        RewardHelper.Apply(role, config, payout);
        role.Game.Counters[$"act69:index:{id}"] = tierIndex;
        role.Game.Counters[$"act69:reward:{id}"] = 1;
        role.Game.Counters[$"act69:rewardtime:{id}"] = checked((int)now);
        UIMessage.SendLogger($"招财进宝领取：角色{role.ActorId}（{role.Name}）活动{id}抽中第{tierIndex}档（档位奖励 " +
            string.Join("+", tierRewards.Select(item => $"{item.Count}×{item.Id}")) + "），连本金共发放 " +
            string.Join("+", payout.Select(item => $"{item.Count}×{item.Id}")) + "，rewardState=1。");
        return tierIndex;
    }

    /// <summary>只读诊断：招财进宝配置/档位/规则/协议契约与个人开服第4天活动核对静态结果，不写角色数据。</summary>
    public static object Status(GameConfig config)
    {
        JsonElement cfg = Config(config, ActivityId);
        JsonElement btn = config.Table("ActivityBtnConfig").GetProperty(ActivityId.ToString(CultureInfo.InvariantCulture));
        JsonElement ac = config.Table("ActivityConfig").GetProperty(ActivityId.ToString(CultureInfo.InvariantCulture));
        RewardInfo[] deposit = DepositItems(config, ActivityId);
        int depositSum = deposit.Sum(item => (int)item.Count);
        object[] tiers = TierRows(config, ActivityId).Select(row =>
        {
            int index = Int(row, "index");
            RewardInfo[] rewards = RewardHelper.Read(row.GetProperty("rewards"));
            long rewardGold = rewards.Sum(item => item.Count);
            return (object)new
            {
                index,
                eff = row.TryGetProperty("eff", out JsonElement eff) ? eff.GetString() : "",
                rewards = rewards.Select(item => new { item.Type, item.Id, item.Count }).ToArray(),
                rewardGold,
                payoutGold = depositSum + rewardGold,
                multiple = depositSum > 0 ? Math.Round((depositSum + rewardGold) / (double)depositSum, 2) : 0
            };
        }).ToArray();
        string helpText = config.Table("HelpInfoConfig").TryGetProperty("174", out JsonElement help) &&
            help.TryGetProperty("text", out JsonElement helpVal) ? helpVal.GetString() ?? "" : "";
        int[] day4 = config.Table("CalendarOpenDayConfig").GetProperty("4").GetProperty("dayList")
            .EnumerateArray().Select(value => value.GetInt32()).ToArray();
        object ActivityRow(int id)
        {
            bool exists = config.Table("ActivityConfig").TryGetProperty(id.ToString(CultureInfo.InvariantCulture),
                out JsonElement row) && row.ValueKind == JsonValueKind.Object;
            return new
            {
                id,
                tabName = exists && row.TryGetProperty("tabName", out JsonElement name) ? name.GetString() : "",
                activityType = exists ? Int(row, "activityType") : -1,
                startTime = exists ? row.GetProperty("startTime").GetString() : "",
                endTime = exists ? row.GetProperty("endTime").GetString() : "",
                supportedLocally = ActivityHelper.SupportedIds.Contains(id)
            };
        }
        return new
        {
            implemented = true,
            activityId = ActivityId,
            activityType = 69,
            config = new
            {
                depositDays = Int(cfg, "depositDays"),
                rewardDays = Int(cfg, "rewardDays"),
                linkId = Int(cfg, "linkId"),
                desc = cfg.TryGetProperty("desc", out JsonElement desc) ? desc.GetString() : "",
                adImg = cfg.TryGetProperty("adImg", out JsonElement adImg) ? adImg.GetString() : "",
                deposit = deposit.Select(item => new { item.Type, item.Id, item.Count }).ToArray(),
                depositSumGold = depositSum
            },
            button = new
            {
                classify = Int(btn, "classify"),
                sort = Int(btn, "sort"),
                openLevel = Int(btn, "openLevel"),
                activityHide = Int(btn, "activityHide"),
                helpId = Int(btn, "helpId"),
                tableName = btn.TryGetProperty("tableName", out JsonElement tableName) ? tableName.GetString() : "",
                title = btn.TryGetProperty("title", out JsonElement title) ? title.GetString() : ""
            },
            activity = new
            {
                tabName = ac.GetProperty("tabName").GetString(),
                timeType = Int(ac, "timeType"),
                startTime = ac.GetProperty("startTime").GetString(),
                endTime = ac.GetProperty("endTime").GetString(),
                openLevel = Int(ac, "openLevel")
            },
            tiers,
            tierCount = tiers.Length,
            randomMode = "配置无权重字段；服务端 RandomNumberGenerator 从 ActivityType69_1Config 有效档位中等概率抽取一档，并持久化档位/状态于角色 Counters act69:*。",
            helpText,
            clientContract = new
            {
                dataCls = "ActivityType69Data.init: readInts(2) → pushState, rewardState; pullEndTime = startTime + 86400*depositDays; getCanPush = !pushState && !rewardState && startDay()<=depositDays && iBag.isConsumeEnough(deposit); getCanReward = pushState && !rewardState && endDay()<=rewardDays; startDay/endDay = Dates.curDayByTimeS(start/end) = ceil(|serverTime - t|/86400)",
                panel = "OSATarget69Panel(ActType69Skin)：btn_push 投入 → ActivityType69CC.sendPush(id) → BaseSystem.sendInts(134,id) → C25/134{int id}；btn_reward 领取 → iActivity.sendReward(id,0) → C25/2{int id, short 0}；lblLink → GainItemConfig[1458] 黄金充值引导",
                awardWin = "ActType69AwardWin(ActType69AwardWinSkin)：展示 ActivityType69Config[id].deposit + ActivityType69_1Config[id][tier].rewards",
                serverToClient = "S25/2 = byte success(1) + int id + short tier(1..6) → ActivityType69Data.update 读 short 打开 ActType69AwardWin；S25/7 正文 pushState int + rewardState int → ActivityType69Data.init/updateView 刷新红点/倒计时",
                helpId = 174
            },
            rules = new
            {
                open = "ActivityHelper.IsOpen(182)：SupportedIds 含182 + OpenSystems 含602 + 个人日历 [start=建角日+3天0点, end=建角日+7天0点)",
                deposit = "C25/134：活动进行中且 startDay<=depositDays(1) 且未投入/未领取，扣 deposit 88 个 270085(黄金) 一次，pushState=1",
                claim = "C25/2 index=0：活动进行中且 pushState=1 且 rewardState=0 且 endDay<=rewardDays(1)（活动结束前最后24小时，即封存3天后），随机一档发放 本金88+档位奖励20..200 黄金（总108..288）",
                idempotent = "再次投入或领取由服务端拒绝；档位与状态保存于角色 Counters act69:*（随角色存档持久化）"
            },
            day4Alignment = new
            {
                calendarDay4HasShaCheng2 = day4.Contains(2),
                calendarDay4 = day4,
                activities = new[]
                {
                    ActivityRow(182), ActivityRow(578), ActivityRow(1302), ActivityRow(373),
                    ActivityRow(828), ActivityRow(1187), ActivityRow(1188), ActivityRow(1189)
                },
                note = "1187/1188/1189 配置 endTime=3-0:0，个人第4天已过窗口（1188 本地已支持但不再开放）；578/1302 本地已支持且第4天开放；182 本地已支持（r119）；373 本地按配置3-0:0~10-0:0 开放，线上当日 activityData 缺失待后续核对；828(type71 合服预告) 已于 r129 接入（3-0:0~5-0:0 个人第3~4天，本地配置完整），线上当日因无合服计划未下发。"
            }
        };
    }
}
