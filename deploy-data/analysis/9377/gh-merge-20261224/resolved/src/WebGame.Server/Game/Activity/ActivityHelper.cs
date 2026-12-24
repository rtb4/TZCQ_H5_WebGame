using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>按固定配置维护开服目标、首领悬赏、兑换与七日登录。</summary>
internal static class ActivityHelper
{
    /// <summary>本批有完整配置及协议适配的活动编号。</summary>
    public static readonly int[] SupportedIds = [1, 174, 1606, 1302, 16, 175, 1813, 10, 11, 17, 18, 61, 79, 1314, 172, 42, 43, 46, 47, 48, 50, 62, 63, 64, 65, 66, 67, 68, 69, 70, 71, 72, 73, 74, 75, 76, 77, 1221, 1311, 1312, 1313,
        173, 176, 177, 178, 179, 180, 181, 204, 376, 377, 378, 578, 839, 840, 899, 8888, 8889, 8890, 8891, 8892, 8893, 1906, 1907, 1908, 88901, 88902,
        // 每日必买后续轮换活动（与 DailyGiftPurchaseHelper.Ids 一致；各活动仍按 ActivityConfig 个人日历窗口与 openLevel=602 真实开放）。
        510, 1713, 2400, 2404, 2574, 2575, 3284, 3285, 3286, 3287, 3288, 3289, 3290, 3291, 3292, 3293, 3294, 3295, 3296, 3297, 3298, 3299, 3300, 3301, 3302,
        // 沙城礼包（type2/showType18直购，个人开服第2~3天开放）：4档直购payId 354/1003/310/311。
        1188,
        // 开服第3~7天单档四天付费投资/超倍返利（type8，2-0:0~6-0:0，openLevel=602）：
        // 32/1321/1602（超倍返利，payId=17）与1604（福星高照，payId=311）。
        32, 1321, 1602, 1604,
        // 开服第4~11天 特权专场（type65 特殊面板 OSATarget65Panel2，3-0:0~10-0:0，openLevel=602）：
        // 373 五档终身限购，1号免费大奖 + 2..5 号付费档 payId=313/314/309/202、合集 allPayId=319。
        373,
        // 开服第5~9天 幸运转盘（type66，4-0:0~9-0:0，openLevel=602，classify=142/sort=31/helpId=212）：
        // 86 十档顺序抽取（消耗火龙奖券360101×1..12 + 固定奖励）+ 十档累计充值达标赠火龙奖券（C25/47/C25/2/S25/7，对齐线上 day5 开放）。
        86,
        // 开服第5~9天 火龙宝库（type43，4-0:0~9-0:0，openLevel=602，classify=142/sort=21/showType=2）：
        // 85 十二档消耗龙焰币360102兑换 goods，limit.type=1 活动限购（act43CC=剩余可购次数；C25/2/S25/7，对齐线上 day5 开放）。
        85,
        // 开服第5~9天 火龙好礼（type2/showType3灵符购买，timeType=3，4-0:0~5-7，openLevel=602，classify=142/sort=12）：
        // 84 三档消耗灵符33×68888/258888/999999 发龙焰百宝箱10152×1/3/10+元宝，每日限购20/10/5（C25/2/S25/7，对齐线上 day5 开放）。
        84,
        // 开服第5~9天 火龙直购（type2/showType3 直购礼包，timeType=3 4-0:0~5-7，openLevel=602，classify=142/sort=11）：
        // 83 四档全部 payId 直购（1002/17/311/312；档1日限1次，档2..4活动限购1/3/5；C27/110+C3/19 本地内购确认 + S25/7，对齐线上 day5 开放）
        83,
        // 开服第5天 闯关礼包（type2/showType19，timeType=0 4-0:0~5-0:0，openLevel=602/classify=160/activityHide=1）：
        // 20001 六档按大陆 land=7(1..3)/8(4..6) 分组 payId 345/313/302（rmb 6/12/30），每档限购1；
        // 依赖 S0/96 Setting.dailyMainLandLv 与 MiscConfig.chuangguanGiftPayId 气泡入口；C27/110+C3/19 本地内购确认 + S25/7，对齐线上 day5 开放。
        20001,

        // 登录奖励（type7/classify22，2-0:0~4-4 个人第3~7天，四档 type237 累计登录1..4天）：
        // 对齐线上 9377 同配置活动 2580 实测窗口 +4天与 num 登录天数口径；本地 1460 另存同构 id 19，两条各自独立状态。
        19, 2580,
        // 法象犒赏（type7/classify9，OSATarget7Panel1，5-0:0~7-0:0 个人第6~8天，openLevel=602）：
        // 1702 四档 type361「任意法象BOSS归属」target 1/2/4/6（param 150101-150124/150201-150224/150301-150324），
        // 免费档 reward=灵符33×1,000,000（档4 2,000,000）；进度由真实法象BOSS归属击杀累计；对齐线上 day6 开放。
        1702,
        // 招财进宝（type69，3-0:0~7-0:0 个人第3~7天，openLevel=602，classify=9/sort=13）：
        // HelpInfoConfig[174]：首日投入88黄金（270085）封存，最后1天按 1.2~3.2 倍领取108..288黄金。
        182,
        // 合服预告（type71，3-0:0~5-0:0 个人第3~4天，openLevel=602，classify=150/sort=1，activityHide=0）：
        // ActivityType71Config[828] day1/day2 固定奖励（灵符50000+10572×10+201000×10+202000×10），S25/7 单 int getState。
        828,
        // 开服第5~9天 火龙任务（type7，4-0:0~5-7 个人第5天起5天，openLevel=602/classify=142/sort=1/related=82）：
        // 81 十七档任务（累计登录1..4天/盘古地图杀怪1000..10000/剑神密藏抽奖100..4888/购买3个礼包/完成全部任务），
        // S25/7 type7 + C25/2 领奖；对齐线上 day5 开放。
        81,
        // 火龙任务礼包（type2，4-0:0~5-7，openLevel=602，activityType=2，无 ActivityBtnConfig）：
        // 82 四档内嵌 81 面板 group1（档1 payId=313 直购；档2..4 灵符33×1880000/2880000/4880000；count=1），
        // 经 ActivityRelatedIdConfig[82]={related:81,aId:82} 下发数据，openIds 不含82（对齐线上 day5）。
        82,
        // 开服第3天起每日庆典充值（type7/type14，2-0:0~1-1，openLevel=602，classify22/sort21）：
        // 26 九档当日累计真充 target=100000..20000000（元×1000），进度取 RechargeHelper.DayRealAmount，每日 00:00 刷新；对齐线上 day5 开放。
        26,
        // 开服第3天起每日钜惠工资（type63，2-0:0~1-1，openLevel=602，classify22/sort51）：
        // 41 五档每日累计充值（dayRmbCard+dayRmbItem）达 0/20000/198000/588000/2000000 后逐档抽取 0..9 工资位
        // （C25/125），五档全部领取后领取拼接数字×10000 元宝（C25/2 index=0），每日 00:00 重置；对齐线上 day5 开放。
        // 开服第3天起每日庆典礼包（type2/showType3 OSADailyType3Skin3，2-0:0~1-1，openLevel=602，classify22/sort11/activityHide=1）：
        // 2424 十五档：档1..3 灵符33×98000/198000/298000（dayCount 5/5/30，cond type3 开服日>=3），档4..15 payId 1013/316 直购
        // （cond type3/type28/type21），sumRMB=当日真充；对齐线上 day5 开放。
        41, 2424];

    /// <summary>创建不与其他活动冲突的条目键。</summary>
    /// <param name="id">活动编号。</param><param name="index">配置条目号。</param><returns>稳定复合键。</returns>
    public static string Key(int id, int index) => $"{id}:{index}";

    /// <summary>依据角色事实刷新等级、普通转生、鸿蒙剑气及已领取子目标总数。</summary>
    /// <param name="role">候选角色及个人开服日历。</param><param name="config">固定配置。</param>
    public static void Refresh(RoleInfo role, GameConfig config)
    {
        ActivityStateInfo state = role.Game.Activities;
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
        // 法象犒赏（1702/type7）：四档 type361「任意法象BOSS归属」target 1/2/4/6，累计值存 Progress[1702:owners]。
        if (config.Table("ActivityType7Config").TryGetProperty("1702", out JsonElement dharma))
        {
            int owners = Math.Max(0, role.Game.Activities.Progress.GetValueOrDefault(DharmaOwnerKey));
            foreach (JsonProperty entry in dharma.EnumerateObject())
            {
                JsonElement rule = entry.Value;
                int index = rule.GetProperty("index").GetInt32();
                int target = rule.GetProperty("target").GetInt32();
                state.Progress[Key(1702, index)] = Math.Min(target, owners);
            }
        }
        // 火龙达标（172/type7）：进度取火龙之心成长等级（LevelTemplate210 分支1）。
        if (config.Table("ActivityType7Config").TryGetProperty("172", out JsonElement reach))
        {
            int heartLevel = LevelGrowthHelper.Level(role, 210, 1);
            foreach (JsonProperty entry in reach.EnumerateObject())
            {
                JsonElement rule = entry.Value;
                int index = rule.GetProperty("index").GetInt32();
                int target = rule.GetProperty("target").GetInt32();
                state.Progress[Key(172, index)] = Math.Min(target, Math.Max(0, heartLevel));
            }
        }
        // 糕手养成（8891/type7）：按已进入的最高大陆投影进入第4/6/8/10/12/13/14大陆目标。
        if (config.Table("ActivityType7Config").TryGetProperty("8891", out JsonElement growth))
        {
            int land = role.Game.Counters.GetValueOrDefault("mainland:land");
            foreach (JsonProperty entry in growth.EnumerateObject())
            {
                JsonElement rule = entry.Value;
                int index = rule.GetProperty("index").GetInt32();
                int target = rule.GetProperty("target").GetInt32();
                int required = rule.TryGetProperty("landId", out JsonElement landValue) &&
                    landValue.TryGetInt32(out int parsed) ? parsed : 0;
                int progress = required > 0 && land >= required ? target : 0;
                state.Progress[Key(8891, index)] = Math.Min(target, Math.Max(0, progress));
            }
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
        FireDragonTaskHelper.OnMonsterKill(role, config, gameEvent);
        OpenServerBenefitsHelper.OnKill(role, config, gameEvent);
    }

    /// <summary>法象犒赏1702累计归属次数的进度键（Progress[1702:owners]，上限取各档最大 target）。</summary>
    public const string DharmaOwnerKey = "1702:owners";

    /// <summary>法象BOSS归属击杀成功时推进法象犒赏1702进度（仅活动窗口内，param 区间匹配怪物）。</summary>
    /// <param name="role">正在修改的角色候选。</param><param name="config">固定配置。</param>
    /// <param name="monsterId">刚确认归属击杀的法象BOSS怪物编号。</param>
    public static void OnDharmaBossOwner(RoleInfo role, GameConfig config, int monsterId)
    {
        if (!IsOpen(role, config, 1702))
            return;
        if (!config.Table("ActivityType7Config").TryGetProperty("1702", out JsonElement entries) ||
            entries.ValueKind != JsonValueKind.Object)
            return;
        bool matched = false;
        int cap = 0;
        foreach (JsonProperty entry in entries.EnumerateObject())
        {
            JsonElement rule = entry.Value;
            if (rule.ValueKind != JsonValueKind.Object || !rule.TryGetProperty("target", out JsonElement targetValue) ||
                targetValue.ValueKind != JsonValueKind.Number || !targetValue.TryGetInt32(out int target) || target <= 0)
                continue;
            if (target > cap) cap = target;
            if (matched || !rule.TryGetProperty("param", out JsonElement ranges) || ranges.ValueKind != JsonValueKind.Array)
                continue;
            foreach (JsonElement range in ranges.EnumerateArray())
            {
                if (range.ValueKind == JsonValueKind.Array && range.GetArrayLength() >= 2 &&
                    range[0].TryGetInt32(out int low) && range[1].TryGetInt32(out int high) &&
                    monsterId >= low && monsterId <= high)
                {
                    matched = true;
                    break;
                }
            }
        }
        if (!matched || cap <= 0)
            return;
        Dictionary<string, int> progress = role.Game.Activities.Progress;
        int previous = Math.Max(0, progress.GetValueOrDefault(DharmaOwnerKey));
        progress[DharmaOwnerKey] = (int)Math.Min(cap, (long)previous + 1);
        Refresh(role, config);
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
        int limit = config.Table("ActivityType62_2Config").GetProperty("73").GetProperty("onlineTime").GetInt32();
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
        // 冠名活动（开服活动分类101）：1..13天开放17，第14天起开放10，本地首日常驻。
        if (ChampionNamingHelper.IsSupported(id))
            return (id == 17 ? role.PersonalOpenDay is >= 1 and <= 13 : role.PersonalOpenDay >= 14) &&
                role.Game.OpenSystems.Contains(571);
        if (id == 18) return MaterialGiftPurchaseHelper.IsOpen(role, config);
        // 欢庆周年（重返蓝星-周年庆）五页签：本地按个人首日常驻开放，不追随线上限时活动过期关闭。
        if (id is 8888 or 8889 or 8890 or 8891 or 8892 or 8893) return role.PersonalOpenDay >= 1;
        if (id == 578) return FlyingSwordCommerceHelper.InvestmentOpen(role, config);
        if (FortuneSignHelper.IsSupported(id) && role.PersonalOpenDay < 1) return false;
        if (FirstAchievementHelper.Ids.Contains(id))
            return FirstAchievementHelper.IsOpen(role, config, id);
        // 每日福利持有独立时间窗，不进入首批开服目标的timeType0分支。
        if (StrongerActivityHelper.Ids.Contains(id)) return StrongerActivityHelper.IsOpen(role, config, id);
        if (!SupportedIds.Contains(id) || role.PersonalOpenDay < 1)
            return false;
        JsonElement entry = config.Entry("ActivityConfig", id);
        if (entry.TryGetProperty("openLevel", out JsonElement system) &&
            !role.Game.OpenSystems.Contains(system.GetInt32()))
            return false;
        (int start, int end) = Times(role, config, id);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (now >= start && (now < end ||
            id == 73 && role.Game.Activities.SevenDayOpened && !role.Game.Activities.SevenDayFinalClaimed))
            return true;
        // 零元购（16/175/1606/1302）结束后仍保留已购档位的返还灵符领取入口，对齐客户端 isOpen 返还例外。
        return Type40Helper.IsSupported(id) && Type40Helper.HasPendingReturn(role, config, id);
    }

    /// <summary>解析本批timeType0的个人开服日时分，角色建角日零点为起点，重登不重置。</summary>
    /// <param name="role">已保存建角时间的角色。</param>
    /// <param name="config">固定活动配置。</param><param name="id">活动号。</param>
    /// <returns>本角色活动起止Unix秒。</returns>
    public static (int Start, int End) Times(RoleInfo role, GameConfig config, int id)
    {
        if (RedPacketActivityHelper.IsSupported(id))
            return RedPacketActivityHelper.Times(role, config, id);
        if (CelebrationRechargeHelper.IsSupported(id))
            return CelebrationRechargeHelper.Times(role, config);
        if (WagesRewardHelper.IsSupported(id))
            return WagesRewardHelper.Times(role, config);
        // 功能活动18没有ActivityConfig时间行，随系统602开放并持续展示。
        if (id == 18) return (checked((int)role.PersonalOpenTime.ToUnixTimeSeconds()), int.MaxValue);
        // type2/showType3 灵符购买：84 火龙好礼 timeType=3 个人窗口；1314 龙宫好礼保持本地常驻展示。
        if (Type2DailyPurchaseHelper.IsSupported(id))
            return Type2DailyPurchaseHelper.Times(role, config, id);
        // 土豪排行11、神石特惠61、龙宫好礼1314原为循环/跨天活动，本地常驻展示。
        if (id is 11 or 61 or 1314 or 1813)
            return (checked((int)role.PersonalOpenTime.ToUnixTimeSeconds()), int.MaxValue);
        // 冠名活动按角色开服日零点起至第3天零点结束（配置0-0:0 ~ 3-0:0），结束后仍可补领/冠名。
        if (ChampionNamingHelper.IsSupported(id))
        {
            DateTimeOffset namingTime = role.PersonalOpenTime;
            DateTimeOffset namingOrigin = new(namingTime.Date, namingTime.Offset);
            return (ReadTime(namingOrigin, "0-0:0"), ReadTime(namingOrigin, "3-0:0"));
        }
        // 欢庆周年五页签本地常驻展示。
        if (id is 8888 or 8889 or 8890 or 8891 or 8892 or 8893)
            return (checked((int)role.PersonalOpenTime.ToUnixTimeSeconds()), int.MaxValue);
        if (LoginRewardHelper.IsSupported(id)) return LoginRewardHelper.Times(role, config, id);
        if (FireDragonTaskHelper.IsSupported(id)) return FireDragonTaskHelper.Times(role, config);
        if (id == 578) return FlyingSwordCommerceHelper.InvestmentTimes(role);
        if (FortuneSignHelper.IsSupported(id))
        {
            DateTimeOffset originFortune = new(role.PersonalOpenTime.Date, role.PersonalOpenTime.Offset);
            JsonElement entryFortune = config.Entry("ActivityConfig", id);
            return (ReadTime(originFortune, entryFortune.GetProperty("startTime").GetString()!),
                ReadTime(originFortune, entryFortune.GetProperty("endTime").GetString()!));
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
        if (CelebrationRechargeHelper.IsSupported(id))
        {
            CelebrationRechargeHelper.ClaimTarget(role, config, index);
            return;
        }
        if (LoginRewardHelper.IsSupported(id))
        {
            LoginRewardHelper.ClaimTarget(role, config, id, index);
            return;
        }
        if (FireDragonTaskHelper.IsSupported(id))
        {
            FireDragonTaskHelper.ClaimTarget(role, config, index);
            return;
        }
        if (id is not (62 or 63 or 64 or 65 or 1221 or 8891 or 172 or 1702) ||
            !config.Entry("ActivityType7Config", id).TryGetProperty(index.ToString(), out JsonElement rule))
            throw new GameplayException("开服目标不存在。");
        Refresh(role, config);
        string key = Key(id, index);
        if (role.Game.Activities.Claimed.Contains(key) ||
            role.Game.Activities.Progress.GetValueOrDefault(key) < rule.GetProperty("target").GetInt32())
            throw new GameplayException("目标尚未达成或奖励已经领取。");
        RewardInfo[] rewards = RewardHelper.Read(rule.GetProperty("reward"));
        RewardHelper.Apply(role, config, rewards);
        role.Game.Activities.Claimed.Add(key);
        if (id == 1702)
            UIMessage.SendLogger($"法象犒赏领取：角色{role.ActorId}（{role.Name}）活动1702第{index}档（{rule.GetProperty("name").GetString()}），获得 " +
                string.Join("+", rewards.Select(item => $"{item.Count}×{item.Id}(type{item.Type})")) + "（r186 法象犒赏）。");
        Refresh(role, config);
    }

    /// <summary>领取累计在线目标，累计值不因领取或跨日清零。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="index">在线目标条目号。</param>
    public static void ClaimOnline(RoleInfo role, GameConfig config, int index)
    {
        RequireOpen(role, config, 66);
        if (!config.Table("ActivityType58Config").GetProperty("66").TryGetProperty(index.ToString(), out JsonElement rule))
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
        int online = config.Table("ActivityType62_2Config").GetProperty("73").GetProperty("onlineTime").GetInt32();
        if (day is < 1 or > 7 || state.SevenDayDigits[day - 1] != -1 ||
            !state.SevenDayUnlocked && (day > role.PersonalOpenDay || state.SevenDayOnline[day - 1] < online))
            throw new GameplayException("该天档尚未满足领取条件或已经领取。");
        RewardHelper.Apply(role, config, RewardHelper.Read(config.Table("ActivityType62_1Config")
            .GetProperty("73").GetProperty(day.ToString()).GetProperty("reward")));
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

    /// <summary>活动总览与本轮 1702 法象犒赏 / 2580 登录奖励对齐只读诊断（GET /api/activity/status），不写角色数据。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>活动支持列表、1702/2580 配置、协议、规则、保留缺口与验证口径。</returns>
    public static object Status(GameConfig config)
    {
        JsonElement ac1702 = config.Table("ActivityConfig").GetProperty("1702");
        JsonElement btn1702 = config.Table("ActivityBtnConfig").GetProperty("1702");
        JsonElement tiers1702 = config.Table("ActivityType7Config").GetProperty("1702");
        object[] tiers = tiers1702.EnumerateObject().Select(pair => pair.Value)
            .OrderBy(rule => rule.GetProperty("index").GetInt32())
            .Select(rule => (object)new Dictionary<string, object?>
            {
                ["index"] = rule.GetProperty("index").GetInt32(),
                ["type"] = rule.GetProperty("type").GetInt32(),
                ["name"] = rule.GetProperty("name").GetString(),
                ["target"] = rule.GetProperty("target").GetInt32(),
                ["turn"] = rule.GetProperty("turn").GetInt32(),
                ["payId"] = rule.TryGetProperty("payId", out JsonElement pay) ? pay.GetInt32() : 0,
                ["param"] = rule.TryGetProperty("param", out JsonElement range) ? range.Clone() : null,
                ["reward"] = RewardHelper.Read(rule.GetProperty("reward"))
                    .Select(item => new { item.Type, item.Id, item.Count }).ToArray(),
                ["costReward"] = rule.TryGetProperty("costReward", out JsonElement cost) ? RewardHelper.Read(cost)
                    .Select(item => new { item.Type, item.Id, item.Count }).ToArray() : null,
                ["kaoshangRewardCount"] = rule.TryGetProperty("kaoshangReward", out JsonElement ks) && ks.ValueKind == JsonValueKind.Array
                    ? ks.GetArrayLength() : 0
            }).ToArray();
        JsonElement ac19 = config.Table("ActivityConfig").GetProperty("19");
        JsonElement ac2580 = config.Table("ActivityConfig").GetProperty("2580");
        JsonElement t19 = config.Table("ActivityType7Config").GetProperty("19");
        JsonElement t2580 = config.Table("ActivityType7Config").GetProperty("2580");
        bool sameShape = SameActivityShape(ac19, ac2580) && SameActivityShape(t19, t2580);
        object[] loginViews = new[] { 19, 2580 }.Select(id =>
        {
            JsonElement ac = config.Table("ActivityConfig").GetProperty(id.ToString());
            JsonElement btn = config.Table("ActivityBtnConfig").GetProperty(id.ToString());
            JsonElement entries = config.Table("ActivityType7Config").GetProperty(id.ToString());
            return (object)new
            {
                id,
                tabName = ac.TryGetProperty("tabName", out JsonElement tab) ? tab.GetString() : null,
                activityType = ac.GetProperty("activityType").GetInt32(),
                timeType = ac.GetProperty("timeType").GetInt32(),
                startTime = ac.GetProperty("startTime").GetString(),
                endTime = ac.GetProperty("endTime").GetString(),
                openLevel = ac.GetProperty("openLevel").GetInt32(),
                classify = btn.TryGetProperty("classify", out JsonElement cls) ? cls.GetInt32() : 0,
                showType = btn.TryGetProperty("showType", out JsonElement st) ? st.GetInt32() : 0,
                tiers = entries.EnumerateObject().Select(p => p.Value).OrderBy(r => r.GetProperty("index").GetInt32())
                    .Select(r => new
                    {
                        index = r.GetProperty("index").GetInt32(),
                        type = r.GetProperty("type").GetInt32(),
                        name = r.GetProperty("name").GetString(),
                        target = r.GetProperty("target").GetInt32(),
                        reward = RewardHelper.Read(r.GetProperty("reward")).Select(item => new { item.Type, item.Id, item.Count }).ToArray()
                    }).ToArray()
            };
        }).ToArray();
        return new
        {
            systemId = 25,
            packageId = "PackageID.Activity",
            implemented = true,
            supportedIds = SupportedIds,
            supportedCount = SupportedIds.Length,
            protocols = new
            {
                s25 = new[] { 1, 2, 3, 7, 47, 125, 142 },
                s2c1 = "活动开放列表：int count + count×int id",
                s2c7 = "单条活动状态：int id + int startTime + int endTime + int flag(1) + short activityType + int payloadLen + payload",
                c25 = new[] { 2, 47, 125 },
                claimBody = "C25/2 默认type7领奖：int id + short index + short 0 + int 1（12字节），回执 S25/2 = byte(1)+int(id)+short(index)"
            },
            dharmaBounty = new
            {
                id = 1702,
                activityConfig = new
                {
                    tabName = ac1702.TryGetProperty("tabName", out JsonElement n) ? n.GetString() : null,
                    openLevel = ac1702.GetProperty("openLevel").GetInt32(),
                    timeType = ac1702.GetProperty("timeType").GetInt32(),
                    startTime = ac1702.GetProperty("startTime").GetString(),
                    endTime = ac1702.GetProperty("endTime").GetString(),
                    activityType = ac1702.GetProperty("activityType").GetInt32()
                },
                btnConfig = new
                {
                    type = btn1702.GetProperty("type").GetInt32(),
                    classify = btn1702.TryGetProperty("classify", out JsonElement cls) ? cls.GetInt32() : 0,
                    sort = btn1702.TryGetProperty("sort", out JsonElement sort) ? sort.GetInt32() : 0,
                    clsStr = btn1702.TryGetProperty("clsStr", out JsonElement cs) ? cs.GetString() : null,
                    activityHide = btn1702.TryGetProperty("activityHide", out JsonElement hide) ? hide.GetInt32() : 0
                },
                tiers,
                rules = "C25/2 12字节（int id=1702 + short index + short 0 + int 1）→ ActivityHelper.ClaimTarget（通用type7白名单含1702）→ 校验已领/进度[1702:index]>=target → 发放 reward（灵符33×1,000,000 档1..3 / 2,000,000 档4）→ Claimed+1702:index；日志『法象犒赏领取』。S25/7 type7 正文 isUnlockCostReward(0)+count(4)+每档(index,进度,领取位,-1,完成位)+score/scoreState。",
                progress = "Progress[1702:owners] 累计归属次数（上限6）；Refresh 投影到 Key(1702,index)=min(target,owners)。真实法象BOSS归属击杀：DragonDungeonHandler.ApplyDragonDungeonMonsterKill 中 公共法象403001..403024(除403015)且 DharmaRemaining>0 或 个人法象 kind=10/11 成功击杀时调用 ActivityHelper.OnDharmaBossOwner(candidate,config,monster.Spawn.MonsterId)，仅当怪物号落入任一模 param 区间（150101-150124/150201-150224/150301-150324）且活动窗口(5-0:0~7-0:0)内时累计；与击杀死亡同候选事务保存，失败回滚。"
            },
            loginReward = new
            {
                ids = new[] { 19, 2580 },
                localAndOnlineSameShape = sameShape,
                shapeRule = "19 与 2580 的 ActivityConfig/ActivityType7Config JSON 完全一致（timeType=3, 2-0:0~4-4, 四档 type237 target 1..4）；各自独立状态键 login-reward:{id}:days 与 Claimed Key(id,index)",
                views = loginViews
            },
            clientContract = new
            {
                helm = "OSATarget7Panel1（clsStr=titileImg_huobao，classify=9 sort=26）/ ActivityType7Data（模块696944）读取 isUnlockCostReward+count+每档(index,num,rewardBits,-1,isTaskFinsh)+score/scoreState；type7 领奖默认分支写 int(id)+short(index)+short(0)+int(1)",
                login = "OSATarget7Panel（clsStr=OSATarget7Panel，classify=22 sort=1，showType=2，light=1）/ ActivityType7Data 同上"
            },
            onlineBasis = "线上 9377 2026-12-23 openDayAddOne=6 只读审计（analysis/9377/unimplemented-audit-20261223/online-activity-objects.json、today-activity-alignment.json）：act1702 exists isOpenAct=true startTime=1797955200/endTime=1798128000（2天）listLen=4 classify=9 openLevel=602；act2580 exists isOpenAct=true startTime=1797696000/endTime=1798041600（4天）listLen=4 classify=22 showType=2 openLevel=602；两者均为 type7。本地 1460 decoded-config ActivityConfig[1702]=法象犒赏 5-0:0~7-0:0、ActivityConfig[2580]=登录奖励 2-0:0~4-4 与线上一致。",
            notImplemented = new[]
            {
                "1702 付费档 costReward/kaoshangReward（payId=1009）为付费解锁档，服务端不提供购买/解锁入口且不扣除费用，仅实现免费档 reward 进度与领取（不充值/不内购/不真实支付）。",
                "2580 仅按与 19 同构的登录奖励规则登记个人日登录与领奖，不引入新规则；线上 9377 是否使用 19 或 2580 以线上下发 id 为准（本地两条并存、状态独立）。",
                "未对线上 9377 进行登录抓包或写操作；本轮依据 2026-12-23 只读审计 JSON 与本地 1460 配置/主包模块。"
            },
            verification = "round186（2026-12-23）：静音无头 Edge 3 阶段验证 1702/2580 活动开放列表、S25/7 type7 状态编码、C25/2 领奖/拒绝、法象BOSS归属进度（真实击杀/事件测试）与恢复 baseline；详见 analysis/9377/dharma-bounty-r186-verification-20261223.json。"
        };
    }

    /// <summary>比较两份活动配置形状是否一致（忽略活动编号字段 Id/id），供 19 与 2580 同构核对。</summary>
    /// <param name="a">左配置节点。</param><param name="b">右配置节点。</param>
    /// <returns>忽略 Id/id 后结构和值一致为真。</returns>
    private static bool SameActivityShape(JsonElement a, JsonElement b)
    {
        if (a.ValueKind != b.ValueKind) return false;
        if (a.ValueKind == JsonValueKind.Object)
        {
            Dictionary<string, JsonElement> left = a.EnumerateObject()
                .Where(pair => pair.Name is not ("Id" or "id"))
                .ToDictionary(pair => pair.Name, pair => pair.Value);
            Dictionary<string, JsonElement> right = b.EnumerateObject()
                .Where(pair => pair.Name is not ("Id" or "id"))
                .ToDictionary(pair => pair.Name, pair => pair.Value);
            return left.Count == right.Count && left.All(pair =>
                right.TryGetValue(pair.Key, out JsonElement other) && SameActivityShape(pair.Value, other));
        }
        if (a.ValueKind == JsonValueKind.Array)
        {
            if (a.GetArrayLength() != b.GetArrayLength()) return false;
            for (int index = 0; index < a.GetArrayLength(); index++)
                if (!SameActivityShape(a[index], b[index])) return false;
            return true;
        }
        return a.GetRawText() == b.GetRawText();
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
