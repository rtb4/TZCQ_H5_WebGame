using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>万界争锋武将：拥有、升星、升级、重置、上阵、技能与激活奖励，全部按配置核对。</summary>
internal static class CountryWarGeneralHelper
{
    /// <summary>战力只统计客户端 POWER_ATTR_MAP：atAtkMax=5、atMagicMax=7、atDaoismMax=9、maxGMD=180。</summary>
    private static readonly HashSet<int> PowerAttrTypes = [5, 7, 9, 180];

    /// <summary>一次上阵最多五席，与CountryWarGeneralPosConfig的pos数量一致。</summary>
    public const int MaximumPositions = 8;

    /// <summary>按当前国战剧本同步武将状态；剧本变化时清空上一赛季的武将事实。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    /// <returns>当前计划的武将状态。</returns>
    public static CountryWarGeneralStateInfo Ensure(RoleInfo role, GameConfig config)
    {
        int plan = Plan(role);
        JsonElement table = config.Table("CountryWarGeneralConfig");
        if (!table.TryGetProperty(plan.ToString(CultureInfo.InvariantCulture), out JsonElement planRows))
        {
            plan = 1;
            table.TryGetProperty("1", out planRows);
        }
        CountryWarGeneralStateInfo state = role.Game.CountryWarGeneral;
        if (state.Plan != plan)
            state = role.Game.CountryWarGeneral = new CountryWarGeneralStateInfo { Plan = plan };
        // 客户端点将出征直接拿阵位武将id去查武将表取star，阵位上挂着本剧本不存在的武将就会
        // “reading 'star' of null”整页崩。取状态时顺手自愈，清掉配置外武将与指向它们的阵位。
        if (planRows.ValueKind == JsonValueKind.Object)
        {
            foreach (int stale in state.Generals.Keys
                         .Where(id => !planRows.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out _))
                         .ToArray())
                state.Generals.Remove(stale);
            foreach (int pos in state.Battle
                         .Where(pair => !state.Generals.ContainsKey(pair.Value)).Select(pair => pair.Key).ToArray())
                state.Battle.Remove(pos);
        }
        return state;
    }

    /// <summary>读取当前国战剧本号，未报名时退化为1。</summary>
    /// <param name="role">候选角色。</param><returns>大于零的剧本号。</returns>
    public static int Plan(RoleInfo role) => role.Game.CountryWar.Story > 0 ? role.Game.CountryWar.Story : 1;

    /// <summary>读取武将基础行，配置缺失时拒绝，不按编号猜测属性。</summary>
    /// <param name="config">固定配置。</param><param name="plan">剧本号。</param><param name="id">武将编号。</param>
    /// <returns>CountryWarGeneralConfig的武将行。</returns>
    public static JsonElement GeneralRow(GameConfig config, int plan, int id)
    {
        JsonElement plans = config.Table("CountryWarGeneralConfig");
        if (!plans.TryGetProperty(plan.ToString(CultureInfo.InvariantCulture), out JsonElement generals) ||
            !generals.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out JsonElement row))
            throw new GameplayException("该武将不在当前国战剧本配置中。");
        return row;
    }

    /// <summary>是否已经拥有该武将。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param><param name="id">武将编号。</param>
    /// <returns>已拥有为true。</returns>
    public static bool Owns(RoleInfo role, GameConfig config, int id)
    {
        CountryWarGeneralStateInfo state = Ensure(role, config);
        return state.Generals.ContainsKey(id);
    }

    /// <summary>把武将道具或招募结果登记为拥有；已拥有时不改星级，由调用方转成碎片。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="plan">剧本号。</param><param name="id">武将编号。</param>
    /// <returns>首次拥有为true。</returns>
    public static bool Grant(RoleInfo role, GameConfig config, int plan, int id)
    {
        GeneralRow(config, plan, id);
        CountryWarGeneralStateInfo state = Ensure(role, config);
        if (state.Generals.ContainsKey(id))
            return false;
        state.Generals[id] = new CountryWarGeneralInfo { Id = id, Star = 1, Level = 0 };
        return true;
    }

    /// <summary>按协议组装完整武将信息，含武将列表、上阵与总战力。</summary>
    /// <param name="role">权威角色或候选。</param><param name="config">固定配置。</param>
    /// <returns>143/7的响应主体。</returns>
    public static Protocol.s2cCountryWarGeneralInfo Info(RoleInfo role, GameConfig config)
    {
        CountryWarGeneralStateInfo state = Ensure(role, config);
        Protocol.s2cCountryWarGeneralInfo response = new()
        {
            StoryId = state.Plan,
            TotalPower = TotalPower(role, config)
        };
        foreach (CountryWarGeneralInfo info in state.Generals.Values.OrderBy(item => item.Id))
        {
            response.General.Add(new Protocol.countryWarGeneralProto
            {
                Id = info.Id, Star = info.Star, Level = info.Level, IsGet = info.IsGet ? 1 : 0
            });
        }
        return response;
    }

    /// <summary>升星：未拥有时按0星行合成武将，已拥有时消耗下一星级成本推进星级。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="id">武将编号。</param><param name="costType">0用costs（碎片），1用costs2（武将道具本体）。</param>
    /// <param name="isNew">true表示本次由碎片或本体首次合成出该武将。</param>
    /// <returns>升星后的星级。</returns>
    public static int StarUp(RoleInfo role, GameConfig config, int id, int costType, out bool isNew)
    {
        isNew = false;
        CountryWarGeneralStateInfo state = Ensure(role, config);
        JsonElement row;
        if (state.Generals.TryGetValue(id, out CountryWarGeneralInfo? info2) && info2.Star <= 1 &&
            ActivationOnly(role, config, state.Plan, id, costType))
        {
            // 客户端界面仍停在“未激活、消耗碎片”的形态（0星行材料够、下一星材料不够）；
            // 这时按激活回执（way=1）返回，不再扣一次碎片，让客户端切到已激活态。
            isNew = true;
            return info2.Star <= 0 ? 1 : info2.Star;
        }
        if (!state.Generals.TryGetValue(id, out CountryWarGeneralInfo? info))
        {
            // 0星行：costs 是碎片、costs2 是武将道具本体，两者都能合成同一个武将。
            row = StarRow(config, state.Plan, id, 0);
            JsonElement initCost = PickCosts(row, costType);
            if (initCost.ValueKind != JsonValueKind.Array || initCost.GetArrayLength() == 0)
                throw new GameplayException("该武将缺少激活材料配置。");
            RewardHelper.Consume(role, config, RewardHelper.Read(initCost));
            info = new CountryWarGeneralInfo { Id = id, Star = 1, Level = 0 };
            state.Generals[id] = info;
            isNew = true;
            return info.Star;
        }
        row = StarRow(config, state.Plan, id, info.Star + 1);
        JsonElement costs = PickCosts(row, costType);
        if (costs.ValueKind != JsonValueKind.Array || costs.GetArrayLength() == 0)
            throw new GameplayException("该武将星级已达上限。");
        RewardHelper.Consume(role, config, RewardHelper.Read(costs));
        info.Star++;
        return info.Star;
    }

    /// <summary>升级：按下一等级行消耗costs并推进等级。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="id">武将编号。</param>
    /// <returns>升级后的等级。</returns>
    public static int LevelUp(RoleInfo role, GameConfig config, int id)
    {
        CountryWarGeneralStateInfo state = Ensure(role, config);
        if (!state.Generals.TryGetValue(id, out CountryWarGeneralInfo? info))
            throw new GameplayException("尚未拥有该武将。");
        JsonElement row = LevelRow(config, state.Plan, id, info.Level + 1);
        JsonElement costs = Costs(row, "costs");
        if (costs.ValueKind != JsonValueKind.Array || costs.GetArrayLength() == 0)
            throw new GameplayException("该武将等级已达上限。");
        RewardHelper.Consume(role, config, RewardHelper.Read(costs));
        info.Level++;
        return info.Level;
    }

    /// <summary>重置：0返还等级投入并回到0级，1返还星级投入并回到1星。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="id">武将编号。</param><param name="resetType">0等级、1星级。</param>
    public static void Reset(RoleInfo role, GameConfig config, int id, int resetType)
    {
        CountryWarGeneralStateInfo state = Ensure(role, config);
        if (!state.Generals.TryGetValue(id, out CountryWarGeneralInfo? info))
            throw new GameplayException("尚未拥有该武将。");
        if (resetType == 0)
        {
            if (info.Level <= 0) throw new GameplayException("该武将尚未升级，无需重置。");
            for (int level = 1; level <= info.Level; level++)
                Refund(role, config, Costs(LevelRow(config, state.Plan, id, level), "costs"));
            info.Level = 0;
            return;
        }
        if (resetType != 1) throw new GameplayException("武将重置类型无效。");
        if (info.Star <= 1) throw new GameplayException("该武将尚未升星，无需重置。");
        for (int star = 2; star <= info.Star; star++)
            Refund(role, config, Costs(StarRow(config, state.Plan, id, star), "costs"));
        info.Star = 1;
    }

    /// <summary>上阵或下阵：阵位存在、武将已拥有、类型匹配且不被其它阵位重复使用。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="pos">阵位编号。</param><param name="generalId">武将编号，零表示下阵。</param>
    /// <returns>当前阵位上的武将编号。</returns>
    public static int Battle(RoleInfo role, GameConfig config, int pos, int generalId)
    {
        CountryWarGeneralStateInfo state = Ensure(role, config);
        JsonElement posRow = PosRow(config, state.Plan, pos);
        if (generalId <= 0)
        {
            state.Battle.Remove(pos);
            return 0;
        }
        if (!state.Generals.TryGetValue(generalId, out _))
            throw new GameplayException("尚未拥有该武将。");
        JsonElement general = GeneralRow(config, state.Plan, generalId);
        // 客户端用武将基础行的 type（不是 generalType）与阵位 generalType 数组比对。
        int type = Int(general, "type");
        JsonElement allowed = posRow.TryGetProperty("generalType", out JsonElement types) ? types : default;
        bool matched = allowed.ValueKind == JsonValueKind.Array && allowed.EnumerateArray().Any(item => item.GetInt32() == type);
        if (!matched)
            throw new GameplayException("该阵位不接受此类型的武将。");
        foreach (KeyValuePair<int, int> pair in state.Battle)
        {
            if (pair.Key != pos && pair.Value == generalId)
                throw new GameplayException("该武将已经在其它阵位。");
        }
        state.Battle[pos] = generalId;
        return generalId;
    }

    /// <summary>保存武将技能槽设置，零表示清空该槽。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="key">技能槽序号。</param><param name="value">技能编号。</param>
    public static void SetSkill(RoleInfo role, GameConfig config, int key, int value)
    {
        CountryWarGeneralStateInfo state = Ensure(role, config);
        if (key is < 0 or > 64 || value < 0)
            throw new GameplayException("武将技能槽或技能编号无效。");
        if (value == 0)
            state.Skills.Remove(key);
        else
            state.Skills[key] = value;
    }

    /// <summary>领取武将激活奖励：同一武将只发一次。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="id">武将编号。</param>
    public static void ClaimActivate(RoleInfo role, GameConfig config, int id)
    {
        CountryWarGeneralStateInfo state = Ensure(role, config);
        if (!state.Generals.TryGetValue(id, out CountryWarGeneralInfo? info))
            throw new GameplayException("尚未拥有该武将。");
        if (info.IsGet)
            throw new GameplayException("该武将的激活奖励已经领取。");
        JsonElement row = GeneralRow(config, state.Plan, id);
        if (row.TryGetProperty("activeRewards", out JsonElement rewards) && rewards.ValueKind == JsonValueKind.Array &&
            rewards.GetArrayLength() > 0)
            RewardHelper.Apply(role, config, RewardHelper.Read(rewards), countryWarSeason: role.Game.CountryWar.Season);
        info.IsGet = true;
    }

    /// <summary>按上阵武将的星级与等级属性计算总战力，继承率取阵位inheritRate。</summary>
    /// <param name="role">权威角色或候选。</param><param name="config">固定配置。</param>
    /// <returns>非负总战力。</returns>
    public static long TotalPower(RoleInfo role, GameConfig config)
    {
        CountryWarGeneralStateInfo state = Ensure(role, config);
        long total = 0;
        foreach (KeyValuePair<int, int> pair in state.Battle)
        {
            if (!state.Generals.TryGetValue(pair.Value, out CountryWarGeneralInfo? info))
                continue;
            int rate = Int(PosRow(config, state.Plan, pair.Key), "inheritRate");
            if (rate <= 0) rate = 10000;
            total += PowerOf(StarRow(config, state.Plan, info.Id, info.Star), rate);
            total += PowerOf(LevelRow(config, state.Plan, info.Id, info.Level), rate);
        }
        return Math.Max(0, total);
    }

    /// <summary>战令「战将等级累计N级」：按 param 的 generalType 汇总已拥有武将等级。</summary>
    /// <param name="role">权威角色或候选。</param><param name="config">固定配置。</param>
    /// <param name="generalTypes">任务 param 列出的武将类型；空表示全部。</param>
    /// <returns>等级合计。</returns>
    public static int TotalLevel(RoleInfo role, GameConfig config, IReadOnlyCollection<int> generalTypes)
        => TotalByGeneralType(role, config, generalTypes, info => info.Level);

    /// <summary>战令「战将星级累计N星」：按 param 的 generalType 汇总已拥有武将星级。</summary>
    /// <param name="role">权威角色或候选。</param><param name="config">固定配置。</param>
    /// <param name="generalTypes">任务 param 列出的武将类型；空表示全部。</param>
    /// <returns>星级合计。</returns>
    public static int TotalStar(RoleInfo role, GameConfig config, IReadOnlyCollection<int> generalTypes)
        => TotalByGeneralType(role, config, generalTypes, info => info.Star);

    /// <summary>按武将配置的 generalType 过滤后累加单个维度，配置缺行时跳过而不整体失败。</summary>
    /// <param name="role">权威角色或候选。</param><param name="config">固定配置。</param>
    /// <param name="generalTypes">武将类型集合。</param><param name="pick">取等级或星级。</param>
    /// <returns>累加结果。</returns>
    private static int TotalByGeneralType(RoleInfo role, GameConfig config,
        IReadOnlyCollection<int> generalTypes, Func<CountryWarGeneralInfo, int> pick)
    {
        CountryWarGeneralStateInfo state = Ensure(role, config);
        int sum = 0;
        foreach (CountryWarGeneralInfo info in state.Generals.Values)
        {
            int generalType;
            try
            {
                generalType = Int(GeneralRow(config, state.Plan, info.Id), "generalType");
            }
            catch (GameplayException)
            {
                continue;
            }
            if (generalTypes.Count > 0 && !generalTypes.Contains(generalType))
                continue;
            sum += Math.Max(0, pick(info));
        }
        return sum;
    }

    /// <summary>单个配置行按继承率折算战力，只计客户端认可的攻魔道属性。</summary>
    /// <param name="row">星级或等级配置行。</param><param name="rate">万分比继承率。</param>
    /// <returns>该行折算后的战力。</returns>
    private static long PowerOf(JsonElement row, int rate)
    {
        if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("attrs", out JsonElement attrs) ||
            attrs.ValueKind != JsonValueKind.Array)
            return 0;
        long sum = 0;
        foreach (JsonElement attr in attrs.EnumerateArray())
        {
            if (!PowerAttrTypes.Contains(Int(attr, "type")))
                continue;
            sum += (long)Math.Floor(attr.GetProperty("value").GetInt64() * (double)rate / 10000);
        }
        return sum;
    }

    /// <summary>归还材料，配置缺项时不制造负库存。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param><param name="costs">原始消耗数组。</param>
    private static void Refund(RoleInfo role, GameConfig config, JsonElement costs)
    {
        if (costs.ValueKind != JsonValueKind.Array || costs.GetArrayLength() == 0)
            return;
        try
        {
            RewardHelper.Apply(role, config, RewardHelper.Read(costs), countryWarSeason: role.Game.CountryWar.Season);
        }
        catch (GameplayException)
        {
            // 背包已满等情况下不阻断重置，材料按已发放部分计。
        }
    }

    /// <summary>读取指定星级的配置行。</summary>
    private static JsonElement StarRow(GameConfig config, int plan, int id, int star)
    {
        JsonElement plans = config.Table("CountryWarGeneralStarConfig");
        if (!plans.TryGetProperty(plan.ToString(CultureInfo.InvariantCulture), out JsonElement generals) ||
            !generals.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out JsonElement stars) ||
            !stars.TryGetProperty(star.ToString(CultureInfo.InvariantCulture), out JsonElement row))
            throw new GameplayException("该武将星级已达上限。");
        return row;
    }

    /// <summary>读取指定等级的配置行。</summary>
    private static JsonElement LevelRow(GameConfig config, int plan, int id, int level)
    {
        JsonElement plans = config.Table("CountryWarGeneralLevelConfig");
        if (!plans.TryGetProperty(plan.ToString(CultureInfo.InvariantCulture), out JsonElement generals) ||
            !generals.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out JsonElement levels) ||
            !levels.TryGetProperty(level.ToString(CultureInfo.InvariantCulture), out JsonElement row))
            throw new GameplayException("该武将等级已达上限。");
        return row;
    }

    /// <summary>读取阵位配置行。</summary>
    private static JsonElement PosRow(GameConfig config, int plan, int pos)
    {
        JsonElement plans = config.Table("CountryWarGeneralPosConfig");
        if (!plans.TryGetProperty(plan.ToString(CultureInfo.InvariantCulture), out JsonElement positions) ||
            !positions.TryGetProperty(pos.ToString(CultureInfo.InvariantCulture), out JsonElement row))
            throw new GameplayException("该武将阵位不存在。");
        return row;
    }

    /// <summary>安全读取成本数组；配置里 cost 既可能写成数组也可能写成单个对象，这里统一成数组。</summary>
    private static JsonElement Costs(JsonElement row, string name)
    {
        if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty(name, out JsonElement value)) return default;
        if (value.ValueKind == JsonValueKind.Array) return value;
        if (value.ValueKind != JsonValueKind.Object) return default;
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartArray();
            value.WriteTo(writer);
            writer.WriteEndArray();
        }
        return JsonDocument.Parse(buffer.ToArray()).RootElement.Clone();
    }

    /// <summary>
    /// 按客户端costType取成本：客户端 KingdomWarStarUpPanel 里 1 表示 costs（碎片/魂石）、
    /// 2 表示 costs2（武将整卡本体），其余值按 costs 处理。缺项时回退另一列，避免误判为“已达上限”。
    /// </summary>
    /// <param name="row">星级配置行。</param><param name="costType">客户端成本类型，1碎片、2本体。</param>
    /// <returns>可用的成本数组，两者都缺时为Undefined。</returns>
    private static JsonElement PickCosts(JsonElement row, int costType)
    {
        JsonElement primary = Costs(row, costType == 2 ? "costs2" : "costs");
        if (primary.ValueKind == JsonValueKind.Array && primary.GetArrayLength() > 0)
            return primary;
        return Costs(row, costType == 2 ? "costs" : "costs2");
    }

    /// <summary>
    /// 判断本次请求是否只是客户端“激活”界面发出的：0 星行材料付得起、而下一星材料付不起时成立。
    /// 客户端在升星界面会先本地校验材料，付不起根本不会发请求，因此这条判据不会吞掉真实升星。
    /// </summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="plan">剧本号。</param><param name="id">武将编号。</param><param name="costType">客户端成本类型。</param>
    /// <returns>应按激活回执处理时为真。</returns>
    private static bool ActivationOnly(RoleInfo role, GameConfig config, int plan, int id, int costType)
    {
        JsonElement zero;
        try { zero = PickCosts(StarRow(config, plan, id, 0), costType); }
        catch (GameplayException) { return false; }
        if (!CanPay(role, config, zero)) return false;
        JsonElement next;
        try { next = PickCosts(StarRow(config, plan, id, 1), costType); }
        catch (GameplayException) { return true; }
        return !CanPay(role, config, next);
    }

    /// <summary>按配置成本逐项核对是否付得起，口径与RewardHelper.Consume一致。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="costs">已统一成数组的成本。</param><returns>全部成本都够时为真。</returns>
    private static bool CanPay(RoleInfo role, GameConfig config, JsonElement costs)
    {
        if (costs.ValueKind != JsonValueKind.Array || costs.GetArrayLength() == 0) return false;
        foreach (JsonElement item in costs.EnumerateArray())
        {
            int type = Int(item, "type");
            int itemId = Int(item, "id");
            long count = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("count", out JsonElement value) &&
                value.ValueKind == JsonValueKind.Number ? value.GetInt64() : 0;
            if (count <= 0) return false;
            if (type == 1)
            {
                long have = role.Game.Items
                    .Where(own => own.EquipSlot < 0 && own.BagType is 1 or 2 or 8 or 19 && own.ItemId == itemId)
                    .Sum(own => (long)own.Count);
                if (have < count) return false;
            }
            else if (type == 0 && itemId != 0)
            {
                if (RewardHelper.Available(role, config, itemId) < count) return false;
            }
            else return false;
        }
        return true;
    }

    /// <summary>读取整数属性，缺失时为零。</summary>
    private static int Int(JsonElement row, string name) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 0;
}
