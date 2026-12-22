using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 充值排行(type67)：本期累计充值、榜单分配以及期次结束后的邮件补发。
/// 客户端 ActivityType67CC 用25/129请求榜单，榜单本身由 ActivityType67Config 的 rank 行决定，
/// 服务端只提供名次、充值额度、角色id与名字；奖励无领取协议，按邮件投递。
/// </summary>
internal static class ActivityType67Helper
{
    /// <summary>客户端 ActivityType67CC 与 ActType67Win 识别的活动类型号。</summary>
    internal const int ClientActivityType = 67;

    /// <summary>充值累计的内部口径：1元=1000元宝，与 RechargeInfo 的元宝账本一致。</summary>
    private const int YuanScale = 1000;

    /// <summary>本期结算领取位的保存前缀。</summary>
    private const string SettlePrefix = "type67:";

    /// <summary>识别配置里属于充值排行的活动号（162/355/363 等）。</summary>
    /// <param name="config">固定活动配置。</param>
    /// <param name="id">活动号。</param>
    /// <returns>ActivityConfig 明确标注 activityType=67 时为true。</returns>
    /// <remarks>
    /// 必须走 GameConfig 的主键索引：ActivityConfig 根对象有 2546 条，裸 TryGetProperty 是线性扫描。
    /// 每次击杀的活动差分会对两百多个候选活动逐个问「是不是type67」，退回线性扫描时
    /// 单次通知耗时会到 80ms 以上（2026-12-22 实测「通知耗时 ActivityChanges」5309 次平均 84ms）。
    /// </remarks>
    internal static bool IsType67(GameConfig config, int id) =>
        id > 0 && config.TryEntry("ActivityConfig", id, out JsonElement entry) && IsType67Entry(entry);

    /// <summary>已是条目的对象时直接判类型，避免 Ids 再按主键回查整张表。</summary>
    /// <param name="entry">ActivityConfig 的单条配置对象。</param>
    /// <returns>标注 activityType=67 时为true。</returns>
    private static bool IsType67Entry(JsonElement entry) =>
        entry.ValueKind == JsonValueKind.Object &&
        entry.TryGetProperty("activityType", out JsonElement type) && type.TryInt32(out int value) &&
        value == ClientActivityType;

    /// <summary>枚举全部充值排行活动号，用于列表候选与期内累计。</summary>
    /// <param name="config">固定活动配置。</param>
    /// <returns>升序活动号。</returns>
    internal static int[] Ids(GameConfig config)
    {
        List<int> ids = [];
        foreach (JsonProperty property in config.Table("ActivityConfig").EnumerateObject())
        {
            if (!int.TryParse(property.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int id) || id <= 0)
                continue;
            // 旧写法对每条再按 id 回查整张表，2546 条就是 2546 次线性扫描（约320万次比较）。
            if (IsType67Entry(property.Value))
                ids.Add(id);
        }
        ids.Sort();
        return ids.ToArray();
    }

    /// <summary>按本服开服日历判断某一期是否正在进行；只支持已适配的 timeType0 日程。</summary>
    /// <remarks>
    /// 充值排行是全服比充值额的榜单，起止时间必须全服统一，不能用角色各自建角日；
    /// 用个人日历会出现“同一期每人不同时段”，名次没有可比性。
    /// </remarks>
    /// <param name="role">角色。</param><param name="config">固定配置。</param><param name="id">活动号。</param>
    /// <returns>当前处于该期时间窗内。</returns>
    internal static bool IsOpen(RoleInfo role, GameConfig config, int id)
    {
        if (!IsType67(config, id) || role.PersonalOpenDay < 1)
            return false;
        JsonElement entry = config.Table("ActivityConfig").GetProperty(Id(id));
        if (entry.TryGetProperty("timeType", out JsonElement timeType) && timeType.GetInt32() != 0)
            return false;
        if (entry.TryGetProperty("openLevel", out JsonElement system) &&
            !role.Game.OpenSystems.Contains(system.GetInt32()))
            return false;
        (int start, int end) = Times(config, id);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return now >= start && now < end;
    }

    /// <summary>按本服开服日零点解析该期起止Unix秒，与配置里的“日-时:分”完全对应。</summary>
    /// <param name="config">固定活动配置。</param><param name="id">活动号。</param>
    /// <returns>本期起止Unix秒。</returns>
    internal static (int Start, int End) Times(GameConfig config, int id)
    {
        JsonElement entry = config.Table("ActivityConfig").GetProperty(Id(id));
        if (entry.TryGetProperty("timeType", out JsonElement timeType) && timeType.GetInt32() != 0)
            throw new InvalidDataException("充值排行存在未适配的时间类型。");
        DateTimeOffset origin = new(config.ServerOpenTime.ToOffset(TimeSpan.FromHours(8)).Date,
            TimeSpan.FromHours(8));
        return (ReadTime(origin, entry.GetProperty("startTime").GetString()!),
            ReadTime(origin, entry.GetProperty("endTime").GetString()!));
    }

    /// <summary>严格解析已确认的日-时:分字符串，日从开服日零点起算。</summary>
    /// <param name="origin">开服日零点。</param><param name="text">配置时间。</param>
    /// <returns>可编码的Unix秒。</returns>
    private static int ReadTime(DateTimeOffset origin, string text)
    {
        string[] values = text.Split(['-', ':']);
        if (values.Length != 3 || !int.TryParse(values[0], NumberStyles.None, CultureInfo.InvariantCulture, out int day) ||
            !int.TryParse(values[1], NumberStyles.None, CultureInfo.InvariantCulture, out int hour) ||
            !int.TryParse(values[2], NumberStyles.None, CultureInfo.InvariantCulture, out int minute) ||
            day < 0 || hour is < 0 or > 23 || minute is < 0 or > 59)
            throw new InvalidDataException("充值排行活动起止时间格式无效。");
        return checked((int)origin.AddDays(day).AddHours(hour).AddMinutes(minute).ToUnixTimeSeconds());
    }

    /// <summary>把一笔已确认的充值额度累加到当前正在进行的每一个充值排行期次。</summary>
    /// <param name="role">本次充值所在的独立候选。</param>
    /// <param name="config">固定配置。</param>
    /// <param name="gain">本次充值额度（元宝，元的千倍）。</param>
    internal static void Accrue(RoleInfo role, GameConfig config, long gain)
    {
        if (gain <= 0)
            return;
        foreach (int id in Ids(config))
        {
            if (!IsOpen(role, config, id))
                continue;
            Dictionary<int, long> periods = role.Game.Recharge.PeriodRecharge;
            long previous = periods.GetValueOrDefault(id);
            if (gain > BagHelper.MaximumExactInteger - previous)
                throw new GameplayException("充值排行本期累计超出协议范围。");
            periods[id] = previous + gain;
        }
    }

    /// <summary>读取角色某一期的累计充值额度（元宝）。</summary>
    /// <param name="role">角色或候选。</param><param name="id">活动号。</param>
    /// <returns>本期累计，未参与为零。</returns>
    internal static long Amount(RoleInfo role, int id) =>
        role.Game.Recharge.PeriodRecharge.GetValueOrDefault(id);

    /// <summary>按充值额度从高到低分配配置名次；未达该名次额度门槛时让该名次空缺。</summary>
    /// <param name="roles">含离线角色的全量角色。</param>
    /// <param name="config">固定配置。</param><param name="id">活动号。</param>
    /// <returns>名次、角色与本期额度，名次取自配置的 rank 字段。</returns>
    internal static (RoleInfo Role, int Rank, long Amount)[] BuildRank(
        IEnumerable<RoleInfo> roles, GameConfig config, int id)
    {
        JsonElement[] rows = Rows(config, id);
        var candidates = roles
            .Select(role => (Role: role, Amount: Amount(role, id)))
            .Where(entry => entry.Amount > 0)
            .OrderByDescending(entry => entry.Amount)
            .ThenBy(entry => entry.Role.ActorId);
        List<(RoleInfo Role, int Rank, long Amount)> result = [];
        int slot = 0;
        foreach (var candidate in candidates)
        {
            // 与龙宫排行同口径：额度不够当前名次门槛就顺延到下一个还能拿到的名次，不占位。
            while (slot < rows.Length &&
                   Yuan(candidate.Amount) < rows[slot].GetProperty("totalRecharge").GetInt64())
                slot++;
            if (slot == rows.Length)
                break;
            result.Add((candidate.Role, rows[slot].GetProperty("rank").GetInt32(), candidate.Amount));
            slot++;
        }
        return result.ToArray();
    }

    /// <summary>编码固定S25/129正文，字段次序取自 ActivityType67CC.postActivityType67Pro。</summary>
    /// <param name="writer">目标正文。</param>
    /// <param name="rows">按名次排好的榜单。</param>
    /// <param name="self">请求角色。</param>
    /// <param name="id">活动号。</param>
    internal static void WriteResponse(GameByteWriter writer,
        (RoleInfo Role, int Rank, long Amount)[] rows, RoleInfo self, int id)
    {
        writer.Int(id);
        writer.Int(rows.Length);
        foreach ((RoleInfo role, int rank, long amount) in rows)
        {
            writer.Int(rank);
            // 客户端排行榜行显示 allRecharge（“$$元”），realRecharge留同值供并列详情读取。
            writer.Int(Yuan(amount));
            writer.Int(Yuan(amount));
            writer.Double(role.ActorId);
            writer.String(role.Name);
        }
        writer.Int(Yuan(Amount(self, id)));
        writer.Int(rows.FirstOrDefault(row => row.Role.ActorId == self.ActorId).Rank);
    }

    /// <summary>列出本角色已结束但尚未发奖的期次，按活动号升序。</summary>
    /// <param name="role">权威角色快照。</param><param name="config">固定配置。</param>
    /// <returns>待结算活动号。</returns>
    internal static int[] PendingIds(RoleInfo role, GameConfig config)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        List<int> pending = [];
        foreach (int id in Ids(config))
        {
            // 本期没有任何充值就没有名次，不必占一条结算记录。
            if (Amount(role, id) <= 0 || role.Game.Claims.Contains(SettleKey(id)))
                continue;
            (_, int end) = Times(config, id);
            if (end <= now)
                pending.Add(id);
        }
        return pending.ToArray();
    }

    /// <summary>发放已结束期次的名次奖励；无领取协议，按系统邮件投递并记录结算位。</summary>
    /// <param name="role">独立角色候选。</param>
    /// <param name="config">真实奖励配置。</param>
    /// <param name="id">已结束的活动号。</param>
    /// <param name="rows">包含离线角色的该期完整排名。</param>
    internal static void Settle(RoleInfo role, GameConfig config, int id,
        (RoleInfo Role, int Rank, long Amount)[] rows)
    {
        (_, int end) = Times(config, id);
        if (end > DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            throw new GameplayException("该期充值排行尚未结束。");
        string claim = SettleKey(id);
        if (role.Game.Claims.Contains(claim))
            return;
        var own = rows.FirstOrDefault(row => row.Role.ActorId == role.ActorId);
        if (own.Rank > 0)
        {
            JsonElement rule = config.Table("ActivityType67Config").GetProperty(Id(id))
                .GetProperty(own.Rank.ToString(CultureInfo.InvariantCulture));
            RewardInfo[] rewards = RewardHelper.Read(rule.GetProperty("rewards"));
            // 排行在登录/跨日后台结算，玩家当时背包可能已满；使用系统邮件保证只发一次且可溢出。
            MailHelper.Add(role, config, claim + ":mail", "充值排行奖励",
                $"充值排行第{own.Rank}名奖励", rewards);
        }
        role.Game.Claims.Add(claim);
    }

    /// <summary>该期的配置名次行，按 rank 升序。</summary>
    /// <param name="config">固定配置。</param><param name="id">活动号。</param>
    /// <returns>名次行数组。</returns>
    private static JsonElement[] Rows(GameConfig config, int id) =>
        config.Table("ActivityType67Config").GetProperty(Id(id)).EnumerateObject()
            .Select(property => property.Value)
            .OrderBy(rule => rule.GetProperty("rank").GetInt32())
            .ToArray();

    /// <summary>元宝额度换算为客户端展示与门槛比较用的元。</summary>
    /// <param name="amount">元宝额度。</param>
    /// <returns>整数元。</returns>
    private static int Yuan(long amount) => checked((int)(amount / YuanScale));

    /// <summary>该期的结算领取位键。</summary>
    /// <param name="id">活动号。</param>
    /// <returns>Claims 键。</returns>
    private static string SettleKey(int id) => SettlePrefix + id;

    /// <summary>配置表查询用的活动号文本。</summary>
    /// <param name="id">活动号。</param>
    /// <returns>表内键。</returns>
    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);
}
