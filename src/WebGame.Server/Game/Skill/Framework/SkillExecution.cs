namespace WebGame.Server;

/// <summary>单次根施法的递归与事件边界；不能跨施法共享可变集合。</summary>
internal sealed class SkillExecution
{
    private readonly HashSet<int> visitedSkills = [];
    private readonly HashSet<(SkillEventKind Kind, int SkillId, long Target)> events = [];
    private readonly HashSet<(long Source, int SkillId)> passiveAttempts = [];
    /// <summary>当前施法根编号，用于子技能击杀归属。</summary>
    public int RootSkillId { get; }

    /// <summary>创建独立递归边界。</summary><param name="rootSkillId">已验证的根技能。</param>
    public SkillExecution(int rootSkillId) => RootSkillId = rootSkillId;

    /// <summary>创建额外施法的独立技能访问表，同时沿用原始施法的事件去重。</summary>
    /// <param name="rootSkillId">原始根技能。</param><param name="sharedEvents">整次施法共用的事件集合。</param>
    /// <param name="sharedPassiveAttempts">整次施法共用的实体被动概率尝试集合。</param>
    private SkillExecution(int rootSkillId, HashSet<(SkillEventKind Kind, int SkillId, long Target)> sharedEvents,
        HashSet<(long Source, int SkillId)> sharedPassiveAttempts)
    {
        RootSkillId = rootSkillId;
        events = sharedEvents;
        passiveAttempts = sharedPassiveAttempts;
    }

    /// <summary>创建额外轮次，原轮次的复合节点访问记录不受影响。</summary>
    /// <returns>独立访问表、共用根事件去重表的执行边界。</returns>
    public SkillExecution CreateRepeat() => new(RootSkillId, events, passiveAttempts);

    /// <summary>满足事件条件后登记一次被动尝试；概率失败也不能由其他候选入口再次掷点。</summary>
    /// <param name="sourceHandle">真实被动所属实体，同主人的不同召唤保持隔离。</param>
    /// <param name="skillId">本次符合事件条件的被动编号。</param>
    /// <returns>本根首次尝试时为真；额外连击共享该记录。</returns>
    public bool TryAttemptPassive(long sourceHandle, int skillId) => passiveAttempts.Add((sourceHandle, skillId));

    /// <summary>验证子技能依赖无循环且深度受限；同一编号在当前施放轮次仅执行一次。</summary>
    /// <param name="skillId">待执行编号。</param><param name="depth">从零开始的递归深度。</param>
    /// <returns>允许执行时为true。</returns>
    public bool TryEnter(int skillId, int depth) => depth is >= 0 and < 8 && visitedSkills.Add(skillId);

    /// <summary>阻止同一目标重复提交同一结算事件。</summary>
    /// <param name="skillEvent">已提交的权威事件。</param><returns>首次提交时为true。</returns>
    public bool TryAccept(SkillEvent skillEvent) =>
        events.Add((skillEvent.Kind, skillEvent.SkillId, skillEvent.TargetHandle));
}
