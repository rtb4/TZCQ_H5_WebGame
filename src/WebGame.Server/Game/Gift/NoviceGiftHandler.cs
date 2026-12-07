using System.Buffers.Binary;
using System.Text;

namespace WebGame.Server;

/// <summary>送福小仙真实自定义二进制协议，与奖励事务及角色任务状态共用保存链。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>绑定SmallFuncSys.sendOpenGift的80/112，不为二进制请求伪造Protobuf类型。</summary>
    private void RegisterNoviceGiftHandlers() => RegisterBinary(80, 112, ClaimNoviceGiftAsync);

    /// <summary>严格读取编号和GameString，失败不扣物、不改变任务与领取状态。</summary>
    /// <param name="session">已持账号门的当前角色会话。</param>
    /// <param name="body">int编号、ushort UTF8字节数、兑换码和末尾零字节。</param>
    /// <returns>奖励提交及权威领取位图发送完成的任务。</returns>
    private async Task ClaimNoviceGiftAsync(ClientSession session, byte[] body)
    {
        if (body.Length < 7)
            throw new InvalidDataException("礼包领取参数不完整。");
        int index = BinaryPrimitives.ReadInt32LittleEndian(body);
        int length = BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(4));
        if (length is < 1 or > 32 || body.Length != length + 7 || body[^1] != 0)
            throw new InvalidDataException("礼包兑换码长度或末尾标记无效。");
        // 三码均为ASCII；拒绝替换解码或额外尾随字段，避免相同文本的含糊表示。
        if (body.Skip(6).Take(length).Any(value => value < 0x20 || value > 0x7e))
            throw new GameplayException("礼包兑换码不正确。");
        string code = Encoding.ASCII.GetString(body, 6, length);
        RoleInfo committed = await CommitGameplayAsync(session,
            role => NoviceGiftHelper.Claim(role, config, index, code));
        // 重复点击也回传原位图，客户端可可靠收敛，不重复发奖。
        await SendNoviceGiftStateAsync(session, committed);
    }

    /// <summary>初始化或领取后按原客户端postOpenGift格式发送单个int位图。</summary>
    /// <param name="session">目标会话。</param><param name="role">已提交的角色快照。</param>
    /// <returns>80/112状态发送任务。</returns>
    private Task SendNoviceGiftStateAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, 80, 112, Integers(NoviceGiftHelper.Mask(role, config)));
}
