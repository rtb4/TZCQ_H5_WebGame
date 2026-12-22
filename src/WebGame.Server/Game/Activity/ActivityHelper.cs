using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>按固定配置维护开服目标、首领悬赏、兑换与七日登录。</summary>
internal static class ActivityHelper
{
    /// <summary>候选活动编号按配置实例缓存；清单只依赖配置，命中后不再触碰大表。</summary>
    private static readonly ConditionalWeakTable<GameConfig, int[]> candidates = new();

    /// <summary>本批有完整配置及协议适配的活动编号。</summary>
    public static readonly int[] SupportedIds = [18, 42, 43, 46, 47, 48, 49, 50, 62, 63, 64, 65, 66, 67, 68, 69, 70, 71, 72, 73, 74, 75, 76, 77, 1221, 1311, 1312, 1313,
        173, 176, 177, 178, 179, 180, 181, 204, 376, 377, 378, 578, 839, 840, 888, 1906, 1907, 1908, 88901, 88902, 2403, 2424,
        // 2602绿茵献礼：绿茵争锋庆典的type2灵符/直购混合礼包（三档，配置现成），
        // 原表2026.6.29~7.22绝对期次，本地随系统602常开，见 CelebrationGiftHelper。
        2602,
        // 1930是type8「古路必买」星域特权投资，四档充值投资 + 逐日领奖，见 StarryInvestmentHelper。
        1930,
        // 1810是type8「武神投资」武神特权投资，前三档充值 + 388元合集档 + 逐日领奖，见 WushenInvestmentHelper。
        1810,
        // 火龙一条链：达标172(境界等级) → 任务81(产出龙焰币360102) → 宝库85(消耗龙焰币)，见 FireDragonChainHelper。
        172, 81, 85,
        // 82火龙任务礼包：四档(1档充值+3档金币)，81第16档的购买数据源，见 FireDragonPackHelper。
        82,
        // 同一套 type43 面板的另外五座宝库：八荒572 / 龙墟862 / 武神1803 / 庆典1991 / 瞬灭2079，
        // 与火龙宝库85共用状态与兑换实现，见 FireDragonChainHelper.OtherBankIds。
        572, 862, 1803, 1991, 2079,
        // 单独接的三座：2020 时光甄选、2609 助威商店、2944 庆典宝库(Skin9)，
        // 同为 type43 面板但整表带开服天数 showC 条件（详见 FireDragonChainHelper 注释）。
        2020, 2609, 2944,
        // 1开服特惠是classify 9"开服活动"页唯一开服第1天即生效的非充值礼包；
        // 缺少它整页只剩未到日期的日程活动，玩家会表现为没有可点入口。
        1,
        // 570八荒神装：进度取EquipBaseConfig.baHuangPos十四部位已铸龙件数，
        // 集齐后领称号375/头像框551/聊天框552，与龙装页「激活全套」同一事实。
        570];

    /// <summary>创建不与其他活动冲突的条目键。</summary>
    /// <param name="id">活动编号。</param><param name="index">配置条目号。</param><returns>稳定复合键。</returns>
    public static string Key(int id, int index) => $"{id}:{index}";

    /// <summary>
    /// 活动列表候选编号：固定清单 + 按配置结构识别出的每日必买活动。
    /// 旧实现只用 SupportedIds 枚举列表，510/1713/2400/2404/2467~2470/2574/2575 这些
    /// 结构完全一致、只是没写进手写清单的每日必买永远进不了 25/1，客户端面板没有档位
    /// 可渲染，玩家看到的就是「每日必买没有可购买选项」。
    /// </summary>
    /// <param name="config">固定配置。</param><returns>去重后的候选活动编号。</returns>
    /// <remarks>
    /// 这份清单只由配置决定，与角色无关，必须按配置实例缓存：
    /// 每次击杀的活动差分要对它求值 3 遍（before/after/逐条过滤），而其中
    /// ActivityType67Helper.Ids 要扫整张 ActivityConfig(2546 条)，实测单次「通知耗时 ActivityChanges」
    /// 5309 次平均 84ms，越打越卡的主因就在这里，见 2026-12-22 修复记录。
    /// </remarks>
    /// <param name="config">固定配置。</param>
    /// <returns>去重后的候选活动编号；同一配置快照复用同一份数组。</returns>
    public static int[] CandidateIds(GameConfig config) =>
        candidates.GetValue(config, BuildCandidateIds);

    /// <summary>按当次配置快照构建候选编号清单，只在缓存缺失时执行一次。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>去重后的候选活动编号。</returns>
    private static int[] BuildCandidateIds(GameConfig config) =>
        [.. SupportedIds.Concat(DailyGiftPurchaseHelper.StructuralIds(config))
            .Concat(ActivityType67Helper.Ids(config))
            .Concat(ActivityType13Helper.Ids).Distinct()
            .Concat(TreasureShopHelper.Ids).Distinct()
            .Concat(TwelvePalaceHelper.LotteryIds).Concat(TwelvePalaceHelper.PalaceIds(config))
            .Concat(TrialTokenGiftHelper.Ids).Distinct()
            .Concat(CelebrationFeedHelper.Ids).Distinct()];

    /// <summary>依据角色事实刷新等级、普通转生、鸿蒙剑气及已领取子目标总数。</summary>
    /// <param name="role">候选角色及个人开服日历。</param><param name="config">固定配置。</param>
    public static void Refresh(RoleInfo role, GameConfig config)
    {
        ActivityStateInfo state = role.Game.Activities;
        FireDragonChainHelper.Refresh(role, config);
        if (IsOpen(role, config, 73))
        {
            state.SevenDayOpened = true;
            int threshold = config.Entry("ActivityType62_2Config", 73)
                .GetProperty("recharge").GetInt32();
            // UI明确以dayRmb+dayRmbCard检查今天真充，普通充值卡的dayRmbItem不能替代。
            // 达标后保存已解锁事实，避免跨日日累计归零又撤回此前获得的提前领取资格。
            if (threshold > 0 && RechargeHelper.DayRealAmount(role) >= threshold)
                state.SevenDayUnlocked = true;
        }
        foreach (int id in new[] { 63, 64, 1221 })
            foreach (JsonProperty entry in config.Entry("ActivityType7Config", id)
                .EnumerateObject())
            {
                int index = entry.Value.GetProperty("index").GetInt32();
                int target = entry.Value.GetProperty("target").GetInt32();
                // type8按客户端展示等级；param2001明确对应普通2/1分支，不合并额外转生。
                int value = id switch
                {
                    63 => ExpHelper.DisplayLevel(role),
                    64 => role.Game.RebirthLevel,
                    _ => LevelGrowthHelper.Level(role, 133, 1)
                };
                state.Progress[Key(id, index)] = Math.Min(target, Math.Max(0, value));
            }
        foreach (JsonProperty entry in config.Entry("ActivityType7Config", 62).EnumerateObject())
        {
            JsonElement rule = entry.Value;
            int index = rule.GetProperty("index").GetInt32();
            int source = rule.GetProperty("belongActId").GetInt32();
            int count = 0;
            // 总目标采用来源档位的领取事实，鸿蒙剑气与其他成长档位采用同一口径。
            if (source == 66)
                count = config.Entry("ActivityType58Config", 66).EnumerateObject().Count(item =>
                    state.Claimed.Contains(Key(66, item.Value.GetProperty("index").GetInt32())));
            else if (source is 63 or 64 or 65 or 1221)
                count = config.Entry("ActivityType7Config", source).EnumerateObject()
                    .Count(item => state.Claimed.Contains(Key(source, item.Value.GetProperty("index").GetInt32())));
            state.Progress[Key(62, index)] = count;
        }
        RefreshBaHuang(role, config);
    }

    /// <summary>八荒神装570按十四部位已铸龙件数记进度，与龙装页「激活全套」同一事实。</summary>
    /// <param name="role">角色。</param><param name="config">固定配置。</param>
    private static void RefreshBaHuang(RoleInfo role, GameConfig config)
    {
        if (!config.TryEntry("ActivityType7Config", 570, out JsonElement rows))
            return;
        int collected = DressHelper.BaHuangCollected(role, config);
        foreach (JsonProperty entry in rows.EnumerateObject())
        {
            int index = entry.Value.GetProperty("index").GetInt32();
            int target = entry.Value.GetProperty("target").GetInt32();
            role.Game.Activities.Progress[Key(570, index)] = Math.Min(target, collected);
        }
    }

    /// <summary>累计配置白名单内的真实击杀，首领悬赏另外核对实际副本类型。</summary>
    /// <param name="role">正在修改的角色。</param><param name="config">固定配置。</param>
    /// <param name="gameEvent">已经发生的权威玩法事件。</param>
    public static void OnEvent(RoleInfo role, GameConfig config, GameplayEvent gameEvent)
    {
        if (gameEvent.Kind != "monster-kill" || gameEvent.Count <= 0)
            return;
        if (IsOpen(role, config, 65))
        {
            foreach (JsonProperty entry in config.Entry("ActivityType7Config", 65).EnumerateObject())
            {
                JsonElement rule = entry.Value;
                if (!rule.GetProperty("param").EnumerateArray().Any(item => item.GetInt32() == gameEvent.Id))
                    continue;
                string key = Key(65, rule.GetProperty("index").GetInt32());
                long previous = role.Game.Activities.Progress.GetValueOrDefault(key);
                int target = rule.GetProperty("target").GetInt32();
                role.Game.Activities.Progress[key] =
                    (int)Math.Min(target, previous + Math.Min(gameEvent.Count, int.MaxValue));
            }
        }
        FireDragonChainHelper.OnKill(role, config, gameEvent);
        OpenServerBenefitsHelper.OnKill(role, config, gameEvent);
    }

    /// <summary>本角色在线秒推进，不补算离线时间，已开放天档同时累计。</summary>
    /// <param name="role">持账号门的候选角色。</param><param name="config">固定配置。</param>
    public static void AdvanceOnline(RoleInfo role, GameConfig config)
    {
        Refresh(role, config);
        if (IsOpen(role, config, 66))
            role.Game.Activities.OnlineSeconds = Math.Min(int.MaxValue - 1,
                role.Game.Activities.OnlineSeconds) + 1;
        if (!IsOpen(role, config, 73) || role.Game.Activities.SevenDayFinalClaimed)
            return;
        int limit = config.Entry("ActivityType62_2Config", 73).GetProperty("onlineTime").GetInt32();
        int opened = Math.Min(7, role.PersonalOpenDay);
        for (int index = 0; index < opened; index++)
            role.Game.Activities.SevenDayOnline[index] =
                Math.Min(limit - 1, role.Game.Activities.SevenDayOnline[index]) + 1;
    }

    /// <summary>检查活动系统开启事实、固定时间窗和第八天补领例外。</summary>
    /// <param name="role">角色。</param><param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param><returns>当前允许读取或操作。</returns>
    public static bool IsOpen(RoleInfo role, GameConfig config, int id)
    {
        if (RedPacketActivityHelper.IsSupported(id))
            return RedPacketActivityHelper.IsOpen(role, config, id);
        if (id == 18) return MaterialGiftPurchaseHelper.IsOpen(role, config);
        // 龙宫好礼49与材料礼包18同为type2每日礼包，但没有ActivityConfig时间行，按本角色系统开放事实判定。
        if (id == DragonPalaceGiftHelper.Id) return DragonPalaceGiftHelper.IsOpen(role, config);
        // 沉默庆典2403/2424与龙宫好礼同为timeType3的type2混合礼包，但入口商城系统为602。
        if (CelebrationGiftHelper.IsSupported(id)) return CelebrationGiftHelper.IsOpen(role, config, id);
        if (id == 578) return FlyingSwordCommerceHelper.InvestmentOpen(role, config);
        // 龙墟探宝(13型)原表是2025年绝对期次，本地按「系统602已开」常开，见 ActivityType13Helper。
        if (ActivityType13Helper.IsSupported(config, id)) return ActivityType13Helper.IsOpen(role, config, id);
        // 黄金十二宫2016/2413 与它们的12宫进度2017/2414：原表是2025年绝对期次，本地系统602已开即常开。
        if (TwelvePalaceHelper.IsSupported(config, id)) return TwelvePalaceHelper.IsOpen(role, config, id);
        // 试炼令礼包1501黄金献礼/2416冥界献礼：十二宫的买令渠道，随系统602常开、按自然日重置限购。
        if (TrialTokenGiftHelper.IsSupported(id)) return TrialTokenGiftHelper.IsOpen(role, config, id);
        // 龙墟配套礼包1652必买特惠/1656龙墟直购：同属龙墟一期，随系统602常开，见 TreasureShopHelper。
        if (TreasureShopHelper.IsSupported(id)) return TreasureShopHelper.IsOpen(role, config, id);
        // 星域特权投资（1930）按角色个人第1~7天开放，原服74~81天在本地不可达。
        if (id == StarryInvestmentHelper.Id) return StarryInvestmentHelper.Open(role, config);
        // 武神特权投资（1810）原服排在开服39~46天，本地按「武神特权系统973已开」常驻。
        if (id == WushenInvestmentHelper.Id) return WushenInvestmentHelper.Open(role, config);
        if (FireDragonChainHelper.IsSupported(id)) return FireDragonChainHelper.Open(role, config, id);
        // 570八荒神装原排在个人开服第35天，本地与龙装功能同口径：系统602已开即可领。
        if (id == 570) return role.Game.OpenSystems.Contains(602) && role.PersonalOpenDay >= 1;
        // 欢庆周年8888庆典献礼/8892岁典夺宝/8893全服进度：openLevel 602，与龙装同口径常开，
        // 起止时间仍按个人开服第0天的 0-0:0 到第7天，走下方通用 timeType0 分支。
        if (CelebrationFeedHelper.Ids.Contains(id))
            return role.Game.OpenSystems.Contains(602) && role.PersonalOpenDay >= 1;
        if (id == 888 && role.PersonalOpenDay < 1) return false;
        // 充值排行(type67)由配置的 activityType 结构识别，未写进手写清单，必须单独判定时间窗与系统开启。
        if (ActivityType67Helper.IsType67(config, id)) return ActivityType67Helper.IsOpen(role, config, id);
        if (FirstAchievementHelper.Ids.Contains(id))
            return FirstAchievementHelper.IsOpen(role, config, id);
        // 每日福利持有独立时间窗，不进入首批开服目标的timeType0分支。
        if (StrongerActivityHelper.Ids.Contains(id)) return StrongerActivityHelper.IsOpen(role, config, id);
        if ((!SupportedIds.Contains(id) && !DailyGiftPurchaseHelper.IsSupported(config, id)) ||
            role.PersonalOpenDay < 1)
            return false;
        // 结构识别出的每日必买必须同时有 ActivityConfig 行（列表枚举已保证），
        // 这里仍用 TryGetProperty 兜底，缺失时直接视为未开放，绝不抛 KeyNotFound。
        if (!config.TryEntry("ActivityConfig", id, out JsonElement entry) ||
            entry.ValueKind != JsonValueKind.Object)
            return false;
        if (entry.TryGetProperty("openLevel", out JsonElement system) &&
            !role.Game.OpenSystems.Contains(system.GetInt32()))
            return false;
        (int start, int end) = Times(role, config, id);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return now >= start && (now < end ||
            id == 73 && role.Game.Activities.SevenDayOpened && !role.Game.Activities.SevenDayFinalClaimed);
    }

    /// <summary>解析本批timeType0的个人开服日时分，角色建角日零点为起点，重登不重置。</summary>
    /// <param name="role">已保存建角时间的角色。</param>
    /// <param name="config">固定活动配置。</param><param name="id">活动号。</param>
    /// <returns>本角色活动起止Unix秒。</returns>
    public static (int Start, int End) Times(RoleInfo role, GameConfig config, int id)
    {
        if (RedPacketActivityHelper.IsSupported(id))
            return RedPacketActivityHelper.Times(role, config, id);
        // 功能活动18没有ActivityConfig时间行，随系统602开放并持续展示。
        if (id == 18) return (checked((int)role.PersonalOpenTime.ToUnixTimeSeconds()), int.MaxValue);
        // 570原表排到开服第35天，本地按「龙装页集齐即可领」口径常开，与龙装功能openDay11一致。
        if (id == 570) return (checked((int)role.PersonalOpenTime.ToUnixTimeSeconds()), int.MaxValue);
        if (id == DragonPalaceGiftHelper.Id) return DragonPalaceGiftHelper.Times(role);
        if (CelebrationGiftHelper.IsSupported(id)) return CelebrationGiftHelper.Times(role);
        if (id == 578) return FlyingSwordCommerceHelper.InvestmentTimes(role);
        // 龙墟探宝不再是原表期次窗口，个人开服即常开（Times 顶部已先取该分支）。
        if (ActivityType13Helper.IsSupported(config, id)) return ActivityType13Helper.Times(role);
        // 十二宫抽奖与12宫进度同属常开窗口。
        if (TwelvePalaceHelper.IsSupported(config, id)) return TwelvePalaceHelper.Times(role);
        if (TrialTokenGiftHelper.IsSupported(id)) return TrialTokenGiftHelper.Times(role);
        if (TreasureShopHelper.IsSupported(id)) return TreasureShopHelper.Times(role);
        if (id == StarryInvestmentHelper.Id) return StarryInvestmentHelper.Times(role);
        if (id == WushenInvestmentHelper.Id) return WushenInvestmentHelper.Times(role);
        // 火龙系列原表是2025年的绝对排期或跨周周期，本地只用角色个人开服窗口展示。
        if (FireDragonChainHelper.IsSupported(id)) return FireDragonChainHelper.Times(role, config, id);
        // 充值排行的期次是全服统一的，不能用角色个人开服日（否则同名次每人时段不同）。
        if (ActivityType67Helper.IsType67(config, id)) return ActivityType67Helper.Times(config, id);
        if (id == 888)
        {
            DateTimeOffset origin888 = new(role.PersonalOpenTime.Date, role.PersonalOpenTime.Offset);
            JsonElement entry888 = config.Entry("ActivityConfig", 888);
            return (ReadTime(origin888, entry888.GetProperty("startTime").GetString()!),
                ReadTime(origin888, entry888.GetProperty("endTime").GetString()!));
        }
        if (StrongerActivityHelper.Ids.Contains(id)) return StrongerActivityHelper.Times();
        JsonElement entry = config.Entry("ActivityConfig", id);
        if (entry.GetProperty("timeType").GetInt32() != 0)
            throw new InvalidDataException("首批活动存在未适配的时间类型。");
        // 活动天档仍沿用客户端零点语义，晚加入角色拥有自己的完整活动日程。
        DateTimeOffset personalTime = role.PersonalOpenTime;
        DateTimeOffset origin = new(personalTime.Date, personalTime.Offset);
        return (ReadTime(origin, entry.GetProperty("startTime").GetString()!),
            ReadTime(origin, entry.GetProperty("endTime").GetString()!));
    }

    /// <summary>严格解析已确认的日-时:分字符串。</summary>
    /// <param name="origin">固定开服日零点。</param><param name="text">配置时间。</param>
    /// <returns>可编码的Unix秒。</returns>
    private static int ReadTime(DateTimeOffset origin, string text)
    {
        string[] values = text.Split(['-', ':']);
        if (values.Length != 3 || !int.TryParse(values[0], NumberStyles.None, CultureInfo.InvariantCulture, out int day) ||
            !int.TryParse(values[1], NumberStyles.None, CultureInfo.InvariantCulture, out int hour) ||
            !int.TryParse(values[2], NumberStyles.None, CultureInfo.InvariantCulture, out int minute) ||
            day < 0 || hour is < 0 or > 23 || minute is < 0 or > 59)
            throw new InvalidDataException("活动起止时间格式无效。");
        return checked((int)origin.AddDays(day).AddHours(hour).AddMinutes(minute).ToUnixTimeSeconds());
    }

    /// <summary>领取开服目标，普通分支和次数已由协议入口严格验证。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="id">62至65或1221活动号。</param><param name="index">真实配置条目。</param>
    public static void ClaimTarget(RoleInfo role, GameConfig config, int id, int index)
    {
        RequireOpen(role, config, id);
        if (id is not (62 or 63 or 64 or 65 or 1221 or 570 or FireDragonChainHelper.TrialId or FireDragonChainHelper.TaskId) &&
            !TwelvePalaceHelper.IsPalace(config, id) ||
            !config.Entry("ActivityType7Config", id).TryGetProperty(index.ToString(), out JsonElement rule))
            throw new GameplayException("开服目标不存在。");
        // 十二宫 12 宫门槛是累计抽数，领奖前先按当前抽数回写进度。
        if (TwelvePalaceHelper.IsPalace(config, id))
            TwelvePalaceHelper.Sync(role, config, id);
        Refresh(role, config);
        string key = Key(id, index);
        if (role.Game.Activities.Claimed.Contains(key) ||
            role.Game.Activities.Progress.GetValueOrDefault(key) < rule.GetProperty("target").GetInt32())
            throw new GameplayException("目标尚未达成或奖励已经领取。");
        RewardHelper.Apply(role, config, RewardHelper.Read(rule.GetProperty("reward")));
        // 十二宫里程碑除原表奖励外，再补抽奖池同源圣衣箱，保证两个宫都能靠挑战拿到圣衣。
        RewardInfo[] bonus = TwelvePalaceHelper.PalaceBonus(id, index);
        if (bonus.Length > 0)
            RewardHelper.Apply(role, config, bonus);
        role.Game.Activities.Claimed.Add(key);
        Refresh(role, config);
    }

    /// <summary>领取累计在线目标，累计值不因领取或跨日清零。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="index">在线目标条目号。</param>
    public static void ClaimOnline(RoleInfo role, GameConfig config, int index)
    {
        RequireOpen(role, config, 66);
        if (!config.Entry("ActivityType58Config", 66).TryGetProperty(index.ToString(), out JsonElement rule))
            throw new GameplayException("在线目标不存在。");
        string key = Key(66, index);
        if (role.Game.Activities.Claimed.Contains(key) ||
            role.Game.Activities.OnlineSeconds < rule.GetProperty("onlineTime").GetInt32())
            throw new GameplayException("在线时间不足或奖励已经领取。");
        RewardHelper.Apply(role, config, RewardHelper.Read(rule.GetProperty("rewards")));
        role.Game.Activities.Claimed.Add(key);
        Refresh(role, config);
    }

    /// <summary>领取开放日档的固定奖励并保存一次抽取数字，允许同日补领多个已开放档。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="day">一至七的天档。</param>
    public static void ClaimSevenDay(RoleInfo role, GameConfig config, int day)
    {
        RequireOpen(role, config, 73);
        Refresh(role, config);
        ActivityStateInfo state = role.Game.Activities;
        int online = config.Entry("ActivityType62_2Config", 73).GetProperty("onlineTime").GetInt32();
        if (day is < 1 or > 7 || state.SevenDayDigits[day - 1] != -1 ||
            !state.SevenDayUnlocked && (day > role.PersonalOpenDay || state.SevenDayOnline[day - 1] < online))
            throw new GameplayException("该天档尚未满足领取条件或已经领取。");
        RewardHelper.Apply(role, config, RewardHelper.Read(config.Entry("ActivityType62_1Config", 73).GetProperty(day.ToString()).GetProperty("reward")));
        // 本地规则已获授权：0..9等概率，仅生成一次并与每日奖励一起持久化。
        state.SevenDayDigits[day - 1] = RandomNumberGenerator.GetInt32(10);
        state.SevenDayOpened = true;
    }

    /// <summary>角色个人第八天起按客户端day7至day1的显示位序组成灵符，传奇只翻倍最终奖。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    public static void ClaimSevenDayFinal(RoleInfo role, GameConfig config)
    {
        RequireOpen(role, config, 73);
        ActivityStateInfo state = role.Game.Activities;
        if (role.PersonalOpenDay < 8 || state.SevenDayFinalClaimed || state.SevenDayDigits.Any(value => value < 0))
            throw new GameplayException("请于第八天起领取已集齐的七日登录大奖。");
        long amount = 0;
        // OSATarget62Panel将天档reverse后横向展示：day1为个位，day7为百万位。
        foreach (int digit in state.SevenDayDigits.Reverse())
            amount = checked(amount * 10 + digit);
        if (SponsorHelper.IsActive(role, 5))
            amount = checked(amount * 2);
        // 七个零的合法结果为零，不将预览sevenDayReward重复发放。
        if (amount > 0)
            RewardHelper.Apply(role, config, [new RewardInfo(0, 2, amount)]);
        state.SevenDayFinalClaimed = true;
    }

    /// <summary>统一拒绝未知、未开或已经关闭的活动操作。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param>
    private static void RequireOpen(RoleInfo role, GameConfig config, int id)
    {
        if (!IsOpen(role, config, id))
            throw new GameplayException("该活动尚未开放或已经结束。");
    }
}
