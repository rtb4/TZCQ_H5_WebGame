namespace WebGame.Server;

/// <summary>
/// 祖灵问卜（SmallFunc80 / 122 图腾魂印抽奖）协议入口：
/// C80/223 查询、C80/224 问卜、C80/225 祖灵召唤进阶、C80/226 记录、C80/227 领取暂存奖励。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>注册祖灵问卜 80/223..227 五个 Protobuf 入口。</summary>
    private void RegisterPrimordialDrawHandlers()
    {
        RegisterBinary(80, 223, QueryPrimordialDrawInfoAsync);
        RegisterBinary(80, 224, PrimordialDrawAsync);
        RegisterBinary(80, 225, PrimordialDrawPoolUpAsync);
        RegisterBinary(80, 226, QueryPrimordialDrawRecordAsync);
        RegisterBinary(80, 227, FetchPrimordialDrawRewardAsync);
    }

    /// <summary>严格解析空请求体：客户端 c2sPrimordialDrawInfo / c2sPrimordialDraw 均无字段。</summary>
    /// <param name="body">请求消息体。</param>
    /// <param name="label">错误提示中的消息名称。</param>
    private static void RequireEmptyMessage(byte[] body, string label)
    {
        Dictionary<int, object> fields = PacketHelper.Read(body);
        if (fields.Count != 0)
            throw new InvalidDataException($"{label}不接受任何字段。");
    }

    /// <summary>读取仅含单个 int32 字段的请求，并拒绝未知字段。</summary>
    /// <param name="body">请求消息体。</param>
    /// <param name="label">错误提示中的消息名称。</param>
    /// <returns>字段 1 的 int32 值。</returns>
    private static int ReadSingleIntMessage(byte[] body, string label)
    {
        Dictionary<int, object> fields = PacketHelper.Read(body);
        if (fields.Keys.Any(number => number != 1) || !fields.ContainsKey(1))
            throw new InvalidDataException($"{label}字段无效。");
        return PacketHelper.Int(fields, 1);
    }

    /// <summary>C80/223 c2sPrimordialDrawInfo → S80/223 s2cPrimordialDrawInfo {poolId, rewards}。</summary>
    /// <param name="session">当前连接。</param><param name="body">请求消息体。</param>
    /// <returns>协议处理任务。</returns>
    private async Task QueryPrimordialDrawInfoAsync(ClientSession session, byte[] body)
    {
        RequireEmptyMessage(body, "祖灵问卜信息请求");
        RoleInfo role = roles.Get(session);
        // 客户端登录 initLogin 无条件查询，即使未开放皇图霸业也必须返回当前状态，避免登录报错误提示。
        await SendAsync(session, 80, 223, PrimordialDrawHelper.DrawInfoState(PrimordialDrawHelper.State(role)));
    }

    /// <summary>C80/224 c2sPrimordialDraw → 扣祈魂符按当前祖灵权重抽取并暂存，回 S80/224 全量 {poolId, rewards}。</summary>
    /// <param name="session">当前连接。</param><param name="body">请求消息体。</param>
    /// <returns>协议处理任务。</returns>
    private async Task PrimordialDrawAsync(ClientSession session, byte[] body)
    {
        RequireEmptyMessage(body, "祖灵问卜请求");
        int now = checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
            PrimordialDrawHelper.Draw(candidate, config, now));
        await SendAsync(session, 80, 224, PrimordialDrawHelper.DrawInfoState(PrimordialDrawHelper.State(after)));
    }

    /// <summary>C80/225 c2sPrimordialDrawPoolUp{poolId} → 消耗高级召唤令提升祖灵，回 S80/225 {poolId}。</summary>
    /// <param name="session">当前连接。</param><param name="body">请求消息体。</param>
    /// <returns>协议处理任务。</returns>
    private async Task PrimordialDrawPoolUpAsync(ClientSession session, byte[] body)
    {
        int targetPool = ReadSingleIntMessage(body, "祖灵召唤进阶请求");
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
            PrimordialDrawHelper.PoolUp(candidate, config, targetPool));
        await SendAsync(session, 80, 225, PrimordialDrawHelper.PoolUpState(targetPool));
    }

    /// <summary>C80/226 c2sPrimordialDrawRecord{logType} → S80/226 s2cPrimordialDrawRecord{logType, list}。</summary>
    /// <param name="session">当前连接。</param><param name="body">请求消息体。</param>
    /// <returns>协议处理任务。</returns>
    private async Task QueryPrimordialDrawRecordAsync(ClientSession session, byte[] body)
    {
        int logType = ReadSingleIntMessage(body, "祖灵问卜记录请求");
        RoleInfo role = roles.Get(session);
        // 先校验系统开放与记录类型，未开皇图霸业或非法类型不触发跨角色读取。
        PrimordialDrawHelper.RequireRecordAccess(role, logType);
        List<PrimordialDrawLogInfo> logs;
        if (logType == 2)
        {
            // 全服记录需要跨角色聚合：读取本服全部持久角色并与在线缓存合并，当前角色取会话最新状态。
            RoleInfo[] serverRoles = await ReadRankingRolesAsync().ConfigureAwait(false);
            logs = PrimordialDrawHelper.AggregateServerLogs(role, logType, serverRoles);
        }
        else
        {
            logs = PrimordialDrawHelper.Logs(role, logType);
        }
        await SendAsync(session, 80, 226, PrimordialDrawHelper.RecordState(logType, logs));
    }

    /// <summary>
    /// C80/227 c2sPrimordialDrawFetchReward{index} → 领取暂存奖励（0 全部，1 起单项）并发放到背包；
    /// 客户端未注册 227 回包，领取结果统一用 S80/224 全量暂存列表同步，物品变化由提交差异推送。
    /// </summary>
    /// <param name="session">当前连接。</param><param name="body">请求消息体。</param>
    /// <returns>协议处理任务。</returns>
    private async Task FetchPrimordialDrawRewardAsync(ClientSession session, byte[] body)
    {
        Dictionary<int, object> fields = PacketHelper.Read(body);
        if (fields.Keys.Any(number => number != 1))
            throw new InvalidDataException("祖灵问卜领取请求未知字段。");
        // proto2 optional int32 index：客户端 sendFetchReward() 一键领取发送 {index:0}，缺省也按 0 处理。
        int index = PacketHelper.Int(fields, 1, fallback: 0);
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
            PrimordialDrawHelper.FetchReward(candidate, config, index));
        await SendAsync(session, 80, 224, PrimordialDrawHelper.DrawInfoState(PrimordialDrawHelper.State(after)));
    }
}
