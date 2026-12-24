namespace WebGame.Server;

/// <summary>
/// 智能辅助系统（AiAssistant，系统 738 / 特权 256）的角色级持久事实：
/// S168 s2cAIAssistInfo 的 actCnt（已完成激活轮次）、count（付费礼包购买次数 renewCnt）与今日每日奖励日戳。
/// 绑定有效期本身由现有 Privileges[256].EndTime（S3/35、S3/36 体验卡协议）保存，不重复存储。
/// </summary>
public sealed class AIAssistStateInfo
{
    /// <summary>已完成的激活轮次计数（S168 的 actCnt；下一轮条件按 actCnt+1 取 AITequanActive，超出取最后一轮）。</summary>
    public int ActivateCount;

    /// <summary>付费礼包（RechargeType.addUpRecharge 48/118）购买次数（S168 的 count，客户端 renewCnt）。</summary>
    public int RenewCount;

    /// <summary>最近一次领取每日奖励的 UTC+8 业务日 yyyyMMdd；0 表示尚未领取，跨日自然失效。</summary>
    public int DailyAwardDate;

    /// <summary>建立独立深快照，候选计算不影响在线对象。</summary>
    /// <returns>独立副本。</returns>
    public AIAssistStateInfo Clone() => new()
    {
        ActivateCount = ActivateCount,
        RenewCount = RenewCount,
        DailyAwardDate = DailyAwardDate
    };

    /// <summary>校验持久字段范围，异常存档在加载与保存时直接拒绝。</summary>
    public void Validate()
    {
        if (ActivateCount is < 0 or > 999)
            throw new InvalidDataException("角色智能辅助激活次数超出配置范围。");
        if (RenewCount is < 0 or > 999)
            throw new InvalidDataException("角色智能辅助付费次数超出配置范围。");
        if (DailyAwardDate != 0 && (DailyAwardDate < 20000101 || DailyAwardDate > 99991231))
            throw new InvalidDataException("角色智能辅助每日奖励日戳无效。");
    }
}
