using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>剑气长城的真实BOSS查询、墓碑提前复生与配置提醒，不复制怪物或额外发奖。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>召唤预留独立于死亡结算，避免把扣卷领取键解释成击杀掉落。</summary>
    private readonly ConcurrentDictionary<long, SwordWallResurrectionReservation> swordWallResurrections = new();
    /// <summary>只有独立正文与准确接收者引用进入队列，不保留可变怪物引用。</summary>
    private readonly ConcurrentQueue<SwordWallQueuedEvent> swordWallEvents = new();
    /// <summary>门外串行排空事件，避免多个怪物同时发送时改变同图事件顺序。</summary>
    private readonly SemaphoreSlim swordWallFlushGate = new(1, 1);

    /// <summary>一只真实死亡实体的一次提前复生预留；所有状态在所属场景门内读取。</summary>
    private sealed class SwordWallResurrectionReservation
    {
        /// <summary>发起角色。</summary>
        internal required long ActorId;
        /// <summary>角色行同次保存的幂等凭据。</summary>
        internal required string Claim;
        /// <summary>预留时死亡代次。</summary>
        internal required int Generation;
        /// <summary>提交仍在进行时，实例时钟不得提前确认旧缓存。</summary>
        internal bool InFlight = true;
    }

    /// <summary>场景门内拍好的独立通知正文及目标会话；发送只能在门外完成。</summary>
    private sealed record SwordWallQueuedEvent(
        int Instance, int Scene, long OwnerActorId, ClientSession? Excluded,
        byte System, byte Message, byte[] Body, ClientSession[] Recipients, long SceneEpoch);

    /// <summary>注册原生墓碑卡和提醒协议，1/93由已有公共查询按场景分流。</summary>
    private void RegisterSwordWallHandlers()
    {
        RegisterBinary(3, 53, UseSwordWallResurrectionAsync);
        RegisterBinary(3, 54, QuerySwordWallCardsAsync);
        RegisterBinary(1, 125, SetSwordWallRemindersAsync);
        RegisterBinary(1, 126, SetSwordWallReminderAsync);
    }

    /// <summary>从统一地图入口进入本服长城，所有资格先于位置及场景变更。</summary>
    /// <param name="session">准确会话。</param><param name="target">目标配置。</param>
    /// <param name="condition">客户端一基条件组。</param><returns>属于本模块并已完成传送为真。</returns>
    private async Task<bool> TryEnterSwordWallMapAsync(ClientSession session, SceneInfo target, int condition)
    {
        if (!SwordWallHelper.IsMap(target.InstanceId, target.SceneId)) return false;
        RoleInfo role = roles.Get(session);
        if (role.Hp <= 0) throw new GameplayException("死亡后不能进入剑气长城。");
        SwordWallHelper.ValidateEntry(role, config, target, condition);
        if (role.InstanceId == target.InstanceId && role.MapId == target.SceneId)
        {
            // 已经在该图时旧实现直接返回，客户端收不到任何回包，表现为“点进入没反应”。
            // 重新下发一次场景快照，既给出响应也不改变角色位置。
            UIMessage.SendLogger($"剑气长城：角色 {role.ActorId} 已在 {target.InstanceId}/{target.SceneId}，重发场景快照。");
            await EnterSceneAsync(session, role);
            return true;
        }
        await TransferSceneAsync(session, target, false, SwordWallHelper.Entry(target));
        UIMessage.SendLogger($"剑气长城：角色 {role.ActorId} 进入 {target.InstanceId}/{target.SceneId} 完成。");
        return true;
    }

    /// <summary>接受统一1/93入口传来的原生正文，保持精确长度和地图关联验证。</summary>
    /// <param name="session">会话。</param><param name="body">fbId/sceneId两个int。</param>
    /// <returns>真实BOSS列表发送任务。</returns>
    private Task QuerySwordWallBossesAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("剑气长城BOSS查询长度无效。");
        return QuerySwordWallBossesAsync(session, BinaryPrimitives.ReadInt32LittleEndian(body),
            BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4)));
    }

    /// <summary>登录及跨日恢复真实卡次数和持久化提醒，不消费物品或推进战斗。</summary>
    /// <param name="session">会话。</param><param name="role">已保存角色。</param><returns>全量同步任务。</returns>
    private async Task SendSwordWallStateAsync(ClientSession session, RoleInfo role)
    {
        await SendSwordWallCardsAsync(session, role);
        await SendSwordWallRemindersAsync(session, role);
    }

    /// <summary>仅在所属设置或计数发生变化时发送权威差量，普通经济提交不重复发送全部提醒。</summary>
    /// <param name="session">会话。</param><param name="before">提交前。</param>
    /// <param name="after">保存后。</param><returns>必要同步任务。</returns>
    private async Task SendSwordWallChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        string[] prefixes = ["boss-card:", "boss-reminder:"];
        foreach (string prefix in prefixes)
        {
            bool changed = before.Game.Counters.Where(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal))
                .Any(pair => after.Game.Counters.GetValueOrDefault(pair.Key) != pair.Value) ||
                after.Game.Counters.Where(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal))
                .Any(pair => before.Game.Counters.GetValueOrDefault(pair.Key) != pair.Value);
            if (!changed) continue;
            if (prefix == "boss-card:") await SendSwordWallCardsAsync(session, after);
            else await SendSwordWallRemindersAsync(session, after);
        }
    }

    /// <summary>查询已运行实体或固化刷新点，面板读取不为未进入场景创建怪物计时器。</summary>
    /// <param name="session">准确会话。</param><param name="instance">副本号。</param>
    /// <param name="scene">场景号。</param><returns>权威S1/93发送完成任务。</returns>
    private async Task QuerySwordWallBossesAsync(ClientSession session, int instance, int scene)
    {
        int bossId = SwordWallHelper.BossId(config, instance, scene);
        List<(int Id, int X, int Y, int Blood, double Revive, int Index)> rows = [];
        SemaphoreSlim gate = CombatGate(instance, scene);
        await gate.WaitAsync();
        try
        {
            if (monsters.TryGetValue((instance, scene, 0), out List<MonsterInfo>? list))
                rows.AddRange(list.Where(monster => !monster.Removed && monster.HomeSpawn.MonsterId == bossId)
                    .Select(SwordWallBossRow));
            else
                rows.AddRange(config.GetMap(instance, scene).Spawns.Where(spawn => spawn.MonsterId == bossId)
                    .Select(spawn => (spawn.MonsterId, spawn.X, spawn.Y, 100, 0d,
                        SwordWallSpawnIndex(spawn.Key))));
        }
        finally { gate.Release(); }
        await SendAsync(session, 1, 93, SwordWallBossPacket(instance, scene, rows));
    }

    /// <summary>预留真实墓碑，在场景门外保存扣卷与次数，确认后才开放原实例新生命。</summary>
    /// <param name="session">已持账号门的会话。</param><param name="body">itemId/index/monsterId/x/y五int。</param>
    /// <returns>提交、复生广播与原生回包完成的任务。</returns>
    /// <remarks>r226：剑气长城保持 BossId+刷新索引+入口资格规则；其他地图按 FunctionCardConfig 全 30 类
    /// 通用卡与当前场景死亡 BOSS 模板+坐标匹配，使封神/幽冥/盘古/苍天/西游/瑶池/火龙/至尊等卷轴可正常复生。</remarks>
    private async Task UseSwordWallResurrectionAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 20)
            throw new InvalidDataException("墓碑召唤请求长度无效。");
        int item = BinaryPrimitives.ReadInt32LittleEndian(body);
        int index = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        int boss = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8));
        int x = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(12));
        int y = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(16));
        RoleInfo role = roles.Get(session);
        bool swordWall = SwordWallHelper.IsMap(role.InstanceId, role.MapId);
        if (role.Hp <= 0 || index <= 0 ||
            Math.Max(Math.Abs((long)role.X - x), Math.Abs((long)role.Y - y)) > 6)
            throw new GameplayException("请在对应BOSS墓碑六格以内使用召唤卷。");
        if (swordWall)
        {
            if (boss != SwordWallHelper.BossId(config, role.InstanceId, role.MapId))
                throw new GameplayException("请在对应BOSS墓碑六格以内使用召唤卷。");
            SwordWallHelper.ValidateEntry(role, config, config.GetMap(role.InstanceId, role.MapId), 0);
        }
        else if (SwordWallHelper.HidesSceneTombstone(config, boss))
        {
            throw new GameplayException("该BOSS不显示墓碑，无法使用召唤卷轴。");
        }
        JsonElement card = SwordWallHelper.Card(config, item, boss);
        int day = ItemUseCountHelper.CurrentDay();
        long owner = SceneOwnerActorId(role);
        SemaphoreSlim gate = CombatGate(role.InstanceId, role.MapId, owner);
        MonsterInfo target;
        SwordWallResurrectionReservation reservation;
        await gate.WaitAsync();
        try
        {
            EnsureMonsters(role.InstanceId, role.MapId, owner);
            List<MonsterInfo> scene = monsters.TryGetValue((role.InstanceId, role.MapId, owner), out List<MonsterInfo>? list)
                ? list : throw new GameplayException("墓碑已经失效，请刷新场景。");
            MonsterInfo? found = swordWall
                ? scene.SingleOrDefault(monster =>
                    !monster.Removed && monster.HomeSpawn.MonsterId == boss &&
                    SwordWallSpawnIndex(monster.HomeSpawn.Key) == index &&
                    monster.HomeSpawn.X == x && monster.HomeSpawn.Y == y)
                : scene.Where(monster => !monster.Removed && monster.HomeSpawn.MonsterId == boss &&
                        monster.HomeSpawn.X == x && monster.HomeSpawn.Y == y)
                    .OrderBy(monster => monster.StableIndex == index ? 0 : 1)
                    .FirstOrDefault();
            target = found ?? throw new GameplayException("墓碑已经失效，请刷新场景。");
            if (target.Hp > 0 || target.Reserved || target.RespawnAt <= Environment.TickCount64)
                throw new GameplayException("该墓碑正在结算或BOSS已经复生。");
            reservation = new SwordWallResurrectionReservation
            {
                ActorId = role.ActorId, Generation = target.Generation,
                Claim = $"boss-resurrection:{combatRunId}:{target.Handle}:{target.Generation}"
            };
            if (!swordWallResurrections.TryAdd(target.Handle, reservation))
                throw new GameplayException("该墓碑已有玩家正在召唤。");
            target.Reserved = true;
        }
        finally { gate.Release(); }
        try
        {
            await CommitGameplayAsync(session, candidate =>
                SwordWallHelper.ConsumeCard(candidate, config, card, day), reservation.Claim);
        }
        catch (SaveUncertainException)
        {
            // 等待既有保存确认路径恢复权威角色；此墓碑保持预留，不允许自然复生或再次扣卷。
            await gate.WaitAsync();
            try { reservation.InFlight = false; }
            finally { gate.Release(); }
            throw;
        }
        catch
        {
            await gate.WaitAsync();
            try
            {
                swordWallResurrections.TryRemove(target.Handle, out _);
                target.Reserved = false;
            }
            finally { gate.Release(); }
            throw;
        }
        await gate.WaitAsync();
        try
        {
            reservation.InFlight = false;
            await MaintainSwordWallResurrectionAsync(target);
        }
        finally { gate.Release(); }
        await FlushSwordWallEventsAsync();
        RoleInfo saved = roles.Get(session);
        int used = SwordWallHelper.CardUsed(saved, card, day);
        // r226：记录通用墓碑召唤成功，含剑气长城与其他 FunctionCardConfig 地图。
        UIMessage.SendLogger(
            $"墓碑召唤：角色{session.ActorId} 使用卷轴{item} 复生BOSS{boss}({role.InstanceId}/{role.MapId} {x},{y}) " +
            $"卡{SwordWallHelper.Number(card, "type")}/{SwordWallHelper.Number(card, "subType")} 本期第{used}次 " +
            $"{(swordWall ? "剑气长城" : "通用卡")}（r226 C3/53）");
        await SendAsync(session, 3, 53, Integers(1, boss, x, y,
            SwordWallHelper.Number(card, "type"), SwordWallHelper.Number(card, "subType"), used));
    }

    /// <summary>在本怪场景门内恢复召唤结果；必须先于普通Reserved死亡结算调用。</summary>
    /// <param name="monster">自身计时器维护的怪物。</param><param name="excluded">正在全量入场的会话。</param>
    /// <returns>预留仍未确认时为真，调用方应停止本怪本轮后续维护。</returns>
    private async Task<bool> MaintainSwordWallResurrectionAsync(MonsterInfo monster, ClientSession? excluded = null)
    {
        if (!swordWallResurrections.TryGetValue(monster.Handle, out SwordWallResurrectionReservation? pending))
            return false;
        if (pending.InFlight)
            return true;
        RoleInfo? confirmed = ConfirmedSettlementRole(pending.ActorId);
        if (confirmed is null)
            return true;
        // 对照同代次的角色保存凭据，失败仅撤销预留，不生成新实体或战利品。
        swordWallResurrections.TryRemove(monster.Handle, out _);
        monster.Reserved = false;
        if (monster.Generation != pending.Generation || !confirmed.Game.Claims.Contains(pending.Claim))
            return false;
        monster.Generation = checked(monster.Generation + 1);
        monster.Spawn = monster.HomeSpawn;
        monster.Combat.Effects.Clear();
        monster.Combat.ShieldSlows.Clear();
        monster.HasCombatEffects = false;
        monster.HpMax = MonsterHelper.MaximumHp(config, monster.Spawn.MonsterId);
        monster.Hp = monster.HpMax;
        monster.RespawnAt = 0;
        monster.TargetActorId = 0;
        monster.TargetAccountId = 0;
        monster.TargetEntityHandle = 0;
        ResetMonsterAoi(monster);
        QueueSwordWallSceneEvent(monster, 0, 4, MonsterState(monster), excluded);
        // r226：剑气长城继续发布专属BOSS快照/提醒；其他 FunctionCardConfig 地图发布原生场景BOSS快照（S1/93）。
        if (SwordWallHelper.IsMap(monster.InstanceId, monster.SceneId))
            await PublishSwordWallBossStateAsync(monster, excluded, revived: true);
        else
            await PublishBossSceneStateAsync(monster, excluded, revived: true);
        return false;
    }

    /// <summary>返回全部真实卡配额，UTC+8跨日自动读取新周期零值。</summary>
    /// <param name="session">会话。</param><param name="body">原生空正文。</param><returns>发送任务。</returns>
    private Task QuerySwordWallCardsAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 0)
            throw new InvalidDataException("BOSS卡次数查询应为空正文。");
        return SendSwordWallCardsAsync(session, roles.Get(session));
    }

    /// <summary>登录或主动查询恢复卡的类别、子类与真实次数。</summary>
    /// <param name="session">会话。</param><param name="role">已保存角色。</param><returns>发送任务。</returns>
    private Task SendSwordWallCardsAsync(ClientSession session, RoleInfo role)
    {
        JsonElement[] cards = SwordWallHelper.Cards(config);
        int day = ItemUseCountHelper.CurrentDay();
        using GameByteWriter writer = new();
        writer.Int(cards.Length);
        foreach (JsonElement card in cards)
        {
            writer.Int(SwordWallHelper.Number(card, "type"));
            writer.Int(SwordWallHelper.Number(card, "subType"));
            writer.Int(SwordWallHelper.CardUsed(role, card, day));
        }
        return SendAsync(session, 3, 54, writer.ToArray());
    }

    /// <summary>读取单项勾选设置，保存成功后发送权威全量清单。</summary>
    /// <param name="session">会话。</param><param name="body">副本/场景/BOSS/enabled四int。</param>
    /// <returns>提交及恢复任务。</returns>
    private async Task SetSwordWallReminderAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 16)
            throw new InvalidDataException("BOSS提醒设置长度无效。");
        int instance = BinaryPrimitives.ReadInt32LittleEndian(body);
        int scene = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        int boss = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8));
        int enabled = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(12));
        if (enabled is not (0 or 1))
            throw new GameplayException("BOSS提醒开关无效。");
        SwordWallHelper.ValidateReminder(config, instance, scene, boss);
        try
        {
            if (roles.Get(session).Game.Counters.GetValueOrDefault(
                    SwordWallHelper.ReminderKey(instance, scene, boss)) != enabled)
                await CommitGameplayAsync(session, candidate =>
                    candidate.Game.Counters[SwordWallHelper.ReminderKey(instance, scene, boss)] = enabled);
        }
        catch
        {
            await SendSwordWallRemindersAsync(session, roles.Get(session));
            throw;
        }
        await SendSwordWallRemindersAsync(session, roles.Get(session));
    }

    /// <summary>解析有严格边界的批量提醒，整批校验后同次保存，不能半批成功。</summary>
    /// <param name="session">会话。</param><param name="body">C1/125的嵌套计数及每boss两int。</param>
    /// <returns>保存及权威设置同步任务。</returns>
    private async Task SetSwordWallRemindersAsync(ClientSession session, byte[] body)
    {
        int offset = 0;
        /// <summary>读取一个有边界保护的原生int。</summary>
        /// <returns>当前整数字段。</returns>
        int Read()
        {
            if (offset > body.Length - 4)
                throw new InvalidDataException("批量BOSS提醒正文截断。");
            int value = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(offset));
            offset += 4;
            return value;
        }
        List<(int Instance, int Scene, int Boss, int Enabled)> changes = [];
        HashSet<string> unique = [];
        int instances = Read();
        if (instances is < 0 or > 1024)
            throw new InvalidDataException("BOSS提醒副本计数无效。");
        for (int i = 0; i < instances; i++)
        {
            int instance = Read(), scenes = Read();
            if (scenes is < 0 or > 1024)
                throw new InvalidDataException("BOSS提醒场景计数无效。");
            for (int j = 0; j < scenes; j++)
            {
                int scene = Read(), bosses = Read();
                if (bosses is < 0 or > 1024)
                    throw new InvalidDataException("BOSS提醒模板计数无效。");
                for (int k = 0; k < bosses; k++)
                {
                    int boss = Read(), enabled = Read();
                    if (enabled is not (0 or 1) ||
                        !unique.Add(SwordWallHelper.ReminderKey(instance, scene, boss)))
                        throw new GameplayException("BOSS提醒存在非法或重复设置。");
                    SwordWallHelper.ValidateReminder(config, instance, scene, boss);
                    changes.Add((instance, scene, boss, enabled));
                }
            }
        }
        if (offset != body.Length)
            throw new InvalidDataException("批量BOSS提醒正文存在多余字段。");
        try
        {
            RoleInfo before = roles.Get(session);
            if (changes.Any(row => before.Game.Counters.GetValueOrDefault(
                    SwordWallHelper.ReminderKey(row.Instance, row.Scene, row.Boss)) != row.Enabled))
                await CommitGameplayAsync(session, candidate =>
                {
                    foreach (var row in changes)
                        candidate.Game.Counters[SwordWallHelper.ReminderKey(row.Instance, row.Scene, row.Boss)] = row.Enabled;
                });
        }
        catch
        {
            await SendSwordWallRemindersAsync(session, roles.Get(session));
            throw;
        }
        await SendSwordWallRemindersAsync(session, roles.Get(session));
    }

    /// <summary>按响应专有布局恢复已开启提醒；每boss仅一个ID，没有请求中的enabled字段。</summary>
    /// <param name="session">会话。</param><param name="role">权威角色。</param><returns>S1/125任务。</returns>
    private Task SendSwordWallRemindersAsync(ClientSession session, RoleInfo role)
    {
        var instances = config.Table("BossReminderConfig").EnumerateObject()
            .Select(instance => (Id: int.Parse(instance.Name, System.Globalization.CultureInfo.InvariantCulture),
                Scenes: instance.Value.EnumerateObject().Select(scene =>
                    (Id: int.Parse(scene.Name, System.Globalization.CultureInfo.InvariantCulture),
                     Bosses: scene.Value.GetProperty("bossIds").EnumerateArray().Select(boss => boss.GetInt32())
                         .Where(boss => role.Game.Counters.GetValueOrDefault(
                             SwordWallHelper.ReminderKey(int.Parse(instance.Name, System.Globalization.CultureInfo.InvariantCulture),
                                 int.Parse(scene.Name, System.Globalization.CultureInfo.InvariantCulture), boss)) == 1)
                         .Distinct().Order().ToArray()))
                    .OrderBy(scene => scene.Id).ToArray()))
            .OrderBy(instance => instance.Id).ToArray();
        using GameByteWriter writer = new();
        // 即使副本没有任何启用项也发送空场景结构，覆盖客户端旧副本缓存。
        writer.Int(instances.Length);
        foreach (var instance in instances)
        {
            var scenes = instance.Scenes;
            writer.Int(instance.Id); writer.Int(scenes.Length);
            foreach (var scene in scenes)
            {
                writer.Int(scene.Id); writer.Int(scene.Bosses.Length);
                foreach (int boss in scene.Bosses) writer.Int(boss);
            }
        }
        return SendAsync(session, 1, 125, writer.ToArray());
    }

    /// <summary>在死亡确认或实际复生后发布墓碑差量，复生时通知有资格且勾选的在线角色。</summary>
    /// <param name="monster">已在所属场景门确认状态的怪物。</param>
    /// <param name="excluded">全量入场接收者。</param><param name="revived">真实复生事件。</param>
    /// <returns>必要原生同步任务。</returns>
    private Task PublishBossSceneStateAsync(MonsterInfo monster, ClientSession? excluded = null,
        bool revived = false)
    {
        if (SwordWallHelper.IsMap(monster.InstanceId, monster.SceneId))
            return PublishSwordWallBossStateAsync(monster, excluded, revived);
        // 岁典夺宝：BOSS 死亡/复生确认后随墓碑快照一并下发原生 S32/102 已击杀数，刷新客户端红点。
        if (ReliveSysFbHelper.IsMap(monster.InstanceId, monster.SceneId))
            QueueReliveSysFbBossDeath(monster, excluded);
        if (!IsBossMonster(monster))
            return Task.CompletedTask;
        // 同图完整快照同时覆盖已死亡BOSS墓碑和存活实体，避免客户端只收到差分后索引不齐。
        byte[] body = SceneBossStatePacket(monster.InstanceId, monster.SceneId,
            monsters.TryGetValue((monster.InstanceId, monster.SceneId, monster.SceneOwnerActorId),
                out List<MonsterInfo>? list) ? list : []);
        QueueSwordWallSceneEvent(monster, 1, 93, body, excluded);
        return Task.CompletedTask;
    }

    /// <summary>剑气长城仅发布配置中的领主BOSS，并保留该模块的提醒提示。</summary>
    /// <param name="monster">已在所属场景门确认状态的BOSS。</param>
    /// <param name="excluded">全量入场接收者。</param><param name="revived">真实复生事件。</param>
    /// <returns>必要原生同步任务。</returns>
    private Task PublishSwordWallBossStateAsync(MonsterInfo monster, ClientSession? excluded = null,
        bool revived = false)
    {
        if (monster.HomeSpawn.MonsterId != SwordWallHelper.BossId(config, monster.InstanceId, monster.SceneId))
            return Task.CompletedTask;
        // 长城卷协议使用刷新键尾部作为业务索引，不能与普通S1/93的场景稳定索引混用。
        IEnumerable<MonsterInfo> configured = monsters.TryGetValue((monster.InstanceId, monster.SceneId, 0),
            out List<MonsterInfo>? list) ? list : [];
        var rows = configured.Where(value => !value.Removed &&
                value.HomeSpawn.MonsterId == SwordWallHelper.BossId(config, monster.InstanceId, monster.SceneId))
            .Select(SwordWallBossRow).ToArray();
        byte[] body = SwordWallBossPacket(monster.InstanceId, monster.SceneId, rows);
        QueueSwordWallSceneEvent(monster, 1, 93, body, excluded);
        if (revived)
        {
            string key = SwordWallHelper.ReminderKey(monster.InstanceId, monster.SceneId, monster.HomeSpawn.MonsterId);
            ClientSession[] reminderPeers = accounts.Values.ToArray().Where(peer =>
            {
                RoleInfo? role = roles.Find(peer.ActorId);
                if (!peer.Ready || peer.Superseded || role is null ||
                    role.Game.Counters.GetValueOrDefault(key) != 1) return false;
                try { SwordWallHelper.ValidateEntry(role, config,
                    config.GetMap(monster.InstanceId, monster.SceneId), 0); }
                catch (GameplayException) { return false; }
                return true;
            }).ToArray();
            swordWallEvents.Enqueue(new SwordWallQueuedEvent(monster.InstanceId, monster.SceneId, 0,
                excluded, 1, 126, Integers(monster.InstanceId, monster.SceneId,
                    monster.HomeSpawn.MonsterId, checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds())),
                reminderPeers, 0));
        }
        return Task.CompletedTask;
    }

    /// <summary>场景门内只拍接收者与已编码正文，不能在此等待网络或反向获取账号门。</summary>
    /// <param name="monster">确定副本、场景和公共或个人归属的实体。</param><param name="system">系统号。</param>
    /// <param name="message">消息号。</param><param name="body">独立已编码正文。</param>
    /// <param name="excluded">正在接收全量入场的准确会话。</param>
    private void QueueSwordWallSceneEvent(MonsterInfo monster, byte system, byte message, byte[] body,
        ClientSession? excluded)
    {
        SceneState group = SceneGroup(monster.InstanceId, monster.SceneId, monster.SceneOwnerActorId);
        ClientSession[] peers = group.Members.Values.Where(peer => peer.Ready && !peer.Superseded).ToArray();
        // 岁典夺宝为公共限时副本，空场清理后由下一位入场者在战斗门内重建场次并推进 epoch；
        // 记录排队事件的场次 epoch，发送前核对可丢弃旧场次遗留的 S1/93 墓碑快照与 S32/102 击杀计数。
        long sceneEpoch = ReliveSysFbHelper.IsMap(monster.InstanceId, monster.SceneId)
            ? group.ReliveSceneEpoch : 0;
        swordWallEvents.Enqueue(new SwordWallQueuedEvent(monster.InstanceId, monster.SceneId, monster.SceneOwnerActorId,
            excluded, system, message, body, peers, sceneEpoch));
    }

    /// <summary>在调用方释放场景门后发送墓碑快照及长城专属通知，不等待账号门。</summary>
    /// <returns>当前队列内所有事件的发送任务。</returns>
    private async Task FlushSwordWallEventsAsync()
    {
        // 没有墓碑或长城通知的普通怪物回调不争用通知门。
        if (swordWallEvents.IsEmpty)
            return;
        await swordWallFlushGate.WaitAsync();
        try
        {
            while (swordWallEvents.TryDequeue(out SwordWallQueuedEvent? item))
            {
                if (item.Message == 126)
                {
                    await Task.WhenAll(item.Recipients.Where(peer => IsSwordWallReminderRecipient(peer, item))
                        .Select(peer => NotifyCombatPeerAsync(peer, item.System, item.Message, item.Body)));
                    continue;
                }
                SceneState group = SceneGroup(item.Instance, item.Scene, item.OwnerActorId);
                // 旧场次事件不得广播到空场重建后的新场次（含同一会话离开后立即重入的新场次）。
                if (ReliveSysFbHelper.IsMap(item.Instance, item.Scene) && group.ReliveSceneEpoch != item.SceneEpoch)
                {
                    IncrementReliveStaleEventDrops();
                    continue;
                }
                HashSet<ClientSession> current = new(
                    group.Members.Values,
                    ReferenceEqualityComparer.Instance);
                await Task.WhenAll(item.Recipients.Where(peer => IsCombatOwner(peer) &&
                        current.Contains(peer) && !ReferenceEquals(peer, item.Excluded))
                    .Select(peer => NotifyCombatPeerAsync(peer, item.System, item.Message, item.Body)));
            }
        }
        finally { swordWallFlushGate.Release(); }
    }

    /// <summary>发送前重新核对准确会话、勾选和入口资格，队列延迟不能恢复已关闭提醒。</summary>
    /// <param name="peer">拍照时的准确会话引用。</param><param name="item">独立复生通知。</param>
    /// <returns>仍允许接收该提醒为真。</returns>
    private bool IsSwordWallReminderRecipient(ClientSession peer, SwordWallQueuedEvent item)
    {
        if (!IsCombatOwner(peer)) return false;
        RoleInfo? role = roles.Find(peer.ActorId);
        int boss = BinaryPrimitives.ReadInt32LittleEndian(item.Body.AsSpan(8));
        if (role is null || role.Game.Counters.GetValueOrDefault(
                SwordWallHelper.ReminderKey(item.Instance, item.Scene, boss)) != 1)
            return false;
        try { SwordWallHelper.ValidateEntry(role, config, config.GetMap(item.Instance, item.Scene), 0); }
        catch (GameplayException) { return false; }
        return true;
    }

    /// <summary>复制墓碑固定刷新坐标；击退后的临时坐标不改变卷匹配和导航索引。</summary>
    /// <param name="monster">已持场景门的真实实体。</param><returns>原生一条BOSS状态。</returns>
    private static (int Id, int X, int Y, int Blood, double Revive, int Index) SwordWallBossRow(MonsterInfo monster) =>
        (monster.HomeSpawn.MonsterId, monster.HomeSpawn.X, monster.HomeSpawn.Y,
            monster.Hp > 0 ? Math.Clamp((int)decimal.Ceiling(monster.Hp * 100 / monster.HpMax), 1, 100) : 0,
            monster.Hp <= 0 && monster.RespawnAt > 0 ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000d +
                Math.Max(0, monster.RespawnAt - Environment.TickCount64) / 1000d : 0,
            SwordWallSpawnIndex(monster.HomeSpawn.Key));

    /// <summary>编码固定客户端四int、double、int的BOSS列表布局。</summary>
    /// <param name="instance">副本。</param><param name="scene">场景。</param>
    /// <param name="rows">独立状态快照。</param><returns>原生正文。</returns>
    private static byte[] SwordWallBossPacket(int instance, int scene,
        IReadOnlyCollection<(int Id, int X, int Y, int Blood, double Revive, int Index)> rows)
    {
        using GameByteWriter writer = new();
        writer.Int(instance); writer.Int(scene); writer.Int(rows.Count);
        foreach (var row in rows)
        {
            writer.Int(row.Id); writer.Int(row.X); writer.Int(row.Y); writer.Int(row.Blood);
            writer.Double(row.Revive); writer.Int(row.Index);
        }
        return writer.ToArray();
    }

    /// <summary>从离线固化刷新键恢复唯一的一基索引，拒绝无来源索引。</summary>
    /// <param name="key">sword-wall:场景:boss:索引。</param><returns>稳定索引。</returns>
    private static int SwordWallSpawnIndex(string key) =>
        int.TryParse(key.AsSpan(key.LastIndexOf(':') + 1), out int index) && index > 0
            ? index : throw new InvalidDataException("剑气长城刷新索引缺失。");
}
