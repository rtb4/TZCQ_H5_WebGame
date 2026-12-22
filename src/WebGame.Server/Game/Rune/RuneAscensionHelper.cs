using System.Globalization;
using System.Text.Json;
using Google.Protobuf;

namespace WebGame.Server;

/// <summary>
/// 合道飞升「符文」的容器归属、孔位状态与镶嵌结算。
/// </summary>
/// <remarks>
/// 客户端符文面板（小功能 80）没有查询包：服务端必须主动推 210 全量孔位，
/// 开通走 215、镶嵌走 211、熔炼走 212；符文背包与镶嵌候选都只认
/// getItemsByBagType(BagType.RuneAscension=21)。
/// 本服原先这套协议一条都没接，表现为符文背包永远空、点孔位只弹
/// “该孔位需达到飞升等级0级解锁”、镶嵌无反应。
/// </remarks>
internal static class RuneAscensionHelper
{
    /// <summary>客户端 BagType.RuneAscension。</summary>
    internal const int BagType = 21;

    /// <summary>LevelTypeAttrLvType.ascensionLevel：飞升等级成长类型。</summary>
    internal const int FlyingType = 265;

    /// <summary>飞升等级固定只走 265/1 一条分支。</summary>
    internal const int FlyingId = 1;

    /// <summary>品质符文首件：紫色。</summary>
    private const int QualityItemStart = 332081;

    /// <summary>品质符文末件：棱彩，正好对应 RuneAscensionQuery 1~5。</summary>
    private const int QualityItemEnd = 332085;

    /// <summary>符文密钥：付费孔位解锁材料。</summary>
    internal const int KeyItem = 331100;

    /// <summary>是否属于飞升符文背包：符文本体、品质/流派符文与符文密钥。</summary>
    /// <param name="config">固定客户端配置。</param><param name="itemId">物品编号。</param>
    /// <returns>属于符文背包时为真。</returns>
    internal static bool IsBagItem(GameConfig config, int itemId) =>
        itemId is >= 331100 and <= 331599 || itemId is >= 332081 and <= 332088 ||
        config.TryEntry("RuneAscensionConfig", itemId, out _);

    /// <summary>当前飞升等级；孔位门槛与 210 的 feiShengLv 共用这一处口径。</summary>
    /// <param name="role">角色事实。</param><returns>飞升等级。</returns>
    internal static int FlyingLevel(RoleInfo role) => LevelGrowthHelper.Level(role, FlyingType, FlyingId);

    /// <summary>孔位是否已开：等级达标的免费孔位视为自动开启，付费孔位只认已记录的开通。</summary>
    /// <param name="role">角色事实。</param><param name="slot">孔位配置。</param><param name="index">孔位序号。</param>
    /// <returns>已开启时为真。</returns>
    private static bool IsOpen(RoleInfo role, JsonElement slot, int index)
    {
        if (role.Game.Counters.GetValueOrDefault(OpenKey(index)) == 1)
            return true;
        if (HasCost(slot))
            return false;
        return Int(slot, "unlock", 0) == 1 && FlyingLevel(role) >= Int(slot, "level", 0);
    }

    /// <summary>孔位里已镶嵌的符文本体编号，空孔为零。</summary>
    /// <param name="role">角色事实。</param><param name="index">孔位序号。</param><returns>符文物品编号。</returns>
    private static int Inlaid(RoleInfo role, int index) =>
        role.Game.Counters.GetValueOrDefault(SlotKey(index));

    /// <summary>读取孔位配置，未声明的序号一律拒绝。</summary>
    /// <param name="config">固定客户端配置。</param><param name="index">孔位序号。</param>
    /// <returns>孔位配置。</returns>
    internal static JsonElement SlotConfig(GameConfig config, int index)
    {
        if (!config.TryEntry("RuneAscensionSlotConfig", index, out JsonElement slot))
            throw new GameplayException("该符文孔位不存在。");
        return slot;
    }

    /// <summary>孔位是否带解锁材料成本（付费孔位）。</summary>
    /// <param name="slot">孔位配置。</param><returns>带成本时为真。</returns>
    internal static bool HasCost(JsonElement slot) =>
        slot.TryGetProperty("cost", out JsonElement cost) &&
        cost.ValueKind == JsonValueKind.Array && cost.GetArrayLength() > 0;

    /// <summary>开通孔位：付费孔位收符文密钥，免费孔位校验飞升等级。</summary>
    /// <param name="role">事务内角色候选。</param><param name="config">固定客户端配置。</param>
    /// <param name="index">孔位序号。</param>
    internal static void Open(RoleInfo role, GameConfig config, int index)
    {
        JsonElement slot = SlotConfig(config, index);
        if (IsOpen(role, slot, index))
            return;
        if (HasCost(slot))
        {
            foreach (JsonElement cost in slot.GetProperty("cost").EnumerateArray())
                Consume(cost, role, config);
            role.Game.Counters[OpenKey(index)] = 1;
            return;
        }
        if (Int(slot, "unlock", 0) != 1)
            throw new GameplayException("该符文孔位尚未开放。");
        int level = Int(slot, "level", 0);
        if (FlyingLevel(role) < level)
            throw new GameplayException($"该孔位需达到飞升等级{level}级解锁。");
        role.Game.Counters[OpenKey(index)] = 1;
    }

    /// <summary>
    /// 镶嵌：品质符文按品质随机产出同品质符文本体，已拥有的符文本体直接入孔。
    /// 同孔位已有符文时旧符文退回符文背包。
    /// </summary>
    /// <param name="role">事务内角色候选。</param><param name="config">固定客户端配置。</param>
    /// <param name="index">目标孔位。</param><param name="uid">客户端选中的背包实例编号。</param>
    /// <returns>真实孔位与入孔后的符文物品编号。</returns>
    internal static (int Slot, int Rune) Put(RoleInfo role, GameConfig config, int index, long uid)
    {
        // 客户端免费镶嵌发的孔位是 0（含义是“随便找个空孔”），只有付费/指定孔位才带真实序号。
        if (index <= 0)
            index = FirstEmptyOpenSlot(role, config, uid);
        JsonElement slot = SlotConfig(config, index);
        if (!IsOpen(role, slot, index))
            throw new GameplayException("该符文孔位尚未解锁。");
        ItemInfo item = role.Game.Items.FirstOrDefault(value => value.Uid == uid && value.EquipSlot < 0)
            ?? throw new GameplayException("选中的符文不存在。");
        int runeId;
        if (item.ItemId is >= QualityItemStart and <= QualityItemEnd)
        {
            runeId = RollRune(config, item.ItemId - QualityItemStart + 1);
            BagHelper.Remove(role, uid, 1);
        }
        else if (IsRune(config, item.ItemId))
        {
            runeId = item.ItemId;
            BagHelper.Remove(role, uid, 1);
        }
        else
        {
            throw new GameplayException("选中的物品不是飞升符文。");
        }
        int previous = Inlaid(role, index);
        if (previous > 0)
            BagHelper.Add(role, config, previous, 1, BagType);
        role.Game.Counters[SlotKey(index)] = runeId;
        // 客户端替换已有符文时会问“是否替换”，80/214 的放弃分支要靠这条记录回滚。
        role.Game.Counters[LastSlotKey] = index;
        role.Game.Counters[LastNewKey] = runeId;
        role.Game.Counters[LastOldKey] = previous;
        // 镶嵌会改变孔位符文类型，进而改变符文技能与属性，必须重算面板。
        RoleAttrHelper.Recalculate(role, config);
        return (index, runeId);
    }

    /// <summary>
    /// 熔炼：三个紫色~红色符文按 ReforgeConfig 的 inputCost 配比结算，
    /// 再按该档 randQuery 的权重摇出新品质并产出随机符文本体。
    /// </summary>
    /// <param name="role">事务内角色候选。</param><param name="config">固定客户端配置。</param>
    /// <param name="reforgeId">客户端选中的熔炼档位。</param>
    /// <param name="uids">三个材料实例编号。</param>
    /// <returns>产出的符文本体编号。</returns>
    internal static int Reforge(RoleInfo role, GameConfig config, int reforgeId, IReadOnlyList<long> uids)
    {
        if (uids.Count != 3)
            throw new GameplayException("符文熔炼需要挑满三个符文。");
        if (!config.TryEntry("RuneAscensionReforgeConfig", reforgeId, out JsonElement reforge))
            throw new GameplayException("该符文熔炼档位不存在。");
        Dictionary<int, int> counts = [];
        // 客户端同一叠符文可被连续点选三次，实例编号会重复，按出现次数校验叠内数量。
        Dictionary<long, int> usage = [];
        foreach (long uid in uids)
        {
            usage[uid] = usage.GetValueOrDefault(uid) + 1;
            ItemInfo item = role.Game.Items.FirstOrDefault(value => value.Uid == uid &&
                value.EquipSlot < 0 && value.BagType == BagType)
                ?? throw new GameplayException("熔炼材料必须在符文背包里。");
            if (item.Count < usage[uid])
                throw new GameplayException("熔炼材料数量不足。");
            // 品质符文在客户端没有 RuneAscensionConfig 条目，按品质折算成 1~5 的 query。
            int query = item.ItemId is >= QualityItemStart and <= QualityItemEnd
                ? item.ItemId - QualityItemStart + 1
                : Int(RuneRow(config, item.ItemId), "query", 0);
            // 客户端 isRecastItem 只认紫色1~红色3，品质更高的符文不参与熔炼。
            if (query is < 1 or > 3)
                throw new GameplayException("只有紫色、橙色、红色符文可以熔炼。");
            counts[query] = counts.GetValueOrDefault(query) + 1;
        }
        if (!CostMatch(reforge, counts))
            throw new GameplayException("这三个符文不符合该档熔炼配方。");
        int resultQuery = RollQuery(reforge);
        foreach ((long uid, int count) in usage)
            BagHelper.Remove(role, uid, count);
        int runeId = RollRune(config, resultQuery);
        BagHelper.Add(role, config, runeId, 1, BagType);
        return runeId;
    }

    /// <summary>
    /// 替换确认：客户端在 211 之后弹“是否替换”，80/214 的 0 表示放弃，
    /// 需要把新符文退回符文背包、把旧符文放回孔位；1 表示保持替换结果。
    /// </summary>
    /// <param name="role">事务内角色候选。</param><param name="config">固定客户端配置。</param>
    /// <param name="choose">1 确认替换，0 放弃。</param>
    /// <returns>需要刷新 213 的孔位；没有待确认记录时为零。</returns>
    internal static int Choose(RoleInfo role, GameConfig config, int choose)
    {
        int slot = role.Game.Counters.GetValueOrDefault(LastSlotKey);
        int newRune = role.Game.Counters.GetValueOrDefault(LastNewKey);
        int oldRune = role.Game.Counters.GetValueOrDefault(LastOldKey);
        if (slot <= 0 || newRune <= 0)
            return 0;
        if (choose == 0 && Inlaid(role, slot) == newRune)
        {
            BagHelper.Add(role, config, newRune, 1, BagType);
            if (oldRune > 0)
            {
                TakeFromBag(role, oldRune, 1);
                role.Game.Counters[SlotKey(slot)] = oldRune;
            }
            else
            {
                role.Game.Counters[SlotKey(slot)] = 0;
            }
            RoleAttrHelper.Recalculate(role, config);
        }
        role.Game.Counters.Remove(LastSlotKey);
        role.Game.Counters.Remove(LastNewKey);
        role.Game.Counters.Remove(LastOldKey);
        return slot;
    }

    /// <summary>熔炼档位的材料配比是否与三个材料的品质计数完全一致。</summary>
    /// <param name="reforge">熔炼档位配置。</param><param name="counts">品质到数量的实际统计。</param>
    /// <returns>完全一致时为真。</returns>
    private static bool CostMatch(JsonElement reforge, Dictionary<int, int> counts)
    {
        Dictionary<int, int> cost = [];
        if (!reforge.TryGetProperty("inputCost", out JsonElement list) ||
            list.ValueKind != JsonValueKind.Array)
            return false;
        foreach (JsonElement row in list.EnumerateArray())
        {
            int query = Int(row, "query", 0);
            int count = Int(row, "count", 0);
            if (query > 0 && count > 0)
                cost[query] = cost.GetValueOrDefault(query) + count;
        }
        if (cost.Count != counts.Count)
            return false;
        foreach ((int query, int count) in cost)
            if (counts.GetValueOrDefault(query) != count)
                return false;
        return true;
    }

    /// <summary>按 randQuery 权重摇出结果品质；数组按下标 1 起算，对象按品质键。</summary>
    /// <param name="reforge">熔炼档位配置。</param><returns>结果品质 1~5。</returns>
    private static int RollQuery(JsonElement reforge)
    {
        if (!reforge.TryGetProperty("randQuery", out JsonElement rand))
            throw new GameplayException("该熔炼档位没有结果配置。");
        List<(int Query, int Weight)> pool = [];
        if (rand.ValueKind == JsonValueKind.Array)
        {
            int query = 1;
            foreach (JsonElement weight in rand.EnumerateArray())
            {
                int value = weight.ValueKind == JsonValueKind.Number ? weight.GetInt32() : 0;
                if (value > 0)
                    pool.Add((query, value));
                query++;
            }
        }
        else if (rand.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty row in rand.EnumerateObject())
                if (int.TryParse(row.Name, out int query) && row.Value.ValueKind == JsonValueKind.Number &&
                    row.Value.GetInt32() > 0)
                    pool.Add((query, row.Value.GetInt32()));
        }
        int total = pool.Sum(item => item.Weight);
        if (total <= 0)
            throw new GameplayException("该熔炼档位没有结果配置。");
        int roll = Random.Shared.Next(total);
        foreach ((int query, int weight) in pool)
        {
            if (roll < weight)
                return query;
            roll -= weight;
        }
        return pool[^1].Query;
    }

    /// <summary>从符文背包扣掉指定物品，回滚替换时把旧符文收回孔位。</summary>
    /// <param name="role">事务内角色候选。</param><param name="itemId">物品编号。</param><param name="count">数量。</param>
    private static void TakeFromBag(RoleInfo role, int itemId, int count)
    {
        ItemInfo[] owned = role.Game.Items.Where(item => item.EquipSlot < 0 &&
            item.BagType == BagType && item.ItemId == itemId).OrderBy(item => item.Index).ToArray();
        if (owned.Sum(item => (long)item.Count) < count)
            throw new GameplayException("符文背包里的旧符文已不存在。");
        int remaining = count;
        foreach (ItemInfo item in owned)
        {
            int take = Math.Min(remaining, item.Count);
            BagHelper.Remove(role, item.Uid, take);
            remaining -= take;
            if (remaining == 0)
                break;
        }
    }

    /// <summary>读取符文本体的配置行，非符文本体时拒绝。</summary>
    /// <param name="config">固定客户端配置。</param><param name="itemId">物品编号。</param>
    /// <returns>RuneAscensionConfig 行。</returns>
    private static JsonElement RuneRow(GameConfig config, int itemId)
    {
        if (!config.TryEntry("RuneAscensionConfig", itemId, out JsonElement row))
            throw new GameplayException("该物品不是飞升符文。");
        return row;
    }

    /// <summary>
    /// 支付孔位解锁成本。符文密钥等材料只落在容器21，
    /// RewardHelper.Consume 只统计主包/快捷/乾坤袋，因此这里按符文背包单独结算。
    /// </summary>
    /// <param name="cost">单条真实成本配置。</param><param name="role">事务内角色候选。</param>
    private static void Consume(JsonElement cost, RoleInfo role, GameConfig config)
    {
        int type = Int(cost, "type", 0);
        int id = Int(cost, "id", 0);
        int count = Int(cost, "count", 0);
        if (type == 1)
        {
            ItemInfo[] owned = role.Game.Items.Where(item => item.EquipSlot < 0 &&
                item.BagType == BagType && item.ItemId == id).OrderBy(item => item.Index).ToArray();
            if (count <= 0 || owned.Sum(item => (long)item.Count) < count)
                throw new GameplayException("符文密钥数量不足。");
            int remaining = count;
            foreach (ItemInfo item in owned)
            {
                int take = Math.Min(remaining, item.Count);
                BagHelper.Remove(role, item.Uid, take);
                remaining -= take;
                if (remaining == 0)
                    break;
            }
            return;
        }
        if (type == 0 && id > 0 && count > 0)
        {
            RewardHelper.Consume(role, config, [new RewardInfo(0, id, count)]);
            return;
        }
        throw new GameplayException("孔位解锁成本配置无效。");
    }

    /// <summary>是否飞升符文本体。</summary>    /// <param name="config">固定客户端配置。</param><param name="itemId">物品编号。</param>
    /// <returns>在 RuneAscensionConfig 里声明时为真。</returns>
    internal static bool IsRune(GameConfig config, int itemId) =>
        config.TryEntry("RuneAscensionConfig", itemId, out _);

    /// <summary>找第一个已开启且没有符文的孔位；没有空孔时退回第一个已开启孔位（替换旧符文）。</summary>
    /// <param name="role">事务内角色候选。</param><param name="config">固定客户端配置。</param>
    /// <param name="uid">本次要镶嵌的实例，避免把同实例算成占用。</param>
    /// <returns>孔位序号。</returns>
    private static int FirstEmptyOpenSlot(RoleInfo role, GameConfig config, long uid)
    {
        int fallback = 0;
        foreach (int index in SlotIndexes(config))
        {
            if (!IsOpen(role, SlotConfig(config, index), index))
                continue;
            if (fallback == 0)
                fallback = index;
            if (Inlaid(role, index) == 0)
                return index;
        }
        if (fallback == 0)
            throw new GameplayException("没有可镶嵌的符文孔位，请先解锁孔位。");
        return fallback;
    }

    /// <summary>按品质随机一个符文本体；同品质各类型等概率。</summary>    /// <param name="config">固定客户端配置。</param><param name="query">品质 1~5。</param>
    /// <returns>符文本体编号。</returns>
    private static int RollRune(GameConfig config, int query)
    {
        List<int> candidates = [];
        foreach (JsonProperty row in config.Table("RuneAscensionConfig").EnumerateObject())
            if (Int(row.Value, "query", 0) == query)
                candidates.Add(Int(row.Value, "itemId", 0));
        // 棱彩只有 16 个类型、金色 28 个，低品质才铺满 52 个；空集合说明品质号越界。
        if (candidates.Count == 0)
            throw new GameplayException("该品质的符文配置缺失。");
        return candidates[Random.Shared.Next(candidates.Count)];
    }

    /// <summary>把全部孔位状态编码成 210 全量包。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定客户端配置。</param>
    /// <param name="output">协议输出。</param>
    internal static void WriteState(RoleInfo role, GameConfig config, CodedOutputStream output)
    {
        foreach (int index in SlotIndexes(config))
        {
            byte[] body = SlotBody(role, config, index);
            PacketHelper.Nested(output, 1, body);
        }
        PacketHelper.Int(output, 2, 0);
        PacketHelper.Int(output, 3, 0);
        PacketHelper.Int(output, 4, FlyingLevel(role));
    }

    /// <summary>单个孔位状态，211/215 成功后客户端用它刷新该格。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定客户端配置。</param>
    /// <param name="index">孔位序号。</param><returns>213 正文。</returns>
    internal static byte[] SingleState(RoleInfo role, GameConfig config, int index) =>
        PacketHelper.Write(output => PacketHelper.Nested(output, 1, SlotBody(role, config, index)));

    /// <summary>编码一个孔位：序号、是否开启、已镶嵌符文本体编号。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定客户端配置。</param>
    /// <param name="index">孔位序号。</param><returns>runeAscensionSlotProto 正文。</returns>
    private static byte[] SlotBody(RoleInfo role, GameConfig config, int index)
    {
        JsonElement slot = SlotConfig(config, index);
        return PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, index);
            PacketHelper.Int(output, 2, IsOpen(role, slot, index) ? 1 : 0);
            PacketHelper.Int(output, 3, Inlaid(role, index));
        });
    }

    /// <summary>配置里真实存在的孔位序号，升序。</summary>
    /// <param name="config">固定客户端配置。</param><returns>孔位序号。</returns>
    private static List<int> SlotIndexes(GameConfig config)
    {
        List<int> indexes = [];
        foreach (JsonProperty row in config.Table("RuneAscensionSlotConfig").EnumerateObject())
            if (int.TryParse(row.Name, out int index))
                indexes.Add(index);
        indexes.Sort();
        return indexes;
    }

    /// <summary>读取配置对象里的整数。</summary>
    /// <param name="entry">配置对象。</param><param name="field">字段名。</param><param name="fallback">缺失默认值。</param>
    /// <returns>整数配置值。</returns>
    private static int Int(JsonElement entry, string field, int fallback) =>
        entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(field, out JsonElement value) &&
        value.ValueKind == JsonValueKind.Number ? value.GetInt32() : fallback;

    /// <summary>孔位开启记录的存档键。</summary>
    /// <param name="index">孔位序号。</param><returns>计数键。</returns>
    private static string OpenKey(int index) => $"rune-ascent:open:{index}";

    /// <summary>孔位镶嵌内容的存档键。</summary>
    /// <param name="index">孔位序号。</param><returns>计数键。</returns>
    private static string SlotKey(int index) => $"rune-ascent:slot:{index}";

    /// <summary>最近一次替换的孔位，供 80/214 放弃时回滚。</summary>
    private const string LastSlotKey = "rune-ascent:last-slot";

    /// <summary>最近一次替换写入的新符文。</summary>
    private const string LastNewKey = "rune-ascent:last-new";

    /// <summary>最近一次替换被顶掉的旧符文，空孔为零。</summary>
    private const string LastOldKey = "rune-ascent:last-old";
}
