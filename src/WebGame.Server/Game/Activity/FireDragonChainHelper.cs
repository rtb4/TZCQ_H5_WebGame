using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 火龙系列一条链：火龙达标(172) → 火龙任务(81，产出龙焰币360102) → 火龙宝库(85，消耗龙焰币)。
/// </summary>
/// <remarks>
/// 原服这三项都是绝对排期（2025 年的真实日期或跨周周期），本地开服第 2 天永远落在窗口外，
/// 因此这里只把「开放窗口」换成本地口径（角色个人开服 1~6 天），
/// 内容、奖励、价格、限购全部照 ActivityType7Config / ActivityType43Config 原表，不另造数值。
/// 进度只接真实数据源：达标=火龙之心阶位(装备合成 34 族，type210)，
/// 任务=累计登录天数(type237)、盘古地图真实击杀(type361，场景 39041~39101 / 39401~39445)、
/// 剑神密藏(天命赐福80)累计抽奖次数(type357)、火龙任务礼包82已买档数(type353)、
/// 本活动前16档已领取数量(type238)。
/// </remarks>
internal static class FireDragonChainHelper
{
    /// <summary>火龙之心装备合成族号与页签（ComposeConfig 34 火龙之心 / 1 阶位页）。</summary>
    private const int HeartComposeType = 34;
    private const int HeartComposeTab = 1;

    /// <summary>火龙达标：火龙之心(境界)等级七档。</summary>
    internal const int TrialId = 172;
    /// <summary>火龙任务：十七档，前九档产出龙焰币。</summary>
    internal const int TaskId = 81;
    /// <summary>火龙宝库：十二格兑换，货币龙焰币。</summary>
    internal const int BankId = 85;
    /// <summary>火龙任务礼包：四档，81 第16档的购买数据源。</summary>
    internal const int PackId = 82;

    /// <summary>
    /// 与火龙宝库同一套 type43 面板的其余五座宝库（各取首期，原表排期都在开服 30 天以后）：
    /// 572 八荒宝库(360109 至尊龍金)、862 龙墟宝库(360112 炽黯之契)、1803 武神宝库(100027)、
    /// 1991 庆典宝库(360902)、2079 瞬灭宝库(360920)。面板、协议、限购类型与 85 完全一致，
    /// 只有货币与商品表不同，所以共用同一套状态与兑换实现。
    /// 2020 时光甄选(100028)、2609 助威商店(360922)、2944 庆典宝库Skin9(360926) 是另一种 pageSkin，
    /// 整表带开服天数条件 showC；面板与协议仍是 type43，同样走这套实现。
    /// </summary>
    private static readonly int[] OtherBankIds =
        [572, 862, 1803, 1991, 2079, 2020, 2609, 2944];

    /// <summary>本地开放窗口：火龙任务/宝库/达标/任务礼包自建角当天起常开（原为个人第 1~6 天）。</summary>
    private const int OpenFromDay = 1;

    /// <summary>
    /// 整表带 showC 开服天数条件的宝库：2020 时光甄选(40/47/51/57/73/76 天)、2609 助威商店(1/15 天)、
    /// 2944 庆典宝库 Skin9(8 天)。条件本身是全服开服天数口径，个人第 1~6 天的窗口与它互不相容
    /// （个人窗口永远到不了第 8/40 天），因此这三座改按全服开服天数开放，窗口一直放到第 90 天。
    /// </summary>
    private static readonly int[] ServerDayBanks = [2020, 2609, 2944];
    /// <summary>全服开服天数窗口，覆盖 2020 最后一档 76 天并留余量。</summary>
    private const int ServerDayOpenTo = 90;

    /// <summary>
    /// 不等原服排期、商品条件直接放行的宝库：2020 时光甄选的 38 格 showC 要求
    /// 开服 40/47/51/57/73/76 天，本地全服只有第 26 天，面板会是空货架。
    /// 按要求直接全开：服务端跳过 showC 校验，客户端在适配层清掉这几行的 showC。
    /// </summary>
    private static readonly int[] ForcedOpenBanks = [2020];

    /// <summary>宝库限购计数键前缀（按活动号隔离，五座宝库互不共用次数）。</summary>
    private const string BankKeyPrefix = "type43-bank:";
    /// <summary>盘古地图真实击杀累计键。</summary>
    private const string PanGuKillKey = "fire-dragon:pg-kills";

    /// <summary>盘古领土/盘古禁地的场景区间，与 ActivityType7Config[81] 的 param 一致。</summary>
    private static readonly (int From, int To)[] PanGuRanges = [(39041, 39101), (39401, 39445)];

    internal static bool IsSupported(int id) =>
        id is TrialId or TaskId or PackId || id == BankId || OtherBankIds.Contains(id);

    internal static bool IsBank(int id) => id == BankId || OtherBankIds.Contains(id);

    /// <summary>本地口径的开放判定：系统 602 已开且角色个人开服天数在窗口内。</summary>
    internal static bool Open(RoleInfo role, GameConfig config, int id)
    {
        if (!IsSupported(id)) return false;
        if (ServerDayBanks.Contains(id))
        {
            int serverDay = config.ServerOpenDay;
            if (serverDay < 1 || serverDay > ServerDayOpenTo) return false;
        }
        // 火龙任务(81)/火龙宝库(85)/火龙达标(172)/火龙任务礼包(82) 原窗口是个人开服 1~6 天，
        // 本地老号（如逍遥人生建角已 50+ 天）早就超过窗口，火龙宝库面板里的「火龙任务」
        // 整页消失。改为建角即常开，仍要求 ActivityConfig 的 openLevel 系统（602/737）已开。
        else if (role.PersonalOpenDay < OpenFromDay) return false;
        JsonElement entry = config.Entry("ActivityConfig", id);
        if (entry.TryGetProperty("openLevel", out JsonElement system) &&
            !role.Game.OpenSystems.Contains(system.GetInt32()))
            return false;
        return true;
    }

    /// <summary>本地窗口的展示时段：从建角当天零点起算，覆盖整个窗口。</summary>
    /// <param name="role">角色。</param><param name="config">固定配置。</param><param name="id">活动号。</param>
    /// <returns>起止Unix秒。</returns>
    internal static (int start, int end) Times(RoleInfo role, GameConfig config, int id)
    {
        if (ServerDayBanks.Contains(id))
        {
            // 这三座的商品按全服开服天数解锁，倒计时也必须用同一口径，否则第7天面板就消失。
            DateTimeOffset zero = config.ServerOpenTime.ToOffset(TimeSpan.FromHours(8)).Date;
            int s = checked((int)zero.ToUnixTimeSeconds());
            int e = checked((int)zero.AddDays(ServerDayOpenTo).ToUnixTimeSeconds());
            return (s, e);
        }
        DateTimeOffset origin = new(role.PersonalOpenTime.Date, role.PersonalOpenTime.Offset);
        int start = checked((int)origin.ToUnixTimeSeconds());
        // 火龙链改为常开后不再有「第7天结束」的倒计时，终点与570/十八等常开活动一致取无限，
        // 否则面板会显示已结束并且 25/7 的状态判定把页签关掉。
        int end = int.MaxValue;
        return (start, end);
    }

    /// <summary>把真实进度写进活动状态，只处理已接通的类型。</summary>
    internal static void Refresh(RoleInfo role, GameConfig config)
    {
        if (Open(role, config, TrialId))
        {
            // 火龙之心是装备合成 34 族的阶位，不是飞升等级：按已拥有的最高阶物品（37 阶=200034）取阶数。
            int level = HeartLevel(role, config);
            foreach (JsonProperty entry in config.Entry("ActivityType7Config", TrialId).EnumerateObject())
            {
                JsonElement rule = entry.Value;
                if (rule.GetProperty("type").GetInt32() != 210) continue;
                int index = rule.GetProperty("index").GetInt32();
                int target = rule.GetProperty("target").GetInt32();
                role.Game.Activities.Progress[ActivityHelper.Key(TrialId, index)] =
                    Math.Min(target, Math.Max(0, level));
            }
        }

        if (!Open(role, config, TaskId)) return;
        int loginDays = Math.Max(0, role.PersonalOpenDay);
        int kills = role.Game.Counters.GetValueOrDefault(PanGuKillKey);
        // 第10~15档=剑神密藏(天命赐福)累计抽奖次数；第16档=已买火龙任务礼包档数；
        // 第17档=本活动前16档已领取数量，三者都读真实系统计数，不写假进度。
        int divineDraws = DivineBlessingHelper.Read(role, "total");
        int packs = FireDragonPackHelper.BoughtCount(role, config);
        foreach (JsonProperty entry in config.Entry("ActivityType7Config", TaskId).EnumerateObject())
        {
            JsonElement rule = entry.Value;
            int index = rule.GetProperty("index").GetInt32();
            int target = rule.GetProperty("target").GetInt32();
            int value = rule.GetProperty("type").GetInt32() switch
            {
                237 => Math.Min(target, loginDays),
                361 => Math.Min(target, kills),
                357 => Math.Min(target, divineDraws),
                353 => Math.Min(target, packs),
                238 => Math.Min(target, ClaimedCount(role, rule)),
                _ => -1
            };
            if (value < 0) continue;
            string key = ActivityHelper.Key(TaskId, index);
            role.Game.Activities.Progress[key] = Math.Max(
                role.Game.Activities.Progress.GetValueOrDefault(key), value);
        }
    }

    /// <summary>
    /// 火龙之心当前阶位：装备合成 34 族（ComposeConfig 34 / 面板 EquipComposeType_Hlzx）
    /// 每阶的产物就是下一阶本体（200001~200400 / 9200xxx），阶数即配方 index。
    /// 阶位要按「已合成到第几阶」取，不能只看背包：高一阶会吃掉低一阶本体，
    /// 玩家把火龙之心一路合上去以后背包里一件都不剩（逍遥人生合成记录 1~51 阶齐全、
    /// 背包 0 件），只看物品会把 51 阶判成 0 阶，达标页七档全部显示未完成。
    /// 因此取两处事实的最大值：已合成记录 compound:{族}:{页}:{序}:count 与背包/身上现存最高阶。
    /// </summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <returns>火龙之心阶位，从未合成过时为 0。</returns>
    internal static int HeartLevel(RoleInfo role, GameConfig config)
    {
        if (!config.TryEntry("ItemComposeCostConfig", HeartComposeType, out JsonElement family) ||
            !family.TryGetProperty(HeartComposeTab.ToString(CultureInfo.InvariantCulture), out JsonElement recipes))
            return 0;
        Dictionary<int, int> rankByItem = [];
        int best = 0;
        string prefix = $"compound:{HeartComposeType}:{HeartComposeTab}:";
        foreach (JsonProperty recipe in recipes.EnumerateObject())
        {
            if (!recipe.Value.TryGetProperty("index", out JsonElement indexElement) ||
                indexElement.ValueKind != JsonValueKind.Number)
                continue;
            int rank = indexElement.GetInt32();
            // 已合成记录：成功合成过一次即为到达该阶，与背包是否还留着本体无关。
            if (role.Game.Counters.GetValueOrDefault($"{prefix}{rank}:count") > 0 && rank > best)
                best = rank;
            if (!recipe.Value.TryGetProperty("giveItem", out JsonElement give) ||
                !give.TryGetProperty("id", out JsonElement itemId) ||
                !give.TryGetProperty("type", out JsonElement itemType) || itemType.GetInt32() != 1)
                continue;
            rankByItem[itemId.GetInt32()] = rank;
        }
        foreach (ItemInfo item in role.Game.Items)
            if (rankByItem.TryGetValue(item.ItemId, out int rank) && rank > best) best = rank;
        return best;
    }

    /// <summary>按 param 里的 81001~81016 反查 81 前16档已领取数量。</summary>
    private static int ClaimedCount(RoleInfo role, JsonElement rule)
    {
        if (!rule.TryGetProperty("param", out JsonElement param) || param.ValueKind != JsonValueKind.Array)
            return 0;
        int claimed = 0;
        foreach (JsonElement entry in param.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Array || entry.GetArrayLength() == 0) continue;
            int taskNumber = entry[0].GetInt32();
            int index = taskNumber - TaskId * 1000;
            if (index > 0 && role.Game.Activities.Claimed.Contains(ActivityHelper.Key(TaskId, index)))
                claimed++;
        }
        return claimed;
    }

    /// <summary>盘古地图真实击杀累计，用于 type361 五档。</summary>
    internal static void OnKill(RoleInfo role, GameConfig config, GameplayEvent gameEvent)
    {
        if (gameEvent.Kind != "monster-kill" || gameEvent.Count <= 0) return;
        bool inRange = false;
        foreach ((int from, int to) in PanGuRanges)
            if (gameEvent.MapId >= from && gameEvent.MapId <= to) { inRange = true; break; }
        if (!inRange || !Open(role, config, TaskId)) return;
        int previous = role.Game.Counters.GetValueOrDefault(PanGuKillKey);
        role.Game.Counters[PanGuKillKey] = (int)Math.Min(int.MaxValue, previous + gameEvent.Count);
        Refresh(role, config);
    }

    /// <summary>宝库状态：每个格子的剩余限购次数，供 C25/7 的 type43 段使用。</summary>
    internal static short WriteBankState(RoleInfo role, GameConfig config, int id, GameByteWriter data)
    {
        JsonElement[] rules = config.Entry("ActivityType43Config", id)
            .EnumerateObject().Select(pair => pair.Value)
            .OrderBy(rule => rule.GetProperty("index").GetInt32()).ToArray();
        data.Int(rules.Length);
        foreach (JsonElement rule in rules)
        {
            int index = rule.GetProperty("index").GetInt32();
            int maximum = rule.GetProperty("limit").GetProperty("count").GetInt32();
            int used = Used(role, id, index, DailyLimit(rule));
            data.Int(index);
            data.Int(Math.Max(0, maximum - used));
        }
        return 43;
    }

    /// <summary>按原表价格扣宝库货币发商品，限购计数写角色计数器。</summary>
    internal static int ExchangeBank(RoleInfo role, GameConfig config, int id, short index, short count)
    {
        if (!IsBank(id)) throw new GameplayException("宝库活动编号无效。");
        if (count is < 1 or > 9999)
            throw new GameplayException("宝库兑换数量无效。");
        if (!Open(role, config, id))
            throw new GameplayException("宝库尚未开放。");
        if (!config.Entry("ActivityType43Config", id)
            .TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement rule))
            throw new GameplayException("宝库商品无效。");
        if (!ForcedOpenBanks.Contains(id) &&
            rule.TryGetProperty("showC", out JsonElement conditions) &&
            conditions.ValueKind == JsonValueKind.Array && conditions.GetArrayLength() > 0 &&
            !GameplayConditionHelper.Satisfied(role, config, conditions))
            throw new GameplayException("宝库商品条件尚未满足。");
        int maximum = rule.GetProperty("limit").GetProperty("count").GetInt32();
        bool daily = DailyLimit(rule);
        int used = Used(role, id, index, daily);
        if (used > maximum - count) throw new GameplayException("宝库限购次数不足。");
        // 2944 首格 costInfo 的 count 是 0（原表免费格），过滤掉避免按零数量结算。
        RewardInfo[] cost = RewardHelper.Read(rule.GetProperty("costInfo"))
            .Where(reward => reward.Count > 0)
            .Select(reward => reward with { Count = checked(reward.Count * count) }).ToArray();
        if (cost.Length > 0) RewardHelper.Consume(role, config, cost);
        RewardHelper.Apply(role, config, RewardHelper.Read(rule.GetProperty("goods"))
            .Select(reward => reward with { Count = checked(reward.Count * count) }));
        if (daily) role.Game.Counters[DayKey(id)] = Today();
        role.Game.Counters[BankKey(id, index)] = checked(used + count);
        return maximum - used - count;
    }

    /// <summary>宝库限购计数键：活动号 + 格子号，各宝库各自独立。</summary>
    private static string BankKey(int id, int index) => $"{BankKeyPrefix}{id}:{index}";

    /// <summary>每日重置限购的日期标记键。</summary>
    private static string DayKey(int id) => $"{BankKeyPrefix}day:{id}";

    /// <summary>limit.type 2 是每日限购（与 50 号宝库一致），1 是活动期期限购。</summary>
    private static bool DailyLimit(JsonElement rule) =>
        rule.GetProperty("limit").GetProperty("type").GetInt32() == 2;

    /// <summary>当前周期已兑换数量：每日档跨日读作零，不需要先写库。</summary>
    private static int Used(RoleInfo role, int id, int index, bool daily) =>
        daily && role.Game.Counters.GetValueOrDefault(DayKey(id)) != Today()
            ? 0 : Math.Max(0, role.Game.Counters.GetValueOrDefault(BankKey(id, index)));

    /// <summary>UTC+8 自然日标识，格式 yyyyMMdd。</summary>
    private static int Today() => int.Parse(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8))
        .ToString("yyyyMMdd", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
}
