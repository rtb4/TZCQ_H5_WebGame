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
        // 首领存活预览不是传送请求，不核查消费条件、普通挂机白名单或跨服入口。
        SceneInfo map = config.GetMap(instance, scene);
        RoleInfo role = roles.Get(session);
        long ownerActorId = role.InstanceId == instance && role.MapId == scene
            ? SceneOwnerActorId(role) : 0;
        if (ownerActorId == 0 && (CombatEffectHelper.Number(map.InstanceDefinition, "isPublic") != 1 ||
            CombatEffectHelper.Number(map.InstanceDefinition, "cross") != 0))
        {
            // 私有或跨服目录不属于本地共享实体；合法空列表不会伪造另一角色或跨服的BOSS状态。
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
}
