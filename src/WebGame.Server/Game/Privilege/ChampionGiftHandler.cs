using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>冠名特权的二进制入口与全量状态推送（小功能 80/123~125）。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>绑定开通与领取最终奖励；状态只由服务端主动推送，客户端没有查询包。</summary>
    private void RegisterChampionGiftHandlers()
    {
        RegisterBinary(80, 124, BuyChampionGiftAsync);
        RegisterBinary(80, 125, ClaimChampionGiftFinalAsync);
    }

    /// <summary>解析档位与方式两个整数并开通。</summary>
    /// <param name="session">当前会话。</param><param name="body">档位编号与开通方式。</param>
    /// <returns>候选保存与状态同步任务。</returns>
    private Task BuyChampionGiftAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("冠名特权开通请求长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        int way = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        return CommitGameplayAsync(session, role => ChampionGiftHelper.Buy(role, config, id, way));
    }

    /// <summary>领取最终奖励，正文无参数。</summary>
    /// <param name="session">当前会话。</param><param name="body">空正文。</param>
    /// <returns>候选保存与状态同步任务。</returns>
    private Task ClaimChampionGiftFinalAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 0)
            throw new InvalidDataException("冠名特权最终奖励请求不接受正文。");
        return CommitGameplayAsync(session, role => ChampionGiftHelper.ClaimFinal(role, config));
    }

    /// <summary>发送会被客户端清空重建的完整冠名特权状态。</summary>
    /// <param name="session">当前会话。</param><param name="role">已提交角色。</param>
    /// <returns>80/123 发送任务。</returns>
    private Task SendChampionGiftStatesAsync(ClientSession session, RoleInfo role)
    {
        using GameByteWriter writer = new();
        ChampionGiftHelper.WriteState(role, config, writer);
        return SendAsync(session, 80, 123, writer.ToArray());
    }

    /// <summary>仅在开通或领取事实变化时推送，避免每次提交都刷整表。</summary>
    /// <param name="session">当前会话。</param><param name="before">旧快照。</param><param name="after">已提交快照。</param>
    /// <returns>必要的状态发送任务。</returns>
    private Task SendChampionGiftChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        bool changed = before.Game.ChampionGift.FinalClaimed != after.Game.ChampionGift.FinalClaimed ||
            before.Game.ChampionGift.Ways.Count != after.Game.ChampionGift.Ways.Count ||
            before.Game.ChampionGift.Ways.Any(pair =>
                !after.Game.ChampionGift.Ways.TryGetValue(pair.Key, out int way) || way != pair.Value);
        return changed ? SendChampionGiftStatesAsync(session, after) : Task.CompletedTask;
    }
}
