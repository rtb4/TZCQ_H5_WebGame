namespace WebGame.Server;

/// <summary>一次施法的独立生命周期；只产生动作，不操作网络、数据库或在线实体。</summary>
internal interface ISkillScript
{
    /// <summary>是否已无后续定时动作；宿主仍可将本次施法保留到冷却结束以接收击杀事件。</summary>
    bool IsFinished { get; }
    /// <summary>开始施法，调用方须先验证归属、消耗及冷却。</summary>
    /// <param name="context">本次角色快照和权威目标。</param>
    /// <returns>按顺序执行且只执行一次的动作。</returns>
    IReadOnlyList<SkillAction> Start(SkillContext context);
    /// <summary>处理实例时钟；截止时间采用毫秒，不能将333毫秒约成整秒。</summary>
    /// <param name="context">当前时刻及重新验证后的快照。</param>
    /// <returns>本次到期动作。</returns>
    IReadOnlyList<SkillAction> Tick(SkillContext context);
    /// <summary>接收本次施法产生的命中或击杀事件。</summary>
    /// <param name="context">当前施法上下文。</param><param name="skillEvent">已结算事件。</param>
    /// <returns>后续动作；不再次扣除施法消耗。</returns>
    IReadOnlyList<SkillAction> OnEvent(SkillContext context, SkillEvent skillEvent);
    /// <summary>角色离场、死亡或停止时取消剩余动作。</summary>
    /// <param name="context">清理时上下文。</param><returns>必要清理动作。</returns>
    IReadOnlyList<SkillAction> Stop(SkillContext context);
}

/// <summary>一次调用的只读输入；Source须由宿主提供独立快照。</summary>
/// <param name="Config">固定客户端配置。</param><param name="Source">施法角色快照。</param>
/// <param name="SkillId">真实技能编号。</param><param name="SourceHandle">权威施法实体句柄。</param>
/// <param name="TargetHandle">已验证目标句柄；地面技能允许零。</param>
/// <param name="TargetX">目标格子横坐标。</param><param name="TargetY">目标格子纵坐标。</param>
/// <param name="Now">TickCount64毫秒。</param><param name="LearnedSkillIds">当前有效技能来源，包含被动。</param>
internal sealed record SkillContext(GameConfig Config, RoleInfo Source, int SkillId, long SourceHandle,
    long TargetHandle, int TargetX, int TargetY, long Now, IReadOnlySet<int> LearnedSkillIds)
{
    /// <summary>权威目标的有效效果编号与层数快照；组合条件只读此快照，不能读取其他实体可变状态。</summary>
    public IReadOnlyDictionary<int, int> TargetEffects { get; init; } = new Dictionary<int, int>();
    /// <summary>本次权威事件提供的飞剑数量；零代表尚未有对应养成事实。</summary>
    public int FlyingSwordCount { get; init; }
    /// <summary>当前连续移动毫秒，由实例移动事件维护，不能用在线时长替代。</summary>
    public int MovementMilliseconds { get; init; }
    /// <summary>主人当前有效召唤数量，用于血祭前验证。</summary>
    public int OwnedSummonCount { get; init; }
    /// <summary>领域和地物以权威圆心选目标，不能随主目标或主人移动而改变作用区域。</summary>
    public bool FixedAreaCenter { get; init; }
    /// <summary>当前为原始施法追加的独立轮次；禁止再次派生连击。</summary>
    public bool IsRepeat { get; init; }
}

/// <summary>技能脚本可消费的业务事件。</summary>
internal enum SkillEventKind
{
    Hit, Kill, Damaged, Death, Revived, StateCheck, BeforeDeath, CriticalHit, ComboHit, ChargeGained,
    DoubleCritical, TimeRewind
}

/// <summary>已经过权威结算的单次事件，宿主负责按本次施法和目标去重。</summary>
/// <param name="Kind">事件种类。</param><param name="SkillId">实际造成事件的技能编号。</param>
/// <param name="TargetHandle">受影响目标。</param><param name="Killed">目标是否本次由存活变为死亡。</param>
internal sealed record SkillEvent(SkillEventKind Kind, int SkillId, long TargetHandle, bool Killed = false)
{
    /// <summary>目标确认为当前场景怪物，角色目标不能触发亡者复苏。</summary>
    public bool TargetIsMonster { get; init; }
    /// <summary>目标确认为玩家主角色；限定PK机制不作用于怪物或宝宝。</summary>
    public bool TargetIsPlayer { get; init; }
    /// <summary>来自MonstersConfig的BOSS分类；普通亡者复苏不召唤BOSS。</summary>
    public bool TargetIsBoss { get; init; }
}

/// <summary>脚本请求执行层完成的权威操作。</summary>
internal enum SkillActionKind
{
    ResolveSkill, CastSkill, ApplyEffect, Teleport, Summon, ResetCooldown, Heal, SacrificeSummon,
    AttractMonsters, SoulDrain
}

/// <summary>明确动作参数；ResolveSkill只走该编号的原子伤害/效果路径，不再次进入脚本。</summary>
internal sealed record SkillAction
{
    public SkillActionKind Kind { get; init; }
    public int SkillId { get; init; }
    public long TargetHandle { get; init; }
    public int X { get; init; }
    public int Y { get; init; }
    public int EffectId { get; init; }
    public int SummonTemplateId { get; init; }
    /// <summary>召唤效果的真实来源组；零时使用技能编号，避免同技能的不同召唤效果互相覆盖。</summary>
    public int SummonSourceGroup { get; init; }
    public int Count { get; init; } = 1;
    public int MaximumOwnedCount { get; init; }
    public int DurationMilliseconds { get; init; }
    public double AttributeRate { get; init; } = 1;
    public double CuttingRate { get; init; } = 1;
    public bool IsClone { get; init; }
    public bool InheritSkills { get; init; }
    public bool IgnoreDefense { get; init; }
    public double DamageRate { get; init; } = 1;
    public int TeleportType { get; init; }
    public double RecoveryRate { get; init; }
    /// <summary>来自明确攻击系数或固定值的恢复量，与生命上限恢复相加，不授予濒死保护。</summary>
    public decimal RecoveryAmount { get; init; }
    public int RecoveryMinimum { get; init; }
}
