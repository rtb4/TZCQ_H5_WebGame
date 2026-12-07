using WebGame.Server.BladesProtocol;

namespace WebGame.Server;

/// <summary>固定客户端DaoDaoQianKunCC的查询、激活和杀怪收益同步。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>按真实Protobuf类型注册两个名刀请求，不增加客户端未注册的激活响应。</summary>
    private void RegisterBladeHandlers()
    {
        RegisterProtobuf(80, 150, c2sDaoDaoQianKunInfo.Parser, QueryBladeAsync,
            rejectUnknownFields: true);
        RegisterProtobuf(80, 151, c2sDaoDaoQianKunActivate.Parser, ActivateBladeAsync,
            rejectUnknownFields: true);
    }

    /// <summary>处理空PB查询并恢复全部永久激活事实。</summary>
    /// <param name="session">准确在线会话。</param><param name="request">固定空消息。</param>
    /// <returns>S80/150权威状态发送完成。</returns>
    private Task QueryBladeAsync(ClientSession session, c2sDaoDaoQianKunInfo request) =>
        SendBladeStateAsync(session, roles.Get(session));

    /// <summary>在统一经济候选中完成激活；已激活的重发只同步状态，不重复扣费。</summary>
    /// <param name="session">持账号门的准确会话。</param><param name="request">准确名刀编号及激活方式。</param>
    /// <returns>保存、物品和属性差分及原生激活列表同步完成。</returns>
    private async Task ActivateBladeAsync(ClientSession session, c2sDaoDaoQianKunActivate request)
    {
        RoleInfo before = roles.Get(session);
        if (BladeHelper.IsActive(before, request.Id))
        {
            // 无经济变更也验证准确编号、开放资格和方式，不能吞掉非法请求。
            BladeHelper.Activate(before.Clone(), config, request.Id, request.Way);
            await SendBladeStateAsync(session, before);
            return;
        }
        await CommitGameplayAsync(session, role => BladeHelper.Activate(role, config, request.Id, request.Way));
    }

    /// <summary>发送固定PB字段1的已激活编号列表；空正文表示尚未激活任何名刀。</summary>
    /// <param name="session">接收连接。</param><param name="role">已提交角色。</param>
    /// <returns>S80/150发送完成。</returns>
    private Task SendBladeStateAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, 80, 150, PacketHelper.Write(output =>
        {
            foreach (int id in BladeHelper.ActiveIds(role, config))
                PacketHelper.Int(output, 1, id);
        }));

    /// <summary>在经济提交后同步名刀激活及日收益变化，收益飘字不从余额差分反推。</summary>
    /// <param name="session">接收会话。</param><param name="before">提交前快照。</param>
    /// <param name="after">已保存快照。</param><returns>必要状态及S0/67发送完成。</returns>
    private async Task SendBladeChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        if (!BladeHelper.ActiveIds(before, config).SequenceEqual(BladeHelper.ActiveIds(after, config)))
            await SendBladeStateAsync(session, after);
        int day = BladeHelper.Today();
        foreach (int type in new[] { 16, 18 })
        {
            int previous = BladeHelper.DailyTotal(before, type, day);
            int total = BladeHelper.DailyTotal(after, type, day);
            if (previous != total)
                await SendBladeIncomeAsync(session, after, type, Math.Max(0, total - previous), total);
        }
    }

    /// <summary>登录实体就绪及自然日切换后恢复日累计，零新增收益不制造额外货币。</summary>
    /// <param name="session">当前会话。</param><param name="role">已提交角色。</param>
    /// <returns>元宝与灵符两项权威日累计发送完成。</returns>
    private async Task SendBladeDailyStateAsync(ClientSession session, RoleInfo role)
    {
        int day = BladeHelper.Today();
        foreach (int type in new[] { 16, 18 })
            await SendBladeIncomeAsync(session, role, type, 0, BladeHelper.DailyTotal(role, type, day));
    }

    /// <summary>编码GameLogic.doDaoDaoYuanBao的double句柄及三个int，特殊属性决定原生飘字类型。</summary>
    /// <param name="session">当前连接。</param><param name="role">主角色实例。</param>
    /// <param name="type">特殊属性16或18。</param><param name="gained">本次已保存收益，恢复时为零。</param>
    /// <param name="total">本服今日已保存累计。</param><returns>原生S0/67发送完成。</returns>
    private Task SendBladeIncomeAsync(ClientSession session, RoleInfo role, int type, int gained, int total)
    {
        using GameByteWriter writer = new();
        writer.Double(EntityHandle(role));
        writer.Int(type);
        writer.Int(gained);
        writer.Int(total);
        return SendAsync(session, 0, 67, writer.ToArray());
    }
}
