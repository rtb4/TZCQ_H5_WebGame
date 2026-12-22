using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>行会37号系统的顺序二进制协议，正文布局逐条对照固定客户端Guild模块。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>进程内唯一行会目录，首次访问时从数据库装载。</summary>
    private readonly GuildStore guildStore = new();

    /// <summary>行会名称的客户端长度约束，与建会面板输入限制一致。</summary>
    private const int GuildNameMinLength = 2;

    /// <summary>行会名称的最大字符数。</summary>
    private const int GuildNameMaxLength = 8;

    /// <summary>注册行会请求；s2c子号与c2s不同，故不按序号成对登记。</summary>
    private void RegisterGuildHandlers()
    {
        RegisterEmpty(37, 1, HandleGuildInfoAsync);
        RegisterEmpty(37, 2, HandleGuildMembersAsync);
        RegisterBinary(37, 3, HandleGuildListAsync);
        RegisterBinary(37, 4, HandleGuildCreateAsync);
        RegisterEmpty(37, 5, HandleGuildQuitAsync);
        RegisterBinary(37, 6, HandleGuildApplyAsync);
        RegisterEmpty(37, 7, HandleGuildApplyListAsync);
        RegisterBinary(37, 8, HandleGuildProcessApplyAsync);
        RegisterBinary(37, 9, HandleGuildChangeOfficeAsync);
        RegisterEmpty(37, 10, HandleGuildDemiseAsync);
        RegisterBinary(37, 11, HandleGuildKickAsync);
        RegisterBinary(37, 14, HandleGuildNoticeAsync);
        RegisterEmpty(37, 15, HandleGuildSkillInfoAsync);
        RegisterEmpty(37, 19, HandleGuildTaskListAsync);
        RegisterEmpty(37, 25, HandleGuildMyInfoAsync);
        RegisterEmpty(37, 66, HandleGuildBuildCondAsync);
        RegisterGuildWarehouseHandlers();
        RegisterGuildRedBagHandlers();
    }

    /// <summary>读取小端double；长度不符时拒绝，不做宽松截断。</summary>
    /// <param name="body">请求正文。</param><param name="offset">起始偏移。</param>
    /// <returns>双精度数值。</returns>
    private static double ReadDouble(byte[] body, int offset)
    {
        if (body.Length < offset + 8)
            throw new InvalidDataException("行会请求缺少数值字段。");
        return BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(body.AsSpan(offset)));
    }

    /// <summary>读取行会名称并做长度校验。</summary>
    /// <param name="body">请求正文。</param>
    /// <param name="offset">名称长度字段的起始偏移。</param>
    /// <returns>去除首尾空白的合法名称。</returns>
    /// <remarks>
    /// 建会正文按客户端 GuildBuildPanel 的写入顺序排列：writeByte(档位) → writeString(名称) →
    /// writeInts(旗帜,配色,徽记)，而 GameByteArray.writeString 是 writeUTF + 结尾零字节。
    /// 因此名称长度在偏移1，正文在偏移3，结尾零字节之后再接三个整数。
    /// </remarks>
    private static string ReadGuildName(byte[] body, int offset)
    {
        if (body.Length < offset + 2)
            throw new InvalidDataException("行会请求缺少名称字段。");
        int length = BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(offset));
        if (length is 0 || body.Length < offset + 2 + length + 1)
            throw new InvalidDataException("行会名称长度无效。");
        string name = System.Text.Encoding.UTF8.GetString(body, offset + 2, length).Trim();
        if (name.Length < GuildNameMinLength || name.Length > GuildNameMaxLength)
            throw new InvalidDataException("行会名称长度必须在2到8个字之间。");
        return name;
    }

    /// <summary>刷新角色存档中的行会归属缓存，使其与公共行会记录一致。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>同步后的角色快照。</returns>
    private async Task<RoleInfo> SyncGuildMembershipAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        GuildRecord? guild = guildStore.ByRole(role.ActorId);
        if (guild is null)
        {
            if (role.Game.Guild.GuildId == 0)
                return role;
            return await CommitGameplayAsync(session, candidate =>
            {
                candidate.Game.Guild = new GuildMemberState();
            });
        }
        GuildMemberEntry? member = GuildStore.Snapshot(guild).FirstOrDefault(entry => entry.RoleId == role.ActorId);
        if (member is null)
            return role;
        if (role.Game.Guild.GuildId == guild.GuildId &&
            role.Game.Guild.Office == member.Office &&
            role.Game.Guild.GuildName == guild.Name)
            return role;
        return await CommitGameplayAsync(session, candidate =>
        {
            candidate.Game.Guild.GuildId = guild.GuildId;
            candidate.Game.Guild.GuildName = guild.Name;
            candidate.Game.Guild.Office = member.Office;
            candidate.Game.Guild.Contribution = member.Contribution;
            candidate.Game.Guild.CurContribution = member.CurContribution;
            candidate.Game.Guild.SevenContribution = member.SevenContribution;
        });
    }

    /// <summary>发送S37/1行会总览；未入会时只写一个零字节。</summary>
    /// <param name="session">当前会话。</param>
    /// <param name="role">权威角色快照。</param>
    /// <param name="guild">所属行会，未入会为null。</param>
    /// <returns>发送任务。</returns>
    private Task SendGuildInfoAsync(ClientSession session, RoleInfo role, GuildRecord? guild)
    {
        using GameByteWriter writer = new();
        if (guild is null)
        {
            writer.Byte(0);
            return SendAsync(session, 37, 1, writer.ToArray());
        }
        int[] levels = guild.BuildingLevels();
        List<GuildMemberEntry> members = GuildStore.Snapshot(guild);
        writer.Byte(1);
        writer.Double(guild.GuildId);
        writer.String(guild.Name);
        writer.Byte((byte)levels.Length);
        foreach (int level in levels)
            writer.Byte((byte)Math.Clamp(level, 0, 255));
        writer.Int((int)Math.Clamp(guild.Money, int.MinValue, int.MaxValue));
        writer.String(guild.Notice ?? "");
        // doAddGuildLimit：自动入会标记与属性门槛。
        writer.Byte((byte)Math.Clamp(guild.IsAuto, 0, 255));
        writer.Int(guild.AttrLimit);
        // postUpdateFire：篝火等级与经验值，当前未接入篝火玩法，保持零。
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Byte((byte)Math.Clamp(guild.FlagState, 0, 255));
        writer.Int(guild.FlagIndex);
        writer.Int(guild.ColorIndex);
        writer.Int(guild.LogoIndex);
        writer.String(guild.PresidentName ?? "");
        WriteSubRole(writer, role);
        return SendAsync(session, 37, 1, writer.ToArray());
    }

    /// <summary>写入SubRole：职业、性别、时装三件、翅膀标记与四件展示编号。</summary>
    /// <param name="writer">目标写入器。</param>
    /// <param name="role">角色快照。</param>
    private static void WriteSubRole(GameByteWriter writer, RoleInfo role)
    {
        writer.Byte((byte)Math.Clamp(role.Job, 0, 255));
        writer.Byte((byte)Math.Clamp(role.Sex, 0, 255));
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        // 客户端读到零时把wingLevel置为-1（未激活），与无翅膀角色一致。
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Byte(0);
    }

    /// <summary>处理S37/1请求：先按公共记录刷新归属，再下发总览。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleGuildInfoAsync(ClientSession session)
    {
        RoleInfo role = await SyncGuildMembershipAsync(session);
        GuildRecord? guild = guildStore.ByRole(role.ActorId);
        await SendGuildInfoAsync(session, role, guild);
        if (guild is null)
            return;
        await SendRedBagListAsync(session, role, guild);
        await SendRedBagSlotsAsync(session, role);
    }

    /// <summary>处理S37/2请求：按公共成员表下发成员列表。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleGuildMembersAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        GuildRecord? guild = guildStore.ByRole(role.ActorId);
        using GameByteWriter writer = new();
        if (guild is null)
        {
            writer.Int(0);
            await SendAsync(session, 37, 2, writer.ToArray());
            return;
        }
        Dictionary<long, RoleInfo> online = OnlineRoles();
        if (rolesSnapshot.Count == 0)
            await RefreshRolesSnapshotAsync();
        List<GuildMemberEntry> members = GuildStore.Snapshot(guild);
        writer.Int(members.Count);
        foreach (GuildMemberEntry member in members)
        {
            RoleInfo? detail = online.GetValueOrDefault(member.RoleId) ?? rolesSnapshot.GetValueOrDefault(member.RoleId);
            WriteMember(writer, member, detail, online.ContainsKey(member.RoleId));
        }
        await SendAsync(session, 37, 2, writer.ToArray());
    }

    /// <summary>写入GuildMemberInfo：角色编号、名称、战力、职位、职业性别与贡献，再补等级段。</summary>
    /// <param name="writer">目标写入器。</param>
    /// <param name="member">成员条目。</param>
    /// <param name="detail">在线或已落库的角色明细，缺失时按零值。</param>
    /// <param name="isOnline">是否在线。</param>
    private static void WriteMember(GameByteWriter writer, GuildMemberEntry member, RoleInfo? detail, bool isOnline)
    {
        writer.Double(member.RoleId);
        writer.String(detail?.Name ?? member.Name ?? "");
        writer.Double(detail is null ? 0 : RoleAttrHelper.GetPower(detail));
        writer.Int(member.Office);
        writer.Int(detail?.Job ?? 0);
        writer.Int(detail?.Sex ?? 0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(member.Contribution);
        writer.Int(member.CurContribution);
        writer.Int(member.SevenContribution);
        writer.Int(isOnline ? 0 : 1);
        writer.Int(detail?.Level ?? 1);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
    }

    /// <summary>当前在线角色的编号集合，用于成员面板的在线标记。</summary>
    /// <returns>在线角色编号。</returns>
    private Dictionary<long, RoleInfo> OnlineRoles()
    {
        Dictionary<long, RoleInfo> online = [];
        foreach (ClientSession session in accounts.Values)
        {
            if (session.ActorId == 0 || session.Superseded)
                continue;
            try
            {
                RoleInfo role = roles.Get(session);
                online[role.ActorId] = role;
            }
            catch (Exception)
            {
                // 会话已进入退出流程时不参与在线集合，不阻断成员面板。
            }
        }
        return online;
    }

    /// <summary>最近一次全量角色快照，供成员与排行面板补齐离线角色明细。</summary>
    private Dictionary<long, RoleInfo> rolesSnapshot = [];

    /// <summary>刷新全量角色快照；失败时保留上一次结果而不是伪造空榜。</summary>
    /// <returns>刷新任务。</returns>
    private async Task RefreshRolesSnapshotAsync()
    {
        RoleInfo[] all = await ReadRankingRolesAsync();
        Dictionary<long, RoleInfo> map = [];
        foreach (RoleInfo role in all)
            map[role.ActorId] = role;
        foreach ((long actorId, RoleInfo role) in OnlineRoles())
            map[actorId] = role;
        rolesSnapshot = map;
    }

    /// <summary>处理S37/3请求：关键字为空时下发全部行会，否则按名称包含匹配。</summary>
    /// <param name="session">当前会话。</param><param name="body">关键字正文，可为空。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleGuildListAsync(ClientSession session, byte[] body)
    {
        // 成员表里已经有这个角色、但存档 Guild 归属还是0时，先把归属补齐并下发37/1，
        // 否则客户端会一直停在“推荐行会”列表，点“加入”又被当成已申请置灰。
        RoleInfo current = roles.Get(session);
        if (guildStore.ByRole(current.ActorId) is not null)
        {
            RoleInfo synced = await SyncGuildMembershipAsync(session);
            await SendGuildInfoAsync(session, synced, guildStore.ByRole(synced.ActorId));
        }
        string keyword = "";
        if (body.Length >= 2)
        {
            int length = BinaryPrimitives.ReadUInt16LittleEndian(body);
            if (length > 0 && body.Length >= 2 + length)
                keyword = System.Text.Encoding.UTF8.GetString(body, 2, length).Trim();
        }
        GuildRecord[] all = guildStore.All();
        GuildRecord[] filtered = keyword.Length == 0
            ? all
            : all.Where(guild => guild.Name.Contains(keyword, StringComparison.Ordinal)).ToArray();
        Dictionary<long, RoleInfo> online = OnlineRoles();
        using GameByteWriter writer = new();
        writer.Int(filtered.Length);
        foreach (GuildRecord guild in filtered)
        {
            int[] levels = guild.BuildingLevels();
            writer.Double(guild.GuildId);
            writer.Byte((byte)Math.Clamp(guild.Level, 0, 255));
            writer.Byte(0);
            writer.Int(GuildStore.Snapshot(guild).Count);
            writer.String(guild.Name);
            writer.String(guild.PresidentName ?? "");
            writer.Int(guild.LimitLevel);
            writer.Int(guild.IsAuto);
            writer.Int(guild.FlagIndex);
            writer.Int(guild.ColorIndex);
            writer.Int(guild.LogoIndex);
            writer.Int((int)Math.Clamp(guild.CreateTime, int.MinValue, int.MaxValue));
            RoleInfo? president = online.GetValueOrDefault(guild.PresidentRoleId);
            writer.Int(president is null ? 0 : (int)Math.Min(int.MaxValue, RoleAttrHelper.GetPower(president)));
            writer.Int(president is null ? 0 : 1);
            writer.Int(president?.Job ?? 0);
            writer.Int(0);
            _ = levels;
        }
        writer.Byte((byte)(keyword.Length == 0 ? 0 : 1));
        await SendAsync(session, 37, 3, writer.ToArray());
    }

    /// <summary>处理S37/4建会：校验名称、等级与归属后创建公共记录并同步角色归属。</summary>
    /// <param name="session">当前会话。</param><param name="body">图标字节、名称、三项整数。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleGuildCreateAsync(ClientSession session, byte[] body)
    {
        if (body.Length < 3)
            throw new InvalidDataException("建会请求长度无效。");
        // 首字节是建会档位（GuildCreateConfig 索引），随后是带长度前缀和结尾零的名称。
        int createLevel = body[0];
        string name = ReadGuildName(body, 1);
        int offset = 1 + 2 + BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(1)) + 1;
        // 尾部三个整数依次是旗帜、配色、徽记；不是入会等级/自动入会/属性门槛。
        int flagIndex = ReadTrailingInt(body, offset);
        int colorIndex = ReadTrailingInt(body, offset + 4);
        int logoIndex = ReadTrailingInt(body, offset + 8);
        RoleInfo role = roles.Get(session);
        int result = 0;
        if (role.Game.Guild.GuildId != 0 || guildStore.ByRole(role.ActorId) is not null)
            result = 3;
        else if (guildStore.NameTaken(name))
            result = 1;
        else if (role.Level < 1)
            result = 2;
        if (result != 0)
        {
            using GameByteWriter rejected = new();
            rejected.Byte((byte)result);
            await SendAsync(session, 37, 4, rejected.ToArray());
            return;
        }
        GuildRecord guild = guildStore.Create(role, name, Math.Max(1, createLevel), 0, 0,
            DateTimeOffset.UtcNow.ToUnixTimeSeconds(), flagIndex, colorIndex, logoIndex);
        RoleInfo updated = await CommitGameplayAsync(session, candidate =>
        {
            candidate.Game.Guild = new GuildMemberState
            {
                GuildId = guild.GuildId,
                GuildName = guild.Name,
                Office = GuildOffice.BangZhu
            };
        });
        using GameByteWriter writer = new();
        writer.Byte(0);
        writer.Double(guild.GuildId);
        await SendAsync(session, 37, 4, writer.ToArray());
        await SendGuildInfoAsync(session, updated, guild);
    }

    /// <summary>读取正文中固定位置的整数，缺失时按零处理。</summary>
    /// <param name="body">请求正文。</param><param name="offset">偏移。</param>
    /// <returns>整数或零。</returns>
    private static int ReadTrailingInt(byte[] body, int offset) =>
        body.Length >= offset + 4 ? BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(offset)) : 0;

    /// <summary>
    /// 处理S37/6申请入会。本地单服没有其他会长可以审批，点“加入”直接成为成员，
    /// 并把归属写回存档、补发37/1总览与37/2成员表，客户端才会关闭推荐行会、显示行会主界面。
    /// </summary>
    /// <param name="session">当前会话。</param><param name="body">目标行会编号double。</param>
    /// <returns>处理任务。</returns>
    /// <remarks>
    /// 旧实现只写一条内存申请并回37/6，客户端把按钮置灰（已申请），但没有任何人会审批；
    /// 会长自己点“加入”时更糟：成员表里已有他、_roleIndex 已命中，申请被直接丢弃，
    /// 而存档 Guild.GuildId 仍是0，于是每次登录都弹推荐行会、点加入永远灰着。
    /// </remarks>
    private async Task HandleGuildApplyAsync(ClientSession session, byte[] body)
    {
        long guildId = (long)ReadDouble(body, 0);
        RoleInfo role = roles.Get(session);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        // 成员表里已经有这个角色（存档缓存漂移）时先补同步，不能返回“已申请”让按钮继续灰着。
        GuildRecord? current = guildStore.ByRole(role.ActorId);
        if (current is not null && current.GuildId == guildId)
        {
            await SendJoinedAsync(session, guildId);
            return;
        }
        int result = guildStore.Join(role, guildId, now);
        if (result == 0)
        {
            await SendJoinedAsync(session, guildId);
            return;
        }
        if (result == 2)
            throw new GameplayException("该行会人数已满，暂时无法加入。");
        if (result == 3)
            throw new GameplayException("等级不足，无法加入该行会。");
        // 目标行会不存在或已在别的行会：保持原有申请回包，由客户端提示。
        guildStore.Apply(role, guildId, now);
        using GameByteWriter writer = new();
        writer.Double(guildId);
        await SendAsync(session, 37, 6, writer.ToArray());
    }

    /// <summary>入会后回37/6、补发37/1总览与37/2成员表，并同步角色存档归属。</summary>
    /// <param name="session">当前会话。</param><param name="guildId">已加入的行会编号。</param>
    /// <returns>处理任务。</returns>
    private async Task SendJoinedAsync(ClientSession session, long guildId)
    {
        RoleInfo role = await SyncGuildMembershipAsync(session);
        GuildRecord? guild = guildStore.ByRole(role.ActorId);
        using (GameByteWriter writer = new())
        {
            writer.Double(guildId);
            await SendAsync(session, 37, 6, writer.ToArray());
        }
        await SendGuildInfoAsync(session, role, guild);
        await HandleGuildMembersAsync(session);
    }

    /// <summary>处理S37/7申请列表；非管理人员返回空列表。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleGuildApplyListAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        GuildRecord? guild = guildStore.ByRole(role.ActorId);
        GuildStore.GuildApply[] applies = guild is null || !GuildOffice.CanManage(role.Game.Guild.Office)
            ? [] : guildStore.AppliesOf(guild.GuildId);
        await RefreshRolesSnapshotAsync();
        using GameByteWriter writer = new();
        writer.Int(applies.Length);
        foreach (GuildStore.GuildApply apply in applies)
        {
            RoleInfo? detail = rolesSnapshot.GetValueOrDefault(apply.RoleId);
            writer.Double(apply.RoleId);
            writer.Double(detail is null ? 0 : RoleAttrHelper.GetPower(detail));
            writer.Int(0);
            writer.Int(detail?.Job ?? 0);
            writer.Int(detail?.Sex ?? 0);
            writer.String(detail?.Name ?? apply.Name ?? "");
        }
        await SendAsync(session, 37, 7, writer.ToArray());
    }

    /// <summary>处理S37/8审批；同意后申请人下次打开行会面板时同步归属。</summary>
    /// <param name="session">当前会话。</param><param name="body">角色编号double与同意字节。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleGuildProcessApplyAsync(ClientSession session, byte[] body)
    {
        long roleId = (long)ReadDouble(body, 0);
        bool agree = body.Length > 8 && body[8] != 0;
        RoleInfo role = roles.Get(session);
        GuildRecord? guild = guildStore.ByRole(role.ActorId);
        int result = guild is null || !GuildOffice.CanManage(role.Game.Guild.Office)
            ? 1
            : guildStore.Process(guild.GuildId, roleId, agree, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        using GameByteWriter writer = new();
        writer.Double(roleId);
        writer.Int(result);
        await SendAsync(session, 37, 8, writer.ToArray());
    }

    /// <summary>处理S37/9职位调整。</summary>
    /// <param name="session">当前会话。</param><param name="body">角色编号double与职位字节。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleGuildChangeOfficeAsync(ClientSession session, byte[] body)
    {
        long roleId = (long)ReadDouble(body, 0);
        int office = body.Length > 8 ? body[8] : GuildOffice.Member;
        RoleInfo role = roles.Get(session);
        GuildRecord? guild = guildStore.ByRole(role.ActorId);
        bool allowed = guild is not null && GuildOffice.CanAssign(role.Game.Guild.Office, office) &&
            guildStore.ChangeOffice(guild.GuildId, roleId, office);
        if (!allowed)
        {
            await SendAsync(session, 37, 12, [3]);
            return;
        }
        using GameByteWriter writer = new();
        writer.Double(roleId);
        writer.Byte((byte)Math.Clamp(office, 0, 255));
        await SendAsync(session, 37, 9, writer.ToArray());
    }

    /// <summary>处理S37/10解散行会：仅帮主可解散，成员一并脱离。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleGuildDemiseAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        GuildRecord? guild = guildStore.ByRole(role.ActorId);
        if (guild is null || role.Game.Guild.Office != GuildOffice.BangZhu)
            return;
        long disbanded = guildStore.Quit(role.ActorId, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        if (disbanded != 0)
        {
            using GameByteWriter writer = new();
            writer.Double(role.ActorId);
            await SendAsync(session, 37, 11, writer.ToArray());
            await CommitGameplayAsync(session, candidate => candidate.Game.Guild = new GuildMemberState());
        }
    }

    /// <summary>处理S37/11踢人。</summary>
    /// <param name="session">当前会话。</param><param name="body">角色编号double。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleGuildKickAsync(ClientSession session, byte[] body)
    {
        long roleId = (long)ReadDouble(body, 0);
        RoleInfo role = roles.Get(session);
        GuildRecord? guild = guildStore.ByRole(role.ActorId);
        if (guild is null || !GuildOffice.CanManage(role.Game.Guild.Office) ||
            !guildStore.Kick(guild.GuildId, roleId))
            return;
        await SendAsync(session, 37, 12, [3]);
    }

    /// <summary>处理S37/5退出行会。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleGuildQuitAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        guildStore.Quit(role.ActorId, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        await CommitGameplayAsync(session, candidate => candidate.Game.Guild = new GuildMemberState());
        using GameByteWriter writer = new();
        writer.Double(role.ActorId);
        await SendAsync(session, 37, 11, writer.ToArray());
    }

    /// <summary>处理S37/14公告修改。</summary>
    /// <param name="session">当前会话。</param><param name="body">公告文本。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleGuildNoticeAsync(ClientSession session, byte[] body)
    {
        string notice = "";
        if (body.Length >= 2)
        {
            int length = BinaryPrimitives.ReadUInt16LittleEndian(body);
            if (length > 0 && body.Length >= 2 + length)
                notice = System.Text.Encoding.UTF8.GetString(body, 2, length);
        }
        RoleInfo role = roles.Get(session);
        GuildRecord? guild = guildStore.ByRole(role.ActorId);
        using GameByteWriter writer = new();
        if (guild is null || !GuildOffice.CanManage(role.Game.Guild.Office) || notice.Length > 200)
        {
            writer.Byte(1);
            writer.String("");
            await SendAsync(session, 37, 14, writer.ToArray());
            return;
        }
        guildStore.SetNotice(guild, notice);
        writer.Byte(0);
        writer.String(notice);
        await SendAsync(session, 37, 14, writer.ToArray());
    }

    /// <summary>处理S37/15技能列表；行会技能未接入，返回空表以便面板正常渲染。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleGuildSkillInfoAsync(ClientSession session)
    {
        using GameByteWriter writer = new();
        writer.Int(0);
        await SendAsync(session, 37, 15, writer.ToArray());
    }

    /// <summary>处理S37/19行会任务列表；行会任务未接入，返回空表并顺带下发红包数据。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleGuildTaskListAsync(ClientSession session)
    {
        using (GameByteWriter writer = new())
        {
            writer.Int(0);
            await SendAsync(session, 37, 19, writer.ToArray());
        }
        RoleInfo role = roles.Get(session);
        GuildRecord? guild = guildStore.ByRole(role.ActorId);
        if (guild is null)
            return;
        await SendRedBagListAsync(session, role, guild);
        await SendRedBagSlotsAsync(session, role);
    }

    /// <summary>处理S37/25个人贡献与职位。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleGuildMyInfoAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        GuildRecord? guild = guildStore.ByRole(role.ActorId);
        GuildMemberEntry? member = guild is null ? null :
            GuildStore.Snapshot(guild).FirstOrDefault(entry => entry.RoleId == role.ActorId);
        using GameByteWriter writer = new();
        writer.Int(member?.CurContribution ?? 0);
        writer.Int(member?.Contribution ?? 0);
        writer.Int(member?.Office ?? GuildOffice.Member);
        await SendAsync(session, 37, 25, writer.ToArray());
    }

    /// <summary>处理S37/66建会条件；返回可建会时刻与所需等级门槛。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleGuildBuildCondAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        using GameByteWriter writer = new();
        writer.Int(0);
        writer.Int(role.Game.Guild.GuildId == 0 ? 1 : 0);
        await SendAsync(session, 37, 66, writer.ToArray());
    }
}
