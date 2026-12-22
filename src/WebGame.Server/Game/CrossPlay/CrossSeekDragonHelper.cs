using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 寻龙大典（客户端 KFDigTreasureCC，系统号 133 下的 62~83）的本地口径。
/// 原服是“用寻龙宝图 → 得到屠龙战场坐标 → 走到点上挖宝 → 概率进圣龙宝库 → 用圣龙密钥开箱”，
/// 本地服此前对 62/63/68 全无注册、宝图也没有任何产出源，整条链路一步都走不通。
/// 这里按原配置补齐：宝图给坐标、挖宝直接进宝库图并刷出箱子、开箱扣密钥发奖。
/// </summary>
internal static class CrossSeekDragonHelper
{
    /// <summary>PackageID.KfAtkDef。</summary>
    internal const int SystemId = 133;

    /// <summary>上行：使用寻龙宝图(道具编号)，下行 65 返回坐标提示。</summary>
    internal const int OpenMapMsg = 62;

    /// <summary>上行：在坐标上挖宝(道具编号)。</summary>
    internal const int DigMsg = 63;

    /// <summary>上行：进入某个洞穴/宝库(洞穴编号)。</summary>
    internal const int EnterCaveMsg = 64;

    /// <summary>下行：宝图坐标提示 (itemId,posX,posY)。</summary>
    internal const int TipsMsg = 65;

    /// <summary>下行：洞穴列表。</summary>
    internal const int CaveMsg = 66;

    /// <summary>下行：圣龙 BOSS 列表。</summary>
    internal const int BossMsg = 67;

    /// <summary>上行：点击宝箱(npcId)；下行：(npcId,rewardIndex,criticalCount)+暴击奖励。</summary>
    internal const int OpenBoxMsg = 68;

    /// <summary>下行：按副本编号刷出该图全部宝箱。</summary>
    internal const int BoxFlushMsg = 69;

    /// <summary>上行：退出圣龙宝库，回到屠龙战场的寻龙点。</summary>
    internal const int ExitCaveMsg = 73;

    /// <summary>下行：挖宝随机事件结果。</summary>
    internal const int DigResultMsg = 70;

    /// <summary>上行：领取宝箱奖励。</summary>
    internal const int BoxRewardMsg = 72;

    /// <summary>下行：圣龙 BOSS 延迟刷新。</summary>
    internal const int BossDelayMsg = 75;

    /// <summary>下行：击杀日志。</summary>
    internal const int KillLogMsg = 79;

    /// <summary>下行：BOSS 击杀计数。</summary>
    internal const int BossKillCountMsg = 80;

    /// <summary>上行/下行：关注状态(attention,guide)。</summary>
    internal const int AttentionMsg = 81;

    /// <summary>上行：新手引导已读。</summary>
    internal const int GuideMsg = 82;

    /// <summary>上行：拉全部洞穴，下行条数。</summary>
    internal const int AllCaveMsg = 83;

    /// <summary>屠龙战场副本号（CrossAtkDefBaseConfig.fbInfo.fbid）。</summary>
    internal const int BattleInstance = 187001;

    /// <summary>屠龙战场场景号（CrossAtkDefBaseConfig.fbInfo.scendid）。</summary>
    internal const int BattleScene = 26001;

    /// <summary>寻龙宝图，使用后给坐标。</summary>
    internal const int MapItemId = 50001;

    /// <summary>圣龙密钥，开宝箱的消耗品。</summary>
    internal const int KeyItemId = 50003;

    /// <summary>可用于承载挖宝的圣龙宝库副本：301001 秘宝图、301002 护法图、301003 两者。</summary>
    private static readonly int[] CaveMaps = [301001, 301002, 301003];

    /// <summary>日切键，跨天清空当天的宝箱开启记录。</summary>
    private const string DayKey = "seek:day";

    /// <summary>当天是否已领过登录宝图的键（值为业务日）。</summary>
    private const string GiftKey = "seek:gift";

    /// <summary>当天已补发宝图张数的键。</summary>
    private const string GiftCountKey = "seek:giftCnt";

    /// <summary>当前所在宝库副本的键。</summary>
    private const string CaveKey = "seek:cave";

    /// <summary>单个宝箱本次进洞开启记录的键前缀。</summary>
    private const string BoxKeyPrefix = "seek:box:";

    /// <summary>宝图给出的目标坐标，退出圣龙宝库时按此点回场。</summary>
    private const string PointXKey = "seek:x";

    /// <summary>宝图给出的目标坐标纵轴。</summary>
    private const string PointYKey = "seek:y";

    /// <summary>记录宝图目标点，退出宝库时把人送回同一处。</summary>
    /// <param name="role">候选角色。</param><param name="x">横坐标。</param><param name="y">纵坐标。</param>
    internal static void MarkPoint(RoleInfo role, int x, int y)
    {
        role.Game.Counters[PointXKey] = x;
        role.Game.Counters[PointYKey] = y;
    }

    /// <summary>取上一次宝图给出的目标点。</summary>
    /// <param name="role">权威角色。</param>
    /// <returns>目标点；没挖过宝时为空。</returns>
    internal static (int X, int Y)? LastPoint(RoleInfo role)
    {
        int x = role.Game.Counters.GetValueOrDefault(PointXKey);
        int y = role.Game.Counters.GetValueOrDefault(PointYKey);
        return x > 0 && y > 0 ? (x, y) : null;
    }

    /// <summary>本次进洞已经开过几个宝箱，客户端用它算下一档消耗（treasureBox.length+1）。</summary>
    /// <param name="role">权威角色。</param><param name="day">业务日。</param>
    /// <returns>本次进洞已开箱数。</returns>
    /// <remarks>
    /// 阶梯价必须跟着「本次进洞已开数」走：客户端 KFSlayDragonSeekBoxWin 每次刷箱后
    /// cc.treasureBox 为空，首个箱子一律显示第 1 档消耗；而每次进洞都会清掉开启标记，
    /// 所以这里数标记就是本次进洞数。之前曾按“当天累计”计价，第二次进洞时服务端按上一轮
    /// 最后一箱的档位（90/120 密钥）扣，客户端只按第 1 档校验，表现为多扣钥匙。
    /// </remarks>
    internal static int OpenedCount(RoleInfo role, int day) => role.Game.Counters.Count(pair =>
        pair.Key.StartsWith(BoxKeyPrefix, StringComparison.Ordinal) && pair.Value == day);

    /// <summary>把当天已经开过的宝箱标记全部清掉，让本次进入的宝箱重新可开。</summary>
    /// <remarks>
    /// 原服每次进洞都刷一套全新宝箱；本地服原来只按业务日清标记，
    /// 而 301001 与 301003 的 npcId 完全相同，于是第二次进洞看到的还是上次开空的箱子。
    /// </remarks>
    /// <param name="role">候选角色。</param>
    internal static void ClearBoxes(RoleInfo role)
    {
        foreach (string key in role.Game.Counters.Keys
                     .Where(key => key.StartsWith(BoxKeyPrefix, StringComparison.Ordinal)).ToArray())
            role.Game.Counters.Remove(key);
    }

    /// <summary>CrossTreasureRewardConfig 的最大行号，用于把进度消耗钳在表内。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>最大行号；表缺失时为0。</returns>
    internal static int MaxRewardRow(GameConfig config)
    {
        JsonElement table = config.Table("CrossTreasureRewardConfig");
        if (table.ValueKind != JsonValueKind.Object) return 0;
        int max = 0;
        foreach (JsonProperty row in table.EnumerateObject())
            if (int.TryParse(row.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) && index > max)
                max = index;
        return max;
    }

    /// <summary>
    /// 开箱消耗所在的行号。客户端面板按“今天已开箱数+1”取 CrossTreasureRewardConfig 的 cost 显示并校验，
    /// 服务端必须扣同一档：cost 是随开启次数递增的阶梯价，不是宝箱自身行号的价。
    /// </summary>
    /// <param name="config">固定配置。</param><param name="openedToday">今天已开箱数。</param>
    /// <returns>1~最大行号。</returns>
    internal static int CostRowIndex(GameConfig config, int openedToday)
    {
        int max = MaxRewardRow(config);
        if (max <= 0) return 0;
        return Math.Clamp(openedToday + 1, 1, max);
    }

    /// <summary>屠龙战场与指定场景是否同一组合。</summary>
    /// <param name="instance">副本编号。</param><param name="scene">场景编号。</param>
    /// <returns>是屠龙战场时为真。</returns>
    internal static bool IsBattleMap(int instance, int scene) =>
        instance == BattleInstance && scene == BattleScene;

    /// <summary>该副本是否圣龙宝库（客户端据此把宝箱当 NPC 画出来）。</summary>
    /// <param name="instance">副本编号。</param>
    /// <returns>是宝库时为真。</returns>
    internal static bool IsCaveMap(int instance) => CaveMaps.Contains(instance);

    /// <summary>跨天时只清当天事实：宝箱开启记录与宝图领取标记。</summary>
    /// <param name="role">权威角色。</param>
    internal static void ResetIfNewDay(RoleInfo role)
    {
        int day = ItemUseCountHelper.CurrentDay();
        if (role.Game.Counters.GetValueOrDefault(DayKey) == day) return;
        role.Game.Counters[DayKey] = day;
        role.Game.Counters[GiftKey] = 0;
        foreach (string key in role.Game.Counters.Keys.Where(key => key.StartsWith(BoxKeyPrefix, StringComparison.Ordinal)).ToArray())
            role.Game.Counters.Remove(key);
    }

    /// <summary>当天是否已经补过登录宝图（按张数补足，见 GrantedToday）。</summary>
    /// <param name="role">权威角色。</param>
    /// <returns>当天补发过时为真。</returns>
    internal static bool Gifted(RoleInfo role)
    {
        ResetIfNewDay(role);
        return role.Game.Counters.GetValueOrDefault(GiftKey) != 0;
    }

    /// <summary>读取今天已经补发过的寻龙宝图张数（跨天自动归零）。</summary>
    /// <param name="role">权威角色。</param><param name="day">业务日。</param>
    /// <returns>今日已补发张数。</returns>
    internal static int GrantedToday(RoleInfo role, int day) =>
        role.Game.Counters.GetValueOrDefault(GiftKey) == day
            ? role.Game.Counters.GetValueOrDefault(GiftCountKey)
            : 0;

    /// <summary>登记当天已补发的寻龙宝图累计张数。</summary>
    /// <param name="role">候选角色。</param><param name="day">业务日。</param><param name="count">当天累计张数。</param>
    internal static void MarkGifted(RoleInfo role, int day, int count)
    {
        role.Game.Counters[GiftKey] = day;
        role.Game.Counters[GiftCountKey] = count;
    }

    /// <summary>记录当前所在宝库副本，跨图后仍能对上箱子配置。</summary>
    /// <param name="role">候选角色。</param><param name="cave">宝库副本编号。</param>
    internal static void SetCave(RoleInfo role, int cave) => role.Game.Counters[CaveKey] = cave;

    /// <summary>
    /// 本次挖宝要进的宝库。原服「传送时随机进入宝库/巢穴/宫殿」：
    /// 301001 只有圣龙秘宝、301002 只有圣龙护法、301003 两者都有，所以这里随机三选一。
    /// </summary>
    /// <returns>宝库副本编号。</returns>
    internal static int PickCave() => CaveMaps[Random.Shared.Next(CaveMaps.Length)];

    /// <summary>宝箱当天的开启记录日，零表示没开过。</summary>
    /// <param name="role">权威角色。</param><param name="npcId">宝箱 NPC 编号。</param>
    /// <returns>开启日。</returns>
    internal static int OpenedDay(RoleInfo role, int npcId) =>
        role.Game.Counters.GetValueOrDefault(BoxKeyPrefix + npcId.ToString(CultureInfo.InvariantCulture));

    /// <summary>登记某个宝箱本次进洞已开启（进洞时由 ClearBoxes 统一清空）。</summary>
    /// <param name="role">候选角色。</param><param name="npcId">宝箱 NPC 编号。</param><param name="day">业务日。</param>
    internal static void MarkOpened(RoleInfo role, int npcId, int day) =>
        role.Game.Counters[BoxKeyPrefix + npcId.ToString(CultureInfo.InvariantCulture)] = day;

    /// <summary>配置里宝图的推荐搜索起点。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>起点坐标，缺配置时按 (73,57)。</returns>
    internal static (int X, int Y) StartPoint(GameConfig config)
    {
        JsonElement table = config.Table("CrossDigTreasureBaseConfig");
        if (table.ValueKind == JsonValueKind.Object &&
            table.TryGetProperty("startPoint", out JsonElement point) &&
            point.ValueKind == JsonValueKind.Array && point.GetArrayLength() >= 2)
            return (point[0].GetInt32(), point[1].GetInt32());
        return (73, 57);
    }

    /// <summary>在起点附近挑一个可通行格作为宝图坐标，客户端据此画目标点并寻路。</summary>
    /// <param name="map">准确的屠龙战场场景。</param><param name="config">固定配置。</param>
    /// <returns>可通行坐标；整片区域都不可走时为空。</returns>
    internal static (int X, int Y)? RandomPoint(SceneInfo map, GameConfig config)
    {
        (int startX, int startY) = StartPoint(config);
        for (int attempt = 0; attempt < 200; attempt++)
        {
            int x = startX + Random.Shared.Next(-30, 31);
            int y = startY + Random.Shared.Next(-30, 31);
            if (x > 0 && y > 0 && map.IsWalkable(x, y)) return (x, y);
        }
        return null;
    }

    /// <summary>按宝箱 NPC 反查 CrossTreasureRewardConfig 的行号（也就是客户端要的 rewardIndex）。</summary>
    /// <param name="config">固定配置。</param><param name="npcId">宝箱 NPC 编号。</param>
    /// <returns>1~14 的行号；不属于宝库时为 0。</returns>
    internal static int BoxIndex(GameConfig config, int npcId)
    {
        JsonElement table = config.Table("CrossTreasureRewardConfig");
        if (table.ValueKind != JsonValueKind.Object) return 0;
        foreach (JsonProperty row in table.EnumerateObject())
        {
            if (row.Value.ValueKind == JsonValueKind.Object &&
                row.Value.TryGetProperty("boxNpc", out JsonElement npc) && npc.GetInt32() == npcId &&
                int.TryParse(row.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index))
                return index;
        }
        return 0;
    }

    /// <summary>取某个宝箱的开箱消耗与奖励。</summary>
    /// <param name="config">固定配置。</param><param name="index">CrossTreasureRewardConfig 行号。</param>
    /// <returns>消耗与奖励；配置缺失时都为空。</returns>
    internal static (RewardInfo[] Cost, RewardInfo[] Reward) BoxRewards(GameConfig config, int index)
    {
        JsonElement table = config.Table("CrossTreasureRewardConfig");
        if (table.ValueKind != JsonValueKind.Object ||
            !table.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row))
            return ([], []);
        RewardInfo[] cost = row.TryGetProperty("cost", out JsonElement costNode) ? RewardHelper.Read(costNode) : [];
        RewardInfo[] reward = row.TryGetProperty("reward", out JsonElement rewardNode) ? RewardHelper.Read(rewardNode) : [];
        return (cost, reward);
    }

    /// <summary>背包里指定道具的总数。</summary>
    /// <param name="role">权威角色。</param><param name="itemId">道具编号。</param>
    /// <returns>持有数量。</returns>
    internal static int CountItem(RoleInfo role, int itemId) =>
        role.Game.Items.Where(item => item.ItemId == itemId).Sum(item => item.Count);

    /// <summary>133/65 正文：宝图道具编号与目标坐标。</summary>
    /// <param name="itemId">宝图道具编号。</param><param name="x">目标横坐标。</param><param name="y">目标纵坐标。</param>
    /// <returns>正文字节。</returns>
    internal static byte[] TipsBody(int itemId, int x, int y) => CrossPlayHelper.Ints(itemId, x, y);

    /// <summary>133/68 正文：开箱 NPC、使用到的奖励行号、暴击奖励条数（本服不发暴击）。</summary>
    /// <param name="npcId">宝箱 NPC 编号。</param><param name="index">奖励行号。</param>
    /// <returns>正文字节。</returns>
    internal static byte[] OpenBoxBody(int npcId, int index)
    {
        using GameByteWriter writer = new();
        writer.Int(npcId);
        writer.Int(index);
        writer.Int(0);
        return writer.ToArray();
    }
}
