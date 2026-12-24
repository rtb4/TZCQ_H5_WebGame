using Google.Protobuf;

namespace WebGame.Server;

/// <summary>
/// 周易占卜 S129。客户端 ZyDivinationCC.sendReq 固定发 129/10 空正文＝抽一次，
/// 面板初始化走 129/3，两条上行只在下行 129/10（s2cZyDivinationInfo）回包。
/// 关键：该回包 field1 resetTime 在客户端描述符里是 double（wire type 固定64位），
/// 早前按 varint 写会把整包解成非法报文，客户端收不到 postInit，抽签按钮会一直卡在 isClick，
/// 表现为“点抽签没反应、必须重开面板”。
/// </summary>
public sealed partial class NetworkEngine
{
    private void RegisterZyDivinationHandlers()
    {
        // 129/10 = 抽签（空正文），抽一次后回最新状态。
        RegisterBinary(129, 10, DrawZyDivinationAsync);
        // 129/3 = 面板初始化请求，只回状态，不消耗次数。
        RegisterBinary(129, 3, RefreshZyDivinationAsync);
    }

    /// <summary>只下发当前状态，供面板打开时初始化。</summary>
    /// <param name="session">持账号门会话。</param><param name="body">客户端正文，未使用。</param>
    /// <returns>状态回包完成。</returns>
    private Task RefreshZyDivinationAsync(ClientSession session, byte[] body)
    {
        _ = body;
        return SendZyDivinationStateAsync(session, roles.Peek(session));
    }

    /// <summary>抽一次并回最新状态；抽不了（材料不足/轮次已满）时同样回状态，避免按钮卡死。</summary>
    /// <param name="session">持账号门会话。</param><param name="body">客户端正文，未使用。</param>
    /// <returns>状态回包完成。</returns>
    private async Task DrawZyDivinationAsync(ClientSession session, byte[] body)
    {
        _ = body;
        try
        {
            await CommitGameplayAsync(session, role => ZyDivinationHelper.Draw(role, config));
        }
        catch (GameplayException ex)
        {
            UIMessage.SendLogger($"周易占卜抽签失败：{ex.Message}");
        }
        await SendZyDivinationStateAsync(session, roles.Peek(session));
    }

    /// <summary>按客户端 ZyDivinationCC.postInit 的字段序编码状态，字段类型取自固定客户端描述符。</summary>
    /// <param name="session">目标会话。</param><param name="role">已提交角色。</param>
    /// <returns>S129/10发送完成。</returns>
    private Task SendZyDivinationStateAsync(ClientSession session, RoleInfo role)
    {
        (long resetAt, int[] drawTimes, int round) = ZyDivinationHelper.State(role, config);
        using MemoryStream buffer = new();
        using CodedOutputStream output = new(buffer);
        // field 1: resetTime，客户端按 double 解析，必须写成固定64位浮点而不是 varint。
        output.WriteTag(1, WireFormat.WireType.Fixed64);
        output.WriteDouble(resetAt);
        // field 2: drawTimes（repeated int32，每个已抽奖励序号）
        foreach (int draw in drawTimes)
        {
            output.WriteTag(2, WireFormat.WireType.Varint);
            output.WriteInt32(draw);
        }
        // field 3: curRound（当前轮次1..5）
        output.WriteTag(3, WireFormat.WireType.Varint);
        output.WriteInt32(round);
        output.Flush();
        return SendAsync(session, 129, 10, buffer.ToArray());
    }
}
