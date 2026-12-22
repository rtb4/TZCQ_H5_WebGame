using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>固定客户端全部已接通合成族的材料、概率、保底及投入执行器，只变更候选角色。</summary>
internal static class CompoundHelper
{
    /// <summary>固定配置中已实现操作业务的全部合成族；旧108觉醒仍由18大陆主线专用入口执行。</summary>
    /// <remarks>54与104的firstTab同为"天道祖师"：54是八件祖师装备升阶，104是饰品自选、
    /// 剑甲自选和天道随机。只放行54会让104族在界面上可点却被Recipe以未开放拒绝。</remarks>
    internal static readonly int[] Types =
    [
        5, 6, 8, 19, 22, 30, 31, 32, 34, 35, 36, 37, 38, 39, 40, 41, 43, 44, 45, 47,
        33, 48, 49, 50, 54, 55, 56, 57, 58, 61, 68, 70, 71, 73, 76, 78, 79, 80, 81, 82,
        // 104天道祖师、106生肖觉醒(觉醒石/化神丹)均为ComposeConfig已有族。
        // 53「生肖化神」的thirdTab是[血脉]子鼠~亥猪·4阶，87「化神觉醒」是[化神]·5阶；
        // 这两族才是生肖刻印面板里点击“血脉觉醒/化神觉醒”时真正提交的comType，
        // 只放行106会在觉醒那一步继续被Recipe拒绝并提示“该合成配方尚未开放”。
        53, 87, 83, 84, 85, 86, 88, 90, 102, 103, 104, 106, 109, 110, 113,
        // 75「紫阳真人·稀有道具」：等级丹(283017×3+九霄雷髓×200)换35000级等级丹、
        // 以及50/100级提升卡配元宝两条。配方是标准costItem+currency+giveItem形状，
        // 之前整族不在白名单，点合成必被 Recipe 拒绝并提示“该合成配方尚未开放”。
        75,
        // 94~101「帝器炼制」（ComposeTab 21 / DiqiCompoundPanel）：八族分别对应八把帝器，
        // 配方形状是 帝器碎片3100031×N + 元宝 → 对应阶帝器，标准 costItem/giveItem。
        // 之前整族不在白名单，点「炼制」只会被 Recipe 拒绝并提示“该合成配方尚未开放”。
        94, 95, 96, 97, 98, 99, 100, 101,
        // 59「无相仙翁·麻痹兑换」：secTab 赤火仙玉/仙玉/邪灵结晶/修罗麻痹，
        // 其中 59/4/1 = 1阶麻痹戒指蛋材206001×20 + 仙玉300014×5000 → 1阶修罗麻痹戒指1111111，
        // 是凑第二枚1阶戒指（修罗麻痹升2阶的底座）的唯一兑换口。
        // 整族不在白名单时点「合成」必被 Recipe 拒绝，界面叠出“该合成配方尚未开放”。
        59,
        // 112「修罗麻痹·麻痹合成」：面板「升阶」提交的就是 112/1/N（身上那件 + 背包1阶 + 鎏金仙玉50），
        // 50 阶配方齐全、ComposeConfig[112] 无 sysId。整族缺白名单时点升阶只会叠出
        // “该合成配方尚未开放”，与材料不足的提示混在一起，看起来像配方没配。
        112,
        // 3「斗战圣魂·突破」（YuanShenExchangeBigPanel，右侧页签「圣魂」）：
        // 3/1/1..80 共80档，形状 = 上一阶圣魂2080(00+N)+齐天斗战本源208000×N → 下一阶，
        // 全部 isWear=1、limitMerge=1，配额外再收仙玉300013。整族缺白名单时点「突破」
        // 只会被 Recipe 拒绝并提示“该合成配方尚未开放”，与截图“材料够但点不动”一致。
        3
    ];

    /// <summary>配置漏写isWear、但确认应当直接吃身上同部位装备的合成族。</summary>
    /// <remarks>22哪吒魔装：首档 A→S 六条漏写 isWear，S→SS 起配置本身就有，属于漏配而非设计。</remarks>
    private static readonly HashSet<int> WornUpgradeTypes = [22];

    /// <summary>提交后应返回的合成结果及是否替换身上装备。</summary>
    /// <param name="Worn">至少一次将已穿戴主实例直接升级。</param>
    /// <param name="SuccessCount">本次实际成功次数。</param>
    internal sealed record MergeResult(bool Worn, int SuccessCount);

    /// <summary>读取准确三层合成记录，拒绝把同族其他玩法一并开放。</summary>
    /// <param name="config">固定客户端配置。</param><param name="type">合成族。</param>
    /// <param name="tab">二级页。</param><param name="index">配方序号。</param>
    /// <returns>已经确认属于本批范围的完整配方。</returns>
    public static JsonElement Recipe(GameConfig config, int type, int tab, int index)
    {
        if (!Types.Contains(type) || (type is 34 or 109 or 110) && tab != 1 ||
            !AllowedRecipe(type, tab, index) ||
            !config.Table("ItemComposeCostConfig").TryGetProperty(Key(type), out JsonElement tabs) ||
            !tabs.TryGetProperty(Key(tab), out JsonElement recipes) ||
            !recipes.TryGetProperty(Key(index), out JsonElement recipe))
            throw new GameplayException("该合成配方尚未开放。");
        return recipe;
    }

    /// <summary>按已接通范围精确放行配方；48族（宝物合成）整页放行。</summary>
    /// <param name="type">合成族。</param><param name="tab">页。</param><param name="index">配方序号。</param>
    /// <returns>该配方已接通时为真。</returns>
    private static bool AllowedRecipe(int type, int tab, int index) => type switch
    {
        // 48是「宝物合成」：tab1专属宝物(点石成金/开山斧/城主玉玺)、tab3时装外观(九五至尊、
        // [时装]暗月魔君等)、tab9荣誉冠名卡、tab10宝箱(封神圣装宝箱8档、兵器宝箱、宝石随机箱、
        // 传说魔盒、火神/雷神/风神饰品宝箱)、tab11特殊道具(癞子戏法、出战位拓展卡、大型阴阳灵匣)。
        // 之前只放行 48/1/1 与整页tab3，其余页签整块不进 3/26 下发，客户端就显示“配方未开放”，
        // 连兵器宝箱(48/10/9，20个100013换100010)都点不动。
        // 放行后仍逐条走 RequireRecipe：day(开服/个人天数)门槛、showLevel、openCond、limitMerge 照旧拦截。
        _ => true
    };

    /// <summary>列出支持族可查询的全部配方，48仅包含共享一次的九五至尊两条途径。</summary>
    /// <param name="config">固定配置。</param><param name="type">合成族。</param>
    /// <returns>按页和序号排序的配方。</returns>
    public static JsonElement[] Recipes(GameConfig config, int type)
    {
        if (!Types.Contains(type))
            throw new GameplayException("该合成系统尚未开放。");
        return QueryRecipes(config, type)
            .Where(recipe => AllowedRecipe(type, Number(recipe, "tab"), Number(recipe, "index")) &&
                             Referenced(config, recipe))
            .ToArray();
    }

    /// <summary>配方引用的物品编号若落在「配置缺项」名单里，该配方一律视为未开放。</summary>
    /// <remarks>官方 `gameConfig/ItemConfig.json`(1447) 本身就有 843 个被合成表引用的编号没有物品行
    /// （4113xx~4117xx 相生法器、805xxx、39xxxx 等后续版本内容），官方靠配方 `day=999` 把它们锁死。
    /// 本服 `OpenAllSystems=1` 会跳过 `day` 判定，这些配方就会露出来；而服务端真要建物品时
    /// `BagHelper.ItemConfig` 会抛“物品配置不存在”，玩家看到的就是“点合成必失败”。
    /// 名单由 `tables/ItemMissingConfig.json` 提供（生成脚本 z877.js），只包含**官方表里也不存在**的编号，
    /// 因此本服自己的表即便少行也不会误杀（例如 780xxx/690xxx 在官方有行，仍照常开放）。
    /// 处理方式与官方 `day=999` 锁死的效果一致：面板不出现、合成被拒，不新增任何产出。
    /// 只校验 type=1（物品）行，货币类（如 33 灵符）不在物品表内，不能误杀。</remarks>
    /// <param name="config">固定配置。</param><param name="recipe">固定配方。</param>
    /// <returns>材料与产出都不是配置缺项时返回true。</returns>
    private static bool Referenced(GameConfig config, JsonElement recipe)
    {
        if (recipe.TryGetProperty("giveItem", out JsonElement give) && Missing(config, give))
            return false;
        if (recipe.TryGetProperty("costItem", out JsonElement costs) && costs.ValueKind == JsonValueKind.Array)
            foreach (JsonElement cost in costs.EnumerateArray())
                if (Missing(config, cost))
                    return false;
        return true;
    }

    /// <summary>单条资源行是否命中配置缺项；非 type=1 行不做物品校验。</summary>
    /// <param name="config">固定配置。</param><param name="row">含 id/type 的资源节点。</param>
    /// <returns>命中缺项时返回true。</returns>
    private static bool Missing(GameConfig config, JsonElement row) =>
        row.ValueKind == JsonValueKind.Object &&
        row.TryGetProperty("id", out JsonElement id) &&
        (!row.TryGetProperty("type", out JsonElement kind) || kind.GetInt32() == 1) &&
        config.IsMissingItem(id.GetInt32());

    /// <summary>枚举固定配置中合法合成族的只读状态目录，登录后台查询不受主动合成白名单限制。</summary>
    /// <param name="config">固定客户端配置。</param><param name="type">请求查询的合成族。</param>
    /// <returns>按页和序号排序的真实配方；本方法不赋予合成或投入资格。</returns>
    public static JsonElement[] QueryRecipes(GameConfig config, int type)
    {
        // 查询目录与主动支付分开；不存在的族仍拒绝，不能对任意编号伪造空成功响应。
        if (type <= 0 || !config.Table("ItemComposeCostConfig").TryGetProperty(Key(type), out JsonElement tabs))
            throw new GameplayException("该合成族不存在。");
        return tabs.EnumerateObject()
            .OrderBy(page => int.Parse(page.Name, CultureInfo.InvariantCulture))
            .SelectMany(page => page.Value.EnumerateObject()
                .OrderBy(pair => int.Parse(pair.Name, CultureInfo.InvariantCulture)).Select(pair => pair.Value)).ToArray();
    }

    /// <summary>从固定产出或配置明确的随机权重选择一次产物，不从展示顺序猜测保底。</summary>
    /// <param name="recipe">固定ItemComposeCostConfig记录。</param>
    /// <returns>本次唯一的资源奖励。</returns>
    private static RewardInfo SelectReward(JsonElement recipe)
    {
        if (recipe.TryGetProperty("giveItem", out JsonElement fixedReward))
            return ReadResource(fixedReward);
        JsonElement[] candidates = recipe.GetProperty("randomShow").EnumerateArray().ToArray();
        if (candidates.Length == 0)
            throw new InvalidDataException("随机合成缺少合法产物。");
        // 原表明确5/95时严格采用；所有候选都未声明权重才采用已批准的本地等权规则。
        bool explicitWeights = candidates.Any(row => row.TryGetProperty("weight", out _));
        long total = candidates.Sum(row => explicitWeights ? Number(row, "weight") : 1L);
        if (total <= 0 || candidates.Any(row => explicitWeights && Number(row, "weight") < 0))
            throw new InvalidDataException("随机合成产物权重无效。");
        long roll = Random.Shared.NextInt64(total);
        foreach (JsonElement candidate in candidates)
        {
            roll -= explicitWeights ? Number(candidate, "weight") : 1;
            if (roll < 0)
                return ReadResource(candidate);
        }
        throw new InvalidDataException("随机合成权重未覆盖抽取结果。");
    }

    /// <summary>核对原生材料选择并生成唯一成本，type88平面costItem2镜像不再次扣除。</summary>
    /// <param name="recipe">完整固定配方。</param><param name="currencyType">客户端费用方案1或2。</param>
    /// <param name="selections">原生一基槽位与候选索引；不接受客户端自行指定成本。</param>
    /// <returns>每次合成的准确材料和货币。</returns>
    private static List<RewardInfo> Costs(JsonElement recipe, int currencyType,
        IReadOnlyDictionary<int, int> selections)
    {
        List<RewardInfo> costs = recipe.TryGetProperty("costItem", out JsonElement items)
            ? RewardHelper.Read(items).ToList() : [];
        bool mirrored = false;
        // 49族仙环进阶把灵符/元宝两种费用写在costItem2末段(type=0行)，配置没有currency/currency2。
        // 旧逻辑把每行都当必付，既双扣两种货币，又在方案2抛“该配方没有此种费用方案”。
        bool currencyFromRows = false;
        if (recipe.TryGetProperty("costItem2", out JsonElement secondary))
        {
            JsonElement[] rows = secondary.EnumerateArray().ToArray();
            mirrored = Number(recipe, "comType") == 88 &&
                rows.All(row => row.ValueKind == JsonValueKind.Object) &&
                costs.SequenceEqual(RewardHelper.Read(secondary));
            // 94~101「帝器炼制」的 costItem2 与49族同形：若干材料替代槽 + 末行整行 type=0 的货币行，
            // 且都没有 currency/currency2 字段。只按 comType==49 识别货币行，会把末行元宝当成
            // 第三个材料槽，随后因缺 currency2 抛“该配方没有此种费用方案”，炼制永远点不动。
            // 因此改为按结构判定：无 currency/currency2 且 costItem2 存在整行 type=0 的行。
            int[] currencyRows = !recipe.TryGetProperty("currency", out _) && !recipe.TryGetProperty("currency2", out _)
                ? Enumerable.Range(0, rows.Length).Where(index =>
                    rows[index].ValueKind == JsonValueKind.Array && rows[index].GetArrayLength() > 0 &&
                    rows[index].EnumerateArray().All(row => row.ValueKind == JsonValueKind.Object &&
                        row.TryGetProperty("type", out JsonElement rowType) &&
                        rowType.ValueKind == JsonValueKind.Number && rowType.GetInt32() == 0)).ToArray()
                : [];
            if (currencyRows.Length > 0)
            {
                currencyFromRows = true;
                // 货币行之前的每个costItem2行仍是一个材料替代槽，按原生slot/index选择。
                for (int slot = 1; slot <= currencyRows[0]; slot++)
                {
                    RewardInfo[] options = RewardHelper.Read(rows[slot - 1]);
                    if (options.Length == 0)
                        throw new InvalidDataException("合成选材槽没有候选材料。");
                    int selected = selections.GetValueOrDefault(slot, options.Length == 1 ? 1 : 0);
                    if (selected < 1 || selected > options.Length ||
                        options.Length == 1 && selections.ContainsKey(slot) && selected != 1)
                        throw new GameplayException("合成材料选项无效。");
                    costs.Add(options[selected - 1]);
                }
                // 两种费用是互斥方案；只有一种货币行时方案1、2都支付该真实成本。
                costs.AddRange(RewardHelper.Read(rows[currencyType == 2 && currencyRows.Length > 1
                    ? currencyRows[1] : currencyRows[0]]));
                if (selections.Keys.Any(slot => slot < 1 || slot > rows.Length))
                    throw new GameplayException("合成材料槽位无效。");
            }
            else if (mirrored)
            {
                if (selections.Any(pair => pair.Key < 1 || pair.Key > rows.Length || pair.Value != 1))
                    throw new GameplayException("合成材料槽位或选项无效。");
            }
            else
            {
                // 固定103族等costItem2每行是一个替代槽；多候选必须使用客户端原生slot/index选择。
                for (int slot = 1; slot <= rows.Length; slot++)
                {
                    RewardInfo[] options = RewardHelper.Read(rows[slot - 1]);
                    if (options.Length == 0)
                        throw new InvalidDataException("合成选材槽没有候选材料。");
                    int selected = selections.GetValueOrDefault(slot, options.Length == 1 ? 1 : 0);
                    if (selected < 1 || selected > options.Length ||
                        options.Length == 1 && selections.ContainsKey(slot) && selected != 1)
                        throw new GameplayException("合成材料选项无效。");
                    costs.Add(options[selected - 1]);
                }
                if (selections.Keys.Any(slot => slot < 1 || slot > rows.Length))
                    throw new GameplayException("合成材料槽位无效。");
            }
        }
        else if (selections.Count != 0)
            throw new GameplayException("该配方没有可选材料。");

        if (currencyFromRows)
            return costs;
        // 费用编号只选择配置中的对应货币，不允许客户端提供资源ID或数量覆盖服务端成本。
        string field = currencyType == 1 ? "currency" : "currency2";
        if (currencyType is not (1 or 2) ||
            currencyType == 2 && !recipe.TryGetProperty(field, out _) && !mirrored)
            throw new GameplayException("该配方没有此种费用方案。");
        // 平面镜像方案没有第二币种时仍支付原货币，不能把选择费用2解释成免除费用1。
        if (currencyType == 2 && mirrored && !recipe.TryGetProperty(field, out _))
            field = "currency";
        if (recipe.TryGetProperty(field, out JsonElement currency))
            costs.Add(ReadResource(currency));
        return costs;
    }

    /// <summary>按ComposeConfig的角色列表和真实等级、开服天数条件核对主角色入口。</summary>
    /// <param name="config">固定配置，提供开服天数。</param>
    /// <param name="role">玩家事实。</param><param name="compose">系统类别配置。</param>
    /// <returns>主角色和已配置开放条件均满足。</returns>
    private static bool ComposeRoleAllowed(GameConfig config, RoleInfo role, JsonElement compose)
    {
        if (!compose.TryGetProperty("role", out JsonElement allowed) ||
            !allowed.EnumerateArray().Any(value => value.GetInt32() == 0))
            return false;
        return !compose.TryGetProperty("unlockCond", out JsonElement conditions) ||
            conditions.EnumerateArray().All(condition => Number(condition, "type") switch
            {
                1 => ExpHelper.DisplayLevel(role) >= Number(condition, "value"),
                // type=2 是“开服第N天”，客户端的入口提示也按区服开服天数显示；
                // 用建角天数会让新角色永远看不到 39 天后的族（黄金圣衣/冥王圣衣就是这种）。
                2 => config.ServerOpenDay >= Number(condition, "value"),
                _ => false
            });
    }

    /// <summary>读取指定装备的本轮失败次数；不与终身合成次数共用。</summary>
    /// <param name="role">角色事实。</param><param name="type">合成族。</param>
    /// <param name="tab">页。</param><param name="index">配方。</param><returns>本轮失败数。</returns>
    public static int FailCount(RoleInfo role, int type, int tab, int index) =>
        role.Game.Counters.GetValueOrDefault(FailKey(type, tab, index));

    /// <summary>计算本次配置基础成功率并应用明确的剑坯或不朽保底。</summary>
    /// <param name="recipe">固定配方。</param><param name="fails">之前连续失败数。</param>
    /// <returns>万分比成功率。</returns>
    private static int EffectiveRate(JsonElement recipe, int fails)
    {
        if (recipe.TryGetProperty("processGroup", out JsonElement groups) && groups.GetArrayLength() > 0)
        {
            int guaranteed = groups[0].GetProperty("times").GetInt32();
            return fails + 1 >= guaranteed ? 10000 : ProcessRate(Number(recipe, "comType"), Number(recipe, "index"));
        }
        if (recipe.TryGetProperty("nTimesAward", out JsonElement award))
            return fails + 1 >= award.GetProperty("n").GetInt32() ? 10000 : 500;
        int baseRate = Number(recipe, "baseRate");
        return baseRate > 0 ? (int)Math.Min(10000, baseRate + (long)Number(recipe, "failRate") * fails) : 10000;
    }

    /// <summary>读取78族固定配置序号对应的已核实剑坯成功率。</summary>
    /// <param name="type">合成族。</param><param name="index">剑坯阶段。</param><returns>万分比。</returns>
    private static int ProcessRate(int type, int index)
    {
        if (type != 78) return 10000;
        return index switch
        {
            1 or 2 => 10000,
            3 or 4 or 5 or 6 => 5000,
            7 or 8 => 3000,
            9 or 10 => 2000,
            11 => 1500,
            _ => 1000
        };
    }

    /// <summary>按原生supplement的完整成本清单验证原材和替代物，一比一抵扣配置成本。</summary>
    /// <param name="role">当前候选角色，用于核对真实缺口。</param><param name="recipe">当前配方。</param>
    /// <param name="requested">客户端supplement字段。</param><param name="costs">本次总成本。</param>
    /// <returns>经服务端映射验证的整套成本，货币不能替代。</returns>
    private static List<RewardInfo> SupplementCosts(RoleInfo role, JsonElement recipe,
        IReadOnlyList<RewardInfo> requested, IReadOnlyList<RewardInfo> costs)
    {
        if (requested.Count == 0) return costs.ToList();
        if (!recipe.TryGetProperty("supplement", out JsonElement mapping))
            throw new GameplayException("该配方不支持替代材料。");
        Dictionary<(int Type, int Id), long> remaining = requested
            .GroupBy(item => (item.Type, item.Id))
            .ToDictionary(group => group.Key, group => checked(group.Sum(item => item.Count)));
        List<RewardInfo> missing = [];
        Dictionary<int, long> originals = [];
        int primary = recipe.TryGetProperty("costItem", out JsonElement source) && source.GetArrayLength() > 0
            ? source[0].GetProperty("id").GetInt32() : 0;
        // 先预留全部原材，再分配替代物；同一ID兼任别项原材时不能被前一缺口贪婪占用。
        foreach (RewardInfo cost in Consolidate(costs))
        {
            var key = (cost.Type, cost.Id);
            long available = cost.Type == 0 ? cost.Count : role.Game.Items.Where(item => item.ItemId == cost.Id &&
                item.EquipSlot < 0 && item.BagType is 1 or 8 or 13 or 14).Sum(item => (long)item.Count);
            if (cost.Type == 1 && cost.Id == primary && Number(recipe, "isWear") == 1 &&
                role.Game.Items.Any(item => item.ItemId == primary && item.EquipSlot >= 0))
                available++;
            long original = Math.Min(cost.Count, available);
            if (remaining.GetValueOrDefault(key) < original)
                throw new GameplayException("合成补材必须先使用实际持有的原材料。");
            remaining[key] = remaining.GetValueOrDefault(key) - original;
            if (cost.Type == 1) originals[cost.Id] = original;
            if (original < cost.Count)
                missing.Add(cost with { Count = cost.Count - original });
        }
        foreach (RewardInfo substitute in remaining.Where(pair => pair.Value > 0)
                     .Select(pair => new RewardInfo(pair.Key.Type, pair.Key.Id, pair.Value)))
        {
            long mainBag = role.Game.Items.Where(item => item.EquipSlot < 0 && item.BagType == 1 &&
                item.ItemId == substitute.Id).Sum(item => (long)item.Count);
            if (substitute.Type != 1 ||
                mainBag - Math.Min(mainBag, originals.GetValueOrDefault(substitute.Id)) < substitute.Count)
                throw new GameplayException("替代材料必须来自主背包实际剩余物品。");
        }
        foreach (RewardInfo cost in missing)
        {
            long needed = cost.Count;
            if (cost.Type != 1 || !mapping.TryGetProperty(Key(cost.Id), out JsonElement alternatives))
                throw new GameplayException("合成补材缺少不可替代的成本。");
            foreach (int alternative in alternatives.EnumerateArray().Select(item => item.GetInt32()))
            {
                var key = (Type: 1, Id: alternative);
                long used = Math.Min(needed, remaining.GetValueOrDefault(key));
                needed -= used;
                remaining[key] = remaining.GetValueOrDefault(key) - used;
            }
            if (needed != 0)
                throw new GameplayException("合成替代材料数量不足。");
        }
        if (remaining.Values.Any(count => count != 0))
            throw new GameplayException("合成补材包含额外资源或无效替代物。");
        return requested.ToList();
    }

    /// <summary>从成本中扣除一项明确保留的主实例。</summary>
    /// <param name="costs">可变成本。</param><param name="type">资源类型。</param>
    /// <param name="id">配置编号。</param><param name="count">保留数量。</param>
    private static void RemoveCost(List<RewardInfo> costs, int type, int id, long count)
    {
        int index = costs.FindIndex(item => item.Type == type && item.Id == id);
        if (index < 0) return;
        RewardInfo item = costs[index];
        if (item.Count <= count) costs.RemoveAt(index);
        else costs[index] = item with { Count = item.Count - count };
    }

    /// <summary>依容器规则扣除成本；102星盘道具按实例从bag18取出，其余沿原通用消费路径。</summary>
    /// <param name="role">事务候选。</param><param name="config">固定配置。</param>
    /// <param name="type">合成族。</param><param name="costs">经服务端构造的资源成本。</param>
    private static void ConsumeCosts(RoleInfo role, GameConfig config, int type, IReadOnlyList<RewardInfo> costs)
    {
        if (type != 102)
        {
            RewardHelper.Consume(role, config, costs);
            return;
        }
        RewardInfo[] astrolabe = Consolidate(costs.Where(item => item.Type == 1 &&
            AstrolabeHelper.IsItem(config, item.Id)).ToArray());
        RewardInfo[] ordinary = costs.Where(item => item.Type != 1 ||
            !AstrolabeHelper.IsItem(config, item.Id)).ToArray();
        // 星纹来自专属容器18，星空宝物和货币沿普通容器消费；两组成本不互相覆盖。
        foreach (RewardInfo cost in astrolabe)
            if (role.Game.Items.Where(item => item.EquipSlot < 0 && item.BagType == 18 &&
                item.ItemId == cost.Id).Sum(item => (long)item.Count) < cost.Count)
                throw new GameplayException("星盘材料数量不足。");
        RewardHelper.Consume(role, config, ordinary);
        foreach (RewardInfo cost in astrolabe)
        {
            long remaining = cost.Count;
            foreach (ItemInfo item in role.Game.Items.Where(item => item.EquipSlot < 0 &&
                         item.BagType == 18 && item.ItemId == cost.Id)
                     .OrderBy(item => item.Index).ToArray())
            {
                int amount = (int)Math.Min(remaining, item.Count);
                BagHelper.Remove(role, item.Uid, amount);
                remaining -= amount;
                if (remaining == 0) break;
            }
        }
    }

    /// <summary>概率失败按配置付费；78/79保留主实例，22失败可消费实际穿戴主材料。</summary>
    /// <param name="role">事务候选。</param><param name="config">固定配置。</param>
    /// <param name="recipe">准确配方。</param><param name="costs">已验证成本。</param>
    /// <param name="keepMain">明确本地规则要求保留主装备。</param>
    private static void PayFailure(RoleInfo role, GameConfig config, JsonElement recipe,
        IReadOnlyList<RewardInfo> costs, bool keepMain)
    {
        List<RewardInfo> remaining = costs.ToList();
        RewardInfo? main = recipe.TryGetProperty("costItem", out JsonElement items)
            ? RewardHelper.Read(items).FirstOrDefault(item => item.Type == 1)
            : null;
        // 失败成本里的主材料同样可能是身上那件：显式isWear或“同部位装备升级”都必须扣到实例上，
        // 否则会退回背包扣材并抛材料不足，成功率低的档位反而比成功路径更早失败。
        int failureOutput = recipe.TryGetProperty("giveItem", out JsonElement given)
            ? given.GetProperty("id").GetInt32() : 0;
        bool wornMain = Number(recipe, "isWear") == 1 || SameSlotUpgrade(config, recipe, failureOutput);
        ItemInfo? instance = main is null ? null : role.Game.Items.Where(item => item.ItemId == main.Id &&
                item.Count == 1 && (item.EquipSlot >= 0 && wornMain ||
                    keepMain && item.EquipSlot < 0 && item.BagType is 1 or 8))
            .OrderBy(item => item.EquipSlot < 0 ? 1 : 0).ThenBy(item => item.BagType)
            .ThenBy(item => item.Index).ThenBy(item => item.Uid).FirstOrDefault();
        if (keepMain && instance is null)
            throw new GameplayException("主装备不存在。");
        if (instance is null)
            ConsumeCosts(role, config, Number(recipe, "comType"), remaining);
        else
        {
            RemoveCost(remaining, 1, instance.ItemId, 1);
            ConsumeExcluding(role, config, Number(recipe, "comType"), remaining, instance);
            if (!keepMain)
                role.Game.Items.Remove(instance);
        }
    }

    /// <summary>消费辅材时临时排除主实例，防止同ID多件配方优先扣掉需要继承或保留的那件。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="type">合成族。</param><param name="costs">已经扣除一件主实例的成本。</param>
    /// <param name="reserved">本次必须保留的准确实例。</param>
    private static void ConsumeExcluding(RoleInfo role, GameConfig config, int type,
        IReadOnlyList<RewardInfo> costs, ItemInfo reserved)
    {
        int position = role.Game.Items.IndexOf(reserved);
        role.Game.Items.RemoveAt(position);
        try { ConsumeCosts(role, config, type, costs); }
        finally { role.Game.Items.Insert(Math.Min(position, role.Game.Items.Count), reserved); }
    }

    /// <summary>读取固定配置的产物绑定选项；未配置时沿普通合成绑定规则。</summary>
    /// <param name="recipe">配方。</param><returns>应绑定产物。</returns>
    private static bool RewardBound(JsonElement recipe)
    {
        if (recipe.TryGetProperty("giveItem", out JsonElement reward) &&
            reward.TryGetProperty("bindType", out JsonElement binding) && binding.GetInt32() != 1)
            throw new InvalidDataException("合成产物绑定类型没有对应规则。");
        return true;
    }

    /// <summary>生成配方当前连续失败次数键，78/79成功后清零，与终身成功限次分离。</summary>
    /// <param name="type">合成族。</param><param name="tab">页。</param>
    /// <param name="index">配方序号。</param><returns>JSON计数器键。</returns>
    private static string FailKey(int type, int tab, int index) => $"compound:{type}:{tab}:{index}:fail";

    /// <summary>读取标准配置成本总量，重复资源行合并后供容器级完整性检查。</summary>
    /// <param name="costs">资源清单。</param><returns>按类型及编号合并的成本。</returns>
    private static RewardInfo[] Consolidate(IReadOnlyList<RewardInfo> costs) => costs
        .GroupBy(item => (item.Type, item.Id))
        .Select(group => new RewardInfo(group.Key.Type, group.Key.Id, group.Sum(item => item.Count))).ToArray();

    /// <summary>读取原生用于显示保底次数的进度，普通族仍使用成功次数。</summary>    /// <param name="role">角色事实。</param><param name="type">合成族。</param>
    /// <param name="tab">页。</param><param name="index">配方。</param><returns>客户端进度值。</returns>
    public static int ProgressCount(RoleInfo role, int type, int tab, int index) =>
        type == 78 && tab >= 3 ? FailCount(role, type, tab, index) : Count(role, type, tab, index);

    /// <summary>核对个人日、实际属性、替代条件和配方使用限制，失败不消费材料。</summary>
    /// <param name="role">当前候选角色。</param><param name="config">固定配置。</param>
    /// <param name="recipe">本批配方。</param>
    private static void RequireRecipe(RoleInfo role, GameConfig config, JsonElement recipe)
    {
        int type = Number(recipe, "comType"), tab = Number(recipe, "tab"), index = Number(recipe, "index");
        // 配方 day 与类别 unlockCond.type=2 都是“开服第几天”，不是“建角第几天”。
        // 之前按 PersonalOpenDay 判定，新建角色永远是第1~3天，黄金圣衣(71)/冥王圣衣(103)
        // 全部 108/113 条配方 day=39 永远不通过，客户端就表现为“圣衣活动没开启”。
        // OpenAllSystems=1 时 OpenSystemConfig 的全部系统（含 1029「星空古路」、openday 75）
        // 都已写进 OpenSystems，地图、面板、材料来源全部可用，只剩配方 day 还卡开服天数：
        // 48/3/11「[光环]周天星环」= 光环碎片 450112×10 → 周天星环 382245（day=75），
        // 本服开服约 57 天，材料齐了点合成仍抛“尚未达到该合成的开放条件”。
        // 因此放开全部系统时不再按开服天数卡配方 day；等级、转生、系统号、openCond 等条件照旧。
        if ((!config.OpenAllSystems && config.ServerOpenDay < Math.Max(1, Number(recipe, "day"))) ||
            ExpHelper.DisplayLevel(role) < Math.Max(1, Number(recipe, "showLevel")) ||
            role.Game.RebirthLevel + (long)role.Game.ExtraRebirthLevel < Number(recipe, "showZs"))
            throw new GameplayException("尚未达到该合成的开放条件。");
        // 材料或产出引用的物品在本服 ItemConfig 里没有行（官方整段缺表的老配方），
        // 点了也建不出物品，直接按“未开放”拦掉，避免面板上出现点了必失败的合成项。
        if (!Referenced(config, recipe))
            throw new GameplayException("该合成配方引用的物品在本服不存在，暂未开放。");
        // 76族没有ComposeConfig类别记录，仍执行配方自己的开放条件；其他族核对其真实UI入口。
        if (config.Table("ComposeConfig").TryGetProperty(Key(type), out JsonElement compose))
        {
            int systemId = Number(compose, "sysId");
            if (!ComposeRoleAllowed(config, role, compose) || systemId > 0 && !role.Game.OpenSystems.Contains(systemId))
                throw new GameplayException("该合成系统尚未开放。");
        }
        int job = Number(recipe, "isJob");
        if (job != 0 && job != role.Job && job != role.Job * 100 + role.Game.SubJob)
            throw new GameplayException("该合成配方不属于当前职业。");
        BagHelper.CheckPropertyLimits(role, recipe, config);
        if (recipe.TryGetProperty("openCond", out JsonElement conditions))
            GameplayConditionHelper.Require(role, config, conditions);
        if (recipe.TryGetProperty("hideCond", out JsonElement hidden) &&
            GameplayConditionHelper.Satisfied(role, config, hidden))
            throw new GameplayException("该合成选项已经失效。");
        int limit = Number(recipe, "limitMerge");
        if (limit > 0 && Count(role, type, tab, index) >= limit)
            throw new GameplayException("该配方合成次数已达上限。");
        if (recipe.TryGetProperty("limitMergeGroup", out JsonElement group) &&
            role.Game.Counters.GetValueOrDefault(GroupKey(group[0].GetInt32())) >= group[1].GetInt32())
            throw new GameplayException("该组共享合成次数已达上限。");
    }

    /// <summary>执行同一配方的完整批次；任一子次失败由外层事务丢弃候选，不部分扣材。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="type">合成族。</param><param name="tab">页。</param><param name="index">配方序号。</param>
    /// <param name="count">本次批量次数，受客户端composeLimit限制。</param>
    /// <param name="currencyType">准确费用方案。</param><param name="selections">已验证形状的原生选材。</param>
    /// <param name="supplements">经过字段校验的客户端完整补材清单；仍需核对配置映射。</param>
    /// <returns>实际成功明细及装备替换结果。</returns>
    public static MergeResult Merge(RoleInfo role, GameConfig config, int type, int tab, int index, int count,
        int currencyType, IReadOnlyDictionary<int, int> selections,
        IReadOnlyList<RewardInfo> supplements)
    {
        JsonElement recipe = Recipe(config, type, tab, index);
        List<RewardInfo> rawCosts = Costs(recipe, currencyType, selections);
        List<RewardInfo> costs = SupplementCosts(role, recipe, supplements, rawCosts);
        int maximum = config.Table("ComposeBaseConfig").GetProperty("composeLimit").GetInt32();
        int recipeMaximum = Number(recipe, "maxCompoundNum");
        if (count < 1 || count > maximum || recipeMaximum > 0 && count > recipeMaximum ||
            supplements.Count != 0 && count != 1 ||
            recipe.TryGetProperty("investment", out _) && (count != 1 || supplements.Count != 0))
            throw new GameplayException("合成次数无效。");
        bool worn = false;
        int successes = 0;
        for (int attempt = 0; attempt < count; attempt++)
        {
            int previousSuccesses = successes;
            // 每次重新验证共享限制，批量请求不能绕过一次性途径。
            RequireRecipe(role, config, recipe);
            if (recipe.TryGetProperty("investment", out JsonElement investments))
            {
                RewardInfo reward = SelectReward(recipe);
                if (reward.Type != 1 || reward.Count != 1)
                    throw new InvalidDataException("本批装备合成产出必须是单件道具。");
                if (Merged(role, type, tab, index))
                    throw new GameplayException("该投入配方已完成，请先重置投入面板。");
                for (int position = 1; position <= investments.GetArrayLength(); position++)
                    if (Invested(role, type, tab, index, position) !=
                        investments[position - 1].GetProperty("count").GetInt32())
                        throw new GameplayException("全部投入后才可合成。");
                RewardHelper.Apply(role, config, [reward]);
                role.Game.Counters[MergedKey(type, tab, index)] = 1;
                successes++;
            }
            else
            {
                bool processGroup = recipe.TryGetProperty("processGroup", out JsonElement groups) &&
                    groups.GetArrayLength() > 0;
                int failed = FailCount(role, type, tab, index);
                int rate = EffectiveRate(recipe, failed);
                bool succeeded = Random.Shared.Next(10000) < rate;
                // 79先判定是否进阶，再直接读取高阶产物；不能在5%成功后再次抽randomShow。
                RewardInfo reward = recipe.TryGetProperty("nTimesAward", out JsonElement guaranteed)
                    ? ReadResource(guaranteed.GetProperty("award")) : SelectReward(recipe);
                bool keepMain = type is 78 or 79 &&
                    (processGroup || recipe.TryGetProperty("nTimesAward", out _));
                IReadOnlyList<RewardInfo> paid = costs;
                if (!succeeded && recipe.TryGetProperty("failCost", out JsonElement failCost))
                {
                    // 22族failCost是costItem的完整同值替代；货币仍由原字段独立支付。
                    List<RewardInfo> failure = RewardHelper.Read(failCost).ToList();
                    if (recipe.TryGetProperty("currency", out JsonElement currency))
                        failure.Add(ReadResource(currency));
                    paid = failure.SequenceEqual(rawCosts) ? costs : SupplementCosts(role, recipe, supplements, failure);
                }
                if (succeeded)
                {
                    // 78/79保留主装备实例；失败只扣配置失败成本与补材。
                    if (reward.Type == 1 && reward.Count == 1 && BagHelper.IsEquipment(config, reward.Id))
                        worn |= MergeEquipment(role, config, recipe, reward.Id, paid);
                    else
                    {
                        ConsumeCosts(role, config, type, paid);
                        RewardHelper.Apply(role, config, [reward], bind: RewardBound(recipe));
                    }
                    role.Game.Counters.Remove(FailKey(type, tab, index));
                    successes++;
                }
                else
                {
                    // failCost为一套完整替代成本，不与正常costItem叠加；78/79明确保留主装备。
                    PayFailure(role, config, recipe, paid, keepMain);
                    role.Game.Counters[FailKey(type, tab, index)] = checked(FailCount(role, type, tab, index) + 1);
                }
            }
            if (successes != previousSuccesses)
                role.Game.Counters[CountKey(type, tab, index)] = checked(Count(role, type, tab, index) + 1);
            string attemptsKey = $"compound:{type}:{tab}:{index}:attempts";
            role.Game.Counters[attemptsKey] = checked(role.Game.Counters.GetValueOrDefault(attemptsKey) + 1);
            if (successes != previousSuccesses && recipe.TryGetProperty("limitMergeGroup", out JsonElement group))
            {
                string key = GroupKey(group[0].GetInt32());
                role.Game.Counters[key] = checked(role.Game.Counters.GetValueOrDefault(key) + 1);
            }
        }
        return new MergeResult(worn, successes);
    }

    /// <summary>消费背包材料或同部位身上材料；身上升级保留UID和实例养成，不临时制造额外背包格。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="recipe">不含investment的配方。</param><param name="outputId">本次确定的产出道具。</param>
    /// <param name="recipeCosts">已验证的单次准确成本；内部复制后才能移除替换装备。</param>
    /// <returns>产出直接替换已穿戴材料时为真。</returns>
    private static bool MergeEquipment(RoleInfo role, GameConfig config, JsonElement recipe, int outputId,
        IReadOnlyList<RewardInfo> recipeCosts)
    {
        List<RewardInfo> costs = recipeCosts.ToList();
        ItemInfo? replacement = null;
        // 龙装（SuperiorEquip）不是独立穿上，而是以 SuperiorEquipId 挂在基础装备上：
        // 客户端 getSupMergeNumByItemId 正是按“身上那件的 superiorEquipId == 材料编号”计 1。
        // 合成预览因此显示 1/1、按钮可点，服务端却只认背包 ItemId，于是读成“本体在身 + 底座 0 件”
        // 并抛“道具数量不足”。这里把身上同号龙装也算成本体，成功后只把 SuperiorEquipId 推到下一阶。
        bool superiorReplace = false;
        // 新族只允许第一种主材料直接继承；旧龙心材料可能不在首项，保留其既有身上升级途径。
        // 哪吒魔装A→S等首档配方在配置里漏写isWear，但产物与主材料同部位，
        // 原服同样允许直接吃掉身上那件，这里按“同部位装备升级”补齐判定。
        if ((Number(recipe, "isWear") == 1 || SameSlotUpgrade(config, recipe, outputId)) &&
            BagHelper.IsEquipment(config, outputId))
        {
            int[] outputPositions = Positions(config, outputId);
            int type = Number(recipe, "comType");
            int primary = recipe.TryGetProperty("costItem", out JsonElement source) &&
                source.GetArrayLength() > 0 ? source[0].GetProperty("id").GetInt32() : 0;
            bool legacy = type is 19 or 34 or 39 or 48 or 56 or 57 or 58 or 85 or 88 or 109 or 110;
            for (int i = 0; i < costs.Count; i++)
            {
                RewardInfo cost = costs[i];
                if (cost.Type != 1 || cost.Count < 1 || !BagHelper.IsEquipment(config, cost.Id) ||
                    !legacy && cost.Id != primary)
                    continue;
                // 身上那件：ItemId 同号（普通装备），或 SuperiorEquipId 同号（龙装挂载）。
                replacement = role.Game.Items.Where(item => item.Count == 1 && item.EquipSlot >= 0 &&
                        (item.ItemId == cost.Id && outputPositions.Contains(item.EquipSlot) ||
                            item.SuperiorEquipId == cost.Id))
                    .OrderBy(item => item.SuperiorEquipId == cost.Id ? 0 : 1)
                    .ThenBy(item => item.Uid).FirstOrDefault();
                if (replacement is not null)
                    superiorReplace = replacement.ItemId != cost.Id &&
                        replacement.SuperiorEquipId == cost.Id;
                // 背包里的一件（新族不限旧族龙心材料的首项约束）。13=龙神容器，
                // 龙神面甲/首饰的本体就摆在那里，漏掉它会让“有道具”的龙神合成报数量不足。
                replacement ??= role.Game.Items.Where(item => item.ItemId == cost.Id &&
                        item.Count == 1 && !legacy && item.EquipSlot < 0 && item.BagType is 1 or 8 or 13)
                    .OrderBy(item => item.BagType).ThenBy(item => item.Index).ThenBy(item => item.Uid)
                    .FirstOrDefault();
                if (replacement is null)
                    continue;
                RemoveCost(costs, 1, cost.Id, 1);
                break;
            }
        }
        if (replacement is null)
            ConsumeCosts(role, config, Number(recipe, "comType"), costs);
        else
            ConsumeExcluding(role, config, Number(recipe, "comType"), costs, replacement);
        if (replacement is null)
            BagHelper.Add(role, config, outputId, 1, bind: RewardBound(recipe));
        else if (superiorReplace)
        {
            // 龙装只换挂载编号，基础装备实例与强化养成原样保留。
            replacement.SuperiorEquipId = outputId;
            GameplayEventHelper.OnEvent(role, config, new GameplayEvent("item-gain", outputId, 1, role.MapId));
            GameplayEventHelper.OnEvent(role, config, new GameplayEvent("equip", outputId, 1, role.MapId));
        }
        else
        {
            // 原实例只换配置，不经过卸装/再穿装，不丢失本次角色快照内的实例属性。
            replacement.ItemId = outputId;
            GameplayEventHelper.OnEvent(role, config, new GameplayEvent("item-gain", outputId, 1, role.MapId));
            if (replacement.EquipSlot >= 0)
                GameplayEventHelper.OnEvent(role, config, new GameplayEvent("equip", outputId, 1, role.MapId));
        }
        return replacement is not null && replacement.EquipSlot >= 0;
    }

    /// <summary>向龙魂投入一个准确序号的部分材料；先投全装备，再投材料，最后投入货币。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="type">必须为110。</param><param name="tab">配方页。</param><param name="index">配方序号。</param>
    /// <param name="position">从1起的investment序号。</param><param name="count">本次实际投入量。</param>
    public static void Invest(RoleInfo role, GameConfig config, int type, int tab, int index,
        int position, int count)
    {
        JsonElement recipe = Recipe(config, type, tab, index);
        RequireRecipe(role, config, recipe);
        if (!recipe.TryGetProperty("investment", out JsonElement investments) ||
            position < 1 || position > investments.GetArrayLength() || count <= 0 ||
            Merged(role, type, tab, index))
            throw new GameplayException("投入参数或配方状态无效。");
        JsonElement row = investments[position - 1];
        int current = Invested(role, type, tab, index, position);
        // 客户端原生按「总需求」发包，不扣已投入量；重复点击或回包延迟时
        // 会再次发超量，导致旧版直接抛出「投入数量超过该项剩余需求」。
        // 这里按剩余需求截断，保证一次投入最多补齐该项，不再误报且不会多扣。
        int remaining = row.GetProperty("count").GetInt32() - current;
        if (remaining <= 0)
            throw new GameplayException("该项已投入完成。");
        count = Math.Min(count, remaining);
        bool equipment = row.GetProperty("type").GetInt32() == 1 &&
            BagHelper.IsEquipment(config, row.GetProperty("id").GetInt32());
        if (!equipment)
        {
            for (int i = 0; i < investments.GetArrayLength(); i++)
            {
                JsonElement prerequisite = investments[i];
                if (prerequisite.GetProperty("type").GetInt32() == 1 &&
                    BagHelper.IsEquipment(config, prerequisite.GetProperty("id").GetInt32()) &&
                    Invested(role, type, tab, index, i + 1) < prerequisite.GetProperty("count").GetInt32())
                    throw new GameplayException("请先投入全部装备材料。");
            }
        }
        if (row.GetProperty("type").GetInt32() == 0)
        {
            // 客户端货币按钮以checkAllIsLastInvest开放，不能越过前面的非装备材料直接付款。
            for (int i = 0; i < investments.GetArrayLength() - 1; i++)
                if (Invested(role, type, tab, index, i + 1) < investments[i].GetProperty("count").GetInt32())
                    throw new GameplayException("请先投入全部前置材料。");
        }
        ConsumeInvestment(role, config, row.GetProperty("type").GetInt32(),
            row.GetProperty("id").GetInt32(), count, equipment);
        role.Game.Counters[InvestKey(type, tab, index, position)] = checked(current + count);
    }

    /// <summary>扣除投入材料；装备类投入项把已穿戴的同编号装备也计入可用量并直接消费。</summary>
    /// <param name="role">独立候选事务。</param><param name="config">固定配置。</param>
    /// <param name="type">投入资源类型。</param><param name="id">投入配置编号。</param>
    /// <param name="count">本次投入量。</param><param name="equipment">该项是否为可穿戴装备。</param>
    private static void ConsumeInvestment(RoleInfo role, GameConfig config, int type, int id,
        int count, bool equipment)
    {
        if (type != 1 || !equipment)
        {
            RewardHelper.Consume(role, config, [new RewardInfo(type, id, count)]);
            return;
        }
        // 盘古神装碎片既能穿戴又能投入。客户端getHaveCount把穿戴装备计入可用量，
        // 投入按钮据此显示；服务端若只认背包就会出现"看得见却投不进去"。
        // 先扣背包实例，缺口再消费同编号的已穿戴装备，与客户端口径一致。
        int inBag = role.Game.Items.Where(item => item.ItemId == id && item.EquipSlot < 0 &&
            item.BagType is 1 or 2 or 8).Sum(item => item.Count);
        int fromBag = Math.Min(inBag, count);
        int fromWorn = count - fromBag;
        if (fromWorn > 0)
        {
            ItemInfo[] worn = role.Game.Items.Where(item => item.ItemId == id && item.EquipSlot >= 0)
                .OrderBy(item => item.Uid).ToArray();
            if (worn.Sum(item => item.Count) < fromWorn)
                throw new GameplayException("道具数量不足。");
            foreach (ItemInfo item in worn)
            {
                int take = Math.Min(fromWorn, item.Count);
                item.Count -= take;
                fromWorn -= take;
                if (item.Count == 0)
                    role.Game.Items.Remove(item);
                if (fromWorn == 0) break;
            }
        }
        if (fromBag > 0)
            RewardHelper.Consume(role, config, [new RewardInfo(1, id, fromBag)]);
    }

    /// <summary>完成合成后开启下一轮投入；清除已消费投入事实，不返还已合成材料、不重置累计次数。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="type">龙魂合成族。</param><param name="tab">页。</param><param name="index">配方序号。</param>
    public static void ResetInvestment(RoleInfo role, GameConfig config, int type, int tab, int index)
    {
        JsonElement recipe = Recipe(config, type, tab, index);
        if (!recipe.TryGetProperty("investment", out JsonElement investments) ||
            !Merged(role, type, tab, index))
            throw new GameplayException("只有已完成的投入合成可以重置。");
        for (int position = 1; position <= investments.GetArrayLength(); position++)
            role.Game.Counters.Remove(InvestKey(type, tab, index, position));
        role.Game.Counters.Remove(MergedKey(type, tab, index));
    }

    /// <summary>读取配方累计成功次数。</summary>
    /// <param name="role">角色事实。</param><param name="type">族。</param><param name="tab">页。</param>
    /// <param name="index">序号。</param><returns>准确次数。</returns>
    public static int Count(RoleInfo role, int type, int tab, int index) =>
        role.Game.Counters.GetValueOrDefault(CountKey(type, tab, index));

    /// <summary>读取当前轮次某项已投入量。</summary>
    /// <param name="role">角色事实。</param><param name="type">族。</param><param name="tab">页。</param>
    /// <param name="index">序号。</param><param name="position">投入序号。</param><returns>投入量。</returns>
    public static int Invested(RoleInfo role, int type, int tab, int index, int position) =>
        role.Game.Counters.GetValueOrDefault(InvestKey(type, tab, index, position));

    /// <summary>判断本轮投入产物是否已经领取。</summary>
    /// <param name="role">角色事实。</param><param name="type">族。</param><param name="tab">页。</param>
    /// <param name="index">序号。</param><returns>本轮已完成为真。</returns>
    public static bool Merged(RoleInfo role, int type, int tab, int index) =>
        role.Game.Counters.GetValueOrDefault(MergedKey(type, tab, index)) != 0;

    /// <summary>校验存档中的合成次数键均指向固定配方，且次数、失败、保底和投入状态非负且有界。</summary>
    /// <param name="role">加载后待验证角色。</param><param name="config">固定配置。</param>
    public static void Validate(RoleInfo role, GameConfig config)
    {
        foreach ((string key, int value) in role.Game.Counters.Where(pair =>
                     pair.Key.StartsWith("compound:", StringComparison.Ordinal)))
        {
            string[] parts = key.Split(':');
            if (parts.Length < 5 || !int.TryParse(parts[1], out int type) ||
                !int.TryParse(parts[2], out int tab) || !int.TryParse(parts[3], out int index) || value < 0)
                throw new InvalidDataException("合成存档键或计数无效。");
            JsonElement recipe;
            try { recipe = Recipe(config, type, tab, index); }
            catch (GameplayException exception)
            {
                throw new InvalidDataException("合成存档引用不存在或未开放的配方。", exception);
            }
            string suffix = string.Join(":", parts.Skip(4));
            if (key != $"compound:{type}:{tab}:{index}:{suffix}")
                throw new InvalidDataException("合成存档编号格式无效。");
            if (suffix is "count" or "attempts" or "fail")
            {
                bool legacy = type is 19 or 34 or 39 or 48 or 56 or 57 or 58 or 85 or 88 or 109 or 110;
                // 旧投入族原来只保存成功与投入，不回填其历史尝试；本次38族从首轮开始完整约束。
                if (!legacy)
                {
                    int attempts = role.Game.Counters.GetValueOrDefault($"compound:{type}:{tab}:{index}:attempts");
                    if ((long)Count(role, type, tab, index) + FailCount(role, type, tab, index) > attempts)
                        throw new InvalidDataException("合成成功及当前失败次数超过尝试总数。");
                }
                int limit = Number(recipe, "limitMerge");
                if (suffix == "count" && limit > 0 && value > limit)
                    throw new InvalidDataException("合成次数超过配方上限。");
                if (suffix == "fail")
                {
                    if (value > 0 && !recipe.TryGetProperty("baseRate", out _) &&
                        !recipe.TryGetProperty("processGroup", out _) && !recipe.TryGetProperty("nTimesAward", out _))
                        throw new InvalidDataException("确定合成配方不允许保存失败次数。");
                    if (recipe.TryGetProperty("processGroup", out JsonElement groups) &&
                        value >= groups[0].GetProperty("times").GetInt32() ||
                        recipe.TryGetProperty("nTimesAward", out JsonElement guaranteed) &&
                        value >= guaranteed.GetProperty("n").GetInt32())
                        throw new InvalidDataException("合成失败进度超过必成次数。");
                    int baseRate = Number(recipe, "baseRate"), addedRate = Number(recipe, "failRate");
                    if (baseRate > 0 && addedRate > 0 &&
                        value > (10000L - baseRate + addedRate - 1) / addedRate)
                        throw new InvalidDataException("合成失败次数超过递增概率必成边界。");
                }
                continue;
            }
            if (suffix == "merged")
            {
                if (value > 1 || !recipe.TryGetProperty("investment", out JsonElement completedRows))
                    throw new InvalidDataException("合成投入完成状态无效。");
                if (value == 1 && (Count(role, type, tab, index) < 1 ||
                    Enumerable.Range(1, completedRows.GetArrayLength()).Any(slot =>
                        Invested(role, type, tab, index, slot) != completedRows[slot - 1].GetProperty("count").GetInt32())))
                    throw new InvalidDataException("合成投入完成但材料事实不完整。");
                continue;
            }
            if (parts.Length == 6 && parts[4] == "invest" &&
                int.TryParse(parts[5], out int position) &&
                recipe.TryGetProperty("investment", out JsonElement investments) &&
                position >= 1 && position <= investments.GetArrayLength() &&
                value <= investments[position - 1].GetProperty("count").GetInt32())
                continue;
            throw new InvalidDataException("合成投入存档位置或配方状态无效。");
        }
        foreach ((string key, int value) in role.Game.Counters.Where(pair =>
                     pair.Key.StartsWith("compound-group:", StringComparison.Ordinal)))
        {
            if (key != GroupKey(2) || value < 0 || value > 1)
                throw new InvalidDataException("合成共享次数存档无效。");
        }
    }

    /// <summary>读取指定道具可穿戴的真实位置。</summary>
    /// <param name="config">固定配置。</param><param name="id">装备编号。</param><returns>部位数组。</returns>
    private static int[] Positions(GameConfig config, int id) => config.Table("ItemDescConfig")
        .GetProperty(Key(BagHelper.ItemConfig(config, id).GetProperty("descIndex").GetInt32()))
        .GetProperty("pos").EnumerateArray().Select(value => value.GetInt32()).ToArray();

    /// <summary>判断是否为同部位装备升级：产物与首项主材料共用同一份穿戴描述。</summary>
    /// <param name="config">固定配置。</param><param name="recipe">配方。</param>
    /// <param name="outputId">产物编号；非装备或缺失时为0。</param>
    /// <returns>配方未声明isWear仍应读取身上材料时为真。</returns>
    private static bool SameSlotUpgrade(GameConfig config, JsonElement recipe, int outputId)
    {
        // 只补“配置漏写isWear”的同部位升级，且限定在已确认的族：22=哪吒魔装首档六条带穿戴。
        // 其它族（26/88/8 等）同样缺 isWear，但客户端未做穿戴计数，提前放宽只会让
        // 有背包副本时优先吃掉身上那件，语义变更太大，等报障再逐个放开。
        if (outputId <= 0 || WornUpgradeTypes.Contains(Number(recipe, "comType")) == false ||
            recipe.TryGetProperty("isWear", out _) ||
            !BagHelper.IsEquipment(config, outputId) ||
            !recipe.TryGetProperty("costItem", out JsonElement source) || source.GetArrayLength() == 0)
            return false;
        int primary = source[0].GetProperty("id").GetInt32();
        if (!BagHelper.IsEquipment(config, primary))
            return false;
        int outputDesc = BagHelper.ItemConfig(config, outputId).GetProperty("descIndex").GetInt32();
        int primaryDesc = BagHelper.ItemConfig(config, primary).GetProperty("descIndex").GetInt32();
        return outputDesc == primaryDesc;
    }

    /// <summary>读取可选整数。</summary>
    /// <param name="entry">配置记录。</param><param name="field">字段。</param><returns>缺省零。</returns>
    private static int Number(JsonElement entry, string field) =>
        entry.TryGetProperty(field, out JsonElement value) ? value.GetInt32() : 0;

    /// <summary>读取单项固定资源，不经序列化重新构造配置。</summary>
    /// <param name="entry">type/id/count记录。</param><returns>完整资源项。</returns>
    private static RewardInfo ReadResource(JsonElement entry) => new(
        entry.GetProperty("type").GetInt32(), entry.GetProperty("id").GetInt32(),
        entry.GetProperty("count").GetInt64());

    /// <summary>生成固定文化的JSON键。</summary><param name="value">编号。</param><returns>十进制键。</returns>
    private static string Key(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>生成独立配方累计次数键。</summary>
    /// <param name="type">族。</param><param name="tab">页。</param><param name="index">序号。</param><returns>稳定键。</returns>
    private static string CountKey(int type, int tab, int index) => $"compound:{type}:{tab}:{index}:count";

    /// <summary>生成当前轮次投入键。</summary>
    /// <param name="type">族。</param><param name="tab">页。</param><param name="index">序号。</param>
    /// <param name="position">投入序号。</param><returns>稳定键。</returns>
    private static string InvestKey(int type, int tab, int index, int position) =>
        $"compound:{type}:{tab}:{index}:invest:{position}";

    /// <summary>生成本轮产物完成键。</summary>
    /// <param name="type">族。</param><param name="tab">页。</param><param name="index">序号。</param><returns>稳定键。</returns>
    private static string MergedKey(int type, int tab, int index) => $"compound:{type}:{tab}:{index}:merged";

    /// <summary>生成角色共享途径次数键；九五至尊两条途径共同读取group2。</summary>
    /// <param name="group">配置共享组编号。</param><returns>稳定键。</returns>
    public static string GroupKey(int group) => $"compound-group:{group}";
}
