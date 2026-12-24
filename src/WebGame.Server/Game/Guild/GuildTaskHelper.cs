using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 行会任务（37 系统 C37/19 查询 → S37/19 列表、S37/20 状态更新、C37/21 领奖 → S37/73 待发红包资格）。
/// 配置 GuildTaskConfig 9 项：id1 type405 财神日签（每日 UT+8 0 点重置：当日已在活动 899 抽签即完成）；
/// id2..9 type406 官职达到 target（OfficeHelper.Highest 最高已激活官职 >= target，永久一次性）。
/// 任务 state：0 前往（未完成）、1 领取（已完成未领）、2 已完成（已领）；对齐客户端 GuildActTaskItem
/// （c.state 0/1/2 → Lang.c23 前往 / c10 领取 / c19 已完成，getHadFinishTaskLen 统计 state>1）。
/// 领取后写角色 Counters（guild-task:{id}:day、guild-task:{id}:claimed）并下发 S37/73(int sendId,int taskId)
/// 待发红包资格（guild-redbag:send:{id}=sendId）；发红包 C37/69 消费该资格并删除键。
/// 不新增数据库列，全部持久事实随角色 StateJson.Counters 保存；红包本体在 GuildRedBagStore 进程内存。
/// </summary>
internal static class GuildTaskHelper
{
    public const string ConfigTable = "GuildTaskConfig";
    public const string ClaimedPrefix = "guild-task:";
    public const string SendPrefix = "guild-redbag:send:";
    public const int TypeFortuneSign = 405;
    public const int TypeOffice = 406;

    /// <summary>GuildTaskConfig 单条任务配置行。</summary>
    internal sealed record TaskRow(int Id, int Type, string Name, string Desc, int Target, int DayType,
        int Mission, bool IsShow, int YbId, int YbType, long YbCount, int RedBagMin, int RedBagMax);

    /// <summary>按 id 升序读取 9 条行会任务配置。</summary>
    public static TaskRow[] Rows(GameConfig config)
    {
        JsonElement table = config.Table(ConfigTable);
        if (table.ValueKind != JsonValueKind.Object)
            return [];
        List<TaskRow> rows = [];
        foreach (JsonProperty pair in table.EnumerateObject())
        {
            if (pair.Value.ValueKind != JsonValueKind.Object)
                continue;
            TaskRow row = ReadRow(pair.Value);
            if (row.Id > 0)
                rows.Add(row);
        }
        rows.Sort((left, right) => left.Id.CompareTo(right.Id));
        return [.. rows];
    }

    /// <summary>按任务编号查找配置行；不存在返回空。</summary>
    public static TaskRow? Find(GameConfig config, int taskId) =>
        Rows(config).FirstOrDefault(row => row.Id == taskId);

    private static TaskRow ReadRow(JsonElement item)
    {
        static int Int(JsonElement element, string name, int fallback = 0) =>
            element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number
                ? value.GetInt32()
                : fallback;
        static string Text(JsonElement element, string name) =>
            element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? ""
                : "";
        int ybId = 0, ybType = 0;
        long ybCount = 0;
        if (item.TryGetProperty("ybTotal", out JsonElement yb) && yb.ValueKind == JsonValueKind.Object)
        {
            if (yb.TryGetProperty("id", out JsonElement ybIdValue) && ybIdValue.ValueKind == JsonValueKind.Number)
                ybId = ybIdValue.GetInt32();
            if (yb.TryGetProperty("type", out JsonElement ybTypeValue) && ybTypeValue.ValueKind == JsonValueKind.Number)
                ybType = ybTypeValue.GetInt32();
            if (yb.TryGetProperty("count", out JsonElement ybCountValue) && ybCountValue.ValueKind == JsonValueKind.Number)
                ybCount = ybCountValue.GetInt64();
        }
        return new TaskRow(Int(item, "id"), Int(item, "type"), Text(item, "name"), Text(item, "desc"),
            Int(item, "target"), Int(item, "dayType"), Int(item, "mission", 1), Int(item, "isShow") != 0,
            ybId, ybType, ybCount, Int(item, "redBagMin"), Int(item, "redBagMax"));
    }

    public static string ClaimedKey(int taskId) =>
        ClaimedPrefix + taskId.ToString(CultureInfo.InvariantCulture) + ":claimed";

    public static string DayKey(int taskId) =>
        ClaimedPrefix + taskId.ToString(CultureInfo.InvariantCulture) + ":day";

    public static string SendKey(int taskId) =>
        SendPrefix + taskId.ToString(CultureInfo.InvariantCulture);

    /// <summary>待发红包资格编号：角色标识*100+任务号（int32 范围），仅作为 S37/73/74 与 C37/69 的匹配键。</summary>
    public static int SendIdOf(RoleInfo role, int taskId)
    {
        long value = role.ActorId * 100 + taskId;
        if (value <= 0 || value > int.MaxValue)
            value = (long)role.Id * 100 + taskId;
        if (value <= 0 || value > int.MaxValue)
            value = taskId;
        return checked((int)value);
    }

    /// <summary>判定任务当前状态（0 未完成、1 可领取、2 已领取）。未入会时统一返回 0。</summary>
    public static int StateOf(RoleInfo role, GameConfig config, TaskRow row, bool inGuild)
    {
        if (!inGuild)
            return 0;
        if (row.Type == TypeFortuneSign)
        {
            int today = FortuneSignHelper.CurrentDayStamp();
            FortuneSignStateInfo sign = role.Game.FortuneSign;
            if (sign.DayStamp != today || !(sign.TodayLiteralUsed || sign.TodayPracticalUsed))
                return 0;
            bool claimed = role.Game.Counters.GetValueOrDefault(ClaimedKey(row.Id)) == 1 &&
                role.Game.Counters.GetValueOrDefault(DayKey(row.Id)) == today;
            return claimed ? 2 : 1;
        }
        if (row.Type == TypeOffice)
        {
            if (OfficeHelper.Highest(role, config) < row.Target)
                return 0;
            return role.Game.Counters.GetValueOrDefault(ClaimedKey(row.Id)) == 1 ? 2 : 1;
        }
        return 0;
    }

    /// <summary>任务进度参数（客户端只展示 desc/state，param 记录当前进度值便于诊断）。</summary>
    public static int ParamOf(RoleInfo role, GameConfig config, TaskRow row) => row.Type switch
    {
        TypeFortuneSign => role.Game.FortuneSign.DayStamp == FortuneSignHelper.CurrentDayStamp() &&
            (role.Game.FortuneSign.TodayLiteralUsed || role.Game.FortuneSign.TodayPracticalUsed) ? 1 : 0,
        TypeOffice => Math.Min(Math.Max(0, row.Target), OfficeHelper.Highest(role, config)),
        _ => 0
    };

    /// <summary>S37/19 列表：int count + count×(taskId,param,npcId,state)。</summary>
    public static void WriteTaskList(GameByteWriter writer, RoleInfo role, GameConfig config, bool inGuild)
    {
        TaskRow[] rows = Rows(config);
        writer.Int(rows.Length);
        foreach (TaskRow row in rows)
            WriteTask(writer, role, config, row, inGuild);
    }

    /// <summary>S37/20 单条更新：4 ints(taskId,param,npcId,state)。</summary>
    public static void WriteTaskUpdate(GameByteWriter writer, RoleInfo role, GameConfig config, TaskRow row,
        bool inGuild) => WriteTask(writer, role, config, row, inGuild);

    private static void WriteTask(GameByteWriter writer, RoleInfo role, GameConfig config, TaskRow row,
        bool inGuild)
    {
        writer.Int(row.Id);
        writer.Int(ParamOf(role, config, row));
        writer.Int(0);
        writer.Int(StateOf(role, config, row, inGuild));
    }

    /// <summary>在角色候选事务中校验并领取任务：state 1 → 2，写领取事实并生成/保留待发红包资格。</summary>
    public static (TaskRow Row, int SendId) ClaimTask(RoleInfo role, GameConfig config, int taskId)
    {
        TaskRow row = Find(config, taskId) ?? throw new GameplayException("行会任务不存在。");
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        int state = StateOf(role, config, row, true);
        if (state == 0)
            throw new GameplayException("行会任务尚未完成。");
        if (state == 2)
            throw new GameplayException("行会任务奖励已经领取。");
        string sendKey = SendKey(row.Id);
        int sendId = role.Game.Counters.GetValueOrDefault(sendKey);
        if (sendId <= 0)
        {
            sendId = SendIdOf(role, row.Id);
            role.Game.Counters[sendKey] = sendId;
        }
        if (row.Type == TypeFortuneSign)
            role.Game.Counters[DayKey(row.Id)] = FortuneSignHelper.CurrentDayStamp();
        role.Game.Counters[ClaimedKey(row.Id)] = 1;
        return (row, sendId);
    }

    /// <summary>当前角色全部待发红包资格（按任务 id 升序），用于 C37/19 响应后的 S37/73 重推。</summary>
    public static (TaskRow Row, int SendId)[] PendingSends(RoleInfo role, GameConfig config)
    {
        List<(TaskRow Row, int SendId)> pending = [];
        foreach (TaskRow row in Rows(config))
        {
            int sendId = role.Game.Counters.GetValueOrDefault(SendKey(row.Id));
            if (sendId > 0)
                pending.Add((row, sendId));
        }
        return [.. pending];
    }

    /// <summary>在角色候选事务中消费待发红包资格（C37/69 发红包）；成功后删除资格键防止重复发送。</summary>
    public static (TaskRow Row, int SendId) ConsumePendingSend(RoleInfo role, GameConfig config, int sendId)
    {
        if (role.Game.GuildId == 0)
            throw new GameplayException("您尚未加入行会。");
        foreach (TaskRow row in Rows(config))
        {
            string sendKey = SendKey(row.Id);
            int pending = role.Game.Counters.GetValueOrDefault(sendKey);
            if (pending > 0 && pending == sendId)
            {
                role.Game.Counters.Remove(sendKey);
                return (row, pending);
            }
        }
        throw new GameplayException("没有可发送的行会红包。");
    }
}
