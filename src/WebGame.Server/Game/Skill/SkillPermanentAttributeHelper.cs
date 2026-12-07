using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WebGame.Server;

/// <summary>以当前技能界面的永久说明修正同一技能来源，不把临时攻击和召唤继承计入面板。</summary>
internal static class SkillPermanentAttributeHelper
{
    private static readonly Regex Markup = new(@"\|C:[^&|]*&T:", RegexOptions.CultureInvariant);
    private static readonly Regex Permanent = new(
        @"角色附加[：:]\s*永久(?:提高|提升)(?<value>\d+(?:\.\d+)?)(?<percent>%?)(?<name>攻魔道|生命|切割|PK增伤|PK减伤)",
        RegexOptions.CultureInvariant);
    private static readonly Regex PermanentPrefix = new(
        @"角色附加[：:]\s*永久", RegexOptions.CultureInvariant);

    /// <summary>用当前普通或神话说明替换该技能的同类来源，其他结构化属性保持各自独立。</summary>
    /// <param name="entry">准确槽位、等级、职业及分支配置，不读取其他分支。</param>
    /// <param name="isGod">是否采用当前神话说明；没有神话说明时仍保留普通永久来源。</param>
    /// <param name="attributes">仅属于该技能的普通与神话结构化来源，原列表不被修改。</param>
    /// <returns>已完成同源去重的永久属性；百分比单位为万分比。</returns>
    /// <exception cref="InvalidDataException">明确永久说明含未识别属性或重复冲突时拒绝不完整重算。</exception>
    public static KeyValuePair<int, double>[] Apply(JsonElement entry, bool isGod,
        IEnumerable<KeyValuePair<int, double>> attributes)
    {
        string description = Description(entry, "skillDesc");
        if (isGod && entry.TryGetProperty("godDesc", out JsonElement god) &&
            god.ValueKind == JsonValueKind.String &&
            PermanentPrefix.IsMatch(Markup.Replace(god.GetString() ?? "", "")))
            description = god.GetString()!;
        description = Markup.Replace(description, "").Replace("|", "", StringComparison.Ordinal);
        MatchCollection matches = Permanent.Matches(description);
        if (matches.Count != PermanentPrefix.Matches(description).Count)
            throw new InvalidDataException("技能永久属性说明包含尚未识别的条目。");
        List<KeyValuePair<int, double>> result = [.. attributes];
        Dictionary<int, double> described = [];
        foreach (Match match in matches)
        {
            double value = double.Parse(match.Groups["value"].Value, CultureInfo.InvariantCulture);
            bool percentage = match.Groups["percent"].Success && match.Groups["percent"].Value == "%";
            if (!double.IsFinite(value) || value < 0)
                throw new InvalidDataException("技能永久属性说明数值无效。");
            // UI百分比只转换单位，最后仍由RoleAttrHelper按全部固定来源独立计算。
            if (percentage)
                value *= 100;
            foreach (int type in AttributeTypes(match.Groups["name"].Value, percentage))
            {
                if (!described.TryAdd(type, value))
                    throw new InvalidDataException("同一技能的永久属性说明重复，不能推断应累加还是替换。");
            }
        }
        foreach ((int type, double value) in described)
        {
            // UI来源覆盖同一技能的结构化同类属性，不能普通、神话或综合与单项重复叠加。
            HashSet<int> covered = CoveredTypes(type);
            result.RemoveAll(pair => covered.Contains(pair.Key));
            result.Add(new(type, value));
        }
        return result.ToArray();
    }

    /// <summary>读取可选说明，不将进化或觉醒预览当作普通学习事实。</summary>
    /// <param name="entry">当前技能配置。</param><param name="field">普通或神话说明字段。</param>
    /// <returns>配置文本；未配置时为空。</returns>
    private static string Description(JsonElement entry, string field) =>
        entry.TryGetProperty(field, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? "" : "";

    /// <summary>将明确的永久UI属性映射为项目已有的原始属性号。</summary>
    /// <param name="name">UI属性名称。</param><param name="percentage">是否为百分比。</param>
    /// <returns>未经展开的综合或单项属性号。</returns>
    /// <exception cref="InvalidDataException">当前没有明确属性映射时拒绝猜测。</exception>
    private static int[] AttributeTypes(string name, bool percentage) => (name, percentage) switch
    {
        ("切割", false) => [68],
        ("切割", true) => [69],
        ("生命", false) => [2],
        ("生命", true) => [54],
        ("攻魔道", false) => [179, 180],
        ("攻魔道", true) => [181],
        _ => throw new InvalidDataException($"技能永久属性 {name} 的单位尚未恢复。")
    };

    /// <summary>确定同一UI来源覆盖的结构化属性，综合与单项只留一份。</summary>
    /// <param name="type">待发布的原始属性号。</param>
    /// <returns>该来源的等价综合与单项编号。</returns>
    private static HashSet<int> CoveredTypes(int type) => type switch
    {
        179 => [179, 4, 6, 8],
        180 => [180, 5, 7, 9],
        181 => [181, 55, 56, 57],
        _ => [type]
    };
}
