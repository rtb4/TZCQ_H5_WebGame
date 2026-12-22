using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>推荐打宝的纯规则、角色资格事实与有来源的本地刷新布置。</summary>
internal static class StrongerTreasureMapHelper
{
    /// <summary>事实仍随角色JSON深复制；秒截止存为两个int，避免2038年溢出或改变公共模型。</summary>
    internal const string Prefix = "stronger:treasure:";
    /// <summary>只共享不可变规则，运行实例及资格不进入静态目录。</summary>
    private static readonly Lazy<JsonElement> Rules = new(ReadRules);

    /// <summary>从程序Data目录加载本服规则并保留独立JSON副本。</summary>
    /// <returns>不依赖文档生命周期的只读规则。</returns>
    private static JsonElement ReadRules()
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Data", "stronger-treasure-rules.json")));
        return document.RootElement.Clone();
    }

    /// <summary>识别本批已确认的Fairyland地图：轮回/血煞/幽冥九图与阴阳龙庭五层。</summary>
    /// <remarks>
    /// 52013~52017 是「阴阳龙庭」1~5层（FairylandFbConfig type4、mapId与fbId相同、门票10280盘古·神魂令），
    /// UI入口是 FairylandNpcYyltWin，与原幽冥鬼域同一套50/1与1/68流程；此前白名单只到52012，
    /// 点挑战直接报「该Fairyland地图不属于当前已接通范围」。
    /// </remarks>
    /// <param name="config">固定客户端配置。</param><param name="instanceId">副本号。</param>
    /// <param name="sceneId">场景号。</param><returns>该目标是否属于本模块。</returns>
    internal static bool IsRecommendedFairylandMap(GameConfig config, int instanceId, int sceneId) =>
        instanceId == sceneId && sceneId is >= 52001 and <= 52017 &&
        config.Table("FairylandFbConfig").TryGetProperty(Id(sceneId), out JsonElement entry) &&
        CombatEffectHelper.Number(entry, "mapId") == sceneId;

    /// <summary>读取准确编号规则，拒绝把子地图号当作门票或技能编号。</summary>
    /// <param name="sceneId">真实Fairyland编号。</param><returns>固定规则条目。</returns>
    internal static JsonElement Rule(int sceneId) =>
        Rules.Value.GetProperty("maps").TryGetProperty(Id(sceneId), out JsonElement entry)
            ? entry : throw new GameplayException("该推荐打宝地图尚未接通。");

    /// <summary>读取本轮统一登记的本地缺省，避免实现和规则文档各维护一份数值。</summary>
    /// <param name="name">localRules内的准确字段。</param><returns>明确配置的整数。</returns>
    internal static int LocalNumber(string name) => Rules.Value.GetProperty("localRules")
        .GetProperty(name).GetInt32();

    /// <summary>识别需要按角色隔离的个人禁地和单人隐藏秘境。</summary>
    /// <param name="instanceId">副本号。</param><param name="sceneId">场景号。</param>
    /// <returns>是否具有私人实体归属。</returns>
    internal static bool IsPrivateMap(int instanceId, int sceneId) =>
        instanceId == sceneId && sceneId is 52005 or 52006 or 52007 or 52009 ||
        StrongerWorldMapHelper.IsJourney(instanceId, sceneId);

    /// <summary>返回本角色私有场景键；公共地图不按个人开服日拆分。</summary>
    /// <param name="role">可信角色。</param><returns>实例归属角色或零。</returns>
    internal static long OwnerActorId(RoleInfo role) =>
        IsPrivateMap(role.InstanceId, role.MapId) ? role.ActorId : 0;

    /// <summary>检查单人隐藏秘境标记，不将普通公共神殿错误地隔离。</summary>
    /// <param name="sceneId">目标地图。</param><returns>是否为隐藏入口。</returns>
    internal static bool IsHidden(int sceneId) => sceneId is >= 52005 and <= 52007;

    /// <summary>读取按两个整数保存的秒截止，不以运行TickCount跨重登恢复。</summary>
    /// <param name="role">角色事实。</param><param name="name">本模块内部事实名。</param>
    /// <returns>UTC Unix秒，未保存为零。</returns>
    internal static long Time(RoleInfo role, string name)
    {
        uint low = unchecked((uint)role.Game.Counters.GetValueOrDefault(Prefix + name + ":lo"));
        int high = role.Game.Counters.GetValueOrDefault(Prefix + name + ":hi");
        return ((long)high << 32) | low;
    }

    /// <summary>在候选中写入秒截止，低高位同次角色保存。</summary>
    /// <param name="role">独立候选。</param><param name="name">内部事实名。</param>
    /// <param name="value">非负UTC Unix秒。</param>
    internal static void SetTime(RoleInfo role, string name, long value)
    {
        if (value < 0) throw new InvalidDataException("打宝截止时间无效。");
        role.Game.Counters[Prefix + name + ":lo"] = unchecked((int)value);
        role.Game.Counters[Prefix + name + ":hi"] = checked((int)(value >> 32));
    }

    /// <summary>查询子地图实际继承的资格期限；单人秘境使用本次入场的一小时上限。</summary>
    /// <param name="role">角色事实。</param><param name="sceneId">准确地图。</param>
    /// <param name="now">UTC Unix秒。</param><returns>有效期限，过期也保留原值供验证。</returns>
    internal static long Deadline(RoleInfo role, int sceneId, long now)
    {
        JsonElement rule = Rule(sceneId);
        int entitlement = CombatEffectHelper.Number(rule, "entitlement", sceneId);
        long until = Time(role, "until:" + entitlement);
        if (rule.TryGetProperty("continuousFree", out JsonElement continuous) && continuous.GetBoolean())
            until = Math.Max(until, ContinuousClose(now));
        if (IsHidden(sceneId))
            until = role.Game.Counters.GetValueOrDefault(Prefix + "active-map") == sceneId
                ? Math.Min(until, Time(role, "active-until")) : 0;
        return until;
    }

    /// <summary>按当前UI计算幽冥18点至次日6点免费窗口，不沿用客户端额外300秒误差。</summary>
    /// <param name="now">UTC Unix秒。</param><returns>窗口关闭秒；不在窗口时零。</returns>
    internal static long ContinuousClose(long now)
    {
        DateTimeOffset local = DateTimeOffset.FromUnixTimeSeconds(now).ToOffset(TimeSpan.FromHours(8));
        DateTimeOffset midnight = new(local.Date, TimeSpan.FromHours(8));
        if (local.Hour >= 18) return midnight.AddDays(1).AddHours(6).ToUnixTimeSeconds();
        return local.Hour < 6 ? midnight.AddHours(6).ToUnixTimeSeconds() : 0;
    }

    /// <summary>计算10、15、22点开放的十分钟窗口，不延长UI明确的入口期限。</summary>
    /// <param name="config">固定配置。</param><param name="sceneId">有openTime的入口。</param>
    /// <param name="now">UTC秒。</param><returns>本次窗口起始秒；关闭时为零。</returns>
    internal static long WindowStart(GameConfig config, int sceneId, long now)
    {
        JsonElement entry = config.Table("FairylandFbConfig").GetProperty(Id(sceneId));
        if (!entry.TryGetProperty("openTime", out JsonElement hours)) return 0;
        DateTimeOffset local = DateTimeOffset.FromUnixTimeSeconds(now).ToOffset(TimeSpan.FromHours(8));
        DateTimeOffset midnight = new(local.Date, TimeSpan.FromHours(8));
        foreach (JsonElement hour in hours.EnumerateArray())
        {
            long start = midnight.AddHours(hour.GetInt32()).ToUnixTimeSeconds();
            if (now >= start && now < start + 600) return start;
        }
        return 0;
    }

    /// <summary>统一验证系统、地图条件及当前挑战归属，调用方仍需在保存候选内再次执行。</summary>
    /// <param name="role">权威角色或候选。</param><param name="config">固定配置。</param>
    /// <param name="sceneId">目标。</param><param name="conditionIndex">原生条件组；零表示自动选择。</param>
    internal static void Validate(RoleInfo role, GameConfig config, int sceneId, int conditionIndex)
    {
        JsonElement rule = Rule(sceneId);
        if (role.Hp <= 0) throw new GameplayException("角色死亡后不能进入打宝地图。");
        if (!role.Game.OpenSystems.Contains(rule.GetProperty("system").GetInt32()))
            throw new GameplayException("该打宝玩法尚未开放。");
        if (role.Game.DragonDungeons.Active is not null)
            throw new GameplayException("请先结束当前个人副本。");
        // 52002/52008/52012由MapEntryHelper按本地公开图放行，但这里原先仍调用
        // ValidateDragonEntry逐条核对原服高属性、图鉴与鬼域伏魔鼎30阶条件，
        // 导致客户端目录canEnter=true后再次点“前往”仍报条件不足。本地公共图
        // 不再重复原始多周门槛；仍保留系统开放、死亡、个人副本和后续次数校验。
        bool localPublic = MapEntryHelper.IsLocalFairyland(sceneId, sceneId);
        if (!localPublic)
            MapEntryHelper.ValidateDragonEntry(config, role, config.GetMap(sceneId, sceneId), conditionIndex);
        if (role.MapId == sceneId && role.InstanceId == sceneId) return;
        // 已登记的计时资格允许从主城自由返回；首次深入仍须从明确前层进入。
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        bool returning = CombatEffectHelper.Number(rule, "entitlement", sceneId) == sceneId &&
            Time(role, "until:" + sceneId) > now;
        // 本地公共打宝图没有真实逐层实例链，原服from前置同样会让第二/三层永远无法直达。
        if (!localPublic && !returning && rule.TryGetProperty("from", out JsonElement parents) &&
            (!parents.EnumerateArray().Any(value => value.GetInt32() == role.MapId) ||
             role.InstanceId != role.MapId || Deadline(role, role.MapId, now) <= now))
            throw new GameplayException("请先通过前一层的有效打宝入口。");
        int maximum = CombatEffectHelper.Number(rule, "dailyLimit");
        if (maximum > 0 && DailyKills(role, sceneId) >= maximum)
            throw new GameplayException("今日该个人BOSS击杀次数已用完。");
    }

    /// <summary>消耗门票或登记开放首次资格；普通传送只能走有证据的免费及子图分支。</summary>
    /// <param name="role">待提交角色。</param><param name="config">固定配置。</param>
    /// <param name="sceneId">目标。</param><param name="mode">0原生入口、1消费门票、2已有资格返回。</param>
    /// <param name="conditionIndex">原生条件组。</param>
    /// <param name="consumeCosts">仅最终提交候选扣费；预校验不得抽取随机免票结果。</param>
    /// <returns>本次地图的准确截止秒。</returns>
    internal static long Admit(RoleInfo role, GameConfig config, int sceneId, int mode, int conditionIndex,
        bool consumeCosts = true)
    {
        Validate(role, config, sceneId, conditionIndex);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        JsonElement rule = Rule(sceneId);
        JsonElement entry = config.Table("FairylandFbConfig").GetProperty(Id(sceneId));
        long previous = Time(role, "until:" + sceneId);
        long until = Deadline(role, sceneId, now);
        if (mode == 1)
        {
            int seconds = CombatEffectHelper.Number(rule, "paidSeconds");
            if (seconds <= 0 || !entry.TryGetProperty("cost", out JsonElement cost))
                throw new GameplayException("该地图没有可用的门票入场方式。");
            if (entry.TryGetProperty("costTime", out JsonElement hours))
            {
                DateTimeOffset local = DateTimeOffset.FromUnixTimeSeconds(now).ToOffset(TimeSpan.FromHours(8));
                double hour = local.TimeOfDay.TotalHours;
                if (hour < hours[0].GetInt32() || hour >= hours[1].GetInt32())
                    throw new GameplayException("当前不在门票可使用时段。");
            }
            // 重复点击已处于该图时只恢复状态；续时必须先从地图退出。
            if (role.InstanceId == sceneId && role.MapId == sceneId && until > now) return until;
            if (consumeCosts)
            {
                // Fairyland的cost是单个奖励对象，其它配置允许标准数组；两种都交统一消费器校验。
                RewardInfo[] costs = cost.ValueKind == JsonValueKind.Array
                    ? RewardHelper.Read(cost) : [DivineBlessingHelper.ReadReward(cost)];
                RewardHelper.Consume(role, config, FlyingSwordAdventureHelper.AdjustEntryCosts(
                    role, config, sceneId, costs));
            }
            until = checked(Math.Max(Time(role, "until:" + sceneId), now) + seconds);
            SetTime(role, "until:" + sceneId, until);
        }
        else if (mode == 0 && CombatEffectHelper.Number(rule, "freeSeconds") > 0)
        {
            long window = WindowStart(config, sceneId, now);
            if (window > 0 && Time(role, "free-window:" + sceneId) != window)
            {
                SetTime(role, "free-window:" + sceneId, window);
                until = checked(Math.Max(until, now) + rule.GetProperty("freeSeconds").GetInt32());
                SetTime(role, "until:" + sceneId, until);
            }
        }
        else if (mode == 2 && CombatEffectHelper.Number(rule, "entitlement", sceneId) != sceneId)
            throw new GameplayException("子地图不能使用独立免费返回入口。");
        if (rule.TryGetProperty("continuousFree", out JsonElement continuous) && continuous.GetBoolean())
        {
            // UI允许窗口内自由进出；首次到达各层后记录同一关闭时间，重登仍须核对成长条件。
            until = Math.Max(until, ContinuousClose(now));
            if (until > now) SetTime(role, "until:" + sceneId, until);
        }
        if (IsHidden(sceneId))
        {
            // 隐藏秘境一旦离开不能利用剩余父图资格再次创建本次单人怪物。
            until = Math.Min(Deadline(role, 52004, now), now + rule.GetProperty("staySeconds").GetInt32());
        }
        if (until <= now) throw new GameplayException("入口尚未开放或副本持续时间已结束。");
        if (previous <= now && CombatEffectHelper.Number(rule, "entitlement", sceneId) == sceneId)
            role.Game.Counters[Prefix + "revives:" + sceneId] = 0;
        role.Game.Counters[Prefix + "active-map"] = sceneId;
        SetTime(role, "active-until", until);
        return until;
    }

    /// <summary>只查询当前业务日的真实击杀，入场和失败不会扣掉每日次数。</summary>
    /// <param name="role">角色事实。</param><param name="sceneId">个人BOSS图。</param>
    /// <returns>本日已提交击杀数。</returns>
    internal static int DailyKills(RoleInfo role, int sceneId) =>
        role.Game.Counters.GetValueOrDefault(Prefix + "kill-day:" + sceneId) == ItemUseCountHelper.CurrentDay()
            ? role.Game.Counters.GetValueOrDefault(Prefix + "kills:" + sceneId) : 0;

    /// <summary>在统一死亡保存候选中登记个人击杀和截止复验，不直接发放展示奖励。</summary>
    /// <param name="role">实际归属角色的候选。</param><param name="instanceId">死亡实体副本。</param>
    /// <param name="sceneId">死亡实体场景。</param><param name="owner">死亡实体归属。</param>
    internal static void ApplyKill(RoleInfo role, int instanceId, int sceneId, long owner)
    {
        if (instanceId != sceneId || sceneId is < 52001 or > 52017) return;
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (role.InstanceId != instanceId || role.MapId != sceneId ||
            Deadline(role, sceneId, now) <= now ||
            IsPrivateMap(instanceId, sceneId) && owner != role.ActorId)
            throw new GameplayException("打宝资格或个人归属已经失效。");
        int maximum = CombatEffectHelper.Number(Rule(sceneId), "dailyLimit");
        if (maximum <= 0) return;
        int used = DailyKills(role, sceneId);
        if (used >= maximum) throw new GameplayException("今日个人BOSS已结算。");
        role.Game.Counters[Prefix + "kill-day:" + sceneId] = ItemUseCountHelper.CurrentDay();
        role.Game.Counters[Prefix + "kills:" + sceneId] = checked(used + 1);
    }

    /// <summary>清除本次入场事实，已获得的计时资格和每日击杀继续保留。</summary>
    /// <param name="role">待提交角色。</param>
    internal static void ClearActive(RoleInfo role)
    {
        role.Game.Counters.Remove(Prefix + "active-map");
        role.Game.Counters.Remove(Prefix + "active-until:lo");
        role.Game.Counters.Remove(Prefix + "active-until:hi");
    }

    /// <summary>从真实区域出生点取锚点，无出生数据明确拒绝，不以地图中心冒充原始入口。</summary>
    /// <param name="map">准确地图。</param><returns>真实出生锚点。</returns>
    internal static (int X, int Y) Anchor(SceneInfo map)
    {
        if (map.HasDefaultBorn) return (map.BornX, map.BornY);
        if (map.Area.TryGetProperty("born", out JsonElement points) && points.ValueKind == JsonValueKind.Array)
            foreach (JsonElement point in points.EnumerateArray().OrderBy(value => value.GetProperty("id").GetInt32()))
                if (point.TryGetProperty("posX", out JsonElement x) &&
                    point.TryGetProperty("posY", out JsonElement y))
                    return (x.GetInt32(), y.GetInt32());
        throw new GameplayException("该打宝地图缺少真实出生点。");
    }

    /// <summary>按全图距离和坐标稳定选最近合法空格，仅在入场及建立刷新时执行。</summary>
    /// <param name="map">地图网格。</param><param name="x">真实锚点横坐标。</param>
    /// <param name="y">真实锚点纵坐标。</param><param name="occupied">同批已使用格。</param>
    /// <returns>最近合法格；全图不可用时拒绝。</returns>
    internal static (int X, int Y) Nearest(SceneInfo map, int x, int y,
        HashSet<(int X, int Y)>? occupied = null)
    {
        (int X, int Y)? best = null;
        long distance = long.MaxValue;
        for (int px = 0; px < map.Columns; px++)
            for (int py = 0; py < map.Rows; py++)
            {
                if (!map.IsWalkable(px, py) || occupied?.Contains((px, py)) == true) continue;
                long current = ((long)px - x) * (px - (long)x) + ((long)py - y) * (py - (long)y);
                // 按坐标递增扫描，同距离保留第一个格，避免重施后随机漂移。
                if (current < distance) { distance = current; best = (px, py); }
            }
        return best ?? throw new GameplayException("打宝地图没有可用的合法落点。");
    }

    /// <summary>合并明确绑定与本服显式映射，每模板一只；奖励仍由正常怪物死亡流程决定。</summary>
    /// <param name="config">固定配置。</param><param name="instanceId">副本号。</param>
    /// <param name="sceneId">场景号。</param><param name="owner">私有归属，公共为零。</param>
    /// <param name="role">私有角色快照。</param><returns>本次独立刷新规则。</returns>
    internal static IReadOnlyList<MonsterSpawn> Spawns(GameConfig config, int instanceId, int sceneId,
        long owner, RoleInfo? role)
    {
        if (StrongerWorldMapHelper.IsMap(instanceId, sceneId) ||
            StrongerWorldMapHelper.IsJourney(instanceId, sceneId))
            return StrongerWorldMapHelper.Spawns(config, instanceId, sceneId, owner, role);
        if (!IsRecommendedFairylandMap(config, instanceId, sceneId)) return [];
        bool personal = IsPrivateMap(instanceId, sceneId);
        if (personal && (owner == 0 || role is null || role.ActorId != owner ||
            role.Game.Counters.GetValueOrDefault(Prefix + "active-map") != sceneId ||
            Deadline(role, sceneId, DateTimeOffset.UtcNow.ToUnixTimeSeconds()) <= DateTimeOffset.UtcNow.ToUnixTimeSeconds() ||
            sceneId == 52009 && DailyKills(role, sceneId) >= 1)) return [];
        SceneInfo map = config.GetMap(instanceId, sceneId);
        JsonElement entry = config.Table("FairylandFbConfig").GetProperty(Id(sceneId));
        Dictionary<int, (int Seconds, string Source)> ids = [];
        if (entry.TryGetProperty("bossId", out JsonElement boss)) ids[boss.GetInt32()] = (300, "FairylandFbConfig/" + sceneId);
        if (map.InstanceDefinition.TryGetProperty("minMapShowIds", out JsonElement templates))
            foreach (JsonElement value in templates.EnumerateArray())
                ids[value.GetInt32()] = (300, "InstanceConfig/" + sceneId + "/minMapShowIds");
        foreach (JsonProperty property in config.Entry("FairylandBossConfig", 1).EnumerateObject())
        {
            JsonElement row = property.Value;
            if (!row.GetProperty("scene").EnumerateArray().Any(value => value[0].GetInt32() == sceneId &&
                value[1].GetInt32() == sceneId)) continue;
            foreach (int id in row.GetProperty("bossId").EnumerateArray().Select(value => value.GetInt32()).Distinct())
                ids[id] = (CombatEffectHelper.Number(row, "refeshTime", 300), "FairylandBossConfig/1/" + property.Name);
        }
        JsonElement rule = Rule(sceneId);
        foreach (JsonElement value in rule.GetProperty("localMonsters").EnumerateArray())
            ids.TryAdd(value.GetInt32(), (300, rule.GetProperty("monsterSource").GetString()!));
        List<MonsterSpawn> result = [];
        HashSet<(int X, int Y)> occupied = [];
        (int ax, int ay) = Anchor(map);
        foreach (var pair in ids.OrderBy(value => value.Key))
        {
            if (!config.Table("MonstersConfig").TryGetProperty(Id(pair.Key), out _))
                throw new InvalidDataException($"打宝刷新怪物模板{pair.Key}不存在。");
            (int x, int y) = Nearest(map, ax, ay, occupied);
            occupied.Add((x, y));
            result.Add(new MonsterSpawn(pair.Key, x, y, 0)
            {
                Key = $"stronger:treasure:{sceneId}:{pair.Key}", Source = pair.Value.Source,
                SourceKind = "client-binding-or-explicit-local-map-with-local-landing",
                RespawnSeconds = personal ? 0 : pair.Value.Seconds
            });
        }
        return result;
    }

    /// <summary>将配置编号转成与JSON属性一致的无区域格式字符串。</summary>
    /// <param name="value">准确编号。</param><returns>十进制配置键。</returns>
    private static string Id(int value) => value.ToString(CultureInfo.InvariantCulture);
}
