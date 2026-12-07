using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WebGame.Server;

/// <summary>变强玩法的实体临时状态；冷却事实另存角色Counters，切图不重置冷却。</summary>
public sealed class StrongerCombatState
{
    /// <summary>按职责名称保存的单调毫秒截止时间。</summary>
    public Dictionary<string, long> Ends = [];
    /// <summary>与截止时间同名的本次触发数值。</summary>
    public Dictionary<string, decimal> Values = [];
    /// <summary>按攻击来源隔离的烛龙烙印和破盾印记。</summary>
    public Dictionary<string, long> Marks = [];
    /// <summary>当前创灭融合形态，零表示普通形态。</summary>
    public int CreationForm;
    /// <summary>融合的单调毫秒截止时间；零表示按神命耗尽结束。</summary>
    public long CreationEnd;
    /// <summary>神命回春下一有效周期，补算时不能延长持续期。</summary>
    public long RecoveryNext;

    /// <summary>复制实体自有状态，不在候选角色间共享字典。</summary>
    /// <returns>独立运行时状态。</returns>
    public StrongerCombatState Clone() => new()
    {
        Ends = new(Ends), Values = new(Values), Marks = new(Marks),
        CreationForm = CreationForm, CreationEnd = CreationEnd, RecoveryNext = RecoveryNext
    };
}

/// <summary>消费已激活成长、真实穿戴及当前UI的PK规则，不生成虚构技能编号。</summary>
internal static class StrongerCombatHelper
{
    /// <summary>检查本次角色状态仍有效。</summary>
    /// <param name="role">准确实体。</param><param name="key">职责键。</param>
    /// <returns>截止时间尚未到达时为真。</returns>
    internal static bool Active(RoleInfo role, string key) =>
        role.Combat.Stronger.Ends.GetValueOrDefault(key) > Environment.TickCount64;

    /// <summary>读取当前有效等级的UI说明，零级预览不提供能力。</summary>
    /// <param name="role">成长事实。</param><param name="config">固定配置。</param>
    /// <param name="type">成长类型。</param><param name="id">分支。</param>
    /// <returns>去除颜色标签的当前说明。</returns>
    internal static string Description(RoleInfo role, GameConfig config, int type, int id)
    {
        if (LevelGrowthHelper.Level(role, type, id) <= 0)
            return "";
        JsonElement entry = LevelGrowthHelper.Current(role, config, type, id);
        string text = entry.TryGetProperty("desc", out JsonElement value) ? value.GetString() ?? "" : "";
        return Regex.Replace(Regex.Replace(text, @"\|C:[^|]*?&T:", ""), @"\|", "");
    }

    /// <summary>读取说明中按出现次序排列的百分比，缺少参数时使用已批准本地值。</summary>
    /// <param name="text">已去色UI说明。</param><param name="index">从零开始的百分比序号。</param>
    /// <param name="fallback">缺失时的比例。</param><returns>百分比对应的小数。</returns>
    internal static decimal Percent(string text, int index = 0, decimal fallback = .10m)
    {
        MatchCollection matches = Regex.Matches(text, @"(\d+(?:\.\d+)?)%");
        return index < matches.Count && decimal.TryParse(matches[index].Groups[1].Value,
            NumberStyles.Number, CultureInfo.InvariantCulture, out decimal value) ? value / 100m : fallback;
    }

    /// <summary>按万分比精度独立投一次概率。</summary>
    /// <param name="chance">零至一概率。</param><returns>本次命中时为真。</returns>
    internal static bool Roll(decimal chance) => Random.Shared.Next(10000) < Math.Clamp(chance, 0, 1) * 10000;

    /// <summary>在已保存候选中占用独立Unix秒冷却，重登和换图不能刷新。</summary>
    /// <param name="role">候选角色。</param><param name="key">来源职责键。</param>
    /// <param name="seconds">冷却秒数。</param><returns>本次成功占用时为真。</returns>
    internal static bool Cooldown(RoleInfo role, string key, int seconds)
    {
        string fact = "stronger:cd:" + key;
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (role.Game.Counters.GetValueOrDefault(fact) > now)
            return false;
        role.Game.Counters[fact] = checked((int)(now + Math.Max(0, seconds)));
        return true;
    }

    /// <summary>统一PK固定伤害、等级和军衔压制；反射由调用方直接跳过。</summary>
    /// <param name="source">真实玩家来源。</param><param name="target">真实玩家目标。</param>
    /// <param name="config">当前配置。</param><param name="damage">常驻公式后的入伤。</param>
    /// <returns>尚未消费护盾的伤害。</returns>
    internal static decimal PlayerDamage(RoleInfo source, RoleInfo target, GameConfig config, decimal damage)
    {
        damage = Math.Max(0, damage + (decimal)source.Game.Attributes.GetValueOrDefault(114) -
            (decimal)target.Game.Attributes.GetValueOrDefault(117));
        Dictionary<int, int> sourceSpecial = PrivilegeHelper.SpecialAttributes(source, config);
        Dictionary<int, int> targetSpecial = PrivilegeHelper.SpecialAttributes(target, config);
        if (CompareLevel(source, target) + sourceSpecial.GetValueOrDefault(76) - targetSpecial.GetValueOrDefault(76) > 0)
            damage *= 1 + Math.Max(0, (decimal)source.Game.Attributes.GetValueOrDefault(169)) / 10000m;
        if (LevelGrowthHelper.Level(source, 155, 1) > LevelGrowthHelper.Level(target, 155, 1) &&
            LevelGrowthHelper.Level(target, 151, 1) > 0)
        {
            decimal sword = Percent(Description(source, config, 155, 1), fallback: 0);
            decimal resistance = Percent(Description(target, config, 151, 1), fallback: 0);
            // 既有DragonGrowth先结算剑修压制，这里仅回调该项，不重复减掉普通伤害。
            damage = damage / (1 + sword) * (1 + sword * (1 - Math.Clamp(resistance, 0, 1)));
        }
        int rankDifference = LevelGrowthHelper.Level(source, 78, 1) - LevelGrowthHelper.Level(target, 78, 1);
        decimal rankRate = Math.Abs(rankDifference) * .01m;
        if (rankDifference > 0)
            damage *= 1 + Math.Min(.30m, Math.Max(rankRate,
                (decimal)source.Game.Attributes.GetValueOrDefault(239) / 10000m));
        else if (rankDifference < 0)
            damage *= 1 - Math.Min(.30m, Math.Max(rankRate,
                (decimal)target.Game.Attributes.GetValueOrDefault(239) / 10000m));
        // 两项首刀能力都要求玩家目标满血；BOSS范围由怪物侧独立规则决定。
        decimal maximumHealth = (decimal)target.Game.Attributes.GetValueOrDefault(2);
        if (maximumHealth > 0 && target.Hp >= maximumHealth)
        {
            if (DressHelper.IsActive(source, 471))
                damage += decimal.Floor(maximumHealth * .30m);
            if (DressHelper.IsActive(source, 487))
                damage += decimal.Floor(maximumHealth * .15m);
        }
        if (Active(target, "vulnerable"))
            damage *= 1 + target.Combat.Stronger.Values.GetValueOrDefault("vulnerable");
        if (Active(source, "creation:power") || Active(source, "destruction:power")) damage *= 1.20m;
        if (source.Combat.Stronger.CreationForm > 0 && CreationGrowthHelper.IsActive(source, 259, 1))
            damage *= 1.10m;
        if (source.Combat.Stronger.CreationForm > 0 && CreationGrowthHelper.IsActive(target, 258, 1))
            damage *= .90m;
        return decimal.Floor(damage);
    }

    /// <summary>按已开启飞升的有效总等级比较，双方都未飞升时沿普通显示等级。</summary>
    /// <param name="source">来源角色。</param><param name="target">目标角色。</param>
    /// <returns>来源与目标的有效等级差。</returns>
    internal static int CompareLevel(RoleInfo source, RoleInfo target)
    {
        int sourceAscension = AscensionHelper.TotalLevel(source), targetAscension = AscensionHelper.TotalLevel(target);
        return sourceAscension > 0 || targetAscension > 0
            ? sourceAscension - targetAscension : ExpHelper.DisplayLevel(source) - ExpHelper.DisplayLevel(target);
    }

    /// <summary>统一消费真实149上限及圣龙之魂本次保护，先结算盾再限制实际扣血。</summary>
    /// <param name="role">独立承伤候选。</param><param name="config">固定配置。</param>
    /// <param name="damage">护盾之后伤害。</param><returns>实际生命损失上限。</returns>
    internal static decimal LimitDamage(RoleInfo role, GameConfig config, decimal damage)
    {
        decimal limit = (decimal)role.Game.Attributes.GetValueOrDefault(149);
        if (Active(role, "health:cap"))
        {
            decimal cap = decimal.Floor((decimal)role.Game.Attributes.GetValueOrDefault(2) *
                role.Combat.Stronger.Values.GetValueOrDefault("health:cap"));
            limit = limit > 0 ? Math.Min(limit, cap) : cap;
        }
        return limit > 0 ? Math.Min(damage, limit) : damage;
    }

    /// <summary>检查真实麻痹状态的抗性；不将所有控制效果都当作麻痹。</summary>
    /// <param name="target">受击者。</param><param name="effect">真实效果配置。</param>
    /// <returns>本次麻痹被抵抗时为真。</returns>
    internal static bool ResistsParalysis(RoleInfo target, JsonElement effect)
    {
        if (CombatEffectHelper.Number(effect, "type") != 4 ||
            !effect.TryGetProperty("args", out JsonElement args) ||
            CombatEffectHelper.Number(args, "i", -1) != 9)
            return false;
        return target.Game.Attributes.GetValueOrDefault(270) > 0 ||
            Roll((decimal)target.Game.Attributes.GetValueOrDefault(136) / 10000m);
    }

    /// <summary>读取肉身提供的每日原地复活剩余次数，未激活事实不授予次数。</summary>
    /// <param name="role">角色事实。</param><param name="config">当前配置。</param>
    /// <returns>可在死亡窗口使用的次数。</returns>
    internal static int InPlaceRemaining(RoleInfo role, GameConfig config)
    {
        int maximum = PrivilegeHelper.SpecialAttributes(role, config).GetValueOrDefault(75);
        string date = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        return Math.Max(0, maximum - role.Game.Counters.GetValueOrDefault("stronger:revive:" + date));
    }
}
