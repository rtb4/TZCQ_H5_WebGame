using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>法身真实技能目录、形态依赖与当前UI差异；规则只读共享，执行实例仍各自创建。</summary>
internal static class CelestialDharmakayaCombatHelper
{
    private static readonly ConditionalWeakTable<GameConfig, Dictionary<int, FaShenSkillRule>> Rules = new();

    /// <summary>准确法身当前层的规则；不是由文件名或职业前缀猜测编号。</summary>
    /// <param name="Form">法身1至5。</param><param name="Star">当前配置星级。</param>
    /// <param name="Active">是否为进入形态的主动。</param><param name="Composite">是否为九天雷罚组合。</param>
    private sealed record FaShenSkillRule(int Form, int Star, bool Active, bool Composite);

    /// <summary>按FaShenLevelConfig显式授予关系建立只读目录，并登记真实组合子技能。</summary>
    /// <param name="config">固定法身及技能表。</param><returns>仅含真实配置引用的规则。</returns>
    private static Dictionary<int, FaShenSkillRule> BuildRules(GameConfig config)
    {
        Dictionary<int, FaShenSkillRule> result = [];
        foreach (JsonProperty form in config.Table("FaShenLevelConfig").EnumerateObject())
            foreach (JsonProperty level in form.Value.EnumerateObject())
            {
                int formId = int.Parse(form.Name, CultureInfo.InvariantCulture);
                int star = int.Parse(level.Name, CultureInfo.InvariantCulture);
                foreach (string field in new[] { "skillIds", "battleSkillIds" })
                    foreach (JsonElement id in level.Value.GetProperty(field).EnumerateArray())
                    {
                        int skill = id.GetInt32();
                        JsonElement row = config.Table("SkillsConfig").GetProperty(skill.ToString(CultureInfo.InvariantCulture));
                        bool active = CombatEffectHelper.Number(row, "ftTime") > 0;
                        bool composite = CombatEffectHelper.Number(row, "calcType") == 6;
                        FaShenSkillRule rule = new(formId, star, active, composite);
                        result.Add(skill, rule);
                        if (composite)
                            foreach (JsonElement child in row.GetProperty("otherSkills").EnumerateArray())
                                result.Add(child.GetInt32(), rule with { Composite = false });
                    }
            }
        return result;
    }

    /// <summary>仅识别真实法身表授予的编号及其真实组合子技能。</summary>
    /// <param name="config">固定配置。</param><param name="skill">SkillsConfig编号。</param>
    /// <returns>目录包含该技能时为真。</returns>
    internal static bool IsSkill(GameConfig config, int skill) => Rules.GetValue(config, BuildRules).ContainsKey(skill);

    /// <summary>变身期间禁止叠放另一主动形态；普通技能和当前形态被动仍可执行。</summary>
    /// <param name="role">当前运行态。</param><param name="config">只读技能目录。</param>
    /// <param name="skill">待施放编号。</param><param name="now">当前单调毫秒。</param>
    /// <returns>无需法身限制或尚未处于法身形态时为真。</returns>
    internal static bool CanCast(RoleInfo role, GameConfig config, int skill, long now) =>
        !Rules.GetValue(config, BuildRules).TryGetValue(skill, out FaShenSkillRule? rule) ||
        !rule.Active || FormEffect(role, config, now) is null;

    /// <summary>法身只需要普通原子和受控追加两种参数化执行器，不生成空技能脚本。</summary>
    /// <param name="config">固定技能目录。</param><param name="skill">真实技能号。</param>
    /// <returns>该次独立脚本；未登记时为空。</returns>
    internal static ISkillScript? Create(GameConfig config, int skill) =>
        Rules.GetValue(config, BuildRules).TryGetValue(skill, out FaShenSkillRule? rule)
            ? rule.Composite ? new CelestialDharmakayaChainScript() : new ConfiguredSkillScript()
            : null;

    /// <summary>验证真实法身技能及每项主动、被动、子技能效果，形态联合目录只作为依赖与清理清单。</summary>
    /// <param name="config">固定表。</param><param name="skill">待注册技能。</param>
    /// <returns>全部依赖均由现有原子执行器和法身形态执行器支持时为真。</returns>
    internal static bool ValidateSkillClosure(GameConfig config, int skill)
    {
        if (!IsSkill(config, skill) ||
            !config.Table("SkillsConfig").TryGetProperty(skill.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            CombatEffectHelper.Number(row, "calcType", 1) is not (0 or 1 or 6))
            return false;
        foreach (string field in new[] { "selfEff", "tarEff", "otarEff" })
            if (row.TryGetProperty(field, out JsonElement effects))
                foreach (JsonElement value in effects.EnumerateArray())
                    if (!config.Table("EffectsConfig").TryGetProperty(value.GetInt32().ToString(CultureInfo.InvariantCulture),
                            out JsonElement effect) || CombatEffectHelper.Number(effect, "type") is not (0 or 1 or 3 or 4 or 26))
                        return false;
        if (row.TryGetProperty("otherSkills", out JsonElement children))
            foreach (JsonElement child in children.EnumerateArray())
                if (!ValidateSkillClosure(config, child.GetInt32())) return false;
        return true;
    }

    /// <summary>取得仍有效的准确法身根效果；形态编号从配置args.d读取。</summary>
    /// <param name="role">所属角色运行态。</param><param name="config">固定效果表。</param>
    /// <param name="now">单调毫秒。</param><returns>仍有效的根效果或空。</returns>
    internal static CombatEffectInfo? FormEffect(RoleInfo role, GameConfig config, long now) =>
        role.Combat.Effects.Values.FirstOrDefault(effect => effect.ExpiresAt > now &&
            IsSkill(config, effect.Skill) &&
            config.Table("EffectsConfig").TryGetProperty(effect.Id.ToString(CultureInfo.InvariantCulture),
                out JsonElement row) && CombatEffectHelper.Number(row, "type") == 26);

    /// <summary>验证subCond35要求的当前法身，阵容中存在但未变身不算满足。</summary>
    /// <param name="context">独立施法快照。</param><param name="form">passive.s1的真实法身号。</param>
    /// <returns>当前准确形态仍有效时为真。</returns>
    internal static bool MatchesForm(SkillContext context, int form)
    {
        CombatEffectInfo? effect = FormEffect(context.Source, context.Config, context.Now);
        return effect is not null && CombatEffectHelper.Number(context.Config.Table("EffectsConfig")
            .GetProperty(effect.Id.ToString(CultureInfo.InvariantCulture)).GetProperty("args"), "d") == form;
    }

    /// <summary>读取真实目标效果快照，眩晕、冰冻、定身及移速归零满足九天雷罚追加条件。</summary>
    /// <param name="context">已复验目标的当前效果。</param><returns>目标确有控制效果时为真。</returns>
    internal static bool TargetControlled(SkillContext context) => context.TargetEffects.Keys.Any(id =>
    {
        if (!context.Config.Table("EffectsConfig").TryGetProperty(id.ToString(CultureInfo.InvariantCulture),
                out JsonElement effect) || !effect.TryGetProperty("args", out JsonElement args))
            return false;
        int type = CombatEffectHelper.Number(effect, "type");
        return type == 4 && CombatEffectHelper.Number(args, "i", -1) is 1 or 4 or 9 or 39 or 52 or 53 or 63 or 69 ||
            type == 3 && CombatEffectHelper.Number(args, "d", CombatEffectHelper.Number(args, "b")) == 75 &&
            CombatEffectHelper.Value(args, "a") <= -1;
    });

    /// <summary>将自身法身增益绑定本次形态，30秒被动不能在20秒变身结束后残留。</summary>
    /// <param name="target">实际目标角色。</param><param name="source">真实来源角色。</param>
    /// <param name="config">只读规则。</param><param name="effect">准备登记的自身效果。</param>
    internal static void BindSelfEffect(RoleInfo target, RoleInfo source, GameConfig config, CombatEffectInfo effect)
    {
        if (target.ActorId != source.ActorId || target.AccountId != source.AccountId ||
            !Rules.GetValue(config, BuildRules).TryGetValue(effect.Skill, out FaShenSkillRule? rule))
            return;
        CombatEffectInfo? root = FormEffect(target, config, effect.StartedAt);
        if (root is null || root.Id == effect.Id ||
            !Rules.GetValue(config, BuildRules).TryGetValue(root.Skill, out FaShenSkillRule? current) ||
            current.Form != rule.Form)
            return;
        JsonElement definition = config.Table("EffectsConfig").GetProperty(root.Id.ToString(CultureInfo.InvariantCulture));
        effect.ParentGroup = CombatEffectHelper.Number(definition, "group", root.Id);
        effect.ExpiresAt = Math.Min(effect.ExpiresAt, root.ExpiresAt);
    }

    /// <summary>当前UI覆盖法神/道神护体异常以及高星圣龙攻防，限定真实法身来源。</summary>
    /// <param name="config">真实当前层目录。</param><param name="effect">效果来源快照。</param>
    /// <param name="definition">EffectsConfig定义。</param><param name="configured">常规解释结果。</param>
    /// <returns>UI明确值或原结果；最终减伤仍统一限制到100%。</returns>
    internal static double AttributeDelta(GameConfig config, CombatEffectInfo effect,
        JsonElement definition, double configured)
    {
        if (!Rules.GetValue(config, BuildRules).TryGetValue(effect.Skill, out FaShenSkillRule? rule))
            return configured;
        JsonElement args = definition.GetProperty("args");
        int output = CombatEffectHelper.Number(args, "d", CombatEffectHelper.Number(args, "b"));
        if (rule.Active && rule.Form is 2 or 3 && output == 86)
            return 20000;
        if (!rule.Active && rule.Form == 4 && effect.Skill is >= 190420001 and <= 190420010)
        {
            // UI的7/9星伤害确实回落到12%，不能擅自按成长趋势修正为15%。
            int[] damage = [800, 1000, 1000, 1200, 1200, 1500, 1200, 1500, 1200, 1500];
            int[] reduction = [1500, 1500, 1800, 1800, 2000, 2000, 2100, 2100, 2200, 2200];
            if (output == 85) return damage[rule.Star - 1];
            if (output == 86) return reduction[rule.Star - 1];
        }
        return configured;
    }

    /// <summary>把法身双防百分比60展开到真实物防和魔防，不把独立60面板当成已完成减防。</summary>
    /// <param name="state">实际玩家、怪物或召唤自身的有效效果。</param><param name="config">固定效果与技能目录。</param>
    /// <param name="attribute">真实防御属性10至13。</param><param name="baseline">当前实体无此临时减益的基数。</param>
    /// <param name="now">当前单调毫秒。</param><returns>逐来源取整的独立临时减防合计。</returns>
    internal static double DualDefenseDelta(RoleCombatState state, GameConfig config, int attribute,
        double baseline, long now)
    {
        if (attribute is < 10 or > 13) return 0;
        double result = 0;
        foreach (CombatEffectInfo effect in state.Effects.Values)
        {
            if (effect.ExpiresAt <= now || !CombatEffectHelper.HasParent(state, effect) ||
                !IsSkill(config, effect.Skill))
                continue;
            JsonElement definition = config.Table("EffectsConfig").GetProperty(effect.Id.ToString(CultureInfo.InvariantCulture));
            if (CombatEffectHelper.Number(definition, "type") != 3)
                continue;
            JsonElement args = definition.GetProperty("args");
            if (CombatEffectHelper.Number(args, "d", CombatEffectHelper.Number(args, "b")) == 60)
                result += Math.Truncate(baseline * CombatEffectHelper.Value(args, "c") / 10000d);
        }
        return result;
    }

    /// <summary>生成原生形态字段，217以Unix秒绝对时间供timeDiffMS内部转毫秒。</summary>
    /// <param name="role">当前角色。</param><param name="config">固定效果表。</param>
    /// <returns>216法身编号、217绝对截止；结束后两项为零。</returns>
    internal static IEnumerable<(int Type, double Value)> Appearance(RoleInfo role, GameConfig config)
    {
        long now = Environment.TickCount64;
        CombatEffectInfo? root = FormEffect(role, config, now);
        int form = root is null ? 0 : CombatEffectHelper.Number(config.Table("EffectsConfig")
            .GetProperty(root.Id.ToString(CultureInfo.InvariantCulture)).GetProperty("args"), "d");
        yield return (216, form);
        yield return (217, root is null ? 0 : root.ClientDeadlineUnixMilliseconds / 1000d);
    }
}

/// <summary>九天雷罚参数化组合：首击固定，额外真实子技能仅在该段复验目标受控后执行。</summary>
internal sealed class CelestialDharmakayaChainScript : ConfiguredSkillScript
{
    private int[] children = [];
    private int next;
    private long nextAt;

    /// <summary>组合未完成或未停止时保持所属施法实例。</summary>
    public override bool IsFinished => Stopped || Started && next >= children.Length;

    /// <summary>读取真实子技能编号，不重新扣费或进行第二次根触发概率。</summary>
    /// <param name="context">当前根施法快照。</param><returns>根原子动作及第一段。</returns>
    public override IReadOnlyList<SkillAction> Start(SkillContext context)
    {
        if (Started || Stopped) return [];
        Started = true;
        children = context.Config.Table("SkillsConfig").GetProperty(context.SkillId.ToString(CultureInfo.InvariantCulture))
            .GetProperty("otherSkills").EnumerateArray().Select(value => value.GetInt32()).ToArray();
        nextAt = context.Now;
        List<SkillAction> actions = [Resolve(context)];
        actions.AddRange(Tick(context));
        return actions;
    }

    /// <summary>每回调最多推进一段，第二段使用宿主更新过的目标效果再验证控制。</summary>
    /// <param name="context">已复验目标和当前时间。</param><returns>本次合法子技能或空。</returns>
    public override IReadOnlyList<SkillAction> Tick(SkillContext context)
    {
        if (!Started || Stopped || next >= children.Length || context.Now < nextAt) return [];
        // 段间形态到期也结束本次派生，不能借旧根实例继续使用变身专属能力。
        if (!CelestialDharmakayaCombatHelper.MatchesForm(context, 5))
        {
            next = children.Length;
            return [];
        }
        int child = children[next++];
        nextAt = checked(nextAt + 100);
        if (next > 1 && !CelestialDharmakayaCombatHelper.TargetControlled(context)) return [];
        return [new SkillAction { Kind = SkillActionKind.CastSkill, SkillId = child,
            TargetHandle = context.TargetHandle, X = context.TargetX, Y = context.TargetY }];
    }
}
