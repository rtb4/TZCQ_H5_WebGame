using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>接通OfficeUpPanel原生27/94激活和全量状态，候选提交前不发送成功结果。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>显式注册Recharge.sendActOffice的单int请求，不增加自定义客户端协议。</summary>
    private void RegisterOfficeHandlers() => RegisterBinary(27, 94, ActivateOfficeAsync);

    /// <summary>读取准确档位并提交一次性激活；重复请求只刷新客户端权威状态。</summary>
    /// <param name="session">已经持账号门的当前准确会话。</param>
    /// <param name="body">原生小端int官职编号。</param>
    /// <returns>保存和必要的全量状态同步完成。</returns>
    private async Task ActivateOfficeAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("官职激活请求长度无效。");
        int index = BinaryPrimitives.ReadInt32LittleEndian(body);
        RoleInfo before = roles.Get(session);
        if (OfficeHelper.IsActive(before, index))
        {
            await SendOfficeStateAsync(session, before);
            return;
        }
        // 普通提交差分发送完整官职表；这里不再重复播一次原生升级动画。
        await CommitGameplayAsync(session, candidate => OfficeHelper.Activate(candidate, config, index));
    }

    /// <summary>发送16档权威状态；客户端每次接收都会清空旧表，不能仅发送新增档位。</summary>
    /// <param name="session">接收初始化或状态变化的准确会话。</param>
    /// <param name="role">已提交角色事实。</param>
    /// <returns>原生S27/94发送完成的任务。</returns>
    private Task SendOfficeStateAsync(ClientSession session, RoleInfo role)
    {
        using GameByteWriter writer = new();
        writer.Int(OfficeHelper.MaximumIndex);
        for (int index = 1; index <= OfficeHelper.MaximumIndex; index++)
        {
            writer.Int(index);
            writer.Int(OfficeHelper.IsActive(role, index) ? 1 : 0);
        }
        return SendAsync(session, 27, 94, writer.ToArray());
    }

    /// <summary>仅在激活事实变化后重发全量，避免普通经济提交反复触发官职界面刷新。</summary>
    /// <param name="session">当前准确会话。</param>
    /// <param name="before">提交前角色。</param>
    /// <param name="after">已经保存的角色。</param>
    /// <returns>变化时全量同步，否则完成任务。</returns>
    private Task SendOfficeChangesAsync(ClientSession session, RoleInfo before, RoleInfo after) =>
        Enumerable.Range(1, OfficeHelper.MaximumIndex).Any(index =>
            OfficeHelper.IsActive(before, index) != OfficeHelper.IsActive(after, index))
            ? SendOfficeStateAsync(session, after) : Task.CompletedTask;
}
