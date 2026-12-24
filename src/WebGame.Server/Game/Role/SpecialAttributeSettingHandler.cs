namespace WebGame.Server;

/// <summary>复用原生Setting取消特殊属性协议，开关事实与角色同次保存。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>按真实两个int读取属性与取消标记，开放已实现的法象双倍(528)与次元挖矿双倍(517)设置。</summary>
    /// <param name="session">持账号门的角色会话。</param><param name="body">属性号、取消标记。</param>
    /// <returns>保存及原生设置同步完成任务。</returns>
    private async Task SetCancelledSpecialAttributeAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("特殊属性设置长度无效。");
        int id = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(body);
        int cancelled = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        if ((id != 528 && id != DimensionLodeHelper.DoubleSpecialAttr) || cancelled is not (0 or 1))
            throw new GameplayException("当前特殊属性设置尚未接通。");
        RoleInfo role = roles.Get(session);
        if (role.Game.CancelledSpecialAttributes.Contains(id) != (cancelled == 1))
            role = await CommitGameplayAsync(session, candidate =>
            {
                if (cancelled == 1) candidate.Game.CancelledSpecialAttributes.Add(id);
                else candidate.Game.CancelledSpecialAttributes.Remove(id);
            });
        await SendCancelledSpecialAttributesAsync(session, role);
    }

    /// <summary>编码Setting.postCancelSpecialAttr的数量及取消属性列表。</summary>
    /// <param name="session">接收设置的会话。</param><param name="role">已提交角色。</param>
    /// <returns>S0/85发送完成任务。</returns>
    private Task SendCancelledSpecialAttributesAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, 0, 85, Integers(new[] { role.Game.CancelledSpecialAttributes.Count }
            .Concat(role.Game.CancelledSpecialAttributes.Order()).ToArray()));
}
