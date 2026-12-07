using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WebGame.Server;

/// <summary>六颗原石179的准确技能闭包及当前等级UI规则；响指属于独立玩法。</summary>
internal static class ThanosSkillHelper
{
    /// <summary>读取角色已经保存的准确原石等级，不读取预览等级。</summary>
    /// <param name="role">角色事实。</param><param name="id">原石编号1至6。</param>
    /// <returns>当前已支付等级；未激活为零。</returns>
    internal static int Level(RoleInfo role, int id) =>
        LevelGrowthHelper.Level(role, 179, id);

    /// <summary>验证六颗原石的下一实际等级具有完整规则，所有二十级均可独立升级。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="id">原石编号。</param><param name="nextLevel">将要提交的下一等级。</param>
    /// <returns>准确下一等级和所有技能引用均可执行时为真。</returns>
    internal static bool CanUpgrade(RoleInfo role, GameConfig config, int id, int nextLevel)
    {
        if (id is < 1 or > 6 || nextLevel is < 1 or > 20 || nextLevel != Level(role, id) + 1)
            return false;
        JsonElement row = Row(config, id, nextLevel);
        return row.ValueKind == JsonValueKind.Object &&
            ReadSkills(role, row).All(skill => ValidateSkillClosure(config, skill));
    }

    /// <summary>只发布当前已激活等级的技能，升级替换旧等级，不同时保留历史被动。</summary>
    /// <param name="role">具有原石等级事实的角色。</param><param name="config">固定配置。</param>
    /// <returns>准确去重技能ID，供统一技能池及被动调度使用。</returns>
    internal static int[] GetSkillIds(RoleInfo role, GameConfig config) =>
        Enumerable.Range(1, 6).Where(id => Level(role, id) > 0)
            .SelectMany(id => ReadSkills(role, Row(config, id, Level(role, id))))
            .Distinct().Order().ToArray();

    /// <summary>登记六个明确连续等级段；没有技能配置的编号仍不能创建脚本。</summary>
    /// <param name="id">SkillsConfig真实编号。</param><returns>本模块准确技能目录成员时为真。</returns>
    internal static bool IsSkill(int id) => id is >= 50017001 and <= 50017020 or
        >= 50018002 and <= 50018020 or >= 50019002 and <= 50019020 or
        >= 50021001 and <= 50021020 or >= 50022001 and <= 50022020 or
        >= 50023002 and <= 50023020;

    /// <summary>验证专用执行器实际消费的技能及效果依赖，不让灵魂type6落入空执行分支。</summary>
    /// <param name="config">固定配置。</param><param name="id">准确技能。</param>
    /// <returns>技能存在、类型及所有引用均符合本模块已实现规则时为真。</returns>
    internal static bool ValidateSkillClosure(GameConfig config, int id)
    {
        if (!IsSkill(id) || !config.Table("SkillsConfig").TryGetProperty(
                id.ToString(CultureInfo.InvariantCulture), out JsonElement entry) ||
            CombatEffectHelper.Number(entry, "calcType", -1) != 0)
            return false;
        foreach (string field in new[] { "selfEff", "tarEff", "otarEff" })
            if (entry.TryGetProperty(field, out JsonElement values))
                foreach (JsonElement value in values.EnumerateArray())
                    if (!config.Table("EffectsConfig").TryGetProperty(
                            value.GetInt32().ToString(CultureInfo.InvariantCulture), out _))
                        return false;
        return true;
    }

    /// <summary>创建独立实例；参数化技能共用执行器，空间吸怪与灵魂汲取保留独立生命周期。</summary>
    /// <param name="config">固定配置。</param><param name="id">准确技能ID。</param>
    /// <returns>本次施法独占脚本，不支持时为空。</returns>
    internal static ISkillScript? Create(GameConfig config, int id) =>
        !ValidateSkillClosure(config, id) ? null : id switch
        {
            50017001 => new CM_50017001(),
            >= 50021001 and <= 50021020 => new ThanosSoulSkillScript(),
            _ => new ConfiguredSkillScript()
        };

    /// <summary>空间秒杀和灵魂锁链的旧subCond16是陈旧模板，不要求玩家拥有飞剑。</summary>
    /// <param name="id">被动技能ID。</param><returns>准确已实现的原石例外时为真。</returns>
    internal static bool IgnoresLegacySubcondition(int id) =>
        id is >= 50017002 and <= 50017020 or >= 50021001 and <= 50021020;

    /// <summary>按当前等级UI为心灵负面分配次数，而非把五秒时长当作无限次数。</summary>
    /// <param name="skill">准确来源技能。</param><returns>三次、四次或五次；其他技能为零。</returns>
    internal static int MindHits(int skill) => skill switch
    {
        50022001 => 3,
        50022002 => 4,
        >= 50022003 and <= 50022020 => 5,
        _ => 0
    };

    /// <summary>按准确技能找到对应原石当前等级UI，允许显式纠正陈旧效果数组中的减速值。</summary>
    /// <param name="config">固定配置。</param><param name="skill">准确技能。</param>
    /// <param name="pattern">只读取已确认UI字段的匹配式。</param><returns>比例；缺失时为零。</returns>
    internal static decimal UiRate(GameConfig config, int skill, string pattern)
    {
        int id = (skill / 1000) switch
        {
            50017 => 1, 50018 => 2, 50019 => 3, 50021 => 4, 50022 => 5, 50023 => 6, _ => 0
        };
        if (id == 0)
            return 0;
        string text = Row(config, id, skill % 1000).GetProperty("desc").GetString() ?? "";
        Match match = Regex.Match(text, pattern, RegexOptions.CultureInvariant);
        return match.Success && decimal.TryParse(match.Groups[1].Value, NumberStyles.Number,
            CultureInfo.InvariantCulture, out decimal value) ? value / 100m : 0;
    }

    /// <summary>校正灵魂减速及心灵命中属性，仅替换本次原石来源，不覆盖其他Buff。</summary>
    /// <param name="config">固定配置。</param><param name="effect">实际效果快照。</param>
    /// <param name="configured">通用执行器已计算的单项增量。</param>
    /// <returns>UI明确的单项万分比减量，否则保留原值。</returns>
    internal static double AttributeDelta(GameConfig config, CombatEffectInfo effect, double configured)
    {
        if (effect.Skill is >= 50021001 and <= 50021020 &&
            config.Table("EffectsConfig").TryGetProperty(effect.Id.ToString(), out JsonElement definition) &&
            definition.TryGetProperty("args", out JsonElement args) &&
            CombatEffectHelper.Number(args, "d") == 76)
            return -(double)(UiRate(config, effect.Skill, @"降低其([0-9.]+)%移速") * 10000m);
        return configured;
    }

    /// <summary>读取准确原石等级行；缺失不以零级或最高等级预览代替。</summary>
    /// <param name="config">固定配置。</param><param name="id">原石ID。</param>
    /// <param name="level">准确等级。</param><returns>规则行，缺失时为Undefined。</returns>
    private static JsonElement Row(GameConfig config, int id, int level)
    {
        JsonElement table = config.Table("LevelTemplate179");
        return table.TryGetProperty("179", out JsonElement root) &&
            root.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out JsonElement rows) &&
            rows.TryGetProperty(level.ToString(CultureInfo.InvariantCulture), out JsonElement row)
                ? row : default;
    }

    /// <summary>联合通用及职业技能配置，不把两个分类当成互斥项。</summary>
    /// <param name="role">确定职业的角色。</param><param name="row">已激活等级行。</param>
    /// <returns>准确技能编号。</returns>
    private static IEnumerable<int> ReadSkills(RoleInfo role, JsonElement row)
    {
        if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("skills", out JsonElement skills))
            yield break;
        foreach (string key in new[] { "0", role.Job.ToString(CultureInfo.InvariantCulture) })
            if (skills.TryGetProperty(key, out JsonElement values))
                foreach (JsonElement value in values.EnumerateArray())
                    yield return value.GetInt32();
    }
}
