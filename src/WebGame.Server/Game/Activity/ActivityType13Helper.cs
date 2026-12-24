using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 龙墟探宝：客户端 activityType=13 的抽奖面板（ActivityType13CC / OSATarget13Panel7）。
/// 期次 1643~1645/1674 的原表时间是 2025 年绝对窗口，本地按「系统602已开 + 角色已开服」常开，
/// 与八荒570/火龙系列同一口径（用户已确认不等原服天数）。
/// 抽奖池真值取自 ActTreasureConfig[期次][轮次] 的分档 itemArr：
/// 每档 quality 文案里带百分比（如「极品：5%」），档内等概率 —— 这是配置唯一给出的概率口径，
/// 服务端不另造权重。抽奖消耗取 ActivityType13Config[期次][次数档].cost（1643=秘龙诏令360111×次数）。
/// </summary>
internal static class ActivityType13Helper
{
    /// <summary>本期开放的四个龙墟探宝期次，均来自 ActivityConfig.tableName=龙墟探宝。</summary>
    public static readonly int[] Ids = [1643, 1644, 1645, 1674];

    /// <summary>累计抽数里程碑领奖：客户端 sendGetKpiAward = sendInts(141, actId, index)。</summary>
    public const int MilestoneMsg = 141;

    /// <summary>抽奖结果回包：客户端 regNetMsg(36, postLotteryReward)。</summary>
    public const int RewardMsg = 36;

    /// <summary>秘龙诏令，龙墟探宝抽奖消耗。</summary>
    public const int TokenItemId = 360111;

    /// <summary>
    /// 本地便利：原服秘龙诏令只走直购(514)与必买活动，本地这条链未接，
    /// 若不补来源则面板永远「材料不足」点不动。每天首次打开面板送 10 个，便于验证探宝链路。
    /// 该赠送不是原服配置，接上直购后可把该常量置 0 关闭。
    /// </summary>
    public static readonly int DailyTokenGift = 10;

    /// <summary>按 ActivityConfig.activityType 结构识别，避免手写清单漏期次。</summary>
    /// <param name="config">固定配置。</param><param name="id">活动编号。</param>
    /// <returns>是本批龙墟探宝期次。</returns>
    public static bool IsSupported(GameConfig config, int id) =>
        Ids.Contains(id) && config.Table("ActivityConfig").TryGetProperty(Key(id), out JsonElement entry) &&
        entry.ValueKind == JsonValueKind.Object &&
        entry.TryGetProperty("activityType", out JsonElement type) && type.TryGetInt32(out int value) && value == 13;

    /// <summary>本地只开一期：四个期次同名「龙墟探宝」，同时开放会让活动大厅出现四条一模一样的入口。</summary>
    /// <param name="config">固定配置。</param><returns>当前生效期次，未配置时为0。</returns>
    public static int Active(GameConfig config) =>
        Ids.Where(id => config.Table("ActTreasureConfig").TryGetProperty(Key(id), out _)).DefaultIfEmpty(0).Min();

    /// <summary>系统602已开且角色已进入首日即开放，不看原表 2025 年窗口。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param><param name="id">活动编号。</param>
    /// <returns>当前可读可抽。</returns>
    public static bool IsOpen(RoleInfo role, GameConfig config, int id)
    {
        if (!IsSupported(config, id) || role.PersonalOpenDay < 1 || id != Active(config))
            return false;
        JsonElement entry = config.Table("ActivityConfig").GetProperty(Key(id));
        return !entry.TryGetProperty("openLevel", out JsonElement system) ||
            role.Game.OpenSystems.Contains(system.GetInt32());
    }

    /// <summary>常开窗口：个人开服时刻起，不再因原表过期消失。</summary>
    /// <param name="role">角色事实。</param><returns>起止 Unix 秒。</returns>
    public static (int Start, int End) Times(RoleInfo role) =>
        (checked((int)role.PersonalOpenTime.ToUnixTimeSeconds()), int.MaxValue);

    /// <summary>已抽次数键。</summary>
    /// <param name="id">活动编号。</param><returns>稳定计数键。</returns>
    private static string CountKey(int id) => $"t13:{id}:count";

    /// <summary>累计抽数，同时是大奖池轮次内进度与里程碑判定依据。</summary>
    /// <param name="role">角色。</param><param name="id">活动编号。</param><returns>累计抽奖次数。</returns>
    public static int DrawCount(RoleInfo role, int id) => role.Game.Counters.GetValueOrDefault(CountKey(id));

    /// <summary>活动编号转配置键。</summary>
    /// <param name="id">活动编号。</param><returns>不变文化键。</returns>
    private static string Key(int id) => id.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// 编码 25/7 正文，顺序对齐客户端 ActivityType13Data.init：
    /// int actDoCount, int bigAwardCount, int param, int curRound, int curRoundDoCount,
    /// int recordCount, 然后 recordCount×(int 记录号, double 领取位图)。
    /// </summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param><param name="data">已定位到正文起点的写入器。</param>
    public static void WriteState(RoleInfo role, GameConfig config, int id, GameByteWriter data)
    {
        int draws = DrawCount(role, id);
        data.Int(draws);
        data.Int(0);
        data.Int(0);
        data.Int(1);
        data.Int(draws);
        double mask = MilestoneMask(role, config, id);
        data.Int(mask == 0 ? 0 : 1);
        if (mask != 0)
        {
            data.Int(1);
            data.Double(mask);
        }
    }

    /// <summary>每日首次打开面板补发秘龙诏令，返回是否真的发了。</summary>
    /// <param name="role">候选角色（必须在角色事务内调用）。</param><param name="config">固定配置。</param><param name="id">活动编号。</param>
    /// <returns>本日已发放过则为 false。</returns>
    public static bool GrantDailyToken(RoleInfo role, GameConfig config, int id)
    {
        if (DailyTokenGift <= 0)
            return false;
        string key = $"t13:{id}:gift:{DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)):yyyyMMdd}";
        if (role.Game.Counters.GetValueOrDefault(key) > 0)
            return false;
        RewardHelper.Apply(role, config, [new RewardInfo(1, TokenItemId, DailyTokenGift)]);
        role.Game.Counters[key] = 1;
        return true;
    }

    /// <summary>读取该期次某次数档的消耗，count 必须是配置里存在的档位。</summary>
    /// <param name="config">固定配置。</param><param name="id">活动编号。</param><param name="count">1/10/100。</param>
    /// <returns>该档成本。</returns>
    public static RewardInfo[] Cost(GameConfig config, int id, int count)
    {
        JsonElement rounds = config.Table("ActivityType13Config").GetProperty(Key(id));
        if (!rounds.TryGetProperty(count.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            !row.TryGetProperty("cost", out JsonElement cost))
            throw new GameplayException("没有这个抽奖档位。");
        return RewardHelper.Read(cost);
    }

    /// <summary>抽奖池：按配置里的百分比文案分档，档内等概率，返回本次各次结果。</summary>
    /// <param name="config">固定配置。</param><param name="id">活动编号。</param><param name="count">抽取次数。</param>
    /// <returns>逐次奖励，长度等于 count。</returns>
    public static RewardInfo[] Roll(GameConfig config, int id, int count)
    {
        if (!config.Table("ActTreasureConfig").TryGetProperty(Key(id), out JsonElement rounds) ||
            !rounds.TryGetProperty("1", out JsonElement pool))
            throw new GameplayException("该期龙墟探宝没有奖池配置。");
        (RewardInfo Item, int Weight)[] groups = pool.EnumerateObject()
            .OrderBy(pair => pair.Value.GetProperty("index").GetInt32())
            .Select(pair => (
                Items: pair.Value.GetProperty("itemArr").EnumerateArray().Select(item =>
                    new RewardInfo(item.GetProperty("type").GetInt32(), item.GetProperty("id").GetInt32(),
                        item.GetProperty("count").GetInt64())).ToArray(),
                Weight: QualityWeight(pair.Value)))
            .Where(group => group.Items.Length > 0 && group.Weight > 0)
            .SelectMany(group => group.Items.Select(item => (Item: item, group.Weight)))
            .ToArray();
        if (groups.Length == 0)
            throw new GameplayException("该期龙墟探宝奖池为空。");
        int total = groups.Sum(group => group.Weight);
        RewardInfo[] result = new RewardInfo[count];
        for (int index = 0; index < count; index++)
        {
            int dice = Random.Shared.Next(total);
            int acc = 0;
            foreach ((RewardInfo item, int weight) in groups)
            {
                acc += weight;
                if (dice < acc)
                {
                    result[index] = item;
                    break;
                }
            }
        }
        return result;
    }

    /// <summary>把「极品：5%」这类 quality 文案转权重，缺省按 1 处理。</summary>
    /// <param name="row">奖池档位配置。</param><param name="returns">百分比权重。</param>
    private static int QualityWeight(JsonElement row)
    {
        if (!row.TryGetProperty("quality", out JsonElement quality) || quality.ValueKind != JsonValueKind.String)
            return 1;
        string text = quality.GetString() ?? string.Empty;
        int percent = text.IndexOf('%');
        if (percent <= 0)
            return 1;
        int start = percent - 1;
        while (start >= 0 && char.IsDigit(text[start]))
            start--;
        return int.TryParse(text.AsSpan(start + 1, percent - start - 1), out int weight) && weight > 0 ? weight : 1;
    }

    /// <summary>累计抽数里程碑：读取 13_5 配置的档位奖励与门槛。</summary>
    /// <param name="config">固定配置。</param><param name="id">活动编号。</param><param name="index">档位号。</param>
    /// <returns>门槛与奖励；档位不存在时门槛为 -1。</returns>
    public static (int Need, RewardInfo[] Rewards) Milestone(GameConfig config, int id, int index)
    {
        if (!config.Table("ActivityType13_5Config").TryGetProperty(Key(id), out JsonElement rows) ||
            !rows.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row))
            return (-1, []);
        return (row.GetProperty("meet").GetInt32(), RewardHelper.Read(row.GetProperty("rewards")));
    }

    /// <summary>里程碑领取位：第 n 档对应第 n-1 位，落在 double 位图里的 1 号记录。</summary>
    /// <param name="role">角色。</param><param name="config">固定配置。</param><param name="id">活动编号。</param>
    /// <returns>已领档位的位图。</returns>
    private static double MilestoneMask(RoleInfo role, GameConfig config, int id)
    {
        if (!config.Table("ActivityType13_5Config").TryGetProperty(Key(id), out JsonElement rows))
            return 0;
        double mask = 0;
        foreach (JsonProperty row in rows.EnumerateObject())
        {
            int index = row.Value.GetProperty("idx").GetInt32();
            if (index is < 1 or > 53 || !role.Game.Activities.Claimed.Contains(ActivityHelper.Key(id, index)))
                continue;
            mask += Math.Pow(2, index - 1);
        }
        return mask;
    }

    /// <summary>校验并发放累计抽数里程碑奖励。</summary>
    /// <param name="role">候选角色（角色事务内）。</param><param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param><param name="index">档位号。</param>
    public static void ClaimMilestone(RoleInfo role, GameConfig config, int id, int index)
    {
        (int need, RewardInfo[] rewards) = Milestone(config, id, index);
        if (need < 0)
            throw new GameplayException("这一档累计奖励不存在。");
        if (DrawCount(role, id) < need)
            throw new GameplayException("累计抽取次数不够，还不能领这一档。");
        if (role.Game.Activities.Claimed.Contains(ActivityHelper.Key(id, index)))
            throw new GameplayException("这一档累计奖励已经领过了。");
        if (rewards.Length > 0)
            RewardHelper.Apply(role, config, rewards);
        role.Game.Activities.Claimed.Add(ActivityHelper.Key(id, index));
    }

    /// <summary>抽奖：扣该档成本、按奖池抽 count 次、发奖并累计次数。</summary>
    /// <param name="role">候选角色（角色事务内）。</param><param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param><param name="count">抽取次数。</param>
    /// <returns>本次获得的全部奖励，按抽取顺序。</returns>
    public static RewardInfo[] Draw(RoleInfo role, GameConfig config, int id, int count)
    {
        if (count <= 0)
            throw new GameplayException("抽奖次数无效。");
        RewardInfo[] cost = Cost(config, id, count);
        RewardInfo[] rewards = Roll(config, id, count);
        if (cost.Length > 0)
            RewardHelper.Consume(role, config, cost);
        RewardHelper.Apply(role, config, rewards);
        role.Game.Counters[CountKey(id)] = DrawCount(role, id) + count;
        return rewards;
    }
}
