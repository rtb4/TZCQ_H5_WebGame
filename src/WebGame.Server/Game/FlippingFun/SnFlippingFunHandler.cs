using Google.Protobuf;

namespace WebGame.Server;

/// <summary>开荒宝库·翻翻乐 SmallFunc80 PB228/229/230 的强类型入口。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>绑定客户端 KaiHuangBaoKuFanFanLeCC 的 228/229/230 协议并拒绝未知字段。</summary>
    private void RegisterSnFlippingFunHandlers()
    {
        RegisterProtobuf(80, 228, FlippingFunProtocol.c2sSNFlippingFunInfo.Parser,
            QuerySnFlippingFunAsync, rejectUnknownFields: true);
        RegisterProtobuf(80, 229, FlippingFunProtocol.c2sSNFlippingFunPoint.Parser,
            FlipSnFlippingFunAsync, rejectUnknownFields: true);
        RegisterProtobuf(80, 230, FlippingFunProtocol.c2sSNFlippingFunRecord.Parser,
            QuerySnFlippingFunRecordsAsync, rejectUnknownFields: true);
    }

    /// <summary>status0 查询/复位已结算局；status1 提前或重复结算并原子发奖。</summary>
    private async Task QuerySnFlippingFunAsync(ClientSession session,
        FlippingFunProtocol.c2sSNFlippingFunInfo request)
    {
        if (request.Status is not (0 or 1)) throw new GameplayException("翻翻乐状态请求无效。");
        RoleInfo role = roles.Get(session);
        if (request.Status == 1)
        {
            if (!SnFlippingFunHelper.IsOpen(role)) throw new GameplayException("开荒宝库翻翻乐尚未开放。");
            if (!role.Game.SnFlippingFun.Settled)
                role = await CommitGameplayAsync(session, candidate => SnFlippingFunHelper.Settle(candidate, config));
            await SendSnFlippingFunStateAsync(session, role);
            await SendSnFlippingFunRecordsAsync(session, role);
        }
        else
        {
            // 未开放系统时与线上只读观测一致，直接回空状态，不写角色存档也不弹错误。
            if (!SnFlippingFunHelper.IsOpen(role))
            {
                await SendSnFlippingFunStateAsync(session, role, empty: true);
                return;
            }
            // 查询是已结算局的确认边界；新局首次翻牌再扣券，不在查询时扣物。
            if (role.Game.SnFlippingFun.Settled)
                role = await CommitGameplayAsync(session, candidate => SnFlippingFunHelper.ResetSettled(candidate));
            await SendSnFlippingFunStateAsync(session, role);
        }
    }

    /// <summary>冻结牌值并支付首张开荒抽奖券，十五点或爆牌在候选内自动结算。</summary>
    private async Task FlipSnFlippingFunAsync(ClientSession session,
        FlippingFunProtocol.c2sSNFlippingFunPoint request)
    {
        int value = 0;
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
        {
            value = SnFlippingFunHelper.Flip(candidate, config, request.Index);
            SnFlippingFunHelper.TryAutoSettle(candidate, config);
        });
        await SendAsync(session, 80, 229, new FlippingFunProtocol.s2cSNFlippingFunPoint
        { Index = request.Index, Value = value }.ToByteArray());
        if (role.Game.SnFlippingFun.Settled)
        {
            await SendSnFlippingFunStateAsync(session, role);
            await SendSnFlippingFunRecordsAsync(session, role);
        }
        else if (role.Game.SnFlippingFun.AwaitingSettlement)
            await SendNoticeAsync(session, "牌局已保存，请腾出背包后领取本局奖励。");
    }

    /// <summary>回复角色最近真实发奖记录（最多 recordCount 条，新记录在前）。</summary>
    private Task QuerySnFlippingFunRecordsAsync(ClientSession session,
        FlippingFunProtocol.c2sSNFlippingFunRecord request)
        => SendSnFlippingFunRecordsAsync(session, roles.Get(session));

    /// <summary>下发 PB228 状态；empty 用于未开放系统的线上空响应。</summary>
    private Task SendSnFlippingFunStateAsync(ClientSession session, RoleInfo role, bool empty = false)
    {
        FlippingFunProtocol.s2cSNFlippingFunInfo response = empty
            ? SnFlippingFunHelper.BuildEmpty()
            : SnFlippingFunHelper.BuildState(role);
        return SendAsync(session, 80, 228, response.ToByteArray());
    }

    /// <summary>下发 PB230 记录列表，key 为领奖 Unix 秒、value 为客户端直接展示的发奖文本。</summary>
    private Task SendSnFlippingFunRecordsAsync(ClientSession session, RoleInfo role)
    {
        FlippingFunProtocol.s2cSNFlippingFunRecord response = new();
        foreach (SnFlippingFunRecordInfo record in role.Game.SnFlippingFun.Records)
            response.Records.Add(new FlippingFunProtocol.keyValueIntString
            { Key = record.Time, Value = record.Text });
        return SendAsync(session, 80, 230, response.ToByteArray());
    }
}
