using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// type2/showType=3 灵符购买型每日限购礼包：
/// 龙宫好礼（活动1314，本地常驻展示，5档，第5档为payId=323充值直购）与
/// 火龙直购（活动83，线上 9377 day5 开放，timeType=3 个人第5天起持续5天，4档，全部带 payId：
/// 档1 payId=1002/dayCount=1，档2..4 payId=17/311/312 活动限购 count=1/3/5；客户端 sendBuy 走
/// Recharge.showReCharge(payId, RechargeType.activity=1, 1000*id+index) → C27/110 预检 + C3/19 本地内购确认）。
/// 火龙好礼（活动84，线上 day5 开放，timeType=3 个人第5天起持续5天，3档，消耗灵符33）。
/// 购买入口：ActivityType2Data.sendBuy(index) 无 payId 时校验 cost 后 iActivity.sendReward(id,index)
/// → C25/2{int id, short index, short 0, short 1}；回执 S25/2=bool(1)+int(id)+short(index)+5×int
/// （ActivityType2Data.update 依次读 lifetimeBuyData/serverBuyData/areaBuyData/areabuyReward/bargainData），
/// 随后重推 S25/7 type2 全量状态刷新 dailyData。
/// 庆典礼包（活动2424，线上 9377 day5 开放，timeType=3 的 2-0:0~1-1 每日窗，openLevel=602，
/// ActivityBtnConfig activityHide=1/classify=22/sort=11，pageSkin=OSADailyType3Skin3，15档）：
/// 档1..3 灵符33×98000/198000/298000（dayCount 5/5/30）；档4..15 payId 1013/316 直购（dayCount 1/10/1/10/10/10/10/10/3/3/1/1）；
/// 每档带 cond：type3 开服日>=3/8/15/40/50、type28 开服日范围 [3,7]/[3,11]/[3,14]/[12,16]/[17,19]/[20,20]/[21,39]、
/// type21 属性限制最高大陆165>=15（档5/6）；不满足条件的档位客户端 getGiftShow=false 隐藏且服务端拒绝购买；
/// sumRMB 输出当日真充 RechargeHelper.DayRealAmount（对齐线上 day5 7000），trueByIndex 保持 0。
/// </summary>
internal static class Type2DailyPurchaseHelper
{
    /// <summary>龙宫好礼活动号（既有本地常驻展示活动）。</summary>
    public const int ActivityId = 1314;

    /// <summary>火龙好礼活动号（ActivityConfig[84]：火龙好礼，timeType=3，4-0:0~5-7，openLevel=602，activityType=2）。</summary>
    public const int FireDragonGiftId = 84;

    /// <summary>火龙直购活动号（ActivityConfig[83]：直购礼包/火龙直购，timeType=3，4-0:0~5-7，openLevel=602，activityType=2，4档全部 payId 直购）。</summary>
    public const int FireDragonDirectId = 83;

    /// <summary>闯关礼包活动号（ActivityConfig[20001]：闯关礼包，timeType=0，4-0:0~5-0:0，openLevel=602，activityType=2）。</summary>
    public const int ChuangGuanGiftId = 20001;

    /// <summary>火龙任务礼包活动号（ActivityConfig[82]：火龙任务礼包，timeType=3，4-0:0~5-7，无 ActivityBtnConfig，内嵌活动81面板）。</summary>
    public const int FireDragonTaskGiftId = 82;

    /// <summary>庆典礼包活动号（ActivityConfig[2424]：庆典礼包，timeType=3 的 2-0:0~1-1 每日窗，openLevel=602，activityType=2，15档）。</summary>
    public const int CelebrationGiftId = 2424;

    /// <summary>本助手适配的活动号：83 火龙直购 + 84 火龙好礼 + 20001 闯关礼包 + 82 火龙任务礼包 + 1314 龙宫好礼 + 2424 庆典礼包。</summary>
    public static readonly int[] Ids = [FireDragonDirectId, FireDragonGiftId, ChuangGuanGiftId, FireDragonTaskGiftId, ActivityId, CelebrationGiftId];

    /// <summary>判断活动是否由本助手处理。</summary>
    /// <param name="id">活动号。</param>
    /// <returns>匹配83、84、20001、82、1314或2424时为true。</returns>
    public static bool IsSupported(int id) => Ids.Contains(id);

    /// <summary>活动显示名，用于客户端可读拒绝提示与日志。</summary>
    /// <param name="id">活动号。</param>
    /// <returns>活动中文名。</returns>
    public static string Name(int id) => id switch
    {
        FireDragonDirectId => "火龙直购",
        FireDragonGiftId => "火龙好礼",
        ChuangGuanGiftId => "闯关礼包",
        FireDragonTaskGiftId => "火龙任务礼包",
        CelebrationGiftId => "庆典礼包",
        _ => "龙宫好礼"
    };

    private static JsonElement Rows(GameConfig config, int id)
    {
        if (!config.Table("ActivityType2Config").TryGetProperty(id.ToString(CultureInfo.InvariantCulture),
                out JsonElement rows) || rows.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"{Name(id)}配置缺失。");
        return rows;
    }

    private static JsonElement[] OrderedRows(GameConfig config, int id) => Rows(config, id).EnumerateObject()
        .Select(pair => pair.Value).OrderBy(row => row.GetProperty("index").GetInt32()).ToArray();

    private static int Int(JsonElement row, string name) =>
        row.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out int result) ? result : 0;

    /// <summary>严格校验 type2/showType3 灵符购买档位结构（1..N 连续、Id/index 一致、cost 与 rewards 非空）。</summary>
    private static void ValidateConfig(GameConfig config, int id)
    {
        if (id == CelebrationGiftId)
        {
            ValidateCelebrationConfig(config);
            return;
        }
        JsonElement ac = config.Table("ActivityConfig").GetProperty(id.ToString(CultureInfo.InvariantCulture));
        if (Int(ac, "activityType") != 2)
            throw new InvalidDataException($"{Name(id)}活动类型配置无效。");
        JsonElement[] rows = OrderedRows(config, id);
        if (rows.Length == 0)
            throw new InvalidDataException($"{Name(id)}档位配置为空。");
        for (int offset = 0; offset < rows.Length; offset++)
        {
            JsonElement row = rows[offset];
            if (Int(row, "Id") != id || Int(row, "index") != offset + 1 ||
                !row.TryGetProperty("rewards", out JsonElement rewards) || rewards.ValueKind != JsonValueKind.Array ||
                rewards.GetArrayLength() == 0)
                throw new InvalidDataException($"{Name(id)}档位结构无效。");
            int payId = Int(row, "payId");
            if (row.TryGetProperty("land", out JsonElement land) &&
                (land.ValueKind != JsonValueKind.Number || !land.TryGetInt32(out int landValue) || landValue < 1))
                throw new InvalidDataException($"{Name(id)}档位大陆配置无效。");
            if (payId > 0)
                continue; // 直购档（83/20001 全部档位 / 1314 第5档 payId=323）无需 cost，购买走充值直购分派。
            if (!row.TryGetProperty("cost", out JsonElement cost) || cost.ValueKind != JsonValueKind.Object ||
                !cost.TryGetProperty("type", out JsonElement costType) || costType.ValueKind != JsonValueKind.Number ||
                !cost.TryGetProperty("id", out JsonElement costId) || costId.ValueKind != JsonValueKind.Number ||
                !cost.TryGetProperty("count", out JsonElement costCount) || costCount.ValueKind != JsonValueKind.Number ||
                costCount.GetInt64() <= 0)
                throw new InvalidDataException($"{Name(id)}档位结构无效。");
        }
    }

    /// <summary>庆典礼包2424配置校验：ActivityConfig（activityType=2/timeType=3/2-0:0~1-1/openLevel=602）与
    /// ActivityType2Config[2424] 15档连续一基，每档含 rewards/cond/dayCount；灵符档 cost 为货币33，直购档 payId 在 RechargeListConfig 存在。</summary>
    private static void ValidateCelebrationConfig(GameConfig config)
    {
        const string name = "庆典礼包";
        JsonElement ac = config.Table("ActivityConfig").GetProperty(CelebrationGiftId.ToString(CultureInfo.InvariantCulture));
        if (Int(ac, "activityType") != 2 || Int(ac, "timeType") != 3 ||
            ac.GetProperty("startTime").GetString() != "2-0:0" ||
            ac.GetProperty("endTime").GetString() != "1-1" ||
            Int(ac, "openLevel") != 602)
            throw new InvalidDataException($"{name}活动时间配置无效。");
        JsonElement[] rows = OrderedRows(config, CelebrationGiftId);
        if (rows.Length != 15)
            throw new InvalidDataException($"{name}档位数量无效。");
        for (int offset = 0; offset < rows.Length; offset++)
        {
            JsonElement row = rows[offset];
            if (Int(row, "Id") != CelebrationGiftId || Int(row, "index") != offset + 1 ||
                !row.TryGetProperty("rewards", out JsonElement rewards) || rewards.ValueKind != JsonValueKind.Array ||
                rewards.GetArrayLength() == 0 ||
                !row.TryGetProperty("cond", out JsonElement cond) || cond.ValueKind != JsonValueKind.Array ||
                cond.GetArrayLength() == 0 || Int(row, "dayCount") <= 0)
                throw new InvalidDataException($"{name}档位结构无效。");
            int payId = Int(row, "payId");
            if (payId > 0)
            {
                if (!config.Table("RechargeListConfig").TryGetProperty(payId.ToString(CultureInfo.InvariantCulture), out _))
                    throw new InvalidDataException($"{name}直购支付档配置缺失。");
                continue;
            }
            if (!row.TryGetProperty("cost", out JsonElement cost) || cost.ValueKind != JsonValueKind.Object ||
                Int(cost, "type") != 0 || Int(cost, "id") != 33 || cost.GetProperty("count").GetInt64() <= 0)
                throw new InvalidDataException($"{name}灵符档位配置无效。");
        }
    }

    /// <summary>庆典礼包2424档位条件：客户端 getGiftShow/checkRp 通过 MapEnterCondData.checkCond 校验 cond
    /// （type3 开服日/type28 开服日范围/type21 属性限制），不满足时档位隐藏且购买被拒绝。</summary>
    private static void RequireCelebrationCondition(RoleInfo role, GameConfig config, JsonElement row)
    {
        if (!row.TryGetProperty("cond", out JsonElement cond) ||
            !GameplayConditionHelper.Satisfied(role, config, cond))
            throw new GameplayException("尚未满足庆典礼包该档位的购买条件。");
    }

    /// <summary>
    /// 活动窗口：1314 保持本地常驻展示（PersonalOpenTime ~ int.MaxValue）；
    /// 83 火龙直购 / 84 火龙好礼为 timeType=3 个人开服日相对窗口：startTime 首位=开始天偏移（4-0:0 → 建角日零点+4天=第5天00:00），
    /// endTime 首位=持续天数（5-7 → +5天；线上 9377 day5 act83/act84 startTime=1797868800/endTime=1798300800 正是 +5天）。
    /// </summary>
    /// <param name="role">角色。</param><param name="config">固定配置。</param><param name="id">活动号。</param>
    /// <returns>Unix 秒起止。</returns>
    public static (int Start, int End) Times(RoleInfo role, GameConfig config, int id)
    {
        if (!IsSupported(id))
            throw new InvalidDataException("该活动不支持 type2/showType3 窗口解析。");
        if (id == ActivityId)
            return (checked((int)role.PersonalOpenTime.ToUnixTimeSeconds()), int.MaxValue);
        JsonElement ac = config.Table("ActivityConfig").GetProperty(id.ToString(CultureInfo.InvariantCulture));
        ValidateConfig(config, id);
        if (id == ChuangGuanGiftId)
        {
            // 闯关礼包20001：timeType=0，个人开服日零点+4天00:00 至 +5天00:00（全天86400s，上线 day5 开放）。
            if (Int(ac, "timeType") != 0 || Int(ac, "activityType") != 2)
                throw new InvalidDataException($"{Name(id)}活动时间配置无效。");
            DateTimeOffset cgPersonal = role.PersonalOpenTime;
            DateTimeOffset cgOrigin = new(cgPersonal.Date, cgPersonal.Offset);
            return (PersonalTime(cgOrigin, ac.GetProperty("startTime").GetString() ?? ""),
                PersonalTime(cgOrigin, ac.GetProperty("endTime").GetString() ?? ""));
        }
        if (id == CelebrationGiftId)
        {
            // 庆典礼包2424：timeType=3 的 2-0:0~1-1 为每日窗口（个人开服第3天偏移2天起，每日 UTC+8 00:00~次日 00:00）；
            // 对齐线上 day5 act2424 startTime=1797868800/endTime=1797955200（当天00:00~次日00:00），与26/41每日窗同型。
            DateTimeOffset cePersonal = role.PersonalOpenTime;
            DateTimeOffset ceOrigin = new DateTimeOffset(cePersonal.Date, cePersonal.Offset).AddDays(2);
            DateTimeOffset ceNow = DateTimeOffset.UtcNow.ToOffset(cePersonal.Offset);
            DateTimeOffset ceToday = new(ceNow.Date, cePersonal.Offset);
            if (ceToday < ceOrigin)
                return (checked((int)ceOrigin.ToUnixTimeSeconds()), checked((int)ceOrigin.AddDays(1).ToUnixTimeSeconds()));
            return (checked((int)ceToday.ToUnixTimeSeconds()), checked((int)ceToday.AddDays(1).ToUnixTimeSeconds()));
        }
        if (Int(ac, "timeType") != 3 || Int(ac, "activityType") != 2)
            throw new InvalidDataException($"{Name(id)}活动时间配置无效。");
        string startText = ac.GetProperty("startTime").GetString() ?? "";
        string endText = ac.GetProperty("endTime").GetString() ?? "";
        string[] startParts = startText.Split(['-', ':']);
        string[] endParts = endText.Split(['-', ':']);
        if (startParts.Length < 2 || endParts.Length < 2 ||
            !int.TryParse(startParts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int startDay) ||
            !int.TryParse(endParts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int durationDays) ||
            startDay < 0 || durationDays < 1)
            throw new InvalidDataException($"{Name(id)}活动时间格式无效。");
        DateTimeOffset personal = role.PersonalOpenTime;
        DateTimeOffset origin = new(personal.Date, personal.Offset);
        int start = checked((int)origin.AddDays(startDay).ToUnixTimeSeconds());
        int end = checked((int)origin.AddDays(startDay + durationDays).ToUnixTimeSeconds());
        return (start, end);
    }

    /// <summary>严格解析日-时:分格式的个人开服日相对时间（timeType=0，如 4-0:0~5-0:0）。</summary>
    /// <param name="origin">个人开服日零点。</param><param name="text">配置时间。</param>
    /// <returns>Unix 秒。</returns>
    private static int PersonalTime(DateTimeOffset origin, string text)
    {
        string[] values = text.Split(['-', ':']);
        if (values.Length != 3 ||
            !int.TryParse(values[0], NumberStyles.None, CultureInfo.InvariantCulture, out int day) ||
            !int.TryParse(values[1], NumberStyles.None, CultureInfo.InvariantCulture, out int hour) ||
            !int.TryParse(values[2], NumberStyles.None, CultureInfo.InvariantCulture, out int minute) ||
            day < 0 || hour is < 0 or > 23 || minute is < 0 or > 59)
            throw new InvalidDataException("活动起止时间格式无效。");
        return checked((int)origin.AddDays(day).AddHours(hour).AddMinutes(minute).ToUnixTimeSeconds());
    }

    /// <summary>执行 C25/2 灵符购买：扣除 cost 并发放 rewards，累计当日与历史购买次数。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    /// <param name="id">活动号（84/1314）。</param><param name="index">档位编号。</param>
    public static void PurchaseC25(RoleInfo role, GameConfig config, int id, int index)
    {
        string name = Name(id);
        if (!IsSupported(id) || !ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException($"{name}活动尚未开放或已经结束。");
        ValidateConfig(config, id);
        if (index <= 0 || !Rows(config, id).TryGetProperty(index.ToString(CultureInfo.InvariantCulture),
                out JsonElement row) || row.ValueKind != JsonValueKind.Object)
            throw new GameplayException($"{name}档位不存在。");
        if (row.TryGetProperty("payId", out JsonElement payId) && payId.ValueKind == JsonValueKind.Number &&
            payId.GetInt32() > 0)
            throw new GameplayException("该档位需通过充值直购购买。");
        if (id == CelebrationGiftId)
            RequireCelebrationCondition(role, config, row);
        if (!row.TryGetProperty("cost", out JsonElement cost) || cost.ValueKind != JsonValueKind.Object)
            throw new GameplayException($"{name}档位配置不支持购买。");
        NormalizeDay(role, config, id);
        Dictionary<string, int> progress = role.Game.Activities.Progress;
        int dailyLimit = Int(row, "dayCount");
        string dailyKey = $"{id}:{index}:daily";
        if (dailyLimit > 0 && progress.GetValueOrDefault(dailyKey) >= dailyLimit)
            throw new GameplayException($"{name}该档位今日购买次数已达上限。");
        int lifetimeLimit = Int(row, "count");
        string totalKey = $"{id}:{index}:total";
        if (lifetimeLimit > 0 && progress.GetValueOrDefault(totalKey) >= lifetimeLimit)
            throw new GameplayException($"{name}该档位限购次数已达上限。");
        int costType = cost.GetProperty("type").GetInt32();
        int costId = cost.GetProperty("id").GetInt32();
        long costCount = cost.GetProperty("count").GetInt64();
        if (costCount <= 0)
            throw new InvalidDataException($"{name}消耗配置无效。");
        RewardInfo[] rewards = RewardHelper.Read(row.GetProperty("rewards"));
        RewardHelper.Consume(role, config, [new RewardInfo(costType, costId, costCount)]);
        RewardHelper.Apply(role, config, rewards);
        progress[totalKey] = progress.GetValueOrDefault(totalKey) + 1;
        // 无 dayCount 的档位（如 82 火龙任务礼包 2..4 档）只记活动累计限购，dailyData 保持 0（与 83 直购一致）。
        if (dailyLimit > 0)
            progress[dailyKey] = progress.GetValueOrDefault(dailyKey) + 1;
        if (id == FireDragonTaskGiftId)
            FireDragonTaskHelper.SyncGiftProgressKey(role, config);
        UIMessage.SendLogger($"{name}购买：角色{role.ActorId}（{role.Name}）活动{id}第{index}档消耗 " +
            $"{costCount}×{costId}(type{costType})，获得 " +
            string.Join("+", rewards.Select(item => $"{item.Count}×{item.Id}(type{item.Type})")) +
            $"，今日{progress.GetValueOrDefault(dailyKey)}/{dailyLimit}，累计{progress[totalKey]}。");
    }

    /// <summary>校验 83 全部档位与 1314 第 5 档直购档的支付档号、每日限购（dayCount）与活动限购（count）。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    /// <param name="product">待校验的直购产品。</param>
    public static void ValidateDirect(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        int id = product.Param / 1000, index = product.Param % 1000;
        string name = Name(id);
        if (!IsSupported(id) || !ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException($"{name}活动尚未开放。");
        if (index <= 0 || !Rows(config, id).TryGetProperty(index.ToString(CultureInfo.InvariantCulture),
                out JsonElement row) || row.ValueKind != JsonValueKind.Object ||
            !row.TryGetProperty("payId", out JsonElement payId) || payId.ValueKind != JsonValueKind.Number ||
            payId.GetInt32() <= 0 || payId.GetInt32() != product.PayId)
            throw new GameplayException($"{name}直购档位与支付档不匹配。");
        if (row.TryGetProperty("land", out JsonElement land))
        {
            // 闯关礼包按角色当前最高大陆等级（客户端 dailyMainLandLv=S0/96）精确匹配档位 land 分组。
            if (land.ValueKind != JsonValueKind.Number || land.GetInt32() != MainlandHelper.DailyMainLandLevel(role))
                throw new GameplayException($"当前大陆等级无法购买{name}该档位。");
        }
        if (id == CelebrationGiftId)
            RequireCelebrationCondition(role, config, row);
        NormalizeDay(role, config, id);
        Dictionary<string, int> progress = role.Game.Activities.Progress;
        int dailyLimit = Int(row, "dayCount");
        if (dailyLimit > 0 && progress.GetValueOrDefault($"{id}:{index}:daily") >= dailyLimit)
            throw new GameplayException($"{name}该档位今日购买次数已达上限。");
        int lifetimeLimit = Int(row, "count");
        if (lifetimeLimit > 0 && progress.GetValueOrDefault($"{id}:{index}:total") >= lifetimeLimit)
            throw new GameplayException($"{name}该档位限购次数已达上限。");
    }

    /// <summary>执行 83/1314 直购档奖励发放并累计当日与历史购买次数（支付记账由充值逻辑完成）。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    /// <param name="product">已通过支付检查的直购产品。</param>
    public static void BuyDirect(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        ValidateDirect(role, config, product);
        int id = product.Param / 1000, index = product.Param % 1000;
        string name = Name(id);
        JsonElement row = Rows(config, id).GetProperty(index.ToString(CultureInfo.InvariantCulture));
        RewardHelper.Apply(role, config, RewardHelper.Read(row.GetProperty("rewards")));
        Dictionary<string, int> progress = role.Game.Activities.Progress;
        int dailyLimit = Int(row, "dayCount");
        string dailyKey = $"{id}:{index}:daily";
        if (dailyLimit > 0)
            progress[dailyKey] = progress.GetValueOrDefault(dailyKey) + 1;
        string totalKey = $"{id}:{index}:total";
        progress[totalKey] = progress.GetValueOrDefault(totalKey) + 1;
        if (id == FireDragonTaskGiftId)
            FireDragonTaskHelper.SyncGiftProgressKey(role, config);
        UIMessage.SendLogger($"{name}直购：角色{role.ActorId}（{role.Name}）活动{id}第{index}档支付档{product.PayId}（rmb {product.Rmb}），获得 " +
            string.Join("+", RewardHelper.Read(row.GetProperty("rewards")).Select(item => $"{item.Count}×{item.Id}(type{item.Type})")) +
            $"，今日{progress.GetValueOrDefault(dailyKey)}/{dailyLimit}，累计{progress[totalKey]}。");
    }

    /// <summary>编码 S25/7 type2 完整状态：档数short + 每档7个int + sumRMB与trueByIndex。</summary>
    /// <param name="writer">S25/7负载写入器。</param><param name="role">角色状态。</param>
    /// <param name="config">固定配置。</param><param name="id">活动号。</param>
    public static void WriteState(GameByteWriter writer, RoleInfo role, GameConfig config, int id)
    {
        JsonElement[] rows = OrderedRows(config, id);
        NormalizeDay(role, config, id);
        writer.Short((short)rows.Length);
        for (int position = 0; position < rows.Length; position++)
        {
            JsonElement row = rows[position];
            int index = row.GetProperty("index").GetInt32();
            // 客户端 init 按循环序号 1..count 写入定长数组，档位 index 必须连续一基排列。
            if (index != position + 1)
                throw new InvalidDataException($"{Name(id)}档位编号不连续。");
            int daily = role.Game.Activities.Progress.GetValueOrDefault($"{id}:{index}:daily");
            writer.Int(role.Game.Activities.Progress.GetValueOrDefault($"{id}:{index}:total"));
            writer.Int(0); // serverBuy
            writer.Int(0); // areaBuy
            writer.Int(0); // areabuyReward
            writer.Int(0); // bargainData
            writer.Int(daily);
            writer.Int(0); // guildBuy
        }
        int sumRmb = 0;
        if (id == CelebrationGiftId)
        {
            // 庆典礼包2424按当日真充输出 sumRMB（对齐线上 day5 dayRmb=0+dayRmbCard=7000 → sumRMB=7000）；其余Type2活动维持既有0。
            long dayReal = RechargeHelper.DayRealAmount(role);
            if (dayReal < 0 || dayReal > int.MaxValue)
                throw new InvalidDataException("庆典礼包当日真充超出协议范围。");
            sumRmb = (int)dayReal;
        }
        writer.Int(sumRmb); // sumRMB
        writer.Int(0); // trueByIndex
    }

    private static void NormalizeDay(RoleInfo role, GameConfig config, int id)
    {
        int today = int.Parse(DateTime.UtcNow.AddHours(8).ToString("yyyyMMdd", CultureInfo.InvariantCulture),
            CultureInfo.InvariantCulture);
        Dictionary<string, int> progress = role.Game.Activities.Progress;
        if (progress.GetValueOrDefault($"{id}:day") == today)
            return;
        foreach (JsonProperty pair in Rows(config, id).EnumerateObject())
        {
            int index = pair.Value.GetProperty("index").GetInt32();
            progress[$"{id}:{index}:daily"] = 0;
        }
        progress[$"{id}:day"] = today;
    }

    /// <summary>只读诊断：庆典礼包2424（type2/showType3 OSADailyType3Skin3，15档灵符/直购）配置、cond条件、窗口、客户端契约与线上day5只读取证，不写角色数据。</summary>
    /// <param name="config">固定配置。</param>
    public static object StatusCelebration(GameConfig config)
    {
        ValidateConfig(config, CelebrationGiftId);
        JsonElement ac = config.Table("ActivityConfig").GetProperty(CelebrationGiftId.ToString(CultureInfo.InvariantCulture));
        JsonElement btn = config.Table("ActivityBtnConfig").GetProperty(CelebrationGiftId.ToString(CultureInfo.InvariantCulture));
        JsonElement rechargeList = config.Table("RechargeListConfig");
        JsonElement[] rows = OrderedRows(config, CelebrationGiftId);
        object[] tiers = rows.Select(row =>
        {
            RewardInfo[] rewards = RewardHelper.Read(row.GetProperty("rewards"));
            int payId = Int(row, "payId");
            JsonElement price = payId > 0 && rechargeList.TryGetProperty(payId.ToString(CultureInfo.InvariantCulture), out JsonElement priceRow)
                ? priceRow : default;
            return (object)new
            {
                index = Int(row, "index"),
                giftName = row.TryGetProperty("giftName", out JsonElement giftName) ? giftName.GetString() : "",
                payId,
                rmb = price.ValueKind == JsonValueKind.Object ? Int(price, "rmb") : 0,
                yb = price.ValueKind == JsonValueKind.Object ? Int(price, "yb") : 0,
                hasCost = row.TryGetProperty("cost", out JsonElement cost) && cost.ValueKind == JsonValueKind.Object,
                cost = row.TryGetProperty("cost", out JsonElement costRow) && costRow.ValueKind == JsonValueKind.Object
                    ? new { type = Int(costRow, "type"), id = Int(costRow, "id"), count = costRow.GetProperty("count").GetInt64() }
                    : null,
                dayCount = Int(row, "dayCount"),
                count = Int(row, "count"),
                showType = Int(row, "showType"),
                rpType = Int(row, "rpType"),
                giftSort = Int(row, "giftSort"),
                limitDesc = row.TryGetProperty("limitDesc", out JsonElement limitDesc) ? limitDesc.GetString() : "",
                cond = row.GetProperty("cond"),
                rewards = rewards.Select(item => new { item.Type, item.Id, item.Count }).ToArray()
            };
        }).ToArray();
        int totalType2Ids = config.Table("ActivityType2Config").EnumerateObject().Count();
        return new
        {
            implemented = true,
            activityId = CelebrationGiftId,
            activityType = 2,
            name = Name(CelebrationGiftId),
            config = new { activityCount = totalType2Ids, tierCount = rows.Length, tiers },
            activity = new
            {
                tabName = ac.GetProperty("tabName").GetString(),
                timeType = Int(ac, "timeType"),
                startTime = ac.GetProperty("startTime").GetString(),
                endTime = ac.GetProperty("endTime").GetString(),
                openLevel = Int(ac, "openLevel"),
                pageSkin = ac.TryGetProperty("pageSkin", out JsonElement skin) ? skin.GetString() : ""
            },
            button = new
            {
                type = Int(btn, "type"),
                classify = Int(btn, "classify"),
                sort = Int(btn, "sort"),
                activityHide = Int(btn, "activityHide"),
                showType = Int(btn, "showType"),
                tableName = btn.TryGetProperty("tableName", out JsonElement tableName) ? tableName.GetString() : "",
                title = btn.TryGetProperty("title", out JsonElement title) ? title.GetString() : ""
            },
            timeWindow = new
            {
                timeType = 3,
                startTime = "2-0:0",
                endTime = "1-1",
                rule = "个人开服第3天（建角日零点+2天）起每日 UTC+8 00:00~次日00:00 窗口；对齐线上 day5 act2424 startTime=1797868800/endTime=1797955200 与 26/41 每日窗同型"
            },
            clientContract = new
            {
                dataCls = "ActivityType2Data（模块174846）：init 读 short count + 每档 int lifetime+int serverBuy+5×int(areaBuy,areabuyReward,bargainData,dailyData,guildBuyData) + int sumRMB + int trueByIndex；getGiftShow/checkRp 通过 MapEnterCondData.checkCond 校验每档 cond（type3 开服日/type28 开服日范围/type21 属性限制），不满足隐藏档位且不可购买；sendBuy(index) 无 payId 走 isConsumeEnoughAsync(cost) → iActivity.sendReward(id,index)（C25/2 10字节），带 payId 走 Recharge.showReCharge(payId,1,1000*id+index) → C27/110 + C3/19 本地内购确认",
                cc = "ActivityType2CC（模块968456）：type=ActType.t2；C25/2 请求 int(id)+short(index)+short(0)+short(1)（10字节）；S25/2 回执 bool(1)+int(id)+short(index)+5×int（lifetime/serverBuy/areaBuy/areabuyReward/bargainData），随后重推 S25/7 type2 全量状态刷新 dailyData/sumRMB",
                panel = "OSATarget2Panel3 / OSATarget2Panel（皮肤 OSADailyType3Skin3，showType=3）+ OSATargetItemRender3（btn_buy）；ActivityBtnConfig[2424] type=2/classify=22/sort=11/activityHide=1/showType=2/tableName=庆典礼包"
            },
            onlineDay5 = new
            {
                at = "2026-12-22 10:26–10:28 +08:00 只读 CDP 9237（Runtime.evaluate，未点击/未写入/未充值）",
                evidence = "analysis/9377/celebration-gift-r153-20261222/online-act41-2424-probe-20261222.json",
                openDayAddOne = 5,
                serverOpenDay = 4,
                window = new { startTime = 1797868800, endTime = 1797955200 },
                dailyData = new[] { 0, 0, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 },
                lifetimeBuyData = new[] { 0, 0, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 },
                sumRMB = 7000,
                trueByIndex = 0,
                canReward = true,
                note = "线上 day5 act2424 open=true，窗口当天00:00~次日00:00；档3（灵符33×298000 金锤礼包）已购3次（dailyData/lifetimeBuyData[3]=3），sumRMB=7000 对齐当日真充 7000（dayRmb0+dayRmbCard7000）"
            },
            rules = new
            {
                open = "ActivityHelper.IsOpen(2424)：SupportedIds 含 2424 + OpenSystems 含 602 + 个人窗口（第3天起每日 00:00~次日00:00）；个人第1~2天返回未来窗口 IsOpen=false",
                purchase = "档1..3 灵符档：C25/2 校验 cond/日限购 dayCount/累计限购 count → 扣 cost 灵符33×98000/198000/298000 → 发 rewards → 更新 2424:{index}:total/daily 计数 → 日志；档4..15 直购档：C25/2 拒「该档位需通过充值直购购买。」，客户端 Recharge.showReCharge(payId,1,2424xxx) → C27/110 + C3/19 → RechargePurchaseHelper → Type2DailyPurchaseHelper.ValidateDirect/BuyDirect（校验 cond/payId 匹配/dayCount/count）→ 发 rewards → 计数",
                cond = "RequireCelebrationCondition 复用 GameplayConditionHelper.Satisfied：type3 PersonalOpenDay>=value（3/8/15/40/50）、type28 dayRange 闭区间 [3,7]/[3,11]/[3,14]/[12,16]/[17,19]/[20,20]/[21,39]、type21 Appearance(165) 最高大陆 >=15（档5/6）",
                limit = "Progress 键 2424:day(UTC+8 yyyyMMdd) 跨日清零 daily 保留 total；2424:{index}:daily / 2424:{index}:total；dayCount 上限拒绝「庆典礼包该档位今日购买次数已达上限。」，count 上限拒绝「庆典礼包该档位限购次数已达上限。」；cond 未满足拒绝「尚未满足庆典礼包该档位的购买条件。」",
                noPayment = "本地测试档4..15 直购通过 C27/110+C3/19 内购确认模拟（不产生真实支付、不请求外部渠道）；档1..3 仅消耗游戏内灵符33"
            },
            notImplemented = new[]
            {
                "档4..15 直购仅通过本地内购确认流程实测（不产生真实支付）；线上 9377 未做任何购买/充值写操作",
                "原生 OSATarget2Panel3/OSATargetItemRender3 真实鼠标点击未自动化（使用原生协议 C25/2、Recharge.showReCharge、S25/7 状态/DB 验证）",
                "ActivityType2Config 其余大量未接入档位/活动不在本轮范围"
            },
            verification = new
            {
                round = 154,
                date = "2026-12-22",
                evidence = "analysis/9377/celebration-gift-2424-r154-verification-20261222.json",
                evidenceDir = "analysis/9377/celebration-gift-2424-r154-20261222/"
            }
        };
    }

    /// <summary>只读诊断：火龙直购83配置/4档 payId 与 rmb/日限购与活动限购/timeType=3窗口/客户端契约与线上day5取证，不写角色数据。</summary>
    /// <param name="config">固定配置。</param>
    public static object StatusDirect(GameConfig config)
    {
        ValidateConfig(config, FireDragonDirectId);
        JsonElement ac = config.Table("ActivityConfig").GetProperty(FireDragonDirectId.ToString(CultureInfo.InvariantCulture));
        JsonElement btn = config.Table("ActivityBtnConfig").GetProperty(FireDragonDirectId.ToString(CultureInfo.InvariantCulture));
        JsonElement rechargeList = config.Table("RechargeListConfig");
        JsonElement[] rows = OrderedRows(config, FireDragonDirectId);
        object[] tiers = rows.Select(row =>
        {
            RewardInfo[] rewards = RewardHelper.Read(row.GetProperty("rewards"));
            int payId = Int(row, "payId");
            JsonElement price = payId > 0 && rechargeList.TryGetProperty(payId.ToString(CultureInfo.InvariantCulture), out JsonElement priceRow)
                ? priceRow : default;
            return (object)new
            {
                index = Int(row, "index"),
                giftName = row.TryGetProperty("giftName", out JsonElement giftName) ? giftName.GetString() : "",
                payId,
                rmb = price.ValueKind == JsonValueKind.Object ? Int(price, "rmb") : 0,
                yb = price.ValueKind == JsonValueKind.Object ? Int(price, "yb") : 0,
                giftSort = Int(row, "giftSort"),
                showType = Int(row, "showType"),
                showGroup = Int(row, "showGroup"),
                dayCount = Int(row, "dayCount"),
                count = Int(row, "count"),
                limitDesc = row.TryGetProperty("limitDesc", out JsonElement limitDesc) ? limitDesc.GetString() : "",
                hasCost = row.TryGetProperty("cost", out JsonElement cost) && cost.ValueKind == JsonValueKind.Object,
                rewards = rewards.Select(item => new { item.Type, item.Id, item.Count }).ToArray()
            };
        }).ToArray();
        int totalType2Ids = config.Table("ActivityType2Config").EnumerateObject().Count();
        return new
        {
            implemented = true,
            activityId = FireDragonDirectId,
            activityType = 2,
            name = Name(FireDragonDirectId),
            config = new
            {
                activityCount = totalType2Ids,
                tierCount = rows.Length,
                tiers
            },
            activity = new
            {
                tabName = ac.GetProperty("tabName").GetString(),
                timeType = Int(ac, "timeType"),
                startTime = ac.GetProperty("startTime").GetString(),
                endTime = ac.GetProperty("endTime").GetString(),
                openLevel = Int(ac, "openLevel"),
                pageSkin = ac.TryGetProperty("pageSkin", out JsonElement skin) ? skin.GetString() : ""
            },
            button = new
            {
                type = Int(btn, "type"),
                classify = Int(btn, "classify"),
                sort = Int(btn, "sort"),
                activityHide = Int(btn, "activityHide"),
                redPoint = Int(btn, "redPoint"),
                showType = Int(btn, "showType"),
                tapImg = btn.TryGetProperty("tapImg", out JsonElement tapImg) ? tapImg.GetString() : "",
                tableName = btn.TryGetProperty("tableName", out JsonElement tableName) ? tableName.GetString() : "",
                title = btn.TryGetProperty("title", out JsonElement title) ? title.GetString() : ""
            },
            timeWindow = new
            {
                timeType = 3,
                startDayOffset = 4,
                durationDays = 5,
                rule = "timeType=3：startTime 首位=个人开服日零点偏移天（4-0:0 → 第5天00:00），endTime 首位=持续天数（5-7 → +5天）；对齐线上 day5 act83 startTime=1797868800/endTime=1798300800（+5天）与 84/LoginRewardHelper 19 同型语义"
            },
            clientContract = new
            {
                dataCls = "ActivityType2Data（模块174846）：init 读 short count，每档 int lifetime+int serverBuy+5 int(areaBuy,areabuyReward,bargainData,dailyData,guildBuyData)，末尾 sumRMB/trueByIndex；checkPurchaseLimit 优先 dayCount 按 dailyData 计算剩余，否则 count 按 lifetimeBuyData；surplusBuyCount 同时校验 count 与 dayCount；sendBuy(index) 对 payId 档调用 Recharge.showReCharge(payId, RechargeType.activity=1, 1000*id+index)",
                cc = "ActivityType2CC（模块968456）：type=ActType.t2；C25/2 请求由 Activity.handleAwardLogic type2 写 int(id)+short(index)+short(0)+short(1)（10字节）；S25/2 由 ActivityBCC.doAwardChange 读 bool+int 后交 ActivityType2Data.update 读 short+5 int；S25/7 doReceivedOneInfo 重新 init 刷新 dailyData",
                panel = "OSATarget2Panel3（皮肤 OSADailyType3Skin，showType=3）+ OSATargetItemRender3（点击 btn_buy 校验奖励后 s.sendBuy(index)）；83 pageSkin=OSADailyType3Skin；ActivityBtnConfig[83] type=2/classify=142/sort=11/showType=2/tableName=火龙直购/redPoint=1/activityHide=0",
                entry = "ActivityBtnConfig[83] type=2/classify=142/sort=11/tapImg=titileImg_chaozhi/title=act2show3_bg7_jpg/tableName=火龙直购；ActivityConfig[83] 直购礼包/timeType=3/4-0:0~5-7/openLevel=602/activityType=2/pageSkin=OSADailyType3Skin",
                recharge = "Recharge.showReCharge(payId,1,param) → C27/110 预检 → C3/19 本地内购确认（测试环境不产生真实支付）：param=83*1000+index=83001..83004，payId 1002/17/311/312 对应 RechargeListConfig rmb 30/98/328/648；购买成功后推送 S27 充值状态与 S25/7 type2 状态"
            },
            rules = new
            {
                open = "ActivityHelper.IsOpen(83)：SupportedIds 含83 + OpenSystems 含602 + 个人窗口 [建角日零点+4天, +5天)",
                purchase = "C25/2 对 83 全部档位拒绝「该档位需通过充值直购购买。」；客户端仅走 showReCharge(payId,1,param)。RechargePurchaseHelper 分派 Type2DailyPurchaseHelper.ValidateDirect/BuyDirect：校验开放/档位/payId/日限购/累计限购 → 发 rewards → 更新计数 → 日志",
                limit = "每日限购 dayCount=1（仅档1 包装礼包1，limitDesc 每日限购）：Progress 键 83:day(UTC+8 yyyyMMdd)/83:1:daily，跨日清零 daily 保留 total；活动限购 count=1/3/5（档2/3/4 直购礼包2/3/4，limitDesc 活动限购）：83:{index}:total 达上限拒绝「火龙直购该档位限购次数已达上限。」",
                badPay = "支付档与配置 payId 不匹配/档位不存在/活动未开放/次数已满均拒绝且无副作用（候选事务回滚）",
                noPayment = "本地测试通过内购确认流程模拟支付（不产生真实支付、不请求外部渠道）；仅消耗账号内的本地充值确认状态，不涉及真实支付/内购"
            },
            onlineDay5 = new
            {
                at = "2026-12-21T16:22:34.555Z（本地 2026-12-22 00:22 +08:00，只读 CDP 9237，Runtime.evaluate）",
                evidence = "analysis/9377/day5-373-online-r137-20261222/online-day5-newacts-20261222.json",
                openDayAddOne = 5,
                serverOpenDay = 4,
                act83 = new
                {
                    exists = true,
                    open = true,
                    isSendCreate = true,
                    startTime = 1797868800,
                    endTime = 1798300800,
                    canReward = false,
                    lifetimeBuyData = new[] { 0, 0, 0, 0 },
                    dailyData = new[] { 0, 0, 0, 0 },
                    sumRMB = 0,
                    trueByIndex = 0,
                    note = "线上 day5 act83 open=true，窗口 +5天；初始各档已购 0（数组下标 1..4）；全部档带 payId 故客户端 canReward=false"
                },
                added = new[] { 81, 83, 84, 85, 86, 3285, 20001 },
                removed = new[] { 182, 3284 },
                note = "83 火龙直购为 day5 相对 day4 新增活动；81 火龙任务/20001 闯关礼包与 3285/3284/182 入口差异为后续轮次"
            },
            notImplemented = new[]
            {
                "本轮仅接入 83 火龙直购；ActivityType2Config 其余大量直购/活动档位（含 81/20001 等）未逐一接入",
                "原生 OSATarget2Panel3/OSATargetItemRender3 真实鼠标点击未自动化（使用原生协议 Recharge.showReCharge 触发 C27/110+C3/19，openWin 冒烟+截图）",
                "未在线上 9377 做任何充值/购买写操作；线上仅只读观测初始状态；本地内购确认为测试环境模拟，不产生真实支付",
                "day5 其余新增 81 火龙任务/20001 闯关礼包与 3285/3284/182 入口差异为后续轮次"
            },
            verification = new
            {
                round = 140,
                date = "2026-12-22",
                evidence = "analysis/9377/day5-firedirect83-r140-verification-20261222.json",
                evidenceDir = "analysis/9377/day5-firedirect83-r140-20261222/"
            }
        };
    }

    /// <summary>只读诊断：闯关礼包20001配置/6档按大陆分组(payId 345/313/302)/个人第5天窗口/S0/96 dailyMainLandLv 与 OSATarget2Panel19 契约/线上day5只读取证，不写角色数据。</summary>
    /// <param name="config">固定配置。</param>
    public static object StatusChuangGuan(GameConfig config)
    {
        ValidateConfig(config, ChuangGuanGiftId);
        JsonElement ac = config.Table("ActivityConfig").GetProperty(ChuangGuanGiftId.ToString(CultureInfo.InvariantCulture));
        JsonElement btn = config.Table("ActivityBtnConfig").GetProperty(ChuangGuanGiftId.ToString(CultureInfo.InvariantCulture));
        JsonElement rechargeList = config.Table("RechargeListConfig");
        JsonElement[] rows = OrderedRows(config, ChuangGuanGiftId);
        object[] tiers = rows.Select(row =>
        {
            RewardInfo[] rewards = RewardHelper.Read(row.GetProperty("rewards"));
            int payId = Int(row, "payId");
            JsonElement price = payId > 0 && rechargeList.TryGetProperty(payId.ToString(CultureInfo.InvariantCulture), out JsonElement priceRow)
                ? priceRow : default;
            return (object)new
            {
                index = Int(row, "index"),
                land = Int(row, "land"),
                payId,
                rmb = price.ValueKind == JsonValueKind.Object ? Int(price, "rmb") : 0,
                yb = price.ValueKind == JsonValueKind.Object ? Int(price, "yb") : 0,
                count = Int(row, "count"),
                dayCount = Int(row, "dayCount"),
                showType = Int(row, "showType"),
                limitDesc = row.TryGetProperty("limitDesc", out JsonElement limitDesc) ? limitDesc.GetString() : "",
                hasCost = row.TryGetProperty("cost", out JsonElement cost) && cost.ValueKind == JsonValueKind.Object,
                rewards = rewards.Select(item => new { item.Type, item.Id, item.Count }).ToArray()
            };
        }).ToArray();
        object[] landGroups = rows.GroupBy(row => Int(row, "land")).OrderBy(group => group.Key).Select(group => (object)new
        {
            land = group.Key,
            indexes = group.Select(row => Int(row, "index")).ToArray(),
            payIds = group.Select(row => Int(row, "payId")).ToArray(),
            rmbs = group.Select(row => Int(rechargeList.GetProperty(Int(row, "payId").ToString(CultureInfo.InvariantCulture)), "rmb")).ToArray()
        }).ToArray();
        int totalType2Ids = config.Table("ActivityType2Config").EnumerateObject().Count();
        return new
        {
            implemented = true,
            activityId = ChuangGuanGiftId,
            activityType = 2,
            name = Name(ChuangGuanGiftId),
            config = new
            {
                activityCount = totalType2Ids,
                tierCount = rows.Length,
                landGroups,
                tiers
            },
            activity = new
            {
                tabName = ac.GetProperty("tabName").GetString(),
                timeType = Int(ac, "timeType"),
                startTime = ac.GetProperty("startTime").GetString(),
                endTime = ac.GetProperty("endTime").GetString(),
                openLevel = Int(ac, "openLevel"),
                pageSkin = ac.TryGetProperty("pageSkin", out JsonElement skin) ? skin.GetString() ?? "" : ""
            },
            button = new
            {
                type = Int(btn, "type"),
                classify = Int(btn, "classify"),
                sort = Int(btn, "sort"),
                activityHide = Int(btn, "activityHide"),
                tableName = btn.TryGetProperty("tableName", out JsonElement tableName) ? tableName.GetString() : ""
            },
            miscConfig = new
            {
                chuangguanGiftPayId = config.Table("MiscConfig").GetProperty("chuangguanGiftPayId").EnumerateArray()
                    .Select(item => item.GetInt32()).ToArray()
            },
            timeWindow = new
            {
                timeType = 0,
                startTime = "4-0:0",
                endTime = "5-0:0",
                durationSeconds = 86400,
                rule = "个人开服日零点+4天00:00 至 +5天00:00（第5天全天）；线上只读 day5 act20001 startTime=1797868800/endTime=1797955200 相差 86400s 同型"
            },
            dailyMainLand = new
            {
                message = "S0/96 Setting.postDailyMainLand（PackageID.Default=0，msg=96，int dailyMainLandLv）",
                formula = "Math.Max(1, Counters[mainland:land])，与客户端 iSubRoles.mainLandLv=EnProp.mainland(165) 同口径；线上只读复核 iSetting.dailyMainLandLv=9=iSubRoles.mainLandLv=9",
                login = "登录初始化主动推送 S0/96；切图改变最高大陆等级时在 MainlandHandler.SendMainlandChangesAsync 重推 S0/96",
                panelFilter = "OSATarget2Panel19.getList：ActivityType2Config[activityID] 过滤 t.land == iSetting.dailyMainLandLv（land=7 显示档1..3，land=8 显示档4..6，其他等级不显示）",
                bubble = "ActivityType2CC.getOpenChuangGuanAct：遍历 MiscConfig.chuangguanGiftPayId=[20001..20012]，对已打开且未 condHide 的活动过滤 land==dailyMainLandLv 非空时显示 ChuangGuanGift 气泡/自定义UI 536；checkShowBubble 绑定 iSetting.postDailyMainLand 与活动变更。本地仅接入 20001"
            },
            clientContract = new
            {
                dataCls = "ActivityType2Data（模块174846）：init 读 short count + 每档 int lifetime+int serverBuy+5×int(areaBuy,areabuyReward,bargainData,dailyData,guildBuyData) + int sumRMB + int trueByIndex；lifetimeBuyData[index]>=count 表示已购；sendBuy(index) 对带 payId 档调用 Recharge.showReCharge(payId, RechargeType.activity=1, 1000*id+index)（param=20001001..20001006）",
                cc = "ActivityType2CC（模块968456）：type=ActType.t2；C25/2 协议 10 字节（int id + short index + short0 + short1），带 payId 档客户端从不发送 C25/2；直购成功后 S25/7 重推全量状态",
                panel = "OSATarget2Panel19（皮肤 ChuangGuanGiftSkin）+ ChuangGuanMoneyItem/ItemIcon13（模块898533）：getList 按 dailyMainLandLv 过滤 land；btnBuy 标签 rmb+\"元抢购\"，lifetimeBuyData[index]>=count 切换 buyImg；setTime 读 actData.getLeftTime() 倒计时",
                entry = "ActivityBtnConfig[20001] type=2/sort=1/classify=160/activityHide=1/tableName=闯关礼包；ActivityConfig[20001] 闯关礼包/timeType=0/4-0:0~5-0:0/openLevel=602/activityType=2；activityHide=1 表示无常规活动按钮入口，按 MiscConfig.chuangguanGiftPayId 走气泡/自定义UI 536",
                recharge = "Recharge.showReCharge(payId,1,param) → C27/110 预检 → C3/19 本地内购确认（测试环境模拟，不产生真实支付）：payId 345/313/302 对应 RechargeListConfig rmb 6/12/30；购买成功后 RechargePurchaseHandler 推送 S27 充值状态与重推 S25/7"
            },
            rules = new
            {
                open = "ActivityHelper.IsOpen(20001)：SupportedIds 含20001 + OpenSystems 含602 + 个人窗口 [建角日零点+4天, +5天)（timeType=0）",
                purchase = "C25/2 对 20001 全部档拒绝「该档位需通过充值直购购买。」；客户端只走 showReCharge(payId,1,param)。RechargePurchaseHelper 分派 Type2DailyPurchaseHelper.ValidateDirect/BuyDirect：校验开放/档位/payId匹配/land==dailyMainLandLv/count累计限购 → 发 rewards → 计数 → 日志",
                limit = "每档 count=1（活动限购1次）：Progress 键 20001:{index}:total，达上限拒绝「闯关礼包该档位限购次数已达上限。」；无 dayCount 故无每日重置",
                land = "ValidateDirect 校验档位 land 必须等于当前角色最高大陆等级（Math.Max(1, mainland:land)）；跨大陆选档/请求被拒「当前大陆等级无法购买闯关礼包该档位。」且无副作用",
                badPay = "支付档与配置 payId 不匹配/档位不存在/活动未开放/次数已满均拒绝且无副作用（候选事务回滚）",
                noPayment = "本地测试通过内购确认流程模拟支付（不产生真实支付、不请求外部渠道）；仅使用本地确认状态，不涉及真实支付/内购"
            },
            onlineDay5 = new
            {
                at = "2026-12-21T17:57:21.384Z（本地 2026-12-22 01:57 +08:00，只读 CDP 9237 Runtime.evaluate，未点击/未写操作）",
                evidence = "analysis/9377/day5-chuangguan20001-r141-20261222/online-20001-recon.json",
                openDayAddOne = 5,
                serverOpenDay = 4,
                settingDailyMainLandLv = 9,
                subRoleMainLandLv = 9,
                zsLevel = 90,
                act20001 = new
                {
                    exists = true,
                    open = true,
                    isSendCreate = true,
                    startTime = 1797868800,
                    endTime = 1797955200,
                    windowSeconds = 86400,
                    canReward = false,
                    lifetimeBuyData = new[] { 0, 0, 0, 0, 0, 0 },
                    dailyData = new[] { 0, 0, 0, 0, 0, 0 },
                    sumRMB = 0,
                    trueByIndex = 0,
                    note = "线上 day5 act20001 open=true，窗口 86400s；线上角色 dailyMainLandLv=9 所以 OSATarget2Panel19 当前过滤为空（7/8大陆玩家可见档位1..3/4..6）"
                },
                added = new[] { 81, 83, 84, 85, 86, 3285, 20001 },
                removed = new[] { 182, 3284 }
            },
            notImplemented = new[]
            {
                "仅接入 20001（MiscConfig.chuangguanGiftPayId 中 20002..20012 本地无配置/未开放）；ActivityType2Config 其余直购档位未逐一接入",
                "未在线上 9377 做任何充值/购买写操作；线上仅只读观测初始状态与 S0/96 值；本地内购确认为测试环境模拟，不产生真实支付",
                "原生 OSATarget2Panel19/ChuangGuanGift 气泡及自定义UI 536 真实鼠标点击未自动化（使用原生 Recharge.showReCharge 入口 + openWin 冒烟 + S25/7/S0/96 抓包 + 截图）",
                "day5 剩余 81 火龙任务（type7 17档任务进度）与 3285/3284/182 入口差异核对为后续轮次"
            },
            verification = new
            {
                round = 141,
                date = "2026-12-22",
                evidence = "analysis/9377/day5-chuangguan20001-r141-verification-20261222.json",
                evidenceDir = "analysis/9377/day5-chuangguan20001-r141-20261222/"
            }
        };
    }

    /// <summary>只读诊断：火龙好礼84配置/3档/timeType=3窗口/规则/客户端契约与线上day5取证，不写角色数据。</summary>
    /// <param name="config">固定配置。</param>
    public static object Status(GameConfig config)
    {
        ValidateConfig(config, FireDragonGiftId);
        JsonElement ac = config.Table("ActivityConfig").GetProperty(FireDragonGiftId.ToString(CultureInfo.InvariantCulture));
        JsonElement btn = config.Table("ActivityBtnConfig").GetProperty(FireDragonGiftId.ToString(CultureInfo.InvariantCulture));
        JsonElement[] rows = OrderedRows(config, FireDragonGiftId);
        object[] tiers = rows.Select(row =>
        {
            RewardInfo[] rewards = RewardHelper.Read(row.GetProperty("rewards"));
            JsonElement cost = row.GetProperty("cost");
            return (object)new
            {
                index = Int(row, "index"),
                giftName = row.TryGetProperty("giftName", out JsonElement giftName) ? giftName.GetString() : "",
                giftSort = Int(row, "giftSort"),
                showType = Int(row, "showType"),
                rpType = Int(row, "rpType"),
                dayCount = Int(row, "dayCount"),
                cost = new { type = Int(cost, "type"), id = Int(cost, "id"), count = cost.GetProperty("count").GetInt64() },
                rewards = rewards.Select(item => new { item.Type, item.Id, item.Count }).ToArray()
            };
        }).ToArray();
        int totalType2Ids = config.Table("ActivityType2Config").EnumerateObject().Count();
        return new
        {
            implemented = true,
            activityId = FireDragonGiftId,
            activityType = 2,
            name = Name(FireDragonGiftId),
            config = new
            {
                activityCount = totalType2Ids,
                tierCount = rows.Length,
                tiers
            },
            activity = new
            {
                tabName = ac.GetProperty("tabName").GetString(),
                timeType = Int(ac, "timeType"),
                startTime = ac.GetProperty("startTime").GetString(),
                endTime = ac.GetProperty("endTime").GetString(),
                openLevel = Int(ac, "openLevel"),
                pageSkin = ac.TryGetProperty("pageSkin", out JsonElement skin) ? skin.GetString() : ""
            },
            button = new
            {
                type = Int(btn, "type"),
                classify = Int(btn, "classify"),
                sort = Int(btn, "sort"),
                activityHide = Int(btn, "activityHide"),
                showType = Int(btn, "showType"),
                tableName = btn.TryGetProperty("tableName", out JsonElement tableName) ? tableName.GetString() : "",
                title = btn.TryGetProperty("title", out JsonElement title) ? title.GetString() : ""
            },
            timeWindow = new
            {
                timeType = 3,
                startDayOffset = 4,
                durationDays = 5,
                rule = "timeType=3：startTime 首位=个人开服日零点偏移天（4-0:0 → 第5天00:00），endTime 首位=持续天数（5-7 → +5天）；对齐线上 day5 act84 startTime=1797868800/endTime=1798300800（+5天）与 LoginRewardHelper 19 同型语义"
            },
            clientContract = new
            {
                dataCls = "ActivityType2Data（模块174846）：init 读 short count，每档读 int lifetime+int serverBuy+5 int(areaBuy,areabuyReward,bargainData,dailyData,guildBuyData)，末尾 sumRMB/trueByIndex；update 读 short index + 5 int 更新 lifetime/serverBuy/areaBuy/areabuyReward/bargain；checkPurchaseLimit 优先 dayCount 按 dailyData 计算剩余；canReward/checkRp 校验 rpType=1(moneyE)、needRecharge<=sumRMB、cost 足够与日限购剩余；sendBuy(index) 无 payId 时调用 isConsumeEnoughAsync(cost) → iActivity.sendReward(id,index)",
                cc = "ActivityType2CC（模块968456）：type=ActType.t2；C25/2 请求由 Activity.handleAwardLogic type2 写 int(id)+short(index)+short(0)+short(1)（10字节）；S25/2 由 ActivityBCC.doAwardChange 读 bool+int 后交 ActivityType2Data.update 读 short+5 int；S25/7 doReceivedOneInfo 重新 init 刷新 dailyData",
                panel = "OSATarget2Panel3（OSADailyType3Skin，showType2 列表）+ OSATargetItemRender3（点击 btn_buy 校验 cond 后 s.sendBuy(index)）；84 pageSkin=OSADailyType3Skin4；ActivityBtnConfig[84] type=2/classify=142/sort=12/showType=2/tableName=火龙好礼/activityHide=0",
                entry = "ActivityBtnConfig[84] type=2/classify=142/sort=12/activityHide=0/showType=2/title=act2show3_bg8_jpg；ActivityConfig[84] 火龙好礼/timeType=3/4-0:0~5-7/openLevel=602/activityType=2/pageSkin=OSADailyType3Skin4"
            },
            rules = new
            {
                open = "ActivityHelper.IsOpen(84)：SupportedIds 含84 + OpenSystems 含602 + 个人窗口 [建角日零点+4天, +5天)",
                purchase = "C25/2{int 84, short index, short 0, short 1}：校验活动开放/档位存在/无 payId/日限购未满 → 扣 cost 灵符(type0,id33)×68888/258888/999999 → 发 rewards（10152×1/3/10 + 元宝(type0,id1)×500000×3/2000000×3/8000000×3）→ 当日与累计计数+1 → 日志",
                limit = "每日限购 dayCount=20/10/5：Progress 键 84:day(UTC+8 yyyyMMdd)/84:{index}:daily/84:{index}:total；跨日清零 daily 保留 total；达到上限拒绝「火龙好礼该档位今日购买次数已达上限。」",
                cost = "灵符不足由 RewardHelper.Consume 拒绝「货币不足。」；无副作用（候选事务回滚）",
                idempotent = "非法档位/payId档/满额/材料不足均拒绝且不改角色数据；计数写入角色存档，重登 S25/7 恢复",
                noPayment = "无 payId，仅消耗游戏内货币 33 灵符，不涉及充值/内购/真实支付"
            },
            onlineDay5 = new
            {
                at = "2026-12-21T16:22:34.555Z（本地 2026-12-22 00:22 +08:00，只读 CDP 9237，Runtime.evaluate）",
                evidence = "analysis/9377/day5-373-online-r137-20261222/online-day5-newacts-20261222.json",
                openDayAddOne = 5,
                serverOpenDay = 4,
                act84 = new
                {
                    exists = true,
                    open = true,
                    isSendCreate = true,
                    startTime = 1797868800,
                    endTime = 1798300800,
                    canReward = true,
                    lifetimeBuyData = new[] { 0, 0, 0 },
                    dailyData = new[] { 0, 0, 0 },
                    note = "线上 day5 act84 open=true，窗口 +5天；初始各档已购 0（数组下标 1..3）"
                },
                added = new[] { 81, 83, 84, 85, 86, 3285, 20001 },
                removed = new[] { 182, 3284 },
                note = "84 火龙好礼为 day5 相对 day4 新增活动；83/81/20001 与 3285/3284/182 入口差异为后续轮次"
            },
            notImplemented = new[]
            {
                "ActivityType2Config 其余大量直购/活动档位未逐一接入；本轮仅对齐线上 day5 开放且无 payId 的 84 火龙好礼",
                "原生 OSATarget2Panel3/OSATargetItemRender3 真实鼠标点击未自动化（原生协议 C25/2 + S25/2 + S25/7 + openWin 冒烟）",
                "未在线上 9377 做任何购买写操作；线上仅只读观测初始状态",
                "day5 其余新增 81 火龙任务/83 直购礼包/20001 闯关礼包与 3285/3284/182 入口差异为后续轮次"
            },
            verification = new
            {
                round = 139,
                date = "2026-12-22",
                evidence = "analysis/9377/day5-firegift84-r139-verification-20261222.json",
                evidenceDir = "analysis/9377/day5-firegift84-r139-20261222/"
            }
        };
    }
}
