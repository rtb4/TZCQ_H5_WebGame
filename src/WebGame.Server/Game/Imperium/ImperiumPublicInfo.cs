namespace WebGame.Server;

/// <summary>
/// 皇图霸业全服公共实体：147/2 派兵行军的真实记录、角色保存前的待确认预留，
/// 以及 147/8/9 真实任命的城池守将（只保存玩家主动任命的守将事实，初始守将来自 ImperiumMapConfig）。
/// 由实体工具保存关联子表，不保存任何未发生的攻城值、城市归属或排行事实。
/// </summary>
public sealed class ImperiumPublicInfo : PublicStateInfo
{
    /// <summary>已经与角色行同次确认的派兵记录（按赛季与到达时间过滤后下发 dispatchList）。</summary>
    public ListSafe<ImperiumPublicEntry> Dispatches = [];
    /// <summary>角色行保存前已持久化的派兵预留，启动或保存确认时按角色存档恢复或撤销。</summary>
    public ListSafe<ImperiumPublicEntry> Pending = [];
    /// <summary>147/8/9 任命的城池守将（当前赛季；每城最多一名，每名成员最多守一城）。</summary>
    public ListSafe<ImperiumDefenderEntry> Defenders = [];
    /// <summary>当前赛季已发生归属变化的城池（未记录的城池归属回退 ImperiumMapConfig.initialCampId）。</summary>
    public ListSafe<ImperiumCityEntry> Cities = [];
    /// <summary>当前赛季各玩家在各城池的累计攻城值（到达结算逐条累加）。</summary>
    public ListSafe<ImperiumCityAttackerEntry> Attackers = [];
    /// <summary>当前赛季城池占领历史（147/22 数据源）。</summary>
    public ListSafe<ImperiumConquestEntry> History = [];
    /// <summary>已结算到达的派兵操作键（幂等去重，避免重复累加攻城值）。</summary>
    public ListSafe<ImperiumSettledDispatchEntry> Settled = [];
    /// <summary>当前赛季全服日志（147/16：占城 type=1、罢免守将 type=2、任命守将 type=3）。</summary>
    public ListSafe<ImperiumZoneLogRecord> ZoneLogs = [];
    /// <summary>当前赛季轩辕皇城每日 24 点（UTC+8 自然日 00:00）结算进度：每赛季每皇城一条最近已结算日界。</summary>
    public ListSafe<ImperiumKingSettleEntry> KingSettles = [];
    /// <summary>当前赛季 147/3..5 联盟投靠申请（每个申请方对每个目标阵营最多一条，接受/拒绝后移除）。</summary>
    public ListSafe<ImperiumAllianceApplyEntry> AllianceApplies = [];
    /// <summary>当前赛季 147/4 已成立的联盟关系（宗主国/藩国一对一，本赛季不可解除，赛季切换清理）。</summary>
    public ListSafe<ImperiumAllianceEntry> Alliances = [];
    /// <summary>皇图霸业终占奖励赛季结算标记（每赛季一条；赛季结束 EndUnix 后惰性结算并持久化，不随新赛季清理）。</summary>
    public ListSafe<ImperiumFinalSettleEntry> FinalSettles = [];
    /// <summary>皇图霸业终占奖励赛季结算快照：每名参与过活动的角色一行，记录其最终所属联盟应得的 finalOverlord/finalVassal 合并奖励文本；不随新赛季清理，供角色登录 147/1 时幂等投递邮箱。</summary>
    public ListSafe<ImperiumFinalRewardEntry> FinalRewards = [];
    /// <summary>皇城个人归属奖励（finalMaxTroops）：赛季结束时轩辕皇城最终归属阵营中赛季派兵最高的角色专属奖励，每赛季一条，按角色保留供登录 147/1 时幂等投递。</summary>
    public ListSafe<ImperiumFinalPersonalRewardEntry> FinalPersonalRewards = [];
    /// <summary>天下共主奖励（ImperiumBaseConfig.txgzRewards）：赛季结算时同一联盟同时占领四大主城与轩辕皇城，联盟国王（宗主国阵营赛季派兵第一名）获得专属坐骑与称号，每赛季一条，按角色保留供登录 147/1 时幂等投递。</summary>
    public ListSafe<ImperiumFinalUltimateRewardEntry> FinalUltimateRewards = [];
    /// <summary>赛季排名奖励（ImperiumTroopsRewardsConfig）：赛季结算时按个人赛季派兵累计排名落档且总派遣兵力大于档位 traget 的角色获得对应档位 rewards，每赛季每获奖角色一条，供登录 147/1 时幂等投递。</summary>
    public ListSafe<ImperiumFinalRankRewardEntry> FinalRankRewards = [];
    /// <summary>每日占领奖励业务日锁存（ImperiumTabConfig[2]“每日0点结算后，可领取以下奖励”）：每赛季每业务日每座配置每日奖励的城池一条，记录当日锁存的归属阵营与玩家守将，供 147/12/13 读取；仅保留最近若干业务日。</summary>
    public ListSafe<ImperiumDailyCityEntry> DailyCities = [];
    /// <summary>当前赛季断路保护记录（ImperiumBaseConfig.cityBreakDelay/disconnectTime）：每赛季每城每阵营一条，赛季切换清理。</summary>
    public ListSafe<ImperiumBreakEntry> Breaks = [];
}

/// <summary>
/// 一条皇图霸业每日占领奖励业务日锁存：某赛季某业务日（UTC+8 YYYYMMDD）某座有 dayOverlordRewards/dayVassalRewards 的城池，
/// 在当日首次皇图霸业公共推进时锁存的 OwnerCampId 与玩家守将 ActorId/Name（DefenderActorId=0 表示当日锁存时无玩家守将）。
/// </summary>
public sealed class ImperiumDailyCityEntry
{
    /// <summary>数据库子表主键，由公共实体发布自动分配。</summary>
    public int Id;
    /// <summary>赛季编号。</summary>
    public int SeasonId;
    /// <summary>业务日戳 YYYYMMDD（UTC+8）。</summary>
    public int DayStamp;
    /// <summary>城池节点编号 ImperiumMapConfig.nodeId。</summary>
    public int NodeId;
    /// <summary>当日锁存的归属阵营 1..16（0 表示无主）。</summary>
    public int OwnerCampId;
    /// <summary>当日锁存的玩家守将角色编号（0 表示无守将）。</summary>
    public long DefenderActorId;
    /// <summary>当日锁存的玩家守将名称（无守将时为空串）。</summary>
    public string DefenderName = "";
}

/// <summary>
/// 一条皇图霸业断路记录：某赛季某城池对某阵营断路（该阵营在城有归属或累计攻城值但路线与出生点不连通）。
/// Role=1 守方/归属方（立即失去城池归属与相关奖励、守将失效），Role=0 攻方（保留攻城值）；
/// StartAt 断路开始业务时间，DisconnectTime 断路截止业务时间（=StartAt+cityBreakDelay，客户端 disconnectTime 下发此值，
/// isDisconnected=DisconnectTime&gt;serverTimeS）；到期清空该阵营在城累计攻城值并按当前攻城值重新计算归属。
/// </summary>
public sealed class ImperiumBreakEntry
{
    /// <summary>关联子表主键，每次新图保存均重新分配。</summary>
    public int Id;
    /// <summary>所属皇图霸业赛季编号。</summary>
    public int SeasonId;
    /// <summary>城池节点编号（ImperiumMapConfig 键）。</summary>
    public int NodeId;
    /// <summary>断路阵营编号 1..16。</summary>
    public int CampId;
    /// <summary>断路角色：1=守方/归属方(RoleOwner)，0=攻方(RoleAttacker)。</summary>
    public int Role;
    /// <summary>断路开始业务时间（Unix 秒）。</summary>
    public int StartAt;
    /// <summary>断路截止业务时间（Unix 秒，=StartAt+ImperiumBaseConfig.cityBreakDelay）；客户端 disconnectTime 字段。</summary>
    public int DisconnectTime;
}

/// <summary>一条联盟投靠申请：申请方阵营向目标阵营（拟作为宗主国）发出的待处理申请。</summary>
public sealed class ImperiumAllianceApplyEntry
{
    /// <summary>关联子表主键，每次新图保存均重新分配。</summary>
    public int Id;
    /// <summary>所属皇图霸业赛季编号。</summary>
    public int SeasonId;
    /// <summary>申请方（将成为藩国）阵营编号 1..16。</summary>
    public int ApplicantCampId;
    /// <summary>目标（将成为宗主国）阵营编号 1..16。</summary>
    public int TargetCampId;
    /// <summary>申请业务时间（Unix 秒）。</summary>
    public int CreatedAt;
}

/// <summary>
/// 一条当前赛季已成立的联盟关系：宗主国 OverlordCampId 接受藩国 VassalCampId 的投靠申请，
/// AllianceCode=100*OverlordCampId+VassalCampId（与客户端 applyAllianceMemberContext 的联盟码公式一致）。
/// </summary>
public sealed class ImperiumAllianceEntry
{
    /// <summary>关联子表主键，每次新图保存均重新分配。</summary>
    public int Id;
    /// <summary>所属皇图霸业赛季编号。</summary>
    public int SeasonId;
    /// <summary>宗主国阵营编号 1..16（接收申请方）。</summary>
    public int OverlordCampId;
    /// <summary>藩国阵营编号 1..16（申请投靠方）。</summary>
    public int VassalCampId;
    /// <summary>共同联盟码 = 100*OverlordCampId+VassalCampId。</summary>
    public int AllianceCode;
    /// <summary>结盟成立业务时间（Unix 秒）。</summary>
    public int CreatedAt;
}

/// <summary>皇城每日 24 点结算进度：记录某赛季某皇城最近一次已结算的 UTC+8 日界（Unix 秒）。</summary>
public sealed class ImperiumKingSettleEntry
{
    /// <summary>关联子表主键，每次新图保存均重新分配。</summary>
    public int Id;
    /// <summary>所属皇图霸业赛季编号。</summary>
    public int SeasonId;
    /// <summary>皇城城池节点编号（ImperiumMapConfig nodeType=1）。</summary>
    public int NodeId;
    /// <summary>最近一次已结算的日界（UTC+8 当日 00:00 对应的 Unix 秒）。</summary>
    public int SettledDay;
}

/// <summary>一条皇图霸业全服日志事实，params 以单元分隔符 '\u001F' 拼接，下发时拆回 repeated string。</summary>
public sealed class ImperiumZoneLogRecord
{
    /// <summary>关联子表主键，每次新图保存均重新分配。</summary>
    public int Id;
    /// <summary>所属皇图霸业赛季编号。</summary>
    public int SeasonId;
    /// <summary>日志类型：1 占城、2 罢免守将、3 任命守将。</summary>
    public int LogType;
    /// <summary>日志业务时间（Unix 秒）。</summary>
    public int LogTime;
    /// <summary>同赛季内单调递增的追加序号（同秒多条时保证稳定顺序）。</summary>
    public int Seq;
    /// <summary>日志参数，按客户端 ImperialLogItem.getTemplate 顺序以 '\u001F' 分隔。</summary>
    public string Params = "";
}

/// <summary>一座当前赛季发生过归属变化的城池；未写入的城池归属仍取配置 initialCampId。</summary>
public sealed class ImperiumCityEntry
{
    /// <summary>关联子表主键，每次新图保存均重新分配。</summary>
    public int Id;
    /// <summary>所属皇图霸业赛季编号。</summary>
    public int SeasonId;
    /// <summary>城池节点编号（ImperiumMapConfig 键）。</summary>
    public int NodeId;
    /// <summary>当前真实归属阵营（1..16）。</summary>
    public int OwnerCampId;
    /// <summary>最近一次占领的业务时间（Unix 秒，随测试时间覆盖）。</summary>
    public int OccupyTime;
    /// <summary>归属加成（占领保护期）截止业务时间 Unix 秒（=OccupyTime+ImperiumBaseConfig.belongAdd.time；皇城/决战阶段占领/无守护加成为 0）。</summary>
    public int BelongAddTime;
    /// <summary>状态更新时间（Unix 秒）。</summary>
    public int UpdatedAt;
}

/// <summary>一名玩家在一座城池的累计攻城值（到达结算逐条累加派兵记录的 troops）。</summary>
public sealed class ImperiumCityAttackerEntry
{
    /// <summary>关联子表主键，每次新图保存均重新分配。</summary>
    public int Id;
    /// <summary>所属皇图霸业赛季编号。</summary>
    public int SeasonId;
    /// <summary>城池节点编号。</summary>
    public int NodeId;
    /// <summary>该玩家所属阵营（派兵记录 CampId，1..16）。</summary>
    public int CampId;
    /// <summary>玩家角色持久编号。</summary>
    public long ActorId;
    /// <summary>角色名（147/23 个人攻城值榜与 147/24 派兵记录下发时拼为「阵营名.角色名」）。</summary>
    public string Name = "";
    /// <summary>累计攻城值（正整数）。</summary>
    public int AttackValue;
    /// <summary>最近到达结算时间（Unix 秒）。</summary>
    public int UpdatedAt;
}

/// <summary>一条城池占领历史记录（147/22 imperiumOccupyHistoryProto 来源）。</summary>
public sealed class ImperiumConquestEntry
{
    /// <summary>关联子表主键，每次新图保存均重新分配。</summary>
    public int Id;
    /// <summary>所属皇图霸业赛季编号。</summary>
    public int SeasonId;
    /// <summary>城池节点编号。</summary>
    public int NodeId;
    /// <summary>占领方阵营编号。</summary>
    public int CampId;
    /// <summary>占领方阵营名（ImperiumCampHelper.CampName）。</summary>
    public string CampName = "";
    /// <summary>占领业务时间（Unix 秒）。</summary>
    public int OccupyTime;
}

/// <summary>已结算到达的派兵操作键；同一操作键只累加一次攻城值。</summary>
public sealed class ImperiumSettledDispatchEntry
{
    /// <summary>关联子表主键，每次新图保存均重新分配。</summary>
    public int Id;
    /// <summary>所属皇图霸业赛季编号。</summary>
    public int SeasonId;
    /// <summary>与 ImperiumPublicEntry.OperationKey 一致的操作键。</summary>
    public string OperationKey = "";
    /// <summary>目标城池节点编号。</summary>
    public int NodeId;
    /// <summary>派兵阵营。</summary>
    public int CampId;
    /// <summary>派兵角色持久编号。</summary>
    public long ActorId;
    /// <summary>本条到达记录贡献的攻城值（= 派兵记录 Troops）。</summary>
    public int AttackValue;
    /// <summary>结算时间（Unix 秒）。</summary>
    public int SettledAt;
}

/// <summary>一条皇图霸业城池守将任命记录；未任命的城池不写入记录（客户端显示配置初始守将）。</summary>
public sealed class ImperiumDefenderEntry
{
    /// <summary>关联子表主键，每次新图保存均重新分配。</summary>
    public int Id;
    /// <summary>任命所属皇图霸业赛季编号。</summary>
    public int SeasonId;
    /// <summary>被任命守将的城池节点编号（ImperiumMapConfig 键）。</summary>
    public int NodeId;
    /// <summary>守将角色持久编号（客户端 defenderAid 为 double）。</summary>
    public long ActorId;
    /// <summary>守将角色区服编号（S147/27 defenderSid）。</summary>
    public int ServerId;
    /// <summary>任命时的角色名（S147/27 occupantName）。</summary>
    public string Name = "";
    /// <summary>任命时的角色职业（S147/27 defenderJob）。</summary>
    public int Job;
    /// <summary>任命时的角色性别（S147/27 defenderSex）。</summary>
    public int Sex;
    /// <summary>任命时的角色当前生命（S147/27 defenderHp）。</summary>
    public double Hp;
    /// <summary>任命请求的业务时间（Unix 秒，随测试时间覆盖）。</summary>
    public int AppointedAt;
}

/// <summary>一条皇图霸业派兵公共记录，对应客户端 imperiumDispatchInfoProto 的来源事实。</summary>
public sealed class ImperiumPublicEntry
{
    /// <summary>关联子表主键，每次新图保存均重新分配。</summary>
    public int Id;
    /// <summary>与角色存档 ImperiumTroops.LastDispatchOperation 一致的稳定操作键。</summary>
    public string OperationKey = "";
    /// <summary>派兵角色的持久编号（客户端 aid 为 double，需在 2^53 内精确）。</summary>
    public long ActorId;
    /// <summary>派兵所属皇图霸业赛季编号。</summary>
    public int SeasonId;
    /// <summary>目标城池节点编号（ImperiumMapConfig 键）。</summary>
    public int NodeId;
    /// <summary>派兵角色所属阵营（服务端权威分配 1..16，与角色 ImperiumCamp 及 S147/1 campId 一致；历史未分配记录可为 0）。</summary>
    public int CampId;
    /// <summary>派兵时的角色名。</summary>
    public string Name = "";
    /// <summary>派兵行军到达后预计增加的攻城值（本地暂按消耗兵力 costTroops×次数记录，到达结算未实现）。</summary>
    public int Troops;
    /// <summary>本次派兵次数（客户端常量 1 或 5）。</summary>
    public int DispatchTimes;
    /// <summary>派兵时按攻方生命值与目标城守将生命值计算的士气加成百分比（单位 100=1%，10000=100%；旧记录 0 视为 100%）。</summary>
    public int MoralePct;
    /// <summary>派兵请求的业务时间（Unix 秒，随测试时间覆盖）。</summary>
    public int CreatedAt;
    /// <summary>派兵行军的到达时间（Unix 秒 = CreatedAt + ImperiumBaseConfig.troopsDelay）。</summary>
    public int EndTime;
}

/// <summary>
/// 皇图霸业终占奖励赛季结算标记：记录某赛季已在 EndUnix 后完成终占奖励快照计算（每赛季唯一一条）。
/// </summary>
public sealed class ImperiumFinalSettleEntry
{
    /// <summary>关联子表主键，每次新图保存均重新分配。</summary>
    public int Id;
    /// <summary>已结算的皇图霸业赛季编号。</summary>
    public int SeasonId;
    /// <summary>首次触发结算的业务时间（Unix 秒）。</summary>
    public int SettledAt;
    /// <summary>该赛季结算时有最终归属且配置了终占奖励的城池数量。</summary>
    public int WinnerCities;
    /// <summary>该赛季快照写入的角色奖励行数（FinalRewards 中同赛季行数）。</summary>
    public int RewardActors;
}

/// <summary>
/// 皇图霸业终占奖励快照：某赛季某参与角色按其所在联盟最终占领城池应得的终占奖励（宗主国/未结盟全额 finalOverlord，
/// 藩国成员 50% finalVassal，逐城合并累加）。Rewards 编码为 'type,id,count' 以 ';' 分隔。
/// </summary>
public sealed class ImperiumFinalRewardEntry
{
    /// <summary>关联子表主键，每次新图保存均重新分配。</summary>
    public int Id;
    /// <summary>所属皇图霸业赛季编号。</summary>
    public int SeasonId;
    /// <summary>参与过活动的角色持久编号。</summary>
    public long ActorId;
    /// <summary>角色在该赛季的阵营编号 1..16。</summary>
    public int CampId;
    /// <summary>角色在该赛季所属联盟码（未结盟为 0，已结盟 = 100*宗主+藩国）。</summary>
    public int AllianceCode;
    /// <summary>计入奖励的最终占领城池数量。</summary>
    public int CityCount;
    /// <summary>合并后的奖励列表文本：'type,id,count;type,id,count...'。</summary>
    public string Rewards = "";
}

/// <summary>
/// 皇城个人归属奖励快照（finalMaxTroops）：某赛季轩辕皇城最终归属阵营中赛季派兵最高的角色专属奖励
/// （客户端 ImperialFinalOccupyRewardItem 皇城条目「赛季派兵最高者专属」的 personalBelongReward）。
/// Rewards 编码为 'type,id,count' 以 ';' 分隔。
/// </summary>
public sealed class ImperiumFinalPersonalRewardEntry
{
    /// <summary>关联子表主键，每次新图保存均重新分配。</summary>
    public int Id;
    /// <summary>所属皇图霸业赛季编号。</summary>
    public int SeasonId;
    /// <summary>获奖角色持久编号（皇城最终归属阵营中该赛季累计派兵最高者）。</summary>
    public long ActorId;
    /// <summary>皇城最终归属阵营编号 1..16。</summary>
    public int CampId;
    /// <summary>奖励列表文本：'type,id,count;type,id,count...'（ImperiumBaseConfig.finalMaxTroops）。</summary>
    public string Rewards = "";
}

/// <summary>
/// 天下共主奖励快照（ImperiumBaseConfig.txgzRewards，finalKing=887）：某赛季同一联盟同时占领四大主城与轩辕皇城时，
/// 该联盟国王（宗主国阵营赛季累计派兵第一名）获得的专属坐骑与称号。Rewards 编码为 'type,id,count' 以 ';' 分隔。
/// </summary>
public sealed class ImperiumFinalUltimateRewardEntry
{
    /// <summary>关联子表主键，每次新图保存均重新分配。</summary>
    public int Id;
    /// <summary>所属皇图霸业赛季编号。</summary>
    public int SeasonId;
    /// <summary>获奖角色持久编号（联盟国王：宗主国阵营赛季累计派兵最高者，同值 ActorId 升序）。</summary>
    public long ActorId;
    /// <summary>联盟国王所属宗主国阵营编号 1..16。</summary>
    public int CampId;
    /// <summary>获奖时所属联盟码（未结盟为 0，已结盟 = 100*宗主+藩国）。</summary>
    public int AllianceCode;
    /// <summary>达成占领的目标城池数量（四大主城 + 轩辕皇城 = 5）。</summary>
    public int GoalCities;
    /// <summary>奖励列表文本：'type,id,count;type,id,count...'（ImperiumBaseConfig.txgzRewards）。</summary>
    public string Rewards = "";
}

/// <summary>
/// 赛季排名奖励快照（ImperiumTroopsRewardsConfig）：某赛季个人赛季派兵累计排名落在配置 rank 区间，
/// 且赛季累计派兵总数严格大于该档位 traget 时，按档位 id 的 rewards 发奖（客户端赛季排行面板 147/19）。
/// Rewards 编码为 'type,id,count' 以 ';' 分隔。
/// </summary>
public sealed class ImperiumFinalRankRewardEntry
{
    /// <summary>关联子表主键，每次新图保存均重新分配。</summary>
    public int Id;
    /// <summary>所属皇图霸业赛季编号。</summary>
    public int SeasonId;
    /// <summary>获奖角色持久编号。</summary>
    public long ActorId;
    /// <summary>角色在该赛季的阵营编号 1..16。</summary>
    public int CampId;
    /// <summary>个人赛季派兵榜名次（1..999，按赛季累计派兵降序、同值 ActorId 升序）。</summary>
    public int Rank;
    /// <summary>赛季累计派兵总数（147/19 seasonTroops；须严格大于档位 traget）。</summary>
    public int Troops;
    /// <summary>命中的 ImperiumTroopsRewardsConfig 档位编号（id）。</summary>
    public int TierId;
    /// <summary>奖励列表文本：'type,id,count;type,id,count...'（该档位 rewards）。</summary>
    public string Rewards = "";
}
