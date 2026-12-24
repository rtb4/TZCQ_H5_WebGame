using Google.Protobuf;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 战魂战斗接入：玩家主动命中怪物时自动释放已唤醒满槽战魂的主动技能（S2/1 + S80/220 + S80/221 + 0/42），
/// lastTime 窗口内为玩家攻击附加 1106201..1106206 伤害；100ms 角色时钟负责战斗状态到期清理。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>
    /// 玩家主动命中怪物后的战魂战斗钩子。先结算 lastTime 窗口内的附加伤害 110620x（333ms 冷却），
    /// 再按 30 秒冷却自动释放当前战魂主动技能 110610x，按真实 SkillsConfig/EffectsConfig 应用效果。
    /// </summary>
    /// <param name="session">持账号门与场景门的来源会话。</param>
    /// <param name="source">命中时的来源角色快照。</param>
    /// <param name="sourceHandle">实际施法句柄；零或主角色句柄才触发战魂，宝宝/分身/召唤不触发。</param>
    /// <param name="monster">已受击且仍存活的怪物。</param>
    /// <param name="triggerSkill">触发本次命中的技能号。</param>
    /// <param name="now">Environment.TickCount64 单调毫秒。</param>
    /// <param name="peers">已按账号升序锁定的场景参与者。</param>
    /// <param name="depth">当前效果/事件深度。</param>
    private async Task TryTriggerWarSoulCombatAsync(ClientSession session, RoleInfo source, long sourceHandle,
        MonsterInfo monster, int triggerSkill, long now, ClientSession[] peers, int depth)
    {
        if (depth >= 8 || monster is null || monster.Hp <= 0 || monster.Reserved || monster.Removed ||
            WarSoulCombatHelper.IsWarSoulSkill(triggerSkill) || !IsCombatOwner(session))
            return;
        RoleInfo role = roles.Peek(session);
        if (role.Hp <= 0 || role.ActorId != source.ActorId || role.InstanceId != monster.InstanceId ||
            role.MapId != monster.SceneId || SceneOwnerActorId(role) != monster.SceneOwnerActorId)
            return;
        if (sourceHandle != 0 && sourceHandle != EntityHandle(role))
            return;
        if (!WarSoulHelper.IsOpen(role))
            return;
        long nowUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        // 1) lastTime 窗口内的附加伤害 1106201..1106206：每次命中至多一次，独立 333ms 冷却只写运行时字段。
        int battleSoul = role.Game.WarSoul.BattleSoulId;
        if (battleSoul is >= 1 and <= 6 && role.Game.WarSoul.BattleEndUnixMs > nowUnixMs &&
            role.Game.WarSoul.AssistEndUnixMs <= now &&
            config.TryEntry("SkillsConfig", WarSoulCombatHelper.AssistSkillId(battleSoul), out JsonElement assistEntry))
        {
            int assistSkill = WarSoulCombatHelper.AssistSkillId(battleSoul);
            SkillTarget assistTarget = new(monster.Handle, monster.Spawn.X, monster.Spawn.Y, Monster: monster);
            SkillContext assistContext = MakeSkillContext(role, assistSkill, EntityHandle(role), monster.Handle,
                monster.Spawn.X, monster.Spawn.Y, now, assistTarget);
            // calcType=1 args{a,attr:165}：5%/8%/12% 攻魔道附加伤害，随战魂 1..6 档位；passive 字段保证不附加切割。
            (decimal damage, _, bool critical) = CalculateSkillHit(assistContext, assistEntry, assistTarget,
                new SkillAction { Kind = SkillActionKind.ResolveSkill, SkillId = assistSkill }, assistSkill);
            if (damage > 0)
            {
                roles.MutateRuntime(session, candidate => candidate.Game.WarSoul.AssistEndUnixMs =
                    checked(now + WarSoulCombatHelper.AssistCooldownMilliseconds));
                await BroadcastCombatAsync(role, 2, 1, SkillResult(EntityHandle(role), monster.Handle, assistSkill,
                    monster.Spawn.X, monster.Spawn.Y, [monster.Handle]));
                await SettleMonsterDamageAsync(session, role, monster, damage, 0, critical, assistSkill, now,
                    false, peers: peers, depth: depth + 1);
                role = roles.Peek(session);
                if (role.Hp <= 0 || monster.Hp <= 0 || monster.Reserved || monster.Removed)
                    return;
            }
        }
        // 2) 主动战魂技能 1106101..1106106：满槽唤醒、30 秒冷却就绪时自动释放。
        role = roles.Peek(session);
        int soulId = role.Game.WarSoul.CurSoulId;
        if (!WarSoulCombatHelper.IsSoulReady(role, config, soulId, out int maxSlots))
            return;
        WarSoulSoulStateInfo? soul = role.Game.WarSoul.Souls.GetValueOrDefault(soulId);
        if (soul is not null && soul.SkillCountDown > nowUnix)
            return;
        int activeSkill = WarSoulCombatHelper.ActiveSkillId(soulId);
        if (!config.TryEntry("SkillsConfig", activeSkill, out JsonElement entry))
            return;
        int castType = CombatEffectHelper.Number(entry, "castType", 2);
        bool aroundSelf = castType == 3 && CombatEffectHelper.Number(entry, "targetType", 2) == 2 &&
            entry.TryGetProperty("affectRange", out _);
        SkillTarget? primary = aroundSelf ? null
            : new SkillTarget(monster.Handle, monster.Spawn.X, monster.Spawn.Y, Monster: monster);
        int targetX = aroundSelf ? role.X : monster.Spawn.X;
        int targetY = aroundSelf ? role.Y : monster.Spawn.Y;
        SkillContext context = MakeSkillContext(role, activeSkill, EntityHandle(role), monster.Handle,
            targetX, targetY, now, primary);
        // 复用技能范围规则选择合法目标（只对怪物生效）；1106104 等自身施法技能仍可无目标释放自身效果。
        SkillTarget[] targets = SelectSkillTargets(context, entry, primary, peers)
            .Where(value => value.Monster is MonsterInfo targetMonster && targetMonster.Hp > 0 &&
                !targetMonster.Reserved && !targetMonster.Removed)
            .ToArray();
        bool hasSelf = entry.TryGetProperty("selfEff", out JsonElement selfEffects) &&
            selfEffects.ValueKind == JsonValueKind.Array && selfEffects.GetArrayLength() > 0;
        if (targets.Length == 0 && !hasSelf)
            return;
        int lastTime = Math.Max(1, WarSoulCombatHelper.LastTimeSeconds(config, soulId));
        int cooldownMs = WarSoulCombatHelper.SkillCooldownMilliseconds(config, soulId);
        int cooldownSeconds = Math.Max(1, (cooldownMs + 999) / 1000);
        long skillEndUnix = checked(nowUnix + cooldownSeconds);
        long battleEndUnixMs = checked(nowUnixMs + lastTime * 1000L);
        // 原生 2/1 SkillResult：客户端 WarSoulFurnaceCC.onSkillResult 检测配置 skillId 命中后让战魂实体 playAttackOnce。
        await BroadcastCombatAsync(role, 2, 1, SkillResult(EntityHandle(role), monster.Handle, activeSkill,
            targetX, targetY, targets.Select(value => value.Handle).Distinct().ToArray()));
        // 原生 S80/220 s2cWarSoulMonster：按 playerHdl 找到角色战魂子实体并显示 WarSoulFurnaceConfig[soulId].skillFloatImg 飘字。
        await BroadcastCombatAsync(role, 80, 220, new WarSoulProtocol.s2cWarSoulMonster
        {
            PlayerHdl = EntityHandle(role), SoulId = soulId
        }.ToByteArray());
        // 提交冷却、lastTime 战斗窗口与战意点：内存发布并走统一差分，Appearance 220 由 0→1 广播 0/42。
        (RoleInfo Before, RoleInfo After) applied = await ApplyMemoryProgressAsync(session, candidate =>
        {
            WarSoulStateInfo state = candidate.Game.WarSoul;
            if (!state.Souls.TryGetValue(soulId, out WarSoulSoulStateInfo? targetSoul))
            {
                targetSoul = new WarSoulSoulStateInfo();
                state.Souls[soulId] = targetSoul;
            }
            targetSoul.SkillCountDown = checked((int)skillEndUnix);
            state.BattleSoulId = soulId;
            state.BattleEndUnixMs = battleEndUnixMs;
            state.AssistEndUnixMs = 0;
            // 战意点：每个已投入技能的孔位首次释放即点亮（值>0），此后每次释放递增并饱和到 maxWarSpirit。
            foreach (int pos in targetSoul.SlotSkills.Where(pair => pair.Value > 0).Select(pair => pair.Key).Order())
                targetSoul.WarSpirit[pos] = Math.Min(maxSlots, targetSoul.WarSpirit.GetValueOrDefault(pos) + 1);
        });
        await NotifyCommittedGameplayAsync(session, applied.Before, applied.After);
        // 原生 S80/221 s2cWarSoulSkillState：state=1 时客户端 soulMap[soulId].skillCountDown=remainMs（Unix 秒截止）。
        await SendAsync(session, 80, 221, new WarSoulProtocol.s2cWarSoulSkillState
        {
            SoulId = soulId, State = 1, RemainMs = checked((int)skillEndUnix)
        }.ToByteArray());
        // 同步 PB217 战意点与冷却，驱动 WarSoulPointCom 点亮战意点与进度条。
        await SendWarSoulInfoAsync(session, applied.After);
        // 按真实 SkillsConfig/EffectsConfig 应用主动技能效果：selfEff 对自身、tarEff 对合法目标。
        RoleInfo current = roles.Peek(session);
        SkillContext effectContext = MakeSkillContext(current, activeSkill, EntityHandle(current), monster.Handle,
            targetX, targetY, now, primary);
        if (hasSelf)
        {
            SkillTarget? self = FindSkillTarget(current, EntityHandle(current), peers);
            if (self is not null)
                foreach (JsonElement effect in selfEffects.EnumerateArray())
                    await ApplySkillEffectAsync(session, effectContext, self, effect.GetInt32(), peers, depth);
        }
        if (entry.TryGetProperty("tarEff", out JsonElement targetEffects) &&
            targetEffects.ValueKind == JsonValueKind.Array)
            foreach (SkillTarget target in targets)
                foreach (JsonElement effect in targetEffects.EnumerateArray())
                    await ApplySkillEffectAsync(session, effectContext, target, effect.GetInt32(), peers, depth);
    }

    /// <summary>
    /// 角色 100ms 时钟（持账号门）清理到期的战魂战斗窗口与技能冷却：
    /// 1) 战斗窗口到期清 BattleSoulId/BattleEndUnixMs，通过统一差分把 EnProp.warSoulState(220) 由 1 广播为 0，
    ///    客户端 onSoulBattleStateChange 停止战魂战斗特效；
    /// 2) 技能冷却截止 &lt;= 当前 Unix 秒（客户端 isSkillActivating=skillCountDown&gt;serverTimeS）时清零
    ///    Soul.SkillCountDown 并主动发送原生 S80/221 state=0，客户端 postWarSoulSkillState 置
    ///    skillCountDown=0 并触发 postSkillStateChange，使 WarSoulPointCom 立即切回战意点显示。
    /// </summary>
    /// <param name="session">已持账号门的准确在线会话。</param>
    private async Task AdvanceWarSoulCombatAsync(ClientSession session)
    {
        RoleInfo current = roles.Peek(session);
        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        WarSoulStateInfo currentState = current.Game.WarSoul;
        bool battleExpired = currentState.BattleSoulId is >= 1 and <= 6 &&
            currentState.BattleEndUnixMs > 0 && nowMs >= currentState.BattleEndUnixMs;
        bool cooldownExpired = false;
        foreach (WarSoulSoulStateInfo soul in currentState.Souls.Values)
        {
            if (soul.SkillCountDown > 0 && soul.SkillCountDown <= nowUnix)
            {
                cooldownExpired = true;
                break;
            }
        }
        if (!battleExpired && !cooldownExpired)
            return;
        List<int> clearedCooldowns = [];
        (RoleInfo Before, RoleInfo After) applied = await ApplyMemoryProgressAsync(session, candidate =>
        {
            if (battleExpired)
            {
                candidate.Game.WarSoul.BattleSoulId = 0;
                candidate.Game.WarSoul.BattleEndUnixMs = 0;
                candidate.Game.WarSoul.AssistEndUnixMs = 0;
            }
            if (!cooldownExpired)
                return;
            clearedCooldowns.Clear();
            foreach ((int soulId, WarSoulSoulStateInfo soul) in candidate.Game.WarSoul.Souls.OrderBy(pair => pair.Key))
            {
                if (soul.SkillCountDown > 0 && soul.SkillCountDown <= nowUnix)
                {
                    soul.SkillCountDown = 0;
                    clearedCooldowns.Add(soulId);
                }
            }
        });
        await NotifyCommittedGameplayAsync(session, applied.Before, applied.After);
        foreach (int soulId in clearedCooldowns)
        {
            // 原生 S80/221 s2cWarSoulSkillState{state=0}：清零客户端该魂冷却并通知 WarSoulPointCom 刷新。
            await SendAsync(session, 80, 221, new WarSoulProtocol.s2cWarSoulSkillState
            {
                SoulId = soulId, State = 0, RemainMs = 0
            }.ToByteArray());
        }
    }
}
