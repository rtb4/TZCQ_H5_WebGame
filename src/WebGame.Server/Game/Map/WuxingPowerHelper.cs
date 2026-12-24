using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WebGame.Server;

/// <summary>五行之力（801庚金/802青木/803癸水/804离火/805厚土）的原服口径：已穿戴五行装备按物品说明累加。</summary>
/// <remarks>
/// 反查全部固定配置后确认：801~805 没有任何数值型 attrs 直接投放，唯一出处是五行装备
/// （ItemConfig 410100~410150 / 410200~ / … / 411100~411250）的 attrs2 说明文字，
/// 例如 410101 写“青木之力：10、葵水之力：5”，410150 写“青木之力：120000、葵水之力：60000”。
/// 也就是说原服的面板值 = 各部位说明值的和，与强化等级无关（强化 28 的 LevelTemplate28
/// 只给 2~13 常规属性）。ScenesConfig 2001xx~2005xx 的 cond[0] type27 门槛（最高 262000）
/// 正是靠高阶装备（50阶单件 120000）才够，因此这里严格照说明文字累加，不做任何放大或近似。
/// </remarks>
internal static class WuxingPowerHelper
{
    /// <summary>五行之力的属性号区间：801庚金 … 805厚土（AttrPowerConfig）。</summary>
    internal const int FirstElement = 801, LastElement = 805;

    /// <summary>五行装备的十二个穿戴部位（EquipTypeConfig 227~238，青木之盔 … 阳极之神甲）。</summary>
    internal const int FirstSlot = 227, LastSlot = 238;

    private static readonly Regex PowerTip = new(@"((?:庚金|青木|葵水|癸水|离火|厚土)之力)：(\d+)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly ConcurrentDictionary<int, double[]> ItemCache = new();

    /// <summary>把说明文字里的元素名映射到 801~805；未知名称返回0。</summary>
    /// <param name="name">说明文字中的元素名，如“庚金”“葵水”。</param>
    /// <returns>属性号或0。</returns>
    private static int ElementOf(string name) => name.Replace("之力", "") switch
    {
        "庚金" => 801,
        "青木" => 802,
        "葵水" or "癸水" => 803,
        "离火" => 804,
        "厚土" => 805,
        _ => 0
    };

    /// <summary>读取单件五行装备说明里的五系数值；非五行装备返回全零。</summary>
    /// <param name="config">固定客户端配置。</param><param name="itemId">物品编号。</param>
    /// <returns>长度5的数组，下标0~4对应801~805。</returns>
    private static double[] ItemPower(GameConfig config, int itemId) => ItemCache.GetOrAdd(itemId, id =>
    {
        double[] values = new double[5];
        if (!config.TryEntry("ItemConfig", id,
                out JsonElement item) ||
            !item.TryGetProperty("attrs2", out JsonElement tips) || tips.ValueKind != JsonValueKind.Array)
            return values;
        foreach (JsonElement tip in tips.EnumerateArray())
        {
            if (tip.ValueKind != JsonValueKind.String) continue;
            foreach (Match match in PowerTip.Matches(tip.GetString() ?? ""))
            {
                int element = ElementOf(match.Groups[1].Value);
                if (element == 0) continue;
                if (!double.TryParse(match.Groups[2].Value, NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out double value))
                    continue;
                values[element - FirstElement] += value;
            }
        }
        return values;
    });

    /// <summary>已穿戴的五行装备件数。</summary>
    /// <param name="role">权威角色。</param>
    /// <returns>227~238 部位上的装备数量。</returns>
    internal static int WornPieces(RoleInfo role)
    {
        int worn = 0;
        foreach (ItemInfo item in role.Game.Items)
            if (item.Count > 0 && item.EquipSlot is >= FirstSlot and <= LastSlot)
                worn++;
        return worn;
    }

    /// <summary>按已穿戴五行装备累加五系五行之力。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定客户端配置。</param>
    /// <returns>长度5的数组，下标0~4对应801~805。</returns>
    internal static double[] Power(RoleInfo role, GameConfig config)
    {
        double[] total = new double[5];
        foreach (ItemInfo item in role.Game.Items)
        {
            if (item.Count <= 0 || item.EquipSlot is < FirstSlot or > LastSlot) continue;
            double[] values = ItemPower(config, item.ItemId);
            for (int index = 0; index < total.Length; index++) total[index] += values[index];
        }
        return total;
    }

    /// <summary>转成属性来源列表；即使数值为零也要下发。</summary>
    /// <remarks>
    /// 场景条件里的 type27 会用 role.getProp(801~805) 与下限比较，客户端拿不到某个属性号时
    /// getProp 返回 undefined，连“0 >= 0”都会判失败，于是没穿厚土装备的角色连葵水一层都进不去。
    /// 因此这里始终发满五个属性（缺装备就是 0），面板也显示 0 而不是空白。
    /// </remarks>
    /// <param name="role">权威角色。</param><param name="config">固定客户端配置。</param>
    /// <returns>801~805 五个来源。</returns>
    internal static KeyValuePair<int, double>[] Attributes(RoleInfo role, GameConfig config)
    {
        double[] total = Power(role, config);
        List<KeyValuePair<int, double>> result = [];
        for (int index = 0; index < total.Length; index++)
            result.Add(new(FirstElement + index, Math.Truncate(total[index])));
        // 每个角色每次进程只打一行，方便直接核对面板读数和层门槛，不会随重算刷屏。
        if (total.Any(value => value > 0) && Reported.TryAdd(role.ActorId, 0))
            UIMessage.SendLogger($"五行之力：角色{role.ActorId} 穿戴{WornPieces(role)}件 " +
                string.Join(' ', result.Select(pair => $"{ElementName(pair.Key)}={pair.Value:0}")));
        return [.. result];
    }

    /// <summary>本进程已打印过五行之力合计的角色。</summary>
    private static readonly ConcurrentDictionary<long, byte> Reported = new();

    /// <summary>五行之力的中文名，取 AttrPowerConfig 的原服名。</summary>
    /// <param name="attribute">801~805。</param>
    /// <returns>如“庚金之力”。</returns>
    private static string ElementName(int attribute) => attribute switch
    {
        801 => "庚金之力",
        802 => "青木之力",
        803 => "癸水之力",
        804 => "离火之力",
        _ => "厚土之力"
    };
}
