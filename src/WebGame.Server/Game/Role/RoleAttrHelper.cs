using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>从配置事实重建面板；绝不反扣已经取整的百分比结果。</summary>
internal static class RoleAttrHelper
{
    private static readonly Lazy<JsonElement> Rules = new(LoadRules);

    /// <summary>加载明确标注的本地基础成长和已支持来源，不使用抓包最终面板。</summary>
    /// <returns>独立配置节点。</returns>
    private static JsonElement LoadRules()
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Data", "local-game-rules.json")));
        return document.RootElement.Clone();
    }

    /// <summary>汇总所有固定值，每条百分比独立以固定总值计算并追加，最后裁剪当前血蓝。</summary>
    /// <param name="role">待提交候选或刚读回的独立角色。</param>
    /// <param name="config">固定客户端配置。</param>
    public static void Recalculate(RoleInfo role, GameConfig config)
    {
        long profileStart = Environment.TickCount64;
        long profileMark = profileStart;
        List<string>? profile = null;
        void Lap(string name)
        {
            long now = Environment.TickCount64;
            long used = now - profileMark;
            if (used >= 15) (profile ??= []).Add(name + used);
            profileMark = now;
        }
        // 旧存档缺失初始暴击值或写成零时按10%补齐，保证老玩家与新建角色一致。
        if (role.Game.BaseCritChance <= 0)
            role.Game.BaseCritChance = RoleGameState.DefaultBaseCritChance;
        // 所有载入及提交共同验证容器格位，不能让整理或拾取发布不可见实例。
        BagHelper.Validate(role, config);
        role.Game.OfflineHangup.Validate(role, config);
        MailHelper.Validate(role, config);
        CountryWarPassHelper.Validate(role, config);
        ImperiumBattlePassHelper.Validate(role, config);
        AutoPlayHelper.Validate(role.Game.AutoPlay, config);
        YaochiFairylandHelper.ValidateDropFacts(role, config);
        Lap("校验");
        // 装扮期限和临时贡献先恢复，再构建常驻快照；限时装扮不进入宝宝继承。
        DressHelper.Refresh(role, config);
        TitleHelper.Refresh(role, config);
        Lap("装扮称号");
        RoleAttributeLayers layers = BuildPermanentLayers(role, config);
        role.AttributeLayers = layers;
        DragonDharmicHelper.Refresh(role, config);
        Lap("常驻来源");
        var result = new Dictionary<int, double>(layers.WithoutBuff);
        // 全部临时来源在最后一层计算，宝宝继承直接读取常驻来源而不反扣Buff。
        BuffHelper.Prune(role);
        Lap("清理Buff");
        // 装备根效果撤销后一起清理联合子项，不能在下一次时钟前残留附属增益。
        int[] invalidEffects;
        do
        {
            invalidEffects = role.Combat.Effects.Where(pair =>
                    !CombatEffectHelper.HasEquipmentSource(role, pair.Value) ||
                    !CombatEffectHelper.HasParent(role.Combat, pair.Value))
                .Select(pair => pair.Key).ToArray();
            foreach (int group in invalidEffects)
                role.Combat.Effects.Remove(group);
        } while (invalidEffects.Length > 0);
        Lap("清理装备效果");
        BuffHelper.ApplyAttributes(role, config, result, layers.WithoutBuff);
        Lap("应用Buff");
        // 常驻34已计入WithoutBuff；临时绝对生命只追加本轮差量，避免每次重算重复加入。
        result[2] = result.GetValueOrDefault(2) + result.GetValueOrDefault(34) -
            layers.WithoutBuff.GetValueOrDefault(34);
        Normalize(result);
        layers.Buff = result.Keys.Union(layers.WithoutBuff.Keys).ToDictionary(type => type,
            type => result.GetValueOrDefault(type) - layers.WithoutBuff.GetValueOrDefault(type));
        role.HpMax = Math.Max(1, (long)result.GetValueOrDefault(2, 1));
        role.MpMax = (long)result.GetValueOrDefault(3);
        // 只在完整重算后夹紧；穿脱、重登和重复操作不会补满血蓝。
        role.Hp = Math.Clamp(role.Hp, 0, role.HpMax);
        role.Mp = Math.Clamp(role.Mp, 0, role.MpMax);
        result[0] = role.Hp;
        result[1] = role.Mp;
        // 0/8与0/24按属性字典全量下发，但客户端parserAttSingle只写入包中出现的键、不清除缺失旧键；
        // 保留历史属性键并以0发送，避免拆分/卸下霸主神装等来源消失后客户端面板残留旧值。
        foreach (int key in role.Game.Attributes.Keys)
            result.TryAdd(key, 0);
        role.Game.Attributes = result;
        long profileTotal = Environment.TickCount64 - profileStart;
        if (profileTotal >= 40)
            UIMessage.SendLogger($"重算分解 {profileTotal}ms：角色{role.ActorId} " +
                (profile is null ? "无单步超15ms" : string.Join(' ', profile)));
    }

    /// <summary>从当前角色全部常驻事实计算继承快照，不读取Buff面板、不改变当前生命及状态。</summary>
    /// <param name="role">具有当前装备、道具及永久学习事实的主人。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>不含当前血蓝及任何Buff的完整常驻属性独立副本。</returns>
    public static Dictionary<int, double> GetInheritableAttributes(RoleInfo role, GameConfig config) =>
        BuildPermanentLayers(role, config).WithoutBuff;

    /// <summary>分别收集基础与装备道具来源，再按统一固定总值结算各百分比。</summary>
    /// <param name="role">不修改的角色事实。</param><param name="config">固定客户端配置。</param>
    /// <returns>已结算无Buff面板的独立分层对象。</returns>
    private static RoleAttributeLayers BuildPermanentLayers(RoleInfo role, GameConfig config)
    {
        LevelGrowthHelper.Validate(role, config);
        PrimordialTotemHelper.Validate(role, config);
        PrimordialTonglingHelper.Validate(role, config);
        CompoundHelper.Validate(role, config);
        SwordWallHelper.Validate(role, config);
        CreationEquipmentHelper.Validate(role, config);
        OfficeHelper.Validate(role, config);
        BladeHelper.Validate(role, config);
        role.Game.EngravingExtraLevel = MainlandEngravingHelper.ExtraLevels(role, config);
        RoleAttributeLayers layers = new();
        Dictionary<int, double> result = layers.Base.Fixed;
        AddObject(result, Rules.Value.GetProperty("baseAttributes"), 1);
        AddObject(result, Rules.Value.GetProperty("perLevelAttributes"), Math.Max(0, role.Level - 1));
        // 等级本身是永久成长来源；十级获得首份，跨级、重登与穿脱均从零重建，避免重复发放。
        AddObject(result, Rules.Value.GetProperty("perTenLevelsAttributes"), Math.Max(0, role.Level / 10));
        // 角色初始暴击进入常驻基础层：装备与负面Buff在此基础上增减，移除后自动回到初始值。
        Add(result, 79, role.Game.BaseCritChance);
        // MoneyConfig60与角色战斗属性237均为威望值；军衔仅比较它，不额外扣减门槛值。
        result[237] = role.Game.Currencies.Where(currency => currency.Type == 60)
            .Sum(currency => (double)currency.Amount);
        result = layers.EquipmentItems.Fixed;
        List<KeyValuePair<int, double>> percent = layers.EquipmentItems.Percent;
        // 衣柜激活与当前幻化分离；永久装扮先收集，全部常驻固定值齐备后才算百分比。
        foreach ((int type, double value) in DressHelper.GetAttributes(role, config))
            AddSource(result, percent, type, value, layers.EquipmentItems.FinalPercent);
        foreach ((int type, double value) in TitleHelper.GetAttributes(role, config))
            AddSource(result, percent, type, value, layers.EquipmentItems.FinalPercent);
        foreach (ItemInfo item in role.Game.Items.Where(item => item.EquipSlot >= 0)
                     .OrderBy(item => item.EquipSlot).ThenBy(item => item.Uid))
        {
            // 本地附加百分比单独配置；不会把暴击率等比例显示属性误当基础放大来源。
            JsonElement extras = Rules.Value.GetProperty("equipmentPercentAttributes");
            if (extras.TryGetProperty(item.ItemId.ToString(CultureInfo.InvariantCulture), out JsonElement source))
                ReadPercent(percent, source);
        }
        // 支持的消耗效果必须先有持久来源记录；普通物品attrs不自动变成永久增益。
        foreach (JsonProperty effect in Rules.Value.GetProperty("consumableEffects").EnumerateObject()
                     .OrderBy(property => property.Name, StringComparer.Ordinal))
        {
            if (!role.Game.Counters.TryGetValue("attr-effect:" + effect.Name, out int count) || count <= 0)
                continue;
            if (effect.Value.TryGetProperty("fixed", out JsonElement fixedAttributes))
                AddObject(layers.Base.Fixed, fixedAttributes, count);
            if (effect.Value.TryGetProperty("percent", out JsonElement percentages))
                for (int index = 0; index < count; index++) ReadPercent(layers.Base.Percent, percentages);
        }
        // 特权只贡献独立持久来源，统一重算不会在重登或重复穿脱时叠加。
        foreach (JsonProperty effect in Rules.Value.GetProperty("privilegeEffects").EnumerateObject()
                     .OrderBy(property => int.Parse(property.Name, CultureInfo.InvariantCulture)))
        {
            if (!role.Game.Privileges.TryGetValue(int.Parse(effect.Name, CultureInfo.InvariantCulture),
                    out PrivilegeInfo? privilege) ||
                !PrivilegeHelper.IsActive(privilege))
                continue;
            if (effect.Value.TryGetProperty("fixed", out JsonElement fixedAttributes))
                AddObject(result, fixedAttributes, 1);
            if (effect.Value.TryGetProperty("percent", out JsonElement percentages))
                ReadPercent(percent, percentages);
        }
        // 技能和转生均从持久事实重建；综合属性先展开，全部固定来源汇总后再结算百分比。
        foreach ((int type, double value) in SkillHelper.GetAttributes(role, config))
            AddSource(layers.Base.Fixed, layers.Base.Percent, type, value, layers.Base.FinalPercent);
        // 通灵套装技能为配置化被动说明，随已激活档位与当前魂印件数动态生效，卸装后自动撤销。
        PrimordialTonglingHelper.ApplySkillEffects(role, config, layers.Base.Fixed,
            layers.Base.Percent, layers.Base.FinalPercent);
        foreach ((int type, double value) in RebirthHelper.GetAttributes(role, config))
            AddSource(layers.Base.Fixed, layers.Base.Percent, type, value, layers.Base.FinalPercent);
        // 451103嗜血狂魔：15天有效期内每击杀1只小怪+1点攻魔道(179/180各展开为职业主属性)，上限100000。
        if (BuffItemHelper.IsBloodMadnessActive(role))
        {
            int kills = Math.Clamp(role.Game.Counters.GetValueOrDefault(BuffItemHelper.BloodMadnessKillsKey),
                0, BuffItemHelper.BloodMadnessKillCap);
            if (kills > 0)
            {
                AddSource(layers.Base.Fixed, layers.Base.Percent, 179, kills, layers.Base.FinalPercent);
                AddSource(layers.Base.Fixed, layers.Base.Percent, 180, kills, layers.Base.FinalPercent);
            }
        }
        foreach ((int type, double value) in GrowthPillHelper.GetAttributes(role, config))
            AddSource(layers.Base.Fixed, layers.Base.Percent, type, value, layers.Base.FinalPercent);
        foreach ((int type, double value) in PermanentItemHelper.GetAttributes(role, config))
            AddSource(layers.Base.Fixed, layers.Base.Percent, type, value, layers.Base.FinalPercent);
        foreach ((int type, double value) in PermanentItemRuleHelper.GetLevelAttributes(role, config))
            AddSource(layers.Base.Fixed, layers.Base.Percent, type, value, layers.Base.FinalPercent);
        // r222 魂兽领域 948：已解锁战位的战位等级属性（BeastAreaLvConfig）与突破属性（BeastAreaBreakthroughConfig）进入常驻面板。
        // r224 追加已上阵领域的自身属性（BeastAreaAttrConfig[area][<=bLv].attr），全套职业不符时仅领域效果不可用、属性仍生效。
        foreach ((int type, double value) in BeastAreaHelper.GetAttributes(role, config))
            AddSource(layers.Base.Fixed, layers.Base.Percent, type, value, layers.Base.FinalPercent);
        foreach ((int type, double value) in ChangeJobHelper.GetAttributes(role, config))
            AddSource(layers.Base.Fixed, layers.Base.Percent, type, value, layers.Base.FinalPercent);
        // 狂暴之力为替换式档位成长；只按当前已购档位的attrs重建，重登与重复点击不叠加历史档。
        foreach ((int type, double value) in FuryHelper.Attributes(role, config))
            AddSource(layers.Base.Fixed, layers.Base.Percent, type, value, layers.Base.FinalPercent);
        foreach ((int type, double value) in AscensionHelper.Attributes(role, config))
            AddSource(layers.Base.Fixed, layers.Base.Percent, type, value, layers.Base.FinalPercent);
        // 火龙赐福按“当天有效的品级”重建属性，跨天自动失效，重登与重复赐福不会叠加历史品级。
        foreach ((int type, double value) in DragonBlessingHelper.Attributes(role, config))
            AddSource(layers.Base.Fixed, layers.Base.Percent, type, value, layers.Base.FinalPercent);
        foreach ((int type, double value) in CelestialDharmakayaHelper.Attributes(role, config))
            AddSource(layers.Base.Fixed, layers.Base.Percent, type, value, layers.Base.FinalPercent);
        foreach ((int type, double value) in StrongerAtlasHelper.Attributes(role, config))
            AddSource(layers.Base.Fixed, layers.Base.Percent, type, value, layers.Base.FinalPercent);
        // r210 图鉴收集套装（TuJianSuitConfig）：按 TuJianTabConfig 页签内已激活数量判定，达标属性同样进入常驻面板。
        foreach ((int type, double value) in StrongerAtlasHelper.SuitAttributes(role, config))
            AddSource(layers.Base.Fixed, layers.Base.Percent, type, value, layers.Base.FinalPercent);
        foreach ((int type, double value) in StrongerGrowthHelper.Attributes(role, config))
            AddSource(layers.Base.Fixed, layers.Base.Percent, type, value, layers.Base.FinalPercent);
        // 官职只取最高激活档，名刀逐把累加；统一重建避免重复激活或重登叠加历史属性。
        foreach ((int type, double value) in OfficeHelper.Attributes(role, config))
            AddSource(layers.Base.Fixed, layers.Base.Percent, type, value, layers.Base.FinalPercent);
        foreach ((int type, double value) in BladeHelper.Attributes(role, config))
            AddSource(layers.Base.Fixed, layers.Base.Percent, type, value, layers.Base.FinalPercent);
        foreach ((int type, double value) in FlyingSwordHelper.Attributes(role, config))
            AddSource(layers.Base.Fixed, layers.Base.Percent, type, value, layers.Base.FinalPercent);
        foreach ((int type, double value) in FlyingSwordAdventureHelper.Attributes(role, config))
            AddSource(layers.Base.Fixed, layers.Base.Percent, type, value, layers.Base.FinalPercent);
        foreach (JsonElement attribute in TaoistDemonHelper.Attributes(role, config))
            AddSource(layers.Base.Fixed, layers.Base.Percent, attribute.GetProperty("type").GetInt32(),
                attribute.GetProperty("value").GetDouble(), layers.Base.FinalPercent);
        foreach ((int type, double value) in MainlandHelper.GetAttributes(role, config))
            AddSource(result, percent, type, value, layers.EquipmentItems.FinalPercent);
        // 镇狱神躯提交的材料档位按ItemConfig承诺给出常驻属性，只认真实提交事实，重登与重复提交不叠加。
        foreach ((int type, double value) in HellDivineBodyHelper.Attributes(role, config))
            AddSource(layers.Base.Fixed, layers.Base.Percent, type, value, layers.Base.FinalPercent);
        foreach ((int type, double value) in MainlandEngravingHelper.Attributes(role, config))
            AddSource(result, percent, type, value, layers.EquipmentItems.FinalPercent);
        // 普通强化保存在部位与共鸣事实中，不能用高级配饰11号成长代替或叠加历史星级。
        foreach ((int type, double value) in EquipEnhanceHelper.Attributes(role, config))
            AddSource(result, percent, type, value, layers.EquipmentItems.FinalPercent);
        // 五行之力（801庚金…805厚土）按已穿戴五行装备的物品说明累加，脱装即归零；
        // 面板的五行之力读数与 ScenesConfig 2001xx~2005xx 的 type27 门槛都读这份属性。
        foreach ((int type, double value) in WuxingPowerHelper.Attributes(role, config))
            AddSource(result, percent, type, value, layers.EquipmentItems.FinalPercent);
        // 先收集常驻倍率原值，再生成限定来源，避免读取上轮含Buff面板导致穿脱结果滞后一轮。
        var equipment = EquipHelper.GetAttributes(role, config);
        var growth = DragonGrowthHelper.GetAttributes(role, config,
            layers.Base.Fixed.Concat(result).Concat(equipment));
        double dragonSoulBonus = layers.Base.Fixed.GetValueOrDefault(587) + result.GetValueOrDefault(587) +
            equipment.Where(pair => pair.Key == 587).Sum(pair => pair.Value) +
            growth.Where(pair => pair.Key == 587).Sum(pair => pair.Value);
        foreach ((int type, double value) in growth)
            AddSource(layers.Base.Fixed, layers.Base.Percent, type, value, layers.Base.FinalPercent);
        // 不灭龙魂（DragonSoulLevelConfig.attrs）按当前万年等级进入常驻来源。
        foreach ((int type, double value) in DragonSoulHelper.Attributes(role, config))
            AddSource(layers.Base.Fixed, layers.Base.Percent, type, value, layers.Base.FinalPercent);
        // 创灭零级传承与真实穿戴部位成长只采当前有效来源，不叠历史层数或星级倍率。
        foreach ((int type, double value) in CreationGrowthHelper.Attributes(role, config))
            AddSource(layers.Base.Fixed, layers.Base.Percent, type, value, layers.Base.FinalPercent);
        foreach ((int type, double value) in EquipHelper.GetAttributes(role, config, dragonSoulBonus))
            AddSource(result, percent, type, value, layers.EquipmentItems.FinalPercent);
        // 龙神珍宝镶嵌的固定/专属/达级属性按装备层结算：珍宝已从背包移入孔位，
        // 不走穿戴实例，必须在同一层单独收集，否则镶嵌成功但面板一点不涨。
        foreach ((int type, double value) in DragonSonInlayHelper.Attributes(role, config))
            AddSource(result, percent, type, value, layers.EquipmentItems.FinalPercent);
        // 阴阳觉醒（TwinAwakingConfig.attrs）按已觉醒的「部位×太阴/太阳」逐条累加，
        // 觉醒事实存在 Counters，重登或重复点击都不会叠加，未觉醒的侧不产生属性。
        foreach ((int type, double value) in TwinAwakingHelper.Attributes(role, config))
            AddSource(result, percent, type, value, layers.EquipmentItems.FinalPercent);
        // 斗战圣魂（合成族3突破，部位134）只按当前最高阶重建：阶位是替换式成长，
        // 未穿上时由本模块按 EquipConfig 兜底，穿上后交给装备层，避免双算。
        foreach ((int type, double value) in ShengHunHelper.Attributes(role, config))
            AddSource(layers.Base.Fixed, layers.Base.Percent, type, value, layers.Base.FinalPercent);
        // 肉身680增幅只读取本轮其他常驻来源，不能让肉身自身形成循环放大。
        double bodyBonus = layers.Base.Fixed.GetValueOrDefault(680) +
            layers.EquipmentItems.Fixed.GetValueOrDefault(680);
        foreach ((int type, double value) in MainlandSupportHelper.BodyAttributes(role, config, bodyBonus))
            AddSource(layers.Base.Fixed, layers.Base.Percent, type, value, layers.Base.FinalPercent);
        // 只有固定来源进入A；比例字段本身的显示值不参与目标属性的放大基数。
        result = new(layers.Base.Fixed);
        foreach ((int type, double value) in layers.EquipmentItems.Fixed)
            Add(result, type, value);
        percent = [.. layers.Base.Percent, .. layers.EquipmentItems.Percent];
        // 按本轮明确公式，每条比例独立追加完整提升值；B=300、两项50%得到300+450+450。
        var fixedTotals = new Dictionary<int, double>(result);
        foreach ((int type, double value) in percent)
            if (value != 0 && fixedTotals.TryGetValue(type, out double fixedTotal))
                result[type] += Math.Truncate(fixedTotal * (1 + value / 10000d));
        // UI明确标为最终的200..208单独以普通结算P为基数；同阶段仍按每项独立取整，不相乘。
        var ordinaryTotals = new Dictionary<int, double>(result);
        foreach ((int type, double value) in layers.Base.FinalPercent.Concat(layers.EquipmentItems.FinalPercent))
            result[type] = result.GetValueOrDefault(type) +
                Math.Truncate(ordinaryTotals.GetValueOrDefault(type) * value / 10000d);
        // 本地规则：绝对生命单独追加到实际生命上限，保留34面板用于来源展示，不重复享受常驻生命百分比。
        result[2] = result.GetValueOrDefault(2) + result.GetValueOrDefault(34);
        // 众神殿战位承诺“第二众神继承角色100%攻魔道/双防/生命”，按点亮战位数整份叠加。
        GodHallHelper.ApplyInheritance(role, result);
        // 「防御9」永久（特权89）把最小双防固定成最大双防；在规范化前落地，面板与减伤读到同一份值。
        PrivilegeHelper.ApplyFixedMaxDefense(role, config, result);
        Normalize(result);
        result.Remove(0);
        result.Remove(1);
        layers.WithoutBuff = result;
        return layers;
    }

    /// <summary>统一验证并裁剪结算结果，防止无效数值进入协议或实体继承。</summary>
    /// <param name="result">待规范化的完整面板。</param>
    private static void Normalize(Dictionary<int, double> result)
    {
        foreach (int type in result.Keys.ToArray())
        {
            if (!double.IsFinite(result[type]))
                throw new InvalidDataException("属性计算溢出。");
            // 角色和宝宝使用同一double可精确表示的整数上限，60亿绝对生命不会被int截断。
            // 属性86允许负的易伤贡献；其余普通面板仍保持非负约束。
            result[type] = Math.Clamp(Math.Truncate(result[type]),
                type == 86 ? -BagHelper.MaximumExactInteger : 0, BagHelper.MaximumExactInteger);
        }
    }

    /// <summary>从已重算面板提取职业攻击上限，供客户端power字段和后续排行榜使用，不独立存档。</summary>
    /// <param name="role">已完成属性重算的角色快照。</param>
    /// <returns>战士最大攻击、法师最大魔攻或道士最大道术。</returns>
    public static double GetPower(RoleInfo role)
    {
        // 固定客户端SubRoles.getAtk使用职业攻击上限，不使用随机伤害或三职业属性总和。
        int attribute = role.Job switch
        {
            1 => 5,
            2 => 7,
            3 => 9,
            _ => throw new InvalidDataException($"角色职业 {role.Job} 无法确定战斗力属性。")
        };
        return role.Game.Attributes.GetValueOrDefault(attribute);
    }

    /// <summary>读取本地数值对象并按统一倍数累加。</summary>
    /// <param name="target">固定值累计器。</param><param name="source">数字键配置。</param>
    /// <param name="factor">来源次数或成长等级。</param>
    private static void AddObject(Dictionary<int, double> target, JsonElement source, int factor)
    {
        foreach (JsonProperty value in source.EnumerateObject())
            Add(target, int.Parse(value.Name, CultureInfo.InvariantCulture), value.Value.GetDouble() * factor);
    }

    /// <summary>按客户端type/value数组添加装备固定属性。</summary>
    /// <param name="target">累计器。</param><param name="source">职业基础数组。</param>
    private static void AddArray(Dictionary<int, double> target, JsonElement source)
    {
        if (source.ValueKind != JsonValueKind.Array) return;
        foreach (JsonElement value in source.EnumerateArray())
            Add(target, value.GetProperty("type").GetInt32(), value.GetProperty("value").GetDouble());
    }

    /// <summary>累加一个固定值，不修改来源记录。</summary>
    /// <param name="target">累计器。</param><param name="type">属性编号。</param><param name="value">增量。</param>
    private static void Add(Dictionary<int, double> target, int type, double value) =>
        target[type] = target.GetValueOrDefault(type) + value;

    /// <summary>展开已确认的综合来源，并把生命、三攻和双防加成送入统一万分比阶段。</summary>
    /// <param name="target">本次固定值及比例显示累计器。</param>
    /// <param name="percent">独立按固定总值计算的百分比来源列表。</param><param name="type">真实来源属性编号。</param>
    /// <param name="value">固定值或万分比；未知比例字段只保留原编号，不推测作用对象。</param>
    /// <param name="finalPercent">常驻最终属性独立乘区；Buff自身最终贡献由BuffHelper按实际来源汇总。</param>
    internal static void AddSource(Dictionary<int, double> target, List<KeyValuePair<int, double>> percent,
        int type, double value, List<KeyValuePair<int, double>>? finalPercent = null)
    {
        int[] expanded = type switch
        {
            16 => [4, 5], 17 => [6, 7], 18 => [8, 9], 19 => [10, 11], 20 => [12, 13],
            21 => [10, 11, 12, 13], 179 => [4, 6, 8], 180 => [5, 7, 9],
            14 => [10, 12], 15 => [11, 13], _ => [type]
        };
        foreach (int attribute in expanded)
            Add(target, attribute, value);
        // RoleWinAttrConf的54..59及addAttr[181/60]确认目标，各来源保留独立计算边界。
        int[] scaled = type switch
        {
            54 => [2], 55 => [4, 5], 56 => [6, 7], 57 => [8, 9], 58 => [10, 11], 59 => [12, 13],
            60 => [10, 11, 12, 13], 69 => [68], 181 => [4, 5, 6, 7, 8, 9],
            654 => [2, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13], _ => []
        };
        foreach (int attribute in scaled)
            percent.Add(new(attribute, value));
        if (finalPercent is not null)
            foreach (int attribute in FinalTargets(type))
                finalPercent.Add(new(attribute, value));
    }

    /// <summary>按AttrPowerConfig及RoleWinAttrConf映射明确的最终属性，不包含伤害187/188乘区。</summary>
    /// <param name="type">最终原始属性编号。</param><returns>被该项放大的基础属性编号。</returns>
    internal static int[] FinalTargets(int type) => type switch
    {
        200 => [2], 201 => [4, 5], 202 => [6, 7], 203 => [8, 9],
        204 => [10, 11], 205 => [12, 13], 206 => [10, 11, 12, 13],
        207 => [2, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13], 208 => [4, 5, 6, 7, 8, 9], _ => []
    };

    /// <summary>读取一个有序百分比来源；单位为万分比。</summary>
    /// <param name="target">按来源排列的百分比列表。</param><param name="source">数字键配置。</param>
    private static void ReadPercent(List<KeyValuePair<int, double>> target, JsonElement source)
    {
        foreach (JsonProperty value in source.EnumerateObject().OrderBy(property =>
                     int.Parse(property.Name, CultureInfo.InvariantCulture)))
            target.Add(new(int.Parse(value.Name, CultureInfo.InvariantCulture), value.Value.GetDouble()));
    }
}
