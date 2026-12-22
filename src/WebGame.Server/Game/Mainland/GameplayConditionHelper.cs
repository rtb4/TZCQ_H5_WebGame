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

    /// <summary>判断条件组是否全部由已恢复的条件类型构成，未知类型不能被当成“已满足”。</summary>
    /// <param name="conditions">固定客户端条件组。</param><returns>任意一项类型未知时为false。</returns>
    public static bool TypesKnown(JsonElement conditions)
    {
        if (conditions.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            return true;
        if (conditions.ValueKind == JsonValueKind.Array)
            return conditions.EnumerateArray().All(TypesKnown);
        return conditions.ValueKind == JsonValueKind.Object && KnownTypes.Contains(Int(conditions, "type"));
    }

    /// <summary>与Check分支一一对应的已恢复MapEnterCondType集合。</summary>
    private static readonly HashSet<int> KnownTypes =
        [1, 3, 17, 18, 21, 26, 27, 28, 40, 42, 44, 45, 48, 49, 50, 51, 52, 53, 54, 55, 57, 60, 65, 66, 67, 68, 71, 72, 74, 75];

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
        // EnProp47=斗笠、48=盾牌，与EquipTypeConfig中的槽位14/13一致。
        // 旧实现把47错连到盾牌槽13，导致佩戴高阶斗笠仍被判为未达淬炼门槛。
        47 => config is null ? 0 : EquippedRank(role, config, 14),
        48 => config is null ? 0 : EquippedRank(role, config, 13),
        // 终极吞噬(154)四个分支按部位读取已穿戴品阶：50治疗宝珠120、51战鼓118、
        // 52复活戒指117、53麻痹戒指119；缺一项会让对应分支永远报"条件尚未支持"。
        50 => config is null ? 0 : EquippedRank(role, config, 120),
        51 => config is null ? 0 : EquippedRank(role, config, 118),
        52 => config is null ? 0 : EquippedRank(role, config, 117),
        53 => config is null ? 0 : EquippedRank(role, config, 119),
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
            // MapEnterCondType.openDay 在客户端读 GameServer.openDayAddOne（全服开服天数），
            // 不是角色个人建角天数。旧实现按 PersonalOpenDay 判定，新建角色只有 1~2 天，
            // 觉醒试炼/进阶(400057 燃火神殿、400060 炼魂堂、400063 熔岩之地)等
            // cond=[{type:3,value:3}] 的任务与地图全被挡下，实机就是“能进图打怪但进度永远 0/2000”。
            // 只改读 ServerOpenDay 仍不够：本服 OpenTime 是 2026-12-21，今天开服第 2 天，
            // openDay3 的任务照样不分配，任务停在 0/2000 且点“前往”进图也不计数。
            // 与 CompoundHelper 的 day 判定同口径：全部开放模式(OpenAllSystems=1)下不再按开服天数设卡。
            case 3: return config.OpenAllSystems || config.ServerOpenDay >= required;
            // MapEnterCondType.fury(17)：客户端读取主角色EnProp137，与已购狂暴档位比较。
            // 用大于等于保证高等级已激活的角色仍能进入只要求低档位的地图。
            case 17: return FuryHelper.Level(role) >= required;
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
                if (!config.TryEntry("EquipTypeSuitConfig", id, out JsonElement suit) ||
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
            // MapEnterCondType.passPrivilege：客户端遍历RechargeWelfareGiftConfig任一档getCnt>0，
            // 对应"解锁通关特权或达到7大陆"的第二条进入路径与无限传送等特权入口。
            case 53: return WelfareGiftHelper.Bought(role);
            case 54: return required == role.Job || required == role.Job * 100 + role.Game.SubJob;
            case 55:
                // 与客户端Currency.get一致：灵符33含流通灵符2、元宝1含流通元宝3。
                return RewardHelper.Available(role, config, id) >= required;
            case 57: return role.Game.Counters.GetValueOrDefault("heaven-trial:level") >= required;
            case 60: return PrivilegeHelper.SpecialAttributes(role, config).GetValueOrDefault(id) >= required;
            case 65:
                return condition.TryGetProperty("range", out JsonElement range) && range.GetArrayLength() == 2 &&
                    Appearance(role, 165) >= range[0].GetInt32() && Appearance(role, 165) <= range[1].GetInt32();
            case 66: return MainlandHelper.IsPillarFinished(config, id);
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
            default: return false;
        }
    }

    /// <summary>取得真实已穿戴物品品阶，背包持有不能冒充已穿戴。</summary>
    /// <param name="role">角色。</param><param name="config">物品配置。</param><param name="slot">准确装备槽。</param>
    /// <returns>当前品阶；未穿戴为零。</returns>
    public static int EquippedRank(RoleInfo role, GameConfig config, int slot)
    {
        ItemInfo? item = role.Game.Items.FirstOrDefault(value => value.EquipSlot == slot);
        return item is not null && config.TryEntry("ItemConfig", item.ItemId,
            out JsonElement entry) ? Int(entry, "itemRank") : 0;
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
