namespace WebGame.Server;

/// <summary>通用真实位移动作；移动施法者或受击者由TeleportType和执行层权威规则决定。</summary>
internal class TeleportSkillScript : ConfiguredSkillScript
{
    /// <summary>先执行已验证位移，再交由原子路径处理本技能伤害与效果。</summary>
    /// <param name="context">本次权威目标与中心格。</param><returns>位移和原子结算动作。</returns>
    public override IReadOnlyList<SkillAction> Start(SkillContext context)
    {
        if (Started || Stopped)
            return [];
        Started = true;
        int teleport = Int(context.Config.Table("SkillsConfig").GetProperty(context.SkillId.ToString()), "teleport");
        return [new SkillAction { Kind = SkillActionKind.Teleport, SkillId = context.SkillId,
            TargetHandle = context.TargetHandle, X = context.TargetX, Y = context.TargetY,
            TeleportType = teleport }, Resolve(context)];
    }
}
