using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>普通十部位装备强化及全身共鸣，独立于127系列高级配饰强化。</summary>
internal static class EquipEnhanceHelper
{
    internal const string Prefix = "stronger:enhance:";

    /// <summary>枚举普通强化表中的真实部位，不把高级配饰11/12..16混入本目录。</summary>
    /// <param name="config">固定客户端配置。</param><returns>按编号稳定排列的强化部位。</returns>
    internal static int[] Positions(GameConfig config) => config.Table("EnhanceLevelConfig")
        .EnumerateObject().Select(pair => int.Parse(pair.Name, CultureInfo.InvariantCulture)).Order().ToArray();

    /// <summary>读取独立保存的部位强化星级，零表示尚未强化。</summary>
    /// <param name="role">角色事实。</param><param name="position">普通装备部位。</param>
    /// <returns>当前强化星级。</returns>
    internal static int Level(RoleInfo role, int position) =>
        role.Game.Counters.GetValueOrDefault(Prefix + "part:" + position);

    /// <summary>读取已经手动激活的全身强化共鸣等级。</summary>
    /// <param name="role">角色事实。</param><returns>当前已激活档位，未激活为零。</returns>
    internal static int SuitLevel(RoleInfo role) => role.Game.Counters.GetValueOrDefault(Prefix + "suit");

    /// <summary>所有普通部位共同达到的星级；缺失的部位始终按零参与。</summary>
    /// <param name="role">角色事实。</param><param name="config">真实强化部位表。</param>
    /// <returns>全部部位的最低当前星级。</returns>
    internal static int MinimumLevel(RoleInfo role, GameConfig config) =>
        Positions(config).Select(position => Level(role, position)).DefaultIfEmpty(0).Min();

    /// <summary>消费目标星级成本后固定一次结果；保护只阻止失败降级，不把成功率变为必成。</summary>
    /// <param name="role">保存失败即整体丢弃的角色候选。</param><param name="config">强化表。</param>
    /// <param name="position">0..9真实配置部位。</param><param name="protect">客户端保护选项，只允许0或1。</param>
    /// <returns>成功为一，失败为零；失败消耗与最终星级仍同次提交。</returns>
    internal static int Upgrade(RoleInfo role, GameConfig config, int position, int protect)
    {
        RequireOpen(role);
        if (protect is not (0 or 1) || !Positions(config).Contains(position))
            throw new GameplayException("普通装备强化部位或保护选项无效。");
        JsonElement levels = config.Table("EnhanceLevelConfig").GetProperty(Text(position));
        int level = Level(role, position);
        if (level < 0 || level > 0 && !levels.TryGetProperty(Text(level), out _))
            throw new InvalidDataException("普通装备强化星级存档无效。");
        if (!levels.TryGetProperty(Text(checked(level + 1)), out JsonElement next))
            throw new GameplayException("该部位普通装备强化已达上限。");
        int rate = CombatEffectHelper.Number(next, "rate");
        if (rate is < 0 or > 10000)
            throw new InvalidDataException("普通装备强化成功率配置无效。");
        bool safe = CombatEffectHelper.Number(next, "notDown") != 0;
        List<RewardInfo> costs = ReadCosts(next.GetProperty("costs")).ToList();
        if (protect == 1 && !safe && next.TryGetProperty("proCosts", out JsonElement protection))
            costs.AddRange(ReadCosts(protection));
        // 基础和保护费用一次性验证，不能先扣材料后才发现保护货币不足。
        RewardHelper.Consume(role, config, costs);
        bool success = RandomNumberGenerator.GetInt32(10000) < rate;
        // 本服补缺：无保护失败降一星，五的整倍数为保底；零额保护的安全点不会降级。
        int after = success ? checked(level + 1) :
            protect == 1 || safe ? level : Math.Max(level / 5 * 5, level - 1);
        role.Game.Counters[Prefix + "part:" + position] = after;
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("equip-enhance", position,
            success ? 1 : 0, role.MapId));
        return success ? 1 : 0;
    }

    /// <summary>按普通十部位最低星级手动激活下一层共鸣，不授予已领取层的第二份属性。</summary>
    /// <param name="role">独立角色候选。</param><param name="config">当前共鸣档位配置。</param>
    internal static void UpgradeSuit(RoleInfo role, GameConfig config)
    {
        RequireOpen(role);
        int current = SuitLevel(role);
        if (current < 0 || current > 0 &&
            !config.Table("EnhanceSuitConfig").TryGetProperty(Text(current), out _))
            throw new InvalidDataException("普通强化共鸣存档无效。");
        if (!config.Table("EnhanceSuitConfig").TryGetProperty(Text(checked(current + 1)), out JsonElement next))
            throw new GameplayException("普通强化共鸣已达上限。");
        if (MinimumLevel(role, config) < CombatEffectHelper.Number(next, "needLv"))
            throw new GameplayException("普通装备全身强化星级不足。");
        if (next.TryGetProperty("costs", out JsonElement costs))
            RewardHelper.Consume(role, config, ReadCosts(costs));
        // 共鸣为已经激活的永久事实，后续未保护强化失败不撤销激活或反复领奖。
        role.Game.Counters[Prefix + "suit"] = checked(current + 1);
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("equip-enhance-suit",
            current + 1, 1, role.MapId));
    }

    /// <summary>从各部位当前星级和唯一已激活共鸣档重建常驻属性，不累计历史层。</summary>
    /// <param name="role">真实角色事实。</param><param name="config">普通强化配置。</param>
    /// <returns>普通属性编号和值；百分比继续由统一角色属性入口独立结算。</returns>
    internal static IEnumerable<KeyValuePair<int, double>> Attributes(RoleInfo role, GameConfig config)
    {
        foreach (int position in Positions(config))
        {
            int level = Level(role, position);
            if (level == 0) continue;
            if (level < 0 || !config.Table("EnhanceLevelConfig").GetProperty(Text(position))
                    .TryGetProperty(Text(level), out JsonElement row))
                throw new InvalidDataException("普通装备强化星级存档超出配置。");
            foreach (var attribute in ReadAttributes(role, row))
                yield return attribute;
        }
        int suit = SuitLevel(role);
        if (suit == 0) yield break;
        if (suit < 0 || !config.Table("EnhanceSuitConfig").TryGetProperty(Text(suit), out JsonElement current))
            throw new InvalidDataException("普通强化共鸣存档超出配置。");
        foreach (var attribute in ReadAttributes(role, current))
            yield return attribute;
    }

    /// <summary>收集通用及当前职业属性，UI的spec展示样式不等于特殊属性命名空间。</summary>
    /// <param name="role">当前职业角色。</param><param name="row">准确部位或共鸣档。</param>
    /// <returns>保留各来源的普通属性行。</returns>
    private static IEnumerable<KeyValuePair<int, double>> ReadAttributes(RoleInfo role, JsonElement row)
    {
        JsonElement attributes = row.GetProperty("attr");
        foreach (string key in new[] { "0", Text(role.Job) }.Distinct())
            if (attributes.TryGetProperty(key, out JsonElement branch))
                foreach (JsonElement attribute in branch.EnumerateArray())
                    yield return new(CombatEffectHelper.Number(attribute, "type"),
                        attribute.GetProperty("value").GetDouble());
    }

    /// <summary>过滤配置明确的零额保护费用，负值仍作为错误拒绝，避免正数支付器误拒免费项。</summary>
    /// <param name="array">真实costs或proCosts。</param><returns>待统一支付的全部正数成本。</returns>
    private static IEnumerable<RewardInfo> ReadCosts(JsonElement array)
    {
        foreach (RewardInfo cost in RewardHelper.Read(array))
        {
            if (cost.Count < 0)
                throw new InvalidDataException("普通强化消耗不能为负数。");
            if (cost.Count > 0)
                yield return cost;
        }
    }

    /// <summary>查询可以初始化空状态，实际升级必须符合当前角色系统677开放事实。</summary>
    /// <param name="role">已计算系统入口的候选。</param>
    private static void RequireOpen(RoleInfo role)
    {
        if (!role.Game.OpenSystems.Contains(677))
            throw new GameplayException("普通装备强化尚未开放。");
    }

    /// <summary>稳定格式化配置编号，避免系统区域设置影响JSON键。</summary>
    /// <param name="value">整数编号。</param><returns>不带分隔符的十进制文本。</returns>
    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);
}
