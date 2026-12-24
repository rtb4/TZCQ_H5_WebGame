using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>封神大世界与西游界面板的实体数量查询（C1/100）及这些副本的本地公共场景口径。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>注册原生 UserFb.sendEntityInfo 的 100 号请求。</summary>
    private void RegisterFbEntityInfoHandlers()
    {
        // UserFb.sendEntityInfo(fbId, sceneId, ext, ids) → sendBytes(100)，正文四个int头 + 逐模板id。
        // 封神大世界面板与地图上的「x只」徽标都靠 postEntityInfo 回包里的 (monsterId, 数量) 取数。
        RegisterBinary(1, 100, QueryFbEntityInfoAsync);
    }

    /// <summary>回包封神/西游副本内逐模板的真实存活数量。</summary>
    /// <param name="session">准确会话。</param><param name="body">副本、场景、扩展值与模板id列表。</param>
    /// <returns>S1/100 数量回包任务。</returns>
    private async Task QueryFbEntityInfoAsync(ClientSession session, byte[] body)
    {
        if (body.Length < 16) throw new InvalidDataException("实体数量查询长度无效。");
        int fbId = BinaryPrimitives.ReadInt32LittleEndian(body);
        int sceneId = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        int ext = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8));
        int count = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(12));
        if (count is < 0 or > 256 || body.Length != 16 + count * sizeof(int))
            throw new InvalidDataException("实体数量查询正文无效。");
        int[] ids = new int[count];
        for (int index = 0; index < count; index++)
            ids[index] = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(16 + index * sizeof(int)));
        RoleInfo role = roles.Get(session);
        // 只有角色确实站在这张图里才按个人归属统计，其余情况按公共场景（归属0）取数。
        long owner = role.InstanceId == fbId && role.MapId == sceneId ? SceneOwnerActorId(role) : 0;
        // 面板会按本地配置逐图查询；万一副本与场景没有关联，也要回全零而不是抛错弹窗。
        if (!config.IsOpenMap(fbId, sceneId))
        {
            await SendEntityCountsAsync(session, fbId, sceneId, ext, ids, []);
            return;
        }
        SceneInfo map = config.GetMap(fbId, sceneId);
        HashSet<int> wanted = [.. ids];
        Dictionary<int, int> alive = [];
        SemaphoreSlim gate = CombatGate(fbId, sceneId, owner);
        await gate.WaitAsync();
        try
        {
            if (monsters.TryGetValue((fbId, sceneId, owner), out List<MonsterInfo>? entries))
            {
                foreach (MonsterInfo monster in entries)
                {
                    int monsterId = monster.Spawn.MonsterId;
                    if (monster.Removed || monster.Hp <= 0 || !wanted.Contains(monsterId)) continue;
                    alive[monsterId] = alive.GetValueOrDefault(monsterId) + 1;
                }
            }
            else
            {
                // 还没人进图时按刷新点展开后的初始数量回包，查询与真正建实体共用同一份 MonsterSpawns。
                foreach (MonsterSpawn spawn in MonsterSpawns(fbId, sceneId, owner, map))
                {
                    if (!wanted.Contains(spawn.MonsterId)) continue;
                    alive[spawn.MonsterId] = alive.GetValueOrDefault(spawn.MonsterId) + Math.Max(1, spawn.Count);
                }
            }
        }
        finally { gate.Release(); }
        await SendEntityCountsAsync(session, fbId, sceneId, ext, ids, alive);
    }

    /// <summary>按四int头加逐模板（id,数量）编码 S1/100。</summary>
    /// <param name="session">目标会话。</param><param name="fbId">副本编号。</param><param name="sceneId">场景编号。</param>
    /// <param name="ext">客户端扩展值，原样回送。</param><param name="ids">客户端想要的模板编号。</param>
    /// <param name="alive">模板到存活数量的真实映射；缺失按零。</param>
    /// <returns>回包任务。</returns>
    private async Task SendEntityCountsAsync(ClientSession session, int fbId, int sceneId, int ext,
        int[] ids, Dictionary<int, int> alive)
    {
        using GameByteWriter writer = new();
        writer.Int(fbId); writer.Int(sceneId); writer.Int(ext); writer.Int(ids.Length);
        foreach (int id in ids)
        {
            writer.Int(id);
            writer.Int(alive.GetValueOrDefault(id));
        }
        await SendAsync(session, 1, 100, writer.ToArray());
    }
}

/// <summary>西游界与封神大世界按本地公共场景承载，存活查询不能按原服跨服/私有口径回空。</summary>
public static class WestJourneyGodWorldHelper
{
    /// <summary>判断实例是否为本服本地承载的西游界/封神大世界场景。</summary>
    /// <param name="instanceId">副本编号。</param>
    /// <param name="sceneId">场景编号。</param>
    /// <returns>属于这二十一张图时为真。</returns>
    public static bool IsMap(int instanceId, int sceneId) =>
        instanceId is >= 36600 and <= 36616 || instanceId is >= 37001 and <= 37009;
}
