using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>按固定客户端检查普通地图条件，并将首次转职秘境交给专属资格校验。</summary>
internal static class MapEntryHelper
{
    // 入口静态约束只依赖已载入的不可变场景；按场景实例缓存，避免切图与自动寻路重复解析条件组。
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<SceneInfo, string[]> blockersCache =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>按配置反推出的剧情房间副本集合缓存，随固定配置生命周期复用。</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<GameConfig, HashSet<int>> storyRoomCache = new();

    /// <summary>
    /// 本服按公共打宝图承载的高阶地图：原服是 type18/type41 的跨服或独立实例副本，
    /// 门槛依赖大陆章节、图鉴数量、鬼域伏魔鼎阶数等多周养成，本地服主线跳大陆且无跨服组网，
    /// 静态阻断会让客户端 canEnter=false（点“前往”无反应），条件门槛则恒不满足（“进入条件不足”）。
    /// 这些地图的刷怪与结算已由 StrongerWorldMapHelper / 公共 map.Spawns 承载，统一按本地公开图放行。
    /// </summary>
    /// <param name="instance">副本编号。</param><param name="scene">场景编号。</param>
    /// <returns>是否由本服按公共图直接承载。</returns>
    internal static bool IsLocalFairyland(int instance, int scene) =>
        // 失落仙域旧入口（图鉴10）与新入口（261301..3，StrongerWorldMapHelper已承载刷怪）。
        instance is >= 261001 and <= 261002 ||
        instance is >= 261301 and <= 261303 ||
        // 盘古·神魂令(10280)凭证的轮回地狱与血煞魔域，和幽冥鬼域三层同属type18公开打宝图。
        // 52002轮回地狱二层、52008血煞圣殿此前漏出白名单：ScenesConfig分别要求10000级
        // 和60级表现属性，本地角色无法满足，客户端canEnter=false、服务端也会拒绝1/68。
        // 52001/52004已有本地刷怪种子；52002同样已有种子，52008按InstanceConfig
        // minMapShowIds补种子后一并作为本地公开图放行。
        instance is 52001 or 52002 or 52004 or 52008 ||
        // 幽冥鬼域三层的邪灵吞噬场景。
        instance is >= 52010 and <= 52012 ||
        // 阴阳龙庭五层（盘古·神魂令10280凭证，FairylandFbConfig type4）：
        // ScenesConfig 的原服条件仍是第18大陆表现属性与55/110章节，本地无法自然达成，
        // 不放行会让客户端 canEnter=false、服务端1/68与50/1也报「不属于当前已接通范围」。
        instance is >= 52013 and <= 52017 ||
        // 沉默深渊十层。
        instance is >= 36501 and <= 36510 ||
        // 封神大世界/封神试炼/封神战场/封神BOSS之家：StrongerWorldMapHelper已承载刷怪，
        // 但ScenesConfig的节点条件仍是第15大陆与主线章节，旧逻辑会把canEnter置false。
        instance is >= 36600 and <= 36607 || instance is >= 36611 and <= 36616 ||
        instance == 36620 ||
        // 伏妖限界404001的原服InstanceConfig是type0/isPublic0私有图，但本服按公共
        // map20048承载刷怪，born0真实存在；通用规则会因非公开挡住canEnter并让“前往”无反应。
        instance == 404001 ||
        // 法象/始祖BOSS 403001~403020在原服是cross1跨服公共图，本服由本地地图承载
        // 专属BOSS。客户端目录的canEnter被跨服阻断置false，点“前往讨伐”连1/68都不发。
        instance is >= 403001 and <= 403020 ||
        // 西游大世界主图37101(type20/isPublic0/isOut1)与西游界九张子图37001~37009
        // （type0/isPublic0，其中37006~37009为cross1）。原服是跨大陆公共打宝大世界，
        // 本服按公共场景承载111001~119030等西游BOSS；通用规则会判“非公开/跨服副本”
        // 让客户端canEnter=false，点“前往”无反应。统一放行，真正条件仍在ValidateEntry核对。
        instance == 37101 || instance is >= 37001 and <= 37009 ||
        // 创世域/灭界域70001~70036是type59/isPublic1高阶大陆，本服按公共场景承载，
        // 通用规则会因“副本类型59需专用流程”让目录canEnter=false；同样放行。
        instance is >= 70001 and <= 70036 ||
        // 屠龙战场187001(type108/cross1)、神龙禁地199001~199003(type0/cross1)、
        // 九重天劫26300~26308(type66)、登仙台406001~406109(type45)、
        // 天罚殿405101~405145(type46)、五行地狱200002(type102/cross1)：
        // 原服均为跨服/专用结算图，本服按本地公共场景承载刷怪与BOSS；通用规则会因
        // “副本类型X需专用流程/跨服副本”让客户端canEnter=false，点“前往/进入战场”
        // 直接弹“该传送目标或分支尚未开放”，连1/68请求都发不出。统一放行入口，
        // 真实成长条件仍在ValidateEntry核对。
        instance == 187001 ||
        instance is >= 199001 and <= 199003 ||
        instance is >= 26300 and <= 26308 ||
        instance is >= 406001 and <= 406109 ||
        instance is >= 405101 and <= 405145 ||
        instance == 200002 ||
        // 五行地狱面板的“前往挑战”传的是所选层的实例号，并不是200002：葵水200101~200110、
        // 青木200201~200210、离火200301~200310、厚土200401~200410、庚金200501~200510
        // 是50个独立的type102/cross1层实例，此前只放行了200002，点任意一层都因
        // canEnter=false被适配层拦成“该传送目标或分支尚未开放”，连1/68都发不出。
        instance is >= 200101 and <= 200110 ||
        instance is >= 200201 and <= 200210 ||
        instance is >= 200301 and <= 200310 ||
        instance is >= 200401 and <= 200410 ||
        instance is >= 200501 and <= 200510 ||
        // 苍天神域26701/26702以及同面板的先天秘境/荒古禁地/混沌遗迹26703~26708：
        // InstanceConfig 是 type0 + isPublic0，跨服半区再加cross1，通用规则会加
        // “非公开副本/跨服副本”阻断，面板“本服/跨服”两个入口都点不动。
        instance is >= 26701 and <= 26708 ||
        // 体力BOSS万兽荒原31051~31060(type111/cross1)与武道之巅31501(type88)、
        // 31601~31610(type89/cross1)：原服跨服专用图，本服按本地公共场景承载刷怪与BOSS。
        // 通用规则会因“副本类型需专用流程/跨服”让客户端canEnter=false点“挑战”无反应，
        // 场景cond里的type62(兽魂出战阶段)/type63(武神境界)/type64(武神分支)是本地未实装成长，
        // IsLocalFairyland同时让ValidateEntry跳过这些无法自然达成的条件组。
        instance is >= 31051 and <= 31060 ||
        // 万兽秘卷(710000/710001/710002)使用后要进的就是31001/31002/31003
        // 「万兽荒原·10/40/100倍」(type110)。原服由活动入口进，通用规则把非公开
        // 副本拦成canEnter=false，客户端回落成“在原地图进入一下”。
        instance is >= 31001 and <= 31003 ||
        instance == 31501 ||
        instance is >= 31601 and <= 31610;

    /// <summary>
    /// 从 NPC 落点反推剧情房间：被 NPC 引用、且副本为 type1 + isPublic0 的私有场景。
    /// </summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>允许直接进入的剧情房间副本编号集合。</returns>
    private static HashSet<int> StoryRoomInstances(GameConfig config) =>
        storyRoomCache.GetOrAdd(config, key =>
        {
            HashSet<int> rooms = [];
            JsonElement instances = key.Table("InstanceConfig");
            foreach (JsonProperty npc in key.Table("NpcBaseConfig").EnumerateObject())
            {
                if (npc.Value.ValueKind != JsonValueKind.Object ||
                    !npc.Value.TryGetProperty("location", out JsonElement location) ||
                    location.ValueKind != JsonValueKind.Array || location.GetArrayLength() < 1 ||
                    !location[0].TryInt32(out int instanceId) ||
                    !instances.TryGetProperty(instanceId.ToString(CultureInfo.InvariantCulture),
                        out JsonElement instance) || instance.ValueKind != JsonValueKind.Object)
                    continue;
                int type = instance.TryGetProperty("type", out JsonElement kind) && kind.TryInt32(out int value)
                    ? value : -1;
                int isPublic = instance.TryGetProperty("isPublic", out JsonElement open) && open.TryInt32(out int flag)
                    ? flag : 1;
                if (type == 1 && isPublic == 0)
                    rooms.Add(instanceId);
            }
            return rooms;
        });

    /// <summary>列出1/68入口的静态约束；首次转职秘境使用专属规则，其他私有副本保持关闭。</summary>
    /// <param name="config">固定客户端配置。</param><param name="map">已载入阻挡及区域的副本场景组合。</param>
    /// <returns>不能直接进入的原因；空数组表示存在可验证的普通条件分支。</returns>
    public static string[] GetBlockers(GameConfig config, SceneInfo map) =>
        blockersCache.GetOrAdd(map, key => ComputeBlockers(config, key));

    /// <summary>实际解析一次场景的静态入口约束。</summary>
    private static string[] ComputeBlockers(GameConfig config, SceneInfo map)
    {
        // 本服“全部开放”模式（GameSetting/OpenAllInstances=1）：原服的跨服组网、私有实例归属、
        // 专用进入结算流程与多周养成条件在单机复刻里都不存在，逐类静态阻断只会让客户端
        // canEnter=false、点“前往”连1/68都发不出。只保留“完全没有落脚点”这一真实不可进的约束。
        if (config.OpenAllInstances)
            return map.HasDefaultBorn || map.HasWalkableCell ? [] : ["没有可通行落点"];
        // 长城36图以本地规则承载cross并使用固化入口；真实成长条件仍在请求时验证。
        if (SwordWallHelper.IsMap(map.InstanceId, map.SceneId))
            return [];
        // 瑶池圣地二层/三层在原服是跨服广场，本服按本地公开副本承载，只核对真实BOSS配置。
        if (YaochiShrineHelper.IsMap(map.InstanceId, map.SceneId))
            return YaochiShrineHelper.GetBlockers(config, map);
        // 剑魂秘境是需要挑战编号与层内击杀结算的个人副本，只能由系统61的挑战按钮进入。
        if (SilentFbHelper.IsMap(map.InstanceId, map.SceneId))
            return ["剑魂秘境请通过挑战按钮进入"];
        // 三职业秘境走已有专属校验；不能被普通公开地图规则挡住，也不能放开其他私有副本。
        if (ChangeJobMapHelper.IsMap(map.InstanceId, map.SceneId))
            return ChangeJobMapHelper.GetBlockers(map);
        // 圣魂附体五张圣界是type62私有图，通用规则会挡住；按真实成长等级条件专属放行。
        if (HolyRealmMapHelper.IsMap(map.InstanceId, map.SceneId))
            return HolyRealmMapHelper.GetBlockers(map);
        // 剧情/NPC 专用房间（如藏经阁 1225004/407004，仙门长老所在）：原服是点 NPC 对话进入的
        // type1 + isPublic0 私有场景，既没有怪物也没有结算。通用规则会把它们判成
        // “副本类型 X 需要专用进入及结算流程”，客户端 canEnter 目录随之为 false，
        // 点“前往”直接弹“该传送目标或分支尚未开放”，请求连服务端都到不了。
        if (StoryRoomInstances(config).Contains(map.InstanceId))
            return [];
        // 失落仙域/幽冥鬼域/沉默深渊按本地公共打宝图承载，清掉跨服与私有实例阻断，
        // 让客户端 canEnter 目录为真，点“前往”才会真正发出1/68请求。
        if (IsLocalFairyland(map.InstanceId, map.SceneId))
            return [];
        List<string> blockers = [];
        // 福利BOSS的11层在原服是 InstanceType 34 的公共BOSS副本，本服按公共归属承载
        // （ownerActorId==0，全员共享一只BOSS），没有跨服组网也没有独立结算流程。
        // 不在此放行时 GetBlockers 会返回阻断，客户端适配层的 canEnter 目录随之 false，
        // 点「前往击杀」直接弹“该传送目标或分支尚未开放”，服务端连请求都收不到。
        if (map.InstanceType is not (0 or 20) &&
            !(map.InstanceType == 51 && YaochiFairylandHelper.IsMap(map.InstanceId, map.SceneId)) &&
            !(map.InstanceType == 34 && WelfareBossHelper.IsMap(config, map.InstanceId, map.SceneId)))
            blockers.Add($"副本类型 {map.InstanceType} 需要专用进入及结算流程");
        if (Int(map.InstanceDefinition, "isPublic") != 1)
            blockers.Add("非公开副本需要独立实例及归属");
        if (Int(map.InstanceDefinition, "cross") != 0)
            blockers.Add("跨服副本需要跨服入口");
        // 有可通行格但无born0的普通公开图改由中心连通区随机落点进入；完全无通行格的图仍保持关闭。
        if (!map.HasDefaultBorn && !map.HasWalkableCell && !MonsterWarrantHelper.IsMap(config, map))
            blockers.Add("没有已确认且可通行的 born0");
        // 两套区服条件均保留，真正使用哪套由角色区服在请求时决定。
        List<string> conditionErrors = [];
        bool hasSupportedGroup = false;
        foreach (string name in new[] { "cond", "condServer" })
        {
            if (!map.Definition.TryGetProperty(name, out JsonElement groups) ||
                groups.ValueKind != JsonValueKind.Array)
                continue;
            foreach (JsonElement group in groups.EnumerateArray())
            {
                string? error = UnsupportedGroup(group);
                if (error is null) hasSupportedGroup = true;
                else conditionErrors.Add(error);
            }
        }
        if (!hasSupportedGroup)
        {
            if (conditionErrors.Count == 0) blockers.Add("没有有效的场景进入条件组");
            else blockers.AddRange(conditionErrors);
        }
        return blockers.Distinct(StringComparer.Ordinal).ToArray();
    }

    /// <summary>
    /// 核对世界地图各大陆的推进顺序：目标大陆必须已经到访，或刚好是已到访最高大陆的下一层。
    /// </summary>
    /// <remarks>
    /// 此前服务端对 WorldMapConfig 的大陆图零门槛，配合 OpenAllInstances 全放行，
    /// 1 级新角色可以直接点世界地图飞到第17/18大陆；WorldMapConfig 里
    /// “开服31天+火龙之心48级+修真1000”这类 condSvr 只在客户端 canEnter 上显示，
    /// 服务端不校验，导致到访大陆(mainland:land)一步跳到17，
    /// 依赖 EnProp165 的大陆礼包(LandGiftConfig 只有1~14大陆)与剑魂九阶(10~15大陆)门槛全部失去意义。
    /// 这里只做顺序闸，不改变任何已到访大陆的回访自由。
    /// </remarks>
    /// <param name="role">切图候选角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="instanceId">目标副本编号。</param><param name="sceneId">目标场景编号。</param>
    /// <exception cref="GameplayException">跳过了中间大陆。</exception>
    internal static void ValidateMainlandProgress(RoleInfo role, GameConfig config, int instanceId, int sceneId)
    {
        if (!config.MainlandProgressGate)
            return;
        foreach (JsonProperty property in config.Table("WorldMapConfig").EnumerateObject())
        {
            JsonElement map = property.Value;
            if (map.ValueKind != JsonValueKind.Object ||
                !map.TryGetProperty("fbId", out JsonElement fbId) || !fbId.TryInt32(out int id) || id != instanceId)
                continue;
            if (!int.TryParse(property.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int land))
                continue;
            // 重塑神龙等配置编号25仍属于十八大陆，其余越界编号不参与大陆闸。
            if (land > 18)
                land = 18;
            if (land < 1)
                continue;
            // 当前所在地图的大陆也算已到访：登录直接落图不经过切图，不能因此把玩家锁死在本大陆。
            int highest = Math.Max(CurrentLand(role, config),
                checked((int)role.Game.Counters.GetValueOrDefault("mainland:land")));
            if (land > highest + 1)
                throw new GameplayException($"请先前往第{land - 1}大陆，再进入第{land}大陆。");
            // 通关特权(RechargeWelfareGiftConfig)只承诺通关到第10大陆，11大陆起必须真实满足
            // WorldMapConfig 自己那组条件（火龙之心等级、等级/转数、圣魂附体、五域至尊等）。
            // 此前 OpenAllInstances 会把所有场景条件组整体跳过，于是买过特权就能顺着顺序闸
            // 一路进到17/18大陆，到访事实(mainland:land)和后面的大陆礼包、剑魂九阶门槛全被架空。
            if (land < 11)
                return;
            if (map.TryGetProperty("cond", out JsonElement groups) &&
                groups.ValueKind == JsonValueKind.Array && groups.GetArrayLength() > 0 &&
                !groups.EnumerateArray().Any(group => GameplayConditionHelper.Satisfied(role, config, group)))
                throw new GameplayException($"尚未满足第{land}大陆的进入条件。");
            return;
        }
    }

    /// <summary>读取角色当前实际所处地图所属的大陆编号。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定客户端配置。</param>
    /// <returns>一至十八的大陆编号；非大陆图时为零。</returns>
    internal static int CurrentLand(RoleInfo role, GameConfig config)
    {
        foreach (JsonProperty property in config.Table("WorldMapConfig").EnumerateObject())
        {
            JsonElement map = property.Value;
            if (map.ValueKind != JsonValueKind.Object ||
                !map.TryGetProperty("fbId", out JsonElement fbId) || !fbId.TryInt32(out int id) ||
                id != role.InstanceId)
                continue;
            if (!int.TryParse(property.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int land))
                continue;
            if (land > 18)
                land = 18;
            if (land is >= 1 and <= 18)
                return land;
        }
        return 0;
    }

    /// <summary>在没有born0的地图上从中心连通区随机选择可通行落点，避免进入封闭区域。</summary>
    /// <param name="map">已加载的副本场景。</param>
    /// <returns>可通行网格坐标。</returns>
    /// <exception cref="GameplayException">地图没有任何从中心可达的通行格。</exception>
    internal static (int X, int Y) RandomEntry(SceneInfo map)
    {
        List<(int X, int Y)> reachable = MonsterWarrantHelper.ReachableMapCells(map);
        if (reachable.Count == 0)
            throw new GameplayException($"地图 {map.InstanceId}/{map.SceneId} 没有可通行落点。");
        return reachable[Random.Shared.Next(reachable.Count)];
    }

    /// <summary>验证原始条件组；普通地图递归检查前置，首次转职秘境另核职业、试炼与祭司事实。</summary>
    /// <param name="config">固定客户端配置。</param><param name="role">当前权威角色快照。</param>
    /// <param name="map">准确副本场景组合。</param><param name="conditionIndex">客户端传入的1-based组号。</param>
    /// <exception cref="GameplayException">条件未满足或依赖的玩法尚未恢复。</exception>
    public static void ValidateEntry(GameConfig config, RoleInfo role, SceneInfo map, int conditionIndex)
    {
        // 五行地狱五十层的五行之力门槛（ScenesConfig.cond type27）必须保留：全部开放模式本来会
        // 整体跳过条件组，导致一件五行装备都没穿的新号也能直接点进庚金十层。
        if (WuxingHellHelper.IsMap(map.InstanceId))
        {
            WuxingHellHelper.ValidateEntry(role, config, map);
            return;
        }
        // 混沌之地七境五层（庚金/青木/癸水/离火/厚土/太阴/极阳）是五行·圣魂石/混沌石的唯一来源，
        // 门槛照原表 type27（对炽炎法师增伤、受寒冰法师减伤、对亡灵术士增伤、太阴/极阳之力），
        // 开服 100 天那条与本服第 2 天的现实冲突，与五行地狱同一口径不校验。
        if (ChaosLandHelper.IsMap(map.InstanceId))
        {
            ChaosLandHelper.ValidateEntry(role, config, map);
            return;
        }
        // 全部开放模式下其余场景条件组（大陆章节、图鉴数量、雷帝修为等原服多周养成）
        // 不再作为切图前置：这些成长在本服没有对应系统，按原配置校验会让“前往”恒失败。
        if (config.OpenAllInstances)
            return;
        if (SwordWallHelper.IsMap(map.InstanceId, map.SceneId))
        {
            SwordWallHelper.ValidateEntry(role, config, map, conditionIndex);
            return;
        }
        // 专属入口核对职业和前置事实，实际NPC仍由切图处理器按区域配置核对。
        if (ChangeJobMapHelper.IsMap(map.InstanceId, map.SceneId))
        {
            ChangeJobMapHelper.ValidateEntry(role, config, map, conditionIndex, 0);
            return;
        }
        // 圣界按肉身成圣/圣魂附体成长等级校验，不套用普通私有副本阻断。
        if (HolyRealmMapHelper.IsMap(map.InstanceId, map.SceneId))
        {
            HolyRealmMapHelper.ValidateEntry(role, config, map, conditionIndex);
            return;
        }
        string[] blockers = GetBlockers(config, map);
        if (blockers.Length != 0)
            throw new GameplayException("该地图不能普通传送：" + string.Join("；", blockers));
        // 本地公共打宝图的多周养成门槛（大陆章节/图鉴数/伏魔鼎阶/高等级）在本地服无法自然达成；
        // 静态阻断已在 GetBlockers 放行，这里同步跳过条件组，否则点“前往”仍报“进入条件不足”。
        if (IsLocalFairyland(map.InstanceId, map.SceneId))
            return;
        JsonElement groups = Conditions(map.Definition, role.ServerId);
        if (groups.ValueKind != JsonValueKind.Array || conditionIndex <= 0 ||
            conditionIndex > groups.GetArrayLength())
            throw new GameplayException("地图进入条件组无效。");
        string? error = GroupError(config, role, groups[conditionIndex - 1]);
        if (error is not null)
            throw new GameplayException(error);
        // preScenes是资格前置，不是角色必须正站在前一张地图；客户端使用visited防止配置环。
        ValidatePreScenes(config, role, map.SceneId, map.Definition, []);
    }

    /// <summary>本服承载的火龙地图复用准确条件与前置，不沿用跨服组网及公共性阻断。</summary>
    /// <param name="config">固定配置。</param><param name="role">真实角色。</param>
    /// <param name="map">目标地图。</param><param name="conditionIndex">一开始的组号；零自动选择任一满足组。</param>
    public static void ValidateDragonEntry(GameConfig config, RoleInfo role, SceneInfo map, int conditionIndex)
    {
        JsonElement groups = Conditions(map.Definition, role.ServerId);
        if (groups.ValueKind != JsonValueKind.Array || groups.GetArrayLength() == 0 ||
            conditionIndex < 0 || conditionIndex > groups.GetArrayLength())
            throw new GameplayException("地图进入条件组无效。");
        bool passed = conditionIndex == 0
            ? groups.EnumerateArray().Any(group => GameplayConditionHelper.Satisfied(role, config, group))
            : GameplayConditionHelper.Satisfied(role, config, groups[conditionIndex - 1]);
        if (!passed) throw new GameplayException("尚未满足当前地图的进入条件。");
        ValidatePreScenes(config, role, map.SceneId, map.Definition, []);
    }

    /// <summary>按客户端preScenes语义要求每个前置场景至少有一组条件成立。</summary>
    /// <param name="config">只读配置。</param><param name="role">权威角色。</param>
    /// <param name="sceneId">当前递归场景。</param><param name="definition">该场景配置。</param>
    /// <param name="visited">已检查的场景集合。</param>
    private static void ValidatePreScenes(GameConfig config, RoleInfo role, int sceneId,
        JsonElement definition, HashSet<int> visited)
    {
        if (!visited.Add(sceneId) || !definition.TryGetProperty("preScenes", out JsonElement previous))
            return;
        if (previous.ValueKind != JsonValueKind.Array)
            throw new GameplayException("地图前置场景配置无效。");
        foreach (JsonElement value in previous.EnumerateArray())
        {
            if (value.ValueKind != JsonValueKind.Number || !value.TryInt32(out int id))
                throw new GameplayException("地图前置场景编号无效。");
            if (id == 0)
                continue;
            if (!config.TryEntry("ScenesConfig", id,
                    out JsonElement parent))
                throw new GameplayException($"前置场景 {id} 配置缺失。");
            ValidatePreScenes(config, role, id, parent, visited);
            JsonElement groups = Conditions(parent, role.ServerId);
            string? reason = "没有有效进入条件";
            bool passed = false;
            if (groups.ValueKind == JsonValueKind.Array)
                foreach (JsonElement group in groups.EnumerateArray())
                {
                    reason = GroupError(config, role, group);
                    if (reason is null) { passed = true; break; }
                }
            if (!passed)
                throw new GameplayException($"前置场景 {id} 条件未满足：{reason}");
        }
    }

    /// <summary>仅在serverLimit命中且condServer非空时选择区服专用条件。</summary>
    /// <param name="definition">原始场景配置。</param><param name="serverId">当前角色区服。</param>
    /// <returns>保留原始数组下标的条件组。</returns>
    private static JsonElement Conditions(JsonElement definition, int serverId)
    {
        if (definition.TryGetProperty("serverLimit", out JsonElement limit) &&
            limit.ValueKind == JsonValueKind.String &&
            definition.TryGetProperty("condServer", out JsonElement special) &&
            special.ValueKind == JsonValueKind.Array && special.GetArrayLength() > 0)
        {
            foreach (string range in (limit.GetString() ?? "").Split(','))
            {
                string[] bounds = range.Split('-');
                if (int.TryParse(bounds[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int first) &&
                    (bounds.Length == 1 && serverId == first ||
                     bounds.Length == 2 && int.TryParse(bounds[1], NumberStyles.Integer,
                         CultureInfo.InvariantCulture, out int last) && serverId >= first && serverId <= last))
                    return special;
            }
        }
        return definition.TryGetProperty("cond", out JsonElement normal) ? normal : default;
    }

    /// <summary>识别整组条件能否由当前持久事实可靠验证，日条件严格要求整数，不把空组视为无条件通过。</summary>
    /// <param name="group">原始组。</param><returns>不支持原因，或null表示可检查。</returns>
    private static string? UnsupportedGroup(JsonElement group)
    {
        if (group.ValueKind != JsonValueKind.Array || group.GetArrayLength() == 0 ||
            group[0].ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return "场景进入条件组为空";
        foreach (JsonElement condition in group.EnumerateArray())
        {
            if (condition.ValueKind == JsonValueKind.Null) continue;
            int type = Int(condition, "type");
            // 52装扮激活、53通关特权（RechargeWelfareGiftConfig任一档已购买）由
            // GameplayConditionHelper.Satisfied统一判定，瑶池圣地一层就用53。
            if (type is not (1 or 3 or 18 or 21 or 26 or 27 or 28 or 40 or 42 or 45 or 48 or 49 or 50 or 51 or
                52 or 53 or 54 or 55 or 57 or 60 or 65 or 66 or 67 or 68 or 71 or 72 or 74 or 75))
                return type == 4 ? "入口消耗尚未接入切图事务" : $"进入条件类型 {type} 尚未接入";
            if (type == 3 && (!TryInteger(condition, "value", out int openDay) || openDay < 0))
                return "进入开服日条件配置无效";
            if (type == 28 &&
                (!condition.TryGetProperty("dayRange", out JsonElement range) ||
                 range.ValueKind != JsonValueKind.Array || range.GetArrayLength() != 2 ||
                 range[0].ValueKind != JsonValueKind.Number ||
                 range[1].ValueKind != JsonValueKind.Number ||
                 !range[0].TryInt32(out int firstDay) ||
                 !range[1].TryInt32(out int lastDay) ||
                 firstDay < 0 || lastDay < firstDay))
                return "进入开服日区间配置无效";
            if (type is 21 or 27)
            {
                if (!condition.TryGetProperty("limit", out JsonElement limits) ||
                    limits.ValueKind != JsonValueKind.Array)
                    return "进入属性条件配置无效";
                foreach (JsonElement limit in limits.EnumerateArray())
                {
                    if (limit.ValueKind == JsonValueKind.Null) continue;
                    if (limit.ValueKind != JsonValueKind.Object ||
                        !limit.TryGetProperty("id", out JsonElement identifier) ||
                        identifier.ValueKind != JsonValueKind.Number || !identifier.TryInt32(out _))
                        return "进入属性编号配置无效";
                    int id = Int(limit, "id");
                    // 33/165与当前Appearance发送的真实值一致；其他成长属性不能冒充等级。
                    if (type == 21 && id is not (12 or 14 or 29 or 33 or 46 or 165 or 169 or 171))
                        return $"角色表现属性 {id} 的成长系统尚未接入";
                    string comparison = Text(limit, "type");
                    if (comparison is not ("" or ">" or ">=" or "<" or "<=" or "==" or "!=") ||
                        !limit.TryGetProperty("value", out JsonElement number) ||
                        number.ValueKind != JsonValueKind.Number)
                        return "进入属性比较配置无效";
                }
            }
            if ((type is 18 or 55) && (!condition.TryGetProperty("id", out JsonElement target) ||
                                    target.ValueKind != JsonValueKind.Number ||
                                    !target.TryInt32(out _) ||
                                    !condition.TryGetProperty("value", out JsonElement value) ||
                                    value.ValueKind != JsonValueKind.Number))
                return "装备或货币进入条件配置无效";
        }
        return null;
    }

    /// <summary>按AND检查组内条件，日条件以角色创建日为准，属性限制内部也为AND；不变更状态或扣费。</summary>
    /// <param name="config">固定配置。</param><param name="role">权威角色事实。</param>
    /// <param name="group">单个原始条件组。</param><returns>首个拒绝原因，或null表示通过。</returns>
    private static string? GroupError(GameConfig config, RoleInfo role, JsonElement group)
    {
        string? unsupported = UnsupportedGroup(group);
        if (unsupported is not null) return unsupported;
        return GameplayConditionHelper.Satisfied(role, config, group)
            ? null : "尚未满足地图前置、成长或角色属性条件。";
    }

    /// <summary>还原Currency.get默认关联余额语义，只用于进入资格检查，不执行扣费。</summary>
    /// <param name="config">固定MoneyConfig。</param><param name="role">权威角色。</param>
    /// <param name="type">客户端货币编号。</param><returns>主余额加配置关联余额。</returns>
    private static double CurrencyAmount(GameConfig config, RoleInfo role, int type)
    {
        double amount = role.Game.Currencies.FirstOrDefault(value => value.Type == type)?.Amount ?? 0;
        if (config.TryEntry("MoneyConfig", type,
                out JsonElement definition) && definition.TryGetProperty("relation", out JsonElement relation) &&
            relation.ValueKind == JsonValueKind.Number && relation.TryInt32(out int linked))
            amount += role.Game.Currencies.FirstOrDefault(value => value.Type == linked)?.Amount ?? 0;
        return amount;
    }

    /// <summary>使用客户端getLimitBoolean支持的六种比较，空字符串默认大于等于。</summary>
    /// <param name="comparison">原始运算符。</param><param name="current">当前值。</param>
    /// <param name="required">配置值。</param><returns>比较结果。</returns>
    private static bool Compare(string comparison, double current, double required) => comparison switch
    {
        ">" => current > required, "" or ">=" => current >= required, "<" => current < required,
        "<=" => current <= required, "==" => current == required, "!=" => current != required, _ => false
    };

    /// <summary>读取可选配置整数；缺失字段返回客户端使用的零值。</summary>
    /// <param name="value">配置对象。</param><param name="name">字段名。</param><returns>整数。</returns>
    private static int Int(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out JsonElement property) &&
        property.ValueKind == JsonValueKind.Number && property.TryInt32(out int result) ? result : 0;

    /// <summary>读取存在且可表示为Int32的配置整数，不把字符串或小数隐式转换为条件值。</summary>
    /// <param name="value">原始配置对象。</param><param name="name">字段名称。</param>
    /// <param name="result">成功时返回的整数值。</param>
    /// <returns>字段存在且为合法Int32时返回true。</returns>
    private static bool TryInteger(JsonElement value, string name, out int result)
    {
        result = 0;
        return value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out JsonElement property) &&
            property.ValueKind == JsonValueKind.Number && property.TryInt32(out result);
    }

    /// <summary>读取可选配置数值。</summary>
    /// <param name="value">配置对象。</param><param name="name">字段名。</param><returns>数值或零。</returns>
    private static double Number(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out JsonElement property) &&
        property.ValueKind == JsonValueKind.Number
            ? property.GetDouble() : 0;

    /// <summary>读取可选字符串，避免改变比较运算符和区服范围原文。</summary>
    /// <param name="value">配置对象。</param><param name="name">字段名。</param><returns>字符串或空。</returns>
    private static string Text(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out JsonElement property) &&
        property.ValueKind == JsonValueKind.String
            ? property.GetString() ?? "" : "";
}
