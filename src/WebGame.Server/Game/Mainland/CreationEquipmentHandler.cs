using System.Buffers.Binary;
using System.Globalization;

namespace WebGame.Server;

/// <summary>固定模块626680的创灭神装自定义二进制协议，不更改客户端原生编解码。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>注册准确4/150查询、151打造和152实例吞噬。</summary>
    private void RegisterCreationEquipmentHandlers()
    {
        RegisterEmpty(4, 150, session => SendCreationEquipmentAsync(session, roles.Get(session)));
        RegisterBinary(4, 151, ForgeCreationEquipmentAsync);
        RegisterBinary(4, 152, DevourCreationEquipmentAsync);
    }

    /// <summary>提交准确配方后显示本次已保存神装的星级，失败不发送打造成功窗口。</summary>
    /// <param name="session">账号门内会话。</param><param name="body">单个int物品配置号。</param>
    /// <returns>已保存结果的4/151消息。</returns>
    private async Task ForgeCreationEquipmentAsync(ClientSession session, byte[] body)
    {
        int itemId = ReadMainlandInt(body);
        ItemInfo? created = null;
        await CommitGameplayAsync(session, role => created = CreationEquipmentHelper.Forge(role, config, itemId));
        if (created is null)
            throw new InvalidOperationException("神装保存完成后缺少打造实例。");
        using GameByteWriter writer = new();
        writer.Int(created.ItemId);
        writer.Int(2);
        writer.Int(2);
        writer.Int(created.WhiteStar);
        writer.Int(3);
        writer.Int(created.GoldStar);
        await SendAsync(session, 4, 151, writer.ToArray());
    }

    /// <summary>读取最多五十个double实例句柄，批次全部验证后由统一角色保存提交。</summary>
    /// <param name="session">账号门内会话。</param><param name="body">int数量与对应double UID列表。</param>
    /// <returns>背包差异及打造值同步完成。</returns>
    private async Task DevourCreationEquipmentAsync(ClientSession session, byte[] body)
    {
        if (body.Length < 4)
            throw new InvalidDataException("神装吞噬请求长度无效。");
        int count = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (count is < 1 or > 50 || body.Length != 4 + count * 8)
            throw new InvalidDataException("神装吞噬数量或正文长度无效。");
        long[] uids = new long[count];
        for (int index = 0; index < count; index++)
            uids[index] = ReadItemUid(body.AsSpan(4 + index * 8));
        // 统一提交差分负责4/150，不能吞噬成功后漏发新打造值。
        await CommitGameplayAsync(session, role => CreationEquipmentHelper.Devour(role, config, uids));
    }

    /// <summary>按准确int数量加部位/经验对全量下发，零值部位也发送以清除旧连接缓存。</summary>
    /// <param name="session">会话。</param><param name="role">已保存部位事实。</param>
    /// <returns>客户端4/150状态。</returns>
    private Task SendCreationEquipmentAsync(ClientSession session, RoleInfo role)
    {
        int[] positions = config.Table("DualWorldEquipPosConfig").EnumerateObject()
            .Select(row => int.Parse(row.Name, CultureInfo.InvariantCulture)).Order().ToArray();
        using GameByteWriter writer = new();
        writer.Int(positions.Length);
        foreach (int position in positions)
        {
            writer.Int(position);
            writer.Int(CreationEquipmentHelper.Experience(role, position));
        }
        return SendAsync(session, 4, 150, writer.ToArray());
    }
}
