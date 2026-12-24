using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>向原生UserFb提供本服真实怪物存活及复生状态，供挂机AI选图与选首领。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>读取公共BOSS及本人当前私有场景状态，不以查询替代入场资格。</summary>
    /// <param name="session">准确会话。</param><param name="body">副本和场景两个int。</param>
    /// <returns>S1/93真实快照发送任务。</returns>
    private async Task QueryAutoPlayBossesAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8) throw new InvalidDataException("挂机怪物查询长度无效。");
        int instance = BinaryPrimitives.ReadInt32LittleEndian(body);
        int scene = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        if (SwordWallHelper.IsMap(instance, scene))
        {
            await QuerySwordWallBossesAsync(session, body);
            return;
        }
        // 同一原生查询由地图归属唯一分流，专属副本继续沿原模块校验个人场景与资格。
        if (DragonDungeonHelper.IsMap(instance, scene))
        {
            await QueryDragonBossReviveAsync(session, body);
            return;
        }
        // 岁典夺宝 30000 为公共限时副本：仅当前场次内角色可读取本场真实 BOSS 血量与死亡墓碑，不创建未激活场景。
        if (ReliveSysFbHelper.IsMap(instance, scene))
        {
            await QueryReliveSysFbBossesAsync(session, instance, scene);
            return;
        }
        // 首领存活预览不是传送请求，不核查消费条件、普通挂机白名单或跨服入口。
        SceneInfo map = config.GetMap(instance, scene);
        RoleInfo role = roles.Get(session);
        long ownerActorId = role.InstanceId == instance && role.MapId == scene
            ? SceneOwnerActorId(role) : 0;
        if (ownerActorId == 0 && CombatEffectHelper.Number(map.InstanceDefinition, "isPublic") != 1 &&
            !YaochiShrineHelper.IsMap(instance, scene) &&
            !WestJourneyGodWorldHelper.IsMap(instance, scene) &&
            !IsHolyRelicMap(instance, scene) &&
            !IsShuraBattleMap(instance, scene) &&
            !IsMainlandTrialMap(instance, scene))
        {
            // 私有副本（isPublic!=1）的个人实体不属于旁观者，回空列表；
            // 公共图即使原服标 cross=1 也一律由本服实体承载（OpenAllInstances 下每张有
            // InstanceConfig.minMapShowIds 的图都补了 local-highland-seed 种子，如焚烬魔殿
            // 111005/紫霄初径 112001/风沙荒原 113001 各 10 只）。旧条件还把 cross!=0 当跨服
            // 目录，于是这些图查询恒回 0 条，把进图推送画好的小地图 BOSS 图标与复活倒计时
            // 覆盖成空，表现为“时有时无”。
            // 瑶池圣地二三层原服 cross=1 走跨服，本服已按本地公共广场承载实体，
            // 这里若继续按 cross!=0 返回空包，面板就永远拿不到BOSS刷新倒计时。
            // 西游界(37001~37009)与封神大世界/战场/试炼(36600~36616)同样是 isPublic=0、
            // 跨服图，原服靠跨服进程刷 BOSS；本服按本地公共场景铺怪，回包必须带真实刷新倒计时，
            // 否则「存活情况 X/Y」与地图上的「x只」永远是 0。
            using GameByteWriter empty = new();
            empty.Int(instance); empty.Int(scene); empty.Int(0);
            await SendAsync(session, 1, 93, empty.ToArray());
            return;
        }
        List<(int Id, int X, int Y, int Blood, double Respawn, int Index)> rows = [];
        SemaphoreSlim gate = CombatGate(instance, scene, ownerActorId);
        await gate.WaitAsync();
        try
        {
            if (monsters.TryGetValue((instance, scene, ownerActorId), out List<MonsterInfo>? entries))
            {
                int bossIndex = 0;
                foreach (MonsterInfo monster in entries.Where(IsBossMonster).OrderBy(value => value.StableIndex))
                {
                    if (monster.Removed) continue;
                    rows.Add(SceneMonsterStateRow(monster,
                        IsFireDragonLandMap(instance, scene) ? ++bossIndex : null));
                }
            }
            else
            {
                // 查询与真正创建实体共用刷新分派，索引必须与EnsureMonsters完全一致。
                int index = 0, bossIndex = 0;
                foreach (MonsterSpawn spawn in MonsterSpawns(instance, scene, ownerActorId, map))
                {
                    for (int count = 0; count < spawn.Count; count++)
                    {
                        // 索引按全部实例展开；小怪不入墓碑列表，但仍占原创建顺序。
                        index = checked(index + 1);
                        if (IsBossMonster(spawn.MonsterId))
                            rows.Add((spawn.MonsterId, spawn.X, spawn.Y, 100, 0,
                                IsFireDragonLandMap(instance, scene) ? ++bossIndex : index));
                    }
                }
            }
        }
        finally { gate.Release(); }
        // 场景门内仅取快照，发送发生在释放之后，遵守账号门到场景门的现有顺序。
        using GameByteWriter writer = new();
        writer.Int(instance); writer.Int(scene); writer.Int(rows.Count);
        foreach (var row in rows)
        {
            writer.Int(row.Id); writer.Int(row.X); writer.Int(row.Y); writer.Int(row.Blood);
            writer.Double(row.Respawn); writer.Int(row.Index);
        }
        await SendAsync(session, 1, 93, writer.ToArray());
    }

    /// <summary>
    /// 圣体遗迹四图及其跨服镜像（26701~26708，苍天神域／先天秘境／荒古禁地／混沌遗迹）。
    /// 原服 isPublic=0、跨服镜像 cross=1，本身都在跨服进程刷 BOSS；本服按本地公共场景铺怪
    /// （InstanceConfig.minMapShowIds 每图 6 只）。不放进白名单时 1/93 回空包，
    /// 面板「存活情况 0/6」与地图上的怪数永远是 0，进图也看不到 BOSS。
    /// </summary>
    /// <param name="instance">副本编号。</param><param name="scene">场景编号。</param>
    /// <returns>26701~26708 自身场景时为 true。</returns>
    private static bool IsHolyRelicMap(int instance, int scene) =>
        instance == scene && scene is >= 26701 and <= 26708;

    /// <summary>
    /// 修罗战域四图（261401~261404，场景 36701~36704）。原服是 BossPlazeConfig 类型6 的跨服广场
    /// （isPublic=1、cross=1），BOSS 由跨服进程投放；本服已在 monster-spawns 里按
    /// BossPlazeConfig/6/261404/268009~268012 铺四只本地实体。不放进白名单时
    /// 1/93 按「isPublic!=1 || cross!=0」判成跨服目录直接回零行，小地图就只剩客户端按固定配置
    /// 猜出来的图标——位置与复活倒计时时有时无；放进白名单后回包带真实坐标、血量与复生时刻。
    /// </summary>
    /// <param name="instance">副本编号。</param><param name="scene">场景编号。</param>
    /// <returns>261401~261404 与其固定场景 36701~36704 配对时为 true。</returns>
    private static bool IsShuraBattleMap(int instance, int scene) =>
        instance is >= 261401 and <= 261404 && scene == instance - 261401 + 36701;

    /// <summary>
    /// 神龙大陆主线试炼七图（LandMainlineMapEnterConfig 序 1~7 的 fbId 31350~31356，场景同号）。
    /// 原服 InstanceConfig 标 personalFb=1、isPublic=0，双首领由主线玩法在个人场景投放；
    /// 本服按本地公共场景铺怪（AddMinMapSeed 每模板一只 + AddMainlandTrialSeeds 补小怪），
    /// 不走 SceneOwnerActorId 的个人归属，玩家在图中时归属仍为 0。不放进白名单，
    /// 1/93 会按 isPublic!=1 直接回零行，小地图就永远没有 BOSS 位置与复活倒计时。
    /// </summary>
    /// <param name="instance">副本编号。</param><param name="scene">场景编号。</param>
    /// <returns>31350~31356 自身场景时为 true。</returns>
    private static bool IsMainlandTrialMap(int instance, int scene) =>
        instance == scene && scene is >= 31350 and <= 31356;
}
