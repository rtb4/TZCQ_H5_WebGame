namespace WebGame.Server;

/// <summary>创灭两系攻防、神命和融合生命周期，不将神命写入普通生命属性。</summary>
internal static class CreationCombatHelper
{
    /// <summary>检查死亡前可触发的已解锁融合及独立冷却。</summary>
    /// <param name="role">当前角色。</param><returns>具有神命并且冷却就绪时为真。</returns>
    internal static bool CanFuse(RoleInfo role) => role.Combat.Stronger.CreationForm == 0 &&
        role.Game.OpenSystems.Contains(1070) && role.Game.Counters.GetValueOrDefault("mainland:choice") is >= 1 and <= 3 &&
        role.Game.Attributes.GetValueOrDefault(867) > 0 &&
        role.Game.Counters.GetValueOrDefault("stronger:cd:fusion") <= DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>分别计算创世及灭界分量，专属伤害不享受普通伤害的融合减免。</summary>
    /// <param name="source">真实来源。</param><param name="target">目标面板。</param>
    /// <param name="useUnchosenBranches">未做创世/灭界选择时是否允许两条分支都参与；
    /// 飞升之路不经过大陆选择流程，不能因此恒零伤害。</param>
    /// <returns>两个独立向下取整后的分量。</returns>
    internal static (decimal Create, decimal Destroy) Damage(RoleInfo source,
        IReadOnlyDictionary<int, double> target, bool useUnchosenBranches = false)
    {
        bool unchosen = useUnchosenBranches && source.Game.Counters.GetValueOrDefault("mainland:choice") == 0;
        decimal create = unchosen || CreationGrowthHelper.IsBranchUnlocked(source, 1)
            ? Component(source.Game.Attributes, target, 868, 870, 872, 874, 878, 880) : 0;
        decimal destroy = unchosen || CreationGrowthHelper.IsBranchUnlocked(source, 2)
            ? Component(source.Game.Attributes, target, 869, 871, 873, 875, 879, 881) : 0;
        return (create, destroy);
    }

    /// <summary>固定一次命中的两项独立天赋概率，濒死预判与最终候选不能重新抽取。</summary>
    /// <returns>本次伤害共享的承伤概率结果。</returns>
    internal static CreationDefenseRolls RollDefense() =>
        new(StrongerCombatHelper.Roll(.50m), StrongerCombatHelper.Roll(.50m));

    /// <summary>一击内复用的创世伤害上限及神盾触发结果，不包含任何可变角色状态。</summary>
    /// <param name="Cap">创世承伤上限的本次概率结果。</param>
    /// <param name="Shield">创世神盾的本次概率结果。</param>
    internal readonly record struct CreationDefenseRolls(bool Cap, bool Shield);

    /// <summary>将普通生命承伤和创灭神命承伤分开结算，避免融合期间继续扣普通生命。</summary>
    /// <param name="role">待保存角色。</param><param name="normal">普通生命防御后的伤害。</param>
    /// <param name="create">创世分量。</param><param name="destroy">灭界分量。</param>
    /// <param name="rolls">同一击预判和提交共用的概率；缺省保留单次直接结算的行为。</param>
    /// <returns>普通生命损失、神命损失和形态变化结果。</returns>
    internal static CreationDamageResult Defend(RoleInfo role, decimal normal, decimal create, decimal destroy,
        CreationDefenseRolls? rolls = null)
    {
        StrongerCombatState state = role.Combat.Stronger;
        bool fused = false;
        if (state.CreationForm == 0 && normal + create + destroy >= role.Hp && CanFuse(role))
        {
            state.CreationForm = role.Game.Counters.GetValueOrDefault("mainland:choice");
            decimal max = Math.Max(0, (decimal)role.Game.Attributes.GetValueOrDefault(867));
            role.Combat.Resources[866] = max;
            fused = true;
            // UI未给持续时间时依神命结束；有明确882时才设置截止时间。
            long duration = (long)Math.Max(0, role.Game.Attributes.GetValueOrDefault(882));
            state.CreationEnd = duration > 0 ? checked(Environment.TickCount64 + duration) : 0;
            int reduction = (CreationGrowthHelper.IsActive(role, 258, 4) ? 30 : 0) +
                (CreationGrowthHelper.IsActive(role, 259, 4) ? 30 : 0);
            int cooldown = (int)Math.Max(0, role.Game.Attributes.GetValueOrDefault(883));
            StrongerCombatHelper.Cooldown(role, "fusion", Math.Max(0, (cooldown > 0 ? cooldown : 15) - reduction));
        }
        if (state.CreationForm == 0)
            return new(normal + create + destroy, 0, false);
        long now = Environment.TickCount64;
        decimal maximum = (decimal)role.Game.Attributes.GetValueOrDefault(867);
        decimal current = role.Combat.Resources.GetValueOrDefault(866);
        if (create + destroy > 0 && CreationGrowthHelper.IsActive(role, 258, 2) &&
            (rolls?.Cap ?? StrongerCombatHelper.Roll(.50m)) &&
            StrongerCombatHelper.Cooldown(role, "creation:cap", 120))
            state.Ends["creation:cap"] = now + 5000;
        if (current < maximum * .50m && create + destroy > 0 &&
            CreationGrowthHelper.IsActive(role, 258, 5) &&
            (rolls?.Shield ?? StrongerCombatHelper.Roll(.50m)) &&
            StrongerCombatHelper.Cooldown(role, "creation:shield", 120))
            state.Ends["creation:shield"] = now + 2000;
        if (create > 0 && StrongerCombatHelper.Active(role, "creation:shield")) create = 1;
        if (StrongerCombatHelper.Active(role, "creation:cap"))
        {
            create = Math.Min(create, decimal.Floor(maximum * .05m));
            destroy = Math.Min(destroy, decimal.Floor(maximum * .05m));
        }
        // 融合时普通伤害减免90%，创灭专属伤害全额扣神命；首次致死命中也由神命承接。
        decimal soulDamage = decimal.Floor(normal * .10m) + create + destroy;
        decimal soulDamageTaken = Math.Min(current, soulDamage);
        current = Math.Max(0, current - soulDamage);
        role.Combat.Resources[866] = current;
        if (current <= 0)
        {
            state.CreationForm = 0;
            state.CreationEnd = 0;
            return new(role.Hp, soulDamageTaken, fused);
        }
        return new(fused ? Math.Max(0, role.Hp - 1) : 0, soulDamageTaken, fused);
    }

    /// <summary>描述一次创灭承伤对普通生命和神命的独立损耗。</summary>
    /// <param name="HealthDamage">从普通生命扣除的数值。</param>
    /// <param name="SoulDamage">从创灭神命扣除的数值。</param>
    /// <param name="FormChanged">本次是否进入或离开融合形态。</param>
    internal readonly record struct CreationDamageResult(decimal HealthDamage, decimal SoulDamage, bool FormChanged);

    /// <summary>所属100ms时钟推进回春，不为每项天赋创建计时器。</summary>
    /// <param name="role">持有者独立候选。</param><param name="now">单调毫秒。</param>
    /// <returns>神命或形态发生改变时为真。</returns>
    internal static bool Tick(RoleInfo role, long now)
    {
        StrongerCombatState state = role.Combat.Stronger;
        if (state.CreationForm == 0 || role.Hp <= 0)
            return false;
        if (state.CreationEnd > 0 && state.CreationEnd <= now)
        {
            state.CreationForm = 0;
            state.CreationEnd = 0;
            role.Combat.Resources[866] = 0;
            return true;
        }
        decimal maximum = (decimal)role.Game.Attributes.GetValueOrDefault(867);
        decimal current = role.Combat.Resources.GetValueOrDefault(866);
        if (current < maximum * .30m && CreationGrowthHelper.IsActive(role, 258, 3) &&
            StrongerCombatHelper.Cooldown(role, "creation:recover", 120))
        {
            state.Ends["creation:recover"] = now + 5000;
            state.RecoveryNext = now + 1000;
        }
        bool changed = false;
        long end = state.Ends.GetValueOrDefault("creation:recover");
        while (state.RecoveryNext > 0 && state.RecoveryNext <= now && state.RecoveryNext <= end)
        {
            current = Math.Min(maximum, current + decimal.Floor(maximum * .06m));
            state.RecoveryNext += 1000;
            changed = true;
        }
        role.Combat.Resources[866] = current;
        return changed;
    }

    /// <summary>计算一系独立攻防及最终乘区，全部使用当前准确面板。</summary>
    /// <param name="source">攻击面板。</param><param name="target">防御面板。</param>
    /// <param name="attack">攻击号。</param><param name="defense">防御号。</param>
    /// <param name="increase">加成号。</param><param name="reduction">减免号。</param>
    /// <param name="finalIncrease">最终加成号。</param><param name="finalReduction">最终减免号。</param>
    /// <returns>非负整数伤害。</returns>
    private static decimal Component(IReadOnlyDictionary<int, double> source, IReadOnlyDictionary<int, double> target,
        int attack, int defense, int increase, int reduction, int finalIncrease, int finalReduction) =>
        decimal.Floor(Math.Max(0, (decimal)source.GetValueOrDefault(attack) - (decimal)target.GetValueOrDefault(defense)) *
            Math.Max(0, 1 + (decimal)source.GetValueOrDefault(increase) / 10000m) *
            Math.Max(0, 1 - (decimal)target.GetValueOrDefault(reduction) / 10000m) *
            Math.Max(0, 1 + (decimal)source.GetValueOrDefault(finalIncrease) / 10000m) *
            Math.Max(0, 1 - (decimal)target.GetValueOrDefault(finalReduction) / 10000m));
}
