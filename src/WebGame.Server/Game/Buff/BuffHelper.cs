namespace WebGame.Server;

/// <summary>管理持久化通用Buff的校验、来源有效性与纯属性贡献。</summary>
public static class BuffHelper
{
    /// <summary>校验角色存档中的Buff结构，损坏数据不得被当成空Buff列表或悄悄忽略。</summary>
    /// <param name="state">待读取或写入的玩法事实。</param>
    /// <exception cref="InvalidDataException">来源键、类型或数值格式不合法。</exception>
    public static void ValidateState(RoleGameState state)
    {
        if (state.Buffs is null || state.Buffs.Any(pair =>
                !IsValid(pair.Value) || pair.Key != pair.Value.Key))
            throw new InvalidDataException("角色Buff存档来源或数值无效。");
    }

    /// <summary>增加同来源Buff；有效同键默认幂等，到期后替换，可选按新记录时长续期。</summary>
    /// <param name="role">候选角色。</param><param name="buff">待加入的独立Buff事实。</param>
    /// <param name="extendDuration">同键同来源时是否从原到期点追加原持续时长。</param>
    /// <returns>新增或延长时为true；幂等未变更时为false。</returns>
    public static bool Add(RoleInfo role, BuffInfo buff, bool extendDuration = false)
    {
        ArgumentNullException.ThrowIfNull(role);
        ArgumentNullException.ThrowIfNull(buff);
        Validate(buff);
        role.Game.Buffs ??= [];
        if (!role.Game.Buffs.TryGetValue(buff.Key, out BuffInfo? existing))
        {
            role.Game.Buffs.Add(buff.Key, buff.Clone());
            return true;
        }
        Validate(existing);
        if (existing.Kind != buff.Kind || existing.SourceKind != buff.SourceKind ||
            existing.SourceId != buff.SourceId || existing.Key != buff.Key)
            throw new InvalidDataException("Buff键已被其他来源占用。");
        // 相同来源重新获得时以新事实替换过期记录，不复用已经消费完的期限。
        if (existing.ExpiresAtUnixMilliseconds != 0 &&
            existing.ExpiresAtUnixMilliseconds <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
        {
            role.Game.Buffs[buff.Key] = buff.Clone();
            return true;
        }
        if (!extendDuration)
            return false;
        if (existing.ExpiresAtUnixMilliseconds == 0)
            return false;
        if (buff.ExpiresAtUnixMilliseconds == 0)
        {
            existing.ExpiresAtUnixMilliseconds = 0;
            return true;
        }
        long duration = buff.ExpiresAtUnixMilliseconds - buff.StartedAtUnixMilliseconds;
        existing.ExpiresAtUnixMilliseconds = checked(
            Math.Max(existing.ExpiresAtUnixMilliseconds, buff.StartedAtUnixMilliseconds) + duration);
        return true;
    }

    /// <summary>按来源键移除Buff事实。</summary>
    /// <param name="role">候选角色。</param><param name="key">稳定来源键。</param>
    /// <returns>实际移除时为true。</returns>
    public static bool Remove(RoleInfo role, string key)
    {
        ArgumentNullException.ThrowIfNull(role);
        ArgumentNullException.ThrowIfNull(key);
        return role.Game.Buffs is not null && role.Game.Buffs.Remove(key);
    }

    /// <summary>清理过期、无效来源及死亡应清除的Buff，不发包、不保存。</summary>
    /// <param name="role">候选角色。</param><returns>本次是否移除任何记录。</returns>
    public static bool Prune(RoleInfo role)
    {
        ArgumentNullException.ThrowIfNull(role);
        if (role.Game.Buffs is null || role.Game.Buffs.Count == 0)
            return false;
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        string[] expired = role.Game.Buffs.Where(pair => !IsValid(pair.Value) ||
                pair.Key != pair.Value.Key ||
                pair.Value.ExpiresAtUnixMilliseconds != 0 &&
                pair.Value.ExpiresAtUnixMilliseconds <= now ||
                pair.Value.RemoveOnDeath && role.Hp <= 0 ||
                !IsSourceValid(role, pair.Value))
            .Select(pair => pair.Key).ToArray();
        foreach (string key in expired)
            role.Game.Buffs.Remove(key);
        return expired.Length > 0;
    }

    /// <summary>移除标记为切图清除的Buff。</summary>
    /// <param name="role">候选角色。</param><returns>本次是否移除任何记录。</returns>
    public static bool RemoveOnMapChange(RoleInfo role) => RemoveByPolicy(role, buff => buff.RemoveOnMapChange);

    /// <summary>移除标记为断线清除的Buff。</summary>
    /// <param name="role">候选角色。</param><returns>本次是否移除任何记录。</returns>
    public static bool RemoveOnLogout(RoleInfo role) => RemoveByPolicy(role, buff => buff.RemoveOnLogout);

    /// <summary>保留技能效果执行器并追加通用Buff贡献；百分比始终读取同一无Buff基数。</summary>
    /// <param name="role">持有通用Buff JSON事实的角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="attributes">尚未应用技能效果和通用Buff的常驻面板。</param>
    /// <param name="baseline">完整常驻无Buff面板；为null或空表时复制传入面板作为基数。</param>
    /// <returns>存在通用属性贡献时为true，不包含原有技能效果是否变更的标记。</returns>
    public static bool ApplyAttributes(RoleInfo role, GameConfig config,
        Dictionary<int, double> attributes, IReadOnlyDictionary<int, double>? baseline = null)
    {
        ArgumentNullException.ThrowIfNull(role);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(attributes);
        Dictionary<int, double> basis = baseline is null || baseline.Count == 0
            ? new(attributes)
            : baseline.ToDictionary(pair => pair.Key, pair => pair.Value);
        // 原有技能效果只执行一次；先复制基数，禁止技能效果进入通用Buff百分比计算。
        CombatEffectHelper.ApplyAttributes(role, config, attributes);
        Dictionary<int, double> fixedBuffs = [];
        List<(int Type, double Value)> percentages = [];
        List<(int Type, double Value)> finalPercentages = [];
        bool changed = false;
        foreach (BuffInfo buff in Active(role))
        {
            if (buff.Kind != BuffKind.Attribute)
                continue;
            BuffContribution contribution = BuffFactory.Create(buff.Kind).Contribute(buff);
            foreach ((int type, double value) in contribution.FixedAttributes)
            {
                attributes[type] = attributes.GetValueOrDefault(type) + value;
                fixedBuffs[type] = fixedBuffs.GetValueOrDefault(type) + value;
                foreach (int targetType in RoleAttrHelper.FinalTargets(type))
                    finalPercentages.Add((targetType, value));
                changed = true;
            }
            percentages.AddRange(contribution.PercentAttributes.Select(pair => (pair.Key, pair.Value)));
        }
        // 先汇总全部固定Buff再确定B；每项百分比均读取同一B，战斗效果不进入基数。
        foreach ((int type, double value) in fixedBuffs)
            basis[type] = basis.GetValueOrDefault(type) + value;
        foreach ((int type, double value) in percentages)
        {
            if (!basis.TryGetValue(type, out double baseValue))
                continue;
            attributes[type] = attributes.GetValueOrDefault(type) +
                Math.Truncate(baseValue * value / 10000d);
            changed = true;
        }
        // 只消费本轮实际Buff的最终比例，不重放常驻面板中已经结算过的200..208。
        Dictionary<int, double> finalBasis = new(attributes);
        foreach ((int type, double value) in finalPercentages)
        {
            attributes[type] = attributes.GetValueOrDefault(type) +
                Math.Truncate(finalBasis.GetValueOrDefault(type) * value / 10000d);
            changed = true;
        }
        return changed;
    }

    /// <summary>检查是否存在当前有效的全屏拾取能力来源。</summary>
    /// <param name="role">当前角色快照。</param><returns>至少一个有效来源时为true。</returns>
    public static bool HasFullScreenPickup(RoleInfo role) =>
        Active(role).Any(buff => buff.Kind == BuffKind.FullScreenPickup &&
            BuffFactory.Create(buff.Kind).Contribute(buff).FullScreenPickup);

    /// <summary>当前有效掉率Buff采用本地最高值规则，不猜测不同道具可叠加。</summary>
    /// <param name="role">当前角色快照。</param><returns>非负有限的最大额外倍率。</returns>
    public static double DropRateBonus(RoleInfo role)
    {
        double result = 0;
        foreach (BuffInfo buff in Active(role).Where(value => value.Kind == BuffKind.DropRate))
            result = Math.Max(result, BuffFactory.Create(buff.Kind).Contribute(buff).DropRateBonus);
        // 451105刀刀爆（TeQuan438）specAttr为空，效果按道具说明“杀怪爆率+300%”固定叠加。
        if (PrivilegeHelper.HasActive(role, BuffItemHelper.DropRatePrivilegeId))
            result = Math.Max(result, 3.0);
        return result;
    }

    /// <summary>枚举当前有效来源，不等待任何周期回调更新过期或装备状态。</summary>
    /// <param name="role">当前角色快照。</param><returns>稳定排序的当前有效Buff事实。</returns>
    private static IEnumerable<BuffInfo> Active(RoleInfo role)
    {
        ArgumentNullException.ThrowIfNull(role);
        if (role.Game.Buffs is null)
            yield break;
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        foreach ((string key, BuffInfo buff) in role.Game.Buffs
                     .OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (!IsValid(buff) || key != buff.Key || buff.StartedAtUnixMilliseconds > now ||
                buff.ExpiresAtUnixMilliseconds != 0 &&
                buff.ExpiresAtUnixMilliseconds <= now || buff.RemoveOnDeath && role.Hp <= 0 ||
                !IsSourceValid(role, buff))
                continue;
            yield return buff;
        }
    }

    /// <summary>按准确装备UID过滤已卸下或不存在的装备来源。</summary>
    /// <param name="role">候选角色。</param><param name="buff">待检查来源。</param>
    /// <returns>系统、道具来源或仍穿戴的准确装备实例有效时为true。</returns>
    private static bool IsSourceValid(RoleInfo role, BuffInfo buff) => buff.SourceKind switch
    {
        BuffSourceKind.System when buff.Key.StartsWith("dress:", StringComparison.Ordinal) =>
            DressHelper.IsActive(role, checked((int)buff.SourceId)),
        BuffSourceKind.System when buff.Key.StartsWith("title:", StringComparison.Ordinal) =>
            TitleHelper.IsActive(role, checked((int)buff.SourceId)),
        BuffSourceKind.System or BuffSourceKind.Item => true,
        BuffSourceKind.Equipment => buff.SourceId > 0 &&
            role.Game.Items.Any(item => item.Uid == buff.SourceId && item.Count == 1 && item.EquipSlot >= 0),
        _ => false
    };

    /// <summary>验证枚举、来源、期限及类型专属参数，拒绝不能安全执行的持久事实。</summary>
    /// <param name="buff">待验证Buff。</param><exception cref="InvalidDataException">字段越界或类型不匹配。</exception>
    private static void Validate(BuffInfo buff)
    {
        if (!IsValid(buff))
            throw new InvalidDataException("通用Buff字段无效或类型参数不匹配。");
    }

    /// <summary>不抛异常地检查已加载或待读取的持久Buff。</summary>
    /// <param name="buff">待检查记录。</param><returns>整个记录格式和来源组合合法时为true。</returns>
    private static bool IsValid(BuffInfo buff)
    {
        if (buff is null || string.IsNullOrWhiteSpace(buff.Key) || buff.StartedAtUnixMilliseconds < 0 ||
            buff.ExpiresAtUnixMilliseconds < 0 ||
            buff.ExpiresAtUnixMilliseconds != 0 &&
            buff.ExpiresAtUnixMilliseconds <= buff.StartedAtUnixMilliseconds ||
            !Enum.IsDefined(buff.Kind) || !Enum.IsDefined(buff.SourceKind) ||
            buff.SourceKind == BuffSourceKind.Equipment && buff.SourceId <= 0 ||
            buff.SourceKind == BuffSourceKind.Item && buff.SourceId <= 0 ||
            buff.SourceKind == BuffSourceKind.System && buff.SourceId < 0 ||
            buff.FixedAttributes is null || buff.PercentAttributes is null ||
            !buff.FixedAttributes.All(pair => pair.Key is >= 2 and <= short.MaxValue && double.IsFinite(pair.Value)) ||
            !buff.PercentAttributes.All(pair => pair.Key is >= 2 and <= short.MaxValue && double.IsFinite(pair.Value)) ||
            !double.IsFinite(buff.DropRateBonus) || buff.DropRateBonus < 0)
            return false;
        return buff.Kind switch
        {
            BuffKind.Attribute => buff.DropRateBonus == 0,
            BuffKind.FullScreenPickup => buff.FixedAttributes.Count == 0 &&
                buff.PercentAttributes.Count == 0 && buff.DropRateBonus == 0 && !buff.IsDebuff,
            BuffKind.DropRate => buff.FixedAttributes.Count == 0 &&
                buff.PercentAttributes.Count == 0 && !buff.IsDebuff,
            _ => false
        };
    }

    /// <summary>按无副作用策略谓词移除匹配记录。</summary>
    /// <param name="role">候选角色。</param><param name="predicate">清除策略。</param>
    /// <returns>本次是否移除任何记录。</returns>
    private static bool RemoveByPolicy(RoleInfo role, Func<BuffInfo, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(role);
        if (role.Game.Buffs is null || role.Game.Buffs.Count == 0)
            return false;
        string[] keys = role.Game.Buffs.Where(pair => !IsValid(pair.Value) || predicate(pair.Value))
            .Select(pair => pair.Key).ToArray();
        foreach (string key in keys)
            role.Game.Buffs.Remove(key);
        return keys.Length > 0;
    }
}
