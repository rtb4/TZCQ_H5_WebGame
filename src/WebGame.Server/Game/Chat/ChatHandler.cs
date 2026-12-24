using System.Buffers.Binary;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text;

namespace WebGame.Server;

/// <summary>
/// 聊天系统（Pack 30）已确认的普通文本聊天：C30/1 发送（channel 7 世界 / 10 跨服 / 15 皇图霸业联盟），
/// S30/1 广播 ChatMessageInfo.setChatInfo 布局，S30/4 中心提示（mode 2）。
/// 联盟频道（channel=15）依据 ImperiumBaseConfig.allianceHelpStrArr 第3条「新增【联盟】聊天频道，方便联盟成员沟通战术」
/// 与 ChatChannelConfig[15]（channelName=联盟、sysId=355、channel=15、cls=ChatImperialPanel）；
/// 客户端 ChatSys.insertChatMsg 对 channel==15 调用 ImperialSys.onCampChatMessage 并进入 ChatPanelType.Imperial(11)，
/// ChatPlayerData 按 imperialPos 显示职位图标（chat_htby_pos1..4）。服务端仅允许赛季内、皇图霸业已开放且已结盟的角色发言，
/// 且只向同一联盟（AllianceCodeOf 相同）的在线会话广播；未结盟或非同盟会话不接收。世界/跨服频道保持全服在线广播。
/// 联盟集结/进攻防守/取消集结富文本指令（&amp;E:16,&lt;encodedNodeId&gt;,&lt;type&gt;&amp;T: 三条客户端模板）由
/// ImperiumCommandChatHelper 严格匹配，仅同联盟指挥官（ImperiumAppointHelper.IsCommander：国王/总指挥/藩王/副指挥）可发布，
/// 文本原样在联盟频道广播并由客户端 ImperialSys.onCampChatMessage 更新 rallyAttackNodeId/defenseNodeId/shoutOutRecords。
/// </summary>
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

    /// <summary>
    /// 读取聊天请求（channel byte + text + metadata），验证普通文本后提交真实事件并按频道广播：
    /// channel=7 世界 / channel=10 跨服广播全部在线会话；channel=15 皇图霸业联盟频道要求已结盟并仅广播给同盟在线成员；
    /// 其他频道返回中心提示。文本策略拒绝客户端富文本指令与物品链接，避免冒充系统提示或物品实例。
    /// </summary>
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
        bool imperial = channel == 15;
        if (channel != 7 && channel != 10 && !imperial)
        {
            await SendNoticeAsync(session, "当前仅开放世界频道、跨服频道与皇图霸业联盟频道普通文本聊天。");
            return;
        }
        // 本地普通文本策略拒绝客户端富文本指令与物品链接，避免冒充系统提示或物品实例。
        // 联盟频道额外识别客户端 sendCommandChat 的 &E:16,<node>,<type>&T: 指令形态；含指令标记的文本必须严格匹配三条模板之一，
        // 否则拒绝（防止普通成员伪造战场指令或把非指令富文本带入客户端 onCampChatMessage）。
        ImperiumCommandChatHelper.Command? command = null;
        if (imperial && ImperiumCommandChatHelper.LooksLikeCommand(text))
        {
            if (!ImperiumCommandChatHelper.TryParse(config, text, out ImperiumCommandChatHelper.Command parsed))
            {
                UIMessage.SendLogger(
                    $"皇图霸业联盟频道发言被拒绝：角色{roles.Get(session).ActorId}，原因：联盟集结指令格式无效。");
                throw new GameplayException("联盟集结指令格式无效。");
            }
            command = parsed;
        }
        if (command is null &&
            (text.Length is < 1 or > 120 || text.Any(char.IsControl) ||
             text.IndexOfAny(['|', '<', '>']) >= 0 || text.Contains("$C", StringComparison.Ordinal)))
            throw new GameplayException("请输入 1 至 120 字的普通聊天内容。");
        ChatSendState state = chatSendStates.GetValue(session, _ => new());
        long now = Environment.TickCount64;
        int seconds = TaskConfigCache.Int(config.Table("ChatConstConfig"), "chatCd", 3);
        long interval = Math.Max(3L, seconds) * 1000;
        if (state.LastAt != 0 && now - state.LastAt < interval)
            throw new GameplayException("发言过快，请稍后再试。");
        // 联盟频道发言资格依赖当前赛季公共联盟关系；提交前先推进可达结算到期的派兵并取最新快照，
        // 在角色候选提交回调内校验开放/结盟状态、集结指令的指挥官权限，失败不提交事件、不广播。
        ImperiumPublicState.State? allianceState = null;
        int activeSeasonId = 0;
        RoleInfo[] rankingRoles = [];
        if (imperial)
        {
            (ImperiumPublicState.State current, int currentSeason, int _) = await AdvanceImperiumSnapshotAsync();
            allianceState = current;
            activeSeasonId = currentSeason;
            rankingRoles = await ReadRankingRolesAsync().ConfigureAwait(false);
        }
        RoleInfo role;
        try
        {
            role = await CommitGameplayAsync(session, candidate =>
            {
                if (imperial)
                {
                    if (activeSeasonId <= 0 || !candidate.Game.OpenSystems.Contains(ImperiumBattlePassHelper.SystemId))
                        throw new GameplayException("皇图霸业尚未开放，无法在联盟频道发言。");
                    (int _, int _, int campId) = ImperiumCampHelper.Read(candidate, config);
                    if (campId <= 0 ||
                        ImperiumAllianceHelper.AllianceCodeOf(allianceState!, activeSeasonId, campId) <= 0)
                        throw new GameplayException("加入联盟后才可在联盟频道发言。");
                    if (command is not null)
                    {
                        int position = ImperiumAppointHelper.PositionOf(rankingRoles, config, candidate.ActorId,
                            allianceState!.Alliances, activeSeasonId);
                        if (!ImperiumAppointHelper.IsCommander(position))
                            throw new GameplayException("只有【国王】【藩王】【总指挥】【副指挥】可以进行喊话/集结。");
                    }
                }
                // 不回传客户端安全校验串或位置声明；身份全部来自已提交角色。
                GameplayEventHelper.OnEvent(candidate, config,
                    new GameplayEvent(channel == 10 ? "cross-chat" : imperial ? "imperial-chat" : "world-chat", channel));
            });
        }
        catch (GameplayException error) when (imperial)
        {
            UIMessage.SendLogger($"皇图霸业联盟频道发言被拒绝：角色{roles.Get(session).ActorId}，原因：{error.Message}");
            throw;
        }
        state.LastAt = now;
        int imperialCampId = 0, imperialAllianceId = 0, imperialPos = 0, imperialZone = 0;
        ClientSession[] recipients = ChatRecipients();
        if (imperial)
        {
            (int _, int zoneId, int campId) = ImperiumCampHelper.Read(role, config);
            imperialCampId = campId;
            imperialZone = zoneId;
            imperialAllianceId = ImperiumAllianceHelper.AllianceCodeOf(allianceState!, activeSeasonId, campId);
            imperialPos = ImperiumAppointHelper.PositionOf(rankingRoles, config, role.ActorId,
                allianceState!.Alliances, activeSeasonId);
            List<ClientSession> allianceRecipients = [];
            foreach (ClientSession recipient in recipients)
            {
                RoleInfo? target = roles.Find(recipient.ActorId);
                if (target is null)
                    continue;
                (int _, int _, int targetCampId) = ImperiumCampHelper.Read(target, config);
                if (targetCampId > 0 &&
                    ImperiumAllianceHelper.AllianceCodeOf(allianceState!, activeSeasonId, targetCampId) == imperialAllianceId)
                    allianceRecipients.Add(recipient);
            }
            recipients = [.. allianceRecipients];
        }
        byte[] messageBody = WorldChatState(role, text, settings.ServerName, channel,
            imperialCampId, imperialAllianceId, imperialPos, imperialZone);
        foreach (ClientSession recipient in recipients)
            await TrySendChatAsync(recipient, 1, messageBody);
        if (imperial && command is not null)
        {
            ImperiumCommandChatHelper.Command issued = command.Value;
            UIMessage.SendLogger(
                $"皇图霸业联盟频道集结指令：角色{role.ActorId}（campId={imperialCampId}，allianceId={imperialAllianceId}，" +
                $"pos={imperialPos}，zoneId={imperialZone}）向城池{issued.NodeId}（{issued.NodeName}）" +
                $"发布{ImperiumCommandChatHelper.CommandName(issued.Type)}（type={issued.Type}），" +
                $"广播给 {recipients.Length} 名同盟在线成员。");
        }
        else if (imperial)
            UIMessage.SendLogger(
                $"皇图霸业联盟频道发言：角色{role.ActorId}（campId={imperialCampId}，allianceId={imperialAllianceId}，" +
                $"pos={imperialPos}，zoneId={imperialZone}）发送 {text.Length} 字，广播给 {recipients.Length} 名同盟在线成员。");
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

    /// <summary>
    /// 编码模块627537的完整setChatInfo/setSame布局，所有身份字段来自服务器。
    /// 逐字段对齐客户端 ChatMessageInfo.setChatInfo：channel(byte)、servId(int)、time(int)、text(string)、
    /// setSame{id double,name string,guildId double,guildName string,job short,sex byte,vip byte,zsLevel byte,
    /// lv int,power double,headPos short,pre string,city string,sameGuildCanLike byte}、ascensionLv int、
    /// servName string、countryWarPos int、9×int{titleId,realmId,office,headFrameId,bgFrameId,jobInherit,
    /// pfVip,onlySelfSee,countryWarFlag}、4×int{imperialCampId,imperialAllianceId,imperialPos,imperialZone}、uid double。
    /// 此前实现缺少 imperial 4×int 会使 uid double 错位，本次补齐（世界/跨服为 0，联盟频道为发言者真实值）。
    /// </summary>
    /// <param name="role">已提交的发言者。</param><param name="text">验证后的普通文本。</param>
    /// <param name="serverName">本地区服名。</param><param name="channel">聊天频道 7/10/15。</param>
    /// <param name="imperialCampId">发言者当前赛季阵营编号（仅联盟频道）。</param>
    /// <param name="imperialAllianceId">发言者当前联盟码（仅联盟频道）。</param>
    /// <param name="imperialPos">发言者皇图霸业职位 1..4（仅联盟频道）。</param>
    /// <param name="imperialZone">发言者赛区编号（仅联盟频道）。</param>
    /// <returns>S30/1完整正文。</returns>
    private static byte[] WorldChatState(RoleInfo role, string text, string serverName, int channel = 7,
        int imperialCampId = 0, int imperialAllianceId = 0, int imperialPos = 0, int imperialZone = 0)
    {
        using GameByteWriter writer = new();
        writer.Byte(checked((byte)channel));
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
        // 联盟频道身份 4×int（imperialCampId/imperialAllianceId/imperialPos/imperialZone），随后 uid double。
        writer.Int(imperialCampId);
        writer.Int(imperialAllianceId);
        writer.Int(imperialPos);
        writer.Int(imperialZone);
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

    /// <summary>聊天频道诊断（只读）：已确认频道、联盟频道资格/广播规则、消息布局与仍受限的普通文本策略。</summary>
    /// <returns>可序列化诊断对象。</returns>
    public static object ImperialChatStatus(GameConfig config) => new
    {
        implemented = true,
        protocol = new
        {
            send = "C30/1（byte channel + GameByteArray string text + string metadata）",
            broadcast = "S30/1（ChatMessageInfo.setChatInfo 完整布局：channel/servId/time/text/setSame/ascensionLv/servName/countryWarPos/9×int/4×imperial int/uid double）",
            notice = "S30/4（int 0 + int mode + string text，拒绝/未开放提示 mode=2）"
        },
        channels = new
        {
            world = "7 世界频道：普通文本，全服在线会话广播（含发送者回显）",
            crossServer = "10 跨服频道：普通文本，全服在线会话广播（含发送者回显）",
            imperial = "15 皇图霸业联盟频道：普通文本与指挥官集结指令（SHOUT=1/RALLY=2/CANCEL_RALLY=3 富文本模板），赛季内/系统开放/已结盟才可发送，仅向同一联盟（AllianceCodeOf 相同）的在线会话广播"
        },
        imperialRules = new
        {
            open = "ImperiumBattlePassHelper.CurrentSeason(config) 有进行中赛季且角色 OpenSystems 含 1104（皇图霸业）",
            joinedAlliance = "ImperiumAllianceHelper.AllianceCodeOf(allianceState, seasonId, campId) > 0（赛季第4天 openLeagueDay 后由 147/3 申请与 147/4 同意形成联盟）",
            rejection = "未开放提示「皇图霸业尚未开放，无法在联盟频道发言。」；未结盟提示「加入联盟后才可在联盟频道发言。」；非指挥官发集结指令提示「只有【国王】【藩王】【总指挥】【副指挥】可以进行喊话/集结。」；指令格式无效提示「联盟集结指令格式无效。」；均不提交事件、不广播",
            recipients = "ChatRecipients() 在线准确所有者中，其缓存角色当前阵营的 AllianceCodeOf 与发言者相同（宗主国与藩国双向互通）；非同盟/无阵营/离线不接收",
            messageFields = "imperialCampId=发言者 ImperiumCampHelper.Read campId；imperialAllianceId=AllianceCodeOf（宗主=100*宗主+藩国）；imperialPos=ImperiumAppointHelper.PositionOf（国王1/总指挥2/藩王3/副指挥4）；imperialZone=zoneId；世界/跨服频道该 4 字段为 0",
            textPolicy = "普通文本 1..120 字，拒绝控制字符、| < >、$C 与 &E:/&T: 指令标记；联盟集结指令仅接受与客户端 sendCommandChat 三条完整模板全等（含配置 nodeName 与 a..j 节点编码），最长 200 字且无控制字符",
            imperialCommands = "channel=15 且文本含 &E:/&T: 时按 ImperiumCommandChatHelper 解析：ChatLinkEnum.ImperialCityJump=16，ImperialCommandType SHOUT=1（防守喊话，己方占领城）、RALLY=2（进攻集结，非己方占领城）、CANCEL_RALLY=3（取消集结）；须赛季内已结盟且职位 IsCommander（pos1..4）；目标节点须存在于 ImperiumMapConfig 且 canOccupy=1、nodeName 与配置完全一致；文本原样广播，客户端 onCampChatMessage 正则解析更新 rallyAttackNodeId/defenseNodeId/shoutOutRecords（取消集结移除 RALLY 记录）"
        },
        imperialCommands = ImperiumCommandChatHelper.Status(config),
        clientContract = "ChatImperialPanel.open 使用 ChatPanelType.Imperial(11)，canShow=ImperialSys.isOpen()；ChatSys.insertChatMsg 对 channel==15 调用 ImperialSys.onCampChatMessage(t) 并写入 chatData[11]；ChatPlayerData 按 channel===15&&imperialPos 显示 chat_htby_pos{1..4} 职位图标；ChatMessageInfo.setChatInfo 读取 9×int 后读取 imperialCampId/imperialAllianceId/imperialPos/imperialZone 四字段与 uid double；ImperialCityInfoWin.onShoutOut/onGather/cancelRallyCommand 经 ImperialSys.sendCommandChat 生成 &E:16,<encodeNumber(nodeId)>,<type>&T: 模板并走 chat.sendComMsg(ChatChannel.imperial=15)→C30/1；onCampChatMessage 解析 &E:16,enc,type&T: 更新本地防守目标/进攻集结目标/喊话记录",
        onlineBasis = "ImperiumBaseConfig.allianceHelpStrArr 第3条「新增【联盟】聊天频道，方便联盟成员沟通战术」；ImperiumTabConfig[4]「国王/总指挥/藩王/副指挥可对目标领地发布[进攻集结]或[防守集结]的战斗指令」；ChatChannelConfig[15] channelName=联盟/sysId=355/channel=15/cls=ChatImperialPanel；客户端 bundle 模块75344 ChatChannel.imperial=15、ChatPanelType.Imperial=11；模块8355608/8356703 ImperialSys.sendCommandChat/onCampChatMessage/sendChatToCamp/cancelRallyCommand；模块350041 ImperialChatCodec.encodeNumber/decodeNumber；模块627537 ChatMessageInfo.setChatInfo/setSame；聊天系统 Pack 30",
        storage = "聊天不落库；广播仅投递当前在线会话。联盟频道依赖 ImperiumPublicInfo.Alliances 当前赛季公共快照（发言前 AdvanceImperiumSnapshotAsync 推进到期派兵结算）；集结指令仅作为联盟频道消息即时广播，无独立服务端集结点状态/持久化（客户端以本地 rallyAttackNodeId/defenseNodeId/shoutOutRecords 消费并从本机聊天历史恢复最近 5 条）",
        notImplemented = "聊天举报/点赞/表情/私聊/行会/组队/国家频道保持原有未开放状态；未登录线上 9377 抓包验证联盟频道实际广播与集结指令，仅以本地配置与客户端消费逻辑对齐"
    };
}
