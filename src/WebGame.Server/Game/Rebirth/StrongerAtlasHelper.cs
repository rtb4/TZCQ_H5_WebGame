using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>神宵宝鉴/伏妖/镇魔图鉴共享的原生AtlasType=1状态、成本及属性来源；r211 追加 HuanMoAtlasCC AtlasType=2/3 本命/魔魂技能，r212 镇魔图鉴 41..70 激活消耗 demonCost 妖物。</summary>
internal static class StrongerAtlasHelper
{
    /// <summary>客户端 SpecialAttrType.AtlasCostReduce=504（AttrPowerConfig[2][504].reduceItem 由图鉴升级 getCostArr 消费）。</summary>
    internal const int AtlasCostReduceType = 504;

    /// <summary>客户端 HuanMoAtlasCC.AtlasType：1 图鉴（TuJianConfig），2 本命技能（BenMingSkillConfig），3 魔魂技能（MoHunSkillConfig）。</summary>
    internal const int TypeAtlas = 1, TypeBenMingSkill = 2, TypeMoHunSkill = 3;

    /// <summary>客户端 HuanMoAtlasCC.postInit 可接收且本轮提供 C127/7 升级数据的图鉴类别（type 5/6/7 镇魔由 SubdueDemons 80/162..167 与图鉴 41..70 承载，不经 C127/7 升级）。</summary>
    internal static readonly int[] SupportedTypes = [TypeAtlas, TypeBenMingSkill, TypeMoHunSkill];

    /// <summary>返回图鉴类别中文名，用于 r211 升级日志。</summary>
    /// <param name="type">HuanMoAtlasCC.AtlasType。</param><returns>类别展示名。</returns>
    internal static string TypeName(int type) => type switch
    {
        TypeAtlas => "图鉴",
        TypeBenMingSkill => "本命技能",
        TypeMoHunSkill => "魔魂技能",
        _ => $"图鉴类型{type}"
    };

    /// <summary>映射 HuanMoSkillData.getConfig 使用的 1460 配置表：type=2 BenMingSkillConfig，type=3 MoHunSkillConfig。</summary>
    /// <param name="type">HuanMoAtlasCC.AtlasType。</param><returns>配置表名。</returns>
    internal static string SkillTable(int type) => type switch
    {
        TypeBenMingSkill => "BenMingSkillConfig",
        TypeMoHunSkill => "MoHunSkillConfig",
        _ => throw new GameplayException("该图鉴类型尚未开放。")
    };

    /// <summary>读取单个图鉴等级；未激活为-1，不能与普通成长的零级状态混淆。</summary>
    /// <param name="role">角色事实。</param><param name="id">图鉴真实编号。</param><returns>-1或当前有效等级。</returns>
    internal static int Level(RoleInfo role, int id) =>
        role.Game.Counters.GetValueOrDefault(Key(TypeAtlas, id), -1);

    /// <summary>验证并激活或升级一个AtlasType=1图鉴，扣费和等级事实由外层快照同次保存。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定客户端配置。</param>
    /// <param name="id">真实图鉴编号。</param><returns>激活或升级后的等级。</returns>
    internal static int Upgrade(RoleInfo role, GameConfig config, int id)
    {
        if (!config.TryEntry("TuJianConfig", id, out JsonElement levels))
            throw new GameplayException("该图鉴尚未开放。");
        int currentLevel = Level(role, id);
        if (!levels.TryGetProperty(currentLevel.ToString(CultureInfo.InvariantCulture), out JsonElement current) ||
            !levels.TryGetProperty((currentLevel + 1).ToString(CultureInfo.InvariantCulture), out JsonElement next))
            throw new GameplayException("图鉴已达等级上限或无法激活。");
        if (current.TryGetProperty("posRankLimit", out JsonElement rank) &&
            GameplayConditionHelper.EquippedRank(role, config, rank[0].GetInt32()) < rank[1].GetInt32())
            throw new GameplayException("尚未达到图鉴要求的装备品阶。");
        if (current.TryGetProperty("actSome", out JsonElement requirements) &&
            requirements.ValueKind == JsonValueKind.Array)
        {
            int active = requirements.EnumerateArray().Count(value => Level(role, value.GetInt32()) >= 0);
            if (active < CombatEffectHelper.Number(current, "actNum"))
                throw new GameplayException("尚未激活足够数量的关联图鉴。");
        }
        if (current.TryGetProperty("cond", out JsonElement conditions))
            GameplayConditionHelper.Require(role, config, conditions);
        if (current.TryGetProperty("cost1", out JsonElement costs) && costs.GetArrayLength() > 0)
            RewardHelper.Consume(role, config, ReducedCosts(role, config, costs));
        if (current.TryGetProperty("demonCost", out JsonElement demonCost) && demonCost.ValueKind == JsonValueKind.Object)
        {
            // r212：TuJianConfig 41..70（suitType 5/6/7 镇魔图鉴）的 -1 层含 demonCost {index,count}；
            // 对齐客户端 SubdueDemonsAtlasItem.onBtnGet（demonIsConsumeEnough 后直接 C127/7），
            // 激活时扣减 TaoistDemonHelper 的真实妖物持有计数（stronger:demon:owned:{index}），失败整体回滚。
            string displayName = current.TryGetProperty("name", out JsonElement atlasName) ? atlasName.GetString() ?? "" : "";
            TaoistDemonHelper.ConsumeDemon(role, config, demonCost, displayName);
        }
        int nextLevel = currentLevel + 1;
        role.Game.Counters[Key(TypeAtlas, id)] = nextLevel;
        if (next.TryGetProperty("rewards", out JsonElement rewards))
            RewardHelper.Apply(role, config, RewardHelper.Read(rewards));
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("atlas", id, 1, role.MapId));
        return nextLevel;
    }

    /// <summary>
    /// 对齐客户端图鉴升级窗口 getCostArr(cost1)：按当前已生效的减耗属性 504（宝鉴特权 TeQuan281/物品119005）
    /// 读取 AttrPowerConfig[2][504].reduceItem，将匹配资源的数量按 ceil(count*(1-value/10000)) 减免。
    /// 无有效减耗或配置无 reduceItem 时保持原成本；减免为 0 的成本项不再送入支付器。
    /// </summary>
    /// <param name="role">独立候选角色。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="costs">当前层 cost1 配置数组。</param>
    /// <returns>实际应扣除的成本列表。</returns>
    private static RewardInfo[] ReducedCosts(RoleInfo role, GameConfig config, JsonElement costs)
    {
        RewardInfo[] raw = RewardHelper.Read(costs);
        int reduction = PrivilegeHelper.SpecialAttributes(role, config).GetValueOrDefault(AtlasCostReduceType);
        if (reduction <= 0)
            return raw;
        if (!config.Table("AttrPowerConfig").TryGetProperty("2", out JsonElement specialPower) ||
            !specialPower.TryGetProperty(AtlasCostReduceType.ToString(CultureInfo.InvariantCulture), out JsonElement power) ||
            !power.TryGetProperty("reduceItem", out JsonElement reductions) ||
            reductions.ValueKind != JsonValueKind.Array || reductions.GetArrayLength() == 0)
            return raw;
        double factor = Math.Max(0, 1 - reduction / 10000d);
        return raw.Select(cost =>
        {
            bool matched = reductions.EnumerateArray().Any(row =>
                CombatEffectHelper.Number(row, "id") == cost.Id &&
                CombatEffectHelper.Number(row, "type") == cost.Type);
            return matched
                ? new RewardInfo(cost.Type, cost.Id, checked((long)Math.Ceiling(cost.Count * factor)))
                : cost;
        }).Where(cost => cost.Count > 0).ToArray();
    }

    /// <summary>汇总已激活图鉴的固定和特殊属性，排除未激活入口展示层。</summary>
    /// <param name="role">当前角色。</param><param name="config">图鉴和角色配置。</param>
    /// <returns>按真实职业展开的常驻属性来源。</returns>
    internal static IEnumerable<KeyValuePair<int, double>> Attributes(RoleInfo role, GameConfig config)
    {
        foreach (JsonProperty atlas in config.Table("TuJianConfig").EnumerateObject())
        {
            if (!int.TryParse(atlas.Name, out int id) || id < 1) continue;
            JsonElement levels = atlas.Value;
            int level = Level(role, id);
            if (level < 0 || !levels.TryGetProperty(level.ToString(CultureInfo.InvariantCulture), out JsonElement entry) ||
                !entry.TryGetProperty("attrs", out JsonElement attrs) || attrs.ValueKind != JsonValueKind.Object)
                continue;
            foreach (string job in new[] { "0", role.Job.ToString(CultureInfo.InvariantCulture) }.Distinct())
                if (attrs.TryGetProperty(job, out JsonElement rows))
                    foreach (JsonElement row in rows.EnumerateArray())
                        yield return new(CombatEffectHelper.Number(row, "type"), row.GetProperty("value").GetDouble());
        }
    }

    /// <summary>
    /// 汇总神宵宝鉴/猎魔图鉴按页签收集达到档位后的套装属性（TuJianSuitConfig，r210）。
    /// 对齐客户端 HuanMoAtlasSuitAttrItem/getSuitFinishNum(tab[0], tab[1], needLv)：
    /// 页签为 TuJianTabConfig[tab[0]][tab[1]]，统计其中 level+1 &gt;= needLv 的图鉴数量，达到 num 即该档套装生效。
    /// </summary>
    /// <param name="role">当前角色。</param><param name="config">图鉴与页签配置。</param>
    /// <returns>已达成档位的固定属性来源。</returns>
    internal static IEnumerable<KeyValuePair<int, double>> SuitAttributes(RoleInfo role, GameConfig config)
    {
        foreach ((string _, JsonElement attrs) in AchievedSuits(role, config))
            foreach (string job in new[] { "0", role.Job.ToString(CultureInfo.InvariantCulture) }.Distinct())
                if (attrs.TryGetProperty(job, out JsonElement rows) && rows.ValueKind == JsonValueKind.Array)
                    foreach (JsonElement row in rows.EnumerateArray())
                        yield return new(CombatEffectHelper.Number(row, "type"), row.GetProperty("value").GetDouble());
    }

    /// <summary>返回当前已达成套装档位标识（group-tier），供升级日志与回归核对。</summary>
    /// <param name="role">当前角色。</param><param name="config">图鉴与页签配置。</param>
    /// <returns>已达成档位标识数组。</returns>
    internal static string[] SuitTiers(RoleInfo role, GameConfig config) =>
        AchievedSuits(role, config).Select(item => item.Key).ToArray();

    /// <summary>
    /// 返回已达成套装档位及属性合计（按属性类型升序，例如 "54=165000,60=95000,181=95000"），供 r210 升级日志与回归核对。
    /// 54(生命加成)/60(双防加成)/181(攻魔道加成) 由 RoleAttrHelper.AddSource 进入百分比层并作用于最终固定属性。
    /// </summary>
    /// <param name="role">当前角色。</param><param name="config">图鉴与页签配置。</param>
    /// <returns>属性类型=合计值 的逗号分隔字符串。</returns>
    internal static string SuitAttributeSummary(RoleInfo role, GameConfig config) =>
        string.Join(",", SuitAttributes(role, config)
            .GroupBy(pair => pair.Key)
            .OrderBy(group => group.Key)
            .Select(group => $"{group.Key}={group.Sum(pair => pair.Value).ToString("0.####", CultureInfo.InvariantCulture)}"));

    /// <summary>逐个套装档位统计页签内已激活图鉴数，按 needLv/num 判定是否达成。</summary>
    /// <param name="role">当前角色。</param><param name="config">图鉴与页签配置。</param>
    /// <returns>已达成档位的配置键（suitType-num）与 attrs 节点。</returns>
    private static IEnumerable<(string Key, JsonElement Attrs)> AchievedSuits(RoleInfo role, GameConfig config)
    {
        // 1460 TuJianSuitConfig 结构：suitType -> 档位num键 -> 项("1") -> {attrs,type,tab,idAry,needLv,num}；
        // 客户端 HuanMoAtlasSuitAttrItem.data 即第三层对象（see for..in t 读取 d.tab/d.needLv/d.num/d.attrs）。
        foreach (JsonProperty group in config.Table("TuJianSuitConfig").EnumerateObject())
        {
            if (group.Value.ValueKind != JsonValueKind.Object) continue;
            foreach (JsonProperty needGroup in group.Value.EnumerateObject())
            {
                if (needGroup.Value.ValueKind != JsonValueKind.Object) continue;
                foreach (JsonProperty tier in needGroup.Value.EnumerateObject())
                {
                    JsonElement suit = tier.Value;
                    if (suit.ValueKind != JsonValueKind.Object ||
                        !suit.TryGetProperty("attrs", out JsonElement attrs) || attrs.ValueKind != JsonValueKind.Object ||
                        !suit.TryGetProperty("tab", out JsonElement tab) || tab.ValueKind != JsonValueKind.Array || tab.GetArrayLength() != 2 ||
                        !suit.TryGetProperty("idAry", out JsonElement ids) || ids.ValueKind != JsonValueKind.Array)
                        continue;
                    int needLv = suit.TryGetProperty("needLv", out JsonElement needLvValue) ? needLvValue.GetInt32() : 1;
                    int need = suit.TryGetProperty("num", out JsonElement needValue) ? needValue.GetInt32() : ids.GetArrayLength();
                    int[] pageIds = SuitPageIds(config, tab[0].GetInt32(), tab[1].GetInt32()) ??
                        ids.EnumerateArray().Select(value => value.GetInt32()).ToArray();
                    if (pageIds.Count(id => Level(role, id) + 1 >= needLv) < need) continue;
                    yield return ($"{group.Name}-{needGroup.Name}", attrs);
                }
            }
        }
    }

    /// <summary>读取 TuJianTabConfig[tabId][subIndex].idAry；页签缺失时返回null由调用方回退套装自身idAry。</summary>
    /// <param name="config">固定客户端配置。</param><param name="tabId">页签分类（1神宵宝鉴/2猎魔图鉴）。</param>
    /// <param name="subIndex">分类下的子页签序号。</param>
    /// <returns>页签图鉴编号，或null。</returns>
    private static int[]? SuitPageIds(GameConfig config, int tabId, int subIndex)
    {
        if (!config.Table("TuJianTabConfig").TryGetProperty(tabId.ToString(CultureInfo.InvariantCulture), out JsonElement tabs) ||
            tabs.ValueKind != JsonValueKind.Object ||
            !tabs.TryGetProperty(subIndex.ToString(CultureInfo.InvariantCulture), out JsonElement page) ||
            page.ValueKind != JsonValueKind.Object ||
            !page.TryGetProperty("idAry", out JsonElement ids) || ids.ValueKind != JsonValueKind.Array)
            return null;
        return ids.EnumerateArray().Select(value => value.GetInt32()).ToArray();
    }

    /// <summary>构造客户端127/6图鉴状态，并带入非神宵的伏妖子图鉴实际事实。</summary>
    /// <param name="role">已加载角色。</param><param name="config">固定图鉴目录。</param>
    /// <returns>准确id/level二元组，未激活记录同样下发以清除客户端旧缓存。</returns>
    internal static int[] States(RoleInfo role, GameConfig config)
    {
        return config.Table("TuJianConfig").EnumerateObject()
            .Select(pair => int.Parse(pair.Name, CultureInfo.InvariantCulture)).Where(id => id > 0).Order()
            .SelectMany(id => new[] { id, Level(role, id) }).ToArray();
    }

    /// <summary>读取本命/魔魂技能等级；未记录时与客户端 HuanMoSkillData 初始 level=0 一致。</summary>
    /// <param name="role">角色事实。</param><param name="type">2 本命技能或 3 魔魂技能。</param><param name="id">技能编号。</param>
    /// <returns>当前等级（0 起）。</returns>
    internal static int SkillLevel(RoleInfo role, int type, int id) =>
        role.Game.Counters.GetValueOrDefault(Key(type, id), 0);

    /// <summary>构造客户端 127/6 本命/魔魂技能状态（id,level 二元组），按配置编号升序全量下发。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定客户端配置。</param><param name="type">2 本命技能或 3 魔魂技能。</param>
    /// <returns>准确 id/level 二元组。</returns>
    internal static int[] SkillStates(RoleInfo role, GameConfig config, int type)
    {
        return config.Table(SkillTable(type)).EnumerateObject()
            .Select(pair => int.Parse(pair.Name, CultureInfo.InvariantCulture)).Where(id => id > 0).Order()
            .SelectMany(id => new[] { id, SkillLevel(role, type, id) }).ToArray();
    }

    /// <summary>
    /// 对齐客户端 HuanMoSkillData.getIsCanUp/tipStr 验证并升级本命技能（BenMingSkillConfig）或魔魂技能（MoHunSkillConfig）：
    /// currConfig=配置[level]，nextConfig=配置[level+1]；currConfig.tujianLimit=[图鉴编号, 要求等级] 要求 TuJianConfig 图鉴等级达标；
    /// currConfig.cost1 非空时按原价消耗（HuanMoSkillData.getIsCanUp 直接使用 cost1，不应用 AtlasCostReduce 504）。
    /// 等级事实与材料消耗由外层 CommitGameplayAsync 同次保存。
    /// </summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="type">2 本命技能或 3 魔魂技能。</param><param name="id">技能编号。</param>
    /// <returns>升级后的等级。</returns>
    internal static int UpgradeSkill(RoleInfo role, GameConfig config, int type, int id)
    {
        if (type is not (TypeBenMingSkill or TypeMoHunSkill))
            throw new GameplayException("该图鉴类型尚未开放。");
        string tableName = SkillTable(type);
        if (!config.Table(tableName).TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out JsonElement levels) ||
            levels.ValueKind != JsonValueKind.Object)
            throw new GameplayException($"{TypeName(type)}尚未开放。");
        int currentLevel = SkillLevel(role, type, id);
        if (!levels.TryGetProperty(currentLevel.ToString(CultureInfo.InvariantCulture), out JsonElement current) ||
            current.ValueKind != JsonValueKind.Object ||
            !levels.TryGetProperty((currentLevel + 1).ToString(CultureInfo.InvariantCulture), out JsonElement next) ||
            next.ValueKind != JsonValueKind.Object)
            throw new GameplayException($"{TypeName(type)}已达等级上限。");
        if (current.TryGetProperty("tujianLimit", out JsonElement limit) && limit.ValueKind == JsonValueKind.Array &&
            limit.GetArrayLength() >= 2)
        {
            int atlasId = limit[0].GetInt32(), needLevel = limit[1].GetInt32();
            if (Level(role, atlasId) < needLevel)
                throw new GameplayException($"需要先激活或提升图鉴{atlasId}至{needLevel}阶。");
        }
        if (current.TryGetProperty("cost1", out JsonElement costs) && costs.ValueKind == JsonValueKind.Array &&
            costs.GetArrayLength() > 0)
            RewardHelper.Consume(role, config, RewardHelper.Read(costs));
        int nextLevel = currentLevel + 1;
        role.Game.Counters[Key(type, id)] = nextLevel;
        if (next.TryGetProperty("rewards", out JsonElement rewards) && rewards.ValueKind == JsonValueKind.Array &&
            rewards.GetArrayLength() > 0)
            RewardHelper.Apply(role, config, RewardHelper.Read(rewards));
        return nextLevel;
    }

    /// <summary>生成图鉴/本命技能/魔魂技能角色事实键。</summary>
    /// <param name="type">HuanMoAtlasCC.AtlasType。</param><param name="id">图鉴或技能编号。</param><returns>稳定的Counter键。</returns>
    private static string Key(int type, int id) => $"atlas:{type}:{id}";
}
