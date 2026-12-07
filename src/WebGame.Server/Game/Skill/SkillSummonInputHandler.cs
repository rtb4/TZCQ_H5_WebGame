namespace WebGame.Server;

/// <summary>接受自有宝宝的客户端移动，服务端保留坐标、速度和战斗结算权威。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>在主人账号门内接受宝宝下一段路径；再取场景门，不扩张账号锁集合。</summary>
    /// <param name="session">准确主人连接。</param><param name="ownerRole">当前主人快照。</param>
    /// <param name="summon">已经确认属于该连接的宝宝或分身。</param>
    /// <param name="request">真实C0/11请求，来源和目标坐标均已提供。</param>
    /// <returns>校验及对其他场景成员同步完成的任务；过图残留请求静默忽略。</returns>
    private async Task MoveClientSkillSummonOwnedAsync(ClientSession session, RoleInfo ownerRole,
        SkillSummonInfo summon, Protocol.c2sEntityMove request)
    {
        SemaphoreSlim gate = CombatGate(summon.InstanceId, summon.SceneId, summon.SceneOwnerActorId);
        await gate.WaitAsync(session.InputStop.Token);
        try
        {
            long now = Environment.TickCount64;
            if (!IsCombatOwner(session) || !ReferenceEquals(summon.Owner, session) ||
                summon.Removed || summon.SceneDetached || summon.CountryWarSeason > 0 ||
                ownerRole.Hp <= 0 || summon.Hp <= 0 ||
                summon.ExpiresAt != 0 && summon.ExpiresAt <= now ||
                summon.InstanceId != ownerRole.InstanceId || summon.SceneId != ownerRole.MapId ||
                summon.SceneOwnerActorId != SceneOwnerActorId(ownerRole) ||
                request.SceneId != summon.SceneId && request.SceneId != summon.InstanceId)
                return;
            AdvanceSkillSummonClientMovement(summon, now);
            if (!CombatEffectHelper.CanMove(summon.Snapshot, config))
                return;
            int type = request.HasType ? request.Type : 1;
            if (type is < 1 or > 2)
                throw new InvalidDataException("宝宝移动类型无效。");
            int sourceX = request.SrcPos.X, sourceY = request.SrcPos.Y;
            int x = request.TarPos.X, y = request.TarPos.Y;
            MovementState? pending = summon.ClientMovement;
            (int X, int Y) reference = pending is null ? (summon.X, summon.Y) : (pending.ToX, pending.ToY);
            SceneInfo map = config.GetMap(summon.InstanceId, summon.SceneId);
            // 来源仅用于核对；宝宝同样不能通过客户端坐标穿墙、跳格或提前结算移动。
            if (!map.IsWalkable(sourceX, sourceY) || !map.IsWalkable(x, y) ||
                Math.Abs((long)sourceX - reference.X) > 1 || Math.Abs((long)sourceY - reference.Y) > 1 ||
                Distance(reference.X, reference.Y, x, y) > 2 ||
                !MapHelper.CanMove(map, summon.X, summon.Y, x, y))
                return;
            bool stoppingMove = sourceX == x && sourceY == y;
            if (stoppingMove && Distance(summon.X, summon.Y, x, y) > 1)
                return;
            Volatile.Write(ref summon.LastClientDriveAt, now);
            Volatile.Write(ref summon.ClientDriveUntil, Math.Max(summon.ClientDriveUntil, checked(now + 1500)));
            if (stoppingMove)
            {
                summon.ClientMovement = null;
                Volatile.Write(ref summon.LastClientStopAt, now);
                // 已经站定时不重复广播；首次有效停止仍终止其他客户端正在播放的路径。
                if (pending is null)
                    return;
                byte[] stop = PacketHelper.Write(output =>
                {
                    PacketHelper.Double(output, 1, summon.Handle);
                    PacketHelper.Nested(output, 2, PacketHelper.Position(summon.X, summon.Y));
                });
                await BroadcastCombatAsync(summon.InstanceId, summon.SceneId, 0, 12, stop,
                    excluded: session, ownerActorId: summon.SceneOwnerActorId);
                return;
            }
            if (pending is not null && pending.ToX == x && pending.ToY == y)
                return;
            int distance = checked((int)Distance(summon.X, summon.Y, x, y));
            if (distance == 0)
                return;
            double stepMilliseconds = SkillSummonSpeeds(summon).MoveMilliseconds / (type == 2 ? 2 : 1);
            int duration = (int)Math.Clamp(Math.Ceiling(distance * stepMilliseconds), 1, int.MaxValue);
            summon.ClientMovement = new(summon.X, summon.Y, x, y, type, now, duration);
            Volatile.Write(ref summon.ClientDriveUntil,
                Math.Max(summon.ClientDriveUntil, checked(now + duration + 1500)));
            Volatile.Write(ref summon.LastClientStopAt, 0);
            byte[] state = PacketHelper.Write(output =>
            {
                PacketHelper.Double(output, 1, summon.Handle);
                PacketHelper.Nested(output, 2, PacketHelper.Position(x, y));
                PacketHelper.Int(output, 3, type);
                PacketHelper.Nested(output, 4, PacketHelper.Position(reference.X, reference.Y));
            });
            // 主人已在本地执行路径，不把批准包回发给主人，避免S0/11再触发同一C0/11。
            await BroadcastCombatAsync(summon.InstanceId, summon.SceneId, 0, 11, state,
                excluded: session, ownerActorId: summon.SceneOwnerActorId);
        }
        finally { gate.Release(); }
    }
}
