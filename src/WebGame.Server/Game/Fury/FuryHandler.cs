using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>恢复原生 FuryCC 的狂暴之力协议：C7/20 购买、S7/22 下发已购档位。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>狂暴之力只占用系统7的20号请求；状态由登录及购买后主动推送。</summary>
    private void RegisterFuryHandlers() => RegisterBinary(7, 20, BuyFuryAsync);

    /// <summary>C7/20：正文为两个小端 int（目标档位、成本来源），按档位扣费并激活。</summary>
    private async Task BuyFuryAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("狂暴之力激活请求长度无效。");
        int level = BinaryPrimitives.ReadInt32LittleEndian(body);
        int costMode = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        await CommitGameplayAsync(session, role => FuryHelper.Buy(role, config, level, costMode));
        await SendFuryStateAsync(session, roles.Get(session));
    }

    /// <summary>按 FuryCC.postProtectData 的单个 int 布局发送权威已购档位。</summary>
    private Task SendFuryStateAsync(ClientSession session, RoleInfo role)
    {
        using GameByteWriter writer = new();
        foreach (int value in FuryHelper.State(role))
            writer.Int(value);
        return SendAsync(session, 7, 22, writer.ToArray());
    }
}
