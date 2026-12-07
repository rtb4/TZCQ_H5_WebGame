using System.Buffers.Binary;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>复用正常移动、施法和拾取的机器人决策，不直接修改怪物血量或制造产出。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>准确会话的寻路和回调计数，只保留本次运行的短期决策。</summary>
    private sealed class OfflineRobotRuntime
    {
        public long NextMapCheckAt;
        public long NextDecisionAt;
        public int EffectiveTicks;
        public long TargetHandle;
        public bool TargetIsDrop;
        public (int X, int Y) TargetPosition;
        public Queue<(int X, int Y)>? Path;
        public int PathRange;
        public Dictionary<(long Handle, bool Drop), long> UnreachableUntil = [];
    }

    /// <summary>在角色100ms循环的账号门外推进一次机器人；攻击入口自行取完整战斗账号锁。</summary>
    /// <param name="session">当前角色准确会话。</param><param name="now">单调毫秒时间。</param>
    /// <returns>本次真实决策、移动或攻击完成。</returns>
    private async Task TickOfflineHangupAsync(ClientSession session, long now)
    {
        if (!session.IsOfflineRobot || session.InputStop.IsCancellationRequested ||
            !offlineRobots.TryGetValue(session.Id, out OfflineRobotRuntime? runtime)) return;
        Protocol.c2sUseSkill? attack = null;
        SemaphoreSlim account = AccountGate(session.AccountId);
        await account.WaitAsync(session.InputStop.Token);
        try
        {
            if (!IsCombatOwner(session) || !offlineHangupPool.TryGetValue(session.AccountId, out OfflineHangupInfo? pool) ||
                pool.Generation != session.Generation) return;
            AdvanceMovement(session);
            RoleInfo role = roles.Get(session);
            if (role.Game.OfflineHangup.AccumulatedSeconds >= OfflineHangupHelper.MaximumSeconds(role, config))
            {
                await PauseOfflineRobotAsync(session, "有效挂机时长达到上限。");
                return;
            }
            bool convertedAtCapacity = false;
            if (role.Game.OfflineHangup.Items.Count >= OfflineHangupHelper.Capacity)
            {
                // 最后一格的真实拾取也有机会按既有设置转换，不能在秒回调前直接锁死满格收益。
                RoleInfo probe = role.Clone();
                if (AutoConvertOfflineItems(probe))
                {
                    role = await CommitGameplayAsync(session, AutoConvertOfflineItemsForCommit, notify: false);
                    convertedAtCapacity = true;
                }
                if (role.Game.OfflineHangup.Items.Count >= OfflineHangupHelper.Capacity)
                {
                    await PauseOfflineRobotAsync(session, "待领物品达到200格。");
                    return;
                }
            }
            // 每十次真正执行的回调才累计一秒；冻结、DB等待与停服不会按墙钟追补。
            if (++runtime.EffectiveTicks % 10 == 0)
            {
                role = roles.Update(session, candidate => candidate.Game.OfflineHangup.AccumulatedSeconds++);
                if (!convertedAtCapacity && role.Game.OfflineHangup.Items.Count > 0)
                {
                    RoleInfo probe = role.Clone();
                    if (AutoConvertOfflineItems(probe))
                        role = await CommitGameplayAsync(session, AutoConvertOfflineItemsForCommit, notify: false);
                }
            }
            if (now < runtime.NextDecisionAt) return;
            if (role.Hp <= 0)
            {
                runtime.TargetHandle = 0;
                runtime.Path = null;
                if (!deadTimes.TryGetValue(role.ActorId, out long diedAt) ||
                    now - diedAt >= config.Combat.ReviveWaitSeconds * 1000L)
                {
                    await ReviveInTownAsync(session, Integers(0));
                    runtime.NextMapCheckAt = 0;
                }
                return;
            }
            if (now >= runtime.NextMapCheckAt)
            {
                runtime.NextMapCheckAt = now + 60_000;
                SceneInfo? targetMap = OfflineHangupHelper.LatestMap(role, config);
                if (targetMap is null)
                {
                    await PauseOfflineRobotAsync(session, "当前没有满足入口条件及刷新依据的普通地图。");
                    return;
                }
                if (targetMap.InstanceId != role.InstanceId || targetMap.SceneId != role.MapId)
                {
                    await TransferSceneAsync(session, targetMap, false, change: candidate =>
                        candidate.Game.AutoPlay.OfflineMaps = [targetMap.InstanceId]);
                    runtime.TargetHandle = 0;
                    runtime.Path = null;
                    return;
                }
            }
            if (session.Movement is not null) return;
            if (session.SkillExecutions.Any(value => value.ChantEndsAt > 0 && !value.Stopped)) return;
            SemaphoreSlim scene = CombatGate(role.InstanceId, role.MapId, SceneOwnerActorId(role));
            await scene.WaitAsync(session.InputStop.Token);
            (long Handle, bool Drop, int X, int Y)? selected;
            try { selected = ChooseOfflineTarget(role, runtime, now); }
            finally { scene.Release(); }
            if (selected is not { } target)
            {
                runtime.NextDecisionAt = now + 1000;
                return;
            }
            int range = target.Drop ? config.Combat.PickDistance : 1;
            if (!target.Drop)
                attack = ChooseOfflineSkill(role, target.Handle, target.X, target.Y, now, out range);
            if (target.Drop && Distance(role.X, role.Y, target.X, target.Y) <= range)
            {
                byte[] body = new byte[6];
                BinaryPrimitives.WriteInt16LittleEndian(body, 1);
                BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(2), checked((int)target.Handle));
                await PickGroundItemsAsync(session, body);
                runtime.TargetHandle = 0;
                runtime.Path = null;
                return;
            }
            if (attack is null)
            {
                await MoveOfflineRobotAsync(session, role, runtime, target, range, now);
                return;
            }
        }
        catch (GameplayException)
        {
            // 目标竞争、控制、资源不足和满包由正常入口拒绝，下一秒重新决策。
            runtime.NextDecisionAt = now + 1000;
            runtime.TargetHandle = 0;
            runtime.Path = null;
        }
        finally { account.Release(); }
        if (attack is not null && !session.InputStop.IsCancellationRequested)
        {
            try { await AttackCombatAsync(session, attack); }
            catch (GameplayException) { runtime.NextDecisionAt = now + 500; }
        }
    }

    /// <summary>把自动转换交给统一提交委托，返回统计只由预检决定是否需要保存。</summary>
    /// <param name="role">独立提交候选。</param>
    private void AutoConvertOfflineItemsForCommit(RoleInfo role) => AutoConvertOfflineItems(role);

    /// <summary>保存达到上限的暂停事实，再取消本实例后续决策。</summary>
    /// <param name="session">持账号门的准确机器人。</param><param name="reason">明确暂停原因。</param>
    /// <returns>保存完成后取消会话，不在自身回调内等待自己的退出任务。</returns>
    private async Task PauseOfflineRobotAsync(ClientSession session, string reason)
    {
        await CommitGameplayAsync(session, role =>
        {
            role.Game.OfflineHangup.Paused = true;
            role.Game.OfflineHangup.PauseReason = reason;
        }, notify: false);
        session.InputStop.Cancel();
    }

    /// <summary>只读取当前场景实体，先取可合法拾取的地物，再选择最近可达的活怪。</summary>
    /// <param name="role">当前角色。</param><param name="runtime">准确机器人短期状态。</param>
    /// <param name="now">单调时钟。</param><returns>真实目标快照；无目标返回空。</returns>
    private (long Handle, bool Drop, int X, int Y)? ChooseOfflineTarget(RoleInfo role,
        OfflineRobotRuntime runtime, long now)
    {
        EnsureMonsters(role.InstanceId, role.MapId, SceneOwnerActorId(role));
        if (runtime.UnreachableUntil.Count > 512)
            foreach (var expired in runtime.UnreachableUntil.Where(pair => pair.Value <= now).ToArray())
                runtime.UnreachableUntil.Remove(expired.Key);
        var key = (role.InstanceId, role.MapId, SceneOwnerActorId(role));
        List<MonsterInfo> list = monsters[key];
        IEnumerable<GroundItemInfo> drops = list.SelectMany(monster => monster.Drops);
        if (playerDrops.TryGetValue(key, out var players)) drops = drops.Concat(players.Values);
        var ground = drops.Where(item => !item.Reserved && item.Published && item.ExpireAt > now &&
                (item.ActorId == role.ActorId || item.ProtectUntil <= now) && groundItems.ContainsKey(item.Uid))
            .Select(item => (Handle: (long)item.Uid, Drop: true, X: item.X, Y: item.Y))
            .OrderBy(item => Distance(role.X, role.Y, item.X, item.Y));
        var live = list.Where(monster => monster.Hp > 0 && !monster.Reserved && !monster.Removed)
            .Select(monster => (Handle: monster.Handle, Drop: false, X: monster.Spawn.X, Y: monster.Spawn.Y))
            .OrderBy(item => item.Handle == runtime.TargetHandle && !runtime.TargetIsDrop ? 0 : 1)
            .ThenBy(item => Distance(role.X, role.Y, item.X, item.Y));
        foreach (var target in ground.Concat(live))
            if (runtime.UnreachableUntil.GetValueOrDefault((target.Handle, target.Drop)) <= now)
                return target;
        return null;
    }

    /// <summary>从已学可执行技能中选择当前距离、资源及冷却合法的一项，普通攻击最后兜底。</summary>
    /// <param name="role">权威角色。</param><param name="target">怪物真实句柄。</param>
    /// <param name="x">目标横坐标。</param><param name="y">目标纵坐标。</param><param name="now">单调时间。</param>
    /// <param name="movementRange">没有可用施法时允许寻路停止的最远技能距离。</param>
    /// <returns>走真实攻击入口的强类型请求，没有可施法技能时为空。</returns>
    private Protocol.c2sUseSkill? ChooseOfflineSkill(RoleInfo role, long target, int x, int y, long now,
        out int movementRange)
    {
        movementRange = 1;
        foreach (int skill in ExecutableCombatSkillIds(role).OrderBy(id => id == 10001 ? 1 : 0).ThenByDescending(id => id))
        {
            JsonElement entry = config.Table("SkillsConfig").GetProperty(skill.ToString());
            int cast = CombatEffectHelper.Number(entry, "castType", 2);
            int targetType = CombatEffectHelper.Number(entry, "targetType", 2);
            // 寻怪决策只选择可攻击怪物的技能，不让召唤名额或友方技能持续抢占普攻兜底。
            if (cast is not (2 or 3 or 6) || cast == 3 && targetType != 2 ||
                targetType is 8 or 11 or 18 or 21 || !CanRoleUseSkill(role, entry) ||
                !OfflineSkillCostAvailable(role, entry))
                continue;
            int range = Math.Max(0, CombatEffectHelper.Number(SkillDescription(entry), "castRange", 1));
            if (cast == 3) range = Math.Min(range, 1);
            movementRange = Math.Max(movementRange, range);
            // 冷却期间仍在既有射程内等待，避免每次公共冷却都重新计算近身路径。
            if (!CanConsumeSkillCooldown(role, entry, skill, now)) continue;
            if (Distance(role.X, role.Y, x, y) > range) continue;
            return new Protocol.c2sUseSkill
            {
                Handle = EntityHandle(role), TarHand = target, Id = skill,
                CurX = role.X, CurY = role.Y, CenterX = x, CenterY = y
            };
        }
        return null;
    }

    /// <summary>按与正常施法相同的HP/MP绝对值和万分比口径预检，不在AI中扣除资源。</summary>
    /// <param name="role">角色真实血蓝。</param><param name="entry">固定技能配置。</param>
    /// <returns>资源足够时为真，最终消费仍由统一技能入口复验。</returns>
    private static bool OfflineSkillCostAvailable(RoleInfo role, JsonElement entry)
    {
        if (!entry.TryGetProperty("castCost", out JsonElement cost)) return true;
        decimal value = (decimal)CombatEffectHelper.Value(cost, "value");
        if (value == 0) return true;
        int type = CombatEffectHelper.Number(cost, "type");
        decimal amount = decimal.Ceiling(type switch
        {
            1 or 3 => value, 2 => role.HpMax * value / 10000m, 4 => role.MpMax * value / 10000m,
            _ => decimal.MaxValue
        });
        return type is 1 or 2 ? role.Hp > amount : role.Mp >= amount;
    }

    /// <summary>目标或起点变化时才寻路，随后逐格提交正常移动协议结构。</summary>
    /// <param name="session">持账号门的机器人。</param><param name="role">真实当前坐标。</param>
    /// <param name="runtime">会话寻路缓存。</param><param name="target">真实实体目标。</param>
    /// <param name="range">正常技能或拾取距离。</param><param name="now">单调时间。</param>
    /// <returns>本段正常移动校验与广播完成的任务。</returns>
    private async Task MoveOfflineRobotAsync(ClientSession session, RoleInfo role, OfflineRobotRuntime runtime,
        (long Handle, bool Drop, int X, int Y) target, int range, long now)
    {
        if (Distance(role.X, role.Y, target.X, target.Y) <= range) return;
        while (runtime.Path is { Count: > 0 } && runtime.Path.Peek() == (role.X, role.Y)) runtime.Path.Dequeue();
        bool displaced = runtime.Path is { Count: > 0 } &&
            Distance(role.X, role.Y, runtime.Path.Peek().X, runtime.Path.Peek().Y) > 1;
        if (runtime.TargetHandle != target.Handle || runtime.TargetIsDrop != target.Drop ||
            runtime.TargetPosition != (target.X, target.Y) || runtime.PathRange != range ||
            displaced || runtime.Path is null || runtime.Path.Count == 0)
        {
            runtime.TargetHandle = target.Handle;
            runtime.TargetIsDrop = target.Drop;
            runtime.TargetPosition = (target.X, target.Y);
            runtime.PathRange = range;
            runtime.Path = OfflineRobotPathHelper.Find(config.GetMap(role.InstanceId, role.MapId),
                (role.X, role.Y), (target.X, target.Y), range);
            if (runtime.Path is null)
            {
                runtime.UnreachableUntil[(target.Handle, target.Drop)] = now + 5000;
                runtime.TargetHandle = 0;
                runtime.NextDecisionAt = now + 100;
                return;
            }
        }
        if (!runtime.Path.TryPeek(out var next)) return;
        await MoveAsync(session, new Protocol.c2sEntityMove
        {
            Handle = EntityHandle(role), SceneId = role.MapId, Type = 2,
            SrcPos = new Protocol.posInfoProto { X = role.X, Y = role.Y },
            TarPos = new Protocol.posInfoProto { X = next.X, Y = next.Y }
        });
    }
}
