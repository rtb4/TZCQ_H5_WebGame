using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>南蛮王由独立窗口边界创建，战斗和掉落交给所属场景调度器。</summary>
public sealed partial class NetworkEngine
{
    private readonly Dictionary<string, CountryWarBossRuntime> countryWarEventBosses = [];

    /// <summary>只包含本进程已发布南蛮王的窗口与清理状态。</summary>
    private sealed class CountryWarBossRuntime
    {
        /// <summary>沿正常怪物规则运行的实体。</summary>
        public required MonsterInfo Monster;
        /// <summary>攻城窗口结束Unix秒。</summary>
        public long End;
        /// <summary>已清除实体表现，仍可由场景时钟清理真实掉落。</summary>
        public bool Closed;
        /// <summary>已经加入公共场景并确保共享时钟，通知失败不重复创建。</summary>
        public bool Published;
    }

    /// <summary>在当前仍有效的窗口各发布一次南蛮王，停服已经错过的窗口不补造怪物。</summary>
    /// <param name="cancellationToken">宿主停止信号。</param><returns>本轮创建及窗口清理完成。</returns>
    private async Task RefreshCountryWarEventBossesAsync(CancellationToken cancellationToken)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        // 清理只遍历至多本国战窗口创建的实体，地物仍归原场景时钟维护到期。
        foreach (var pair in countryWarEventBosses.ToArray())
        {
            CountryWarBossRuntime runtime = pair.Value;
            MonsterInfo monster = runtime.Monster;
            if (runtime.End > now && CountryWarHelper.Phase(config).Phase == 3)
            {
                if (!runtime.Published)
                    await PublishCountryWarEventBossAsync(runtime, cancellationToken).ConfigureAwait(false);
                continue;
            }
            if (!runtime.Published)
            {
                countryWarEventBosses.Remove(pair.Key);
                continue;
            }
            SemaphoreSlim scene = CombatGate(monster.InstanceId, monster.SceneId);
            await scene.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                // 未知数据库提交先沿死亡确认恢复，不能窗口关闭时撤销已消费的真实击杀。
                if (monster.Reserved) continue;
                if (!runtime.Closed)
                {
                    monster.Hp = 0; monster.RespawnAt = 0;
                    monster.TargetActorId = 0; monster.TargetAccountId = 0; monster.TargetEntityHandle = 0;
                    monster.Combat.Effects.Clear(); monster.Combat.ShieldSlows.Clear(); monster.HasCombatEffects = false;
                    runtime.Closed = true;
                    using GameByteWriter removed = new();
                    removed.Double(monster.Handle);
                    await BroadcastCombatAsync(monster.InstanceId, monster.SceneId, 0, 10, removed.ToArray()).ConfigureAwait(false);
                    await PublishBossSceneStateAsync(monster).ConfigureAwait(false);
                }
                if (monster.Drops.Count == 0)
                {
                    monster.Removed = true;
                    if (monsters.TryGetValue((monster.InstanceId, monster.SceneId, 0), out var list)) list.Remove(monster);
                    countryWarEventBosses.Remove(pair.Key);
                    // 完整快照也传达目录移除，不能让已关闭窗口的墓碑留在客户端缓存。
                    await PublishBossSceneStateAsync(monster).ConfigureAwait(false);
                }
            }
            finally
            {
                scene.Release();
                await FlushSwordWallEventsAsync().ConfigureAwait(false);
            }
        }

        var phase = CountryWarHelper.Phase(config);
        if (phase.Phase != 3 || stopping) return;
        int day = ItemUseCountHelper.CurrentDay();
        CountryWarPublicState.DayPlan? plan = CountryWarStore().Read().Plans.GetValueOrDefault($"{phase.Season}:1:{day}");
        if (plan is null) return;
        int city = plan.Cities.Single(value => value.Value == 4).Key;
        JsonElement eventRow = CountryWarHelper.Prop(CountryWarHelper.Row(config, "NationalWarEventConfig", 1),
            city.ToString(CultureInfo.InvariantCulture));
        JsonElement configuredBosses = CountryWarHelper.Prop(eventRow, "boss");
        if (configuredBosses.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("国战南蛮王配置缺失。");
        DateTime localDay = DateTimeOffset.FromUnixTimeSeconds(now).ToOffset(TimeSpan.FromHours(8)).Date;
        foreach (JsonElement boss in configuredBosses.EnumerateArray())
        {
            string clock = CountryWarHelper.Prop(boss, "time").GetString() ?? "";
            TimeSpan spawnTime = TimeSpan.Parse(clock, CultureInfo.InvariantCulture);
            long start = new DateTimeOffset(localDay.Add(spawnTime), TimeSpan.FromHours(8)).ToUnixTimeSeconds();
            long end = CountryWarWindowEnd(localDay, clock);
            if (now < start || now >= end) continue;
            string key = $"{phase.Season}:1:{day}:{city}:{clock}";
            if (CountryWarStore().Read().BossRuns.Contains(key)) continue;
            int monsterId = CountryWarHelper.Int(boss, "bossId");
            int x = CountryWarHelper.Int(boss, "posX"), y = CountryWarHelper.Int(boss, "posY");
            JsonElement scenes = CountryWarHelper.Prop(CountryWarHelper.Row(config, "InstanceConfig", city), "scenes");
            if (scenes.ValueKind != JsonValueKind.Array || scenes.GetArrayLength() != 1)
                throw new InvalidDataException("南蛮王场景配置不唯一。");
            int sceneId = scenes[0].GetInt32();
            SceneInfo map = config.GetMap(city, sceneId);
            if (!map.IsWalkable(x, y)) throw new InvalidDataException("南蛮王坐标不可通行。");
            decimal hp = MonsterHelper.MaximumHp(config, monsterId);
            MonsterSpawn spawn = new(monsterId, x, y, 0)
            {
                Key = "country-war-event:" + key, Count = 1, RespawnSeconds = 0,
                Source = "NationalWarEventConfig[1]", SourceKind = "country-war-event-boss"
            };
            MonsterInfo monster = new()
            {
                Handle = Interlocked.Increment(ref nextMonsterHandle), SceneId = sceneId, InstanceId = city,
                Spawn = spawn, HomeSpawn = spawn, HpMax = hp, Hp = hp, CountryWarSeason = phase.Season
            };
            SemaphoreSlim sceneGate = CombatGate(city, sceneId);
            await sceneGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try { EnsureMonsters(city, sceneId); }
            finally { sceneGate.Release(); }
            // 先原子登记本轮，重启不回放旧生命；所有配置验证均在这一点之前完成。
            await countryWarGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var candidate = CountryWarStore().Copy();
                if (!candidate.BossRuns.Add(key)) continue;
                CountryWarStore().Save(candidate);
            }
            finally { countryWarGate.Release(); }
            // 保存后立刻留下本进程待发布项，后续失败可重试而不产生同一窗口第二个实体。
            CountryWarBossRuntime pending = new() { Monster = monster, End = end };
            countryWarEventBosses.Add(key, pending);
            await PublishCountryWarEventBossAsync(pending, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>发布已持久登记的本轮实体，失败时保留本进程待发布项供后续边界重试。</summary>
    /// <param name="runtime">一个窗口唯一的本地实体。</param><param name="cancellationToken">宿主取消信号。</param>
    /// <returns>实体启动及正常场景广播完成。</returns>
    private async Task PublishCountryWarEventBossAsync(CountryWarBossRuntime runtime, CancellationToken cancellationToken)
    {
        MonsterInfo monster = runtime.Monster;
        SemaphoreSlim gate = CombatGate(monster.InstanceId, monster.SceneId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (runtime.Published) return;
            EnsureMonsters(monster.InstanceId, monster.SceneId);
            var list = monsters[(monster.InstanceId, monster.SceneId, 0)];
            monster.StableIndex = checked(list.Select(value => value.StableIndex).DefaultIfEmpty().Max() + 1);
            list.Add(monster);
            try { StartMonsterTimer(monster); }
            catch
            {
                list.Remove(monster);
                throw;
            }
            runtime.Published = true;
            await BroadcastCombatAsync(monster.InstanceId, monster.SceneId, 0, 4, MonsterState(monster)).ConfigureAwait(false);
            await PublishBossSceneStateAsync(monster).ConfigureAwait(false);
        }
        finally { gate.Release(); }
        await FlushSwordWallEventsAsync().ConfigureAwait(false);
    }

    /// <summary>用对应配置攻城窗口的结束时间约束南蛮王存在时间。</summary>
    /// <param name="day">上海业务日。</param><param name="clock">配置生成时刻。</param><returns>窗口结束Unix秒。</returns>
    private long CountryWarWindowEnd(DateTime day, string clock)
    {
        TimeSpan start = TimeSpan.Parse(clock, CultureInfo.InvariantCulture);
        foreach (JsonElement window in CountryWarHelper.Prop(config.Table("NationalWarBaseConfig"), "warTime").EnumerateArray())
        {
            string[] parts = (window.GetString() ?? "").Split('-');
            if (parts.Length != 2) continue;
            TimeSpan from = TimeSpan.Parse(parts[0], CultureInfo.InvariantCulture);
            TimeSpan to = TimeSpan.Parse(parts[1], CultureInfo.InvariantCulture);
            if (start >= from && start < to)
                return new DateTimeOffset(day.Add(to), TimeSpan.FromHours(8)).ToUnixTimeSeconds();
        }
        throw new InvalidDataException("南蛮王生成时刻不在国战窗口内。");
    }
}
