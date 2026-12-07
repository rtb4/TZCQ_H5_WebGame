namespace WebGame.Server;

/// <summary>由实体工具递归保存的国战公共快照，不包含序列化正文。</summary>
public sealed class CountryWarPublicInfo : PublicStateInfo
{
    /// <summary>赛季随机分配的持久种子。</summary>
    public long Seed;
    /// <summary>赛期编号到完整赛季事实。</summary>
    public ListSafe<CountryWarSeasonEntryInfo> Seasons = [];
    /// <summary>稳定日键到五城事件方案。</summary>
    public ListSafe<CountryWarPlanEntryInfo> Plans = [];
    /// <summary>等待投递的角色奖励与清理事实。</summary>
    public ListSafe<CountryWarDeliveryEntityInfo> Outbox = [];
    /// <summary>已发布的南蛮王窗口键。</summary>
    public ListSafe<CountryWarStringEntityInfo> BossRuns = [];
    /// <summary>角色编号到个人投影镜像。</summary>
    public ListSafe<CountryWarProjectionEntryInfo> Projections = [];
    /// <summary>角色编号到已保存事件镜像。</summary>
    public ListSafe<CountryWarEventEntryInfo> Events = [];
}

/// <summary>赛期键与对应事实的子实体。</summary>
public sealed class CountryWarSeasonEntryInfo
{
    /// <summary>数据库主键。</summary>
    public int Id;
    /// <summary>原列表顺序。</summary>
    public int Sequence;
    /// <summary>赛期编号。</summary>
    public int EntryKey;
    /// <summary>该赛期完整事实；缺失时拒绝恢复。</summary>
    public CountryWarSeasonEntityInfo? Value;
}

/// <summary>单赛期的分配、官职和结算边界。</summary>
public sealed class CountryWarSeasonEntityInfo
{
    /// <summary>数据库主键。</summary>
    public int Id;
    /// <summary>首次分配是否已冻结。</summary>
    public bool InitialAssigned;
    /// <summary>角色到阵营。</summary>
    public ListSafe<CountryWarLongIntEntityInfo> Assignments = [];
    /// <summary>角色到前三官职。</summary>
    public ListSafe<CountryWarLongIntEntityInfo> Positions = [];
    /// <summary>官职冻结时间。</summary>
    public long PositionAt;
    /// <summary>逐日结算，按Sequence恢复。</summary>
    public ListSafe<CountryWarSettlementEntityInfo> Days = [];
    /// <summary>季末结算；空表示尚未结季。</summary>
    public CountryWarSettlementEntityInfo? Final;
}

/// <summary>长整型键到整型值的明确映射。</summary>
public sealed class CountryWarLongIntEntityInfo
{
    /// <summary>数据库主键。</summary>
    public int Id;
    /// <summary>原列表顺序。</summary>
    public int Sequence;
    /// <summary>角色编号。</summary>
    public long EntryKey;
    /// <summary>阵营或官职。</summary>
    public int Value;
}

/// <summary>整型键到整型值的明确映射。</summary>
public sealed class CountryWarIntIntEntityInfo
{
    /// <summary>数据库主键。</summary>
    public int Id;
    /// <summary>原列表顺序。</summary>
    public int Sequence;
    /// <summary>城市编号。</summary>
    public int EntryKey;
    /// <summary>事件或阵营编号。</summary>
    public int Value;
}

/// <summary>阵营到累计积分的明确映射。</summary>
public sealed class CountryWarScoreEntityInfo
{
    /// <summary>数据库主键。</summary>
    public int Id;
    /// <summary>原列表顺序。</summary>
    public int Sequence;
    /// <summary>阵营编号。</summary>
    public int EntryKey;
    /// <summary>累计积分。</summary>
    public long Value;
}

/// <summary>日键与互异五城事件方案。</summary>
public sealed class CountryWarPlanEntryInfo
{
    /// <summary>数据库主键。</summary>
    public int Id;
    /// <summary>原列表顺序。</summary>
    public int Sequence;
    /// <summary>赛期、剧本与业务日组成的稳定键。</summary>
    public string EntryKey = "";
    /// <summary>完整事件方案。</summary>
    public CountryWarPlanEntityInfo? Value;
}

/// <summary>一个业务日的城市事件。</summary>
public sealed class CountryWarPlanEntityInfo
{
    /// <summary>数据库主键。</summary>
    public int Id;
    /// <summary>赛期编号。</summary>
    public int Season;
    /// <summary>剧本编号。</summary>
    public int Story;
    /// <summary>UTC+8业务日。</summary>
    public int Day;
    /// <summary>城市到互异事件编号。</summary>
    public ListSafe<CountryWarIntIntEntityInfo> Cities = [];
}

/// <summary>某结算边界的完整冻结结果。</summary>
public sealed class CountryWarSettlementEntityInfo
{
    /// <summary>数据库主键。</summary>
    public int Id;
    /// <summary>逐日结算顺序；季结对象使用零。</summary>
    public int Sequence;
    /// <summary>边界Unix秒。</summary>
    public long At;
    /// <summary>业务日。</summary>
    public int Day;
    /// <summary>冻结城市归属。</summary>
    public ListSafe<CountryWarIntIntEntityInfo> Cities = [];
    /// <summary>累计阵营积分。</summary>
    public ListSafe<CountryWarScoreEntityInfo> Scores = [];
    /// <summary>按Sequence排列的唯一阵营名次。</summary>
    public ListSafe<CountryWarIntEntityInfo> Camps = [];
    /// <summary>冻结参与资格。</summary>
    public ListSafe<CountryWarParticipantEntityInfo> Participants = [];
}

/// <summary>保序整型值子实体。</summary>
public sealed class CountryWarIntEntityInfo
{
    /// <summary>数据库主键。</summary>
    public int Id;
    /// <summary>原列表顺序。</summary>
    public int Sequence;
    /// <summary>阵营编号。</summary>
    public int Value;
}

/// <summary>保序字符串子实体。</summary>
public sealed class CountryWarStringEntityInfo
{
    /// <summary>数据库主键。</summary>
    public int Id;
    /// <summary>原列表顺序。</summary>
    public int Sequence;
    /// <summary>稳定窗口键或不切开代理对的短文本分段。</summary>
    public string Value = "";
}

/// <summary>冻结参与者的公开字段。</summary>
public sealed class CountryWarParticipantEntityInfo
{
    /// <summary>数据库主键。</summary>
    public int Id;
    /// <summary>原列表顺序。</summary>
    public int Sequence;
    /// <summary>角色标识。</summary>
    public long ActorId;
    /// <summary>账号门编号。</summary>
    public int AccountId;
    /// <summary>角色名称。</summary>
    public string Name = "";
    /// <summary>剧本编号。</summary>
    public int Story;
    /// <summary>阵营编号。</summary>
    public int Camp;
    /// <summary>职业攻击上限。</summary>
    public long Power;
    /// <summary>界面显示战令等级。</summary>
    public int DisplayedLevel;
    /// <summary>冻结官职。</summary>
    public int Position;
    /// <summary>当日是否真实参与。</summary>
    public bool Participated;
}

/// <summary>完整待投递事实。</summary>
public sealed class CountryWarDeliveryEntityInfo
{
    /// <summary>数据库主键。</summary>
    public int Id;
    /// <summary>投递顺序。</summary>
    public int Sequence;
    /// <summary>邮箱去重键。</summary>
    public string OperationKey = "";
    /// <summary>mail或cleanup。</summary>
    public string Kind = "";
    /// <summary>角色标识。</summary>
    public long ActorId;
    /// <summary>账号门编号。</summary>
    public int AccountId;
    /// <summary>来源赛期。</summary>
    public int Season;
    /// <summary>应发送Unix秒。</summary>
    public long SentAt;
    /// <summary>邮件标题。</summary>
    public string Title = "";
    /// <summary>邮件正文的有序分段，各段不超过200个UTF-16字符。</summary>
    public ListSafe<CountryWarStringEntityInfo> ContextParts = [];
    /// <summary>已冻结附件。</summary>
    public ListSafe<CountryWarRewardEntityInfo> Rewards = [];
}

/// <summary>避免与道具编号混淆的奖励子实体。</summary>
public sealed class CountryWarRewardEntityInfo
{
    /// <summary>数据库主键。</summary>
    public int Id;
    /// <summary>附件顺序。</summary>
    public int Sequence;
    /// <summary>奖励类型。</summary>
    public int Type;
    /// <summary>奖励物品或货币编号。</summary>
    public int RewardId;
    /// <summary>奖励数量。</summary>
    public long Count;
}

/// <summary>角色编号与保序投影镜像。</summary>
public sealed class CountryWarProjectionEntryInfo
{
    /// <summary>数据库主键。</summary>
    public int Id;
    /// <summary>原列表顺序。</summary>
    public int Sequence;
    /// <summary>角色编号。</summary>
    public long EntryKey;
    /// <summary>该角色全部历史投影。</summary>
    public ListSafe<CountryWarProjectionEntityInfo> Value = [];
}

/// <summary>独立于角色存档类型的公共投影子实体。</summary>
public sealed class CountryWarProjectionEntityInfo
{
    /// <summary>数据库主键。</summary>
    public int Id;
    /// <summary>原列表顺序。</summary>
    public int Sequence;
    /// <summary>事实Unix毫秒。</summary>
    public long At;
    /// <summary>赛期。</summary>
    public int Season;
    /// <summary>剧本。</summary>
    public int Story;
    /// <summary>阵营。</summary>
    public int Camp;
    /// <summary>职业攻击上限。</summary>
    public long Power;
    /// <summary>显示战令等级。</summary>
    public int DisplayedLevel;
    /// <summary>快照角色名。</summary>
    public string Name = "";
}

/// <summary>角色编号与保序事件镜像。</summary>
public sealed class CountryWarEventEntryInfo
{
    /// <summary>数据库主键。</summary>
    public int Id;
    /// <summary>原列表顺序。</summary>
    public int Sequence;
    /// <summary>角色编号。</summary>
    public long EntryKey;
    /// <summary>该角色全部已保存事件。</summary>
    public ListSafe<CountryWarEventEntityInfo> Value = [];
}

/// <summary>独立保存业务事件版本与列表顺序的公共事件子实体。</summary>
public sealed class CountryWarEventEntityInfo
{
    /// <summary>数据库主键。</summary>
    public int Id;
    /// <summary>原列表顺序。</summary>
    public int Sequence;
    /// <summary>本服唯一业务事件版本。</summary>
    public long EventSequence;
    /// <summary>事实Unix毫秒。</summary>
    public long At;
    /// <summary>赛期。</summary>
    public int Season;
    /// <summary>剧本。</summary>
    public int Story;
    /// <summary>事件种类。</summary>
    public string Kind = "";
    /// <summary>阵营。</summary>
    public int Camp;
    /// <summary>城市。</summary>
    public int City;
    /// <summary>目标角色。</summary>
    public long ActorId;
    /// <summary>任命官职。</summary>
    public int Position;
    /// <summary>公告正文的有序分段，各段不超过200个UTF-16字符。</summary>
    public ListSafe<CountryWarStringEntityInfo> TextParts = [];
}
