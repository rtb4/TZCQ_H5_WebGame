using System.Buffers.Binary;
using System.Text;

namespace WebGame.Server;

/// <summary>
/// 行会武神殿（客户端 ValhallaMainCC / ValhallaBonusCC，PackageID 93）的本服承载口径。
/// 这条系统不是 proto，而是客户端 GameByteArray 的顺序读写：小端 int(4B)/double(8B)，
/// 字符串是「UTF-16 小端长度 + UTF-8 正文 + 一个结尾零字节」。
/// 因此服务端必须严格按客户端 readInt/readDouble/readString 的调用顺序逐字段写。
/// 原版是跨服月度赛（报名→精锐组 8 进 1→巅峰四强→膜拜/奖金分配）；
/// 本服只有一个区、一行会，先按「报名常开 + 本服一家在榜」给出行会可解释的数据，
/// 对战表、押注、膜拜榜保持空列表，绝不伪造赛果。
/// </summary>
internal static class ValhallaHelper
{
    /// <summary>系统号（PackageID.Valhalla = 93）。</summary>
    public const int SystemId = 93;

    /// <summary>报名期状态值（ValhallaState：no=0/enroll=1/group=2/out=3/finals=4/rest=5）。</summary>
    public const int StateEnroll = 1;

    /// <summary>
    /// 期次下标：客户端 parsePkTime 会直接取 GodOfWarTempleGroupConfig/PromConfig/KempConfig[timeIdx]，
    /// 配表里这三张都只有 1~7，取 0 会 undefined 抛 TypeError，所以固定用 1。
    /// </summary>
    public const int TimeIndex = 1;

    /// <summary>轮次（面板头部「第 N 轮」）。</summary>
    public const int Round = 1;

    /// <summary>是否已报名行会武神殿。</summary>
    public const string SignUpKey = "valhalla:signup";

    /// <summary>写入小端 int。</summary>
    /// <param name="body">目标正文。</param><param name="value">数值。</param>
    public static void Int(List<byte> body, int value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
        body.AddRange(buffer.ToArray());
    }

    /// <summary>写入小端 double（行会编号、战力等客户端按 double 读）。</summary>
    /// <param name="body">目标正文。</param><param name="value">数值。</param>
    public static void Double(List<byte> body, double value)
    {
        Span<byte> buffer = stackalloc byte[8];
        BinaryPrimitives.WriteDoubleLittleEndian(buffer, value);
        body.AddRange(buffer.ToArray());
    }

    /// <summary>写入客户端 readString 认识的字符串（长度前缀 + UTF-8 + 结尾零字节）。</summary>
    /// <param name="body">目标正文。</param><param name="value">文本。</param>
    public static void String(List<byte> body, string value)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(value ?? string.Empty);
        int length = Math.Min(utf8.Length, ushort.MaxValue);
        Span<byte> prefix = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(prefix, (ushort)length);
        body.AddRange(prefix.ToArray());
        body.AddRange(utf8.AsSpan(0, length).ToArray());
        body.Add(0);
    }

    /// <summary>读取计数器（缺失为 0）。</summary>
    /// <param name="role">角色快照。</param><param name="key">计数器键。</param>
    /// <returns>计数值。</returns>
    public static int Count(RoleInfo role, string key) => role.Game.Counters.GetValueOrDefault(key);

    /// <summary>是否已报名行会武神殿。</summary>
    /// <param name="role">角色快照。</param>
    /// <returns>已报名返回 true。</returns>
    public static bool Signed(RoleInfo role) => Count(role, SignUpKey) != 0;

    /// <summary>
    /// 写一条 ValhallaGuildData：ints(2)[serverId, zoneId] → double guildId →
    /// string 行会名 → string 会长名 → ints(4)[报名时刻, 旗底, 旗色, 徽记]。
    /// </summary>
    /// <param name="body">目标正文。</param><param name="guild">行会记录。</param>
    /// <param name="serverId">区服号。</param><param name="zoneId">战区号。</param><param name="time">报名时刻（秒）。</param>
    public static void Guild(List<byte> body, GuildRecord guild, int serverId, int zoneId, long time)
    {
        Int(body, serverId);
        Int(body, zoneId);
        Double(body, guild.GuildId);
        String(body, guild.Name);
        String(body, guild.PresidentName);
        Int(body, (int)time);
        // 旗帜三项 0 会让客户端取不到贴图，按 1 兜底。
        Int(body, Math.Max(1, guild.FlagIndex));
        Int(body, Math.Max(1, guild.ColorIndex));
        Int(body, Math.Max(1, guild.LogoIndex));
    }
}

/// <summary>行会武神殿（93）的协议入口。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>注册 93 的全部入口；客户端查询用空正文，带参的只有 7/9/10/11/14。</summary>
    private void RegisterValhallaHandlers()
    {
        RegisterEmpty(ValhallaHelper.SystemId, 1, EnrollValhallaAsync);
        RegisterEmpty(ValhallaHelper.SystemId, 2, SendValhallaGuildListAsync);
        RegisterEmpty(ValhallaHelper.SystemId, 3, SendValhallaInfoAsync);
        RegisterEmpty(ValhallaHelper.SystemId, 4, SendValhallaGroupInfoAsync);
        RegisterEmpty(ValhallaHelper.SystemId, 5, SendValhallaOutInfoAsync);
        RegisterEmpty(ValhallaHelper.SystemId, 6, SendValhallaPeakInfoAsync);
        RegisterBinary(ValhallaHelper.SystemId, 7, SendValhallaAceInfoAsync);
        RegisterEmpty(ValhallaHelper.SystemId, 8, SendValhallaWorshipInfoAsync);
        RegisterBinary(ValhallaHelper.SystemId, 9, SendValhallaAssignAsync);
        RegisterBinary(ValhallaHelper.SystemId, 10, SendValhallaBattleInfoAsync);
        RegisterBinary(ValhallaHelper.SystemId, 11, SendValhallaBetListAsync);
        RegisterEmpty(ValhallaHelper.SystemId, 12, SendValhallaSelfBetAsync);
        RegisterEmpty(ValhallaHelper.SystemId, 13, SendValhallaSelfInfoAsync);
        RegisterBinary(ValhallaHelper.SystemId, 14, SendValhallaWorshipAsync);
        RegisterEmpty(ValhallaHelper.SystemId, 15, SendValhallaSelfGuildRankAsync);
        RegisterEmpty(ValhallaHelper.SystemId, 16, SendValhallaBonusTotalAsync);
        RegisterEmpty(ValhallaHelper.SystemId, 17, SendValhallaBonusRecordAsync);
        RegisterEmpty(ValhallaHelper.SystemId, 18, SendValhallaBonusStateAsync);
        RegisterEmpty(ValhallaHelper.SystemId, 19, SendValhallaBonusRankAsync);
        RegisterEmpty(ValhallaHelper.SystemId, 20, SendValhallaAllocationAsync);
    }

    /// <summary>报名：要求已入行会，成功后回推报名列表、赛程态、排名与奖金状态。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>提交与回推完成的任务。</returns>
    private async Task EnrollValhallaAsync(ClientSession session)
    {
        RoleInfo role = roles.Peek(session);
        if (guildStore.ByRole(role.ActorId) is null)
            throw new GameplayException("请先加入行会，再来报名武神殿。");
        role = await CommitGameplayAsync(session, candidate =>
            candidate.Game.Counters[ValhallaHelper.SignUpKey] = 1, notify: false);
        UIMessage.SendLogger($"武神殿：{role.Name} 已报名行会武神殿。");
        await SendValhallaGuildListAsync(session);
        await SendValhallaInfoAsync(session);
        await SendValhallaSelfGuildRankAsync(session);
        await SendValhallaBonusStateAsync(session);
        await SendValhallaBonusRankAsync(session);
    }

    /// <summary>93/2 报名行会列表：本服只回自己所在行会（未报名时为空列表）。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendValhallaGuildListAsync(ClientSession session)
    {
        RoleInfo role = roles.Peek(session);
        List<byte> body = [];
        GuildRecord? guild = guildStore.ByRole(role.ActorId);
        if (guild is null || !ValhallaHelper.Signed(role))
        {
            ValhallaHelper.Int(body, 0);
            return SendAsync(session, ValhallaHelper.SystemId, 2, [.. body]);
        }
        ValhallaHelper.Int(body, 1);
        ValhallaHelper.Guild(body, guild, settings.ServerId, 1, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        return SendAsync(session, ValhallaHelper.SystemId, 2, [.. body]);
    }

    /// <summary>93/3 赛程态：客户端按 ints(3) 读 [state, timeIdx, round]。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendValhallaInfoAsync(ClientSession session)
    {
        List<byte> body = [];
        ValhallaHelper.Int(body, ValhallaHelper.StateEnroll);
        ValhallaHelper.Int(body, ValhallaHelper.TimeIndex);
        ValhallaHelper.Int(body, ValhallaHelper.Round);
        return SendAsync(session, ValhallaHelper.SystemId, 3, [.. body]);
    }

    /// <summary>93/4 精锐组：本服不分组，回空列表。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendValhallaGroupInfoAsync(ClientSession session)
    {
        List<byte> body = [];
        ValhallaHelper.Int(body, 0);
        return SendAsync(session, ValhallaHelper.SystemId, 4, [.. body]);
    }

    /// <summary>93/5 淘汰赛对阵：top32/top16/top8 三段都是空列表。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendValhallaOutInfoAsync(ClientSession session)
    {
        List<byte> body = [];
        ValhallaHelper.Int(body, 0);
        ValhallaHelper.Int(body, 0);
        ValhallaHelper.Int(body, 0);
        return SendAsync(session, ValhallaHelper.SystemId, 5, [.. body]);
    }

    /// <summary>93/6 巅峰榜：空列表。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendValhallaPeakInfoAsync(ClientSession session)
    {
        List<byte> body = [];
        ValhallaHelper.Int(body, 0);
        return SendAsync(session, ValhallaHelper.SystemId, 6, [.. body]);
    }

    /// <summary>93/7 高手对决查询：客户端按 double + ints(2) 读，回空结果。</summary>
    /// <param name="session">当前会话。</param><param name="body">请求正文（被查询的行会列表）。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendValhallaAceInfoAsync(ClientSession session, byte[] body)
    {
        List<byte> output = [];
        ValhallaHelper.Double(output, 0);
        ValhallaHelper.Int(output, 0);
        ValhallaHelper.Int(output, 0);
        return SendAsync(session, ValhallaHelper.SystemId, 7, [.. output]);
    }

    /// <summary>93/8 膜拜榜：本服没有跨服冠军行会，回空列表。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendValhallaWorshipInfoAsync(ClientSession session)
    {
        List<byte> body = [];
        ValhallaHelper.Int(body, 0);
        return SendAsync(session, ValhallaHelper.SystemId, 8, [.. body]);
    }

    /// <summary>
    /// 93/9 奖励分配：请求是 ints(2)[assignType, assignPid] + 明细，
    /// 回包只回 ints(2) 与一个 isYetAssign。本服不做跨服分配，固定回「未分配」。
    /// </summary>
    /// <param name="session">当前会话。</param><param name="body">请求正文。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendValhallaAssignAsync(ClientSession session, byte[] body)
    {
        List<byte> output = [];
        ValhallaHelper.Int(output, 0);
        ValhallaHelper.Int(output, 0);
        ValhallaHelper.Int(output, 0);
        return SendAsync(session, ValhallaHelper.SystemId, 9, [.. output]);
    }

    /// <summary>93/10 对战信息：客户端读 ints(2)[state, 组数]，本服组数为 0。</summary>
    /// <param name="session">当前会话。</param><param name="body">请求正文（state）。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendValhallaBattleInfoAsync(ClientSession session, byte[] body)
    {
        int state = body.Length >= 4
            ? System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(body)
            : ValhallaHelper.StateEnroll;
        List<byte> output = [];
        ValhallaHelper.Int(output, state);
        ValhallaHelper.Int(output, 0);
        return SendAsync(session, ValhallaHelper.SystemId, 10, [.. output]);
    }

    /// <summary>93/11 押注列表：本服没有可押的对阵，回空列表。</summary>
    /// <param name="session">当前会话。</param><param name="body">请求正文（round）。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendValhallaBetListAsync(ClientSession session, byte[] body)
    {
        List<byte> output = [];
        ValhallaHelper.Int(output, 0);
        return SendAsync(session, ValhallaHelper.SystemId, 11, [.. output]);
    }

    /// <summary>93/12 我的押注：double 场次键 + int 条数，本服恒为 0 条。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task SendValhallaSelfBetAsync(ClientSession session)
    {
        List<byte> body = [];
        ValhallaHelper.Double(body, 0);
        ValhallaHelper.Int(body, 0);
        await SendAsync(session, ValhallaHelper.SystemId, 12, [.. body]);
        // 客户端 12 是「查我的押注」，13 才是「我是否被淘汰」，面板两个都要，顺带推一次。
        await SendValhallaSelfInfoAsync(session);
    }

    /// <summary>93/13 我的淘汰态：0 表示未淘汰。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendValhallaSelfInfoAsync(ClientSession session)
    {
        List<byte> body = [];
        ValhallaHelper.Int(body, 0);
        return SendAsync(session, ValhallaHelper.SystemId, 13, [.. body]);
    }

    /// <summary>93/14 膜拜：没有冠军行会可膜拜，回剩余次数 0。</summary>
    /// <param name="session">当前会话。</param><param name="body">请求正文（组号）。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendValhallaWorshipAsync(ClientSession session, byte[] body)
    {
        List<byte> output = [];
        ValhallaHelper.Int(output, 0);
        return SendAsync(session, ValhallaHelper.SystemId, 14, [.. output]);
    }

    /// <summary>93/15 我行会排名：已报名记第 1 名，未报名记 0。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendValhallaSelfGuildRankAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        bool ranked = guildStore.ByRole(role.ActorId) is not null && ValhallaHelper.Signed(role);
        List<byte> body = [];
        ValhallaHelper.Int(body, ranked ? 1 : 0);
        return SendAsync(session, ValhallaHelper.SystemId, 15, [.. body]);
    }

    /// <summary>93/16 奖金池：本服没有跨服奖金，回 0。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendValhallaBonusTotalAsync(ClientSession session)
    {
        List<byte> body = [];
        ValhallaHelper.Double(body, 0);
        return SendAsync(session, ValhallaHelper.SystemId, 16, [.. body]);
    }

    /// <summary>93/17 奖金记录：空列表。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendValhallaBonusRecordAsync(ClientSession session)
    {
        List<byte> body = [];
        ValhallaHelper.Int(body, 0);
        return SendAsync(session, ValhallaHelper.SystemId, 17, [.. body]);
    }

    /// <summary>93/18 奖金状态：ints(2)[isJoin, isGet]。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendValhallaBonusStateAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        bool joined = guildStore.ByRole(role.ActorId) is not null && ValhallaHelper.Signed(role);
        List<byte> body = [];
        ValhallaHelper.Int(body, joined ? 1 : 0);
        ValhallaHelper.Int(body, 0);
        return SendAsync(session, ValhallaHelper.SystemId, 18, [.. body]);
    }

    /// <summary>93/19 当前名次：报名后本服行会第 1 名，否则空列表。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendValhallaBonusRankAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        GuildRecord? guild = guildStore.ByRole(role.ActorId);
        List<byte> body = [];
        if (guild is null || !ValhallaHelper.Signed(role))
        {
            ValhallaHelper.Int(body, 0);
            return SendAsync(session, ValhallaHelper.SystemId, 19, [.. body]);
        }
        ValhallaHelper.Int(body, 1);
        ValhallaHelper.Int(body, 1);
        ValhallaHelper.Double(body, guild.GuildId);
        return SendAsync(session, ValhallaHelper.SystemId, 19, [.. body]);
    }

    /// <summary>93/20 可分配奖励：本服不产生跨服奖励，回空列表。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendValhallaAllocationAsync(ClientSession session)
    {
        List<byte> body = [];
        ValhallaHelper.Int(body, 0);
        return SendAsync(session, ValhallaHelper.SystemId, 20, [.. body]);
    }
}
