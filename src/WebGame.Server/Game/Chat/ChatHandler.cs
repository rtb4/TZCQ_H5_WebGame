using System.Buffers.Binary;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text;

namespace WebGame.Server;

/// <summary>世界普通文本聊天和已确认的系统提示编码，不借用未经确认的聊天成功返回码。</summary>
public sealed partial class NetworkEngine
{
    private readonly ConditionalWeakTable<ClientSession, ChatSendState> chatSendStates = new();

    /// <summary>注册已确认的聊天二进制请求，由统一入口保证入游状态和账号门。</summary>
    private void RegisterChatHandlers() => RegisterBinary(30, 1, SendWorldChatAsync);

    /// <summary>当前连接的普通聊天节流，不保存正文或客户端附加票据。</summary>
    private sealed class ChatSendState
    {
        public long LastAt;
    }

    /// <summary>读取世界聊天，验证普通文本后提交真实事件并向当前区服在线连接广播。</summary>
    /// <param name="session">持有账号门的当前所有者。</param><param name="body">频道、文本和附加串的二进制正文。</param>
    /// <returns>聊天事件提交及在线广播完成的任务。</returns>
    private async Task SendWorldChatAsync(ClientSession session, byte[] body)
    {
        if (body.Length is < 7 or > 4096)
            throw new InvalidDataException("聊天消息长度无效。");
        int offset = 1;
        byte channel = body[0];
        string text = ReadChatString(body, ref offset).Trim();
        string metadata = ReadChatString(body, ref offset);
        if (offset != body.Length || metadata.Length > 512)
            throw new InvalidDataException("聊天消息附加字段无效。");
        if (channel != 7)
        {
            await SendNoticeAsync(session, "当前仅开放世界频道普通文本聊天。");
            return;
        }
        // 本地普通文本策略拒绝客户端富文本指令与物品链接，避免冒充系统提示或物品实例。
        if (text.Length is < 1 or > 120 || text.Any(char.IsControl) ||
            text.IndexOfAny(['|', '<', '>']) >= 0 || text.Contains("$C", StringComparison.Ordinal))
            throw new GameplayException("请输入 1 至 120 字的普通聊天内容。");
        ChatSendState state = chatSendStates.GetValue(session, _ => new());
        long now = Environment.TickCount64;
        int seconds = TaskConfigCache.Int(config.Table("ChatConstConfig"), "chatCd", 3);
        long interval = Math.Max(3L, seconds) * 1000;
        if (state.LastAt != 0 && now - state.LastAt < interval)
            throw new GameplayException("发言过快，请稍后再试。");
        // 不回传客户端安全校验串或位置声明；身份全部来自已提交角色。
        RoleInfo role = await CommitGameplayAsync(session,
            candidate => GameplayEventHelper.OnEvent(candidate, config, new GameplayEvent("world-chat", 7)));
        state.LastAt = now;
        byte[] messageBody = WorldChatState(role, text, settings.ServerName);
        foreach (ClientSession recipient in ChatRecipients())
            await TrySendChatAsync(recipient, 1, messageBody);
    }

    /// <summary>读取 GameByteArray 小端 UTF8 长度、正文及尾零，拒绝截断和非法 UTF8。</summary>
    /// <param name="body">完整自定义消息。</param><param name="offset">当前读取位置。</param>
    /// <returns>一段已严格解码的字符串。</returns>
    private static string ReadChatString(byte[] body, ref int offset)
    {
        if (offset > body.Length - 2)
            throw new InvalidDataException("聊天字符串头越界。");
        int count = BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(offset));
        offset += 2;
        if (count > body.Length - offset - 1 || body[offset + count] != 0)
            throw new InvalidDataException("聊天字符串长度或尾零无效。");
        string value = new UTF8Encoding(false, true).GetString(body, offset, count);
        offset += count + 1;
        return value;
    }

    /// <summary>编码模块627537的完整setChatInfo/setSame布局，所有身份字段来自服务器。</summary>
    /// <param name="role">已提交的发言者。</param><param name="text">验证后的普通文本。</param>
    /// <param name="serverName">本地区服名。</param><returns>S30/1完整正文。</returns>
    private static byte[] WorldChatState(RoleInfo role, string text, string serverName)
    {
        using GameByteWriter writer = new();
        writer.Byte(7);
        writer.Int(role.ServerId);
        writer.Int(checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        writer.String(text);
        writer.Double(role.ActorId);
        writer.String(role.Name);
        writer.Double(0);
        writer.String("");
        writer.Short(checked((short)role.Job));
        writer.Byte(checked((byte)role.Sex));
        writer.Byte(0);
        writer.Byte(0);
        writer.Int(role.Level);
        writer.Double(0);
        writer.Short(0);
        writer.String("");
        writer.String("");
        writer.Byte(0);
        writer.Int(0);
        writer.String(serverName);
        writer.Int(0);
        // 模块627537逐项读title、realm、office、头像框、气泡、职业传承、平台VIP、仅自己可见、国战标记。
        // 聊天框配置按装扮ID索引，不使用场景appearanceId；到期状态不能继续展示。
        int title = role.Game.Titles.ChatTitleId;
        int headFrame = role.Game.Dress.WornByPosition.GetValueOrDefault(7);
        int background = role.Game.Dress.WornByPosition.GetValueOrDefault(8);
        writer.Int(TitleHelper.IsActive(role, title) ? title : 0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(DressHelper.IsActive(role, headFrame) ? headFrame : 0);
        writer.Int(DressHelper.IsActive(role, background) ? background : 0);
        for (int index = 0; index < 4; index++)
            writer.Int(0);
        writer.Double(0);
        return writer.ToArray();
    }

    /// <summary>向当前玩家发送已实际观察到的中心提示模式，不使用猜测的聊天ACK。</summary>
    /// <param name="session">目标连接。</param><param name="text">服务器生成的普通提示。</param>
    /// <returns>提示发送完成的任务。</returns>
    private Task SendNoticeAsync(ClientSession session, string text) =>
        SendAsync(session, 30, 4, NoticeState(text, 2));

    /// <summary>向本区服当前在线会话广播管理通知；可供窗口管理命令复用。</summary>
    /// <param name="text">不含富文本指令的管理通知。</param><returns>广播完成的任务。</returns>
    public async Task BroadcastNoticeAsync(string text)
    {
        string message = text.Trim();
        if (message.Length is < 1 or > 500 || message.Any(char.IsControl) ||
            message.IndexOfAny(['|', '<', '>']) >= 0)
            throw new GameplayException("通知须为 1 至 500 字的普通文本。");
        byte[] body = NoticeState(message, 16);
        foreach (ClientSession recipient in ChatRecipients())
            await TrySendChatAsync(recipient, 4, body);
    }

    /// <summary>构造模块479332读取的最低等级、展示模式及文本，个人中心提示与全服公告分别为2和16。</summary>
    /// <param name="text">服务器生成提示。</param><param name="mode">已确认的客户端展示模式。</param>
    /// <returns>S30/4正文。</returns>
    private static byte[] NoticeState(string text, int mode)
    {
        using GameByteWriter writer = new();
        writer.Int(0);
        writer.Int(mode);
        writer.String(text);
        return writer.ToArray();
    }

    /// <summary>快照当前准确所有者，过滤被接管、未入游和正在关闭的连接。</summary>
    /// <returns>可接收本区服广播的连接数组。</returns>
    private ClientSession[] ChatRecipients() => stopping ? [] : accounts.Values
        .Where(candidate => candidate.Ready && !candidate.Superseded &&
            connections.TryGetValue(candidate.Id, out ClientSession? active) && ReferenceEquals(active, candidate))
        .ToArray();

    /// <summary>独立投递一名接收方，单个断线不能中断其余玩家的广播。</summary>
    /// <param name="recipient">目标当前连接。</param><param name="message">聊天或系统提示消息号。</param>
    /// <param name="body">已编码正文。</param><returns>本接收方投递结束的任务。</returns>
    private async Task TrySendChatAsync(ClientSession recipient, byte message, byte[] body)
    {
        try
        {
            if (!recipient.Superseded)
                await SendAsync(recipient, 30, message, body);
        }
        catch (Exception error) when (error is WebSocketException or OperationCanceledException or IOException)
        {
            UIMessage.SendLogger($"聊天广播接收方已断开：{recipient.ActorId}，{error.GetType().Name}");
        }
    }
}
