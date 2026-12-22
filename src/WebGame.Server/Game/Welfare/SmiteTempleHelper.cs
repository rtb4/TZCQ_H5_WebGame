using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 天罚殿（客户端系统1 Guanqia 的 S2C 135 天罚殿信息、C2S 136 领取悬赏）：
/// SmiteTempleConfig 的45层对应 405101~405145，每日次数取 SmiteTempleBaseConfig.dailyCnt。
/// </summary>
/// <remarks>
/// 客户端 `TianFaDianCC` 用 `regPb(135, postTianFaDianInfo)` 注册接收，`TianFaDianPanel.updateList`
/// 直接读 `this.cc.tianFaDianData.leftCount`；服务端从不下发135时 `tianFaDianData` 一直是
/// undefined，打开面板就在 updateList 里抛 “Cannot read properties of undefined”，
/// 面板列表与剩余次数全部刷不出来。135 的正文是 Protobuf（固定客户端描述符）：
/// field1 leftCount(int32)、field2 huntIndex(int32)、field3 state(int32)。
/// 原服“归属次数”按击杀归属结算，本服未实装归属，改为每次进入天罚殿扣一次当日次数，
/// 与福利BOSS(1/168)同一口径；悬赏层记录当日进入的最深一层，state 0 可领、1 已领。
/// </remarks>
internal static class SmiteTempleHelper
{
    /// <summary>PackageID.Guanqia：天罚殿与福利BOSS共用系统1。</summary>
    internal const byte SystemId = 1;
    /// <summary>TianFaDianCC.postTianFaDianInfo 注册的消息号。</summary>
    internal const byte InfoMessage = 135;
    /// <summary>TianFaDianCC.sendBountyAward 的上行消息号。</summary>
    internal const byte BountyMessage = 136;
    /// <summary>ItemConfig[10096] 天罚殿挑战券：useType 81，使用后增加1次归属次数。</summary>
    internal const int CountItemId = 10096;

    internal const string DayKey = "smite-temple:day";
    internal const string UsedKey = "smite-temple:used";
    internal const string LayerKey = "smite-temple:layer";
    /// <summary>当日挑战券追加的归属次数（跨日清零）。</summary>
    internal const string AddKey = "smite-temple:add";
    /// <summary>天罚殿 BOSS 归属击杀累计（持久）；婴变主线（GodsTransformTaskConfig/100）读它。</summary>
    internal const string BossOwnerKey = "smite-temple:boss-owner";
    internal const string BountyDayKey = "smite-temple:bounty-day";
    internal const string BountyStateKey = "smite-temple:bounty-state";
    /// <summary>归属累计次数（持久，不随跨日清零）；神龙启示录380类任务读它。</summary>
    internal const string TotalKey = "smite-temple:total";
    /// <summary>悬赏领取累计次数（持久）；396类任务读它。</summary>
    internal const string BountyTotalKey = "smite-temple:bounty-total";

    /// <summary>读取某一层配置；层号不存在时抛业务异常。</summary>
    /// <param name="config">固定客户端配置。</param><param name="layer">SmiteTempleConfig 主键。</param>
    /// <returns>该层配置对象。</returns>
    internal static JsonElement Row(GameConfig config, int layer)
    {
        if (!config.TryEntry("SmiteTempleConfig", layer, out JsonElement row))
            throw new GameplayException("天罚殿层数无效。");
        return row;
    }

    /// <summary>由副本号换算层号；不是天罚殿返回零。</summary>
    /// <param name="config">固定客户端配置。</param><param name="instance">副本号。</param>
    /// <returns>SmiteTempleConfig.index；不属于天罚殿时为零。</returns>
    internal static int LayerOf(GameConfig config, int instance)
    {
        if (instance <= 0) return 0;
        foreach (JsonProperty item in config.Table("SmiteTempleConfig").EnumerateObject())
        {
            if (CombatEffectHelper.Number(item.Value, "fbId") != instance) continue;
            return CombatEffectHelper.Number(item.Value, "sceneId") == instance
                ? CombatEffectHelper.Number(item.Value, "index") : 0;
        }
        return 0;
    }

    /// <summary>判断副本与场景是否属于天罚殿；要求 fbId 与 sceneId 同为该层副本号。</summary>
    /// <param name="config">固定客户端配置。</param><param name="instance">副本号。</param><param name="scene">场景号。</param>
    /// <returns>属于天罚殿层时为真。</returns>
    internal static bool IsMap(GameConfig config, int instance, int scene) =>
        instance == scene && LayerOf(config, instance) > 0;

    /// <summary>每日基础次数。</summary>
    /// <param name="config">固定客户端配置。</param><returns>SmiteTempleBaseConfig.dailyCnt。</returns>
    internal static int DailyLimit(GameConfig config) =>
        Math.Max(0, CombatEffectHelper.Number(config.Table("SmiteTempleBaseConfig"), "dailyCnt", 1));

    /// <summary>按UTC+8自然日重置当日已用次数，跨日不清空当日最深层。</summary>
    /// <param name="role">待修改的角色候选。</param>
    internal static void RefreshDay(RoleInfo role)
    {
        int today = ItemUseCountHelper.CurrentDay();
        if (role.Game.Counters.GetValueOrDefault(DayKey) == today) return;
        role.Game.Counters[DayKey] = today;
        role.Game.Counters[UsedKey] = 0;
        role.Game.Counters.Remove(LayerKey);
        role.Game.Counters.Remove(AddKey);
    }

    /// <summary>当日已用次数；跨日按零处理。</summary>
    /// <param name="role">角色事实。</param><returns>已进入天罚殿的次数。</returns>
    internal static int Used(RoleInfo role) =>
        role.Game.Counters.GetValueOrDefault(DayKey) == ItemUseCountHelper.CurrentDay()
            ? Math.Max(0, role.Game.Counters.GetValueOrDefault(UsedKey)) : 0;

    /// <summary>当日剩余次数。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定客户端配置。</param>
    /// <returns>基础次数加挑战券追加数减已用，最低为零。</returns>
    internal static int Left(RoleInfo role, GameConfig config) =>
        Math.Max(0, DailyLimit(config) + Added(role) - Used(role));

    /// <summary>当日挑战券追加的次数；跨日按零处理。</summary>
    /// <param name="role">角色事实。</param><returns>道具追加次数。</returns>
    internal static int Added(RoleInfo role) =>
        role.Game.Counters.GetValueOrDefault(DayKey) == ItemUseCountHelper.CurrentDay()
            ? Math.Max(0, role.Game.Counters.GetValueOrDefault(AddKey)) : 0;

    /// <summary>10096 天罚殿挑战券：每次使用给当日归属次数 +1，不发放其他资源。</summary>
    /// <param name="role">待修改的角色候选。</param><param name="count">本次使用数量。</param>
    internal static void AddCount(RoleInfo role, int count)
    {
        if (count <= 0) throw new GameplayException("天罚殿挑战券数量无效。");
        RefreshDay(role);
        role.Game.Counters[AddKey] = checked(Added(role) + count);
    }

    /// <summary>判断某层场景里被打死的怪是否就是该层 BOSS；层内小怪与别处同号怪都不算归属。</summary>
    /// <param name="config">固定客户端配置。</param><param name="sceneId">击杀发生的地图编号。</param>
    /// <param name="instanceId">击杀发生的副本编号（部分层以副本号记录）。</param><param name="monsterId">怪物模板编号。</param>
    /// <returns>确为该层 BOSS 时为真。</returns>
    internal static bool IsBossKill(GameConfig config, int sceneId, int instanceId, int monsterId)
    {
        if (monsterId <= 0) return false;
        foreach (JsonProperty row in config.Table("SmiteTempleConfig").EnumerateObject())
        {
            int fbId = CombatEffectHelper.Number(row.Value, "fbId");
            if (fbId != sceneId && fbId != instanceId) continue;
            return CombatEffectHelper.Number(row.Value, "bossId") == monsterId;
        }
        return false;
    }

    /// <summary>天罚殿归属击杀累计次数（持久，不随跨日清零）。</summary>
    /// <param name="role">角色事实。</param><returns>已归属击杀的怪物数。</returns>
    internal static int BossOwnerTotal(RoleInfo role) =>
        Math.Max(0, role.Game.Counters.GetValueOrDefault(BossOwnerKey));

    /// <summary>进入副本前消耗一次当日次数，并记录当日最深层供悬赏使用。</summary>
    /// <param name="role">待修改的角色候选。</param><param name="config">固定客户端配置。</param><param name="layer">本次进入的层号。</param>
    /// <returns>确实扣到次数时为真；次数不足返回假。</returns>
    internal static bool Consume(RoleInfo role, GameConfig config, int layer)
    {
        RefreshDay(role);
        if (Left(role, config) <= 0) return false;
        role.Game.Counters[UsedKey] = Used(role) + 1;
        role.Game.Counters[TotalKey] = role.Game.Counters.GetValueOrDefault(TotalKey) + 1;
        if (layer > role.Game.Counters.GetValueOrDefault(LayerKey))
            role.Game.Counters[LayerKey] = layer;
        return true;
    }

    /// <summary>当日的悬赏层号；没有进入记录时指向第一层，保证面板悬赏项可见。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定客户端配置。</param>
    /// <returns>1 到最大层之间的层号。</returns>
    internal static int BountyLayer(RoleInfo role, GameConfig config)
    {
        int max = 0;
        foreach (JsonProperty item in config.Table("SmiteTempleConfig").EnumerateObject())
            max = Math.Max(max, CombatEffectHelper.Number(item.Value, "index"));
        if (max == 0) return 0;
        int layer = role.Game.Counters.GetValueOrDefault(DayKey) == ItemUseCountHelper.CurrentDay()
            ? role.Game.Counters.GetValueOrDefault(LayerKey) : 0;
        return Math.Clamp(layer <= 0 ? 1 : layer, 1, max);
    }

    /// <summary>当日悬赏状态；跨日回到未领取。</summary>
    /// <param name="role">角色事实。</param><returns>0 可领取，1 已领取。</returns>
    internal static int BountyState(RoleInfo role) =>
        role.Game.Counters.GetValueOrDefault(BountyDayKey) == ItemUseCountHelper.CurrentDay()
            ? Math.Clamp(role.Game.Counters.GetValueOrDefault(BountyStateKey), 0, 1) : 0;

    /// <summary>领取当层悬赏奖励；已领取或配置缺失时拒绝。</summary>
    /// <param name="role">待修改的角色候选。</param><param name="config">固定客户端配置。</param>
    internal static void ClaimBounty(RoleInfo role, GameConfig config)
    {
        RefreshDay(role);
        if (BountyState(role) != 0)
            throw new GameplayException("天罚殿悬赏已领取，请明日再来。");
        int layer = BountyLayer(role, config);
        if (layer <= 0)
            throw new GameplayException("天罚殿悬赏配置缺失。");
        JsonElement row = Row(config, layer);
        if (!row.TryGetProperty("huntRewards", out JsonElement rewards) ||
            rewards.ValueKind != JsonValueKind.Array)
            throw new GameplayException("天罚殿该层没有悬赏奖励。");
        RewardHelper.Apply(role, config, RewardHelper.Read(rewards));
        role.Game.Counters[BountyDayKey] = ItemUseCountHelper.CurrentDay();
        role.Game.Counters[BountyStateKey] = 1;
        role.Game.Counters[BountyTotalKey] = role.Game.Counters.GetValueOrDefault(BountyTotalKey) + 1;
        // 能领悬赏说明当日至少进过一次，归属累计至少补到1，兼容旧档没有累计计数的历史进入。
        role.Game.Counters[TotalKey] = Math.Max(role.Game.Counters.GetValueOrDefault(TotalKey), 1);
    }

    /// <summary>按固定客户端描述符编码 S1/135：field1 剩余次数、field2 悬赏层号、field3 悬赏状态。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定客户端配置。</param>
    /// <returns>135 正文。</returns>
    internal static byte[] Info(RoleInfo role, GameConfig config) => PacketHelper.Write(output =>
    {
        PacketHelper.Int(output, 1, Left(role, config));
        PacketHelper.Int(output, 2, BountyLayer(role, config));
        PacketHelper.Int(output, 3, BountyState(role));
    });

    /// <summary>面板与BOSS头像所需的静态资源路径：启动后后台预取，免去首次打开等近十秒。</summary>
    /// <param name="config">固定客户端配置。</param><returns>去重后的 h32 路径集合。</returns>
    internal static IReadOnlyList<string> ResourceWarmupPaths(GameConfig config)
    {
        List<string> paths = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        JsonElement monsters = config.Table("MonstersConfig");
        JsonElement items = config.Table("ItemConfig");
        JsonElement money = config.Table("MoneyConfig");
        foreach (JsonProperty row in config.Table("SmiteTempleConfig").EnumerateObject())
        {
            List<int> monsterIds = [];
            int boss = CombatEffectHelper.Number(row.Value, "bossId");
            if (boss > 0) monsterIds.Add(boss);
            if (row.Value.TryGetProperty("monsterList", out JsonElement list) &&
                list.ValueKind == JsonValueKind.Array)
                monsterIds.AddRange(list.EnumerateArray().Select(monster =>
                    CombatEffectHelper.Number(monster, "monsterId")).Where(id => id > 0));
            foreach (int monsterId in monsterIds)
            {
                if (!monsters.TryGetProperty(monsterId.ToString(CultureInfo.InvariantCulture),
                        out JsonElement monster))
                    continue;
                int head = CombatEffectHelper.Number(monster, "head");
                if (head > 0) Add($"/h32/0/res/monsterHead/monhead{head}.png");
                Collect(monster, "award");
            }
            Collect(row.Value, "huntRewards");
        }
        return paths;

        void Collect(JsonElement owner, string field)
        {
            if (!owner.TryGetProperty(field, out JsonElement rewards) ||
                rewards.ValueKind != JsonValueKind.Array)
                return;
            foreach (JsonElement reward in rewards.EnumerateArray())
            {
                int type = CombatEffectHelper.Number(reward, "type");
                int id = CombatEffectHelper.Number(reward, "id");
                if (id <= 0) continue;
                JsonElement table = type == 1 ? items : money;
                if (!table.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out JsonElement entry))
                    continue;
                int icon = CombatEffectHelper.Number(entry, "icon", id);
                if (icon > 0) Add($"/h32/0/res/item/{icon}.png");
            }
        }

        void Add(string path)
        {
            if (seen.Add(path)) paths.Add(path);
        }
    }

    /// <summary>进入与刷怪共用的落点：优先地图出生点，否则场景中心最近可通行格。</summary>
    /// <param name="map">目标场景。</param><returns>可通行坐标。</returns>
    internal static (int X, int Y) Landing(SceneInfo map)
    {
        if (map.HasDefaultBorn && map.IsWalkable(map.BornX, map.BornY))
            return (map.BornX, map.BornY);
        return SilentFbHelper.NearestWalkable(map, map.Columns / 2, map.Rows / 2);
    }
}
