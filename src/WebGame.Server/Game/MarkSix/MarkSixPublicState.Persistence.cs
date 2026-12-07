namespace WebGame.Server;

/// <summary>宝彩运行态字典与SaveEntity显式关联实体的双向转换。</summary>
internal sealed partial class MarkSixPublicState
{
    /// <summary>构造数据库主键全部为零的独立公共图，业务标识作为普通字段保存。</summary>
    /// <param name="value">已验证的运行态公共候选。</param>
    /// <returns>可由SaveEntity自动关联保存的新根实体。</returns>
    private static MarkSixPublicInfo ToEntity(State value) => new()
    {
        CurrentDraw = value.CurrentDraw,
        Periods = value.Periods.Select(pair => ToPeriod(pair.Key, pair.Value)).ToListSafe(),
        Contributions = value.Contributions.Select(pair => new MarkSixContributionEntityInfo
        { ActorId = pair.Key, Value = pair.Value }).ToListSafe(),
        Pending = value.Pending.Select((operation, index) => new MarkSixPendingEntityInfo
        {
            Sequence = index + 1L, ActorId = operation.ActorId, OperationKey = operation.Key,
            Draw = operation.Draw, ContributionTotal = operation.ContributionTotal,
            HasActor = operation.Actor is not null,
            Actor = operation.Actor is null ? null : ToActor(operation.ActorId, operation.Actor)
        }).ToListSafe()
    };

    /// <summary>从QueryEntity查回的完整对象图重建业务字典和有序列表，拒绝重复业务键。</summary>
    /// <param name="entity">数据库完整公共实体。</param>
    /// <returns>尚须通过业务Validate校验的独立运行态账本。</returns>
    private static State FromEntity(MarkSixPublicInfo entity) => new()
    {
        CurrentDraw = entity.CurrentDraw,
        Periods = ReadMap(entity.Periods, period => period.Draw, FromPeriod),
        Contributions = ReadMap(entity.Contributions, contribution => contribution.ActorId,
            contribution => contribution.Value),
        Pending = Ordered(entity.Pending, operation => operation.Sequence).Select(operation =>
        {
            // 显式存在标记区分纯贡献与缺失投注子表，不能静默丢掉已扣物的注单。
            if (operation.HasActor != (operation.Actor is not null) ||
                operation.Actor is not null && operation.Actor.ActorId != operation.ActorId)
                throw new InvalidDataException("宝彩待确认投注关联实体缺失或身份不一致。");
            return new PendingOperation
            {
                ActorId = operation.ActorId, Key = operation.OperationKey, Draw = operation.Draw,
                ContributionTotal = operation.ContributionTotal,
                Actor = operation.Actor is null ? null : FromActor(operation.Actor)
            };
        }).ToList()
    };

    /// <summary>转换一期完整公共事实，号码位置与角色奖项分别建立关联列表。</summary>
    /// <param name="draw">业务期次编号。</param>
    /// <param name="period">独立运行态期次。</param>
    /// <returns>没有复用数据库编号的单期实体。</returns>
    private static MarkSixPeriodEntityInfo ToPeriod(int draw, Period period) => new()
    {
        Draw = draw, StartAt = period.StartAt, DrawAt = period.DrawAt,
        Pool = period.Pool, SystemTopUp = period.SystemTopUp, Settled = period.Settled,
        Numbers = ToNumbers(period.Numbers), Carry = period.Carry,
        Actors = period.Actors.Select(pair => ToActor(pair.Key, pair.Value)).ToListSafe(),
        Prizes = period.Prizes.Select(pair => new MarkSixActorPrizesEntityInfo
        {
            ActorId = pair.Key,
            Prizes = pair.Value.Select((prize, index) => new MarkSixPrizeEntityInfo
            {
                Sequence = index + 1L, Hit = prize.Hit, Lingfu = prize.Lingfu,
                Rewards = prize.Rewards.Select((reward, rewardIndex) => new MarkSixRewardEntityInfo
                {
                    Sequence = rewardIndex + 1L, Type = reward.Type,
                    RewardId = reward.Id, Count = reward.Count
                }).ToListSafe()
            }).ToListSafe()
        }).ToListSafe()
    };

    /// <summary>恢复单期号码、投注及逐注奖金，列表顺序全部取显式Sequence。</summary>
    /// <param name="entity">QueryEntity查回的完整单期实体。</param>
    /// <returns>与角色领奖原有调用链一致的运行态期次。</returns>
    private static Period FromPeriod(MarkSixPeriodEntityInfo entity) => new()
    {
        StartAt = entity.StartAt, DrawAt = entity.DrawAt,
        Pool = entity.Pool, SystemTopUp = entity.SystemTopUp, Settled = entity.Settled,
        Numbers = FromNumbers(entity.Numbers), Carry = entity.Carry,
        Actors = ReadMap(entity.Actors, actor => actor.ActorId, FromActor),
        Prizes = ReadMap(entity.Prizes, group => group.ActorId, group =>
            Ordered(group.Prizes, prize => prize.Sequence).Select(prize => new Prize
            {
                Hit = prize.Hit, Lingfu = prize.Lingfu,
                Rewards = Ordered(prize.Rewards, reward => reward.Sequence)
                    .Select(reward => new RewardInfo(reward.Type, reward.RewardId, reward.Count)).ToList()
            }).ToList())
    };

    /// <summary>转换公共或待确认角色镜像，投注及四位数字均映射到独立子类型。</summary>
    /// <param name="actorId">准确角色业务标识。</param>
    /// <param name="actor">运行态角色身份与全部注单。</param>
    /// <returns>主键全部为零的完整角色镜像实体。</returns>
    private static MarkSixActorEntityInfo ToActor(long actorId, Actor actor) => new()
    {
        ActorId = actorId, Name = actor.Name, Level = actor.Level, Job = actor.Job,
        Rebirth = actor.Rebirth, Ascension = actor.Ascension,
        Bets = actor.Bets.Select((bet, index) => new MarkSixBetEntityInfo
        {
            Sequence = index + 1L, At = bet.At, Numbers = ToNumbers(bet.Numbers)
        }).ToListSafe()
    };

    /// <summary>恢复角色身份和原始注单顺序，数据库主键不进入玩法事实。</summary>
    /// <param name="entity">完整角色镜像实体。</param>
    /// <returns>可用于历史展示及角色行确认的独立镜像。</returns>
    private static Actor FromActor(MarkSixActorEntityInfo entity) => new()
    {
        Name = entity.Name, Level = entity.Level, Job = entity.Job,
        Rebirth = entity.Rebirth, Ascension = entity.Ascension,
        Bets = Ordered(entity.Bets, bet => bet.Sequence).Select(bet => new MarkSixBetInfo
        { At = bet.At, Numbers = FromNumbers(bet.Numbers) }).ToList()
    };

    /// <summary>将数字位置转换为独立关联子行，不把数组交给通用实体映射。</summary>
    /// <param name="numbers">已冻结的有序号码。</param>
    /// <returns>包含显式位置和真实数值的安全列表。</returns>
    private static ListSafe<MarkSixDigitEntityInfo> ToNumbers(int[] numbers) =>
        numbers.Select((number, index) => new MarkSixDigitEntityInfo
        { Sequence = index + 1L, Value = number }).ToListSafe();

    /// <summary>按完整连续的位置序列恢复号码，不使用数据库返回顺序。</summary>
    /// <param name="numbers">完整号码关联列表。</param>
    /// <returns>按原位置恢复的独立数字数组。</returns>
    private static int[] FromNumbers(ListSafe<MarkSixDigitEntityInfo> numbers) =>
        Ordered(numbers, number => number.Sequence).Select(number => number.Value).ToArray();

    /// <summary>从安全列表取得一次快照并恢复连续一基顺序，缺项或重复序号直接失败。</summary>
    /// <typeparam name="T">显式关联实体类型。</typeparam>
    /// <param name="values">QueryEntity查回的完整关联列表。</param>
    /// <param name="sequence">该关联类型的顺序字段。</param>
    /// <returns>校验后按顺序排列的独立数组。</returns>
    private static T[] Ordered<T>(ListSafe<T> values, Func<T, long> sequence) where T : class
    {
        if (values is null)
            throw new InvalidDataException("宝彩有序关联列表缺失。");
        T[] snapshot = values.ToList().ToArray();
        if (snapshot.Any(value => value is null))
            throw new InvalidDataException("宝彩有序关联列表含空子项。");
        T[] ordered = snapshot.OrderBy(sequence).ToArray();
        if (ordered.Where((value, index) => sequence(value) != index + 1L).Any())
            throw new InvalidDataException("宝彩关联列表顺序缺失或重复。");
        return ordered;
    }

    /// <summary>将关联列表恢复为业务键字典，拒绝重复角色、期次或贡献记录。</summary>
    /// <typeparam name="T">关联实体类型。</typeparam>
    /// <typeparam name="TKey">非空业务键类型。</typeparam>
    /// <typeparam name="TValue">运行态值类型。</typeparam>
    /// <param name="values">QueryEntity查回的安全列表。</param>
    /// <param name="key">显式业务键字段。</param>
    /// <param name="value">运行态转换函数。</param>
    /// <returns>不共享数据库实体可变成员的业务字典。</returns>
    private static Dictionary<TKey, TValue> ReadMap<T, TKey, TValue>(ListSafe<T> values,
        Func<T, TKey> key, Func<T, TValue> value) where T : class where TKey : notnull
    {
        if (values is null)
            throw new InvalidDataException("宝彩业务键关联列表缺失。");
        Dictionary<TKey, TValue> result = [];
        foreach (T entry in values.ToList())
        {
            if (entry is null || !result.TryAdd(key(entry), value(entry)))
                throw new InvalidDataException("宝彩关联实体含空子项或重复业务键。");
        }
        return result;
    }
}
