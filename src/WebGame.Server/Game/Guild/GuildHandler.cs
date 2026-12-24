using System.Buffers.Binary;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text;

namespace WebGame.Server;

/// <summary>
/// 37 号行会系统：S37/1 行会信息完整包与重登同步、行会列表、创建、申请/审批、
/// 退出/移出、成员列表、职位变更 C37/9、公告 C37/14、改名 C37/31、技能信息与学习、建筑升级、捐献 C37/13、
/// 我的行会信息、行会频道发言 C37/26 与历史 C37/27（S37/26/S37/27 ChatMessageInfo.Guild 广播/回放）、
/// 行会管理记录 C37/22（S37/22 事件记录）、行会任务/红包、累计捐献奖励、
/// 行会宝库抽取 C37/60（S37/60 记录 + S37/61 次数）与每日宝库密卷 C37/62（S37/62 次数/职位）；
/// C37/1 响应后主动下发 S37/75/S37/76 行会 PHP 审核字段（phpNotice/phpCreatePlayerLv/phpCreateMoney 与 phpChangeName/changeNameReviewing）；
/// C37/66 行会创建条件查询回 S37/66（bgRecTime 冷却截止 Unix 秒 + bgNeedRch 累计充值门槛元，无行会也可查询）；
/// C37/30 行会篝火投入回广播 S37/30 postUpdateFire（int[2] fireLvl/fireVal，按 GuildConfig.bonfireItem/bonfireValue/bonfireReward 结算）。
/// C37/58 行会领地进入切到 GuildConfig.fbId(110001) 行会领地副本并下发 S37/56 行会名映射与 S37/58 领地归属行会名/编号；
/// C37/63 访问行会领地 NPC（8 字节 LE double npcId）、C37/64 敌方行会领地插旗（空包）、C37/65 行会任务扫荡（空包，个人开服日>=GuildConfig.sweepDay 受理并重发 S37/19）。
/// 行会仓库（64 号系统，GuildWarehouseHelper）：C64/1/2/6/7/8/9/10/11 仓库数据/记录/不限购特惠兑换/回收偏好与显示设置接入。
/// 行会公共事实保存在 GuildPublicInfo；角色存档 GuildId/GuildName 以公共成员表为准在 C37/1 同步；
/// 行会频道历史仅保存在本进程内存（GuildChatHistory，不落库）；行会管理记录仅保存在本进程内存（GuildManageHistory，不落库）；
/// 行会宝库本周已抽记录与次数仅保存在本进程内存（GuildTreasuryStore，不落库），角色每日密卷领取事实随 StateJson.Counters 落库。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>固定客户端PackageID.Guild的协议系统号。</summary>
    private const byte GuildSystem = 37;

    /// <summary>固定客户端PackageID.GuildWarehouse的行会仓库协议系统号。</summary>
    private const byte GuildWarehouseSystem = 64;

    /// <summary>当前连接的行会频道发言节流状态（与 Pack 30 世界聊天状态独立，不保存正文）。</summary>
    private readonly ConditionalWeakTable<ClientSession, ChatSendState> guildChatSendStates = new();

    /// <summary>会话最近一次进入行会领地的归属行会编号（仅内存，用于区分已在己方领地与从敌对行会领地返回己方领地）。</summary>
    private readonly ConditionalWeakTable<ClientSession, ManorVisitState> guildManorVisits = new();

    /// <summary>会话级行会领地归属记录；登录/重连新建会话后为空，按角色当前所在领地地图视为己方领地。</summary>
    private sealed class ManorVisitState
    {
        public int OwnerGuildId;
        public int LastNpcId;
        public int PlantCount;
        public int SweepCount;
        public long LastActionAt;
    }

    /// <summary>登记行会查询、创建、申请审批、退出、技能、建筑、公告、改名、聊天、篝火与历史请求。</summary>
    private void RegisterGuildHandlers()
    {
        RegisterBinary(GuildSystem, 1, QueryGuildInfoAsync);
        RegisterBinary(GuildSystem, 2, QueryGuildMembersAsync);
        RegisterBinary(GuildSystem, 3, QueryGuildListAsync);
        RegisterBinary(GuildSystem, 4, CreateGuildAsync);
        RegisterBinary(GuildSystem, 5, QuitGuildAsync);
        RegisterBinary(GuildSystem, 6, ApplyJoinGuildAsync);
        RegisterBinary(GuildSystem, 7, QueryGuildApplyAsync);
        RegisterBinary(GuildSystem, 8, ProcessGuildApplyAsync);
        RegisterBinary(GuildSystem, 9, ChangeGuildOfficeAsync);
        RegisterBinary(GuildSystem, 10, ImpeachGuildPresidentAsync);
        RegisterBinary(GuildSystem, 14, ChangeGuildNoticeAsync);
        RegisterBinary(GuildSystem, 31, ChangeGuildNameAsync);
        RegisterBinary(GuildSystem, 11, KickGuildMemberAsync);
        RegisterBinary(GuildSystem, 13, DonateGuildAsync);
        RegisterBinary(GuildSystem, 15, QueryGuildSkillAsync);
        RegisterBinary(GuildSystem, 16, LearnGuildSkillAsync);
        RegisterBinary(GuildSystem, 17, UpgradeGuildBuildingAsync);
        RegisterBinary(GuildSystem, 19, QueryGuildTasksAsync);
        RegisterBinary(GuildSystem, 21, ClaimGuildTaskAsync);
        RegisterBinary(GuildSystem, 22, QueryGuildManageAsync);
        RegisterBinary(GuildSystem, 25, QueryMyGuildInfoAsync);
        RegisterBinary(GuildSystem, 26, SendGuildChatAsync);
        RegisterBinary(GuildSystem, 27, QueryGuildChatAsync);
        RegisterBinary(GuildSystem, 28, UpdateGuildApplyLimitAsync);
        RegisterBinary(GuildSystem, 30, BurnGuildBonfireAsync);
        RegisterBinary(GuildSystem, 32, ClaimGuildDonateRewardAsync);
        RegisterBinary(GuildSystem, 58, EnterGuildManorAsync);
        RegisterBinary(GuildSystem, 60, DrawGuildTreasuryAsync);
        RegisterBinary(GuildSystem, 62, ClaimGuildDailyFareAsync);
        RegisterBinary(GuildSystem, 63, VisitGuildManorNpcAsync);
        RegisterBinary(GuildSystem, 64, PlantGuildFlagAsync);
        RegisterBinary(GuildSystem, 65, SweepGuildTaskAsync);
        RegisterBinary(GuildSystem, 66, QueryBuildGuildCondAsync);
        RegisterBinary(GuildSystem, 69, SendGuildRedBagAsync);
        RegisterBinary(GuildSystem, 70, RobGuildRedBagAsync);
        // 行会仓库（PackageID.GuildWarehouse=64）：r183 接入查询/记录/不限购特惠/回收偏好与显示设置；r184 接入存入/取出/批量销毁（C64/3/4/5）与公共存储。
        RegisterBinary(GuildWarehouseSystem, 1, QueryGuildWarehouseAsync);
        RegisterBinary(GuildWarehouseSystem, 2, QueryGuildWarehouseRecordsAsync);
        RegisterBinary(GuildWarehouseSystem, 3, PushGuildWarehouseItemAsync);
        RegisterBinary(GuildWarehouseSystem, 4, TakeOutGuildWarehouseItemAsync);
        RegisterBinary(GuildWarehouseSystem, 5, DestroyGuildWarehouseItemsAsync);
        RegisterBinary(GuildWarehouseSystem, 6, BuyGuildWarehouseFirstAsync);
        RegisterBinary(GuildWarehouseSystem, 7, QueryGuildWarehouseRecycleStatesAsync);
        RegisterBinary(GuildWarehouseSystem, 8, UpdateGuildWarehouseRecycleStatesAsync);
        RegisterBinary(GuildWarehouseSystem, 9, SetGuildWarehouseShowUpAsync);
        RegisterBinary(GuildWarehouseSystem, 10, SetGuildWarehouseSingleStorageAsync);
        RegisterBinary(GuildWarehouseSystem, 11, SetGuildWarehouseAutoRecycleAsync);
    }

    /// <summary>当前在线角色判定（S37/2 downTime=0 在线）。</summary>
    /// <param name="actorId">角色标识。</param>
    /// <returns>在线时为真。</returns>
    private bool IsGuildActorOnline(long actorId) =>
        accounts.Values.Any(session => session.ActorId == actorId && session.Ready && !session.Superseded);

    /// <summary>以行会公共成员表为准同步当前角色存档的 GuildId/GuildName 并刷新任务。</summary>
    /// <param name="session">当前账号会话。</param>
    /// <returns>同步后的角色快照；无变化时不写库。</returns>
    private async Task<RoleInfo> SyncRoleGuildAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        (int guildId, string name) = GuildHelper.PublicState(config).RelationOf(role.ActorId);
        if (role.Game.GuildId == guildId && role.Game.GuildName == name)
            return role;
        return await CommitGameplayAsync(session, candidate =>
        {
            candidate.Game.GuildId = guildId;
            candidate.Game.GuildName = name;
            TaskHelper.Refresh(candidate, config);
        });
    }

    /// <summary>向指定账号的在线会话发送 S37/12 doUpdateGuildInfo（2 刷新行会信息、3 成员、5 申请列表）。</summary>
    /// <param name="accountId">目标账号。</param><param name="kind">刷新类型。</param>
    private Task SendGuildUpdateAsync(int accountId, byte kind)
    {
        if (accountId <= 0 || !accounts.TryGetValue(accountId, out ClientSession? target) ||
            !target.Ready || target.Superseded)
            return Task.CompletedTask;
        return SendAsync(target, GuildSystem, 12, [kind]);
    }

    /// <summary>向指定账号的在线会话推送 S37/11 postQuit（roleID 等于自己时客户端清理行会状态）。</summary>
    /// <param name="accountId">目标账号。</param><param name="actorId">角色标识。</param>
    private Task SendGuildQuitAsync(int accountId, long actorId)
    {
        if (accountId <= 0 || !accounts.TryGetValue(accountId, out ClientSession? target) ||
            !target.Ready || target.Superseded)
            return Task.CompletedTask;
        using GameByteWriter writer = new();
        writer.Double(actorId);
        return SendAsync(target, GuildSystem, 11, writer.ToArray());
    }

    /// <summary>发送当前角色的 S37/1 完整包（无行会时仅一个 0 字节）。</summary>
    /// <param name="session">会话。</param><param name="role">已同步角色。</param>
    private async Task SendGuildInfoAsync(ClientSession session, RoleInfo role)
    {
        GuildActorSnapshot? snapshot = GuildHelper.PublicState(config).SnapshotOfActor(role.ActorId);
        using GameByteWriter writer = new();
        GuildHelper.WriteGuildInfo(writer, snapshot);
        await SendAsync(session, GuildSystem, 1, writer.ToArray());
    }

    /// <summary>发送 S37/25 我的行会信息（myCon/myTotalCon/myOffice）。</summary>
    /// <param name="session">会话。</param><param name="role">角色。</param>
    private async Task SendMyGuildInfoAsync(ClientSession session, RoleInfo role)
    {
        GuildActorSnapshot? snapshot = GuildHelper.PublicState(config).SnapshotOfActor(role.ActorId);
        using GameByteWriter writer = new();
        GuildHelper.WriteMyGuildInfo(writer, snapshot);
        await SendAsync(session, GuildSystem, 25, writer.ToArray());
    }

    /// <summary>响应 C37/1：以公共成员表同步角色存档后返回行会信息完整包；客户端随后自动请求 C37/2/C37/15。</summary>
    private async Task QueryGuildInfoAsync(ClientSession session, byte[] body)
    {
        RequireEmpty(body);
        RoleInfo role = await SyncRoleGuildAsync(session);
        await SendGuildInfoAsync(session, role);
        // 无论有无行会都下发 S37/75/S37/76 行会 PHP 审核字段：创建行会入口（无行会）与公告/改名入口（有行会）均消费。
        await SendGuildPhpReviewAsync(session);
        GuildActorSnapshot? snapshot = GuildHelper.PublicState(config).SnapshotOfActor(role.ActorId);
        // 登录与 S37/12(2) 刷新完整包后补发 S37/59 今日捐献次数、S37/31 累计捐献次数与 S37/32 奖励位图，供 GuildActDonatePanel 消费。
        if (snapshot is not null)
        {
            // 有行会时补发 S37/56 仅含自身行会的 guildNameMap 条目（对齐线上只读探针 guildNameMap 含自己 guildID）；进入行会领地时改发全部行会。
            await SendGuildAllNamesAsync(session, [(snapshot.Guild.GuildId, snapshot.Guild.Name)]);
            await SendGuildDonateStateAsync(session, role);
            // 补发行会宝库状态 S37/60 本周已抽记录、S37/61 本周已抽次数、S37/62 今日密卷可领次数与职位档位，供 GuildTreasuryPanel 打开即显示。
            await SendGuildTreasuryStateAsync(session, role, snapshot);
        }
    }

    /// <summary>
    /// 下发 S37/75 postPhpGuild（3 int：phpNotice/phpCreatePlayerLv/phpCreateMoney）与 S37/76 postPhpGuildName（2 int：phpChangeName/changeNameReviewing）。
    /// 字段值默认取客户端 Guild 构造函数默认 (1,0,0)/(0,1)，本地无外部 PHP 审核后台；仅测试进程可通过 WEBGAME_GUILD_PHP_* 环境变量覆盖验证客户端入口消费。
    /// </summary>
    /// <param name="session">目标会话。</param>
    private async Task SendGuildPhpReviewAsync(ClientSession session)
    {
        GuildHelper.GuildPhpReviewSettings settings = GuildHelper.PhpReviewSettings();
        using (GameByteWriter guild = new())
        {
            GuildHelper.WritePhpGuild(guild, settings);
            await SendAsync(session, GuildSystem, 75, guild.ToArray());
        }
        using GameByteWriter name = new();
        GuildHelper.WritePhpGuildName(name, settings);
        await SendAsync(session, GuildSystem, 76, name.ToArray());
    }

    /// <summary>
    /// 推送行会宝库状态：先确保当日宝库密卷职位档位快照已写入（跨日首次），再发 S37/60 本周已抽记录、
    /// S37/61 本周已抽次数与 S37/62 今日剩余领取次数/职位档位。
    /// </summary>
    /// <param name="session">目标会话。</param>
    /// <param name="role">角色存档事实。</param>
    /// <param name="snapshot">当前行会成员投影。</param>
    private async Task SendGuildTreasuryStateAsync(ClientSession session, RoleInfo role, GuildActorSnapshot snapshot)
    {
        DateTimeOffset now = ImperiumBattlePassHelper.Now();
        RoleInfo current = await EnsureGuildTreasuryFareSnapshotAsync(session, role, snapshot, now);
        string weekKey = GuildTreasuryHelper.WeekKey(now);
        (GuildTreasuryRecord[] records, int times) = GuildTreasuryStore.Snapshot(snapshot.Guild.GuildId, weekKey);
        using (GameByteWriter data = new())
        {
            GuildTreasuryHelper.WriteTreasureData(data, records);
            await SendAsync(session, GuildSystem, 60, data.ToArray());
        }
        using (GameByteWriter timesWriter = new())
        {
            timesWriter.Int(times);
            await SendAsync(session, GuildSystem, 61, timesWriter.ToArray());
        }
        int fareTimes = GuildTreasuryHelper.FareTimes(current, now);
        int fareJob = GuildTreasuryHelper.FareJob(current, snapshot.Self.Office, now);
        using GameByteWriter fare = new();
        GuildTreasuryHelper.WriteFareTimes(fare, fareTimes, fareJob);
        await SendAsync(session, GuildSystem, 62, fare.ToArray());
    }

    /// <summary>
    /// 跨日首次访问时把当日宝库密卷职位档位快照（guild-treasury:fare-job / fare-job-day）写入角色 Counters
    /// （对齐 HelpInfoConfig[90]：以当天零点时职位状态为准；本地为当日首次推送/领取时快照职位，不追溯当日中途变更）。
    /// </summary>
    /// <param name="session">当前会话。</param>
    /// <param name="role">角色存档事实。</param>
    /// <param name="snapshot">当前行会成员投影（Self.Office 为当前职位）。</param>
    /// <param name="now">业务时间（含测试覆盖）。</param>
    /// <returns>已写入当日职位快照的角色。</returns>
    private async Task<RoleInfo> EnsureGuildTreasuryFareSnapshotAsync(ClientSession session, RoleInfo role,
        GuildActorSnapshot snapshot, DateTimeOffset now)
    {
        int today = GuildTreasuryHelper.BusinessDay(now);
        if (role.Game.Counters.TryGetValue(GuildTreasuryHelper.FareJobDayCounter, out int recordedDay) && recordedDay == today)
            return role;
        int office = snapshot.Self.Office is >= 0 and <= 6 ? snapshot.Self.Office : 0;
        return await CommitGameplayAsync(session, candidate =>
        {
            if (candidate.Game.Counters.TryGetValue(GuildTreasuryHelper.FareJobDayCounter, out int day) && day == today)
                return;
            candidate.Game.Counters[GuildTreasuryHelper.FareJobCounter] = office;
            candidate.Game.Counters[GuildTreasuryHelper.FareJobDayCounter] = today;
        });
    }

    /// <summary>推送 S37/59 今日捐献次数（int count + count×(int index, int usedToday)）、S37/31 累计捐献次数与 S37/32 累计奖励位图。</summary>
    /// <param name="session">目标会话。</param>
    /// <param name="role">角色存档事实。</param>
    private async Task SendGuildDonateStateAsync(ClientSession session, RoleInfo role)
    {
        using GameByteWriter used = new();
        GuildHelper.WriteDonateUsed(used, role, config);
        await SendAsync(session, GuildSystem, 59, used.ToArray());
        using GameByteWriter num = new();
        num.Int(GuildHelper.DonateNum(role));
        await SendAsync(session, GuildSystem, 31, num.ToArray());
        using GameByteWriter rewardMask = new();
        GuildHelper.WriteDonateRewardMask(rewardMask, role);
        await SendAsync(session, GuildSystem, 32, rewardMask.ToArray());
    }

    /// <summary>响应 C37/2：行会成员列表。</summary>
    private async Task QueryGuildMembersAsync(ClientSession session, byte[] body)
    {
        RequireEmpty(body);
        RoleInfo role = roles.Get(session);
        GuildActorSnapshot? snapshot = await NormalizeGuildPresenceAsync(role);
        using GameByteWriter writer = new();
        GuildHelper.WriteMembers(writer, snapshot, IsGuildActorOnline, GuildNowUnix());
        await SendAsync(session, GuildSystem, 2, writer.ToArray());
    }

    /// <summary>响应 C37/3：行会列表与可选名称搜索。</summary>
    private async Task QueryGuildListAsync(ClientSession session, byte[] body)
    {
        string search = "";
        if (body.Length > 0)
        {
            if (body.Length < 3)
                throw new InvalidDataException("行会搜索请求长度无效。");
            int length = BinaryPrimitives.ReadUInt16LittleEndian(body);
            if (length > 120 || 2 + length + 1 > body.Length || body[2 + length] != 0)
                throw new InvalidDataException("行会搜索字符串编码无效。");
            try
            {
                search = new UTF8Encoding(false, true).GetString(body, 2, length).Trim();
            }
            catch (DecoderFallbackException)
            {
                throw new GameplayException("行会搜索字符串编码无效。");
            }
        }
        GuildListSnapshot[] rows = GuildHelper.PublicState(config).GuildList();
        if (search.Length > 0)
            rows = rows.Where(row => row.Guild.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                row.Guild.GuildId.ToString(System.Globalization.CultureInfo.InvariantCulture) == search).ToArray();
        using GameByteWriter writer = new();
        GuildHelper.WriteGuildList(writer, rows, search.Length > 0);
        await SendAsync(session, GuildSystem, 3, writer.ToArray());
    }

    /// <summary>处理 C37/4 创建行会：解析 byte 档位 + 名称 + 三个旗帜索引，写入公共行会与帮主成员并同步角色。</summary>
    private async Task CreateGuildAsync(ClientSession session, byte[] body)
    {
        if (body.Length < 1 + 2 + 1 + 12)
            throw new InvalidDataException("创建行会请求长度无效。");
        int offset = 0;
        int selectLevel = body[offset++];
        if (selectLevel is < 1 or > 2)
            throw new GameplayException("创建行会档位无效。");
        if (offset > body.Length - 2)
            throw new InvalidDataException("行会名称长度无效。");
        int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(offset));
        offset += 2;
        if (nameLength is < 1 or > 120 || offset + nameLength + 1 > body.Length || body[offset + nameLength] != 0)
            throw new InvalidDataException("行会名称编码无效。");
        string name;
        try
        {
            name = new UTF8Encoding(false, true).GetString(body, offset, nameLength).Trim();
        }
        catch (DecoderFallbackException)
        {
            throw new GameplayException("行会名称编码无效。");
        }
        offset += nameLength + 1;
        if (body.Length - offset != 12)
            throw new InvalidDataException("行会旗帜参数长度无效。");
        int flagIndex = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(offset));
        int colorIndex = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(offset + 4));
        int logoIndex = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(offset + 8));
        if (name.Length is < 2 or > 12 || name.Any(char.IsControl) ||
            name.IndexOfAny(['|', '<', '>', '$', '\r', '\n']) >= 0)
            throw new GameplayException("行会名称须为 2 至 12 个普通字符。");
        if (!GuildHelper.TryCreateRow(config, selectLevel, out int hallLevel, out int award, out _))
            throw new GameplayException("创建行会配置无效。");
        // 先按公共成员表同步，避免角色存档残留已退出行会编号导致误判。
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId != 0)
            throw new GameplayException("您已经加入行会。");
        GuildPublicState store = GuildHelper.PublicState(config);
        int now = checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        GuildPublicState.GuildRecord created;
        await store.Gate.WaitAsync();
        try
        {
            created = store.CreateGuild(role, hallLevel, award, name, flagIndex, colorIndex, logoIndex,
                GuildHelper.DefaultApplyLimit(config), now);
        }
        finally { store.Gate.Release(); }
        // 行会编号等于创建者主键，解散后重建可能复用同一编号；创建时清除该编号的旧内存聊天历史、管理记录、红包与宝库状态。
        GuildChatHistory.Clear(created.GuildId);
        GuildManageHistory.Clear(created.GuildId);
        GuildRedBagStore.Clear(created.GuildId);
        GuildTreasuryStore.Clear(created.GuildId);
        GuildManageHistory.Add(created.GuildId, GuildManageHistory.TypeJoin, 0, 0, 0, role.Name, "", now,
            GuildHelper.ManageHistoryLimit);
        RoleInfo synced = await SyncRoleGuildAsync(session);
        using GameByteWriter writer = new();
        // postCreate：result=0成功，随后double guildId。
        writer.Byte(0);
        writer.Double(created.GuildId);
        await SendAsync(session, GuildSystem, 4, writer.ToArray());
        // 创建后客户端只自动发 C37/1，这里主动补发 S37/25 使 myOffice=6（帮主）立即生效。
        await SendMyGuildInfoAsync(session, synced);
    }

    /// <summary>处理 C37/5 退出行会：移除成员/转让或解散行会，清空角色存档并通知其余在线成员刷新。</summary>
    private async Task QuitGuildAsync(ClientSession session, byte[] body)
    {
        RequireEmpty(body);
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        GuildPublicState store = GuildHelper.PublicState(config);
        GuildLeaveResult result;
        await store.Gate.WaitAsync();
        try
        {
            result = store.Leave(role.ActorId);
        }
        finally { store.Gate.Release(); }
        if (result.Dissolved)
        {
            GuildManageHistory.Clear(result.GuildId);
            GuildRedBagStore.Clear(result.GuildId);
            GuildTreasuryStore.Clear(result.GuildId);
        }
        else
            GuildManageHistory.Add(result.GuildId, GuildManageHistory.TypeLeave, 0, 0, 0, role.Name, "",
                checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds()), GuildHelper.ManageHistoryLimit);
        await SyncRoleGuildAsync(session);
        using GameByteWriter writer = new();
        writer.Double(role.ActorId);
        await SendAsync(session, GuildSystem, 11, writer.ToArray());
        foreach (int accountId in result.NotifyAccountIds)
            await SendGuildUpdateAsync(accountId, 2);
    }

    /// <summary>
    /// 处理 C37/28 行会入会申请设置：byte isAuto + int attrLimit（5 字节，Guild.sendAddGuildLimit）。
    /// 仅副帮主/帮主（Office>=5）可修改；isAuto 只允许 0/1、attrLimit 必须是 GuildConfig.applyLvArr 项；
    /// 保存到 GuildPublicInfo_Guilds 后回 S37/28(byte+int) 并向同会在线成员广播。
    /// </summary>
    private async Task UpdateGuildApplyLimitAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 5)
            throw new InvalidDataException("行会入会申请设置请求长度无效。");
        int isAuto = body[0];
        int attrLimit = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(1));
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        GuildPublicState store = GuildHelper.PublicState(config);
        GuildActorSnapshot? snapshot = store.SnapshotOfActor(role.ActorId);
        if (snapshot is null)
            throw new GameplayException("您尚未加入行会。");
        int now = checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        GuildApplyLimitResult result;
        await store.Gate.WaitAsync();
        try
        {
            result = store.UpdateApplyLimit(snapshot.Guild.GuildId, role.ActorId, isAuto, attrLimit,
                GuildHelper.ApplyLimitValues(config));
        }
        finally { store.Gate.Release(); }
        foreach (int accountId in result.NotifyAccountIds)
            await SendGuildApplyLimitAsync(accountId, result.IsAuto, result.AttrLimit);
        if (!result.NotifyAccountIds.Contains(session.AccountId))
            await SendGuildApplyLimitAsync(session.AccountId, result.IsAuto, result.AttrLimit);
        UIMessage.SendLogger($"行会入会申请设置：角色{role.ActorId} 行会{result.GuildId} 设置 isAuto={result.IsAuto} attrLimit={result.AttrLimit}（r178 C37/28）");
    }

    /// <summary>向指定账号的在线已就绪会话发送 S37/28 doAddGuildLimit（unsignedByte isAuto + int attrLimit）。</summary>
    /// <param name="accountId">目标账号主键。</param>
    /// <param name="isAuto">自动同意开关 0/1。</param>
    /// <param name="attrLimit">入会申请等级门槛。</param>
    private Task SendGuildApplyLimitAsync(int accountId, int isAuto, int attrLimit)
    {
        if (accountId <= 0 || !accounts.TryGetValue(accountId, out ClientSession? target) ||
            !target.Ready || target.Superseded)
            return Task.CompletedTask;
        using GameByteWriter writer = new();
        writer.Byte((byte)Math.Clamp(isAuto, 0, 255));
        writer.Int(attrLimit);
        return SendAsync(target, GuildSystem, 28, writer.ToArray());
    }

    /// <summary>
    /// 处理 C37/66 行会创建条件查询：Guild.sendBuildGuildCond(selectLevel)=sendInts(66, selectLevel) 写 1 个 LE int（4 字节，GuildBuildPanel.open 时自动发送）。
    /// 回 S37/66 postBuildGuildCond（int[2]：bgRecTime 冷却截止 Unix 秒、bgNeedRch 累计充值门槛元），无行会也可查询。
    /// 默认 0/0（无冷却、无充值门槛）；仅测试进程可通过 WEBGAME_GUILD_BUILD_REC_TIME/WEBGAME_GUILD_BUILD_NEED_RCH 覆盖以验证客户端 onTap 拦截。
    /// </summary>
    private async Task QueryBuildGuildCondAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("行会创建条件请求长度无效。");
        int selectLevel = BinaryPrimitives.ReadInt32LittleEndian(body);
        GuildHelper.GuildBuildCondSettings settings = GuildHelper.BuildCondSettings();
        using GameByteWriter writer = new();
        GuildHelper.WriteBuildGuildCond(writer, settings);
        await SendAsync(session, GuildSystem, 66, writer.ToArray());
        UIMessage.SendLogger($"行会创建条件：账号{session.AccountId} selectLevel={selectLevel} bgRecTime={settings.BgRecTime} bgNeedRch={settings.BgNeedRch}（r179 C37/66）");
    }

    /// <summary>
    /// 处理 C37/30 行会篝火投入：Guild.sendToFire(t,e) 以 writeShort(t) 写 2 字节 LE 数量（e 仅客户端 sendToFireCount 队列，
    /// postUpdateFire 用当前背包 bonfireItem 数量匹配后提示 Lang.guild37）。
    /// 校验已入会、count∈1..GuildConfig.bonfirecount(10)；角色事务扣 GuildConfig.bonfireItem(200060)×count 并发放
    /// GuildConfig.bonfireReward（货币5 行会贡献×30×count）；Gate 内 BurnBonfire 累加记录 FireVal += bonfireValue(5)×count 且
    /// 成员 Contribution/CurContribution/SevenContribution 各 +30×count（FireLvl 无等级推导证据保持 0）；
    /// 成功后向同会在线成员广播 S37/30 int[2](FireLvl,FireVal)，并向操作者推 S37/25 与 S37/12(2)。
    /// </summary>
    private async Task BurnGuildBonfireAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 2)
            throw new InvalidDataException("行会篝火请求长度无效。");
        int count = BinaryPrimitives.ReadInt16LittleEndian(body);
        if (count <= 0)
            throw new GameplayException("行会篝火数量无效。");
        GuildHelper.GuildBonfireSettings settings = GuildHelper.BonfireSettings(config);
        if (count > settings.CountLimit)
            throw new GameplayException("行会篝火单次数量无效。");
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        GuildPublicState store = GuildHelper.PublicState(config);
        GuildActorSnapshot? snapshot = store.SnapshotOfActor(role.ActorId);
        if (snapshot is null)
            throw new GameplayException("您尚未加入行会。");
        long contributionLong = settings.ContributionPerItem * count;
        if (contributionLong > int.MaxValue)
            throw new GameplayException("行会贡献数值超出范围。");
        if ((long)snapshot.Guild.FireVal + (long)settings.ValuePerItem * count > int.MaxValue)
            throw new GameplayException("行会总篝火值超出范围。");
        int contribution = (int)contributionLong;
        RewardInfo[] rewards = settings.Rewards.Select(item =>
            new RewardInfo(item.Type, item.Id, checked(item.Count * count))).ToArray();
        RoleInfo updated = await CommitGameplayAsync(session, candidate =>
        {
            RewardHelper.Consume(candidate, config, [new RewardInfo(1, settings.ItemId, count)]);
            RewardHelper.Apply(candidate, config, rewards);
        });
        GuildBonfireResult result;
        await store.Gate.WaitAsync();
        try
        {
            result = store.BurnBonfire(snapshot.Guild.GuildId, role.ActorId, count, settings.ValuePerItem, contribution);
        }
        finally { store.Gate.Release(); }
        long fireDelta = (long)settings.ValuePerItem * count;
        UIMessage.SendLogger(
            $"行会篝火：角色{role.ActorId} 行会{result.GuildId} 投入{settings.ItemId}×{count} 行会总篝火值+{fireDelta}（{result.FireVal}）" +
            $"行会贡献+{contribution}（{result.Contribution}）fireLvl={result.FireLvl}（r180 C37/30）");
        using GameByteWriter fire = new();
        GuildHelper.WriteGuildFire(fire, result.FireLvl, result.FireVal);
        byte[] firePayload = fire.ToArray();
        foreach (ClientSession recipient in GuildChatRecipients(result.GuildId))
        {
            try { await SendAsync(recipient, GuildSystem, 30, firePayload); }
            catch (Exception) { }
        }
        await SendMyGuildInfoAsync(session, updated);
        await SendGuildUpdateAsync(session.AccountId, 2);
    }

    /// <summary>
    /// 处理 C37/58 行会领地进入：Guild.sendIntoManor(mode) 以 writeInt(mode) 写 1 个 LE int（0=己方领地，1=进入敌对行会领地）。
    /// 校验已入会与 mode∈{0,1}；mode=0 目标为己方行会，已在己方行会领地再次 mode=0 拒绝「当前正在己方领地。」（会话内记录最近进入领地归属，从敌对行会领地 mode=0 允许重进返回己方领地）；
    /// mode=1 目标为行会列表 GuildId 升序首个非己方行会（本地无行会战/领地归属指定系统，无他会则拒绝）。
    /// 经专属入口切入 GuildConfig.fbId(110001)/InstanceConfig.scenes[0] 行会领地副本（born0 71,66），
    /// 成功后下发 S37/56 全部行会名映射与 S37/58 postGuildName(string 行会名 + double 行会编号)。
    /// </summary>
    private async Task EnterGuildManorAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("行会领地进入请求必须为 4 字节。");
        int mode = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (mode is not (GuildHelper.ManorModeOwn or GuildHelper.ManorModeEnemy))
            throw new GameplayException("行会领地进入参数无效。");
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        GuildPublicState store = GuildHelper.PublicState(config);
        (int ownGuildId, string ownName) = store.RelationOf(role.ActorId);
        if (ownGuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        int targetGuildId;
        string targetName;
        if (mode == GuildHelper.ManorModeOwn)
        {
            targetGuildId = ownGuildId;
            targetName = ownName;
        }
        else
        {
            GuildListSnapshot? enemy = store.GuildList()
                .Where(row => row.Guild.GuildId != ownGuildId)
                .OrderBy(row => row.Guild.GuildId).FirstOrDefault();
            if (enemy is null)
                throw new GameplayException("暂无可进入的其他行会领地。");
            targetGuildId = checked((int)enemy.Guild.GuildId);
            targetName = enemy.Guild.Name;
        }
        int fbId = GuildHelper.ManorFbId(config);
        int sceneId = GuildHelper.ManorSceneId(config, fbId);
        SceneInfo target = config.GetMap(fbId, sceneId);
        bool inManor = role.InstanceId == target.InstanceId && role.MapId == target.SceneId;
        // 已在本会话进入过行会领地则取最近归属行会；登录/重连后的新会话无记录，因客户端 curFbGuildId 未下发，按己方领地处理。
        int currentOwner = inManor && guildManorVisits.TryGetValue(session, out ManorVisitState? visit)
            ? visit.OwnerGuildId : 0;
        if (mode == GuildHelper.ManorModeOwn && inManor && (currentOwner == 0 || currentOwner == ownGuildId))
            throw new GameplayException("当前正在己方领地。");
        await TransferSceneAsync(session, target, false);
        guildManorVisits.Remove(session);
        guildManorVisits.Add(session, new ManorVisitState { OwnerGuildId = targetGuildId });
        RoleInfo after = roles.Get(session);
        await SendGuildAllNamesAsync(session,
            store.GuildList().Select(row => (row.Guild.GuildId, row.Guild.Name)).ToArray());
        using GameByteWriter writer = new();
        GuildHelper.WriteGuildFbName(writer, targetName, targetGuildId);
        await SendAsync(session, GuildSystem, 58, writer.ToArray());
        UIMessage.SendLogger(
            $"行会领地进入：角色{after.ActorId} 行会{ownGuildId} mode={mode} 目标领地{targetGuildId}「{targetName}」" +
            $"map={after.InstanceId}/{after.MapId} 坐标{after.X},{after.Y}（r181 C37/58）");
    }

    /// <summary>推送 S37/56 postAllGuildName 行会名映射：int[3]{1,1,n} + n×(double guildId + string name)。</summary>
    /// <param name="session">目标会话。</param>
    /// <param name="guilds">行会编号与名称列表。</param>
    private async Task SendGuildAllNamesAsync(ClientSession session, IReadOnlyList<(long GuildId, string Name)> guilds)
    {
        using GameByteWriter writer = new();
        GuildHelper.WriteGuildAllNames(writer, guilds);
        await SendAsync(session, GuildSystem, 56, writer.ToArray());
    }

    /// <summary>判断角色当前是否位于 GuildConfig.fbId 行会领地副本（fbId/sceneId 110001）。</summary>
    /// <param name="role">角色存档事实。</param>
    /// <returns>位于行会领地内时为真。</returns>
    private bool IsInGuildManor(RoleInfo role)
    {
        int fbId = GuildHelper.ManorFbId(config);
        SceneInfo manor = config.GetMap(fbId, GuildHelper.ManorSceneId(config, fbId));
        return role.InstanceId == manor.InstanceId && role.MapId == manor.SceneId;
    }

    /// <summary>取得或创建会话级行会领地归属/行为记录；无记录时归属 0 按己方领地处理（r181 登录归一化规则）。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>会话级领地状态。</returns>
    private ManorVisitState GetOrCreateManorVisit(ClientSession session)
    {
        if (!guildManorVisits.TryGetValue(session, out ManorVisitState? state))
        {
            state = new ManorVisitState { OwnerGuildId = 0 };
            guildManorVisits.Add(session, state);
        }
        return state;
    }

    /// <summary>
    /// 处理 C37/63 访问行会领地 NPC：Guild.sendVisitNPC(npcId) 写 8 字节 LE double。
    /// 客户端仅在行会领地内点击静态 NPC（GameMap.fubenID==GuildConfig.fbId）或 openGuildNpcPanel 时发送；无 S37/63 下行回包。
    /// 校验整数 npcId、已入会、当前在行会领地、npcId 属于 ScenesAreaConfig[sceneId].npc（本地 70115-70120）；成功记录会话 LastNpcId 与日志。
    /// </summary>
    private async Task VisitGuildManorNpcAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("行会领地 NPC 访问请求必须为 8 字节。");
        double raw = BinaryPrimitives.ReadDoubleLittleEndian(body);
        if (double.IsNaN(raw) || double.IsInfinity(raw) || raw != Math.Truncate(raw) || raw < 1 || raw > int.MaxValue)
            throw new GameplayException("行会领地 NPC 编号无效。");
        int npcId = (int)raw;
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        if (!IsInGuildManor(role))
            throw new GameplayException("您不在行会领地内。");
        int[] npcs = GuildHelper.ManorNpcs(config);
        if (npcs.Length > 0 && !npcs.Contains(npcId))
            throw new GameplayException("行会领地 NPC 无效。");
        ManorVisitState state = GetOrCreateManorVisit(session);
        state.LastNpcId = npcId;
        state.LastActionAt = GuildNowUnix();
        UIMessage.SendLogger(
            $"行会领地访问 NPC：角色{role.ActorId} 行会{role.Game.GuildId} 领地归属{state.OwnerGuildId} npcId={npcId} " +
            $"坐标{role.X},{role.Y}（r182 C37/63）");
    }

    /// <summary>
    /// 处理 C37/64 行会领地插旗：Guild.sendPlantFlag() 空包。
    /// 客户端在敌方行会领地（curFbGuildId!=guildID）执行待完成敌对任务 emFightGuildFlag(271) 移动至 GuildConfig.collection.pos 后回调发送；无 S37/64 下行回包。
    /// 校验已入会、当前在行会领地、会话最近进入领地归属为敌对行会（OwnerGuildId>0 且 != 自己行会；无记录按己方处理）；成功累加 PlantCount 与日志。
    /// 当前 GuildTaskConfig 无 type=271 任务，故不推进任务状态/不发放奖励。
    /// </summary>
    private async Task PlantGuildFlagAsync(ClientSession session, byte[] body)
    {
        RequireEmpty(body);
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        if (!IsInGuildManor(role))
            throw new GameplayException("您不在行会领地内。");
        ManorVisitState state = GetOrCreateManorVisit(session);
        if (state.OwnerGuildId <= 0 || state.OwnerGuildId == role.Game.GuildId)
            throw new GameplayException("只能在敌对行会领地内插旗。");
        state.PlantCount++;
        state.LastActionAt = GuildNowUnix();
        UIMessage.SendLogger(
            $"行会领地插旗：角色{role.ActorId} 行会{role.Game.GuildId} 敌方领地{state.OwnerGuildId} " +
            $"坐标{role.X},{role.Y} 累计{state.PlantCount}次（r182 C37/64）");
    }

    /// <summary>
    /// 处理 C37/65 行会任务扫荡：Guild.sendTaskSweep() 空包。
    /// 客户端 GuildActTaskItem.onSweep 仅在 GuildConfig.sweepDay(8)&lt;=GameServer.openDayAddOne 且已完成相邻任务数未满时显示扫荡按钮；无 S37/65 下行回包。
    /// 校验已入会与 role.PersonalOpenDay>=sweepDay（未开放拒绝「行会任务扫荡尚未开放。」）；
    /// 开放时受理请求、重发 S37/19 当前任务列表并写日志，不修改任务状态/不发放奖励（原服扫荡推进与奖励规则无证，不臆造）。
    /// </summary>
    private async Task SweepGuildTaskAsync(ClientSession session, byte[] body)
    {
        RequireEmpty(body);
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        int sweepDay = GuildHelper.ManorSweepDay(config);
        if (role.PersonalOpenDay < sweepDay)
            throw new GameplayException("行会任务扫荡尚未开放。");
        GuildTaskHelper.TaskRow[] rows = GuildTaskHelper.Rows(config);
        int finished = rows.Count(row => row.Mission == 1 &&
            GuildTaskHelper.StateOf(role, config, row, true) == 2);
        ManorVisitState state = GetOrCreateManorVisit(session);
        state.SweepCount++;
        state.LastActionAt = GuildNowUnix();
        UIMessage.SendLogger(
            $"行会任务扫荡请求：角色{role.ActorId} 行会{role.Game.GuildId} 个人开服日{role.PersonalOpenDay} " +
            $"sweepDay={sweepDay} 任务数{rows.Length} 已完成{finished}（r182 C37/65；仅受理并刷新 S37/19）");
        using GameByteWriter tasks = new();
        GuildTaskHelper.WriteTaskList(tasks, role, config, true);
        await SendAsync(session, GuildSystem, 19, tasks.ToArray());
    }

    /// <summary>
    /// 处理 C64/1 行会仓库数据请求：空包（GuildWarehouseCC.reqServerData→sendWarehouseData）。
    /// 校验已入会后回 S64/1 行会公共仓库全部物品（flag=0 全量重置 + count + count×(double handle,int configID,int count)；
    /// r184 起不再恒空仓），随后补发 S64/6 信息与 S64/11 自动回收状态。
    /// </summary>
    private async Task QueryGuildWarehouseAsync(ClientSession session, byte[] body)
    {
        RequireEmpty(body);
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        GuildPublicState store = GuildHelper.PublicState(config);
        GuildActorSnapshot? snapshot = store.SnapshotOfActor(role.ActorId);
        if (snapshot is null)
            throw new GameplayException("您尚未加入行会。");
        GuildWarehouseView view = store.WarehouseSnapshot(snapshot.Guild.GuildId);
        using GameByteWriter warehouse = new();
        GuildWarehouseHelper.WriteWarehouse(warehouse, view.Items);
        await SendAsync(session, GuildWarehouseSystem, 1, warehouse.ToArray());
        using GameByteWriter info = new();
        GuildWarehouseHelper.WriteInfo(info, role, config);
        await SendAsync(session, GuildWarehouseSystem, 6, info.ToArray());
        using GameByteWriter auto = new();
        GuildWarehouseHelper.WriteAutoRecycle(auto, role, config);
        await SendAsync(session, GuildWarehouseSystem, 11, auto.ToArray());
        UIMessage.SendLogger(
            $"行会仓库数据：角色{role.ActorId} 行会{snapshot.Guild.GuildId} 返回 {view.Items.Length} 件物品（flag=0） " +
            $"并补发 S64/6/S64/11（r184 C64/1）");
    }

    /// <summary>
    /// 处理 C64/2 行会仓库记录请求：空包（sendReqRecords），校验已入会后回 S64/2 行会公共仓库操作记录
    /// （int count + count×(int optType,int itemId,double time,string name,int count)，时间升序；r184）。
    /// </summary>
    private async Task QueryGuildWarehouseRecordsAsync(ClientSession session, byte[] body)
    {
        RequireEmpty(body);
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        GuildPublicState store = GuildHelper.PublicState(config);
        GuildActorSnapshot? snapshot = store.SnapshotOfActor(role.ActorId);
        if (snapshot is null)
            throw new GameplayException("您尚未加入行会。");
        GuildWarehouseView view = store.WarehouseSnapshot(snapshot.Guild.GuildId);
        using GameByteWriter writer = new();
        GuildWarehouseHelper.WriteRecords(writer, view.Records);
        await SendAsync(session, GuildWarehouseSystem, 2, writer.ToArray());
        UIMessage.SendLogger(
            $"行会仓库记录：角色{role.ActorId} 行会{snapshot.Guild.GuildId} 返回 {view.Records.Length} 条（r184 C64/2）");
    }

    /// <summary>
    /// 处理 C64/3 行会仓库存入：GuildWarehouseCC.sendPushToWarehouse(uid,count) 写 double handle + int count（12 字节）。
    /// 校验已入会、handle 正整数、count>0、角色主背包存在该未穿戴物品且数量足够、非绑定、ItemId 属于 GuildDepotItemConfig(648 项)、
    /// 仓库条目数&lt;limit(999)；角色事务 BagHelper.Remove 扣背包，Gate 内 DepositWarehouse 写入行会公共仓库（保留完整实例字段与属性行）
    /// 并追加 optType=1 存放记录；成功后向同会在线成员广播 S64/3(double handle,int configID,int count)。
    /// </summary>
    private async Task PushGuildWarehouseItemAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 12)
            throw new InvalidDataException("行会仓库存入请求长度无效。");
        long handle = ReadWarehouseHandle(body, 0, "行会仓库存入物品编号无效。");
        int count = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8));
        if (count <= 0)
            throw new GameplayException("行会仓库存入数量无效。");
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        ItemInfo? bagItem = role.Game.Items.FirstOrDefault(value =>
            value.Uid == handle && value.EquipSlot < 0 && value.BagType == 1);
        if (bagItem is null || bagItem.Count < count)
            throw new GameplayException("物品不存在或数量不足。");
        if (bagItem.Bind)
            throw new GameplayException("绑定物品无法存入行会仓库。");
        if (!GuildWarehouseHelper.TryDepotItem(config, bagItem.ItemId, out _, out _))
            throw new GameplayException("该物品无法存入行会仓库。");
        (int _, int limit, _, _) = GuildWarehouseHelper.BaseSettings(config);
        GuildPublicState store = GuildHelper.PublicState(config);
        GuildActorSnapshot? snapshot = store.SnapshotOfActor(role.ActorId);
        if (snapshot is null)
            throw new GameplayException("您尚未加入行会。");
        GuildWarehouseView before = store.WarehouseSnapshot(snapshot.Guild.GuildId);
        bool exists = before.Items.Any(value => value.Handle == handle);
        if (!exists && before.Items.Length >= limit)
            throw new GameplayException("行会仓库容量已满。");
        ItemInfo source = bagItem.Clone();
        source.Count = count;
        RoleInfo updated = await CommitGameplayAsync(session, candidate =>
        {
            BagHelper.Remove(candidate, handle, count);
        });
        int now = checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        GuildPublicState.GuildWarehouseItem stored;
        await store.Gate.WaitAsync();
        try
        {
            stored = store.DepositWarehouse(snapshot.Guild.GuildId, role.ActorId, role.Name, source, count, limit, now);
        }
        finally { store.Gate.Release(); }
        UIMessage.SendLogger(
            $"行会仓库存入：角色{role.ActorId} 行会{snapshot.Guild.GuildId} 物品{stored.ItemId}×{count} " +
            $"handle={stored.Handle} 仓内数量{stored.Count}（r184 C64/3）");
        using GameByteWriter push = new();
        push.Double(stored.Handle);
        push.Int(stored.ItemId);
        push.Int(stored.Count);
        byte[] payload = push.ToArray();
        foreach (ClientSession recipient in GuildChatRecipients(snapshot.Guild.GuildId))
        {
            try { await SendAsync(recipient, GuildWarehouseSystem, 3, payload); }
            catch (Exception) { }
        }
        _ = updated;
    }

    /// <summary>
    /// 处理 C64/4 行会仓库取出：GuildWarehouseCC.sendTakeOutItem(handle,count) 写 double handle + int count（12 字节）。
    /// 客户端发包前本地校验背包未满、itemDataDict[handle] 存在、GuildDepotItemConfig[itemId].mainLand 大陆等级与 costs 行会积分余额。
    /// 服务端校验已入会、仓内存在该 handle 且数量足够、配置存在、MainlandHelper.DailyMainLandLevel>=mainLand(7)（否则「达到第7大陆才能兑换。」）、
    /// 角色事务 RewardHelper.Consume 扣 costs 并 BagHelper.AddInstance 返还完整实例（重新分配 UID、保留属性/绑定/星数/投保等），
    /// Gate 内 WithdrawWarehouse 删除/减量并写 optType=0 记录；成功后广播 S64/4(double handle,int count)，若部分取出剩余>0 补发 S64/3 剩余数量。
    /// </summary>
    private async Task TakeOutGuildWarehouseItemAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 12)
            throw new InvalidDataException("行会仓库取出请求长度无效。");
        long handle = ReadWarehouseHandle(body, 0, "行会仓库取出物品编号无效。");
        int count = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8));
        if (count <= 0)
            throw new GameplayException("行会仓库取出数量无效。");
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        GuildPublicState store = GuildHelper.PublicState(config);
        GuildActorSnapshot? snapshot = store.SnapshotOfActor(role.ActorId);
        if (snapshot is null)
            throw new GameplayException("您尚未加入行会。");
        GuildWarehouseView view = store.WarehouseSnapshot(snapshot.Guild.GuildId);
        GuildPublicState.GuildWarehouseItem? stored = view.Items.FirstOrDefault(value => value.Handle == handle);
        if (stored is null)
            throw new GameplayException("行会仓库物品不存在。");
        if (count > stored.Count)
            throw new GameplayException("行会仓库物品数量不足。");
        if (!GuildWarehouseHelper.TryDepotItem(config, stored.ItemId, out RewardInfo[] costs, out int mainLand))
            throw new GameplayException("行会仓库物品配置不存在。");
        if (mainLand > 0 && MainlandHelper.DailyMainLandLevel(role) < mainLand)
            throw new GameplayException($"达到{GuildWarehouseHelper.WorldMapButtonText(config, mainLand)}才能兑换。");
        ItemInfo source = new()
        {
            Uid = stored.Handle, ItemId = stored.ItemId, Count = count, BagType = 1, EquipSlot = -1,
            Bind = stored.Bind, CountryWarSeason = stored.CountryWarSeason, WhiteStar = stored.WhiteStar,
            GoldStar = stored.GoldStar, SupId = stored.SupId, Insured = stored.Insured,
            AutoInsure = stored.AutoInsure, InsureFlag = stored.InsureFlag,
            Attributes = view.Attributes.TryGetValue(handle, out Dictionary<int, double>? attrs)
                ? new Dictionary<int, double>(attrs) : []
        };
        RoleInfo updated = await CommitGameplayAsync(session, candidate =>
        {
            if (costs.Length > 0)
                RewardHelper.Consume(candidate, config, costs);
            BagHelper.AddInstance(candidate, config, source);
        });
        int now = checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        GuildWarehouseWithdrawResult result;
        await store.Gate.WaitAsync();
        try
        {
            result = store.WithdrawWarehouse(snapshot.Guild.GuildId, role.ActorId, role.Name, handle, count, now);
        }
        finally { store.Gate.Release(); }
        UIMessage.SendLogger(
            $"行会仓库取出：角色{role.ActorId} 行会{snapshot.Guild.GuildId} 物品{result.ItemId}×{count} " +
            $"handle={handle} 仓内剩余{result.Remaining} 消耗{string.Join(",", costs.Select(item => $"type{item.Type}/id{item.Id}×{item.Count}"))}（r184 C64/4）");
        using GameByteWriter take = new();
        take.Double(handle);
        take.Int(count);
        byte[] payload = take.ToArray();
        ClientSession[] recipients = GuildChatRecipients(snapshot.Guild.GuildId);
        foreach (ClientSession recipient in recipients)
        {
            try { await SendAsync(recipient, GuildWarehouseSystem, 4, payload); }
            catch (Exception) { }
        }
        if (result.Remaining > 0)
        {
            using GameByteWriter rest = new();
            rest.Double(handle);
            rest.Int(result.ItemId);
            rest.Int(result.Remaining);
            byte[] restPayload = rest.ToArray();
            foreach (ClientSession recipient in recipients)
            {
                try { await SendAsync(recipient, GuildWarehouseSystem, 3, restPayload); }
                catch (Exception) { }
            }
        }
        _ = updated;
    }

    /// <summary>
    /// 处理 C64/5 行会仓库批量销毁：GuildWarehouseCC.sendRecycleToServer(handles) 写 int count + count×double handle。
    /// 校验已入会、body 长度、count 1..limit(999)、handle 正整数、操作者 myOffice&gt;MEMBER(0)（对齐客户端 btnRecycle 仅 myOffice&gt;0 可见，
    /// 普通成员拒绝「只有精英及以上成员可以销毁行会仓库物品。」）；Gate 内 DestroyWarehouse 去重删除存在的仓内物品与属性行
    /// （不存在的 handle 忽略，对齐客户端 doRecycleItems），每个实际删除物品写 optType=2 记录（count=物品数量），不返还任何物品/货币；
    /// 成功后向同会在线成员广播 S64/5(int count + count×double handles，实际删除集合)。
    /// </summary>
    private async Task DestroyGuildWarehouseItemsAsync(ClientSession session, byte[] body)
    {
        if (body.Length < 4)
            throw new InvalidDataException("行会仓库销毁请求长度无效。");
        int count = BinaryPrimitives.ReadInt32LittleEndian(body);
        (int _, int limit, _, _) = GuildWarehouseHelper.BaseSettings(config);
        if (count <= 0 || count > limit)
            throw new GameplayException("行会仓库销毁数量无效。");
        if (body.Length != 4 + count * 8)
            throw new InvalidDataException("行会仓库销毁请求长度无效。");
        List<long> handles = [];
        for (int index = 0; index < count; index++)
            handles.Add(ReadWarehouseHandle(body, 4 + index * 8, "行会仓库销毁物品编号无效。"));
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        GuildPublicState store = GuildHelper.PublicState(config);
        GuildActorSnapshot? snapshot = store.SnapshotOfActor(role.ActorId);
        if (snapshot is null)
            throw new GameplayException("您尚未加入行会。");
        if (snapshot.Self.Office <= 0)
            throw new GameplayException("只有精英及以上成员可以销毁行会仓库物品。");
        int now = checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        long[] removed;
        await store.Gate.WaitAsync();
        try
        {
            removed = store.DestroyWarehouse(snapshot.Guild.GuildId, role.ActorId, role.Name, handles, now);
        }
        finally { store.Gate.Release(); }
        UIMessage.SendLogger(
            $"行会仓库销毁：角色{role.ActorId} 行会{snapshot.Guild.GuildId} 请求{count}件 实际删除{removed.Length}件 " +
            $"handles=[{string.Join(",", removed)}]（r184 C64/5）");
        using GameByteWriter writer = new();
        writer.Int(removed.Length);
        foreach (long handle in removed)
            writer.Double(handle);
        byte[] payload = writer.ToArray();
        foreach (ClientSession recipient in GuildChatRecipients(snapshot.Guild.GuildId))
        {
            try { await SendAsync(recipient, GuildWarehouseSystem, 5, payload); }
            catch (Exception) { }
        }
    }

    /// <summary>读取行会仓库协议中的 double handle（正整数且在 double 精确整数范围内），非法时抛出业务提示。</summary>
    private static long ReadWarehouseHandle(byte[] body, int offset, string error)
    {
        double raw = BinaryPrimitives.ReadDoubleLittleEndian(body.AsSpan(offset));
        if (!double.IsFinite(raw) || raw <= 0 || raw > BagHelper.MaximumExactInteger || raw != Math.Floor(raw))
            throw new GameplayException(error);
        return (long)raw;
    }

    /// <summary>
    /// 处理 C64/6 行会仓库不限购特惠兑换：空包（sendNoLimitBuyItem）。
    /// 校验已入会与 buyTime&lt;GuildDepotBaseconfig.buyMaxCfgId(15)，事务内 RewardHelper.Consume 扣
    /// GuildDepotFirstConfig[buyTime+1].cost（货币69 行会积分逐档翻倍）并 Apply rewards（货币33 灵符 200000），
    /// 写 Counters guild-warehouse:buy-time，成功后回 S64/6 最新 buyTime/isShowUp/isSingleStorage。
    /// </summary>
    private async Task BuyGuildWarehouseFirstAsync(ClientSession session, byte[] body)
    {
        RequireEmpty(body);
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        (int buyMax, _, _, _) = GuildWarehouseHelper.BaseSettings(config);
        int buyTime = GuildWarehouseHelper.BuyTime(role, config);
        if (buyTime >= buyMax)
            throw new GameplayException("行会仓库特惠已全部购买。");
        int cfgId = buyTime + 1;
        if (!GuildWarehouseHelper.TryFirstRow(config, cfgId, out RewardInfo[] costs, out RewardInfo[] rewards, out _))
            throw new GameplayException("行会仓库特惠配置不存在。");
        RoleInfo updated = await CommitGameplayAsync(session, candidate =>
        {
            int current = GuildWarehouseHelper.BuyTime(candidate, config);
            if (current >= buyMax)
                throw new GameplayException("行会仓库特惠已全部购买。");
            if (current != buyTime)
                throw new GameplayException("行会仓库特惠状态已变化，请重试。");
            int next = current + 1;
            if (!GuildWarehouseHelper.TryFirstRow(config, next, out RewardInfo[] rowCosts, out RewardInfo[] rowRewards, out _))
                throw new GameplayException("行会仓库特惠配置不存在。");
            RewardHelper.Consume(candidate, config, rowCosts);
            RewardHelper.Apply(candidate, config, rowRewards);
            candidate.Game.Counters[GuildWarehouseHelper.BuyTimeCounter] = next;
        });
        int newBuyTime = GuildWarehouseHelper.BuyTime(updated, config);
        string costText = string.Join(",", costs.Select(item => $"type{item.Type}/id{item.Id}×{item.Count}"));
        string rewardText = string.Join(",", rewards.Select(item => $"type{item.Type}/id{item.Id}×{item.Count}"));
        UIMessage.SendLogger(
            $"行会仓库特惠兑换：角色{role.ActorId} 行会{role.Game.GuildId} 第{newBuyTime}档 " +
            $"消耗 {costText} 获得 {rewardText}（r184 C64/6）");
        using GameByteWriter info = new();
        GuildWarehouseHelper.WriteInfo(info, updated, config);
        await SendAsync(session, GuildWarehouseSystem, 6, info.ToArray());
    }

    /// <summary>处理 C64/7 行会仓库回收偏好查询：空包（sendReqRecycleStates），校验已入会后回 S64/7 位图。</summary>
    private async Task QueryGuildWarehouseRecycleStatesAsync(ClientSession session, byte[] body)
    {
        RequireEmpty(body);
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        using GameByteWriter writer = new();
        int count = GuildWarehouseHelper.WriteRecycleStates(writer, role);
        await SendAsync(session, GuildWarehouseSystem, 7, writer.ToArray());
        UIMessage.SendLogger(
            $"行会仓库回收偏好：角色{role.ActorId} 行会{role.Game.GuildId} 返回 {count} 个位图项（r183 C64/7）");
    }

    /// <summary>
    /// 处理 C64/8 行会仓库回收偏好设置：int count + count×(int index,int state)。
    /// 校验 count/body 长度、index 属于 GuildDepotItemConfig.index 集合、state∈{0,1} 与已入会；
    /// 一次性事务写角色 Counters guild-warehouse:recycle:{index}=state；无下行回包。
    /// </summary>
    private async Task UpdateGuildWarehouseRecycleStatesAsync(ClientSession session, byte[] body)
    {
        if (body.Length < 4)
            throw new InvalidDataException("行会仓库回收设置请求长度无效。");
        int count = BinaryPrimitives.ReadInt32LittleEndian(body);
        (int _, int indexCount, int maxIndex) = GuildWarehouseHelper.ItemSummary(config);
        if (count <= 0 || count > Math.Max(1, indexCount))
            throw new GameplayException("行会仓库回收设置数量无效。");
        if (body.Length != 4 + count * 8)
            throw new InvalidDataException("行会仓库回收设置请求长度无效。");
        List<(int Index, int State)> updates = [];
        for (int i = 0; i < count; i++)
        {
            int offset = 4 + i * 8;
            int index = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(offset));
            int state = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(offset + 4));
            if (!GuildWarehouseHelper.IsValidItemIndex(config, index))
                throw new GameplayException("行会仓库回收配置不存在。");
            if (state is not (0 or 1))
                throw new GameplayException("回收设置无效。");
            updates.Add((index, state));
        }
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        RoleInfo updated = await CommitGameplayAsync(session, candidate =>
        {
            foreach ((int index, int state) in updates)
                candidate.Game.Counters[GuildWarehouseHelper.RecycleKey(index)] = state;
        });
        int on = updates.Count(item => item.State == 1);
        string indexList = string.Join(",", updates.Select(item => $"index={item.Index}"));
        UIMessage.SendLogger(
            $"行会仓库回收偏好设置：角色{role.ActorId} 行会{role.Game.GuildId} 提交{updates.Count}项 " +
            $"开启{on} 关闭{updates.Count - on} [{indexList}] maxIndex={maxIndex}（r183 C64/8）");
        _ = updated;
    }

    /// <summary>处理 C64/9 行会仓库显示设置：int isShowUp∈{0,1}；保存后回 S64/6 信息包。</summary>
    private async Task SetGuildWarehouseShowUpAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("行会仓库显示设置请求长度无效。");
        int value = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (value is not (0 or 1))
            throw new GameplayException("显示设置无效。");
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        RoleInfo updated = await CommitGameplayAsync(session, candidate =>
        {
            candidate.Game.Counters[GuildWarehouseHelper.ShowUpCounter] = value;
        });
        UIMessage.SendLogger(
            $"行会仓库显示设置：角色{role.ActorId} 行会{role.Game.GuildId} isShowUp={value}（r183 C64/9）");
        using GameByteWriter info = new();
        GuildWarehouseHelper.WriteInfo(info, updated, config);
        await SendAsync(session, GuildWarehouseSystem, 6, info.ToArray());
    }

    /// <summary>处理 C64/10 行会仓库存储设置：int isSingleStorage∈{0,1}；保存后回 S64/6 信息包。</summary>
    private async Task SetGuildWarehouseSingleStorageAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("行会仓库存储设置请求长度无效。");
        int value = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (value is not (0 or 1))
            throw new GameplayException("存储设置无效。");
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        RoleInfo updated = await CommitGameplayAsync(session, candidate =>
        {
            candidate.Game.Counters[GuildWarehouseHelper.SingleStorageCounter] = value;
        });
        UIMessage.SendLogger(
            $"行会仓库存储设置：角色{role.ActorId} 行会{role.Game.GuildId} isSingleStorage={value}（r183 C64/10）");
        using GameByteWriter info = new();
        GuildWarehouseHelper.WriteInfo(info, updated, config);
        await SendAsync(session, GuildWarehouseSystem, 6, info.ToArray());
    }

    /// <summary>处理 C64/11 自动回收设置：int autoRecycle∈{0,1}；保存后回 S64/11 状态包。</summary>
    private async Task SetGuildWarehouseAutoRecycleAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("行会仓库自动回收设置请求长度无效。");
        int value = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (value is not (0 or 1))
            throw new GameplayException("自动回收设置无效。");
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        RoleInfo updated = await CommitGameplayAsync(session, candidate =>
        {
            candidate.Game.Counters[GuildWarehouseHelper.AutoRecycleCounter] = value;
        });
        UIMessage.SendLogger(
            $"行会仓库自动回收设置：角色{role.ActorId} 行会{role.Game.GuildId} autoRecycle={value}（r183 C64/11）");
        using GameByteWriter writer = new();
        GuildWarehouseHelper.WriteAutoRecycle(writer, updated, config);
        await SendAsync(session, GuildWarehouseSystem, 11, writer.ToArray());
    }

    /// <summary>
    /// 处理 C37/6 申请加入行会：double guildId；校验未入会/行会存在/等级>=attrLimit。
    /// isAuto=1 且行会未满员时自动同意直接加入成员（记录管理事件 type1，回 S37/6 后同步角色行会并推送 S37/12(2) 给申请人与同会在线成员、S37/12(5) 给帮主）；
    /// 否则登记申请并通知在线帮主刷新申请列表。
    /// </summary>
    private async Task ApplyJoinGuildAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("申请加入行会请求长度无效。");
        long guildId = ReadGuildId(body, 0);
        if (guildId <= 0 || guildId > int.MaxValue)
            throw new GameplayException("行会编号无效。");
        RoleInfo role = await SyncRoleGuildAsync(session);
        GuildPublicState store = GuildHelper.PublicState(config);
        GuildListSnapshot? target = store.GuildList().FirstOrDefault(row => row.Guild.GuildId == guildId);
        int maxMember = target is null ? 0 : GuildHelper.MaxMember(config, target.Guild.HallLevel);
        int now = checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        GuildJoinResult applied;
        await store.Gate.WaitAsync();
        try
        {
            applied = store.ApplyJoin(guildId, role, maxMember, now);
        }
        finally { store.Gate.Release(); }
        using GameByteWriter writer = new();
        writer.Double(guildId);
        await SendAsync(session, GuildSystem, 6, writer.ToArray());
        if (applied.AutoAccepted)
        {
            // 自动同意：先按公共成员表把角色存档 GuildId/GuildName 写回，再推送 S37/12(2)（申请人客户端会自动 C37/1 同步行会）。
            await SyncRoleGuildAsync(session);
            GuildManageHistory.Add(guildId, GuildManageHistory.TypeJoin, 0, 0, 0, applied.ApplicantName, "",
                now, GuildHelper.ManageHistoryLimit);
            UIMessage.SendLogger($"行会入会自动同意：角色{applied.ApplicantActorId} 申请行会{guildId}（isAuto=1，attrLimit={applied.AttrLimit}，等级达标且未满员）自动加入成员（r178 C37/6）");
            foreach (int accountId in applied.NotifyAccountIds)
                await SendGuildUpdateAsync(accountId, 2);
            if (applied.PresidentAccountId > 0)
                await SendGuildUpdateAsync(applied.PresidentAccountId, 5);
        }
        else if (applied.PresidentAccountId > 0)
            await SendGuildUpdateAsync(applied.PresidentAccountId, 5);
    }

    /// <summary>响应 C37/7 行会申请列表。</summary>
    private async Task QueryGuildApplyAsync(ClientSession session, byte[] body)
    {
        RequireEmpty(body);
        RoleInfo role = roles.Get(session);
        GuildActorSnapshot? snapshot = await NormalizeGuildPresenceAsync(role);
        using GameByteWriter writer = new();
        GuildHelper.WriteApplyInfos(writer, snapshot);
        await SendAsync(session, GuildSystem, 7, writer.ToArray());
    }

    /// <summary>处理 C37/8 审批入会申请：double roleId + byte result（1 同意、0 拒绝）。</summary>
    private async Task ProcessGuildApplyAsync(ClientSession session, byte[] body)
    {
        if (body.Length is < 9 or > 16)
            throw new InvalidDataException("审批入会申请请求长度无效。");
        long applicantActorId = ReadGuildId(body, 0);
        int flag = body.Length >= 13 ? BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8)) : body[8];
        if (applicantActorId <= 0)
            throw new GameplayException("申请角色编号无效。");
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        GuildPublicState store = GuildHelper.PublicState(config);
        int now = checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        GuildActorSnapshot? snapshot = store.SnapshotOfActor(role.ActorId);
        if (snapshot is null)
            throw new GameplayException("您尚未加入行会。");
        bool accept = flag != 0;
        bool applicantOnline = IsGuildActorOnline(applicantActorId);
        int maxMember = GuildHelper.MaxMember(config, snapshot.Guild.HallLevel);
        GuildProcessApplyResult result;
        await store.Gate.WaitAsync();
        try
        {
            result = store.ProcessApply(snapshot.Guild.GuildId, role.ActorId, applicantActorId, accept, maxMember,
                applicantOnline, now);
        }
        finally { store.Gate.Release(); }
        using GameByteWriter writer = new();
        writer.Double(applicantActorId);
        writer.Int(accept ? 1 : 0);
        await SendAsync(session, GuildSystem, 8, writer.ToArray());
        if (accept)
        {
            GuildManageHistory.Add(result.GuildId, GuildManageHistory.TypeJoin, 0, 0, 0, result.ApplicantName, "",
                now, GuildHelper.ManageHistoryLimit);
            // 申请人若在线：S37/12(2) 触发其客户端自动 sendGuildInfo(C37/1)，由 C37/1 同步角色存档并回完整包。
            await SendGuildUpdateAsync(result.ApplicantAccountId, 2);
        }
        await SendGuildUpdateAsync(session.AccountId, 5);
    }

    /// <summary>处理 C37/9 职位变更：double roleId + byte office；按 GuildOffice 权限与 GuildConfig.posCounts 名额校验（office=6 为帮主禅让给副帮主并互换职位），广播 S37/9 并推 S37/12(2) 刷新。</summary>
    private async Task ChangeGuildOfficeAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 9)
            throw new InvalidDataException("行会职位变更请求长度无效。");
        long targetActorId = ReadGuildId(body, 0);
        int office = body[8];
        if (targetActorId <= 0)
            throw new GameplayException("目标角色编号无效。");
        if (office > 6)
            throw new GameplayException("行会职位无效。");
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        GuildPublicState store = GuildHelper.PublicState(config);
        GuildActorSnapshot? snapshot = store.SnapshotOfActor(role.ActorId);
        if (snapshot is null)
            throw new GameplayException("您尚未加入行会。");
        int oldOffice = snapshot.Members.FirstOrDefault(value => value.ActorId == targetActorId)?.Office ?? -1;
        GuildOfficeResult result;
        await store.Gate.WaitAsync();
        try
        {
            result = store.ChangeOffice(snapshot.Guild.GuildId, role.ActorId, targetActorId, office,
                GuildHelper.PosCounts(config), GuildHelper.OfficeNames);
        }
        finally { store.Gate.Release(); }
        int unixNow = GuildNowUnix();
        if (result.IsDemise)
        {
            GuildManageHistory.Add(result.GuildId, GuildManageHistory.TypeDemise, 0, 0, 0, result.Name, "",
                unixNow, GuildHelper.ManageHistoryLimit);
        }
        else if (oldOffice >= 0 && oldOffice != office)
        {
            if (office < oldOffice)
                GuildManageHistory.Add(result.GuildId, GuildManageHistory.TypeDemote, 0, 0, 0, result.Name, "",
                    unixNow, GuildHelper.ManageHistoryLimit);
            else
                GuildManageHistory.Add(result.GuildId, GuildManageHistory.TypeAppoint, 0, 0, office,
                    result.Name, "", unixNow, GuildHelper.ManageHistoryLimit);
        }
        List<(long ActorId, int Office)> changes = [(targetActorId, office)];
        if (result.SwappedActorId > 0)
            changes.Add((result.SwappedActorId, result.SwappedOffice));
        await BroadcastGuildOfficeChangeAsync(result.NotifyAccountIds, changes, 2);
        if (result.IsDemise)
            UIMessage.SendLogger($"行会禅让成功：行会 {result.GuildId} [{result.SwappedName}] → [{result.Name}]");
    }

    /// <summary>处理 C37/10 弹劾会长（空包）：须本会非帮主成员、帮主离线达到 GuildConfig.impeachTime[发起者职位]；扣 impeachCost 灵符后职位互换并广播 S37/9/S37/12(2)。</summary>
    private async Task ImpeachGuildPresidentAsync(ClientSession session, byte[] body)
    {
        RequireEmpty(body);
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        GuildPublicState store = GuildHelper.PublicState(config);
        GuildActorSnapshot? snapshot = await NormalizeGuildPresenceAsync(role);
        if (snapshot is null)
            throw new GameplayException("您尚未加入行会。");
        if (snapshot.Self.Office >= 6)
            throw new GameplayException("只有非帮主成员可以弹劾会长。");
        GuildPublicState.GuildMember president = snapshot.Members.FirstOrDefault(value =>
                value.ActorId == snapshot.Guild.PresidentActorId)
            ?? snapshot.Members.FirstOrDefault(value => value.Office == 6)
            ?? throw new GameplayException("该行会不存在会长。");
        if (IsGuildActorOnline(president.ActorId))
            throw new GameplayException("会长当前在线，无法弹劾。");
        int nowUnix = GuildNowUnix();
        int requiredSeconds = GuildHelper.ImpeachWaitSeconds(config, snapshot.Self.Office);
        int offlineSeconds = GuildPublicState.OfflineSeconds(nowUnix, president.DownTime);
        if (president.DownTime < GuildPublicState.OfflineTimestampMin || offlineSeconds < Math.Max(0, requiredSeconds))
        {
            int waitDays = Math.Max(1, (int)Math.Ceiling(Math.Max(0, requiredSeconds) / 86400.0));
            int offlineDays = (int)Math.Floor(offlineSeconds / 86400.0);
            throw new GameplayException($"弹劾失败，需会长{offlineDays}/{waitDays}天不上线才可弹劾成功。");
        }
        int cost = GuildHelper.ImpeachCost(config);
        if (cost > 0)
        {
            long balance = role.Game.Currencies.FirstOrDefault(value => value.Type == GuildHelper.ImpeachCurrency)?.Amount ?? 0;
            if (balance < cost)
                throw new GameplayException("灵符不足。");
            await CommitGameplayAsync(session, candidate =>
            {
                RewardHelper.Consume(candidate, config, [new RewardInfo(0, GuildHelper.ImpeachCurrency, cost)]);
            });
        }
        GuildImpeachResult result;
        try
        {
            HashSet<long> onlineIds = snapshot.Members.Where(value => IsGuildActorOnline(value.ActorId))
                .Select(value => value.ActorId).ToHashSet();
            await store.Gate.WaitAsync();
            try
            {
                result = store.Impeach(snapshot.Guild.GuildId, role.ActorId, nowUnix, requiredSeconds, onlineIds);
            }
            finally { store.Gate.Release(); }
        }
        catch (Exception)
        {
            if (cost > 0)
            {
                try
                {
                    await CommitGameplayAsync(session, candidate =>
                        RewardHelper.Apply(candidate, config, [new RewardInfo(0, GuildHelper.ImpeachCurrency, cost)]));
                }
                catch (Exception) { }
            }
            throw;
        }
        GuildManageHistory.Add(result.GuildId, GuildManageHistory.TypeImpeach, 0, 0, 0, result.Name, "",
            nowUnix, GuildHelper.ManageHistoryLimit);
        await BroadcastGuildOfficeChangeAsync(result.NotifyAccountIds,
            [(result.ActorId, 6), (result.OldActorId, result.OldOffice)], 2);
        UIMessage.SendLogger($"行会弹劾成功：行会 {result.GuildId} [{result.OldName}] → [{result.Name}]");
    }

    /// <summary>向在线同会成员依次广播 S37/9 职位帧（禅让/弹劾为两帧：新帮主→6、原帮主→互换职位），随后推 S37/12(refreshKind)。</summary>
    private async Task BroadcastGuildOfficeChangeAsync(IEnumerable<int> accountIds,
        IReadOnlyList<(long ActorId, int Office)> changes, byte refreshKind)
    {
        List<byte[]> payloads = [];
        foreach ((long actorId, int office) in changes)
        {
            using GameByteWriter writer = new();
            writer.Double(actorId);
            writer.Byte((byte)office);
            payloads.Add(writer.ToArray());
        }
        foreach (int accountId in accountIds)
        {
            if (accountId <= 0 || !accounts.TryGetValue(accountId, out ClientSession? target) ||
                !target.Ready || target.Superseded) continue;
            foreach (byte[] payload in payloads)
                await SendAsync(target, GuildSystem, 9, payload);
            await SendGuildUpdateAsync(accountId, refreshKind);
        }
    }

    /// <summary>当前 Unix 秒（截断到 int；2026 年时间戳符合 int32 范围）。</summary>
    private static int GuildNowUnix() => checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    /// <summary>
    /// 按当前在线会话集合归一化角色所在行会成员 DownTime 并同步在线成员/申请者的真实角色快照
    /// （战力 Power=RoleAttrHelper.GetPower、等级、转生、地图、转职），返回最新成员投影；直接读取不推送。
    /// </summary>
    private async Task<GuildActorSnapshot?> NormalizeGuildPresenceAsync(RoleInfo role)
    {
        GuildPublicState store = GuildHelper.PublicState(config);
        GuildActorSnapshot? snapshot = store.SnapshotOfActor(role.ActorId);
        if (snapshot is null)
            return null;
        HashSet<long> onlineIds = snapshot.Members.Where(value => IsGuildActorOnline(value.ActorId))
            .Select(value => value.ActorId).ToHashSet();
        onlineIds.Add(role.ActorId);
        GuildActorStats[] onlineStats = CollectOnlineGuildStats(snapshot, role);
        GuildPresenceResult result;
        await store.Gate.WaitAsync();
        try
        {
            result = store.SyncActorStats(snapshot.Guild.GuildId, onlineStats, onlineIds, GuildNowUnix());
        }
        finally { store.Gate.Release(); }
        return result.Changed ? store.SnapshotOfActor(role.ActorId) : snapshot;
    }

    /// <summary>采集当前在线同会成员与当前请求角色的最新真实角色快照（用于行会成员/申请列表战力与身份同步）。</summary>
    /// <param name="snapshot">当前行会投影。</param>
    /// <param name="current">当前请求角色（确保包含在结果内）。</param>
    /// <returns>在线角色快照数组（按 ActorId 去重）。</returns>
    private GuildActorStats[] CollectOnlineGuildStats(GuildActorSnapshot snapshot, RoleInfo current)
    {
        HashSet<long> memberIds = snapshot.Members.Select(value => value.ActorId).ToHashSet();
        Dictionary<long, GuildActorStats> result = new();
        foreach (ClientSession session in accounts.Values)
        {
            if (session is null || session.ActorId <= 0 || !session.Ready || session.Superseded || session.IsOfflineRobot)
                continue;
            long actorId = session.ActorId;
            if (actorId != current.ActorId && !memberIds.Contains(actorId))
                continue;
            RoleInfo? role;
            try { role = roles.Get(session); }
            catch { continue; }
            if (role is null || role.ActorId != actorId)
                continue;
            result[actorId] = BuildGuildActorStats(role);
        }
        if (!result.ContainsKey(current.ActorId))
            result[current.ActorId] = BuildGuildActorStats(current);
        return result.Values.ToArray();
    }

    /// <summary>构造行会公共表所需的角色快照；Power 与客户端 iSubRoles.getAtk 同为职业攻击上限。</summary>
    /// <param name="role">角色存档快照。</param>
    /// <returns>行会成员/申请同步快照。</returns>
    private static GuildActorStats BuildGuildActorStats(RoleInfo role) => new()
    {
        ActorId = role.ActorId,
        Power = RoleAttrHelper.GetPower(role),
        Lv = role.Level + role.Game.ExtraLevel,
        ZsLevel = role.Game.RebirthLevel + role.Game.ExtraRebirthLevel,
        LocationFbId = role.MapId,
        JobInherit = role.Game.SubJob,
        Job = role.Job,
        Sex = role.Sex
    };

    /// <summary>成员上线/断线时写入行会公共成员 DownTime（上线 0、离线当前 Unix 秒）并在变化时推同会在线成员 S37/12(3) 刷新成员列表。</summary>
    /// <param name="session">触发同步的会话（离线时已 Ready=false）。</param>
    /// <param name="actorId">角色标识。</param>
    /// <param name="online">true 上线、false 断线离线。</param>
    private async Task SyncGuildMemberPresenceAsync(ClientSession session, long actorId, bool online)
    {
        if (stopping || actorId <= 0 || (online && session.IsOfflineRobot))
            return;
        GuildPublicState store = GuildHelper.PublicState(config);
        GuildActorSnapshot? snapshot = store.SnapshotOfActor(actorId);
        if (snapshot is null)
            return;
        GuildActorStats? stats = null;
        try
        {
            RoleInfo role = roles.Get(session);
            if (role is not null && role.ActorId == actorId)
                stats = BuildGuildActorStats(role);
        }
        catch { /* 角色缓存不可用时退回仅同步在线状态。 */ }
        GuildPresenceResult result;
        await store.Gate.WaitAsync();
        try
        {
            if (stats is not null)
            {
                HashSet<long> onlineIds = snapshot.Members
                    .Where(value => value.ActorId != actorId && IsGuildActorOnline(value.ActorId))
                    .Select(value => value.ActorId).ToHashSet();
                if (online)
                    onlineIds.Add(actorId);
                result = store.SyncActorStats(snapshot.Guild.GuildId, [stats], onlineIds, GuildNowUnix());
            }
            else
                result = store.SetPresence(snapshot.Guild.GuildId, actorId, online, GuildNowUnix());
        }
        finally { store.Gate.Release(); }
        if (!result.Changed)
            return;
        foreach (int accountId in result.NotifyAccountIds)
        {
            if (accountId <= 0 || accountId == snapshot.Self.AccountId)
                continue;
            try { await SendGuildUpdateAsync(accountId, 3); }
            catch (Exception error)
            {
                UIMessage.SendLogger($"行会在线状态刷新的接收方已断开：{accountId}，{error.GetType().Name}");
            }
        }
    }

    /// <summary>处理 C37/31 行会改名：string name；仅帮主可操作，按本地命名规则校验（≤6字、无空白/控制/过滤字符/emoji）、重名与同名检查，扣除 GuildConfig.guildNameCost（道具 270009×1），成功后广播 S37/57 并推同会 S37/12(2) 刷新完整包。</summary>
    private async Task ChangeGuildNameAsync(ClientSession session, byte[] body)
    {
        if (body.Length < 3)
            throw new InvalidDataException("行会改名请求长度无效。");
        int byteLength = BinaryPrimitives.ReadUInt16LittleEndian(body);
        if (byteLength > GuildHelper.NameMaxLength * 3)
            throw new GameplayException($"行会名称不能超过 {GuildHelper.NameMaxLength} 个字。");
        if (body.Length != 2 + byteLength + 1 || body[2 + byteLength] != 0)
            throw new InvalidDataException("行会名称字符串编码无效。");
        string name;
        try
        {
            name = new UTF8Encoding(false, true).GetString(body, 2, byteLength);
        }
        catch (DecoderFallbackException)
        {
            throw new GameplayException("行会名称编码无效。");
        }
        if (!GuildHelper.ValidateName(name, out string nameError))
            throw new GameplayException(nameError);
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        GuildPublicState store = GuildHelper.PublicState(config);
        GuildActorSnapshot? snapshot = store.SnapshotOfActor(role.ActorId);
        if (snapshot is null)
            throw new GameplayException("您尚未加入行会。");
        if (snapshot.Self.Office < 6)
            throw new GameplayException("仅会长可更改行会名称！");
        if (string.Equals(snapshot.Guild.Name, name, StringComparison.Ordinal))
            throw new GameplayException("新行会名称与当前行会名称相同。");
        if (store.NameTakenByOtherGuild(snapshot.Guild.GuildId, name))
            throw new GameplayException("该行会名称已存在。");
        if (!GuildHelper.TryNameCost(config, out RewardInfo[] costs))
            throw new GameplayException("行会改名配置无效。");
        // 先在角色事务内扣除改名卡（数量不足在保存前放弃），再在公共 Gate 内改名；公共改名失败时退还本次成本。
        await CommitGameplayAsync(session, candidate =>
        {
            RewardHelper.Consume(candidate, config, costs);
        });
        GuildNameResult result;
        try
        {
            await store.Gate.WaitAsync();
            try
            {
                result = store.ChangeName(snapshot.Guild.GuildId, role.ActorId, name);
            }
            finally { store.Gate.Release(); }
        }
        catch (Exception)
        {
            try
            {
                await CommitGameplayAsync(session, candidate => RewardHelper.Apply(candidate, config, costs));
            }
            catch (Exception) { }
            throw;
        }
        using GameByteWriter writer = new();
        GuildHelper.WriteGuildNameUpdate(writer, result.GuildId, result.Name);
        byte[] payload = writer.ToArray();
        foreach (ClientSession online in accounts.Values.Where(value => value.Ready && !value.Superseded).ToArray())
        {
            try { await SendAsync(online, GuildSystem, 57, payload); }
            catch (Exception) { }
        }
        foreach (int accountId in result.NotifyAccountIds)
            await SendGuildUpdateAsync(accountId, 2);
    }

    /// <summary>处理 C37/14 行会公告：string notice；仅副帮主/帮主可修改，校验 200 字符与控制字符，成功回 S37/14(0+notice) 并推同会 S37/12(2) 刷新完整包。</summary>
    private async Task ChangeGuildNoticeAsync(ClientSession session, byte[] body)
    {
        if (body.Length < 3)
            throw new InvalidDataException("行会公告请求长度无效。");
        int byteLength = BinaryPrimitives.ReadUInt16LittleEndian(body);
        if (byteLength > GuildHelper.NoticeMaxLength * 3)
            throw new GameplayException($"行会公告长度不能超过 {GuildHelper.NoticeMaxLength} 个字符。");
        if (body.Length != 2 + byteLength + 1 || body[2 + byteLength] != 0)
            throw new InvalidDataException("行会公告字符串编码无效。");
        string notice;
        try
        {
            notice = new UTF8Encoding(false, true).GetString(body, 2, byteLength);
        }
        catch (DecoderFallbackException)
        {
            throw new GameplayException("行会公告编码无效。");
        }
        if (notice.Length > GuildHelper.NoticeMaxLength)
            throw new GameplayException($"行会公告长度不能超过 {GuildHelper.NoticeMaxLength} 个字符。");
        if (notice.Any(char.IsControl))
            throw new GameplayException("行会公告包含无效字符。");
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        GuildPublicState store = GuildHelper.PublicState(config);
        GuildActorSnapshot? snapshot = store.SnapshotOfActor(role.ActorId);
        if (snapshot is null)
            throw new GameplayException("您尚未加入行会。");
        GuildNoticeResult result;
        await store.Gate.WaitAsync();
        try
        {
            result = store.ChangeNotice(snapshot.Guild.GuildId, role.ActorId, notice);
        }
        finally { store.Gate.Release(); }
        using GameByteWriter writer = new();
        writer.Byte(0);
        writer.String(result.Notice);
        await SendAsync(session, GuildSystem, 14, writer.ToArray());
        foreach (int accountId in result.NotifyAccountIds)
            await SendGuildUpdateAsync(accountId, 2);
    }

    /// <summary>处理 C37/11 移出行会成员：double roleId，仅副帮主/帮主可操作。</summary>
    private async Task KickGuildMemberAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("移出行会成员请求长度无效。");
        long targetActorId = ReadGuildId(body, 0);
        if (targetActorId <= 0)
            throw new GameplayException("目标角色编号无效。");
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        GuildPublicState store = GuildHelper.PublicState(config);
        GuildActorSnapshot? snapshot = store.SnapshotOfActor(role.ActorId);
        if (snapshot is null)
            throw new GameplayException("您尚未加入行会。");
        GuildKickResult result;
        await store.Gate.WaitAsync();
        try
        {
            result = store.Kick(snapshot.Guild.GuildId, role.ActorId, targetActorId);
        }
        finally { store.Gate.Release(); }
        GuildManageHistory.Add(result.GuildId, GuildManageHistory.TypeLeave, 0, 0, 0, result.Name, "",
            checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds()), GuildHelper.ManageHistoryLimit);
        await SendGuildQuitAsync(result.AccountId, result.ActorId);
        await SendGuildUpdateAsync(session.AccountId, 2);
    }

    /// <summary>处理 C37/13 行会捐献：int 档位索引；校验每日次数，扣角色货币并发放行会贡献，再更新公共成员贡献与行会资金。</summary>
    private async Task DonateGuildAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("行会捐献请求长度无效。");
        int index = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (!GuildHelper.TryDonateRow(config, index, out RewardInfo[] donateItems, out int dayCount,
                out RewardInfo[] awardContri, out int awardFund, out _))
            throw new GameplayException("行会捐献档位不存在。");
        RoleInfo role = await SyncRoleGuildAsync(session);
        GuildPublicState store = GuildHelper.PublicState(config);
        GuildActorSnapshot? snapshot = store.SnapshotOfActor(role.ActorId);
        if (snapshot is null)
            throw new GameplayException("您尚未加入行会。");
        if (GuildHelper.TodayDonateUsed(role, index) >= dayCount)
            throw new GameplayException("今日捐献次数已用完。");
        int today = GuildHelper.TodayDonateDay();
        RoleInfo updated = await CommitGameplayAsync(session, candidate =>
        {
            int currentUsed = GuildHelper.TodayDonateUsed(candidate, index);
            if (currentUsed >= dayCount)
                throw new GameplayException("今日捐献次数已用完。");
            RewardHelper.Consume(candidate, config, donateItems);
            RewardHelper.Apply(candidate, config, awardContri);
            if (!candidate.Game.Counters.TryGetValue(GuildHelper.DonateDayCounter, out int storedDay) || storedDay != today)
                foreach (int slot in GuildHelper.DonateIndexes(config))
                    candidate.Game.Counters[GuildHelper.DonateUsedKey(slot)] = 0;
            candidate.Game.Counters[GuildHelper.DonateDayCounter] = today;
            candidate.Game.Counters[GuildHelper.DonateUsedKey(index)] = currentUsed + 1;
            candidate.Game.Counters[GuildHelper.DonateNumCounter] = checked(GuildHelper.DonateNum(candidate) + 1);
        });
        int contribution = checked((int)Math.Min(int.MaxValue,
            awardContri.Where(item => item.Type == 0 && item.Id == 5).Sum(item => item.Count)));
        GuildDonateResult result;
        await store.Gate.WaitAsync();
        try
        {
            result = store.Donate(snapshot.Guild.GuildId, role.ActorId, contribution, awardFund);
        }
        finally { store.Gate.Release(); }
        GuildManageHistory.Add(snapshot.Guild.GuildId, GuildManageHistory.TypeDonate, donateItems[0].Id,
            checked((int)Math.Min(int.MaxValue, donateItems[0].Count)), 0, role.Name, "",
            checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds()), GuildHelper.ManageHistoryLimit);
        using GameByteWriter money = new();
        money.Int(result.Money);
        await SendAsync(session, GuildSystem, 13, money.ToArray());
        await SendGuildDonateStateAsync(session, updated);
        await SendMyGuildInfoAsync(session, updated);
        // 让客户端刷新行会资金/成员贡献完整包（客户端收到 S37/12(2) 重新发 C37/1）。
        await SendGuildUpdateAsync(session.AccountId, 2);
    }

    /// <summary>处理 C37/32 累计捐献奖励领取：int 档位索引，校验累计捐献次数与永久位图后发放奖励并回 S37/32 位图。</summary>
    private async Task ClaimGuildDonateRewardAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("累计捐献奖励请求长度无效。");
        int index = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (!GuildHelper.TryDonateRewardRow(config, index, out int required, out RewardInfo[] rewards))
            throw new GameplayException("累计捐献奖励档位不存在。");
        RoleInfo role = await SyncRoleGuildAsync(session);
        GuildPublicState store = GuildHelper.PublicState(config);
        GuildActorSnapshot? snapshot = store.SnapshotOfActor(role.ActorId);
        if (snapshot is null)
            throw new GameplayException("您尚未加入行会。");
        if (GuildHelper.DonateNum(role) < required)
            throw new GameplayException("累计捐献次数不足。");
        int bit = GuildHelper.DonateRewardBit(index);
        if ((GuildHelper.DonateRewardMask(role) & bit) != 0)
            throw new GameplayException("该累计捐献奖励已经领取。");
        int contribution = checked((int)Math.Min(int.MaxValue,
            rewards.Where(item => item.Type == 0 && item.Id == 5).Sum(item => item.Count)));
        RoleInfo updated = await CommitGameplayAsync(session, candidate =>
        {
            if (GuildHelper.DonateNum(candidate) < required)
                throw new GameplayException("累计捐献次数不足。");
            int mask = GuildHelper.DonateRewardMask(candidate);
            if ((mask & bit) != 0)
                throw new GameplayException("该累计捐献奖励已经领取。");
            RewardHelper.Apply(candidate, config, rewards);
            candidate.Game.Counters[GuildHelper.DonateRewardCounter] = mask | bit;
        });
        if (contribution > 0)
        {
            await store.Gate.WaitAsync();
            try
            {
                _ = store.Donate(snapshot.Guild.GuildId, role.ActorId, contribution, 0);
            }
            finally { store.Gate.Release(); }
        }
        using GameByteWriter writer = new();
        GuildHelper.WriteDonateRewardMask(writer, updated);
        await SendAsync(session, GuildSystem, 32, writer.ToArray());
        if (contribution > 0)
            await SendMyGuildInfoAsync(session, updated);
        await SendGuildUpdateAsync(session.AccountId, 2);
    }

    /// <summary>
    /// 处理 C37/60 行会宝库抽取：请求为 2 ints(type, index)（客户端 Guild.sendTreasury(type,index)：
    /// 点击追加未知格传 type=0,index=位置；大奖确认后传 type=1,index=-1）。
    /// 校验已入会、周六/周日开放（GuildConfig.guildActRewardTime）、参数、奖池（personalOpenDay/大厅等级）与未抽完；
    /// 预占一项未抽奖励后经角色事务扣除 2^treasuryTimes 个宝库密卷虚拟余额（Counters guild-treasury:seal；
    /// GuildConfig.guildActRewardItem=10059 在 ItemConfig 无定义，不进入背包）并发放奖励，
    /// 事务失败回滚预占；成功后向同会在线成员广播 S37/60 记录与 S37/61 次数（含抽奖者回显），抽中货币5 同步成员贡献。
    /// </summary>
    private async Task DrawGuildTreasuryAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("行会宝库抽取请求长度无效。");
        int type = BinaryPrimitives.ReadInt32LittleEndian(body);
        int index = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        if (type is not (0 or 1))
            throw new GameplayException("行会宝库抽取类型无效。");
        RoleInfo role = await SyncRoleGuildAsync(session);
        GuildPublicState store = GuildHelper.PublicState(config);
        GuildActorSnapshot? snapshot = store.SnapshotOfActor(role.ActorId);
        if (snapshot is null || snapshot.Guild.GuildId <= 0)
            throw new GameplayException("您尚未加入行会。");
        DateTimeOffset now = ImperiumBattlePassHelper.Now();
        if (!GuildTreasuryHelper.IsRewardWeekday(config, now))
            throw new GameplayException("行会宝库仅在周六、周日开放抽取。");
        GuildTreasuryHelper.Pool? pool = GuildTreasuryHelper.SelectPool(config, role.PersonalOpenDay, snapshot.Guild.HallLevel);
        if (pool is null)
            throw new GameplayException("行会宝库奖池尚未开放。");
        if (type == 0 && (index < 1 || index > pool.Items.Length + 1) || type == 1 && index != -1)
            throw new GameplayException("行会宝库抽奖参数无效。");
        int rewardItemId = GuildTreasuryHelper.RewardItemId(config);
        string weekKey = GuildTreasuryHelper.WeekKey(now);
        if (!GuildTreasuryStore.TryDraw(snapshot.Guild.GuildId, weekKey, pool, role.ActorId, role.Name,
                out GuildTreasuryHelper.PoolItem picked, out int costTimes, out long cost, out string error))
            throw new GameplayException(error);
        int contribution = picked.Type == 0 && picked.Id == 5 ? picked.Count : 0;
        RoleInfo updated;
        try
        {
            updated = await CommitGameplayAsync(session, candidate =>
            {
                long balance = GuildTreasuryHelper.SealBalance(candidate);
                if (balance < cost)
                    throw new GameplayException("宝库密卷不足。");
                candidate.Game.Counters[GuildTreasuryHelper.SealCounter] = checked((int)(balance - cost));
                RewardHelper.Apply(candidate, config, [new RewardInfo(picked.Type, picked.Id, picked.Count)]);
            });
        }
        catch
        {
            GuildTreasuryStore.RollbackDraw(snapshot.Guild.GuildId, weekKey, role.ActorId, picked.Id);
            throw;
        }
        if (contribution > 0)
        {
            await store.Gate.WaitAsync();
            try
            {
                _ = store.Donate(snapshot.Guild.GuildId, role.ActorId, contribution, 0);
            }
            finally { store.Gate.Release(); }
        }
        UIMessage.SendLogger(
            $"行会宝库抽取：行会{snapshot.Guild.GuildId} 角色{role.ActorId} 第{costTimes + 1}次 消耗{rewardItemId}×{cost} " +
            $"抽中 type{picked.Type}/id{picked.Id}×{picked.Count}，本周次数 {costTimes}→{costTimes + 1}。");
        await BroadcastGuildTreasuryAsync(snapshot.Guild.GuildId, weekKey);
        if (contribution > 0)
        {
            await SendMyGuildInfoAsync(session, updated);
            await SendGuildUpdateAsync(session.AccountId, 2);
        }
    }

    /// <summary>向同会在线成员广播 S37/60 本周已抽记录全量与 S37/61 本周已抽次数（单接收方断线不影响其余成员）。</summary>
    /// <param name="guildId">行会编号。</param>
    /// <param name="weekKey">当前业务周键。</param>
    private async Task BroadcastGuildTreasuryAsync(long guildId, string weekKey)
    {
        (GuildTreasuryRecord[] records, int times) = GuildTreasuryStore.Snapshot(guildId, weekKey);
        byte[] dataPayload;
        using (GameByteWriter data = new())
        {
            GuildTreasuryHelper.WriteTreasureData(data, records);
            dataPayload = data.ToArray();
        }
        byte[] timesPayload;
        using (GameByteWriter timesWriter = new())
        {
            timesWriter.Int(times);
            timesPayload = timesWriter.ToArray();
        }
        foreach (ClientSession recipient in GuildChatRecipients(guildId))
        {
            try
            {
                await SendAsync(recipient, GuildSystem, 60, dataPayload);
                await SendAsync(recipient, GuildSystem, 61, timesPayload);
            }
            catch (Exception exception) when (exception is WebSocketException or OperationCanceledException or IOException)
            {
                UIMessage.SendLogger($"行会宝库广播接收方未送达：{recipient.ActorId}，{exception.GetType().Name}");
            }
        }
    }

    /// <summary>
    /// 处理 C37/62 领取每日宝库密卷（Guild.sendGetFare → sendBaseProto(62) 空包）：
    /// 无行会仅回 S37/62(0,0)；每日一次（GuilDailyRewardConfig[fareJob].cnt=1），职位档位按当日快照，
    /// 事务内把配置 item 中的宝库密卷 10059 数量（成员1/精英1/堂主2/护法2/长老2/副会长3/会长4）累加到角色
    /// Counters guild-treasury:seal 虚拟余额（ItemConfig 无 10059 定义，不进入背包），并写
    /// guild-treasury:fare-day / fare-job / fare-job-day；成功回 S37/62(0,fareJob)；今日已领拒绝「今日宝库密卷已领取。」。
    /// </summary>
    private async Task ClaimGuildDailyFareAsync(ClientSession session, byte[] body)
    {
        RequireEmpty(body);
        RoleInfo role = await SyncRoleGuildAsync(session);
        GuildActorSnapshot? snapshot = GuildHelper.PublicState(config).SnapshotOfActor(role.ActorId);
        if (snapshot is null || snapshot.Guild.GuildId <= 0)
        {
            using GameByteWriter none = new();
            GuildTreasuryHelper.WriteFareTimes(none, 0, 0);
            await SendAsync(session, GuildSystem, 62, none.ToArray());
            return;
        }
        DateTimeOffset now = ImperiumBattlePassHelper.Now();
        int today = GuildTreasuryHelper.BusinessDay(now);
        if (GuildTreasuryHelper.FareTimes(role, now) <= 0)
            throw new GameplayException("今日宝库密卷已领取。");
        int job = snapshot.Self.Office is >= 0 and <= 6 ? snapshot.Self.Office : 0;
        if (!GuildTreasuryHelper.TryDailyRow(config, job, out GuildTreasuryHelper.DailyRow row))
            throw new GameplayException("宝库密卷配置不存在。");
        int seals = GuildTreasuryHelper.DailySealCount(config, row);
        if (seals <= 0)
            throw new GameplayException("宝库密卷配置不存在。");
        await CommitGameplayAsync(session, candidate =>
        {
            if (GuildTreasuryHelper.FareTimes(candidate, now) <= 0)
                throw new GameplayException("今日宝库密卷已领取。");
            long balance = GuildTreasuryHelper.SealBalance(candidate);
            if (balance + seals > int.MaxValue)
                throw new GameplayException("宝库密卷数量超出范围。");
            candidate.Game.Counters[GuildTreasuryHelper.SealCounter] = checked((int)(balance + seals));
            candidate.Game.Counters[GuildTreasuryHelper.FareDayCounter] = today;
            candidate.Game.Counters[GuildTreasuryHelper.FareJobCounter] = job;
            candidate.Game.Counters[GuildTreasuryHelper.FareJobDayCounter] = today;
        });
        UIMessage.SendLogger(
            $"行会宝库密卷领取：行会{snapshot.Guild.GuildId} 角色{role.ActorId} 职位{job}({GuildHelper.OfficeNames[job]}) " +
            $"增加宝库密卷 {seals} 个（guild-treasury:seal），今日 fareTimes=0。");
        using GameByteWriter fare = new();
        GuildTreasuryHelper.WriteFareTimes(fare, 0, job);
        await SendAsync(session, GuildSystem, 62, fare.ToArray());
    }

    /// <summary>响应 C37/15 行会技能信息：3 条技能等级 + 空属性段。</summary>
    private async Task QueryGuildSkillAsync(ClientSession session, byte[] body)
    {
        RequireEmpty(body);
        RoleInfo role = roles.Get(session);
        GuildActorSnapshot? snapshot = GuildHelper.PublicState(config).SnapshotOfActor(role.ActorId);
        using GameByteWriter writer = new();
        GuildHelper.WriteSkillInfo(writer, snapshot);
        await SendAsync(session, GuildSystem, 15, writer.ToArray());
    }

    /// <summary>处理 C37/16 学习行会技能：unsignedShort index，校验练功房上限/贡献/货币后升级并回 S37/16。</summary>
    private async Task LearnGuildSkillAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 2)
            throw new InvalidDataException("学习行会技能请求长度无效。");
        int index = BinaryPrimitives.ReadUInt16LittleEndian(body);
        if (index is < 1 or > 3)
            throw new GameplayException("行会技能编号无效。");
        RoleInfo role = await SyncRoleGuildAsync(session);
        GuildPublicState store = GuildHelper.PublicState(config);
        GuildActorSnapshot? snapshot = store.SnapshotOfActor(role.ActorId);
        if (snapshot is null)
            throw new GameplayException("您尚未加入行会。");
        int currentLevel = snapshot.Skills.FirstOrDefault(value => value.Index == index)?.Level ?? 0;
        int cap = GuildHelper.CommonSkillCap(config, snapshot.Guild.StudyLevel);
        if (currentLevel >= cap)
            throw new GameplayException("行会技能已达当前练功房等级上限。");
        int nextLevel = currentLevel + 1;
        if (!GuildHelper.TrySkillRow(config, index, nextLevel, out int contribute,
                out int costType, out int costId, out int costCount))
            throw new GameplayException("行会技能配置不存在。");
        if (snapshot.Self.Contribution < contribute)
            throw new GameplayException("行会贡献不足。");
        // 先扣角色货币并保存，再发布公共技能等级；角色保存失败不会升级。
        await CommitGameplayAsync(session, candidate =>
        {
            if (costCount > 0)
                RewardHelper.Consume(candidate, config, [new RewardInfo(costType, costId, costCount)]);
        });
        int level;
        await store.Gate.WaitAsync();
        try
        {
            level = store.SetSkillLevel(snapshot.Guild.GuildId, index, nextLevel);
        }
        finally { store.Gate.Release(); }
        using GameByteWriter writer = new();
        writer.Int(index);
        writer.Int(level);
        await SendAsync(session, GuildSystem, 16, writer.ToArray());
    }

    /// <summary>处理 C37/17 升级行会建筑：byte building，校验权限/资金/等级后扣行会资金并回 S37/17。</summary>
    private async Task UpgradeGuildBuildingAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 1)
            throw new InvalidDataException("升级行会建筑请求长度无效。");
        int building = body[0];
        if (building is < 1 or > 4)
            throw new GameplayException("行会建筑编号无效。");
        RoleInfo role = await SyncRoleGuildAsync(session);
        GuildPublicState store = GuildHelper.PublicState(config);
        GuildActorSnapshot? snapshot = store.SnapshotOfActor(role.ActorId);
        if (snapshot is null)
            throw new GameplayException("您尚未加入行会。");
        if (snapshot.Self.Office < 5)
            throw new GameplayException("只有副帮主或帮主可以升级行会建筑。");
        int current = GuildPublicState.BuildingLevel(snapshot.Guild, building);
        int maxHall = GuildHelper.BuildingMaxLevel(config, 1);
        if (building == 1 && current >= maxHall)
            throw new GameplayException("行会管理大厅已满级。");
        if (building != 1 && current >= snapshot.Guild.HallLevel)
            throw new GameplayException("其他建筑等级不能超过管理大厅。");
        int upFund = GuildHelper.BuildingUpFund(config, building, current + 1);
        if (upFund < 0)
            throw new GameplayException("行会建筑已达最高等级。");
        GuildBuildingResult result;
        await store.Gate.WaitAsync();
        try
        {
            result = store.UpgradeBuilding(snapshot.Guild.GuildId, role.ActorId, building, upFund, maxHall);
        }
        finally { store.Gate.Release(); }
        GuildManageHistory.Add(snapshot.Guild.GuildId, GuildManageHistory.TypeBuilding, building, result.Level, 0,
            role.Name, "", checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds()), GuildHelper.ManageHistoryLimit);
        using GameByteWriter writer = new();
        writer.Byte((byte)result.Building);
        writer.Byte((byte)Math.Clamp(result.Level, 0, 255));
        await SendAsync(session, GuildSystem, 17, writer.ToArray());
        // 让客户端刷新行会资金与建筑等级。
        await SendGuildUpdateAsync(session.AccountId, 2);
    }

    /// <summary>响应 C37/25 我的行会信息。</summary>
    private async Task QueryMyGuildInfoAsync(ClientSession session, byte[] body)
    {
        RequireEmpty(body);
        RoleInfo role = roles.Get(session);
        await SendMyGuildInfoAsync(session, role);
    }

    /// <summary>
    /// 处理 C37/26 行会频道发言：请求为两段 GameByteArray string（正文 + 客户端 msgSecCheck 结果）。
    /// 校验入会/等级/普通文本策略/独立发言冷却后写入本进程行会历史，并向同会在线就绪成员广播 S37/26
    /// （含发送者回显；客户端 Guild.sendMsg 不本地插入，依赖回显展示）。
    /// </summary>
    private async Task SendGuildChatAsync(ClientSession session, byte[] body)
    {
        if (body.Length is < 6 or > 4096)
            throw new InvalidDataException("行会聊天消息长度无效。");
        int offset = 0;
        string content = ReadChatString(body, ref offset).Trim();
        string audit = ReadChatString(body, ref offset);
        if (offset != body.Length || audit.Length > 32)
            throw new InvalidDataException("行会聊天消息附加字段无效。");
        if (content.Length is < 1 or > GuildHelper.ChatMaxLength || content.Any(char.IsControl) ||
            content.IndexOfAny(['|', '<', '>']) >= 0 || content.Contains("$C", StringComparison.Ordinal) ||
            content.Contains("&E:", StringComparison.Ordinal) || content.Contains("&T:", StringComparison.Ordinal))
            throw new GameplayException($"请输入 1 至 {GuildHelper.ChatMaxLength} 字的普通聊天内容。");
        RoleInfo role = await SyncRoleGuildAsync(session);
        GuildActorSnapshot? snapshot = GuildHelper.PublicState(config).SnapshotOfActor(role.ActorId);
        if (snapshot is null || snapshot.Guild.GuildId <= 0)
            throw new GameplayException("您尚未加入行会。");
        int minLevel = GuildHelper.ChatLevel(config);
        if (role.Level < minLevel)
            throw new GameplayException($"行会频道需要角色达到 {minLevel} 级。");
        ChatSendState state = guildChatSendStates.GetValue(session, _ => new());
        long now = Environment.TickCount64;
        long interval = GuildHelper.ChatCooldownSeconds(config) * 1000L;
        if (state.LastAt != 0 && now - state.LastAt < interval)
            throw new GameplayException("发言过快，请稍后再试。");
        int limit = GuildHelper.ChatHistoryLimit(config);
        int unix = checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        GuildChatMessage message = GuildChatHistory.Add(snapshot.Guild, snapshot.Self, content, unix, limit);
        state.LastAt = now;
        using GameByteWriter writer = new();
        GuildHelper.WriteGuildChatMessage(writer, message, settings.ServerName);
        byte[] payload = writer.ToArray();
        ClientSession[] recipients = GuildChatRecipients(snapshot.Guild.GuildId);
        foreach (ClientSession recipient in recipients)
            await TrySendGuildMessageAsync(recipient, payload);
        UIMessage.SendLogger(
            $"行会频道发言：行会{snapshot.Guild.GuildId} 角色{role.ActorId} 发送 {content.Length} 字，" +
            $"广播给 {recipients.Length} 名在线成员。");
    }

    /// <summary>响应 C37/27 行会聊天历史：登录 initLogin 自动请求；有行会返回最近 chatListLimit 条，无行会返回空列表。</summary>
    private async Task QueryGuildChatAsync(ClientSession session, byte[] body)
    {
        RequireEmpty(body);
        RoleInfo role = await SyncRoleGuildAsync(session);
        GuildActorSnapshot? snapshot = GuildHelper.PublicState(config).SnapshotOfActor(role.ActorId);
        GuildChatMessage[] messages = snapshot is null || snapshot.Guild.GuildId <= 0
            ? []
            : GuildChatHistory.Recent(snapshot.Guild.GuildId, GuildHelper.ChatHistoryLimit(config));
        using GameByteWriter writer = new();
        writer.Int(messages.Length);
        foreach (GuildChatMessage message in messages)
            GuildHelper.WriteGuildChatMessage(writer, message, settings.ServerName);
        await SendAsync(session, GuildSystem, 27, writer.ToArray());
    }

    /// <summary>响应 C37/22 行会管理记录：客户端 Guild.sendManageList 空包请求；有行会返回本进程内存最近记录（旧→新），无行会返回 0 条不提示。</summary>
    private async Task QueryGuildManageAsync(ClientSession session, byte[] body)
    {
        RequireEmpty(body);
        RoleInfo role = await SyncRoleGuildAsync(session);
        GuildActorSnapshot? snapshot = GuildHelper.PublicState(config).SnapshotOfActor(role.ActorId);
        GuildManageRecord[] records = snapshot is null || snapshot.Guild.GuildId <= 0
            ? []
            : GuildManageHistory.Recent(snapshot.Guild.GuildId, GuildHelper.ManageHistoryLimit);
        using GameByteWriter writer = new();
        GuildHelper.WriteManageRecords(writer, records);
        await SendAsync(session, GuildSystem, 22, writer.ToArray());
    }

    /// <summary>响应 C37/19 行会任务查询（空包；客户端登录 GuildRedBagCC.initLogin 自动发送）：回 S37/19 9 条任务，
    /// 有行会时随后推 S37/69 当前行会红包全量与 S37/73 当前角色全部待发红包资格。</summary>
    private async Task QueryGuildTasksAsync(ClientSession session, byte[] body)
    {
        RequireEmpty(body);
        RoleInfo role = await SyncRoleGuildAsync(session);
        bool inGuild = role.Game.GuildId > 0;
        using (GameByteWriter tasks = new())
        {
            GuildTaskHelper.WriteTaskList(tasks, role, config, inGuild);
            await SendAsync(session, GuildSystem, 19, tasks.ToArray());
        }
        if (!inGuild)
            return;
        await SendGuildRedBagListAsync(session, role);
        foreach ((GuildTaskHelper.TaskRow row, int sendId) in GuildTaskHelper.PendingSends(role, config))
        {
            using GameByteWriter send = new();
            send.Int(sendId);
            send.Int(row.Id);
            await SendAsync(session, GuildSystem, 73, send.ToArray());
        }
    }

    /// <summary>发送 S37/69 行会红包全量：int count + 逐项 id + GuildRedBagData（isGot 按查看者是否已抢个性化）。</summary>
    private async Task SendGuildRedBagListAsync(ClientSession session, RoleInfo role)
    {
        List<GuildRedBagEntry> entries = GuildRedBagStore.Snapshot(role.Game.GuildId, GuildNowUnix());
        using GameByteWriter writer = new();
        writer.Int(entries.Count);
        foreach (GuildRedBagEntry entry in entries)
            WriteGuildRedBagEntry(writer, entry, role.ActorId);
        await SendAsync(session, GuildSystem, 69, writer.ToArray());
    }

    /// <summary>编码 S37/69 单个红包：int id + double belongId + string name + 9×int + int 记录数 + 记录(double roleId,string name,int cnt)。</summary>
    private static void WriteGuildRedBagEntry(GameByteWriter writer, GuildRedBagEntry entry, long viewerActorId)
    {
        writer.Int(entry.Id);
        writer.Double(entry.BelongActorId);
        writer.String(entry.BelongName);
        writer.Int(entry.Job);
        writer.Int(entry.Sex);
        writer.Int(entry.SubJob);
        writer.Int(entry.TaskId);
        writer.Int(entry.TotalNum);
        writer.Int(entry.RemainNum);
        writer.Int(entry.EndTime);
        writer.Int(entry.TotalMoney);
        writer.Int(entry.IsGotBy(viewerActorId) ? 1 : 0);
        GuildRedBagTake[] records = entry.SnapshotRecords();
        writer.Int(records.Length);
        foreach (GuildRedBagTake record in records)
        {
            writer.Double(record.RoleId);
            writer.String(record.Name);
            writer.Int(record.Cnt);
        }
    }

    /// <summary>处理 C37/21 行会任务领奖（int taskId）：校验任务已完成未领，写领取状态与待发红包资格，
    /// 回 S37/73(int sendId,int taskId) 并推 S37/20 任务更新（state=2）。</summary>
    private async Task ClaimGuildTaskAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("行会任务领奖请求长度无效。");
        int taskId = BinaryPrimitives.ReadInt32LittleEndian(body);
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        GuildTaskHelper.TaskRow claimed = null!;
        int sendId = 0;
        RoleInfo updated = await CommitGameplayAsync(session, candidate =>
        {
            (claimed, sendId) = GuildTaskHelper.ClaimTask(candidate, config, taskId);
        });
        using (GameByteWriter send = new())
        {
            send.Int(sendId);
            send.Int(claimed.Id);
            await SendAsync(session, GuildSystem, 73, send.ToArray());
        }
        using (GameByteWriter update = new())
        {
            GuildTaskHelper.WriteTaskUpdate(update, updated, config, claimed, true);
            await SendAsync(session, GuildSystem, 20, update.ToArray());
        }
    }

    /// <summary>处理 C37/69 发送行会红包（int sendId,int count）：消费待发红包资格，校验数量 redBagMin..redBagMax，
    /// 创建红包后回 S37/74 移除资格并向同会在线成员推送 S37/69 新红包。</summary>
    private async Task SendGuildRedBagAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("发送行会红包请求长度无效。");
        int sendId = BinaryPrimitives.ReadInt32LittleEndian(body);
        int count = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        GuildTaskHelper.TaskRow claimed = null!;
        RoleInfo updated = await CommitGameplayAsync(session, candidate =>
        {
            (claimed, _) = GuildTaskHelper.ConsumePendingSend(candidate, config, sendId);
            if (count <= 0 || count < claimed.RedBagMin || count > claimed.RedBagMax)
                throw new GameplayException("红包数量不符合行会任务配置。");
        });
        GuildRedBagEntry entry = GuildRedBagStore.Create(role.Game.GuildId, updated.ActorId, updated.Name,
            updated.Job, updated.Sex, updated.Game.SubJob, claimed, count, GuildNowUnix());
        using (GameByteWriter reduce = new())
        {
            reduce.Int(sendId);
            await SendAsync(session, GuildSystem, 74, reduce.ToArray());
        }
        foreach (ClientSession recipient in GuildChatRecipients(role.Game.GuildId))
        {
            try
            {
                using GameByteWriter writer = new();
                writer.Int(1);
                WriteGuildRedBagEntry(writer, entry, recipient.ActorId);
                await SendAsync(recipient, GuildSystem, 69, writer.ToArray());
            }
            catch (Exception error) when (error is WebSocketException or OperationCanceledException or IOException)
            {
                UIMessage.SendLogger($"行会红包推送接收方未送达：{recipient.ActorId}，{error.GetType().Name}");
            }
        }
    }

    /// <summary>处理 C37/70 抢行会红包（int id）：按 GuildRedBagStore 校验并分配金额，经角色事务发放任务货币（灵符），
    /// 成功后向同会在线成员广播 S37/70(int id,double roleId,string name,int cnt)。</summary>
    private async Task RobGuildRedBagAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("抢行会红包请求长度无效。");
        int redBagId = BinaryPrimitives.ReadInt32LittleEndian(body);
        RoleInfo role = await SyncRoleGuildAsync(session);
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        if (!GuildRedBagStore.TryTake(role.Game.GuildId, redBagId, role.ActorId, role.Name, GuildNowUnix(),
                out GuildRedBagTake take, out int currencyType, out int currencyId, out string error))
            throw new GameplayException(error);
        try
        {
            await CommitGameplayAsync(session, candidate =>
            {
                RewardHelper.Apply(candidate, config, [new RewardInfo(currencyType, currencyId, take.Cnt)]);
            });
        }
        catch
        {
            GuildRedBagStore.RollbackTake(role.Game.GuildId, redBagId, role.ActorId);
            throw;
        }
        foreach (ClientSession recipient in GuildChatRecipients(role.Game.GuildId))
        {
            try
            {
                using GameByteWriter writer = new();
                writer.Int(redBagId);
                writer.Double(take.RoleId);
                writer.String(take.Name);
                writer.Int(take.Cnt);
                await SendAsync(recipient, GuildSystem, 70, writer.ToArray());
            }
            catch (Exception exception) when (exception is WebSocketException or OperationCanceledException or IOException)
            {
                UIMessage.SendLogger($"行会抢红包广播接收方未送达：{recipient.ActorId}，{exception.GetType().Name}");
            }
        }
    }

    /// <summary>快照当前同会在线准确所有者会话，用于 S37/26 广播（跨会/未入会/未就绪/已接管连接不接收）。</summary>
    /// <param name="guildId">发言者所在行会编号。</param>
    /// <returns>可接收行会消息的连接数组。</returns>
    private ClientSession[] GuildChatRecipients(long guildId)
    {
        if (stopping)
            return [];
        List<ClientSession> recipients = [];
        GuildPublicState store = GuildHelper.PublicState(config);
        foreach (ClientSession candidate in accounts.Values)
        {
            if (!candidate.Ready || candidate.Superseded ||
                !connections.TryGetValue(candidate.Id, out ClientSession? active) || !ReferenceEquals(active, candidate))
                continue;
            GuildActorSnapshot? snapshot = store.SnapshotOfActor(candidate.ActorId);
            if (snapshot is not null && snapshot.Guild.GuildId == guildId)
                recipients.Add(candidate);
        }
        return [.. recipients];
    }

    /// <summary>独立投递一名行会消息接收方，单个断线不能中断其余成员的广播。</summary>
    /// <param name="recipient">目标当前连接。</param>
    /// <param name="payload">S37/26 完整正文。</param>
    private async Task TrySendGuildMessageAsync(ClientSession recipient, byte[] payload)
    {
        try
        {
            if (!recipient.Superseded)
                await SendAsync(recipient, GuildSystem, 26, payload);
        }
        catch (Exception error) when (error is WebSocketException or OperationCanceledException or IOException)
        {
            UIMessage.SendLogger($"行会聊天接收方已断开：{recipient.ActorId}，{error.GetType().Name}");
        }
    }

    /// <summary>读取小端 double 表示的角色/行会编号并校验为非负整数。</summary>
    /// <param name="body">请求正文。</param><param name="offset">起始偏移。</param>
    /// <returns>整数编号。</returns>
    private static long ReadGuildId(byte[] body, int offset)
    {
        double value = BinaryPrimitives.ReadDoubleLittleEndian(body.AsSpan(offset));
        if (double.IsNaN(value) || double.IsInfinity(value) || value < 0 || value > 9007199254740991d)
            throw new InvalidDataException("行会请求编号无效。");
        return (long)value;
    }
}
