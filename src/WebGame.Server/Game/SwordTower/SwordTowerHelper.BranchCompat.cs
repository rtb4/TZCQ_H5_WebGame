using System.Buffers.Binary;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>合并 local-20261222 分支剑塔采集协程所依赖的读取/奖励/奖励编码成员。</summary>
internal static partial class SwordTowerHelper
{
    internal const byte CollectionSystemId = 1;
    internal const int SwordUid = 3801001;
    internal const int SwordCollectSeconds = 3;

    internal static int SwordLayer(GameConfig config)
    {
        int[] layers = FbList(config);
        return layers.Length == 0 ? 0 : layers[^1];
    }

    internal static int WindowSeconds(GameConfig config) =>
        config.Table("SwordTowerBaseConfig").TryGetProperty("time", out JsonElement time) &&
        time.TryInt32(out int seconds) && seconds > 0 ? Math.Max(60, seconds) : 1800;

    internal static (int Layer, int Score, int Sword) State(RoleInfo role, GameConfig config) =>
        (Math.Max(1, CurrentLayer(role, config, role.InstanceId)), Score(role), HasSword(role) ? 1 : 0);

    internal static void MarkSword(RoleInfo role) => role.Game.Counters[SwordKey] = 1;

    internal static RewardInfo[] SwordRewards(GameConfig config)
    {
        const int DefaultSwordRewardId = 381302;
        if (!config.Table("SwordTowerBaseConfig").TryGetProperty("bestReward", out JsonElement award) ||
            award.ValueKind != JsonValueKind.Array)
            return [new RewardInfo(1, DefaultSwordRewardId, 1)];
        List<RewardInfo> rewards = [];
        foreach (JsonElement item in award.EnumerateArray())
        {
            if (!item.TryGetProperty("type", out JsonElement type) || !type.TryInt32(out int kind) ||
                !item.TryGetProperty("id", out JsonElement id) || !id.TryInt32(out int itemId) ||
                !item.TryGetProperty("count", out JsonElement count) || !count.TryInt32(out int amount) ||
                itemId <= 0 || amount <= 0)
                continue;
            rewards.Add(new RewardInfo(kind, itemId, amount));
        }
        return rewards.Count > 0 ? [.. rewards] : [new RewardInfo(1, DefaultSwordRewardId, 1)];
    }

    internal static int FirstInt(byte[] body) =>
        body.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(body) : 0;

    internal static byte[] Ints(int[] values)
    {
        byte[] body = new byte[values.Length * 4];
        for (int index = 0; index < values.Length; index++)
            BinaryPrimitives.TryWriteInt32LittleEndian(body.AsSpan(index * 4), values[index]);
        return body;
    }
}
