using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WebGame.Server;

/// <summary>统一处理怪物掉落类别、概率限幅、装备族抽取和双爆范围。</summary>
internal static class DropRuleHelper
{
    private const int Basis = 10000;
    private const string CommonFamily = "common";
    private static readonly Regex PercentPattern = new(@"([0-9]+(?:\.[0-9]+)?)\s*%",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>按客户端奖励职业编码和性别筛选候选；职业零与性别负一表示不限。</summary>
    /// <param name="owner">奖励归属角色。</param><param name="job">配置职业，基础职业或职业乘一百加转职分支。</param>
    /// <param name="sex">配置性别，负一不限。</param>
    /// <returns>当前角色可以取得该候选时为真。</returns>
    public static bool MatchesRole(RoleInfo owner, int job, int sex) =>
        (job == 0 || job == owner.Job || owner.Game.SubJob > 0 && job == owner.Job * 100 + owner.Game.SubJob) &&
        (sex < 0 || sex == owner.Sex);

    /// <summary>判断物品是否为技能纹章（火龙铭纹）类装备：ItemDescConfig.pos 落在纹章孔760~779。</summary>
    /// <param name="config">固定配置。</param><param name="itemId">物品编号。</param>
    /// <returns>属于技能纹章时为真。</returns>
    public static bool IsSkillStigma(GameConfig config, int itemId)
    {
        if (!config.TryEntry("ItemConfig", itemId, out JsonElement item) ||
            !item.TryGetProperty("descIndex", out JsonElement index) || !index.TryInt32(out int desc) ||
            !config.TryEntry("ItemDescConfig", desc, out JsonElement description) ||
            !description.TryGetProperty("pos", out JsonElement positions) ||
            positions.ValueKind != JsonValueKind.Array)
            return false;
        return positions.EnumerateArray().Any(value =>
            value.TryInt32(out int pos) && pos is >= 760 and <= 779);
    }

    /// <summary>提取怪物 award 里的货币与经验奖励（type=0），按职业性别筛选后原样返回。</summary>
    /// <param name="config">固定配置。</param><param name="monsterId">怪物编号。</param>
    /// <param name="owner">奖励归属角色。</param>
    /// <returns>可直接交给 RewardHelper 的货币/经验奖励；无此类奖励时为空。</returns>
    public static RewardInfo[] CurrencyAwards(GameConfig config, int monsterId, RoleInfo owner)
    {
        if (!config.TryEntry("MonstersConfig", monsterId, out JsonElement template) ||
            !template.TryGetProperty("award", out JsonElement awards) || awards.ValueKind != JsonValueKind.Array)
            return [];
        List<RewardInfo> result = [];
        foreach (JsonElement reward in awards.EnumerateArray())
        {
            // 只认 type0（货币/经验）；其余语义由地面掉落侧处理，这里不臆测。
            if (reward.ValueKind != JsonValueKind.Object ||
                !reward.TryGetProperty("type", out JsonElement type) || type.ValueKind != JsonValueKind.Number ||
                !type.TryInt32(out int rewardType) || rewardType != 0 ||
                !reward.TryGetProperty("id", out JsonElement id) || id.ValueKind != JsonValueKind.Number ||
                !id.TryInt32(out int currencyId) ||
                !reward.TryGetProperty("count", out JsonElement count) || count.ValueKind != JsonValueKind.Number ||
                !count.TryInt32(out int amount) || amount < 1 || amount > 1000000)
                continue;
            int job = 0;
            if (reward.TryGetProperty("job", out JsonElement jobValue) &&
                (jobValue.ValueKind != JsonValueKind.Number || !jobValue.TryInt32(out job)))
                continue;
            int sex = -1;
            if (reward.TryGetProperty("sex", out JsonElement sexValue) &&
                (sexValue.ValueKind != JsonValueKind.Number || !sexValue.TryInt32(out sex)))
                continue;
            if (!MatchesRole(owner, job, sex))
                continue;
            result.Add(new RewardInfo(0, currencyId, amount));
        }
        return result.ToArray();
    }

    /// <summary>构造一个候选的稳定掉落族键。</summary>
    /// <param name="config">固定配置。</param><param name="item">物品描述。</param>
    /// <param name="itemId">物品编号。</param>
    /// <returns>掉落族键和是否属于装备。</returns>
    public static (string Family, bool IsEquipment) Classify(GameConfig config, JsonElement item, int itemId)
    {
        // 使用装备配置索引确认可穿戴实体，避免带属性的刻印、材料误套装备低掉率。
        bool equipment = BagHelper.IsEquipment(config, itemId);
        if (!equipment)
        {
            // 副本材料（五行·圣魂石 10010、混沌石 10011）在 MonstersConfig.award 里是每只必给，
            // 但品质 5/6 会落到 otherRare(1bps)：混沌鬼王上表现为“打一小时一个不掉”。
            // 清单来自 Data/local-combat-rules.json 的 materialDropItems，走 material 族必掉。
            if (config.MaterialDropItems.Contains(itemId))
                return ("material", false);
            return (CommonFamily, false);
        }

        string text = Text(item);
        string[] markers = Values(item, "marker");
        string[] entries = Values(item, "entry");
        // 特殊沉默(2030101~2030113)是独立高阶套装，原始MonstersConfig.award完全没有候选，
        // 本地补候选后若与普通沉默共用权重会被低阶候选稀释到几乎不掉，故单独给出族基准；
        // 实际掷点仍与普通沉默合并为同一组，不因分流而多掉一件。
        if (Contains(markers, entries, "chenmo") &&
            (text.Contains("特殊沉默", StringComparison.Ordinal) || TierRank(item) > 100))
            return ("silenceHigh", true);
        if (Contains(markers, entries, "chenmo") || text.Contains("沉默", StringComparison.Ordinal))
            return ("silence", true);
        if (Contains(markers, entries, "jszb_jx") || text.Contains("剑仙", StringComparison.Ordinal))
            return ("swordImmortal", true);
        if (Contains(markers, entries, "jszb_js") || text.Contains("剑神", StringComparison.Ordinal))
            return ("swordGod", true);
        if (text.Contains("盘古", StringComparison.Ordinal) ||
            Contains(markers, entries, "pangu"))
            return ("pangu", true);
        if (text.Contains("天道", StringComparison.Ordinal) ||
            Contains(markers, entries, "tiandao", "sljy_jb1"))
            return ("celestialDao", true);
        if (text.Contains("修罗道", StringComparison.Ordinal) ||
            Contains(markers, entries, "xiuluodao", "sljy_jb3"))
            return ("asuraDao", true);
        if (text.Contains("畜生道", StringComparison.Ordinal) ||
            Contains(markers, entries, "chushengdao", "sljy_jb5"))
            return ("beastDao", true);
        if (text.Contains("飞升神装", StringComparison.Ordinal) ||
            Contains(markers, entries, "feishengequip"))
            return ("ascension", true);
        if (text.Contains("龙神", StringComparison.Ordinal) ||
            Contains(markers, entries, "longshen", "longsheng"))
            return ("dragonGod", true);
        // 首饰/战鼓/治疗宝珠单独给出保底族：这些部位在怪物award候选里数量远少于
        // 武器铠甲头盔戒指，若与普通主装备共用同一概率会被低阶候选稀释到几乎不掉。
        // 不朽系列(buxiu_N)虽是quality6会被IsLimited判成极稀有限定，但它仍是项链/手镯/
        // 腰带/靴的高阶形态，必须同样进acc族；故本判断须置于IsLimited之前。
        // 实际掷点与主装备合并为同一组，避免每轮额外多掉一件。
        bool accessory = IsAccessoryPart(config, item);
        int? accessoryRank = TierRank(item) ?? ImmortalRank(item, markers);
        if (accessory && accessoryRank is int accRank)
            return (accRank < 80 ? "accLow" : "accHigh", true);
        if (IsLimited(item, text))
            return ("limited", true);
        // 普通阶数装备用jie_N标记；四大特装等限定装备已在上方排除，这里按80阶拆分保底族。
        if (TierRank(item) is int tierRank)
            return (tierRank < 80 ? "tierLow" : "tierHigh", true);
        // 低品质、低阶且无专属标记的常规装备保留正常掉率，不落入未知极品的保守限幅。
        if (Number(item, "quality", 0) <= 3 && Number(item, "itemRank", 0) <= 100)
            return (CommonFamily, true);
        return ("otherRare", true);
    }

    /// <summary>按装备族规则计算本条候选的最终万分比概率。</summary>
    /// <param name="config">固定配置。</param><param name="owner">奖励归属角色。</param>
    /// <param name="reward">候选奖励。</param><param name="family">掉落族。</param>
    /// <param name="item">物品描述。</param><returns>0至10000的最终概率，保留小于1万分点的正概率。</returns>
    public static double Chance(GameConfig config, RoleInfo owner, RewardInfo reward,
        string family, JsonElement item)
    {
        DropFamilyRule rule = FamilyRule(config, family);
        double playerMultiplier = PlayerMultiplier(owner, config);
        double qualityMultiplier = QualityMultiplier(item);
        double attributeMultiplier = AttributeMultiplier(config, item);
        double result = rule.BaseBps * qualityMultiplier * attributeMultiplier * playerMultiplier;
        // 特权和官职加成必须在最终类别上限前计算，不能突破稀有族上限。
        result *= 1 + PermanentItemRuleHelper.DropRateBonus(owner, config, reward) +
            OfficeHelper.ArtifactDropBonus(owner, config, reward.Id);
        if (!double.IsFinite(result))
            return 0;
        // 阶数装备保留本地保底：80阶以下每轮必掉，80阶以上至少10%，品质与属性惩罚不能压低该下限。
        if (family is "tierLow" or "tierHigh" or "accLow" or "accHigh")
            result = Math.Max(result, rule.BaseBps);
        // 副本材料（圣魂石/混沌石）原服是每只混沌鬼王必给的 award 项，不能被品质倍率压成稀有。
        if (family == "material")
            result = Math.Max(result, rule.BaseBps);
        // 沉默/剑仙/剑神是配置里明确写了族基准的成套装备。它们全部是高品高阶，
        // 品质与阶数惩罚会把10bps的剑神族压到0.064bps，表现为"完全不掉"。
        // 族基准代表整套装备的掉落门槛，品质差异只用于族内加权选件，不能再次压低族门槛。
        if (family is "silence" or "silenceHigh" or "swordImmortal" or "swordGod")
            result = Math.Max(result, rule.BaseBps);
        // 品质与属性惩罚后的正概率不能整数截断为零，否则神女等真实候选永远无法产出。
        return Math.Clamp(result, 0, rule.MaximumBps);
    }

    /// <summary>按当前角色的爆率属性计算递减倍率，防止高爆率线性放大极品。</summary>
    /// <param name="owner">奖励归属角色。</param><param name="config">固定配置。</param>
    /// <returns>至少1且不超过配置上限的倍率。</returns>
    private static double PlayerMultiplier(RoleInfo owner, GameConfig config)
    {
        double bonusBps = Math.Max(0, owner.Game.Attributes.GetValueOrDefault(70));
        bonusBps += Math.Max(0, BuffHelper.DropRateBonus(owner)) * Basis;
        if (!double.IsFinite(bonusBps))
            bonusBps = 0;
        JsonElement rules = DropRules(config);
        double saturation = Number(rules, "playerBonusSaturationBps", 20000);
        double maximum = Number(rules, "playerBonusMaximumMultiplier", 3);
        if (!double.IsFinite(saturation) || saturation <= 0)
            saturation = 20000;
        if (!double.IsFinite(maximum) || maximum < 1)
            maximum = 3;
        double saturationFactor = bonusBps > saturation
            ? 1 / (1 + saturation / bonusBps)
            : bonusBps / (bonusBps + saturation);
        return Math.Min(maximum, 1 + (maximum - 1) * saturationFactor);
    }

    /// <summary>判断候选是否命中一次万分比概率。</summary>
    /// <param name="chanceBps">万分比概率。</param><returns>命中时为true。</returns>
    public static bool Roll(int chanceBps) =>
        chanceBps >= Basis || chanceBps > 0 && FastRandom.GetRandomInt(0, Basis - 1) < chanceBps;

    /// <summary>保留装备品质倍率产生的小数万分点，不增加最低掉率或改变配置权重。</summary>
    /// <param name="chanceBps">有限的万分比概率，允许小于1的正值。</param>
    /// <returns>本次随机命中时为真；无效或非正概率为假。</returns>
    public static bool Roll(double chanceBps) => double.IsFinite(chanceBps) &&
        (chanceBps >= Basis || chanceBps > 0 && FastRandom.NextDouble() * Basis < chanceBps);

    /// <summary>在候选掉落族中按候选概率加权选择一个物品；族内选件权重可独立于族门槛放大。</summary>
    /// <param name="candidates">同一掉落族候选。</param><returns>选中的候选；没有有效候选时为空。</returns>
    public static DropCandidate? ChooseWeighted(IReadOnlyList<DropCandidate> candidates)
    {
        DropCandidate[] valid = candidates.Where(value => value.ChanceBps > 0).ToArray();
        if (valid.Length == 0)
            return null;
        double total = valid.Sum(SelectionWeight);
        if (!double.IsFinite(total) || total <= 0)
            total = valid.Length;
        // 与族门槛使用相同精度，低于1万分点的有效候选仍保留其相对权重。
        double roll = FastRandom.NextDouble() * total;
        foreach (DropCandidate candidate in valid)
        {
            roll -= SelectionWeight(candidate);
            if (roll < 0)
                return candidate;
        }
        return valid[^1];
    }

    /// <summary>读取族内选件权重；未显式放大时沿用候选概率，确保低于1万分点仍有比例。</summary>
    private static double SelectionWeight(DropCandidate candidate)
    {
        double weight = candidate.WeightBps ?? candidate.ChanceBps;
        return double.IsFinite(weight) && weight > 0 ? weight : 1;
    }

    /// <summary>判断本次死亡是否允许双爆；含领主、至尊或火龙BOSS的地图对全图怪物放行。</summary>
    /// <param name="config">固定配置。</param><param name="monsterId">怪物编号。</param>
    /// <param name="instanceId">副本编号。</param><param name="sceneId">场景编号。</param>
    /// <param name="sceneOwnerActorId">个人场景归属；公共场景为0。</param>
    /// <param name="spawn">当前怪物刷新来源。</param><param name="sceneMonsterIds">当前场景已建立的怪物模板编号。</param>
    /// <returns>允许双爆时为true。</returns>
    public static bool IsDoubleDropAllowed(GameConfig config, int monsterId, int instanceId, int sceneId,
        long sceneOwnerActorId, MonsterSpawn spawn, IEnumerable<int> sceneMonsterIds)
    {
        JsonElement rules = DropRules(config);
        SceneInfo scene = config.GetMap(instanceId, sceneId);
        JsonElement map = scene.InstanceDefinition;
        string mapText = Text(map);
        // 以当前场景实际创建的实体为准，兼容动态组装地图且不受未启用静态候选影响。
        bool bossMap = sceneMonsterIds.Append(monsterId).Distinct()
            .Any(candidateId =>
            {
                if (!config.TryEntry("MonstersConfig", candidateId, out JsonElement candidate))
                    return false;
                return IsDoubleDropBoss(rules, candidate, Number(candidate, "type", -1));
            });
        if (bossMap)
            return true;
        // 明确黑名单仅约束没有目标BOSS的地图，不覆盖上面的整图放行规则。
        if (spawn.SourceKind.StartsWith("country-war", StringComparison.OrdinalIgnoreCase) ||
            spawn.SourceKind == "sword-wall-local" ||
            ContainsInt(rules, "deniedInstanceIds", instanceId) ||
            ContainsText(rules, "deniedMapNameTokens", scene.MapName))
            return false;
        JsonElement monster = config.Entry("MonstersConfig", monsterId);
        int type = Number(monster, "type", -1);
        // 没有领主/至尊/火龙BOSS的地图只允许公共野外普通怪、精英及领主自身双爆。
        return sceneOwnerActorId == 0 && scene.InstanceType is 0 or 20 && IsPublicMap(map) &&
            !ContainsText(rules, "instanceNameDenyTokens", mapText) &&
            (ContainsInt(rules, "allowedMonsterIds", monsterId) || type is 0 or 1 or 10 or 11);
    }

    /// <summary>判断怪物是否让整张地图获得双爆资格。</summary>
    /// <param name="rules">掉率规则。</param><param name="monster">怪物配置。</param>
    /// <param name="type">客户端怪物分类。</param><returns>属于领主、至尊或火龙BOSS时为true。</returns>
    private static bool IsDoubleDropBoss(JsonElement rules, JsonElement monster, int type) =>
        type is 1 or 10 or 16 or 22 or 24 ||
        ContainsText(rules, "fireDragonTokens", Text(monster));

    /// <summary>读取配置中的族规则；缺项时使用保守的未知稀有装备规则。</summary>
    /// <param name="config">固定配置。</param><param name="family">掉落族键。</param>
    /// <returns>族基准和最终上限。</returns>
    private static DropFamilyRule FamilyRule(GameConfig config, string family)
    {
        JsonElement rules = DropRules(config);
        // 首饰族复用阶数装备的已核实掉率，不额外收紧或放大概率。
        string ruleKey = family switch
        {
            "accLow" => "tierLow", "accHigh" => "tierHigh", _ => family
        };
        if (rules.TryGetProperty("families", out JsonElement families) &&
            families.ValueKind == JsonValueKind.Object &&
            families.TryGetProperty(ruleKey, out JsonElement row))
            return new DropFamilyRule(
                Math.Clamp(Number(row, "baseBps", family == CommonFamily ? Basis : 1), 0, Basis),
                Math.Clamp(Number(row, "maximumBps", family == CommonFamily ? Basis : 10), 0, Basis));
        return family == CommonFamily ? new DropFamilyRule(Basis, Basis) : new DropFamilyRule(1, 10);
    }

    /// <summary>按装备描述位置判断是否为项链、手镯、腰带或靴，供首饰掉落族分流。</summary>
    /// <param name="config">固定配置。</param><param name="item">物品原始描述。</param>
    /// <returns>属于首饰四部位时为true；位置缺失或非首饰时保持主装备族。</returns>
    private static bool IsAccessoryPart(GameConfig config, JsonElement item)
    {
        if (!item.TryGetProperty("descIndex", out JsonElement index)) return false;
        if (!config.TryEntry("ItemDescConfig", index.GetInt32(), out JsonElement description))
            return false;
        if (!description.TryGetProperty("pos", out JsonElement positions) ||
            positions.ValueKind != JsonValueKind.Array || positions.GetArrayLength() == 0)
            return false;
        // 3项链、4/5手镯、8腰带、9战靴、118战鼓、120治疗宝珠；戒指6/7仍随主装备族，
        // 避免改变其原有掉落。战鼓/宝珠是四大特装配饰，pos为118/120，需与首饰同族独立抽取。
        return positions[0].TryInt32(out int position) && position is 3 or 4 or 5 or 8 or 9 or 118 or 120;
    }

    /// <summary>读取配饰的真实阶数：优先itemRank，缺项时用不朽marker(buxiu_N)的重数。</summary>
    /// <param name="item">物品描述。</param><param name="markers">item的marker数组。</param>
    /// <returns>用于高低族拆分的阶数；无阶数信息时为空。</returns>
    private static int? ImmortalRank(JsonElement item, string[] markers)
    {
        int rank = Number(item, "itemRank", 0);
        if (rank > 0)
            return rank;
        foreach (string marker in markers)
            if (marker.StartsWith("buxiu_", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(marker.AsSpan(6), NumberStyles.None, CultureInfo.InvariantCulture, out int repeats))
                return repeats;
        return null;
    }

    /// <summary>按品质和阶级降低装备族中的具体候选概率。</summary>
    /// <param name="item">物品描述。</param><returns>0至1的品质倍率。</returns>
    private static double QualityMultiplier(JsonElement item)
    {
        int quality = Number(item, "quality", 0);
        int rank = Number(item, "itemRank", 0);
        double qualityFactor = quality switch
        {
            <= 3 => 1,
            4 => .60,
            5 => .25,
            6 => .08,
            _ => .02
        };
        double rankFactor = rank switch
        {
            <= 10 => 1,
            <= 100 => .60,
            <= 300 => .25,
            _ => .08
        };
        return qualityFactor * rankFactor;
    }

    /// <summary>读取属性文本中的百分比效果并应用阶梯惩罚。</summary>
    /// <param name="item">物品描述。</param><returns>属性惩罚倍率。</returns>
    private static double AttributeMultiplier(GameConfig config, JsonElement item)
    {
        string text = Text(item);
        double maximum = PercentPattern.Matches(text)
            .Select(match => double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture))
            .DefaultIfEmpty(0).Max();
        JsonElement powerTable = config.Table("AttrPowerConfig");
        // 配置按大陆分组；掉落属性使用通用组0，不能在表根上直接按属性编号查找。
        JsonElement powers = powerTable.TryGetProperty("0", out JsonElement commonPowers) &&
            commonPowers.ValueKind == JsonValueKind.Object ? commonPowers : default;
        foreach (string field in new[] { "attrs", "attrs2", "addAttr", "effAttr", "effAttr2" })
        {
            if (!item.TryGetProperty(field, out JsonElement attributes))
                continue;
            foreach (JsonElement attribute in EnumerateAttributes(attributes))
            {
                int type = Number(attribute, "type", -1);
                int value = Number(attribute, "value", 0);
                if (type < 0 || value <= 0 ||
                    powers.ValueKind != JsonValueKind.Object ||
                    !powers.TryGetProperty(type.ToString(CultureInfo.InvariantCulture), out JsonElement power) ||
                    Number(power, "valueType", 0) != 3)
                    continue;
                maximum = Math.Max(maximum, value / 100d);
            }
        }
        return maximum switch
        {
            <= 10 => 1,
            <= 20 => .35,
            <= 30 => .10,
            _ => .02
        };
    }

    /// <summary>枚举装备属性数组中实际声明的属性项。</summary>
    /// <param name="attributes">属性对象或数组。</param><returns>属性项序列。</returns>
    private static IEnumerable<JsonElement> EnumerateAttributes(JsonElement attributes)
    {
        if (attributes.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement value in attributes.EnumerateArray())
                if (value.ValueKind == JsonValueKind.Object)
                    yield return value;
            yield break;
        }
        if (attributes.ValueKind != JsonValueKind.Object)
            yield break;
        foreach (JsonProperty property in attributes.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement value in property.Value.EnumerateArray())
                    if (value.ValueKind == JsonValueKind.Object)
                        yield return value;
            }
            else if (property.Value.ValueKind == JsonValueKind.Object &&
                     property.Value.TryGetProperty("type", out _))
            {
                yield return property.Value;
            }
        }
    }

    /// <summary>识别已标记为限定或高阶的装备。</summary>
    /// <param name="item">物品描述。</param><param name="text">已合并文本。</param>
    /// <returns>属于限定高阶装备时为true。</returns>
    private static bool IsLimited(JsonElement item, string text) =>
        Number(item, "isBest", 0) > 0 || Number(item, "rpShow", 0) >= 2 ||
        Number(item, "quality", 0) >= 6 ||
        text.Contains("神话", StringComparison.Ordinal) ||
        text.Contains("禁忌", StringComparison.Ordinal) ||
        text.Contains("限定", StringComparison.Ordinal) ||
        text.Contains("稀有装备", StringComparison.Ordinal) ||
        text.Contains("专属", StringComparison.Ordinal) ||
        text.Contains("超强属性", StringComparison.Ordinal);

    /// <summary>读取阶数装备marker中的实际阶数，非阶数装备返回空。</summary>
    /// <param name="item">物品描述。</param><returns>jie_N中的N；没有该标记时为空。</returns>
    private static int? TierRank(JsonElement item)
    {
        foreach (string marker in Values(item, "marker"))
            // 只认明确的jie_前缀，专属系统的shennv_jie等标记不能当作普通阶数装备。
            if (marker.StartsWith("jie_", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(marker.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out int rank))
                return rank;
        return null;
    }

    /// <summary>读取数组或标量文本字段。</summary>
    /// <param name="item">JSON对象。</param><param name="name">字段名。</param>
    /// <returns>非空文本数组。</returns>
    private static string[] Values(JsonElement item, string name)
    {
        if (!item.TryGetProperty(name, out JsonElement value))
            return [];
        if (value.ValueKind == JsonValueKind.Array)
            return value.EnumerateArray().Select(value => value.ToString()).ToArray();
        return value.ValueKind == JsonValueKind.String ? [value.GetString() ?? ""] : [value.ToString()];
    }

    /// <summary>合并物品对象中可用于识别体系的文本字段。</summary>
    /// <param name="item">物品描述。</param><returns>规范化文本。</returns>
    private static string Text(JsonElement item) =>
        string.Join('|', new[] { "name", "shortName", "desc", "entry", "marker", "effAttr2" }
            .SelectMany(name => Values(item, name))).ToLowerInvariant();

    /// <summary>判断标记或入口是否含有任一关键词。</summary>
    /// <param name="markers">marker字段。</param><param name="entries">entry字段。</param>
    /// <param name="tokens">关键词。</param><returns>命中时为true。</returns>
    private static bool Contains(string[] markers, string[] entries, params string[] tokens) =>
        tokens.Any(token => markers.Concat(entries).Any(value =>
            value.Contains(token, StringComparison.OrdinalIgnoreCase)));

    /// <summary>判断配置对象中的文本字段是否命中关键词。</summary>
    /// <param name="element">配置对象。</param><param name="field">数组字段。</param>
    /// <param name="text">待匹配文本。</param><returns>命中时为true。</returns>
    private static bool ContainsText(JsonElement element, string field, string text)
    {
        if (!element.TryGetProperty(field, out JsonElement values) ||
            values.ValueKind != JsonValueKind.Array)
            return false;
        return values.EnumerateArray().Any(value =>
            text.Contains(value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? ""
                : value.ToString(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>判断配置整数数组是否含有目标编号。</summary>
    /// <param name="element">配置对象。</param><param name="field">数组字段。</param>
    /// <param name="value">待判断编号。</param><returns>包含时为true。</returns>
    private static bool ContainsInt(JsonElement element, string field, int value) =>
        element.TryGetProperty(field, out JsonElement values) &&
        values.ValueKind == JsonValueKind.Array &&
        values.EnumerateArray().Any(entry => entry.TryInt32(out int current) && current == value);

    /// <summary>判断地图是否是允许共享掉落的公共地图。</summary>
    /// <param name="instance">副本配置。</param><returns>公共地图时为true。</returns>
    private static bool IsPublicMap(JsonElement instance) =>
        instance.TryGetProperty("isPublic", out JsonElement isPublic) &&
        isPublic.ValueKind == JsonValueKind.Number && isPublic.GetInt32() == 1;

    /// <summary>读取配置对象中的数值字段。</summary>
    /// <param name="element">配置对象。</param><param name="name">字段名。</param>
    /// <param name="fallback">缺失时的默认值。</param><returns>整数数值。</returns>
    private static int Number(JsonElement element, string name, int fallback)
    {
        return element.TryGetProperty(name, out JsonElement value) &&
            value.ValueKind == JsonValueKind.Number && value.TryInt32(out int result) ? result : fallback;
    }

    /// <summary>读取配置对象中的有限浮点字段。</summary>
    /// <param name="element">配置对象。</param><param name="name">字段名。</param>
    /// <param name="fallback">缺失时的默认值。</param><returns>浮点数值。</returns>
    private static double Number(JsonElement element, string name, double fallback)
    {
        return element.TryGetProperty(name, out JsonElement value) &&
            value.ValueKind == JsonValueKind.Number && value.TryDouble(out double result) ? result : fallback;
    }

    /// <summary>取得启动时加载的本地掉率规则对象。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>掉率规则对象；配置缺失时返回未定义值。</returns>
    private static JsonElement DropRules(GameConfig config)
    {
        // GameConfig 已在启动阶段取出 dropRules 对象，调用方无需再次解包。
        return config.DropRules.ValueKind == JsonValueKind.Object ? config.DropRules : default;
    }

    /// <summary>候选的稳定掉落族、族门槛概率和独立族内选件权重。</summary>
    /// <param name="ItemId">物品编号。</param><param name="Count">数量。</param>
    /// <param name="Family">掉落族。</param><param name="ChanceBps">保留小数的万分比族门槛概率。</param>
    /// <param name="WeightBps">族内选件权重；为空时沿用ChanceBps，不参与族门槛判定。</param>
    internal sealed record DropCandidate(int ItemId, int Count, string Family, double ChanceBps,
        double? WeightBps = null);

    /// <summary>掉落族基准概率和最终上限。</summary>
    /// <param name="BaseBps">基准概率。</param><param name="MaximumBps">最终上限。</param>
    private sealed record DropFamilyRule(int BaseBps, int MaximumBps);
}
