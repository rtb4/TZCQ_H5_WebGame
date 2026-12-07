using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>固定主包FreeRidingCC的赞助二进制入口。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>显式绑定货币激活和卡激活，保留各自正文长度。</summary>
    private void RegisterSponsorHandlers()
    {
        RegisterBinary(27, 95, ActivateSponsorCurrencyAsync);
        RegisterBinary(27, 98, ActivateSponsorCardAsync);
    }

    /// <summary>解析一整数的灵符赞助请求。</summary>
    /// <param name="session">当前主角色会话。</param><param name="body">赞助档位。</param>
    /// <returns>候选保存与真实状态同步任务。</returns>
    private Task ActivateSponsorCurrencyAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("赞助请求长度无效。");
        int tier = BinaryPrimitives.ReadInt32LittleEndian(body);
        return CommitGameplayAsync(session, role => SponsorHelper.ActivateByCurrency(role, config, tier));
    }

    /// <summary>解析两个整数的单卡或全卡激活请求。</summary>
    /// <param name="session">当前主角色会话。</param><param name="body">type及档位。</param>
    /// <returns>候选保存与真实状态同步任务。</returns>
    private Task ActivateSponsorCardAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("赞助卡请求长度无效。");
        int type = BinaryPrimitives.ReadInt32LittleEndian(body);
        int tier = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        return CommitGameplayAsync(session, role => SponsorHelper.ActivateByCard(role, config, type, tier));
    }

    /// <summary>发送会被客户端清空重建的全量赞助状态，不能只推送新增一档。</summary>
    /// <param name="session">当前会话。</param><param name="role">已提交角色。</param>
    /// <returns>27/95发送任务。</returns>
    private Task SendSponsorsAsync(ClientSession session, RoleInfo role)
    {
        using GameByteWriter writer = new();
        writer.Int(5);
        for (int tier = 1; tier <= 5; tier++)
        {
            writer.Int(tier);
            writer.Int(SponsorHelper.IsActive(role, tier) ? 1 : 0);
        }
        return SendAsync(session, 27, 95, writer.ToArray());
    }

    /// <summary>保存成功后仅在激活事实变化时推送完整赞助列表。</summary>
    /// <param name="session">当前会话。</param><param name="before">旧快照。</param><param name="after">已提交快照。</param>
    /// <returns>必要的全量状态发送任务。</returns>
    private Task SendSponsorChangesAsync(ClientSession session, RoleInfo before, RoleInfo after) =>
        before.Game.Sponsor.Active.SetEquals(after.Game.Sponsor.Active) ? Task.CompletedTask :
            SendSponsorsAsync(session, after);
}
