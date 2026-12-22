namespace WebGame.Server;

/// <summary>冠名特权三档礼包已选用的开通方式与最终奖励领取事实。</summary>
/// <remarks>
/// 客户端 ChampionGiftCC 只认「档位→方式」一对：同一档位三种方式互斥，
/// 状态回包 80/123 会把整表清空重建，所以这里保存的是唯一事实来源。
/// </remarks>
public sealed class ChampionGiftStateInfo
{
    /// <summary>档位编号到已开通方式的映射，方式一灵符、二累计充值、三冠名卡。</summary>
    public Dictionary<int, int> Ways = [];

    /// <summary>三档全部开通后是否已领取最终奖励。</summary>
    public bool FinalClaimed;

    /// <summary>事务候选使用的深拷贝，避免未提交修改污染权威快照。</summary>
    /// <returns>独立副本。</returns>
    public ChampionGiftStateInfo Clone() => new()
    {
        Ways = new(Ways),
        FinalClaimed = FinalClaimed,
    };
}
