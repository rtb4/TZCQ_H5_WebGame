using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>失落仙域、封神、西游及异界征途的准确目录、入场资格和首通事实。</summary>
internal static class StrongerWorldMapHelper
{
    /// <summary>本模块所有持久事实均复用角色Counters和整角色深复制。</summary>
    internal const string Prefix = "stronger:world:";

    /// <summary>识别当前攻略指向的国内地图；排除西游跨服层及旧失落仙域入口。</summary>
    /// <param name="instance">准确副本。</param><param name="scene">准确场景。</param>
    /// <returns>是否由本模块负责普通入场。</returns>
    internal static bool IsMap(int instance, int scene) =>
        instance is >= 261301 and <= 261303 && scene == instance - 225000 ||
        instance == scene && (scene is >= 36600 and <= 36607 or >= 36611 and <= 36616 or 36620 or
            37101 or >= 37001 and <= 37005);

    /// <summary>识别准确的200层挑战实例，不把共用场景误当作副本编号。</summary>
    /// <param name="instance">副本。</param><param name="scene">场景。</param>
    /// <returns>是否为异界征途私有挑战地图。</returns>
    internal static bool IsJourney(int instance, int scene) =>
        instance is >= 37301 and <= 37500 && scene is >= 37201 and <= 37203;

    /// <summary>读取下一层真实配置，不接受跳层或客户端自行指定奖励。</summary>
    /// <param name="config">固定配置。</param><param name="layer">准确层数。</param>
    /// <returns>该层原始规则。</returns>
    internal static JsonElement Journey(GameConfig config, int layer) =>
        config.Table("JourneyFbConfig").TryGetProperty(Id(layer), out JsonElement row)
            ? row : throw new GameplayException("异界征途已全部通关。");

    /// <summary>检查异界配置与请求地图的真实对应，不以连续编号猜场景。</summary>
    /// <param name="config">固定配置。</param><param name="instance">副本。</param>
    /// <param name="scene">场景。</param><returns>对应层配置；不匹配时拒绝。</returns>
    internal static JsonElement JourneyForMap(GameConfig config, int instance, int scene)
    {
        JsonElement row = Journey(config, instance - 37300);
        if (row.GetProperty("fbId").GetInt32() != instance ||
            row.GetProperty("sceneId").GetInt32() != scene)
            throw new GameplayException("异界征途副本与场景不匹配。");
        return row;
    }

    /// <summary>读取已经提交的永久最高通关层数。</summary>
    /// <param name="role">角色事实。</param><returns>零至200层。</returns>
    internal static int Cleared(RoleInfo role) => role.Game.Counters.GetValueOrDefault(Prefix + "cleared");

    /// <summary>读取当前挑战实例，仅在线本次尝试有效。</summary>
    /// <param name="role">角色。</param><returns>实例编号或零。</returns>
    internal static int ActiveInstance(RoleInfo role) =>
        role.Game.Counters.GetValueOrDefault(Prefix + "active-instance");

    /// <summary>读取当前挑战是否已经真实结算，重复请求不能重发奖励。</summary>
    /// <param name="role">角色事实。</param><returns>是否完成。</returns>
    internal static bool Completed(RoleInfo role) =>
        role.Game.Counters.GetValueOrDefault(Prefix + "completed") != 0;

    /// <summary>读取本层剩余怪物与总数；导航栏S1/173按此显示，不再出现undefined。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <param name="instance">副本编号。</param><param name="scene">场景编号。</param>
    /// <returns>剩余数与总数；非异界征途副本返回零。</returns>
    internal static (int Remainder, int Total) JourneyProgress(RoleInfo role, GameConfig config,
        int instance, int scene)
    {
        if (!IsJourney(instance, scene)) return (0, 0);
        int[] templates = Templates(config, config.GetMap(instance, scene)).Distinct().ToArray();
        int killed = templates.Count(id =>
            role.Game.Counters.GetValueOrDefault(Prefix + "killed:" + id) != 0);
        return (Math.Max(0, templates.Length - killed), templates.Length);
    }

    /// <summary>验证准确的国内入场条件，西游已购买的三十分钟资格可返回。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="map">准确目标。</param><param name="condition">原生组号，零自动选择。</param>
    /// <param name="consumeCosts">仅最终提交候选扣费；预校验不得抽取随机免票结果。</param>
    internal static void Admit(RoleInfo role, GameConfig config, SceneInfo map, int condition, bool consumeCosts = true)
    {
        if (!IsMap(map.InstanceId, map.SceneId))
            throw new GameplayException("不属于当前国内推荐地图。");
        if (role.Hp <= 0) throw new GameplayException("死亡后不能进入推荐打宝地图。");
        if (role.Game.DragonDungeons.Active is not null)
            throw new GameplayException("请先结束当前个人副本。");
        int system = map.InstanceId is >= 261301 and <= 261303 ? 672 :
            map.InstanceId is >= 37001 and <= 37101 ? 727 : 0;
        if (system > 0 && !role.Game.OpenSystems.Contains(system))
            throw new GameplayException("该推荐玩法尚未开放。");
        MapEntryHelper.ValidateDragonEntry(config, role, map, condition);
        if (map.InstanceId is < 37001 or > 37005) return;
        string entitlement = "world-west:" + map.InstanceId;
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (StrongerTreasureMapHelper.Time(role, entitlement) > now) return;
        // 进入费用及1800秒资格来自AccHighClassConfig，不从奖励预览推导。
        JsonElement row = config.Entry("AccHighClassConfig", 1).GetProperty("maps")
            .EnumerateArray().Single(value => value[1].GetInt32() == map.InstanceId);
        if (consumeCosts)
            RewardHelper.Consume(role, config, FlyingSwordAdventureHelper.AdjustEntryCosts(
                role, config, map.InstanceId, RewardHelper.Read(row[3])));
        StrongerTreasureMapHelper.SetTime(role, entitlement, checked(now + row[4].GetInt32()));
    }

    /// <summary>在角色位置保存候选内消费本层材料并登记独立尝试，失败不消耗。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="row">下一层固定配置。</param>
    /// <param name="consumeCosts">预校验为假，不消费或产生随机免票；最终候选必须为真。</param>
    internal static void StartJourney(RoleInfo role, GameConfig config, JsonElement row, bool consumeCosts = true)
    {
        if (role.Hp <= 0 || !role.Game.OpenSystems.Contains(746))
            throw new GameplayException("异界征途尚未开放或角色已经死亡。");
        if (role.Game.DragonDungeons.Active is not null)
            throw new GameplayException("请先结束当前个人副本。");
        int layer = row.GetProperty("layer").GetInt32();
        if (layer != Cleared(role) + 1)
            throw new GameplayException("只能挑战尚未通关的下一层。");
        if (ActiveInstance(role) != 0 && !Completed(role))
            throw new GameplayException("请先结束当前异界征途挑战。");
        SceneInfo map = config.GetMap(row.GetProperty("fbId").GetInt32(),
            row.GetProperty("sceneId").GetInt32());
        MapEntryHelper.ValidateDragonEntry(config, role, map, 0);
        // 没有已确认免费资格来源时按明确cost执行，S60/1不虚构free。
        if (consumeCosts)
            RewardHelper.Consume(role, config, FlyingSwordAdventureHelper.AdjustEntryCosts(
                role, config, map.InstanceId, RewardHelper.Read(row.GetProperty("cost"))));
        ClearJourney(role);
        role.Game.Counters[Prefix + "active-instance"] = map.InstanceId;
        role.Game.Counters[Prefix + "active-scene"] = map.SceneId;
        role.Game.Counters[Prefix + "active-layer"] = layer;
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        StrongerTreasureMapHelper.SetTime(role, "world-journey-start", now);
        // 当前资料没有独立秒数，按已登记的本服300秒挑战期限执行。
        int seconds = StrongerTreasureMapHelper.LocalNumber("journeyStaySeconds");
        StrongerTreasureMapHelper.SetTime(role, "world-journey-until", checked(now + seconds));
    }

    /// <summary>验证真实私有死亡，在同次角色保存内登记击杀、首通与奖励。</summary>
    /// <param name="role">死亡归属候选。</param><param name="config">固定配置。</param>
    /// <param name="instanceId">死亡怪物的副本编号。</param><param name="sceneId">死亡怪物的场景编号。</param>
    /// <param name="ownerActorId">死亡怪物的私有场景归属角色。</param>
    /// <param name="monsterId">实际死亡怪物的模板编号。</param>
    internal static void ApplyJourneyKill(RoleInfo role, GameConfig config, int instanceId, int sceneId,
        long ownerActorId, int monsterId)
    {
        if (!IsJourney(instanceId, sceneId)) return;
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (ownerActorId != role.ActorId ||
            ActiveInstance(role) != instanceId || role.InstanceId != instanceId ||
            role.MapId != sceneId || Completed(role) ||
            StrongerTreasureMapHelper.Time(role, "world-journey-until") <= now)
            throw new GameplayException("异界征途挑战归属或期限已经失效。");
        JsonElement row = JourneyForMap(config, instanceId, sceneId);
        int[] templates = Templates(config, config.GetMap(instanceId, sceneId));
        if (!templates.Contains(monsterId))
            throw new GameplayException("异界征途怪物不属于当前层。");
        string killed = Prefix + "killed:" + monsterId;
        if (role.Game.Counters.GetValueOrDefault(killed) != 0) return;
        role.Game.Counters[killed] = 1;
        if (!templates.All(id => role.Game.Counters.GetValueOrDefault(Prefix + "killed:" + id) != 0))
            return;
        // 首通奖励与最后一只死亡同次保存；monReward展示不作为额外保证奖励重复发放。
        RewardHelper.Apply(role, config, RewardHelper.Read(row.GetProperty("passReward")));
        role.Game.Counters[Prefix + "cleared"] = row.GetProperty("layer").GetInt32();
        role.Game.Counters[Prefix + "completed"] = 1;
        StrongerTreasureMapHelper.SetTime(role, "world-journey-until",
            checked(now + StrongerTreasureMapHelper.LocalNumber("journeyResultStaySeconds")));
    }

    /// <summary>仅清本次挑战，永久层数和已提交奖励保留。</summary>
    /// <param name="role">待提交候选。</param>
    internal static void ClearJourney(RoleInfo role)
    {
        foreach (string key in role.Game.Counters.Keys.Where(key =>
                     key.StartsWith(Prefix + "active-", StringComparison.Ordinal) ||
                     key.StartsWith(Prefix + "killed:", StringComparison.Ordinal) ||
                     key == Prefix + "completed").ToArray())
            role.Game.Counters.Remove(key);
        StrongerTreasureMapHelper.SetTime(role, "world-journey-start", 0);
        StrongerTreasureMapHelper.SetTime(role, "world-journey-until", 0);
    }

    /// <summary>汇总明确模板绑定，展示重复不当作刷新数量，每种模板只生成一只。</summary>
    /// <param name="config">固定配置。</param><param name="map">准确地图。</param>
    /// <returns>稳定排序且去重的模板列表。</returns>
    internal static int[] Templates(GameConfig config, SceneInfo map)
    {
        HashSet<int> ids = [];
        if (map.InstanceDefinition.TryGetProperty("minMapShowIds", out JsonElement shown))
            foreach (JsonElement value in shown.EnumerateArray()) ids.Add(value.GetInt32());
        if (map.InstanceId is >= 36600 and <= 36620)
            foreach (JsonProperty value in config.Table("GodWorldMapConfig").EnumerateObject())
                if (CombatEffectHelper.Number(value.Value, "fbId") == map.InstanceId &&
                    value.Value.TryGetProperty("smallMonster", out JsonElement small))
                    foreach (JsonElement id in small.EnumerateArray()) ids.Add(id.GetInt32());
        return ids.Order().ToArray();
    }

    /// <summary>采用真实出生锚点、明确模板与本地缺省数量，公共刷新不按个人日拆分。</summary>
    /// <param name="config">固定配置。</param><param name="instance">副本。</param>
    /// <param name="scene">场景。</param><param name="owner">私有角色或零。</param>
    /// <param name="role">当前私有角色事实。</param><returns>独立刷新列表。</returns>
    internal static IReadOnlyList<MonsterSpawn> Spawns(GameConfig config, int instance, int scene,
        long owner, RoleInfo? role)
    {
        bool journey = IsJourney(instance, scene);
        if (!journey && !IsMap(instance, scene)) return [];
        if (journey && (owner == 0 || role is null || role.ActorId != owner ||
            ActiveInstance(role) != instance || Completed(role))) return [];
        SceneInfo map = config.GetMap(instance, scene);
        if (journey) _ = JourneyForMap(config, instance, scene);
        (int ax, int ay) = StrongerTreasureMapHelper.Anchor(map);
        HashSet<(int X, int Y)> occupied = [];
        List<MonsterSpawn> result = [];
        foreach (int id in Templates(config, map))
        {
            if (!config.Table("MonstersConfig").TryGetProperty(Id(id), out _))
                throw new InvalidDataException($"推荐地图怪物模板{id}不存在。");
            (int x, int y) = StrongerTreasureMapHelper.Nearest(map, ax, ay, occupied);
            occupied.Add((x, y));
            result.Add(new MonsterSpawn(id, x, y, 0)
            {
                Key = $"stronger:world:{instance}:{scene}:{id}",
                Source = instance is >= 37001 and <= 37005
                    ? "WestJourneyFbConfig/bossInfo:120分钟" :
                    "InstanceConfig/minMapShowIds+GodWorldMapConfig/smallMonster",
                SourceKind = "client-binding-with-local-count-and-nearest-born",
                RespawnSeconds = journey ? 0 : instance is >= 37001 and <= 37005 ? 7200 :
                    StrongerTreasureMapHelper.LocalNumber("publicRespawnSeconds")
            });
        }
        return result;
    }

    /// <summary>形成稳定JSON编号。</summary><param name="id">编号。</param><returns>十进制键。</returns>
    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);
}
