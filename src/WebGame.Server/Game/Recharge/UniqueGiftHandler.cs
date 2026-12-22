namespace WebGame.Server;

/// <summary>恢复原生OnlyGifCC的唯一礼包协议：S27/76状态、C27/77购买与C27/78免费领取。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>唯一礼包使用系统27的76/77/78，状态在登录及充值额度变化时同步。</summary>
    private void RegisterUniqueGiftHandlers()
    {
        RegisterEmpty(27, 76, QueryUniqueGiftAsync);
        RegisterBinary(27, 77, BuyUniqueGiftAsync);
        RegisterBinary(27, 78, ClaimUniqueGiftAsync);
    }

    /// <summary>回应原生唯一礼包面板的首次状态查询。</summary>
    private Task QueryUniqueGiftAsync(ClientSession session) =>
        SendUniqueGiftStateAsync(session, roles.Get(session));

    /// <summary>C27/77：付费购买一档；原生客户端不携带正文。</summary>
    private async Task BuyUniqueGiftAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 0)
            throw new InvalidDataException("唯一礼包购买请求不应携带正文。");
        await CommitGameplayAsync(session, role => UniqueGiftHelper.Buy(role, config));
        await SendUniqueGiftStateAsync(session, roles.Get(session));
    }

    /// <summary>C27/78：按当日真充免费领取一档；原生客户端不携带正文。</summary>
    private async Task ClaimUniqueGiftAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 0)
            throw new InvalidDataException("唯一礼包免费领取请求不应携带正文。");
        await CommitGameplayAsync(session, role => UniqueGiftHelper.ClaimFree(role, config));
        await SendUniqueGiftStateAsync(session, roles.Get(session));
    }

    /// <summary>按OnlyGifCC.postRecharge的六个int布局发送权威状态。</summary>
    private Task SendUniqueGiftStateAsync(ClientSession session, RoleInfo role)
    {
        using GameByteWriter writer = new();
        foreach (int value in UniqueGiftHelper.State(role, config))
            writer.Int(value);
        return SendAsync(session, 27, 76, writer.ToArray());
    }
}
