namespace WebGame.Server;

/// <summary>按模块59907同步物品使用次数，和物品提交共用账号门。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>登录、传送或跨日后以S3/22重建客户端日限及永久限字典。</summary>
    /// <param name="session">准确角色所有者。</param><param name="role">权威角色快照。</param>
    /// <returns>全量次数发送完成的任务。</returns>
    private async Task SendItemUseCountsAsync(ClientSession session, RoleInfo role)
    {
        int day = ItemUseCountHelper.CurrentDay();
        var states = itemUses.UseCounts(role, day);
        using GameByteWriter writer = new();
        writer.Int(states.Length);
        foreach ((int itemId, int used, int group) in states)
        {
            writer.Int(itemId);
            writer.Int(used);
            writer.Int(group);
        }
        await SendAsync(session, 3, 22, writer.ToArray());
        session.ItemUseCountDaySent = day;
    }

    /// <summary>仅在保存成功后按S3/23推送变化次数，不让客户端先行显示使用成功。</summary>
    /// <param name="session">当前会话。</param><param name="before">提交前快照。</param>
    /// <param name="after">提交后快照。</param><returns>全部次数变更发送完成的任务。</returns>
    private async Task SendItemUseCountChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        int day = ItemUseCountHelper.CurrentDay();
        var previous = itemUses.UseCounts(before, day).ToDictionary(state => state.ItemId);
        foreach (var state in itemUses.UseCounts(after, day))
            if (!previous.TryGetValue(state.ItemId, out var old) || old != state)
                await SendAsync(session, 3, 23, Integers(state.ItemId, state.Used, state.Group));
    }
}
