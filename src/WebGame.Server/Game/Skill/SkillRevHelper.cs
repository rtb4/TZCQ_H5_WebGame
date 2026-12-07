using System.Text.Json;

namespace WebGame.Server;

/// <summary>单次技能属性触发的即时增量，不代表角色永久面板来源。</summary>
/// <param name="MpRecovery">当前魔法恢复量，由宿主限制到当前魔法上限。</param>
/// <param name="CuttingRate">附加切割比例，宿主只对符合资格的怪物命中结算。</param>
internal readonly record struct SkillRevResult(long MpRecovery, double CuttingRate);

/// <summary>解析固定技能配置中已确认的当前魔法与技能附加切割触发。</summary>
internal static class SkillRevHelper
{
    /// <summary>检查技能属性触发是否能完整执行，未配置触发时也视为支持。</summary>
    /// <param name="skill">SkillsConfig中的完整技能项。</param>
    /// <returns>全部触发项及概率合法且具有已确认语义时为真。</returns>
    public static bool IsSupported(JsonElement skill) => TryRead(skill, out _, out _);

    /// <summary>使用宿主提供的一次万分比掷点产生即时增量，不访问随机源或修改角色。</summary>
    /// <param name="skill">SkillsConfig中的完整技能项。</param>
    /// <param name="roll">本次统一掷点，范围为0至9999。</param>
    /// <param name="result">未配置或未触发时为零；成功时为未应用的恢复量和附加比例。</param>
    /// <returns>配置受支持且掷点合法时为真，不以概率未命中作为配置失败。</returns>
    public static bool TryEvaluate(JsonElement skill, int roll, out SkillRevResult result)
    {
        result = default;
        if (roll is < 0 or >= 10000 || !TryRead(skill, out int rate, out SkillRevResult increments))
            return false;
        // 同一个rev的属性共享一次概率，不能分别掷点后得到互不一致的结果。
        if (roll < rate)
            result = increments;
        return true;
    }

    /// <summary>完整校验一个触发块，拒绝未知属性，避免主伤害已支持而静默漏掉附加逻辑。</summary>
    /// <param name="skill">待检查技能项。</param>
    /// <param name="rate">已验证的万分比触发率；未配置触发时为零。</param>
    /// <param name="result">确定触发后可应用的增量。</param>
    /// <returns>结构、范围和所有属性语义都受支持时为真。</returns>
    private static bool TryRead(JsonElement skill, out int rate, out SkillRevResult result)
    {
        rate = 0;
        result = default;
        if (skill.ValueKind != JsonValueKind.Object)
            return false;
        if (!skill.TryGetProperty("rev", out JsonElement rev))
            return true;
        if (rev.ValueKind != JsonValueKind.Object ||
            !rev.TryGetProperty("rate", out JsonElement probability) ||
            probability.ValueKind != JsonValueKind.Number || !probability.TryGetInt32(out rate) ||
            rate is < 0 or > 10000 ||
            !rev.TryGetProperty("attrs", out JsonElement attributes) ||
            attributes.ValueKind != JsonValueKind.Array)
            return false;

        long mp = 0;
        double cutting = 0;
        foreach (JsonElement attribute in attributes.EnumerateArray())
        {
            if (attribute.ValueKind != JsonValueKind.Object ||
                !attribute.TryGetProperty("type", out JsonElement typeEntry) ||
                typeEntry.ValueKind != JsonValueKind.Number || !typeEntry.TryGetInt32(out int type) ||
                !attribute.TryGetProperty("value", out JsonElement value) ||
                value.ValueKind != JsonValueKind.Number)
                return false;
            // AttrPowerConfig的1是当前魔法；只能即时回蓝，不能转成最大魔法或永久属性。
            if (type == 1)
            {
                if (!value.TryGetInt64(out long recovery) || recovery < 0 ||
                    recovery > BagHelper.MaximumExactInteger - mp)
                    return false;
                mp += recovery;
            }
            else if (type == 197)
            {
                // valueType3按万分比展示；返回比例，由权威伤害入口决定切割资格和分段倍率。
                if (!value.TryGetDouble(out double amount) || !double.IsFinite(amount) || amount < 0)
                    return false;
                cutting += amount / 10000d;
                if (!double.IsFinite(cutting))
                    return false;
            }
            else
                return false;
        }
        result = new(mp, cutting);
        return true;
    }
}
