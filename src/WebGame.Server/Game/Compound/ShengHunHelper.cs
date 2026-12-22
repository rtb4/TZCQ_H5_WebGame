using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 斗战圣魂（合成族3「突破」3/1/1..80，穿戴部位134）：按当前最高阶补足角色属性。
/// 客户端圣魂面板（YuanShenExchangeBigPanel）直接展示 EquipConfig[2080xx] 的
/// baseAttr/exclusiveAttr，本体就在 ItemDescConfig[38].pos=[134] 的圣魂孔上，
/// 与本模块读的是同一份表，面板读数和服务端结算不会各说一套。
/// </summary>
internal static class ShengHunHelper
{
    /// <summary>圣魂全部阶位编号区间；EquipConfig 208001..208081 连续无缺口。</summary>
    private const int First = 208001;

    /// <summary>圣魂最高阶编号。81阶『鸿蒙·斗战圣魂』。</summary>
    private const int Last = 208081;

    /// <summary>当前最高阶圣魂编号；0表示一阶都没突破。</summary>
    /// <param name="role">当前角色。</param>
    /// <returns>背包或身上持有的最高阶2080xx编号。</returns>
    public static int Highest(RoleInfo role) =>
        role.Game.Items.Where(item => item.ItemId is >= First and <= Last)
            .Select(item => item.ItemId).DefaultIfEmpty(0).Max();

    /// <summary>当前最高阶圣魂提供的常驻属性；阶位是替换式成长，低阶不叠加。</summary>
    /// <param name="role">当前角色。</param><param name="config">固定客户端配置。</param>
    /// <returns>按 EquipConfig 的 baseAttr + exclusiveAttr 还原的属性来源。</returns>
    public static KeyValuePair<int, double>[] Attributes(RoleInfo role, GameConfig config)
    {
        int id = Highest(role);
        if (id == 0)
            return [];
        // 已经穿在圣魂孔上时由 EquipHelper 用同一份 EquipConfig 结算（还含星级与加成倍率），
        // 这里再补一遍就是双算，因此只在“持有但未穿”时兜底。
        if (role.Game.Items.Any(item => item.ItemId == id && item.EquipSlot >= 0))
            return [];
        JsonElement table = config.Table("EquipConfig");
        string key = id.ToString(CultureInfo.InvariantCulture);
        if (!table.TryGetProperty(key, out JsonElement entry))
            return [];
        string job = role.Job.ToString(CultureInfo.InvariantCulture);
        List<KeyValuePair<int, double>> result = [];
        // baseAttr 与 exclusiveAttr 的职业键同装备层：先取本职业，缺失回退全职业"0"。
        if (entry.TryGetProperty("baseAttr", out JsonElement bases) &&
            (bases.TryGetProperty(job, out JsonElement baseSource) || bases.TryGetProperty("0", out baseSource)) &&
            baseSource.ValueKind == JsonValueKind.Array)
            foreach (JsonElement row in baseSource.EnumerateArray())
                result.Add(new(row.GetProperty("type").GetInt32(),
                    Math.Truncate(row.GetProperty("value").GetDouble())));
        if (entry.TryGetProperty("exclusiveAttr", out JsonElement extras))
            foreach (string jobKey in new[] { "0", job }.Distinct())
                if (extras.TryGetProperty(jobKey, out JsonElement source) &&
                    source.ValueKind == JsonValueKind.Array)
                    foreach (JsonElement row in source.EnumerateArray())
                        result.Add(new(row.GetProperty("type").GetInt32(),
                            Math.Truncate(row.GetProperty("value").GetDouble())));
        return result.ToArray();
    }
}
