using System.Runtime.CompilerServices;
using Google.Protobuf;
using WebGame.Server.AscensionRoadProtocol;

namespace WebGame.Server;

/// <summary>飞升之路真实私有波次、原生阶段同步及所属角色时钟生命周期。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>运行记录以准确连接为键，旧连接清理不能删除重复登录后新连接的挑战。</summary>
    private readonly ConditionalWeakTable<ClientSession, AscensionRoadBattleRuntime> ascensionRoadRuntimes = new();

    /// <summary>保存路线和目标位置后创建在线运行记录；预检查不发布随机候选。</summary>
    /// <param name="session">持账号门的当前会话。</param><param name="roadId">客户端路线编号。</param>
    /// <returns>位置保存、入场与首轮候选通知任务。</returns>
    private async Task EnterAscensionRoadAsync(ClientSession session, int roadId)
    {
        RoleInfo role = roles.Get(session);
        if (role.Hp <= 0 || MainlandTrialIsActive(session) || role.Game.DragonDungeons.Active is not null ||
            role.Game.AscensionRoad.Challenge is not null)
            throw new GameplayException("请先结束当前挑战并保持角色存活。");
        // 预检查完整入口、出生点和怪物资料，避免保存后才发现本层无法创建实体。
        RoleInfo preview = role.Clone();
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        AscensionRoadEntryRequest entry = AscensionRoadHelper.BeginChallenge(preview, config, roadId, now);
        SceneInfo map = config.GetMap(entry.InstanceId, entry.SceneId);
        if (!AscensionRoadHelper.IsMap(config, map.InstanceId, map.SceneId))
            throw new InvalidDataException("飞升之路实例与路线配置不一致。");
        int monsterId = AscensionRoadHelper.MonsterId(config, preview.Game.AscensionRoad.Challenge!);
        _ = AscensionRoadHelper.MonsterHealth(config, monsterId);
        await TransferDragonDungeonAsync(session, map, candidate =>
        {
            if (candidate.Hp <= 0 || candidate.Game.DragonDungeons.Active is not null)
                throw new GameplayException("当前不能进入飞升之路。");
            AscensionRoadHelper.BeginChallenge(candidate, config, roadId, now);
        });
        RoleInfo after = roles.Get(session);
        AscensionRoadChallengeState initial = after.Game.AscensionRoad.Challenge ??
            throw new InvalidOperationException("飞升之路入场未生成挑战事实。");
        ascensionRoadRuntimes.Remove(session);
        ascensionRoadRuntimes.Add(session, new AscensionRoadBattleRuntime { Entry = entry, Initial = initial.Clone() });
        await SendAscensionRoadInfoAsync(session, after);
        await AdvanceAscensionRoadAsync(session);
    }

    /// <summary>要求准确会话仍拥有存活且未到期的路线，禁止离图后补发选择修改旧挑战。</summary>
    /// <param name="session">持账号门的准确会话。</param><returns>当前会话运行记录。</returns>
    private AscensionRoadBattleRuntime RequireAscensionRoadRuntime(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        if (!ascensionRoadRuntimes.TryGetValue(session, out AscensionRoadBattleRuntime? runtime) ||
            role.Game.AscensionRoad.Challenge is not AscensionRoadChallengeState challenge ||
            challenge.StartedAtUnixMilliseconds != runtime.Initial.StartedAtUnixMilliseconds ||
            role.InstanceId != runtime.Entry.InstanceId || role.MapId != runtime.Entry.SceneId ||
            role.Hp <= 0 || DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= challenge.DeadlineUnixMilliseconds)
            throw new GameplayException("当前飞升之路挑战已经结束。");
        return runtime;
    }

    /// <summary>借用所属角色100ms时钟推进准备、候选、八波实体及限时结算，不创建挑战计时器。</summary>
    /// <param name="session">由调用方持账号门的当前会话。</param><returns>本次推进及必要离场任务。</returns>
    private async Task AdvanceAscensionRoadAsync(ClientSession session)
    {
        if (!ascensionRoadRuntimes.TryGetValue(session, out AscensionRoadBattleRuntime? runtime)) return;
        RoleInfo role = roles.Get(session);
        if (role.InstanceId != runtime.Entry.InstanceId || role.MapId != runtime.Entry.SceneId)
        {
            await CleanupAscensionRoadAsync(session);
            return;
        }
        AscensionRoadChallengeState? challenge = role.Game.AscensionRoad.Challenge;
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (challenge is null)
        {
            await FinishAscensionRoadAsync(session, runtime,
                role.Game.AscensionRoad.Progress.GetValueOrDefault(runtime.Entry.RoadId) >= runtime.Entry.Layer);
            return;
        }
        if (challenge.StartedAtUnixMilliseconds != runtime.Initial.StartedAtUnixMilliseconds)
            throw new InvalidOperationException("飞升之路运行归属与保存事实不一致。");
        if (role.Hp <= 0 || now >= challenge.DeadlineUnixMilliseconds)
        {
            await CommitGameplayAsync(session, candidate => AscensionRoadHelper.FailChallenge(candidate, config, now));
            await FinishAscensionRoadAsync(session, runtime, false);
            return;
        }
        if (challenge.CandidateWave != 0 && runtime.CandidateWaveSent != challenge.CandidateWave)
        {
            s2cAscensionRoadCandidates candidates = new() { Wave = challenge.CandidateWave };
            candidates.EnhanceIndexes.AddRange(challenge.CandidateEnhanceIndexes);
            await SendAsync(session, 146, 3, candidates.ToByteArray());
            runtime.CandidateWaveSent = challenge.CandidateWave;
        }
        if (challenge.CandidateWave == 0 && now >= challenge.StartedAtUnixMilliseconds &&
            runtime.SpawnedWave != challenge.Wave)
            await SpawnAscensionRoadWaveAsync(session, runtime, role, challenge);
        int elapsed = checked((int)Math.Max(0, (now - challenge.StartedAtUnixMilliseconds) / 1000));
        int count = challenge.CandidateWave == 0 && runtime.SpawnedWave == challenge.Wave ? 1 : 0;
        string stageKey = $"{challenge.Wave}:{challenge.CandidateWave}:{challenge.EnhanceIndexes.Count}:{elapsed}:{count}";
        if (runtime.StageSent == stageKey) return;
        s2cAscensionRoadStage stage = new()
        {
            RoadId = challenge.RoadId, Layer = challenge.Layer, Wave = challenge.Wave,
            BattleElapsed = elapsed, Sect = challenge.Sect, MonsCnt = count
        };
        stage.EnhanceIndexes.AddRange(challenge.EnhanceIndexes);
        await SendAsync(session, 146, 4, stage.ToByteArray());
        runtime.StageSent = stageKey;
    }

    /// <summary>在角色私有场景按真实六路模板创建当前波；每波一只与最近空格是本服规则。</summary>
    /// <param name="session">已持账号门的主人会话。</param><param name="runtime">本次在线运行记录。</param>
    /// <param name="role">当前已保存角色。</param><param name="challenge">准确波次事实。</param>
    /// <returns>新怪物实体和自身时钟创建完成任务。</returns>
    private async Task SpawnAscensionRoadWaveAsync(ClientSession session, AscensionRoadBattleRuntime runtime,
        RoleInfo role, AscensionRoadChallengeState challenge)
    {
        SemaphoreSlim gate = CombatGate(role.InstanceId, role.MapId, role.ActorId);
        await gate.WaitAsync();
        try
        {
            // 上一波已结算的实体只从当前私有集合摘下，不等待会反向获取账号门的时钟任务。
            RemoveAscensionRoadMonsters(role.ActorId, runtime.Entry);
            SceneInfo map = config.GetMap(role.InstanceId, role.MapId);
            (int ax, int ay) = DragonDungeonHelper.Anchor(map);
            (int x, int y) = DragonDungeonHelper.Nearest(map, ax, ay, [(role.X, role.Y)]);
            int id = AscensionRoadHelper.MonsterId(config, challenge);
            decimal hp = AscensionRoadHelper.MonsterHealth(config, id);
            MonsterSpawn spawn = new(id, x, y, 0)
            {
                Key = AscensionRoadHelper.SpawnKey(challenge), Source = "AscensionRoadConfig/MonstersConfig",
                SourceKind = "local-ascension-wave", RespawnSeconds = 0
            };
            MonsterInfo monster = new()
            {
                Handle = Interlocked.Increment(ref nextMonsterHandle), InstanceId = role.InstanceId,
                SceneId = role.MapId, SceneOwnerActorId = role.ActorId, Spawn = spawn, HomeSpawn = spawn,
                StableIndex = 1, HpMax = hp, Hp = hp
            };
            monsters[(role.InstanceId, role.MapId, role.ActorId)] = [monster];
            StartMonsterTimer(monster);
            runtime.SpawnedWave = challenge.Wave;
            await SendAsync(session, 0, 4, MonsterState(monster));
            // 新波次的完整快照替换上波墓碑，沿用个人场景归属避免广播给其他挑战者。
            QueueSwordWallSceneEvent(monster, 1, 93,
                SceneBossStatePacket(monster.InstanceId, monster.SceneId, [monster]), null);
        }
        finally
        {
            gate.Release();
            await FlushSwordWallEventsAsync();
        }
    }

    /// <summary>在统一怪物死亡候选内推进波次和末波首通，奖励与击杀键同次保存。</summary>
    /// <param name="candidate">实际归属角色的保存候选。</param><param name="monster">准确死亡实体。</param>
    private void ApplyAscensionRoadMonsterKill(RoleInfo candidate, MonsterInfo monster)
    {
        if (!AscensionRoadHelper.IsMap(config, monster.InstanceId, monster.SceneId)) return;
        AscensionRoadChallengeState? challenge = candidate.Game.AscensionRoad.Challenge;
        if (monster.SceneOwnerActorId != candidate.ActorId || candidate.InstanceId != monster.InstanceId ||
            candidate.MapId != monster.SceneId || challenge is null)
            throw new GameplayException("飞升之路怪物不属于当前挑战。");
        AscensionRoadHelper.MonsterKilled(candidate, config, monster.Spawn.Key);
    }

    /// <summary>原生1/4退出复用准确路线记录；主动退出和死亡超时共用一次失败事实。</summary>
    /// <param name="session">持账号门的当前会话。</param><returns>当前属于飞升挑战时为真。</returns>
    private async Task<bool> TryExitAscensionRoadAsync(ClientSession session)
    {
        if (!ascensionRoadRuntimes.TryGetValue(session, out AscensionRoadBattleRuntime? runtime)) return false;
        RoleInfo role = roles.Get(session);
        if (role.Game.AscensionRoad.Challenge is not null)
            await CommitGameplayAsync(session, candidate => AscensionRoadHelper.FailChallenge(candidate, config,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        await FinishAscensionRoadAsync(session, runtime,
            roles.Get(session).Game.AscensionRoad.Progress.GetValueOrDefault(runtime.Entry.RoadId) >= runtime.Entry.Layer);
        return true;
    }

    /// <summary>通知准确结果并回到原公共地图；保存失败保留运行记录，后续时钟可重试。</summary>
    /// <param name="session">持账号门的会话。</param><param name="runtime">已完成运行记录。</param>
    /// <param name="success">当前层真实进度是否已提交。</param><returns>结果通知和回图保存完成任务。</returns>
    private async Task FinishAscensionRoadAsync(ClientSession session, AscensionRoadBattleRuntime runtime, bool success)
    {
        RoleInfo role = roles.Get(session);
        if (!runtime.ResultSent)
        {
            s2cAscensionRoadResult result = new()
            {
                Success = success, RoadId = runtime.Entry.RoadId, Layer = runtime.Entry.Layer,
                Cd = AscensionRoadHelper.CooldownSeconds(role, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),
                BattleElapsed = checked((int)Math.Clamp(
                    (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - runtime.Initial.StartedAtUnixMilliseconds) / 1000,
                    0, runtime.Entry.TimeLimitSeconds))
            };
            await SendAsync(session, 146, 5, result.ToByteArray());
            runtime.ResultSent = true;
        }
        SceneInfo target = config.GetMap(50003, 7003);
        int previousInstance = runtime.Initial.ReturnInstanceId, previousScene = runtime.Initial.ReturnSceneId;
        if (config.IsOpenMap(previousInstance, previousScene) &&
            !AscensionRoadHelper.IsMap(config, previousInstance, previousScene) &&
            !DragonDungeonHelper.IsPrivateMap(previousInstance, previousScene) &&
            !MainlandSupportHelper.IsTrialMap(previousInstance, previousScene) &&
            !ChangeJobMapHelper.IsMap(previousInstance, previousScene))
        {
            SceneInfo previous = config.GetMap(previousInstance, previousScene);
            if (previous.HasDefaultBorn) target = previous;
        }
        await TransferDragonDungeonAsync(session, target, candidate =>
        {
            candidate.Game.AscensionRoad.Challenge = null;
            if (candidate.Hp <= 0)
            {
                candidate.Hp = candidate.HpMax;
                candidate.Mp = candidate.MpMax;
            }
        });
        await CleanupAscensionRoadAsync(session, force: true);
        await SendAscensionRoadInfoAsync(session, roles.Get(session));
    }

    /// <summary>离图计失败；断线、交接和停服仅清运行实例，登录归一化消费仍在途的挑战事实。</summary>
    /// <param name="session">准确会话。</param><param name="force">生命周期终止时为真，不额外执行保存。</param>
    /// <returns>私有怪物与会话记录清理任务。</returns>
    private async Task CleanupAscensionRoadAsync(ClientSession session, bool force = false)
    {
        if (!ascensionRoadRuntimes.TryGetValue(session, out AscensionRoadBattleRuntime? runtime)) return;
        RoleInfo? role = roles.Find(session.ActorId);
        if (!force && role is not null &&
            role.InstanceId == runtime.Entry.InstanceId && role.MapId == runtime.Entry.SceneId) return;
        if (!force && role?.Game.AscensionRoad.Challenge is not null && !stopping && !session.Superseded)
            await CommitGameplayAsync(session, candidate => AscensionRoadHelper.FailChallenge(candidate, config,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        SemaphoreSlim gate = CombatGate(runtime.Entry.InstanceId, runtime.Entry.SceneId, session.ActorId);
        await gate.WaitAsync();
        try { RemoveAscensionRoadMonsters(session.ActorId, runtime.Entry); }
        finally { gate.Release(); }
        ascensionRoadRuntimes.Remove(session);
        ascensionRoadPulses.Remove(session);
    }

    /// <summary>已持场景门时摘除本角色当前路线怪物，绝不等待在途怪物回调。</summary>
    /// <param name="actorId">准确场景归属。</param><param name="entry">需要清理的准确副本与场景。</param>
    private void RemoveAscensionRoadMonsters(long actorId, AscensionRoadEntryRequest entry)
    {
        if (!monsters.TryRemove((entry.InstanceId, entry.SceneId, actorId), out List<MonsterInfo>? list)) return;
        foreach (MonsterInfo monster in list)
        {
            monster.Removed = true;
            monster.Combat.Effects.Clear();
            foreach (GroundItemInfo drop in monster.Drops) RemoveGroundItem(drop.Uid);
            monster.Drops.Clear();
        }
    }

    /// <summary>重登不恢复旧连接战斗；失败冷却与回城位置同候选进入原登录保存链。</summary>
    /// <param name="role">尚未发布的登录候选。</param>
    private void NormalizeAscensionRoadLogin(RoleInfo role)
    {
        if (role.Game.AscensionRoad.Challenge is not null)
            AscensionRoadHelper.FailChallenge(role, config, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        AscensionRoadHelper.RefreshDay(role);
        if (!AscensionRoadHelper.IsMap(config, role.InstanceId, role.MapId)) return;
        SceneInfo town = config.GetMap(50003, 7003);
        (int ax, int ay) = DragonDungeonHelper.Anchor(town);
        (int x, int y) = DragonDungeonHelper.Nearest(town, ax, ay);
        role.InstanceId = town.InstanceId; role.MapId = town.SceneId;
        role.X = x; role.Y = y; role.Direction = 0;
        if (role.Hp <= 0) { role.Hp = role.HpMax; role.Mp = role.MpMax; }
    }
}
