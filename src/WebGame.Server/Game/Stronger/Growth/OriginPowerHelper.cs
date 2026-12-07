using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>本源之力四系元珠、经验、大道与共鸣，沿原生139系协议。</summary>
internal static class OriginPowerHelper
{
    /// <summary>读取子分支的已保存等级。</summary>
    /// <param name="role">角色。</param><param name="type">本源系1..4。</param><param name="id">神火/元神/肉身1..3。</param>
    /// <returns>当前等级。</returns>
    internal static int Level(RoleInfo role, int type, int id) => role.Game.Counters.GetValueOrDefault(Key(type, id, "level"));

    /// <summary>读取元珠经验。</summary>
    /// <param name="role">角色。</param><param name="type">本源系。</param><param name="id">子分支。</param><returns>当前经验。</returns>
    internal static int Experience(RoleInfo role, int type, int id) => role.Game.Counters.GetValueOrDefault(Key(type, id, "exp"));

    /// <summary>读取大道已保存等级。</summary>
    /// <param name="role">角色。</param><param name="type">本源系。</param><returns>当前大道。</returns>
    internal static int DaoLevel(RoleInfo role, int type) => role.Game.Counters.GetValueOrDefault($"stronger:origin:{type}:dao");

    /// <summary>读取元珠共鸣当前档。</summary>
    /// <param name="role">角色。</param><param name="id">共鸣1..3。</param><returns>当前档。</returns>
    internal static int SuitLevel(RoleInfo role, int id) => role.Game.Counters.GetValueOrDefault($"stronger:origin:suit:{id}");

    /// <summary>按固定元珠经验事件执行一次点亮；没有权重的候选等权，满级分支不继续占用概率。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定本源表。</param><param name="type">准确本源系。</param>
    /// <returns>本次元珠事件编号和受影响分支。</returns>
    internal static (int Bead, int[] Ids) Upgrade(RoleInfo role, GameConfig config, int type)
    {
        Require(role, config, type);
        JsonElement branches = config.Table("PrimordialPowerLvConfig").GetProperty(Text(type));
        int[] available = branches.EnumerateObject().Where(branch =>
            branch.Value.GetProperty(Text(Level(role, type, int.Parse(branch.Name, CultureInfo.InvariantCulture))))
                .TryGetProperty("expMax", out _)).Select(branch => int.Parse(branch.Name, CultureInfo.InvariantCulture)).ToArray();
        if (available.Length == 0) throw new GameplayException("该系本源已全部满级。");
        RewardHelper.Consume(role, config, RewardHelper.Read(config.Table("PrimordialPowerDropConfig").GetProperty(Text(type)).GetProperty("cost")));
        JsonElement[] events = config.Table("PrimordialPowerExpConfig").GetProperty(Text(type)).EnumerateObject().Select(pair => pair.Value)
            .Where(row => !row.TryGetProperty("id", out JsonElement ids) || ids.EnumerateArray().Any(value => available.Contains(value.GetInt32()))).ToArray();
        JsonElement selected = events[Random.Shared.Next(events.Length)];
        List<int> changed = [];
        if (selected.TryGetProperty("id", out JsonElement targets))
            foreach (int id in targets.EnumerateArray().Select(value => value.GetInt32()).Where(available.Contains))
            {
                int level = Level(role, type, id), exp = checked(Experience(role, type, id) + CombatEffectHelper.Number(selected, "addExp"));
                JsonElement levels = branches.GetProperty(Text(id));
                while (levels.GetProperty(Text(level)).TryGetProperty("expMax", out JsonElement maximum) && exp >= maximum.GetInt32())
                {
                    exp -= maximum.GetInt32();
                    level++;
                }
                role.Game.Counters[Key(type, id, "level")] = level;
                role.Game.Counters[Key(type, id, "exp")] = exp;
                changed.Add(id);
            }
        return (CombatEffectHelper.Number(selected, "index"), changed.ToArray());
    }

    /// <summary>按当前大道层成本升级一层，满级请求在消费前拒绝。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定本源配置。</param><param name="type">本源系。</param>
    internal static void UpgradeDao(RoleInfo role, GameConfig config, int type)
    {
        Require(role, config, type);
        int level = DaoLevel(role, type);
        JsonElement levels = config.Table("PrimordialPowerDaoConfig").GetProperty(Text(type));
        if (!levels.TryGetProperty(Text(level + 1), out _)) throw new GameplayException("该大道已满级。");
        JsonElement current = levels.GetProperty(Text(level));
        RewardHelper.Consume(role, config, RewardHelper.Read(current.GetProperty("cost")));
        role.Game.Counters[$"stronger:origin:{type}:dao"] = level + 1;
    }

    /// <summary>全部四系同类分支达到准确等级后激活共鸣，不以已点击次数冒充条件。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定共鸣表。</param><param name="id">真实共鸣类别。</param>
    internal static void UpgradeSuit(RoleInfo role, GameConfig config, int id)
    {
        Require(role, config, 1);
        if (!config.Table("PrimordialPowerSuitConfig").TryGetProperty(Text(id), out JsonElement levels) ||
            !levels.TryGetProperty(Text(SuitLevel(role, id) + 1), out JsonElement next)) throw new GameplayException("本源共鸣已满级或编号无效。");
        int required = CombatEffectHelper.Number(next, "needLv");
        if (Enumerable.Range(1, 4).Any(type => Level(role, type, id) < required))
            throw new GameplayException("全部四系尚未达到共鸣所需等级。");
        role.Game.Counters[$"stronger:origin:suit:{id}"] = SuitLevel(role, id) + 1;
    }

    /// <summary>输出各系当前层、大道和共鸣；大道倍率只增强本系标记baseRateAttr的固定值。</summary>
    /// <param name="role">真实成长事实。</param><param name="config">固定表。</param><returns>独立常驻来源。</returns>
    internal static IEnumerable<KeyValuePair<int, double>> Attributes(RoleInfo role, GameConfig config)
    {
        foreach (JsonProperty family in config.Table("PrimordialPowerLvConfig").EnumerateObject())
        {
            int type = int.Parse(family.Name, CultureInfo.InvariantCulture);
            JsonElement dao = config.Table("PrimordialPowerDaoConfig").GetProperty(family.Name).GetProperty(Text(DaoLevel(role, type)));
            var daoAttributes = ReadAttributes(role, dao).ToArray();
            double rate = daoAttributes.Where(pair => pair.Key == 674).Sum(pair => pair.Value);
            foreach (var attribute in daoAttributes) yield return attribute;
            foreach (JsonProperty branch in family.Value.EnumerateObject())
            {
                int id = int.Parse(branch.Name, CultureInfo.InvariantCulture);
                JsonElement current = branch.Value.GetProperty(Text(Level(role, type, id)));
                bool amplified = branch.Value.GetProperty("0").TryGetProperty("baseRateAttr", out JsonElement rates) &&
                    rates.EnumerateArray().Any(value => value.GetInt32() == 674);
                foreach (var attribute in ReadAttributes(role, current))
                    yield return new(attribute.Key, amplified ? Math.Truncate(attribute.Value * (1 + rate / 10000d)) : attribute.Value);
            }
        }
        foreach (JsonProperty suit in config.Table("PrimordialPowerSuitConfig").EnumerateObject())
            foreach (var attribute in ReadAttributes(role, suit.Value.GetProperty(Text(SuitLevel(role, int.Parse(suit.Name, CultureInfo.InvariantCulture))))))
                yield return attribute;
    }

    /// <summary>读取本源配置的attr职业字典，区别于LevelTemplate的attrs字段。</summary>
    /// <param name="role">角色。</param><param name="entry">准确配置层。</param><returns>原始属性。</returns>
    private static IEnumerable<KeyValuePair<int, double>> ReadAttributes(RoleInfo role, JsonElement entry)
    {
        if (!entry.TryGetProperty("attr", out JsonElement attrs) || attrs.ValueKind != JsonValueKind.Object) yield break;
        foreach (string job in new[] { "0", Text(role.Job) }.Distinct())
            if (attrs.TryGetProperty(job, out JsonElement rows))
                foreach (JsonElement row in rows.EnumerateArray()) yield return new(CombatEffectHelper.Number(row, "type"), row.GetProperty("value").GetDouble());
    }

    /// <summary>统一验证本源资格，查询不能绕过操作时个人大陆和入口事实。</summary>
    /// <param name="role">真实角色。</param><param name="config">固定表。</param><param name="type">本源类别。</param>
    private static void Require(RoleInfo role, GameConfig config, int type)
    {
        if (!role.Game.OpenSystems.Contains(702) ||
            !config.Table("PrimordialPowerLvConfig").TryGetProperty(Text(type), out _))
            throw new GameplayException("本源之力未开放或类别无效。");
    }

    /// <summary>生成本源分支事实键。</summary><param name="type">系。</param><param name="id">分支。</param>
    /// <param name="field">字段。</param><returns>独立稳定键。</returns>
    private static string Key(int type, int id, string field) => $"stronger:origin:{type}:{id}:{field}";

    /// <summary>生成固定文化配置键。</summary><param name="value">编号。</param><returns>十进制键。</returns>
    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);
}
