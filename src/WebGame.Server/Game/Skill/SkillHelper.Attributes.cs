using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WebGame.Server;

/// <summary>技能属性来源和已核实职业分支的神话学习；输出持久事实的来源值，不覆写最终面板。</summary>
internal static partial class SkillHelper
{
    private static readonly Regex Markup = new(@"\|C:[^&|]*&T:", RegexOptions.CultureInvariant);
    private static readonly Regex GodAttack = new(
        @"攻\s*魔\s*道\s*[：:]\s*(?<min>\d+)\s*[-－]\s*(?<max>\d+)", RegexOptions.CultureInvariant);
    private static readonly Regex GodDefense = new(
        @"双\s*防\s*[：:]\s*(?<min>\d+)\s*[-－]\s*(?<max>\d+)", RegexOptions.CultureInvariant);
    private static readonly Regex GodHealth = new(
        @"生\s*命\s*[：:]\s*(?<value>\d+)", RegexOptions.CultureInvariant);

    /// <summary>按真实C2/47学习准确职业分支神话，依据当前技能的godcost扣书。</summary>
    /// <param name="role">未提交的角色深快照。</param><param name="config">固定客户端配置。</param>
    /// <param name="roleId">主角色零。</param><param name="index">已经学习且达到当前配置最高等级的技能位置。</param>
    /// <exception cref="GameplayException">未学习、已神话、未满级或明确属性来源无效时保留物品。</exception>
    public static void LearnGod(RoleInfo role, GameConfig config, int roleId, int index)
    {
        if (roleId != 0 || role.Job is < 1 or > 3 ||
            !role.Game.Skills.TryGetValue(index, out RoleSkillInfo? current) || current.Level <= 0)
            throw new GameplayException("需要先学习当前职业技能，神话秘籍已保留。");
        if (current.IsGod != 0)
            throw new GameplayException("该技能已经神话，秘籍已保留。");
        if (TryLevelConfig(config, index, checked(current.Level + 1), role.Job, role.Game.SubJob, out _))
            throw new GameplayException("请先将该技能学习到当前最高等级，神话秘籍已保留。");
        JsonElement entry = LevelConfig(config, index, 1, role.Job, role.Game.SubJob);
        CheckConditions(role, config, entry);
        RewardInfo cost = ReadBookCost(entry, "godcost");
        JsonElement book = BagHelper.ItemConfig(config, cost.Id);
        CheckConditions(role, config, book);
        // 先校验明确属性来源再扣准确成本；没有永久属性的神话仍可学习，不编造补充值。
        _ = ReadGodAttributes(entry, book, role.Job);
        RewardHelper.Consume(role, config, [cost]);
        current.IsGod = 1;
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("item-use", cost.Id, cost.Count, role.MapId));
    }

    /// <summary>按技能索引和配置顺序重建属性来源，保留百分比的逐来源结算边界。</summary>
    /// <param name="role">当前候选或读档角色，不修改该对象。</param><param name="config">固定配置缓存。</param>
    /// <returns>稳定排列的来源项；同类百分比不提前相加，综合属性保留原始编号。</returns>
    public static KeyValuePair<int, double>[] GetAttributes(RoleInfo role, GameConfig config)
    {
        List<KeyValuePair<int, double>> attributes = [];
        foreach (RoleSkillInfo skill in role.Game.Skills.Values.OrderBy(value => value.Index))
        {
            if (skill.Level <= 0)
                continue;
            JsonElement entry = LevelConfig(config, skill.Index, skill.Level, role.Job, role.Game.SubJob);
            List<KeyValuePair<int, double>> current = [];
            if (entry.TryGetProperty("attr", out JsonElement source))
                current.AddRange(ReadAttributes(source, role.Job));
            if (skill.IsGod > 0)
            {
                JsonElement first = LevelConfig(config, skill.Index, 1, role.Job, role.Game.SubJob);
                RewardInfo cost = ReadBookCost(first, "godcost");
                current.AddRange(ReadGodAttributes(first, BagHelper.ItemConfig(config, cost.Id), role.Job));
            }
            // 当前技能UI的永久数值优先；只替换本技能来源，不影响装备、其他技能和独立倍率。
            attributes.AddRange(SkillPermanentAttributeHelper.Apply(entry, skill.IsGod > 0, current));
        }
        attributes.AddRange(SponsorHelper.SkillAttributes(role, config));
        return attributes.ToArray();
    }

    /// <summary>读取当前职业及通用属性并合并，与客户端getAttrWithRoleId的两个来源相同。</summary>
    /// <param name="source">按职业编号组织的属性数组。</param><param name="job">当前职业。</param>
    /// <returns>独立来源行，不解释百分比的作用目标。</returns>
    private static KeyValuePair<int, double>[] ReadAttributes(JsonElement source, int job)
    {
        if (source.ValueKind != JsonValueKind.Object)
            throw new GameplayException("技能属性结构不完整，操作已保留。");
        List<KeyValuePair<int, double>> values = [];
        foreach (string key in new[] { "0", job.ToString(CultureInfo.InvariantCulture) }.Distinct())
        {
            if (!source.TryGetProperty(key, out JsonElement array))
                continue;
            if (array.ValueKind != JsonValueKind.Array)
                throw new GameplayException("技能职业属性结构不正确，操作已保留。");
            foreach (JsonElement value in array.EnumerateArray())
            {
                if (value.ValueKind != JsonValueKind.Object ||
                    value.EnumerateObject().Any(field => field.Name is not ("type" or "value")) ||
                    !value.TryGetProperty("type", out JsonElement type) || !type.TryGetInt32(out int id) || id <= 1 ||
                    !value.TryGetProperty("value", out JsonElement number) || !number.TryGetDouble(out double amount) ||
                    !double.IsFinite(amount) || amount < 0 || amount != Math.Truncate(amount))
                    throw new GameplayException("技能包含尚未恢复的属性条目，操作已保留。");
                values.Add(new KeyValuePair<int, double>(id, amount));
            }
        }
        return values.ToArray();
    }

    /// <summary>按准确秘籍重建神话属性；书中明确数值覆盖同源配置，未描述属性仍保留结构化来源。</summary>
    /// <param name="entry">当前职业的一级技能配置。</param><param name="book">godcost反查的准确秘籍。</param>
    /// <param name="job">当前职业。</param>
    /// <returns>独立神话来源；没有配置或说明数值时允许为空，生命不采用原服最终差分。</returns>
    /// <exception cref="GameplayException">职业、秘籍身份或明确属性数值无法准确核对时拒绝学习和重算。</exception>
    private static KeyValuePair<int, double>[] ReadGodAttributes(JsonElement entry, JsonElement book, int job)
    {
        if (entry.GetProperty("job").GetInt32() != job ||
            ReadBookCost(entry, "godcost").Id != book.GetProperty("id").GetInt32() ||
            book.TryGetProperty("useType", out JsonElement type) && type.GetInt32() != 86)
            throw new GameplayException("该神话秘籍的职业分支尚未接通，物品已保留。");
        List<KeyValuePair<int, double>> result = [];
        if (entry.TryGetProperty("godAttr", out JsonElement configured))
            result.AddRange(ReadAttributes(configured, job));
        if (book.TryGetProperty("attrs", out JsonElement bookAttributes))
        {
            KeyValuePair<int, double>[] raw = ReadAttributes(bookAttributes, job);
            int[] expected = [54, 55, 56, 57, 58, 59];
            // 相同六项倍率与综合三攻、双防等价，归并后才能覆盖同一本书的配置来源。
            if (raw.Length == expected.Length && raw.Select(pair => pair.Key).Order().SequenceEqual(expected) &&
                raw.Select(pair => pair.Value).Distinct().Count() == 1)
                raw = [new(181, raw[0].Value), new(60, raw[0].Value), new(54, raw[0].Value)];
            foreach (IGrouping<int, KeyValuePair<int, double>> group in raw.GroupBy(pair => pair.Key))
            {
                RemoveGodAttributeSource(result, group.Key);
                result.AddRange(group);
            }
        }
        string description = book.TryGetProperty("desc", out JsonElement rawDescription) &&
            rawDescription.ValueKind == JsonValueKind.String
            ? Markup.Replace(rawDescription.GetString() ?? "", "").Replace("|", "", StringComparison.Ordinal)
            : "";
        // 只读取书中标明的神话属性区，技能效果或泛称生命的文案不作为永久面板。
        int heading = description.IndexOf("[神话属性]", StringComparison.Ordinal);
        if (heading < 0)
            return result.ToArray();
        description = description[(heading + "[神话属性]".Length)..];
        MatchCollection attacks = GodAttack.Matches(description), defenses = GodDefense.Matches(description),
            health = GodHealth.Matches(description);
        if (attacks.Count > 1 || defenses.Count > 1 || health.Count > 1)
            throw new GameplayException("神话秘籍说明包含重复属性，物品已保留。");
        if (attacks.Count == 1)
        {
            long minimum = ReadPositive(attacks[0], "min"), maximum = ReadPositive(attacks[0], "max");
            if (minimum > maximum)
                throw new GameplayException("神话秘籍三攻上下限错误，物品已保留。");
            RemoveGodAttributeSource(result, 179);
            RemoveGodAttributeSource(result, 180);
            result.Add(new(179, minimum));
            result.Add(new(180, maximum));
        }
        if (defenses.Count == 1)
        {
            long minimum = ReadPositive(defenses[0], "min"), maximum = ReadPositive(defenses[0], "max");
            if (minimum > maximum)
                throw new GameplayException("神话秘籍双防上下限错误，物品已保留。");
            RemoveGodAttributeSource(result, 14);
            RemoveGodAttributeSource(result, 15);
            result.Add(new(14, minimum));
            result.Add(new(15, maximum));
        }
        if (health.Count == 1)
        {
            RemoveGodAttributeSource(result, 2);
            result.Add(new(2, ReadPositive(health[0], "value")));
        }
        return result.ToArray();
    }

    /// <summary>覆盖同一神话来源时移除等价单项与综合属性，避免书中数值和配置重复结算。</summary>
    /// <param name="attributes">仅含当前神话来源的候选属性。</param><param name="type">即将写入的原始编号。</param>
    private static void RemoveGodAttributeSource(List<KeyValuePair<int, double>> attributes, int type)
    {
        int[] covered = type switch
        {
            179 => [179, 4, 6, 8],
            180 => [180, 5, 7, 9],
            14 => [14, 10, 12],
            15 => [15, 11, 13],
            181 => [181, 55, 56, 57],
            60 => [60, 58, 59],
            _ => [type]
        };
        attributes.RemoveAll(pair => covered.Contains(pair.Key));
    }

    /// <summary>从已经唯一匹配的说明字段读取正整数，防止符号、范围或精度错误。</summary>
    /// <param name="match">严格的属性说明匹配。</param><param name="group">命名数字组。</param>
    /// <returns>可精确表示且适用于当前角色数值范围的正整数。</returns>
    private static long ReadPositive(Match match, string group)
    {
        if (!long.TryParse(match.Groups[group].Value, NumberStyles.None, CultureInfo.InvariantCulture,
                out long amount) || amount <= 0 || amount > int.MaxValue)
            throw new GameplayException("技能说明中的属性数值无效，操作已保留。");
        return amount;
    }

}
