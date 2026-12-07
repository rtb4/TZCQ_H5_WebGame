using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>绑定EquipCollectCC真实4/133..137自定义二进制协议。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>分别注册套装和大陆领奖，不将非Protobuf正文伪装为生成消息。</summary>
    private void RegisterCollectionHandlers()
    {
        RegisterBinary(4, 133, HandleCollectionSuitRewardAsync);
        RegisterBinary(4, 134, HandleCollectionMapRewardAsync);
    }

    /// <summary>验证套装请求并在角色保存成功后发布领取及奖励变化。</summary>
    /// <param name="session">已持账号门的连接。</param><param name="body">单int套装编号。</param>
    /// <returns>领取提交完成。</returns>
    private Task HandleCollectionSuitRewardAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("图鉴套装领奖参数长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        return CommitGameplayAsync(session, role => EquipCollectionHelper.ClaimSuit(role, config, id));
    }

    /// <summary>验证大陆请求并使用同一奖励提交入口防止重复发放。</summary>
    /// <param name="session">已持账号门的连接。</param><param name="body">单int大陆编号。</param>
    /// <returns>领取提交完成。</returns>
    private Task HandleCollectionMapRewardAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("图鉴大陆领奖参数长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        return CommitGameplayAsync(session, role => EquipCollectionHelper.ClaimMap(role, config, id));
    }

    /// <summary>初始化全部图鉴位图和大陆领奖事实，由客户端按系统开启条件筛选显示。</summary>
    /// <param name="session">当前连接。</param><param name="role">权威角色快照。</param>
    /// <returns>初始化发送完成。</returns>
    private async Task SendCollectionsAsync(ClientSession session, RoleInfo role)
    {
        int[] suits = config.Table("EquipTreasurySuitConfig").EnumerateObject()
            .Select(entry => int.Parse(entry.Name)).Order().ToArray();
        using GameByteWriter writer = new();
        writer.Int(suits.Length);
        foreach (int id in suits)
        {
            writer.Int(id);
            var state = EquipCollectionHelper.State(role, config, id);
            writer.Int(state.Active);
            writer.Int(state.Reward);
            writer.Int(state.Bits);
        }
        await SendAsync(session, 4, 135, writer.ToArray());
        await SendCollectionMapsAsync(session, role);
    }

    /// <summary>仅更新变化套装；大陆领奖变化使用其真实全量列表通知。</summary>
    /// <param name="session">当前连接。</param><param name="before">提交前。</param>
    /// <param name="after">已提交角色。</param><returns>差分发送完成。</returns>
    private async Task SendCollectionChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        if (before.Job == after.Job && before.Sex == after.Sex &&
            before.Game.Collection.AcquiredItems.SetEquals(after.Game.Collection.AcquiredItems) &&
            before.Game.Collection.ClaimedSuits.SetEquals(after.Game.Collection.ClaimedSuits) &&
            before.Game.Collection.ClaimedMaps.SetEquals(after.Game.Collection.ClaimedMaps))
            return;
        foreach (var entry in config.Table("EquipTreasurySuitConfig").EnumerateObject())
        {
            int id = int.Parse(entry.Name);
            var state = EquipCollectionHelper.State(after, config, id);
            if (state == EquipCollectionHelper.State(before, config, id))
                continue;
            await SendAsync(session, 4, 136, Integers(id, state.Active, state.Reward, state.Bits));
        }
        if (!before.Game.Collection.ClaimedMaps.SetEquals(after.Game.Collection.ClaimedMaps))
            await SendCollectionMapsAsync(session, after);
    }

    /// <summary>发送8大陆对应的领取标记，不以套装标记替代大陆领奖状态。</summary>
    /// <param name="session">当前连接。</param><param name="role">权威角色。</param>
    /// <returns>4/137发送完成。</returns>
    private Task SendCollectionMapsAsync(ClientSession session, RoleInfo role)
    {
        int[] maps = config.Table("EquipTreasuryMapConfig").EnumerateObject()
            .Select(entry => int.Parse(entry.Name)).Order().ToArray();
        using GameByteWriter writer = new();
        writer.Int(maps.Length);
        foreach (int id in maps)
        {
            writer.Int(id);
            writer.Int(role.Game.Collection.ClaimedMaps.Contains(id) ? 1 : 0);
        }
        return SendAsync(session, 4, 137, writer.ToArray());
    }
}
