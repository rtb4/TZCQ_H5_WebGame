using System.Text.Json;

namespace WebGame.Server;

/// <summary>共享攻城、行会及赛季的全服日历例外清单；其余系统沿用角色个人日历。</summary>
internal static class GameplayCalendarHelper
{
    private static readonly Lazy<JsonElement> SharedRules = new(LoadRules);

    /// <summary>下发前端的明确例外编号，与服务端系统开放检查读取同一份规则。</summary>
    public static JsonElement Rules => SharedRules.Value;

    /// <summary>读取本地固定例外配置，不修改原始客户端配置或根据玩法名称猜测归属。</summary>
    /// <returns>脱离文档生命周期的规则对象。</returns>
    private static JsonElement LoadRules()
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Data", "server-calendar-rules.json")));
        JsonElement rules = document.RootElement;
        // 明确列表必须完整且编号合法；配置损坏不能静默将全服玩法切成个人日历。
        foreach (string name in new[] { "systemIds", "calendarActIds", "activityIds",
                     "dailyActivityIds", "sceneIds", "calendarShowCycleIds", "calendarShowOpenDayIds" })
        {
            if (!rules.TryGetProperty(name, out JsonElement ids) || ids.ValueKind != JsonValueKind.Array ||
                ids.EnumerateArray().Any(id => id.ValueKind != JsonValueKind.Number ||
                    !id.TryInt32(out int value) || value <= 0))
                throw new InvalidDataException($"全服日历例外清单 {name} 无效。");
        }
        return rules.Clone();
    }

    /// <summary>本地通过S0/105下发跨服最小开服日映射的系统编号；当前仅极道帝器986。</summary>
    public static readonly int[] LfMinHdOpenDaySystems = [986];

    /// <summary>按系统编号选择全服或个人开服日，不改变等级、转生及其他开启条件。</summary>
    /// <param name="role">带持久建角时间的候选角色。</param>
    /// <param name="config">包含配置开服时间的只读配置。</param>
    /// <param name="systemId">固定OpenSystemConfig系统编号。</param>
    /// <returns>一基的当前日，开服前为零。</returns>
    public static int SystemOpenDay(RoleInfo role, GameConfig config, int systemId) =>
        Rules.GetProperty("systemIds").EnumerateArray().Any(id => id.GetInt32() == systemId)
            ? config.ServerOpenDay : role.PersonalOpenDay;

    /// <summary>对应客户端getLfMinHdOpenDay：本地无跨服最小开服日，未下发映射时回退个人开服日。</summary>
    /// <param name="role">当前角色。</param>
    /// <param name="systemId">配方useServerDay或系统编号。</param>
    /// <returns>配方day显示/开放判断使用的天数。</returns>
    public static int LfMinHdOpenDay(RoleInfo role, int systemId) => role.PersonalOpenDay;

    /// <summary>对应客户端getOpenSysLfMinHdOpenDay：只读取S0/105下发映射，缺省为0。</summary>
    /// <param name="role">当前角色。</param>
    /// <param name="systemId">OpenSystemConfig系统编号。</param>
    /// <returns>已下发映射的系统返回个人开服日，其余返回0。</returns>
    public static int OpenSystemLfMinHdOpenDay(RoleInfo role, int systemId) =>
        LfMinHdOpenDaySystems.Contains(systemId) ? LfMinHdOpenDay(role, systemId) : 0;
}
