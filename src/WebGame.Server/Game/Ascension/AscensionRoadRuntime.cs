namespace WebGame.Server;

/// <summary>准确在线会话持有的飞升运行快照；存档保存玩法事实，本对象仅记录已发布通知和波次。</summary>
internal sealed class AscensionRoadBattleRuntime
{
    /// <summary>配置确认的准确私有实例及层数。</summary>
    internal required AscensionRoadEntryRequest Entry { get; init; }
    /// <summary>入场挑战快照，结算清除存档挑战后仍能恢复返回位置和本次起始时间。</summary>
    internal required AscensionRoadChallengeState Initial { get; init; }
    /// <summary>已经创建真实实体的波数；同一角色时钟不能重复刷新。</summary>
    internal int SpawnedWave { get; set; }
    /// <summary>已发送候选的波数，重复时钟不重复打开三选一窗口。</summary>
    internal int CandidateWaveSent { get; set; }
    /// <summary>上次已发送的阶段摘要，避免每100ms重复发送相同状态。</summary>
    internal string StageSent { get; set; } = "";
    /// <summary>结算窗口是否已经发布，返回地图保存失败重试时仍保证只通知一次。</summary>
    internal bool ResultSent { get; set; }
}
