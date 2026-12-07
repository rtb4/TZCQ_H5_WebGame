using System.Text.Json;

namespace WebGame.Server;

/// <summary>离线待领区的候选计算，绝不直接保存或修改在线缓存。</summary>
internal static class OfflineHangupHelper
{
    internal const int Capacity = 200;
    internal const int WaitingSeconds = 600;

    /// <summary>第5大陆资格从真实到访事实读取，不能用预览地图或离线设置开放。</summary>
    /// <param name="role">角色权威事实。</param><returns>已经到达第5大陆时为真。</returns>
    internal static bool Eligible(RoleInfo role) => role.Game.Counters.GetValueOrDefault("mainland:land") >= 5;

    /// <summary>读取当前有效扩时，基础八小时且不保留已经失效的特权授权。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定特权配置。</param>
    /// <returns>允许累计的有效挂机秒数。</returns>
    internal static long MaximumSeconds(RoleInfo role, GameConfig config) =>
        checked(8 * 3600L + Math.Max(0, PrivilegeHelper.SpecialAttributes(role, config).GetValueOrDefault(533)));

    /// <summary>只把真实地物内容放入待领区，拾取者重新分配UID且保留完整实例。</summary>
    /// <param name="role">独立角色候选。</param><param name="config">固定物品配置。</param>
    /// <param name="source">已通过地物归属、距离和预留检查的物品。</param>
    internal static void AddInstance(RoleInfo role, GameConfig config, ItemInfo source)
    {
        if (source.Count <= 0) throw new GameplayException("离线拾取数量无效。");
        OfflineHangupStateInfo state = role.Game.OfflineHangup;
        int overlay = BagHelper.Overlay(config, source.ItemId);
        long free = state.Items.Where(value => BagHelper.CanStack(config, value, source))
            .Sum(value => (long)overlay - value.Count);
        long slots = (Math.Max(0, source.Count - free) + overlay - 1) / overlay;
        if (slots > Capacity - state.Items.Count)
            throw new GameplayException("离线待领区空间不足。");
        int remaining = source.Count;
        // 顺序保留第一次拾取实例，新拾取只合并完全同态的堆栈。
        foreach (ItemInfo item in state.Items.Where(value => BagHelper.CanStack(config, value, source)))
        {
            int added = Math.Min(remaining, overlay - item.Count);
            item.Count += added;
            remaining -= added;
            if (remaining == 0) break;
        }
        while (remaining > 0)
        {
            ItemInfo added = source.Clone();
            added.Uid = BagHelper.AllocateUid(role);
            added.Count = Math.Min(remaining, overlay);
            added.EquipSlot = -1;
            added.BagType = 1;
            added.Index = state.Items.Count + 1;
            state.Items.Add(added);
            remaining -= added.Count;
        }
        GameplayEventHelper.OnEvent(role, config,
            new GameplayEvent("item-gain", source.ItemId, source.Count, role.MapId));
    }

    /// <summary>把真实拾取或转换奖励放入待领区，经验继续走即时升级链。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定奖励配置。</param>
    /// <param name="rewards">经过业务验证的真实产出。</param>
    internal static void ApplyRewards(RoleInfo role, GameConfig config, IEnumerable<RewardInfo> rewards)
    {
        foreach (RewardInfo reward in rewards)
        {
            if (reward.Count <= 0 || reward.Count > BagHelper.MaximumExactInteger)
                throw new GameplayException("离线奖励数量无效。");
            if (reward.Type == 1)
            {
                if (reward.Count > int.MaxValue) throw new GameplayException("离线物品数量过大。");
                JsonElement definition = BagHelper.ItemConfig(config, reward.Id);
                var phase = CountryWarHelper.Phase(config);
                int season = definition.TryGetProperty("cwsItem", out JsonElement seasonal) &&
                    seasonal.GetInt32() == 1 ? phase.Phase > 0 ? phase.Season : 0 : 0;
                if (definition.TryGetProperty("cwsItem", out seasonal) && seasonal.GetInt32() == 1 && season == 0)
                    throw new GameplayException("当前没有有效国战赛季，离线转换不能发放赛季专属道具。");
                AddInstance(role, config, new ItemInfo
                {
                    ItemId = reward.Id, Count = (int)reward.Count, Bind = true,
                    CountryWarSeason = season
                });
            }
            else if (reward.Type == 0 && reward.Id == 0)
                ExpHelper.Add(role, config, reward.Count);
            else if (reward.Type == 0 && reward.Id > 0 &&
                config.Table("MoneyConfig").TryGetProperty(reward.Id.ToString(), out _))
            {
                CurrencyInfo? currency = role.Game.OfflineHangup.Currencies.FirstOrDefault(value => value.Type == reward.Id);
                if ((currency?.Amount ?? 0) > BagHelper.MaximumExactInteger - reward.Count)
                    throw new GameplayException("离线货币超过可精确同步范围。");
                if (currency is null)
                    role.Game.OfflineHangup.Currencies.Add(new CurrencyInfo { Type = reward.Id, Amount = reward.Count });
                else currency.Amount += reward.Count;
            }
            else throw new GameplayException("离线奖励类型无效。");
        }
    }

    /// <summary>领取时把完整待领实例转入普通奖励容器，整件移动保留UID。</summary>
    /// <param name="role">独立领取候选。</param><param name="config">固定背包配置。</param>
    /// <param name="source">已从候选待领区取出的真实实例。</param>
    internal static void ClaimInstance(RoleInfo role, GameConfig config, ItemInfo source)
    {
        int bag = BagHelper.CanStoreInUniverse(role, config, source.ItemId) &&
            BagHelper.CanReceive(role, config, source, 8) ? 8 : 1;
        if (!BagHelper.CanReceive(role, config, source, bag))
            throw new GameplayException("背包空间不足，离线收益已保留。");
        int remaining = source.Count, overlay = BagHelper.Overlay(config, source.ItemId);
        foreach (ItemInfo stack in role.Game.Items.Where(item => item.EquipSlot < 0 &&
            item.BagType == bag && BagHelper.CanStack(config, item, source)).OrderBy(item => item.Index))
        {
            int added = Math.Min(remaining, overlay - stack.Count);
            stack.Count += added;
            remaining -= added;
            if (remaining == 0) break;
        }
        if (remaining > 0)
        {
            ItemInfo added = source.Clone();
            added.Count = remaining;
            added.BagType = bag;
            added.Index = BagHelper.FreeIndex(role, bag, BagHelper.Capacity(role, config, bag));
            role.Game.Items.Add(added);
        }
    }

    /// <summary>选择大陆与地图配置顺序中最新的真正开放普通地图。</summary>
    /// <param name="role">角色真实入口资格。</param><param name="config">地图目录及固定条件。</param>
    /// <returns>最新可达、已有出生点与刷新清单的地图；没有合法地图时为空。</returns>
    internal static SceneInfo? LatestMap(RoleInfo role, GameConfig config)
    {
        foreach (JsonProperty group in config.Table("AccConfig").EnumerateObject()
            .OrderByDescending(group => group.Value.GetProperty("index").GetInt32()))
            foreach (JsonElement entry in group.Value.GetProperty("maps").EnumerateArray().Reverse())
            {
                int instance = entry[0].GetInt32(), scene = entry[1].GetInt32();
                if (!config.IsOpenMap(instance, scene)) continue;
                SceneInfo map = config.GetMap(instance, scene);
                if (!map.HasDefaultBorn || map.Spawns.Count == 0 ||
                    !map.IsWalkable(map.BornX, map.BornY)) continue;
                try { AutoPlayHelper.RequireMapEntry(role, config, map); return map; }
                catch (GameplayException) { }
            }
        return null;
    }
}
