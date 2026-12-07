namespace WebGame.Server;

/// <summary>以角色100ms时钟推进资格到期和私有实体清理，不创建玩法计时器。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>检查UTC秒截止和跨日次数同步；死亡仍保留资格以便原生原地复活。</summary>
    /// <param name="session">持账号门的准确连接。</param><returns>到期退出或同步任务。</returns>
    private async Task AdvanceStrongerTreasureAsync(ClientSession session)
    {
        await AdvanceStrongerWorldAsync(session);
        // 世界地图到期可能已切换场景，重新只读最新权威引用后再做展示与地图判定。
        RoleInfo role = roles.Peek(session);
        await SendStrongerTreasurePresentationAsync(session, role);
        if (strongerTreasureDays.GetValueOrDefault(session) != ItemUseCountHelper.CurrentDay())
            await SendStrongerTreasureStateAsync(session, role);
        if (!StrongerTreasureMapHelper.IsRecommendedFairylandMap(config, role.InstanceId, role.MapId)) return;
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (StrongerTreasureMapHelper.Deadline(role, role.MapId, now) <= now)
            await TryExitStrongerTreasureAsync(session);
    }

    /// <summary>复用原生1/4退出且一律回主城，个人禁地不返回UI明确禁止返回的轮回二层。</summary>
    /// <param name="session">持账号门的连接。</param><returns>是否接管了本批地图退出。</returns>
    private async Task<bool> TryExitStrongerTreasureAsync(ClientSession session)
    {
        if (await TryExitStrongerWorldAsync(session)) return true;
        RoleInfo before = roles.Get(session);
        if (!StrongerTreasureMapHelper.IsRecommendedFairylandMap(config, before.InstanceId, before.MapId))
            return false;
        await TransferDragonDungeonAsync(session, config.GetMap(50003, 7003), candidate =>
        {
            StrongerTreasureMapHelper.ClearActive(candidate);
            if (candidate.Hp <= 0)
            {
                candidate.Hp = candidate.HpMax;
                candidate.Mp = candidate.MpMax;
            }
        });
        if (StrongerTreasureMapHelper.IsPrivateMap(before.InstanceId, before.MapId))
            await RemoveStrongerTreasureRuntimeAsync(before.ActorId, before.InstanceId, before.MapId);
        await SendStrongerTreasureStateAsync(session, roles.Get(session));
        return true;
    }

    /// <summary>普通切图和断线时清理准确私人实体，公共怪物仍由自身时钟推进。</summary>
    /// <param name="session">当前会话。</param><param name="force">下线交接停服仅清运行内容。</param>
    /// <returns>私有实体停止及必要的在线事实撤销任务。</returns>
    private async Task CleanupStrongerTreasureAsync(ClientSession session, bool force = false)
    {
        await CleanupStrongerWorldAsync(session, force);
        RoleInfo? role = roles.Find(session.ActorId);
        if (force)
        {
            strongerTreasureDays.TryRemove(session, out _);
            strongerTreasurePresentation.TryRemove(session, out _);
        }
        if (role is null) return;
        int active = role.Game.Counters.GetValueOrDefault(StrongerTreasureMapHelper.Prefix + "active-map");
        if (active is < 52001 or > 52012) return;
        if (!force && role.InstanceId == active && role.MapId == active) return;
        if (StrongerTreasureMapHelper.IsPrivateMap(active, active))
            await RemoveStrongerTreasureRuntimeAsync(role.ActorId, active, active);
        if (!force && !stopping && !session.Superseded)
            await CommitGameplayAsync(session, StrongerTreasureMapHelper.ClearActive);
    }

    /// <summary>只摘除当前角色的单人图；不在账号门中等待可能反向申请账号门的怪物任务。</summary>
    /// <param name="actorId">准确主人。</param><param name="instanceId">旧副本。</param>
    /// <param name="sceneId">旧地图。</param><returns>场景内运行对象清理任务。</returns>
    private async Task RemoveStrongerTreasureRuntimeAsync(long actorId, int instanceId, int sceneId)
    {
        SemaphoreSlim gate = CombatGate(instanceId, sceneId, actorId);
        await gate.WaitAsync();
        try
        {
            if (!monsters.TryRemove((instanceId, sceneId, actorId), out List<MonsterInfo>? list)) return;
            foreach (MonsterInfo monster in list)
            {
                // 当前代次已离场；掉落和效果不能泄漏给下次创建的同模板实体。
                monster.Removed = true;
                monster.Combat.Effects.Clear();
                foreach (GroundItemInfo drop in monster.Drops) RemoveGroundItem(drop.Uid);
                monster.Drops.Clear();
            }
        }
        finally { gate.Release(); }
    }

    /// <summary>重新登录清除上次在线私人实体归属，未到期的公共资格可继续恢复。</summary>
    /// <param name="role">尚未发布的登录候选。</param>
    private void NormalizeStrongerTreasureLogin(RoleInfo role)
    {
        NormalizeStrongerWorldLogin(role);
        if (!StrongerTreasureMapHelper.IsRecommendedFairylandMap(config, role.InstanceId, role.MapId))
        {
            StrongerTreasureMapHelper.ClearActive(role);
            return;
        }
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (!StrongerTreasureMapHelper.IsPrivateMap(role.InstanceId, role.MapId) &&
            StrongerTreasureMapHelper.Deadline(role, role.MapId, now) > now) return;
        SceneInfo town = config.GetMap(50003, 7003);
        (int ax, int ay) = StrongerTreasureMapHelper.Anchor(town);
        (int x, int y) = StrongerTreasureMapHelper.Nearest(town, ax, ay);
        role.InstanceId = town.InstanceId;
        role.MapId = town.SceneId;
        role.X = x; role.Y = y; role.Direction = 0;
        StrongerTreasureMapHelper.ClearActive(role);
    }
}
