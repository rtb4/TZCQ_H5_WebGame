using System.Runtime.CompilerServices;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>复用角色时钟、统一扣血及召唤/地物实体，编排飞升巨剑、剧毒火墙和神兽差异。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>准确会话自己的临时周期；退出后不可能转移至新登录会话。</summary>
    private readonly ConditionalWeakTable<ClientSession, List<AscensionRoadPulse>> ascensionRoadPulses = new();

    /// <summary>一次临时周期保存施法快照及原始截止，延迟回调仅补算有效期内的周期。</summary>
    private sealed class AscensionRoadPulse
    {
        /// <summary>本次施法快照，数值不会受随后换装或强化重算影响。</summary>
        internal required SkillContext Context;
        /// <summary>关联真实地物，巨剑为零且随主人移动。</summary>
        internal SkillFieldInfo? Field;
        /// <summary>巨剑为1、火墙为2、目标中毒为3。</summary>
        internal int Kind;
        /// <summary>下一次有效伤害的单调毫秒。</summary>
        internal long NextAt;
        /// <summary>原始截止毫秒，无限周期仍在切图和挑战结束清理。</summary>
        internal long EndsAt;
        /// <summary>UI明确伤害周期毫秒。</summary>
        internal int Interval;
        /// <summary>UI明确创灭攻击倍率。</summary>
        internal decimal Coefficient;
        /// <summary>UI及配置明确范围，距离以权威格计算。</summary>
        internal int Range;
        /// <summary>毒附着的目标句柄，零用于范围周期。</summary>
        internal long TargetHandle;
    }

    /// <summary>只接管准确特殊根技能，普通飞剑与神兽攻击继续复用calc16入口。</summary>
    /// <param name="owner">已持账号及场景门的主人。</param><param name="runtime">当前根技能执行。</param>
    /// <param name="context">本次权威技能输入。</param><param name="action">原子结算动作。</param>
    /// <param name="peers">已锁参与者。</param><param name="depth">当前递归深度。</param>
    /// <returns>属于本模块已处理技能时为真。</returns>
    private async Task<bool> TryResolveAscensionRoadSkillAsync(ClientSession owner, SkillCastRuntime runtime,
        SkillContext context, SkillAction action, ClientSession[] peers, int depth)
    {
        int id = action.SkillId == 0 ? context.SkillId : action.SkillId;
        int kind = AscensionRoadSkillHelper.Kind(id);
        if (kind == 0) return false;
        RoleInfo current = roles.Get(owner);
        AscensionRoadChallengeState? challenge = current.Game.AscensionRoad.Challenge;
        if (depth >= 8 || challenge is null || challenge.CandidateWave != 0 ||
            !AscensionRoadHelper.IsMap(config, current.InstanceId, current.MapId) ||
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= challenge.DeadlineUnixMilliseconds ||
            !AscensionRoadHelper.SkillIds(current, config).Contains(id)) return true;
        context = context with { SkillId = id };
        HashSet<int> selected = challenge.EnhanceIndexes.ToHashSet();
        if (kind == 3)
        {
            // UI未给雷电触发率，使用已批准10%；数量、伤害与后续流星仍逐项按UI实现。
            if (Random.Shared.Next(10000) >= 1000) return true;
            MonsterInfo[] targets = monsters.TryGetValue((current.InstanceId, current.MapId, current.ActorId),
                out List<MonsterInfo>? list)
                ? list.Where(monster => monster.Hp > 0 && !monster.Removed && !monster.Reserved &&
                    Distance(current.X, current.Y, monster.Spawn.X, monster.Spawn.Y) <= 5)
                    .OrderBy(monster => Distance(current.X, current.Y, monster.Spawn.X, monster.Spawn.Y))
                    .ThenBy(monster => monster.Handle).Take(selected.Contains(10) ? 16 : 8).ToArray() : [];
            await BroadcastCombatAsync(current, 2, 1, SkillResult(context.SourceHandle,
                targets.FirstOrDefault()?.Handle ?? 0, id, current.X, current.Y,
                targets.Select(value => value.Handle).ToArray()));
            foreach (MonsterInfo monster in targets)
            {
                await ApplyAscensionRoadPulseDamageAsync(owner, context, monster, 12, peers);
                if (selected.Contains(12) && monster.Hp > 0 &&
                    roles.Get(owner).Game.AscensionRoad.Challenge?.CandidateWave == 0)
                    await ApplyAscensionRoadPulseDamageAsync(owner, context, monster, 6, peers);
            }
            return true;
        }
        if (kind == 4)
        {
            await CreateAscensionRoadSummonsAsync(owner, context, selected, peers);
            return true;
        }
        // 概率失败不能撤销仍在有效期内的旧火墙，尤其不能清除已经进化的无限火墙。
        if (kind == 2 && Random.Shared.Next(10000) >= 1000) return true;
        List<AscensionRoadPulse> pulses = ascensionRoadPulses.GetValue(owner, _ => []);
        // 同种无限状态重施只刷新自身来源，不累积无限个周期实例。
        foreach (AscensionRoadPulse previous in pulses.Where(pulse => pulse.Kind == kind).ToArray())
        {
            if (previous.Field is not null) await RemoveSkillFieldOwnedAsync(previous.Field, true);
            pulses.Remove(previous);
        }
        if (kind == 1)
        {
            bool infinite = selected.Contains(4);
            pulses.Add(new AscensionRoadPulse
            {
                Context = context, Kind = 1, NextAt = context.Now + (selected.Contains(2) ? 500 : 1000),
                EndsAt = infinite ? long.MaxValue : context.Now + 5000,
                Interval = selected.Contains(2) ? 500 : 1000, Coefficient = 4,
                Range = selected.Contains(3) ? 10 : 5
            });
            await BroadcastCombatAsync(current, 2, 1, SkillResult(context.SourceHandle, 0, id, current.X, current.Y, []));
            return true;
        }
        JsonElement skill = config.Table("SkillsConfig").GetProperty(id.ToString());
        int effectId = skill.GetProperty("selfEff")[0].GetInt32();
        JsonElement effect = config.Table("EffectsConfig").GetProperty(effectId.ToString());
        int templateId = effect.GetProperty("args").GetProperty("a").GetInt32();
        int x = context.TargetX, y = context.TargetY;
        // 自身施放的原生根以主人为中心；地物使用一个明确、合法的固定落点。
        if (!config.IsWalkable(current.InstanceId, current.MapId, x, y)) (x, y) = (current.X, current.Y);
        long handle = Interlocked.Increment(ref nextSkillFieldHandle);
        long end = selected.Contains(8) ? long.MaxValue : context.Now + 5000;
        SkillFieldInfo field = new()
        {
            Handle = handle, Owner = owner, Context = context with { SourceHandle = handle,
                FixedAreaCenter = true, TargetX = x, TargetY = y },
            EffectId = effectId, Type = 13, TargetHandle = 0, X = x, Y = y, TemplateId = templateId,
            Skills = [], ExpiresAt = end, SceneOwner = current.ActorId
        };
        ownerSkillFields.GetOrAdd(owner.Id, _ => new())[handle] = field;
        sceneSkillFields.GetOrAdd((current.InstanceId, current.MapId, current.ActorId), _ => new())[handle] = field;
        skillFieldSources[handle] = field;
        pulses.Add(new AscensionRoadPulse
        {
            Context = field.Context, Field = field, Kind = 2, NextAt = context.Now + 500, EndsAt = end,
            Interval = 500, Coefficient = 5, Range = selected.Contains(7) ? 4 : 2
        });
        await BroadcastCombatAsync(current, 0, 4, SkillFieldEntityState(field));
        await BroadcastCombatAsync(current, 2, 1, SkillResult(context.SourceHandle, 0, id, x, y, []));
        return true;
    }

    /// <summary>使用原召唤实体、AI和自身100ms时钟；补齐全部常驻创灭面板，禁止继承主人Buff。</summary>
    /// <param name="owner">已持账号场景门的主人。</param><param name="context">本次施法快照。</param>
    /// <param name="selected">本次已选强化。</param><param name="peers">已锁参与者。</param>
    /// <returns>真实召唤批次创建及原生同步任务。</returns>
    private async Task CreateAscensionRoadSummonsAsync(ClientSession owner, SkillContext context,
        HashSet<int> selected, ClientSession[] peers)
    {
        JsonElement row = config.Table("SkillsConfig").GetProperty(context.SkillId.ToString());
        int firstEffect = row.GetProperty("selfEff")[0].GetInt32();
        JsonElement args = config.Table("EffectsConfig").GetProperty(firstEffect.ToString()).GetProperty("args");
        int templateId = args.GetProperty("b").GetInt32();
        int count = 3 + (selected.Contains(14) ? 3 : 0) + (selected.Contains(15) ? 3 : 0);
        SkillAction action = new()
        {
            Kind = SkillActionKind.Summon, SkillId = context.SkillId, SummonTemplateId = templateId,
            SummonSourceGroup = 16301001, Count = count, AttributeRate = 1, CuttingRate = 0,
            DurationMilliseconds = selected.Contains(15) ? 8000 : 5000,
            X = context.Source.X, Y = context.Source.Y
        };
        await CreateSkillSummonsAsync(owner, context.Source, action, peers);
        Dictionary<int, double> inherited = RoleAttrHelper.GetInheritableAttributes(context.Source, config);
        foreach (SkillSummonInfo summon in GetSkillSummons(context.Source)
                     .Where(value => value.SourceGroup == 16301001 && value.RootSkillId == context.SkillId))
        {
            // 原通用宝宝只复制2..13；飞升神兽额外复制全部常驻属性并保留自己的移动、控制事实。
            foreach ((int type, double value) in inherited)
                if (type is not (0 or 1 or 68))
                    summon.Snapshot.Game.Attributes[type] = Math.Max(0, Math.Truncate(value));
            summon.Snapshot.Game.Attributes[68] = 0;
            NormalizeSkillSummonAttributes(summon.Snapshot.Game.Attributes);
            summon.BaseAttributes = new(summon.Snapshot.Game.Attributes);
            summon.Snapshot.AttributeLayers.WithoutBuff = new(summon.Snapshot.Game.Attributes);
            summon.HpMax = Math.Max(1, (decimal)summon.Snapshot.Game.Attributes.GetValueOrDefault(2));
            summon.Hp = summon.HpMax;
            summon.Snapshot.HpMax = checked((long)summon.HpMax);
            summon.Snapshot.Hp = summon.Snapshot.HpMax;
            summon.FollowsOwner = false;
            // UI进化明确增加攻击距离和多目标，选择真实已有的对应攻击技能，避免新造技能号。
            if (selected.Contains(16)) summon.Skills = [16404001];
            summon.BaseSkills = summon.Skills;
            summon.LearnedSkills = summon.Skills.ToHashSet();
            await BroadcastCombatAsync(context.Source, 0, 24, SkillSummonAttributeState(summon));
            await BroadcastCombatAsync(context.Source, 2, 20, SkillSummonSkills(summon));
        }
    }

    /// <summary>所属角色的技能时钟补算有效期内周期；候选期间暂停命中，不能刷不存在的下一波。</summary>
    /// <param name="owner">已持场景及账号门的主人。</param><param name="role">当前角色。</param>
    /// <param name="peers">已锁参与者。</param><param name="now">当前单调毫秒。</param>
    /// <returns>本次周期伤害和结束清理任务。</returns>
    private async Task AdvanceAscensionRoadSkillsOwnedAsync(ClientSession owner, RoleInfo role,
        ClientSession[] peers, long now)
    {
        if (!ascensionRoadPulses.TryGetValue(owner, out List<AscensionRoadPulse>? pulses)) return;
        AscensionRoadChallengeState? challenge = role.Game.AscensionRoad.Challenge;
        if (challenge is null || role.Hp <= 0 || !AscensionRoadHelper.IsMap(config, role.InstanceId, role.MapId))
        {
            foreach (AscensionRoadPulse pulse in pulses)
                if (pulse.Field is not null) await RemoveSkillFieldOwnedAsync(pulse.Field, true);
            ascensionRoadPulses.Remove(owner);
            return;
        }
        foreach (AscensionRoadPulse pulse in pulses.ToArray())
        {
            if (pulse.Context.Source.InstanceId != role.InstanceId || pulse.Context.Source.MapId != role.MapId ||
                pulse.Context.Source.Game.AscensionRoad.Challenge?.StartedAtUnixMilliseconds !=
                challenge.StartedAtUnixMilliseconds)
            {
                // 下一层已经开始时不能让上一层的无限巨剑、地物或中毒混入新实例。
                if (pulse.Field is not null) await RemoveSkillFieldOwnedAsync(pulse.Field, true);
                pulses.Remove(pulse);
                continue;
            }
            if (pulse.Field?.Removed == true && now <= pulse.EndsAt)
            {
                pulses.Remove(pulse);
                continue;
            }
            while (pulse.NextAt <= now && pulse.NextAt <= pulse.EndsAt)
            {
                pulse.NextAt = checked(pulse.NextAt + pulse.Interval);
                if (roles.Get(owner).Game.AscensionRoad.Challenge is not AscensionRoadChallengeState active ||
                    active.CandidateWave != 0) continue;
                int x = pulse.Field?.X ?? role.X, y = pulse.Field?.Y ?? role.Y;
                MonsterInfo[] targets = monsters.TryGetValue((role.InstanceId, role.MapId, role.ActorId), out var list)
                    ? list.Where(monster => !monster.Removed && monster.Hp > 0 && !monster.Reserved &&
                        (pulse.TargetHandle == 0 || pulse.TargetHandle == monster.Handle) &&
                        (pulse.Kind == 3 || Distance(x, y, monster.Spawn.X, monster.Spawn.Y) <= pulse.Range)).ToArray() : [];
                foreach (MonsterInfo monster in targets)
                {
                    await ApplyAscensionRoadPulseDamageAsync(owner, pulse.Context, monster, pulse.Coefficient, peers);
                    if (pulse.Kind == 2 && monster.Hp > 0 &&
                        pulse.Context.Source.Game.AscensionRoad.Challenge?.EnhanceIndexes.Contains(6) == true)
                    {
                        // 同源中毒刷新终点但不推迟下一周期；避免每次火墙命中累积一份毒。
                        AscensionRoadPulse? poison = pulses.FirstOrDefault(value =>
                            value.Kind == 3 && value.TargetHandle == monster.Handle);
                        if (poison is null)
                            pulses.Add(new AscensionRoadPulse
                            {
                                Context = pulse.Context, Kind = 3, TargetHandle = monster.Handle,
                                NextAt = now + 500, EndsAt = now + 5000, Interval = 500, Coefficient = 3
                            });
                        else poison.EndsAt = now + 5000;
                    }
                }
            }
            if (now <= pulse.EndsAt) continue;
            if (pulse.Field is not null) await RemoveSkillFieldOwnedAsync(pulse.Field, true);
            pulses.Remove(pulse);
        }
    }

    /// <summary>飞升周期直接使用统一死亡保存与奖励入口，不追加普通切割、领域递归或普通装备真伤。</summary>
    /// <param name="owner">已持门的主人。</param><param name="context">施法快照。</param>
    /// <param name="monster">当前私有波次真实怪物。</param><param name="coefficient">UI创灭倍率。</param>
    /// <param name="peers">已锁参与者。</param><returns>扣血与死亡保存任务。</returns>
    private async Task ApplyAscensionRoadPulseDamageAsync(ClientSession owner, SkillContext context,
        MonsterInfo monster, decimal coefficient, ClientSession[] peers)
    {
        (decimal damage, bool critical) = AscensionRoadSkillHelper.Damage(context.Source, config,
            MonsterDamageAttributes(monster), context.SkillId, IsBossMonster(monster), coefficient);
        await SettleMonsterDamageAsync(owner, context.Source, monster, damage, 0, critical,
            context.SkillId, Environment.TickCount64, false, context.SourceHandle, peers,
            ascensionDamage: true);
    }

    /// <summary>神兽真实死亡或寿命自然结束时触发一次死亡契约；替换、切图和停服清理不爆炸。</summary>
    /// <param name="summon">尚未被标记移除的准确神兽。</param><param name="notify">静默生命周期清理为假。</param>
    /// <returns>已持门下的死亡爆炸完成任务。</returns>
    private async Task OnAscensionRoadSummonEndedAsync(SkillSummonInfo summon, bool notify)
    {
        if (!notify || stopping || summon.Removed || summon.SourceGroup != 16301001 ||
            summon.Owner.InputStop.IsCancellationRequested || summon.Owner.Superseded ||
            summon.Hp > 0 && (summon.ExpiresAt == 0 || summon.ExpiresAt > Environment.TickCount64) ||
            summon.Snapshot.Game.AscensionRoad.Challenge?.EnhanceIndexes.Contains(14) != true)
            return;
        RoleInfo? role = roles.Find(summon.OwnerActorId);
        if (role is null || role.Game.AscensionRoad.Challenge is not { CandidateWave: 0 } challenge ||
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= challenge.DeadlineUnixMilliseconds ||
            role.InstanceId != summon.InstanceId || role.MapId != summon.SceneId ||
            !monsters.TryGetValue((summon.InstanceId, summon.SceneId, summon.SceneOwnerActorId), out var list)) return;
        SkillContext context = new(config, summon.Snapshot, 16501001, summon.Handle, 0,
            summon.X, summon.Y, Environment.TickCount64, summon.LearnedSkills);
        await BroadcastCombatAsync(role, 2, 1, SkillResult(summon.Handle, 0, 16501001, summon.X, summon.Y, []));
        foreach (MonsterInfo monster in list.Where(value => value.Hp > 0 && !value.Reserved &&
                     !value.Removed && Distance(summon.X, summon.Y, value.Spawn.X, value.Spawn.Y) <= 5).Take(9).ToArray())
            await ApplyAscensionRoadPulseDamageAsync(summon.Owner, context, monster, 9, [summon.Owner]);
    }
}
