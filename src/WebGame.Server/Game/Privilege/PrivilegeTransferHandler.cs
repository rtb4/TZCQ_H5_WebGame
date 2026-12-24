using System.Buffers.Binary;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// PrivilegeCC(C45/1)的地图内坐标传送。客户端 checkTransmit 先核对
/// SpecialAttrType.transferScene(34) 与 ScenesConfig.transferCd&gt;0，再发送两int目标格。
/// 服务端此前完全未注册45号系统，导致小地图点击传送无响应；这里按国战同场景瞬移
/// 的同一套权威规则接通，冷却与坐标同次提交，不使用客户端坐标作为奖励或伤害依据。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>登记45号特权系统的原生传送与回执。</summary>
    private void RegisterPrivilegeTransferHandlers()
    {
        RegisterBinary(45, 1, TransferInMapAsync);
    }

    /// <summary>校验无限传送特权、地图冷却与可通行格后瞬移，并回执下一个可用时间戳。</summary>
    /// <param name="session">持账号门的当前会话。</param>
    /// <param name="body">两个小端int：目标x、目标y。</param>
    /// <returns>坐标与冷却保存、S45/1回执完成的任务。</returns>
    private async Task TransferInMapAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("地图内传送请求长度无效。");
        int x = BinaryPrimitives.ReadInt32LittleEndian(body);
        int y = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        RoleInfo role = roles.Get(session);
        if (role.Hp <= 0)
            throw new GameplayException("角色死亡后不能传送。");
        // 34=transferScene，由TeQuanConfig[66]的无限传送特权提供；未获得时不得绕过。
        if (PrivilegeHelper.SpecialAttributes(role, config).GetValueOrDefault(34) < 1)
            throw new GameplayException("尚未获得地图内传送特权。");
        SceneInfo scene = config.GetMap(role.InstanceId, role.MapId);
        int cd = CombatEffectHelper.Number(scene.Definition, "transferCd");
        if (cd <= 0 || !scene.IsWalkable(x, y))
            throw new GameplayException("当前地图不支持传送或目标坐标不可通行。");
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (role.Game.Counters.GetValueOrDefault("privilege:transfer-until") > now)
            throw new GameplayException("传送冷却中，请稍后再试。");
        long until = now + cd;
        await CommitGameplayAsync(session, candidate =>
        {
            candidate.X = x;
            candidate.Y = y;
            candidate.Direction = 0;
            candidate.Game.Counters["privilege:transfer-until"] = checked((int)until);
        });
        // 瞬移打断既有寻路，避免下一次移动按旧路径做距离校验把角色拉回原点。
        session.Movement = null;
        session.ContinuousMoveStartedAt = 0;
        session.ContinuousMoveEndsAt = 0;
        // S45/1 postTransferResult 读取int transferCd；与国战143/33一致回传冷却结束时间戳，
        // 客户端 timeDiff(transferCd)&gt;0 时提示"传送CD中"。
        await SendAsync(session, 45, 1, Integers(checked((int)until)));
    }
}
