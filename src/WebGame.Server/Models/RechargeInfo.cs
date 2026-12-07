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

    /// <summary>历次已确认游戏真充的累计额度，对应allRmbCard，不代表外部支付流水。</summary>
    public long TotalCardAmount;

    /// <summary>上次成功领取当日终身福利的个人开服日；零表示尚未日领。</summary>
    public int RealClaimDay;

    /// <summary>日领与补领累计实际发放的福利充值卡总面值，单位为元，不计入真充。</summary>
    public long RealBackfillPaidAmount;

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

    /// <summary>深复制额度、首购和限时资格，候选计算不修改在线角色的事实。</summary>
    /// <returns>独立充值记录及其所有可变集合。</returns>
    public RechargeInfo Clone()
    {
        RechargeInfo copy = (RechargeInfo)MemberwiseClone();
        copy.NormalFirstPurchases = new HashSet<int>(NormalFirstPurchases);
        copy.GoldFirstPurchases = new HashSet<int>(GoldFirstPurchases);
        copy.NormalLimitGifts = NormalLimitGifts.ToDictionary(pair => pair.Key, pair => pair.Value.Clone());
        return copy;
    }

    /// <summary>拒绝负数、日累计大于总累计及无法由协议double无损表示的金额。</summary>
    /// <exception cref="InvalidDataException">充值事实损坏。</exception>
    public void Validate()
    {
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
            NormalFirstPurchases.Any(index => index is < 1 or > 6) ||
            GoldFirstPurchases.Any(index => index is < 1 or > 8) ||
            PurchaseSequence < 0 || PurchaseSequence > BagHelper.MaximumExactInteger ||
            LastPurchaseKey is null || LastPurchaseKey.Length > 200 ||
            (PurchaseSequence == 0) != (LastPurchaseKey.Length == 0) ||
            NormalLimitGifts.Any(pair => pair.Key is not (5 or 6) || pair.Value is null ||
                pair.Value.EndAtUnixSeconds <= 0 || pair.Value.EndAtUnixSeconds > int.MaxValue))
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
