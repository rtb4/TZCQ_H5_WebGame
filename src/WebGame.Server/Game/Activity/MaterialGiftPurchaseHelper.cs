using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>商城仙玉页活动18的五档材料礼包；支付由统一抵扣入口处理。</summary>
internal static class MaterialGiftPurchaseHelper
{
    /// <summary>判断配置页及其开服活动系统是否已向角色开放。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定配置。</param>
    /// <returns>已开放且五档配置存在。</returns>
    public static bool IsOpen(RoleInfo role, GameConfig config) =>
        role.PersonalOpenDay >= 1 && role.Game.OpenSystems.Contains(602) &&
        config.Table("ActivityType2Config").TryGetProperty("18", out JsonElement entries) &&
        entries.ValueKind == JsonValueKind.Object && entries.EnumerateObject().Count() == 5;

    /// <summary>校验准确购买档、价格引用及当日次数，不提前消耗任何经济资源。</summary>
    /// <param name="role">权威角色或独立购买候选。</param><param name="config">固定配置。</param>
    /// <param name="index">一至五档。</param><param name="payId">准确充值价格编号。</param>
    public static void Validate(RoleInfo role, GameConfig config, int index, int payId)
    {
        if (!IsOpen(role, config))
            throw new GameplayException("充值仙玉尚未开放。");
        JsonElement row = Row(config, index);
        if (Int(row, "Id") != 18 || Int(row, "index") != index || Int(row, "payId") != payId ||
            Int(row, "dayCount") <= 0 || Int(row, "vip") != 0)
            throw new GameplayException("充值仙玉礼包配置或购买档位无效。");
        if (Daily(role, index) >= Int(row, "dayCount"))
            throw new GameplayException("该礼包今日购买次数已用完。");
        int total = role.Game.Activities.Progress.GetValueOrDefault(Key(index, "total"));
        int limit = Int(row, "count");
        if (total == int.MaxValue || limit > 0 && total >= limit ||
            role.Game.Activities.Progress.GetValueOrDefault("18:rmb") < Int(row, "needRecharge"))
            throw new GameplayException("尚未满足该礼包购买条件或已达购买上限。");
        if (!config.Table("RechargeListConfig").TryGetProperty(payId.ToString(CultureInfo.InvariantCulture),
                out JsonElement price) || Int(price, "rmb") <= 0 ||
            (long)role.Game.Activities.Progress.GetValueOrDefault("18:rmb") + Int(price, "rmb") > int.MaxValue)
            throw new GameplayException("礼包价格或累计金额超过协议范围。");
    }

    /// <summary>在调用方候选中发货并登记次数；代币扣除和真充由同一候选的统一入口执行。</summary>
    /// <param name="role">独立购买候选。</param><param name="config">固定配置。</param>
    /// <param name="index">礼包档位。</param><param name="payId">准确价格编号。</param>
    public static void Buy(RoleInfo role, GameConfig config, int index, int payId)
    {
        Validate(role, config, index, payId);
        JsonElement row = Row(config, index);
        ActivityStateInfo state = role.Game.Activities;
        int day = Day();
        // 跨日仅重置本活动日计数，终身事实和已保存收益继续保留。
        if (state.Progress.GetValueOrDefault("18:day") != day)
        {
            for (int current = 1; current <= 5; current++)
                state.Progress[Key(current, "daily")] = 0;
            state.Progress["18:day"] = day;
        }
        RewardHelper.Apply(role, config, RewardHelper.Read(row.GetProperty("rewards")));
        string daily = Key(index, "daily");
        state.Progress[daily] = state.Progress.GetValueOrDefault(daily) + 1;
        string total = Key(index, "total");
        state.Progress[total] = state.Progress.GetValueOrDefault(total) + 1;
        int rmb = Int(config.Table("RechargeListConfig").GetProperty(
            payId.ToString(CultureInfo.InvariantCulture)), "rmb");
        state.Progress["18:rmb"] = state.Progress.GetValueOrDefault("18:rmb") + rmb;
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("activity-purchase", 18));
    }

    /// <summary>编码type2正文，日次数在读时按UTC+8日界投影，跨日无需先写数据库。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定配置。</param>
    /// <param name="writer">S25/7正文写入器。</param>
    public static void WriteState(RoleInfo role, GameConfig config, GameByteWriter writer)
    {
        writer.Short(5);
        for (int index = 1; index <= 5; index++)
        {
            _ = Row(config, index);
            // 固定解码器每档依次读取终身、本服、全服、全服奖励、砍价、每日及行会七项。
            writer.Int(role.Game.Activities.Progress.GetValueOrDefault(Key(index, "total")));
            writer.Int(0);
            writer.Int(0);
            writer.Int(0);
            writer.Int(0);
            writer.Int(Daily(role, index));
            writer.Int(0);
        }
        writer.Int(role.Game.Activities.Progress.GetValueOrDefault("18:rmb"));
        writer.Int(0);
    }

    /// <summary>读取准确档位，拒绝不存在的配方或越界编号。</summary>
    /// <param name="config">固定配置。</param><param name="index">礼包档。</param>
    /// <returns>已校验存在的配置行。</returns>
    private static JsonElement Row(GameConfig config, int index)
    {
        if (index is < 1 or > 5 ||
            !config.Table("ActivityType2Config").GetProperty("18").TryGetProperty(
                index.ToString(CultureInfo.InvariantCulture), out JsonElement row))
            throw new GameplayException("充值仙玉礼包不存在。");
        return row;
    }

    /// <summary>读取当前业务日的购买数，不把昨日次数用于今日限制。</summary>
    /// <param name="role">权威角色。</param><param name="index">礼包档。</param>
    /// <returns>当日购买数。</returns>
    private static int Daily(RoleInfo role, int index) =>
        role.Game.Activities.Progress.GetValueOrDefault("18:day") == Day()
            ? role.Game.Activities.Progress.GetValueOrDefault(Key(index, "daily")) : 0;

    /// <summary>生成UTC+8自然日持久标识。</summary><returns>yyyyMMdd整数。</returns>
    private static int Day() => int.Parse(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8))
        .ToString("yyyyMMdd", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    /// <summary>创建本活动独立的计数键。</summary><param name="index">档位。</param>
    /// <param name="kind">计数种类。</param><returns>不与其他活动冲突的键。</returns>
    private static string Key(int index, string kind) => $"18:{index}:{kind}";

    /// <summary>读取可选整数字段。</summary><param name="row">配置行。</param>
    /// <param name="name">字段名。</param><returns>整数，缺席时为零。</returns>
    private static int Int(JsonElement row, string name) =>
        row.TryGetProperty(name, out JsonElement value) && value.TryGetInt32(out int result) ? result : 0;
}
