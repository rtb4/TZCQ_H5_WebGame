namespace WebGame.Server;

/// <summary>
/// 皇图霸业赛季兵力存档（150913 兵力道具自动使用后累加的存储兵力，以及 147/2 派兵真实扣除与累计）。
/// 仅保存有真实业务事实的当前赛季、可用兵力与派兵累计，不虚构占领、阵营或排行数据。
/// </summary>
public sealed class ImperiumTroopsStateInfo
{
    /// <summary>当前兵力归属的皇图霸业赛季编号，0 表示尚未记录。</summary>
    public int SeasonId;

    /// <summary>当前赛季已存储的可用兵力（150913 每使用 1 个按 useArg=1 增加 1，受存储上限约束）。</summary>
    public int Troops;

    /// <summary>今日派兵攻城累计兵力（147/1 dailyTroops 同源；UTC+8 自然日，跨日清零）。</summary>
    public int DailyTroops;

    /// <summary>本赛季派兵攻城累计兵力（147/1 seasonTroops 同源；赛季切换清零）。</summary>
    public int SeasonTroops;

    /// <summary>DailyTroops 归属的 UTC+8 日期戳 yyyyMMdd（0 表示尚未写入，首次 Ensure 补当天）。</summary>
    public int DailyStamp;

    /// <summary>昨日派兵攻城累计兵力（UTC+8 自然日，Ensure 跨日时由昨日 DailyTroops 滚动保存；用于 147 总指挥职位）。</summary>
    public int YesterdayTroops;

    /// <summary>YesterdayTroops 归属的 UTC+8 日期戳 yyyyMMdd（0 表示无昨日记录）。</summary>
    public int YesterdayStamp;

    /// <summary>
    /// 兵力自然恢复结算锚点（Unix 秒；0=旧存档尚未初始化，由下次 Ensure 记为当前业务时间）。
    /// 每满 60 秒按 ImperiumBaseConfig.secondRecover 恢复一次兵力，余秒保留供 147/1 lastRecoverTime
    /// 与客户端 ImperialReinforceTroopsWin.updateRecoverTime 的「全部回满耗时」倒计时同源计算。
    /// </summary>
    public int LastRecoverTime;

    /// <summary>最近一次 147/2 派兵操作键，与角色行同次保存供全服派兵公共实体确认或撤销预留。</summary>
    public string LastDispatchOperation = "";

    /// <summary>最近若干次真实 147/2 派兵的个人存档事实，供公共预留确认校验与诊断。</summary>
    public List<ImperiumPersonalDispatchInfo> Dispatches = [];

    /// <summary>复制兵力状态与派兵记录列表，供候选角色提交与变更比较使用。</summary>
    /// <returns>与当前实例字段一致且不共享可变列表的副本。</returns>
    public ImperiumTroopsStateInfo Clone()
    {
        ImperiumTroopsStateInfo copy = (ImperiumTroopsStateInfo)MemberwiseClone();
        copy.Dispatches = Dispatches.Select(record => record.Clone()).ToList();
        return copy;
    }

    /// <summary>校验兵力状态与派兵记录字段范围，拒绝异常存档。</summary>
    public void Validate()
    {
        if (SeasonId is < 0 or > 1000 || Troops is < 0 or > 1000000 ||
            DailyTroops is < 0 or > 1000000000 || SeasonTroops is < 0 or > 1000000000 ||
            DailyStamp is < 0 or > 99991231 || YesterdayTroops is < 0 or > 1000000000 ||
            YesterdayStamp is < 0 or > 99991231)
            throw new InvalidDataException("皇图霸业兵力存档状态无效。");
        if (DailyStamp is > 0 and < 20000101)
            throw new InvalidDataException("皇图霸业兵力存档状态无效。");
        if (DailyTroops > 0 && DailyStamp == 0)
            throw new InvalidDataException("皇图霸业兵力存档状态无效。");
        if (YesterdayStamp is > 0 and < 20000101)
            throw new InvalidDataException("皇图霸业兵力存档状态无效。");
        if (YesterdayTroops > 0 && YesterdayStamp == 0)
            throw new InvalidDataException("皇图霸业兵力存档状态无效。");
        if (LastRecoverTime < 0)
            throw new InvalidDataException("皇图霸业兵力恢复时间存档状态无效。");
        if (LastDispatchOperation is null || Dispatches is null || Dispatches.Count > 32 ||
            LastDispatchOperation.Length > 80 ||
            (LastDispatchOperation.Length > 0 &&
                !LastDispatchOperation.StartsWith(ImperiumTroopsHelper.DispatchOperationPrefix, StringComparison.Ordinal)))
            throw new InvalidDataException("皇图霸业派兵存档状态无效。");
        foreach (ImperiumPersonalDispatchInfo? record in Dispatches)
        {
            if (record is null || string.IsNullOrEmpty(record.OperationKey) || record.OperationKey.Length > 80 ||
                !record.OperationKey.StartsWith(ImperiumTroopsHelper.DispatchOperationPrefix, StringComparison.Ordinal) ||
                record.SeasonId is <= 0 or > 1000 || record.NodeId <= 0 || record.CampId is < 0 or > 100 ||
                record.Troops is <= 0 or > 1000000 || record.DispatchTimes is not (1 or 5) ||
                record.MoralePct is < 0 or > 100000 ||
                record.CreatedAt <= 0 || record.EndTime <= record.CreatedAt)
                throw new InvalidDataException("皇图霸业派兵存档状态无效。");
        }
        if (Dispatches.Select(record => record.OperationKey).Distinct().Count() != Dispatches.Count)
            throw new InvalidDataException("皇图霸业派兵存档状态无效。");
        if (LastDispatchOperation.Length > 0 && !Dispatches.Any(record => record.OperationKey == LastDispatchOperation))
            throw new InvalidDataException("皇图霸业派兵存档状态无效。");
    }
}

/// <summary>角色存档中的一条 147/2 派兵事实，与全服派兵公共实体按操作键和业务字段核对。</summary>
public sealed class ImperiumPersonalDispatchInfo
{
    /// <summary>稳定派兵操作键（前缀 imperium-dispatch:），与角色行同次保存。</summary>
    public string OperationKey = "";
    /// <summary>派兵所属皇图霸业赛季编号。</summary>
    public int SeasonId;
    /// <summary>目标城池节点编号。</summary>
    public int NodeId;
    /// <summary>派兵角色阵营（服务端权威分配 1..16，与 ImperiumCamp 及 S147/1 campId 一致；历史记录可为 0）。</summary>
    public int CampId;
    /// <summary>预计增加的攻城值（暂按消耗兵力 costTroops×次数记录，到达结算未实现）。</summary>
    public int Troops;
    /// <summary>派兵次数（1 或 5）。</summary>
    public int DispatchTimes;
    /// <summary>派兵时按攻方生命值与目标城守将生命值计算的士气加成百分比（单位 100=1%，10000=100%；0=旧记录按 100% 兼容）。</summary>
    public int MoralePct;
    /// <summary>派兵业务时间（Unix 秒）。</summary>
    public int CreatedAt;
    /// <summary>行军到达时间（Unix 秒 = CreatedAt + ImperiumBaseConfig.troopsDelay）。</summary>
    public int EndTime;

    /// <summary>复制一条派兵事实。</summary>
    /// <returns>字段一致的独立副本。</returns>
    public ImperiumPersonalDispatchInfo Clone() => (ImperiumPersonalDispatchInfo)MemberwiseClone();
}
