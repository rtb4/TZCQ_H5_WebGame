using System.Text.Json;

namespace WebGame.Server;

/// <summary>合并 local-20261222 分支新增的品阶与龙子装备位判定。</summary>
internal static partial class EquipHelper
{
    /// <summary>龙子装备位段 1001..1063。</summary>
    internal static bool IsDragonSonPosition(int position) => position is >= 1001 and <= 1063;

    /// <summary>装备固定品阶 ItemConfig.itemRank，配置缺失时为 0。</summary>
    internal static int RankOf(GameConfig config, int itemId) => ItemRank(config, itemId);

    private static int ItemRank(GameConfig config, int itemId)
    {
        JsonElement entry = BagHelper.ItemConfig(config, itemId);
        return entry.TryGetProperty("itemRank", out JsonElement rank) && rank.TryInt32(out int value)
            ? value : 0;
    }
}
