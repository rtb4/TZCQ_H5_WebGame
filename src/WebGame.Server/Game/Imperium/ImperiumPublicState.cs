namespace WebGame.Server;

/// <summary>
/// 全服皇图霸业派兵记录公共状态：提供独立候选读写、角色保存前的预留写入、
/// 角色行确认后的发布（Pending→Dispatches）或未提交的撤销，以及启动恢复。
/// 调用方必须持有皇图霸业公共门。
/// </summary>
internal sealed class ImperiumPublicState
{
    /// <summary>正式派兵记录最多保留条数；更早的过期记录在预留时裁剪，避免公共实体无限增长。</summary>
    private const int MaxDispatches = 500;

    /// <summary>过期记录在到达时间之后继续保留的诊断时长（秒）。</summary>
    private const int ExpiredRetentionSeconds = 86400;

    /// <summary>城池守将任命记录上限（ImperiumMapConfig 共 113 节点，留足余量）。</summary>
    private const int MaxDefenders = 200;

    /// <summary>当前赛季被占领城池记录上限。</summary>
    private const int MaxCities = 500;

    /// <summary>当前赛季个人攻城值记录上限（每城每玩家一条）。</summary>
    private const int MaxAttackers = 5000;

    /// <summary>当前赛季占领历史记录上限。</summary>
    private const int MaxConquests = 2000;

    /// <summary>已结算派兵操作键上限（与 Dispatches 生命周期同步裁剪）。</summary>
    private const int MaxSettled = 5000;

    /// <summary>当前赛季全服日志记录上限（超出按时间/序号保留最新）。</summary>
    internal const int MaxZoneLogs = 1000;

    /// <summary>皇城每日 24 点结算进度记录上限（每赛季每皇城一条）。</summary>
    internal const int MaxKingSettles = 50;

    /// <summary>联盟投靠申请记录上限（每赛季每对阵营最多一条）。</summary>
    internal const int MaxAllianceApplies = 64;

    /// <summary>已成立联盟关系记录上限（每赛季每阵营最多一个关系，16 阵营最多 8 对）。</summary>
    internal const int MaxAlliances = 8;

    /// <summary>终占奖励赛季结算标记上限（每赛季一条，保留历史结算标记供补发）。</summary>
    internal const int MaxFinalSettles = 50;

    /// <summary>终占奖励快照记录上限（每赛季每参与角色一条，按角色保留供离线补发）。</summary>
    internal const int MaxFinalRewards = 2000;

    /// <summary>皇城个人归属奖励快照记录上限（每赛季仅皇城一名赛季派兵最高者，按赛季保留供离线补发）。</summary>
    internal const int MaxFinalPersonalRewards = 50;

    /// <summary>天下共主奖励快照记录上限（每赛季仅天下共主联盟国王一名，按赛季保留供离线补发）。</summary>
    internal const int MaxFinalUltimateRewards = 50;

    /// <summary>赛季排名奖励快照记录上限（每赛季最多 999 名，按赛季与角色保留供离线补发；多赛季历史留足余量）。</summary>
    internal const int MaxFinalRankRewards = 10000;

    /// <summary>断路保护记录上限（每赛季每城每阵营一条；113 节点最多 1808 条，留足余量）。</summary>
    private const int MaxBreaks = 5000;

    /// <summary>每日占领奖励业务日锁存记录上限（最近 DailyRetentionDays 个业务日 × 配置每日奖励城池数，留足余量）。</summary>
    internal const int MaxDailyCities = 1000;

    /// <summary>每日占领奖励业务日锁存保留的业务日数量（含当日，按 DayStamp 降序裁剪）。</summary>
    internal const int DailyRetentionDays = 7;

    private readonly PublicStateStore<ImperiumPublicInfo> storage;
    private State state;

    /// <summary>严格读取本服派兵公共实体；首次无发布记录时保存空图。</summary>
    /// <param name="serverId">公共实体所属区服。</param>
    public ImperiumPublicState(int serverId)
    {
        storage = new PublicStateStore<ImperiumPublicInfo>(serverId);
        ImperiumPublicInfo entity = storage.Load(() => new ImperiumPublicInfo());
        state = new State
        {
            Dispatches = ReadRecords(entity.Dispatches),
            Pending = ReadRecords(entity.Pending),
            Defenders = ReadDefenders(entity.Defenders),
            Cities = ReadCities(entity.Cities),
            Attackers = ReadAttackers(entity.Attackers),
            History = ReadConquests(entity.History),
            Settled = ReadSettled(entity.Settled),
            ZoneLogs = ReadZoneLogs(entity.ZoneLogs),
            KingSettles = ReadKingSettles(entity.KingSettles),
            AllianceApplies = ReadAllianceApplies(entity.AllianceApplies),
            Alliances = ReadAlliances(entity.Alliances),
            FinalSettles = ReadFinalSettles(entity.FinalSettles),
            FinalRewards = ReadFinalRewards(entity.FinalRewards),
            FinalPersonalRewards = ReadFinalPersonalRewards(entity.FinalPersonalRewards),
            FinalUltimateRewards = ReadFinalUltimateRewards(entity.FinalUltimateRewards),
            FinalRankRewards = ReadFinalRankRewards(entity.FinalRankRewards),
            DailyCities = ReadDailyCities(entity.DailyCities),
            Breaks = ReadBreaks(entity.Breaks)
        };
        Validate(state);
    }

    /// <summary>复制已确认的公开派兵记录、预留与城池守将，不共享可变记录对象。</summary>
    /// <returns>独立状态副本，仅供持公共门的调用链使用。</returns>
    public State Read()
    {
        storage.EnsureAvailable();
        State current = Volatile.Read(ref state);
        return new State
        {
            Dispatches = CopyRecords(current.Dispatches),
            Pending = CopyRecords(current.Pending),
            Defenders = CopyDefenders(current.Defenders),
            Cities = CopyCities(current.Cities),
            Attackers = CopyAttackers(current.Attackers),
            History = CopyConquests(current.History),
            Settled = CopySettled(current.Settled),
            ZoneLogs = CopyZoneLogs(current.ZoneLogs),
            KingSettles = CopyKingSettles(current.KingSettles),
            AllianceApplies = CopyAllianceApplies(current.AllianceApplies),
            Alliances = CopyAlliances(current.Alliances),
            FinalSettles = CopyFinalSettles(current.FinalSettles),
            FinalRewards = CopyFinalRewards(current.FinalRewards),
            FinalPersonalRewards = CopyFinalPersonalRewards(current.FinalPersonalRewards),
            FinalUltimateRewards = CopyFinalUltimateRewards(current.FinalUltimateRewards),
            FinalRankRewards = CopyFinalRankRewards(current.FinalRankRewards),
            DailyCities = CopyDailyCities(current.DailyCities),
            Breaks = CopyBreaks(current.Breaks)
        };
    }

    /// <summary>校验后重建关联子表并保存发布，失败不覆盖已确认缓存。</summary>
    /// <param name="candidate">持公共门且从当前权威状态创建的独立候选。</param>
    public void Save(State candidate)
    {
        Validate(candidate);
        storage.Save(new ImperiumPublicInfo
        {
            Dispatches = WriteRecords(candidate.Dispatches),
            Pending = WriteRecords(candidate.Pending),
            Defenders = WriteDefenders(candidate.Defenders),
            Cities = WriteCities(candidate.Cities),
            Attackers = WriteAttackers(candidate.Attackers),
            History = WriteConquests(candidate.History),
            Settled = WriteSettled(candidate.Settled),
            ZoneLogs = WriteZoneLogs(candidate.ZoneLogs),
            KingSettles = WriteKingSettles(candidate.KingSettles),
            AllianceApplies = WriteAllianceApplies(candidate.AllianceApplies),
            Alliances = WriteAlliances(candidate.Alliances),
            FinalSettles = WriteFinalSettles(candidate.FinalSettles),
            FinalRewards = WriteFinalRewards(candidate.FinalRewards),
            FinalPersonalRewards = WriteFinalPersonalRewards(candidate.FinalPersonalRewards),
            FinalUltimateRewards = WriteFinalUltimateRewards(candidate.FinalUltimateRewards),
            FinalRankRewards = WriteFinalRankRewards(candidate.FinalRankRewards),
            DailyCities = WriteDailyCities(candidate.DailyCities),
            Breaks = WriteBreaks(candidate.Breaks)
        });
        Volatile.Write(ref state, candidate);
    }

    /// <summary>
    /// 按权威角色行确认或撤销该角色的待确认派兵预留：角色存档包含同键同字段的派兵事实
    /// （且为最后一次派兵操作）时发布到 Dispatches，否则视为未提交并丢弃预留。
    /// </summary>
    /// <param name="saved">已保存或从数据库严格重载的权威角色。</param>
    public void Resolve(RoleInfo saved)
    {
        State current = Read();
        DispatchRecord? pending = current.Pending.SingleOrDefault(value => value.ActorId == saved.ActorId);
        if (pending is null)
            return;
        ImperiumTroopsStateInfo personal = saved.Game.ImperiumTroops;
        ImperiumPersonalDispatchInfo? record = personal.Dispatches
            .SingleOrDefault(value => value.OperationKey == pending.OperationKey);
        if (record is not null && personal.LastDispatchOperation == pending.OperationKey &&
            record.SeasonId == pending.SeasonId && record.NodeId == pending.NodeId &&
            record.CampId == pending.CampId && record.Troops == pending.Troops &&
            record.DispatchTimes == pending.DispatchTimes && record.MoralePct == pending.MoralePct &&
            record.CreatedAt == pending.CreatedAt &&
            record.EndTime == pending.EndTime)
        {
            if (!current.Dispatches.Any(value => value.OperationKey == pending.OperationKey))
            {
                pending.Name = string.IsNullOrEmpty(saved.Name) ? pending.Name : saved.Name;
                current.Dispatches.Add(pending);
            }
        }
        current.Pending.RemoveAll(value => value.OperationKey == pending.OperationKey);
        Save(current);
    }

    /// <summary>
    /// 为候选角色新增的派兵事实写入公共预留；候选没有新增派兵时返回空键。
    /// 角色行保存成功后由 Resolve 转入 Dispatches，保存失败由 Release 撤销。
    /// </summary>
    /// <param name="before">提交前权威角色。</param>
    /// <param name="candidate">已执行 147/2 派兵的候选角色。</param>
    /// <param name="nowUnix">当前业务时间（Unix 秒，随测试时间覆盖）。</param>
    /// <returns>新预留的操作键；没有新增派兵时为空字符串。</returns>
    public string Reserve(RoleInfo before, RoleInfo candidate, int nowUnix)
    {
        ImperiumTroopsStateInfo personalBefore = before.Game.ImperiumTroops;
        ImperiumTroopsStateInfo personal = candidate.Game.ImperiumTroops;
        string key = personal.LastDispatchOperation;
        if (key.Length == 0 || key == personalBefore.LastDispatchOperation)
            return "";
        ImperiumPersonalDispatchInfo record = personal.Dispatches.SingleOrDefault(value => value.OperationKey == key) ??
            throw new InvalidDataException("皇图霸业派兵候选缺少角色个人派兵事实。");
        State current = Read();
        if (current.Pending.Any(value => value.ActorId == candidate.ActorId))
            throw new GameplayException("本角色上一次皇图霸业派兵记录尚待确认，请稍后重试。");
        if (current.Dispatches.Any(value => value.OperationKey == key))
            return "";
        // 只裁剪到达已超过一天的旧记录与超出上限的最旧记录，不触碰待确认预留。
        current.Dispatches.RemoveAll(value => value.EndTime <= nowUnix - ExpiredRetentionSeconds);
        if (current.Dispatches.Count >= MaxDispatches)
        {
            current.Dispatches = current.Dispatches
                .OrderBy(value => value.CreatedAt).ThenBy(value => value.EndTime)
                .TakeLast(MaxDispatches - 1).ToList();
        }
        string name = candidate.Name ?? "";
        if (name.Length == 0)
            name = "角色" + candidate.ActorId;
        current.Pending.Add(new DispatchRecord
        {
            ActorId = candidate.ActorId,
            OperationKey = key,
            SeasonId = record.SeasonId,
            NodeId = record.NodeId,
            CampId = record.CampId,
            Name = name,
            Troops = record.Troops,
            DispatchTimes = record.DispatchTimes,
            MoralePct = record.MoralePct,
            CreatedAt = record.CreatedAt,
            EndTime = record.EndTime
        });
        Save(current);
        return key;
    }

    /// <summary>明确未提交的角色行撤销对应待确认派兵预留；没有该预留时不写库。</summary>
    /// <param name="key">预留操作键；空键直接忽略。</param>
    public void Release(string key)
    {
        if (key.Length == 0)
            return;
        State current = Read();
        if (current.Pending.RemoveAll(value => value.OperationKey == key) > 0)
            Save(current);
    }

    /// <summary>复制公开与预留记录，避免候选修改污染已确认缓存。</summary>
    private static List<DispatchRecord> CopyRecords(List<DispatchRecord> records) =>
        records.Select(value => new DispatchRecord
        {
            ActorId = value.ActorId, OperationKey = value.OperationKey, SeasonId = value.SeasonId,
            NodeId = value.NodeId, CampId = value.CampId, Name = value.Name, Troops = value.Troops,
            DispatchTimes = value.DispatchTimes, MoralePct = value.MoralePct, CreatedAt = value.CreatedAt,
            EndTime = value.EndTime
        }).ToList();

    /// <summary>将数据库关联子行转换为运行态记录，拒绝缺失或损坏数据。</summary>
    private static List<DispatchRecord> ReadRecords(ListSafe<ImperiumPublicEntry>? records)
    {
        if (records is null)
            throw new InvalidDataException("皇图霸业派兵公共记录关联列表缺失。");
        return records.ToList().Select(value => new DispatchRecord
        {
            ActorId = value?.ActorId ?? 0, OperationKey = value?.OperationKey ?? "", SeasonId = value?.SeasonId ?? 0,
            NodeId = value?.NodeId ?? 0, CampId = value?.CampId ?? 0, Name = value?.Name ?? "",
            Troops = value?.Troops ?? 0, DispatchTimes = value?.DispatchTimes ?? 0,
            MoralePct = value?.MoralePct ?? 0,
            CreatedAt = value?.CreatedAt ?? 0, EndTime = value?.EndTime ?? 0
        }).ToList();
    }

    /// <summary>重建关联子实体，不复用旧子行编号，避免修改已确认公共快照。</summary>
    private static ListSafe<ImperiumPublicEntry> WriteRecords(List<DispatchRecord> records) =>
        records.Select(value => new ImperiumPublicEntry
        {
            Id = 0, OperationKey = value.OperationKey, ActorId = value.ActorId, SeasonId = value.SeasonId,
            NodeId = value.NodeId, CampId = value.CampId, Name = value.Name, Troops = value.Troops,
            DispatchTimes = value.DispatchTimes, MoralePct = value.MoralePct, CreatedAt = value.CreatedAt,
            EndTime = value.EndTime
        }).ToListSafe();

    /// <summary>复制城池守将运行态记录，避免候选修改污染已确认缓存。</summary>
    private static List<DefenderRecord> CopyDefenders(List<DefenderRecord> records) =>
        records.Select(value => new DefenderRecord
        {
            SeasonId = value.SeasonId, NodeId = value.NodeId, ActorId = value.ActorId, ServerId = value.ServerId,
            Name = value.Name, Job = value.Job, Sex = value.Sex, Hp = value.Hp, AppointedAt = value.AppointedAt
        }).ToList();

    /// <summary>将数据库关联子行转换为守将运行态记录；旧公共根没有该子表时视为无任命。</summary>
    private static List<DefenderRecord> ReadDefenders(ListSafe<ImperiumDefenderEntry>? records)
    {
        if (records is null)
            return [];
        return records.ToList().Select(value => new DefenderRecord
        {
            SeasonId = value?.SeasonId ?? 0, NodeId = value?.NodeId ?? 0, ActorId = value?.ActorId ?? 0,
            ServerId = value?.ServerId ?? 0, Name = value?.Name ?? "", Job = value?.Job ?? 0,
            Sex = value?.Sex ?? 0, Hp = value?.Hp ?? 0, AppointedAt = value?.AppointedAt ?? 0
        }).ToList();
    }

    /// <summary>重建守将关联子实体，不复用旧子行编号，避免修改已确认公共快照。</summary>
    private static ListSafe<ImperiumDefenderEntry> WriteDefenders(List<DefenderRecord> records) =>
        records.Select(value => new ImperiumDefenderEntry
        {
            Id = 0, SeasonId = value.SeasonId, NodeId = value.NodeId, ActorId = value.ActorId,
            ServerId = value.ServerId, Name = value.Name, Job = value.Job, Sex = value.Sex, Hp = value.Hp,
            AppointedAt = value.AppointedAt
        }).ToListSafe();

    /// <summary>复制已占领城池运行态记录。</summary>
    private static List<CityRecord> CopyCities(List<CityRecord> records) =>
        records.Select(value => new CityRecord
        {
            SeasonId = value.SeasonId, NodeId = value.NodeId, OwnerCampId = value.OwnerCampId,
            OccupyTime = value.OccupyTime, BelongAddTime = value.BelongAddTime, UpdatedAt = value.UpdatedAt
        }).ToList();

    /// <summary>读取城池归属子表；旧公共根没有该子表时视为无占领记录。</summary>
    private static List<CityRecord> ReadCities(ListSafe<ImperiumCityEntry>? records)
    {
        if (records is null)
            return [];
        return records.ToList().Select(value => new CityRecord
        {
            SeasonId = value?.SeasonId ?? 0, NodeId = value?.NodeId ?? 0,
            OwnerCampId = value?.OwnerCampId ?? 0, OccupyTime = value?.OccupyTime ?? 0,
            BelongAddTime = value?.BelongAddTime ?? 0,
            UpdatedAt = value?.UpdatedAt ?? 0
        }).ToList();
    }

    /// <summary>重建城池归属关联子实体。</summary>
    private static ListSafe<ImperiumCityEntry> WriteCities(List<CityRecord> records) =>
        records.Select(value => new ImperiumCityEntry
        {
            Id = 0, SeasonId = value.SeasonId, NodeId = value.NodeId, OwnerCampId = value.OwnerCampId,
            OccupyTime = value.OccupyTime, BelongAddTime = value.BelongAddTime, UpdatedAt = value.UpdatedAt
        }).ToListSafe();

    /// <summary>复制个人攻城值运行态记录。</summary>
    private static List<AttackerRecord> CopyAttackers(List<AttackerRecord> records) =>
        records.Select(value => new AttackerRecord
        {
            SeasonId = value.SeasonId, NodeId = value.NodeId, CampId = value.CampId, ActorId = value.ActorId,
            Name = value.Name, AttackValue = value.AttackValue, UpdatedAt = value.UpdatedAt
        }).ToList();

    /// <summary>读取个人攻城值子表；旧公共根没有该子表时视为无攻城值。</summary>
    private static List<AttackerRecord> ReadAttackers(ListSafe<ImperiumCityAttackerEntry>? records)
    {
        if (records is null)
            return [];
        return records.ToList().Select(value => new AttackerRecord
        {
            SeasonId = value?.SeasonId ?? 0, NodeId = value?.NodeId ?? 0, CampId = value?.CampId ?? 0,
            ActorId = value?.ActorId ?? 0, Name = value?.Name ?? "", AttackValue = value?.AttackValue ?? 0,
            UpdatedAt = value?.UpdatedAt ?? 0
        }).ToList();
    }

    /// <summary>重建个人攻城值关联子实体。</summary>
    private static ListSafe<ImperiumCityAttackerEntry> WriteAttackers(List<AttackerRecord> records) =>
        records.Select(value => new ImperiumCityAttackerEntry
        {
            Id = 0, SeasonId = value.SeasonId, NodeId = value.NodeId, CampId = value.CampId,
            ActorId = value.ActorId, Name = value.Name, AttackValue = value.AttackValue, UpdatedAt = value.UpdatedAt
        }).ToListSafe();

    /// <summary>复制城池占领历史运行态记录。</summary>
    private static List<ConquestRecord> CopyConquests(List<ConquestRecord> records) =>
        records.Select(value => new ConquestRecord
        {
            SeasonId = value.SeasonId, NodeId = value.NodeId, CampId = value.CampId, CampName = value.CampName,
            OccupyTime = value.OccupyTime
        }).ToList();

    /// <summary>读取占领历史子表；旧公共根没有该子表时视为无历史。</summary>
    private static List<ConquestRecord> ReadConquests(ListSafe<ImperiumConquestEntry>? records)
    {
        if (records is null)
            return [];
        return records.ToList().Select(value => new ConquestRecord
        {
            SeasonId = value?.SeasonId ?? 0, NodeId = value?.NodeId ?? 0, CampId = value?.CampId ?? 0,
            CampName = value?.CampName ?? "", OccupyTime = value?.OccupyTime ?? 0
        }).ToList();
    }

    /// <summary>重建占领历史关联子实体。</summary>
    private static ListSafe<ImperiumConquestEntry> WriteConquests(List<ConquestRecord> records) =>
        records.Select(value => new ImperiumConquestEntry
        {
            Id = 0, SeasonId = value.SeasonId, NodeId = value.NodeId, CampId = value.CampId,
            CampName = value.CampName, OccupyTime = value.OccupyTime
        }).ToListSafe();

    /// <summary>复制已结算派兵键运行态记录。</summary>
    private static List<SettledRecord> CopySettled(List<SettledRecord> records) =>
        records.Select(value => new SettledRecord
        {
            SeasonId = value.SeasonId, OperationKey = value.OperationKey, NodeId = value.NodeId,
            CampId = value.CampId, ActorId = value.ActorId, AttackValue = value.AttackValue, SettledAt = value.SettledAt
        }).ToList();

    /// <summary>读取已结算派兵键子表；旧公共根没有该子表时视为未结算。</summary>
    private static List<SettledRecord> ReadSettled(ListSafe<ImperiumSettledDispatchEntry>? records)
    {
        if (records is null)
            return [];
        return records.ToList().Select(value => new SettledRecord
        {
            SeasonId = value?.SeasonId ?? 0, OperationKey = value?.OperationKey ?? "", NodeId = value?.NodeId ?? 0,
            CampId = value?.CampId ?? 0, ActorId = value?.ActorId ?? 0, AttackValue = value?.AttackValue ?? 0,
            SettledAt = value?.SettledAt ?? 0
        }).ToList();
    }

    /// <summary>重建已结算派兵键关联子实体。</summary>
    private static ListSafe<ImperiumSettledDispatchEntry> WriteSettled(List<SettledRecord> records) =>
        records.Select(value => new ImperiumSettledDispatchEntry
        {
            Id = 0, SeasonId = value.SeasonId, OperationKey = value.OperationKey, NodeId = value.NodeId,
            CampId = value.CampId, ActorId = value.ActorId, AttackValue = value.AttackValue, SettledAt = value.SettledAt
        }).ToListSafe();

    /// <summary>复制全服日志运行态记录。</summary>
    private static List<ZoneLogRecord> CopyZoneLogs(List<ZoneLogRecord> records) =>
        records.Select(value => new ZoneLogRecord
        {
            SeasonId = value.SeasonId, LogType = value.LogType, LogTime = value.LogTime,
            Seq = value.Seq, Params = value.Params
        }).ToList();

    /// <summary>读取全服日志子表；旧公共根没有该子表时视为无日志。</summary>
    private static List<ZoneLogRecord> ReadZoneLogs(ListSafe<ImperiumZoneLogRecord>? records)
    {
        if (records is null)
            return [];
        return records.ToList().Select(value => new ZoneLogRecord
        {
            SeasonId = value?.SeasonId ?? 0, LogType = value?.LogType ?? 0, LogTime = value?.LogTime ?? 0,
            Seq = value?.Seq ?? 0, Params = value?.Params ?? ""
        }).ToList();
    }

    /// <summary>重建全服日志关联子实体。</summary>
    private static ListSafe<ImperiumZoneLogRecord> WriteZoneLogs(List<ZoneLogRecord> records) =>
        records.Select(value => new ImperiumZoneLogRecord
        {
            Id = 0, SeasonId = value.SeasonId, LogType = value.LogType, LogTime = value.LogTime,
            Seq = value.Seq, Params = value.Params
        }).ToListSafe();

    /// <summary>复制皇城每日 24 点结算进度运行态记录。</summary>
    private static List<KingSettleRecord> CopyKingSettles(List<KingSettleRecord> records) =>
        records.Select(value => new KingSettleRecord
        {
            SeasonId = value.SeasonId, NodeId = value.NodeId, SettledDay = value.SettledDay
        }).ToList();

    /// <summary>读取皇城结算进度子表；旧公共根没有该子表时视为尚未结算。</summary>
    private static List<KingSettleRecord> ReadKingSettles(ListSafe<ImperiumKingSettleEntry>? records)
    {
        if (records is null)
            return [];
        return records.ToList().Select(value => new KingSettleRecord
        {
            SeasonId = value?.SeasonId ?? 0, NodeId = value?.NodeId ?? 0, SettledDay = value?.SettledDay ?? 0
        }).ToList();
    }

    /// <summary>重建皇城结算进度关联子实体。</summary>
    private static ListSafe<ImperiumKingSettleEntry> WriteKingSettles(List<KingSettleRecord> records) =>
        records.Select(value => new ImperiumKingSettleEntry
        {
            Id = 0, SeasonId = value.SeasonId, NodeId = value.NodeId, SettledDay = value.SettledDay
        }).ToListSafe();

    /// <summary>复制联盟申请运行态记录，避免候选修改污染已确认缓存。</summary>
    private static List<AllianceApplyRecord> CopyAllianceApplies(List<AllianceApplyRecord> records) =>
        records.Select(value => new AllianceApplyRecord
        {
            SeasonId = value.SeasonId, ApplicantCampId = value.ApplicantCampId,
            TargetCampId = value.TargetCampId, CreatedAt = value.CreatedAt
        }).ToList();

    /// <summary>读取联盟申请子表；旧公共根没有该子表时视为无申请。</summary>
    private static List<AllianceApplyRecord> ReadAllianceApplies(ListSafe<ImperiumAllianceApplyEntry>? records)
    {
        if (records is null)
            return [];
        return records.ToList().Select(value => new AllianceApplyRecord
        {
            SeasonId = value?.SeasonId ?? 0, ApplicantCampId = value?.ApplicantCampId ?? 0,
            TargetCampId = value?.TargetCampId ?? 0, CreatedAt = value?.CreatedAt ?? 0
        }).ToList();
    }

    /// <summary>重建联盟申请关联子实体，不复用旧子行编号。</summary>
    private static ListSafe<ImperiumAllianceApplyEntry> WriteAllianceApplies(List<AllianceApplyRecord> records) =>
        records.Select(value => new ImperiumAllianceApplyEntry
        {
            Id = 0, SeasonId = value.SeasonId, ApplicantCampId = value.ApplicantCampId,
            TargetCampId = value.TargetCampId, CreatedAt = value.CreatedAt
        }).ToListSafe();

    /// <summary>复制联盟关系运行态记录，避免候选修改污染已确认缓存。</summary>
    private static List<AllianceRecord> CopyAlliances(List<AllianceRecord> records) =>
        records.Select(value => new AllianceRecord
        {
            SeasonId = value.SeasonId, OverlordCampId = value.OverlordCampId, VassalCampId = value.VassalCampId,
            AllianceCode = value.AllianceCode, CreatedAt = value.CreatedAt
        }).ToList();

    /// <summary>读取联盟关系子表；旧公共根没有该子表时视为无结盟。</summary>
    private static List<AllianceRecord> ReadAlliances(ListSafe<ImperiumAllianceEntry>? records)
    {
        if (records is null)
            return [];
        return records.ToList().Select(value => new AllianceRecord
        {
            SeasonId = value?.SeasonId ?? 0, OverlordCampId = value?.OverlordCampId ?? 0,
            VassalCampId = value?.VassalCampId ?? 0, AllianceCode = value?.AllianceCode ?? 0,
            CreatedAt = value?.CreatedAt ?? 0
        }).ToList();
    }

    /// <summary>重建联盟关系关联子实体，不复用旧子行编号。</summary>
    private static ListSafe<ImperiumAllianceEntry> WriteAlliances(List<AllianceRecord> records) =>
        records.Select(value => new ImperiumAllianceEntry
        {
            Id = 0, SeasonId = value.SeasonId, OverlordCampId = value.OverlordCampId,
            VassalCampId = value.VassalCampId, AllianceCode = value.AllianceCode, CreatedAt = value.CreatedAt
        }).ToListSafe();

    /// <summary>复制终占奖励赛季结算标记运行态记录。</summary>
    private static List<FinalSettleRecord> CopyFinalSettles(List<FinalSettleRecord> records) =>
        records.Select(value => new FinalSettleRecord
        {
            SeasonId = value.SeasonId, SettledAt = value.SettledAt, WinnerCities = value.WinnerCities,
            RewardActors = value.RewardActors
        }).ToList();

    /// <summary>读取终占奖励赛季结算标记子表；旧公共根没有该子表时视为尚未结算。</summary>
    private static List<FinalSettleRecord> ReadFinalSettles(ListSafe<ImperiumFinalSettleEntry>? records)
    {
        if (records is null)
            return [];
        return records.ToList().Select(value => new FinalSettleRecord
        {
            SeasonId = value?.SeasonId ?? 0, SettledAt = value?.SettledAt ?? 0,
            WinnerCities = value?.WinnerCities ?? 0, RewardActors = value?.RewardActors ?? 0
        }).ToList();
    }

    /// <summary>重建终占奖励赛季结算标记关联子实体。</summary>
    private static ListSafe<ImperiumFinalSettleEntry> WriteFinalSettles(List<FinalSettleRecord> records) =>
        records.Select(value => new ImperiumFinalSettleEntry
        {
            Id = 0, SeasonId = value.SeasonId, SettledAt = value.SettledAt, WinnerCities = value.WinnerCities,
            RewardActors = value.RewardActors
        }).ToListSafe();

    /// <summary>复制终占奖励快照运行态记录。</summary>
    private static List<FinalRewardRecord> CopyFinalRewards(List<FinalRewardRecord> records) =>
        records.Select(value => new FinalRewardRecord
        {
            SeasonId = value.SeasonId, ActorId = value.ActorId, CampId = value.CampId,
            AllianceCode = value.AllianceCode, CityCount = value.CityCount, Rewards = value.Rewards
        }).ToList();

    /// <summary>读取终占奖励快照子表；旧公共根没有该子表时视为无快照。</summary>
    private static List<FinalRewardRecord> ReadFinalRewards(ListSafe<ImperiumFinalRewardEntry>? records)
    {
        if (records is null)
            return [];
        return records.ToList().Select(value => new FinalRewardRecord
        {
            SeasonId = value?.SeasonId ?? 0, ActorId = value?.ActorId ?? 0, CampId = value?.CampId ?? 0,
            AllianceCode = value?.AllianceCode ?? 0, CityCount = value?.CityCount ?? 0,
            Rewards = value?.Rewards ?? ""
        }).ToList();
    }

    /// <summary>重建终占奖励快照关联子实体。</summary>
    private static ListSafe<ImperiumFinalRewardEntry> WriteFinalRewards(List<FinalRewardRecord> records) =>
        records.Select(value => new ImperiumFinalRewardEntry
        {
            Id = 0, SeasonId = value.SeasonId, ActorId = value.ActorId, CampId = value.CampId,
            AllianceCode = value.AllianceCode, CityCount = value.CityCount, Rewards = value.Rewards
        }).ToListSafe();

    /// <summary>复制皇城个人归属奖励快照运行态记录。</summary>
    private static List<FinalPersonalRewardRecord> CopyFinalPersonalRewards(List<FinalPersonalRewardRecord> records) =>
        records.Select(value => new FinalPersonalRewardRecord
        {
            SeasonId = value.SeasonId, ActorId = value.ActorId, CampId = value.CampId, Rewards = value.Rewards
        }).ToList();

    /// <summary>读取皇城个人归属奖励快照子表；旧公共根没有该子表时视为无快照。</summary>
    private static List<FinalPersonalRewardRecord> ReadFinalPersonalRewards(ListSafe<ImperiumFinalPersonalRewardEntry>? records)
    {
        if (records is null)
            return [];
        return records.ToList().Select(value => new FinalPersonalRewardRecord
        {
            SeasonId = value?.SeasonId ?? 0, ActorId = value?.ActorId ?? 0, CampId = value?.CampId ?? 0,
            Rewards = value?.Rewards ?? ""
        }).ToList();
    }

    /// <summary>重建皇城个人归属奖励快照关联子实体。</summary>
    private static ListSafe<ImperiumFinalPersonalRewardEntry> WriteFinalPersonalRewards(List<FinalPersonalRewardRecord> records) =>
        records.Select(value => new ImperiumFinalPersonalRewardEntry
        {
            Id = 0, SeasonId = value.SeasonId, ActorId = value.ActorId, CampId = value.CampId, Rewards = value.Rewards
        }).ToListSafe();

    /// <summary>复制天下共主奖励快照运行态记录。</summary>
    private static List<FinalUltimateRewardRecord> CopyFinalUltimateRewards(List<FinalUltimateRewardRecord> records) =>
        records.Select(value => new FinalUltimateRewardRecord
        {
            SeasonId = value.SeasonId, ActorId = value.ActorId, CampId = value.CampId,
            AllianceCode = value.AllianceCode, GoalCities = value.GoalCities, Rewards = value.Rewards
        }).ToList();

    /// <summary>读取天下共主奖励快照子表；旧公共根没有该子表时视为无快照。</summary>
    private static List<FinalUltimateRewardRecord> ReadFinalUltimateRewards(
        ListSafe<ImperiumFinalUltimateRewardEntry>? records)
    {
        if (records is null)
            return [];
        return records.ToList().Select(value => new FinalUltimateRewardRecord
        {
            SeasonId = value?.SeasonId ?? 0, ActorId = value?.ActorId ?? 0, CampId = value?.CampId ?? 0,
            AllianceCode = value?.AllianceCode ?? 0, GoalCities = value?.GoalCities ?? 0,
            Rewards = value?.Rewards ?? ""
        }).ToList();
    }

    /// <summary>重建天下共主奖励快照关联子实体。</summary>
    private static ListSafe<ImperiumFinalUltimateRewardEntry> WriteFinalUltimateRewards(
        List<FinalUltimateRewardRecord> records) =>
        records.Select(value => new ImperiumFinalUltimateRewardEntry
        {
            Id = 0, SeasonId = value.SeasonId, ActorId = value.ActorId, CampId = value.CampId,
            AllianceCode = value.AllianceCode, GoalCities = value.GoalCities, Rewards = value.Rewards
        }).ToListSafe();

    /// <summary>复制赛季排名奖励快照运行态记录。</summary>
    private static List<FinalRankRewardRecord> CopyFinalRankRewards(List<FinalRankRewardRecord> records) =>
        records.Select(value => new FinalRankRewardRecord
        {
            SeasonId = value.SeasonId, ActorId = value.ActorId, CampId = value.CampId, Rank = value.Rank,
            Troops = value.Troops, TierId = value.TierId, Rewards = value.Rewards
        }).ToList();

    /// <summary>读取赛季排名奖励快照子表；旧公共根没有该子表时视为无快照。</summary>
    private static List<FinalRankRewardRecord> ReadFinalRankRewards(ListSafe<ImperiumFinalRankRewardEntry>? records)
    {
        if (records is null)
            return [];
        return records.ToList().Select(value => new FinalRankRewardRecord
        {
            SeasonId = value?.SeasonId ?? 0, ActorId = value?.ActorId ?? 0, CampId = value?.CampId ?? 0,
            Rank = value?.Rank ?? 0, Troops = value?.Troops ?? 0, TierId = value?.TierId ?? 0,
            Rewards = value?.Rewards ?? ""
        }).ToList();
    }

    /// <summary>重建赛季排名奖励快照关联子实体。</summary>
    private static ListSafe<ImperiumFinalRankRewardEntry> WriteFinalRankRewards(List<FinalRankRewardRecord> records) =>
        records.Select(value => new ImperiumFinalRankRewardEntry
        {
            Id = 0, SeasonId = value.SeasonId, ActorId = value.ActorId, CampId = value.CampId, Rank = value.Rank,
            Troops = value.Troops, TierId = value.TierId, Rewards = value.Rewards
        }).ToListSafe();

    /// <summary>复制每日占领奖励业务日锁存运行态记录。</summary>
    private static List<DailyCityRecord> CopyDailyCities(List<DailyCityRecord> records) =>
        records.Select(value => new DailyCityRecord
        {
            SeasonId = value.SeasonId, DayStamp = value.DayStamp, NodeId = value.NodeId,
            OwnerCampId = value.OwnerCampId, DefenderActorId = value.DefenderActorId,
            DefenderName = value.DefenderName
        }).ToList();

    /// <summary>读取每日占领奖励业务日锁存子表；旧公共根没有该子表时视为尚无锁存。</summary>
    private static List<DailyCityRecord> ReadDailyCities(ListSafe<ImperiumDailyCityEntry>? records)
    {
        if (records is null)
            return [];
        return records.ToList().Select(value => new DailyCityRecord
        {
            SeasonId = value?.SeasonId ?? 0, DayStamp = value?.DayStamp ?? 0, NodeId = value?.NodeId ?? 0,
            OwnerCampId = value?.OwnerCampId ?? 0, DefenderActorId = value?.DefenderActorId ?? 0,
            DefenderName = value?.DefenderName ?? ""
        }).ToList();
    }

    /// <summary>重建每日占领奖励业务日锁存关联子实体。</summary>
    private static ListSafe<ImperiumDailyCityEntry> WriteDailyCities(List<DailyCityRecord> records) =>
        records.Select(value => new ImperiumDailyCityEntry
        {
            Id = 0, SeasonId = value.SeasonId, DayStamp = value.DayStamp, NodeId = value.NodeId,
            OwnerCampId = value.OwnerCampId, DefenderActorId = value.DefenderActorId,
            DefenderName = value.DefenderName
        }).ToListSafe();

    /// <summary>复制断路保护运行态记录。</summary>
    private static List<BreakRecord> CopyBreaks(List<BreakRecord> records) =>
        records.Select(value => new BreakRecord
        {
            SeasonId = value.SeasonId, NodeId = value.NodeId, CampId = value.CampId, Role = value.Role,
            StartAt = value.StartAt, DisconnectTime = value.DisconnectTime
        }).ToList();

    /// <summary>读取断路保护子表；旧公共根没有该子表时视为无断路记录。</summary>
    private static List<BreakRecord> ReadBreaks(ListSafe<ImperiumBreakEntry>? records)
    {
        if (records is null)
            return [];
        return records.ToList().Select(value => new BreakRecord
        {
            SeasonId = value?.SeasonId ?? 0, NodeId = value?.NodeId ?? 0, CampId = value?.CampId ?? 0,
            Role = value?.Role ?? 0, StartAt = value?.StartAt ?? 0, DisconnectTime = value?.DisconnectTime ?? 0
        }).ToList();
    }

    /// <summary>重建断路保护关联子实体。</summary>
    private static ListSafe<ImperiumBreakEntry> WriteBreaks(List<BreakRecord> records) =>
        records.Select(value => new ImperiumBreakEntry
        {
            Id = 0, SeasonId = value.SeasonId, NodeId = value.NodeId, CampId = value.CampId, Role = value.Role,
            StartAt = value.StartAt, DisconnectTime = value.DisconnectTime
        }).ToListSafe();

    /// <summary>检查公共身份、操作键、数值范围与唯一约束，拒绝损坏图继续覆盖数据库。</summary>
    private static void Validate(State state)
    {
        if (state.Dispatches is null || state.Pending is null || state.Dispatches.Count > MaxDispatches ||
            state.Dispatches.Concat(state.Pending).Any(value => value is null ||
                string.IsNullOrEmpty(value.OperationKey) || value.OperationKey.Length > 80 ||
                !value.OperationKey.StartsWith(ImperiumTroopsHelper.DispatchOperationPrefix, StringComparison.Ordinal) ||
                value.ActorId <= 0 || value.ActorId > 9007199254740991L ||
                value.SeasonId is <= 0 or > 1000 || value.NodeId <= 0 || value.CampId is < 0 or > 100 ||
                string.IsNullOrEmpty(value.Name) || value.Name.Length > 120 ||
                value.Troops is <= 0 or > 1000000 || value.DispatchTimes is not (1 or 5) ||
                value.MoralePct is < 0 or > 100000 ||
                value.CreatedAt <= 0 || value.EndTime <= value.CreatedAt) ||
            state.Pending.Select(value => value.ActorId).Distinct().Count() != state.Pending.Count ||
            state.Dispatches.Concat(state.Pending).Select(value => value.OperationKey).Distinct().Count() !=
                state.Dispatches.Count + state.Pending.Count)
            throw new InvalidDataException("皇图霸业派兵公共记录损坏。");
        if (state.Defenders is null || state.Defenders.Count > MaxDefenders ||
            state.Defenders.Any(value => value is null || value.SeasonId is <= 0 or > 1000 ||
                value.NodeId <= 0 || value.NodeId > 1000000 || value.ActorId <= 0 ||
                value.ActorId > 9007199254740991L || value.ServerId <= 0 || value.ServerId > 10000 ||
                string.IsNullOrEmpty(value.Name) || value.Name.Length > 120 || value.Job is < 0 or > 100 ||
                value.Sex is < 0 or > 10 || !double.IsFinite(value.Hp) || value.Hp < 0 ||
                value.Hp > 9.0e18 || value.AppointedAt <= 0) ||
            state.Defenders.Select(value => (value.SeasonId, value.NodeId)).Distinct().Count() !=
                state.Defenders.Count ||
            state.Defenders.Select(value => (value.SeasonId, value.ActorId)).Distinct().Count() !=
                state.Defenders.Count)
            throw new InvalidDataException("皇图霸业城池守将公共记录损坏。");
        if (state.Cities is null || state.Cities.Count > MaxCities ||
            state.Cities.Any(value => value is null || value.SeasonId is <= 0 or > 1000 ||
                value.NodeId is <= 0 or > 1000000 || value.OwnerCampId is <= 0 or > 100 ||
                value.OccupyTime <= 0 || value.BelongAddTime < 0 || value.UpdatedAt <= 0) ||
            state.Cities.Select(value => (value.SeasonId, value.NodeId)).Distinct().Count() != state.Cities.Count)
            throw new InvalidDataException("皇图霸业城池归属公共记录损坏。");
        if (state.Attackers is null || state.Attackers.Count > MaxAttackers ||
            state.Attackers.Any(value => value is null || value.SeasonId is <= 0 or > 1000 ||
                value.NodeId is <= 0 or > 1000000 || value.CampId is <= 0 or > 100 ||
                value.ActorId is <= 0 or > 9007199254740991L || string.IsNullOrEmpty(value.Name) ||
                value.Name.Length > 120 || value.AttackValue is <= 0 or > 10000000 || value.UpdatedAt <= 0) ||
            state.Attackers.Select(value => (value.SeasonId, value.NodeId, value.ActorId)).Distinct().Count() !=
                state.Attackers.Count)
            throw new InvalidDataException("皇图霸业攻城值公共记录损坏。");
        if (state.History is null || state.History.Count > MaxConquests ||
            state.History.Any(value => value is null || value.SeasonId is <= 0 or > 1000 ||
                value.NodeId is <= 0 or > 1000000 || value.CampId is <= 0 or > 100 ||
                string.IsNullOrEmpty(value.CampName) || value.CampName.Length > 120 || value.OccupyTime <= 0) ||
            state.History.Select(value => (value.SeasonId, value.NodeId, value.OccupyTime)).Distinct().Count() !=
                state.History.Count)
            throw new InvalidDataException("皇图霸业占领历史公共记录损坏。");
        if (state.Settled is null || state.Settled.Count > MaxSettled ||
            state.Settled.Any(value => value is null || value.SeasonId is <= 0 or > 1000 ||
                string.IsNullOrEmpty(value.OperationKey) || value.OperationKey.Length > 80 ||
                !value.OperationKey.StartsWith(ImperiumTroopsHelper.DispatchOperationPrefix, StringComparison.Ordinal) ||
                value.NodeId is <= 0 or > 1000000 || value.CampId is <= 0 or > 100 ||
                value.ActorId is <= 0 or > 9007199254740991L || value.AttackValue is <= 0 or > 10000000 ||
                value.SettledAt <= 0) ||
            state.Settled.Select(value => value.OperationKey).Distinct().Count() != state.Settled.Count)
            throw new InvalidDataException("皇图霸业派兵结算公共记录损坏。");
        if (state.ZoneLogs is null || state.ZoneLogs.Count > MaxZoneLogs ||
            state.ZoneLogs.Any(value => value is null || value.SeasonId is <= 0 or > 1000 ||
                value.LogType is < 1 or > 3 || value.LogTime <= 0 || value.Seq <= 0 ||
                !ImperiumZoneLogHelper.IsValidLog(value.LogType, value.Params)) ||
            state.ZoneLogs.Select(value => (value.SeasonId, value.Seq)).Distinct().Count() != state.ZoneLogs.Count)
            throw new InvalidDataException("皇图霸业全服日志公共记录损坏。");
        if (state.KingSettles is null || state.KingSettles.Count > MaxKingSettles ||
            state.KingSettles.Any(value => value is null || value.SeasonId is <= 0 or > 1000 ||
                value.NodeId is <= 0 or > 1000000 || value.SettledDay <= 0) ||
            state.KingSettles.Select(value => (value.SeasonId, value.NodeId)).Distinct().Count() !=
                state.KingSettles.Count)
            throw new InvalidDataException("皇图霸业皇城每日结算进度公共记录损坏。");
        if (state.AllianceApplies is null || state.AllianceApplies.Count > MaxAllianceApplies ||
            state.AllianceApplies.Any(value => value is null || value.SeasonId is <= 0 or > 1000 ||
                value.ApplicantCampId is <= 0 or > 16 || value.TargetCampId is <= 0 or > 16 ||
                value.ApplicantCampId == value.TargetCampId || value.CreatedAt <= 0) ||
            state.AllianceApplies.Select(value => (value.SeasonId, value.ApplicantCampId, value.TargetCampId))
                .Distinct().Count() != state.AllianceApplies.Count)
            throw new InvalidDataException("皇图霸业联盟申请公共记录损坏。");
        if (state.Alliances is null || state.Alliances.Count > MaxAlliances ||
            state.Alliances.Any(value => value is null || value.SeasonId is <= 0 or > 1000 ||
                value.OverlordCampId is <= 0 or > 16 || value.VassalCampId is <= 0 or > 16 ||
                value.OverlordCampId == value.VassalCampId ||
                value.AllianceCode != 100 * value.OverlordCampId + value.VassalCampId || value.CreatedAt <= 0) ||
            state.Alliances.Select(value => (value.SeasonId, value.OverlordCampId)).Distinct().Count() !=
                state.Alliances.Count ||
            state.Alliances.Select(value => (value.SeasonId, value.VassalCampId)).Distinct().Count() !=
                state.Alliances.Count)
            throw new InvalidDataException("皇图霸业联盟关系公共记录损坏。");
        if (state.FinalSettles is null || state.FinalSettles.Count > MaxFinalSettles ||
            state.FinalSettles.Any(value => value is null || value.SeasonId is <= 0 or > 1000 ||
                value.SettledAt <= 0 || value.WinnerCities is < 0 or > MaxCities ||
                value.RewardActors is < 0 or > MaxFinalRewards ||
                value.RewardActors > 0 && value.WinnerCities <= 0) ||
            state.FinalSettles.Select(value => value.SeasonId).Distinct().Count() != state.FinalSettles.Count)
            throw new InvalidDataException("皇图霸业终占奖励赛季结算标记公共记录损坏。");
        if (state.FinalRewards is null || state.FinalRewards.Count > MaxFinalRewards ||
            state.FinalRewards.Any(value => value is null || value.SeasonId is <= 0 or > 1000 ||
                value.ActorId is <= 0 or > 9007199254740991L || value.CampId is <= 0 or > 16 ||
                !IsValidFinalAllianceCode(value.AllianceCode) || value.CityCount is <= 0 or > MaxCities ||
                !IsValidFinalRewardsText(value.Rewards)) ||
            state.FinalRewards.Select(value => (value.SeasonId, value.ActorId)).Distinct().Count() !=
                state.FinalRewards.Count)
            throw new InvalidDataException("皇图霸业终占奖励快照公共记录损坏。");
        if (state.FinalPersonalRewards is null || state.FinalPersonalRewards.Count > MaxFinalPersonalRewards ||
            state.FinalPersonalRewards.Any(value => value is null || value.SeasonId is <= 0 or > 1000 ||
                value.ActorId is <= 0 or > 9007199254740991L || value.CampId is <= 0 or > 16 ||
                !IsValidFinalRewardsText(value.Rewards)) ||
            state.FinalPersonalRewards.Select(value => value.SeasonId).Distinct().Count() !=
                state.FinalPersonalRewards.Count)
            throw new InvalidDataException("皇图霸业皇城个人归属奖励快照公共记录损坏。");
        if (state.FinalUltimateRewards is null || state.FinalUltimateRewards.Count > MaxFinalUltimateRewards ||
            state.FinalUltimateRewards.Any(value => value is null || value.SeasonId is <= 0 or > 1000 ||
                value.ActorId is <= 0 or > 9007199254740991L || value.CampId is <= 0 or > 16 ||
                !IsValidFinalAllianceCode(value.AllianceCode) || value.GoalCities is <= 0 or > 1000 ||
                !IsValidFinalRewardsText(value.Rewards)) ||
            state.FinalUltimateRewards.Select(value => value.SeasonId).Distinct().Count() !=
                state.FinalUltimateRewards.Count)
            throw new InvalidDataException("皇图霸业天下共主奖励快照公共记录损坏。");
        if (state.FinalRankRewards is null || state.FinalRankRewards.Count > MaxFinalRankRewards ||
            state.FinalRankRewards.Any(value => value is null || value.SeasonId is <= 0 or > 1000 ||
                value.ActorId is <= 0 or > 9007199254740991L || value.CampId is <= 0 or > 16 ||
                value.Rank is <= 0 or > 999 || value.Troops <= 0 || value.TierId is <= 0 or > 1000 ||
                !IsValidFinalRewardsText(value.Rewards)) ||
            state.FinalRankRewards.Select(value => (value.SeasonId, value.ActorId)).Distinct().Count() !=
                state.FinalRankRewards.Count ||
            state.FinalRankRewards.Select(value => (value.SeasonId, value.Rank)).Distinct().Count() !=
                state.FinalRankRewards.Count)
            throw new InvalidDataException("皇图霸业赛季排名奖励快照公共记录损坏。");
        if (state.Breaks is null || state.Breaks.Count > MaxBreaks ||
            state.Breaks.Any(value => value is null || value.SeasonId is <= 0 or > 1000 ||
                value.NodeId is <= 0 or > 1000000 || value.CampId is <= 0 or > 100 ||
                value.Role is not (0 or 1) || value.StartAt <= 0 ||
                value.DisconnectTime <= value.StartAt || value.DisconnectTime <= 0) ||
            state.Breaks.Select(value => (value.SeasonId, value.NodeId, value.CampId)).Distinct().Count() !=
                state.Breaks.Count)
            throw new InvalidDataException("皇图霸业断路保护公共记录损坏。");
        if (state.DailyCities is null || state.DailyCities.Count > MaxDailyCities ||
            state.DailyCities.Any(value => value is null || value.SeasonId is <= 0 or > 1000 ||
                value.DayStamp is < 20000101 or > 99991231 || value.NodeId is <= 0 or > 1000000 ||
                value.OwnerCampId is < 0 or > 16 || value.DefenderActorId is < 0 or > 9007199254740991L ||
                value.DefenderActorId == 0 && !string.IsNullOrEmpty(value.DefenderName) ||
                value.DefenderActorId > 0 && (string.IsNullOrEmpty(value.DefenderName) ||
                    value.DefenderName.Length > 120)) ||
            state.DailyCities.Select(value => (value.SeasonId, value.DayStamp, value.NodeId)).Distinct().Count() !=
                state.DailyCities.Count)
            throw new InvalidDataException("皇图霸业每日占领奖励锁存公共记录损坏。");
    }

    /// <summary>终占奖励快照联盟码合法性：未结盟为 0，已结盟为 100*宗主+藩国（1..16 互异）。</summary>
    private static bool IsValidFinalAllianceCode(int code)
    {
        if (code == 0)
            return true;
        int overlord = code / 100, vassal = code % 100;
        return overlord is >= 1 and <= 16 && vassal is >= 1 and <= 16 && overlord != vassal;
    }

    /// <summary>终占奖励文本格式校验：'type,id,count' 分号分隔，type=0/1，count 正数，总长受限（不依赖配置）。</summary>
    internal static bool IsValidFinalRewardsText(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 4000)
            return false;
        string[] items = text.Split(';');
        if (items.Length > 200)
            return false;
        foreach (string item in items)
        {
            string[] parts = item.Split(',');
            if (parts.Length != 3 || !int.TryParse(parts[0], out int type) || type is not (0 or 1) ||
                !int.TryParse(parts[1], out int id) || id < 0 || type == 1 && id == 0 ||
                !long.TryParse(parts[2], out long count) || count <= 0 || count > int.MaxValue)
                return false;
        }
        return true;
    }

    /// <summary>公共实体的运行态投影，仅保存真实派兵、守将、占领与攻城值事实。</summary>
    internal sealed class State
    {
        /// <summary>已与角色行确认的派兵记录。</summary>
        public List<DispatchRecord> Dispatches = [];
        /// <summary>角色行保存前已持久化的待确认派兵预留。</summary>
        public List<DispatchRecord> Pending = [];
        /// <summary>147/8/9 已确认的城池守将任命（含到达攻占后自动任命的守将）。</summary>
        public List<DefenderRecord> Defenders = [];
        /// <summary>当前赛季已发生归属变化的城池（覆盖配置 initialCampId）。</summary>
        public List<CityRecord> Cities = [];
        /// <summary>当前赛季各玩家在各城池的累计攻城值。</summary>
        public List<AttackerRecord> Attackers = [];
        /// <summary>当前赛季城池占领历史。</summary>
        public List<ConquestRecord> History = [];
        /// <summary>已结算到达的派兵操作键。</summary>
        public List<SettledRecord> Settled = [];
        /// <summary>当前赛季全服日志（147/16 数据源：占城/罢免/任命）。</summary>
        public List<ZoneLogRecord> ZoneLogs = [];
        /// <summary>当前赛季皇城每日 24 点结算进度（每皇城一条最近已结算日界）。</summary>
        public List<KingSettleRecord> KingSettles = [];
        /// <summary>当前赛季 147/3 联盟投靠申请（待处理）。</summary>
        public List<AllianceApplyRecord> AllianceApplies = [];
        /// <summary>当前赛季 147/4 已成立联盟关系（宗主/藩国一对一）。</summary>
        public List<AllianceRecord> Alliances = [];
        /// <summary>终占奖励赛季结算标记（每赛季一条，不随新赛季清理）。</summary>
        public List<FinalSettleRecord> FinalSettles = [];
        /// <summary>终占奖励快照（每赛季每参与角色一条，按角色保留供离线补发）。</summary>
        public List<FinalRewardRecord> FinalRewards = [];
        /// <summary>皇城个人归属奖励快照（每赛季一条：轩辕皇城最终归属阵营中赛季派兵最高者）。</summary>
        public List<FinalPersonalRewardRecord> FinalPersonalRewards = [];
        /// <summary>天下共主奖励快照（每赛季一条：同一联盟同时占领四大主城与轩辕皇城时的联盟国王）。</summary>
        public List<FinalUltimateRewardRecord> FinalUltimateRewards = [];
        /// <summary>赛季排名奖励快照（每赛季每获奖角色一条：个人赛季派兵排名落档且总派遣兵力严格大于档位 traget）。</summary>
        public List<FinalRankRewardRecord> FinalRankRewards = [];
        /// <summary>每日占领奖励业务日锁存（每赛季每业务日每座配置每日奖励的城池一条：当日 OwnerCampId 与玩家守将快照）。</summary>
        public List<DailyCityRecord> DailyCities = [];
        /// <summary>当前赛季断路保护记录（每赛季每城每阵营一条，赛季切换清理）。</summary>
        public List<BreakRecord> Breaks = [];
    }

    /// <summary>每日占领奖励业务日锁存运行态记录。</summary>
    internal sealed class DailyCityRecord
    {
        public int SeasonId;
        public int DayStamp;
        public int NodeId;
        public int OwnerCampId;
        public long DefenderActorId;
        public string DefenderName = "";
    }

    /// <summary>断路保护运行态记录。</summary>
    internal sealed class BreakRecord
    {
        public int SeasonId;
        public int NodeId;
        public int CampId;
        public int Role;
        public int StartAt;
        public int DisconnectTime;
    }

    /// <summary>终占奖励赛季结算标记运行态记录。</summary>
    internal sealed class FinalSettleRecord
    {
        public int SeasonId;
        public int SettledAt;
        public int WinnerCities;
        public int RewardActors;
    }

    /// <summary>终占奖励快照运行态记录。</summary>
    internal sealed class FinalRewardRecord
    {
        public int SeasonId;
        public long ActorId;
        public int CampId;
        public int AllianceCode;
        public int CityCount;
        public string Rewards = "";
    }

    /// <summary>皇城个人归属奖励快照运行态记录。</summary>
    internal sealed class FinalPersonalRewardRecord
    {
        public int SeasonId;
        public long ActorId;
        public int CampId;
        public string Rewards = "";
    }

    /// <summary>天下共主奖励快照运行态记录。</summary>
    internal sealed class FinalUltimateRewardRecord
    {
        public int SeasonId;
        public long ActorId;
        public int CampId;
        public int AllianceCode;
        public int GoalCities;
        public string Rewards = "";
    }

    /// <summary>赛季排名奖励快照运行态记录。</summary>
    internal sealed class FinalRankRewardRecord
    {
        public int SeasonId;
        public long ActorId;
        public int CampId;
        public int Rank;
        public int Troops;
        public int TierId;
        public string Rewards = "";
    }

    /// <summary>一座已经发生归属变化的城池记录。</summary>
    internal sealed class CityRecord
    {
        public int SeasonId;
        public int NodeId;
        public int OwnerCampId;
        public int OccupyTime;
        public int BelongAddTime;
        public int UpdatedAt;
    }

    /// <summary>一名玩家在一座城池的累计攻城值记录。</summary>
    internal sealed class AttackerRecord
    {
        public int SeasonId;
        public int NodeId;
        public int CampId;
        public long ActorId;
        public string Name = "";
        public int AttackValue;
        public int UpdatedAt;
    }

    /// <summary>一条城池占领历史记录。</summary>
    internal sealed class ConquestRecord
    {
        public int SeasonId;
        public int NodeId;
        public int CampId;
        public string CampName = "";
        public int OccupyTime;
    }

    /// <summary>一条已结算派兵记录。</summary>
    internal sealed class SettledRecord
    {
        public int SeasonId;
        public string OperationKey = "";
        public int NodeId;
        public int CampId;
        public long ActorId;
        public int AttackValue;
        public int SettledAt;
    }

    /// <summary>单条城池守将任命记录；与客户端 imperiumCityProto 的守将字段一一对应。</summary>
    internal sealed class DefenderRecord
    {
        public int SeasonId;
        public int NodeId;
        public long ActorId;
        public int ServerId;
        public string Name = "";
        public int Job;
        public int Sex;
        public double Hp;
        public int AppointedAt;
    }

    /// <summary>单条全服日志记录；Params 以 '\u001F' 分隔，下发时拆分回 repeated string。</summary>
    internal sealed class ZoneLogRecord
    {
        public int SeasonId;
        public int LogType;
        public int LogTime;
        public int Seq;
        public string Params = "";
    }

    /// <summary>皇城每日 24 点结算进度：某赛季某皇城最近已结算的 UTC+8 日界。</summary>
    internal sealed class KingSettleRecord
    {
        public int SeasonId;
        public int NodeId;
        public int SettledDay;
    }

    /// <summary>一条待处理的联盟投靠申请（申请方阵营 → 目标宗主国阵营）。</summary>
    internal sealed class AllianceApplyRecord
    {
        public int SeasonId;
        public int ApplicantCampId;
        public int TargetCampId;
        public int CreatedAt;
    }

    /// <summary>一条当前赛季已成立的联盟关系（宗主国/藩国一对一，AllianceCode=100*Overlord+Vassal）。</summary>
    internal sealed class AllianceRecord
    {
        public int SeasonId;
        public int OverlordCampId;
        public int VassalCampId;
        public int AllianceCode;
        public int CreatedAt;
    }

    /// <summary>单条派兵记录；与客户端 imperiumDispatchInfoProto 的字段来源一一对应。</summary>
    internal sealed class DispatchRecord
    {
        public string OperationKey = "";
        public long ActorId;
        public int SeasonId;
        public int NodeId;
        public int CampId;
        public string Name = "";
        public int Troops;
        public int DispatchTimes;
        public int MoralePct;
        public int CreatedAt;
        public int EndTime;
    }
}
