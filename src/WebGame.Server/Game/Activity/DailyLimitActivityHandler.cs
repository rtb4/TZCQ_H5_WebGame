using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>
/// 每日限次活动 125 号系统：下发岁典夺宝 43 号“重返地球”与 735 荡妖除魔 40 号“跨服推塔”的真实开窗状态与下次开启时间。
/// 43 号对齐原生活动面板 8892 进入按钮（ActivityType36CC.getActFbOpen）；40 号供 483450 CrossTowerCC.isOpen/getStartTimeStr 消费。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>固定客户端 PackageID.DailyLimitActivity。</summary>
    private const byte DailyLimitActivitySystem = 125;

    /// <summary>注册 C125/3（客户端 DailyLimitActivityCC.sendNextActOpenTime）。</summary>
    private void RegisterDailyLimitActivityHandlers() =>
        RegisterBinary(DailyLimitActivitySystem, 3, HandleDailyLimitNextOpenAsync);

    /// <summary>
    /// 登录/跨日初始化下发 S125/1（DailyLimitActivityModel.parser）：count + 每条 (id, state, endTime)。
    /// 43 号始终上报；40 号仅在角色 OpenSystems 含 735（个人开服第 2 天起）时上报，避免未开放活动提前展示。
    /// </summary>
    private async Task SendDailyLimitActivitiesAsync(ClientSession session)
    {
        RoleInfo role = roles.Peek(session);
        DateTimeOffset now = ReliveSysFbHelper.Now();
        DailyLimitActivityHelper.Entry backEarth = DailyLimitActivityHelper.BackEarth(config, now);
        DailyLimitActivityHelper.Entry? crossTower = DailyLimitActivityHelper.CrossTower(config, role, now);
        await SendDailyLimitActivityStateAsync(session, backEarth, crossTower);
    }

    /// <summary>
    /// 在线每秒检查 43/40 开放窗口：40 号由 ing→wait 结束瞬间对已报名玩家提交 ended=1 并推送 S94/9 + S94/1；
    /// 40 号跨日时清理上一场状态并补查结束结算；仅当任一活动的 state 或结束/下次开启时刻变化时推送 S125/1。
    /// </summary>
    private async Task AdvanceDailyLimitActivityAsync(ClientSession session)
    {
        RoleInfo role = roles.Peek(session);
        DateTimeOffset now = ReliveSysFbHelper.Now();
        int previousCrossState = session.DailyLimitCrossTowerState;
        DailyLimitActivityHelper.Entry backEarth = DailyLimitActivityHelper.BackEarth(config, now);
        DailyLimitActivityHelper.Entry? crossTower = DailyLimitActivityHelper.CrossTower(config, role, now);
        int crossState = crossTower?.State ?? -1;
        long crossNextStart = crossTower?.NextStartUnixMs ?? -1;
        bool justClosed = previousCrossState == DailyLimitActivityHelper.StateIng &&
            crossState == DailyLimitActivityHelper.StateWait &&
            role.Game.OpenSystems.Contains(CrossTowerHelper.SystemId) &&
            CrossTowerHelper.SignFlag(role) == 1;
        if (justClosed || CrossTowerHelper.NeedsDayOrSettlement(role, config, now))
        {
            role = await CommitGameplayAsync(session, candidate =>
            {
                CrossTowerHelper.EnsureDay(candidate, now);
                CrossTowerHelper.Settle(candidate, config, now);
            });
            if (justClosed && CrossTowerHelper.IsEnded(role) && !CrossTowerHelper.IsLateSign(role))
                await SendCrossTowerClosedAsync(session, role);
            else
                await SendCrossTowerRoleInfoAsync(session, role);
        }
        // 40 号 wait 状态的 endTime 为剩余秒数会随时间变化，仅按 state 与下次开启毫秒判定变化，避免每秒重推。
        if (session.DailyLimitBackEarthState == backEarth.State &&
            session.DailyLimitBackEarthEndTime == backEarth.EndTimeUnix &&
            session.DailyLimitCrossTowerState == crossState &&
            session.DailyLimitCrossTowerNextStart == crossNextStart) return;
        await SendDailyLimitActivityStateAsync(session, backEarth, crossTower);
    }

    /// <summary>发送 S125/1 并记录本连接最近同步的 43/40 状态，避免同一窗口内重复推送。</summary>
    private async Task SendDailyLimitActivityStateAsync(ClientSession session,
        DailyLimitActivityHelper.Entry backEarth, DailyLimitActivityHelper.Entry? crossTower)
    {
        using GameByteWriter writer = new();
        writer.Int(crossTower is null ? 1 : 2);
        WriteDailyLimitEntry(writer, backEarth);
        if (crossTower is { } cross)
            WriteDailyLimitEntry(writer, cross);
        await SendAsync(session, DailyLimitActivitySystem, 1, writer.ToArray());
        session.DailyLimitBackEarthState = backEarth.State;
        session.DailyLimitBackEarthEndTime = backEarth.EndTimeUnix;
        session.DailyLimitCrossTowerState = crossTower?.State ?? -1;
        session.DailyLimitCrossTowerEndTime = crossTower?.EndTimeUnix ?? -1;
        session.DailyLimitCrossTowerNextStart = crossTower?.NextStartUnixMs ?? -1;
    }

    private static void WriteDailyLimitEntry(GameByteWriter writer, DailyLimitActivityHelper.Entry entry)
    {
        writer.Int(entry.Id);
        writer.Int(entry.State);
        writer.Int(entry.EndTimeUnix);
    }

    /// <summary>
    /// 响应 C125/3：客户端为每个已收到活动（以及西游界限次活动号）请求下次开启时间。
    /// 响应 S125/3 为 (id, startTime Unix 毫秒 double)；43/40 返回真实时间，其余活动返回 0 不伪造。
    /// </summary>
    private async Task HandleDailyLimitNextOpenAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4) throw new InvalidDataException("每日限次活动开启时间查询长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        DateTimeOffset now = ReliveSysFbHelper.Now();
        long nextStart = id switch
        {
            DailyLimitActivityHelper.BackEarthId => DailyLimitActivityHelper.BackEarth(config, now).NextStartUnixMs,
            DailyLimitActivityHelper.CrossTowerId => DailyLimitActivityHelper.CrossTowerNextStartUnixMs(config, now),
            _ => 0
        };
        using GameByteWriter writer = new();
        writer.Int(id);
        writer.Double(nextStart);
        await SendAsync(session, DailyLimitActivitySystem, 3, writer.ToArray());
    }
}
