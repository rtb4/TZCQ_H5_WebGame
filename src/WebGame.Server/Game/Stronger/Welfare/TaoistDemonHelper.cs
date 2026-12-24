using System.Security.Cryptography;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>天师伏妖抽取、妖物持有、回收、每日达标、主背包图鉴材料使用及专属暂存容器事实（r212；r228 useType=73）。</summary>
internal static class TaoistDemonHelper
{
    internal const string Prefix = "stronger:demon:";

    /// <summary>r228：判断 ItemConfig 编号是否为 TaoistDemonMonsterConfig.itemId 对应的图鉴材料（useType=73 全 45 条）。</summary>
    /// <param name="config">固定客户端配置。</param><param name="itemId">道具编号。</param><returns>命中真实妖物模板时为真。</returns>
    internal static bool IsAtlasMaterial(GameConfig config, int itemId) =>
        config.Table("TaoistDemonMonsterConfig").EnumerateObject()
            .Any(p => p.Value.GetProperty("itemId").GetInt32() == itemId);

    /// <summary>
    /// r228 图鉴材料使用（useType=73，主包无专属分支走通用 C3/8/C3/14）：主背包内图鉴材料按
    /// TaoistDemonMonsterConfig.itemId 匹配模板，发放模板 rewards（灵符/元宝回收价格）并累计伏妖经验 exp，
    /// 与 TaoistDemonHelper.Recycle 同意义；未持有对应妖物计数也允许使用，因为消费的是真实道具实例。
    /// </summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="itemId">已校验并扣除源实例的道具编号。</param><param name="count">本次使用数量（1..500）。</param>
    /// <returns>模板编号/名称/等阶、伏妖经验增量与前后值、真实回收奖励。</returns>
    internal static TaoistDemonMaterialResult UseAtlasMaterial(RoleInfo role, GameConfig config, int itemId, int count)
    {
        RequireOpen(role);
        if (count is < 1 or > 500)
            throw new GameplayException("妖物图鉴材料使用数量无效，物品已保留。");
        JsonElement rule = default;
        bool found = false;
        foreach (JsonProperty p in config.Table("TaoistDemonMonsterConfig").EnumerateObject())
        {
            if (p.Value.GetProperty("itemId").GetInt32() != itemId) continue;
            rule = p.Value;
            found = true;
            break;
        }
        if (!found)
            throw new GameplayException("该道具不是天师伏妖图鉴材料，物品已保留。");
        int index = rule.GetProperty("index").GetInt32();
        int expGain = checked(rule.GetProperty("exp").GetInt32() * count);
        int before = Read(role, "exp");
        int after = checked(before + expGain);
        role.Game.Counters[Prefix + "exp"] = after;
        RewardInfo[] rewards = RewardHelper.Read(rule.GetProperty("rewards"))
            .Select(p => p with { Count = checked(p.Count * count) }).ToArray();
        return new TaoistDemonMaterialResult(index, rule.GetProperty("grade").GetString() ?? "",
            rule.GetProperty("name").GetString() ?? "", expGain, before, after, rewards);
    }

    /// <summary>读取永久字段或当天字段，跨日保留妖物和经验。</summary>
    /// <param name="role">角色事实。</param><param name="key">字段。</param><param name="daily">是否每日归零。</param>
    /// <returns>已保存的非负值。</returns>
    internal static int Read(RoleInfo role, string key, bool daily = false) => daily &&
        role.Game.Counters.GetValueOrDefault(Prefix + "day") != ItemUseCountHelper.CurrentDay() ? 0 :
        Math.Max(0, role.Game.Counters.GetValueOrDefault(Prefix + key));

    /// <summary>抽一次当前道符对应的全部伏妖奖励，只抽合法真实候选，不发整套预览。</summary>
    /// <param name="role">独立角色快照。</param><param name="config">固定配置。</param><param name="index">普通、高级或天师道符档。</param>
    /// <returns>用于客户端动画的实际奖励。</returns>
    internal static RewardInfo[] Draw(RoleInfo role, GameConfig config, int index)
    {
        RequireOpen(role);
        NormalizeDay(role);
        if (!config.TryEntry("TaoistDemonDrawConfig", index, out JsonElement rule))
            throw new GameplayException("伏妖道符类型不存在。");
        RewardHelper.Consume(role, config, [DivineBlessingHelper.ReadReward(rule.GetProperty("cost"))]);
        JsonElement[] ratios = config.Table("TaoistDemonRatioConfig").EnumerateObject().Select(p => p.Value)
            .OrderBy(p => p.GetProperty("index").GetInt32()).ToArray();
        int total = ratios.Sum(p => p.GetProperty("ratio").GetInt32());
        int count = rule.GetProperty("demonCount").GetInt32();
        List<RewardInfo> rewards = [];
        List<RewardInfo> stored = [];
        for (int i = 0; i < count; i++)
        {
            int roll = RandomNumberGenerator.GetInt32(total);
            int choice = 0;
            while (roll >= ratios[choice].GetProperty("ratio").GetInt32())
                roll -= ratios[choice++].GetProperty("ratio").GetInt32();
            int category = ratios[choice].GetProperty("index").GetInt32();
            if (category <= 4)
            {
                // 分类表的异兽妖兵/异兽妖物对应401..410与101..110，类别内缺权重采用等权。
                int group = category == 1 ? 4 : category - 1;
                JsonElement[] candidates = config.Table("TaoistDemonMonsterConfig").EnumerateObject()
                    .Select(p => p.Value).Where(p => p.GetProperty("index").GetInt32() / 100 == group).ToArray();
                JsonElement demon = candidates[RandomNumberGenerator.GetInt32(candidates.Length)];
                int demonId = demon.GetProperty("index").GetInt32();
                string key = Prefix + "owned:" + demonId;
                role.Game.Counters[key] = checked(role.Game.Counters.GetValueOrDefault(key) + 1);
                rewards.Add(new RewardInfo(1, demon.GetProperty("itemId").GetInt32(), 1));
            }
            else
            {
                int item = category < 10 ? 13416 + category : BigPrize(role, config).GetProperty("rewards")[0].GetProperty("id").GetInt32();
                RewardInfo prize = new(1, item, 1);
                rewards.Add(prize); stored.Add(prize);
            }
        }
        if (rule.TryGetProperty("blessValue", out JsonElement blessing))
        {
            JsonElement[] values = blessing.EnumerateArray().ToArray();
            int roll = RandomNumberGenerator.GetInt32(values.Sum(p => p.GetProperty("weight").GetInt32()));
            int choice = 0;
            while (roll >= values[choice].GetProperty("weight").GetInt32())
                roll -= values[choice++].GetProperty("weight").GetInt32();
            int value = checked(Read(role, "blessing", true) + values[choice].GetProperty("value").GetInt32());
            JsonElement prizeRule = BigPrize(role, config);
            int limit = prizeRule.GetProperty("blessingValue").GetInt32();
            if (value >= limit)
            {
                RewardInfo[] prizes = RewardHelper.Read(prizeRule.GetProperty("rewards"));
                rewards.AddRange(prizes); stored.AddRange(prizes); value -= limit;
            }
            role.Game.Counters[Prefix + "blessing"] = value;
        }
        RewardHelper.Apply(role, config, stored, 12);
        role.Game.Counters[Prefix + "daily"] = checked(Read(role, "daily", true) + count);
        return rewards.GroupBy(p => (p.Type, p.Id)).Select(g => new RewardInfo(g.Key.Type, g.Key.Id, g.Sum(p => p.Count))).ToArray();
    }

    /// <summary>只按成功使用魔盒的权威事件累计终身开启数，不把获取或幸运大奖误作开盒。</summary>
    /// <param name="role">与开盒奖励同次提交的独立角色候选。</param>
    /// <param name="gameEvent">统一道具使用入口已经验证的事件。</param>
    internal static void OnEvent(RoleInfo role, GameplayEvent gameEvent)
    {
        if (gameEvent.Kind != "item-use" || gameEvent.Id is < 13421 or > 13425 || gameEvent.Count <= 0)
            return;
        role.Game.Counters[Prefix + "boxes"] = checked(Read(role, "boxes") + checked((int)gameEvent.Count));
    }

    /// <summary>
    /// r212 镇魔图鉴激活消耗：TuJianConfig 41..70（suitType 5/6/7）的 -1 层配置 demonCost {index,count}，
    /// 对齐客户端 SubdueDemonsAtlasItem.onBtnGet（demonIsConsumeEnough 通过后 C127/7 sendUpLevel(0,1,id)）。
    /// 按真实妖物持有计数扣减并返回剩余数量；不足时抛出「{图鉴名}不足」，由外层独立候选事务整体回滚。
    /// </summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="demonCost">图鉴 -1 层 demonCost 对象。</param><param name="displayName">当前图鉴层 name。</param>
    /// <returns>扣减后的剩余妖物数量。</returns>
    internal static int ConsumeDemon(RoleInfo role, GameConfig config, JsonElement demonCost, string displayName)
    {
        if (demonCost.ValueKind != JsonValueKind.Object ||
            !demonCost.TryGetProperty("index", out JsonElement indexValue) ||
            !demonCost.TryGetProperty("count", out JsonElement countValue) ||
            !indexValue.TryGetInt32(out int index) || !countValue.TryGetInt32(out int count) ||
            index <= 0 || count <= 0 ||
            !config.Table("TaoistDemonMonsterConfig").TryGetProperty(index.ToString(), out _))
            throw new GameplayException("图鉴妖物消耗配置无效。");
        int owned = Read(role, "owned:" + index);
        if (owned < count)
            throw new GameplayException($"{displayName}不足");
        int remaining = owned - count;
        role.Game.Counters[Prefix + "owned:" + index] = remaining;
        return remaining;
    }

    /// <summary>回收请求中的真实妖物类型，每种仅处理当前持有数量，经验和资源同次保存。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param><param name="indices">最多50个妖物类型。</param>
    internal static void Recycle(RoleInfo role, GameConfig config, IEnumerable<int> indices)
    {
        RequireOpen(role);
        int[] ids = indices.ToArray();
        if (ids.Length is < 1 or > 50 || ids.Distinct().Count() != ids.Length)
            throw new GameplayException("伏妖回收列表无效。");
        int recycled = 0;
        foreach (int index in ids)
        {
            if (!config.TryEntry("TaoistDemonMonsterConfig", index, out JsonElement rule))
                throw new GameplayException("回收妖物不存在。");
            int owned = Read(role, "owned:" + index);
            // 客户端「全选」会把面板里全部类型一起发上来，其中没抽到过的类型持有数为0；
            // 直接跳过即可，否则一个空类型就让整单回收失败、面板看起来像点了没反应。
            if (owned <= 0)
                continue;
            RewardHelper.Apply(role, config, RewardHelper.Read(rule.GetProperty("rewards"))
                .Select(p => p with { Count = checked(p.Count * owned) }));
            role.Game.Counters[Prefix + "exp"] = checked(Read(role, "exp") + checked(rule.GetProperty("exp").GetInt32() * owned));
            role.Game.Counters[Prefix + "owned:" + index] = 0;
            recycled++;
        }
        if (recycled == 0)
            throw new GameplayException("没有可回收的该类妖物。");
    }

    /// <summary>将专属暂存包全部奖励领取至主背包，空间不足时由外层丢弃整个候选。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    internal static void Take(RoleInfo role, GameConfig config)
    {
        RequireOpen(role);
        ItemInfo[] items = role.Game.Items.Where(p => p.BagType == 12 && p.EquipSlot < 0).ToArray();
        foreach (ItemInfo item in items)
        {
            BagHelper.Add(role, config, item.ItemId, item.Count, 1, item.Bind);
            role.Game.Items.Remove(item);
        }
    }

    /// <summary>根据真实每日伏妖数或永久魔盒数领取单项达标。</summary>
    /// <param name="role">独立角色。</param><param name="config">固定配置。</param><param name="index">目标编号。</param>
    internal static void Claim(RoleInfo role, GameConfig config, int index)
    {
        RequireOpen(role);
        NormalizeDay(role);
        if (!config.TryEntry("TaoistDemonReachConfig", index, out JsonElement rule))
            throw new GameplayException("伏妖奖励目标不存在。");
        bool daily = rule.GetProperty("isRest").GetInt32() == 1;
        int target = rule.GetProperty(daily ? "demonCount" : "boxCount").GetInt32();
        string key = Prefix + (daily ? "daily-claim:" : "claim:") + index;
        if (Read(role, daily ? "daily" : "boxes", daily) < target || role.Game.Counters.GetValueOrDefault(key) != 0)
            throw new GameplayException("伏妖目标未达成或奖励已领取。");
        RewardHelper.Apply(role, config, RewardHelper.Read(rule.GetProperty("rewards")));
        role.Game.Counters[key] = 1;
    }

    /// <summary>获取最高已激活伏妖称号的普通属性，交给统一三层属性重建，升级替换旧阶。</summary>
    /// <param name="role">已保存角色。</param><param name="config">固定配置。</param><returns>当前阶属性列表。</returns>
    internal static IEnumerable<JsonElement> Attributes(RoleInfo role, GameConfig config)
    {
        JsonElement[] eligible = config.Table("TaoistDemonTitleConfig").EnumerateObject().Select(p => p.Value)
            .Where(p => p.GetProperty("expLimit").GetInt32() <= Read(role, "exp"))
            .OrderBy(p => p.GetProperty("index").GetInt32()).ToArray();
        if (eligible.Length == 0) return [];
        return eligible[^1].GetProperty("attrs").GetProperty("0").EnumerateArray().ToArray();
    }

    /// <summary>轮换大奖只依据角色个人日，不依据全服日历。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param><returns>当日大奖配置。</returns>
    private static JsonElement BigPrize(RoleInfo role, GameConfig config)
    {
        JsonElement table = config.Table("TaoistDemonBigPrizeConfig");
        int length = table.EnumerateObject().Count();
        return table.GetProperty((((Math.Max(1, role.PersonalOpenDay) - 1) % length) + 1).ToString());
    }

    /// <summary>只替换每日进度和每日奖领取，不丢失永久妖物、经验与魔盒累计。</summary>
    /// <param name="role">独立候选。</param>
    private static void NormalizeDay(RoleInfo role)
    {
        int day = ItemUseCountHelper.CurrentDay();
        if (role.Game.Counters.GetValueOrDefault(Prefix + "day") == day) return;
        foreach (string key in role.Game.Counters.Keys.Where(k => k.StartsWith(Prefix + "daily-claim:", StringComparison.Ordinal)).ToArray())
            role.Game.Counters.Remove(key);
        role.Game.Counters[Prefix + "day"] = day;
        role.Game.Counters[Prefix + "daily"] = 0;
        role.Game.Counters[Prefix + "blessing"] = 0;
    }

    /// <summary>防止绕过UI进入尚未完成十五大陆前置的伏妖。</summary>
    /// <param name="role">权威角色。</param>
    private static void RequireOpen(RoleInfo role)
    {
        if (!role.Game.OpenSystems.Contains(710)) throw new GameplayException("天师伏妖尚未开放。");
    }
}

/// <summary>r228 useType=73 图鉴材料使用结果：模板编号/等阶/名称、伏妖经验与真实回收奖励。</summary>
internal sealed record TaoistDemonMaterialResult(int Index, string Grade, string Name, int ExpGain,
    int ExpBefore, int ExpAfter, RewardInfo[] Rewards);
