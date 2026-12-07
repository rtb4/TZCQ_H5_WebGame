using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>按客户端useCount的日限、永久限及共享组记录使用事实。</summary>
internal static class ItemUseCountHelper
{
    /// <summary>获取UTC+8业务日标记，离线和跨日不会继承前一天的日限次数。</summary>
    /// <returns>yyyyMMdd整数日期。</returns>
    public static int CurrentDay()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8));
        return now.Year * 10000 + now.Month * 100 + now.Day;
    }

    /// <summary>在候选变更前核对整批次数，不根据useCount决定是否消费实例。</summary>
    /// <param name="role">使用前角色候选。</param><param name="entry">原始道具配置。</param>
    /// <param name="count">本次实际使用数量。</param><param name="day">同次使用固定的UTC+8业务日。</param>
    public static void Validate(RoleInfo role, JsonElement entry, int count, int day)
    {
        if (!entry.TryGetProperty("useCount", out _))
            return;
        (int period, int maximum, int group) = Rule(entry);
        int itemId = entry.GetProperty("id").GetInt32();
        string scope = group == 0 ? $"item:{itemId}" : $"group:{group}";
        int used = Read(role, scope, period, day);
        if (count <= 0 || used > maximum - (long)count)
            throw new GameplayException(period == 1 ? "今日使用次数已达上限，物品已保留。" :
                "该物品使用次数已达上限，物品已保留。");
    }

    /// <summary>效果和奖励全部成功后，将物品及共享组次数写入同一候选。</summary>
    /// <param name="role">尚未提交的候选。</param><param name="entry">有明确useCount的配置。</param>
    /// <param name="count">本次成功使用数量。</param><param name="day">与校验相同的业务日。</param>
    public static void Record(RoleInfo role, JsonElement entry, int count, int day)
    {
        if (!entry.TryGetProperty("useCount", out _))
            return;
        (int period, _, int group) = Rule(entry);
        int itemId = entry.GetProperty("id").GetInt32();
        Increment(role, $"item:{itemId}", period, count, day);
        if (group > 0)
            Increment(role, $"group:{group}", period, count, day);
    }

    /// <summary>生成S3/22或S3/23所需的单道具次数，分组限额返回实际共享使用量。</summary>
    /// <param name="role">已保存角色。</param><param name="entry">存在useCount的原始配置。</param>
    /// <param name="day">本次全量或差异通知固定的业务日。</param>
    /// <returns>客户端读取的itemId、used和group三个整数。</returns>
    public static (int ItemId, int Used, int Group) State(RoleInfo role, JsonElement entry, int day)
    {
        (int period, _, int group) = Rule(entry);
        int itemId = entry.GetProperty("id").GetInt32();
        return (itemId, Read(role, group == 0 ? $"item:{itemId}" : $"group:{group}", period, day), group);
    }

    /// <summary>严格解析1每日、2永久、上限及可选共享类型，不吞掉扩展参数。</summary>
    /// <param name="entry">待校验配置。</param><returns>周期、最大次数及共享组。</returns>
    private static (int Period, int Maximum, int Group) Rule(JsonElement entry)
    {
        JsonElement rule = entry.GetProperty("useCount");
        if (rule.ValueKind != JsonValueKind.Array || rule.GetArrayLength() is < 2 or > 3 ||
            !rule[0].TryGetInt32(out int period) || period is not (1 or 2) ||
            !rule[1].TryGetInt32(out int maximum) || maximum < 0)
            throw new GameplayException("该道具的使用次数配置尚未恢复，物品已保留。");
        int group = rule.GetArrayLength() == 3 ? rule[2].GetInt32() : 0;
        if (group < 0)
            throw new GameplayException("该道具的共享次数配置无效，物品已保留。");
        return (period, maximum, group);
    }

    /// <summary>读取当前周期次数，过期日限按零展示，不需要删除历史键或写入数据库。</summary>
    /// <param name="role">角色事实。</param><param name="scope">物品或共享组作用域。</param>
    /// <param name="period">1每日或2永久。</param><param name="day">本次固定业务日。</param>
    /// <returns>非负使用次数。</returns>
    private static int Read(RoleInfo role, string scope, int period, int day)
    {
        string prefix = Prefix(scope, period);
        if (period == 1 && role.Game.Counters.GetValueOrDefault(prefix + ":day") != day)
            return 0;
        return Math.Max(0, role.Game.Counters.GetValueOrDefault(prefix + ":count"));
    }

    /// <summary>替换日标记并累加当前周期计数，过期数值不会滚入新一天。</summary>
    /// <param name="role">独立候选。</param><param name="scope">计数作用域。</param>
    /// <param name="period">明确的周期。</param><param name="count">成功使用数量。</param>
    /// <param name="day">与本次验证相同的业务日。</param>
    private static void Increment(RoleInfo role, string scope, int period, int count, int day)
    {
        string prefix = Prefix(scope, period);
        int updated = checked(Read(role, scope, period, day) + count);
        if (period == 1)
            role.Game.Counters[prefix + ":day"] = day;
        role.Game.Counters[prefix + ":count"] = updated;
    }

    /// <summary>分离不同周期的共享组，避免永久计数与每日计数相互覆盖。</summary>
    /// <param name="scope">原始作用域。</param><param name="period">计数周期。</param>
    /// <returns>不受系统区域设置影响的保存键。</returns>
    private static string Prefix(string scope, int period) =>
        "item-use:" + period.ToString(CultureInfo.InvariantCulture) + ":" + scope;
}
