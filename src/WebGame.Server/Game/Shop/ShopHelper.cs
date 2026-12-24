using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>限购商店配置、条件、周期和购买事实的本地规则。</summary>
internal static class ShopHelper
{
    /// <summary>霸业商城（客户端 ShopType.Primordial=44，入口 PrimordialShopPanel）商店编号。</summary>
    public const int PrimordialShop = 44;

    /// <summary>读取配置的商品行。</summary>
    /// <param name="config">固定配置。</param><param name="shopType">客户端商店类型。</param><param name="index">商品序号。</param>
    /// <returns>存在且字段完整的商品配置；否则为空。</returns>
    public static JsonElement Find(GameConfig config, int shopType, int index)
    {
        JsonElement table = config.Table("LimitStoreConfig");
        return table.ValueKind == JsonValueKind.Object && table.TryGetProperty(shopType.ToString(CultureInfo.InvariantCulture), out JsonElement shop) &&
            shop.ValueKind == JsonValueKind.Object && shop.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement item)
            ? item : default;
    }

    /// <summary>枚举配置中存在的商店行。</summary>
    /// <param name="config">固定配置。</param><returns>按商店与行序号排序的配置项。</returns>
    public static IEnumerable<JsonElement> Rows(GameConfig config)
    {
        JsonElement root = config.Table("LimitStoreConfig");
        if (root.ValueKind != JsonValueKind.Object) yield break;
        foreach (JsonProperty shop in root.EnumerateObject().OrderBy(value => Parse(value.Name)))
            if (shop.Value.ValueKind == JsonValueKind.Object)
                foreach (JsonProperty row in shop.Value.EnumerateObject().OrderBy(value => Parse(value.Name)))
                    if (row.Value.ValueKind == JsonValueKind.Object) yield return row.Value;
    }

    /// <summary>读取当前周期的已购数量，跨周期时返回零。</summary>
    /// <param name="role">权威角色。</param><param name="config">配置。</param><param name="item">商品行。</param>
    /// <returns>当前有效周期累计购买量。</returns>
    public static int Bought(RoleInfo role, GameConfig config, JsonElement item)
    {
        int shop = Int(item, "shopType"), index = Int(item, "index"), type = Int(Prop(item, "limitInfo"), "type");
        string key = Key(shop, index), stamp = Period(role, config, item);
        if (role.Game.Counters.GetValueOrDefault(key + ":stamp") != Stamp(stamp)) return 0;
        return Math.Max(0, role.Game.Counters.GetValueOrDefault(key + ":count"));
    }

    /// <summary>
    /// 不走 costInfo 的直购礼包：按当前周期累加已购次数、盖章并广播购买事件。
    /// 渡劫秘典第③④⑤档只有 payId、没有 costInfo，价格由黄金代币统一抵扣，
    /// 这里只负责让界面“限购 x/y”与额度判断与真实购买一致。
    /// </summary>
    /// <param name="role">事务内的角色候选。</param><param name="config">固定配置。</param>
    /// <param name="item">LimitStoreConfig 商品行。</param><param name="count">本次购买件数。</param>
    public static void Record(RoleInfo role, GameConfig config, JsonElement item, int count)
    {
        int shop = Int(item, "shopType"), index = Int(item, "index");
        string key = Key(shop, index);
        role.Game.Counters[key + ":stamp"] = Stamp(Period(role, config, item));
        role.Game.Counters[key + ":count"] = Bought(role, config, item) + count;
        role.Game.Counters[key + ":time"] = (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("shop-purchase", shop, count));
    }

    /// <summary>执行一笔限购商店购买，成本、产物和额度在调用方候选快照中原子结算。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param><param name="shop">商店编号。</param>
    /// <param name="index">配置商品序号。</param><param name="count">单次购买次数，范围1至10000，另受商品配置限制。</param>
    public static void Buy(RoleInfo role, GameConfig config, int shop, int index, int count)
    {
        JsonElement item = Find(config, shop, index);
        if (item.ValueKind != JsonValueKind.Object || count is < 1 or > 10000 ||
            Int(item, "shopType") != shop || Int(item, "index") != index)
            throw new GameplayException("商店商品或购买数量无效。");
        RequireShopOpen(role, config, shop);
        if (Satisfied(role, config, Prop(item, "hideC")))
            throw new GameplayException("该商品当前不可购买。");
        if (shop == 6) throw new GameplayException("行会商店需要真实行会资格，当前尚未接通。");
        // showC 只控制商品在界面上的展示样式（战令商店第12档写成 cond=[9999999]，
        // 本意是“不额外展示标记”而不是禁止购买）。此前把它当购买条件校验，
        // 导致跨服战令的“购买等级”永远报“该商品当前不可购买”，购买等级直接失败。
        RequireCondition(role, config, Prop(item, "condition"));
        JsonElement limit = Prop(item, "limitInfo");
        int limitType = Int(limit, "type"), prior = Bought(role, config, item);
        // 无限购商品也会保存累计次数；先检查协议范围，不能扣费后才发生int溢出。
        long nextCount = (long)prior + count;
        if (nextCount > int.MaxValue)
            throw new GameplayException("商店累计购买数量超过协议范围。");
        if (limitType != 0)
        {
            if (limitType is not (1 or 2 or 3 or 5 or 6 or 7 or 8 or 9))
                throw new GameplayException("商店限购周期尚未接通。");
            if (limitType == 5 && shop != 39 || limitType == 8 && shop != 39 ||
                limitType == 9 && shop != PrimordialShop)
                throw new GameplayException("该赛季限购尚未接通。");
            if (limitType == 5 && !Season(role, config) || limitType == 8 && !Season(role, config))
                throw new GameplayException("当前没有有效国战赛季。");
            // 霸业商城第2..8行 limitInfo.type=9 赛季限购：按 ImperiumSeasonConfig 当前进行中的皇图霸业赛季重置。
            if (limitType == 9 && ImperiumSeason(config) <= 0)
                throw new GameplayException("当前没有进行中的皇图霸业赛季。");
            long max = Int(limit, "count") + PrivilegeBonus(role, config, item);
            if (max > int.MaxValue)
                throw new GameplayException("商店限购配置超过协议范围。");
            if (count > max - prior) throw new GameplayException("超过该商品当前周期限购数量。");
        }
        int batchLimit = Int(item, "limit");
        if (batchLimit > 0 && count > batchLimit) throw new GameplayException("超过单次购买数量限制。");
        // 客户端每件goods count代表单次购买产出；所有成本与奖励均按购买次数缩放。
        RewardInfo[] costs = Scale(Read(SelectedCost(role, config, item)), count);
        RewardInfo[] goods = Read(Prop(item, "goods"));
        long voucherAmount = VoucherAmount(costs);
        if (voucherAmount > 0)
        {
            // 全笔黄金成本只选一种足额代币，防止多个成本行重复抵扣或混扣。
            int voucher = VoucherHelper.Select(role, voucherAmount);
            RewardHelper.Consume(role, config, costs.Where(cost => !IsVoucherCost(cost)).ToArray());
            VoucherHelper.Consume(role, config, voucher, voucherAmount);
            RechargeHelper.AddPurchaseReal(role, config, voucherAmount);
            costs = costs.Where(cost => !IsVoucherCost(cost))
                .Append(new RewardInfo(1, voucher, voucherAmount)).ToArray();
        }
        else
            RewardHelper.Consume(role, config, costs);
        RewardHelper.Apply(role, config, Scale(goods, count));
        string key = Key(shop, index), stamp = Period(role, config, item);
        role.Game.Counters[key + ":stamp"] = Stamp(stamp);
        role.Game.Counters[key + ":count"] = (int)nextCount;
        role.Game.Counters[key + ":time"] = checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        // 荣誉额度按消耗配置累计货币，客户端使用int布局，超范围时拒绝购买而不溢出。
        foreach (RewardInfo cost in costs.Where(value => value.Id != 0))
        {
            string quota = "shop:cost:" + cost.Id;
            long next = (long)role.Game.Counters.GetValueOrDefault(quota) + cost.Count;
            if (next > int.MaxValue) throw new GameplayException("商店累计消耗超过协议范围。");
            role.Game.Counters[quota] = (int)next;
        }
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("shop-purchase", shop, count));
    }

    /// <summary>构造对应当前限购周期的全量购买列表。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param><param name="shop">商店编号。</param>
    /// <returns>按配置序号排序的原生列表数据。</returns>
    /// <remarks>
    /// 客户端把这一行的 count 直接算作“已购数”，界面显示 (上限-已购)/上限；
    /// 历史脏数据（早期直购被重复记次）会让已购超过上限，界面因此出现“-2/1”。
    /// 这里按上限收敛后再下发，保证客户端最多显示 0/上限，绝不会出现负数。
    /// </remarks>
    public static (int Index, int Count, int Time)[] State(RoleInfo role, GameConfig config, int shop) =>
        Rows(config).Where(item => Int(item, "shopType") == shop)
            .Select(item => (Index: Int(item, "index"), Count: Clamp(role, config, item, Bought(role, config, item)),
                Time: BuyTime(role, item)))
            .Where(row => row.Count > 0).OrderBy(row => row.Index).ToArray();

    /// <summary>把已购数量收敛到本周期上限，无限购商品原样返回。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <param name="item">商品行。</param><param name="count">原始已购数量。</param>
    /// <returns>不超过上限的已购数量。</returns>
    private static int Clamp(RoleInfo role, GameConfig config, JsonElement item, int count)
    {
        JsonElement limit = Prop(item, "limitInfo");
        if (Int(limit, "type") == 0) return count;
        long max = (long)Int(limit, "count") + PrivilegeBonus(role, config, item);
        return max <= 0 ? count : (int)Math.Min(count, max);
    }

    /// <summary>枚举商城主按钮五页的权威商品，其他NPC及活动商店保持自身原入口。</summary>
    /// <param name="config">固定配置。</param><returns>主商城75条配置行。</returns>
    public static IEnumerable<JsonElement> MainRows(GameConfig config) =>
        Rows(config).Where(item => Int(item, "shopType") is 5 or 14 or 36 or 40 or 43);

    /// <summary>构造单次本地报价，PHP标记商品也使用同一配置，不接受外部报价。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定配置。</param>
    /// <param name="item">商品行。</param><returns>折扣和单类黄金优先级一致的报价。</returns>
    public static RewardInfo[] Quote(RoleInfo role, GameConfig config, JsonElement item)
    {
        RewardInfo[] costs = Read(SelectedCost(role, config, item));
        long amount = VoucherAmount(costs);
        if (amount == 0) return costs;
        // 不足时仍展示原价；提交入口再返回固定不足提示，报价本身不能触发充值。
        int selected = VoucherHelper.ItemIds
            .FirstOrDefault(itemId => VoucherHelper.Count(role, itemId) >= amount);
        if (selected == 0) selected = costs.First(IsVoucherCost).Id;
        return costs.Where(cost => !IsVoucherCost(cost))
            .Append(new RewardInfo(1, selected, amount)).ToArray();
    }

    /// <summary>校验商城页本身的系统资格，避免绕过尚未开放的页直接发购买请求。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定配置。</param>
    /// <param name="shop">商店类型。</param>
    private static void RequireShopOpen(RoleInfo role, GameConfig config, int shop)
    {
        JsonElement pages = config.Table("StorePageConfig");
        if (pages.ValueKind != JsonValueKind.Object) return;
        foreach (JsonProperty page in pages.EnumerateObject())
        {
            if (Int(page.Value, "showType") != shop) continue;
            int system = Int(page.Value, "sysId");
            if (Int(page.Value, "show") != 1 || system > 0 && !role.Game.OpenSystems.Contains(system))
                throw new GameplayException("该商城页尚未开放。");
            return;
        }
    }

    /// <summary>汇总本笔所有黄金成本，按可精确存储和同步的整数范围检查。</summary>
    /// <param name="costs">已按购买次数缩放的成本。</param><returns>黄金总需求。</returns>
    private static long VoucherAmount(IEnumerable<RewardInfo> costs)
    {
        long amount = 0;
        foreach (RewardInfo cost in costs.Where(IsVoucherCost))
        {
            if (cost.Count > BagHelper.MaximumExactInteger - amount)
                throw new GameplayException("商店黄金总价超过可结算范围。");
            amount += cost.Count;
        }
        return amount;
    }

    /// <summary>只将物品类型的三种抵扣代币识别为黄金成本。</summary>
    /// <param name="cost">成本行。</param><returns>该行属于黄金类物品。</returns>
    private static bool IsVoucherCost(RewardInfo cost) => cost.Type == 1 && VoucherHelper.IsVoucher(cost.Id);

    /// <summary>获取当前配置成本，使用首个满足条件的折扣。</summary>
    /// <param name="role">角色事实。</param><param name="config">配置。</param><param name="item">商品配置。</param>
    /// <returns>实际静态成本；没有可靠动态报价时忽略PHP并使用原始价格。</returns>
    private static JsonElement SelectedCost(RoleInfo role, GameConfig config, JsonElement item)
    {
        JsonElement discounts = Prop(item, "discounts");
        if (discounts.ValueKind == JsonValueKind.Array)
            foreach (JsonElement discount in discounts.EnumerateArray())
                if (Satisfied(role, config, Prop(discount, "cond"))) return Prop(discount, "cost");
        return Prop(item, "costInfo");
    }

    /// <summary>验证限购商品所用的固定客户端条件子集，未知事实一律拒绝。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param><param name="condition">条件对象。</param>
    private static void RequireCondition(RoleInfo role, GameConfig config, JsonElement condition)
    {
        if (condition.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) return;
        if (!Satisfied(role, config, condition)) throw new GameplayException("尚未满足该商品的购买条件。");
    }

    /// <summary>判断已核实条件；武神殿排名、矿工等级保持关闭直至相关玩法提供事实。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param><param name="condition">配置条件。</param>
    /// <returns>条件已满足。</returns>
    private static bool Satisfied(RoleInfo role, GameConfig config, JsonElement condition)
    {
        int sys = Int(condition, "sys"); JsonElement values = Prop(condition, "cond");
        if (values.ValueKind != JsonValueKind.Array) return false;
        int[] c = values.EnumerateArray().Select(value => value.TryInt32(out int number) ? number : int.MinValue).ToArray();
        return sys switch
        {
            1 => c.Length >= 1 && LevelCondition(role, c),
            5 => c.Length >= 1 && role.PersonalOpenDay >= c[0] && (c.Length < 2 || c[1] == 0 || role.PersonalOpenDay < c[1]),
            16 => c.Length >= 3 && LevelGrowthHelper.Level(role, c[0], c[1]) >= c[2],
            18 => c.Length > 0 && c.Any(id => TitleHelper.IsActive(role, id)),
            22 => c.Length >= 2 && role.Game.AscensionRoad.Progress.GetValueOrDefault(c[0]) >= c[1],
            // 客户端ShopGoodsShowType.ascensionLevel直接读取AscensionLevelCC.totalLevel。
            23 => c.Length >= 1 && AscensionHelper.TotalLevel(role) >= c[0],
            19 or 20 => false,
            _ => false
        };
    }

    /// <summary>按客户端分别比较转生和等级字段，不将二者合并为一个等级。</summary>
    /// <param name="role">角色事实。</param><param name="values">下界和可选上界编码。</param><returns>上下界均满足。</returns>
    private static bool LevelCondition(RoleInfo role, int[] values)
    {
        int rebirth = role.Game.RebirthLevel + role.Game.ExtraRebirthLevel, level = ExpHelper.DisplayLevel(role);
        return rebirth >= values[0] / 10000 && level >= values[0] % 10000 &&
            (values.Length < 2 || values[1] == 0 || rebirth <= values[1] / 10000 && level <= values[1] % 10000);
    }

    /// <summary>计算自然限购周期；season周期绑定本服国战事实，不复用武神殿赛季。</summary>
    /// <param name="role">角色。</param><param name="config">配置。</param><param name="item">商品配置。</param>
    /// <returns>周期唯一标识。</returns>
    private static string Period(RoleInfo role, GameConfig config, JsonElement item)
    {
        int type = Int(Prop(item, "limitInfo"), "type"); DateTimeOffset now = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8));
        return type switch
        {
            0 => "unlimited",
            1 => now.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
            2 => ISOWeek.GetYear(now.DateTime).ToString(CultureInfo.InvariantCulture) + "W" + ISOWeek.GetWeekOfYear(now.DateTime),
            3 => "forever",
            5 when Int(item, "shopType") == 39 => "war:" + CountryWarHelper.Season(role, config),
            6 => Math.Max(0, (int)((now.Date - DateTimeOffset.FromUnixTimeSeconds(role.CreatedAt)
                .ToOffset(TimeSpan.FromHours(8)).Date).TotalDays / 30)).ToString(CultureInfo.InvariantCulture),
            7 => now.ToString("yyyyMM", CultureInfo.InvariantCulture),
            8 when Int(item, "shopType") == 39 => "war:" + CountryWarHelper.Season(role, config),
            // 霸业商城赛季限购：以当前皇图霸业赛季编号为周期，切换赛季或赛季外时旧累计不再命中。
            9 when Int(item, "shopType") == PrimordialShop => "imperium:" + ImperiumSeason(config).ToString(CultureInfo.InvariantCulture),
            _ => "unsupported"
        };
    }

    /// <summary>计算商品配置中的特权扩额。</summary>
    /// <param name="role">角色。</param><param name="config">配置。</param><param name="item">商品行。</param>
    /// <returns>已激活特权提供的附加购买次数。</returns>
    private static long PrivilegeBonus(RoleInfo role, GameConfig config, JsonElement item)
    {
        JsonElement ids = Prop(item, "specPower");
        if (ids.ValueKind != JsonValueKind.Array) return 0;
        Dictionary<int, int> attrs = PrivilegeHelper.SpecialAttributes(role, config);
        return ids.EnumerateArray().Sum(value => value.TryInt32(out int id) ? (long)Math.Max(0, attrs.GetValueOrDefault(id)) : 0);
    }

    /// <summary>读取非零配置奖励并拒绝异常行。</summary>
    /// <param name="array">奖励数组。</param><returns>可交给统一经济事务的奖励。</returns>
    private static RewardInfo[] Read(JsonElement array) => array.ValueKind == JsonValueKind.Array
        ? RewardHelper.Read(array).Where(value => value.Count > 0).ToArray()
        : throw new GameplayException("商店成本或商品配置缺失。");

    /// <summary>按购买次数放大价格或商品数量。</summary>
    /// <param name="values">单次奖励列表。</param><param name="count">购买次数。</param><returns>已校验乘积。</returns>
    private static RewardInfo[] Scale(IEnumerable<RewardInfo> values, int count) => values.Select(value =>
        value.Count > 0 && value.Count <= BagHelper.MaximumExactInteger / count
            ? value with { Count = value.Count * count }
            : throw new GameplayException("商店成本或产物数量超过可结算范围。")).ToArray();

    /// <summary>读取最后一次购买时间。</summary><param name="role">角色。</param><param name="item">商品行。</param><returns>客户端Unix秒字段。</returns>
    private static int BuyTime(RoleInfo role, JsonElement item) => role.Game.Counters.GetValueOrDefault(Key(Int(item, "shopType"), Int(item, "index")) + ":time");
    /// <summary>生成商品持久键。</summary><param name="shop">商店。</param><param name="index">序号。</param><returns>稳定键。</returns>
    private static string Key(int shop, int index) => $"shop:{shop}:{index}";
    /// <summary>稳定压缩周期字符串以适配整数事实字典。</summary><param name="value">周期文本。</param><returns>周期标记。</returns>
    private static int Stamp(string value)
    {
        // .NET字符串哈希可能每次启动随机化，存档周期戳必须跨进程稳定。
        uint hash = 2166136261;
        foreach (char character in value) hash = (hash ^ character) * 16777619;
        return unchecked((int)hash);
    }
    /// <summary>读取对象属性或返回未定义值。</summary><param name="item">对象。</param><param name="name">属性。</param><returns>属性值。</returns>
    private static JsonElement Prop(JsonElement item, string name) => item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out JsonElement value) ? value : default;
    /// <summary>读取整数字段。</summary><param name="item">对象。</param><param name="name">字段名。</param><returns>整数或零。</returns>
    private static int Int(JsonElement item, string name)
    {
        JsonElement field = Prop(item, name);
        return field.ValueKind == JsonValueKind.Number && field.TryInt32(out int value) ? value : 0;
    }
    /// <summary>解析配置对象数字键。</summary><param name="value">键文本。</param><returns>序号。</returns>
    private static int Parse(string value) => int.TryParse(value, out int result) ? result : int.MaxValue;
    /// <summary>返回本服国战是否存在有效赛季。</summary><param name="role">角色。</param><param name="config">配置。</param><returns>有效赛季。</returns>
    private static bool Season(RoleInfo role, GameConfig config) => CountryWarHelper.Season(role, config) > 0;
    /// <summary>返回 ImperiumSeasonConfig 中当前进行中的皇图霸业赛季编号；赛季外为零。</summary>
    /// <param name="config">固定配置。</param><returns>当前赛季编号或零。</returns>
    private static int ImperiumSeason(GameConfig config) =>
        ImperiumBattlePassHelper.CurrentSeason(config)?.SeasonId ?? 0;
}
