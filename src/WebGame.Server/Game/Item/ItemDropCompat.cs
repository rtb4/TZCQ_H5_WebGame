using System.Text.Json;

namespace WebGame.Server;

public sealed partial class NetworkEngine
{
    private static (bool CanTrade, bool CannotDestroy) DealOptions(JsonElement description)
    {
        if (!description.TryGetProperty("deal", out JsonElement options) ||
            options.ValueKind != JsonValueKind.Array)
            return (false, false);
        bool canTrade = false, cannotDestroy = false;
        foreach (JsonElement option in options.EnumerateArray())
        {
            if (option.ValueKind != JsonValueKind.Number || !option.TryInt32(out int value))
                continue;
            if (value == 1)
                canTrade = true;
            else if (value == 7)
                cannotDestroy = true;
        }
        return (canTrade, cannotDestroy);
    }
}
