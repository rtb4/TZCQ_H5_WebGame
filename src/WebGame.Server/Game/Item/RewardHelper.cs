using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>任务、掉落和消耗共用的奖励入口，不直接发布或保存在线对象。</summary>
internal static class RewardHelper
{
    /// <summary>应用配置奖励；任何失败由外层角色事务丢弃整个候选快照。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="rewards">Type0货币或经验、Type1物品的正数奖励。</param>
    /// <param name="bagType">物品目标容器，默认主背包；不影响货币和经验。</param>
    /// <param name="bind">物品绑定状态，默认绑定；不影响货币和经验。</param>
    /// <param name="countryWarSeason">专属物品来源赛季，邮件领取传入原赛季以阻止跨季合堆。</param>
    public static void Apply(RoleInfo role, GameConfig config, IEnumerable<RewardInfo> rewards,
        int bagType = 1, bool bind = true, int countryWarSeason = 0)
    {
        foreach (RewardInfo reward in rewards)
        {
            if (reward.Count <= 0 || reward.Count > BagHelper.MaximumExactInteger)
                throw new GameplayException("奖励数量无效。");
            if (reward.Type == 1)
            {
                if (reward.Count > int.MaxValue)
                    throw new GameplayException("物品奖励数量过大。");
                // 明确获得即用的飞剑物品与原奖励同候选兑现，不能依赖客户端补请求。
                if (FlyingSwordHelper.ApplyAutomaticItem(role, config, reward.Id, (int)reward.Count))
                    continue;
                BagHelper.Add(role, config, reward.Id, (int)reward.Count, bagType, bind, countryWarSeason);
            }
            else if (reward.Type == 0 && reward.Id == 0)
                ExpHelper.Add(role, config, reward.Count);
            else if (reward.Type == 0)
            {
                ValidateCurrency(config, reward.Id);
                CurrencyInfo? currency = role.Game.Currencies.FirstOrDefault(item => item.Type == reward.Id);
                long current = currency?.Amount ?? 0;
                if (current < 0 || current > BagHelper.MaximumExactInteger - reward.Count)
                    throw new GameplayException("货币余额超过可精确同步的范围。");
                if (currency is null)
                    role.Game.Currencies.Add(new CurrencyInfo { Type = reward.Id, Amount = reward.Count });
                else
                    currency.Amount += reward.Count;
            }
            else
                throw new GameplayException("奖励类型尚未支持。");
        }
    }

    /// <summary>按合并后的成本扣物品或货币，不把经验作为可支付货币。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">配置缓存。</param>
    /// <param name="costs">真实配置成本；同种资源会先合并。</param>
    public static void Consume(RoleInfo role, GameConfig config, IEnumerable<RewardInfo> costs)
    {
        RewardInfo[] merged = costs.GroupBy(cost => (cost.Type, cost.Id)).Select(group =>
            new RewardInfo(group.Key.Type, group.Key.Id, group.Sum(cost => cost.Count))).ToArray();
        // 先验证全部成本，防止调用方误将部分扣除后的快照继续使用。
        foreach (RewardInfo cost in merged)
        {
            if (cost.Count <= 0 || cost.Count > int.MaxValue && cost.Type == 1)
                throw new GameplayException("消耗数量无效。");
            if (cost.Type == 1)
            {
                _ = BagHelper.ItemConfig(config, cost.Id);
                // 客户端 getGoodsCount 把快捷、乾坤袋和各专属容器一并计入可用量；服务端容器集合
                // 必须与 BagHelper.RemoveById/ConsumableBags 完全一致，否则玩家看得见道具却在
                // 消耗时得到“道具数量不足。”（星盘碎片450100放在16/18/21等容器就是这一例）。
                ItemInfo[] owning = role.Game.Items.Where(item => item.EquipSlot < 0 &&
                    BagHelper.ConsumableBags.Contains(item.BagType) && item.ItemId == cost.Id).ToArray();
                if (owning.Sum(item => (long)item.Count) < cost.Count)
                {
                    // 留一行容器分布日志：面板可点却扣不动时能立刻定位材料在哪个容器。
                    UIMessage.SendLogger("消耗校验不足：" + cost.Id + " 需要" + cost.Count + "，各容器 " +
                        string.Join("/", owning.GroupBy(item => item.BagType)
                            .Select(group => group.Key + ":" + group.Sum(item => item.Count))) +
                        "，全部持有 " + role.Game.Items.Count(item => item.ItemId == cost.Id));
                    throw new GameplayException("道具数量不足。");
                }
            }
            else if (cost.Type == 0 && cost.Id != 0)
            {
                ValidateCurrency(config, cost.Id);
                // 客户端Currency.get把relation关联货币并入余额(灵符33含流通灵符2、元宝1含流通元宝3)，
                // 只认主货币会让玩家手里的流通灵符永远用不掉，表现为“流通灵符无法使用”。
                if (Available(role, config, cost.Id) < cost.Count)
                    throw new GameplayException("货币不足。");
            }
            else
                throw new GameplayException("消耗类型尚未支持。");
        }
        foreach (RewardInfo cost in merged)
            if (cost.Type == 1)
                BagHelper.RemoveById(role, cost.Id, (int)cost.Count);
            else
                ConsumeCurrency(role, config, cost.Id, cost.Count);
    }

    /// <summary>按客户端Currency.get语义读取主货币与relation关联货币的合计余额。</summary>
    /// <param name="role">权威角色或独立候选。</param><param name="config">配置缓存。</param><param name="id">货币编号。</param>
    /// <returns>可用于支付的合计余额。</returns>
    public static long Available(RoleInfo role, GameConfig config, int id)
    {
        long amount = role.Game.Currencies.FirstOrDefault(item => item.Type == id)?.Amount ?? 0;
        int linked = Relation(config, id);
        if (linked > 0)
            amount += role.Game.Currencies.FirstOrDefault(item => item.Type == linked)?.Amount ?? 0;
        return amount;
    }

    /// <summary>先扣主货币，不足部分由relation关联货币补足，与客户端抵扣提示一致。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">配置缓存。</param>
    /// <param name="id">货币编号。</param><param name="count">正整数消耗量。</param>
    private static void ConsumeCurrency(RoleInfo role, GameConfig config, int id, long count)
    {
        CurrencyInfo? primary = role.Game.Currencies.FirstOrDefault(item => item.Type == id);
        long own = primary?.Amount ?? 0;
        long taken = Math.Min(own, count);
        if (taken > 0 && primary is not null)
            primary.Amount -= taken;
        long rest = count - taken;
        if (rest == 0)
            return;
        int linked = Relation(config, id);
        CurrencyInfo? secondary = linked > 0
            ? role.Game.Currencies.FirstOrDefault(item => item.Type == linked) : null;
        if (secondary is null || secondary.Amount < rest)
            throw new GameplayException("货币不足。");
        secondary.Amount -= rest;
    }

    /// <summary>读取MoneyConfig的relation字段，缺失或非数字时视为没有关联货币。</summary>
    /// <param name="config">配置缓存。</param><param name="id">货币编号。</param>
    /// <returns>关联货币编号；没有时为0。</returns>
    private static int Relation(GameConfig config, int id) =>
        config.TryEntry("MoneyConfig", id,
            out JsonElement definition) && definition.TryGetProperty("relation", out JsonElement relation) &&
        relation.ValueKind == JsonValueKind.Number && relation.TryInt32(out int linked) ? linked : 0;

    /// <summary>读取标准type/id/count配置数组，调用方仍须在事务内应用。</summary>
    /// <param name="array">配置奖励或成本数组。</param><returns>完整转换后的资源项。</returns>
    public static RewardInfo[] Read(JsonElement array) => array.EnumerateArray().Select(item => new RewardInfo(
        item.GetProperty("type").GetInt32(), item.GetProperty("id").GetInt32(),
        item.GetProperty("count").GetInt64())).ToArray();

    /// <summary>只接受客户端MoneyConfig已定义的非经验货币。</summary>
    /// <param name="config">配置缓存。</param><param name="id">货币编号。</param>
    private static void ValidateCurrency(GameConfig config, int id)
    {
        if (id <= 0 || !config.TryEntry("MoneyConfig", id, out _))
            throw new GameplayException("货币配置不存在。");
    }
}
