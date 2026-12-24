using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>任务、掉落和消耗共用的奖励入口，不直接发布或保存在线对象。</summary>
internal static partial class RewardHelper
{
    /// <summary>应用配置奖励；任何失败由外层角色事务丢弃整个候选快照。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="rewards">Type0货币或经验、Type1物品的正数奖励。</param>
    /// <param name="bagType">物品目标容器，默认主背包；不影响货币和经验。</param>
    /// <param name="bind">物品绑定状态，默认绑定；不影响货币和经验。</param>
    /// <param name="countryWarSeason">专属物品来源赛季，邮件领取传入原赛季以阻止跨季合堆。</param>
    /// <param name="monsterDrop">是否为怪物掉落奖励：仅该来源发放首爆装备时登记沉默首爆（r197）；礼包/合成/普通发奖保持 false。</param>
    public static void Apply(RoleInfo role, GameConfig config, IEnumerable<RewardInfo> rewards,
        int bagType = 1, bool bind = true, int countryWarSeason = 0, bool monsterDrop = false)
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
                // 沉默首爆只由怪物掉落路径登记；失败由外层事务回滚，首爆公共新增在事务内按实际获得物品触发。
                if (monsterDrop) SilentFirstHelper.OnItemsGranted(role, config, reward.Id);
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
                if (role.Game.Items.Where(item => item.EquipSlot < 0 && item.BagType is 1 or 8 or 20 &&
                    item.ItemId == cost.Id).Sum(item => (long)item.Count) < cost.Count)
                    throw new GameplayException("道具数量不足。");
            }
            else if (cost.Type == 0 && cost.Id != 0)
            {
                ValidateCurrency(config, cost.Id);
                if ((role.Game.Currencies.FirstOrDefault(item => item.Type == cost.Id)?.Amount ?? 0) < cost.Count)
                    throw new GameplayException("货币不足。");
            }
            else
                throw new GameplayException("消耗类型尚未支持。");
        }
        foreach (RewardInfo cost in merged)
            if (cost.Type == 1)
                BagHelper.RemoveById(role, cost.Id, (int)cost.Count);
            else
                role.Game.Currencies.First(item => item.Type == cost.Id).Amount -= cost.Count;
    }

    /// <summary>读取标准type/id/count配置数组，调用方仍须在事务内应用。</summary>
    /// <param name="array">配置奖励或成本数组。</param><returns>完整转换后的资源项。</returns>
    public static RewardInfo[] Read(JsonElement array) => array.EnumerateArray().Select(item => new RewardInfo(
        item.GetProperty("type").GetInt32(), item.GetProperty("id").GetInt32(),
        item.GetProperty("count").GetInt64())).ToArray();

    /// <summary>只接受客户端MoneyConfig已定义的非经验货币。</summary>
    /// <param name="config">配置缓存。</param><param name="id">货币编号。</param>
    private static void ValidateCurrency(GameConfig config, int id)
    {
        if (id <= 0 || !config.Table("MoneyConfig").TryGetProperty(
            id.ToString(CultureInfo.InvariantCulture), out _))
            throw new GameplayException("货币配置不存在。");
    }
}
