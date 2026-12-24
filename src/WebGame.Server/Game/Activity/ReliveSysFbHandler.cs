using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>岁典夺宝（关卡 1 号系统 / ZsBoss 32 号系统）原生实体数量、副本倒计时与 BOSS 状态查询协议。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>固定客户端 PackageID.ZsBoss。</summary>
    private const byte ReliveSysFbSystem = 32;
    /// <summary>固定客户端 PackageID.Guanqia（UserFb / LandBossCC 共用入口）。</summary>
    private const byte ReliveSysFbFbSystem = 1;

    /// <summary>注册 LandBossCC/UserFb 的岁典夺宝实体数量与 BOSS 状态查询。</summary>
    private void RegisterReliveSysFbHandlers()
    {
        RegisterBinary(ReliveSysFbFbSystem, 100, QueryReliveSysFbEntityInfoAsync);
        RegisterBinary(ReliveSysFbSystem, 101, QueryReliveSysFbBossStateAsync);
        RegisterBinary(ReliveSysFbSystem, 102, QueryReliveSysFbBossDeathAsync);
    }

    /// <summary>
    /// 响应 C1/100（UserFb.sendEntityInfo）：按客户端请求的 fbId/sceneId/ext 与 bossId 列表，
    /// 返回 S1/100 原生实体数量包 (fbId,sceneId,ext,count,[bossId,entityNum]...)。
    /// 岁典夺宝 30000 返回当前场次内存活 BOSS 实体数（击杀后归 0），使 BOSS 面板数量不再恒为 0；
    /// 其他地图无本地实体数量依据，全部返回 0，不伪造数量。
    /// </summary>
    private async Task QueryReliveSysFbEntityInfoAsync(ClientSession session, byte[] body)
    {
        if (body.Length < 16) throw new InvalidDataException("实体数量查询长度无效。");
        int instance = BinaryPrimitives.ReadInt32LittleEndian(body);
        int scene = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        int ext = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8));
        int count = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(12));
        if (count < 0 || count > 256 || body.Length != 16 + checked(count * 4))
            throw new InvalidDataException("实体数量查询条目数量无效。");
        List<int> requested = new(count);
        for (int index = 0; index < count; index++)
            requested.Add(BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(16 + index * 4)));
        Dictionary<int, int> alive = [];
        if (ReliveSysFbHelper.IsMap(instance, scene) && requested.Count > 0)
        {
            HashSet<int> aliveBoss = (await SnapshotReliveSysFbBossAsync()).Alive;
            foreach (int bossId in requested.Distinct())
                alive[bossId] = aliveBoss.Contains(bossId) ? 1 : 0;
        }
        using GameByteWriter writer = new();
        writer.Int(instance); writer.Int(scene); writer.Int(ext); writer.Int(requested.Count);
        foreach (int bossId in requested)
        {
            writer.Int(bossId);
            writer.Int(alive.GetValueOrDefault(bossId));
        }
        await SendAsync(session, ReliveSysFbFbSystem, 100, writer.ToArray());
    }

    /// <summary>
    /// 下发 S1/13（Guanqia.postFbTime）：三个 int 依次为 fbId、剩余秒数、进入时刻（Unix 秒），
    /// 与客户端 UserFb.postFbTime 的 record[fbId] = serverTime + 1000*剩余秒数 对齐，
    /// 使 NavBackEarthFbView 原生倒计时与 fbTime 到期强离使用同一剩余时间。
    /// 不在岁典夺宝时发送剩余 0 清理旧记录。
    /// </summary>
    private async Task SendReliveSysFbTimeAsync(ClientSession session, RoleInfo role)
    {
        if (!ReliveSysFbHelper.IsMap(role.InstanceId, role.MapId))
        {
            await ClearReliveSysFbTimeAsync(session);
            return;
        }
        DateTimeOffset now = ReliveSysFbHelper.Now();
        int entered = role.Game.Counters.GetValueOrDefault(ReliveSysFbHelper.EntryCounterKey);
        int remaining = ReliveSysFbHelper.RemainingSeconds(config, role, now);
        await SendAsync(session, ReliveSysFbFbSystem, 13, Integers(role.InstanceId, remaining, entered));
    }

    /// <summary>离开岁典夺宝时下发剩余时间 0，清除客户端 iFb.record[30000] 的原生倒计时记录。</summary>
    private Task ClearReliveSysFbTimeAsync(ClientSession session) =>
        SendAsync(session, ReliveSysFbFbSystem, 13, Integers(ReliveSysFbHelper.FbId, 0, 0));

    /// <summary>响应 C32/101：按配置目录返回 (bossId,state)，0已击杀/1存活/2未出生。</summary>
    private async Task QueryReliveSysFbBossStateAsync(ClientSession session, byte[] body)
    {
        IReadOnlyList<int> bossIds = ReliveSysFbHelper.BossIds(config);
        (HashSet<int> found, HashSet<int> alive) = await SnapshotReliveSysFbBossAsync();
        using GameByteWriter writer = new();
        writer.Int(bossIds.Count);
        foreach (int bossId in bossIds)
        {
            int state = !found.Contains(bossId) ? 2 : alive.Contains(bossId) ? 1 : 0;
            writer.Int(bossId);
            writer.Int(state);
        }
        await SendAsync(session, ReliveSysFbSystem, 101, writer.ToArray());
    }

    /// <summary>响应 C32/102：返回当前场内已击杀的岁典夺宝 BOSS 数量。</summary>
    private Task QueryReliveSysFbBossDeathAsync(ClientSession session, byte[] body) =>
        SendReliveSysFbBossDeathAsync(session);

    /// <summary>
    /// 主动下发 S32/102（LandBossCC.postBackEarthFbMonsterNum）：当前场内已击杀的岁典夺宝 BOSS 数量。
    /// 客户端 LandBossCC.backEarthFbMonsterDeath 由该帧更新并触发活动红点/进入按钮红点刷新；
    /// 进入 30000 后与击杀/复生后调用，使红点在未主动查询时也能即时更新。
    /// </summary>
    private async Task SendReliveSysFbBossDeathAsync(ClientSession session)
    {
        (HashSet<int> found, HashSet<int> alive) = await SnapshotReliveSysFbBossAsync();
        List<int> bossIds = ReliveSysFbHelper.BossIds(config).ToList();
        int dead = bossIds.Count(id => found.Contains(id) && !alive.Contains(id));
        using GameByteWriter writer = new();
        writer.Int(dead);
        await SendAsync(session, ReliveSysFbSystem, 102, writer.ToArray());
    }

    /// <summary>
    /// 在死亡/复生确认后的场景门内计算并排队 S32/102 场景广播（调用方须已持场景门）。
    /// 与 C32/102 查询共用同一判定：配置 BOSS 目录中存在且未存活（已击杀）的实体数量。
    /// 复用 swordWallEvents 队列，在释放场景门后由 FlushSwordWallEventsAsync 实际发送。
    /// </summary>
    /// <param name="monster">状态已确认变化的岁典夺宝 BOSS。</param>
    /// <param name="excluded">正在接收全量入场的准确会话。</param>
    private void QueueReliveSysFbBossDeath(MonsterInfo monster, ClientSession? excluded = null)
    {
        if (!ReliveSysFbHelper.IsMap(monster.InstanceId, monster.SceneId) ||
            !ReliveSysFbHelper.IsBoss(monster.Spawn.MonsterId)) return;
        HashSet<int> found = [];
        HashSet<int> alive = [];
        if (monsters.TryGetValue((monster.InstanceId, monster.SceneId, monster.SceneOwnerActorId),
                out List<MonsterInfo>? entries))
        {
            foreach (MonsterInfo entry in entries)
            {
                if (entry.Removed || !ReliveSysFbHelper.IsBoss(entry.Spawn.MonsterId)) continue;
                found.Add(entry.Spawn.MonsterId);
                if (entry.Hp > 0 && !entry.Reserved) alive.Add(entry.Spawn.MonsterId);
            }
        }
        List<int> bossIds = ReliveSysFbHelper.BossIds(config).ToList();
        int dead = bossIds.Count(id => found.Contains(id) && !alive.Contains(id));
        using GameByteWriter writer = new();
        writer.Int(dead);
        QueueSwordWallSceneEvent(monster, ReliveSysFbSystem, 102, writer.ToArray(), excluded);
    }

    /// <summary>
    /// 响应 C1/93 查询岁典夺宝 30000：仅当查询角色正位于 30000 场次时，在战斗门内返回当前场次
    /// 全部 BOSS（273001-273008）的真实血量百分比与死亡墓碑（Blood=0）；其他位置返回空列表，
    /// 不泄露/伪造场次状态，也不因查询创建未激活场景。与入场 S1/93 共用 SceneBossStatePacket 布局。
    /// </summary>
    private async Task QueryReliveSysFbBossesAsync(ClientSession session, int instance, int scene)
    {
        RoleInfo role = roles.Get(session);
        byte[] body;
        if (ReliveSysFbHelper.IsMap(role.InstanceId, role.MapId))
        {
            SemaphoreSlim gate = CombatGate(instance, scene, 0);
            await gate.WaitAsync();
            try
            {
                MonsterInfo[] entries = monsters.TryGetValue((instance, scene, 0L), out List<MonsterInfo>? list)
                    ? list.ToArray() : [];
                body = SceneBossStatePacket(instance, scene, entries);
            }
            finally { gate.Release(); }
        }
        else
        {
            using GameByteWriter empty = new();
            empty.Int(instance); empty.Int(scene); empty.Int(0);
            body = empty.ToArray();
        }
        await SendAsync(session, 1, 93, body);
    }

    /// <summary>在场景门内只读快照当前岁典夺宝 BOSS 实体的存在与存活集合。</summary>
    private async Task<(HashSet<int> Found, HashSet<int> Alive)> SnapshotReliveSysFbBossAsync()
    {
        HashSet<int> found = [];
        HashSet<int> alive = [];
        SemaphoreSlim gate = CombatGate(ReliveSysFbHelper.FbId, ReliveSysFbHelper.SceneId, 0);
        await gate.WaitAsync();
        try
        {
            if (monsters.TryGetValue((ReliveSysFbHelper.FbId, ReliveSysFbHelper.SceneId, 0L),
                    out List<MonsterInfo>? entries))
            {
                foreach (MonsterInfo monster in entries)
                {
                    if (monster.Removed || !ReliveSysFbHelper.IsBoss(monster.Spawn.MonsterId)) continue;
                    found.Add(monster.Spawn.MonsterId);
                    if (monster.Hp > 0 && !monster.Reserved) alive.Add(monster.Spawn.MonsterId);
                }
            }
        }
        finally { gate.Release(); }
        return (found, alive);
    }
}
