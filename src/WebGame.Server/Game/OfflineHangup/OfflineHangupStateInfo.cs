namespace WebGame.Server;

/// <summary>随角色JSON保存的真实离线待领收益，不把停服或等待时间补算为收益。</summary>
public sealed class OfflineHangupStateInfo
{
    /// <summary>拾取顺序排列的实例，保留UID、绑定、星数及全部属性。</summary>
    public List<ItemInfo> Items = [];
    /// <summary>已拾取的货币和转换奖励；经验不在此处延迟。</summary>
    public List<CurrencyInfo> Currencies = [];
    /// <summary>实际执行有效角色回调累计的挂机整秒数。</summary>
    public long AccumulatedSeconds;
    /// <summary>最近一次真实机器人启动的UTC秒数，仅供诊断，不作为补算依据。</summary>
    public long StartedAtUnixSeconds;
    /// <summary>当前收益运行批次，与离线池准入批次一致。</summary>
    public string BatchId = "";
    /// <summary>容量或实际运行时长已达到上限。</summary>
    public bool Paused;
    /// <summary>暂停原因的本地可读说明。</summary>
    public string PauseReason = "";
    /// <summary>累计已自动回收的实际物品数量。</summary>
    public int RecycledCount;
    /// <summary>累计已自动熔炼的实际物品数量。</summary>
    public int SmeltedCount;

    /// <summary>为经济候选复制全部实例与余额。</summary>
    /// <returns>不共享集合或物品属性字典的独立快照。</returns>
    public OfflineHangupStateInfo Clone() => new()
    {
        Items = Items.Select(item => item.Clone()).ToList(),
        Currencies = Currencies.Select(value => value.Clone()).ToList(),
        AccumulatedSeconds = AccumulatedSeconds, StartedAtUnixSeconds = StartedAtUnixSeconds,
        BatchId = BatchId, Paused = Paused, PauseReason = PauseReason,
        RecycledCount = RecycledCount, SmeltedCount = SmeltedCount
    };

    /// <summary>校验待领区实例边界、编号及余额；不迁移或静默修复损坏存档。</summary>
    /// <param name="role">待验证的权威角色。</param><param name="config">固定物品和货币配置。</param>
    public void Validate(RoleInfo role, GameConfig config)
    {
        if (Items is null || Currencies is null || Items.Count > OfflineHangupHelper.Capacity ||
            AccumulatedSeconds < 0 || AccumulatedSeconds > int.MaxValue ||
            StartedAtUnixSeconds < 0 || BatchId is null || BatchId.Length > 64 ||
            PauseReason is null || PauseReason.Length > 128 || RecycledCount < 0 || SmeltedCount < 0 ||
            Items.Any(item => item is null || item.Uid <= 0 || item.Uid > BagHelper.MaximumExactInteger ||
                item.Count <= 0 || item.Count > BagHelper.Overlay(config, item.ItemId) || item.EquipSlot >= 0 ||
                item.Attributes is null || item.Attributes.Any(pair => pair.Key < 0 || !double.IsFinite(pair.Value)) ||
                item.CountryWarSeason < 0 || item.WhiteStar < 0 || item.GoldStar < 0 ||
                (long)item.WhiteStar + item.GoldStar > 10) ||
            Items.Select(item => item.Uid).Distinct().Count() != Items.Count ||
            Items.Any(item => role.Game.Items.Any(owned => owned.Uid == item.Uid)) ||
            Currencies.Any(value => value is null || value.Type <= 0 || value.Amount <= 0 ||
                value.Amount > BagHelper.MaximumExactInteger ||
                !config.Table("MoneyConfig").TryGetProperty(value.Type.ToString(), out _)) ||
            Currencies.Select(value => value.Type).Distinct().Count() != Currencies.Count)
            throw new InvalidDataException("离线待领收益存档结构或实例状态无效。");
    }
}
