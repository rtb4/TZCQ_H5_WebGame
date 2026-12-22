using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>只修改待提交角色快照，集中维护背包容量、堆叠和实例编号。</summary>
internal static class BagHelper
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
        if (bagType is not (1 or 2 or 3 or 8 or 12 or 13 or 14 or 15 or 16 or 17 or 18 or 19 or 21))
            throw new GameplayException("该发物容器尚未支持。");
        JsonElement entry = ItemConfig(config, itemId);
        var phase = CountryWarHelper.Phase(config);
        int season = entry.TryGetProperty("cwsItem", out JsonElement seasonItem) && seasonItem.GetInt32() == 1
            ? countryWarSeason > 0 ? countryWarSeason : phase.Phase > 0 ? phase.Season : 0 : 0;
        if (entry.TryGetProperty("cwsItem", out seasonItem) && seasonItem.GetInt32() == 1 && season <= 0)
            throw new GameplayException("当前没有有效国战赛季，不能发放赛季专属道具。");
        // 星纹在专用袋按配置堆叠，普通装备仍逐件分配UID。
        int overlay = Overlay(config, itemId);
        ItemInfo prototype = new() { ItemId = itemId, Bind = bind, Count = count, CountryWarSeason = season };
        // 15是魂兽领域专用袋：只收1090..1271的七部位兽骨，其他道具误投会生成客户端看不到的实例。
        if (bagType == 15 && !IsBeastAreaItem(config, itemId))
            throw new GameplayException("该道具不能放入魂兽领域背包。");
        // 16是荒古背包（客户端 BagType.ReXueLottery）：荒古宝阁抽到的圣装与荒古材料统一落这里，
        // 与武神17同理，落进主包后荒古面板的“荒古背包”页签永远读不到。
        if (bagType == 16 && !IsHolyEquipItem(config, itemId))
            throw new GameplayException("该道具不能放入荒古背包。");
        // 13是龙神背包（客户端 BagType.DragonSon）：九转龙神的面甲与首饰必须落在这里，
        // 客户端 DragonSonBagWin 只按 bagType=13 读本地缓存，落进主包的面甲在“龙神背包”里永远看不到。
        if (bagType == 13 && !IsDragonSonItem(config, itemId))
            throw new GameplayException("该道具不能放入龙神背包。");
        // 14 是龙神珍宝袋（客户端 BagType.DragonSonInlay）：21610xxx 珍宝全部声明 bagType=14，
        // 客户端龙神面板的镶嵌列表只读 getItemsByBagType(14)，落在主包里的珍宝永远选不到。
        if (bagType == 14 && !IsDragonSonInlayItem(config, itemId))
            throw new GameplayException("该道具不能放入龙神珍宝背包。");
        // 21 是飞升符文背包（客户端 BagType.RuneAscension）：飞升符文与品质符文只能落这里，
        // 客户端符文面板的 getBagItems() 只读 getItemsByBagType(21)，落进主包就永远选不到。
        if (bagType == 21 && !RuneAscensionHelper.IsBagItem(config, itemId))
            throw new GameplayException("该道具不能放入飞升符文背包。");
        // 19 是万界争锋背包（客户端 BagType.CountryWar）：ItemConfig 已把玄铁兵符/黄金虎符/
        // 战国币/将魂/武将碎片等标成 bagType=19，而 CountryWarBagShowPanel 只读
        // getFillVirtualDataArr(19,0,1,240)，落进主包的万界道具在「万界背包」里一件都看不到。
        if (bagType == 1 && IsCountryWarBagItem(config, itemId))
            bagType = 19;
        if (bagType == 19 && !IsCountryWarBagItem(config, itemId))
            throw new GameplayException("该道具不能放入万界背包。");
        // 快捷使用栏（客户端 BagType.QuickUse=2）：回城石/随机石/召唤令等13件在ItemConfig里
        // 明确声明bagType=2，快捷栏只读getGoodsByTypeAndId(2)，奖励和商店购买默认落主包时
        // 快捷栏永远显示「+」且买了不加数量。
        if (bagType == 1 && entry.TryGetProperty("bagType", out JsonElement declaredBag) &&
            declaredBag.ValueKind == JsonValueKind.Number && declaredBag.GetInt32() == 2)
            bagType = 2;
        if (bagType == 1 && AstrolabeHelper.IsItem(config, itemId))
            bagType = 18;
        // 飞升符文同理：品质符文(332081~332088)、符文密钥(331100)与符文本体都要进 21。
        else if (bagType == 1 && RuneAscensionHelper.IsBagItem(config, itemId))
            bagType = 21;
        // 武神装备必须落在容器17（客户端 BagType.WuShen）：WuShenSys.getBagList 只读
        // getItemsByBagType(17)，落进普通背包的道具在“专属打造”面板里永远列不出来。
        else if (bagType == 1 && IsWushenEquip(config, itemId))
            bagType = 17;
        else if (bagType == 1 && IsDragonSonItem(config, itemId))
            bagType = 13;
        else if (bagType == 1 && IsDragonSonInlayItem(config, itemId))
            bagType = 14;
        else if (bagType == 1 && IsBeastAreaItem(config, itemId))
            bagType = 15;
        else if (bagType == 1 && CanStoreInUniverse(role, config, itemId) && CanReceive(role, config, prototype, 8))
            bagType = 8;
        if ((bagType == 18) != AstrolabeHelper.IsItem(config, itemId))
            throw new GameplayException("星纹只能收入周天星盘专用袋。");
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

    /// <summary>
    /// 登录整理：把散落在主背包/乾坤袋里的快捷使用栏道具（ItemConfig.bagType=2）挪进容器2。
    /// 旧存档里买过的回城石都落在主包，快捷栏只读容器2，玩家会表现为「买了不添加」。
    /// </summary>
    /// <param name="role">登录候选角色。</param><param name="config">固定配置。</param>
    /// <returns>本次实际挪动的件数。</returns>
    public static int NormalizeQuickUse(RoleInfo role, GameConfig config)
    {
        const int quickUse = 2;
        ItemInfo[] stray = role.Game.Items.Where(item => item.EquipSlot < 0 && item.BagType is 1 or 8 &&
            ItemConfig(config, item.ItemId) is JsonElement entry && entry.TryGetProperty("bagType", out JsonElement declared) &&
            declared.ValueKind == JsonValueKind.Number && declared.GetInt32() == quickUse).ToArray();
        int moved = 0;
        foreach (ItemInfo item in stray)
        {
            if (!role.Game.Items.Contains(item))
                continue;
            int count = item.Count;
            bool bind = item.Bind;
            try
            {
                // 先用统一入口按容器2容量与堆叠规则落位；容量不足时保留在原容器。
                Add(role, config, item.ItemId, count, quickUse, bind);
            }
            catch (GameplayException)
            {
                continue;
            }
            Remove(role, item.Uid, count);
            moved += count;
        }
        if (moved > 0)
            UIMessage.SendLogger($"快捷栏整理：{role.Name} 把 {moved} 件快捷道具挪进快捷使用栏。");
        return moved;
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

    /// <summary>客户端 getGoodsCount 统计的支付容器：主包、快捷、乾坤袋(8)及各专属容器；仓库3不参与。</summary>
    internal static readonly int[] ConsumableBags = [1, 2, 8, 11, 13, 14, 15, 16, 17, 18, 19, 20, 21];

    /// <summary>按配置编号扣除客户端可见的全部普通容器道具，先确认总数再逐堆消费；仓库不参与。</summary>
    /// <param name="role">事务内独立角色。</param><param name="itemId">配置编号。</param>
    /// <param name="count">正数数量。</param>
    public static void RemoveById(RoleInfo role, int itemId, int count)
    {
        // 与RewardHelper.Consume的可用量统计严格一致，快捷容器里的消耗品也能真实支付。
        // 容器集合必须与客户端 getGoodsCount 对齐（含乾坤袋8、龙神13/14、兽域15、热血抽奖16、
        // 武神17、星盘18、国战19、原魂20、符文21），否则面板显示"7/2"却报"道具数量不足"。
        ItemInfo[] items = role.Game.Items.Where(item => item.ItemId == itemId &&
            item.EquipSlot < 0 && ConsumableBags.Contains(item.BagType))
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

    /// <summary>把指定容器的全部未穿戴物品搬进主背包，返回实际搬出的件数。</summary>
    /// <remarks>
    /// 客户端荒古背包（ReXueDepotWin）的「一键取出」调用 BagCC.sendMoveToBag(16)，也就是
    /// 3/37{bagType}；此前服务端没有 37 的处理器，点按钮什么都不发生。
    /// 主包格满时只搬得动的部分，剩余继续留在原容器，下一次取出会接着搬。
    /// </remarks>
    /// <param name="role">事务内候选角色。</param><param name="config">固定配置。</param>
    /// <param name="fromBag">来源容器。</param>
    /// <returns>实际搬出的物品件数。</returns>
    internal static int MoveBagToMain(RoleInfo role, GameConfig config, int fromBag)
    {
        ItemInfo[] moving = role.Game.Items
            .Where(item => item.EquipSlot < 0 && item.BagType == fromBag)
            .OrderBy(item => item.Index)
            .ToArray();
        int moved = 0;
        foreach (ItemInfo item in moving)
        {
            // 可合堆的道具优先并进主包里已有的同类堆，先腾出格位再谈新格。
            int overlay = Overlay(config, item.ItemId);
            if (overlay > 1)
            {
                ItemInfo? stack = role.Game.Items.FirstOrDefault(candidate => candidate != item &&
                    candidate.EquipSlot < 0 && candidate.BagType == 1 && candidate.ItemId == item.ItemId &&
                    candidate.Bind == item.Bind && candidate.CountryWarSeason == item.CountryWarSeason &&
                    candidate.Count < overlay);
                if (stack is not null)
                {
                    int amount = Math.Min(item.Count, overlay - stack.Count);
                    stack.Count += amount;
                    item.Count -= amount;
                    moved += amount;
                    if (item.Count <= 0)
                        role.Game.Items.Remove(item);
                    continue;
                }
            }
            int index;
            try
            {
                index = FreeIndex(role, 1, role.Game.BagCapacity);
            }
            catch (GameplayException)
            {
                break;
            }
            item.BagType = 1;
            item.Index = index;
            moved += item.Count;
        }
        return moved;
    }

    /// <summary>判断物品是否为武神装备：WushenEquipConfig 的键就是武神装备物品号。</summary>
    /// <param name="config">固定客户端配置。</param><param name="itemId">物品编号。</param>
    /// <returns>是武神装备时为真。</returns>
    internal static bool IsWushenEquip(GameConfig config, int itemId) =>
        config.TryEntry("WushenEquipConfig", itemId, out _);

    /// <summary>通过 ItemConfig 的 bagType 判断物品是否属于万界争锋背包(19)。</summary>
    /// <param name="config">固定客户端配置。</param><param name="itemId">物品编号。</param>
    /// <returns>配置声明 bagType=19 时为真。</returns>
    internal static bool IsCountryWarBagItem(GameConfig config, int itemId)
    {
        JsonElement entry = ItemConfig(config, itemId);
        return entry.TryGetProperty("bagType", out JsonElement bag) &&
            bag.ValueKind == JsonValueKind.Number && bag.TryInt32(out int value) && value == 19;
    }

    /// <summary>
    /// 登录把误落在普通容器的万界争锋道具搬进容器19。
    /// 旧实现统一发进主包，而客户端「万界背包」只读 getItemsByBagType(19)，
    /// 于是兵符、虎符、战国币、将魂、武将碎片全在普通背包里，万界背包整页空白。
    /// </summary>
    /// <param name="role">登录中的权威角色。</param><param name="config">固定客户端配置。</param>
    /// <returns>实际搬运的件数。</returns>
    internal static int MoveCountryWarItemsToOwnBag(RoleInfo role, GameConfig config)
    {
        ItemInfo[] pending = role.Game.Items
            .Where(item => item.EquipSlot < 0 && item.BagType != 19 &&
                IsCountryWarBagItem(config, item.ItemId))
            .ToArray();
        if (pending.Length == 0)
            return 0;
        int capacity = Capacity(role, config, 19);
        int moved = 0;
        foreach (ItemInfo item in pending)
        {
            if (moved >= capacity)
                break;
            item.BagType = 19;
            item.Index = FreeIndex(role, 19, capacity);
            moved++;
        }
        return moved;
    }

    /// <summary>
    /// 登录把误落在普通容器的武神装备搬进容器17。
    /// 旧版本给这类道具一律发进主包，而客户端“武神专属背包/专属打造/一键打造”
    /// 只读 getItemsByBagType(17)，于是背包里明明有装备、打造面板却一件都读不到。
    /// </summary>
    /// <param name="role">登录中的权威角色。</param><param name="config">固定客户端配置。</param>
    /// <returns>实际搬运的件数。</returns>
    internal static int MoveWushenEquipToOwnBag(RoleInfo role, GameConfig config)
    {
        ItemInfo[] pending = role.Game.Items
            .Where(item => item.EquipSlot < 0 && item.BagType != 17 && IsWushenEquip(config, item.ItemId))
            .ToArray();
        if (pending.Length == 0)
            return 0;
        int capacity = Capacity(role, config, 17);
        int moved = 0;
        foreach (ItemInfo item in pending)
        {
            if (moved >= capacity)
                break;
            item.BagType = 17;
            item.Index = FreeIndex(role, 17, capacity);
            moved++;
        }
        return moved;
    }

    /// <summary>
    /// 登录把误落在普通容器的飞升符文搬进容器21。
    /// 客户端飞升符文面板的符文背包与镶嵌列表只读 getItemsByBagType(21)，
    /// 落在主包的品质符文、符文密钥与符文本体在面板里一件都列不出来。
    /// </summary>
    /// <param name="role">登录中的权威角色。</param><param name="config">固定客户端配置。</param>
    /// <returns>实际搬运的件数。</returns>
    internal static int MoveRuneAscensionItemsToOwnBag(RoleInfo role, GameConfig config)
    {
        ItemInfo[] pending = role.Game.Items
            .Where(item => item.EquipSlot < 0 && item.BagType != 21 &&
                RuneAscensionHelper.IsBagItem(config, item.ItemId))
            .ToArray();
        if (pending.Length == 0)
            return 0;
        int capacity = Capacity(role, config, 21);
        int moved = 0;
        foreach (ItemInfo item in pending)
        {
            if (moved >= capacity)
                break;
            item.BagType = 21;
            item.Index = FreeIndex(role, 21, capacity);
            moved++;
        }
        return moved;
    }

    /// <summary>从固定容器配置或乾坤袋当前成长读取实际容量，不借用其他容器格数。</summary>    /// <param name="role">当前角色事实。</param><param name="config">固定配置。</param>
    /// <param name="bag">容器编号。</param><returns>实际可用格数，未激活乾坤袋为零。</returns>
    internal static int Capacity(RoleInfo role, GameConfig config, int bag)
    {
        if (bag == 1) return role.Game.BagCapacity;
        if (bag == 8) return UniverseBagHelper.Capacity(role, config);
        return config.TryEntry("BagCapacityConfig", bag,
            out JsonElement container) ? container.GetProperty("baseSize").GetInt32() :
            throw new GameplayException("容器配置不存在。");
    }

    /// <summary>主背包每页格数，与客户端 iBag.TAB_MAX_NUM(48) 一致，容量除以它即为页签数。</summary>
    internal const int PageSlots = 48;

    /// <summary>主背包页数上限：客户端页签按容量除 48 无条件生成，这里只防止异常叠加。</summary>
    internal const int MaxCapacity = PageSlots * 20;

    /// <summary>按「【背包+1页】永久」道具真实扩容主背包，返回扩容后的总格数。</summary>
    /// <param name="role">事务内独立角色快照。</param><param name="config">固定配置。</param>
    /// <param name="pages">本次增加页数，必须为正。</param><returns>扩容后的主背包格数。</returns>
    internal static int ExpandPages(RoleInfo role, GameConfig config, int pages)
    {
        if (pages <= 0)
            throw new GameplayException("背包扩容数量无效，物品已保留。");
        int baseSize = config.Entry("BagCapacityConfig", 1)
            .GetProperty("baseSize").GetInt32();
        // 旧档可能仍是固定容量，先按配置底线对齐再向上叠加，已有页数不受影响。
        long capacity = (long)Math.Max(role.Game.BagCapacity, baseSize) + (long)PageSlots * pages;
        if (capacity > MaxCapacity)
            throw new GameplayException("主背包已达到页数上限，物品已保留。");
        role.Game.BagCapacity = (int)capacity;
        return role.Game.BagCapacity;
    }

    /// <summary>只允许配置明确标注且当前乾坤袋等级足够的物品收入独立容器。</summary>
    /// <param name="role">角色成长事实。</param><param name="config">固定物品配置。</param>
    /// <param name="itemId">物品编号。</param><returns>已激活且收纳等级达标时为真。</returns>
    internal static bool CanStoreInUniverse(RoleInfo role, GameConfig config, int itemId)
    {
        return UniverseBagHelper.CanStore(role, config, itemId);
    }

    /// <summary>判断两实例能否合堆，实例属性、绑定和星数不同的物品始终分开。</summary>
    /// <param name="config">固定物品配置。</param><param name="first">目标实例。</param>
    /// <param name="second">来源实例。</param><returns>允许堆叠的普通道具或星纹且完整实例状态相同时为真。</returns>
    internal static bool CanStack(GameConfig config, ItemInfo first, ItemInfo second) =>
        first.ItemId == second.ItemId && first.Bind == second.Bind &&
        first.CountryWarSeason == second.CountryWarSeason &&
        first.WhiteStar == second.WhiteStar && first.GoldStar == second.GoldStar &&
        (!IsWearable(config, first.ItemId) || AstrolabeHelper.IsItem(config, first.ItemId)) &&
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

    /// <summary>读取真实堆叠上限，星纹与可堆叠材料沿专属配置，能穿戴的装备一律单件。</summary>
    /// <param name="config">固定配置。</param><param name="itemId">物品编号。</param>
    /// <returns>正数堆叠上限。</returns>
    internal static int Overlay(GameConfig config, int itemId) =>
        // 龙血这类「有属性行但不能穿戴」的道具也走 overlayCount 合堆，否则每次掉落各占一格。
        (!IsWearable(config, itemId) || AstrolabeHelper.IsItem(config, itemId)) &&
        ItemConfig(config, itemId).TryGetProperty("overlayCount", out JsonElement value)
            ? Math.Max(1, value.GetInt32()) : 1;

    /// <summary>
    /// 通过 ItemDescConfig 的 pos 判断物品是否真能穿戴：只有真的能进装备槽位才算单件实例。
    /// 创世龙血、灭界龙血在 EquipConfig 里有属性行但 descIndex 指向的道具描述没有 pos，
    /// 旧实现把它们当装备，导致 overlayCount=99999999 也不合堆。
    /// </summary>
    /// <param name="config">固定配置。</param><param name="itemId">物品编号。</param>
    /// <returns>存在装备属性行且道具描述带合法部位时为真。</returns>
    internal static bool IsWearable(GameConfig config, int itemId)
    {
        if (!IsEquipment(config, itemId))
            return false;
        JsonElement entry = ItemConfig(config, itemId);
        return entry.TryGetProperty("descIndex", out JsonElement index) && index.TryInt32(out int desc) &&
               config.TryEntry("ItemDescConfig", desc, out JsonElement description) &&
               description.TryGetProperty("pos", out JsonElement positions) &&
               positions.ValueKind == JsonValueKind.Array && positions.GetArrayLength() > 0;
    }

    /// <summary>
    /// 把背包里已经分散的可堆叠材料重新合成一堆，数量不变、只释放多余格位。
    /// 旧版本发奖时不做合堆，存档里同编号道具会散成多条 Count=1；读取旧档后执行一次即可恢复。
    /// </summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    internal static void CompactStacks(RoleInfo role, GameConfig config)
    {
        ItemInfo[] loose = role.Game.Items
            .Where(item => item.EquipSlot < 0 && Overlay(config, item.ItemId) > 1).ToArray();
        if (loose.Length < 2)
            return;
        foreach (IGrouping<string, ItemInfo> group in loose.GroupBy(item => string.Join('|',
                     item.ItemId, item.BagType, item.Bind, item.CountryWarSeason, item.WhiteStar,
                     item.GoldStar, string.Join(',', item.Attributes.OrderBy(pair => pair.Key)
                         .Select(pair => pair.Key + "=" + pair.Value)))))
        {
            int overlay = Overlay(config, group.First().ItemId);
            ItemInfo target = group.OrderBy(item => item.Index).First();
            foreach (ItemInfo stack in group.Where(item => !ReferenceEquals(item, target)).OrderBy(item => item.Index))
            {
                if (target.Count >= overlay)
                    target = stack;
                int moved = Math.Min(stack.Count, overlay - target.Count);
                target.Count += moved;
                stack.Count -= moved;
                if (stack.Count == 0)
                    role.Game.Items.Remove(stack);
            }
        }
    }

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
        // 主背包允许在配置底线之上按整页扩容，页数必须整除48，避免半页旧档。
        int baseCapacity = config.Entry("BagCapacityConfig", 1)
            .GetProperty("baseSize").GetInt32();
        if (role.Game.BagCapacity < baseCapacity || role.Game.BagCapacity > MaxCapacity ||
            (role.Game.BagCapacity - baseCapacity) % PageSlots != 0)
            throw new InvalidDataException("主背包容量不符合当前固定配置，请按项目约定清理旧档。");
        foreach (ItemInfo item in role.Game.Items)
        {
            // 17 是武神装备专属容器：漏掉它会让武神装备一搬进容器17就整份存档校验失败，
            // 角色进入“提交待确认”后登录初始化直接中断，表现为卡在加载地图 80%。
            if (item.BagType is not (1 or 2 or 3 or 8 or 12 or 13 or 14 or 15 or 16 or 17 or 18 or 19 or 21) ||
                item.Attributes is null ||
                item.Attributes.Any(pair => pair.Key < 0 || !double.IsFinite(pair.Value)) ||
                item.WhiteStar < 0 || item.GoldStar < 0 || (long)item.WhiteStar + item.GoldStar > 10 ||
                item.CountryWarSeason < 0 ||
                item.Count <= 0 || item.Count > Overlay(config, item.ItemId) ||
                item.EquipSlot < 0 && item.BagType == 8 && !CanStoreInUniverse(role, config, item.ItemId) ||
                item.EquipSlot < 0 && item.BagType == 15 && !IsBeastAreaItem(config, item.ItemId) ||
                item.EquipSlot < 0 && item.BagType == 16 && !IsHolyEquipItem(config, item.ItemId) ||
                item.EquipSlot < 0 && item.BagType == 13 && !IsDragonSonItem(config, item.ItemId) ||
                item.EquipSlot < 0 && item.BagType == 14 && !IsDragonSonInlayItem(config, item.ItemId) ||
                item.EquipSlot < 0 && (item.Index < 1 || item.Index > Capacity(role, config, item.BagType)) ||
                item.EquipSlot < 0 && item.BagType == 21 && !RuneAscensionHelper.IsBagItem(config, item.ItemId) ||
                item.EquipSlot < 0 && item.BagType == 19 && !IsCountryWarBagItem(config, item.ItemId) ||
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
        // 走主键索引：ItemConfig 两万余条，直接 TryGetProperty 是线性扫描，属性重算会累积上百毫秒。
        config.TryEntry("ItemConfig", itemId, out JsonElement item)
            ? item : throw new GameplayException("物品配置不存在。");

    /// <summary>通过装备属性表确认装备身份，不根据名称或显示属性猜测。</summary>
    /// <param name="config">配置缓存。</param><param name="itemId">物品编号。</param>
    /// <returns>存在装备属性记录时返回true。</returns>
    public static bool IsEquipment(GameConfig config, int itemId) =>
        config.TryEntry("EquipConfig", itemId, out _);

    /// <summary>判断物品是否属于荒古圣装体系，荒古背包16只承载这一族。</summary>
    /// <remarks>
    /// 荒古宝阁奖池（HolyEquipDrawConfig）与达标奖励（HolyEquipReachConfig）的实物编号全部落在
    /// 80000~82999：80205 荒古原石、80405/80605 圣装件、81001~81801 各部位、82200~82206 荒古精魄。
    /// 这一段同时是 HolyEquipMergeConfig 的打造产物编号区间，因此按编号段归属足够精确。
    /// </remarks>
    /// <param name="config">固定物品配置。</param><param name="itemId">物品编号。</param>
    /// <returns>属于荒古圣装体系时为真。</returns>
    internal static bool IsHolyEquipItem(GameConfig config, int itemId)
    {
        _ = config;
        return itemId is >= 80000 and <= 82999;
    }

    /// <summary>通过ItemDescConfig的pos确认是否为「域」兽骨，魂兽领域袋15只承载这一类单件。</summary>
    /// <param name="config">固定物品配置。</param><param name="itemId">物品编号。</param>
    /// <returns>合法部位落在1090..1271的七槽时为真。</returns>
    internal static bool IsBeastAreaItem(GameConfig config, int itemId)
    {
        JsonElement entry = ItemConfig(config, itemId);
        return entry.TryGetProperty("descIndex", out JsonElement index) && index.TryInt32(out int desc) &&
               config.TryEntry("ItemDescConfig", desc,
                   out JsonElement description) &&
               description.TryGetProperty("pos", out JsonElement positions) &&
               positions.ValueKind == JsonValueKind.Array &&
               positions.EnumerateArray().Any(value => value.TryInt32(out int pos) &&
                   EquipHelper.IsBeastAreaPosition(pos));
    }

    /// <summary>
    /// 通过ItemDescConfig的pos确认是否九转龙神装备，龙神背包13只承载1001..1063这63个孔位。
    /// 客户端 DragonSonBagWin 与龙神面板的「一件装备」都只按 bagType=13 取物，
    /// 发进主包里就是“龙神装备没进龙神背包”。
    /// </summary>
    /// <param name="config">固定物品配置。</param><param name="itemId">物品编号。</param>
    /// <returns>部位落在龙神九子面甲/首饰槽时为真。</returns>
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

    /// <summary>
    /// 登录把误落在普通容器的龙神装备搬进容器13。
    /// 旧版本给这类道具一律发进主包，客户端「龙神背包」页签与龙神面板只读 bagType=13，
    /// 于是背包里明明有面甲、面板却一件都列不出来。
    /// </summary>
    /// <param name="role">登录中的权威角色。</param><param name="config">固定客户端配置。</param>
    /// <returns>实际搬运的件数。</returns>
    internal static int MoveDragonSonEquipToOwnBag(RoleInfo role, GameConfig config)
    {
        ItemInfo[] pending = role.Game.Items
            .Where(item => item.EquipSlot < 0 && item.BagType != 13 && IsDragonSonItem(config, item.ItemId))
            .ToArray();
        if (pending.Length == 0)
            return 0;
        int capacity = Capacity(role, config, 13);
        int moved = 0;
        foreach (ItemInfo item in pending)
        {
            if (moved >= capacity)
                break;
            item.BagType = 13;
            item.Index = FreeIndex(role, 13, capacity);
            moved++;
        }
        return moved;
    }

    /// <summary>
    /// 通过 ItemConfig.bagType 确认是否龙神珍宝；客户端把这一族固定放在 BagType.DragonSonInlay(14)。
    /// 珍宝编号 21610001~21610405 全部显式声明 bagType=14，直接读配置比按编号段猜测更可靠。
    /// </summary>
    /// <param name="config">固定物品配置。</param><param name="itemId">物品编号。</param>
    /// <returns>配置声明进 14 号袋时为真。</returns>
    internal static bool IsDragonSonInlayItem(GameConfig config, int itemId)
    {
        JsonElement entry = ItemConfig(config, itemId);
        return entry.TryGetProperty("bagType", out JsonElement bag) && bag.TryInt32(out int type) && type == 14;
    }

    /// <summary>
    /// 登录把误落在普通容器的龙神珍宝搬进容器14。
    /// 旧版本没有 14 号袋，珍宝全被发进主包；而龙神面板的镶嵌列表只读 bagType=14，
    /// 于是「珍宝背包空、双击也镶嵌不上」。
    /// </summary>
    /// <param name="role">登录中的权威角色。</param><param name="config">固定客户端配置。</param>
    /// <returns>实际搬运的件数。</returns>
    internal static int MoveDragonSonInlayToOwnBag(RoleInfo role, GameConfig config)
    {
        ItemInfo[] pending = role.Game.Items
            .Where(item => item.EquipSlot < 0 && item.BagType != 14 && IsDragonSonInlayItem(config, item.ItemId))
            .ToArray();
        if (pending.Length == 0)
            return 0;
        int capacity = Capacity(role, config, 14);
        int moved = 0;
        foreach (ItemInfo item in pending)
        {
            if (moved >= capacity)
                break;
            item.BagType = 14;
            item.Index = FreeIndex(role, 14, capacity);
            moved++;
        }
        return moved;
    }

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
                // 47=斗笠槽14、48=盾牌槽13，与EquipTypeConfig一致；盾牌淬炼(properyLimit id=48)走本路径。
                46 or 47 or 48 or 50 or 51 or 52 or 53 when config is not null =>
                    GameplayConditionHelper.Appearance(role, id, config),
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
