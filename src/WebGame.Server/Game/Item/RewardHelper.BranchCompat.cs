using System.Text.Json;

namespace WebGame.Server;

/// <summary>合并 local-20261222 分支新增的货币合计余额口径。</summary>
internal static partial class RewardHelper
{
    /// <summary>按客户端Currency.get语义读取主货币与relation关联货币的合计余额。</summary>
    public static long Available(RoleInfo role, GameConfig config, int id)
    {
        long amount = role.Game.Currencies.FirstOrDefault(item => item.Type == id)?.Amount ?? 0;
        int linked = Relation(config, id);
        if (linked > 0)
            amount += role.Game.Currencies.FirstOrDefault(item => item.Type == linked)?.Amount ?? 0;
        return amount;
    }

    private static int Relation(GameConfig config, int id) =>
        config.TryEntry("MoneyConfig", id,
            out JsonElement definition) && definition.TryGetProperty("relation", out JsonElement relation) &&
        relation.ValueKind == JsonValueKind.Number && relation.TryInt32(out int linked) ? linked : 0;
}
