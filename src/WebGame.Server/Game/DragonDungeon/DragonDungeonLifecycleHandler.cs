namespace WebGame.Server;

/// <summary>借用角色与怪物时钟管理个人挑战结束和准确运行实例清理。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>在所属角色100ms回调内处理跨日、通关和20分钟截止，不创建副本Timer。</summary>
    /// <param name="session">已持账号门的真实会话。</param><returns>结果通知及必要离场任务。</returns>
    private async Task AdvanceDragonDungeonAsync(ClientSession session)
    {
        // 只读判断跨日和副本运行，绝大多数回调没有副本进度，避免每100ms复制整份角色。
        RoleInfo role = roles.Peek(session);
        if (role.Game.DragonDungeons.Day != ItemUseCountHelper.CurrentDay())
        {
            role = await CommitGameplayAsync(session, candidate =>
                DragonDungeonHelper.RefreshDay(candidate.Game.DragonDungeons));
            await SendDragonDungeonStateAsync(session, role);
        }
        DragonDungeonAttemptInfo? attempt = role.Game.DragonDungeons.Active;
        if (attempt is null) return;
        if (attempt.InstanceId != role.InstanceId || attempt.SceneId != role.MapId)
        {
            await CleanupDragonDungeonAsync(session);
            return;
        }
        if (attempt.Kind == 73 && session.RoleTimerTicks % 10 == 0)
            await SendDragonSoulMonsterCountsAsync(session, role);
        if (!attempt.Completed && role.Hp > 0 &&
            attempt.ExpiresAt > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
            return;
        if (attempt.Kind == 73)
        {
            bool send;
            // 不同角色各自持账号门，这个集合仍由简短同步锁保护。
            lock (dragonDungeonResultsSent) send = dragonDungeonResultsSent.Add(attempt.Id);
            if (send)
                await SendDragonSoulResultAsync(session, attempt.Index, attempt.Rewards, attempt.Completed,
                    role.Game.DragonDungeons.SoulSweepUnlocked.Contains(attempt.Index) &&
                    HasDragonSoulSweepPrivilege(role));
        }
        await ExitDragonDungeonAsync(session);
    }

    /// <summary>处理原生退出副本请求，返回入场前公开地图，已无效时回到固定主城。</summary>
    /// <param name="session">持账号门的会话。</param><returns>角色保存、实体离场及旧怪清理任务。</returns>
    private async Task ExitDragonDungeonAsync(ClientSession session)
    {
        if (await TryExitAscensionRoadAsync(session)) return;
        if (await TryExitStrongerTreasureAsync(session)) return;
        // 原生退出消息由多个专属副本共用，先交还已结束天劫的准确退出流程。
        if (await TryExitMainlandTrialAsync(session)) return;
        RoleInfo role = roles.Get(session);
        DragonDungeonAttemptInfo? attempt = role.Game.DragonDungeons.Active;
        if (attempt is null && DragonDungeonHelper.IsMap(role.InstanceId, role.MapId) &&
            !DragonDungeonHelper.IsPrivateMap(role.InstanceId, role.MapId))
        {
            // 公共地图的原生退出按钮直接回主城，不伪造个人挑战或消耗次数。
            await TransferDragonDungeonAsync(session, config.GetMap(50003, 7003), null);
            return;
        }
        if (attempt is null || !DragonDungeonHelper.IsPrivateMap(role.InstanceId, role.MapId))
            throw new GameplayException("当前不在可退出的个人副本。");
        SceneInfo target = config.GetMap(50003, 7003);
        if (config.IsOpenMap(attempt.ReturnInstanceId, attempt.ReturnSceneId) &&
            !DragonDungeonHelper.IsPrivateMap(attempt.ReturnInstanceId, attempt.ReturnSceneId) &&
            !MainlandSupportHelper.IsTrialMap(attempt.ReturnInstanceId, attempt.ReturnSceneId) &&
            !ChangeJobMapHelper.IsMap(attempt.ReturnInstanceId, attempt.ReturnSceneId))
        {
            SceneInfo previous = config.GetMap(attempt.ReturnInstanceId, attempt.ReturnSceneId);
            if (previous.HasDefaultBorn) target = previous;
        }
        await TransferDragonDungeonAsync(session, target, candidate =>
        {
            candidate.Game.DragonDungeons.Active = null;
            // 死亡退出按主城复活规则处理；不把角色留在无法复活的失效个人实例。
            if (candidate.Hp <= 0)
            {
                candidate.Hp = candidate.HpMax;
                candidate.Mp = candidate.MpMax;
            }
        });
        await SendDragonDungeonStateAsync(session, roles.Get(session));
    }

    /// <summary>普通切图后或断线清理仅本角色挑战的运行内容，共享场景回调会跳过已移除怪物。</summary>
    /// <param name="session">持账号门的准确会话。</param>
    /// <param name="force">断线、交接和停服时为真；不等待可能反过来等待账号门的怪物任务。</param>
    /// <returns>运行实例清理任务，在线普通离图另提交撤销挑战事实。</returns>
    private async Task CleanupDragonDungeonAsync(ClientSession session, bool force = false)
    {
        RoleInfo? role = roles.Find(session.ActorId);
        DragonDungeonAttemptInfo? attempt = role?.Game.DragonDungeons.Active;
        if (role is null || attempt is null) return;
        if (!force && role.InstanceId == attempt.InstanceId && role.MapId == attempt.SceneId) return;
        await RemoveDragonDungeonRuntimeAsync(role.ActorId, attempt);
        if (!force && !stopping && !session.Superseded)
            await CommitGameplayAsync(session, candidate => candidate.Game.DragonDungeons.Active = null);
        // force保留已存位置和挑战，登录归一化统一回城，不在断线清理额外发数据库事务。
    }

    /// <summary>在账号门到场景门顺序内摘下本角色怪物，不删除公共场景或其他玩家实体。</summary>
    /// <param name="actorId">真实主人。</param><param name="attempt">本次挑战快照。</param>
    /// <returns>本次运行内容清理完成任务。</returns>
    private async Task RemoveDragonDungeonRuntimeAsync(long actorId, DragonDungeonAttemptInfo attempt)
    {
        SemaphoreSlim gate = CombatGate(attempt.InstanceId, attempt.SceneId, actorId);
        await gate.WaitAsync();
        try
        {
            if (monsters.TryRemove((attempt.InstanceId, attempt.SceneId, actorId), out List<MonsterInfo>? list))
                foreach (MonsterInfo monster in list)
                {
                    // 共享场景调度器下个回调看到Removed后跳过该实体，不等待同图其他怪。
                    monster.Removed = true;
                    monster.Combat.Effects.Clear();
                    foreach (GroundItemInfo item in monster.Drops)
                        RemoveGroundItem(item.Uid);
                    monster.Drops.Clear();
                }
        }
        finally { gate.Release(); }
        lock (dragonDungeonResultsSent) dragonDungeonResultsSent.Remove(attempt.Id);
    }

    /// <summary>重新登录不重建已结束在线归属的私有实例，已扣门票及已发奖励保持原事实。</summary>
    /// <param name="role">发布前可修改的登录候选。</param>
    private void NormalizeDragonDungeonLogin(RoleInfo role)
    {
        if (!DragonDungeonHelper.IsPrivateMap(role.InstanceId, role.MapId))
        {
            role.Game.DragonDungeons.Active = null;
            return;
        }
        SceneInfo town = config.GetMap(50003, 7003);
        (int ax, int ay) = DragonDungeonHelper.Anchor(town);
        (int x, int y) = DragonDungeonHelper.Nearest(town, ax, ay);
        role.InstanceId = town.InstanceId; role.MapId = town.SceneId;
        role.X = x; role.Y = y; role.Direction = 0;
        role.Game.DragonDungeons.Active = null;
    }
}
