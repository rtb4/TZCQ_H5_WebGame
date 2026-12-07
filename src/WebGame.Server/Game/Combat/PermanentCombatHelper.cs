namespace WebGame.Server;

/// <summary>统一常驻战斗属性的本地结算规则，不修改施法快照或再次处理反伤。</summary>
internal static class PermanentCombatHelper
{
    /// <summary>在减防、暴击和技能倍率之后追加真伤、抵扣绝防，最后应用独立最终乘区。</summary>
    /// <param name="damage">本次实际命中的普通伤害，尚未应用护盾。</param>
    /// <param name="cut">本次允许的独立切割分量。</param>
    /// <param name="source">实际攻击实体的面板，持续效果使用施加时快照。</param>
    /// <param name="target">实际承伤实体的当前面板。</param>
    /// <param name="reflected">已结算反伤直接保留，不再次追加或放大。</param>
    /// <param name="trueDamageMultiplier">仅172与280真伤追加分量适用的已确认特技倍率，普通技能与切割不乘。</param>
    /// <param name="damageMultiplier">衣柜等独立机制对普伤、真伤及切割共同适用的倍率。</param>
    /// <returns>仅用于拆分飘字的普伤及切割；两者相加才是本次入伤。</returns>
    public static (decimal Damage, decimal Cut) Apply(decimal damage, decimal cut,
        IReadOnlyDictionary<int, double> source, IReadOnlyDictionary<int, double> target,
        bool reflected = false, decimal trueDamageMultiplier = 1, decimal damageMultiplier = 1)
    {
        damage = Math.Max(0, damage);
        cut = Math.Max(0, cut);
        if (reflected)
            return (damage, cut);
        // 本地规则：真伤不乘技能系数或暴击；绝防抵扣整体，剩余伤害再进入两个独立最终乘区。
        decimal trueDamage = Math.Max(0, (decimal)source.GetValueOrDefault(172)) +
            Math.Max(0, (decimal)source.GetValueOrDefault(280));
        trueDamage *= Math.Max(0, trueDamageMultiplier) *
            Math.Max(0, 1 + (decimal)source.GetValueOrDefault(838) / 10000m) *
            Math.Max(0, 1 - (decimal)target.GetValueOrDefault(839) / 10000m);
        decimal normal = damage + trueDamage;
        decimal defense = Math.Max(0, (decimal)target.GetValueOrDefault(173)) +
            Math.Max(0, (decimal)target.GetValueOrDefault(281));
        // AttrPowerConfig[0]明确85增伤、86减伤；原石成功事件产生的临时来源也从同一面板消费。
        decimal multiplier = Math.Max(0, 1 + (decimal)source.GetValueOrDefault(85) / 10000m) *
            Math.Max(0, 1 - (decimal)target.GetValueOrDefault(86) / 10000m) *
            Math.Max(0, 1 + (decimal)source.GetValueOrDefault(187) / 10000m) *
            Math.Max(0, 1 - (decimal)target.GetValueOrDefault(188) / 10000m) *
            Math.Max(0, damageMultiplier);
        decimal total = decimal.Floor(Math.Max(0, normal + cut - defense) * multiplier);
        // 本地规则：先扣除攻击者破挡/格挡减免，再按剩余格挡概率与减免率处理本次总伤害。
        decimal blockChance = Math.Clamp((decimal)target.GetValueOrDefault(215) -
            (decimal)source.GetValueOrDefault(293), 0, 10000) / 10000m;
        decimal blockReduction = Math.Clamp((decimal)target.GetValueOrDefault(216) -
            (decimal)source.GetValueOrDefault(294), 0, 10000) / 10000m;
        if (total > 0 && blockChance > 0 && blockReduction > 0 &&
            (decimal)Random.Shared.Next(10000) < blockChance * 10000m)
            total = decimal.Floor(total * (1 - blockReduction));
        // 先分配普伤，余量才作为切割飘字；这里只拆分，不产生第二次生命扣减。
        decimal normalResult = Math.Min(total, decimal.Floor(Math.Max(0, normal - defense) * multiplier));
        return (normalResult, total - normalResult);
    }
}
