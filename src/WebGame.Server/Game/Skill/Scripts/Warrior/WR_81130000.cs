namespace WebGame.Server;

/// <summary>七星杀伐：固定七次暗杀，使用配置中的七个独立伤害编号。</summary>
internal sealed class WR_81130000 : CompositeSkillScript
{
    /// <summary>未给出独立时间轴，采用用户指定的一百毫秒间隔。</summary>
    protected override int IntervalMilliseconds => 100;
}
