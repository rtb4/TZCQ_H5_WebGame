using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 公共服务端行会目录：一个进程内唯一的行会集合，负责成员归属、职位与申请队列。
/// 行会本体落在GuildRecord表，成员明细随记录JSON保存；申请队列只在内存中保留。
/// </summary>
internal sealed class GuildStore
{
    /// <summary>行会编号分配的时间基准，避免与角色/账号编号空间重叠。</summary>
    private const long GuildIdBase = 7_100_000_000L;

    private readonly object _gate = new();
    private readonly Dictionary<long, GuildRecord> _byId = [];
    private readonly Dictionary<long, long> _roleIndex = [];
    private readonly List<GuildApply> _applies = [];
    private bool _loaded;
    private long _nextId = GuildIdBase;

    /// <summary>待审批的入会申请，退出或入会后自我清理。</summary>
    internal sealed class GuildApply
    {
        /// <summary>申请人角色编号。</summary>
        public long RoleId;

        /// <summary>申请人角色名。</summary>
        public string Name = "";

        /// <summary>目标行会编号。</summary>
        public long GuildId;

        /// <summary>申请时刻的Unix秒。</summary>
        public long Time;
    }

    /// <summary>首次访问时从数据库装载全部行会，之后只走内存索引。</summary>
    private void EnsureLoaded()
    {
        if (_loaded)
            return;
        _loaded = true;
        List<GuildRecord> rows;
        try
        {
            rows = MysqlHelpers.QueryEntity<GuildRecord>("1=1");
        }
        catch (Exception)
        {
            // 表尚未建立时视为空目录，首次保存会自动建表。
            rows = [];
        }
        foreach (GuildRecord row in rows)
        {
            if (row.GuildId <= 0 || string.IsNullOrWhiteSpace(row.Name))
                continue;
            // 历史存档可能出现 MemberJson=[{}] 这类只有空对象的成员表。
            // 若不修复，会长在角色归属被同步清空后会被客户端当作未入会并弹出推荐行会。
            NormalizeMembers(row);
            _byId[row.GuildId] = row;
            foreach (GuildMemberEntry member in row.Members())
            {
                if (member.RoleId > 0)
                    _roleIndex[member.RoleId] = row.GuildId;
            }
            _nextId = Math.Max(_nextId, row.GuildId + 1);
        }
    }

    /// <summary>清理无效成员并按帮主编号补齐缺失的会长条目，必要时回写数据库。</summary>
    /// <param name="guild">刚从数据库读取的行会记录。</param>
    private static void NormalizeMembers(GuildRecord guild)
    {
        HashSet<long> seen = [];
        List<GuildMemberEntry> members = guild.Members()
            .Where(member => member.RoleId > 0 && seen.Add(member.RoleId)).ToList();
        if (guild.PresidentRoleId > 0)
        {
            GuildMemberEntry? president = members.FirstOrDefault(member => member.RoleId == guild.PresidentRoleId);
            if (president is null)
            {
                president = new GuildMemberEntry
                {
                    RoleId = guild.PresidentRoleId,
                    Name = guild.PresidentName,
                    Office = GuildOffice.BangZhu,
                    JoinTime = guild.CreateTime
                };
                members.Insert(0, president);
            }
            else
            {
                president.Office = GuildOffice.BangZhu;
                if (string.IsNullOrWhiteSpace(president.Name))
                    president.Name = guild.PresidentName;
            }
            foreach (GuildMemberEntry member in members.Where(member =>
                         member.RoleId != guild.PresidentRoleId && member.Office == GuildOffice.BangZhu))
                member.Office = GuildOffice.FuBangZhu;
        }
        if (members.Count == 0)
            return;
        string original = guild.MemberJson;
        guild.SetMembers(members);
        if (string.Equals(original, guild.MemberJson, StringComparison.Ordinal))
            return;
        try
        {
            Persist(guild);
        }
        catch (Exception)
        {
            // 数据库暂时不可写时仍保留内存修复，避免本次登录继续误判为未入会。
        }
    }

    /// <summary>按角色编号查找所属行会。</summary>
    /// <param name="roleId">角色编号。</param>
    /// <returns>行会记录，未入会时为null。</returns>
    public GuildRecord? ByRole(long roleId)
    {
        lock (_gate)
        {
            EnsureLoaded();
            return _roleIndex.TryGetValue(roleId, out long guildId) && _byId.TryGetValue(guildId, out GuildRecord? guild)
                ? guild : null;
        }
    }

    /// <summary>按行会编号查找行会。</summary>
    /// <param name="guildId">行会编号。</param>
    /// <returns>行会记录，不存在时为null。</returns>
    public GuildRecord? ById(long guildId)
    {
        lock (_gate)
        {
            EnsureLoaded();
            return _byId.GetValueOrDefault(guildId);
        }
    }

    /// <summary>列出全部行会，按等级与创建时间排序，供客户端推荐列表使用。</summary>
    /// <returns>行会快照数组。</returns>
    public GuildRecord[] All()
    {
        lock (_gate)
        {
            EnsureLoaded();
            return _byId.Values
                .OrderByDescending(guild => guild.Level)
                .ThenBy(guild => guild.CreateTime)
                .ToArray();
        }
    }

    /// <summary>创建行会并写入数据库。</summary>
    /// <param name="creator">建会角色。</param>
    /// <param name="name">行会名称，调用方已完成长度与唯一性校验。</param>
    /// <param name="limitLevel">入会等级门槛。</param>
    /// <param name="isAuto">是否自动同意申请。</param>
    /// <param name="attrLimit">入会属性门槛。</param>
    /// <param name="now">当前Unix秒。</param>
    /// <param name="flagIndex">建会时选择的旗帜样式，来自请求尾部的第一个整数。</param>
    /// <param name="colorIndex">旗帜配色，来自第二个整数。</param>
    /// <param name="logoIndex">行会徽记，来自第三个整数。</param>
    /// <returns>新建的行会记录。</returns>
    public GuildRecord Create(RoleInfo creator, string name, int limitLevel, int isAuto, int attrLimit, long now,
        int flagIndex = 0, int colorIndex = 0, int logoIndex = 0)
    {
        lock (_gate)
        {
            EnsureLoaded();
            GuildRecord record = new()
            {
                GuildId = _nextId++,
                Name = name,
                PresidentName = creator.Name,
                PresidentRoleId = creator.ActorId,
                Level = 1,
                Money = 0,
                Notice = "",
                CreateTime = now,
                LimitLevel = Math.Max(1, limitLevel),
                IsAuto = isAuto,
                AttrLimit = Math.Max(0, attrLimit),
                FlagIndex = Math.Max(0, flagIndex),
                ColorIndex = Math.Max(0, colorIndex),
                LogoIndex = Math.Max(0, logoIndex),
                ServerId = creator.ServerId
            };
            record.SetMembers([
                new GuildMemberEntry
                {
                    RoleId = creator.ActorId,
                    Name = creator.Name,
                    Office = GuildOffice.BangZhu,
                    JoinTime = now
                }
            ]);
            _byId[record.GuildId] = record;
            _roleIndex[creator.ActorId] = record.GuildId;
            Persist(record);
            return record;
        }
    }

    /// <summary>登记入会申请；已申请或已在会时返回false。</summary>
    /// <param name="role">申请人。</param>
    /// <param name="guildId">目标行会编号。</param>
    /// <param name="now">当前Unix秒。</param>
    /// <returns>确实新增申请时为真。</returns>
    public bool Apply(RoleInfo role, long guildId, long now)
    {
        lock (_gate)
        {
            EnsureLoaded();
            if (_roleIndex.ContainsKey(role.ActorId) || !_byId.ContainsKey(guildId))
                return false;
            if (_applies.Any(apply => apply.RoleId == role.ActorId && apply.GuildId == guildId))
                return false;
            _applies.Add(new GuildApply { RoleId = role.ActorId, Name = role.Name, GuildId = guildId, Time = now });
            return true;
        }
    }

    /// <summary>
    /// 直接入会：本地单服没有第二个活人当会长，点“加入”不能只挂一条没人审批的申请，
    /// 否则按钮变灰后再也不会成为成员（推荐行会面板会一直弹）。
    /// </summary>
    /// <param name="role">申请人。</param>
    /// <param name="guildId">目标行会编号。</param>
    /// <param name="now">当前Unix秒。</param>
    /// <returns>0成功入会，1已在其他行会或行会不存在，2人数已满，3等级未达门槛。</returns>
    public int Join(RoleInfo role, long guildId, long now)
    {
        lock (_gate)
        {
            EnsureLoaded();
            if (_roleIndex.TryGetValue(role.ActorId, out long joined) && joined != guildId)
                return 1;
            if (!_byId.TryGetValue(guildId, out GuildRecord? guild))
                return 1;
            List<GuildMemberEntry> members = guild.Members();
            if (members.Any(member => member.RoleId == role.ActorId))
                return 0;
            if (members.Count >= MemberLimit(guild.Level))
                return 2;
            if (guild.LimitLevel > 1 && role.Level < guild.LimitLevel)
                return 3;
            // 先留一份写库前的成员表，保存失败时原样还原。
            List<GuildMemberEntry> original = guild.Members();
            members.Add(new GuildMemberEntry
            {
                RoleId = role.ActorId,
                Name = role.Name,
                Office = GuildOffice.Member,
                JoinTime = now
            });
            guild.SetMembers(members);
            try
            {
                Persist(guild);
            }
            catch
            {
                // 写库失败必须把内存成员表还原：否则内存里“已入会”、库里仍无归属，
                // 重启后又弹推荐行会，点加入又因为成员已存在而永远灰着。
                guild.SetMembers(original);
                throw;
            }
            _roleIndex[role.ActorId] = guildId;
            _applies.RemoveAll(apply => apply.GuildId == guildId && apply.RoleId == role.ActorId);
            return 0;
        }
    }

    /// <summary>读取指定行会的申请队列。</summary>
    /// <param name="guildId">行会编号。</param>
    /// <returns>申请快照，按提交时间升序。</returns>
    public GuildApply[] AppliesOf(long guildId)
    {
        lock (_gate)
        {
            EnsureLoaded();
            return _applies.Where(apply => apply.GuildId == guildId).OrderBy(apply => apply.Time).ToArray();
        }
    }

    /// <summary>审批入会申请：同意时把角色加入成员表，拒绝时只清理申请。</summary>
    /// <param name="guildId">行会编号。</param>
    /// <param name="roleId">申请人角色编号。</param>
    /// <param name="agree">是否同意。</param>
    /// <param name="now">当前Unix秒。</param>
    /// <returns>处理结果：0成功，1无该申请，2行会已满。</returns>
    public int Process(long guildId, long roleId, bool agree, long now)
    {
        lock (_gate)
        {
            EnsureLoaded();
            int index = _applies.FindIndex(apply => apply.GuildId == guildId && apply.RoleId == roleId);
            if (index < 0)
                return 1;
            GuildApply apply = _applies[index];
            _applies.RemoveAt(index);
            if (!agree)
                return 0;
            if (!_byId.TryGetValue(guildId, out GuildRecord? guild))
                return 1;
            List<GuildMemberEntry> members = guild.Members();
            if (members.Any(member => member.RoleId == roleId))
                return 0;
            if (members.Count >= MemberLimit(guild.Level))
                return 2;
            // 审批入会同样先备份，写库失败不能只留内存。
            List<GuildMemberEntry> original = guild.Members();
            members.Add(new GuildMemberEntry
            {
                RoleId = roleId,
                Name = apply.Name,
                Office = GuildOffice.Member,
                JoinTime = now
            });
            guild.SetMembers(members);
            try
            {
                Persist(guild);
            }
            catch
            {
                guild.SetMembers(original);
                throw;
            }
            _roleIndex[roleId] = guildId;
            return 0;
        }
    }

    /// <summary>把角色脱离行会；帮主退出时转让给职位最高的在线成员，无成员则解散。</summary>
    /// <param name="roleId">退出角色编号。</param>
    /// <param name="now">当前Unix秒。</param>
    /// <returns>被解散的行会编号，未解散时为零。</returns>
    public long Quit(long roleId, long now)
    {
        lock (_gate)
        {
            EnsureLoaded();
            if (!_roleIndex.TryGetValue(roleId, out long guildId) ||
                !_byId.TryGetValue(guildId, out GuildRecord? guild))
                return 0;
            List<GuildMemberEntry> members = guild.Members();
            GuildMemberEntry? leaving = members.FirstOrDefault(member => member.RoleId == roleId);
            members.RemoveAll(member => member.RoleId == roleId);
            _roleIndex.Remove(roleId);
            if (members.Count == 0)
            {
                _byId.Remove(guildId);
                _applies.RemoveAll(apply => apply.GuildId == guildId);
                MysqlHelpers.DeleteEntity(guild);
                return guildId;
            }
            if (leaving is not null && leaving.Office == GuildOffice.BangZhu)
            {
                GuildMemberEntry next = members.OrderByDescending(member => member.Office).First();
                next.Office = GuildOffice.BangZhu;
                guild.PresidentRoleId = next.RoleId;
                guild.PresidentName = next.Name;
            }
            guild.SetMembers(members);
            Persist(guild);
            return 0;
        }
    }

    /// <summary>调整成员职位，并把帮主变更同步到记录。</summary>
    /// <param name="guildId">行会编号。</param>
    /// <param name="roleId">目标成员编号。</param>
    /// <param name="office">新职位。</param>
    /// <returns>确实修改时为真。</returns>
    public bool ChangeOffice(long guildId, long roleId, int office)
    {
        lock (_gate)
        {
            EnsureLoaded();
            if (!_byId.TryGetValue(guildId, out GuildRecord? guild))
                return false;
            List<GuildMemberEntry> members = guild.Members();
            GuildMemberEntry? member = members.FirstOrDefault(entry => entry.RoleId == roleId);
            if (member is null)
                return false;
            if (office == GuildOffice.BangZhu)
            {
                GuildMemberEntry? old = members.FirstOrDefault(entry => entry.Office == GuildOffice.BangZhu);
                if (old is not null && old.RoleId != roleId)
                    old.Office = GuildOffice.FuBangZhu;
                guild.PresidentRoleId = member.RoleId;
                guild.PresidentName = member.Name;
            }
            member.Office = office;
            guild.SetMembers(members);
            Persist(guild);
            return true;
        }
    }

    /// <summary>踢出成员；被踢者同时从索引与申请队列移除。</summary>
    /// <param name="guildId">行会编号。</param>
    /// <param name="roleId">目标成员编号。</param>
    /// <returns>确实踢出时为真。</returns>
    public bool Kick(long guildId, long roleId)
    {
        lock (_gate)
        {
            EnsureLoaded();
            if (!_byId.TryGetValue(guildId, out GuildRecord? guild))
                return false;
            List<GuildMemberEntry> members = guild.Members();
            GuildMemberEntry? member = members.FirstOrDefault(entry => entry.RoleId == roleId);
            if (member is null || member.Office == GuildOffice.BangZhu)
                return false;
            members.Remove(member);
            guild.SetMembers(members);
            _roleIndex.Remove(roleId);
            Persist(guild);
            return true;
        }
    }

    /// <summary>保存行会公告。</summary>
    /// <param name="guild">目标行会。</param>
    /// <param name="notice">新公告文本。</param>
    public void SetNotice(GuildRecord guild, string notice)
    {
        lock (_gate)
        {
            guild.Notice = notice;
            Persist(guild);
        }
    }

    /// <summary>保存行会改名结果，调用方已完成唯一性校验。</summary>
    /// <param name="guild">目标行会。</param>
    /// <param name="name">新名称。</param>
    public void Rename(GuildRecord guild, string name)
    {
        lock (_gate)
        {
            guild.Name = name;
            Persist(guild);
        }
    }

    /// <summary>
    /// 在行会锁内修改仓库/红包等扩展数据并立即写库；写库失败时整体还原内存，避免内存与库分叉。
    /// </summary>
    /// <param name="guild">目标行会。</param>
    /// <param name="change">对行会的修改动作，失败时可直接抛错。</param>
    /// <returns>修改后的行会记录。</returns>
    public GuildRecord Mutate(GuildRecord guild, Action<GuildRecord> change)
    {
        lock (_gate)
        {
            string depot = guild.DepotJson;
            string logs = guild.DepotLogJson;
            string redBags = guild.RedBagJson;
            long flyingSwordBall = guild.FlyingSwordBallExp;
            int buyTime = guild.DepotBuyTime;
            int showUp = guild.DepotShowUp;
            int single = guild.DepotSingle;
            int autoRecycle = guild.DepotAutoRecycle;
            change(guild);
            try
            {
                Persist(guild);
            }
            catch
            {
                guild.DepotJson = depot;
                guild.DepotLogJson = logs;
                guild.RedBagJson = redBags;
                guild.FlyingSwordBallExp = flyingSwordBall;
                guild.DepotBuyTime = buyTime;
                guild.DepotShowUp = showUp;
                guild.DepotSingle = single;
                guild.DepotAutoRecycle = autoRecycle;
                throw;
            }
            return guild;
        }
    }

    /// <summary>名称是否已被占用，排除指定行会自身。</summary>
    /// <param name="name">待检查名称。</param>
    /// <param name="exceptGuildId">排除的行会编号。</param>
    /// <returns>已存在同名行会时为真。</returns>
    public bool NameTaken(string name, long exceptGuildId = 0)
    {
        lock (_gate)
        {
            EnsureLoaded();
            return _byId.Values.Any(guild => guild.GuildId != exceptGuildId &&
                string.Equals(guild.Name, name, StringComparison.Ordinal));
        }
    }

    /// <summary>按行会等级读取成员上限。</summary>
    /// <param name="level">行会等级。</param>
    /// <returns>成员上限，配置缺失时按120人。</returns>
    public static int MemberLimit(int level)
    {
        int[] limits = [120, 240, 360, 480, 600, 720];
        return limits[Math.Clamp(level - 1, 0, limits.Length - 1)];
    }

    /// <summary>写库；失败时保留内存状态并向上抛错，避免内存与库静默分叉。</summary>
    /// <param name="record">需要保存的行会。</param>
    private static void Persist(GuildRecord record)
    {
        try
        {
            MysqlHelpers.SaveEntity(record);
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException($"行会 {record.GuildId} 保存失败：{exception.Message}", exception);
        }
    }

    /// <summary>把成员列表导出为客户端可用的快照，供成员面板与日志共用。</summary>
    /// <param name="guild">目标行会。</param>
    /// <returns>成员条目副本。</returns>
    public static List<GuildMemberEntry> Snapshot(GuildRecord guild) => guild.Members();
}
