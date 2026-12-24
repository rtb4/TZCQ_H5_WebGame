using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>冠名活动（开服活动分类101，活动号10/17 type31）：真充档位、免费开启奖励、冠名提交与排行。</summary>
internal static class ChampionNamingHelper
{
    /// <summary>按个人开服天数切换的两个冠名活动号。</summary>
    public static bool IsSupported(int id) => id is 10 or 17;

    /// <summary>判断当前活动是否已超过结束时间。</summary>
    /// <param name="role">角色。</param><param name="config">固定配置。</param><param name="id">活动号。</param>
    /// <returns>已结束为true。</returns>
    public static bool IsOver(RoleInfo role, GameConfig config, int id)
    {
        (_, int end) = ActivityHelper.Times(role, config, id);
        return DateTimeOffset.UtcNow.ToUnixTimeSeconds() >= end;
    }

    /// <summary>读取累计真实充值（千分之一元单位）。</summary>
    /// <param name="role">角色。</param>
    /// <returns>累计真实充值。</returns>
    public static long RealRecharge(RoleInfo role) =>
        checked(role.Game.Recharge.TotalItemAmount + role.Game.Recharge.TotalCardAmount);

    /// <summary>读取累计真充分量（协议int范围）。</summary>
    /// <param name="role">角色。</param>
    /// <returns>协议充值值。</returns>
    public static int RechargeInt(RoleInfo role) =>
        (int)Math.Min(int.MaxValue, Math.Max(0, RealRecharge(role)));

    /// <summary>读取活动配置最高档位充值门槛，作为本地冠名权（榜一大哥）门槛。</summary>
    /// <param name="config">固定配置。</param><param name="id">活动号。</param>
    /// <returns>最高档位门槛。</returns>
    private static long OwnerThreshold(GameConfig config, int id)
    {
        long max = 0;
        foreach (JsonProperty pair in config.Table("ActivityType31Config")
                     .GetProperty(id.ToString(CultureInfo.InvariantCulture)).EnumerateObject())
            if (pair.Value.ValueKind == JsonValueKind.Object &&
                pair.Value.TryGetProperty("recharge", out JsonElement value))
                max = Math.Max(max, value.GetInt64());
        return max;
    }

    /// <summary>判断角色是否达到本地榜一大哥门槛（单人服按最高档位真充）。</summary>
    /// <param name="role">角色。</param><param name="config">固定配置。</param><param name="id">活动号。</param>
    /// <returns>拥有冠名权为true。</returns>
    public static bool IsOwner(RoleInfo role, GameConfig config, int id) =>
        OwnerThreshold(config, id) > 0 && RealRecharge(role) >= OwnerThreshold(config, id);

    /// <summary>读取已领取档位位图（bit0=档1，bit1=档2）。</summary>
    /// <param name="role">角色。</param><param name="id">活动号。</param>
    /// <returns>领取位图。</returns>
    public static int RewardState(RoleInfo role, int id) => role.Game.Counters.GetValueOrDefault(RewardKey(id));

    /// <summary>读取免费开启奖励是否已领取。</summary>
    /// <param name="role">角色。</param><param name="id">活动号。</param>
    /// <returns>已领取为true。</returns>
    public static bool FreeClaimed(RoleInfo role, int id) => role.Game.Counters.GetValueOrDefault(FreeKey(id)) != 0;

    /// <summary>读取已提交的区服冠名文本，未提交时返回空串。</summary>
    /// <param name="role">角色。</param><param name="id">活动号。</param>
    /// <returns>已提交冠名文本。</returns>
    public static string SubmittedText(RoleInfo role, int id)
    {
        string prefix = TextKey(id);
        foreach (string claim in role.Game.Claims)
            if (claim.StartsWith(prefix, StringComparison.Ordinal))
                return claim[prefix.Length..];
        return "";
    }

    /// <summary>编码S25/7 type31状态：活动真充、档位位图、免费奖励标志与冠名提交状态。</summary>
    /// <param name="writer">S25/7负载写入器。</param><param name="role">角色状态。</param><param name="id">活动号。</param>
    public static void WriteState(GameByteWriter writer, RoleInfo role, int id)
    {
        writer.Int(RechargeInt(role));
        writer.Int(RewardState(role, id));
        writer.Int(FreeClaimed(role, id) ? 1 : 0);
        writer.String(SubmittedText(role, id));
    }

    /// <summary>领取活动免费开启奖励（C25/108）。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param><param name="id">活动号。</param>
    public static void ClaimFreeReward(RoleInfo role, GameConfig config, int id)
    {
        if (!ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("冠名活动尚未开放。");
        if (IsOver(role, config, id))
            throw new GameplayException("冠名活动已结束，不能领取开启奖励。");
        if (FreeClaimed(role, id))
            throw new GameplayException("冠名活动开启奖励已经领取。");
        JsonElement first = config.Table("ActivityType31Config").GetProperty(id.ToString(CultureInfo.InvariantCulture))
            .GetProperty("1");
        if (!first.TryGetProperty("openReward", out JsonElement openReward) ||
            openReward.ValueKind != JsonValueKind.Array || openReward.GetArrayLength() == 0)
            throw new GameplayException("该冠名活动没有开启奖励。");
        RewardHelper.Apply(role, config, RewardHelper.Read(openReward));
        role.Game.Counters[FreeKey(id)] = 1;
    }

    /// <summary>领取冠名活动档位奖励（C25/2 type31默认短整型档位）。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    /// <param name="id">活动号。</param><param name="index">档位编号。</param>
    public static void ClaimTarget(RoleInfo role, GameConfig config, int id, int index)
    {
        if (!ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("冠名活动尚未开放。");
        if (index <= 0 ||
            !config.Table("ActivityType31Config").GetProperty(id.ToString(CultureInfo.InvariantCulture))
                .TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object)
            throw new GameplayException("冠名活动档位不存在。");
        int bit = 1 << (index - 1);
        if ((RewardState(role, id) & bit) != 0)
            throw new GameplayException("冠名活动该档位奖励已经领取。");
        if (RealRecharge(role) < row.GetProperty("recharge").GetInt64())
            throw new GameplayException("活动期间真实充值未达到领取条件。");
        bool isEnd = row.TryGetProperty("isEnd", out JsonElement endValue) &&
            endValue.ValueKind == JsonValueKind.Number && endValue.GetInt32() != 0;
        if (isEnd && !IsOver(role, config, id))
            throw new GameplayException("该冠名奖励需要活动结束后领取。");
        if (index != 1 && !IsOwner(role, config, id))
            throw new GameplayException("尚未获得本服冠名资格。");
        RewardHelper.Apply(role, config, RewardHelper.Read(row.GetProperty("rewards")));
        role.Game.Counters[RewardKey(id)] = RewardState(role, id) | bit;
    }

    /// <summary>提交榜一大哥的区服冠名文本（C25/106，一次性）。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    /// <param name="id">活动号。</param><param name="text">提交的冠名文本。</param>
    public static void SubmitNaming(RoleInfo role, GameConfig config, int id, string text)
    {
        if (!ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("冠名活动尚未开放。");
        if (!IsOver(role, config, id))
            throw new GameplayException("冠名活动结束后才可修改区服名称。");
        if (!IsOwner(role, config, id))
            throw new GameplayException("只有榜一大哥可以获得本服冠名权。");
        if (SubmittedText(role, id).Length > 0)
            throw new GameplayException("本服冠名已提交，不能重复修改。");
        string value = (text ?? "").Trim();
        if (value.Length is < 1 or > 12 || value.Any(char.IsControl) ||
            value.IndexOfAny(['|', '<', '>', '\r', '\n']) >= 0)
            throw new GameplayException("冠名文本须为 1 至 12 个普通字符。");
        role.Game.Claims.Add(TextKey(id) + value);
    }

    /// <summary>编码S25/105当前冠名信息：活动号、榜一角色ID与冠名文本。</summary>
    /// <param name="writer">响应写入器。</param><param name="role">角色状态。</param>
    /// <param name="config">固定配置。</param><param name="id">活动号。</param>
    public static void WriteFirstData(GameByteWriter writer, RoleInfo role, GameConfig config, int id)
    {
        writer.Int(id);
        writer.Double(IsOwner(role, config, id) ? role.ActorId : 0);
        writer.String(SubmittedText(role, id));
    }

    /// <summary>编码S25/139真实充值排行榜：本地单人按自身充值生成一条或空榜。</summary>
    /// <param name="writer">响应写入器。</param><param name="role">角色状态。</param>
    /// <param name="config">固定配置。</param><param name="id">活动号。</param>
    public static void WriteRankList(GameByteWriter writer, RoleInfo role, GameConfig config, int id)
    {
        if (RealRecharge(role) <= 0)
        {
            writer.Int(0);
            return;
        }
        // 行结构：rank int, actorId double, name string, recharge int, sId int。
        writer.Int(1);
        writer.Int(1);
        writer.Double(role.ActorId);
        writer.String(role.Name);
        writer.Int(RechargeInt(role));
        writer.Int(role.ServerId);
    }

    private static string RewardKey(int id) => $"act{id}:reward";
    private static string FreeKey(int id) => $"act{id}:free";
    private static string TextKey(int id) => $"champion:{id}:name:";
}
