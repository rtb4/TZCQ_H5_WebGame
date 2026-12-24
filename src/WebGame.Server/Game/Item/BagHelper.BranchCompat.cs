using System.Text.Json;

namespace WebGame.Server;

/// <summary>合并 local-20261222 分支新增的容器归类校验，保留本地既有方法。</summary>
internal static partial class BagHelper
{
    /// <summary>通过 ItemConfig 的 bagType 判断物品是否属于万界争锋背包(19)。</summary>
    internal static bool IsCountryWarBagItem(GameConfig config, int itemId)
    {
        JsonElement entry = ItemConfig(config, itemId);
        return entry.TryGetProperty("bagType", out JsonElement bag) &&
            bag.ValueKind == JsonValueKind.Number && bag.TryInt32(out int value) && value == 19;
    }

    /// <summary>判断物品是否属于荒古圣装体系，荒古背包16只承载这一族。</summary>
    internal static bool IsHolyEquipItem(GameConfig config, int itemId)
    {
        _ = config;
        return itemId is >= 80000 and <= 82999;
    }

    /// <summary>判断物品说明中的部位是否落在龙子装备位，用于 bagType=13 归类。</summary>
    internal static bool IsDragonSonItem(GameConfig config, int itemId)
    {
        JsonElement entry = ItemConfig(config, itemId);
        return entry.TryGetProperty("descIndex", out JsonElement index) && index.TryInt32(out int desc) &&
               config.TryEntry("ItemDescConfig", desc,
                   out JsonElement description) &&
               description.TryGetProperty("pos", out JsonElement positions) &&
               positions.ValueKind == JsonValueKind.Array &&
               positions.EnumerateArray().Any(value => value.TryInt32(out int pos) &&
                   EquipHelper.IsDragonSonPosition(pos));
    }

    /// <summary>判断物品是否属于龙子镶嵌背包(14)。</summary>
    internal static bool IsDragonSonInlayItem(GameConfig config, int itemId)
    {
        JsonElement entry = ItemConfig(config, itemId);
        return entry.TryGetProperty("bagType", out JsonElement bag) && bag.TryInt32(out int type) && type == 14;
    }
}
