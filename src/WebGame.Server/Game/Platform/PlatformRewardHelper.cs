using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>本服平台奖励保留10000级灵符与元宝两项、300级礼包一项，并新增2000级灵符与元宝两项。</summary>
internal static class PlatformRewardHelper
{
    /// <summary>五项本地奖励目录，货币编号沿用MoneyConfig的1元宝、33灵符，绑定黄金为物品270092。</summary>
    private static readonly JsonElement LocalEntries = CreateLocalEntries();

    /// <summary>返回固定的五项目录，不再读取并校验客户端原211项平台配置。</summary>
    /// <param name="config">固定客户端配置，保留签名以兼容现有调用点。</param><returns>五项本地奖励目录。</returns>
    public static JsonElement Entries(GameConfig config) => LocalEntries;

    /// <summary>构造五项本地平台奖励，各可领取一次。</summary>
    /// <returns>克隆后的独立配置元素。</returns>
    private static JsonElement CreateLocalEntries()
    {
        using JsonDocument document = JsonDocument.Parse("""
            {
              "1": {"id":1,"type":1,"count":1,"level":10000,"rewards":[{"id":33,"type":0,"count":100000000}]},
              "2": {"id":2,"type":1,"count":1,"level":10000,"rewards":[{"id":1,"type":0,"count":5000000000}]},
              "3": {"id":3,"type":1,"count":1,"level":300,"rewards":[{"id":33,"type":0,"count":1000000},{"id":1,"type":0,"count":100000000},{"id":270092,"type":1,"count":1000}]},
              "4": {"id":4,"type":1,"count":1,"level":2000,"rewards":[{"id":33,"type":0,"count":50000000}]},
              "5": {"id":5,"type":1,"count":1,"level":2000,"rewards":[{"id":1,"type":0,"count":2000000000}]}
            }
            """);
        return document.RootElement.Clone();
    }

    /// <summary>读取当前领取次数；周期切换只重置周期奖励，不影响一次性奖励。</summary>
    /// <param name="role">候选或已发布角色。</param><param name="config">固定奖励配置。</param>
    /// <param name="id">平台奖励编号。</param><returns>当前周期领取次数。</returns>
    public static int Count(RoleInfo role, GameConfig config, int id)
    {
        if (!role.Game.PlatformRewards.Claims.TryGetValue(id, out PlatformRewardClaimInfo? claim)) return 0;
        int period = Period(config, id);
        return period == claim.Period ? claim.Count : 0;
    }

    /// <summary>在候选快照中验证并领取单项奖励，次数、奖励和领取事实由外层同次保存。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定游戏配置。</param>
    /// <param name="id">客户端请求的配置编号。</param><param name="parameters">原生可选double参数。</param>
    /// <returns>领取成功的配置编号。</returns>
    public static int Claim(RoleInfo role, GameConfig config, int id, IReadOnlyList<double> parameters)
    {
        JsonElement entries = Entries(config);
        if (id is < 1 or > 211 || !entries.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out JsonElement entry))
            throw new GameplayException("平台奖励编号无效。");
        // 300级礼包、2000级奖励与10000级奖励共用同一领取流程，仅等级门槛不同。
        int requiredLevel = entry.TryGetProperty("level", out JsonElement level) ? level.GetInt32() : 10000;
        if (ExpHelper.DisplayLevel(role) < requiredLevel)
            throw new GameplayException($"平台奖励需达到{requiredLevel}显示级后领取。");

        int maximum = entry.GetProperty("count").GetInt32();
        int period = Period(config, id);
        int used = role.Game.PlatformRewards.Claims.TryGetValue(id, out PlatformRewardClaimInfo? existing) &&
            existing.Period == period ? existing.Count : 0;
        if (maximum <= 0 || used >= maximum)
            throw new GameplayException("该平台奖励本周期不可领取或次数已用完。");

        // 同步保存客户端所带业务参数；不把客户端时间当作资格或周期依据。
        double parameter = parameters.Count == 0 ? 0 : parameters[0];
        JsonElement rewards = entry.TryGetProperty("rewards2", out JsonElement dayRewards)
            ? SelectDayRewards(role, dayRewards)
            : entry.GetProperty("rewards");
        // 与固定客户端的filterAwardByJobAndSex保持一致，不把职业书发给其他职业。
        RewardInfo[] filtered = SponsorHelper.FilterRewards(role, rewards);
        if (filtered.Length == 0)
            throw new GameplayException("该平台奖励没有可领取内容。");

        RewardHelper.Apply(role, config, filtered);
        role.Game.PlatformRewards.Claims[id] = new PlatformRewardClaimInfo
        {
            Count = checked(used + 1),
            Period = period,
            // 每日登录奖励用参数表示客户端校验日；本服以服务器UTC秒设置，忽略伪造输入。
            Param = id == 206 ? DateTimeOffset.UtcNow.ToUnixTimeSeconds() : parameter
        };
        return id;
    }

    /// <summary>根据个人开服日选择配置中匹配的奖励档，无匹配时沿用客户端末档回退。</summary>
    /// <param name="role">角色及个人开服日。</param><param name="ranges">奖励日范围配置。</param>
    /// <returns>该日奖励明细。</returns>
    private static JsonElement SelectDayRewards(RoleInfo role, JsonElement ranges)
    {
        JsonElement fallback = ranges[ranges.GetArrayLength() - 1].GetProperty("rewards");
        foreach (JsonElement range in ranges.EnumerateArray())
        {
            JsonElement day = range.GetProperty("day");
            if (role.PersonalOpenDay >= day[0].GetInt32() && role.PersonalOpenDay <= day[1].GetInt32())
                return range.GetProperty("rewards");
        }
        return fallback;
    }

    /// <summary>映射已经由客户端明示的每日、每周、每月奖励周期。</summary>
    /// <param name="config">固定配置。</param><param name="id">平台奖励编号。</param>
    /// <returns>当前UTC+8周期号；非周期奖励固定为零。</returns>
    private static int Period(GameConfig config, int id)
    {
        DateTime local = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).Date;
        // 固定PfActSystemType和XunLeiCC.getLoginArr明确这些编号为每日登录礼包。
        if (id is 30 or 31 or 32 or 33 or 70 or 71 or 72 or 206)
            return checked(local.Year * 10000 + local.Month * 100 + local.Day);
        // 仅固定客户端雷电/月卡面板实际使用的四项配置按周/月重领；type本身是展示分类，不能作为周期依据。
        if (id is 17 or 123)
        {
            int weekYear = ISOWeek.GetYear(local);
            return checked((weekYear * 100) + ISOWeek.GetWeekOfYear(local));
        }
        return id is 18 or 124 ? checked(local.Year * 100 + local.Month) : 0;
    }
}
