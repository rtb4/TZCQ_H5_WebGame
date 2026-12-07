namespace WebGame.Server;

/// <summary>准确会话独占的一次根施法；脚本引用不进入角色快照或持久化对象。</summary>
internal sealed class SkillCastRuntime
{
    /// <summary>根施法快照，周期数值固定使用该次施法的面板。</summary>
    public required SkillContext Context;
    /// <summary>包含延时子技能的独立生命周期，账号门保护增删及回调。</summary>
    public List<(ISkillScript Script, SkillContext Context)> Scripts = [];
    /// <summary>本根事件的递归与去重边界。</summary>
    public required SkillExecution Chain;
    /// <summary>动作结束后保留事件监听的截止毫秒。</summary>
    public long RetainUntil;
    /// <summary>重复停止不会重复清理或执行动作。</summary>
    public bool Stopped;
    /// <summary>本次濒死事件已成功执行保命动作，只豁免本次致死伤害。</summary>
    public bool PreventedDeath;
    /// <summary>本次主动根施法已结算切割的目标，多段飘字不得重复附加同一来源切割。</summary>
    public HashSet<long> CuttingTargets = [];
    /// <summary>同一根技能当前生命斩杀已经消费的目标，组合子段及额外施放不能重复附加。</summary>
    public HashSet<long> ExecutionTargets = [];
    /// <summary>法象攻击及受击按根事件、真实角色分别只尝试一次概率。</summary>
    public HashSet<long> DharmicAttempts = [];
    /// <summary>尚未开始脚本的吟唱截止毫秒，零表示已经完成或未吟唱。</summary>
    public long ChantEndsAt;
    /// <summary>吟唱起始格，移动后取消本次尚未出手的脚本。</summary>
    public (int X, int Y) ChantPosition;
    /// <summary>同根主动技能最多额外连击一次，额外攻击不能递归产生自身。</summary>
    public bool ComboStarted;
}
