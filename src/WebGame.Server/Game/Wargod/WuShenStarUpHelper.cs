using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 武神（26 Summon）升星：SummonStarUpConfig[武神id][下一星] 的 shardItem + costs。
/// 客户端口径见 WuShenSys：26/3 sendUp(id) 只发一个 int，回包 postUpBack=[id,level]；
/// 「集齐10枚碎片可召唤」就是升到第 1 星，所以碎片与面板升星走同一条事实。
/// </summary>
internal static class WuShenStarUpHelper
{
    /// <summary>每尊武神当前星级的计数器前缀，值为 0 表示尚未召唤。</summary>
    internal const string StarPrefix = "wushen:star";

    /// <summary>读取当前星级；0 为未召唤。</summary>
    /// <param name="role">角色事实。</param><param name="id">武神编号。</param>
    internal static int Level(RoleInfo role, int id) =>
        role.Game.Counters.GetValueOrDefault($"{StarPrefix}:{id}");

    /// <summary>已拥有的武神（星级大于0），按编号排序，供 26/1 下发。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    internal static List<(int Id, int Lv)> Owned(RoleInfo role, GameConfig config) =>
        WuShenHelper.Levels(role, StarPrefix, config, "SummonStarUpConfig");

    /// <summary>按碎片道具号反查武神编号：每一尊的 shardItem 在各星级里是同一件碎片。</summary>
    /// <param name="config">固定配置。</param><param name="itemId">碎片道具号。</param>
    /// <param name="id">命中的武神编号。</param>
    /// <returns>属于某尊武神的召唤碎片时为真。</returns>
    internal static bool TryFindByShard(GameConfig config, int itemId, out int id)
    {
        id = 0;
        foreach (JsonProperty row in config.Table("SummonStarUpConfig").EnumerateObject())
        {
            if (!int.TryParse(row.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int candidate) ||
                !First(row.Value, out JsonElement first) ||
                !first.TryGetProperty("shardItem", out JsonElement shard) ||
                shard.ValueKind != JsonValueKind.Object ||
                !shard.TryGetProperty("id", out JsonElement shardId) ||
                !shardId.TryInt32(out int value) || value != itemId)
                continue;
            id = candidate;
            return true;
        }
        return false;
    }

    /// <summary>读取一次升星需要的碎片数量（各星级同值，取第1星配置）。</summary>
    /// <param name="config">固定配置。</param><param name="id">武神编号。</param>
    /// <returns>碎片件数；该武神未配碎片时为0。</returns>
    internal static int ShardCost(GameConfig config, int id)
    {
        if (!Levels(config, id, out JsonElement levels) || !First(levels, out JsonElement first) ||
            !first.TryGetProperty("shardItem", out JsonElement shard) || shard.ValueKind != JsonValueKind.Object ||
            !shard.TryGetProperty("count", out JsonElement count) || !count.TryInt32(out int value))
            return 0;
        return Math.Max(0, value);
    }

    /// <summary>至尊武神召唤卡：83057~83064 依次对应武神 1001~1008，83097 对应 1009（83065 是 1009 的碎片）。</summary>
    /// <remarks>
    /// 83097「神〤至尊宝」是 AddUpConfig[102] 至尊宝礼包发的召唤卡（ItemConfig useType=1、dropId=1200010），
    /// 编号不连续，因此用字典而不是数组下标反查；漏掉它时双击至尊宝卡会提示物品无法使用。
    /// </remarks>
    private static readonly Dictionary<int, int> SummonCards = new()
    {
        [83057] = 1001, [83058] = 1002, [83059] = 1003, [83060] = 1004,
        [83061] = 1005, [83062] = 1006, [83063] = 1007, [83064] = 1008,
        [83097] = 1009
    };

    /// <summary>按召唤卡道具号反查武神编号。</summary>
    /// <param name="config">固定配置（保留以对齐其它反查接口）。</param><param name="itemId">道具号。</param>
    /// <param name="id">武神编号。</param>
    /// <returns>是 summoner 召唤卡时为真。</returns>
    internal static bool TryFindBySummonCard(GameConfig config, int itemId, out int id)
    {
        _ = config;
        return SummonCards.TryGetValue(itemId, out id);
    }

    /// <summary>按武神编号反查它的召唤卡道具号（SummonCards 的逆查）。</summary>
    /// <param name="config">固定配置（保留以对齐其它反查接口）。</param><param name="id">武神编号。</param>
    /// <param name="cardId">对应的召唤卡道具号。</param>
    /// <returns>该武神配了召唤卡时为真。</returns>
    internal static bool TryFindSummonCardOf(GameConfig config, int id, out int cardId)
    {
        _ = config;
        foreach (KeyValuePair<int, int> entry in SummonCards)
        {
            if (entry.Value != id) continue;
            cardId = entry.Key;
            return true;
        }
        cardId = 0;
        return false;
    }

    /// <summary>
    /// 召唤卡使用：未召唤时把该武神置为 1 星（=召唤），重复的卡按该武神的 shardItem 折算碎片。
    /// </summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    /// <param name="id">武神编号。</param><param name="count">本次消耗的召唤卡张数。</param>
    /// <returns>召唤或折算后发放的奖励。</returns>
    internal static List<RewardInfo> Summon(RoleInfo role, GameConfig config, int id, int count)
    {
        List<RewardInfo> rewards = [];
        int cards = Math.Max(1, count);
        if (Level(role, id) == 0)
        {
            role.Game.Counters[$"{StarPrefix}:{id}"] = 1;
            cards--;
        }
        if (cards <= 0)
            return rewards;
        if (!Levels(config, id, out JsonElement levels) || !First(levels, out JsonElement first) ||
            !first.TryGetProperty("shardItem", out JsonElement shard) || shard.ValueKind != JsonValueKind.Object ||
            !shard.TryGetProperty("id", out JsonElement shardId) || !shardId.TryInt32(out int itemId) ||
            !shard.TryGetProperty("count", out JsonElement shardCount) || !shardCount.TryInt32(out int per))
            throw new GameplayException("该武神已召唤，且没有可折算的碎片配置，物品已保留。");
        rewards.Add(new RewardInfo(1, itemId, checked((long)per * cards)));
        return rewards;
    }

    /// <summary>执行若干次升星；碎片由调用方决定是否已先行扣除。</summary>
    /// <param name="role">候选角色（事务内）。</param><param name="config">固定配置。</param>
    /// <param name="id">武神编号。</param><param name="times">本次升星次数，至少1。</param>
    /// <param name="shardsPaid">碎片是否已由道具使用入口按整星数量扣除。</param>
    /// <returns>升星后的星级。</returns>
    internal static int Up(RoleInfo role, GameConfig config, int id, int times, bool shardsPaid = false)
    {
        if (!Levels(config, id, out JsonElement levels))
            throw new GameplayException("该武神不存在。");
        int level = Level(role, id);
        for (int index = 0; index < Math.Max(1, times); index++)
        {
            if (!levels.TryGetProperty((level + 1).ToString(CultureInfo.InvariantCulture), out JsonElement next) ||
                next.ValueKind != JsonValueKind.Object)
                throw new GameplayException(level > 0 ? "该武神已达到最高星级。" : "该武神的升星配置缺失。");
            List<RewardInfo> costs = next.TryGetProperty("costs", out JsonElement cost) &&
                cost.ValueKind == JsonValueKind.Array ? RewardHelper.Read(cost).ToList() : [];
            if (!shardsPaid)
                AddShards(role, config, id, next, costs);
            RewardHelper.Consume(role, config, costs);
            level++;
            role.Game.Counters[$"{StarPrefix}:{id}"] = level;
        }
        return level;
    }

    /// <summary>按下一步配置加入碎片成本：0 星可用召唤卡整卡顶替，否则本尊碎片不够才用 replaceShard 万能碎片补。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param><param name="id">武神编号。</param>
    /// <param name="next">下一星配置。</param><param name="costs">累计成本。</param>
    private static void AddShards(RoleInfo role, GameConfig config, int id, JsonElement next, List<RewardInfo> costs)
    {
        if (!next.TryGetProperty("shardItem", out JsonElement shard) || shard.ValueKind != JsonValueKind.Object ||
            !shard.TryGetProperty("id", out JsonElement shardId) || !shardId.TryInt32(out int itemId) ||
            !shard.TryGetProperty("count", out JsonElement count) || !count.TryInt32(out int need) || need <= 0)
            return;
        long have = BagCount(role, itemId);
        // 召唤卡与碎片是同一件道具的两个编号：至尊宝礼包（AddUpConfig[102]）发的是 83097 召唤卡，
        // 而 SummonStarUpConfig[1009][1].shardItem 写的是 83065 碎片，面板消耗槽恒为 0/1、点「召唤」被客户端拦下。
        // 未召唤（0 星）且本尊碎片不够时，允许用 1 张召唤卡顶替整星碎片，本尊碎片一张都不扣；已召唤后只认碎片。
        if (have < need && Level(role, id) == 0 &&
            TryFindSummonCardOf(config, id, out int cardId) && BagCount(role, cardId) > 0)
        {
            costs.Add(new RewardInfo(1, cardId, 1));
            return;
        }
        long real = Math.Min(have, need);
        if (real > 0)
            costs.Add(new RewardInfo(1, itemId, real));
        long missing = need - real;
        if (missing <= 0)
            return;
        // 客户端 checkUp 的同口径：本尊碎片不够时可用 replaceShard（紫/橙/红/金品万能武神碎片）补足。
        if (next.TryGetProperty("replaceShard", out JsonElement replace) && replace.TryInt32(out int replaceId) &&
            BagCount(role, replaceId) >= missing)
        {
            costs.Add(new RewardInfo(1, replaceId, missing));
            return;
        }
        throw new GameplayException($"武神碎片不足（需{need}枚），物品已保留。");
    }

    /// <summary>统计主背包内的道具数量。</summary>
    /// <param name="role">候选角色。</param><param name="itemId">道具编号。</param>
    internal static long BagCount(RoleInfo role, int itemId) => role.Game.Items
        .Where(item => item.ItemId == itemId && item.EquipSlot < 0 && item.BagType is 1 or 8)
        .Sum(item => (long)item.Count);

    /// <summary>读取某尊武神的星级表。</summary>
    /// <param name="config">固定配置。</param><param name="id">武神编号。</param><param name="levels">星级表。</param>
    private static bool Levels(GameConfig config, int id, out JsonElement levels)
    {
        levels = default;
        JsonElement root = config.Table("SummonStarUpConfig");
        return root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out levels) &&
            levels.ValueKind == JsonValueKind.Object;
    }

    /// <summary>取星级表里的第1星配置。</summary>
    /// <param name="levels">星级表。</param><param name="first">第1星配置。</param>
    private static bool First(JsonElement levels, out JsonElement first)
    {
        first = default;
        return levels.ValueKind == JsonValueKind.Object &&
            levels.TryGetProperty("1", out first) && first.ValueKind == JsonValueKind.Object;
    }
}
