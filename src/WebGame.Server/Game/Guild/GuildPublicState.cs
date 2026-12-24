namespace WebGame.Server;

/// <summary>
/// 行会公共状态服务：在 PublicStateStore 上维护行会、成员、申请与技能等级，
/// 所有修改在 Gate 内重建候选并严格发布；读取返回独立投影，不暴露可变集合。
/// </summary>
internal sealed class GuildPublicState
{
    private readonly PublicStateStore<GuildPublicInfo> storage;
    private State state;
    /// <summary>跨账号行会提交门；调用方先持账号门再持本门，内部不获取其他账号门。</summary>
    public SemaphoreSlim Gate { get; } = new(1, 1);

    /// <summary>合法离线 Unix 秒时间戳下限（2001-09-09）；低于此值的历史旧值（0/3600）视为未知离线时刻并在归一化时写为当前时刻。</summary>
    public const int OfflineTimestampMin = 1_000_000_000;

    /// <summary>计算成员离线秒数：离线时间戳合法时返回 nowUnix-downTime，在线 0 或旧值返回 0（客户端 GuildMemberInfo.isOnline 判定 0===downTime）。</summary>
    /// <param name="nowUnix">当前 Unix 秒。</param>
    /// <param name="downTime">成员 DownTime 字段（最后离线 Unix 秒或 0）。</param>
    /// <returns>离线秒数。</returns>
    public static int OfflineSeconds(int nowUnix, int downTime) =>
        downTime >= OfflineTimestampMin && nowUnix >= downTime ? nowUnix - downTime : 0;

    /// <summary>从本服公共数据库实体恢复行会事实，缺省时建立空实体。</summary>
    /// <param name="serverId">当前服务器编号。</param>
    public GuildPublicState(int serverId)
    {
        storage = new PublicStateStore<GuildPublicInfo>(serverId);
        state = FromEntity(storage.Load(() => new GuildPublicInfo()));
    }

    /// <summary>读取角色当前行会关系（GuildId=0 表示未加入），用于 37/1 与角色存档同步。</summary>
    /// <param name="actorId">角色标识。</param>
    /// <returns>行会编号与名称。</returns>
    public (int GuildId, string Name) RelationOf(long actorId)
    {
        storage.EnsureAvailable();
        State snapshot = Volatile.Read(ref state);
        GuildMember? member = snapshot.Members.FirstOrDefault(value => value.ActorId == actorId);
        if (member is null)
            return (0, "");
        GuildRecord? guild = snapshot.Guilds.FirstOrDefault(value => value.GuildId == member.GuildId);
        return guild is null ? (0, "") : (checked((int)guild.GuildId), guild.Name);
    }

    /// <summary>读取角色所属行会完整投影，供 S37/1、S37/2、S37/15、S37/25 编码。</summary>
    /// <param name="actorId">角色标识。</param>
    /// <returns>不在行会返回空引用。</returns>
    public GuildActorSnapshot? SnapshotOfActor(long actorId)
    {
        storage.EnsureAvailable();
        State snapshot = Volatile.Read(ref state);
        GuildMember? member = snapshot.Members.FirstOrDefault(value => value.ActorId == actorId);
        if (member is null)
            return null;
        GuildRecord? guild = snapshot.Guilds.FirstOrDefault(value => value.GuildId == member.GuildId);
        if (guild is null)
            return null;
        return new GuildActorSnapshot
        {
            Guild = guild.Clone(),
            Self = member.Clone(),
            Members = snapshot.Members.Where(value => value.GuildId == guild.GuildId)
                .OrderByDescending(value => value.Office).ThenBy(value => value.JoinedAt).ThenBy(value => value.ActorId)
                .Select(value => value.Clone()).ToArray(),
            Skills = snapshot.Skills.Where(value => value.GuildId == guild.GuildId)
                .OrderBy(value => value.Index).Select(value => value.Clone()).ToArray(),
            Applies = snapshot.Applies.Where(value => value.GuildId == guild.GuildId)
                .OrderBy(value => value.ApplyTime).ThenBy(value => value.ActorId)
                .Select(value => value.Clone()).ToArray()
        };
    }

    /// <summary>列出全部行会摘要，供 C37/3 行会列表与搜索。</summary>
    /// <returns>按行会编号排序的独立投影。</returns>
    public GuildListSnapshot[] GuildList()
    {
        storage.EnsureAvailable();
        State snapshot = Volatile.Read(ref state);
        return snapshot.Guilds.OrderBy(value => value.GuildId).Select(guild =>
        {
            GuildMember? president = snapshot.Members.FirstOrDefault(value =>
                value.GuildId == guild.GuildId && value.ActorId == guild.PresidentActorId);
            int count = snapshot.Members.Count(value => value.GuildId == guild.GuildId);
            return new GuildListSnapshot
            {
                Guild = guild.Clone(), President = president?.Clone(), MemberCount = count
            };
        }).ToArray();
    }

    /// <summary>在 Gate 内创建行会并写入帮主成员与三条 0 级技能。</summary>
    /// <param name="creator">创建者角色快照。</param>
    /// <param name="hallLevel">创建档位对应初始管理大厅等级（1 或 2）。</param>
    /// <param name="money">初始行会资金（GuildCreateConfig.award）。</param>
    /// <param name="name">行会名称。</param>
    /// <param name="flagIndex">旗帜图案索引。</param>
    /// <param name="colorIndex">旗帜颜色索引。</param>
    /// <param name="logoIndex">徽章索引。</param>
    /// <param name="attrLimit">入会申请等级门槛。</param>
    /// <param name="nowUnix">当前 Unix 秒。</param>
    /// <returns>新建行会记录。</returns>
    public GuildRecord CreateGuild(RoleInfo creator, int hallLevel, int money, string name,
        int flagIndex, int colorIndex, int logoIndex, int attrLimit, int nowUnix)
    {
        storage.EnsureAvailable();
        if (creator.Game.GuildId != 0 || state.Members.Any(value => value.ActorId == creator.ActorId))
            throw new GameplayException("您已经加入行会。");
        if (state.Guilds.Any(value => string.Equals(value.Name, name, StringComparison.Ordinal)))
            throw new GameplayException("该行会名称已存在。");
        int guildId = creator.Id > 0 ? creator.Id : checked((int)Math.Max(1, creator.ActorId % int.MaxValue));
        if (state.Guilds.Any(value => value.GuildId == guildId))
            throw new GameplayException("行会编号冲突，请稍后重试。");
        State candidate = Copy();
        GuildRecord guild = new()
        {
            GuildId = guildId, Name = name, HallLevel = hallLevel, StudyLevel = 1, ShopLevel = 1, CommentLevel = 1,
            Money = money, Notice = "", IsAuto = 1, AttrLimit = attrLimit, FireLvl = 0, FireVal = 0,
            ChangeNameNum = 0, FlagState = 0,
            FlagIndex = flagIndex, ColorIndex = colorIndex, LogoIndex = logoIndex,
            PresidentActorId = creator.ActorId, CreateTime = nowUnix
        };
        candidate.Guilds.Add(guild);
        candidate.Members.Add(new GuildMember
        {
            GuildId = guildId, ActorId = creator.ActorId, AccountId = creator.AccountId, Name = creator.Name,
            Power = RoleAttrHelper.GetPower(creator), Office = 6, Job = creator.Job, Sex = creator.Sex, VipLevel = 0, MonthCard = 0,
            Contribution = 0, CurContribution = 0, SevenContribution = 0, DownTime = 0,
            Lv = creator.Level + creator.Game.ExtraLevel, ZsLevel = creator.Game.RebirthLevel + creator.Game.ExtraRebirthLevel,
            LocationFbId = creator.MapId, JobInherit = creator.Game.SubJob, AscensionLv = 0, JoinedAt = nowUnix
        });
        for (int index = 1; index <= 3; index++)
            candidate.Skills.Add(new GuildSkill { GuildId = guildId, Index = index, Level = 0 });
        Save(candidate);
        return guild.Clone();
    }

    /// <summary>
    /// 在 Gate 内处理入会申请：校验未入会/行会存在/等级门槛；isAuto=1 且行会未满员时自动同意直接加入成员
    /// （无需 C37/8 审批，返回 AutoAccepted=true 供调用方同步角色行会与推送 S37/12(2)），否则登记申请等待审批。
    /// </summary>
    /// <param name="guildId">目标行会编号。</param>
    /// <param name="applicant">申请人角色快照。</param>
    /// <param name="maxMember">当前行会等级允许的成员上限（GuildConfig.maxMember[guildLv-1]）。</param>
    /// <param name="nowUnix">当前 Unix 秒。</param>
    /// <returns>申请/自动同意结果与目标行会帮主账号、成员账号（用于通知刷新）。</returns>
    public GuildJoinResult ApplyJoin(long guildId, RoleInfo applicant, int maxMember, int nowUnix)
    {
        storage.EnsureAvailable();
        if (applicant.Game.GuildId != 0 || state.Members.Any(value => value.ActorId == applicant.ActorId))
            throw new GameplayException("您已经加入行会。");
        GuildRecord guild = state.Guilds.FirstOrDefault(value => value.GuildId == guildId) ??
            throw new GameplayException("该行会不存在。");
        int level = applicant.Level + applicant.Game.ExtraLevel;
        if (level < guild.AttrLimit)
            throw new GameplayException("等级过低，无法申请该行会。");
        double power = RoleAttrHelper.GetPower(applicant);
        GuildMember? president = state.Members.FirstOrDefault(value =>
            value.GuildId == guildId && value.ActorId == guild.PresidentActorId);
        int[] memberAccounts = state.Members.Where(value => value.GuildId == guildId)
            .Select(value => value.AccountId).Where(value => value > 0).Distinct().ToArray();
        int memberCount = state.Members.Count(value => value.GuildId == guildId);
        // S37/1 doAddGuildLimit.isAuto=1：达到等级门槛的新申请自动同意直接入会；行会已满员时退回普通申请等待审批。
        if (guild.IsAuto == 1 && memberCount < maxMember)
        {
            GuildMember member = new()
            {
                GuildId = guildId, ActorId = applicant.ActorId, AccountId = applicant.AccountId, Name = applicant.Name,
                Power = power, Office = 0, Job = applicant.Job, Sex = applicant.Sex, VipLevel = 0, MonthCard = 0,
                Contribution = 0, CurContribution = 0, SevenContribution = 0, DownTime = 0,
                Lv = level, ZsLevel = applicant.Game.RebirthLevel + applicant.Game.ExtraRebirthLevel,
                LocationFbId = applicant.MapId, JobInherit = applicant.Game.SubJob, AscensionLv = 0, JoinedAt = nowUnix
            };
            State autoCandidate = Copy();
            autoCandidate.Applies.RemoveAll(value => value.GuildId == guildId && value.ActorId == applicant.ActorId);
            autoCandidate.Members.Add(member);
            Save(autoCandidate);
            return new GuildJoinResult
            {
                GuildId = guildId, Applied = false, AutoAccepted = true, AttrLimit = guild.AttrLimit, IsAuto = guild.IsAuto,
                ApplicantActorId = applicant.ActorId, ApplicantAccountId = applicant.AccountId, ApplicantName = applicant.Name,
                PresidentAccountId = president?.AccountId ?? 0,
                NotifyAccountIds = memberAccounts.Append(applicant.AccountId).Where(value => value > 0).Distinct().ToArray()
            };
        }
        if (state.Applies.Any(value => value.GuildId == guildId && value.ActorId == applicant.ActorId))
            throw new GameplayException("您已经申请加入该行会。");
        if (state.Applies.Count(value => value.GuildId == guildId) >= 20)
            throw new GameplayException("该行会申请列表已满。");
        GuildApply apply = new()
        {
            GuildId = guildId, ActorId = applicant.ActorId, AccountId = applicant.AccountId, Name = applicant.Name,
            Attack = power, VipLevel = 0, Job = applicant.Job, Sex = applicant.Sex, ApplyTime = nowUnix,
            Lv = level,
            ZsLevel = applicant.Game.RebirthLevel + applicant.Game.ExtraRebirthLevel,
            LocationFbId = applicant.MapId, JobInherit = applicant.Game.SubJob, AscensionLv = 0
        };
        State candidate = Copy();
        candidate.Applies.Add(apply);
        Save(candidate);
        return new GuildJoinResult
        {
            GuildId = guildId, Applied = true, AutoAccepted = false, AttrLimit = guild.AttrLimit, IsAuto = guild.IsAuto,
            ApplicantActorId = applicant.ActorId, ApplicantAccountId = applicant.AccountId, ApplicantName = applicant.Name,
            PresidentAccountId = president?.AccountId ?? 0,
            NotifyAccountIds = memberAccounts
        };
    }

    /// <summary>
    /// 在 Gate 内修改入会申请设置（C37/28）：仅副帮主/帮主（Office>=5）可操作；isAuto 必须 0/1，
    /// attrLimit 必须是 GuildConfig.applyLvArr 中的合法等级门槛；同值幂等不写库，返回同会成员账号用于推送 S37/28。
    /// </summary>
    /// <param name="guildId">行会编号。</param>
    /// <param name="operatorActorId">操作者角色标识。</param>
    /// <param name="isAuto">是否自动同意（0/1）。</param>
    /// <param name="attrLimit">入会申请等级门槛（GuildConfig.applyLvArr 项）。</param>
    /// <param name="allowedLimits">配置允许的等级门槛集合。</param>
    /// <returns>保存后的自动同意开关、等级门槛与通知账号。</returns>
    public GuildApplyLimitResult UpdateApplyLimit(long guildId, long operatorActorId, int isAuto, int attrLimit,
        int[] allowedLimits)
    {
        storage.EnsureAvailable();
        GuildMember operatorMember = state.Members.FirstOrDefault(value =>
            value.GuildId == guildId && value.ActorId == operatorActorId) ??
            throw new GameplayException("您尚未加入行会。");
        if (operatorMember.Office < 5)
            throw new GameplayException("只有副帮主或帮主可以修改入会申请设置。");
        GuildRecord guild = state.Guilds.FirstOrDefault(value => value.GuildId == guildId) ??
            throw new GameplayException("该行会不存在。");
        if (isAuto is not (0 or 1))
            throw new GameplayException("自动同意设置无效。");
        if (allowedLimits is null || allowedLimits.Length == 0 || Array.IndexOf(allowedLimits, attrLimit) < 0)
            throw new GameplayException("入会申请等级门槛无效。");
        int[] notifyAccounts = state.Members.Where(value => value.GuildId == guildId)
            .Select(value => value.AccountId).Where(value => value > 0).Distinct().ToArray();
        if (guild.IsAuto != isAuto || guild.AttrLimit != attrLimit)
        {
            State candidate = Copy();
            GuildRecord changed = candidate.Guilds.First(value => value.GuildId == guildId);
            changed.IsAuto = isAuto;
            changed.AttrLimit = attrLimit;
            Save(candidate);
        }
        return new GuildApplyLimitResult
        {
            GuildId = guildId, IsAuto = isAuto, AttrLimit = attrLimit,
            NotifyAccountIds = notifyAccounts.Append(operatorMember.AccountId).Where(value => value > 0).Distinct().ToArray()
        };
    }

    /// <summary>在 Gate 内审批入会申请：同意则加入成员并移除申请，拒绝则只移除申请。</summary>
    /// <param name="guildId">行会编号。</param>
    /// <param name="operatorActorId">审批者角色标识。</param>
    /// <param name="applicantActorId">申请人角色标识。</param>
    /// <param name="accept">是否同意。</param>
    /// <param name="maxMember">当前行会等级允许的成员上限。</param>
    /// <param name="applicantOnline">申请人当前是否在线；在线写入 DownTime=0，离线写入加入时刻作为最后离线 Unix 秒。</param>
    /// <param name="nowUnix">当前 Unix 秒。</param>
    /// <returns>审批结果与需要通知的申请人账号。</returns>
    public GuildProcessApplyResult ProcessApply(long guildId, long operatorActorId, long applicantActorId,
        bool accept, int maxMember, bool applicantOnline, int nowUnix)
    {
        storage.EnsureAvailable();
        GuildMember operatorMember = state.Members.FirstOrDefault(value =>
            value.GuildId == guildId && value.ActorId == operatorActorId) ??
            throw new GameplayException("您不在该行会中。");
        if (operatorMember.Office < 5)
            throw new GameplayException("只有副帮主或帮主可以审批入会申请。");
        GuildApply apply = state.Applies.FirstOrDefault(value =>
            value.GuildId == guildId && value.ActorId == applicantActorId) ??
            throw new GameplayException("该入会申请不存在或已处理。");
        State candidate = Copy();
        candidate.Applies.RemoveAll(value => value.GuildId == guildId && value.ActorId == applicantActorId);
        if (accept)
        {
            if (candidate.Members.Any(value => value.ActorId == applicantActorId))
                throw new GameplayException("该角色已经加入行会。");
            if (candidate.Members.Count(value => value.GuildId == guildId) >= maxMember)
                throw new GameplayException("行会成员已满。");
            candidate.Members.Add(new GuildMember
            {
                GuildId = guildId, ActorId = apply.ActorId, AccountId = apply.AccountId, Name = apply.Name,
                Power = apply.Attack, Office = 0, Job = apply.Job, Sex = apply.Sex, VipLevel = apply.VipLevel,
                MonthCard = 0, Contribution = 0, CurContribution = 0, SevenContribution = 0,
                DownTime = applicantOnline ? 0 : Math.Max(OfflineTimestampMin, nowUnix),
                Lv = apply.Lv, ZsLevel = apply.ZsLevel, LocationFbId = apply.LocationFbId,
                JobInherit = apply.JobInherit, AscensionLv = apply.AscensionLv, JoinedAt = nowUnix
            });
        }
        Save(candidate);
        return new GuildProcessApplyResult
        {
            GuildId = guildId, Accepted = accept, ApplicantActorId = applicantActorId,
            ApplicantAccountId = apply.AccountId, ApplicantName = apply.Name
        };
    }

    /// <summary>在 Gate 内处理退出行会：帮主退出时转让或解散，返回需通知的其余成员账号。</summary>
    /// <param name="actorId">退出角色标识。</param>
    /// <returns>退出结果。</returns>
    public GuildLeaveResult Leave(long actorId)
    {
        storage.EnsureAvailable();
        GuildMember member = state.Members.FirstOrDefault(value => value.ActorId == actorId) ??
            throw new GameplayException("您尚未加入行会。");
        State candidate = Copy();
        candidate.Members.RemoveAll(value => value.ActorId == actorId);
        long guildId = member.GuildId;
        GuildRecord? guild = candidate.Guilds.FirstOrDefault(value => value.GuildId == guildId);
        long newPresident = 0;
        bool dissolved = false;
        if (guild is not null && member.Office == 6)
        {
            GuildMember[] remaining = candidate.Members.Where(value => value.GuildId == guildId).ToArray();
            if (remaining.Length == 0)
            {
                candidate.Guilds.RemoveAll(value => value.GuildId == guildId);
                candidate.Skills.RemoveAll(value => value.GuildId == guildId);
                candidate.Applies.RemoveAll(value => value.GuildId == guildId);
                dissolved = true;
            }
            else
            {
                GuildMember successor = remaining.OrderByDescending(value => value.Office)
                    .ThenBy(value => value.JoinedAt).ThenBy(value => value.ActorId).First();
                successor.Office = 6;
                guild.PresidentActorId = successor.ActorId;
                newPresident = successor.ActorId;
            }
        }
        int[] notifyAccounts = dissolved ? [] : candidate.Members
            .Where(value => value.GuildId == guildId && value.ActorId != actorId)
            .Select(value => value.AccountId).Distinct().ToArray();
        Save(candidate);
        return new GuildLeaveResult
        {
            GuildId = guildId, ActorId = actorId, NewPresidentActorId = newPresident,
            Dissolved = dissolved, NotifyAccountIds = notifyAccounts
        };
    }

    /// <summary>在 Gate 内变更成员职位：帮主可任免 0..5 并可将帮主禅让给副帮主（office=6，与目标互换职位并更新会长），副帮主可任免 0..4（对齐客户端 getMyPermission 与禅让入口）；新职位按大厅等级与 posCounts 名额校验，成功广播在线同会成员。</summary>
    /// <param name="guildId">行会编号。</param>
    /// <param name="operatorActorId">操作者角色标识。</param>
    /// <param name="targetActorId">目标成员角色标识。</param>
    /// <param name="office">新职位（GuildOffice：0 成员/1 精英/2 堂主/3 护法/4 长老/5 副帮主；6 仅帮主可向副帮主禅让，成功后原帮主接任目标原职位）。</param>
    /// <param name="posCounts">GuildConfig.posCounts：按大厅等级 1..6 每级名额，索引 6-office 对应 BANGZHU-office。</param>
    /// <param name="officeNames">职位显示名（拒绝文案）。</param>
    /// <returns>职位变更结果与需要通知的成员账号；禅让时 Swapped* 携带原帮主互换后的职位。</returns>
    public GuildOfficeResult ChangeOffice(long guildId, long operatorActorId, long targetActorId, int office,
        IReadOnlyList<int[]> posCounts, IReadOnlyList<string> officeNames)
    {
        storage.EnsureAvailable();
        GuildMember operatorMember = state.Members.FirstOrDefault(value =>
            value.GuildId == guildId && value.ActorId == operatorActorId) ??
            throw new GameplayException("您不在该行会中。");
        GuildMember target = state.Members.FirstOrDefault(value =>
            value.GuildId == guildId && value.ActorId == targetActorId) ??
            throw new GameplayException("目标成员不存在。");
        if (office is < 0 or > 6)
            throw new GameplayException("行会职位无效。");
        bool demise = office == 6;
        bool self = targetActorId == operatorActorId;
        if (demise && operatorMember.Office >= 6 && self)
            throw new GameplayException("不能将帮主之位禅让给自己。");
        if (demise && operatorMember.Office < 6)
            throw new GameplayException("您没有任命行会成员的权限。");
        if (target.Office >= 6)
            throw new GameplayException("不能变更帮主职位。");
        if (demise)
        {
            // 客户端禅让入口（GuildMemberItem2Render 与 RoleMiniMenu case15）对副帮主发起 sendChangeOffice(target, BANGZHU=6)；
            // 仅帮主可禅让给本会副帮主：目标接任帮主，原帮主接任目标原职位（副帮主），不改变职位名额占用。
            if (target.Office != 5)
                throw new GameplayException("只能将帮主之位禅让给副帮主。");
        }
        else
        {
            if (operatorMember.Office < 5)
                throw new GameplayException("您没有任命行会成员的权限。");
            bool allowed = operatorMember.Office >= 6 ||
                (operatorMember.Office == 5 && office <= 4 && (self || target.Office < 5));
            if (!allowed)
                throw new GameplayException("您没有任命行会成员的权限。");
        }
        GuildRecord guild = state.Guilds.FirstOrDefault(value => value.GuildId == guildId) ??
            throw new GameplayException("该行会不存在。");
        if (!demise && office > 0)
        {
            int levelIndex = guild.HallLevel - 1;
            if (levelIndex < 0 || levelIndex >= posCounts.Count || posCounts[levelIndex].Length < 6)
                throw new InvalidDataException("行会职位名额配置无效。");
            int limit = posCounts[levelIndex][6 - office];
            int used = state.Members.Count(value => value.GuildId == guildId &&
                value.ActorId != targetActorId && value.Office == office);
            if (used >= limit)
            {
                string name = office < officeNames.Count ? officeNames[office] : office.ToString();
                throw new GameplayException($"{name}人数已达上限。");
            }
        }
        int[] notifyAccounts = state.Members.Where(value => value.GuildId == guildId)
            .Select(value => value.AccountId).Where(value => value > 0).Distinct().ToArray();
        if (demise)
        {
            State candidate = Copy();
            GuildRecord changedGuild = candidate.Guilds.First(value => value.GuildId == guildId);
            GuildMember changedTarget = candidate.Members.First(value => value.GuildId == guildId && value.ActorId == targetActorId);
            GuildMember changedOperator = candidate.Members.First(value => value.GuildId == guildId && value.ActorId == operatorActorId);
            changedTarget.Office = 6;
            changedOperator.Office = target.Office;
            changedGuild.PresidentActorId = targetActorId;
            Save(candidate);
            return new GuildOfficeResult
            {
                GuildId = guildId, ActorId = targetActorId, Office = 6, Name = target.Name,
                IsDemise = true, SwappedActorId = operatorActorId, SwappedOffice = target.Office,
                SwappedName = operatorMember.Name, NotifyAccountIds = notifyAccounts
            };
        }
        if (target.Office != office)
        {
            State candidate = Copy();
            GuildMember changed = candidate.Members.First(value =>
                value.GuildId == guildId && value.ActorId == targetActorId);
            changed.Office = office;
            Save(candidate);
        }
        return new GuildOfficeResult
        {
            GuildId = guildId, ActorId = targetActorId, Office = office, Name = target.Name,
            NotifyAccountIds = notifyAccounts
        };
    }

    /// <summary>在 Gate 内更新单个成员在线状态：在线写 DownTime=0，离线写最后离线 Unix 秒；返回是否变更与需要刷新成员列表的同会账号。</summary>
    /// <param name="guildId">行会编号。</param>
    /// <param name="actorId">角色标识。</param>
    /// <param name="online">true 上线、false 离线。</param>
    /// <param name="nowUnix">当前 Unix 秒。</param>
    /// <returns>是否写库与通知账号。</returns>
    public GuildPresenceResult SetPresence(long guildId, long actorId, bool online, int nowUnix)
    {
        storage.EnsureAvailable();
        State snapshot = state;
        GuildMember? member = snapshot.Members.FirstOrDefault(value => value.GuildId == guildId && value.ActorId == actorId);
        if (member is null)
            return new GuildPresenceResult { Changed = false };
        int desired = online ? 0 : Math.Max(OfflineTimestampMin, nowUnix);
        int[] notifyAccounts = snapshot.Members.Where(value => value.GuildId == guildId)
            .Select(value => value.AccountId).Where(value => value > 0).Distinct().ToArray();
        if (member.DownTime == desired)
            return new GuildPresenceResult { Changed = false, NotifyAccountIds = notifyAccounts };
        State candidate = Copy();
        candidate.Members.First(value => value.GuildId == guildId && value.ActorId == actorId).DownTime = desired;
        Save(candidate);
        return new GuildPresenceResult { Changed = true, NotifyAccountIds = notifyAccounts };
    }

    /// <summary>
    /// 在 Gate 内同步在线成员与申请者的真实角色快照（战力/等级/转生/所在地图/转职/职业/性别）并按在线集合归一化成员 DownTime：
    /// 在线成员置 0；离线成员若为 0 或历史旧值（小于 OfflineTimestampMin）则写 nowUnix；已合法离线时间戳保持不变；仅在有变化时写库。
    /// 成员战力与客户端 iSubRoles.getAtk（职业攻击上限）同源，取 RoleAttrHelper.GetPower；VipLevel/MonthCard 无真实数据源保持原值。
    /// </summary>
    /// <param name="guildId">行会编号。</param>
    /// <param name="stats">在线角色快照（按 ActorId 去重取最后一项；当前请求角色由调用方保证包含）。</param>
    /// <param name="onlineActorIds">当前在线成员角色集合。</param>
    /// <param name="nowUnix">当前 Unix 秒。</param>
    /// <returns>是否写库与通知账号。</returns>
    public GuildPresenceResult SyncActorStats(long guildId, IReadOnlyList<GuildActorStats> stats,
        IReadOnlySet<long> onlineActorIds, int nowUnix)
    {
        storage.EnsureAvailable();
        State snapshot = state;
        GuildMember[] members = snapshot.Members.Where(value => value.GuildId == guildId).ToArray();
        if (members.Length == 0)
            return new GuildPresenceResult { Changed = false };
        Dictionary<long, GuildActorStats> statsByActor = new();
        foreach (GuildActorStats item in stats)
            statsByActor[item.ActorId] = item;
        GuildApply[] applies = snapshot.Applies.Where(value => value.GuildId == guildId).ToArray();
        int normalizedNow = Math.Max(OfflineTimestampMin, nowUnix);
        bool needsSave = false;
        foreach (GuildMember member in members)
        {
            bool online = onlineActorIds.Contains(member.ActorId);
            if (online ? member.DownTime != 0 : member.DownTime < OfflineTimestampMin)
                needsSave = true;
            if (statsByActor.TryGetValue(member.ActorId, out GuildActorStats? stat) && !MemberStatsMatch(member, stat))
                needsSave = true;
        }
        foreach (GuildApply apply in applies)
            if (statsByActor.TryGetValue(apply.ActorId, out GuildActorStats? stat) && !ApplyStatsMatch(apply, stat))
                needsSave = true;
        int[] notifyAccounts = members.Select(value => value.AccountId).Where(value => value > 0).Distinct().ToArray();
        if (!needsSave)
            return new GuildPresenceResult { Changed = false, NotifyAccountIds = notifyAccounts };
        State candidate = Copy();
        foreach (GuildMember member in candidate.Members.Where(value => value.GuildId == guildId))
        {
            if (onlineActorIds.Contains(member.ActorId))
                member.DownTime = 0;
            else if (member.DownTime < OfflineTimestampMin)
                member.DownTime = normalizedNow;
            if (statsByActor.TryGetValue(member.ActorId, out GuildActorStats? stat))
            {
                member.Power = stat.Power;
                member.Lv = stat.Lv;
                member.ZsLevel = stat.ZsLevel;
                member.LocationFbId = stat.LocationFbId;
                member.JobInherit = stat.JobInherit;
                member.Job = stat.Job;
                member.Sex = stat.Sex;
            }
        }
        foreach (GuildApply apply in candidate.Applies.Where(value => value.GuildId == guildId))
            if (statsByActor.TryGetValue(apply.ActorId, out GuildActorStats? applyStat))
            {
                apply.Attack = applyStat.Power;
                apply.Lv = applyStat.Lv;
                apply.ZsLevel = applyStat.ZsLevel;
                apply.LocationFbId = applyStat.LocationFbId;
                apply.JobInherit = applyStat.JobInherit;
                apply.Job = applyStat.Job;
                apply.Sex = applyStat.Sex;
            }
        Save(candidate);
        return new GuildPresenceResult { Changed = true, NotifyAccountIds = notifyAccounts };
    }

    private static bool MemberStatsMatch(GuildMember member, GuildActorStats stat) =>
        member.Power == stat.Power && member.Lv == stat.Lv && member.ZsLevel == stat.ZsLevel &&
        member.LocationFbId == stat.LocationFbId && member.JobInherit == stat.JobInherit &&
        member.Job == stat.Job && member.Sex == stat.Sex;

    private static bool ApplyStatsMatch(GuildApply apply, GuildActorStats stat) =>
        apply.Attack == stat.Power && apply.Lv == stat.Lv && apply.ZsLevel == stat.ZsLevel &&
        apply.LocationFbId == stat.LocationFbId && apply.JobInherit == stat.JobInherit &&
        apply.Job == stat.Job && apply.Sex == stat.Sex;

    /// <summary>在 Gate 内按当前在线集合归一化成员 DownTime：在线成员置 0；离线成员若为 0 或历史旧值（小于 OfflineTimestampMin）则写 nowUnix；已合法离线时间戳保持不变；仅在有变化时写库。</summary>
    /// <param name="guildId">行会编号。</param>
    /// <param name="onlineActorIds">当前在线的同会成员角色集合。</param>
    /// <param name="nowUnix">当前 Unix 秒。</param>
    /// <returns>是否写库与通知账号。</returns>
    public GuildPresenceResult NormalizePresence(long guildId, IReadOnlySet<long> onlineActorIds, int nowUnix)
    {
        storage.EnsureAvailable();
        State snapshot = state;
        GuildMember[] members = snapshot.Members.Where(value => value.GuildId == guildId).ToArray();
        if (members.Length == 0)
            return new GuildPresenceResult { Changed = false };
        int normalizedNow = Math.Max(OfflineTimestampMin, nowUnix);
        bool needsSave = members.Any(member => onlineActorIds.Contains(member.ActorId)
            ? member.DownTime != 0
            : member.DownTime < OfflineTimestampMin);
        int[] notifyAccounts = members.Select(value => value.AccountId).Where(value => value > 0).Distinct().ToArray();
        if (!needsSave)
            return new GuildPresenceResult { Changed = false, NotifyAccountIds = notifyAccounts };
        State candidate = Copy();
        foreach (GuildMember member in candidate.Members.Where(value => value.GuildId == guildId))
        {
            if (onlineActorIds.Contains(member.ActorId))
                member.DownTime = 0;
            else if (member.DownTime < OfflineTimestampMin)
                member.DownTime = normalizedNow;
        }
        Save(candidate);
        return new GuildPresenceResult { Changed = true, NotifyAccountIds = notifyAccounts };
    }

    /// <summary>在 Gate 内执行弹劾会长：发起者须为本会非帮主成员，帮主须离线且离线秒数达到要求；成功后发起者与帮主互换职位并更新会长。</summary>
    /// <param name="guildId">行会编号。</param>
    /// <param name="operatorActorId">发起弹劾的角色标识。</param>
    /// <param name="nowUnix">当前 Unix 秒。</param>
    /// <param name="requiredSeconds">帮主离线所需秒数（GuildConfig.impeachTime[发起者职位]）。</param>
    /// <param name="onlineActorIds">当前在线的同会成员角色集合。</param>
    /// <returns>弹劾结果与通知账号；失败抛出 GameplayException。</returns>
    public GuildImpeachResult Impeach(long guildId, long operatorActorId, int nowUnix, int requiredSeconds,
        IReadOnlySet<long> onlineActorIds)
    {
        storage.EnsureAvailable();
        GuildMember operatorMember = state.Members.FirstOrDefault(value =>
            value.GuildId == guildId && value.ActorId == operatorActorId) ??
            throw new GameplayException("您不在该行会中。");
        if (operatorMember.Office >= 6)
            throw new GameplayException("只有非帮主成员可以弹劾会长。");
        GuildRecord guild = state.Guilds.FirstOrDefault(value => value.GuildId == guildId) ??
            throw new GameplayException("该行会不存在。");
        GuildMember president = state.Members.FirstOrDefault(value =>
                value.GuildId == guildId && value.ActorId == guild.PresidentActorId)
            ?? state.Members.FirstOrDefault(value => value.GuildId == guildId && value.Office == 6)
            ?? throw new GameplayException("该行会不存在会长。");
        if (president.ActorId == operatorActorId)
            throw new GameplayException("只有非帮主成员可以弹劾会长。");
        if (onlineActorIds.Contains(president.ActorId))
            throw new GameplayException("会长当前在线，无法弹劾。");
        int offlineSeconds = OfflineSeconds(nowUnix, president.DownTime);
        if (president.DownTime < OfflineTimestampMin || offlineSeconds < Math.Max(0, requiredSeconds))
        {
            int waitDays = Math.Max(1, (int)Math.Ceiling(Math.Max(0, requiredSeconds) / 86400.0));
            int offlineDays = (int)Math.Floor(offlineSeconds / 86400.0);
            throw new GameplayException($"弹劾失败，需会长{offlineDays}/{waitDays}天不上线才可弹劾成功。");
        }
        int newPresidentOldOffice = operatorMember.Office;
        int[] notifyAccounts = state.Members.Where(value => value.GuildId == guildId)
            .Select(value => value.AccountId).Where(value => value > 0).Distinct().ToArray();
        State candidate = Copy();
        GuildRecord changedGuild = candidate.Guilds.First(value => value.GuildId == guildId);
        GuildMember changedOperator = candidate.Members.First(value => value.GuildId == guildId && value.ActorId == operatorActorId);
        GuildMember changedPresident = candidate.Members.First(value => value.GuildId == guildId && value.ActorId == president.ActorId);
        changedOperator.Office = 6;
        changedPresident.Office = newPresidentOldOffice;
        changedGuild.PresidentActorId = operatorActorId;
        Save(candidate);
        return new GuildImpeachResult
        {
            GuildId = guildId, ActorId = operatorActorId, AccountId = operatorMember.AccountId, Name = operatorMember.Name,
            OldActorId = president.ActorId, OldName = president.Name, OldOffice = newPresidentOldOffice,
            NotifyAccountIds = notifyAccounts
        };
    }

    /// <summary>在 Gate 内修改行会公告：仅帮主/副帮主（Office>=5）可操作，空字符串允许清空；内容长度与控制字符由调用方与 Validate 双重约束，同公告幂等不写库，成功返回需要推 S37/12(2) 的成员账号。</summary>
    /// <param name="guildId">行会编号。</param>
    /// <param name="operatorActorId">操作者角色标识。</param>
    /// <param name="notice">新公告正文（已由调用方校验长度/控制字符并解码 UTF-8）。</param>
    /// <returns>规范化后的公告与通知账号。</returns>
    public GuildNoticeResult ChangeNotice(long guildId, long operatorActorId, string notice)
    {
        storage.EnsureAvailable();
        GuildMember operatorMember = state.Members.FirstOrDefault(value =>
            value.GuildId == guildId && value.ActorId == operatorActorId) ??
            throw new GameplayException("您尚未加入行会。");
        if (operatorMember.Office < 5)
            throw new GameplayException("只有副帮主或帮主可以修改行会公告。");
        GuildRecord guild = state.Guilds.FirstOrDefault(value => value.GuildId == guildId) ??
            throw new GameplayException("该行会不存在。");
        string normalized = notice ?? "";
        if (normalized.Length > GuildHelper.NoticeMaxLength)
            throw new GameplayException($"行会公告长度不能超过 {GuildHelper.NoticeMaxLength} 个字符。");
        if (normalized.Any(char.IsControl))
            throw new GameplayException("行会公告包含无效字符。");
        int[] notifyAccounts = state.Members.Where(value => value.GuildId == guildId)
            .Select(value => value.AccountId).Where(value => value > 0).Distinct().ToArray();
        if (!string.Equals(guild.Notice ?? "", normalized, StringComparison.Ordinal))
        {
            State candidate = Copy();
            GuildRecord changed = candidate.Guilds.First(value => value.GuildId == guildId);
            changed.Notice = normalized;
            Save(candidate);
        }
        return new GuildNoticeResult
        {
            GuildId = guildId, Notice = normalized, NotifyAccountIds = notifyAccounts
        };
    }

    /// <summary>在 Gate 内修改行会名称：仅帮主（Office=6）可操作，校验名称规范与重名；成功后行会名变更且改名次数 +1，返回需要刷新完整包的成员账号。</summary>
    /// <param name="guildId">行会编号。</param>
    /// <param name="operatorActorId">操作者角色标识。</param>
    /// <param name="name">新行会名称（已由调用方严格解码 UTF-8；本方法再次按本地命名规则校验）。</param>
    /// <returns>改名结果与同会成员通知账号。</returns>
    public GuildNameResult ChangeName(long guildId, long operatorActorId, string name)
    {
        storage.EnsureAvailable();
        GuildMember operatorMember = state.Members.FirstOrDefault(value =>
            value.GuildId == guildId && value.ActorId == operatorActorId) ??
            throw new GameplayException("您尚未加入行会。");
        if (operatorMember.Office < 6)
            throw new GameplayException("仅会长可更改行会名称！");
        GuildRecord guild = state.Guilds.FirstOrDefault(value => value.GuildId == guildId) ??
            throw new GameplayException("该行会不存在。");
        if (!GuildHelper.ValidateName(name, out string nameError))
            throw new GameplayException(nameError);
        if (string.Equals(guild.Name, name, StringComparison.Ordinal))
            throw new GameplayException("新行会名称与当前行会名称相同。");
        if (state.Guilds.Any(value => value.GuildId != guildId &&
                string.Equals(value.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new GameplayException("该行会名称已存在。");
        int[] notifyAccounts = state.Members.Where(value => value.GuildId == guildId)
            .Select(value => value.AccountId).Where(value => value > 0).Distinct().ToArray();
        State candidate = Copy();
        GuildRecord changed = candidate.Guilds.First(value => value.GuildId == guildId);
        string oldName = changed.Name;
        changed.Name = name;
        if (changed.ChangeNameNum == int.MaxValue)
            throw new GameplayException("行会改名次数已达上限。");
        changed.ChangeNameNum++;
        Save(candidate);
        return new GuildNameResult
        {
            GuildId = guildId, OldName = oldName, Name = name, ChangeNameNum = changed.ChangeNameNum,
            NotifyAccountIds = notifyAccounts
        };
    }

    /// <summary>只读检查其他行会是否已使用目标名称（忽略大小写），用于扣费前预检避免无谓扣卡。</summary>
    /// <param name="guildId">当前行会编号（自身不参与冲突）。</param>
    /// <param name="name">目标行会名称。</param>
    /// <returns>被其他行会占用时为真。</returns>
    public bool NameTakenByOtherGuild(long guildId, string name)
    {
        storage.EnsureAvailable();
        State snapshot = Volatile.Read(ref state);
        return snapshot.Guilds.Any(value => value.GuildId != guildId &&
            string.Equals(value.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>在 Gate 内处理踢出成员：仅副帮主/帮主可操作，帮主不可被踢。</summary>
    /// <param name="guildId">行会编号。</param>
    /// <param name="operatorActorId">操作者角色标识。</param>
    /// <param name="targetActorId">目标角色标识。</param>
    /// <returns>被踢成员账号。</returns>
    public GuildKickResult Kick(long guildId, long operatorActorId, long targetActorId)
    {
        storage.EnsureAvailable();
        GuildMember operatorMember = state.Members.FirstOrDefault(value =>
            value.GuildId == guildId && value.ActorId == operatorActorId) ??
            throw new GameplayException("您不在该行会中。");
        if (operatorMember.Office < 5)
            throw new GameplayException("只有副帮主或帮主可以移出行会成员。");
        GuildMember target = state.Members.FirstOrDefault(value =>
            value.GuildId == guildId && value.ActorId == targetActorId) ??
            throw new GameplayException("目标成员不存在。");
        if (target.Office >= 6)
            throw new GameplayException("不能移出行会帮主。");
        if (targetActorId == operatorActorId)
            throw new GameplayException("不能移出自己。");
        State candidate = Copy();
        candidate.Members.RemoveAll(value => value.ActorId == targetActorId);
        candidate.Applies.RemoveAll(value => value.GuildId == guildId && value.ActorId == targetActorId);
        Save(candidate);
        return new GuildKickResult { GuildId = guildId, ActorId = targetActorId, AccountId = target.AccountId, Name = target.Name };
    }

    /// <summary>在 Gate 内把技能升到指定等级（调用方已校验贡献、货币与上限）。</summary>
    /// <param name="guildId">行会编号。</param>
    /// <param name="index">技能索引 1..3。</param>
    /// <param name="nextLevel">目标等级。</param>
    /// <returns>升级后的等级。</returns>
    public int SetSkillLevel(long guildId, int index, int nextLevel)
    {
        storage.EnsureAvailable();
        State candidate = Copy();
        GuildSkill skill = candidate.Skills.FirstOrDefault(value => value.GuildId == guildId && value.Index == index) ??
            throw new GameplayException("行会技能不存在。");
        if (nextLevel != skill.Level + 1)
            throw new GameplayException("行会技能等级变化无效。");
        skill.Level = nextLevel;
        Save(candidate);
        return skill.Level;
    }

    /// <summary>在 Gate 内升级建筑：扣除行会资金并提升一级（调用方已校验权限、配置与上限）。</summary>
    /// <param name="guildId">行会编号。</param>
    /// <param name="operatorActorId">操作者角色标识。</param>
    /// <param name="building">建筑索引 1 管理大厅/2 练功房/3 行会商店/4 议事厅。</param>
    /// <param name="upFund">本次升级需要的行会资金。</param>
    /// <param name="maxHallLevel">管理大厅最高等级（GuildLevelConfig[1] 的最大 level）。</param>
    /// <returns>建筑新等级与扣费后行会资金。</returns>
    public GuildBuildingResult UpgradeBuilding(long guildId, long operatorActorId, int building, int upFund, int maxHallLevel)
    {
        storage.EnsureAvailable();
        GuildMember operatorMember = state.Members.FirstOrDefault(value =>
            value.GuildId == guildId && value.ActorId == operatorActorId) ??
            throw new GameplayException("您不在该行会中。");
        if (operatorMember.Office < 5)
            throw new GameplayException("只有副帮主或帮主可以升级行会建筑。");
        if (building is < 1 or > 4)
            throw new GameplayException("行会建筑编号无效。");
        State candidate = Copy();
        GuildRecord guild = candidate.Guilds.FirstOrDefault(value => value.GuildId == guildId) ??
            throw new GameplayException("该行会不存在。");
        int current = BuildingLevel(guild, building);
        if (building == 1 && current >= maxHallLevel)
            throw new GameplayException("行会管理大厅已满级。");
        if (building != 1 && current >= guild.HallLevel)
            throw new GameplayException("其他建筑等级不能超过管理大厅。");
        if (guild.Money < upFund)
            throw new GameplayException("行会资金不足。");
        guild.Money -= upFund;
        SetBuildingLevel(guild, building, current + 1);
        Save(candidate);
        return new GuildBuildingResult { Building = building, Level = current + 1, Money = guild.Money };
    }

    /// <summary>在 Gate 内执行行会捐献：同步增加成员累计/当前/七日贡献与行会资金。</summary>
    /// <param name="guildId">行会编号。</param>
    /// <param name="actorId">捐献成员角色标识。</param>
    /// <param name="contribution">本次增加的贡献值（GuildDonateConfig.awardContri，货币 5）。</param>
    /// <param name="fund">本次增加的行会资金（GuildDonateConfig.awardFund）。</param>
    /// <returns>更新后的行会资金与成员累计贡献。</returns>
    public GuildDonateResult Donate(long guildId, long actorId, int contribution, int fund)
    {
        storage.EnsureAvailable();
        if (contribution < 0 || fund < 0)
            throw new InvalidDataException("行会捐献奖励数值无效。");
        State candidate = Copy();
        GuildMember member = candidate.Members.FirstOrDefault(value =>
            value.GuildId == guildId && value.ActorId == actorId) ??
            throw new GameplayException("您不在该行会中。");
        GuildRecord guild = candidate.Guilds.FirstOrDefault(value => value.GuildId == guildId) ??
            throw new GameplayException("该行会不存在。");
        long nextContribution = (long)member.Contribution + contribution;
        long nextFund = (long)guild.Money + fund;
        if (nextContribution > int.MaxValue)
            throw new GameplayException("行会贡献数值超出范围。");
        if (nextFund > int.MaxValue)
            throw new GameplayException("行会资金数值超出范围。");
        member.Contribution = (int)nextContribution;
        member.CurContribution = (int)Math.Min(int.MaxValue, (long)member.CurContribution + contribution);
        member.SevenContribution = (int)Math.Min(int.MaxValue, (long)member.SevenContribution + contribution);
        guild.Money = (int)nextFund;
        Save(candidate);
        return new GuildDonateResult { Money = guild.Money, Contribution = member.Contribution };
    }

    /// <summary>
    /// 在 Gate 内执行行会篝火投入（C37/30）：按数量累加行会总篝火值（valuePerItem×count）与投入成员三贡献；
    /// 客户端 S37/30 postUpdateFire 读 int[2] fireLvl/fireVal，fireLvl 无等级推导证据保持 0；超 int 上限拒绝。
    /// </summary>
    /// <param name="guildId">行会编号。</param>
    /// <param name="actorId">投入成员角色标识。</param>
    /// <param name="count">投入的 GuildConfig.bonfireItem 数量（1..bonfirecount）。</param>
    /// <param name="valuePerItem">每单位增加的行会总篝火值（GuildConfig.bonfireValue=5）。</param>
    /// <param name="contribution">本次增加的个人行会贡献值（GuildConfig.bonfireReward 货币5×30/单位，按数量放大）。</param>
    /// <returns>更新后的 FireLvl/FireVal 与成员累计贡献。</returns>
    public GuildBonfireResult BurnBonfire(long guildId, long actorId, int count, int valuePerItem, int contribution)
    {
        storage.EnsureAvailable();
        if (count <= 0 || valuePerItem < 0 || contribution < 0)
            throw new InvalidDataException("行会篝火数值无效。");
        State candidate = Copy();
        GuildMember member = candidate.Members.FirstOrDefault(value =>
            value.GuildId == guildId && value.ActorId == actorId) ??
            throw new GameplayException("您不在该行会中。");
        GuildRecord guild = candidate.Guilds.FirstOrDefault(value => value.GuildId == guildId) ??
            throw new GameplayException("该行会不存在。");
        long nextFireVal = (long)guild.FireVal + (long)count * valuePerItem;
        long nextContribution = (long)member.Contribution + contribution;
        if (nextFireVal > int.MaxValue)
            throw new GameplayException("行会总篝火值超出范围。");
        if (nextContribution > int.MaxValue)
            throw new GameplayException("行会贡献数值超出范围。");
        guild.FireVal = (int)nextFireVal;
        member.Contribution = (int)nextContribution;
        member.CurContribution = (int)Math.Min(int.MaxValue, (long)member.CurContribution + contribution);
        member.SevenContribution = (int)Math.Min(int.MaxValue, (long)member.SevenContribution + contribution);
        Save(candidate);
        return new GuildBonfireResult
        {
            GuildId = guildId, FireLvl = guild.FireLvl, FireVal = guild.FireVal, Contribution = member.Contribution
        };
    }

    /// <summary>
    /// 读取指定行会的行会仓库只读快照（r184）：仓内物品（按 Handle 升序）、物品附加属性字典与操作记录（时间升序）。
    /// C64/1 doWarehouseData 与 C64/2 postRecords 使用；不修改公共状态。
    /// </summary>
    /// <param name="guildId">行会编号。</param>
    /// <returns>独立克隆快照。</returns>
    public GuildWarehouseView WarehouseSnapshot(long guildId)
    {
        storage.EnsureAvailable();
        State snapshot = Volatile.Read(ref state);
        GuildPublicState.GuildWarehouseItem[] items = snapshot.WarehouseItems
            .Where(value => value.GuildId == guildId).OrderBy(value => value.Handle)
            .Select(value => value.Clone()).ToArray();
        Dictionary<long, Dictionary<int, double>> attributes = snapshot.WarehouseAttrs
            .Where(value => value.GuildId == guildId)
            .GroupBy(value => value.Handle)
            .ToDictionary(group => group.Key, group => group.ToDictionary(attr => attr.AttrKey, attr => attr.AttrValue));
        GuildPublicState.GuildWarehouseHistory[] records = snapshot.WarehouseRecords
            .Where(value => value.GuildId == guildId).OrderBy(value => value.Time)
            .Select(value => value.Clone()).ToArray();
        return new GuildWarehouseView { Items = items, Attributes = attributes, Records = records };
    }

    /// <summary>
    /// 在 Gate 内执行行会仓库存入（C64/3）：将角色已扣除的完整物品实例写入行会公共仓库（按 GuildId+Handle 唯一），
    /// 超过 GuildDepotBaseconfig.limit 条目数拒绝「行会仓库容量已满。」；追加 optType=1 存放记录并裁剪到最近 HistoryLimit 条。
    /// </summary>
    /// <param name="guildId">行会编号。</param>
    /// <param name="actorId">操作者角色标识。</param>
    /// <param name="actorName">操作者角色名（写入记录）。</param>
    /// <param name="source">被存入物品的完整实例快照（Count 为本次存入数量）。</param>
    /// <param name="count">本次存入数量（1..source.Count）。</param>
    /// <param name="limit">仓库最大条目数（GuildDepotBaseconfig.limit=999）。</param>
    /// <param name="nowUnix">当前 Unix 秒。</param>
    /// <returns>写入后的仓内物品记录克隆。</returns>
    public GuildPublicState.GuildWarehouseItem DepositWarehouse(long guildId, long actorId, string actorName, ItemInfo source,
        int count, int limit, int nowUnix)
    {
        storage.EnsureAvailable();
        if (source is null || source.Uid <= 0 || source.ItemId <= 0 || count <= 0 || count > source.Count ||
            limit <= 0 || nowUnix <= 0)
            throw new InvalidDataException("行会仓库存入参数无效。");
        string name = WarehouseActorName(actorName);
        State candidate = Copy();
        _ = candidate.Guilds.FirstOrDefault(value => value.GuildId == guildId) ??
            throw new GameplayException("该行会不存在。");
        GuildPublicState.GuildWarehouseItem? existing = candidate.WarehouseItems
            .FirstOrDefault(value => value.GuildId == guildId && value.Handle == source.Uid);
        if (existing is null)
        {
            if (candidate.WarehouseItems.Count(value => value.GuildId == guildId) >= limit)
                throw new GameplayException("行会仓库容量已满。");
            existing = new GuildPublicState.GuildWarehouseItem
            {
                GuildId = guildId, Handle = source.Uid, ItemId = source.ItemId, Count = count, Bind = source.Bind,
                CountryWarSeason = source.CountryWarSeason, WhiteStar = source.WhiteStar, GoldStar = source.GoldStar,
                SupId = source.SupId, Insured = source.Insured, AutoInsure = source.AutoInsure,
                InsureFlag = source.InsureFlag, DepositedByActorId = actorId, DepositedAt = nowUnix
            };
            candidate.WarehouseItems.Add(existing);
            foreach (KeyValuePair<int, double> pair in source.Attributes ?? [])
            {
                candidate.WarehouseAttrs.Add(new GuildPublicState.GuildWarehouseAttr
                {
                    GuildId = guildId, Handle = source.Uid, AttrKey = pair.Key, AttrValue = pair.Value
                });
            }
        }
        else
        {
            if (existing.ItemId != source.ItemId || (long)existing.Count + count > int.MaxValue)
                throw new GameplayException("行会仓库物品状态已变化，请重试。");
            existing.Count += count;
        }
        candidate.WarehouseRecords.Add(new GuildPublicState.GuildWarehouseHistory
        {
            GuildId = guildId, OptType = 1, ItemId = source.ItemId, Time = nowUnix, Name = name, Count = count
        });
        TrimWarehouseRecords(candidate, guildId);
        Save(candidate);
        return existing.Clone();
    }

    /// <summary>
    /// 在 Gate 内执行行会仓库取出（C64/4）：按 GuildId+Handle 扣除数量；取空时删除物品及其属性行；
    /// 追加 optType=0 取出记录并裁剪到最近 HistoryLimit 条。物品返还角色背包与 costs 扣除由调用方在角色事务内完成。
    /// </summary>
    /// <param name="guildId">行会编号。</param>
    /// <param name="actorId">操作者角色标识。</param>
    /// <param name="actorName">操作者角色名（写入记录）。</param>
    /// <param name="handle">仓内物品实例编号。</param>
    /// <param name="count">本次取出数量。</param>
    /// <param name="nowUnix">当前 Unix 秒。</param>
    /// <returns>取出物品配置编号与仓内剩余数量。</returns>
    public GuildWarehouseWithdrawResult WithdrawWarehouse(long guildId, long actorId, string actorName, long handle,
        int count, int nowUnix)
    {
        storage.EnsureAvailable();
        if (handle <= 0 || count <= 0 || nowUnix <= 0)
            throw new InvalidDataException("行会仓库取出参数无效。");
        string name = WarehouseActorName(actorName);
        State candidate = Copy();
        GuildPublicState.GuildWarehouseItem item = candidate.WarehouseItems
            .FirstOrDefault(value => value.GuildId == guildId && value.Handle == handle) ??
            throw new GameplayException("行会仓库物品不存在。");
        if (count > item.Count)
            throw new GameplayException("行会仓库物品数量不足。");
        int itemId = item.ItemId;
        int remaining = item.Count - count;
        if (remaining == 0)
        {
            candidate.WarehouseItems.Remove(item);
            candidate.WarehouseAttrs.RemoveAll(value => value.GuildId == guildId && value.Handle == handle);
        }
        else
        {
            item.Count = remaining;
        }
        candidate.WarehouseRecords.Add(new GuildPublicState.GuildWarehouseHistory
        {
            GuildId = guildId, OptType = 0, ItemId = itemId, Time = nowUnix, Name = name, Count = count
        });
        TrimWarehouseRecords(candidate, guildId);
        Save(candidate);
        _ = actorId;
        return new GuildWarehouseWithdrawResult { ItemId = itemId, Remaining = remaining };
    }

    /// <summary>
    /// 在 Gate 内执行行会仓库批量销毁（C64/5）：对 handles 去重后逐个删除存在的仓内物品及其属性行，
    /// 不存在的 handle 忽略（对齐客户端 doRecycleItems 的 itemDataDict[o]&amp;&amp;delItem(o)）；
    /// 每个实际删除物品追加一条 optType=2 删除记录（count=该物品数量）并裁剪到最近 HistoryLimit 条；不返还任何物品或货币。
    /// </summary>
    /// <param name="guildId">行会编号。</param>
    /// <param name="actorId">操作者角色标识。</param>
    /// <param name="actorName">操作者角色名（写入记录）。</param>
    /// <param name="handles">待销毁仓内物品实例编号列表。</param>
    /// <param name="nowUnix">当前 Unix 秒。</param>
    /// <returns>实际删除的 handle 列表（用于 S64/5 下行与日志）。</returns>
    public long[] DestroyWarehouse(long guildId, long actorId, string actorName, IReadOnlyList<long> handles, int nowUnix)
    {
        storage.EnsureAvailable();
        if (handles is null || handles.Count == 0 || nowUnix <= 0)
            throw new InvalidDataException("行会仓库销毁参数无效。");
        string name = WarehouseActorName(actorName);
        State candidate = Copy();
        List<long> removed = [];
        HashSet<long> seen = [];
        foreach (long handle in handles)
        {
            if (!seen.Add(handle))
                continue;
            GuildPublicState.GuildWarehouseItem? item = candidate.WarehouseItems
                .FirstOrDefault(value => value.GuildId == guildId && value.Handle == handle);
            if (item is null)
                continue;
            candidate.WarehouseItems.Remove(item);
            candidate.WarehouseAttrs.RemoveAll(value => value.GuildId == guildId && value.Handle == handle);
            candidate.WarehouseRecords.Add(new GuildPublicState.GuildWarehouseHistory
            {
                GuildId = guildId, OptType = 2, ItemId = item.ItemId, Time = nowUnix, Name = name, Count = item.Count
            });
            removed.Add(handle);
        }
        if (removed.Count > 0)
        {
            TrimWarehouseRecords(candidate, guildId);
            Save(candidate);
        }
        _ = actorId;
        return [.. removed];
    }

    /// <summary>记录名清洗：空名回退「未知」，超长截断到 64 字符。</summary>
    private static string WarehouseActorName(string actorName)
    {
        string name = string.IsNullOrWhiteSpace(actorName) ? "未知" : actorName.Trim();
        return name.Length <= 64 ? name : name[..64];
    }

    /// <summary>将指定行会的仓库记录裁剪到最近 GuildWarehouseHelper.HistoryLimit 条（保留尾部新记录）。</summary>
    private static void TrimWarehouseRecords(State candidate, long guildId)
    {
        int excess = candidate.WarehouseRecords.Count(value => value.GuildId == guildId) -
            GuildWarehouseHelper.HistoryLimit;
        if (excess <= 0)
            return;
        for (int index = 0; index < candidate.WarehouseRecords.Count && excess > 0;)
        {
            if (candidate.WarehouseRecords[index].GuildId == guildId)
            {
                candidate.WarehouseRecords.RemoveAt(index);
                excess--;
            }
            else
            {
                index++;
            }
        }
    }

    /// <summary>读取角色成员记录的贡献值（无成员返回 0）。</summary>
    /// <param name="actorId">角色标识。</param>
    /// <returns>累计贡献。</returns>
    public int ContributionOf(long actorId)
    {
        storage.EnsureAvailable();
        return Volatile.Read(ref state).Members.FirstOrDefault(value => value.ActorId == actorId)?.Contribution ?? 0;
    }

    /// <summary>读取建筑当前等级。</summary>
    /// <param name="guild">行会记录。</param>
    /// <param name="building">建筑索引 1..4。</param>
    /// <returns>当前等级。</returns>
    public static int BuildingLevel(GuildRecord guild, int building) => building switch
    {
        1 => guild.HallLevel, 2 => guild.StudyLevel, 3 => guild.ShopLevel, 4 => guild.CommentLevel, _ => 0
    };

    /// <summary>写入建筑等级。</summary>
    /// <param name="guild">行会记录。</param>
    /// <param name="building">建筑索引 1..4。</param>
    /// <param name="level">新等级。</param>
    private static void SetBuildingLevel(GuildRecord guild, int building, int level)
    {
        switch (building)
        {
            case 1: guild.HallLevel = level; break;
            case 2: guild.StudyLevel = level; break;
            case 3: guild.ShopLevel = level; break;
            case 4: guild.CommentLevel = level; break;
        }
    }

    /// <summary>复制公共内存状态，数据库成功前保持旧事实。</summary>
    /// <returns>独立候选。</returns>
    private State Copy()
    {
        storage.EnsureAvailable();
        State snapshot = state;
        return new State
        {
            Guilds = snapshot.Guilds.Select(value => value.Clone()).ToList(),
            Members = snapshot.Members.Select(value => value.Clone()).ToList(),
            Applies = snapshot.Applies.Select(value => value.Clone()).ToList(),
            Skills = snapshot.Skills.Select(value => value.Clone()).ToList(),
            WarehouseItems = snapshot.WarehouseItems.Select(value => value.Clone()).ToList(),
            WarehouseAttrs = snapshot.WarehouseAttrs.Select(value => value.Clone()).ToList(),
            WarehouseRecords = snapshot.WarehouseRecords.Select(value => value.Clone()).ToList()
        };
    }

    /// <summary>校验并保存完整公共候选，成功后才发布内存。</summary>
    /// <param name="candidate">完整候选。</param>
    private void Save(State candidate)
    {
        Validate(candidate);
        storage.Save(ToEntity(candidate));
        Volatile.Write(ref state, candidate);
    }

    /// <summary>展开为全新强类型实体树（主键全部为零）。</summary>
    /// <param name="candidate">已校验候选。</param>
    /// <returns>新公共实体。</returns>
    private static GuildPublicInfo ToEntity(State candidate) => new()
    {
        Guilds = candidate.Guilds.Select((value, sequence) => new GuildRecordInfo
        {
            Sequence = sequence, GuildId = value.GuildId, Name = value.Name,
            HallLevel = value.HallLevel, StudyLevel = value.StudyLevel,
            ShopLevel = value.ShopLevel, CommentLevel = value.CommentLevel,
            Money = value.Money, Notice = value.Notice, IsAuto = value.IsAuto, AttrLimit = value.AttrLimit,
            FireLvl = value.FireLvl, FireVal = value.FireVal,
            ChangeNameNum = value.ChangeNameNum, FlagState = value.FlagState,
            FlagIndex = value.FlagIndex, ColorIndex = value.ColorIndex, LogoIndex = value.LogoIndex,
            PresidentActorId = value.PresidentActorId, CreateTime = value.CreateTime
        }).ToListSafe(),
        Members = candidate.Members.Select((value, sequence) => new GuildMemberRecordInfo
        {
            Sequence = sequence, GuildId = value.GuildId, ActorId = value.ActorId, AccountId = value.AccountId,
            Name = value.Name, Power = value.Power, Office = value.Office, Job = value.Job, Sex = value.Sex,
            VipLevel = value.VipLevel, MonthCard = value.MonthCard, Contribution = value.Contribution,
            CurContribution = value.CurContribution, SevenContribution = value.SevenContribution,
            DownTime = value.DownTime, Lv = value.Lv, ZsLevel = value.ZsLevel,
            LocationFbId = value.LocationFbId, JobInherit = value.JobInherit,
            AscensionLv = value.AscensionLv, JoinedAt = value.JoinedAt
        }).ToListSafe(),
        Applies = candidate.Applies.Select((value, sequence) => new GuildApplyRecordInfo
        {
            Sequence = sequence, GuildId = value.GuildId, ActorId = value.ActorId, AccountId = value.AccountId,
            Name = value.Name, Attack = value.Attack, VipLevel = value.VipLevel, Job = value.Job, Sex = value.Sex,
            ApplyTime = value.ApplyTime, Lv = value.Lv, ZsLevel = value.ZsLevel,
            LocationFbId = value.LocationFbId, JobInherit = value.JobInherit, AscensionLv = value.AscensionLv
        }).ToListSafe(),
        Skills = candidate.Skills.Select((value, sequence) => new GuildSkillRecordInfo
        {
            Sequence = sequence, GuildId = value.GuildId, Index = value.Index, Level = value.Level
        }).ToListSafe(),
        WarehouseItems = candidate.WarehouseItems.Select((value, sequence) => new GuildWarehouseItemRecordInfo
        {
            Sequence = sequence, GuildId = value.GuildId, Handle = value.Handle, ItemId = value.ItemId,
            Count = value.Count, Bind = value.Bind, CountryWarSeason = value.CountryWarSeason,
            WhiteStar = value.WhiteStar, GoldStar = value.GoldStar, SupId = value.SupId,
            Insured = value.Insured, AutoInsure = value.AutoInsure, InsureFlag = value.InsureFlag,
            DepositedByActorId = value.DepositedByActorId, DepositedAt = value.DepositedAt
        }).ToListSafe(),
        WarehouseAttrs = candidate.WarehouseAttrs.Select((value, sequence) => new GuildWarehouseAttrRecordInfo
        {
            Sequence = sequence, GuildId = value.GuildId, Handle = value.Handle,
            AttrKey = value.AttrKey, AttrValue = value.AttrValue
        }).ToListSafe(),
        WarehouseRecords = candidate.WarehouseRecords.Select((value, sequence) => new GuildWarehouseRecordInfo
        {
            Sequence = sequence, GuildId = value.GuildId, OptType = value.OptType, ItemId = value.ItemId,
            Time = value.Time, Name = value.Name, Count = value.Count
        }).ToListSafe()
    };

    /// <summary>从已确认实体树还原内存状态并校验。</summary>
    /// <param name="entity">公共存储完整提交的实体。</param>
    /// <returns>独立内存状态。</returns>
    private static State FromEntity(GuildPublicInfo entity)
    {
        if (entity.Guilds is null || entity.Members is null || entity.Applies is null || entity.Skills is null ||
            entity.Guilds.Any(value => value is null) || entity.Members.Any(value => value is null) ||
            entity.Applies.Any(value => value is null) || entity.Skills.Any(value => value is null))
            throw new InvalidDataException("行会公共实体明细缺失。");
        State restored = new()
        {
            Guilds = entity.Guilds.OrderBy(value => value.Sequence).Select(value => new GuildRecord
            {
                GuildId = value.GuildId, Name = value.Name, HallLevel = value.HallLevel,
                StudyLevel = value.StudyLevel, ShopLevel = value.ShopLevel, CommentLevel = value.CommentLevel,
                Money = value.Money, Notice = value.Notice, IsAuto = value.IsAuto, AttrLimit = value.AttrLimit,
                FireLvl = value.FireLvl, FireVal = value.FireVal,
                ChangeNameNum = value.ChangeNameNum, FlagState = value.FlagState,
                FlagIndex = value.FlagIndex, ColorIndex = value.ColorIndex, LogoIndex = value.LogoIndex,
                PresidentActorId = value.PresidentActorId, CreateTime = value.CreateTime
            }).ToList(),
            Members = entity.Members.OrderBy(value => value.Sequence).Select(value => new GuildMember
            {
                GuildId = value.GuildId, ActorId = value.ActorId, AccountId = value.AccountId, Name = value.Name,
                Power = value.Power, Office = value.Office, Job = value.Job, Sex = value.Sex,
                VipLevel = value.VipLevel, MonthCard = value.MonthCard, Contribution = value.Contribution,
                CurContribution = value.CurContribution, SevenContribution = value.SevenContribution,
                DownTime = value.DownTime, Lv = value.Lv, ZsLevel = value.ZsLevel,
                LocationFbId = value.LocationFbId, JobInherit = value.JobInherit,
                AscensionLv = value.AscensionLv, JoinedAt = value.JoinedAt
            }).ToList(),
            Applies = entity.Applies.OrderBy(value => value.Sequence).Select(value => new GuildApply
            {
                GuildId = value.GuildId, ActorId = value.ActorId, AccountId = value.AccountId, Name = value.Name,
                Attack = value.Attack, VipLevel = value.VipLevel, Job = value.Job, Sex = value.Sex,
                ApplyTime = value.ApplyTime, Lv = value.Lv, ZsLevel = value.ZsLevel,
                LocationFbId = value.LocationFbId, JobInherit = value.JobInherit, AscensionLv = value.AscensionLv
            }).ToList(),
            Skills = entity.Skills.OrderBy(value => value.Sequence).Select(value => new GuildSkill
            {
                GuildId = value.GuildId, Index = value.Index, Level = value.Level
            }).ToList(),
            WarehouseItems = (entity.WarehouseItems ?? new ListSafe<GuildWarehouseItemRecordInfo>())
                .Where(value => value is not null).OrderBy(value => value.Sequence).Select(value => new GuildWarehouseItem
                {
                    GuildId = value.GuildId, Handle = value.Handle, ItemId = value.ItemId, Count = value.Count,
                    Bind = value.Bind, CountryWarSeason = value.CountryWarSeason, WhiteStar = value.WhiteStar,
                    GoldStar = value.GoldStar, SupId = value.SupId, Insured = value.Insured,
                    AutoInsure = value.AutoInsure, InsureFlag = value.InsureFlag,
                    DepositedByActorId = value.DepositedByActorId, DepositedAt = value.DepositedAt
                }).ToList(),
            WarehouseAttrs = (entity.WarehouseAttrs ?? new ListSafe<GuildWarehouseAttrRecordInfo>())
                .Where(value => value is not null).OrderBy(value => value.Sequence).Select(value => new GuildWarehouseAttr
                {
                    GuildId = value.GuildId, Handle = value.Handle, AttrKey = value.AttrKey, AttrValue = value.AttrValue
                }).ToList(),
            WarehouseRecords = (entity.WarehouseRecords ?? new ListSafe<GuildWarehouseRecordInfo>())
                .Where(value => value is not null).OrderBy(value => value.Sequence).Select(value => new GuildWarehouseHistory
                {
                    GuildId = value.GuildId, OptType = value.OptType, ItemId = value.ItemId,
                    Time = value.Time, Name = value.Name, Count = value.Count
                }).ToList()
        };
        Validate(restored);
        return restored;
    }

    /// <summary>校验行会、成员、申请与技能的唯一性与取值范围。</summary>
    /// <param name="candidate">待发布或刚加载的公共状态。</param>
    private static void Validate(State candidate)
    {
        if (candidate.Guilds is null || candidate.Members is null || candidate.Applies is null ||
            candidate.Skills is null || candidate.WarehouseItems is null || candidate.WarehouseAttrs is null ||
            candidate.WarehouseRecords is null || candidate.Guilds.Count > 2000 || candidate.Members.Count > 10000 ||
            candidate.Applies.Count > 4000 || candidate.Skills.Count > 6000 ||
            candidate.WarehouseItems.Count > 20000 || candidate.WarehouseAttrs.Count > 400000 ||
            candidate.WarehouseRecords.Count > 400000 ||
            candidate.Guilds.Select(value => value.GuildId).Distinct().Count() != candidate.Guilds.Count ||
            candidate.Guilds.Select(value => value.Name).Distinct(StringComparer.Ordinal).Count() != candidate.Guilds.Count ||
            candidate.Members.Select(value => value.ActorId).Distinct().Count() != candidate.Members.Count ||
            candidate.Applies.Select(value => (value.GuildId, value.ActorId)).Distinct().Count() != candidate.Applies.Count ||
            candidate.Skills.Select(value => (value.GuildId, value.Index)).Distinct().Count() != candidate.Skills.Count ||
            candidate.WarehouseItems.Select(value => (value.GuildId, value.Handle)).Distinct().Count() != candidate.WarehouseItems.Count ||
            candidate.WarehouseAttrs.Select(value => (value.GuildId, value.Handle, value.AttrKey)).Distinct().Count() != candidate.WarehouseAttrs.Count ||
            candidate.WarehouseRecords.GroupBy(value => value.GuildId).Any(group => group.Count() > GuildWarehouseHelper.HistoryLimit))
            throw new InvalidDataException("行会公共状态唯一性无效。");
        HashSet<long> guildIds = candidate.Guilds.Select(value => value.GuildId).ToHashSet();
        foreach (GuildRecord guild in candidate.Guilds)
        {
            if (guild.GuildId <= 0 || guild.Name is null || guild.Name.Length is < 1 or > 12 ||
                guild.Name.Any(char.IsControl) ||
                guild.Notice is null || guild.Notice.Length > GuildHelper.NoticeMaxLength ||
                guild.Notice.Any(char.IsControl) ||
                guild.HallLevel is < 1 or > 6 || guild.StudyLevel is < 1 or > 5 ||
                guild.ShopLevel is < 1 or > 5 || guild.CommentLevel is < 1 or > 5 ||
                guild.Money < 0 || guild.AttrLimit < 0 || guild.IsAuto is < 0 or > 1 ||
                guild.FireLvl < 0 || guild.FireVal < 0 ||
                guild.FlagState is < 0 or > 255 || guild.PresidentActorId <= 0)
                throw new InvalidDataException("行会记录结构无效。");
        }
        foreach (GuildMember member in candidate.Members)
        {
            if (!guildIds.Contains(member.GuildId) || member.ActorId <= 0 || member.AccountId <= 0 ||
                member.Name is null || member.Office is < 0 or > 6 || member.Contribution < 0 ||
                member.CurContribution < 0 || member.SevenContribution < 0 || member.DownTime < 0 ||
                member.Lv < 0 || member.ZsLevel < 0 || member.AscensionLv < 0)
                throw new InvalidDataException("行会成员记录结构无效。");
        }
        foreach (GuildApply apply in candidate.Applies)
        {
            if (!guildIds.Contains(apply.GuildId) || apply.ActorId <= 0 || apply.AccountId <= 0 ||
                apply.Name is null || apply.VipLevel < 0 || apply.Lv < 0)
                throw new InvalidDataException("行会申请记录结构无效。");
        }
        foreach (GuildSkill skill in candidate.Skills)
        {
            if (!guildIds.Contains(skill.GuildId) || skill.Index is < 1 or > 3 || skill.Level is < 0 or > 300)
                throw new InvalidDataException("行会技能记录结构无效。");
        }
        HashSet<(long GuildId, long Handle)> warehouseKeys = candidate.WarehouseItems
            .Select(value => (value.GuildId, value.Handle)).ToHashSet();
        foreach (GuildWarehouseItem item in candidate.WarehouseItems)
        {
            if (!guildIds.Contains(item.GuildId) || item.Handle <= 0 || item.Handle > BagHelper.MaximumExactInteger ||
                item.ItemId <= 0 || item.Count <= 0 || item.CountryWarSeason < 0 || item.WhiteStar < 0 ||
                item.GoldStar < 0 || (long)item.WhiteStar + item.GoldStar > 10 || item.SupId < 0 ||
                item.DepositedByActorId < 0 || item.DepositedAt < 0)
                throw new InvalidDataException("行会仓库物品记录结构无效。");
        }
        foreach (GuildWarehouseAttr attr in candidate.WarehouseAttrs)
        {
            if (!warehouseKeys.Contains((attr.GuildId, attr.Handle)) || attr.AttrKey < 0 || !double.IsFinite(attr.AttrValue))
                throw new InvalidDataException("行会仓库物品属性记录结构无效。");
        }
        foreach (GuildWarehouseHistory record in candidate.WarehouseRecords)
        {
            if (!guildIds.Contains(record.GuildId) || record.OptType is < 0 or > 2 || record.ItemId <= 0 ||
                !double.IsFinite(record.Time) || record.Time <= 0 || record.Name is null ||
                record.Name.Length is < 1 or > 64 || record.Count <= 0)
                throw new InvalidDataException("行会仓库记录结构无效。");
        }
    }

    /// <summary>运行时行会记录。</summary>
    internal sealed class GuildRecord
    {
        public long GuildId;
        public string Name = "";
        public int HallLevel = 1;
        public int StudyLevel = 1;
        public int ShopLevel = 1;
        public int CommentLevel = 1;
        public int Money;
        public string Notice = "";
        public int IsAuto = 1;
        public int AttrLimit = 60;
        /// <summary>行会篝火等级（S37/1/S37/30 postUpdateFire int[2].fireLvl；无等级推导证据保持 0，r180）。</summary>
        public int FireLvl;
        /// <summary>行会总篝火值（S37/1/S37/30 postUpdateFire int[2].fireVal；每单位增加 GuildConfig.bonfireValue，r180）。</summary>
        public int FireVal;
        public int ChangeNameNum;
        public int FlagState;
        public int FlagIndex;
        public int ColorIndex;
        public int LogoIndex;
        public long PresidentActorId;
        public int CreateTime;

        public GuildRecord Clone() => (GuildRecord)MemberwiseClone();
    }

    /// <summary>运行时行会成员记录。</summary>
    internal sealed class GuildMember
    {
        public long GuildId;
        public long ActorId;
        public int AccountId;
        public string Name = "";
        public double Power;
        public int Office;
        public int Job;
        public int Sex;
        public int VipLevel;
        public int MonthCard;
        public int Contribution;
        public int CurContribution;
        public int SevenContribution;
        /// <summary>最后离线 Unix 秒时间戳；0 表示在线。</summary>
        public int DownTime;
        public int Lv;
        public int ZsLevel;
        public int LocationFbId;
        public int JobInherit;
        public int AscensionLv;
        public int JoinedAt;

        public GuildMember Clone() => (GuildMember)MemberwiseClone();
    }

    /// <summary>运行时入会申请记录。</summary>
    internal sealed class GuildApply
    {
        public long GuildId;
        public long ActorId;
        public int AccountId;
        public string Name = "";
        public double Attack;
        public int VipLevel;
        public int Job;
        public int Sex;
        public int ApplyTime;
        public int Lv;
        public int ZsLevel;
        public int LocationFbId;
        public int JobInherit;
        public int AscensionLv;

        public GuildApply Clone() => (GuildApply)MemberwiseClone();
    }

    /// <summary>运行时行会技能记录。</summary>
    internal sealed class GuildSkill
    {
        public long GuildId;
        public int Index;
        public int Level;

        public GuildSkill Clone() => (GuildSkill)MemberwiseClone();
    }

    /// <summary>运行时行会仓库物品记录（r184，按行会公共共享）。</summary>
    internal sealed class GuildWarehouseItem
    {
        public long GuildId;
        public long Handle;
        public int ItemId;
        public int Count;
        public bool Bind;
        public int CountryWarSeason;
        public int WhiteStar;
        public int GoldStar;
        public int SupId;
        public bool Insured;
        public bool AutoInsure;
        public bool InsureFlag;
        public long DepositedByActorId;
        public int DepositedAt;

        public GuildWarehouseItem Clone() => (GuildWarehouseItem)MemberwiseClone();
    }

    /// <summary>运行时行会仓库物品附加属性记录（r184）。</summary>
    internal sealed class GuildWarehouseAttr
    {
        public long GuildId;
        public long Handle;
        public int AttrKey;
        public double AttrValue;

        public GuildWarehouseAttr Clone() => (GuildWarehouseAttr)MemberwiseClone();
    }

    /// <summary>运行时行会仓库操作记录（r184，optType 0 取出/1 存放/2 删除）。</summary>
    internal sealed class GuildWarehouseHistory
    {
        public long GuildId;
        public int OptType;
        public int ItemId;
        public double Time;
        public string Name = "";
        public int Count;

        public GuildWarehouseHistory Clone() => (GuildWarehouseHistory)MemberwiseClone();
    }

    /// <summary>运行时公共状态根。</summary>
    internal sealed class State
    {
        public List<GuildRecord> Guilds { get; set; } = [];
        public List<GuildMember> Members { get; set; } = [];
        public List<GuildApply> Applies { get; set; } = [];
        public List<GuildSkill> Skills { get; set; } = [];
        public List<GuildWarehouseItem> WarehouseItems { get; set; } = [];
        public List<GuildWarehouseAttr> WarehouseAttrs { get; set; } = [];
        public List<GuildWarehouseHistory> WarehouseRecords { get; set; } = [];
    }
}

/// <summary>行会仓库只读快照（r184 C64/1 仓库数据与 C64/2 记录；独立克隆不暴露公共状态）。</summary>
internal sealed class GuildWarehouseView
{
    public GuildPublicState.GuildWarehouseItem[] Items { get; init; } = [];
    public Dictionary<long, Dictionary<int, double>> Attributes { get; init; } = [];
    public GuildPublicState.GuildWarehouseHistory[] Records { get; init; } = [];
}

/// <summary>行会仓库取出结果（r184 C64/4；Remaining>0 时客户端需补收 S64/3 剩余数量）。</summary>
internal sealed class GuildWarehouseWithdrawResult
{
    public int ItemId { get; init; }
    public int Remaining { get; init; }
}

/// <summary>在线行会角色快照：成员/申请列表实时同步真实战力（RoleAttrHelper.GetPower）与角色身份字段。</summary>
internal sealed class GuildActorStats
{
    public long ActorId { get; init; }
    public double Power { get; init; }
    public int Lv { get; init; }
    public int ZsLevel { get; init; }
    public int LocationFbId { get; init; }
    public int JobInherit { get; init; }
    public int Job { get; init; }
    public int Sex { get; init; }
}

/// <summary>角色所属行会及成员/技能/申请的独立投影。</summary>
internal sealed class GuildActorSnapshot
{
    public GuildPublicState.GuildRecord Guild { get; init; } = new();
    public GuildPublicState.GuildMember Self { get; init; } = new();
    public GuildPublicState.GuildMember[] Members { get; init; } = [];
    public GuildPublicState.GuildSkill[] Skills { get; init; } = [];
    public GuildPublicState.GuildApply[] Applies { get; init; } = [];
}

/// <summary>行会列表单行投影。</summary>
internal sealed class GuildListSnapshot
{
    public GuildPublicState.GuildRecord Guild { get; init; } = new();
    public GuildPublicState.GuildMember? President { get; init; }
    public int MemberCount { get; init; }
}

/// <summary>审批入会申请结果。</summary>
internal sealed class GuildProcessApplyResult
{
    public long GuildId { get; init; }
    public bool Accepted { get; init; }
    public long ApplicantActorId { get; init; }
    public int ApplicantAccountId { get; init; }
    public string ApplicantName { get; init; } = "";
}

/// <summary>入会申请处理结果（普通登记申请或 isAuto=1 自动同意直接入会）。</summary>
internal sealed class GuildJoinResult
{
    public long GuildId { get; init; }
    /// <summary>是否登记为待审批申请（普通申请 true；自动同意入会 false）。</summary>
    public bool Applied { get; init; }
    /// <summary>是否由 isAuto=1 自动同意直接加入成员。</summary>
    public bool AutoAccepted { get; init; }
    public int IsAuto { get; init; }
    public int AttrLimit { get; init; }
    public long ApplicantActorId { get; init; }
    public int ApplicantAccountId { get; init; }
    public string ApplicantName { get; init; } = "";
    public int PresidentAccountId { get; init; }
    public int[] NotifyAccountIds { get; init; } = [];
}

/// <summary>入会申请设置（C37/28：isAuto/attrLimit）修改结果。</summary>
internal sealed class GuildApplyLimitResult
{
    public long GuildId { get; init; }
    public int IsAuto { get; init; }
    public int AttrLimit { get; init; }
    public int[] NotifyAccountIds { get; init; } = [];
}

/// <summary>退出行会结果。</summary>
internal sealed class GuildLeaveResult
{
    public long GuildId { get; init; }
    public long ActorId { get; init; }
    public long NewPresidentActorId { get; init; }
    public bool Dissolved { get; init; }
    public int[] NotifyAccountIds { get; init; } = [];
}

/// <summary>职位变更结果。</summary>
internal sealed class GuildOfficeResult
{
    public long GuildId { get; init; }
    public long ActorId { get; init; }
    public int Office { get; init; }
    public string Name { get; init; } = "";
    /// <summary>是否为帮主禅让（C37/9 office=6）。</summary>
    public bool IsDemise { get; init; }
    /// <summary>禅让时代表原帮主互换新职位；非禅让为 0。</summary>
    public long SwappedActorId { get; init; }
    /// <summary>原帮主互换后的职位（目标原职位，通常 5 副帮主）。</summary>
    public int SwappedOffice { get; init; }
    /// <summary>原帮主姓名。</summary>
    public string SwappedName { get; init; } = "";
    public int[] NotifyAccountIds { get; init; } = [];
}

/// <summary>行会成员在线状态同步结果。</summary>
internal sealed class GuildPresenceResult
{
    public bool Changed { get; init; }
    public int[] NotifyAccountIds { get; init; } = [];
}

/// <summary>弹劾会长结果。</summary>
internal sealed class GuildImpeachResult
{
    public long GuildId { get; init; }
    public long ActorId { get; init; }
    public int AccountId { get; init; }
    public string Name { get; init; } = "";
    public long OldActorId { get; init; }
    public string OldName { get; init; } = "";
    public int OldOffice { get; init; }
    public int[] NotifyAccountIds { get; init; } = [];
}

/// <summary>行会公告修改结果。</summary>
internal sealed class GuildNoticeResult
{
    public long GuildId { get; init; }
    public string Notice { get; init; } = "";
    public int[] NotifyAccountIds { get; init; } = [];
}

/// <summary>行会名称修改结果</summary>
internal sealed class GuildNameResult
{
    public long GuildId { get; init; }
    public string OldName { get; init; } = "";
    public string Name { get; init; } = "";
    public int ChangeNameNum { get; init; }
    public int[] NotifyAccountIds { get; init; } = [];
}

/// <summary>踢出成员结果。</summary>
internal sealed class GuildKickResult
{
    public long GuildId { get; init; }
    public long ActorId { get; init; }
    public int AccountId { get; init; }
    public string Name { get; init; } = "";
}

/// <summary>建筑升级结果。</summary>
internal sealed class GuildBuildingResult
{
    public int Building { get; init; }
    public int Level { get; init; }
    public int Money { get; init; }
}

/// <summary>行会捐献结果。</summary>
internal sealed class GuildDonateResult
{
    public int Money { get; init; }
    public int Contribution { get; init; }
}

/// <summary>行会篝火投入结果（S37/30 postUpdateFire int[2]）。</summary>
internal sealed class GuildBonfireResult
{
    public long GuildId { get; init; }
    public int FireLvl { get; init; }
    public int FireVal { get; init; }
    public int Contribution { get; init; }
}
