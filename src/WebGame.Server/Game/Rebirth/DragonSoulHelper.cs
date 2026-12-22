using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 不灭龙魂（客户端 DragonSoulCC，SmallFunc 系统80 的 152）。面板 DragonSoulPanel 显示
/// "不灭龙魂 N万年"、经验条与下一阶属性；每次提升消耗 DragonSoulLevelConfig[N+1].cost，
/// 随机增加 exp.min..exp.max 点经验，累计到 upExp 升一级并结转溢出。等级与经验存角色
/// Counters，跨登录持久；属性来自 DragonSoulLevelConfig[N].attrs，接入统一属性入口。
/// </summary>
internal static class DragonSoulHelper
{
    internal const int SystemId = 80;
    private const string LevelKey = "dragon-soul:lv";
    private const string ExpKey = "dragon-soul:exp";
    private const int MaxLevel = 30;

    /// <summary>当前不灭龙魂等级（万年），零级尚未激活。</summary>
    internal static int Level(RoleInfo role) =>
        Math.Clamp(role.Game.Counters.GetValueOrDefault(LevelKey), 0, MaxLevel);

    /// <summary>当前阶内经验。</summary>
    internal static int Exp(RoleInfo role) => Math.Max(0, role.Game.Counters.GetValueOrDefault(ExpKey));

    /// <summary>读取某级配置；不存在时为空。</summary>
    private static JsonElement Entry(GameConfig config, int level) =>
        config.TryEntry("DragonSoulLevelConfig", level, out JsonElement entry) ? entry : default;

    /// <summary>当前级已激活的普通属性（配置 attrs），category=2 留给 0/62 特殊属性。</summary>
    internal static IEnumerable<KeyValuePair<int, double>> Attributes(RoleInfo role, GameConfig config)
    {
        int level = Level(role);
        if (level <= 0)
            yield break;
        JsonElement entry = Entry(config, level);
        if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("attrs", out JsonElement attrs) ||
            attrs.ValueKind != JsonValueKind.Object)
            yield break;
        foreach (string key in new[] { "0", role.Job.ToString(CultureInfo.InvariantCulture) }.Distinct())
            if (attrs.TryGetProperty(key, out JsonElement rows) && rows.ValueKind == JsonValueKind.Array)
                foreach (JsonElement row in rows.EnumerateArray())
                    if (CombatEffectHelper.Number(row, "category") != 2)
                        yield return new(CombatEffectHelper.Number(row, "type"),
                            CombatEffectHelper.Number(row, "value"));
    }

    /// <summary>当前级的 category=2 功能属性，按原生 0/62 特殊属性通道同步。</summary>
    internal static IEnumerable<KeyValuePair<int, int>> SpecialAttributes(RoleInfo role, GameConfig config)
    {
        int level = Level(role);
        if (level <= 0)
            yield break;
        JsonElement entry = Entry(config, level);
        if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("attrs", out JsonElement attrs) ||
            attrs.ValueKind != JsonValueKind.Object)
            yield break;
        foreach (string key in new[] { "0", role.Job.ToString(CultureInfo.InvariantCulture) }.Distinct())
            if (attrs.TryGetProperty(key, out JsonElement rows) && rows.ValueKind == JsonValueKind.Array)
                foreach (JsonElement row in rows.EnumerateArray())
                    if (CombatEffectHelper.Number(row, "category") == 2)
                        yield return new(CombatEffectHelper.Number(row, "type"),
                            CombatEffectHelper.Number(row, "value"));
    }

    /// <summary>执行一次提升：校验并扣除下一阶消耗，随机加经验、满级结转。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定配置。</param>
    /// <returns>升级后的(等级, 经验)。</returns>
    /// <exception cref="GameplayException">已满级或配置/消耗无效。</exception>
    internal static (int Level, int Exp) Upgrade(RoleInfo role, GameConfig config)
    {
        int level = Level(role);
        JsonElement next = Entry(config, level + 1);
        if (next.ValueKind != JsonValueKind.Object)
            throw new GameplayException("不灭龙魂已达当前上限。");
        if (!next.TryGetProperty("cost", out JsonElement costs) || costs.ValueKind != JsonValueKind.Array)
            throw new GameplayException("不灭龙魂下一阶没有有效消耗配置。");
        RewardHelper.Consume(role, config, RewardHelper.Read(costs));
        int min = 1, max = 10;
        if (next.TryGetProperty("exp", out JsonElement range) && range.ValueKind == JsonValueKind.Object)
        {
            min = CombatEffectHelper.Number(range, "min", 1);
            max = CombatEffectHelper.Number(range, "max", 10);
        }
        int exp = Exp(role) + FastRandom.GetRandomInt(Math.Min(min, max), Math.Max(min, max));
        int upExp = CombatEffectHelper.Number(next, "upExp", 100);
        while (upExp > 0 && exp >= upExp && level < MaxLevel)
        {
            exp -= upExp;
            level++;
            JsonElement following = Entry(config, level + 1);
            if (following.ValueKind != JsonValueKind.Object)
            {
                exp = 0;
                break;
            }
            upExp = CombatEffectHelper.Number(following, "upExp", 100);
        }
        role.Game.Counters[LevelKey] = level;
        role.Game.Counters[ExpKey] = exp;
        return (level, exp);
    }
}
