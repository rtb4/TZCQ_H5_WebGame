using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>每日充值（DayRechargeCC）按个人开服日开放 RechargeDailyConfig 阶段，并记录今日累计真实充值可领次数与领取状态。</summary>
internal static class DayRechargeHelper
{
    /// <summary>每日充值阶段状态更新消息号（S27/82）。</summary>
    public const int UpdateMessage = 82;

    /// <summary>每日充值领取消息号（C27/83）。</summary>
    public const int ClaimMessage = 83;

    /// <summary>获取 UTC+8 当前自然日戳，与每日 0 点重置边界一致。</summary>
    private static int DayStamp()
    {
        DateTime date = DateTime.UtcNow.AddHours(8);
        return date.Year * 10000 + date.Month * 100 + date.Day;
    }

    private static JsonElement Table(GameConfig config)
    {
        JsonElement table = config.Table("RechargeDailyConfig");
        if (table.ValueKind != JsonValueKind.Object || table.EnumerateObject().Count() == 0)
            throw new InvalidDataException("每日充值阶段配置缺失。");
        return table;
    }

    private static int Int(JsonElement row, string name)
    {
        if (!row.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.Number ||
            !value.TryGetInt32(out int result) || result <= 0)
            throw new InvalidDataException($"每日充值阶段字段 {name} 无效。");
        return result;
    }

    private static (int Start, int End) Range(JsonElement row)
    {
        if (!row.TryGetProperty("dayRange", out JsonElement range) || range.ValueKind != JsonValueKind.Array ||
            range.GetArrayLength() != 2 || !range[0].TryGetInt32(out int start) || !range[1].TryGetInt32(out int end) ||
            start <= 0 || end < start)
            throw new InvalidDataException("每日充值阶段开放日范围无效。");
        return (start, end);
    }

    /// <summary>读取阶段配置容器（顶层 stage → 子档位 index → 配置行）。</summary>
    private static bool TryEntries(GameConfig config, int stage, out JsonElement entries)
    {
        entries = default;
        return stage > 0 && Table(config).TryGetProperty(stage.ToString(CultureInfo.InvariantCulture), out entries) &&
            entries.ValueKind == JsonValueKind.Object && entries.EnumerateObject().Count() > 0;
    }

    /// <summary>按角色开服日选择阶段子档位：命中 dayRange 的条目优先，否则沿用最后一条（与客户端 getDayCfg 一致）。</summary>
    private static JsonElement SelectRow(JsonElement entries, int day)
    {
        JsonElement last = default;
        foreach (JsonProperty property in entries.EnumerateObject())
        {
            JsonElement row = property.Value;
            if (row.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("每日充值阶段配置行无效。");
            (int start, int end) = Range(row);
            last = row;
            if (day >= start && day <= end)
                return row;
        }
        if (last.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("每日充值阶段配置缺失。");
        return last;
    }

    /// <summary>判断阶段配置行在当前个人开服日是否已开放。</summary>
    private static bool IsOpen(int day, JsonElement row)
    {
        (int start, int end) = Range(row);
        return day >= start && day <= end;
    }

    /// <summary>取得今日已领取次数；跨日时自动归零。</summary>
    /// <param name="role">角色。</param><param name="stage">阶段编号。</param>
    /// <returns>今日该阶段已领取次数。</returns>
    public static int ClaimedToday(RoleInfo role, int stage) =>
        role.Game.Recharge.DayRechargeDayStamp == DayStamp()
            ? role.Game.Recharge.DayRechargeClaimed.GetValueOrDefault(stage) : 0;

    /// <summary>计算阶段今日可领取次数（今日真实充值每满 recharge 元一次，可重复领取，扣除今日已领）。</summary>
    /// <param name="role">角色。</param><param name="stage">阶段编号。</param><param name="row">当前阶段配置行。</param>
    /// <returns>当前今日可领取次数；未开放或不足一次时为 0。</returns>
    private static int Available(RoleInfo role, int stage, JsonElement row)
    {
        if (!IsOpen(role.PersonalOpenDay, row))
            return 0;
        int recharge = Int(row, "recharge");
        long amount = RechargeHelper.DayRealAmount(role);
        long earned = amount / checked((long)recharge * 1000);
        long left = earned - ClaimedToday(role, stage);
        return left <= 0 ? 0 : left > int.MaxValue ? int.MaxValue : (int)left;
    }

    /// <summary>生成 S27/82 状态体：阶段数量 + 每阶段（id, 今日可领取次数）。</summary>
    /// <param name="role">角色。</param><param name="config">配置。</param>
    /// <returns>与客户端 DayRechargeCC.postUpdateInfo 一致的字节体。</returns>
    public static byte[] BuildUpdate(RoleInfo role, GameConfig config)
    {
        JsonElement table = Table(config);
        List<(int Stage, JsonElement Entries)> stages = [];
        foreach (JsonProperty property in table.EnumerateObject())
        {
            if (!int.TryParse(property.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int stage) ||
                stage <= 0 || property.Value.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("每日充值阶段编号无效。");
            stages.Add((stage, property.Value));
        }
        stages.Sort((left, right) => left.Stage.CompareTo(right.Stage));
        using GameByteWriter writer = new();
        writer.Int(stages.Count);
        foreach ((int stage, JsonElement entries) in stages)
        {
            JsonElement row = SelectRow(entries, role.PersonalOpenDay);
            writer.Int(stage);
            writer.Int(Available(role, stage, row));
        }
        return writer.ToArray();
    }

    /// <summary>领取指定阶段一次今日累充奖励，成功后记录今日已领次数。</summary>
    /// <param name="role">候选角色。</param><param name="config">配置。</param><param name="stage">阶段编号。</param>
    public static void Claim(RoleInfo role, GameConfig config, int stage)
    {
        if (!TryEntries(config, stage, out JsonElement entries))
            throw new GameplayException("每日充值阶段不存在。");
        JsonElement row = SelectRow(entries, role.PersonalOpenDay);
        if (!IsOpen(role.PersonalOpenDay, row))
            throw new GameplayException("该每日充值阶段尚未开放。");
        if (Available(role, stage, row) <= 0)
            throw new GameplayException("今日可领取的充值奖励次数不足。");
        if (!row.TryGetProperty("rewards", out JsonElement rewards) || rewards.ValueKind != JsonValueKind.Array ||
            rewards.GetArrayLength() == 0)
            throw new InvalidDataException("每日充值阶段奖励配置缺失。");
        int today = DayStamp();
        RechargeInfo state = role.Game.Recharge;
        if (state.DayRechargeDayStamp != today)
        {
            state.DayRechargeDayStamp = today;
            state.DayRechargeClaimed.Clear();
        }
        int claimed = state.DayRechargeClaimed.GetValueOrDefault(stage);
        if (claimed == int.MaxValue)
            throw new GameplayException("今日已领取次数超过协议范围。");
        RewardHelper.Apply(role, config, RewardHelper.Read(rewards));
        state.DayRechargeClaimed[stage] = claimed + 1;
    }
}
