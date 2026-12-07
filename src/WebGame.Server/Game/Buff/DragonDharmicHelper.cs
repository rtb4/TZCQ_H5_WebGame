using System.Text.Json;

namespace WebGame.Server;

/// <summary>HelpInfo191与法象UI的附体来源；只提供临时属性，不进入宝宝常驻继承。</summary>
internal static class DragonDharmicHelper
{
    internal const string Key = "dragon:dharmic";

    /// <summary>按HelpInfo191列举的玩法配置映射常驻法象地图，不按相似名称扩大场景范围。</summary>
    /// <param name="role">当前位置。</param><returns>此图明确使用常驻附体时为真。</returns>
    internal static bool IsPermanentMap(RoleInfo role) =>
        role.MapId is >= 403001 and <= 403024 or >= 403901 and <= 403924 or
            >= 38001 and <= 38010 or >= 36501 and <= 36510 or
            >= 305001 and <= 305009 or >= 305101 and <= 305109 or
            >= 405101 and <= 405145 or >= 37006 and <= 37009 or
            26001 or 302002 or 242001 or 242002 or 36900 or
            241001 or 241002 or 241003 or 241004 or
            206001 or 26702 or 26704 or 26706 or 26708 or
            405002 or 405004;

    /// <summary>按当前等级及常驻661/186重建附体；普通图只刷新已触发且仍有效的实例。</summary>
    /// <param name="role">待重算候选。</param><param name="config">固定成长配置。</param>
    /// <param name="trigger">本次真实根命中通过10%概率。</param><returns>来源有变化时为真。</returns>
    internal static bool Refresh(RoleInfo role, GameConfig config, bool trigger = false)
    {
        bool permanent = IsPermanentMap(role);
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        role.Game.Buffs.TryGetValue(Key, out BuffInfo? previous);
        if (role.Hp <= 0 || LevelGrowthHelper.Level(role, 146, 1) <= 0)
            return role.Game.Buffs.Remove(Key);
        bool alive = previous is not null &&
            (previous.ExpiresAtUnixMilliseconds == 0 || previous.ExpiresAtUnixMilliseconds > now);
        if (!permanent && !trigger && (!alive || previous!.ExpiresAtUnixMilliseconds == 0))
            return role.Game.Buffs.Remove(Key);
        // 增幅只来自无Buff来源，防止附体自身参与下一次重算放大。
        Dictionary<int, double> baseline = role.AttributeLayers.WithoutBuff;
        double strength = 1 + baseline.GetValueOrDefault(661) / 10000d;
        // HelpInfo191只明确10%概率与地图例外；基础5秒是本地规则，未宣称经过原服实测。
        long duration = checked(5000 + (long)Math.Max(0, baseline.GetValueOrDefault(186)));
        long started = trigger || previous is null ? now : previous.StartedAtUnixMilliseconds;
        long end = permanent ? 0 : trigger ? checked(now + duration) : previous!.ExpiresAtUnixMilliseconds;
        Dictionary<int, double> values = LevelGrowthHelper.Attributes(role,
                LevelGrowthHelper.Current(role, config, 146, 1))
            .GroupBy(row => row.Key).ToDictionary(group => group.Key,
                group => Math.Truncate(group.Sum(row => row.Value) * strength));
        if (previous is not null && previous.ExpiresAtUnixMilliseconds == end &&
            previous.FixedAttributes.OrderBy(row => row.Key).SequenceEqual(values.OrderBy(row => row.Key)))
            return false;
        role.Game.Buffs[Key] = new BuffInfo
        {
            Key = Key, Kind = BuffKind.Attribute, SourceKind = BuffSourceKind.System,
            SourceId = 146, StartedAtUnixMilliseconds = started, ExpiresAtUnixMilliseconds = end,
            RemoveOnDeath = true, RemoveOnLogout = true, RemoveOnMapChange = true,
            FixedAttributes = values
        };
        return true;
    }
}
