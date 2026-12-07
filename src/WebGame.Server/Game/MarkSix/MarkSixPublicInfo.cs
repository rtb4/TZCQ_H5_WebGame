namespace WebGame.Server;

/// <summary>灵符宝彩独立公共根实体，全部明细由SaveEntity自动保存为关联子表。</summary>
public sealed class MarkSixPublicInfo : PublicStateInfo
{
    /// <summary>当前接受投注或等待开奖的公共期次。</summary>
    public int CurrentDraw;
    /// <summary>当前及历史期次的冻结事实。</summary>
    public ListSafe<MarkSixPeriodEntityInfo> Periods = [];
    /// <summary>各角色已确认的累计奖池贡献。</summary>
    public ListSafe<MarkSixContributionEntityInfo> Contributions = [];
    /// <summary>等待权威角色行确认或撤销的公共预留。</summary>
    public ListSafe<MarkSixPendingEntityInfo> Pending = [];
}

/// <summary>公共单期的时间边界、奖池及冻结开奖明细。</summary>
public sealed class MarkSixPeriodEntityInfo
{
    /// <summary>关联子表主键，由SaveEntity分配。</summary>
    public int Id;
    /// <summary>业务期次编号，与数据库主键分别保存。</summary>
    public int Draw;
    /// <summary>投注开放Unix秒。</summary>
    public long StartAt;
    /// <summary>开奖Unix秒，前十分钟截止投注。</summary>
    public long DrawAt;
    /// <summary>初始投放、结转和已确认角色贡献之和。</summary>
    public long Pool;
    /// <summary>满足配置固定奖和头奖保底所需的明确系统补池。</summary>
    public long SystemTopUp;
    /// <summary>本期开奖号码和全部奖金是否已冻结。</summary>
    public bool Settled;
    /// <summary>按数字位置保存的四位开奖号码；未开奖时为空。</summary>
    public ListSafe<MarkSixDigitEntityInfo> Numbers = [];
    /// <summary>封顶及整数分配余数形成的下期结转。</summary>
    public long Carry;
    /// <summary>按业务角色标识保存的已确认投注镜像。</summary>
    public ListSafe<MarkSixActorEntityInfo> Actors = [];
    /// <summary>按角色分组的每注冻结奖项。</summary>
    public ListSafe<MarkSixActorPrizesEntityInfo> Prizes = [];
}

/// <summary>角色累计贡献的关联实体。</summary>
public sealed class MarkSixContributionEntityInfo
{
    /// <summary>关联子表主键。</summary>
    public int Id;
    /// <summary>准确角色标识。</summary>
    public long ActorId;
    /// <summary>已确认角色行所记录的累计灵符贡献。</summary>
    public long Value;
}

/// <summary>角色行提交前已经保存的投注或贡献预留。</summary>
public sealed class MarkSixPendingEntityInfo
{
    /// <summary>关联子表主键。</summary>
    public int Id;
    /// <summary>待确认列表中的一基顺序。</summary>
    public long Sequence;
    /// <summary>准确角色标识。</summary>
    public long ActorId;
    /// <summary>与角色行LastPublicOperation相同的预留键。</summary>
    public string OperationKey = "";
    /// <summary>预留所属当前期次。</summary>
    public int Draw;
    /// <summary>候选角色的累计贡献，不能按差值反复叠加。</summary>
    public long ContributionTotal;
    /// <summary>是否包含新的完整投注镜像，用于区别无投注变化和关联数据缺失。</summary>
    public bool HasActor;
    /// <summary>本次有投注变化时的完整角色镜像；纯贡献预留为空。</summary>
    public MarkSixActorEntityInfo? Actor;
}

/// <summary>投注角色身份与按提交顺序保存的全部注单。</summary>
public sealed class MarkSixActorEntityInfo
{
    /// <summary>关联子表主键。</summary>
    public int Id;
    /// <summary>角色业务标识，与数据库主键分别保存。</summary>
    public long ActorId;
    /// <summary>投注时角色名。</summary>
    public string Name = "";
    /// <summary>投注时显示等级。</summary>
    public int Level;
    /// <summary>投注时基础职业。</summary>
    public int Job;
    /// <summary>投注时合计转生。</summary>
    public int Rebirth;
    /// <summary>投注时飞升等级。</summary>
    public int Ascension;
    /// <summary>按Sequence恢复的本期全部已确认注单。</summary>
    public ListSafe<MarkSixBetEntityInfo> Bets = [];
}

/// <summary>单注原始投注实体，数字由独立关联列表保存。</summary>
public sealed class MarkSixBetEntityInfo
{
    /// <summary>关联子表主键。</summary>
    public int Id;
    /// <summary>本角色本期注单的一基顺序，与冻结奖项逐项对应。</summary>
    public long Sequence;
    /// <summary>投注提交Unix秒。</summary>
    public int At;
    /// <summary>恰好四位数字，-1为已扣道具的癞子位。</summary>
    public ListSafe<MarkSixDigitEntityInfo> Numbers = [];
}

/// <summary>开奖号码或投注号码的一位，显式保存位置顺序。</summary>
public sealed class MarkSixDigitEntityInfo
{
    /// <summary>关联子表主键。</summary>
    public int Id;
    /// <summary>号码位置的一基顺序。</summary>
    public long Sequence;
    /// <summary>该位真实数字，投注允许-1，开奖号码只允许0至9。</summary>
    public int Value;
}

/// <summary>单个投注角色按注单顺序冻结的全部奖金。</summary>
public sealed class MarkSixActorPrizesEntityInfo
{
    /// <summary>关联子表主键。</summary>
    public int Id;
    /// <summary>对应投注角色的业务标识。</summary>
    public long ActorId;
    /// <summary>与该角色注单按Sequence一一对应的冻结奖项。</summary>
    public ListSafe<MarkSixPrizeEntityInfo> Prizes = [];
}

/// <summary>单注冻结奖项，奖池灵符与固定实物分别计量。</summary>
public sealed class MarkSixPrizeEntityInfo
{
    /// <summary>关联子表主键。</summary>
    public int Id;
    /// <summary>对应注单的一基顺序。</summary>
    public long Sequence;
    /// <summary>对应位置命中的数字个数。</summary>
    public int Hit;
    /// <summary>本注冻结的灵符奖金。</summary>
    public long Lingfu;
    /// <summary>固定非奖池奖励的关联明细。</summary>
    public ListSafe<MarkSixRewardEntityInfo> Rewards = [];
}

/// <summary>冻结奖项的单条实物或货币奖励，业务编号独立于数据库主键。</summary>
public sealed class MarkSixRewardEntityInfo
{
    /// <summary>关联子表主键。</summary>
    public int Id;
    /// <summary>奖励列表中的一基顺序。</summary>
    public long Sequence;
    /// <summary>客户端奖励种类，0为货币、1为物品。</summary>
    public int Type;
    /// <summary>奖励业务编号，不使用数据库Id字段承载。</summary>
    public int RewardId;
    /// <summary>冻结奖励数量。</summary>
    public long Count;
}
