namespace WebGame.Server;

/// <summary>单个战魂（WarSoulFurnaceConfig 1..6）的已投入技能、战意点与技能冷却；随角色存档保存。</summary>
public sealed class WarSoulSoulStateInfo
{
    /// <summary>孔位 1..WarSoulFurnaceConfig[soulId].maxWarSpirit 到 WarSoulSkillConfig 技能编号。</summary>
    public Dictionary<int, int> SlotSkills = [];
    /// <summary>战意点索引到累计值；战魂战斗接入前保持为空，保留 PB217 warSpirit 映射。</summary>
    public Dictionary<int, int> WarSpirit = [];
    /// <summary>技能冷却截止的服务器 Unix 秒，0 表示就绪；与 PB217 skillCountDown 同义。</summary>
    public int SkillCountDown;

    /// <summary>深复制孔位、战意与冷却，候选失败不污染权威角色。</summary>
    public WarSoulSoulStateInfo Clone() => new()
    {
        SlotSkills = new(SlotSkills), WarSpirit = new(WarSpirit), SkillCountDown = SkillCountDown
    };

    /// <summary>拒绝越界孔位、非正技能编号、负战意点或负冷却。</summary>
    public void Validate()
    {
        if (SlotSkills is null || WarSpirit is null || SkillCountDown < 0 ||
            SlotSkills.Any(pair => pair.Key is < 1 or > 7 || pair.Value <= 0) ||
            WarSpirit.Any(pair => pair.Key is < 1 or > 7 || pair.Value < 0))
            throw new InvalidDataException("战魂角色存档无效。");
    }
}

/// <summary>战魂（WarSoulFurnaceCC，系统 1095）：当前唤醒战魂、六战魂技能、公共冷却与神念收集位图。</summary>
public sealed class WarSoulStateInfo
{
    /// <summary>当前已唤醒战魂 1..6；0 表示尚未唤醒，作为 PB217 curSoulId。</summary>
    public int CurSoulId;
    /// <summary>公共技能冷却截止的服务器 Unix 秒，作为 PB217 skillCd；0 表示就绪。</summary>
    public int PublicSkillCd;
    /// <summary>按 WarSoulFurnaceConfig 编号 1..6 保存的已投入技能与冷却。</summary>
    public Dictionary<int, WarSoulSoulStateInfo> Souls = [];
    /// <summary>神念收集标记位图：bit(idx)=1&lt;&lt;idx（idx 1..6），对应客户端 bitIsOne(collectMark, idx)。</summary>
    public int CollectMark;
    /// <summary>正在提供战斗附加效果的战魂 1..6（释放时写入，到期清零）；零表示未激活，驱动 EnProp.warSoulState=220。</summary>
    public int BattleSoulId;
    /// <summary>战魂战斗附加窗口截止 Unix 毫秒（释放时刻 + WarSoulFurnaceConfig.lastTime 秒），零表示未激活。</summary>
    public long BattleEndUnixMs;
    /// <summary>附加伤害技能 110620x 的 333ms 冷却截止 TickCount64 毫秒；仅运行时字段，随角色克隆复制。</summary>
    public long AssistEndUnixMs;

    /// <summary>建立独立深快照，避免候选变更污染在线角色。</summary>
    public WarSoulStateInfo Clone() => new()
    {
        CurSoulId = CurSoulId,
        PublicSkillCd = PublicSkillCd,
        Souls = Souls.ToDictionary(pair => pair.Key, pair => pair.Value.Clone()),
        CollectMark = CollectMark,
        BattleSoulId = BattleSoulId,
        BattleEndUnixMs = BattleEndUnixMs,
        AssistEndUnixMs = AssistEndUnixMs
    };

    /// <summary>拒绝越界战魂编号、未知技能位、损坏标记位或非法冷却；旧存档缺省为空状态。</summary>
    public void Validate()
    {
        if (CurSoulId is < 0 or > 6 || PublicSkillCd < 0 || (CollectMark & ~0x7E) != 0 ||
            BattleSoulId is < 0 or > 6 || BattleEndUnixMs < 0 || AssistEndUnixMs < 0 ||
            Souls is null || Souls.Count > 6 ||
            Souls.Any(pair => pair.Key is < 1 or > 6 || pair.Value is null))
            throw new InvalidDataException("战魂角色存档无效。");
        foreach (KeyValuePair<int, WarSoulSoulStateInfo> pair in Souls)
            pair.Value.Validate();
    }
}
