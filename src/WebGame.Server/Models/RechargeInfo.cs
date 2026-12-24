namespace WebGame.Server;

/// <summary>随角色JSON保存的普通累充卡和游戏真充额度，分类与客户端27/75保持一致。</summary>
public sealed class RechargeInfo
{
    /// <summary>日累计所属的UTC+8日期，格式yyyyMMdd。</summary>
    public int ItemDayStamp;

    /// <summary>业务日内普通充值卡提供的累充额度，对应dayRmbItem，单位为元的千倍。</summary>
    public long DayItemAmount;

    /// <summary>历次普通充值卡的累计额度，对应allRmbItem，同时为本服已发放灵符的累充金额。</summary>
    public long TotalItemAmount;

    /// <summary>游戏真充日累计所属的UTC+8日期，格式yyyyMMdd。</summary>
    public int CardDayStamp;

    /// <summary>业务日内270331等已确认游戏真充提供的额度，对应dayRmbCard。</summary>
    public long DayCardAmount;

    /// <summary>游戏内黄金抵扣购物当日实际有效金额，供只认可当天购物的活动校验。</summary>
    public long DayGoldShoppingAmount;

    /// <summary>黄金购物日累计所属UTC+8日期，格式yyyyMMdd。</summary>
    public int GoldShoppingDayStamp;

    /// <summary>开服活动"每日充值"(MultiDayRechargeConfig)当日累计所属UTC+8日期，格式yyyyMMdd。</summary>
    public int MultiDayStamp;

    /// <summary>本日累计充值额度(元宝，1元=1000元宝)，对应Recharge.postMuchDayRecReward的mRecNum。</summary>
    public long MultiDayRecNum;

    /// <summary>当前进行到的连充天数(1起)，对应mDayNum；领取一档后推进。</summary>
    public int MultiDayNum;

    /// <summary>当前连充档位是否已领取(0/1)，对应mReward。</summary>
    public int MultiDayReward;

    /// <summary>每日累充(RechargeDailyConfig)领取记录所属UTC+8日期，格式yyyyMMdd。</summary>
    public int DayRechargeStamp;

    /// <summary>今日各档位已领取次数；跨日清空，S27/82的getCount=已充达标次数-已领次数。</summary>
    /// <remarks>旧字段DayRechargeClaimed(HashSet)已被本字典取代，Newtonsoft读取旧档时忽略未知成员。</remarks>
    public Dictionary<int, int> DayRechargeClaimCount = [];

    /// <summary>每日累充礼包历次累计领取次数，跨日不清零，对应「累计奖励」taskType91(341族)任务进度。</summary>
    /// <remarks>旧档无此字段时由各日已领次数回填，保证已有领取事实不会让累计次数从零开始。</remarks>
    public int DayRechargeClaimTotal;

    /// <summary>历次已确认游戏真充的累计额度，对应allRmbCard，不代表外部支付流水。</summary>
    public long TotalCardAmount;

    /// <summary>上次成功领取当日终身福利的个人开服日；零表示尚未日领。</summary>
    public int RealClaimDay;

    /// <summary>日领与补领累计实际发放的福利充值卡总面值，单位为元，不计入真充。</summary>
    public long RealBackfillPaidAmount;

    /// <summary>充值排行(type67)各期内的累计充值额度，键为活动号，单位为元的千倍。</summary>
    /// <remarks>期次结束后不再增长，榜单与结算都以该账本为准，离线角色也能入榜。</remarks>
    public Dictionary<int, long> PeriodRecharge = [];

    /// <summary>普通充值已完成首购的配置档位，永久保留，不随业务日重置。</summary>
    public HashSet<int> NormalFirstPurchases = [];

    /// <summary>黄金充值已完成首购的配置档位，复购不再计入游戏真充。</summary>
    public HashSet<int> GoldFirstPurchases = [];

    /// <summary>成功提交的直购单调序号，用于确认意图的持久去重。</summary>
    public long PurchaseSequence;

    /// <summary>最后成功直购的幂等键，与扣费和发货一起保存。</summary>
    public string LastPurchaseKey = "";

    /// <summary>普通充值触发的限时附加礼包事实，按普通充值档位5或6记录。</summary>
    public Dictionary<int, RechargeLimitGiftInfo> NormalLimitGifts = [];

    /// <summary>直购超值特惠（AddUp，1460限时首充）已购买礼包编号，按活动类型分组。</summary>
    public Dictionary<int, HashSet<int>> AddUpBought = [];

    /// <summary>直购超值特惠礼包已交付奖励编号；购买即交付时与已购买集合一致。</summary>
    public Dictionary<int, HashSet<int>> AddUpClaimed = [];

    /// <summary>十倍充值已完成的档位编号（1至8），每档只能充值一次并驱动S27/79位图。</summary>
    public HashSet<int> TenfoldRechargeIds = [];

    /// <summary>充值仙玉当前周期已完成首购的档位编号，驱动S27/107首购标记位图。</summary>
    public HashSet<int> TokenFirstPurchases = [];

    /// <summary>每日充值（DayRechargeCC）今日已领取次数归属的 UTC+8 自然日戳（yyyyMMdd），跨日视为 0。</summary>
    public int DayRechargeDayStamp;

    /// <summary>今日各阶段（RechargeDailyConfig 阶段 id）已领取次数，跨日按 DayRechargeDayStamp 重置。</summary>
    public Dictionary<int, int> DayRechargeClaimed = [];

    /// <summary>特权礼包（TeQuanGiftConfig）已完成购买的轮次编号，永久保留，不随开服日或跨日重置。</summary>
    public HashSet<int> PrivilegeGiftRounds = [];

    /// <summary>深复制额度、首购和限时资格，候选计算不修改在线角色的事实。</summary>
    /// <returns>独立充值记录及其所有可变集合。</returns>
    public RechargeInfo Clone()
    {
        RechargeInfo copy = (RechargeInfo)MemberwiseClone();
        copy.NormalFirstPurchases = new HashSet<int>(NormalFirstPurchases);
        copy.GoldFirstPurchases = new HashSet<int>(GoldFirstPurchases);
        copy.NormalLimitGifts = NormalLimitGifts.ToDictionary(pair => pair.Key, pair => pair.Value.Clone());
        copy.AddUpBought = AddUpBought.ToDictionary(pair => pair.Key, pair => new HashSet<int>(pair.Value));
        copy.AddUpClaimed = AddUpClaimed.ToDictionary(pair => pair.Key, pair => new HashSet<int>(pair.Value));
        copy.TenfoldRechargeIds = new HashSet<int>(TenfoldRechargeIds);
        copy.TokenFirstPurchases = new HashSet<int>(TokenFirstPurchases);
        copy.DayRechargeClaimed = new Dictionary<int, int>(DayRechargeClaimed);
        copy.PrivilegeGiftRounds = new HashSet<int>(PrivilegeGiftRounds);
        copy.DayRechargeClaimCount = new Dictionary<int, int>(DayRechargeClaimCount);
        copy.DayRechargeClaimTotal = DayRechargeClaimTotal;
        copy.PeriodRecharge = new Dictionary<int, long>(PeriodRecharge);
        return copy;
    }

    /// <summary>拒绝负数、日累计大于总累计及无法由协议double无损表示的金额。</summary>
    /// <exception cref="InvalidDataException">充值事实损坏。</exception>
    public void Validate()
    {
        if (MultiDayStamp < 0 || MultiDayRecNum < 0 || MultiDayRecNum > BagHelper.MaximumExactInteger ||
            MultiDayNum < 0 || MultiDayNum > 1000 || MultiDayReward is < 0 or > 1)
            throw new InvalidDataException("角色多日充值活动事实无效。");
        if (DayRechargeStamp < 0 || DayRechargeClaimCount is null ||
            DayRechargeClaimCount.Any(pair => pair.Key <= 0 || pair.Key > 1000 || pair.Value < 0 ||
                pair.Value > 100000) || DayRechargeClaimTotal < 0 || DayRechargeClaimTotal > 1000000)
            throw new InvalidDataException("角色每日累充领取事实无效。");
        if (ItemDayStamp < 0 || CardDayStamp < 0 || GoldShoppingDayStamp < 0 || RealClaimDay < 0 ||
            RealBackfillPaidAmount < 0 || RealBackfillPaidAmount > BagHelper.MaximumExactInteger ||
            DayItemAmount < 0 || DayCardAmount < 0 || DayGoldShoppingAmount < 0 ||
            TotalItemAmount < DayItemAmount || TotalCardAmount < DayCardAmount ||
            DayGoldShoppingAmount > TotalCardAmount ||
            GoldShoppingDayStamp == 0 && DayGoldShoppingAmount != 0 ||
            TotalItemAmount > BagHelper.MaximumExactInteger || TotalCardAmount > int.MaxValue ||
            TotalItemAmount > BagHelper.MaximumExactInteger - TotalCardAmount)
            throw new InvalidDataException("角色充值额度无效。");
        // 档位、限时和去重事实同样是经济凭据，损坏时不能当作尚未购买。
        if (NormalFirstPurchases is null || GoldFirstPurchases is null || NormalLimitGifts is null ||
            AddUpBought is null || AddUpClaimed is null || TenfoldRechargeIds is null || TokenFirstPurchases is null ||
            DayRechargeClaimed is null || DayRechargeDayStamp < 0 ||
            PrivilegeGiftRounds is null || PrivilegeGiftRounds.Count > 64 ||
            PrivilegeGiftRounds.Any(round => round <= 0 || round > 64) ||
            DayRechargeClaimed.Count > 64 ||
            DayRechargeClaimed.Any(pair => pair.Key <= 0 || pair.Key > 999 || pair.Value < 0) ||
            PeriodRecharge is null ||
            PeriodRecharge.Any(pair => pair.Key <= 0 || pair.Value < 0 || pair.Value > BagHelper.MaximumExactInteger) ||
            NormalFirstPurchases.Any(index => index is < 1 or > 6) ||
            TenfoldRechargeIds.Any(index => index is < 1 or > 8) ||
            TokenFirstPurchases.Any(index => index is < 1 or > 8) ||
            GoldFirstPurchases.Any(index => index is < 1 or > 8) ||
            PurchaseSequence < 0 || PurchaseSequence > BagHelper.MaximumExactInteger ||
            LastPurchaseKey is null || LastPurchaseKey.Length > 200 ||
            (PurchaseSequence == 0) != (LastPurchaseKey.Length == 0) ||
            NormalLimitGifts.Any(pair => pair.Key is not (5 or 6) || pair.Value is null ||
                pair.Value.EndAtUnixSeconds <= 0 || pair.Value.EndAtUnixSeconds > int.MaxValue) ||
            AddUpBought.Any(pair => pair.Key <= 0 || pair.Value is null || pair.Value.Any(id => id <= 0)) ||
            AddUpClaimed.Any(pair => pair.Key <= 0 || pair.Value is null || pair.Value.Any(id => id <= 0) ||
                !AddUpBought.TryGetValue(pair.Key, out HashSet<int>? boughtIds) || !pair.Value.IsSubsetOf(boughtIds)))
            throw new InvalidDataException("角色直购事实无效。");
    }
}

/// <summary>普通充值触发的单次限时礼包资格，与其奖励领取事实同档保存。</summary>
public sealed class RechargeLimitGiftInfo
{
    /// <summary>限时礼包关闭的Unix秒，重登不延长倒计时。</summary>
    public long EndAtUnixSeconds;

    /// <summary>已经取得限时赠送或支付灵符领取，两个入口均不得再次发奖。</summary>
    public bool Claimed;

    /// <summary>复制限时资格，避免候选领取修改在线角色。</summary>
    /// <returns>独立限时礼包记录。</returns>
    public RechargeLimitGiftInfo Clone() => (RechargeLimitGiftInfo)MemberwiseClone();
}
