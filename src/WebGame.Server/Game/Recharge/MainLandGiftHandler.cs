using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>大陆礼包 Recharge 27/90 协议：C27/90 购买与 S27/90 状态下发。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>注册大陆礼包购买；状态随登录/充值同步及购买成功后推送。</summary>
    private void RegisterMainLandGiftHandlers()
    {
        RegisterBinary(27, MainLandGiftHelper.Message, BuyMainLandGiftAsync);
    }

    /// <summary>下发 S27/90 大陆礼包全量状态（配置顺序、购买方式与已购计数）。</summary>
    /// <param name="session">当前连接。</param><param name="role">已提交角色。</param>
    /// <returns>S27/90 发送完成的任务。</returns>
    private Task SendMainLandGiftStateAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, 27, MainLandGiftHelper.Message, MainLandGiftHelper.BuildState(role, config));

    /// <summary>处理 C27/90 sendBuyMainLandGift(index,type)：校验配置/条件/价格或累计真充后发奖并持久化购买方式。</summary>
    /// <param name="session">已持账号门的当前连接。</param><param name="body">两个 int：礼包编号与购买方式（1 灵符 / 2 累计真充）。</param>
    /// <returns>保存、购买状态同步完成的任务。</returns>
    private async Task BuyMainLandGiftAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("大陆礼包购买请求长度无效。");
        int index = BinaryPrimitives.ReadInt32LittleEndian(body);
        int buyType = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
            MainLandGiftHelper.Buy(candidate, config, index, buyType));
        await SendMainLandGiftStateAsync(session, role);
    }
}
