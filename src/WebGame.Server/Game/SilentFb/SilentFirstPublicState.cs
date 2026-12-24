namespace WebGame.Server;

/// <summary>
/// 沉默首爆公共状态（r197）：在 PublicStateStore 上维护全服首爆前 N 名名单。
/// 所有修改在 Gate 内重建候选并严格发布；读返回独立投影，不暴露可变集合。
/// 账号门先于本门；内部不获取其他账号门，不执行网络通知。
/// </summary>
internal sealed class SilentFirstPublicState
{
    private readonly PublicStateStore<SilentFirstPublicInfo> storage;
    private State state;

    /// <summary>跨账号首爆名额提交门；调用方先持账号门再持本门</summary>
    public SemaphoreSlim Gate { get; } = new(1, 1);

    /// <summary>加入榜单结果：是否新增、是否因名额已满被拒、当前名次（1-based，已在榜时返回原名次）</summary>
    public sealed record JoinResult(bool Added, bool Full, int Position);

    /// <summary>全服首爆玩家的只读投影</summary>
    public sealed record GlobalMember(int ItemId, long ActorId, string Name, int Status);

    /// <summary>从本服公共数据库实体恢复全服首爆名单，缺省时建立空实体</summary>
    /// <param name="serverId">当前服务器编号</param>
    public SilentFirstPublicState(int serverId)
    {
        storage = new PublicStateStore<SilentFirstPublicInfo>(serverId);
        state = FromEntity(storage.Load(() => new SilentFirstPublicInfo()));
    }

    /// <summary>读取全部上榜记录（按 itemId、上榜顺序排序）</summary>
    /// <returns>独立只读投影</returns>
    public GlobalMember[] Snapshot()
    {
        storage.EnsureAvailable();
        State snapshot = Volatile.Read(ref state);
        return snapshot.Members.OrderBy(value => value.ItemId).ThenBy(value => value.Sequence)
            .Select(value => new GlobalMember(value.ItemId, value.ActorId, value.Name, value.Status)).ToArray();
    }

    /// <summary>
    /// 获得全服首爆装备时登记上榜：同角色同项只登记一次，名单未满 limit 时追加为可领取；
    /// 满员后不再新增且不保存公共实体。
    /// </summary>
    /// <param name="itemId">首爆装备配置编号</param>
    /// <param name="actorId">角色标识</param>
    /// <param name="name">角色姓名</param>
    /// <param name="limit">SilentFirstGlobalConfig[itemId].limit（前 N 名）</param>
    /// <returns>加入结果</returns>
    public JoinResult EnsureMember(int itemId, long actorId, string name, int limit)
    {
        Gate.Wait();
        try
        {
            storage.EnsureAvailable();
            State snapshot = Volatile.Read(ref state);
            Member? existing = snapshot.Members.FirstOrDefault(value =>
                value.ItemId == itemId && value.ActorId == actorId);
            if (existing is not null)
                return new JoinResult(false, false, PositionOf(snapshot, itemId, actorId));
            int count = snapshot.Members.Count(value => value.ItemId == itemId);
            if (limit <= 0 || count >= limit)
                return new JoinResult(false, true, 0);
            State candidate = Copy(snapshot);
            string normalized = string.IsNullOrWhiteSpace(name) ? "" : name.Trim();
            candidate.Members.Add(new Member
            {
                Sequence = candidate.Members.Count == 0 ? 0 : candidate.Members.Max(value => value.Sequence) + 1,
                ItemId = itemId, ActorId = actorId, Name = normalized, Status = 1
            });
            Save(candidate);
            return new JoinResult(true, false, count + 1);
        }
        finally { Gate.Release(); }
    }

    /// <summary>校验玩家可否领取指定全服首爆项：名次存在、上榜角色一致且尚未领取</summary>
    /// <param name="itemId">首爆装备配置编号</param>
    /// <param name="index">客户端回发名次（1-based）</param>
    /// <param name="actorId">当前领取角色</param>
    public void ValidateClaim(int itemId, int index, long actorId)
    {
        Gate.Wait();
        try
        {
            storage.EnsureAvailable();
            _ = LocateClaimable(Volatile.Read(ref state), itemId, index, actorId);
        }
        finally { Gate.Release(); }
    }

    /// <summary>
    /// 标记全服首爆奖励已领取：Gate 内复验名次/角色/状态后置 status=1 并发布新公共实体。
    /// 任何不一致抛出 GameplayException，由外层角色事务回滚同一候选的奖励。
    /// </summary>
    /// <param name="itemId">首爆装备配置编号</param>
    /// <param name="index">客户端回发名次（1-based）</param>
    /// <param name="actorId">当前领取角色</param>
    public void Claim(int itemId, int index, long actorId)
    {
        Gate.Wait();
        try
        {
            storage.EnsureAvailable();
            State snapshot = Volatile.Read(ref state);
            State candidate = Copy(snapshot);
            int position = LocateClaimable(candidate, itemId, index, actorId);
            // 协议 status=true 表示可领取（未领取），领取成功后置 false（内部 Status=0）。
            candidate.Members[position].Status = 0;
            Save(candidate);
        }
        finally { Gate.Release(); }
    }

    /// <summary>在候选名单中定位可领取记录下标；不存在/名次不符/非本人/已领取均抛出业务提示</summary>
    private static int LocateClaimable(State snapshot, int itemId, int index, long actorId)
    {
        List<Member> list = snapshot.Members.Where(value => value.ItemId == itemId)
            .OrderBy(value => value.Sequence).ToList();
        if (index < 1 || index > list.Count)
            throw new GameplayException("全服首爆名次不存在。");
        Member target = list[index - 1];
        if (target.ActorId != actorId)
            throw new GameplayException("该全服首爆名次不属于当前角色。");
        if (target.Status != 1)
            throw new GameplayException("该全服首爆奖励已领取。");
        return snapshot.Members.IndexOf(target);
    }

    /// <summary>查询角色在指定首爆项中的 1-based 名次，未上榜返回 0</summary>
    private static int PositionOf(State snapshot, int itemId, long actorId)
    {
        List<Member> list = snapshot.Members.Where(value => value.ItemId == itemId)
            .OrderBy(value => value.Sequence).ToList();
        int index = list.FindIndex(value => value.ActorId == actorId);
        return index < 0 ? 0 : index + 1;
    }

    /// <summary>复制公共内存状态，数据库成功前保持旧事实</summary>
    private State Copy(State snapshot) => new()
    {
        Members = snapshot.Members.Select(value => value.Clone()).ToList()
    };

    /// <summary>校验并保存完整公共候选，成功后才发布内存</summary>
    private void Save(State candidate)
    {
        Validate(candidate);
        storage.Save(ToEntity(candidate));
        Volatile.Write(ref state, candidate);
    }

    /// <summary>校验公共候选：项编号/角色为正、角色不重复、状态仅 0/1、姓名长度合理</summary>
    private static void Validate(State candidate)
    {
        HashSet<(int, long)> seen = [];
        foreach (Member member in candidate.Members)
        {
            if (member.ItemId <= 0 || member.ActorId <= 0 || member.Status is not (0 or 1))
                throw new InvalidDataException("沉默首爆公共名单包含非法项或角色。");
            if (member.Name is null || member.Name.Length > 100)
                throw new InvalidDataException("沉默首爆公共名单姓名无效。");
            if (!seen.Add((member.ItemId, member.ActorId)))
                throw new InvalidDataException("沉默首爆公共名单包含重复角色。");
        }
    }

    /// <summary>展开为全新强类型实体树（主键全部为零）</summary>
    private static SilentFirstPublicInfo ToEntity(State candidate) => new()
    {
        Members = candidate.Members.Select(value => new SilentFirstMemberRecordInfo
        {
            Sequence = value.Sequence, ItemId = value.ItemId, ActorId = value.ActorId,
            Name = value.Name, Status = value.Status
        }).ToListSafe()
    };

    /// <summary>从公开实体恢复内存状态，结构缺失直接失败</summary>
    private static State FromEntity(SilentFirstPublicInfo entity)
    {
        if (entity.Members is null || entity.Members.Any(value => value is null))
            throw new InvalidDataException("沉默首爆公共实体明细缺失。");
        State restored = new()
        {
            Members = entity.Members.OrderBy(value => value.Sequence).Select(value => new Member
            {
                Sequence = value.Sequence, ItemId = value.ItemId, ActorId = value.ActorId,
                Name = value.Name ?? "", Status = value.Status
            }).ToList()
        };
        Validate(restored);
        return restored;
    }

    private sealed class State
    {
        public List<Member> Members = [];
    }

    private sealed class Member
    {
        public int Sequence;
        public int ItemId;
        public long ActorId;
        public string Name = "";
        public int Status;

        public Member Clone() => new()
        {
            Sequence = Sequence, ItemId = ItemId, ActorId = ActorId, Name = Name, Status = Status
        };
    }
}
