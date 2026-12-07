namespace WebGame.Server;

/// <summary>本轮飞剑奇遇及其独立成长事实，随角色经济候选提交。</summary>
public sealed class FlyingSwordAdventureStateInfo
{
    /// <summary>准确解锁槽位；领取抽取机会与条件进度分别保存。</summary>
    public Dictionary<int, FlyingSwordAdventureSlotInfo> Slots = [];
    /// <summary>距上次保底的付费刷新次数，初次免费抽不计入。</summary>
    public int PaidRefreshCount;
    /// <summary>下次修炼的时间基准；零表示尚未建立游标。</summary>
    public long LastTrainingAtUnixSeconds;
    /// <summary>修炼按秒累积的六十分之一经验余量，变更奇遇不追溯新倍率。</summary>
    public int TrainingExperienceRemainder;
    /// <summary>选择等级奖励奇遇时的已达百级档，防止追溯历史奖励。</summary>
    public int LevelRewardBaseline;
    /// <summary>本轮奇遇所属的现代成长任务，不与衣柜模板索引混用。</summary>
    public Dictionary<int, AppearanceGrowthInfo> Growth = [];

    /// <summary>深复制所有候选、锁定及成长记录。</summary>
    /// <returns>完全独立的奇遇状态。</returns>
    public FlyingSwordAdventureStateInfo Clone() => new()
    {
        Slots = Slots.ToDictionary(pair => pair.Key, pair => pair.Value.Clone()),
        PaidRefreshCount = PaidRefreshCount, LastTrainingAtUnixSeconds = LastTrainingAtUnixSeconds,
        TrainingExperienceRemainder = TrainingExperienceRemainder,
        LevelRewardBaseline = LevelRewardBaseline,
        Growth = Growth.ToDictionary(pair => pair.Key, pair => pair.Value.Clone())
    };

    /// <summary>拒绝非法候选和共享引用无法表达的冲突事实，不迁移旧存档。</summary>
    public void Validate()
    {
        if (Slots is null || Growth is null || PaidRefreshCount is < 0 or > 10 ||
            LastTrainingAtUnixSeconds < 0 || TrainingExperienceRemainder is < 0 or >= 60 ||
            LevelRewardBaseline < 0 ||
            Slots.Any(pair => pair.Key is < 1 or > 24 || pair.Value is null ||
                pair.Key != pair.Value.Id) ||
            Growth.Any(pair => pair.Key is < 24 or > 82 || pair.Value is null ||
                pair.Value.Index != int.MaxValue || pair.Value.Level < 0 || pair.Value.Progress < 0 ||
                pair.Value.TotalFinish < pair.Value.Level || pair.Value.RewardTimes < 0 ||
                pair.Value.TodayFinish < 0 || pair.Value.Day < 0))
            throw new InvalidDataException("飞剑奇遇存档结构无效。");
        foreach (var slot in Slots.Values) slot.Validate();
        int[] selected = Slots.Values.Where(slot => slot.LibId > 0).Select(slot => slot.LibId).ToArray();
        if (selected.Distinct().Count() != selected.Length)
            throw new InvalidDataException("同一个飞剑奇遇不能重复选定。");
    }
}

/// <summary>一项奇遇解锁条件及其已保存的三选一结果。</summary>
public sealed class FlyingSwordAdventureSlotInfo
{
    /// <summary>HDWPRandBaseConfig准确编号。</summary>
    public int Id;
    /// <summary>已领取该槽位的抽取资格，重置后保留。</summary>
    public bool Unlocked;
    /// <summary>已选定奇遇；零表示尚未选择。</summary>
    public int LibId;
    /// <summary>本轮槽位已经抽取次数，第一抽免费。</summary>
    public int DrawCount;
    /// <summary>条件对应的累计或绝对进度，按配置顺序保存。</summary>
    public List<double> TaskProgress = [];
    /// <summary>按客户端三选一位置保存的真实候选及锁定位。</summary>
    public List<FlyingSwordAdventureCandidateInfo> Candidates = [];

    /// <summary>复制槽位全部可变成员。</summary>
    /// <returns>独立槽位。</returns>
    public FlyingSwordAdventureSlotInfo Clone() => new()
    {
        Id = Id, Unlocked = Unlocked, LibId = LibId, DrawCount = DrawCount,
        TaskProgress = [.. TaskProgress], Candidates = Candidates.Select(value => value.Clone()).ToList()
    };

    /// <summary>验证选择、抽取次数和锁定数量。</summary>
    public void Validate()
    {
        if (Id is < 1 or > 24 || LibId is < 0 or > 75 || DrawCount < 0 ||
            TaskProgress is null || TaskProgress.Any(value => !double.IsFinite(value) || value < 0) ||
            Candidates is null || Candidates.Count is not (0 or 3) ||
            Candidates.Any(value => value is null || value.LibId is < 1 or > 75) ||
            Candidates.Select(value => value.LibId).Distinct().Count() != Candidates.Count ||
            Candidates.Count(value => value.Locked) > 2 ||
            !Unlocked && (DrawCount > 0 || LibId > 0 || Candidates.Count > 0) ||
            LibId > 0 && Candidates.Count > 0)
            throw new InvalidDataException("飞剑奇遇槽位或锁定事实无效。");
    }
}

/// <summary>已随机确定的候选结果，查询和重登只能恢复它。</summary>
public sealed class FlyingSwordAdventureCandidateInfo
{
    /// <summary>HDWPRandLibConfig准确编号。</summary>
    public int LibId;
    /// <summary>本候选在后续刷新中保留。</summary>
    public bool Locked;

    /// <summary>复制候选，不与已发布状态共享对象。</summary>
    /// <returns>独立候选。</returns>
    public FlyingSwordAdventureCandidateInfo Clone() => (FlyingSwordAdventureCandidateInfo)MemberwiseClone();
}
