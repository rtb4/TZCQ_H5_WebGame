using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>飞升之路配置、波次、临时强化与角色JSON事实。</summary>
internal static class AscensionRoadHelper
{
    private const int MaximumLayers = 36;
    private const int MaximumWaves = 8;

    /// <summary>切换日快照；当天新通关不能提前提高按昨日进度计算的扫荡奖励。</summary>
    /// <param name="role">独立角色候选。</param>
    internal static void RefreshDay(RoleInfo role)
    {
        AscensionRoadState state = role.Game.AscensionRoad;
        int day = ItemUseCountHelper.CurrentDay();
        if (state.ProgressDay == day) return;
        // 首次建立业务日不回填历史资格；之后离线多日也保留最后已完成的最高进度。
        state.PreviousDayProgress = state.ProgressDay == 0 ? [] : new(state.Progress);
        state.ProgressDay = day;
    }

    /// <summary>确认副本和场景精确对应路线模板，不能仅以同一场景号开放其他副本。</summary>
    /// <param name="config">包含准确实例场景映射的固定配置。</param>
    /// <param name="instanceId">客户端副本模板。</param><param name="sceneId">客户端场景模板。</param>
    /// <returns>属于六路36层时为真。</returns>
    internal static bool IsMap(GameConfig config, int instanceId, int sceneId)
    {
        int road = instanceId / 100 - 320;
        if (road is < 1 or > 6 || instanceId % 100 is < 1 or > MaximumLayers ||
            !config.Table("InstanceConfig").TryGetProperty(
                instanceId.ToString(CultureInfo.InvariantCulture), out JsonElement instance) ||
            !instance.TryGetProperty("scenes", out JsonElement scenes) ||
            scenes.ValueKind != JsonValueKind.Array || scenes.GetArrayLength() != 1)
            return false;
        // 同一路线不同层也可能使用不同场景，识别必须与实际挑战入口共用配置映射。
        return scenes[0].GetInt32() == sceneId;
    }

    /// <summary>取得已保存挑战的准确入口，不使用客户端指定的实例或坐标。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定实例目录。</param>
    /// <returns>当前挑战的配置入口。</returns>
    internal static AscensionRoadEntryRequest Entry(RoleInfo role, GameConfig config)
    {
        AscensionRoadChallengeState challenge = RequireChallenge(role);
        JsonElement row = LayerRule(config, challenge.RoadId, challenge.Layer);
        int instance = row.GetProperty("fbId").GetInt32();
        int scene = config.Table("InstanceConfig").GetProperty(instance.ToString(CultureInfo.InvariantCulture))
            .GetProperty("scenes")[0].GetInt32();
        return new(challenge.RoadId, challenge.Layer, instance, scene,
            row.GetProperty("timeLimit").GetInt32(),
            config.Table("AscensionRoadMiscConfig").GetProperty("readyTime").GetInt32(), MaximumWaves);
    }

    /// <summary>读取当前UTC+8日剩余扫荡次数。</summary>
    /// <param name="role">角色快照。</param><param name="config">固定路线杂项配置。</param>
    /// <returns>非负剩余次数。</returns>
    internal static int SweepRemaining(RoleInfo role, GameConfig config)
    {
        int maximum = config.Table("AscensionRoadMiscConfig").GetProperty("sweepTimes").GetInt32();
        int used = role.Game.AscensionRoad.SweepDay == ItemUseCountHelper.CurrentDay()
            ? role.Game.AscensionRoad.SweepsUsed : 0;
        return Math.Max(0, maximum - used);
    }

    /// <summary>按毫秒截止时间计算下一次挑战冷却，向上取整避免提前开放。</summary>
    /// <param name="role">角色快照。</param><param name="nowUnixMilliseconds">当前UTC毫秒。</param>
    /// <returns>剩余整数秒。</returns>
    internal static int CooldownSeconds(RoleInfo role, long nowUnixMilliseconds) =>
        checked((int)Math.Clamp((role.Game.AscensionRoad.CooldownUntilUnixMilliseconds - nowUnixMilliseconds + 999) / 1000, 0, int.MaxValue));

    /// <summary>验证路线门槛及当前可挑战层，并建立待地图入口确认的角色挑战事实。</summary>
    /// <param name="role">候选角色。</param><param name="config">路线、实例及系统配置。</param>
    /// <param name="roadId">客户端路线编号。</param><param name="nowUnixMilliseconds">统一的当前UTC毫秒。</param>
    /// <returns>供地图适配器验证归属并进入配置实例的挑战参数。</returns>
    internal static AscensionRoadEntryRequest BeginChallenge(RoleInfo role, GameConfig config, int roadId,
        long nowUnixMilliseconds)
    {
        RefreshDay(role);
        RequireRoadUnlocked(role, config, roadId);
        AscensionRoadState state = role.Game.AscensionRoad;
        if (state.Challenge is not null)
            throw new GameplayException("已有飞升之路挑战正在进行。");
        if (CooldownSeconds(role, nowUnixMilliseconds) > 0)
            throw new GameplayException("飞升之路挑战仍在冷却中。");
        int layer = state.Progress.GetValueOrDefault(roadId) + 1;
        if (layer > MaximumLayers)
            throw new GameplayException("该路线已经全部通关。");
        JsonElement layerRule = LayerRule(config, roadId, layer);
        JsonElement instance = config.Table("InstanceConfig").GetProperty(
            layerRule.GetProperty("fbId").GetInt32().ToString(CultureInfo.InvariantCulture));
        JsonElement scenes = instance.GetProperty("scenes");
        if (scenes.ValueKind != JsonValueKind.Array || scenes.GetArrayLength() != 1)
            throw new GameplayException("该路线实例没有唯一确认的场景配置。");
        int sceneId = scenes[0].GetInt32();
        int timeLimit = layerRule.GetProperty("timeLimit").GetInt32();
        int readyTime = config.Table("AscensionRoadMiscConfig").GetProperty("readyTime").GetInt32();
        if (timeLimit <= 0 || readyTime < 0)
            throw new GameplayException("该路线的战斗时限配置无效。");
        long startsAt = checked(nowUnixMilliseconds + readyTime * 1000L);
        state.Challenge = new AscensionRoadChallengeState
        {
            RoadId = roadId,
            Layer = layer,
            Wave = 1,
            StartedAtUnixMilliseconds = startsAt,
            DeadlineUnixMilliseconds = checked(startsAt + timeLimit * 1000L),
            ReturnInstanceId = role.InstanceId, ReturnSceneId = role.MapId
        };
        OfferCandidates(role, config);
        return new(roadId, layer, layerRule.GetProperty("fbId").GetInt32(), sceneId,
            timeLimit, readyTime, WaveCount(config, roadId, layer));
    }

    /// <summary>验证战斗适配层提供的强化候选，并持久化确切客户端候选集合。</summary>
    /// <param name="role">独立角色候选。</param><param name="config">技能强化配置。</param>
    /// <param name="candidateWave">候选适用波次。</param><param name="enhanceIndexes">地图战斗适配层生成的编号。</param>
    public static void RecordCandidates(RoleInfo role, GameConfig config, int candidateWave,
        IReadOnlyCollection<int> enhanceIndexes)
    {
        AscensionRoadChallengeState challenge = RequireChallenge(role);
        if (candidateWave is < 1 or > MaximumWaves || enhanceIndexes.Count == 0 || enhanceIndexes.Count > 40 ||
            enhanceIndexes.Distinct().Count() != enhanceIndexes.Count)
            throw new GameplayException("飞升之路强化候选无效。");
        foreach (int index in enhanceIndexes)
            RequireEnhanceAvailable(role, config, challenge, index);
        challenge.CandidateWave = candidateWave;
        challenge.CandidateEnhanceIndexes = enhanceIndexes.Order().ToList();
    }

    /// <summary>只接受当前战斗适配层发出的候选选项，并将一次选择与角色JSON同次保存。</summary>
    /// <param name="role">独立角色候选。</param><param name="config">强化等级配置。</param>
    /// <param name="enhanceIndex">客户端选择编号。</param>
    internal static void SelectEnhancement(RoleInfo role, GameConfig config, int enhanceIndex)
    {
        AscensionRoadChallengeState challenge = RequireChallenge(role);
        if (challenge.CandidateWave == 0 || !challenge.CandidateEnhanceIndexes.Contains(enhanceIndex))
            throw new GameplayException("该强化选项不属于当前波次候选。");
        RequireEnhanceAvailable(role, config, challenge, enhanceIndex);
        challenge.EnhanceIndexes.Add(enhanceIndex);
        int type = config.Table("AscensionRoadSkillEnhanceConfig").GetProperty(
            enhanceIndex.ToString(CultureInfo.InvariantCulture)).GetProperty("skillIndex").GetInt32();
        if (challenge.Sect == 0 && type is >= 1 and <= 4)
            challenge.Sect = type;
        challenge.CandidateWave = 0;
        challenge.CandidateEnhanceIndexes.Clear();
    }

    /// <summary>最后一波已由公共战斗入口确认击杀后提交通关进度和配置奖励。</summary>
    /// <param name="role">独立角色候选。</param><param name="config">固定通关奖励配置。</param>
    /// <returns>与进度同次提交的实际奖励。</returns>
    internal static RewardInfo[] CompleteLayer(RoleInfo role, GameConfig config)
    {
        RefreshDay(role);
        AscensionRoadState state = role.Game.AscensionRoad;
        AscensionRoadChallengeState challenge = RequireChallenge(role);
        int progress = state.Progress.GetValueOrDefault(challenge.RoadId);
        if (challenge.Wave != MaximumWaves || challenge.CandidateWave != 0 || challenge.Layer != progress + 1)
            throw new GameplayException("飞升之路尚未完成全部战斗波次。");
        JsonElement layer = LayerRule(config, challenge.RoadId, challenge.Layer);
        RewardInfo[] rewards = RewardHelper.Read(layer.GetProperty("passRewards"));
        RewardHelper.Apply(role, config, rewards);
        state.Progress[challenge.RoadId] = challenge.Layer;
        state.FailCount = 0;
        state.CooldownUntilUnixMilliseconds = 0;
        state.Challenge = null;
        return rewards;
    }

    /// <summary>对已确认失败的挑战应用配置冷却并释放本次挑战事实。</summary>
    /// <param name="role">独立角色候选。</param><param name="config">失败冷却档配置。</param>
    /// <param name="nowUnixMilliseconds">统一当前UTC毫秒。</param><returns>本次失败冷却秒数。</returns>
    internal static int FailChallenge(RoleInfo role, GameConfig config, long nowUnixMilliseconds)
    {
        AscensionRoadState state = role.Game.AscensionRoad;
        _ = RequireChallenge(role);
        JsonElement cooldowns = config.Table("AscensionRoadMiscConfig").GetProperty("loseCD");
        if (cooldowns.ValueKind != JsonValueKind.Array || cooldowns.GetArrayLength() == 0)
            throw new GameplayException("飞升之路失败冷却配置无效。");
        state.FailCount = checked(state.FailCount + 1);
        int index = Math.Min(state.FailCount - 1, cooldowns.GetArrayLength() - 1);
        int seconds = cooldowns[index].GetInt32();
        if (seconds < 0) throw new GameplayException("飞升之路失败冷却配置无效。");
        state.CooldownUntilUnixMilliseconds = checked(nowUnixMilliseconds + seconds * 1000L);
        state.Challenge = null;
        return seconds;
    }

    /// <summary>适配器确认地图入口失败时清除已暂存挑战，不计作角色战败。</summary>
    /// <param name="role">独立角色候选。</param><param name="roadId">待进入路线。</param><param name="layer">待进入层数。</param>
    internal static void CancelUnenteredChallenge(RoleInfo role, int roadId, int layer)
    {
        AscensionRoadChallengeState? challenge = role.Game.AscensionRoad.Challenge;
        if (challenge is not null && challenge.RoadId == roadId && challenge.Layer == layer)
            role.Game.AscensionRoad.Challenge = null;
    }

    /// <summary>扫荡一条路线全部已通关层，聚合配置奖励并一次性扣除每日次数。</summary>
    /// <param name="role">独立候选。</param><param name="config">完整路线奖励表。</param>
    /// <param name="roadId">路线编号。</param><returns>客户端结果窗显示的聚合奖励。</returns>
    internal static RewardInfo[] Sweep(RoleInfo role, GameConfig config, int roadId)
    {
        RefreshDay(role);
        RequireRoadUnlocked(role, config, roadId);
        AscensionRoadState state = role.Game.AscensionRoad;
        if (state.Challenge is not null)
            throw new GameplayException("挑战进行中不能扫荡。");
        int layerCount = state.PreviousDayProgress.GetValueOrDefault(roadId);
        if (layerCount <= 1)
            throw new GameplayException("该路线前一日最高通关层数需大于1层才能扫荡。");
        int day = ItemUseCountHelper.CurrentDay();
        int used = state.SweepDay == day ? state.SweepsUsed : 0;
        int maximum = config.Table("AscensionRoadMiscConfig").GetProperty("sweepTimes").GetInt32();
        if (maximum <= 0 || used >= maximum)
            throw new GameplayException("今日飞升之路扫荡次数已用完。");
        Dictionary<(int Type, int Id), long> totals = [];
        for (int layer = 1; layer <= layerCount; layer++)
        {
            JsonElement rewards = LayerRule(config, roadId, layer).GetProperty("sweepRewards");
            foreach (RewardInfo reward in RewardHelper.Read(rewards))
            {
                (int Type, int Id) key = (reward.Type, reward.Id);
                totals[key] = checked(totals.GetValueOrDefault(key) + reward.Count);
            }
        }
        RewardInfo[] result = totals.OrderBy(pair => pair.Key.Type).ThenBy(pair => pair.Key.Id)
            .Select(pair => new RewardInfo(pair.Key.Type, pair.Key.Id, pair.Value)).ToArray();
        RewardHelper.Apply(role, config, result);
        state.SweepDay = day;
        state.SweepsUsed = used + 1;
        return result;
    }

    /// <summary>按已选流派提供合法候选；权重缺失时在合法候选中等权抽取三项。</summary>
    /// <param name="role">真实挑战候选。</param><param name="config">强化类别及等级表。</param>
    internal static void OfferCandidates(RoleInfo role, GameConfig config)
    {
        AscensionRoadChallengeState challenge = RequireChallenge(role);
        List<int> available = [];
        foreach (JsonProperty property in config.Table("AscensionRoadSkillEnhanceConfig").EnumerateObject())
        {
            int index = int.Parse(property.Name, CultureInfo.InvariantCulture);
            try { RequireEnhanceAvailable(role, config, challenge, index); }
            catch (GameplayException) { continue; }
            available.Add(index);
        }
        if (available.Count == 0)
        {
            challenge.CandidateWave = 0;
            challenge.CandidateEnhanceIndexes.Clear();
            return;
        }
        // 使用无替换均匀抽样，不允许重复请求重新掷候选结果。
        for (int index = available.Count - 1; index > 0; index--)
        {
            int other = Random.Shared.Next(index + 1);
            (available[index], available[other]) = (available[other], available[index]);
        }
        RecordCandidates(role, config, challenge.Wave, available.Take(3).ToArray());
    }

    /// <summary>仅在真实怪物死亡事务中消费当前波刷新键，末波通关奖励和死亡同次保存。</summary>
    /// <param name="role">所属角色的独立候选。</param><param name="config">路线奖励配置。</param>
    /// <param name="spawnKey">死亡实体持有的服务端刷新键。</param>
    internal static void MonsterKilled(RoleInfo role, GameConfig config, string spawnKey)
    {
        AscensionRoadChallengeState challenge = RequireChallenge(role);
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (now < challenge.StartedAtUnixMilliseconds || now >= challenge.DeadlineUnixMilliseconds ||
            challenge.CandidateWave != 0 || spawnKey != SpawnKey(challenge))
            throw new GameplayException("当前飞升之路波次已经结束。");
        if (!challenge.KilledSpawnKeys.Add(spawnKey)) return;
        if (challenge.Wave == MaximumWaves)
        {
            CompleteLayer(role, config);
            return;
        }
        challenge.Wave++;
        OfferCandidates(role, config);
    }

    /// <summary>建立当前波唯一稳定刷新键，角色私有场景另由公共场景归属隔离。</summary>
    /// <param name="challenge">当前已保存挑战。</param><returns>同次挑战按波次消费的键。</returns>
    internal static string SpawnKey(AscensionRoadChallengeState challenge) =>
        $"ascension:{challenge.RoadId}:{challenge.Layer}:{challenge.StartedAtUnixMilliseconds}:{challenge.Wave}";

    /// <summary>显式绑定六路真实模板族；每波一只小怪、末波一只Boss是本服数量规则。</summary>
    /// <param name="config">怪物配置。</param><param name="challenge">当前路线层和波次。</param>
    /// <returns>已经验证存在的准确怪物模板。</returns>
    internal static int MonsterId(GameConfig config, AscensionRoadChallengeState challenge)
    {
        int[] bosses = [61100, 62100, 63100, 64100, 65100, 66100];
        int[] common = [61200, 62200, 63200, 64200, 65200, 66200];
        int id = checked((challenge.Wave == MaximumWaves ? bosses : common)[challenge.RoadId - 1] + challenge.Layer);
        _ = config.Table("MonstersConfig").GetProperty(id.ToString(CultureInfo.InvariantCulture));
        return id;
    }

    /// <summary>读取专属怪物神命867作为实际生命，不能使用配置展示用的普通生命1点。</summary>
    /// <param name="config">固定怪物表。</param><param name="monsterId">本次实际模板。</param>
    /// <returns>正神命值。</returns>
    internal static decimal MonsterHealth(GameConfig config, int monsterId)
    {
        decimal hp = config.Table("MonstersConfig").GetProperty(monsterId.ToString(CultureInfo.InvariantCulture))
            .GetProperty("attrs").EnumerateArray().Where(value => value.GetProperty("type").GetInt32() == 867)
            .Sum(value => value.GetProperty("value").GetDecimal());
        return hp > 0 ? hp : throw new InvalidDataException("飞升之路怪物缺少正神命。");
    }

    /// <summary>从当前流派完整组合读取真实临时技能，离开路线立即不再授予。</summary>
    /// <param name="role">角色事实。</param><param name="config">强化组合配置。</param>
    /// <returns>准确技能编号，不猜测组合替代技能。</returns>
    internal static int[] SkillIds(RoleInfo role, GameConfig config)
    {
        AscensionRoadChallengeState? challenge = role.Game.AscensionRoad.Challenge;
        if (challenge is null || !IsMap(config, role.InstanceId, role.MapId)) return [];
        HashSet<int> selected = challenge.EnhanceIndexes.ToHashSet();
        HashSet<int> skills = [];
        foreach (int baseIndex in new[] { 1, 5, 9, 13 })
        {
            if (!selected.Contains(baseIndex)) continue;
            JsonElement row = config.Table("AscensionRoadSkillEnhanceConfig")
                .GetProperty(baseIndex.ToString(CultureInfo.InvariantCulture));
            foreach (JsonElement combination in row.GetProperty("skillId").EnumerateArray())
            {
                int[] indexes = combination.GetProperty("skillIndex").GetString()!.Split(',')
                    .Select(value => int.Parse(value, CultureInfo.InvariantCulture)).ToArray();
                int[] owned = selected.Where(index => index >= baseIndex && index < baseIndex + 4).Order().ToArray();
                if (!indexes.Order().SequenceEqual(owned)) continue;
                skills.UnionWith(combination.GetProperty("skillId").EnumerateArray().Select(value => value.GetInt32()));
                break;
            }
        }
        return skills.Order().ToArray();
    }

    /// <summary>根据配置和当前UTC时间生成查询协议中的真实路线进度、冷却、扫荡余数及失败数。</summary>
    /// <param name="role">已加载的角色。</param><param name="config">固定路线目录。</param>
    /// <returns>按路线编号排序的进度行及状态标量。</returns>
    internal static (int RoadId, int Layer)[] Progress(RoleInfo role, GameConfig config)
    {
        int[] roadIds = config.Table("AscensionRoadShowConfig").EnumerateObject()
            .Select(property => int.Parse(property.Name, CultureInfo.InvariantCulture)).Order().ToArray();
        if (!roadIds.SequenceEqual(Enumerable.Range(1, 6)))
            throw new InvalidDataException("飞升之路路线目录必须恰含编号1至6。");
        return roadIds.Select(roadId => (roadId, role.Game.AscensionRoad.Progress.GetValueOrDefault(roadId))).ToArray();
    }

    /// <summary>按配置校验每次强化的候选资格、唯一性及对应类别上限。</summary>
    /// <param name="role">角色事实。</param><param name="config">技能候选及类别上限配置。</param>
    /// <param name="challenge">当前挑战。</param><param name="index">强化编号。</param>
    private static void RequireEnhanceAvailable(RoleInfo role, GameConfig config,
        AscensionRoadChallengeState challenge, int index)
    {
        string key = index.ToString(CultureInfo.InvariantCulture);
        if (!config.Table("AscensionRoadSkillEnhanceConfig").TryGetProperty(key, out JsonElement enhance))
            throw new GameplayException("飞升之路强化选项不存在。");
        if (challenge.EnhanceIndexes.Contains(index))
            throw new GameplayException("该飞升强化已被选择。");
        int type = enhance.GetProperty("skillIndex").GetInt32();
        if (!config.Table("AscensionRoadSkillConfig").TryGetProperty(type.ToString(CultureInfo.InvariantCulture), out JsonElement skill))
            throw new GameplayException("飞升强化类别配置不存在。");
        int level = challenge.EnhanceIndexes.Count(selected =>
            config.Table("AscensionRoadSkillEnhanceConfig").GetProperty(selected.ToString(CultureInfo.InvariantCulture))
                .GetProperty("skillIndex").GetInt32() == type);
        if (level >= skill.GetProperty("maxLv").GetInt32())
            throw new GameplayException("该类别的飞升强化已经达到上限。");
        // 首次三选一从四种核心流派选择；后续才开放本流派升级和通用强化。
        if (challenge.Sect == 0 && index is not (1 or 5 or 9 or 13) ||
            challenge.Sect > 0 && type is >= 1 and <= 4 && type != challenge.Sect ||
            challenge.Sect > 0 && type is >= 5 and <= 8 && type != challenge.Sect + 4 ||
            type is >= 1 and <= 4 && level == 0 && index is not (1 or 5 or 9 or 13))
            throw new GameplayException("该强化不符合本次流派或前置核心技能。");
    }

    /// <summary>验证路线入口系统、飞升等级条件和配置路线编号。</summary>
    /// <param name="role">权威候选角色。</param><param name="config">系统及路线配置。</param><param name="roadId">路线编号。</param>
    private static void RequireRoadUnlocked(RoleInfo role, GameConfig config, int roadId)
    {
        ValidateRoadId(config, roadId);
        if (!role.Game.OpenSystems.Contains(1120))
            throw new GameplayException("飞升之路尚未开放。");
        JsonElement road = config.Table("AscensionRoadShowConfig").GetProperty(roadId.ToString(CultureInfo.InvariantCulture));
        int requiredLevel = roadId == 1 ? 1 : road.GetProperty("cond")[0][0].GetProperty("value").GetInt32();
        if (AscensionHelper.TotalLevel(role) < requiredLevel)
            throw new GameplayException("飞升等级未达到该路线的解锁要求。");
        if (road.TryGetProperty("cond", out JsonElement conditions))
            GameplayConditionHelper.Require(role, config, conditions);
    }

    /// <summary>校验六条路线及每层八波目录中的对应记录。</summary>
    /// <param name="config">静态配置目录。</param><param name="roadId">目标路线。</param>
    private static void ValidateRoadId(GameConfig config, int roadId)
    {
        if (roadId is < 1 or > 6 || !config.Table("AscensionRoadShowConfig").TryGetProperty(
                roadId.ToString(CultureInfo.InvariantCulture), out _))
            throw new GameplayException("飞升之路编号无效。");
    }

    /// <summary>读取准确路线层，并拒绝缺失波次或越界配置。</summary>
    /// <param name="config">静态路线目录。</param><param name="roadId">路线编号。</param><param name="layer">层数。</param>
    /// <returns>该层第1波承载的实例、时限和通关奖励。</returns>
    private static JsonElement LayerRule(GameConfig config, int roadId, int layer)
    {
        ValidateRoadId(config, roadId);
        if (layer is < 1 or > MaximumLayers ||
            !config.Table("AscensionRoadConfig").GetProperty(roadId.ToString(CultureInfo.InvariantCulture))
                .TryGetProperty(layer.ToString(CultureInfo.InvariantCulture), out JsonElement waves) ||
            waves.ValueKind != JsonValueKind.Object || waves.EnumerateObject().Count() != MaximumWaves ||
            !waves.TryGetProperty("1", out JsonElement firstWave))
            throw new GameplayException("飞升之路层或波次配置不存在。");
        return firstWave;
    }

    /// <summary>验证固定配置的每层波数，不从波次序号推断刷新怪物。</summary>
    /// <param name="config">固定路线配置。</param><param name="roadId">路线编号。</param><param name="layer">层数。</param>
    /// <returns>配置确认的波数。</returns>
    private static int WaveCount(GameConfig config, int roadId, int layer) =>
        config.Table("AscensionRoadConfig").GetProperty(roadId.ToString(CultureInfo.InvariantCulture))
            .GetProperty(layer.ToString(CultureInfo.InvariantCulture)).EnumerateObject().Count();

    /// <summary>要求存在尚未清理的当前角色挑战。</summary>
    /// <param name="role">角色候选。</param><returns>当前挑战引用。</returns>
    private static AscensionRoadChallengeState RequireChallenge(RoleInfo role) =>
        role.Game.AscensionRoad.Challenge ?? throw new GameplayException("当前没有进行中的飞升之路挑战。");
}
