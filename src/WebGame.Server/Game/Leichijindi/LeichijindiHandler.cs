using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>雷池禁地面板（S1/16）：按副本返回守护兽的坐标、血量与下次复生时间。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>登记守护兽复生查询；正文是两个int（副本、场景），与客户端 sendBossReliveData 一致。</summary>
    private void RegisterLeichijindiHandlers() =>
        RegisterBinary(1, 16, QueryLeichijindiBossReliveAsync);

    /// <summary>返回四间守护兽BOSS房的真实复生状态，供面板显示「已复活 / N秒后复活」。</summary>
    /// <param name="session">已入游会话。</param><param name="body">副本号与场景号各一个int。</param>
    /// <returns>S1/16回包发送任务。</returns>
    private async Task QueryLeichijindiBossReliveAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("守护兽复生查询长度无效。");
        int fbId = BinaryPrimitives.ReadInt32LittleEndian(body);
        int sceneId = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        // 只回答雷池禁地自己的四间BOSS房；其它副本走原来的入口，不在这里伪造空状态。
        if (!LeichijindiHelper.IsBossFb(fbId) || sceneId != fbId)
        {
            using GameByteWriter empty = new();
            empty.Int(fbId); empty.Int(sceneId); empty.Int(0);
            await SendAsync(session, 1, 16, empty.ToArray());
            return;
        }
        RoleInfo role = roles.Get(session);
        // 本人就在这间房时读自己的场景归属（个人场景），否则按公共场景读服务器共享实体。
        long ownerActorId = role.InstanceId == fbId && role.MapId == sceneId
            ? SceneOwnerActorId(role) : 0;
        List<(int Id, int X, int Y, int Blood, double Revive, int Index)> rows = [];
        SemaphoreSlim gate = CombatGate(fbId, sceneId, ownerActorId);
        await gate.WaitAsync();
        try
        {
            // 查询与真正入场共用同一刷新分派：房间还没建立实体时按刷新点补建，索引与入场一致。
            EnsureMonsters(fbId, sceneId, ownerActorId);
            if (monsters.TryGetValue((fbId, sceneId, ownerActorId), out List<MonsterInfo>? entries))
                foreach (MonsterInfo monster in entries
                    .Where(value => !value.Removed && IsBossMonster(value))
                    .OrderBy(value => value.StableIndex))
                    rows.Add(SceneMonsterStateRow(monster));
        }
        finally
        {
            gate.Release();
        }
        // 场景门内只取快照，发送放在释放之后，保持账号门到场景门的现有顺序。
        UIMessage.SendUIMsg($"守护兽复生查询 {fbId}/{sceneId}：返回 {rows.Count} 只，"
            + $"首只复生 {(rows.Count > 0 ? (int)rows[0].Revive : 0)} 秒。");
        using GameByteWriter writer = new();
        writer.Int(fbId); writer.Int(sceneId); writer.Int(rows.Count);
        foreach ((int id, int x, int y, int blood, double revive, int index) in rows)
        {
            writer.Int(id); writer.Int(x); writer.Int(y); writer.Int(blood);
            writer.Double(revive); writer.Int(index);
        }
        await SendAsync(session, 1, 16, writer.ToArray());
    }
}
