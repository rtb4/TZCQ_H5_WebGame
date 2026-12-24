using Google.Protobuf;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>从服务端真实实体和领取事实构造原生副本查询及结算。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>场景门内复制的查询值；编码时不再访问可变怪物生命和仇恨字段。</summary>
    /// <param name="Spawn">不可变刷新点及当前坐标。</param><param name="Hp">查询时生命。</param>
    /// <param name="HpMax">查询时生命上限。</param><param name="RespawnAt">单调复生截止毫秒。</param>
    /// <param name="Belong">查询时有效仇恨角色名。</param>
    private sealed record DragonMonsterQueryInfo(MonsterSpawn Spawn, decimal Hp, decimal HpMax,
        long RespawnAt, string Belong);

    /// <summary>按普通、精英及法象的共同目录返回每个公共场景的真实存活数量，不授予入场资格。</summary>
    /// <param name="session">持账号门的会话。</param><param name="body">目录类型与准确档位两个int。</param>
    /// <returns>包含配置中全部场景的原生S32/57状态。</returns>
    private async Task QueryNewLeadBossListAsync(ClientSession session, byte[] body)
    {
        (int type, int index) = DragonTwoInts(body);
        if (type is not (1 or 2 or 3) ||
            !config.TryEntry("NewLeadBossConfig", type, out JsonElement directory) ||
            !directory.TryGetProperty(index.ToString(System.Globalization.CultureInfo.InvariantCulture), out JsonElement entry))
            throw new GameplayException("BOSS查询类型或档位无效。");
        HashSet<int> bossIds = entry.GetProperty("bossId").EnumerateArray().Select(value => value.GetInt32()).ToHashSet();
        // 配置scene首项是场景号、次项是副本号；剑气长城两者不同，不能沿用法象的同号假设。
        var scenes = entry.GetProperty("scene").EnumerateArray()
            .Select(value => (Scene: value[0].GetInt32(), Instance: value[1].GetInt32())).Distinct().ToArray();
        using GameByteWriter writer = new();
        writer.Int(type); writer.Int(index); writer.Int(scenes.Length);
        foreach (var scene in scenes)
        {
            SceneInfo map = config.GetMap(scene.Instance, scene.Scene);
            IReadOnlyList<MonsterSpawn> configuredSpawns = type == 3
                ? DragonDungeonHelper.Spawns(config, scene.Instance, scene.Scene, 0, null)
                : type == 1 && MonsterWarrantHelper.IsMap(config, map)
                    ? MonsterWarrantHelper.Spawns(config, map) : map.Spawns;
            SemaphoreSlim gate = CombatGate(scene.Instance, scene.Scene);
            await gate.WaitAsync();
            try
            {
                // 目录查询不能为36张未进入地图启动怪物计时器；未激活场景按真实刷新配置汇总初始数量。
                if (!monsters.TryGetValue((scene.Instance, scene.Scene, 0), out List<MonsterInfo>? active))
                {
                    int configuredAlive = configuredSpawns.Where(spawn => bossIds.Contains(spawn.MonsterId))
                        .Sum(spawn => spawn.Count);
                    writer.Int(scene.Scene); writer.Int(scene.Instance); writer.Int(configuredAlive);
                    continue;
                }
                // 已激活场景只读取当前实体生命，不重建实例或按奖励预览推造数量。
                int alive = active.Count(monster => !monster.Removed && monster.Hp > 0 &&
                    bossIds.Contains(monster.Spawn.MonsterId));
                writer.Int(scene.Scene); writer.Int(scene.Instance); writer.Int(alive);
            }
            finally { gate.Release(); }
        }
        // 账号门到场景门的顺序不变；所有场景门释放后才发个人查询包。
        await SendAsync(session, 32, 57, writer.ToArray());
    }

    /// <summary>查询一个准确地图的BOSS血量与复生时间，不读取其他个人副本的实体。</summary>
    /// <param name="session">持账号门的会话。</param><param name="body">fbId与sceneId。</param>
    /// <returns>客户端S1/93复生快照。</returns>
    private async Task QueryDragonBossReviveAsync(ClientSession session, byte[] body)
    {
        (int fbId, int sceneId) = DragonTwoInts(body);
        List<DragonMonsterQueryInfo> list = (await DragonMonsterSnapshotAsync(roles.Get(session), fbId, sceneId))
            .Where(monster => IsBossMonster(monster.Spawn.MonsterId)).ToList();
        using GameByteWriter writer = new();
        writer.Int(fbId); writer.Int(sceneId); writer.Int(list.Count);
        long now = Environment.TickCount64;
        foreach (DragonMonsterQueryInfo monster in list)
        {
            writer.Int(monster.Spawn.MonsterId); writer.Int(monster.Spawn.X); writer.Int(monster.Spawn.Y);
            writer.Int(monster.HpMax > 0 ? (int)Math.Clamp(decimal.Ceiling(monster.Hp * 100 / monster.HpMax), 0, 100) : 0);
            // 原客户端按秒截止显示；单调运行截止仅在出包时换算为Unix秒。
            writer.Double(monster.RespawnAt == 0 ? 0 :
                DateTimeOffset.UtcNow.ToUnixTimeSeconds() + Math.Max(0, monster.RespawnAt - now) / 1000d);
            writer.Int(DragonSpawnIndex(monster.Spawn.Key));
        }
        await SendAsync(session, 1, 93, writer.ToArray());
    }

    /// <summary>返回天穹列表每种怪物类型的实际存活数量。</summary>
    /// <param name="session">持账号门的会话。</param><param name="body">准确副本与场景。</param>
    /// <returns>S1/155查询通知。</returns>
    private async Task QueryDragonMonsterCountsAsync(ClientSession session, byte[] body)
    {
        (int fbId, int sceneId) = DragonTwoInts(body);
        // 修罗龙渊/阴阳龙庭/淬神龙城/镇狱龙殿/创世域/灭界域不是火龙副本，旧逻辑会回空包，
        // 面板的「存活 x/4」恒为 0；这里按真实实体或本图刷新点统计每种怪物类型的存活数。
        if (HighlandBossFamilyHelper.IsMap(fbId) && config.IsOpenMap(fbId, sceneId))
        {
            await SendHighlandFamilyMonsterCountsAsync(session, fbId, sceneId);
            return;
        }
        // 圣体遗迹(26701~26708)、世界地图等公共图同样发S1/155；旧逻辑落到火龙快照直接返回空，
        // 面板的「本服存活/跨服存活」恒为0。公共图按真实实体或本图刷新点统计每种类型的存活数。
        if (!DragonDungeonHelper.IsMap(fbId, sceneId))
        {
            await SendPublicMapMonsterCountsAsync(session, fbId, sceneId);
            return;
        }
        List<DragonMonsterQueryInfo> list = await DragonMonsterSnapshotAsync(roles.Get(session), fbId, sceneId);
        var groups = list.Where(value => value.Hp > 0).GroupBy(value =>
            config.Entry("MonstersConfig", value.Spawn.MonsterId)
                .GetProperty("type").GetInt32()).OrderBy(value => value.Key).ToArray();
        using GameByteWriter writer = new();
        writer.Int(fbId); writer.Int(sceneId); writer.Int(groups.Length);
        foreach (var group in groups) { writer.Int(group.Key); writer.Int(group.Count()); }
        await SendAsync(session, 1, 155, writer.ToArray());
    }

    /// <summary>统计公共场景每种怪物类型的存活数量，供圣体遗迹等面板的「本服/跨服存活」显示。</summary>
    /// <param name="session">持账号门的会话。</param><param name="fbId">副本号。</param><param name="sceneId">场景号。</param>
    /// <returns>原生S1/155通知。</returns>
    private async Task SendPublicMapMonsterCountsAsync(ClientSession session, int fbId, int sceneId)
    {
        Dictionary<int, int> counts = [];
        if (config.IsOpenMap(fbId, sceneId))
        {
            SceneInfo map = config.GetMap(fbId, sceneId);
            SemaphoreSlim gate = CombatGate(fbId, sceneId);
            await gate.WaitAsync();
            try
            {
                if (monsters.TryGetValue((fbId, sceneId, 0), out List<MonsterInfo>? active))
                {
                    // 场景已建实体：只数还活着、未被移除的。
                    foreach (MonsterInfo monster in active)
                    {
                        if (monster.Removed || monster.Hp <= 0) continue;
                        int type = MonsterType(monster.Spawn.MonsterId);
                        counts[type] = counts.GetValueOrDefault(type) + 1;
                    }
                }
                else
                {
                    // 还没人进图：按刷新点展开后的初始数量回包，与真正建实体共用同一份 MonsterSpawns。
                    foreach (MonsterSpawn spawn in MonsterSpawns(fbId, sceneId, 0, map))
                    {
                        int type = MonsterType(spawn.MonsterId);
                        counts[type] = counts.GetValueOrDefault(type) + Math.Max(1, spawn.Count);
                    }
                }
            }
            finally { gate.Release(); }
        }
        using GameByteWriter writer = new();
        writer.Int(fbId); writer.Int(sceneId); writer.Int(counts.Count);
        foreach ((int type, int count) in counts.OrderBy(value => value.Key))
        {
            writer.Int(type); writer.Int(count);
        }
        await SendAsync(session, 1, 155, writer.ToArray());
    }

    /// <summary>统计六族BOSS挑战图每种怪物类型的存活数量，未激活场景按本图刷新点汇总。</summary>
    /// <remarks>
    /// 客户端 postMonsterTypeNum 按「副本-场景 → {怪物类型: 数量}」装载，
    /// 修罗龙渊面板把 mtBoss+mtLead 相加、淬神/镇狱按配置 monsterAliveInfo 的 type 逐项取数；
    /// 因此这里必须按 MonstersConfig.type 分组，并把配置声明的类型补 0，面板才不会整块空白。
    /// </remarks>
    /// <param name="session">持账号门的会话。</param><param name="fbId">副本号。</param><param name="sceneId">场景号。</param>
    /// <returns>原生S1/155通知。</returns>
    private async Task SendHighlandFamilyMonsterCountsAsync(ClientSession session, int fbId, int sceneId)
    {
        Dictionary<int, int> counts = [];
        SemaphoreSlim gate = CombatGate(fbId, sceneId);
        await gate.WaitAsync();
        try
        {
            if (monsters.TryGetValue((fbId, sceneId, 0), out List<MonsterInfo>? active))
            {
                foreach (MonsterInfo monster in active)
                {
                    if (monster.Removed || monster.Hp <= 0 ||
                        !HighlandBossFamilyHelper.IsFamilyBoss(config, fbId, monster.Spawn.MonsterId))
                        continue;
                    int type = MonsterType(monster.Spawn.MonsterId);
                    counts[type] = counts.GetValueOrDefault(type) + 1;
                }
            }
            else
            {
                SceneInfo map = config.GetMap(fbId, sceneId);
                foreach (MonsterSpawn spawn in MonsterSpawns(fbId, sceneId, 0, map))
                {
                    if (!HighlandBossFamilyHelper.IsFamilyBoss(config, fbId, spawn.MonsterId))
                        continue;
                    int type = MonsterType(spawn.MonsterId);
                    counts[type] = counts.GetValueOrDefault(type) + spawn.Count;
                }
            }
        }
        finally { gate.Release(); }
        // 配置里 monsterAliveInfo 写了几种类型就补几种，数量为 0 也要下发。
        if (config.GetMap(fbId, sceneId).InstanceDefinition.TryGetProperty(
                "monsterAliveInfo", out JsonElement aliveInfo) && aliveInfo.ValueKind == JsonValueKind.Array)
            foreach (JsonElement item in aliveInfo.EnumerateArray())
            {
                int type = (int)CombatEffectHelper.Number(item, "type");
                if (type > 0)
                    counts.TryAdd(type, 0);
            }
        using GameByteWriter writer = new();
        writer.Int(fbId); writer.Int(sceneId); writer.Int(counts.Count);
        foreach ((int type, int count) in counts.OrderBy(value => value.Key))
        {
            writer.Int(type); writer.Int(count);
        }
        await SendAsync(session, 1, 155, writer.ToArray());
    }

    /// <summary>读取怪物模板的MonstersConfig.type，读不到时按普通BOSS类型10。</summary>
    /// <param name="monsterId">怪物模板编号。</param><returns>客户端使用的怪物类型枚举值。</returns>
    private int MonsterType(int monsterId) =>
        config.TryEntry("MonstersConfig", monsterId, out JsonElement monster) &&
        monster.TryGetProperty("type", out JsonElement type) && type.TryInt32(out int value)
            ? value : 10;

    /// <summary>返回法象BOSS当前血量和有效仇恨所属角色。</summary>
    /// <param name="session">持账号门的查询者。</param><param name="body">sub3与档位。</param>
    /// <returns>S1/177四字段列表。</returns>
    private async Task QueryDharmaBossBelongAsync(ClientSession session, byte[] body)
    {
        (int sub, int index) = DragonTwoInts(body);
        if (sub != 3) throw new GameplayException("法象归属查询类型无效。");
        JsonElement entry = DragonDungeonHelper.Dharma(config, index);
        int fbId = entry.GetProperty("scene")[0][0].GetInt32();
        int sceneId = entry.GetProperty("scene")[0][1].GetInt32();
        List<DragonMonsterQueryInfo> list = await DragonMonsterSnapshotAsync(roles.Get(session), fbId, sceneId);
        using GameByteWriter writer = new();
        writer.Int(sub); writer.Int(index); writer.Int(list.Count);
        foreach (DragonMonsterQueryInfo monster in list)
        {
            writer.Int(monster.Spawn.MonsterId);
            writer.Int(monster.HpMax > 0 ? (int)Math.Clamp(decimal.Ceiling(monster.Hp * 100 / monster.HpMax), 0, 100) : 0);
            writer.String(monster.Belong);
            writer.String("");
        }
        await SendAsync(session, 1, 177, writer.ToArray());
    }

    /// <summary>在准确场景门内复制怪物状态；个人查询只能指向自己正在挑战的场景。</summary>
    /// <param name="role">真实查询角色。</param><param name="fbId">副本号。</param>
    /// <param name="sceneId">场景号。</param><returns>不共享可变怪物字段的独立查询集合。</returns>
    private async Task<List<DragonMonsterQueryInfo>> DragonMonsterSnapshotAsync(RoleInfo role, int fbId, int sceneId)
    {
        // 圣体遗迹、世界地图等公共场景的客户端会持续发1/93复生、1/155数量、1/177归属
        // 通用查询；这些场景并非火龙副本，旧逻辑对未登记场景抛异常会在界面上刷屏弹窗。
        // 通用查询对未登记场景返回空结果即可（无怪可查），真正火龙副本仍走下面的完整逻辑。
        if (!DragonDungeonHelper.IsMap(fbId, sceneId))
            return [];
        long owner = 0;
        if (DragonDungeonHelper.IsPrivateMap(fbId, sceneId))
        {
            if (role.InstanceId != fbId || role.MapId != sceneId ||
                role.Game.DragonDungeons.Active is null)
                throw new GameplayException("不能查询其他角色的个人副本。");
            owner = role.ActorId;
        }
        SemaphoreSlim gate = CombatGate(fbId, sceneId, owner);
        await gate.WaitAsync();
        try
        {
            EnsureMonsters(fbId, sceneId, owner);
            // decimal生命和Spawn替换均在场景门内复制，门外只序列化不可变值。
            return monsters.GetValueOrDefault((fbId, sceneId, owner))?.Where(monster => !monster.Removed)
                .Select(monster => new DragonMonsterQueryInfo(monster.Spawn, monster.Hp, monster.HpMax,
                    monster.RespawnAt, monster.TargetActorId == 0 ? "" :
                        roles.Find(monster.TargetActorId)?.Name ?? "")).ToList() ?? [];
        }
        finally { gate.Release(); }
    }

    /// <summary>同步真实奖励次数和龙魂每层首通/扫荡资格，登录及跨日使用同一来源。</summary>
    /// <param name="session">接收会话。</param><param name="role">已提交事实。</param>
    /// <param name="commit">是否先提交次数恢复；在差分通知队列内调用时必须为假，避免再次入队等待自身。</param>
    /// <returns>原生状态同步任务。</returns>
    private async Task SendDragonDungeonStateAsync(ClientSession session, RoleInfo role, bool commit = true)
    {
        // BossRewardTimesData=count 表示剩余次数，countTime 表示下次恢复的绝对秒。
        // 旧实现只发一条 type7 且 countTime=0，五行地狱等面板的“(xx后恢复1次)”因此显示乱码。
        // 这里统一结算并下发全量，客户端 1/92 会先清空再逐条装载。
        RoleInfo times = role;
        // 差分通知本身已在通知队列内执行，不能再提交并排队通知，否则会等待自身形成死锁。
        if (commit)
        {
            times = await CommitGameplayAsync(session, candidate =>
            {
                BossRewardTimesHelper.Apply(candidate, config);
            });
        }
        // 不提交时只按已发布快照计算展示次数，不写回权威角色计数。
        await SendAsync(session, 1, 92, BossRewardTimesHelper.ListBody(
            BossRewardTimesHelper.Apply(times, config, writeBack: commit)));
        DragonProtocol.s2cDragonSoulFbInfo result = new()
        {
            Count = DragonDungeonHelper.SoulRemaining(role, config)
        };
        foreach (JsonProperty property in config.Table("DragonSoulFbConfig").EnumerateObject())
        {
            int layer = property.Value.GetProperty("layer").GetInt32();
            int state = role.Game.DragonDungeons.SoulSweepUnlocked.Contains(layer) && HasDragonSoulSweepPrivilege(role)
                ? 2 : role.Game.DragonDungeons.SoulCleared.Contains(layer) ? 1 : 0;
            result.Challenge.Add(new DragonProtocol.dungeonKeyValueProto { Key = layer, Value = state });
        }
        await SendAsync(session, 50, 31, result.ToByteArray());
    }

    /// <summary>在角色自身秒事件同步该次龙魂殿存活BOSS数量。</summary>
    /// <param name="session">已持账号门的会话。</param><param name="role">准确角色。</param>
    /// <returns>原生S50/33同步任务。</returns>
    private async Task SendDragonSoulMonsterCountsAsync(ClientSession session, RoleInfo role)
    {
        DragonDungeonAttemptInfo? attempt = role.Game.DragonDungeons.Active;
        if (attempt?.Kind != 73 || attempt.InstanceId != role.InstanceId || attempt.SceneId != role.MapId) return;
        List<DragonMonsterQueryInfo> list = await DragonMonsterSnapshotAsync(role, role.InstanceId, role.MapId);
        DragonProtocol.s2cDragonSoulFbMonsterCount result = new() { Layer = attempt.Index };
        foreach (var group in list.Where(value => value.Hp > 0).GroupBy(value =>
                     config.Entry("MonstersConfig", value.Spawn.MonsterId)
                         .GetProperty("type").GetInt32()))
            result.MonsterCount.Add(new DragonProtocol.dungeonKeyValueProto { Key = group.Key, Value = group.Count() });
        await SendAsync(session, 50, 33, result.ToByteArray());
    }

    /// <summary>只展示已经持久化的掉落结果；客户端自行追加配置中的通关奖励展示。</summary>
    /// <param name="session">接收者。</param><param name="layer">准确层。</param>
    /// <param name="rewards">本次已入包的怪物掉落，不包含客户端另行展示的passReward。</param>
    /// <param name="success">本次是否成功通关。</param><param name="sweep">是否满足扫荡资格。</param>
    /// <returns>原生结算结果通知。</returns>
    private Task SendDragonSoulResultAsync(ClientSession session, int layer, IEnumerable<RewardInfo> rewards,
        bool success, bool sweep)
    {
        DragonProtocol.s2cDragonSoulFbResult result = new()
        {
            Success = success ? 1 : 0, Layer = layer, UnlockSweep = sweep ? 1 : 0
        };
        foreach (var reward in rewards.GroupBy(value => (value.Type, value.Id))
                     .Select(group => new RewardInfo(group.Key.Type, group.Key.Id, group.Sum(value => value.Count))))
            result.Rewards.Add(new DragonProtocol.dungeonRewardProto
            {
                Type = reward.Type, Id = reward.Id, Count = checked((int)reward.Count)
            });
        if (success)
            foreach (var group in config.Entry("DragonSoulFbBossConfig", layer)
                         .EnumerateObject().GroupBy(value => value.Value.GetProperty("monsterId").GetInt32()))
                result.Monsters.Add(new DragonProtocol.dungeonKeyValueProto { Key = group.Key, Value = group.Count() });
        return SendAsync(session, 50, 34, result.ToByteArray());
    }

    /// <summary>从本模块稳定刷新键恢复客户端导航索引。</summary>
    /// <param name="key">dragon:副本:index。</param><returns>一基导航索引。</returns>
    private static int DragonSpawnIndex(string key) =>
        int.TryParse(key.AsSpan(key.LastIndexOf(':') + 1), out int index) ? index : 1;
}
