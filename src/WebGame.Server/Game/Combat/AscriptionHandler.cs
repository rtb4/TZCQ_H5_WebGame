using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>
/// 固定客户端 Guanqia(S1)/74 BOSS归属查询。UserFbCC.sendGetAscription(handle) 上行一个double
/// 怪物句柄，客户端 postUpdateAscription → BelongPlayData 解析：
/// monterHandle(double)、belongHandle(double)、belongName(string)、belongGuild(double)、
/// belongHp(double)、belongMaxHp(double)、belongJob/Head/Lv/ReviveCount/ReviveAllCount(ints5)。
/// 服务端此前没有绑定74，回包永不到达，怪物头顶"归属：角色名"始终为空。
/// 归属取当前仇恨目标 TargetActorId（与攻击、法象BOSS详情同源），角色名用权威 RoleInfo.Name。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>按真实仇恨目标回报BOSS归属角色名；无归属时仍回完整空档，客户端据此隐藏归属标签。</summary>
    /// <param name="session">持账号门的查询会话。</param><param name="body">单个double怪物句柄。</param>
    /// <returns>1/74归属数据发送完成的任务。</returns>
    private async Task QueryAscriptionAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("归属查询请求长度无效。");
        long handle = BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(body)) is double value &&
            double.IsFinite(value) && value == Math.Truncate(value) ? (long)value : 0;
        RoleInfo role = roles.Peek(session);
        long owner = SceneOwnerActorId(role);
        SemaphoreSlim gate = CombatGate(role.InstanceId, role.MapId, owner);
        await gate.WaitAsync();
        try
        {
            EnsureMonsters(role.InstanceId, role.MapId, owner);
            MonsterInfo? monster = monsters.GetValueOrDefault((role.InstanceId, role.MapId, owner))?
                .FirstOrDefault(value => value.Handle == handle && !value.Removed);

            long belongActorId = monster?.TargetActorId ?? 0;
            RoleInfo? belong = belongActorId == 0 ? null : roles.Find(belongActorId);
            string belongName = belong?.Name ?? "";
            string guildName = belong?.Game.Guild.GuildName ?? "";
            long belongHandle = belong is null ? 0 : EntityHandle(belong);
            double belongHp = monster is null ? 0 : (double)monster.Hp;
            double belongMaxHp = monster is null ? 0 : (double)monster.HpMax;

            using GameByteWriter writer = new();
            writer.Double(handle);
            writer.Double(belongHandle);
            writer.String(belongName);
            // belongGuild 客户端33位服务器组编号；本地单服无预定义组名表，写0避免误显示。
            writer.Double(0);
            writer.Double(belongHp);
            writer.Double(belongMaxHp);
            writer.Int(belong?.Job ?? 0);
            writer.Int(0); // belongHead：外观编号由实体实时表现下发，查询包留0。
            writer.Int(belong?.Level ?? 0);
            writer.Int(0); // belongReviveCount
            writer.Int(0); // belongReviveAllCount
            await SendAsync(session, 1, 74, writer.ToArray());
        }
        finally { gate.Release(); }
    }
}
