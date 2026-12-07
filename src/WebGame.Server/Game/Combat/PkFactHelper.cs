using System.Text.Json;

namespace WebGame.Server;

/// <summary>保存上古圣体实际增加的罪恶值与原生姓名颜色；不虚构死亡财产惩罚。</summary>
internal static class PkFactHelper
{
    /// <summary>读取角色已提交罪恶值，普通新角色从零开始。</summary>
    /// <param name="role">角色事实。</param><returns>非负罪恶值。</returns>
    internal static int Value(RoleInfo role) => Math.Max(0, role.Game.Counters.GetValueOrDefault("pk:value"));

    /// <summary>读取已经按固定PkColorConfig阈值保存的颜色编号。</summary>
    /// <param name="role">角色事实。</param><returns>原生颜色，默认白名1。</returns>
    internal static int Color(RoleInfo role) => role.Game.Counters.GetValueOrDefault("pk:color", 1);

    /// <summary>在受击候选内增加真实罪恶值，使用配置阈值确定颜色，不以技能状态代替人物事实。</summary>
    /// <param name="role">待保存受害角色。</param><param name="config">固定颜色及上限配置。</param>
    /// <param name="amount">UI明确的罪恶增量。</param>
    internal static void Add(RoleInfo role, GameConfig config, int amount)
    {
        JsonElement[] colors = config.Table("PkColorConfig").EnumerateObject()
            .Select(property => property.Value).OrderBy(row => row.GetProperty("limit")[0].GetInt32()).ToArray();
        int maximum = colors.Max(row => row.GetProperty("limit")[1].GetInt32());
        int value = (int)Math.Min(maximum, (long)Value(role) + Math.Max(0, amount));
        role.Game.Counters["pk:value"] = value;
        role.Game.Counters["pk:color"] = colors.Last(row => value >= row.GetProperty("limit")[0].GetInt32())
            .GetProperty("index").GetInt32();
    }
}
