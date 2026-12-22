namespace WebGame.Server;

/// <summary>
/// 自动打怪寻路（S1/63）：客户端 AiMgr 每 200ms 发一次 next-pos 请求，
/// 服务端据此回一个可站立的落点，客户端再驱动主角色走过去。
/// 旧实现完全没有这个处理器，AI 永远拿不到路径点，表现得像“自动打怪没响应”，
/// 人物停在原地不进攻击距离，于是打怪不掉血。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>寻路只回一个落点，客户端用 handle % 长度 取下标，单点最稳。</summary>
    private const int MaxPathCells = 1;

    /// <summary>只对配置里真实存活的怪物回路径，超过该距离视为无可达目标。</summary>
    private const int MaxPathSearchDistance = 60;

    /// <summary>绑定原生 S1/63 寻路请求；请求与回执都是 protobuf，正文手工编解码。</summary>
    private void RegisterAutoPathHandlers() => RegisterBinary(1, 63, NextPositionAsync);

    /// <summary>按场景现有怪物选择最近目标并回一个可通行落点。</summary>
    /// <param name="session">当前会话。</param><param name="body">protobuf：handle(double) + typeList(int32 数组)。</param>
    /// <returns>寻路回执发送完成。</returns>
    private async Task NextPositionAsync(ClientSession session, byte[] body)
    {
        double handle = 0;
        int offset = 0;
        while (offset < body.Length)
        {
            ulong tag = ReadVarint(body, ref offset, out bool ok);
            if (!ok)
                throw new InvalidDataException("寻路请求标签无效。");
            int field = (int)(tag >> 3), wire = (int)(tag & 7);
            switch (wire)
            {
                case 0:
                    _ = ReadVarint(body, ref offset, out ok);
                    if (!ok) throw new InvalidDataException("寻路请求变长字段无效。");
                    break;
                case 1:
                    if (offset + 8 > body.Length) throw new InvalidDataException("寻路请求句柄长度无效。");
                    // 只关心 field1 的 double 句柄；其余 fixed64 字段（例如预留字段）直接跳过。
                    if (field == 1) handle = System.Buffers.Binary.BinaryPrimitives.ReadDoubleLittleEndian(
                        body.AsSpan(offset));
                    offset += 8;
                    break;
                case 2:
                    int length = (int)ReadVarint(body, ref offset, out ok);
                    if (!ok || length < 0 || offset + length > body.Length)
                        throw new InvalidDataException("寻路请求长度字段无效。");
                    offset += length;
                    break;
                case 5:
                    if (offset + 4 > body.Length) throw new InvalidDataException("寻路请求定长字段无效。");
                    offset += 4;
                    break;
                default:
                    throw new InvalidDataException("寻路请求线格式无效。");
            }
        }
        RoleInfo role = roles.Peek(session);
        long owner = SceneOwnerActorId(role);
        (int InstanceId, int SceneId, long OwnerActorId) key = (role.InstanceId, role.MapId, owner);
        EnsureMonsters(role.InstanceId, role.MapId, owner);
        if (!monsters.TryGetValue(key, out List<MonsterInfo>? scene))
        {
            await SendNextPositionAsync(session, EntityHandle(role), []);
            return;
        }
        MonsterInfo? target = handle >= 1
            ? scene.FirstOrDefault(value => value.Handle == handle && value.Hp > 0 && !value.Removed)
            : null;
        // 句柄失效（客户端缓存的旧实体）时退回“离角色最近的存活怪物”，避免 AI 直接停摆。
        target ??= scene.Where(value => value.Hp > 0 && !value.Removed)
            .OrderBy(value => (long)(value.Spawn.X - role.X) * (value.Spawn.X - role.X) +
                (long)(value.Spawn.Y - role.Y) * (value.Spawn.Y - role.Y))
            .FirstOrDefault();
        if (target is null)
        {
            await SendNextPositionAsync(session, EntityHandle(role), []);
            return;
        }
        int distance = Math.Abs(target.Spawn.X - role.X) + Math.Abs(target.Spawn.Y - role.Y);
        if (distance > MaxPathSearchDistance)
        {
            await SendNextPositionAsync(session, EntityHandle(role), []);
            return;
        }
        SceneInfo? map = config.GetMap(role.InstanceId, role.MapId);
        List<(int X, int Y)> points = [];
        if (map is not null && WalkablePoint(map, target.Spawn.X, target.Spawn.Y) is (int x, int y))
            points.Add((x, y));
        await SendNextPositionAsync(session, EntityHandle(role), points);
    }

    /// <summary>怪物脚下不可站立时在其周围逐圈找最近可通行格，客户端拒绝负坐标。</summary>
    /// <param name="map">已载入场景。</param><param name="x">目标横坐标。</param><param name="y">目标纵坐标。</param>
    /// <returns>可通行格；周围四圈内都不可走时为空。</returns>
    private static (int X, int Y)? WalkablePoint(SceneInfo map, int x, int y)
    {
        if (x >= 0 && y >= 0 && map.IsWalkable(x, y))
            return (x, y);
        for (int radius = 1; radius <= 4; radius++)
        {
            for (int dx = -radius; dx <= radius; dx++)
                for (int dy = -radius; dy <= radius; dy++)
                {
                    if (Math.Abs(dx) != radius && Math.Abs(dy) != radius) continue;
                    int nx = x + dx, ny = y + dy;
                    if (nx >= 0 && ny >= 0 && map.IsWalkable(nx, ny))
                        return (nx, ny);
                }
        }
        return null;
    }

    /// <summary>按 s2cNextPos 布局回写：field1 为移动实体句柄，field2 为坐标点列表。</summary>
    /// <param name="session">当前会话。</param><param name="handle">要移动的实体句柄（主角色）。</param>
    /// <param name="points">可通行落点；空列表表示当前无目标。</param>
    /// <returns>S1/63 发送完成。</returns>
    private Task SendNextPositionAsync(ClientSession session, long handle, List<(int X, int Y)> points)
    {
        using MemoryStream stream = new();
        stream.WriteByte(0x09);
        Span<byte> buffer = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteDoubleLittleEndian(buffer, handle);
        stream.Write(buffer);
        foreach ((int x, int y) in points.Take(MaxPathCells))
        {
            using MemoryStream point = new();
            WriteVarintField(point, 1, (ulong)x);
            WriteVarintField(point, 2, (ulong)y);
            stream.WriteByte(0x12);
            WriteVarint(stream, (ulong)point.Length);
            point.Position = 0;
            point.CopyTo(stream);
        }
        return SendAsync(session, 1, 63, stream.ToArray());
    }

    /// <summary>写入一个小端变长整数字段。</summary>
    /// <param name="stream">目标流。</param><param name="field">字段号。</param><param name="value">非负数值。</param>
    private static void WriteVarintField(Stream stream, int field, ulong value)
    {
        WriteVarint(stream, (ulong)((field << 3) | 0));
        WriteVarint(stream, value);
    }

    /// <summary>写一个无符号变长整数（protobuf base-128）。</summary>
    /// <param name="stream">目标流。</param><param name="value">数值。</param>
    private static void WriteVarint(Stream stream, ulong value)
    {
        do
        {
            byte current = (byte)(value & 0x7F);
            value >>= 7;
            stream.WriteByte(value == 0 ? current : (byte)(current | 0x80));
        }
        while (value != 0);
    }

    /// <summary>读一个无符号变长整数，越界或超长时返回失败而不是抛异常。</summary>
    /// <param name="body">来源正文。</param><param name="offset">读取位置，成功后前移。</param>
    /// <param name="ok">是否成功读取完整变长整数。</param>
    /// <returns>已解码数值。</returns>
    private static ulong ReadVarint(byte[] body, ref int offset, out bool ok)
    {
        ulong result = 0;
        for (int shift = 0; shift < 64; shift += 7)
        {
            if (offset >= body.Length)
            {
                ok = false;
                return 0;
            }
            byte current = body[offset++];
            result |= (ulong)(current & 0x7F) << shift;
            if ((current & 0x80) == 0)
            {
                ok = true;
                return result;
            }
        }
        ok = false;
        return 0;
    }
}
