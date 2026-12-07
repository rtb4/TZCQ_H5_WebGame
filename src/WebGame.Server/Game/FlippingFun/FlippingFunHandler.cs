using Google.Protobuf;

namespace WebGame.Server;

/// <summary>翻翻乐PB188/189/190的强类型入口及已提交牌局恢复。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>显式绑定SmallFunc80的原生生成类型，拒绝未知字段及缺少必填牌位。</summary>
    private void RegisterFlippingFunHandlers()
    {
        RegisterProtobuf(80, 188, FlippingFunProtocol.c2sFlippingFunInfo.Parser,
            QueryFlippingFunAsync, rejectUnknownFields: true);
        RegisterProtobuf(80, 189, FlippingFunProtocol.c2sFlippingFunPoint.Parser,
            FlipFlippingFunAsync, rejectUnknownFields: true);
        RegisterProtobuf(80, 190, FlippingFunProtocol.c2sFlippingFunRecord.Parser,
            QueryFlippingFunRecordsAsync, rejectUnknownFields: true);
    }

    /// <summary>恢复未结算牌局，或在status1时原子领取并回复相同结算结果。</summary>
    /// <param name="session">持账号门的准确连接。</param><param name="request">0查询、1提前或重复结算。</param>
    /// <returns>牌局和全服中奖名单同步完成的任务。</returns>
    private async Task QueryFlippingFunAsync(ClientSession session, FlippingFunProtocol.c2sFlippingFunInfo request)
    {
        if (request.Status is not (0 or 1)) throw new GameplayException("翻翻乐状态请求无效。");
        RoleInfo role = roles.Get(session);
        if (request.Status == 1)
        {
            role = await CommitGameplayAsync(session, candidate => FlippingFunHelper.Settle(candidate, config));
            await SendFlippingFunStateAsync(session, role);
            await SendFlippingFunRecordsAsync(session);
        }
        else
        {
            // 查询是已结算局的确认边界；新局首次翻牌再扣开局道具，不在查询时扣物。
            if (role.Game.FlippingFun.Settled)
                role = await CommitGameplayAsync(session, candidate => FlippingFunHelper.ResetSettled(candidate));
            await SendFlippingFunStateAsync(session, role);
        }
    }

    /// <summary>冻结牌值并支付首次开局成本，十五分或爆牌在候选内尝试自动结算。</summary>
    /// <param name="session">持账号门的准确连接。</param><param name="request">一基牌位。</param>
    /// <returns>实际牌值和结算状态已发送的任务。</returns>
    private async Task FlipFlippingFunAsync(ClientSession session, FlippingFunProtocol.c2sFlippingFunPoint request)
    {
        int value = 0;
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
        {
            value = FlippingFunHelper.Flip(candidate, config, request.Index);
            FlippingFunHelper.TryAutoSettle(candidate, config);
        });
        await SendAsync(session, 80, 189, new FlippingFunProtocol.s2cFlippingFunPoint
        { Index = request.Index, Value = value }.ToByteArray());
        if (role.Game.FlippingFun.Settled)
        {
            await SendFlippingFunStateAsync(session, role);
            await SendFlippingFunRecordsAsync(session);
        }
        else if (role.Game.FlippingFun.AwaitingSettlement)
            await SendNoticeAsync(session, "牌局已保存，请腾出背包后领取本局奖励。");
    }

    /// <summary>回复全服最新十五条真实十五点中奖记录。</summary>
    /// <param name="session">当前连接。</param><param name="request">真实空记录请求。</param>
    /// <returns>记录发送完成的任务。</returns>
    private Task QueryFlippingFunRecordsAsync(ClientSession session,
        FlippingFunProtocol.c2sFlippingFunRecord request) => SendFlippingFunRecordsAsync(session);

    /// <summary>登录及查询时恢复九张牌；已发奖状态使用原生rewardStatus，不再次发奖。</summary>
    /// <param name="session">当前连接。</param><param name="role">已提交角色。</param>
    /// <returns>PB188发送完成的任务。</returns>
    private Task SendFlippingFunStateAsync(ClientSession session, RoleInfo role)
    {
        FlippingFunStateInfo state = role.Game.FlippingFun;
        FlippingFunProtocol.s2cFlippingFunInfo response = new()
        { Status = state.Settled ? 1 : 0, PointSum = state.Points.Sum() };
        response.Points.Add(state.Points);
        return SendAsync(session, 80, 188, response.ToByteArray());
    }

    /// <summary>沿原生keyValueIntString发送全服获奖时间和公告文本，个人牌局不生成记录。</summary>
    /// <param name="session">当前连接。</param>
    /// <returns>PB190发送完成的任务。</returns>
    private async Task SendFlippingFunRecordsAsync(ClientSession session)
    {
        FlippingFunPublicState.WinningRecord[] records;
        await flippingFunGate.WaitAsync().ConfigureAwait(false);
        try { records = FlippingFunStore().Read().Records.ToArray(); }
        finally { flippingFunGate.Release(); }
        // 公共实体只保存真实身份与时间；发送时生成界面所需公告，不在公共门内等待网络。
        FlippingFunProtocol.s2cFlippingFunRecord response = new();
        foreach (FlippingFunPublicState.WinningRecord record in records)
            response.Records.Add(new FlippingFunProtocol.keyValueIntString
            { Key = record.At, Value = $"{record.Name}翻到了15点幸运奖励" });
        await SendAsync(session, 80, 190, response.ToByteArray());
    }
}
