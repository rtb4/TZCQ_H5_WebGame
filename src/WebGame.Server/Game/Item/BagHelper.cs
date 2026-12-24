using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>只修改待提交角色快照，集中维护背包容量、堆叠和实例编号。</summary>
internal static partial class BagHelper
{
    internal const long MaximumExactInteger = 9007199254740991;

    /// <summary>按配置堆叠或创建物品；容量不足时不修改背包。</summary>
    /// <param name="role">事务内独立角色快照。</param><param name="config">固定客户端配置。</param>
    /// <param name="itemId">真实 ItemConfig 编号。</param><param name="count">正数数量。</param>
    /// <param name="bagType">默认星纹奖励进入星盘袋，其他默认奖励优先进入符合收纳等级的乾坤袋；显式其他容器不改道。</param>
    /// <param name="bind">物品绑定状态，默认沿用普通奖励的绑定规则。</param>
    /// <param name="countryWarSeason">专属物品的来源赛季，零时读取当前公共赛季；普通物品始终为零。</param>
    public static void Add(RoleInfo role, GameConfig config, int itemId, int count, int bagType = 1,
        bool bind = true, int countryWarSeason = 0)
    {
        if (count <= 0)
            throw new GameplayException("物品数量必须大于零。");
        if (bagType is not (1 or 2 or 3 or 8 or 11 or 12 or 15 or 18 or 20))
            throw new GameplayException("该发物容器尚未支持。");
        JsonElement entry = ItemConfig(config, itemId);
        // r206 次元挖矿：BagType.Mine(11) 只接受 ItemConfig.bagType=11 的矿石（681101..681116/21160..21171）。
        if (bagType == 11 && !IsMineBagItem(config, itemId))
            throw new GameplayException("矿石只能收入次元矿背包。");
        var phase = CountryWarHelper.Phase(config);
        int season = entry.TryGetProperty("cwsItem", out JsonElement seasonItem) && seasonItem.GetInt32() == 1
            ? countryWarSeason > 0 ? countryWarSeason : phase.Phase > 0 ? phase.Season : 0 : 0;
        if (entry.TryGetProperty("cwsItem", out seasonItem) && seasonItem.GetInt32() == 1 && season <= 0)
            throw new GameplayException("当前没有有效国战赛季，不能发放赛季专属道具。");
        // 星纹在专用袋按配置堆叠，普通装备仍逐件分配UID。
        int overlay = Overlay(config, itemId);
        ItemInfo prototype = new() { ItemId = itemId, Bind = bind, Count = count, CountryWarSeason = season };
        if (bagType == 1 && AstrolabeHelper.IsItem(config, itemId))
            bagType = 18;
        // 魂印装备（ItemConfig.bagType=20）属于图腾魂印专用容器，客户端 PrimordialWearPanel 只从 BagType.PrimordialSoul 读取。
        else if (bagType == 1 && IsPrimordialSoulItem(config, itemId))
            bagType = 20;
        // r221 魂兽领域（948）：useType=87 兽魂/兽骨（ItemConfig.bagType=15）进入专用 BagType.BeastArea 容器。
        else if (bagType == 1 && IsBeastAreaItem(config, itemId))
            bagType = 15;
        else if (bagType == 1 && CanStoreInUniverse(role, config, itemId) && CanReceive(role, config, prototype, 8))
            bagType = 8;
        if ((bagType == 18) != AstrolabeHelper.IsItem(config, itemId))
            throw new GameplayException("星纹只能收入周天星盘专用袋。");
        if (bagType == 20 && !IsPrimordialSoulItem(config, itemId))
            throw new GameplayException("魂印装备只能收入图腾魂印容器。");
        if (bagType == 15 && !IsBeastAreaItem(config, itemId))
            throw new GameplayException("魂兽领域背包只接受兽魂与兽骨。");
        if (bagType == 8 && !CanStoreInUniverse(role, config, itemId))
            throw new GameplayException("该物品尚不能收入乾坤袋。");
        ItemInfo[] stacks = role.Game.Items.Where(item => item.EquipSlot < 0 && item.BagType == bagType &&
            CanStack(config, item, prototype) && item.Count < overlay).OrderBy(item => item.Index).ToArray();
        long free = stacks.Sum(item => (long)overlay - item.Count);
        long extra = Math.Max(0, (long)count - free);
        long slots = (extra + overlay - 1) / overlay;
        // 独立容器读取自身baseSize，不能借用主包容量或与快捷容器共享空位。
        int capacity = Capacity(role, config, bagType);
        int occupied = role.Game.Items.Count(item => item.EquipSlot < 0 && item.BagType == bagType);
        if (capacity < 1 || slots > capacity - occupied)
            throw new GameplayException("背包空间不足。");
        long firstUid = checked((role.ActorId << 22) + 1);
        long endUid = checked((role.ActorId + 1) << 22);
        if (slots > 0 && (role.Game.NextItemUid < firstUid ||
            role.Game.NextItemUid > MaximumExactInteger - slots + 1 ||
            role.Game.NextItemUid > endUid - slots))
            throw new GameplayException("物品编号已达到当前角色可分配的上限。");

        // 所有容量与编号检查完成后才修改候选快照。
        int remaining = count;
        foreach (ItemInfo stack in stacks)
        {
            int added = Math.Min(remaining, overlay - stack.Count);
            stack.Count += added;
            remaining -= added;
            if (remaining == 0)
                break;
        }
        while (remaining > 0)
        {
            int added = Math.Min(remaining, overlay);
            role.Game.Items.Add(new ItemInfo
            {
                Uid = AllocateUid(role), ItemId = itemId, Count = added,
                BagType = bagType, Index = FreeIndex(role, bagType, capacity), EquipSlot = -1, Bind = bind,
                CountryWarSeason = season
            });
            remaining -= added;
        }
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("item-gain", itemId, count, role.MapId));
    }

    /// <summary>扣除指定背包实例，禁止消费已穿戴物品。</summary>
    /// <param name="role">事务内独立角色快照。</param><param name="uid">当前角色拥有的实例编号。</param>
    /// <param name="count">需要扣除的正数数量。</param>
    public static void Remove(RoleInfo role, long uid, int count)
    {
        ItemInfo? item = role.Game.Items.FirstOrDefault(item => item.Uid == uid && item.EquipSlot < 0);
        if (count <= 0 || item is null || item.Count < count)
            throw new GameplayException("物品不存在或数量不足。");
        item.Count -= count;
        if (item.Count == 0)
            role.Game.Items.Remove(item);
    }

    /// <summary>按配置编号扣除主背包和乾坤袋道具，先确认总数再逐堆消费；仓库不参与。</summary>
    /// <param name="role">事务内独立角色。</param><param name="itemId">配置编号。</param>
    /// <param name="count">正数数量。</param>
    public static void RemoveById(RoleInfo role, int itemId, int count)
    {
        ItemInfo[] items = role.Game.Items.Where(item => item.ItemId == itemId &&
            item.EquipSlot < 0 && item.BagType is 1 or 8 or 20)
            .OrderBy(item => item.BagType).ThenBy(item => item.Index).ToArray();
        if (count <= 0 || items.Sum(item => (long)item.Count) < count)
            throw new GameplayException("物品数量不足。");
        int remaining = count;
        foreach (ItemInfo item in items)
        {
            int removed = Math.Min(remaining, item.Count);
            Remove(role, item.Uid, removed);
            remaining -= removed;
            if (remaining == 0)
                break;
        }
    }

    /// <summary>寻找主背包的实际空格，穿脱时复用空位而不重编号其他物品。</summary>
    /// <param name="role">当前候选快照。</param><returns>可用格子；背包满时抛出。</returns>
    public static int FreeIndex(RoleInfo role) => FreeIndex(role, 1, role.Game.BagCapacity);

    /// <summary>在指定容器真实容量内寻找空格，避免将快捷道具放入不可见位置。</summary>
    /// <param name="role">当前候选快照。</param><param name="bagType">物品目标容器。</param>
    /// <param name="capacity">该容器当前实际容量。</param><returns>独立容器内可用的一基索引。</returns>
    internal static int FreeIndex(RoleInfo role, int bagType, int capacity)
    {
        HashSet<int> used = role.Game.Items.Where(item => item.EquipSlot < 0 && item.BagType == bagType)
            .Select(item => item.Index).ToHashSet();
        for (int index = 1; index <= capacity; index++)
            if (!used.Contains(index))
                return index;
        throw new GameplayException("背包空间不足。");
    }

    /// <summary>从固定容器配置或乾坤袋当前成长读取实际容量，不借用其他容器格数。</summary>
    /// <param name="role">当前角色事实。</param><param name="config">固定配置。</param>
    /// <param name="bag">容器编号。</param><returns>实际可用格数，未激活乾坤袋为零。</returns>
    internal static int Capacity(RoleInfo role, GameConfig config, int bag)
    {
        if (bag == 1) return role.Game.BagCapacity;
        if (bag == 8) return UniverseBagHelper.Capacity(role, config);
        return config.Table("BagCapacityConfig").TryGetProperty(bag.ToString(CultureInfo.InvariantCulture),
            out JsonElement container) ? container.GetProperty("baseSize").GetInt32() :
            throw new GameplayException("容器配置不存在。");
    }

    /// <summary>只允许配置明确标注且当前乾坤袋等级足够的物品收入独立容器。</summary>
    /// <param name="role">角色成长事实。</param><param name="config">固定物品配置。</param>
    /// <param name="itemId">物品编号。</param><returns>已激活且收纳等级达标时为真。</returns>
    internal static bool CanStoreInUniverse(RoleInfo role, GameConfig config, int itemId)
    {
        return UniverseBagHelper.CanStore(role, config, itemId);
    }

    /// <summary>通过物品配置识别魂印装备（ItemConfig.bagType=20，图腾魂印专用容器）。</summary>
    /// <param name="config">固定配置。</param>
    /// <param name="itemId">物品编号。</param>
    /// <returns>配置声明 bagType=20 时为真。</returns>
    internal static bool IsPrimordialSoulItem(GameConfig config, int itemId) =>
        config.Table("ItemConfig").TryGetProperty(itemId.ToString(CultureInfo.InvariantCulture),
            out JsonElement item) && item.TryGetProperty("bagType", out JsonElement bagType) &&
        bagType.ValueKind == JsonValueKind.Number && bagType.TryGetInt32(out int value) && value == 20;

    /// <summary>通过物品配置识别次元矿背包物品（ItemConfig.bagType=11，矿石 681101..681116 与黄金岩晶矿 21160..21171）。</summary>
    /// <param name="config">固定配置。</param><param name="itemId">物品编号。</param>
    /// <returns>配置声明 bagType=11 时为真。</returns>
    internal static bool IsMineBagItem(GameConfig config, int itemId) =>
        config.Table("ItemConfig").TryGetProperty(itemId.ToString(CultureInfo.InvariantCulture),
            out JsonElement item) && item.TryGetProperty("bagType", out JsonElement bagType) &&
        bagType.ValueKind == JsonValueKind.Number && bagType.TryGetInt32(out int value) && value == 11;

    /// <summary>通过物品配置识别魂兽领域兽魂/兽骨装备（ItemConfig.bagType=15 且 useType=87，r221）。</summary>
    /// <param name="config">固定配置。</param><param name="itemId">物品编号。</param>
    /// <returns>配置声明 bagType=15 且 useType=87 时为真。</returns>
    internal static bool IsBeastAreaItem(GameConfig config, int itemId) => BeastAreaHelper.IsEquipItem(config, itemId);

    /// <summary>判断两实例能否合堆，实例属性、绑定和星数不同的物品始终分开。</summary>
    /// <param name="config">固定物品配置。</param><param name="first">目标实例。</param>
    /// <param name="second">来源实例。</param><returns>允许堆叠的普通道具或星纹且完整实例状态相同时为真。</returns>
    internal static bool CanStack(GameConfig config, ItemInfo first, ItemInfo second) =>
        first.ItemId == second.ItemId && first.Bind == second.Bind &&
        first.CountryWarSeason == second.CountryWarSeason &&
        first.WhiteStar == second.WhiteStar && first.GoldStar == second.GoldStar &&
        (!IsEquipment(config, first.ItemId) || AstrolabeHelper.IsItem(config, first.ItemId)) &&
        first.Attributes.OrderBy(pair => pair.Key).SequenceEqual(second.Attributes.OrderBy(pair => pair.Key));

    /// <summary>在不修改角色的前提下核对完整实例数量是否能够进入指定容器。</summary>
    /// <param name="role">当前候选。</param><param name="config">固定配置。</param>
    /// <param name="item">保留实例状态及数量的物品。</param><param name="bag">目标容器。</param>
    /// <returns>合堆及空格足够时为真。</returns>
    internal static bool CanReceive(RoleInfo role, GameConfig config, ItemInfo item, int bag)
    {
        int overlay = Overlay(config, item.ItemId);
        long free = role.Game.Items.Where(value => value.EquipSlot < 0 && value.BagType == bag &&
            CanStack(config, value, item)).Sum(value => (long)Math.Max(0, overlay - value.Count));
        long extra = Math.Max(0, item.Count - free);
        long slots = (extra + overlay - 1) / overlay;
        return slots <= Capacity(role, config, bag) - role.Game.Items.Count(value =>
            value.EquipSlot < 0 && value.BagType == bag);
    }

    /// <summary>读取真实堆叠上限，星纹沿专属配置，其余装备及未配置上限的物品均为单件。</summary>
    /// <param name="config">固定配置。</param><param name="itemId">物品编号。</param>
    /// <returns>正数堆叠上限。</returns>
    internal static int Overlay(GameConfig config, int itemId) =>
        (!IsEquipment(config, itemId) || AstrolabeHelper.IsItem(config, itemId)) &&
        ItemConfig(config, itemId).TryGetProperty("overlayCount", out JsonElement value)
            ? Math.Max(1, value.GetInt32()) : 1;

    /// <summary>在角色独占编号块内分配新UID，转移完整实例不调用此方法。</summary>
    /// <param name="role">持有候选物品状态的角色。</param><returns>double可精确表达的唯一整数。</returns>
    internal static long AllocateUid(RoleInfo role)
    {
        long first = checked((role.ActorId << 22) + 1), end = checked((role.ActorId + 1) << 22);
        if (role.Game.NextItemUid < first || role.Game.NextItemUid >= end ||
            role.Game.NextItemUid > MaximumExactInteger)
            throw new GameplayException("物品编号已达到当前角色可分配的上限。");
        return role.Game.NextItemUid++;
    }

    /// <summary>拾取完整实例内容，重新分配归属UID并保留绑定、星数与属性。</summary>
    /// <param name="role">拾取者独立候选。</param><param name="config">固定配置。</param>
    /// <param name="source">地物中的独立实例内容，调用后不修改来源。</param>
    internal static void AddInstance(RoleInfo role, GameConfig config, ItemInfo source)
    {
        int bag = AstrolabeHelper.IsItem(config, source.ItemId) ? 18 :
            IsPrimordialSoulItem(config, source.ItemId) ? 20 :
            CanStoreInUniverse(role, config, source.ItemId) && CanReceive(role, config, source, 8) ? 8 : 1;
        if (source.Count <= 0 || !CanReceive(role, config, source, bag))
            throw new GameplayException("背包空间不足。");
        int remaining = source.Count, overlay = Overlay(config, source.ItemId);
        foreach (ItemInfo stack in role.Game.Items.Where(value => value.EquipSlot < 0 &&
                     value.BagType == bag && CanStack(config, value, source)).OrderBy(value => value.Index))
        {
            int amount = Math.Min(remaining, overlay - stack.Count);
            stack.Count += amount;
            remaining -= amount;
            if (remaining == 0) break;
        }
        while (remaining > 0)
        {
            ItemInfo added = source.Clone();
            added.Uid = AllocateUid(role);
            added.Count = Math.Min(remaining, overlay);
            added.BagType = bag;
            added.EquipSlot = -1;
            added.Index = FreeIndex(role, bag, Capacity(role, config, bag));
            role.Game.Items.Add(added);
            remaining -= added.Count;
        }
        GameplayEventHelper.OnEvent(role, config,
            new GameplayEvent("item-gain", source.ItemId, source.Count, role.MapId));
    }

    /// <summary>在统一重算入口校验每种容器的一基格位、数量及实例属性，旧档不自动改写。</summary>
    /// <param name="role">待读取或保存的角色。</param><param name="config">固定容器配置。</param>
    internal static void Validate(RoleInfo role, GameConfig config)
    {
        if (role.Game.BagCapacity != config.Table("BagCapacityConfig").GetProperty("1")
                .GetProperty("baseSize").GetInt32())
            throw new InvalidDataException("主背包容量不符合当前固定配置，请按项目约定清理旧档。");
        foreach (ItemInfo item in role.Game.Items)
        {
            if (item.BagType is not (1 or 2 or 3 or 8 or 11 or 12 or 15 or 18 or 20) || item.Attributes is null ||
                item.Attributes.Any(pair => pair.Key < 0 || !double.IsFinite(pair.Value)) ||
                item.WhiteStar < 0 || item.GoldStar < 0 || (long)item.WhiteStar + item.GoldStar > 10 ||
                item.CountryWarSeason < 0 ||
                item.Count <= 0 || item.Count > Overlay(config, item.ItemId) ||
                item.EquipSlot < 0 && item.BagType == 8 && !CanStoreInUniverse(role, config, item.ItemId) ||
                item.BagType == 11 && !IsMineBagItem(config, item.ItemId) ||
                item.BagType == 20 && !IsPrimordialSoulItem(config, item.ItemId) ||
                item.BagType == 15 && !IsBeastAreaItem(config, item.ItemId) ||
                item.EquipSlot < 0 && (item.Index < 1 || item.Index > Capacity(role, config, item.BagType)) ||
                item.EquipSlot < 0 && ((item.BagType == 18) != AstrolabeHelper.IsItem(config, item.ItemId)) ||
                item.EquipSlot >= 0 && (item.Index != -1 || item.Count != 1 ||
                    !EquipHelper.SupportedPositions.Contains(item.EquipSlot)))
                throw new InvalidDataException("物品容器、格位或实例状态无效，请按项目约定清理旧档。");
        }
    }

    /// <summary>读取一份真实物品配置，不允许创建未知编号。</summary>
    /// <param name="config">配置缓存。</param><param name="itemId">物品编号。</param>
    /// <returns>只读配置节点。</returns>
    public static JsonElement ItemConfig(GameConfig config, int itemId) =>
        config.Table("ItemConfig").TryGetProperty(itemId.ToString(CultureInfo.InvariantCulture), out JsonElement item)
            ? item : throw new GameplayException("物品配置不存在。");

    /// <summary>通过装备属性表确认装备身份，不根据名称或显示属性猜测。</summary>
    /// <param name="config">配置缓存。</param><param name="itemId">物品编号。</param>
    /// <returns>存在装备属性记录时返回true。</returns>
    public static bool IsEquipment(GameConfig config, int itemId) =>
        config.Table("EquipConfig").TryGetProperty(itemId.ToString(CultureInfo.InvariantCulture), out _);

    /// <summary>校验已经实现的实体属性前置条件，未知条件直接拒绝。</summary>
    /// <param name="role">候选角色。</param><param name="entry">可包含properyLimit的配置节点。</param>
    /// <param name="config">装备品阶条件使用的固定配置。</param>
    public static void CheckPropertyLimits(RoleInfo role, JsonElement entry, GameConfig? config = null)
    {
        if (!entry.TryGetProperty("properyLimit", out JsonElement limits))
            return;
        CheckPropertyConditions(role, limits, config);
    }

    /// <summary>核对配置中的表现属性条件数组，供道具、系统开启及装备共用。</summary>
    /// <param name="role">拥有权威属性事实的角色。</param><param name="limits">原始条件数组。</param>
    /// <param name="config">装备品阶条件使用的固定配置。</param>
    /// <exception cref="GameplayException">条件格式、运算或属性尚未实现，或角色没有达到要求。</exception>
    internal static void CheckPropertyConditions(RoleInfo role, JsonElement limits, GameConfig? config = null)
    {
        if (limits.ValueKind != JsonValueKind.Array)
            throw new GameplayException("属性条件数组无效。");
        foreach (JsonElement condition in limits.EnumerateArray())
        {
            int id = condition.GetProperty("id").GetInt32();
            // 大陆与神格条件必须读取真实到访和穿戴事实，不能用预览值满足入口。
            double actual = id switch
            {
                12 => role.Sex, 14 => ExpHelper.DisplayLevel(role), 171 => role.Level, 29 => role.Job,
                33 => checked(role.Game.RebirthLevel + role.Game.ExtraRebirthLevel),
                165 => GameplayConditionHelper.Appearance(role, 165),
                // r218：装备品阶条件 46(火龙之心槽10)/47(斗笠槽14)/48(盾牌槽13)/50(治疗宝珠槽120)/
                // 51(战鼓槽118)/52(复活特戒槽117)/53(麻痹特戒槽119) 与 55(圣龙之魂 LevelGrowth167/1) 统一走真实事实。
                46 or 47 or 48 or 50 or 51 or 52 or 53 when config is not null =>
                    GameplayConditionHelper.Appearance(role, id, config),
                55 => GameplayConditionHelper.Appearance(role, id, config),
                214 or 215 => GameplayConditionHelper.Appearance(role, id, config),
                169 => role.Game.SubJob,
                _ => throw new GameplayException($"当前尚未支持属性条件 {id}。")
            };
            long required = condition.GetProperty("value").GetInt64();
            string operation = condition.TryGetProperty("type", out JsonElement type)
                ? type.GetString() ?? ">=" : ">=";
            bool accepted = operation switch
            {
                ">" => actual > required, ">=" => actual >= required,
                "<" => actual < required, "<=" => actual <= required,
                "==" => actual == required, "!=" => actual != required,
                _ => throw new GameplayException("物品包含尚未支持的条件运算。")
            };
            if (!accepted)
                throw new GameplayException("角色尚未满足使用或穿戴条件。");
        }
    }
}
