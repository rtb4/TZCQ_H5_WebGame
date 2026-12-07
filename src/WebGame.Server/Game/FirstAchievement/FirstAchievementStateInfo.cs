namespace WebGame.Server;

/// <summary>个人首杀首获和公共提交凭据，不从当前背包回填历史。</summary>
public sealed class FirstAchievementStateInfo
{
    /// <summary>角色真实完成的活动号:目标号，包含本服竞争候选。</summary>
    public HashSet<string> Achieved = [];
    /// <summary>角色行保存的赢家资格镜像，公共归属以独立公共实体为准。</summary>
    public HashSet<string> Winners = [];
    /// <summary>个人和本服奖励已经领取的活动号:目标号。</summary>
    public HashSet<string> Claimed = [];
    /// <summary>与本角色最近一次首位归属或领取同次保存的公共操作键。</summary>
    public string LastPublicOperation = "";

    /// <summary>复制所有集合，候选修改不会泄漏到已发布缓存。</summary>
    /// <returns>独立事实副本。</returns>
    public FirstAchievementStateInfo Clone() => new()
    {
        Achieved = [.. Achieved], Winners = [.. Winners], Claimed = [.. Claimed],
        LastPublicOperation = LastPublicOperation
    };

    /// <summary>拒绝非法活动键及没有达成或赢家依据的领取记录。</summary>
    /// <exception cref="InvalidDataException">首杀首获存档事实损坏。</exception>
    public void Validate()
    {
        if (Achieved is null || Winners is null || Claimed is null || LastPublicOperation is null ||
            LastPublicOperation.Length > 80 ||
            LastPublicOperation.Length > 0 &&
                !LastPublicOperation.StartsWith("first-achievement:", StringComparison.Ordinal) ||
            Achieved.Any(key => !FirstAchievementHelper.TryKey(key, out _, out _)) ||
            Winners.Any(key => !FirstAchievementHelper.TryKey(key, out int id, out _) || id is not (75 or 77) ||
                !Achieved.Contains(key)) ||
            Claimed.Any(key => !FirstAchievementHelper.TryKey(key, out int id, out _) ||
                !Achieved.Contains(key) || id == 77 && !Winners.Contains(key)))
            throw new InvalidDataException("首杀首获存档无效。");
    }
}
