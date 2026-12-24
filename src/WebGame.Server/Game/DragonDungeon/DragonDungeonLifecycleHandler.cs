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
        UIMessage.SendLogger($"个人副本结束退出 kind={attempt.Kind} index={attempt.Index} " +
            $"完成={attempt.Completed} 血量={role.Hp} 到期={attempt.ExpiresAt}");
        try
        {
            await ExitDragonDungeonAsync(session);
        }
        catch (SaveUncertainException) { throw; }
        catch (Exception ex)
        {
            // 通关后卡在副本里：退出链路上任何前置专属副本判断（渡劫、天劫、静默副本等）
            // 抛错都会让玩家留在个人实例里越点越卡，这里必须兜底直送主城。
            UIMessage.SendLogger($"个人副本退出失败 kind={attempt.Kind} index={attempt.Index}：{ex.Message}");
            try
            {
                await TransferDragonDungeonAsync(session, config.GetMap(50003, 7003), candidate =>
                {
                    candidate.Game.DragonDungeons.Active = null;
                    if (candidate.Hp <= 0)
                    {
                        candidate.Hp = candidate.HpMax;
                        candidate.Mp = candidate.MpMax;
                    }
                });
                await SendDragonDungeonStateAsync(session, roles.Get(session));
            }
            catch (SaveUncertainException) { throw; }
            catch (Exception inner)
            {
                UIMessage.SendLogger($"个人副本兜底回城失败 kind={attempt.Kind} index={attempt.Index}：{inner.Message}");
            }
        }
    }

    /// <summary>处理原生退出副本请求，返回入场前公开地图，已无效时回到固定主城。</summary>
    /// <param name="session">持账号门的会话。</param><returns>角色保存、实体离场及旧怪清理任务。</returns>
    private async Task ExitDragonDungeonAsync(ClientSession session)
    {
        if (await TryExitAscensionRoadAsync(session)) return;
        if (await TryExitStrongerTreasureAsync(session)) return;
        // 剑魂秘境（SilentFb=61）结果窗按钮/退出提示发送原生 C1/4，返回盟重省并清理本轮个人副本。
        if (await TryExitSilentFbAsync(session)) return;
        // 次元矿场（740 MineCC）208001/34001 原生退出（r207）：返回盟重省，保留矿工与矿石背包进度。
        if (await TryExitMineAsync(session)) return;
        // 荡妖除魔镇魔塔（735）原生退出：返回盟重省并清理公共场景当前层 BOSS（CloseTipWin 关闭/玩家主动退出共用 C1/4）。
        if (await TryExitCrossTowerAsync(session)) return;
        // 原生退出消息由多个专属副本共用，先交还已结束天劫的准确退出流程。
        if (await TryExitMainlandTrialAsync(session)) return;
        if (await TryExitSilentFbAsync(session)) return;
        RoleInfo role = roles.Get(session);
        DragonDungeonAttemptInfo? attempt = role.Game.DragonDungeons.Active;
        if (attempt is null && DragonDungeonHelper.IsMap(role.InstanceId, role.MapId) &&
            !DragonDungeonHelper.IsPrivateMap(role.InstanceId, role.MapId))
        {
            // 公共地图的原生退出按钮直接回主城，不伪造个人挑战或消耗次数。
            await TransferDragonDungeonAsync(session, config.GetMap(50003, 7003), null);
            return;
        }
        // 1/4是客户端所有副本共用的退出按钮，不只属于DragonDungeon模块。
        // 普通私有副本（如西游界37001）没有DragonDungeons.Active，旧实现在这里抛错，
        // 客户端只表现为按钮毫无反应；只要当前InstanceConfig明确非公开，就按原生退出回主城。
        if (attempt is null && IsNativeExitDungeon(config.GetMap(role.InstanceId, role.MapId)))
        {
            await TransferDragonDungeonAsync(session, config.GetMap(50003, 7003), candidate =>
            {
                if (candidate.Hp <= 0)
                {
                    candidate.Hp = candidate.HpMax;
                    candidate.Mp = candidate.MpMax;
                }
            });
            return;
        }
        // 走到这里说明客户端显示了退出按钮，但该地图既没有 DragonDungeons.Active，
        // InstanceConfig 又标了 isPublic=1（如万兽荒原、五行地狱等玩法图带自己的进入方式）。
        // 旧实现直接抛「当前不在可退出的个人副本」，玩家点退出只看到错误提示、无法离场。
        // 本地单服统一按原生退出回主城，并顺手清掉可能残留的个人挑战事实。
        await TransferDragonDungeonAsync(session, config.GetMap(50003, 7003), candidate =>
        {
            candidate.Game.DragonDungeons.Active = null;
            if (candidate.Hp <= 0)
            {
                candidate.Hp = candidate.HpMax;
                candidate.Mp = candidate.MpMax;
            }
        });
        await SendDragonDungeonStateAsync(session, roles.Get(session));
    }

    /// <summary>判断当前地图是否是客户端会显示原生退出按钮的私有副本。</summary>
    /// <param name="map">角色当前地图。</param><returns>InstanceConfig明确非公开时为真。</returns>
    private static bool IsNativeExitDungeon(SceneInfo map) =>
        CombatEffectHelper.Number(map.InstanceDefinition, "isPublic") != 1;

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
