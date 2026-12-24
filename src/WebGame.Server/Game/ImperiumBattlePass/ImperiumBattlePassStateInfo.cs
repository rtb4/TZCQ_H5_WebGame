namespace WebGame.Server;

/// <summary>皇图霸业赛季神威战令（ImperiumBattlePass）进度、经验与免费/高级领取事实，随角色 StateJson 保存。</summary>
public sealed class ImperiumBattlePassStateInfo
{
    /// <summary>当前进度归属的皇图霸业赛季编号；零表示尚未初始化。</summary>
    public int SeasonId;

    /// <summary>客户端当前战令轮次（对应 ImperiumBattlePassConfig 顶层键）。</summary>
    public int Round;

    /// <summary>协议等级（客户端配置等级 1..31）；初始 1 显示“激活”，非 0 基 UI 等级。</summary>
    public int Level = 1;

    /// <summary>当前协议等级内已累计的战令经验（0 至当前等级 exp 成本减一）。</summary>
    public int Experience;

    /// <summary>是否已购买高级战令：0 未购买，1 已购买（本轮未接直购充值，保留字段与校验）。</summary>
    public int Advanced;

    /// <summary>已领取免费奖励的协议等级（对应配置 freeAward 非空的行）。</summary>
    public HashSet<int> FreeClaimed = [];

    /// <summary>已领取高级奖励的协议等级（仅 Advanced=1 时可增加）。</summary>
    public HashSet<int> AdvancedClaimed = [];

    /// <summary>147/18 悬赏经验奖励位图：bit=(id-1)，对应 ImperiumTakeRewardsConfig.id，随赛季切换重置。</summary>
    public int ExpRewardFlag;

    /// <summary>复制赛季、等级、经验和领取位图事实。</summary>
    /// <returns>没有共享可变集合的候选状态。</returns>
    public ImperiumBattlePassStateInfo Clone() => new()
    {
        SeasonId = SeasonId,
        Round = Round,
        Level = Level,
        Experience = Experience,
        Advanced = Advanced,
        FreeClaimed = new(FreeClaimed),
        AdvancedClaimed = new(AdvancedClaimed),
        ExpRewardFlag = ExpRewardFlag
    };

    /// <summary>限制进度、赛季和领取等级，拒绝损坏位图进入客户端协议。</summary>
    public void Validate()
    {
        if (SeasonId < 0 || Round is < 0 or > 1000 || Level is < 1 or > 10000 ||
            Experience < 0 || Advanced is not (0 or 1) ||
            FreeClaimed is null || AdvancedClaimed is null ||
            FreeClaimed.Count > 1000 || AdvancedClaimed.Count > 1000 ||
            FreeClaimed.Any(level => level < 1 || level > 10000) ||
            AdvancedClaimed.Any(level => level < 1 || level > 10000) ||
            ExpRewardFlag < 0 ||
            SeasonId == 0 && (Round != 0 || Level != 1 || Experience != 0 || Advanced != 0 ||
                FreeClaimed.Count != 0 || AdvancedClaimed.Count != 0 || ExpRewardFlag != 0))
            throw new InvalidDataException("皇图霸业战令存档状态无效。");
    }
}
