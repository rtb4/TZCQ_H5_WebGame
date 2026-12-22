using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>独立国战边界调度及原子冻结；不负责全服战斗推进。</summary>
public sealed partial class NetworkEngine
{
    private CountryWarPublicState? countryWarPublic;
    private CancellationTokenSource? countryWarBoundaryStop;
    private Task? countryWarBoundaryTask;
    private Task? countryWarDeliveryTask;
    private long countryWarNextFreeze;
    private bool countryWarFactsDirty = true;

    /// <summary>读取本服公共数据库账本，损坏时启动失败，不用空数据覆盖已有结算。</summary>
    /// <returns>由国战门保护的公共存储。</returns>
    private CountryWarPublicState CountryWarStore() => countryWarPublic ??= new CountryWarPublicState(settings.ServerId);

    /// <summary>在允许新业务前恢复边界和投递清单，再启动独立边界任务。</summary>
    /// <returns>首次恢复完成任务。</returns>
    public async Task StartCountryWarAsync()
    {
        if (countryWarBoundaryTask is not null) throw new InvalidOperationException("国战边界任务已经启动。");
        await countryWarGate.WaitAsync().ConfigureAwait(false);
        try
        {
            CountryWarStore();
            await LoadCountryWarAsync().ConfigureAwait(false);
            EnsureCountryWarBoundariesLocked(DateTimeOffset.UtcNow.ToUnixTimeSeconds(), persistFacts: true);
        }
        finally { countryWarGate.Release(); }
        countryWarBoundaryStop = new CancellationTokenSource();
        countryWarBoundaryTask = RunCountryWarBoundariesAsync(countryWarBoundaryStop.Token);
        countryWarDeliveryTask = RunCountryWarDeliveriesAsync(countryWarBoundaryStop.Token);
    }

    /// <summary>停止新结算与投递并等待在途账号操作，供宿主最终存档前调用。</summary>
    /// <returns>边界任务完全退出。</returns>
    public async Task StopCountryWarAsync()
    {
        countryWarBoundaryStop?.Cancel();
        await Task.WhenAll(new[] { countryWarBoundaryTask, countryWarDeliveryTask }
            .Where(value => value is not null).Cast<Task>()).ConfigureAwait(false);
        countryWarBoundaryTask = null;
        countryWarDeliveryTask = null;
        countryWarBoundaryStop?.Dispose();
        countryWarBoundaryStop = null;
    }

    /// <summary>按最近边界唤醒，最多每30秒重试邮件，不扫描或驱动怪物战斗。</summary>
    /// <param name="cancellationToken">宿主停止信号。</param><returns>任务停止。</returns>
    private async Task RunCountryWarBoundariesAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await countryWarGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    await LoadCountryWarAsync().ConfigureAwait(false);
                    // 账本里只有赛季/方案/冻结/投递是权威事实；投影与事件在角色行里已有副本，
                    // 到边界冻结时再一次性同步即可，不能每 30 秒重写整张图（单次约 7 秒）。
                    EnsureCountryWarBoundariesLocked(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                }
                finally { countryWarGate.Release(); }
                await RefreshCountryWarEventBossesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                // 数据库失败保留已确认快照及outbox，不把部分失败当作边界已完成。
                UIMessage.SendLogger($"国战边界或投递未完成，保留待重试事实：{ex.GetType().Name}。");
            }
            try
            {
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                long next = CountryWarNextBoundary(now);
                await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(next - now, 1, 30)), cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
        }
    }

    /// <summary>独立每30秒重试投递，离线数据库等待不阻塞事件窗口和边界推进。</summary>
    /// <param name="cancellationToken">宿主停止信号。</param><returns>投递任务退出。</returns>
    private async Task RunCountryWarDeliveriesAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await DeliverCountryWarOutboxAsync(cancellationToken).ConfigureAwait(false);
                await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                UIMessage.SendLogger($"国战投递轮次未完成：{ex.GetType().Name}。");
                try { await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false); }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
            }
        }
    }

    /// <summary>从配置计算下一零点、选阵营、攻城窗口及22:30边界，不依赖场景人数。</summary>
    /// <param name="now">当前Unix秒。</param><returns>未来最近唤醒秒。</returns>
    private long CountryWarNextBoundary(long now)
    {
        DateTimeOffset local = DateTimeOffset.FromUnixTimeSeconds(now).ToOffset(TimeSpan.FromHours(8));
        List<long> boundaries = [new DateTimeOffset(local.Date.AddDays(1), TimeSpan.FromHours(8)).ToUnixTimeSeconds()];
        foreach (string time in new[] { "12:30", "13:00", "19:00", "20:00", "22:30" })
        {
            DateTimeOffset boundary = new(local.Date.Add(TimeSpan.Parse(time, CultureInfo.InvariantCulture)), TimeSpan.FromHours(8));
            if (boundary.ToUnixTimeSeconds() > now) boundaries.Add(boundary.ToUnixTimeSeconds());
        }
        foreach (JsonProperty row in config.Table("NationalWarTimeConfig").EnumerateObject())
        {
            var schedule = CountryWarHelper.Schedule(config, int.Parse(row.Name, CultureInfo.InvariantCulture));
            if (schedule.CampStart > now) boundaries.Add(schedule.CampStart);
            if (schedule.WarStart > now) boundaries.Add(schedule.WarStart);
            if (schedule.End > now) boundaries.Add(schedule.End);
        }
        return boundaries.Min();
    }

    /// <summary>持国战门按时间顺序补齐所有已到边界；每次保存成功后才公开新方案和结算。</summary>
    /// <param name="now">当前Unix秒，停服期间只补结已有事实。</param>
    /// <param name="persistFacts">
    /// 是否允许把角色投影/事件写回公共账本。整张公共实体图重写实测 5~9 秒，
    /// 只能在后台边界轮次做；玩家提交路径只做内存判定，否则每次修炼都要等上一笔的账本落库。
    /// 真到边界（冻结/结算）时任何路径都必须先同步，避免按过期投影冻结。
    /// </param>
    private void EnsureCountryWarBoundariesLocked(long now, bool persistFacts = false)
    {
        if (!countryWarUncertainActors.IsEmpty)
            throw new GameplayException("国战角色存档尚待确认，边界结算暂停。");
        bool due = now >= countryWarNextFreeze;
        // 请求路径未到边界时直接返回：脏事实留给 ≤30 秒的边界轮次统一落库。
        if (!due && !persistFacts)
            return;
        SyncCountryWarFactsLocked();
        if (!due) return;
        CountryWarPublicState store = CountryWarStore();
        CountryWarPublicState.State candidate = store.Copy();
        bool changed = false;
        foreach (JsonProperty configured in config.Table("NationalWarTimeConfig").EnumerateObject()
                     .OrderBy(value => int.Parse(value.Name, CultureInfo.InvariantCulture)))
        {
            int season = int.Parse(configured.Name, CultureInfo.InvariantCulture);
            var schedule = CountryWarHelper.Schedule(config, season);
            if (schedule.Start > now) break;
            if (!candidate.Seasons.TryGetValue(season, out var state))
            {
                state = new CountryWarPublicState.SeasonState();
                candidate.Seasons.Add(season, state);
                changed = true;
            }
            // 选阵营开始前冻结报名者前21名；即使无人报名也记录空分配完成。
            if (!state.InitialAssigned && schedule.CampStart <= now)
            {
                AssignCountryWarInitial(candidate, state, season, schedule.CampStart);
                changed = true;
            }
            if (schedule.WarStart <= now && state.Final is null)
                changed |= AssignCountryWarUnchosen(candidate, state, season, schedule.WarStart);
            DateTimeOffset firstDay = DateTimeOffset.FromUnixTimeSeconds(schedule.WarStart).ToOffset(TimeSpan.FromHours(8));
            DateTimeOffset lastDay = DateTimeOffset.FromUnixTimeSeconds(Math.Min(now, schedule.End)).ToOffset(TimeSpan.FromHours(8));
            for (DateTime day = firstDay.Date; day <= lastDay.Date; day = day.AddDays(1))
            {
                long dayStart = new DateTimeOffset(day, TimeSpan.FromHours(8)).ToUnixTimeSeconds();
                if (dayStart > now) break;
                int businessDay = int.Parse(day.ToString("yyyyMMdd", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
                const int story = 1;
                string planKey = $"{season}:{story}:{businessDay}";
                if (!candidate.Plans.ContainsKey(planKey))
                {
                    candidate.Plans.Add(planKey, CreateCountryWarDayPlan(candidate.Seed, season, story, businessDay));
                    changed = true;
                }
                long edge = new DateTimeOffset(day.AddHours(22).AddMinutes(30), TimeSpan.FromHours(8)).ToUnixTimeSeconds();
                if (edge < schedule.WarStart || edge > schedule.End || edge > now ||
                    state.Days.Any(value => value.At == edge)) continue;
                CountryWarPublicState.Settlement snapshot = FreezeCountryWarDay(candidate, state, season, story, businessDay, edge);
                state.Days.Add(snapshot);
                state.Positions = snapshot.Participants.Where(value => value.Position <= 3)
                    .ToDictionary(value => value.ActorId, value => value.Position);
                state.PositionAt = edge;
                QueueCountryWarDay(candidate, season, snapshot);
                if (edge == schedule.End)
                {
                    // 末日日结与季结先冻结；清理排在季结投递之前，永久附件保留。
                    state.Final = snapshot.Clone();
                    int finalCity = CountryWarHelper.Int(CountryWarHelper.Row(config, "NationalWarStoryConfig", story), "finalFbId");
                    state.Final.Camps = snapshot.Camps.OrderByDescending(camp =>
                        snapshot.Cities.GetValueOrDefault(finalCity) == camp).ToList();
                    QueueCountryWarFinal(candidate, season, state.Final);
                }
                changed = true;
            }
        }
        if (changed)
            store.Save(candidate);
        countryWarNextFreeze = CountryWarNextBoundary(now);
    }

    /// <summary>把角色行已经确认的事件及投影同步到公共数据库账本；失败时保留脏标记并暂停新边界。</summary>
    private void SyncCountryWarFactsLocked()
    {
        if (!countryWarFactsDirty) return;
        long startedAt = Environment.TickCount64;
        var candidate = CountryWarStore().Copy();
        foreach (RoleInfo role in countryWarRoles.Values)
        {
            candidate.Projections[role.ActorId] = role.Game.CountryWar.Projections.Select(value => value.Clone()).ToList();
            candidate.Events[role.ActorId] = role.Game.CountryWar.Events.Select(value => value.Clone()).ToList();
        }
        CountryWarStore().Save(candidate);
        countryWarFactsDirty = false;
        long elapsed = Environment.TickCount64 - startedAt;
        if (elapsed >= 400)
            UIMessage.SendLogger($"国战账本同步 {elapsed}ms（仅后台边界轮次，玩家提交不再等待）。");
    }

    /// <summary>经济候选变更前先冻结已经结束的赛季，再清理准确旧季专属实例，防止延迟投递间隙消费。</summary>
    /// <param name="candidate">持账号门的独立角色候选；尚未执行当前业务变更。</param>
    /// <returns>必要边界冻结和候选清理完成，清理本身由外层角色行提交。</returns>
    private async Task PrepareCountryWarChangeAsync(RoleInfo candidate)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        bool due = config.Table("NationalWarTimeConfig").EnumerateObject().Any(row =>
        {
            int season = int.Parse(row.Name, CultureInfo.InvariantCulture);
            long end = CountryWarHelper.Schedule(config, season).End;
            return end <= now && candidate.CreatedAt <= end &&
                !candidate.Game.Claims.Contains($"country-war:{season}:cleanup:{candidate.ActorId}");
        });
        if (!due) return;
        await countryWarGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await LoadCountryWarAsync().ConfigureAwait(false);
            EnsureCountryWarBoundariesLocked(now);
            ExpireEndedCountryWarItems(candidate);
        }
        finally { countryWarGate.Release(); }
    }

    /// <summary>仅根据已经冻结发布的季结再清理候选，防止业务替换Game时恢复已到期物品。</summary>
    /// <param name="candidate">持账号门且完成当前业务内存变更的独立候选。</param>
    private void ExpireEndedCountryWarItems(RoleInfo candidate)
    {
        // 尚未恢复的公共账本不能由无锁候选路径创建；到期经济入口会先经过Prepare。
        if (countryWarPublic is null) return;
        foreach (var season in CountryWarStore().Read().Seasons.Where(value => value.Value.Final is not null))
        {
            // 不因候选已带清理键跳过实例扫描，替换Game的调用仍可能重新引入旧季实例。
            CountryWarHelper.ExpireSeasonItems(candidate, config, season.Key);
            candidate.Game.Claims.Add($"country-war:{season.Key}:cleanup:{candidate.ActorId}");
        }
    }

    /// <summary>稳定散列替代进程随机和GetHashCode，重启不改变抽样或分组。</summary>
    /// <param name="season">赛季。</param><param name="story">剧本。</param><param name="day">业务日。</param>
    /// <param name="value">候选城池、阵营或角色。</param><returns>可排序稳定随机键。</returns>
    private string CountryWarRandomKey(int season, int story, int day, long value) =>
        CountryWarRandomKey(CountryWarStore().Read().Seed, season, story, day, value);

    /// <summary>计算指定公共种子的确定性随机键。</summary>
    /// <param name="seed">公共持久种子。</param><param name="season">赛季。</param><param name="story">剧本。</param>
    /// <param name="day">业务日。</param><param name="value">候选编号。</param><returns>十六进制散列。</returns>
    private static string CountryWarRandomKey(long seed, int season, int story, int day, long value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            FormattableString.Invariant($"{seed}:{season}:{story}:{day}:{value}"))));

    /// <summary>只在25座可争夺城中无放回抽取五座，每种事件恰好一个。</summary>
    /// <param name="seed">持久种子。</param><param name="season">赛季。</param><param name="story">剧本。</param>
    /// <param name="day">业务日。</param><returns>待保存事件方案。</returns>
    private CountryWarPublicState.DayPlan CreateCountryWarDayPlan(long seed, int season, int story, int day)
    {
        int[] cities = CountryWarHelper.Row(config, "NationalWarEventConfig", story).EnumerateObject()
            .Select(value => int.Parse(value.Name, CultureInfo.InvariantCulture))
            .OrderBy(city => CountryWarRandomKey(seed, season, story, day, city), StringComparer.Ordinal).Take(5).ToArray();
        if (cities.Length != 5) throw new InvalidDataException("国战事件候选城不足五座。");
        return new CountryWarPublicState.DayPlan
        {
            Season = season, Story = story, Day = day,
            Cities = cities.Select((city, index) => (city, Event: index + 1)).ToDictionary(value => value.city, value => value.Event)
        };
    }

    /// <summary>按边界前的已保存投影构建参与者，当前属性不参与历史补结算。</summary>
    /// <param name="season">赛季。</param><param name="edge">边界Unix秒。</param>
    /// <param name="state">当前公共候选中的阵营分配。</param><returns>冻结个人事实。</returns>
    private List<CountryWarPublicState.Participant> CountryWarParticipantsAt(int season, long edge,
        CountryWarPublicState.SeasonState state)
    {
        List<CountryWarPublicState.Participant> participants = [];
        foreach (RoleInfo role in countryWarRoles.Values)
        {
            CountryWarProjectionInfo? projection = role.Game.CountryWar.Projections
                .Where(value => value.Season == season && value.At < checked(edge * 1000))
                .OrderByDescending(value => value.At).FirstOrDefault();
            if (projection is null || projection.Story == 0) continue;
            int camp = projection.Camp > 0 ? projection.Camp : state.Assignments.GetValueOrDefault(role.ActorId);
            participants.Add(new CountryWarPublicState.Participant
            {
                ActorId = role.ActorId, AccountId = role.AccountId, Name = projection.Name, Story = projection.Story,
                Camp = camp, Power = projection.Power, DisplayedLevel = projection.DisplayedLevel
            });
        }
        return participants;
    }

    /// <summary>在选阵营边界随机均衡分配真实战力前21名，并冻结各组前三官职。</summary>
    /// <param name="candidate">公共候选。</param><param name="state">赛季候选。</param>
    /// <param name="season">赛季。</param><param name="edge">选阵营开始Unix秒。</param>
    private void AssignCountryWarInitial(CountryWarPublicState.State candidate, CountryWarPublicState.SeasonState state,
        int season, long edge)
    {
        var top = CountryWarParticipantsAt(season, edge, state).OrderByDescending(value => value.Power)
            .ThenBy(value => value.ActorId).Take(21)
            .OrderBy(value => CountryWarRandomKey(candidate.Seed, season, value.Story, 0, value.ActorId), StringComparer.Ordinal).ToArray();
        for (int index = 0; index < top.Length; index++)
        {
            top[index].Camp = index % 7 + 1;
            state.Assignments[top[index].ActorId] = top[index].Camp;
        }
        state.Positions = top.GroupBy(value => value.Camp).SelectMany(group =>
                group.OrderByDescending(value => value.Power).ThenBy(value => value.ActorId)
                    .Take(3).Select((value, index) => (value.ActorId, Position: index + 1)))
            .ToDictionary(value => value.ActorId, value => value.Position);
        state.PositionAt = edge;
        state.InitialAssigned = true;
    }

    /// <summary>争夺开始后，将未选择阵营者随机放入仍有名额的阵营。</summary>
    /// <param name="candidate">公共候选。</param><param name="state">赛季候选。</param>
    /// <param name="season">赛季。</param><param name="edge">争夺开始Unix秒。</param><returns>是否补充分配。</returns>
    private bool AssignCountryWarUnchosen(CountryWarPublicState.State candidate, CountryWarPublicState.SeasonState state,
        int season, long edge)
    {
        List<CountryWarPublicState.Participant> participants = CountryWarParticipantsAt(season, edge, state);
        int cap = Math.Max(1, (participants.Count + 6) / 7);
        bool changed = false;
        foreach (var role in participants.Where(value => value.Camp == 0)
                     .OrderBy(value => CountryWarRandomKey(candidate.Seed, season, value.Story, 1, value.ActorId), StringComparer.Ordinal))
        {
            int camp = Enumerable.Range(1, 7).Where(value => participants.Count(member => member.Camp == value) < cap)
                .OrderBy(value => CountryWarRandomKey(candidate.Seed, season, role.Story, 2, role.ActorId + value), StringComparer.Ordinal).First();
            role.Camp = camp;
            state.Assignments[role.ActorId] = camp;
            changed = true;
        }
        return changed;
    }

    /// <summary>冻结22:30归属、累计积分、官职和个人资格。</summary>
    /// <param name="candidate">公共候选。</param><param name="state">赛季。</param><param name="season">赛季号。</param>
    /// <param name="story">剧本。</param><param name="day">业务日。</param><param name="edge">边界Unix秒。</param>
    /// <returns>不可重算的完整快照。</returns>
    private CountryWarPublicState.Settlement FreezeCountryWarDay(CountryWarPublicState.State candidate,
        CountryWarPublicState.SeasonState state, int season, int story, int day, long edge)
    {
        var snapshot = new CountryWarPublicState.Settlement
        {
            At = edge, Day = day,
            Participants = CountryWarParticipantsAt(season, edge, state).Where(value => value.Camp > 0).ToList(),
            Scores = Enumerable.Range(1, 7).ToDictionary(camp => camp,
                camp => state.Days.LastOrDefault()?.Scores.GetValueOrDefault(camp) ?? 0)
        };
        CountryWarEventInfo[] events = countryWarRoles.Values.SelectMany(role => role.Game.CountryWar.Events)
            .Where(value => value.Season == season && value.Story == story && value.At < checked(edge * 1000)).ToArray();
        snapshot.Cities = events.Where(value => value.Kind == "capture").GroupBy(value => value.City)
            .ToDictionary(group => group.Key, group => group.MaxBy(value => value.Sequence)!.Camp);
        CountryWarPublicState.DayPlan plan = candidate.Plans[$"{season}:{story}:{day}"];
        foreach (var city in snapshot.Cities)
        {
            int score = CountryWarHelper.MapRows(config, story, city.Key)
                .Where(row => CountryWarHelper.Int(row, "type") == 6).Sum(row => CountryWarHelper.Int(row, "param1"));
            snapshot.Scores[city.Value] = checked(snapshot.Scores[city.Value] + score *
                (plan.Cities.GetValueOrDefault(city.Key) == 2 ? 2L : 1L));
        }
        long dayStart = new DateTimeOffset(DateTime.ParseExact(day.ToString(CultureInfo.InvariantCulture), "yyyyMMdd",
            CultureInfo.InvariantCulture), TimeSpan.FromHours(8)).ToUnixTimeSeconds() * 1000;
        foreach (var role in snapshot.Participants)
        {
            role.Participated = events.Any(value => value.ActorId == role.ActorId && value.At >= dayStart &&
                value.Kind is "capture" or "participate");
            role.Position = 6;
        }
        foreach (var group in snapshot.Participants.GroupBy(value => value.Camp))
            foreach (var member in group.OrderByDescending(value => value.Power).ThenBy(value => value.ActorId)
                         .Take(3).Select((value, index) => (Role: value, Position: index + 1)))
                member.Role.Position = member.Position;
        foreach (var role in snapshot.Participants.Where(value => value.Position == 6))
        {
            CountryWarEventInfo? appointed = events.Where(value => value.Kind == "appoint" &&
                value.ActorId == role.ActorId && value.Camp == role.Camp).MaxBy(value => value.Sequence);
            if (appointed?.Position is 4 or 5) role.Position = appointed.Position;
        }
        snapshot.Camps = Enumerable.Range(1, 7)
            .OrderByDescending(camp => snapshot.Scores[camp])
            .ThenByDescending(camp => snapshot.Cities.Count(value => value.Value == camp)).ThenBy(camp => camp).ToList();
        return snapshot;
    }

    /// <summary>为当天真实参与者生成日排名及天降恩赐邮件，键与奖励一起冻结。</summary>
    /// <param name="candidate">公共候选。</param><param name="season">赛季。</param><param name="snapshot">冻结日快照。</param>
    private void QueueCountryWarDay(CountryWarPublicState.State candidate, int season, CountryWarPublicState.Settlement snapshot)
    {
        var plan = candidate.Plans[$"{season}:1:{snapshot.Day}"];
        int blessingCity = plan.Cities.Single(value => value.Value == 3).Key;
        int blessingCamp = snapshot.Cities.GetValueOrDefault(blessingCity);
        foreach (var role in snapshot.Participants.Where(value => value.Participated))
        {
            int rank = snapshot.Camps.IndexOf(role.Camp) + 1;
            int type = rank == 1 ? 1 : rank <= 3 ? 2 : 3;
            JsonElement row = CountryWarHelper.Prop(CountryWarHelper.Prop(
                CountryWarHelper.Row(config, "NationalWarDayRewardConfig", role.Story), type.ToString(CultureInfo.InvariantCulture)), "1");
            QueueCountryWarMail(candidate, role, season, snapshot.At, $"country-war:{season}:{snapshot.Day}:day:{role.ActorId}",
                "国战每日排名奖励", $"本阵营当日累计积分排名第{rank}，附件按22:30快照结算。",
                RewardHelper.Read(CountryWarHelper.Prop(row, "rewards")));
            if (role.Camp == blessingCamp)
                QueueCountryWarMail(candidate, role, season, snapshot.At, $"country-war:{season}:{snapshot.Day}:blessing:{role.ActorId}",
                    "国战天降恩赐", "所属城池天降恩赐，当天真实参与国战的成员获得配置奖励。",
                    RewardHelper.Read(CountryWarHelper.Prop(CountryWarHelper.Prop(
                        CountryWarHelper.Row(config, "NationalWarEventConfig", role.Story), blessingCity.ToString(CultureInfo.InvariantCulture)), "rewards")));
        }
    }

    /// <summary>先安排所有角色旧季清理，再为UI战令40级参与者生成国家与最终官职奖励。</summary>
    /// <param name="candidate">公共候选。</param><param name="season">赛季。</param><param name="snapshot">末日快照。</param>
    private void QueueCountryWarFinal(CountryWarPublicState.State candidate, int season, CountryWarPublicState.Settlement snapshot)
    {
        foreach (RoleInfo role in countryWarRoles.Values)
            candidate.Outbox.Add(new CountryWarPublicState.Delivery
            {
                Key = $"country-war:{season}:cleanup:{role.ActorId}", Kind = "cleanup", ActorId = role.ActorId,
                AccountId = role.AccountId, Season = season, SentAt = snapshot.At
            });
        int requiredLevel = CountryWarHelper.Int(config.Table("NationalWarBaseConfig"), "resultTokenLv");
        foreach (var role in snapshot.Participants.Where(value => value.DisplayedLevel >= requiredLevel))
        {
            int rank = snapshot.Camps.IndexOf(role.Camp) + 1;
            JsonElement table = CountryWarHelper.Row(config, "NationalWarSettleRewardConfig", role.Story);
            JsonElement country = CountryWarHelper.Prop(CountryWarHelper.Prop(table, "1"), rank.ToString(CultureInfo.InvariantCulture));
            QueueCountryWarMail(candidate, role, season, snapshot.At, $"country-war:{season}:country:{role.ActorId}",
                "国战赛季国家奖励", $"赛季结束，本阵营最终排名第{rank}，按冻结的战令资格结算。",
                RewardHelper.Read(CountryWarHelper.Prop(country, "rewards")));
            if (role.Position is >= 1 and <= 3)
            {
                JsonElement position = CountryWarHelper.Prop(CountryWarHelper.Prop(table,
                    (role.Position + 1).ToString(CultureInfo.InvariantCulture)), rank.ToString(CultureInfo.InvariantCulture));
                QueueCountryWarMail(candidate, role, season, snapshot.At, $"country-war:{season}:position:{role.ActorId}",
                    "国战赛季官职奖励", "按末日22:30冻结的最终官职和阵营名次发放。",
                    RewardHelper.Read(CountryWarHelper.Prop(position, "rewards")));
            }
        }
    }

    /// <summary>把准确奖励复制入待投递清单，不在公共门内获取任何账号门。</summary>
    /// <param name="candidate">公共候选。</param><param name="role">冻结参与者。</param><param name="season">赛季。</param>
    /// <param name="at">投递时间。</param><param name="key">稳定键。</param><param name="title">标题。</param>
    /// <param name="context">正文。</param><param name="rewards">准确配置奖励。</param>
    private static void QueueCountryWarMail(CountryWarPublicState.State candidate, CountryWarPublicState.Participant role,
        int season, long at, string key, string title, string context, IEnumerable<RewardInfo> rewards)
    {
        candidate.Outbox.Add(new CountryWarPublicState.Delivery
        {
            Key = key, ActorId = role.ActorId, AccountId = role.AccountId, Season = season, SentAt = at,
            Title = title, Context = context, Rewards = rewards.ToList()
        });
    }

    /// <summary>共享门外按账号逐项投递，成功保存角色行及去重键后再确认公共outbox。</summary>
    /// <param name="cancellationToken">停止时不开始新项。</param><returns>本轮投递完成。</returns>
    private async Task DeliverCountryWarOutboxAsync(CancellationToken cancellationToken)
    {
        // 同一角色清理优先，随后邮件；历史日奖重试也会过滤已经到期的专属附件。
        var pending = CountryWarStore().Read().Outbox.OrderBy(value => value.Kind == "cleanup" ? 0 : 1)
            .ThenBy(value => value.SentAt).ThenBy(value => value.Key, StringComparer.Ordinal).ToArray();
        HashSet<long> failed = [];
        foreach (var delivery in pending)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (failed.Contains(delivery.ActorId)) continue;
            SemaphoreSlim gate = AccountGate(delivery.AccountId);
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await CommitCountryWarRoleAsync(delivery.AccountId, delivery.ActorId, role =>
                {
                    if (delivery.Kind == "cleanup")
                    {
                        if (role.Game.Claims.Contains(delivery.Key)) return;
                        CountryWarHelper.ExpireSeasonItems(role, config, delivery.Season);
                        role.Game.Claims.Add(delivery.Key);
                        return;
                    }
                    bool expired = CountryWarStore().Read().Seasons.GetValueOrDefault(delivery.Season)?.Final is not null;
                    RewardInfo[] rewards = delivery.Rewards.Where(value =>
                        !expired || value.Type != 1 || !CountryWarHelper.IsSeasonItem(value.Id)).ToArray();
                    string context = delivery.Context + (rewards.Length != delivery.Rewards.Count ?
                        "\n本赛季已结束，玩法专属附件已到期，永久附件保留。" : "");
                    MailHelper.Add(role, config, delivery.Key, delivery.Title, context, rewards,
                        delivery.Season, delivery.SentAt);
                }).ConfigureAwait(false);
                // 锁顺序始终账号门到国战门；确认失败留下outbox，下轮角色去重事实阻止重发。
                await countryWarGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    var candidate = CountryWarStore().Copy();
                    candidate.Outbox.RemoveAll(value => value.Key == delivery.Key);
                    CountryWarStore().Save(candidate);
                }
                finally { countryWarGate.Release(); }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                failed.Add(delivery.ActorId);
                UIMessage.SendLogger($"国战角色 {delivery.ActorId} 投递保留重试：{ex.GetType().Name}。");
            }
            finally { gate.Release(); }
        }
    }

    /// <summary>读取系统分配的阵营。</summary>
    /// <param name="season">赛季。</param><param name="actorId">角色。</param><returns>阵营或零。</returns>
    private int CountryWarAssignedCamp(int season, long actorId) =>
        CountryWarStore().Read().Seasons.GetValueOrDefault(season)?.Assignments.GetValueOrDefault(actorId) ?? 0;

    /// <summary>查询角色行及尚待角色提交的公共阵营分配。</summary>
    /// <param name="role">角色快照。</param><param name="season">赛季。</param><returns>有效阵营。</returns>
    private int EffectiveCountryWarCamp(RoleInfo role, int season) =>
        role.Game.CountryWar.Camp > 0 ? role.Game.CountryWar.Camp : CountryWarAssignedCamp(season, role.ActorId);

    /// <summary>查询已保存方案中的当日事件，未进入争夺期返回零。</summary>
    /// <param name="season">赛季。</param><param name="story">剧本。</param><param name="city">城市。</param>
    /// <returns>事件1..5或零。</returns>
    private int CountryWarCityEvent(int season, int story, int city)
    {
        int day = ItemUseCountHelper.CurrentDay();
        return CountryWarStore().Read().Plans.GetValueOrDefault($"{season}:{story}:{day}")?.Cities.GetValueOrDefault(city) ?? 0;
    }

    /// <summary>只对神火事件城内的配置图腾提供双倍伤害。</summary>
    /// <param name="role">真实伤害来源主人。</param><param name="instanceId">目标副本。</param>
    /// <param name="monsterId">目标模板。</param><returns>伤害倍率1或2。</returns>
    private int CountryWarStatueDamageMultiplier(RoleInfo role, int instanceId, int monsterId) =>
        CountryWarIsTotem(instanceId, monsterId) && CountryWarCityEvent(
            CountryWarHelper.Phase(role, config).Season, 1, instanceId) == 5 ? 2 : 1;

    /// <summary>判断准确模板是否为本城配置图腾，供死亡确认后立即复生活跃实体。</summary>
    /// <param name="instanceId">准确副本。</param><param name="monsterId">怪物模板。</param><returns>属于本城图腾。</returns>
    private bool CountryWarIsTotem(int instanceId, int monsterId) =>
        CountryWarHelper.MapRows(config, 1, instanceId).Any(row =>
            CountryWarHelper.Int(row, "type") == 1 && CountryWarHelper.Int(row, "param1") == monsterId) ||
        // 本国主城 31401~31407 的城内配置只有传送点和出生点、没有 type=1 图腾，
        // 本服为 121 族「冲锋陷阵1~3」补了一座终极城主雕像，它同样要累计撼动次数并在死亡后立即复位。
        monsterId == CountryWarStatueTemplate && CountryWarHelper.Cities(config, 1).Contains(instanceId);

    /// <summary>本国主城补入的城主雕像模板，既是撼动神像任务目标，也走图腾的复生链。</summary>
    private const int CountryWarStatueTemplate = 784008;

    /// <summary>真实任务或伤害结算写入候选参与事实，打开窗口不能调用此入口。</summary>
    /// <param name="candidate">独立角色候选。</param>
    private void CountryWarRecordParticipation(RoleInfo candidate)
    {
        var state = CountryWarHelper.Current(candidate, config);
        if (CountryWarHelper.Phase(candidate, config).Phase == 3 && state.Story > 0 && state.Camp > 0)
            CountryWarHelper.RecordParticipation(candidate, config);
    }
}
