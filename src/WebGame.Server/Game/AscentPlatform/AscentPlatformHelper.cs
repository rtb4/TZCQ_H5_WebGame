using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 登仙台（客户端系统1 Guanqia 的132/133/134）。
/// 面板「今日剩余次数 C/T」由 1/132 的 belongCount/itemCount 拼出：
/// T = itemCount + AscentTerraceBaseConfig.dailyCnt，C = 免费剩余 + 持有个人专属令；
/// 服务端此前完全没实现这三个包，C/T 都是 undefined，客户端就渲染成「undefined/NaN」。
/// 公共九层 406001~406009 每次进入扣 1 次免费额度；个人专属 406101~406109 用
/// 10098「登仙台·个人专属」（useType82）开一次，成本与原配置 AscentTerracePersonConfig.cost 一致。
/// </summary>
internal static class AscentPlatformHelper
{
    /// <summary>PackageID.Guanqia。</summary>
    internal const int SystemId = 1;
    /// <summary>下行状态：belongCount/itemCount。</summary>
    internal const int InfoMessage = 132;
    /// <summary>上行查询/下行归属详情：层详情。</summary>
    internal const int BelongMessage = 133;
    /// <summary>上行：进入个人专属层。</summary>
    internal const int PersonMessage = 134;
    /// <summary>AscentTerracePersonConfig.cost 的唯一道具：登仙台·个人专属。</summary>
    internal const int TokenItemId = 10098;

    private const string DayKey = "ascent-platform:day";
    private const string PublicUsedKey = "ascent-platform:public-used";

    /// <summary>公共层配置行。</summary>
    /// <param name="config">固定客户端配置。</param><param name="index">AscentTerraceConfig 主键(1~9)。</param>
    /// <returns>该层配置对象。</returns>
    internal static JsonElement Row(GameConfig config, int index)
    {
        if (config.Table("AscentTerraceConfig").ValueKind == JsonValueKind.Object &&
            config.TryEntry("AscentTerraceConfig", index, out JsonElement row) &&
            row.ValueKind == JsonValueKind.Object)
            return row;
        throw new GameplayException("登仙台层数无效。");
    }

    /// <summary>个人专属层配置行。</summary>
    /// <param name="config">固定客户端配置。</param><param name="index">AscentTerracePersonConfig 主键(1~9)。</param>
    /// <returns>该层配置对象。</returns>
    internal static JsonElement PersonRow(GameConfig config, int index)
    {
        if (config.Table("AscentTerracePersonConfig").ValueKind == JsonValueKind.Object &&
            config.TryEntry("AscentTerracePersonConfig", index, out JsonElement row) &&
            row.ValueKind == JsonValueKind.Object)
            return row;
        throw new GameplayException("登仙台个人专属层数无效。");
    }

    /// <summary>判断副本与场景是否属于登仙台公共层。</summary>
    /// <param name="config">固定客户端配置。</param><param name="instance">副本号。</param><param name="scene">场景号。</param>
    /// <returns>属于公共九层时为真。</returns>
    internal static bool IsPublicMap(GameConfig config, int instance, int scene)
    {
        if (config.Table("AscentTerraceConfig").ValueKind != JsonValueKind.Object)
            return false;
        foreach (JsonProperty item in config.Table("AscentTerraceConfig").EnumerateObject())
            if (CombatEffectHelper.Number(item.Value, "fbId") == instance)
                return CombatEffectHelper.Number(item.Value, "sceneId") == scene;
        return false;
    }

    /// <summary>由副本号换算公共层号。</summary>
    /// <param name="config">固定客户端配置。</param><param name="instance">副本号。</param>
    /// <returns>层号；不属于登仙台公共层时为零。</returns>
    internal static int PublicIndex(GameConfig config, int instance)
    {
        if (config.Table("AscentTerraceConfig").ValueKind != JsonValueKind.Object)
            return 0;
        foreach (JsonProperty item in config.Table("AscentTerraceConfig").EnumerateObject())
            if (CombatEffectHelper.Number(item.Value, "fbId") == instance)
                return CombatEffectHelper.Number(item.Value, "index");
        return 0;
    }

    /// <summary>实例的第一个场景号；个人专属层配置里没有 sceneId，只能从 InstanceConfig 取。</summary>
    /// <param name="config">固定客户端配置。</param><param name="instance">副本号。</param>
    /// <returns>场景号；缺失时回退为副本号。</returns>
    internal static int FirstScene(GameConfig config, int instance) =>
        config.TryEntry("InstanceConfig", instance, out JsonElement entry) &&
        entry.TryGetProperty("scenes", out JsonElement scenes) &&
        scenes.ValueKind == JsonValueKind.Array && scenes.GetArrayLength() > 0
            ? scenes[0].GetInt32()
            : instance;

    /// <summary>每日免费次数。</summary>
    /// <param name="config">固定客户端配置。</param><returns>AscentTerraceBaseConfig.dailyCnt。</returns>
    internal static int DailyLimit(GameConfig config) =>
        Math.Max(0, CombatEffectHelper.Number(config.Table("AscentTerraceBaseConfig"), "dailyCnt", 1));

    /// <summary>按UTC+8自然日重置免费已用次数。</summary>
    /// <param name="role">待修改的角色候选。</param>
    internal static void RefreshDay(RoleInfo role)
    {
        int today = ItemUseCountHelper.CurrentDay();
        if (role.Game.Counters.GetValueOrDefault(DayKey) == today)
            return;
        role.Game.Counters[DayKey] = today;
        role.Game.Counters[PublicUsedKey] = 0;
    }

    /// <summary>当日已用的免费次数。</summary>
    /// <param name="role">角色事实。</param><returns>跨日按零处理。</returns>
    private static int UsedToday(RoleInfo role) =>
        role.Game.Counters.GetValueOrDefault(DayKey) == ItemUseCountHelper.CurrentDay()
            ? Math.Max(0, role.Game.Counters.GetValueOrDefault(PublicUsedKey))
            : 0;

    /// <summary>背包里个人专属令的数量（主包/快捷栏/乾坤袋/万界背包，仓库不算）。</summary>
    /// <param name="role">角色事实。</param><returns>持有枚数。</returns>
    internal static int Tokens(RoleInfo role) =>
        role.Game.Items.Where(item => item.ItemId == TokenItemId && item.EquipSlot < 0 &&
            item.BagType is 1 or 2 or 8 or 19).Sum(item => item.Count);

    /// <summary>今日剩余免费次数。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定客户端配置。</param>
    /// <returns>0 ~ dailyCnt。</returns>
    internal static int FreeLeft(RoleInfo role, GameConfig config) =>
        Math.Max(0, DailyLimit(config) - UsedToday(role));

    /// <summary>今日剩余可挑战次数：免费剩余 + 持有令牌。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定客户端配置。</param>
    /// <returns>与客户端 T = itemCount + dailyCnt 同口径的剩余值。</returns>
    internal static int Left(RoleInfo role, GameConfig config) =>
        FreeLeft(role, config) + Tokens(role);

    /// <summary>进入公共层：优先扣当日免费次数，免费次数用完时消耗 1 枚个人专属令。</summary>
    /// <param name="role">待修改的角色候选。</param><param name="config">固定客户端配置。</param>
    internal static void ConsumePublic(RoleInfo role, GameConfig config)
    {
        RefreshDay(role);
        if (FreeLeft(role, config) > 0)
        {
            role.Game.Counters[PublicUsedKey] = UsedToday(role) + 1;
            return;
        }
        ConsumeToken(role, config);
    }

    /// <summary>消耗 1 枚个人专属令，令牌不足时拒绝。</summary>
    /// <param name="role">待修改的角色候选。</param><param name="config">固定客户端配置。</param>
    internal static void ConsumeToken(RoleInfo role, GameConfig config)
    {
        _ = config;
        if (Tokens(role) <= 0)
            throw new GameplayException("缺少「登仙台·个人专属」，无法挑战登仙台BOSS。");
        BagHelper.RemoveById(role, TokenItemId, 1);
    }

    /// <summary>进入与刷怪共用的落点：优先地图出生点，否则场景中心最近可通行格。</summary>
    /// <param name="map">目标场景。</param>
    /// <returns>可通行坐标。</returns>
    internal static (int X, int Y) Landing(SceneInfo map) =>
        map.HasDefaultBorn && map.IsWalkable(map.BornX, map.BornY)
            ? (map.BornX, map.BornY)
            : SilentFbHelper.NearestWalkable(map, map.Columns / 2, map.Rows / 2);
}
