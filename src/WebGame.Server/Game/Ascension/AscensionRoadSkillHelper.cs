using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>飞升强化组合的准确技能目录、UI伤害与临时增益，不写入角色常驻属性。</summary>
internal static class AscensionRoadSkillHelper
{
    /// <summary>具有独立持续、地物或召唤行为的准确根技能；组合仅参数不同，统一执行器复用。</summary>
    private static readonly Dictionary<int, int> SpecialKinds = new()
    {
        [16002001] = 1, [16003001] = 1, [16005001] = 1, [16006001] = 1,
        [16007001] = 1, [16008001] = 1, [16009001] = 1, [16011001] = 1,
        [16121001] = 2, [16122001] = 2, [16123001] = 2, [16124001] = 2,
        [16125001] = 2, [16126001] = 2, [16127001] = 2, [16128001] = 2,
        [16201001] = 3, [16202001] = 3, [16203001] = 3, [16204001] = 3,
        [16205001] = 3, [16206001] = 3, [16207001] = 3, [16208001] = 3,
        [16301001] = 4, [16302001] = 4, [16303001] = 4, [16304001] = 4,
        [16305001] = 4, [16306001] = 4, [16307001] = 4, [16308001] = 4
    };

    /// <summary>仅识别登记的强化根技能，不能按isAscensionRoad标签放开所有职业技能。</summary>
    /// <param name="config">固定配置，用于与调用方的统一能力接口保持一致。</param>
    /// <param name="id">真实SkillsConfig编号。</param><returns>本模块完整执行的特殊根技能时为真。</returns>
    internal static bool IsSpecialSkill(GameConfig config, int id) => SpecialKinds.ContainsKey(id);

    /// <summary>取得准确根技能的参数类别；未登记编号为零。</summary>
    /// <param name="id">真实技能号。</param><returns>1巨剑、2火墙、3雷电、4神兽，其他为零。</returns>
    internal static int Kind(int id) => SpecialKinds.GetValueOrDefault(id);

    /// <summary>验证本模块真实会消费的效果与实体引用，拒绝缺失配置而非空放成功。</summary>
    /// <param name="config">固定技能、效果、怪物和AI表。</param><param name="id">准确特殊技能。</param>
    /// <returns>根技能及其真实依赖存在时为真。</returns>
    internal static bool ValidateSkillClosure(GameConfig config, int id)
    {
        if (!SpecialKinds.TryGetValue(id, out int kind) ||
            !config.Table("SkillsConfig").TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out JsonElement row))
            return false;
        if (kind == 3)
        {
            if (CombatEffectHelper.Number(row, "calcType") != 16) return false;
            if (!row.TryGetProperty("tarEff", out JsonElement additional)) return true;
            return additional.EnumerateArray().All(value =>
                config.Table("EffectsConfig").TryGetProperty(value.GetInt32().ToString(CultureInfo.InvariantCulture),
                    out JsonElement effect) && CombatEffectHelper.Number(effect, "type") == 33);
        }
        string field = kind == 1 ? "tarEff" : "selfEff";
        if (!row.TryGetProperty(field, out JsonElement effects) || effects.GetArrayLength() == 0) return false;
        foreach (JsonElement value in effects.EnumerateArray())
        {
            if (!config.Table("EffectsConfig").TryGetProperty(
                    value.GetInt32().ToString(CultureInfo.InvariantCulture), out JsonElement effect)) return false;
            int expected = kind == 1 ? 33 : kind == 2 ? 13 : 5;
            if (CombatEffectHelper.Number(effect, "type") != expected) return false;
            if (kind == 1) continue;
            int templateId = CombatEffectHelper.Number(effect.GetProperty("args"), kind == 2 ? "a" : "b");
            if (!config.Table("MonstersConfig").TryGetProperty(templateId.ToString(CultureInfo.InvariantCulture),
                    out JsonElement template)) return false;
            if (kind != 4) continue;
            if (!config.Table("AiCfgClient").TryGetProperty(
                    CombatEffectHelper.Number(template, "ai").ToString(CultureInfo.InvariantCulture), out JsonElement ai) ||
                !ai.TryGetProperty("skills", out JsonElement skills) || skills.GetArrayLength() == 0) return false;
            foreach (JsonElement skill in skills.EnumerateArray())
                if (!config.Table("SkillsConfig").TryGetProperty(skill.GetInt32().ToString(CultureInfo.InvariantCulture),
                        out JsonElement child) || CombatEffectHelper.Number(child, "calcType") != 16) return false;
        }
        return true;
    }

    /// <summary>按当前强化UI计算创灭伤害，强化事实仅存在本次挑战，不参与常驻属性重建。</summary>
    /// <param name="role">本次施法快照；召唤使用已继承无Buff面板。</param><param name="config">固定强化配置。</param>
    /// <param name="target">当前目标创灭防御。</param><param name="skill">真实技能编号。</param>
    /// <param name="boss">当前目标是否Boss。</param><param name="coefficient">明确技能或UI伤害倍率。</param>
    /// <returns>向下取整伤害及本次独立暴击结果。</returns>
    internal static (decimal Damage, bool Critical) Damage(RoleInfo role, GameConfig config,
        IReadOnlyDictionary<int, double> target, int skill, bool boss, decimal coefficient)
    {
        if (skill is 16001001 or 16004001) coefficient = .60m;
        (decimal create, decimal destroy) = CreationCombatHelper.Damage(role, target);
        AscensionRoadChallengeState? challenge = role.Game.AscensionRoad.Challenge;
        decimal increase = 0;
        int criticalRate = checked((int)Math.Clamp(role.Game.Attributes.GetValueOrDefault(901), 0, 10000));
        int family = skill is 16001001 or 16004001 || Kind(skill) == 1 ? 1 :
            Kind(skill) == 2 ? 2 : skill is >= 16201001 and <= 16208001 ? 3 :
            Kind(skill) == 4 || skill is >= 16401001 and <= 16501001 ? 4 : 0;
        if (challenge is not null)
            foreach (int index in challenge.EnhanceIndexes)
            {
                JsonElement row = config.Table("AscensionRoadSkillEnhanceConfig")
                    .GetProperty(index.ToString(CultureInfo.InvariantCulture));
                int group = row.GetProperty("skillIndex").GetInt32();
                // UI明确区分四种流派增伤，不能把同为903的其他流派加成全部计入本次技能。
                bool matches = family > 0 && (group == family || group == family + 4) ||
                    group == 9 && boss || group == 10 && !boss || group == 11;
                if (matches && row.TryGetProperty("attrs", out JsonElement sets))
                    increase += sets.GetProperty("0").EnumerateArray().First().GetProperty("value").GetDecimal() / 10000m;
                if (group == 12)
                    criticalRate = checked(criticalRate + row.GetProperty("attrs").GetProperty("0")[0]
                        .GetProperty("value").GetInt32());
            }
        bool critical = Random.Shared.Next(10000) < Math.Clamp(criticalRate, 0, 10000);
        // UI只给暴击率未给额外倍率时，采用现有普通暴击双倍的本服基线。
        return (decimal.Floor((create + destroy) * Math.Max(0, coefficient) *
            Math.Max(0, 1 + increase) * (critical ? 2 : 1)), critical);
    }
}
