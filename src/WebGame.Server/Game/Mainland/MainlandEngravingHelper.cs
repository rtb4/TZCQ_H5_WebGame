using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WebGame.Server;

/// <summary>装备和生肖刻印的已继承、待继承事实；属性及条件始终读取已继承部分。</summary>
internal static class MainlandEngravingHelper
{
    /// <summary>消耗服务端核实的原料或精确替代组，按配置权重生成待继承结果。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="position">部位。</param><param name="supplements">客户端选择，不能决定实际成本。</param>
    public static void Roll(RoleInfo role, GameConfig config, int position, IReadOnlyList<RewardInfo> supplements)
    {
        JsonElement row = RequireSlot(role, config, position);
        List<RewardInfo> costs = RewardHelper.Read(row.GetProperty("cost")).ToList();
        // 原客户端发送完整calcSupplementCost结果，普通成本和金币也在请求中，不能只按替代项解析。
        if (supplements.Count != 0 && supplements.Count != costs.Count)
            throw new GameplayException("刻印成本列表不完整。");
        for (int index = 0; index < supplements.Count; index++)
        {
            RewardInfo selected = supplements[index], original = costs[index];
            if (selected == original) continue;
            if (selected.Count <= 0 || !row.TryGetProperty("supplement", out JsonElement groups) ||
                !groups.TryGetProperty(original.Id.ToString(), out JsonElement amounts) ||
                !amounts.TryGetProperty(selected.Count.ToString(), out JsonElement ids) ||
                !ids.EnumerateArray().Any(id => id.GetInt32() == selected.Id))
                throw new GameplayException("刻印替代材料无效。");
            int expectedType = config.Table("MoneyConfig").TryGetProperty(selected.Id.ToString(), out _) ? 0 : 1;
            if (selected.Type != expectedType)
                throw new GameplayException("刻印替代材料类型与固定配置不一致。");
            costs[index] = selected;
        }
        RewardHelper.Consume(role, config, costs);
        int group = Int(row, "grpId"), perfect;
        if (group == 2)
        {
            int highest = role.Game.Counters.GetValueOrDefault($"engraving:{position}:highest");
            int minimum = highest >= 16 ? 16 : highest >= 11 ? 11 : highest >= 6 ? 6 : 1;
            // 本地规则：客户端未包含档位概率，保底内均匀选星；属性与特效仍按真实JSON权重。
            perfect = 1100 + position * 100 + Random.Shared.Next(minimum, 21);
        }
        else
        {
            int band = position <= 138 ? 10 : position <= 142 ? 20 : position <= 144 ? 30 : 40;
            perfect = band + Random.Shared.Next(1, 11);
        }
        int attr = Weighted(config.Table("EquipEngravingAttrConfig").GetProperty(perfect.ToString()));
        int skill = Weighted(config.Table("EquipEngravingSkillConfig").GetProperty(perfect.ToString()));
        role.Game.Counters[$"engraving:{position}:rand:perfect"] = perfect;
        role.Game.Counters[$"engraving:{position}:rand:attr"] = attr;
        role.Game.Counters[$"engraving:{position}:rand:skill"] = skill;
    }

    /// <summary>继承准确待选结果并更新保底，不能在随机预览阶段提前获得属性和任务进度。</summary>
    /// <param name="role">候选。</param><param name="config">配置。</param><param name="position">部位。</param>
    public static void Replace(RoleInfo role, GameConfig config, int position)
    {
        JsonElement row = RequireSlot(role, config, position);
        int perfect = Get(role, position, "perfect", true);
        if (perfect == 0) throw new GameplayException("该部位没有可继承的刻印。");
        foreach (string field in new[] { "perfect", "attr", "skill" })
            role.Game.Counters[$"engraving:{position}:{field}"] = Get(role, position, field, true);
        int stars = Measure(role, config, position, "showStar");
        role.Game.Counters[$"engraving:{position}:star"] = stars;
        role.Game.Counters[$"engraving:{position}:zodiac"] = Measure(role, config, position, "showPre");
        if (Int(row, "grpId") == 2)
            role.Game.Counters[$"engraving:{position}:highest"] = Math.Max(stars,
                role.Game.Counters.GetValueOrDefault($"engraving:{position}:highest"));
        Clear(role, position);
    }

    /// <summary>关闭窗口取消所有未继承结果，已经支付的刻印成本不返还。</summary>
    /// <param name="role">候选。</param><param name="config">准确部位配置。</param>
    public static void Cancel(RoleInfo role, GameConfig config)
    {
        foreach (JsonProperty slot in config.Table("EquipEngravingBaseConfig").EnumerateObject())
            Clear(role, int.Parse(slot.Name, CultureInfo.InvariantCulture));
    }

    /// <summary>为协议和面板恢复已保存刻印的固定属性，数值来源为UI预览范围。</summary>
    /// <param name="role">角色。</param><param name="config">配置。</param><param name="position">位置。</param>
    /// <param name="pending">是否只展示待继承结果。</param><returns>独立固定属性。</returns>
    public static IEnumerable<KeyValuePair<int, double>> FixedAttributes(RoleInfo role, GameConfig config,
        int position, bool pending = false)
    {
        int perfect = Get(role, position, "perfect", pending), attr = Get(role, position, "attr", pending);
        if (perfect <= 0 || attr <= 0) yield break;
        JsonElement row = config.Table("EquipEngravingAttrConfig").GetProperty(perfect.ToString()).GetProperty(attr.ToString());
        int attack = role.Job == 1 ? 16 : role.Job == 2 ? 17 : 18;
        if (position >= 135)
        {
            yield return new(attack, 300000 + Math.Truncate(105000d * Int(row, "showPre") / 10000));
            yield break;
        }
        int star = Int(row, "showStar");
        double factor = (position is 0 or 2 ? 2 : 1);
        // 本地规则：UI仅给一至二十星的固定值边界，区间内部按星数线性插值。
        yield return new(attack, Math.Truncate((27000 + 1323000d * (star - 1) / 19) * factor));
        yield return new(21, Math.Truncate((13500 + 661500d * (star - 1) / 19) * factor));
        yield return new(2, Math.Truncate((1350000 + 66150000d * (star - 1) / 19) * factor));
    }

    /// <summary>汇总当前穿戴部位已继承属性与UI明确的百分比效果，待继承预览不参与。</summary>
    /// <param name="role">角色。</param><param name="config">配置。</param><returns>装备道具层独立来源。</returns>
    public static IEnumerable<KeyValuePair<int, double>> Attributes(RoleInfo role, GameConfig config)
    {
        foreach (int position in ActivePositions(role, config))
        {
            foreach (var attr in FixedAttributes(role, config, position)) yield return attr;
            string text = SkillText(role, config, position);
            double value = Percent(text) * 100;
            int type = text.Contains("基础攻击") ? role.Job == 1 ? 55 : role.Job == 2 ? 56 : 57 :
                text.Contains("基础防御") ? 60 : text.Contains("基础生命") ? 54 :
                text.Contains("怪物爆率") ? 70 : text.Contains("暴击加成") ? 79 :
                text.Contains("暴击抵抗") ? 80 : text.Contains("对怪增伤") ? 91 :
                text.Contains("受怪减伤") ? 92 : text.Contains("势如破竹") ? 93 :
                text.Contains("固若金汤") || text.Contains("伤害减免") ? 94 :
                text.Contains("移花接木") || text.Contains("麻痹抵抗") ? 136 : 0;
            if (type != 0 && value > 0) yield return new(type, value);
        }
    }

    /// <summary>仅授予当前实穿部位的显式技能配置，卸装后自动从统一技能池移除。</summary>
    /// <param name="role">角色。</param><param name="config">配置。</param><returns>真实技能号。</returns>
    public static IEnumerable<int> SkillIds(RoleInfo role, GameConfig config)
    {
        foreach (int position in ActivePositions(role, config))
            foreach (int skillId in SkillIds(role, config, position)) yield return skillId;
    }

    /// <summary>读取一个实穿部位已继承的刻印技能；空槽和未继承结果不授予技能。</summary>
    /// <param name="role">穿戴事实。</param><param name="config">固定配置。</param>
    /// <param name="position">真实装备部位。</param><returns>该部位授予的真实技能号。</returns>
    public static IEnumerable<int> SkillIds(RoleInfo role, GameConfig config, int position)
    {
        if (Get(role, position, "perfect") <= 0 ||
            !config.Table("EquipEngravingBaseConfig").TryGetProperty(position.ToString(), out _) ||
            !role.Game.Items.Any(item => item.EquipSlot == position && item.Count == 1))
            yield break;
        JsonElement row = SkillRow(role, config, position);
        if (row.ValueKind == JsonValueKind.Object && row.TryGetProperty("skill", out JsonElement skills))
            foreach (JsonElement skill in skills.EnumerateArray()) yield return skill.GetInt32();
    }

    /// <summary>按实穿部位及物品实例绑定刻印技能来源，卸装前可精确收集本件装备授予的技能。</summary>
    /// <param name="role">卸装前的穿戴事实。</param><param name="config">固定配置。</param>
    /// <param name="position">装备部位。</param><param name="itemUid">真实穿戴物品的唯一标识。</param>
    /// <returns>仅该穿戴实例有效时返回刻印技能。</returns>
    public static IEnumerable<int> SkillIds(RoleInfo role, GameConfig config, int position, long itemUid)
    {
        // 不能把已卸下的旧UID绑定到后来穿上同一部位的新装备。
        if (!role.Game.Items.Any(item => item.Uid == itemUid && item.EquipSlot == position && item.Count == 1))
            yield break;
        foreach (int skillId in SkillIds(role, config, position)) yield return skillId;
    }

    /// <summary>等级提升Buff只取已继承且当前穿戴生肖中的最高级，不写入真实经验等级。</summary>
    /// <param name="role">角色。</param><param name="config">配置。</param><returns>显示等级附加。</returns>
    public static int ExtraLevels(RoleInfo role, GameConfig config) => ActivePositions(role, config)
        .Select(position => SkillText(role, config, position)).Where(text => text.Contains("等级提升"))
        .Select(text => Regex.Match(text, @"人物等级提升(\d+)级"))
        .Where(match => match.Success).Select(match => int.Parse(match.Groups[1].Value,
            CultureInfo.InvariantCulture)).DefaultIfEmpty().Max();

    /// <summary>按UI读取生肖回收元宝加成，不用于放大其他货币。</summary>
    /// <param name="role">角色。</param><param name="config">配置。</param><returns>万分比加成。</returns>
    public static int RecyclingBonus(RoleInfo role, GameConfig config) => (int)(ActivePositions(role, config)
        .Select(position => SkillText(role, config, position)).Where(text => text.Contains("回收加成"))
        .Sum(Percent) * 100);

    /// <summary>按已继承金身禁断文案计算触发概率，实际禁用由战斗入口处理。</summary>
    /// <param name="role">角色。</param><param name="config">配置。</param><returns>万分比概率。</returns>
    public static int KillGoldenRate(RoleInfo role, GameConfig config) => (int)(ActivePositions(role, config)
        .Select(position => SkillText(role, config, position)).Where(text => text.Contains("金身禁断"))
        .Sum(Percent) * 100);

    /// <summary>读取已继承或待继承的原始索引。</summary><param name="role">角色。</param>
    /// <param name="position">部位。</param><param name="field">字段。</param><param name="pending">预览。</param>
    /// <returns>索引或零。</returns>
    public static int Get(RoleInfo role, int position, string field, bool pending = false) =>
        role.Game.Counters.GetValueOrDefault($"engraving:{position}:{(pending ? "rand:" : "")}{field}");

    /// <summary>将已继承属性和特效两部分展示量相加，供统一任务条件使用。</summary>
    /// <param name="role">角色。</param><param name="config">配置。</param><param name="position">位置。</param>
    /// <param name="field">showStar或showPre。</param><returns>客户端相同量纲。</returns>
    private static int Measure(RoleInfo role, GameConfig config, int position, string field)
    {
        int perfect = Get(role, position, "perfect"), attr = Get(role, position, "attr");
        JsonElement attribute = config.Table("EquipEngravingAttrConfig").GetProperty(perfect.ToString())
            .GetProperty(attr.ToString());
        return Int(attribute, field) + Int(SkillRow(role, config, position), field);
    }

    /// <summary>实穿条件过滤所有属性、特殊能力和技能来源，卸装不删除已经继承的刻印。</summary>
    /// <param name="role">角色。</param><param name="config">配置。</param><returns>有效已刻印位置。</returns>
    private static IEnumerable<int> ActivePositions(RoleInfo role, GameConfig config) =>
        config.Table("EquipEngravingBaseConfig").EnumerateObject().Select(row => int.Parse(row.Name,
            CultureInfo.InvariantCulture)).Where(position => Get(role, position, "perfect") > 0 &&
            role.Game.Items.Any(item => item.EquipSlot == position));

    /// <summary>取得当前继承的特效配置，空索引返回未定义。</summary><param name="role">角色。</param>
    /// <param name="config">配置。</param><param name="position">部位。</param><returns>特效行。</returns>
    private static JsonElement SkillRow(RoleInfo role, GameConfig config, int position) =>
        config.Table("EquipEngravingSkillConfig").TryGetProperty(Get(role, position, "perfect").ToString(),
            out JsonElement branch) && branch.TryGetProperty(Get(role, position, "skill").ToString(),
            out JsonElement row) ? row : default;

    /// <summary>UI特效描述本身是数值依据，不按相似技能名绑定未知效果号。</summary><param name="role">角色。</param>
    /// <param name="config">配置。</param><param name="position">位置。</param><returns>当前特效原文。</returns>
    private static string SkillText(RoleInfo role, GameConfig config, int position)
    {
        JsonElement row = SkillRow(role, config, position);
        return row.ValueKind == JsonValueKind.Object && row.TryGetProperty("skillName", out JsonElement text)
            ? text.GetString() ?? "" : "";
    }

    /// <summary>从固定UI说明读取唯一百分数字。</summary><param name="text">固定说明。</param>
    /// <returns>百分数或零。</returns>
    private static double Percent(string text)
    {
        Match match = Regex.Match(text, @"(\d+(?:\.\d+)?)%");
        return match.Success ? double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
    }

    /// <summary>验证玩法开放、部位及真实穿戴品阶，客户端不能借空位置生成属性。</summary>
    /// <param name="role">角色。</param><param name="config">配置。</param><param name="position">位置。</param>
    /// <returns>准确配置行。</returns>
    private static JsonElement RequireSlot(RoleInfo role, GameConfig config, int position)
    {
        if (!config.Table("EquipEngravingBaseConfig").TryGetProperty(position.ToString(), out JsonElement row))
            throw new GameplayException("刻印部位无效。");
        if (!role.Game.OpenSystems.Contains(Int(row, "grpId") == 1 ? 700 : 714))
            throw new GameplayException("刻印系统尚未开放。");
        ItemInfo? item = role.Game.Items.SingleOrDefault(value => value.EquipSlot == position);
        if (item is null || Int(BagHelper.ItemConfig(config, item.ItemId), "itemRank") < Int(row, "levelLimit"))
            throw new GameplayException("请先穿戴符合品阶的装备。");
        return row;
    }

    /// <summary>按正权重抽选配置实际索引，零权重档不会被误抽到。</summary><param name="rows">索引表。</param>
    /// <returns>准确index。</returns>
    private static int Weighted(JsonElement rows)
    {
        int total = rows.EnumerateObject().Sum(row => Math.Max(0, Int(row.Value, "weight")));
        if (total <= 0) throw new GameplayException("刻印权重配置无效。");
        int value = Random.Shared.Next(total);
        foreach (JsonProperty row in rows.EnumerateObject())
        {
            value -= Math.Max(0, Int(row.Value, "weight"));
            if (value < 0) return int.Parse(row.Name, CultureInfo.InvariantCulture);
        }
        throw new InvalidDataException("刻印权重未覆盖抽取值。");
    }

    /// <summary>只清理该部位尚未继承的三个索引。</summary><param name="role">候选。</param>
    /// <param name="position">位置。</param>
    private static void Clear(RoleInfo role, int position)
    {
        foreach (string field in new[] { "perfect", "attr", "skill" })
            role.Game.Counters.Remove($"engraving:{position}:rand:{field}");
    }

    /// <summary>读取可选整数属性。</summary><param name="row">配置行。</param><param name="field">字段。</param>
    /// <returns>存在时整数，否则零。</returns>
    private static int Int(JsonElement row, string field) => row.ValueKind == JsonValueKind.Object
        ? TaskConfigCache.Int(row, field) : 0;
}
