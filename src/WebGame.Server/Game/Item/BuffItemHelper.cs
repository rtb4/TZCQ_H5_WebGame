using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 随机buff宝箱（451102）、充值卡随机宝箱（451108）、成长礼包（10709-10726）
/// 与5种15天极品buff（451103-451107 / TeQuan 437-440）的本地结算规则。
/// </summary>
internal static class BuffItemHelper
{
    public const int RandomBuffBoxId = 451102;
    public const int RandomRechargeCardBoxId = 451108;
    public const int BloodMadnessItemId = 451103;
    public const int BloodMadnessUseArgId = 1131;
    public const int BuffDays = 15;
    public const int BloodMadnessKillCap = 100000;

    public const int LuckCardPrivilegeId = 437;
    public const int DropRatePrivilegeId = 438;
    public const int GoldPerKillPrivilegeId = 439;
    public const int LingfuPerKillPrivilegeId = 440;

    public const string BloodMadnessExpireKey = "buff:451103:expires";
    public const string BloodMadnessKillsKey = "buff:451103:kills";
    private const string LuckLoginDayKey = "daily:437:day";
    private const string GoldKillDayKey = "daily:439:day";
    private const string GoldKillAmountKey = "daily:439:amount";
    private const string LingfuKillDayKey = "daily:440:day";
    private const string LingfuKillAmountKey = "daily:440:amount";

    private static readonly int[] BuffItemIds = [451103, 451104, 451105, 451106, 451107];
    private static readonly ConcurrentDictionary<GameConfig, RechargeCardCatalog> CardCatalogs = [];

    /// <summary>成长礼包档位：达到等级即得对应奖励，充值卡按区间随机面额。</summary>
    private sealed record GrowthReward(int Level, long Lingfu, int CardMinRmb, int CardMaxRmb);

    private sealed record RechargeCardCatalog(int[] OneToHundredCards, int[] Rmbs, int[] CardIds);

    // 10709-10716：1000-8000级成长礼包（2w/3w/5w/5w/10w/10w灵符，7000级50~100元卡，8000级100~200元卡）。
    private static readonly GrowthReward[] GrowthGroupA =
    [
        new(1000, 20000, 0, 0), new(2000, 30000, 0, 0), new(3000, 50000, 0, 0), new(4000, 50000, 0, 0),
        new(5000, 100000, 0, 0), new(6000, 100000, 0, 0), new(7000, 0, 50, 100), new(8000, 0, 100, 200)
    ];

    // 10717-10726：1000-10000级成长礼包（4w/6w/10w/10w/10w/10w灵符，7000级100元/8000级200元/9000级200~500元/10000级500~1000元卡）。
    private static readonly GrowthReward[] GrowthGroupB =
    [
        new(1000, 40000, 0, 0), new(2000, 60000, 0, 0), new(3000, 100000, 0, 0), new(4000, 100000, 0, 0),
        new(5000, 100000, 0, 0), new(6000, 100000, 0, 0), new(7000, 0, 100, 100), new(8000, 0, 200, 200),
        new(9000, 0, 200, 500), new(10000, 0, 500, 1000)
    ];

    public static bool IsRandomBuffBox(int itemId) => itemId == RandomBuffBoxId;
    public static bool IsRandomRechargeCardBox(int itemId) => itemId == RandomRechargeCardBoxId;
    public static bool IsBloodMadnessItem(int itemId) => itemId == BloodMadnessItemId;
    public static bool IsGrowthGift(int itemId) => itemId is >= 10709 and <= 10726;

    // ==================== 随机buff宝箱 ====================

    /// <summary>从未拥有/未激活的5种buff中随机发放，多个宝箱也不重复。</summary>
    public static RewardInfo[] OpenRandomBuffBox(RoleInfo role, JsonElement entry, int count)
    {
        ValidateRandomBuffBox(entry);
        if (count is < 1 or > 500)
            throw new GameplayException("道具使用数量无效，物品已保留。");
        HashSet<int> owned = [.. BuffItemIds.Where(id => IsBuffOwned(role, id))];
        List<RewardInfo> result = [];
        for (int index = 0; index < count; index++)
        {
            int[] available = BuffItemIds.Where(id => !owned.Contains(id)).ToArray();
            if (available.Length == 0)
                throw new GameplayException("随机buff宝箱中的极品buff已全部拥有，物品已保留。");
            int chosen = available[Random.Shared.Next(available.Length)];
            owned.Add(chosen);
            result.Add(new RewardInfo(1, chosen, 1));
        }
        return result.ToArray();
    }

    private static void ValidateRandomBuffBox(JsonElement entry)
    {
        if (entry.GetProperty("useType").GetInt32() != 1 ||
            !entry.TryGetProperty("awardPreview", out JsonElement preview) ||
            preview.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("随机buff宝箱配置无效。");
        int[] ids = preview.EnumerateArray().Select(item => item.GetProperty("id").GetInt32()).ToArray();
        if (!ids.SequenceEqual(BuffItemIds))
            throw new InvalidDataException("随机buff宝箱候选与已实现buff不一致。");
    }

    /// <summary>已拥有道具或已激活有效buff都算已获得，随机宝箱不再重复开出。</summary>
    private static bool IsBuffOwned(RoleInfo role, int itemId)
    {
        if (role.Game.Items.Any(item => item.ItemId == itemId && item.EquipSlot < 0 && item.Count > 0))
            return true;
        return itemId switch
        {
            BloodMadnessItemId => IsBloodMadnessActive(role),
            451104 => PrivilegeHelper.HasActive(role, LuckCardPrivilegeId),
            451105 => PrivilegeHelper.HasActive(role, DropRatePrivilegeId),
            451106 => PrivilegeHelper.HasActive(role, GoldPerKillPrivilegeId),
            451107 => PrivilegeHelper.HasActive(role, LingfuPerKillPrivilegeId),
            _ => false
        };
    }

    // ==================== 充值卡随机宝箱 ====================

    /// <summary>充值卡随机宝箱（451108）：每箱从1-100元面额充值卡中随机发放一张。</summary>
    public static RewardInfo[] OpenRandomRechargeCardBox(GameConfig config, int count)
    {
        if (count is < 1 or > 500)
            throw new GameplayException("道具使用数量无效，物品已保留。");
        JsonElement entry = config.Table("ItemConfig").GetProperty(RandomRechargeCardBoxId.ToString(CultureInfo.InvariantCulture));
        if (entry.GetProperty("useType").GetInt32() != 1 ||
            !(entry.GetProperty("desc").GetString() ?? "").Contains("1-100元充值卡", StringComparison.Ordinal))
            throw new InvalidDataException("充值卡随机宝箱配置无效。");
        int[] cards = CardCatalog(config).OneToHundredCards;
        if (cards.Length == 0)
            throw new InvalidDataException("1-100元充值卡配置缺失。");
        RewardInfo[] result = new RewardInfo[count];
        for (int index = 0; index < count; index++)
            result[index] = new RewardInfo(1, cards[Random.Shared.Next(cards.Length)], 1);
        return result;
    }

    // ==================== 成长礼包 ====================

    /// <summary>按角色当前显示等级落在礼包描述中的最高档发奖；灵符入货币33，充值卡入背包。</summary>
    public static RewardInfo[] ResolveGrowthGift(RoleInfo role, GameConfig config, JsonElement entry, int count)
    {
        int itemId = entry.GetProperty("id").GetInt32();
        if (!IsGrowthGift(itemId) || count is < 1 or > 500)
            throw new GameplayException("成长礼包配置或数量无效，物品已保留。");
        bool groupB = itemId >= 10717;
        GrowthReward[] tiers = groupB ? GrowthGroupB : GrowthGroupA;
        int start = groupB ? itemId - 10717 : itemId - 10709;
        ValidateGrowthGift(entry, itemId, tiers, start);
        int level = ExpHelper.DisplayLevel(role);
        if (start < 0 || start >= tiers.Length || level < tiers[start].Level)
            throw new GameplayException("角色等级不足，无法开启该成长礼包，物品已保留。");
        GrowthReward? selected = null;
        for (int index = start; index < tiers.Length; index++)
        {
            if (tiers[index].Level > level) break;
            selected = tiers[index];
        }
        if (selected is null)
            throw new GameplayException("角色等级不足，无法开启该成长礼包，物品已保留。");
        if (selected.Lingfu > 0)
            return [new RewardInfo(0, 33, checked(selected.Lingfu * count))];
        List<RewardInfo> result = [];
        for (int index = 0; index < count; index++)
            result.Add(new RewardInfo(1, RollRechargeCard(config, selected.CardMinRmb, selected.CardMaxRmb), 1));
        return result.ToArray();
    }

    private static void ValidateGrowthGift(JsonElement entry, int itemId, GrowthReward[] tiers, int start)
    {
        string name = entry.GetProperty("name").GetString() ?? "";
        string desc = entry.GetProperty("desc").GetString() ?? "";
        if (entry.GetProperty("useType").GetInt32() != 1 ||
            !name.Contains("成长礼包", StringComparison.Ordinal) ||
            !desc.Contains("灵符", StringComparison.Ordinal) || !desc.Contains("充值卡", StringComparison.Ordinal) ||
            !entry.TryGetProperty("useArg", out JsonElement useArg) ||
            !useArg.TryGetProperty("dropId", out JsonElement dropId) ||
            dropId.GetInt32() != 1017 + (itemId - 10709) ||
            start < 0 || start >= tiers.Length)
            throw new InvalidDataException("成长礼包配置与已实现档位不一致。");
        if (entry.TryGetProperty("properyLimit", out JsonElement limits) && limits.ValueKind == JsonValueKind.Array &&
            limits.EnumerateArray().Any(limit => limit.GetProperty("id").GetInt32() == 14 &&
                limit.GetProperty("value").GetInt32() != tiers[start].Level))
            throw new InvalidDataException("成长礼包等级门槛与已实现档位不一致。");
    }

    /// <summary>按面额去重后从区间内已有充值卡面额随机选一张；固定面额时直接命中。</summary>
    private static int RollRechargeCard(GameConfig config, int minRmb, int maxRmb)
    {
        RechargeCardCatalog catalog = CardCatalog(config);
        List<int> eligible = [];
        for (int index = 0; index < catalog.Rmbs.Length; index++)
            if (catalog.Rmbs[index] >= minRmb && catalog.Rmbs[index] <= maxRmb)
                eligible.Add(catalog.CardIds[index]);
        if (eligible.Count == 0)
            throw new InvalidDataException($"缺少{minRmb}-{maxRmb}元充值卡配置。");
        return eligible[Random.Shared.Next(eligible.Count)];
    }

    private static RechargeCardCatalog CardCatalog(GameConfig config) =>
        CardCatalogs.GetOrAdd(config, BuildCardCatalog);

    private static RechargeCardCatalog BuildCardCatalog(GameConfig config)
    {
        SortedDictionary<int, int> byRmb = [];
        foreach (JsonProperty property in config.Table("ItemConfig").EnumerateObject())
        {
            JsonElement entry = property.Value;
            if (!entry.TryGetProperty("useType", out JsonElement useType) || useType.GetInt32() != 1 ||
                !entry.TryGetProperty("useArg", out JsonElement arg) || arg.ValueKind != JsonValueKind.Object ||
                !arg.TryGetProperty("rmb", out JsonElement rmb) || rmb.ValueKind != JsonValueKind.Number ||
                !rmb.TryGetInt32(out int amount) || amount <= 0)
                continue;
            string name = entry.TryGetProperty("name", out JsonElement nameValue) ? nameValue.GetString() ?? "" : "";
            if (!name.Contains("充值卡", StringComparison.Ordinal))
                continue;
            int id = entry.GetProperty("id").GetInt32();
            if (!byRmb.TryGetValue(amount, out int existing) || id < existing)
                byRmb[amount] = id;
        }
        return new(
            byRmb.Where(pair => pair.Key <= 100).Select(pair => pair.Value).ToArray(),
            byRmb.Keys.ToArray(),
            byRmb.Values.ToArray());
    }

    // ==================== 嗜血狂魔（451103 / useType=43 / useArg.id=1131） ====================

    /// <summary>15天有效期内，每击杀1只小怪累计1点攻魔道，上限100000。</summary>
    public static bool IsBloodMadnessActive(RoleInfo role, long? now = null) =>
        role.Game.Counters.GetValueOrDefault(BloodMadnessExpireKey) >
        (now ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    public static void ActivateBloodMadness(RoleInfo role, JsonElement entry, int count)
    {
        if (entry.GetProperty("id").GetInt32() != BloodMadnessItemId ||
            entry.GetProperty("useType").GetInt32() != 43 ||
            entry.GetProperty("useArg").ValueKind != JsonValueKind.Object ||
            entry.GetProperty("useArg").GetProperty("id").GetInt32() != BloodMadnessUseArgId)
            throw new GameplayException("嗜血狂魔道具配置不符，物品已保留。");
        if (count is < 1 or > 500)
            throw new GameplayException("道具使用数量无效，物品已保留。");
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        long current = role.Game.Counters.GetValueOrDefault(BloodMadnessExpireKey);
        long start = Math.Max(now, current);
        long expire = Math.Min(int.MaxValue, checked(start + 15L * 86400 * count));
        role.Game.Counters[BloodMadnessExpireKey] = (int)expire;
        if (!role.Game.Counters.ContainsKey(BloodMadnessKillsKey))
            role.Game.Counters[BloodMadnessKillsKey] = 0;
    }

    // ==================== 击杀触发（451103/451106/451107） ====================

    /// <summary>击杀结算：推进嗜血狂魔小怪计数，并按特权439/440追加元宝或绑定灵符（每日上限）。</summary>
    /// <param name="role">击杀候选角色。</param><param name="config">固定配置。</param>
    /// <param name="monsterType">怪物类型，普通小怪为0/10/11。</param>
    /// <param name="eligible">属于真实击杀且非图腾等无效目标。</param>
    /// <returns>嗜血狂魔攻击属性是否变化，需要调用方重算属性。</returns>
    public static bool OnMonsterKilled(RoleInfo role, GameConfig config, int monsterType, bool eligible)
    {
        if (!eligible) return false;
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        bool attributeChanged = false;
        if (monsterType is 0 or 10 or 11 && IsBloodMadnessActive(role, now))
        {
            int kills = Math.Max(0, role.Game.Counters.GetValueOrDefault(BloodMadnessKillsKey));
            if (kills < BloodMadnessKillCap)
            {
                role.Game.Counters[BloodMadnessKillsKey] = kills + 1;
                attributeChanged = true;
            }
        }
        // 451106 一心搞钱（439）：每刀额外元宝100，每日上限100w（读取TeQuan specAttr 16/17）。
        if (PrivilegeHelper.HasActive(role, GoldPerKillPrivilegeId))
        {
            (int perHit, int cap) = PrivilegeSpec(config, GoldPerKillPrivilegeId, 16, 17);
            AddDailyCurrency(role, config, GoldKillDayKey, GoldKillAmountKey, currencyId: 1, perHit, cap);
        }
        // 451107 钱如雨下（440）：每刀额外绑定灵符1，每日上限1w（读取TeQuan specAttr 18/19）。
        if (PrivilegeHelper.HasActive(role, LingfuPerKillPrivilegeId))
        {
            (int perHit, int cap) = PrivilegeSpec(config, LingfuPerKillPrivilegeId, 18, 19);
            AddDailyCurrency(role, config, LingfuKillDayKey, LingfuKillAmountKey, currencyId: 33, perHit, cap);
        }
        return attributeChanged;
    }

    private static (int PerHit, int Cap) PrivilegeSpec(GameConfig config, int privilegeId, int perType, int capType)
    {
        int perHit = 0, cap = 0;
        JsonElement spec = config.Table("TeQuanConfig").GetProperty(privilegeId.ToString(CultureInfo.InvariantCulture))
            .GetProperty("specAttr");
        foreach (JsonElement attribute in spec.EnumerateArray())
        {
            int type = attribute.GetProperty("type").GetInt32();
            int value = attribute.GetProperty("value").GetInt32();
            if (type == perType) perHit = Math.Max(0, value);
            else if (type == capType) cap = Math.Max(0, value);
        }
        return (perHit, cap);
    }

    private static void AddDailyCurrency(RoleInfo role, GameConfig config, string dayKey, string amountKey,
        int currencyId, int perHit, int cap)
    {
        if (perHit <= 0 || cap <= 0) return;
        int day = ItemUseCountHelper.CurrentDay();
        int used = role.Game.Counters.GetValueOrDefault(dayKey) == day
            ? Math.Max(0, role.Game.Counters.GetValueOrDefault(amountKey)) : 0;
        int add = Math.Min(perHit, cap - used);
        if (add <= 0) return;
        RewardHelper.Apply(role, config, [new RewardInfo(0, currencyId, add)]);
        role.Game.Counters[dayKey] = day;
        role.Game.Counters[amountKey] = used + add;
    }

    // ==================== 鸿运当头（451104 / TeQuan 437）每日登录 ====================

    /// <summary>有效期内每日首次真人登录随机获得一张1-100元充值卡；背包满时保留至下次登录再发。</summary>
    public static void OnRealLogin(RoleInfo role, GameConfig config)
    {
        if (!PrivilegeHelper.HasActive(role, LuckCardPrivilegeId)) return;
        int day = ItemUseCountHelper.CurrentDay();
        if (role.Game.Counters.GetValueOrDefault(LuckLoginDayKey) == day) return;
        int[] cards = CardCatalog(config).OneToHundredCards;
        if (cards.Length == 0) return;
        int cardId = cards[Random.Shared.Next(cards.Length)];
        try { RewardHelper.Apply(role, config, [new RewardInfo(1, cardId, 1)]); }
        catch (GameplayException) { return; }
        role.Game.Counters[LuckLoginDayKey] = day;
    }
}
