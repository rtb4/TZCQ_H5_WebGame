using System.Text.Json;

namespace WebGame.Server;

/// <summary>固定主包MapEnterCondType条件执行器；外层为或、内层为且，未知事实拒绝通过。</summary>
internal static class GameplayConditionHelper
{
    /// <summary>检查完整条件组，不消费物品或修改角色。</summary>
    /// <param name="role">权威角色事实。</param><param name="config">固定配置。</param>
    /// <param name="conditions">条件对象、且列表或或组列表；缺省及空列表表示无附加条件。</param>
    /// <returns>至少一个完整条件组成立时为真。</returns>
    public static bool Satisfied(RoleInfo role, GameConfig config, JsonElement conditions)
    {
        if (conditions.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            return true;
        if (conditions.ValueKind == JsonValueKind.Object)
            return Check(role, config, conditions);
        if (conditions.ValueKind != JsonValueKind.Array)
            return false;
        if (conditions.GetArrayLength() == 0)
            return true;
        if (conditions[0].ValueKind != JsonValueKind.Array)
            return conditions.EnumerateArray().All(value => value.ValueKind == JsonValueKind.Null ||
                Check(role, config, value));
        return conditions.EnumerateArray().Any(group => group.ValueKind == JsonValueKind.Array &&
            group.GetArrayLength() > 0 && group.EnumerateArray().All(value =>
                value.ValueKind == JsonValueKind.Null || Check(role, config, value)));
    }

    /// <summary>拒绝尚未满足的配置条件，供经济事务在扣费前统一调用。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    /// <param name="conditions">固定客户端条件组。</param>
    /// <exception cref="GameplayException">至少一项必要条件未满足。</exception>
    public static void Require(RoleInfo role, GameConfig config, JsonElement conditions)
    {
        if (!Satisfied(role, config, conditions))
            throw new GameplayException("尚未满足当前玩法的开放或前置条件。");
    }

    /// <summary>生成装备穿戴条件未满足时的可读提示；type48 主线小章读取章节 conDesc，与客户端 MapEnterCondData.mainTaskSmall 文案一致。</summary>
    /// <param name="role">角色权威事实。</param><param name="config">固定配置。</param>
    /// <param name="conditions">ItemConfig.cond 条件组（外层组或内层且列表）。</param>
    /// <returns>包含具体未满足条件的中文提示；无具体描述时回退通用提示。</returns>
    public static string EquipmentRequirementTip(RoleInfo role, GameConfig config, JsonElement conditions)
    {
        const string fallback = "尚未满足当前玩法的开放或前置条件。";
        if (conditions.ValueKind != JsonValueKind.Array || conditions.GetArrayLength() == 0 ||
            Satisfied(role, config, conditions))
            return fallback;
        JsonElement first = conditions[0];
        IEnumerable<JsonElement> items = first.ValueKind == JsonValueKind.Array
            ? first.EnumerateArray() : conditions.EnumerateArray();
        List<string> unmet = [];
        foreach (JsonElement condition in items)
        {
            if (condition.ValueKind != JsonValueKind.Object || Check(role, config, condition))
                continue;
            int type = Int(condition, "type"), id = Int(condition, "id"), value = Int(condition, "value");
            string description = type switch
            {
                48 => ChapterRequirement(config, id),
                18 => $"穿戴指定部位装备并达到品阶{value}",
                70 => $"兽祖神试章节达到第{value}章",
                _ => "尚未满足当前玩法的开放或前置条件"
            };
            if (!unmet.Contains(description))
                unmet.Add(description);
        }
        return unmet.Count == 0 ? fallback : "尚未满足穿戴条件：" + string.Join("；", unmet);
    }

    /// <summary>读取主线小章配置的客户端条件描述；配置缺失时使用章节编号回退，不臆造章节名。</summary>
    /// <param name="config">固定配置。</param><param name="id">GodsTransformChapterConfig 章节编号。</param>
    /// <returns>章节 conDesc/name 或主线章节回退文本。</returns>
    private static string ChapterRequirement(GameConfig config, int id)
    {
        if (config.Table("GodsTransformChapterConfig").TryGetProperty(id.ToString(), out JsonElement chapter))
        {
            string desc = Text(chapter, "conDesc");
            if (desc.Length > 0)
                return desc;
            string name = Text(chapter, "name");
            if (name.Length > 0)
                return name;
        }
        return $"完成主线第{id}章";
    }

    /// <summary>读取已经拥有真实来源的角色表现属性，不以固定大陆一代替进入事实。</summary>
    /// <param name="role">权威角色。</param><param name="id">EnProp编号。</param>
    /// <param name="config">装备表现查询使用的固定配置。</param>
    /// <returns>对应表现属性；未接入编号返回零。</returns>
    public static double Appearance(RoleInfo role, int id, GameConfig? config = null) => id switch
    {
        12 => role.Sex, 14 => ExpHelper.DisplayLevel(role), 29 => role.Job,
        33 => role.Game.RebirthLevel + role.Game.ExtraRebirthLevel,
        165 => Math.Max(1, role.Game.Counters.GetValueOrDefault("mainland:land")),
        46 => config is null ? 0 : EquippedRank(role, config, 10),
        // r218：47 斗笠对应装备槽14（原误取槽13盾牌）；48 盾牌槽13；51/52/53 分别为战鼓槽118、复活特戒槽117、麻痹特戒槽119。
        47 => config is null ? 0 : EquippedRank(role, config, 14),
        48 => config is null ? 0 : EquippedRank(role, config, 13),
        50 => config is null ? 0 : EquippedRank(role, config, 120),
        51 => config is null ? 0 : EquippedRank(role, config, 118),
        52 => config is null ? 0 : EquippedRank(role, config, 117),
        53 => config is null ? 0 : EquippedRank(role, config, 119),
        // 55 肉身成圣套装(圣龙之魂)阶数：LevelGrowth type167 分支1（AddUpConfig[70] properyLimit 使用）。
        55 => LevelGrowthHelper.Level(role, 167, 1),
        214 => AscensionHelper.TotalLevel(role), 215 => AscensionHelper.BaseLevel(role),
        169 => role.Game.SubJob,
        171 => role.Level,
        _ => 0
    };

    /// <summary>验证OpenSystemConfig的taskType/index/id三元组，完成及已领取均满足。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定任务目录。</param>
    /// <param name="triples">原始前置三元组列表。</param><returns>每条任务已实际完成。</returns>
    public static bool TaskLimitsSatisfied(RoleInfo role, GameConfig config, JsonElement triples)
    {
        if (triples.ValueKind != JsonValueKind.Array)
            return false;
        foreach (JsonElement triple in triples.EnumerateArray())
        {
            if (triple.ValueKind != JsonValueKind.Array || triple.GetArrayLength() != 3)
                return false;
            string key = $"SystemTypeTaskConfig/{triple[0].GetInt32()}/{triple[1].GetInt32()}/{triple[2].GetInt32()}";
            if (TaskConfigCache.For(config).Find(key) is not TaskDefinition definition ||
                !role.Game.Claims.Contains(TaskHelper.ClaimKey(definition)) &&
                (!role.Game.Tasks.TryGetValue(key, out TaskInfo? state) || state.State < 1))
                return false;
        }
        return true;
    }

    /// <summary>读取统一成长事实，转生沿其已有独立字段，其他系统采用同一持久键。</summary>
    /// <param name="role">权威角色。</param><param name="type">成长类型。</param><param name="id">分支。</param>
    /// <returns>已保存的等级。</returns>
    public static long Level(RoleInfo role, int type, int id) => type == 2 && id == 1
        ? role.Game.RebirthLevel + role.Game.ExtraRebirthLevel
        : role.Game.Counters.GetValueOrDefault($"level-system:{type}:{id}");

    /// <summary>按固定客户端比较符计算门槛，空比较符表示大于等于。</summary>
    /// <param name="comparison">配置比较符。</param><param name="actual">实际值。</param>
    /// <param name="expected">门槛。</param><returns>比较结果；未知比较符不通过。</returns>
    public static bool Compare(string comparison, double actual, double expected) => comparison switch
    {
        "" or ">=" => actual >= expected, ">" => actual > expected, "<=" => actual <= expected,
        "<" => actual < expected, "=" or "==" => actual == expected, "!=" => actual != expected,
        _ => false
    };

    /// <summary>执行单项已恢复的条件，不把未知系统的零值解释为已完成。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定配置。</param>
    /// <param name="condition">单项条件。</param><returns>当前条件成立。</returns>
    private static bool Check(RoleInfo role, GameConfig config, JsonElement condition)
    {
        int type = Int(condition, "type"), id = Int(condition, "id"), required = Int(condition, "value");
        switch (type)
        {
            // FuncEnterCC使用Actor.level，包含已同步的额外等级；真实等级条件另用EnProp171。
            case 1: return ExpHelper.DisplayLevel(role) >= required;
            case 3: return role.PersonalOpenDay >= required;
            case 18: return EquippedRank(role, config, id) >= required;
            case 21:
            case 27:
                return condition.TryGetProperty("limit", out JsonElement limits) &&
                    limits.ValueKind == JsonValueKind.Array && limits.EnumerateArray().All(limit =>
                        limit.ValueKind == JsonValueKind.Null || Compare(Text(limit, "type"),
                            type == 21 ? Appearance(role, Int(limit, "id"), config) :
                                role.Game.Attributes.GetValueOrDefault(Int(limit, "id")),
                            Number(limit, "value")));
            case 28:
                return condition.TryGetProperty("dayRange", out JsonElement days) &&
                    days.ValueKind == JsonValueKind.Array && days.GetArrayLength() == 2 &&
                    role.PersonalOpenDay >= days[0].GetInt32() && role.PersonalOpenDay <= days[1].GetInt32();
            case 26:
                string[] clock = Text(condition, "timeRange").Split('-');
                TimeSpan now = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).TimeOfDay;
                return clock.Length == 2 && TimeSpan.TryParse(clock[0], out TimeSpan first) &&
                    TimeSpan.TryParse(clock[1], out TimeSpan last) && now > first && now <= last;
            case 40: return Level(role, Int(condition, "type2"), id) >= required;
            case 42:
            case 49:
                if (!condition.TryGetProperty("lvLimit", out JsonElement levels) ||
                    levels.ValueKind != JsonValueKind.Array || levels.GetArrayLength() == 0)
                    return false;
                IEnumerable<bool> matches = levels.EnumerateArray().Select(value => Compare(Text(value, "cmp"),
                    Level(role, Int(value, "type"), Int(value, "id")), Int(value, "lv")));
                return type == 42 ? matches.All(value => value) : matches.Any(value => value);
            case 44:
                // MapEnterCondData.tuJian按闭区间统计已激活记录；零级已激活，-1预览不计入。
                return condition.TryGetProperty("posList", out JsonElement atlasRange) &&
                    atlasRange.ValueKind == JsonValueKind.Array && atlasRange.GetArrayLength() == 2 &&
                    config.Table("TuJianConfig").EnumerateObject().Count(pair =>
                        int.TryParse(pair.Name, out int atlasId) &&
                        atlasId >= atlasRange[0].GetInt32() && atlasId <= atlasRange[1].GetInt32() &&
                        StrongerAtlasHelper.Level(role, atlasId) >= 0) >= required;
            case 45:
                if (!config.Table("EquipTypeSuitConfig").TryGetProperty(id.ToString(), out JsonElement suit) ||
                    !suit.TryGetProperty("range", out JsonElement positions))
                    return false;
                int[] slots = positions.EnumerateArray().Select(value => value.GetInt32()).ToArray();
                int upLevel = Int(condition, "upLv");
                return slots.Count(slot => EquippedRank(role, config, slot) > 0) >= required &&
                    (upLevel <= 0 || slots.Where(slot => EquippedRank(role, config, slot) > 0)
                        .All(slot => EquippedRank(role, config, slot) >= upLevel));
            case 48: return role.Game.Claims.Contains(TaskHelper.ChapterClaimKey(id, false));
            case 50: return Positions(condition).All(pos =>
                role.Game.Counters.GetValueOrDefault($"five-supreme:{pos}") >= Int(condition, "upLv"));
            case 51:
                long sphereId = role.Game.Counters.GetValueOrDefault("doom-sphere:id");
                return sphereId > id || sphereId == id &&
                    role.Game.Counters.GetValueOrDefault("doom-sphere:level") >= Int(condition, "upLv");
            case 52: return DressHelper.IsActive(role, id);
            case 54: return required == role.Job || required == role.Job * 100 + role.Game.SubJob;
            case 55:
                return role.Game.Currencies.FirstOrDefault(value => value.Type == id)?.Amount >= required;
            case 57: return role.Game.Counters.GetValueOrDefault("heaven-trial:level") >= required;
            case 60: return PrivilegeHelper.SpecialAttributes(role, config).GetValueOrDefault(id) >= required;
            case 65:
                return condition.TryGetProperty("range", out JsonElement range) && range.GetArrayLength() == 2 &&
                    Appearance(role, 165) >= range[0].GetInt32() && Appearance(role, 165) <= range[1].GetInt32();
            case 66: return MainlandHelper.IsPillarFinished(config, id);
            // 70=MapEnterCondType.ShouZuShenShi：客户端 ShouZuShenShiSys.curChapterId（S80/196 curlPool）>= value；
            // 本地未实现兽祖神试抽奖前章节默认1，按同一持久键读取以便与 S80/196 下发保持一致。
            case 70: return ShouZuShenShiChapter(role) >= required;
            case 67:
                return condition.TryGetProperty("openSysId", out JsonElement systems) &&
                    systems.EnumerateArray().All(value => role.Game.OpenSystems.Contains(value.GetInt32()));
            case 68:
                return TaskConfigCache.For(config).Achievements.TryGetValue(required, out TaskDefinition? task) &&
                    Int(task.Raw, "achievementId") == id &&
                    (role.Game.Claims.Contains(TaskHelper.ClaimKey(task)) ||
                        role.Game.Tasks.TryGetValue(task.Key, out TaskInfo? progress) && progress.State >= 1);
            case 71: return role.Game.Counters.GetValueOrDefault($"engraving:{id}:star") >= required;
            case 72: return role.Game.Counters.GetValueOrDefault($"engraving:{id}:zodiac") >= required;
            case 74:
                return Positions(condition).Count(pos => pos >= 0 &&
                    role.Game.Items.Any(item => item.EquipSlot == pos) && EquippedRank(role, config, pos) >=
                    Int(condition, "lowLv")) >= required;
            case 75: return AscensionHelper.TotalLevel(role) >= required;
            // 77=MapEnterCondType.Primordial：客户端 EquipTypeAttrSystem.getEquipByPos(id).item.itemConfig.quality >= value；
            // 用于祖灵图腾升阶/血祭条件 [[{id:150101,type:77,value:5}]]（刻印红色及以上魂印可升级）。
            case 77: return EquippedQuality(role, config, id) >= required;
            default: return false;
        }
    }

    /// <summary>兽祖神试当前章节持久键；与 S80/196 s2cBeastTrialInfo.curlPool 及客户端 ShouZuShenShiSys.curChapterId 对应。</summary>
    public const string BeastTrialChapterKey = "beast-trial:chapter";

    /// <summary>读取兽祖神试当前章节；未参与过兽祖神试时为第1章，不将缺失记录解释为已完成后续章节。</summary>
    /// <param name="role">权威角色。</param><returns>当前章节（至少1）。</returns>
    public static int ShouZuShenShiChapter(RoleInfo role) =>
        Math.Max(1, role.Game.Counters.GetValueOrDefault(BeastTrialChapterKey, 1));

    /// <summary>取得真实已穿戴物品品阶，背包持有不能冒充已穿戴。</summary>
    /// <param name="role">角色。</param><param name="config">物品配置。</param><param name="slot">准确装备槽。</param>
    /// <returns>当前品阶；未穿戴为零。</returns>
    public static int EquippedRank(RoleInfo role, GameConfig config, int slot)
    {
        ItemInfo? item = role.Game.Items.FirstOrDefault(value => value.EquipSlot == slot);
        return item is not null && config.Table("ItemConfig").TryGetProperty(item.ItemId.ToString(),
            out JsonElement entry) ? Int(entry, "itemRank") : 0;
    }

    /// <summary>取得真实已穿戴物品品质；背包持有不能冒充已穿戴，缺失品质视为零。</summary>
    /// <param name="role">角色。</param><param name="config">物品配置。</param><param name="slot">准确装备槽。</param>
    /// <returns>当前物品 ItemConfig.quality；未穿戴为零。</returns>
    public static int EquippedQuality(RoleInfo role, GameConfig config, int slot)
    {
        ItemInfo? item = role.Game.Items.FirstOrDefault(value => value.EquipSlot == slot);
        return item is not null && config.Table("ItemConfig").TryGetProperty(item.ItemId.ToString(),
            out JsonElement entry) ? Int(entry, "quality") : 0;
    }

    /// <summary>读取显式装备槽列表，缺失或空列表不能形成全部满足的空真值。</summary>
    /// <param name="condition">条件配置。</param><returns>准确槽位列表；缺失时为不可能槽位。</returns>
    private static int[] Positions(JsonElement condition) =>
        condition.TryGetProperty("posList", out JsonElement list) &&
        list.ValueKind == JsonValueKind.Array && list.GetArrayLength() > 0
            ? list.EnumerateArray().Select(value => value.GetInt32()).ToArray() : [-1];

    /// <summary>读取可选整数。</summary><param name="node">对象。</param><param name="name">字段。</param>
    /// <returns>整数或零。</returns>
    private static int Int(JsonElement node, string name) => TaskConfigCache.Int(node, name);

    /// <summary>读取可选数值。</summary><param name="node">对象。</param><param name="name">字段。</param>
    /// <returns>数值或零。</returns>
    private static double Number(JsonElement node, string name) => node.TryGetProperty(name, out JsonElement value)
        && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : 0;

    /// <summary>读取可选比较文本。</summary><param name="node">对象。</param><param name="name">字段。</param>
    /// <returns>比较符或空文本。</returns>
    private static string Text(JsonElement node, string name) => node.TryGetProperty(name, out JsonElement value)
        && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
}
