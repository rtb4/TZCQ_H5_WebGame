using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 开服第5天 火龙任务（活动81/type7，客户端 OSATarget7Panel11 / ActivityType7Data / ActivityType7CC）：
/// ActivityConfig[81]=火龙任务/timeType=3/4-0:0~5-7/openLevel=602/activityType=7/pageSkin=ActType7Panel11Skin；
/// ActivityBtnConfig[81]=type7/classify142/sort1/related82/clsStr=OSATarget7Panel11/activityHide=0；
/// ActivityType7Config[81] 17档：1..4 累计登录(type237 target1..4)、5..9 盘古地图杀怪(type361 target1000/2000/4000/6000/10000，
/// param [[39041,39101],[39401,39445]])、10..15 剑神密藏抽奖(type357 target100/200/500/1000/2000/4888)、
/// 16 购买其中3个礼包(type353 target3 param 82001..82004=关联活动82第1..4档)、17 完成全部任务(type238 target16 param 81001..81016)。
/// 关联活动82（ActivityConfig[82] 火龙任务礼包/timeType=3/4-0:0~5-7/activityType=2；无 ActivityBtnConfig，客户端经
/// ActivityRelatedIdConfig[82]={related:81,aId:82} 请求数据；OSATarget7Panel11.getListData 合并 ActivityType2Config[82]
/// showGroup=1 的4档：档1 payId=313 直购，档2..4 消耗灵符33×1880000/2880000/4880000，count=1）。
/// 协议：S25/7 type7 正文 = isUnlockCostReward(int) + count(int) + 每档(index,num,rewardBits,totNum=-1,isTaskFinsh) + score + scoreState；
/// 领奖 C25/2{int 81, short index, short 0, int 1}，回执 S25/2=byte(1)+int(81)+short(index)，随后重推 S25/7。
/// 线上 9377 day5 只读抓包（2026-12-22 00:22 +08）：act81 exists/open=true、startTime=1797868800/endTime=1798300800（5天）、
/// 初始 listData index1 num=1/isTaskFinsh=1、index2..4 num=1/isTaskFinsh=0、index5..17 num=0；act82 exists=true/open=false、
/// lifetimeBuyData/dailyData=[null,0,0,0,0]、openIds 不含82。
/// </summary>
internal static class FireDragonTaskHelper
{
    /// <summary>火龙任务活动号（ActivityConfig[81].activityType=7）。</summary>
    public const int ActivityId = 81;

    /// <summary>关联火龙任务礼包活动号（ActivityConfig[82].activityType=2，无按钮入口，内嵌 81 面板 group1）。</summary>
    public const int RelatedGiftId = 82;

    private const int TargetType = 7;
    private const int StartDayOffset = 4; // 4-0:0：个人开服第5天00:00
    private const int WindowDays = 5;     // 5-7：持续5天（个人第5~9天），线上 day5 窗口 432000s
    private const string LoginMaskKey = "fire-task:81:loginDays";
    private const string KillKey = "81:kills";
    private const string DrawKey = "81:draws";
    private const string GiftProgressKey = "81:giftPurchases";

    /// <summary>是否由本模块负责火龙任务活动。</summary>
    public static bool IsSupported(int id) => id == ActivityId;

    private static int Int(JsonElement row, string name) => row.ValueKind == JsonValueKind.Object &&
        row.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out int result) ? result : 0;

    private static string String(JsonElement row, string name) => row.ValueKind == JsonValueKind.Object &&
        row.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? "" : "";

    private static JsonElement Entries(GameConfig config) =>
        config.Table("ActivityType7Config").GetProperty(ActivityId.ToString(CultureInfo.InvariantCulture));

    private static JsonElement[] OrderedRules(GameConfig config) => Entries(config).EnumerateObject()
        .Select(pair => pair.Value).OrderBy(rule => Int(rule, "index")).ToArray();

    /// <summary>严格校验 81/82 配置形状与17档任务类型，避免配置漂移时静默按默认值运行。</summary>
    private static void ValidateConfig(GameConfig config)
    {
        JsonElement ac = config.Table("ActivityConfig").GetProperty(ActivityId.ToString(CultureInfo.InvariantCulture));
        if (Int(ac, "activityType") != TargetType || Int(ac, "timeType") != 3 ||
            String(ac, "startTime") != "4-0:0" || String(ac, "endTime") != "5-7" || Int(ac, "openLevel") != 602)
            throw new InvalidDataException("火龙任务活动配置无效。");
        JsonElement btn = config.Table("ActivityBtnConfig").GetProperty(ActivityId.ToString(CultureInfo.InvariantCulture));
        if (Int(btn, "type") != TargetType || Int(btn, "related") != RelatedGiftId ||
            String(btn, "clsStr") != "OSATarget7Panel11")
            throw new InvalidDataException("火龙任务按钮配置无效。");
        JsonElement[] rules = OrderedRules(config);
        if (rules.Length != 17)
            throw new InvalidDataException("火龙任务档位数量无效。");
        for (int position = 0; position < rules.Length; position++)
        {
            JsonElement rule = rules[position];
            if (Int(rule, "index") != position + 1 || Int(rule, "id") != ActivityId ||
                Int(rule, "target") <= 0 || !rule.TryGetProperty("reward", out JsonElement reward) ||
                reward.ValueKind != JsonValueKind.Array || reward.GetArrayLength() == 0)
                throw new InvalidDataException("火龙任务档位结构无效。");
            if (Int(rule, "type") is not (237 or 361 or 357 or 353 or 238))
                throw new InvalidDataException("火龙任务档位类型未适配。");
        }
        JsonElement gift = config.Table("ActivityConfig").GetProperty(RelatedGiftId.ToString(CultureInfo.InvariantCulture));
        if (Int(gift, "activityType") != 2 || Int(gift, "timeType") != 3)
            throw new InvalidDataException("火龙任务礼包配置无效。");
        if (!config.Table("ActivityType2Config").TryGetProperty(RelatedGiftId.ToString(CultureInfo.InvariantCulture),
                out JsonElement tiers) || tiers.ValueKind != JsonValueKind.Object || tiers.EnumerateObject().Count() != 4)
            throw new InvalidDataException("火龙任务礼包档位配置无效。");
    }

    /// <summary>个人开服第5天00:00至第10天00:00，共5个完整个人日窗口（与线上 day5 act81/act82 432000s 同型）。</summary>
    public static (int Start, int End) Times(RoleInfo role, GameConfig config)
    {
        ValidateConfig(config);
        DateTimeOffset personal = role.PersonalOpenTime;
        DateTimeOffset origin = new(personal.Date, personal.Offset);
        return (checked((int)origin.AddDays(StartDayOffset).ToUnixTimeSeconds()),
            checked((int)origin.AddDays(StartDayOffset + WindowDays).ToUnixTimeSeconds()));
    }

    /// <summary>真人成功入游时按个人开服日登记一次窗口内登录事实，同日重登幂等（对齐 19 的登录天数口径）。</summary>
    public static void OnRealLogin(RoleInfo role, GameConfig config)
    {
        ValidateConfig(config);
        int index = role.PersonalOpenDay - (StartDayOffset + 1);
        if (index < 0 || index >= WindowDays) return;
        Dictionary<string, int> progress = role.Game.Activities.Progress;
        progress[LoginMaskKey] = progress.GetValueOrDefault(LoginMaskKey) | (1 << index);
    }

    /// <summary>活动窗口内已登录的不同个人日数量，最多5天。</summary>
    public static int LoginDays(RoleInfo role, GameConfig config)
    {
        ValidateConfig(config);
        int mask = role.Game.Activities.Progress.GetValueOrDefault(LoginMaskKey) & ((1 << WindowDays) - 1);
        return BitOperations.PopCount((uint)mask);
    }

    /// <summary>盘古地图杀怪累计（param 区间怪物），上限10000，由真实 monster-kill 事件推进。</summary>
    public static int KillCount(RoleInfo role, GameConfig config) =>
        Math.Min(10000, Math.Max(0, role.Game.Activities.Progress.GetValueOrDefault(KillKey)));

    /// <summary>剑神密藏抽奖累计次数（预留 Progress 81:draws；本地剑神密藏系统678未接入时保持0）。</summary>
    public static int DrawCount(RoleInfo role) => Math.Max(0, role.Game.Activities.Progress.GetValueOrDefault(DrawKey));

    /// <summary>已购买的火龙任务礼包档数（统计 param 82001..82004 对应活动82第1..4档累计购买达标数）。</summary>
    public static int PurchasedGiftCount(RoleInfo role, GameConfig config, JsonElement rule)
    {
        if (!rule.TryGetProperty("param", out JsonElement param) || param.ValueKind != JsonValueKind.Array)
            return 0;
        int count = 0;
        foreach (JsonElement entry in param.EnumerateArray())
        {
            if (!entry.TryGetInt32(out int encoded) || encoded / 1000 != RelatedGiftId)
                continue;
            int index = encoded % 1000;
            if (index <= 0 || !config.Table("ActivityType2Config").TryGetProperty(
                    RelatedGiftId.ToString(CultureInfo.InvariantCulture), out JsonElement tiers) ||
                !tiers.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement tier))
                continue;
            int limit = Int(tier, "count");
            if (limit <= 0) limit = 1;
            if (role.Game.Activities.Progress.GetValueOrDefault($"{RelatedGiftId}:{index}:total") >= limit)
                count++;
        }
        return count;
    }

    /// <summary>完成全部任务（type238）：按 param 81001..81016 对应前16档已领取数量计数（与 62 的完成全部目标口径一致）。</summary>
    public static int CompletedTaskCount(RoleInfo role, JsonElement rule)
    {
        if (!rule.TryGetProperty("param", out JsonElement param) || param.ValueKind != JsonValueKind.Array)
            return 0;
        int count = 0;
        foreach (JsonElement entry in param.EnumerateArray())
        {
            if (!entry.TryGetInt32(out int encoded) || encoded / 1000 != ActivityId)
                continue;
            int index = encoded % 1000;
            if (index > 0 && index != Int(rule, "index") &&
                role.Game.Activities.Claimed.Contains(ActivityHelper.Key(ActivityId, index)))
                count++;
        }
        return count;
    }

    private static int RawProgress(RoleInfo role, GameConfig config, JsonElement rule)
    {
        return Int(rule, "type") switch
        {
            237 => LoginDays(role, config),
            361 => KillCount(role, config),
            357 => DrawCount(role),
            353 => PurchasedGiftCount(role, config, rule),
            238 => CompletedTaskCount(role, rule),
            _ => throw new InvalidDataException("火龙任务档位类型未适配。")
        };
    }

    /// <summary>真实击杀事件推进盘古地图杀怪进度（仅活动窗口内，param 区间匹配）。</summary>
    public static void OnMonsterKill(RoleInfo role, GameConfig config, GameplayEvent gameEvent)
    {
        if (gameEvent.Kind != "monster-kill" || gameEvent.Count <= 0)
            return;
        if (!ActivityHelper.IsOpen(role, config, ActivityId))
            return;
        bool matched = false;
        int cap = 0;
        foreach (JsonElement rule in OrderedRules(config))
        {
            if (Int(rule, "type") != 361)
                continue;
            int target = Int(rule, "target");
            if (target > cap) cap = target;
            if (matched || !rule.TryGetProperty("param", out JsonElement ranges) || ranges.ValueKind != JsonValueKind.Array)
                continue;
            foreach (JsonElement range in ranges.EnumerateArray())
            {
                if (range.ValueKind == JsonValueKind.Array && range.GetArrayLength() >= 2 &&
                    range[0].TryGetInt32(out int low) && range[1].TryGetInt32(out int high) &&
                    gameEvent.Id >= low && gameEvent.Id <= high)
                {
                    matched = true;
                    break;
                }
            }
        }
        if (!matched || cap <= 0)
            return;
        Dictionary<string, int> progress = role.Game.Activities.Progress;
        int previous = Math.Max(0, progress.GetValueOrDefault(KillKey));
        progress[KillKey] = (int)Math.Min(cap, (long)previous + gameEvent.Count);
    }

    /// <summary>礼包购买后同步 81 进度触发键，使 SendActivityChangesAsync 自动重推 81 面板（第16/17档）。</summary>
    public static void SyncGiftProgressKey(RoleInfo role, GameConfig config)
    {
        JsonElement entries = Entries(config);
        JsonElement rule = entries.EnumerateObject().Select(pair => pair.Value)
            .First(item => Int(item, "type") == 353);
        role.Game.Activities.Progress[GiftProgressKey] = PurchasedGiftCount(role, config, rule);
    }

    /// <summary>拒绝未开放或已过窗口的领取请求。</summary>
    private static void RequireOpen(RoleInfo role, GameConfig config)
    {
        if (!ActivityHelper.IsOpen(role, config, ActivityId))
            throw new GameplayException("火龙任务活动尚未开放或已经结束。");
    }

    /// <summary>领取已达成的任务档位，每档仅一次并写入标准已领取键。</summary>
    public static void ClaimTarget(RoleInfo role, GameConfig config, int index)
    {
        RequireOpen(role, config);
        ValidateConfig(config);
        JsonElement entries = Entries(config);
        if (!entries.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement rule) ||
            rule.ValueKind != JsonValueKind.Object)
            throw new GameplayException("火龙任务档位不存在。");
        string key = ActivityHelper.Key(ActivityId, index);
        if (role.Game.Activities.Claimed.Contains(key))
            throw new GameplayException("火龙任务奖励已经领取。");
        int target = Int(rule, "target");
        int progress = Math.Min(target, Math.Max(0, RawProgress(role, config, rule)));
        if (progress < target)
            throw new GameplayException("火龙任务尚未完成或奖励已经领取。");
        RewardInfo[] rewards = RewardHelper.Read(rule.GetProperty("reward"));
        RewardHelper.Apply(role, config, rewards);
        role.Game.Activities.Claimed.Add(key);
        UIMessage.SendLogger($"火龙任务领取：角色{role.ActorId}（{role.Name}）活动{ActivityId}第{index}档（{String(rule, "name")}），获得 " +
            string.Join("+", rewards.Select(item => $"{item.Count}×{item.Id}(type{item.Type})")) + "。");
    }

    /// <summary>编码 S25/7 type7 正文：isUnlockCostReward + 档位数 + 每档(index,进度,领取位,总次数-1,完成位) + score/scoreState。</summary>
    public static short WriteState(RoleInfo role, GameConfig config, GameByteWriter data)
    {
        ValidateConfig(config);
        JsonElement[] ordered = OrderedRules(config);
        data.Int(0); // isUnlockCostReward
        data.Int(ordered.Length);
        foreach (JsonElement rule in ordered)
        {
            int index = Int(rule, "index");
            int target = Int(rule, "target");
            int progress = Math.Min(target, Math.Max(0, RawProgress(role, config, rule)));
            bool claimed = role.Game.Activities.Claimed.Contains(ActivityHelper.Key(ActivityId, index));
            data.Int(index);
            data.Int(progress);
            data.Int(claimed ? 1 : 0);
            data.Int(-1); // 实录 day5 act81 listData totNum=-1
            data.Int(progress >= target ? 1 : 0);
        }
        data.Int(0); // score（无 ActivityType7_1Config[81]）
        data.Int(0); // scoreState
        return TargetType;
    }

    /// <summary>只读诊断：火龙任务81（17档）/关联礼包82（4档）/客户端契约/线上day5取证，不写角色数据。</summary>
    public static object Status(GameConfig config)
    {
        ValidateConfig(config);
        JsonElement ac = config.Table("ActivityConfig").GetProperty(ActivityId.ToString(CultureInfo.InvariantCulture));
        JsonElement btn = config.Table("ActivityBtnConfig").GetProperty(ActivityId.ToString(CultureInfo.InvariantCulture));
        JsonElement related = config.Table("ActivityRelatedIdConfig").GetProperty(RelatedGiftId.ToString(CultureInfo.InvariantCulture));
        JsonElement giftAc = config.Table("ActivityConfig").GetProperty(RelatedGiftId.ToString(CultureInfo.InvariantCulture));
        JsonElement giftTiers = config.Table("ActivityType2Config").GetProperty(RelatedGiftId.ToString(CultureInfo.InvariantCulture));
        JsonElement rechargeList = config.Table("RechargeListConfig");
        JsonElement[] rules = OrderedRules(config);
        object[] tasks = rules.Select(rule =>
        {
            RewardInfo[] rewards = RewardHelper.Read(rule.GetProperty("reward"));
            return (object)new
            {
                index = Int(rule, "index"),
                type = Int(rule, "type"),
                group = Int(rule, "group"),
                sort = Int(rule, "sort"),
                name = String(rule, "name"),
                target = Int(rule, "target"),
                turn = Int(rule, "turn"),
                param = rule.TryGetProperty("param", out JsonElement param) ? (object)param.Clone() : null,
                rewards = rewards.Select(item => new { item.Type, item.Id, item.Count }).ToArray()
            };
        }).ToArray();
        object[] giftRows = giftTiers.EnumerateObject().Select(pair => pair.Value)
            .OrderBy(row => Int(row, "index")).Select(row =>
            {
                int payId = Int(row, "payId");
                JsonElement price = payId > 0 && rechargeList.TryGetProperty(payId.ToString(CultureInfo.InvariantCulture), out JsonElement priceRow)
                    ? priceRow : default;
                RewardInfo[] rewards = RewardHelper.Read(row.GetProperty("rewards"));
                return (object)new
                {
                    index = Int(row, "index"),
                    giftName = String(row, "giftName"),
                    payId,
                    rmb = price.ValueKind == JsonValueKind.Object ? Int(price, "rmb") : 0,
                    cost = row.TryGetProperty("cost", out JsonElement cost) ? (object)cost.Clone() : null,
                    count = Int(row, "count"),
                    showGroup = Int(row, "showGroup"),
                    sort = Int(row, "sort"),
                    rewards = rewards.Select(item => new { item.Type, item.Id, item.Count }).ToArray()
                };
            }).ToArray();
        return new
        {
            implemented = true,
            activityId = ActivityId,
            activityType = TargetType,
            name = "火龙任务",
            relatedGiftId = RelatedGiftId,
            config = new
            {
                activity = new
                {
                    tabName = String(ac, "tabName"),
                    timeType = Int(ac, "timeType"),
                    startTime = String(ac, "startTime"),
                    endTime = String(ac, "endTime"),
                    openLevel = Int(ac, "openLevel"),
                    pageSkin = String(ac, "pageSkin")
                },
                button = new
                {
                    type = Int(btn, "type"),
                    classify = Int(btn, "classify"),
                    sort = Int(btn, "sort"),
                    related = Int(btn, "related"),
                    clsStr = String(btn, "clsStr"),
                    tableName = String(btn, "tableName"),
                    activityHide = Int(btn, "activityHide")
                },
                taskCount = tasks.Length,
                tasks
            },
            relatedGift = new
            {
                activityId = RelatedGiftId,
                activity = new
                {
                    tabName = String(giftAc, "tabName"),
                    timeType = Int(giftAc, "timeType"),
                    startTime = String(giftAc, "startTime"),
                    endTime = String(giftAc, "endTime"),
                    openLevel = Int(giftAc, "openLevel")
                },
                buttonConfigured = config.Table("ActivityBtnConfig").TryGetProperty(
                    RelatedGiftId.ToString(CultureInfo.InvariantCulture), out _),
                related = new { related = Int(related, "related"), aId = Int(related, "aId") },
                tierCount = giftRows.Length,
                tiers = giftRows
            },
            timeWindow = new
            {
                timeType = 3,
                startTime = "4-0:0",
                endTime = "5-7",
                startDayOffset = StartDayOffset,
                durationDays = WindowDays,
                durationSeconds = WindowDays * 86400,
                rule = "个人开服日零点+4天00:00 至 +9天00:00（个人第5~9天，5个完整日）；线上 day5 act81/act82 startTime=1797868800/endTime=1798300800 相差432000s 同型"
            },
            progressRules = new
            {
                login = "type237：窗口内真人登录的不同个人日数量（Progress fire-task:81:loginDays 位图，同日重登幂等），口径同活动19；线上 day5 首日 index1..4 num=1",
                kills = "type361：param 区间 [[39041,39101],[39401,39445]] 怪物真实击杀累计（Progress 81:kills，上限10000）；本地这些怪物 spawn 均未启用，OnMonsterKill 已接入真实 monster-kill 事件",
                draws = "type357：剑神密藏抽奖次数（预留 Progress 81:draws）；本地剑神密藏系统678未接入，保持0",
                purchases = "type353：关联活动82第1..4档已购买档数（Progress 82:{index}:total >= count），param 82001..82004；购买后同步 81:giftPurchases 触发面板重推",
                allComplete = "type238：param 81001..81016 对应前16档已领取数量（Claimed 81:1..16），target16；口径同活动62完成全部目标按来源档位已领取计数"
            },
            clientContract = new
            {
                dataCls = "ActivityType7Data(模块696944)：init/update 读 isUnlockCostReward int + count int + 每档(index + 4 ints num/rewardBits/totNum/isTaskFinsh) + score/scoreState；sortN 客户端计算(num>=target?已领2:0:1)",
                listData = "ActivityType7ListData(模块295452)：readInts(4)=num,rewardBits,totNum,isTaskFinsh；rewardState[0]=bit0 普通奖励、[1]=bit1 付费解锁；isReceived 普通看 rewardState[0]",
                cc = "ActivityType7CC(模块679876)：type=t7/dataCls=ActivityType7Data；C25/2 由 Activity.handleAwardLogic 默认分支写 int(id)+short(index)+short(0)+int(1)",
                panel = "OSATarget7Panel11(模块853872)：getListData 合并 tabMap[group] 与 ActivityType2Config[related=82] 中 showGroup==group 的档位(type=2)；OSATarget7Item11(模块584965) type1 点击 sendReward(id,index) / type2 点击 sendBuy(index)",
                related = "ActivityRelatedIdConfig[82]={related:81,aId:82} 使客户端 S25/1 actIdList 含82时 checkSend 请求 S25/7(82)；ActivityBtnConfig[82] 不存在故 isOpenAct(82)=false/openIds 不含82，仅 getActData(82) 供 81 面板内嵌",
                gift = "ActivityType2Data(模块174846)：82 第1档 payId=313 走 Recharge.showReCharge(313,1,82001)→C27/110+C3/19；第2..4档 cost 灵符33 走 sendReward(82,index)→C25/2 10字节"
            },
            onlineDay5 = new
            {
                at = "2026-12-22 00:22 +08:00（本地 2026-12-22 02:2x 只读复用 r137/r141 抓包，未点击/未写操作）",
                evidence = "analysis/9377/day5-373-online-r137-20261222/online-day5-newacts-20261222.json、analysis/9377/day5-373-online-r137-20261222/online-day5-20261222.json",
                openDayAddOne = 5,
                act81 = new
                {
                    exists = true,
                    open = true,
                    startTime = 1797868800,
                    endTime = 1798300800,
                    isUnlockCostReward = false,
                    score = 0,
                    listData = "index1 num=1/isTaskFinsh=1；index2..4 num=1/isTaskFinsh=0；index5..17 num=0；totNum 全-1；rewardState 全[0,0]"
                },
                act82 = new
                {
                    exists = true,
                    open = false,
                    startTime = 1797868800,
                    endTime = 1798300800,
                    lifetimeBuyData = new[] { 0, 0, 0, 0 },
                    dailyData = new[] { 0, 0, 0, 0 },
                    openIdsContains82 = false
                }
            },
            notImplemented = new[]
            {
                "剑神密藏抽奖玩法（OpenSystemConfig[678] 剑神密藏 / GainItemConfig[1184] gainWay[528,1]）本地未接入，type357 抽奖次数保持0，已预留 Progress 81:draws 供后续玩法写入",
                "盘古地图杀怪怪物 39041..39445 本地 monster-spawns 候选全部 enabled=false（0/2230），未做真实进图击杀，OnMonsterKill 接入真实 monster-kill 事件并通过夹具 81:kills 验证档位展示/领奖",
                "关联礼包82仅本地配置4档；81 第17档完成全部任务按前16档已领取数统计，测试用夹具补齐未领档验证",
                "原生 OSATarget7Panel11 真实鼠标点击未自动化（使用原生协议 sendReward/sendBuy + 面板 getListData 与 openWin 冒烟 + 截图）",
                "未在线上 9377 做任何点击/购买/写操作；仅只读复用抓包"
            },
            verification = new
            {
                round = 142,
                date = "2026-12-22",
                evidence = "analysis/9377/day5-firedragontask81-r142-verification-20261222.json",
                evidenceDir = "analysis/9377/day5-firedragontask81-r142-20261222/"
            }
        };
    }
}
