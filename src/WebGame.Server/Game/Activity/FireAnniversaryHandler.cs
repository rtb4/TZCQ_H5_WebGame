using System.Collections.Concurrent;

namespace WebGame.Server;

/// <summary>岁典夺宝（副本30000）运行时生命周期、击杀奖励与只读诊断。</summary>
public sealed partial class NetworkEngine
{
    // 本进程已确认的岁典夺宝击杀次数与奖池发放次数，仅用于本地诊断，不参与奖励判定。
    private readonly ConcurrentDictionary<string, int> fireAnniversaryKillCounts = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> fireAnniversaryPoolCounts = new(StringComparer.Ordinal);
    // 岁典夺宝跨场次事件丢弃计数：排队事件所属场次 epoch 与当前场次不一致时不再广播（仅诊断）。
    private long reliveStaleEventDrops;

    /// <summary>记录一次岁典夺宝旧场次排队事件因场次重建而被丢弃，供并发重置时序诊断。</summary>
    internal void IncrementReliveStaleEventDrops() =>
        Interlocked.Increment(ref reliveStaleEventDrops);

    /// <summary>读取本进程累计丢弃的岁典夺宝旧场次事件数。</summary>
    internal long ReliveStaleEventDrops => Interlocked.Read(ref reliveStaleEventDrops);

    /// <summary>在真实死亡事务中发放 BOSS 奖励并累计当日击杀次数。</summary>
    /// <param name="candidate">本次击杀归属角色候选。</param><param name="monster">刚确认死亡的 BOSS 实例。</param>
    private void ApplyFireAnniversaryMonsterKill(RoleInfo candidate, MonsterInfo monster)
    {
        if (!FireAnniversaryHelper.IsMap(monster.InstanceId, monster.SceneId) ||
            !FireAnniversaryHelper.IsBoss(monster.Spawn.MonsterId))
            return;
        if (monster.SceneOwnerActorId != 0 && monster.SceneOwnerActorId != candidate.ActorId)
            throw new GameplayException("不能结算其他角色的岁典夺宝副本。");
        List<RewardInfo> rewards = FireAnniversaryHelper.Rewards(config, monster.Spawn.MonsterId);
        if (rewards.Count > 0)
            RewardHelper.Apply(candidate, config, rewards);
        // 击杀计数与每日首杀奖池统一使用 ReliveSysFbHelper.Now() 的 UTC+8 业务日，避免跨零点两次取日不一致。
        string day = ReliveSysFbHelper.BusinessDay(ReliveSysFbHelper.Now());
        string dayKey = $"fire-anniversary:kill:{day}:{monster.Spawn.MonsterId}";
        candidate.Game.Counters[dayKey] = checked(candidate.Game.Counters.GetValueOrDefault(dayKey) + 1);
        fireAnniversaryKillCounts.AddOrUpdate(dayKey, 1, (_, count) => checked(count + 1));
        // 击杀万寿大金龟时按每日每角色首杀追加 ReliveSysFbBase.reward 16 项奖池；其余 BOSS 仅发模板 award。
        if (ReliveSysFbHelper.ApplyKillReward(candidate, config,
                monster.InstanceId, monster.SceneId, monster.Spawn.MonsterId, day))
        {
            string poolKey = $"fire-anniversary:pool:{day}:{monster.Spawn.MonsterId}";
            candidate.Game.Counters[poolKey] = checked(candidate.Game.Counters.GetValueOrDefault(poolKey) + 1);
            fireAnniversaryPoolCounts.AddOrUpdate(poolKey, 1, (_, count) => checked(count + 1));
            UIMessage.SendLogger($"岁典夺宝奖池：角色{candidate.ActorId} 每日首杀万寿大金龟，发放 ReliveSysFbBase.reward " +
                $"{ReliveSysFbHelper.Rewards(config).Length} 项奖励。");
        }
        UIMessage.SendLogger($"岁典夺宝击杀：角色{candidate.ActorId} 击杀 BOSS {monster.Spawn.MonsterId}，" +
            $"直接发放 {rewards.Count} 项物品奖励。");
    }

    /// <summary>
    /// 在所属角色秒回调中检查岁典夺宝开放窗口关闭或 ReliveSysFbBase.fbTime 到期，
    /// 命中后强制传回盟重省 50003/7003 并触发本场清理，不创建额外副本 Timer。
    /// </summary>
    /// <param name="session">已持账号门的在线会话。</param>
    /// <returns>强制离场及清理完成的任务。</returns>
    private async Task AdvanceReliveSysFbAsync(ClientSession session)
    {
        RoleInfo role = roles.Peek(session);
        if (!ReliveSysFbHelper.IsMap(role.InstanceId, role.MapId)) return;
        if (session.RoleTimerTicks % 10 != 0) return;
        DateTimeOffset now = ReliveSysFbHelper.Now();
        if (!ReliveSysFbHelper.TryForceLeaveReason(config, role, now, out string reason, out _)) return;
        long actorId = role.ActorId;
        SceneInfo town = config.GetMap(50003, 7003);
        await TransferDragonDungeonAsync(session, town, candidate =>
        {
            ReliveSysFbHelper.ClearEntry(candidate);
            // 死亡状态在副本到期时按主城复活规则恢复血蓝，避免留在失效场景。
            if (candidate.Hp <= 0)
            {
                candidate.Hp = candidate.HpMax;
                candidate.Mp = candidate.MpMax;
            }
        }, ReliveSysFbTownLanding(town));
        UIMessage.SendLogger($"岁典夺宝强制离场：角色{actorId} 已返回盟重省（{reason}）。");
    }

    /// <summary>登录归一化：处于岁典夺宝且已关窗或副本时限到期时回盟重省并清除进入标记。</summary>
    /// <param name="role">发布前可修改的登录候选。</param>
    private void NormalizeReliveSysFbLogin(RoleInfo role)
    {
        if (!ReliveSysFbHelper.IsMap(role.InstanceId, role.MapId)) return;
        DateTimeOffset now = ReliveSysFbHelper.Now();
        if (ReliveSysFbHelper.IsOpen(config, now) &&
            !ReliveSysFbHelper.TryForceLeaveReason(config, role, now, out _, out _))
            return;
        SceneInfo town = config.GetMap(50003, 7003);
        (int x, int y) = ReliveSysFbTownLanding(town);
        role.InstanceId = town.InstanceId;
        role.MapId = town.SceneId;
        role.X = x;
        role.Y = y;
        role.Direction = 0;
        ReliveSysFbHelper.ClearEntry(role);
    }

    /// <summary>取盟重省建角出生点 born1 (330,332) 作为岁典夺宝强制离场的固定回城落点。</summary>
    /// <param name="town">50003/7003 盟重省场景。</param>
    /// <returns>可通行的回城坐标；主城 born0 不可通行时不再以地图中心近似。</returns>
    private (int X, int Y) ReliveSysFbTownLanding(SceneInfo town)
    {
        if (town.InstanceId == config.InstanceId && town.SceneId == config.SceneId &&
            town.IsWalkable(config.BornX, config.BornY))
            return (config.BornX, config.BornY);
        return town.HasDefaultBorn && town.IsWalkable(town.BornX, town.BornY)
            ? (town.BornX, town.BornY)
            : DragonDungeonHelper.Nearest(town, town.Columns / 2, town.Rows / 2);
    }

    /// <summary>读取岁典夺宝当前场景怪物及本进程击杀计数，供本地只读诊断接口验证。</summary>
    /// <returns>可序列化的匿名诊断对象。</returns>
    internal object GetFireAnniversaryRuntimeView()
    {
        (int InstanceId, int SceneId, long OwnerActorId) key =
            (FireAnniversaryHelper.MapId, FireAnniversaryHelper.MapId, 0);
        object[] active = monsters.TryGetValue(key, out List<MonsterInfo>? list)
            ? list.Select(monster => (object)new
            {
                handle = monster.Handle,
                monsterId = monster.Spawn.MonsterId,
                x = monster.HomeSpawn.X,
                y = monster.HomeSpawn.Y,
                hp = (double)(monster.Hp > 0 ? monster.Hp : 0),
                hpMax = (double)monster.HpMax,
                dead = monster.Hp <= 0,
                respawnSeconds = monster.HomeSpawn.RespawnSeconds,
                removed = monster.Removed
            }).ToArray()
            : [];
        Dictionary<string, int> kills = fireAnniversaryKillCounts
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        Dictionary<string, int> poolGrants = fireAnniversaryPoolCounts
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        SceneState group = SceneGroup(FireAnniversaryHelper.MapId, FireAnniversaryHelper.MapId, 0);
        ClientSession[] members = group.Members.Values
            .Where(item => item.Ready && !item.Superseded).ToArray();
        return new
        {
            activeCount = active.Length,
            monsters = active,
            kills,
            rewardPoolGrants = poolGrants,
            scene = new
            {
                initialized = group.ReliveSceneInitialized,
                resetPending = group.ReliveResetPending,
                epoch = group.ReliveSceneEpoch,
                resetCount = group.ReliveSceneResetCount,
                cleanupCount = group.ReliveSceneCleanupCount,
                staleEventDrops = ReliveStaleEventDrops,
                members = members.Length,
                memberActorIds = members.Select(item => item.ActorId).OrderBy(id => id).ToArray(),
                hasMonsterList = monsters.ContainsKey(key),
                tombstoneReviveAtUnix = group.ReliveTombstoneReviveAtUnix
            }
        };
    }
}
