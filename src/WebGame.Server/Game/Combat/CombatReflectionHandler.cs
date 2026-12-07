namespace WebGame.Server;

/// <summary>将怪物护盾反伤送回实际攻击实体，沿用已持账号门和场景门。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>按真实生命和护盾损失反射一次，不产生反伤递归或受击被动。</summary>
    /// <param name="owner">原攻击者准确连接。</param><param name="source">原攻击快照。</param>
    /// <param name="monster">持有反伤效果的怪物。</param><param name="sourceHandle">原攻击实体，零为主角色。</param>
    /// <param name="skill">实际伤害技能。</param><param name="amount">已经计算的非负反伤。</param>
    /// <param name="now">当前毫秒。</param><param name="peers">已锁定参与者；为空时只允许当前准确主人。</param>
    /// <param name="depth">当前递归深度。</param><returns>反伤结算与通知完成的任务。</returns>
    private async Task ReflectMonsterSkillDamageAsync(ClientSession owner, RoleInfo source,
        MonsterInfo monster, long sourceHandle, int skill, decimal amount, long now,
        ClientSession[]? peers, int depth)
    {
        if (amount <= 0 || depth >= 7)
            return;
        peers ??= IsCombatOwner(owner) && owner.ActorId == source.ActorId ? [owner] : [];
        long attackerHandle = sourceHandle == 0 ? EntityHandle(source) : sourceHandle;
        SkillTarget? attacker = FindSkillTarget(source, attackerHandle, peers);
        SkillContext reverse = MakeSkillContext(source, skill, monster.Handle, attackerHandle,
            attacker?.X ?? source.X, attacker?.Y ?? source.Y, now, attacker);
        SkillCastRuntime runtime = new() { Context = reverse, Chain = new SkillExecution(skill) };
        if (attacker?.Session is ClientSession victim)
            await SettleRoleSkillDamageAsync(owner, victim, runtime, reverse, skill, amount,
                false, peers, depth + 1, true);
        else if (attacker?.Summon is SkillSummonInfo summon)
            await ApplySkillSummonDamageAsync(owner, source, summon, skill, amount, false, now,
                monster.Handle, peers, depth + 1, reflected: true);
        else if (attacker?.Monster is MonsterInfo target)
            await SettleMonsterDamageAsync(owner, source, target, amount, 0, false, skill, now,
                false, monster.Handle, peers, depth + 1, true);
    }
}
