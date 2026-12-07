namespace WebGame.Server;

/// <summary>消费衣柜UI独立战斗特技与双爆规则；属性表attr已由面板重算，本模块不再叠加。</summary>
internal static class AppearanceCombatHelper
{
    /// <summary>按真实玩家来源与目标计算衣柜乘区，怪物和召唤快照不得借用其保留的主人衣柜事实。</summary>
    /// <param name="source">实际施法者为玩家时的来源快照，否则为空。</param>
    /// <param name="target">实际受击者为玩家时的当前快照，否则为空。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="targetIsMonster">受击者为场景怪物时为true，仅此时消费魔躯209/5。</param>
    /// <returns>作用于全段的倍率和仅作用172追加分量的倍率，均尚未取整。</returns>
    public static (decimal Damage, decimal TrueDamage) Multipliers(RoleInfo? source, RoleInfo? target,
        GameConfig config, bool targetIsMonster = false)
    {
        Bonuses attack = source is null ? new() : ReadBonuses(source, config);
        Bonuses defense = target is null ? new() : ReadBonuses(target, config);
        decimal increase = attack.AllIncrease, reduction = defense.AllReduction;
        decimal trueIncrease = attack.TrueIncrease, trueReduction = 0;
        if (source is not null && target is not null)
        {
            increase += attack.PlayerIncrease;
            reduction += defense.PlayerReduction;
            trueIncrease += attack.PlayerTrueIncrease;
            trueReduction += defense.PlayerTrueReduction;
            // 同名魅力之星只提供一次10%：收集总数沿衣柜历史获得事实，续时不增加件数。
            if (DressHelper.IsActive(source, 52) && ClothingCount(source, config) > ClothingCount(target, config))
                increase += .10m;
            if ((TitleHelper.IsActive(target, 70) || TitleHelper.IsActive(target, 117)) &&
                target.Game.Titles.AcquiredIds.Count > source.Game.Titles.AcquiredIds.Count)
                reduction += .10m;
        }
        // 本地乘区：同类来源相加后形成攻守乘区；最终特技另乘，保留原有93/94及187/188。
        decimal damage = Math.Max(0, 1 + increase) * Math.Max(0, 1 - reduction) *
            Math.Max(0, 1 + attack.FinalIncrease) * Math.Max(0, 1 - defense.FinalReduction);
        if (targetIsMonster && source is not null && LevelGrowthHelper.Level(source, 209, 5) > 0)
            damage *= 1.30m;
        return (damage, Math.Max(0, 1 + trueIncrease) * Math.Max(0, 1 - trueReduction));
    }

    /// <summary>计算一次死亡是否追加第二轮候选的万分比概率，不递归、不改变原候选数量。</summary>
    /// <param name="owner">死亡确认后的真实奖励归属角色。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="boss">沿MonstersConfig明确类型识别的BOSS分类。</param>
    /// <returns>0至10000的额外掉落轮次概率。</returns>
    public static int AdditionalDropChance(RoleInfo owner, GameConfig config, bool boss)
    {
        Dictionary<int, int> special = PrivilegeHelper.SpecialAttributes(owner, config);
        long chance = Math.Max(0, special.GetValueOrDefault(boss ? 35 : 69));
        bool doubled = false;
        foreach (var rule in DressHelper.SuitRules(owner, config))
        {
            // UI优先：40/2和41/2是概率翻倍，不能再把其specAttr100/300当基准叠加。
            switch ((rule.Type, rule.Count))
            {
                case (38, 3) when !boss: chance += 100; break;
                case (39, 2) when boss: chance += 300; break;
                case (38, 5): chance += 200; break;
                case (39, 4) or (40, 4) or (41, 4): chance += 100; break;
                case (40, 2) when !boss:
                case (41, 2) when boss:
                    doubled = true;
                    break;
            }
        }
        return (int)Math.Clamp(doubled ? chance * 2 : chance, 0, 10000);
    }

    /// <summary>读取已真实达成的套装特技；每件数门槛只由SuitRules选出的最高有效星级贡献一次。</summary>
    /// <param name="role">实际玩家角色，不传怪物或宝宝克隆快照。</param>
    /// <param name="config">固定衣柜配置。</param><returns>尚未形成乘区的同类特技合计。</returns>
    private static Bonuses ReadBonuses(RoleInfo role, GameConfig config)
    {
        Bonuses result = new();
        foreach (var rule in DressHelper.SuitRules(role, config))
        {
            // 只登记当前UI有明确数值的特技，绝不再次读取已进入属性层的attr或specAttr。
            switch ((rule.Type, rule.Count))
            {
                case (1, 5): result.PlayerReduction += .10m; break;
                case (3, 7): result.AllIncrease += .08m; break;
                case (4, 7): result.AllReduction += .08m; break;
                case (5, 6): result.AllIncrease += .10m; break;
                case (6, 6): result.AllReduction += .10m; break;
                case (7 or 9 or 11, 6): result.PlayerIncrease += .10m; break;
                case (8 or 10 or 12, 6): result.PlayerReduction += .10m; break;
                case (13 or 15 or 17, 6): result.PlayerIncrease += .12m; break;
                case (14 or 16, 6): result.PlayerReduction += .12m; break;
                case (18 or 20, 5): result.PlayerIncrease += .10m; break;
                case (19, 6): result.AllReduction += .08m; break;
                case (21 or 23 or 29 or 31 or 37, 6): result.PlayerReduction += .12m; break;
                case (22 or 26 or 33 or 43, 6): result.PlayerIncrease += .12m; break;
                case (24, 3): result.TrueIncrease += .10m; break;
                case (24, 6): result.AllIncrease += .10m; break;
                case (25 or 30 or 42, 6): result.PlayerTrueIncrease += .12m; break;
                case (27 or 32, 6): result.PlayerTrueReduction += .12m; break;
                case (28, 6): result.PlayerTrueReduction += .08m; break;
                case (34, 3): result.PlayerTrueIncrease += .10m; break;
                case (34, 6): result.PlayerIncrease += .10m; break;
                case (35, 7): result.PlayerIncrease += .08m; break;
                case (36, 5): result.FinalReduction += .05m; break;
                case (36, 9): result.FinalIncrease += .05m; break;
            }
        }
        return result;
    }

    /// <summary>按真实pos1统计历史获得的角色衣服，不将武器、光环等其他装扮当作角色衣服。</summary>
    /// <param name="role">实际玩家角色。</param><param name="config">固定衣柜配置。</param>
    /// <returns>去重获得的角色衣服数量。</returns>
    private static int ClothingCount(RoleInfo role, GameConfig config)
    {
        AppearanceConfigCache cache = AppearanceConfigCache.For(config);
        return role.Game.Dress.AcquiredIds.Count(id => cache.Dresses.TryGetValue(id, out var entry) &&
            AppearanceConfigHelper.Int(entry, "pos") == 1);
    }

    /// <summary>一次结算临时汇总的原始特技比例，不写回角色状态。</summary>
    private sealed class Bonuses
    {
        /// <summary>所有伤害增加比例。</summary>
        public decimal AllIncrease;
        /// <summary>所有伤害减少比例。</summary>
        public decimal AllReduction;
        /// <summary>对玩家所有伤害增加比例。</summary>
        public decimal PlayerIncrease;
        /// <summary>受玩家所有伤害减少比例。</summary>
        public decimal PlayerReduction;
        /// <summary>对所有目标172真伤增加比例。</summary>
        public decimal TrueIncrease;
        /// <summary>对玩家172真伤增加比例。</summary>
        public decimal PlayerTrueIncrease;
        /// <summary>受玩家172真伤减少比例。</summary>
        public decimal PlayerTrueReduction;
        /// <summary>最终增加独立乘区。</summary>
        public decimal FinalIncrease;
        /// <summary>最终减少独立乘区。</summary>
        public decimal FinalReduction;
    }
}
