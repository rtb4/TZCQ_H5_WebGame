using System.Text.Json;

namespace WebGame.Server;

/// <summary>装备图鉴八种成长丹，以明确说明保留永久使用次数和独立属性来源。</summary>
internal static class GrowthPillHelper
{
    private static readonly Dictionary<int, (int Argument, int Attack, int Defense, int Health)> Rules = new()
    {
        [119139] = (9, 135, 68, 6750), [119140] = (10, 203, 102, 10150),
        [119141] = (11, 270, 135, 13500), [119142] = (12, 675, 338, 33750),
        [119143] = (13, 1350, 675, 67500), [119144] = (14, 2700, 1350, 135000),
        [119145] = (15, 4050, 2025, 202500), [119170] = (21, 5400, 2700, 270000)
    };

    /// <summary>验证配置编号和使用类型后累计次数，isSingleUse=2不等于终身只能吃一次。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="entry">原始道具配置。</param><param name="count">本批使用数量。</param>
    public static void Use(RoleInfo role, GameConfig config, JsonElement entry, int count)
    {
        _ = config;
        int id = entry.GetProperty("id").GetInt32();
        if (!Rules.TryGetValue(id, out var rule) || entry.GetProperty("useType").GetInt32() != 69 ||
            entry.GetProperty("useArg").GetInt32() != rule.Argument || count <= 0)
            throw new GameplayException("该成长丹的属性规则尚未恢复，物品已保留。");
        role.Game.GrowthPills[id] = checked(role.Game.GrowthPills.GetValueOrDefault(id) + count);
    }

    /// <summary>由持久次数从零重建固定三攻、双防和生命，不从旧最终面板反推。</summary>
    /// <param name="role">候选或读档角色。</param><param name="config">固定配置。</param>
    /// <returns>原始组合属性编号，供唯一重算入口展开一次。</returns>
    public static KeyValuePair<int, double>[] GetAttributes(RoleInfo role, GameConfig config)
    {
        _ = config;
        List<KeyValuePair<int, double>> result = [];
        foreach ((int id, int count) in role.Game.GrowthPills.OrderBy(pair => pair.Key))
        {
            if (!Rules.TryGetValue(id, out var rule) || count <= 0)
                throw new InvalidDataException("成长丹存档包含无效来源。");
            result.Add(new(179, (double)rule.Attack * count));
            result.Add(new(180, (double)rule.Attack * count));
            result.Add(new(14, (double)rule.Defense * count));
            result.Add(new(15, (double)rule.Defense * count));
            result.Add(new(2, (double)rule.Health * count));
        }
        return result.ToArray();
    }
}
