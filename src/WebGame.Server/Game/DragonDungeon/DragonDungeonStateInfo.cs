namespace WebGame.Server;

/// <summary>火龙关联副本的次数、首通和当前挑战事实，与奖励同次保存。</summary>
public sealed class DragonDungeonStateInfo
{
    /// <summary>UTC+8业务日；切日只重置每日消耗，不清除永久首通。</summary>
    public int Day;
    /// <summary>当日已领取法象BOSS奖励次数，普通个人与公共BOSS共享。</summary>
    public int DharmaUsed;
    /// <summary>历史已经成功结算的法象奖励轮数；双倍奖励记录两轮，跨日不清除。</summary>
    public long DharmaRewardRounds;
    /// <summary>三类法象附赠特权已完成首次历史补发的准确特权ID，防止重复激活重发。</summary>
    public HashSet<int> DharmaRetroactiveGranted = [];
    /// <summary>当日已消耗的龙魂殿挑战次数，不含每层一次的免费入场。</summary>
    public int SoulUsed;
    /// <summary>已消耗每层首次免费入场的层号；退出、失败及重登均不恢复。</summary>
    public HashSet<int> SoulFreeAttemptsUsed = [];
    /// <summary>龙魂殿已经成功通关的层号。</summary>
    public HashSet<int> SoulCleared = [];
    /// <summary>在配置通关时限内完成的层号；实际扫荡还要复验当前特权。</summary>
    public HashSet<int> SoulSweepUnlocked = [];
    /// <summary>当前个人挑战，离线不恢复实体或重新赠送门票。</summary>
    public DragonDungeonAttemptInfo? Active;

    /// <summary>复制副本事实，不与候选共享可变集合。</summary>
    /// <returns>独立的副本状态。</returns>
    public DragonDungeonStateInfo Clone() => new()
    {
        Day = Day, DharmaUsed = DharmaUsed, SoulUsed = SoulUsed,
        DharmaRewardRounds = DharmaRewardRounds, DharmaRetroactiveGranted = [.. DharmaRetroactiveGranted],
        SoulFreeAttemptsUsed = [.. SoulFreeAttemptsUsed],
        SoulCleared = [.. SoulCleared], SoulSweepUnlocked = [.. SoulSweepUnlocked],
        Active = Active?.Clone()
    };

    /// <summary>校验每日次数和永久资格的持久事实，不将损坏状态回退为空副本。</summary>
    /// <exception cref="InvalidDataException">次数、层号或扫荡与首通关系无效。</exception>
    public void Validate()
    {
        if (Day < 0 || DharmaUsed < 0 || SoulUsed < 0 ||
            DharmaRewardRounds < 0 || DharmaRewardRounds > BagHelper.MaximumExactInteger ||
            DharmaRetroactiveGranted is null ||
            DharmaRetroactiveGranted.Any(id => id is not (287 or 288 or 289)) ||
            Day == 0 && (DharmaUsed != 0 || SoulUsed != 0) ||
            SoulFreeAttemptsUsed is null || SoulFreeAttemptsUsed.Any(layer => layer is < 1 or > 6) ||
            SoulCleared is null || SoulSweepUnlocked is null ||
            SoulCleared.Any(layer => layer is < 1 or > 6) ||
            !SoulSweepUnlocked.IsSubsetOf(SoulCleared))
            throw new InvalidDataException("火龙副本次数或通关资格存档无效。");
        Active?.Validate();
    }
}

/// <summary>一次个人挑战的持久事实；技能、怪物和时钟仍归在线运行实例持有。</summary>
public sealed class DragonDungeonAttemptInfo
{
    /// <summary>服务端生成的唯一挑战号，防止同层重复进入沿用旧击杀事实。</summary>
    public string Id = "";
    /// <summary>10普通个人法象、11高级个人法象、73天道龙魂殿。</summary>
    public int Kind;
    /// <summary>个人法象档位或龙魂殿层号。</summary>
    public int Index;
    /// <summary>本次实际副本模板编号，客户端继续使用原编号。</summary>
    public int InstanceId;
    /// <summary>本次场景模板编号。</summary>
    public int SceneId;
    /// <summary>进入前副本，退出仍须经过可信地图校验。</summary>
    public int ReturnInstanceId;
    /// <summary>进入前场景。</summary>
    public int ReturnSceneId;
    /// <summary>挑战开始的Unix毫秒；计算通关耗时与持久截止。</summary>
    public long StartedAt;
    /// <summary>挑战强制结束的Unix毫秒，龙魂殿采用用户指定20分钟。</summary>
    public long ExpiresAt;
    /// <summary>本次是否执行两轮奖励；门票及奖励次数始终只扣一次。</summary>
    public int RewardRounds = 1;
    /// <summary>已完成死亡结算的准确刷新点键，不依赖易变化的实体句柄。</summary>
    public HashSet<string> Killed = [];
    /// <summary>已提交的本次奖励，用于结果通知，不参与再次发奖。</summary>
    public List<RewardInfo> Rewards = [];
    /// <summary>挑战已完成，等待角色时钟发送结果并退出。</summary>
    public bool Completed;

    /// <summary>建立独立挑战快照，奖励记录是不可变资源项。</summary>
    /// <returns>不共享击杀集合或奖励列表的副本。</returns>
    public DragonDungeonAttemptInfo Clone() => new()
    {
        Id = Id, Kind = Kind, Index = Index, InstanceId = InstanceId, SceneId = SceneId,
        ReturnInstanceId = ReturnInstanceId, ReturnSceneId = ReturnSceneId,
        StartedAt = StartedAt, ExpiresAt = ExpiresAt, RewardRounds = RewardRounds,
        Killed = [.. Killed], Rewards = [.. Rewards], Completed = Completed
    };

    /// <summary>校验独立挑战的身份、期限、击杀及已发奖励，读档不重建或补发实体。</summary>
    /// <exception cref="InvalidDataException">挑战事实不符合已实现的准确副本目录。</exception>
    public void Validate()
    {
        // 法象10/11与龙魂殿73的场景由档位推算；神龙幻境门票18、多BOSS19、盘古个人BOSS20、
        // 修罗神12等PersonalFbConfig档位直接以fbId作为InstanceId/SceneId，不能用403900+档位推算，
        // 否则1/102入场保存时这里抛错并回滚，玩家仍停留在进入前的当前地图。
        // 修罗神（type 12，fbId 304001~304006）按1只BOSS结算：旧白名单漏了12，
        // 打完一次后整份存档校验失败，之后每次拾取/移动提交都回滚，表现为“打完修罗神后越点越卡”。
        bool ticket = Kind is not (10 or 11 or 73);
        int expectedScene = Kind == 73 ? 31710 + Index : 403900 + Index + (Index >= 15 ? 1 : 0);
        int maximumKills = Kind == 73 ? 10 : 1;
        // 修罗神的修罗炼场是多怪场景（刷新点序号可到十几），通关只按“至少击杀1只”判定，
        // 击杀键序号上限与完成条件都必须放宽，否则第一只打死就写进一个 index>1 的键，
        // 存档校验随即失败，之后每次提交都回滚。
        int killKeyLimit = Kind == 12 ? 99 : maximumKills;
        bool completedOk = Kind == 12 ? Completed == (Killed.Count >= 1) : Completed == (Killed.Count == maximumKills);
        if (!Guid.TryParseExact(Id, "N", out _) ||
            Kind is not (10 or 11 or 12 or 18 or 19 or 20 or 73) ||
            Index < 1 || Index > (Kind == 73 ? 6 : 23) ||
            // 门票档以自身fbId为准，只核对个人场景归属与实例一致；法象/龙魂仍按档位推算。
            ticket
                ? InstanceId != SceneId || !DragonDungeonHelper.IsPrivateMap(InstanceId, SceneId)
                : InstanceId != expectedScene || SceneId != expectedScene ||
            ReturnInstanceId <= 0 || ReturnSceneId <= 0 || StartedAt <= 0 ||
            ExpiresAt <= StartedAt || ExpiresAt - StartedAt != 20 * 60 * 1000L ||
            RewardRounds is not (1 or 2) || Killed is null || Rewards is null ||
            Killed.Count > killKeyLimit || !completedOk ||
            Killed.Any(key => string.IsNullOrWhiteSpace(key) ||
                !key.StartsWith($"dragon:{InstanceId}:", StringComparison.Ordinal) ||
                !int.TryParse(key.AsSpan(key.LastIndexOf(':') + 1), out int index) ||
                index < 1 || index > killKeyLimit) ||
            Rewards.Any(reward => reward is null || reward.Type is not (0 or 1) ||
                reward.Id <= 0 || reward.Count <= 0 || reward.Count > BagHelper.MaximumExactInteger))
            throw new InvalidDataException("火龙个人挑战存档无效。");
    }
}
