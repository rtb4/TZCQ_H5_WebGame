namespace WebGame.Server;

/// <summary>
/// 单服行会公共实体：保存行会基本信息、成员、入会申请与行会技能等级。
/// 角色存档只保留 GuildId/GuildName；行会关系以本实体为准并在 37/1 查询时与角色存档同步。
/// 每次修改重建全新关联图，由 PublicStateStore 发布指针严格确认。
/// </summary>
public sealed class GuildPublicInfo : PublicStateInfo
{
    /// <summary>行会基本信息（每行会一条）。</summary>
    public ListSafe<GuildRecordInfo> Guilds = [];
    /// <summary>行会成员（每行会每角色一条，Office=6 为帮主）。</summary>
    public ListSafe<GuildMemberRecordInfo> Members = [];
    /// <summary>入会申请（每行会每角色最多一条，审批后移除）。</summary>
    public ListSafe<GuildApplyRecordInfo> Applies = [];
    /// <summary>行会技能等级（每行会 index=1..3 各一条）。</summary>
    public ListSafe<GuildSkillRecordInfo> Skills = [];
    /// <summary>行会仓库物品（每行会每 handle 一条，r184 公共存储）。</summary>
    public ListSafe<GuildWarehouseItemRecordInfo> WarehouseItems = [];
    /// <summary>行会仓库物品附加属性（每行会每 handle 每属性一条，r184；避免 VARCHAR(255) 截断属性集合）。</summary>
    public ListSafe<GuildWarehouseAttrRecordInfo> WarehouseAttrs = [];
    /// <summary>行会仓库操作记录（每行会保留最近 GuildWarehouseHelper.HistoryLimit 条，r184）。</summary>
    public ListSafe<GuildWarehouseRecordInfo> WarehouseRecords = [];
}

/// <summary>行会基本信息行：S37/1 字段与建筑等级、资金、旗帜、申请等级门槛。</summary>
public sealed class GuildRecordInfo
{
    /// <summary>数据库主键，由实体保存器生成。</summary>
    public int Id;
    /// <summary>主实体内的稳定行顺序。</summary>
    public int Sequence;
    /// <summary>行会编号（等于创建者角色数据库主键，沿用既有本地规则）。</summary>
    public long GuildId;
    /// <summary>行会名称。</summary>
    public string Name = "";
    /// <summary>管理大厅等级（=行会等级 guildLv，1..6）。</summary>
    public int HallLevel = 1;
    /// <summary>练功房等级（1..5，决定行会技能上限 commonSkillLevels）。</summary>
    public int StudyLevel = 1;
    /// <summary>行会商店等级（1..5）。</summary>
    public int ShopLevel = 1;
    /// <summary>议事厅等级（1..5）。</summary>
    public int CommentLevel = 1;
    /// <summary>行会资金（GuildConfig.money；升级建筑消耗）。</summary>
    public int Money;
    /// <summary>行会公告（空字符串）。</summary>
    public string Notice = "";
    /// <summary>是否自动同意入会申请（S37/1 doAddGuildLimit.isAuto）。</summary>
    public int IsAuto = 1;
    /// <summary>入会申请等级门槛（S37/1 doAddGuildLimit.attrLimit，默认 applyLvArr[0]=60）。</summary>
    public int AttrLimit = 60;
    /// <summary>行会篝火等级（S37/1 与 S37/30 postUpdateFire int[2].fireLvl；无等级推导证据时保持 0，r180）。</summary>
    public int FireLvl;
    /// <summary>行会总篝火值（S37/1 与 S37/30 postUpdateFire int[2].fireVal；每消耗 1 个 GuildConfig.bonfireItem 增加 GuildConfig.bonfireValue，r180）。</summary>
    public int FireVal;
    /// <summary>改名次数（S37/1 changeNameNum）。</summary>
    public int ChangeNameNum;
    /// <summary>旗帜状态（S37/1 flagState）。</summary>
    public int FlagState;
    /// <summary>旗帜图案索引（创建参数 flagIndex）。</summary>
    public int FlagIndex;
    /// <summary>旗帜颜色索引（创建参数 colorIndex）。</summary>
    public int ColorIndex;
    /// <summary>行会徽章索引（创建参数 logoIndex）。</summary>
    public int LogoIndex;
    /// <summary>帮主角色标识。</summary>
    public long PresidentActorId;
    /// <summary>创建时间（Unix 秒）。</summary>
    public int CreateTime;
}

/// <summary>行会成员行：S37/2 GuildMemberInfo 字段与申请关联账号。</summary>
public sealed class GuildMemberRecordInfo
{
    /// <summary>数据库主键，由实体保存器生成。</summary>
    public int Id;
    /// <summary>主实体内的稳定行顺序。</summary>
    public int Sequence;
    /// <summary>所属行会编号。</summary>
    public long GuildId;
    /// <summary>成员角色标识。</summary>
    public long ActorId;
    /// <summary>成员账号主键，用于审批通过后通知在线申请人刷新。</summary>
    public int AccountId;
    /// <summary>成员姓名。</summary>
    public string Name = "";
    /// <summary>角色战力（RoleAttrHelper.GetPower 职业攻击上限，与客户端 iSubRoles.getAtk 同源；在线时随 C37/2/C37/7/C37/10 与上线/断线刷新）。</summary>
    public double Power;
    /// <summary>职位：0 成员、1 精英、2 堂主、3 护法、4 长老、5 副帮主、6 帮主。</summary>
    public int Office;
    /// <summary>职业 1 战士/2 法师/3 道士。</summary>
    public int Job;
    /// <summary>性别 0 男/1 女。</summary>
    public int Sex;
    /// <summary>VIP 等级（本地未实现 VIP 系统真实等级判定，保持 0）。</summary>
    public int VipLevel;
    /// <summary>月卡标记（本地未实现月卡系统真实状态，保持 0）。</summary>
    public int MonthCard;
    /// <summary>累计贡献（S37/25 myCon 来源；学习行会技能门槛）。</summary>
    public int Contribution;
    /// <summary>当前可用贡献。</summary>
    public int CurContribution;
    /// <summary>七日内贡献。</summary>
    public int SevenContribution;
    /// <summary>最后离线 Unix 秒时间戳；0 表示在线（客户端 GuildMemberInfo.isOnline 判定 0===downTime，弹劾按 turnMs(downTime) 计算离线时长）。</summary>
    public int DownTime;
    /// <summary>角色等级。</summary>
    public int Lv;
    /// <summary>转生等级。</summary>
    public int ZsLevel;
    /// <summary>所在地图/副本编号。</summary>
    public int LocationFbId;
    /// <summary>转职分支。</summary>
    public int JobInherit;
    /// <summary>飞升等级（当前保持 0）。</summary>
    public int AscensionLv;
    /// <summary>加入时间（Unix 秒）。</summary>
    public int JoinedAt;
}

/// <summary>入会申请行：S37/7 GuildApplyInfo 字段。</summary>
public sealed class GuildApplyRecordInfo
{
    /// <summary>数据库主键，由实体保存器生成。</summary>
    public int Id;
    /// <summary>主实体内的稳定行顺序。</summary>
    public int Sequence;
    /// <summary>申请加入的行会编号。</summary>
    public long GuildId;
    /// <summary>申请人角色标识。</summary>
    public long ActorId;
    /// <summary>申请人账号主键，用于审批后定位在线会话。</summary>
    public int AccountId;
    /// <summary>申请人战力（申请时 RoleAttrHelper.GetPower 职业攻击上限；在线申请者随 C37/7/C37/2 刷新为最新值）。</summary>
    public double Attack;
    /// <summary>申请人 VIP 等级。</summary>
    public int VipLevel;
    /// <summary>申请人职业。</summary>
    public int Job;
    /// <summary>申请人性別。</summary>
    public int Sex;
    /// <summary>申请人姓名。</summary>
    public string Name = "";
    /// <summary>申请时间（Unix 秒）。</summary>
    public int ApplyTime;
    /// <summary>申请人角色等级（审批通过时写入成员记录）。</summary>
    public int Lv;
    /// <summary>申请人转生等级。</summary>
    public int ZsLevel;
    /// <summary>申请人所在地图编号。</summary>
    public int LocationFbId;
    /// <summary>申请人转职分支。</summary>
    public int JobInherit;
    /// <summary>申请人飞升等级。</summary>
    public int AscensionLv;
}

/// <summary>行会技能等级行（GuildCommonSkillConfig id=1..3 三个技能）。</summary>
public sealed class GuildSkillRecordInfo
{
    /// <summary>数据库主键，由实体保存器生成。</summary>
    public int Id;
    /// <summary>主实体内的稳定行顺序。</summary>
    public int Sequence;
    /// <summary>所属行会编号。</summary>
    public long GuildId;
    /// <summary>技能索引 1..3（固本/刃意/铁壁）。</summary>
    public int Index;
    /// <summary>当前等级（0 表示未学习，最高 300）。</summary>
    public int Level;
}

/// <summary>行会仓库物品行（GuildPublicInfo_WarehouseItems；r184，S64/1 与 S64/3/4/5 数据源）。</summary>
public sealed class GuildWarehouseItemRecordInfo
{
    /// <summary>数据库主键，由实体保存器生成。</summary>
    public int Id;
    /// <summary>主实体内的稳定行顺序。</summary>
    public int Sequence;
    /// <summary>所属行会编号（行会仓库按行会公共共享）。</summary>
    public long GuildId;
    /// <summary>物品实例编号（客户端 ItemData.uid/handle，double 精确整数；S64/1 与 S64/3/4/5 的 handle）。</summary>
    public long Handle;
    /// <summary>物品配置编号（GuildDepotItemConfig 648 项装备之一）。</summary>
    public int ItemId;
    /// <summary>仓内数量（装备 overlay=1，通常为 1）。</summary>
    public int Count;
    /// <summary>绑定状态（存入时要求非绑定；取出保留原值）。</summary>
    public bool Bind;
    /// <summary>国战专属物品来源赛季。</summary>
    public int CountryWarSeason;
    /// <summary>创灭神装白星数量。</summary>
    public int WhiteStar;
    /// <summary>创灭神装金星数量。</summary>
    public int GoldStar;
    /// <summary>霸主神装融合配置编号（0 未融合）。</summary>
    public int SupId;
    /// <summary>新装备投保状态。</summary>
    public bool Insured;
    /// <summary>装备投保自动续保开关。</summary>
    public bool AutoInsure;
    /// <summary>装备首次免费投保资格已使用标记。</summary>
    public bool InsureFlag;
    /// <summary>存入者角色标识。</summary>
    public long DepositedByActorId;
    /// <summary>存入时间（Unix 秒）。</summary>
    public int DepositedAt;
}

/// <summary>行会仓库物品附加属性行（GuildPublicInfo_WarehouseAttrs；r184，每条 ItemInfo.Attributes 一项）。</summary>
public sealed class GuildWarehouseAttrRecordInfo
{
    /// <summary>数据库主键，由实体保存器生成。</summary>
    public int Id;
    /// <summary>主实体内的稳定行顺序。</summary>
    public int Sequence;
    /// <summary>所属行会编号。</summary>
    public long GuildId;
    /// <summary>物品实例编号（对应 GuildWarehouseItemRecordInfo.Handle）。</summary>
    public long Handle;
    /// <summary>属性类型。</summary>
    public int AttrKey;
    /// <summary>属性数值。</summary>
    public double AttrValue;
}

/// <summary>行会仓库操作记录行（GuildPublicInfo_WarehouseRecords；r184，S64/2 postRecords）。</summary>
public sealed class GuildWarehouseRecordInfo
{
    /// <summary>数据库主键，由实体保存器生成。</summary>
    public int Id;
    /// <summary>主实体内的稳定行顺序。</summary>
    public int Sequence;
    /// <summary>所属行会编号。</summary>
    public long GuildId;
    /// <summary>操作类型：0 取出（guild59）、1 存放（guild58）、2 删除（guild69）。</summary>
    public int OptType;
    /// <summary>物品配置编号。</summary>
    public int ItemId;
    /// <summary>操作时间（Unix 秒，客户端 GuildWarehouseRecordData.time 为 double）。</summary>
    public double Time;
    /// <summary>操作者角色名（客户端显示在记录行中）。</summary>
    public string Name = "";
    /// <summary>数量（存放/取出/删除数量；客户端 optType=2 时显示 count）。</summary>
    public int Count;
}
