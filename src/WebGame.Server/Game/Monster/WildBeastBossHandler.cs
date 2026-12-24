namespace WebGame.Server;

/// <summary>
/// 万兽荒原倍率秘境（31001/31002/31003，对应万兽秘卷10/40/100倍）的 BOSS 生命周期。
/// 原服这三张图是一次性秘境：进去打掉 BOSS 就退出，下次再进立刻又是满血 BOSS。
/// 抓包目录里这三只 BOSS（410101/410102/410103）因“缺刷新坐标、专属副本生命周期未接通”被整条禁用，
/// 服务端不补种，玩家用秘卷进去只能看见地板；补种后又只会按重生周期回血，
/// 与“只要进入这个地图就刷”的原服口径不符，所以进图时强制刷新一次本图 BOSS。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>万兽荒原三档倍率秘境，BOSS 分别是 410101/410102/410103。</summary>
    private static readonly int[] WildBeastBossInstances = [31001, 31002, 31003];

    /// <summary>是否为万兽荒原倍率秘境。</summary>
    /// <param name="instanceId">副本号。</param>
    /// <returns>属于三档倍率秘境时返回 true。</returns>
    private static bool IsWildBeastBossMap(int instanceId) => WildBeastBossInstances.Contains(instanceId);

    /// <summary>
    /// 进图即刷新本图 BOSS：只在本场景内把已死亡/待重生的 BOSS 复活成满血新一世代，
    /// 并广播 0/4 让在场客户端重建实体。正在结算（Reserved）的 BOSS 不动，避免吞掉未确认的掉落。
    /// </summary>
    /// <param name="role">权威角色快照，决定副本与场景。</param>
    /// <returns>刷新与广播完成的任务。</returns>
    private async Task RefreshWildBeastBossAsync(RoleInfo role)
    {
        if (!IsWildBeastBossMap(role.InstanceId))
            return;
        long ownerActorId = SceneOwnerActorId(role);
        if (!monsters.TryGetValue((role.InstanceId, role.MapId, ownerActorId), out List<MonsterInfo>? list) ||
            !config.TryEntry("InstanceConfig", role.InstanceId,
                out System.Text.Json.JsonElement conf) ||
            !conf.TryGetProperty("minMapShowIds", out System.Text.Json.JsonElement ids) ||
            ids.ValueKind != System.Text.Json.JsonValueKind.Array)
            return;
        HashSet<int> bossIds = [.. ids.EnumerateArray().Select(value => value.GetInt32())];
        long now = Environment.TickCount64;
        foreach (MonsterInfo monster in list)
        {
            if (!bossIds.Contains(monster.Spawn.MonsterId) || monster.Reserved)
                continue;
            if (monster.Hp > 0 && !monster.Removed && monster.Generation > 0)
                continue;
            bool wasDead = monster.Hp <= 0;
            monster.Generation = checked(monster.Generation + 1);
            monster.Spawn = monster.HomeSpawn;
            monster.Combat.Effects.Clear();
            monster.Combat.ShieldSlows.Clear();
            monster.HasCombatEffects = false;
            monster.HpMax = MonsterHelper.SpawnHp(config, monster.InstanceId, monster.SceneId,
                monster.Spawn.MonsterId);
            monster.Hp = monster.HpMax;
            monster.RespawnAt = 0;
            monster.TargetActorId = 0;
            monster.TargetAccountId = 0;
            monster.TargetEntityHandle = 0;
            monster.Removed = false;
            ResetMonsterAoi(monster);
            monster.NextMoveAt = checked(now + 1000);
            await BroadcastCombatAsync(monster.InstanceId, monster.SceneId, 0, 4,
                MonsterState(monster), null, monster.SceneOwnerActorId);
            UIMessage.SendLogger($"万兽荒原：进图刷新BOSS {monster.Spawn.MonsterId}@副本{monster.InstanceId}" +
                $"（{monster.Spawn.X},{monster.Spawn.Y}），此前{(wasDead ? "已死亡" : "在复活等待")}。");
        }
    }
}
