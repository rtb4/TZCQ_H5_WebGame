namespace WebGame.Server;

/// <summary>飞剑专有伤害与昼夜奇遇公式；只读取真实已选奇遇和有效特权。</summary>
internal static class FlyingSwordCombatHelper
{
    /// <summary>识别已经明确接通的飞剑奇遇及幻化效果，不按宽泛区间借用其他技能。</summary>
    /// <param name="id">真实EffectsConfig编号。</param><returns>属于飞剑专有来源时为真。</returns>
    internal static bool IsEffect(int id) =>
        id is 273000 or 274000 or 275000 or 276000 or 277000 or
            281000 or 282000 or 283000 or 284000 or 285000 or 286000;

    /// <summary>读取当前有效飞剑特权，过期记录不授予战斗资格。</summary>
    /// <param name="role">角色事实。</param><param name="id">396至399特权号。</param>
    /// <returns>仍有效时为真。</returns>
    internal static bool HasPrivilege(RoleInfo role, int id) =>
        role.Game.Privileges.TryGetValue(id, out PrivilegeInfo? privilege) &&
        PrivilegeHelper.IsActive(privilege);

    /// <summary>按职业攻击上限、经验切割与飞剑真伤构造一次飞剑伤害，不混入主面板172。</summary>
    /// <param name="role">当前属性快照。</param><returns>非负整数伤害。</returns>
    internal static decimal Damage(RoleInfo role)
    {
        int attack = role.Job switch { 1 => 5, 2 => 7, _ => 9 };
        var attributes = role.Game.Attributes;
        return decimal.Floor(Math.Max(0, (decimal)attributes.GetValueOrDefault(attack)) *
            Math.Max(0, (decimal)attributes.GetValueOrDefault(288)) / 10000m +
            Math.Max(0, (decimal)attributes.GetValueOrDefault(68)) *
            Math.Max(0, (decimal)attributes.GetValueOrDefault(289)) / 10000m +
            Math.Max(0, (decimal)attributes.GetValueOrDefault(290)));
    }

    /// <summary>读取已学太虚斩魄技能给出的大陆上限，未学习时沿用段位推导保持旧档可玩。</summary>
    /// <param name="role">个人飞剑事实。</param><returns>允许秒杀的最高大陆。</returns>
    internal static int InstantKillMainland(RoleInfo role)
    {
        int learned = role.Game.FlyingSword.ZhanPoLevel;
        // 已经学习技能时只按技能等级判定，未学习时才回退原段位推导。
        if (learned > 0)
            return ZhanPoMainland(learned);
        return FlyingSwordHelper.Level(role) switch
        {
            <= 8 => FlyingSwordHelper.Level(role) + 7,
            9 => 15, <= 14 => 16, <= 19 => 17, _ => 18
        };
    }

    /// <summary>按配置把太虚斩魄技能等级映射为可秒杀大陆上限。</summary>
    /// <param name="level">一至二十六级，零表示未学习。</param><returns>七至十八大陆，零表示无技能。</returns>
    internal static int ZhanPoMainland(int level) => level switch
    {
        <= 0 => 0,
        <= 8 => level + 6,
        9 or 10 => 15,
        <= 15 => 16,
        <= 20 => 17,
        _ => 18
    };

    /// <summary>统一读取刀尖跳舞及暮夜增减伤，生命恰好一半时没有刀尖加成。</summary>
    /// <param name="source">实际玩家来源，召唤不借主人效果。</param>
    /// <param name="target">实际玩家受害者。</param><param name="targetIsMonster">是否为敌怪。</param>
    /// <returns>本次独立乘区。</returns>
    internal static decimal DamageMultiplier(RoleInfo? source, RoleInfo? target, bool targetIsMonster)
    {
        decimal result = 1;
        if (source is not null)
        {
            if (FlyingSwordAdventureHelper.Has(source, 13) && source.HpMax > 0 &&
                (decimal)source.Hp * 2 > source.HpMax) result *= 1.05m;
            if (targetIsMonster && IsNight(source)) result *= 1.20m;
        }
        if (target is not null && FlyingSwordAdventureHelper.Has(target, 13) && target.HpMax > 0 &&
            (decimal)target.Hp * 2 < target.HpMax) result *= .95m;
        return result;
    }

    /// <summary>计算昼夜奇遇对本次掉落的倍率，午时限定BOSS，暮夜作用于敌怪。</summary>
    /// <param name="role">掉落归属角色。</param><param name="boss">当前死亡怪是否BOSS。</param>
    /// <returns>一或二。</returns>
    internal static int DropMultiplier(RoleInfo role, bool boss) =>
        IsNight(role) || boss && IsMidday(role) ? 2 : 1;

    /// <summary>读取暮夜有效时的额外双爆万分比，地图限制仍由原掉落入口执行。</summary>
    /// <param name="role">掉落所属角色。</param><returns>零或一千。</returns>
    internal static int DoubleDropChance(RoleInfo role) => IsNight(role) ? 1000 : 0;

    /// <summary>检查UTC+8正午至午夜的准确奇遇时段。</summary>
    /// <param name="role">真实奇遇来源。</param><returns>午时奇遇生效时为真。</returns>
    internal static bool IsMidday(RoleInfo role) =>
        FlyingSwordAdventureHelper.Has(role, 43) && DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).Hour >= 12;

    /// <summary>检查UTC+8午夜至正午的准确奇遇时段。</summary>
    /// <param name="role">真实奇遇来源。</param><returns>暮夜奇遇生效时为真。</returns>
    private static bool IsNight(RoleInfo role) =>
        FlyingSwordAdventureHelper.Has(role, 44) && DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).Hour < 12;
}
