namespace WebGame.Server;

/// <summary>天帝宝库的27系协议：面板取状态与领取奖励。</summary>
/// <remarks>
/// 客户端 EmperorArmoryCC 只有两条协议，都挂在 PackageID.Recharge(27)：
/// regPb(101) 接 s2cHeavenTreasureInfo、regPb(105) 接 s2cHeavenTreasureResult；
/// 领取时 sendPb(101,{index})。原服由支付回调驱动额度，本服改由既有充值累计推导。
/// </remarks>
public sealed partial class NetworkEngine
{
    /// <summary>登记天帝宝库请求；101同时承担查询与领取，由包体是否带index区分。</summary>
    private void RegisterHeavenTreasureHandlers() => RegisterBinary(27, 101, HeavenTreasureAsync);

    /// <summary>处理面板查询与领奖：带index走候选提交，空包体只回当前状态。</summary>
    /// <param name="session">当前会话。</param><param name="body">c2sHeavenTreasureReq 原始包体。</param>
    /// <returns>领奖结果与权威状态发送完成的任务。</returns>
    private async Task HeavenTreasureAsync(ClientSession session, byte[] body)
    {
        int index = HeavenTreasureHelper.ReadIndex(body);
        if (index <= 0)
        {
            RoleInfo current = roles.Get(session);
            // 面板打开时留一行可对照的日志，便于确认“额度是否真的随充值增长”。
            UIMessage.SendUIMsg($"天帝宝库：累计额度 {HeavenTreasureHelper.RechargeCnt(current)}，" +
                $"已领 {current.Game.HeavenTreasure.Claimed?.Count ?? 0} 档。");
            await SendHeavenTreasureInfoAsync(session, current);
            return;
        }
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
            HeavenTreasureHelper.Claim(candidate, config, index));
        UIMessage.SendUIMsg($"天帝宝库：领取第 {index} 档成功，累计额度 {HeavenTreasureHelper.RechargeCnt(role)}。");
        await SendAsync(session, 27, HeavenTreasureHelper.ResultMessage, HeavenTreasureHelper.ResultBody(index));
        await SendHeavenTreasureInfoAsync(session, role);
    }

    /// <summary>下发天帝宝库全量状态，登录、领取与充值变化后都会刷新一次。</summary>
    /// <param name="session">接收状态的会话。</param><param name="role">权威角色快照。</param>
    /// <returns>27/101发送任务。</returns>
    private Task SendHeavenTreasureInfoAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, 27, HeavenTreasureHelper.InfoMessage, HeavenTreasureHelper.InfoBody(role, config));
}
