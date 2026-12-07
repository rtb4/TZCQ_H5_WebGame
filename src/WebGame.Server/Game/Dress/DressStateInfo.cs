namespace WebGame.Server;

/// <summary>装扮或称号的激活事实，属性从当前等级配置重建，不保存最终面板。</summary>
public sealed class AppearanceActivationInfo
{
    /// <summary>对应ZhuangBanId.id或TitleConf.Id的真实配置编号。</summary>
    public int Id;
    /// <summary>当前已经支付材料的星级，首次激活为一。</summary>
    public int Level = 1;
    /// <summary>本次首次激活的UTC Unix秒，续时不覆盖原始激活时间。</summary>
    public long ActivatedAt;
    /// <summary>UTC Unix秒截止时间，零表示永久激活。</summary>
    public long ExpiresAt;

    /// <summary>复制独立激活事实。</summary>
    /// <returns>不与源角色共享的记录。</returns>
    public AppearanceActivationInfo Clone() => (AppearanceActivationInfo)MemberwiseClone();
}

/// <summary>一件外观的一条成长记录，待领取进度和已生效层数分别保存。</summary>
public sealed class AppearanceGrowthInfo
{
    /// <summary>配置中的成长条目索引。</summary>
    public int Index;
    /// <summary>已经兑换并永久生效的成长层数。</summary>
    public int Level;
    /// <summary>已发生但尚未兑换属性或奖励的权威事件数量。</summary>
    public int Progress;
    /// <summary>已经完成但尚未领取的道具奖励次数。</summary>
    public int RewardTimes;
    /// <summary>已实际完成次数，用于现代48号成长状态与配置总上限。</summary>
    public int TotalFinish;
    /// <summary>当前自然日完成次数，按UTC+8日期隔离。</summary>
    public int TodayFinish;
    /// <summary>TodayFinish所属UTC+8日期，格式yyyyMMdd。</summary>
    public int Day;

    /// <summary>复制独立成长记录。</summary>
    /// <returns>不与源角色共享的记录。</returns>
    public AppearanceGrowthInfo Clone() => (AppearanceGrowthInfo)MemberwiseClone();
}

/// <summary>衣柜事实；永久激活、限时激活和当前幻化相互独立。</summary>
public sealed class DressStateInfo
{
    /// <summary>当前有效的永久及限时激活事实，以准确装扮ID索引。</summary>
    public Dictionary<int, AppearanceActivationInfo> Activated = [];
    /// <summary>永久激活清单，取消幻化、死亡、切图及下线均不删除。</summary>
    public HashSet<int> PermanentActivatedIds = [];
    /// <summary>历史首次获得清单，仅用于真实收集成长，续时和重复请求不重复计数。</summary>
    public HashSet<int> AcquiredIds = [];
    /// <summary>位置到当前幻化的装扮ID，不保存资源编号或道具编号。</summary>
    public Dictionary<int, int> WornByPosition = [];
    /// <summary>装扮ID及配置索引对应的独立成长事实。</summary>
    public Dictionary<int, Dictionary<int, AppearanceGrowthInfo>> Growth = [];
    /// <summary>杀器展示状态，由原44/8协议维护。</summary>
    public int SwordState;

    /// <summary>深复制完整衣柜，经济候选不与在线角色共享集合。</summary>
    /// <returns>独立衣柜事实。</returns>
    public DressStateInfo Clone() => new()
    {
        Activated = Activated.ToDictionary(pair => pair.Key, pair => pair.Value.Clone()),
        PermanentActivatedIds = [.. PermanentActivatedIds],
        AcquiredIds = [.. AcquiredIds],
        WornByPosition = new(WornByPosition),
        Growth = Growth.ToDictionary(pair => pair.Key,
            pair => pair.Value.ToDictionary(row => row.Key, row => row.Value.Clone())),
        SwordState = SwordState
    };

    /// <summary>校验持久事实结构，拒绝坏存档而非默默回退为空衣柜。</summary>
    /// <exception cref="InvalidDataException">集合、编号、有效期或成长层数无效。</exception>
    public void Validate()
    {
        AppearanceStateHelper.Validate(Activated, PermanentActivatedIds, AcquiredIds, Growth);
        if (WornByPosition is null || WornByPosition.Any(pair =>
                pair.Key is <= 0 or > 26 || pair.Value <= 0 || !Activated.ContainsKey(pair.Value)) ||
            SwordState is < 0 or > 1)
            throw new InvalidDataException("装扮幻化或杀器状态无效。");
    }
}

/// <summary>衣柜与称号共享的结构校验，不承载业务规则或网络入口。</summary>
internal static class AppearanceStateHelper
{
    /// <summary>校验激活及成长集合的内部一致性，不比较当前时间以保留待清理过期记录。</summary>
    /// <param name="activated">准确激活事实。</param><param name="permanent">永久激活清单。</param>
    /// <param name="acquired">历史首次获得清单。</param><param name="growth">逐项成长事实。</param>
    /// <exception cref="InvalidDataException">存在不一致或非法数值。</exception>
    public static void Validate(Dictionary<int, AppearanceActivationInfo> activated, HashSet<int> permanent,
        HashSet<int> acquired, Dictionary<int, Dictionary<int, AppearanceGrowthInfo>> growth)
    {
        if (activated is null || permanent is null || acquired is null || growth is null ||
            acquired.Any(id => id <= 0) ||
            activated.Any(pair => pair.Value is null || pair.Key <= 0 || pair.Key != pair.Value.Id ||
                pair.Value.Level <= 0 || pair.Value.ActivatedAt < 0 || pair.Value.ExpiresAt < 0 ||
                pair.Value.ExpiresAt != 0 && pair.Value.ExpiresAt <= pair.Value.ActivatedAt ||
                !acquired.Contains(pair.Key)) ||
            !permanent.SetEquals(activated.Where(pair => pair.Value.ExpiresAt == 0).Select(pair => pair.Key)) ||
            growth.Any(pair => pair.Key <= 0 || !acquired.Contains(pair.Key) || pair.Value is null ||
                pair.Value.Any(row => row.Value is null || row.Key <= 0 || row.Key != row.Value.Index ||
                    row.Value.Level < 0 || row.Value.Progress < 0 || row.Value.RewardTimes < 0 ||
                    row.Value.TotalFinish < 0 || row.Value.TodayFinish < 0 || row.Value.Day < 0)))
            throw new InvalidDataException("装扮或称号激活、期限及成长存档无效。");
    }
}
