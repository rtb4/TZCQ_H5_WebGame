using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>恢复原生 MainLandGiftPanel 的大陆礼包协议：S27/90 状态、C27/90 领取。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>大陆礼包占用系统27的90号请求；状态由登录及领取后主动推送。</summary>
    private void RegisterLandGiftHandlers() => RegisterBinary(27, 90, BuyLandGiftAsync);

    /// <summary>C27/90：正文为两个小端 int（大陆编号、领取方式1灵符/2真充）。</summary>
    private async Task BuyLandGiftAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("大陆礼包领取请求长度无效。");
        int index = BinaryPrimitives.ReadInt32LittleEndian(body);
        int buyType = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        await CommitGameplayAsync(session, role => LandGiftHelper.Buy(role, config, index, buyType));
        await SendLandGiftStateAsync(session, roles.Get(session));
    }

    /// <summary>按 MainLandGiftCC.postMainLandGift 的布局下发全部档位：总数 + 每组三个int。</summary>
    private Task SendLandGiftStateAsync(ClientSession session, RoleInfo role)
    {
        (int Index, int BuyType, int BuyCount)[] rows = LandGiftHelper.State(role, config).ToArray();
        using GameByteWriter writer = new();
        writer.Int(rows.Length);
        foreach ((int index, int buyType, int buyCount) in rows)
        {
            writer.Int(index);
            writer.Int(buyType);
            writer.Int(buyCount);
        }
        return SendAsync(session, 27, 90, writer.ToArray());
    }
}
