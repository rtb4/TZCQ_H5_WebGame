namespace WebGame.Server;

/// <summary>管理道士宝宝随主人跨图的驻留状态；不重建生命、不清冷却，也不将宝宝写入存档。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>在主人离开旧场景前仅撤下宝宝的场景实体，保留本体与自身时钟等待新图恢复。</summary>
    /// <param name="owner">持账号门的准确连接；此时尚未获取成员门。</param>
    /// <returns>旧场景移除通知完成的任务；不在账号门内等待宝宝时钟。</returns>
    private async Task DetachFollowingSkillSummonsAsync(ClientSession owner)
    {
        if (!ownerSkillSummons.TryGetValue(owner.Id, out var owned))
            return;
        foreach (SkillSummonInfo summon in owned.Values.Where(value =>
                     value.FollowsOwner && !value.Removed && !value.SceneDetached).ToArray())
        {
            SemaphoreSlim scene = CombatGate(summon.InstanceId, summon.SceneId, summon.SceneOwnerActorId);
            await scene.WaitAsync();
            try
            {
                // 先从可选目标和旧场景索引撤下，切图提交期间宝宝不再留在旧图承伤。
                summon.SceneDetached = true;
                // 旧图已批准的客户端路径不能在新图继续推进。
                summon.ClientMovement = null;
                Volatile.Write(ref summon.LastClientStopAt, 0);
                if (sceneSkillSummons.TryGetValue((summon.InstanceId, summon.SceneId,
                        summon.SceneOwnerActorId), out var previousScene))
                    previousScene.TryRemove(summon.Handle, out _);
                foreach (SkillCastRuntime runtime in summon.Casts)
                    StopSkillRuntime(runtime, Environment.TickCount64);
                summon.Casts.Clear();
                // 旧场景控制与光环不跨图；解除后只限制生命上限，不能借换图回满生命。
                summon.Combat.Effects.Clear();
                summon.Combat.UiProtections.Clear();
                summon.Combat.ShieldSlows.Clear();
                summon.Skills = summon.BaseSkills.ToArray();
                RebuildSkillSummonAttributes(summon);
                using GameByteWriter writer = new();
                writer.Double(summon.Handle);
                await BroadcastCombatAsync(summon.InstanceId, summon.SceneId, 0, 10, writer.ToArray(),
                    ownerActorId: summon.SceneOwnerActorId);
            }
            finally { scene.Release(); }
        }
    }

    /// <summary>在入场快照发送后恢复本连接待随行的宝宝，目标位置与占用只读取当前场景快照。</summary>
    /// <param name="owner">持账号门、已经入场的准确连接。</param><param name="role">已保存的新图角色。</param>
    /// <returns>宝宝新场景实体与技能池广播完成的任务；调用方已持新图战斗门。</returns>
    private async Task AttachFollowingSkillSummonsOwnedAsync(ClientSession owner, RoleInfo role)
    {
        if (!ownerSkillSummons.TryGetValue(owner.Id, out var owned))
            return;
        ClientSession[] peers = SceneGroup(role.InstanceId, role.MapId,
            SceneOwnerActorId(role)).Members.Values
            .Where(value => value.Ready && !value.Superseded).ToArray();
        foreach (SkillSummonInfo summon in owned.Values.Where(value => value.SceneDetached).ToArray())
            await AttachFollowingSkillSummonOwnedAsync(summon, role, peers);
    }

    /// <summary>将一个宝宝放到新图合法邻格；无空格时保持待随行，不删除、不另建实体或重复恢复生命。</summary>
    /// <param name="summon">待恢复的同一宝宝。</param><param name="role">准确主人的新图快照。</param>
    /// <param name="peers">本次新图成员快照，仅用于落点占用核对。</param>
    /// <returns>恢复及同步完成的任务；调用方持主人账号门与新图战斗门。</returns>
    private async Task AttachFollowingSkillSummonOwnedAsync(SkillSummonInfo summon, RoleInfo role,
        ClientSession[] peers)
    {
        if (!summon.SceneDetached || summon.Removed || !summon.FollowsOwner ||
            !IsCombatOwner(summon.Owner) || summon.OwnerActorId != role.ActorId)
            return;
        // 待入场与堵点重试均不暂停寿命，到期的宝宝不能重新广播到新图。
        if (summon.Hp <= 0 || summon.ExpiresAt != 0 && summon.ExpiresAt <= Environment.TickCount64)
        {
            await RemoveSkillSummonOwnedAsync(summon, false);
            return;
        }
        (int X, int Y)? position = FindSkillSummonPosition(role, role.X, role.Y, peers);
        if (position is null)
            return;
        // 保留原句柄、生命、寿命截止和独立冷却，只迁移场景归属与真实位置。
        summon.InstanceId = role.InstanceId;
        summon.SceneId = role.MapId;
        summon.SceneOwnerActorId = SceneOwnerActorId(role);
        summon.Snapshot.InstanceId = role.InstanceId;
        summon.Snapshot.MapId = role.MapId;
        summon.X = summon.Snapshot.X = position.Value.X;
        summon.Y = summon.Snapshot.Y = position.Value.Y;
        summon.ClientMovement = null;
        Volatile.Write(ref summon.LastClientDriveAt, Environment.TickCount64);
        Volatile.Write(ref summon.ClientDriveUntil, checked(Environment.TickCount64 + 1500));
        Volatile.Write(ref summon.LastClientStopAt, 0);
        summon.SceneDetached = false;
        sceneSkillSummons.GetOrAdd((summon.InstanceId, summon.SceneId, summon.SceneOwnerActorId),
            _ => new())[summon.Handle] = summon;
        await BroadcastCombatAsync(role, 0, 4, SkillSummonState(summon));
        await BroadcastCombatAsync(role, 2, 20, SkillSummonSkills(summon));
        // 原图临时增益已撤销，新图只恢复主人真实已学且满足范围的常驻召唤光环。
        await ApplyOwnedSkillSummonAurasAsync(role, summon, peers);
    }
}
