namespace WebGame.Server;

/// <summary>九转龙神珍宝镶嵌的 80 系协议：取全量、镶嵌、卸下。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>登记龙神镶嵌请求；登录时客户端 initLogin 会自己发 80/175 取全量。</summary>
    private void RegisterDragonSonInlayHandlers()
    {
        RegisterBinary(DragonSonInlayHelper.SystemId, DragonSonInlayHelper.InfoMessage, SendDragonSonInlayInfoAsync);
        RegisterBinary(DragonSonInlayHelper.SystemId, DragonSonInlayHelper.PutOnMessage, PutOnDragonSonInlayAsync);
        RegisterBinary(DragonSonInlayHelper.SystemId, DragonSonInlayHelper.TakeoffMessage, TakeoffDragonSonInlayAsync);
    }

    /// <summary>回执全部 45 个孔位的已镶嵌编号；空孔发 0，客户端据此重建 dataInfo。</summary>
    /// <param name="session">当前会话。</param><param name="body">c2sDragonSonInlayInfo 空包体。</param>
    /// <returns>80/175 发送完成的任务。</returns>
    private async Task SendDragonSonInlayInfoAsync(ClientSession session, byte[] body)
    {
        _ = body;
        RoleInfo role = roles.Get(session);
        await SendAsync(session, DragonSonInlayHelper.SystemId, DragonSonInlayHelper.InfoMessage,
            DragonSonInlayHelper.InfoBody(role, config));
    }

    /// <summary>处理镶嵌：扣除选中的珍宝实例，记录孔位并推送该孔位。</summary>
    /// <param name="session">当前会话。</param>
    /// <param name="body">c2sDragonSonInlayPutOn{uid=1,bagType=2,pos=3} 包体。</param>
    /// <returns>候选提交与 80/178 推送完成的任务。</returns>
    private async Task PutOnDragonSonInlayAsync(ClientSession session, byte[] body)
    {
        long uid = (long)Math.Truncate(ProtoBody.ReadRepeatedDouble(body, 1).FirstOrDefault());
        int bagType = ProtoBody.ReadInt32(body, 2);
        int pos = ProtoBody.ReadInt32(body, 3);
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
            DragonSonInlayHelper.PutOn(candidate, config, uid, bagType, pos));
        await SendAsync(session, DragonSonInlayHelper.SystemId, DragonSonInlayHelper.PosMessage,
            DragonSonInlayHelper.PosMessageBody(role, pos));
    }

    /// <summary>处理卸下：按 14 号袋发回珍宝，清除孔位并推送该孔位。</summary>
    /// <param name="session">当前会话。</param>
    /// <param name="body">c2sDragonSonInlayTakeoff{pos=1} 包体。</param>
    /// <returns>候选提交与 80/178 推送完成的任务。</returns>
    private async Task TakeoffDragonSonInlayAsync(ClientSession session, byte[] body)
    {
        int pos = ProtoBody.ReadInt32(body, 1);
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
            DragonSonInlayHelper.Takeoff(candidate, config, pos));
        await SendAsync(session, DragonSonInlayHelper.SystemId, DragonSonInlayHelper.PosMessage,
            DragonSonInlayHelper.PosMessageBody(role, pos));
    }
}
