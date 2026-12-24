using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>皇图霸业赛季神威战令（ImperiumBattlePass）：赛季/轮次初始化、经验升级与免费奖励领取。</summary>
internal static class ImperiumBattlePassHelper
{
    /// <summary>客户端 SystemType.Imperial 与 PackageID.Imperial 对应的系统号。</summary>
    public const int SystemId = 147;

    /// <summary>神威战令所在客户端 PackageID.Task 系统号。</summary>
    public const int TaskSystem = 9;

    /// <summary>S9/86 状态下发消息号（s2cImperiumBattlePassInfo）。</summary>
    public const int StatusMessage = 86;

    /// <summary>C9/87 领取请求消息号（c2sImperiumBattlePassReward）。</summary>
    public const int ClaimMessage = 87;

    /// <summary>C147/1 基础信息请求消息号（c2sImperiumBaseInfo）。</summary>
    public const int BaseInfoRequestMessage = 1;

    /// <summary>S147/1 基础信息响应消息号（s2cImperiumBaseInfo）。</summary>
    public const int BaseInfoResponseMessage = 1;

    /// <summary>客户端 RechargeType.imperiumBattlePassCC 的固定枚举值，用于高级神威战令直购。</summary>
    public const int AdvancedRechargeType = 40;

    /// <summary>测试用时间覆盖环境变量；正式运行不设置即使用真实 UTC+8 时间。</summary>
    public const string TimeOverrideVariable = "WEBGAME_IMPERIUM_TIME_OVERRIDE";

    /// <summary>150916/150917 自动激活的皇图霸业赛季特权编号（TeQuanConfig 543/544）。</summary>
    public static readonly int[] SeasonPrivilegeIds = [543, 544];

    /// <summary>记录赛季特权归属赛季的 Counters 键前缀，赛季结束或切换时据此清理。</summary>
    public const string SeasonPrivilegeCounterPrefix = "imperium-battle-pass:privilege:";

    /// <summary>赛季结束或切换后未领取战令奖励补发系统邮件的幂等投递键前缀。</summary>
    public const string UnclaimedMailDeliveryPrefix = "imperium-battle-pass-mail:";

    /// <summary>未领取战令奖励补发系统邮件标题。</summary>
    public const string UnclaimedMailTitle = "皇图霸业神威战令未领奖励补发";

    /// <summary>皇图霸业赛季内永久哨兵期限；实际有效性由 Ensure 按赛季归属移除控制。</summary>
    private const double PermanentEndTime = 253402300799;

    private static readonly TimeSpan ChinaOffset = TimeSpan.FromHours(8);

    /// <summary>一个 ImperiumSeasonConfig 绝对时间赛季窗口。</summary>
    public readonly record struct SeasonInfo(int SeasonId, long StartUnix, long EndUnix);

    /// <summary>进程启动时刻（UTC），用于测试覆盖值以 '+' 结尾时按真实流逝时间推进业务时间。</summary>
    private static readonly DateTime FlowStartUtc = DateTime.UtcNow;

    /// <summary>返回真实 UTC+8 时间；测试时允许用环境变量覆盖，不写配置文件。</summary>
    public static DateTimeOffset Now()
    {
        string? value = Environment.GetEnvironmentVariable(TimeOverrideVariable);
        if (!string.IsNullOrWhiteSpace(value))
        {
            string text = value.Trim();
            // 测试可选格式：固定时刻末尾加 '+'（如 2026-12-10T12:00:00+）表示从该时刻起随进程真实运行时间整秒推进，
            // 用于验证 20 秒派兵到达结算等时间相关流程；不带 '+' 保持固定时刻语义。
            bool flow = text.EndsWith('+');
            string parseText = flow ? text[..^1] : text;
            string[] wallFormats = ["yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd HH:mm:ss"];
            if (DateTime.TryParseExact(parseText, wallFormats, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out DateTime wall))
            {
                DateTimeOffset baseTime = new(wall, ChinaOffset);
                if (flow)
                    return baseTime.AddSeconds(Math.Floor((DateTime.UtcNow - FlowStartUtc).TotalSeconds));
                return baseTime;
            }
            string[] offsetFormats = ["yyyy-MM-dd'T'HH:mm:sszzz", "yyyy-MM-dd HH:mm:sszzz"];
            if (DateTimeOffset.TryParseExact(parseText, offsetFormats, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out DateTimeOffset exact))
            {
                DateTimeOffset baseTime = exact.ToOffset(ChinaOffset);
                if (flow)
                    return baseTime.AddSeconds(Math.Floor((DateTime.UtcNow - FlowStartUtc).TotalSeconds));
                return baseTime;
            }
            if (DateTimeOffset.TryParse(parseText, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out DateTimeOffset parsed))
            {
                DateTimeOffset baseTime = parsed.ToOffset(ChinaOffset);
                if (flow)
                    return baseTime.AddSeconds(Math.Floor((DateTime.UtcNow - FlowStartUtc).TotalSeconds));
                return baseTime;
            }
        }
        return DateTimeOffset.UtcNow.ToOffset(ChinaOffset);
    }

    /// <summary>解析 ImperiumSeasonConfig 中的全部赛季窗口并按开始时间排序。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>赛季窗口列表；配置缺失或字段非法时保持空表并由调用方拒绝。</returns>
    public static List<SeasonInfo> Seasons(GameConfig config)
    {
        List<SeasonInfo> result = [];
        JsonElement table = config.Table("ImperiumSeasonConfig");
        foreach (JsonProperty pair in table.EnumerateObject())
        {
            JsonElement row = pair.Value;
            if (row.ValueKind != JsonValueKind.Object)
                continue;
            int id = Int(row, "seasonId");
            if (id <= 0 && int.TryParse(pair.Name, out int keyId))
                id = keyId;
            int startYear = Int(row, "startYear"), startMonth = Int(row, "startMonth"),
                startDay = Int(row, "startDay");
            int endYear = row.TryGetProperty("endYear", out _) ? Int(row, "endYear") : startYear;
            int endMonth = row.TryGetProperty("endMonth", out _) ? Int(row, "endMonth") : startMonth;
            int endDay = Int(row, "endDay");
            if (id <= 0 || startYear <= 0 || startMonth is < 1 or > 12 || startDay is < 1 or > 31 ||
                endYear <= 0 || endMonth is < 1 or > 12 || endDay is < 1 or > 31)
                continue;
            if (!TryHour(row, "startHour", out int startHour, out int startMinute) ||
                !TryHour(row, "endHour", out int endHour, out int endMinute))
                continue;
            try
            {
                DateTimeOffset start = new(startYear, startMonth, startDay, startHour, startMinute, 0, ChinaOffset);
                DateTimeOffset end = new(endYear, endMonth, endDay, endHour, endMinute, 0, ChinaOffset);
                if (end <= start)
                    continue;
                result.Add(new SeasonInfo(id, start.ToUnixTimeSeconds(), end.ToUnixTimeSeconds()));
            }
            catch (ArgumentOutOfRangeException)
            {
                // 非法日期配置跳过，不让坏配置建立虚构赛季。
            }
        }
        return result.OrderBy(season => season.StartUnix).ThenBy(season => season.SeasonId).ToList();
    }

    /// <summary>按当前时刻（或测试覆盖时刻）返回进行中的赛季；窗口之外返回 null。</summary>
    public static SeasonInfo? CurrentSeason(GameConfig config)
    {
        long now = Now().ToUnixTimeSeconds();
        foreach (SeasonInfo season in Seasons(config))
            if (now >= season.StartUnix && now < season.EndUnix)
                return season;
        return null;
    }

    /// <summary>判断当前时刻是否处于任一配置的皇图霸业赛季内。</summary>
    public static bool IsSeasonOpen(GameConfig config) => CurrentSeason(config) is not null;

    /// <summary>按赛季编号在配置轮次中循环选择轮次；赛季 1/2 对应配置第 1/2 轮。</summary>
    public static int RoundForSeason(GameConfig config, int seasonId)
    {
        int[] rounds = RoundIds(config);
        if (rounds.Length == 0)
            throw new InvalidDataException("ImperiumBattlePassConfig 轮次配置为空。");
        return rounds[(Math.Max(1, seasonId) - 1) % rounds.Length];
    }

    /// <summary>待补发的旧赛季战令未领取奖励摘要；仅在存在可补发奖励且尚未投递时产生。</summary>
    /// <param name="DeliveryKey">MailHelper.Add 幂等投递键。</param>
    /// <param name="SeasonId">旧战令状态归属的皇图霸业赛季编号。</param>
    /// <param name="Round">旧战令状态对应轮次。</param>
    /// <param name="MailId">ImperiumBattlePassBaseConfig.mail（1460 为 889）。</param>
    /// <param name="Level">旧战令已解锁最高等级。</param>
    /// <param name="MaxLevel">旧轮次配置最高等级。</param>
    /// <param name="Advanced">旧战令是否已购买高级（0/1）。</param>
    /// <param name="Levels">存在未领取奖励的协议等级升序。</param>
    /// <param name="Rewards">合并同类道具后的完整附件列表。</param>
    public readonly record struct UnclaimedMailSummary(string DeliveryKey, int SeasonId, int Round, int MailId,
        int Level, int MaxLevel, int Advanced, int[] Levels, RewardInfo[] Rewards);

    /// <summary>
    /// 读取 ImperiumBattlePassBaseConfig.mail 并在 MailIdConfig 中存在对应模板时返回补发邮件编号；
    /// 配置缺失或模板不存在返回 0（不猜测其他邮件编号）。
    /// </summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>正数邮件编号（1460 为 889）或 0。</returns>
    public static int UnclaimedMailId(GameConfig config)
    {
        int mailId = TryInt(config.Table("ImperiumBattlePassBaseConfig"), "mail");
        if (mailId <= 0)
            return 0;
        return config.Table("MailIdConfig").TryGetProperty(mailId.ToString(CultureInfo.InvariantCulture), out _)
            ? mailId
            : 0;
    }

    /// <summary>
    /// 计算旧赛季战令未领取奖励（只读）：仅当 state.SeasonId&gt;0 且当前赛季不存在或编号不同时生效，
    /// 遍历 1..min(Level,MaxLevel) 收集未领取的 freeAward 与已购高级（Advanced==1）未领取的 advancedAward，
    /// 合并同类道具；已投递（DeliveryKeys 含键）、赛季内、空奖励或 mail 配置无效返回 null。
    /// </summary>
    /// <param name="role">当前或独立候选角色（只读邮箱投递键与战令状态）。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="legacy">指定旧战令状态；null 时读取 role.Game.ImperiumBattlePass。</param>
    /// <returns>可投递摘要或 null。</returns>
    public static UnclaimedMailSummary? PreviewUnclaimed(RoleInfo role, GameConfig config,
        ImperiumBattlePassStateInfo? legacy = null)
    {
        if (role is null || role.ActorId <= 0)
            return null;
        ImperiumBattlePassStateInfo? state = legacy ?? role.Game.ImperiumBattlePass;
        if (state is null || state.SeasonId <= 0)
            return null;
        SeasonInfo? current = CurrentSeason(config);
        if (current is not null && state.SeasonId == current.Value.SeasonId)
            return null;
        int mailId = UnclaimedMailId(config);
        if (mailId <= 0)
            return null;
        // 旧存档轮次优先取 state.Round；缺失或不在当前配置时按赛季编号推导，避免弃用旧奖励。
        JsonElement battlePass = config.Table("ImperiumBattlePassConfig");
        string roundKey = state.Round.ToString(CultureInfo.InvariantCulture);
        if (state.Round <= 0 || !battlePass.TryGetProperty(roundKey, out _))
        {
            roundKey = RoundForSeason(config, state.SeasonId).ToString(CultureInfo.InvariantCulture);
            if (!battlePass.TryGetProperty(roundKey, out _))
                return null;
        }
        int round = int.Parse(roundKey, CultureInfo.InvariantCulture);
        JsonElement rows = battlePass.GetProperty(roundKey);
        int max = MaxLevel(rows);
        if (max <= 0)
            return null;
        int level = Math.Min(Math.Max(state.Level, 1), max);
        string deliveryKey = UnclaimedMailDeliveryPrefix +
            state.SeasonId.ToString(CultureInfo.InvariantCulture) + ":" +
            role.ActorId.ToString(CultureInfo.InvariantCulture);
        if (role.Game.Mail is not null && role.Game.Mail.DeliveryKeys.Contains(deliveryKey))
            return null;
        HashSet<int> freeClaimed = state.FreeClaimed ?? [];
        HashSet<int> advancedClaimed = state.AdvancedClaimed ?? [];
        List<int> levels = [];
        List<RewardInfo> collected = [];
        for (int value = 1; value <= level; value++)
        {
            if (!rows.TryGetProperty(value.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
                row.ValueKind != JsonValueKind.Object)
                continue;
            bool found = false;
            if (!freeClaimed.Contains(value) && row.TryGetProperty("freeAward", out JsonElement free) &&
                free.ValueKind == JsonValueKind.Array && free.GetArrayLength() > 0)
            {
                collected.AddRange(RewardHelper.Read(free));
                found = true;
            }
            if (state.Advanced == 1 && !advancedClaimed.Contains(value) &&
                row.TryGetProperty("advancedAward", out JsonElement advanced) &&
                advanced.ValueKind == JsonValueKind.Array && advanced.GetArrayLength() > 0)
            {
                collected.AddRange(RewardHelper.Read(advanced));
                found = true;
            }
            if (found)
                levels.Add(value);
        }
        if (collected.Count == 0)
            return null;
        // 保持首次出现顺序合并同 Type/Id 道具，数量以 checked 求和防溢出。
        RewardInfo[] merged = collected
            .GroupBy(reward => (reward.Type, reward.Id))
            .Select(group => new RewardInfo(group.Key.Type, group.Key.Id, checked(group.Sum(reward => reward.Count))))
            .ToArray();
        return new UnclaimedMailSummary(deliveryKey, state.SeasonId, round, mailId, level, max,
            state.Advanced, levels.ToArray(), merged);
    }

    /// <summary>
    /// 赛季结束/切换后补发旧赛季未领取战令奖励：按 PreviewUnclaimed 结果以
    /// deliveryKey=imperium-battle-pass-mail:{seasonId}:{actorId} 经 MailHelper.Add 幂等投递系统邮件
    /// （标题 UnclaimedMailTitle，sendTime=旧赛季 EndUnix），附件为合并后的未领取奖励；
    /// 首次新增返回摘要，已投递/无可补发/配置无效返回 null。
    /// </summary>
    /// <param name="role">独立候选角色或已加载角色。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="legacy">指定旧战令状态；null 时读取 role.Game.ImperiumBattlePass。</param>
    /// <returns>本次实际新增的投递摘要或 null。</returns>
    public static UnclaimedMailSummary? DeliverUnclaimed(RoleInfo role, GameConfig config,
        ImperiumBattlePassStateInfo? legacy = null)
    {
        if (PreviewUnclaimed(role, config, legacy) is not { } summary)
            return null;
        long endUnix = Seasons(config).Where(season => season.SeasonId == summary.SeasonId)
            .Select(season => (long?)season.EndUnix).FirstOrDefault() ?? 0;
        string context =
            $"皇图霸业第{summary.SeasonId}赛季神威战令已结束或切换，以下已解锁但未领取的奖励已通过系统邮件补发" +
            $"（邮件配置 ImperiumBattlePassBaseConfig.mail={summary.MailId}）。\n" +
            $"战令轮次：{summary.Round}；战令等级：{summary.Level}/{summary.MaxLevel}；高级战令：{(summary.Advanced == 1 ? "已购买" : "未购买")}；补发等级：{string.Join(",", summary.Levels)}。\n" +
            "赛季内已领取的奖励不会重复补发；请领取附件，物品将直接进入背包。";
        bool added = MailHelper.Add(role, config, summary.DeliveryKey, UnclaimedMailTitle, context,
            summary.Rewards, 0, endUnix > 0 ? endUnix : null);
        return added ? summary : null;
    }

    /// <summary>
    /// 只读判断在线角色是否需要按当前赛季边界刷新皇图霸业状态：147 开放状态与当前赛季不一致，
    /// 或赛季内战令/阵营/兵力的存档赛季未对齐当前赛季（例如在线跨过 12:00 赛季开始或 00:00 赛季结束）。
    /// </summary>
    /// <param name="role">在线角色只读快照。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>存在待刷新状态时为 true。</returns>
    public static bool SeasonRefreshNeeded(RoleInfo role, GameConfig config)
    {
        int activeSeason = CurrentSeason(config)?.SeasonId ?? 0;
        if ((activeSeason > 0) != role.Game.OpenSystems.Contains(SystemId))
            return true;
        if (activeSeason <= 0)
            return false;
        ImperiumBattlePassStateInfo? state = role.Game.ImperiumBattlePass;
        if (state is null || state.SeasonId != activeSeason || state.Round == 0)
            return true;
        (int campSeason, _, _) = ImperiumCampHelper.ReadStored(role);
        (int troopSeason, _, _, _, _, _) = ImperiumTroopsHelper.ReadStored(role);
        return campSeason != activeSeason || troopSeason != activeSeason;
    }

    /// <summary>按真实赛季初始化当前轮次状态；赛季切换时清空上一赛季等级、经验与领取位图。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    /// <returns>当前状态；赛季之外返回已有状态且不创建虚构赛季。</returns>
    public static ImperiumBattlePassStateInfo Ensure(RoleInfo role, GameConfig config)
    {
        ImperiumBattlePassStateInfo state = role.Game.ImperiumBattlePass ??= new ImperiumBattlePassStateInfo();
        SeasonInfo? season = CurrentSeason(config);
        // 赛季结束或切换后旧赛季已解锁未领奖励先按 mail 配置补发邮件（幂等），不阻断初始化与登录；
        // 只读投影使用角色克隆，投递只进入克隆邮箱，真实角色由提交入口（C147/1/C9/87 等）持久化。
        if (state.SeasonId > 0 && (season is null || state.SeasonId != season.Value.SeasonId))
        {
            try
            {
                _ = DeliverUnclaimed(role, config, state);
            }
            catch (Exception)
            {
                // 补发失败（配置缺失/邮箱容量/存档异常）保留旧状态，等待后续入口重试，不阻断赛季流程。
            }
        }
        // 150916/150917 仅在皇图霸业赛季内生效：赛季结束或切换后移除 543/544 特权与来源记录。
        ClearSeasonPrivileges(role, season);
        if (season is null)
            return state;
        if (state.SeasonId != season.Value.SeasonId || state.Round == 0)
        {
            state = role.Game.ImperiumBattlePass = new ImperiumBattlePassStateInfo
            {
                SeasonId = season.Value.SeasonId,
                Round = RoundForSeason(config, season.Value.SeasonId),
                Level = 1,
                Experience = 0,
                Advanced = 0
            };
        }
        return state;
    }

    /// <summary>结合真实配置核对等级、经验区间及领取等级，拒绝损坏存档跳级领奖。</summary>
    public static void Validate(RoleInfo role, GameConfig config)
    {
        ImperiumBattlePassStateInfo state = role.Game.ImperiumBattlePass
            ?? throw new InvalidDataException("皇图霸业战令存档状态缺失。");
        state.Validate();
        ImperiumTakeRewardHelper.Validate(role, config);
        if (state.SeasonId == 0)
            return;
        if (!config.Table("ImperiumBattlePassConfig").TryGetProperty(
                state.Round.ToString(CultureInfo.InvariantCulture), out JsonElement rows))
            throw new InvalidDataException("皇图霸业战令轮次配置不存在。");
        int max = MaxLevel(rows);
        if (state.Level > max ||
            state.FreeClaimed.Any(level => level > state.Level ||
                !rows.TryGetProperty(level.ToString(CultureInfo.InvariantCulture), out _)) ||
            state.AdvancedClaimed.Any(level => level > state.Level || state.Advanced != 1 ||
                !rows.TryGetProperty(level.ToString(CultureInfo.InvariantCulture), out _)))
            throw new InvalidDataException("皇图霸业战令等级或已领奖状态不符合配置。");
        JsonElement current = rows.GetProperty(state.Level.ToString(CultureInfo.InvariantCulture));
        if (state.Level < max)
        {
            int cost = current.TryGetProperty("exp", out JsonElement exp) ? exp.GetInt32() : 0;
            if (cost <= 0 || state.Experience >= cost)
                throw new InvalidDataException("皇图霸业战令经验超出当前等级区间。");
        }
        else if (state.Experience != 0)
            throw new InvalidDataException("皇图霸业战令满级后不应保留经验。");
    }

    /// <summary>将真实战令经验道具来源加入当前赛季战令并按等级成本推进。</summary>
    /// <param name="role">独立候选角色。</param>
    /// <param name="config">固定配置。</param>
    /// <param name="amount">正数经验，来源必须由调用方限定为本战令。</param>
    /// <returns>实际吸收经验；满级或配置上限之外的剩余经验不转入其他系统。</returns>
    public static long AddExperience(RoleInfo role, GameConfig config, long amount)
    {
        if (amount <= 0)
            throw new GameplayException("战令经验必须大于零。");
        SeasonInfo? season = CurrentSeason(config);
        if (season is null)
            throw new GameplayException("皇图霸业赛季战令尚未开放或已结束，战令经验已保留。");
        ImperiumBattlePassStateInfo state = Ensure(role, config);
        if (state.SeasonId != season.Value.SeasonId)
            throw new GameplayException("皇图霸业战令赛季状态不一致，战令经验已保留。");
        JsonElement rows = LevelRows(config, state.Round);
        int max = MaxLevel(rows);
        long remaining = amount;
        while (remaining > 0 && state.Level < max)
        {
            JsonElement row = rows.GetProperty(state.Level.ToString(CultureInfo.InvariantCulture));
            int cost = row.TryGetProperty("exp", out JsonElement exp) ? exp.GetInt32() : 0;
            if (cost <= 0)
                break;
            int needed = Math.Max(0, cost - state.Experience);
            if (remaining < needed)
            {
                state.Experience = checked(state.Experience + (int)remaining);
                remaining = 0;
            }
            else
            {
                remaining -= needed;
                state.Level++;
                state.Experience = 0;
            }
        }
        return amount - remaining;
    }

    /// <summary>按客户端 C9/87 请求领取当前轮次已解锁的免费奖励，已购买高级战令时一并发放高级奖励。</summary>
    /// <param name="role">独立候选角色。</param>
    /// <param name="config">固定配置及奖励目标。</param>
    /// <param name="round">客户端当前轮次。</param>
    /// <param name="levels">请求领取的协议等级集合。</param>
    public static void Claim(RoleInfo role, GameConfig config, int round, IEnumerable<int> levels)
    {
        RequireOpen(role, config);
        ImperiumBattlePassStateInfo state = Ensure(role, config);
        JsonElement rows = LevelRows(config, state.Round);
        int max = MaxLevel(rows);
        int[] requested = levels.ToArray();
        if (round != state.Round || requested.Length is < 1 or > 31 ||
            requested.Any(level => level < 1 || level > max) ||
            requested.Distinct().Count() != requested.Length)
            throw new GameplayException("战令奖励请求的轮次或等级无效。");
        foreach (int level in requested.Order())
        {
            if (level > state.Level)
                throw new GameplayException("战令等级不足，奖励尚未解锁。");
            JsonElement row = rows.GetProperty(level.ToString(CultureInfo.InvariantCulture));
            RewardInfo[] free = row.TryGetProperty("freeAward", out JsonElement freeArray) &&
                freeArray.ValueKind == JsonValueKind.Array && freeArray.GetArrayLength() > 0
                ? RewardHelper.Read(freeArray) : [];
            RewardInfo[] advanced = row.TryGetProperty("advancedAward", out JsonElement advancedArray) &&
                advancedArray.ValueKind == JsonValueKind.Array && advancedArray.GetArrayLength() > 0
                ? RewardHelper.Read(advancedArray) : [];
            bool freeClaimed = state.FreeClaimed.Contains(level);
            bool advancedClaimed = state.AdvancedClaimed.Contains(level);
            bool freePending = free.Length > 0 && !freeClaimed;
            bool advancedPending = state.Advanced == 1 && advanced.Length > 0 && !advancedClaimed;
            if (!freePending && !advancedPending)
            {
                // 未购买高级战令却请求只有高级奖励的等级（如 Lv1）明确拒绝；无任何配置奖励的等级拒绝；
                // 其余已领取过的重复请求幂等跳过（包含已购高级并领取 Lv1 高级奖励后的重复请求）。
                if (free.Length == 0 && advanced.Length > 0 && state.Advanced != 1)
                    throw new GameplayException("该战令等级需要购买高级战令后领取。");
                if (free.Length == 0 && advanced.Length == 0)
                    throw new GameplayException("该战令等级没有可领取的奖励。");
                continue;
            }
            if (freePending)
            {
                RewardHelper.Apply(role, config, free);
                state.FreeClaimed.Add(level);
            }
            if (advancedPending)
            {
                RewardHelper.Apply(role, config, advanced);
                state.AdvancedClaimed.Add(level);
            }
        }
    }

    /// <summary>清理不属于当前赛季的 543/544 特权；旧存档无来源记录时仅在赛季内绑定当前赛季。</summary>
    /// <param name="role">事务候选角色。</param><param name="season">当前配置赛季；赛季外为 null。</param>
    private static void ClearSeasonPrivileges(RoleInfo role, SeasonInfo? season)
    {
        foreach (int privilegeId in SeasonPrivilegeIds)
        {
            string key = SeasonPrivilegeCounterKey(privilegeId);
            bool tracked = role.Game.Counters.TryGetValue(key, out int ownedSeason);
            bool hasPrivilege = role.Game.Privileges.ContainsKey(privilegeId);
            if (!tracked && !hasPrivilege)
                continue;
            if (season is null)
            {
                role.Game.Privileges.Remove(privilegeId);
                role.Game.Counters.Remove(key);
            }
            else if (tracked && ownedSeason != season.Value.SeasonId)
            {
                role.Game.Privileges.Remove(privilegeId);
                role.Game.Counters.Remove(key);
            }
            else if (!tracked)
            {
                // 第41轮存档中的 543/544 没有来源记录；赛季内视为本季来源，赛季外已在上方移除。
                role.Game.Counters[key] = season.Value.SeasonId;
            }
        }
    }

    /// <summary>返回记录指定赛季特权归属赛季的 Counters 键。</summary>
    /// <param name="privilegeId">TeQuanConfig 543 或 544。</param>
    public static string SeasonPrivilegeCounterKey(int privilegeId) =>
        SeasonPrivilegeCounterPrefix + privilegeId.ToString(CultureInfo.InvariantCulture);

    /// <summary>在皇图霸业赛季内使用 150916/150917，激活对应 543/544 特权并记录归属赛季。</summary>
    /// <param name="role">扣物候选角色。</param><param name="config">固定配置。</param>
    /// <param name="privilegeId">543（兵力暴涨）或 544（士气暴涨）。</param>
    /// <param name="itemId">来源物品：150916 对应 543，150917 对应 544。</param>
    /// <param name="count">本批消费数量，仅允许 1。</param>
    public static void ActivateSeasonPrivilege(RoleInfo role, GameConfig config, int privilegeId,
        int itemId, int count)
    {
        RequireOpen(role, config);
        SeasonInfo season = CurrentSeason(config)
            ?? throw new GameplayException("皇图霸业赛季尚未开放，赛季特权已保留。");
        int expected = privilegeId switch { 543 => 150916, 544 => 150917, _ => 0 };
        if (expected == 0 || itemId != expected || count != 1)
            throw new GameplayException("皇图霸业赛季特权道具配置不匹配，物品已保留。");
        JsonElement entry = config.Table("ItemConfig").GetProperty(
            itemId.ToString(CultureInfo.InvariantCulture));
        if (Int(entry, "useType") != 38 || Int(entry, "useArg") != privilegeId || Int(entry, "autoUse") != 2)
            throw new GameplayException("皇图霸业赛季特权道具规则尚未确认，物品已保留。");
        _ = config.Table("TeQuanConfig").GetProperty(privilegeId.ToString(CultureInfo.InvariantCulture));
        if (role.Game.Privileges.TryGetValue(privilegeId, out PrivilegeInfo? existing) &&
            PrivilegeHelper.IsActive(existing) && existing.EndTime >= PermanentEndTime)
            throw new DuplicateItemException();
        role.Game.Privileges[privilegeId] = new PrivilegeInfo
        {
            Id = privilegeId, EndTime = PermanentEndTime, Count = 1
        };
        role.Game.Counters[SeasonPrivilegeCounterKey(privilegeId)] = season.SeasonId;
    }

    /// <summary>校验皇图霸业系统已开放且当前确有配置赛季进行中。</summary>
    public static void RequireOpen(RoleInfo role, GameConfig config)
    {
        if (!role.Game.OpenSystems.Contains(SystemId))
            throw new GameplayException("皇图霸业尚未开放。");
        if (CurrentSeason(config) is not { } season)
            throw new GameplayException("当前没有进行中的皇图霸业赛季。");
        ImperiumBattlePassStateInfo state = Ensure(role, config);
        if (state.SeasonId != season.SeasonId)
            throw new GameplayException("皇图霸业战令赛季状态尚未同步，请稍后重试。");
    }

    /// <summary>读取 ImperiumBattlePassBaseConfig.advancedPayId，缺失或非正数时拒绝直购。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>高级神威战令支付编号（1460为395）。</returns>
    public static int AdvancedPayId(GameConfig config)
    {
        int payId = TryInt(config.Table("ImperiumBattlePassBaseConfig"), "advancedPayId");
        if (payId <= 0)
            throw new GameplayException("高级神威战令支付配置无效。");
        return payId;
    }

    /// <summary>校验高级神威战令直购资格：皇图霸业已开放、当前赛季进行中且本赛季尚未购买。</summary>
    /// <param name="role">权威角色或独立候选。</param><param name="config">固定配置。</param>
    public static void ValidateAdvancedPurchase(RoleInfo role, GameConfig config)
    {
        RequireOpen(role, config);
        ImperiumBattlePassStateInfo state = Ensure(role, config);
        if (state.Advanced == 1)
            throw new GameplayException("本赛季高级神威战令已购买，无需重复购买。");
    }

    /// <summary>在同一候选内开通本赛季高级神威战令（Advanced=1），由外层统一计入真充并由提交通知推送 S9/86。</summary>
    /// <param name="role">已通过直购解析与扣款核对的独立候选。</param><param name="config">固定配置。</param>
    public static void PurchaseAdvanced(RoleInfo role, GameConfig config)
    {
        ValidateAdvancedPurchase(role, config);
        ImperiumBattlePassStateInfo state = Ensure(role, config);
        state.Advanced = 1;
    }

    /// <summary>读取指定轮次的真实等级表，不从客户端等级推断配置奖励。</summary>
    public static JsonElement LevelRows(GameConfig config, int round)
    {
        if (!config.Table("ImperiumBattlePassConfig").TryGetProperty(
                round.ToString(CultureInfo.InvariantCulture), out JsonElement rows))
            throw new GameplayException("当前神威战令轮次配置不存在。");
        return rows;
    }

    /// <summary>读取轮次配置中的最大协议等级。</summary>
    public static int MaxLevel(JsonElement rows) => rows.EnumerateObject()
        .Select(pair => pair.Value.TryGetProperty("level", out JsonElement level) ? level.GetInt32() : 0)
        .DefaultIfEmpty(0).Max();

    /// <summary>只读诊断：赛季窗口、当前轮次、配置等级与奖励计数，不修改角色状态。</summary>
    public static object Status(GameConfig config)
    {
        DateTimeOffset now = Now();
        List<SeasonInfo> seasons = Seasons(config);
        long nowUnix = now.ToUnixTimeSeconds();
        SeasonInfo? active = CurrentSeason(config);
        JsonElement battlePass = config.Table("ImperiumBattlePassConfig");
        int[] rounds = RoundIds(config);
        int round = active is null ? 0 : RoundForSeason(config, active.Value.SeasonId);
        int maxLevel = 0;
        int[] freeLevels = [], advancedLevels = [];
        if (round > 0 && battlePass.TryGetProperty(round.ToString(CultureInfo.InvariantCulture), out JsonElement rows))
        {
            maxLevel = MaxLevel(rows);
            freeLevels = rows.EnumerateObject()
                .Where(pair => pair.Value.TryGetProperty("freeAward", out JsonElement award) &&
                    award.ValueKind == JsonValueKind.Array && award.GetArrayLength() > 0)
                .Select(pair => pair.Value.GetProperty("level").GetInt32()).Order().ToArray();
            advancedLevels = rows.EnumerateObject()
                .Where(pair => pair.Value.TryGetProperty("advancedAward", out JsonElement award) &&
                    award.ValueKind == JsonValueKind.Array && award.GetArrayLength() > 0)
                .Select(pair => pair.Value.GetProperty("level").GetInt32()).Order().ToArray();
        }
        JsonElement baseConfig = config.Table("ImperiumBattlePassBaseConfig");
        string? overrideValue = Environment.GetEnvironmentVariable(TimeOverrideVariable);
        return new
        {
            systemId = SystemId,
            taskSystem = TaskSystem,
            messages = new
            {
                status = StatusMessage, claimRequest = ClaimMessage,
                baseInfoRequest = BaseInfoRequestMessage, baseInfoResponse = BaseInfoResponseMessage
            },
            clientContract = new
            {
                statusMessage = "s2cImperiumBattlePassInfo(round,level,exp,advanced,freeMark,advancedMark)",
                claimRequest = "c2sImperiumBattlePassReward(round,lvList)",
                baseInfoRequest = "c2sImperiumBaseInfo(empty)",
                baseInfoResponse = "s2cImperiumBaseInfo(seasonId,state,seasonStartTime,seasonEndTime,...)"
            },
            now = now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
            overrideActive = !string.IsNullOrWhiteSpace(overrideValue),
            overrideValue,
            seasons = seasons.Select(season => new
            {
                seasonId = season.SeasonId,
                startUnix = season.StartUnix,
                endUnix = season.EndUnix,
                active = nowUnix >= season.StartUnix && nowUnix < season.EndUnix
            }).ToArray(),
            activeSeasonId = active?.SeasonId ?? 0,
            activeStartUnix = active?.StartUnix ?? 0,
            activeEndUnix = active?.EndUnix ?? 0,
            isOpen = active is not null,
            round,
            roundIds = rounds,
            maxLevel,
            levelOneExperience = 0,
            advancedPayId = TryInt(baseConfig, "advancedPayId"),
            advancedRechargeType = AdvancedRechargeType,
            advancedPurchaseImplemented = true,
            advancedClaimImplemented = true,
            maxLevelClaimImplemented = true,
            seasonPrivileges = new
            {
                implemented = true,
                privilegeIds = SeasonPrivilegeIds,
                activationItems = new[] { 150916, 150917 },
                resetOnSeasonEnd = true,
                resetOnSeasonChange = true,
                counterPrefix = SeasonPrivilegeCounterPrefix,
                rule = "150916/150917 仅在皇图霸业赛季内使用激活 543/544；赛季结束或切换时 Ensure 移除特权并删除来源计数，下赛季需重新购买高级战令并领取 Lv1 高级奖励。"
            },
            unclaimedMail = new
            {
                implemented = true,
                configuredMailId = TryInt(baseConfig, "mail"),
                mailId = UnclaimedMailId(config),
                mailTemplateExists = UnclaimedMailId(config) > 0,
                deliveryKeyPrefix = UnclaimedMailDeliveryPrefix,
                title = UnclaimedMailTitle,
                trigger = "赛季结束（当前无赛季）或赛季切换后旧赛季战令 state（SeasonId>0 且不等于当前赛季）：Ensure/C9/87/C147/1 在旧状态被重置前读取 state，遍历 1..min(Level,MaxLevel) 收集未领取的 freeAward 与已购高级（Advanced==1）未领取的 advancedAward，合并同类道具后经 MailHelper.Add 幂等投递系统邮件；赛季内不补发（仍可 C9/87 领取）",
                rule = "mailId 读取 ImperiumBattlePassBaseConfig.mail=889 且校验 MailIdConfig[889] 存在；deliveryKey=imperium-battle-pass-mail:{seasonId}:{actorId}；sendTime=旧赛季 EndUnix；空奖励/已投递/配置缺失不发送；附件为服务端按配置计算的未领奖励（不读客户端等级推断）",
                clientContract = "客户端不读取 ImperiumBattlePassBaseConfig.mail；系统邮件经 UserMail 系统 8（登录 S8/1 列表、S8/5 新增推送、C8/4 sendGetAward 领取附件 RewardHelper.Apply）",
                onlineBasis = "ImperiumBattlePassBaseConfig={mail:889,advancedPayId:395,taskType:126}；MailIdConfig[889]={id:889}（仅 id 无附件模板，标题/正文由服务端生成）；ImperiumBattlePassConfig round2 Lv1..31 freeAward/advancedAward 与客户端 9/86..87 领取状态位图同源；主包 bundle 仅消费 advancedPayId/taskType，未消费 mail 字段，补发为服务端权威行为"
            },
            onlineSeasonRefresh = new
            {
                implemented = true,
                checkIntervalSeconds = 1,
                trigger = "RoleTimerHandler.RefreshImperiumSeasonAsync 每秒只读调用 SeasonRefreshNeeded：147 开放与当前赛季不一致，或赛季内战令/阵营/兵力存档赛季未对齐当前赛季（在线跨过 12:00 赛季开始或 00:00 赛季结束）时经 GameplayEventHelper.Refresh 提交，并推送 S0/68、S0/40/S0/83(147)、S3/36、S9/86、S147/1 与 S8/5 邮件差分",
                rule = "跨日 RefreshActivityCalendarAsync 同样执行 GameplayEventHelper.Refresh 并补发 S8/5 邮件差分（旧赛季未领战令奖励补发邮件即时送达）；赛季外保留旧战令状态不建虚构赛季，新赛季重置为 RoundForSeason/Level=1/Experience=0/Advanced=0；旧赛季未领免费与已购高级奖励先经 mail=889 合并补发",
                clientContract = "S0/68、S0/40/S0/83 更新客户端 OpenSystems（147）；S9/86 更新 ImperiumBattlePassCC round/level/isBuyAdvanced/freeMark/advancedMark；S147/1 更新 ImperialSys.seasonId/state/seasonStartTime/seasonEndTime；S8/5 由 UserMail 新增补发邮件。注：147 无 OpenSystemConfig 条目，客户端全局 isSysOpen(147) 不为开放判据，以 S147/1/S9/86 与邮件推送为准"
            },
            claimRepeatRule = "C9/87 已领取过的等级重复请求幂等跳过（含已购高级领取 Lv1 高级奖励后的重复请求）；未购高级请求仅高级奖励等级明确拒绝；freeAward 与 advancedAward 均为空的等级拒绝；批量请求先全量校验 round/等级范围/重复/解锁等级，任一失败整批回滚",
            taskType = TryInt(baseConfig, "taskType"),
            taskGroupImplemented = false,
            taskGroupPartial = true,
            bountyTasks = ImperiumBountyHelper.Status(config),
            troops = ImperiumTroopsHelper.Status(config),
            tabReward = ImperiumTabRewardHelper.Status(config),
            firstOccupy = ImperiumFirstOccupyHelper.Status(config),
            takeReward = ImperiumTakeRewardHelper.Status(config),
            camp = ImperiumCampHelper.Status(config),
            ranks = ImperiumRankHelper.Status(config),
            appoint = ImperiumAppointHelper.Status(config),
            settlement = ImperiumSettlementHelper.Status(config),
            finalReward = ImperiumFinalRewardHelper.Status(config),
            map = ImperiumMapHelper.Status(config),
            freeRewardLevels = freeLevels,
            advancedRewardLevels = advancedLevels,
            note = "已接入神威战令 9/86 状态、9/87 免费与高级奖励（Lv1..31 与满级 31）、150914 战令经验道具、150916/150917 赛季特权 543/544（赛季结束/切换移除）、类型40/395 高级战令直购（计入真充并推送 S9/86）、147/1 赛季基础信息（含真实 troops/dailyTroops/seasonTroops、state=1/serverReady=true 与赛季内权威分配的 zoneId=ServerId/campId 1..16，赛季外 0/0）、赛季阵营分配（ImperiumCamp 持久化至角色存档，客户端无选择阵营协议；按 ActorId 轮转 1..16 对应出生点 initialCampId/exclusiveCampId；入口图标 checkShowIcon、页签红点 hasUnclaimedTabReward、阵营名与己方出生点直连和平城 canAttack 前置原生满足）、147/2 派兵攻城（C147/2→S147/2，真实扣除兵力并累计今日/赛季派兵、写入角色个人派兵事实（campId=角色阵营）并预留在全服 ImperiumPublicInfo 公共实体、提交后发布并广播 S147/25(nodeId)，推送 S147/29 与 S147/1；和平城 exclusiveCampId 须等于角色 campId；派兵前置路线连通性按客户端 canAttack 同源校验，未连通 errorCode=8）、147/17 地图分页与 147/27 单城快照（ImperiumMapConfig 113 节点，ownerCampId/occupyTime/campAllianceAttackList/allianceId 为到达结算真实攻占与各联盟累计攻城值（已结盟宗主国+藩国按联盟码合并累加，city.allianceId=城主所属联盟码；未结盟 allianceId=campId），无记录回退 initialCampId；dispatchList 仅合并全服真实派兵记录中当前赛季且 endTime>当前业务时间的条目，到达后由 ImperiumSettlementHelper.Advance 结算累加攻城值并判定归属/自动守将）、147/7 真实联盟视图（ImperiumAllianceHelper.BuildView：selfAllianceCode=本阵营同盟码，rows=候选宗主行与已成立联盟行含藩国号/藩王名/藩国阵营名/城池统计；147/3..5 联盟申请/同意/拒绝由 ImperiumAllianceHelper 实现，联盟关系持久化 ImperiumPublicInfo.Alliances/AllianceApplies，赛季切换清理）、147/10/12/14 首占/每日/农田奖励列表、147/16 真实全服日志（占城/任命/罢免）、147/24 真实派兵记录（当前赛季指定城池派兵历史，ImperiumAttackOrderHelper）、147/22 占领历史、147/23 个人攻城值榜（playerName=阵营名.角色名，与客户端 ImperialOccupyRankItem 前缀着色一致）、147/26 阵营攻城统计（均来自公共实体真实到达结算数据）、147/19 赛季派兵榜（全服真实角色当前赛季 SeasonTroops 降序 rank 1..N 上限 999）、147/21 阵营最强武力榜（校验 zoneId/campId 后该阵营真实角色前 5）、147/20 成员列表（未结盟返回同阵营真实角色；已结盟合并同盟阵营双方成员，pos=真实国王1/总指挥2/藩王3/副指挥4职位、defenderNodeId=147/8 真实任命守将城池、allianceId=本阵营同盟码，未结盟0）、147/28 职位公告（S147/28 pos/name，新会话首次 C147/1 与派兵致本人职位变化时推送，客户端打开 ImperialAppointNoticeWin）、147/8/9 守将任命/罢免（本阵营已占领城池=到达结算攻占归属或 initialCampId 等于角色 campId 的 1801..1816 出生点；任命需国王/藩王/总指挥/副指挥且目标为同阵营赛季派兵累计>0 成员，罢免需国王或总指挥；到达攻占后自动任命占领方本城个人攻城值最高者为守将；持久化 ImperiumPublicInfo.Defenders 与 Cities/Attackers/History/Settled 并于 147/17/27 下发 defenderAid/defenderSid/defenderHp/defenderJob/defenderSex/occupantName、147/20 下发 defenderNodeId；藩王/副指挥职位由联盟藩国关系下真实下发）；派兵到达结算（EndTime<=业务当前时间后按记录 Troops 累加阵营/个人攻城值，守方=有主城守方联盟累计（已结盟宗主国+藩国累加）或无主 initShield，任一攻方联盟累计>守方立即占领（占领阵营=胜出联盟内本城累计最高阵营）并写占领历史与自动守将；皇城非决战每日 24 点 UTC+8 日界结算：所有进攻方联盟攻城值总和>守方→最高攻方联盟内累计最高阵营占领并清空皇城攻城数据，否则不变不清空，已结算日界持久化 KingSettles；决战阶段即时占领且不清空；赛季切换清理旧战场含 KingSettles；请求时惰性推进并持久化，OperationKey 去重）；126 悬赏任务族已接入 S9/31、S9/33、C9/32、imperiumOpenDay 赛季日可见性、306 今日累计真实充值 10 条、474 购买8元每日礼包 2 条（真实每日必买购买参数触发）、361 击杀指定怪物 10 条（真实 monster-kill 事件按怪物编号闭区间匹配）、462 今日派兵攻城累计兵力 2 条（147/2 真实派兵今日累计重算）与 awardAdd 580 加成（其余 126 类型与 reset=2 保持阻塞）；147/30 页签奖励领取（C147/30→S147/30，按 ImperiumTabConfig.rewards 经 RewardHelper 真实发放并写入角色存档 ImperiumTabRewardFlag，S147/1 field18 真实下发，客户端位判定 bit=1<<tabId）；147/18 悬赏经验奖励（C147/18 rankId→S147/18 success/errorCode，S147/1 field10 experience=当前赛季战令累计经验（真实 150914 推进，按当前轮次配置 exp 成本投影，赛季外 0）、field11 expRewardFlag 位图 bit=1<<(id-1) 随赛季切换重置；按 ImperiumTakeRewardsConfig.target 校验经验并经 RewardHelper 真实发放 rewards，重复/经验不足/无效档位/赛季外拒绝）；150912 征兵令 useType=96/useArg=2000 与 150913 共用皇图霸业兵力道具分支按 useArg×数量增加赛季兵力；终占奖励(finalOverlord/finalVassal)发放已实现（ImperiumFinalRewardHelper：赛季结束 EndUnix 后首次 Imperium 请求惰性结算 FinalSettles/FinalRewards 快照，按本联盟最终占领的 29 个配置城池向参与派兵角色合并 finalOverlord/finalVassal（宗主国全额/藩国成员配置 50% 档），C147/1 登录经 CommitGameplayAsync 候选内 MailHelper.Add 幂等投递系统邮件，deliveryKey=imperium-final:{seasonId}:{actorId}，客户端 UserMail 系统 8 接收并可领取附件）；皇城个人归属奖励 finalMaxTroops 已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalPersonalRewards，C147/1 幂等邮件投递）/天下共主 finalKing=887 与 txgzRewards 已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalUltimateRewards，C147/1 幂等邮件投递）/赛季排名奖励已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalRankRewards，C147/1 幂等邮件投递；ImperiumTroopsRewardsConfig 档位 rank 区间 + 总派遣兵力>traget）/士气加成已实现（ImperiumMoraleHelper：攻方生命值 vs 守将生命值 + attackBonus 三段 + 544 特权下限125%，147/27/24/到达结算同源）/归属加成已实现（ImperiumBelongHelper：belongAdd={time:1800,add:2000}，占领保护期 1800 秒内本盟额外士气加成 +2000（+20%），belongAddTime=occupyTime+time，皇城/决战阶段无守护加成）/断路保护已实现（ImperiumBreakHelper：cityBreakDelay=86400/disconnectTime/147-17/27/2/26/到期清空重算归属）/兵力（驻军/兵力补充）系统已实现（ImperiumTroopsHelper：secondRecover=7/分钟自然恢复、limitTroops+581 上限、每日24点清除超限、征兵令、147/1 lastRecoverTime）；联盟聊天频道已实现（channel=15 同联盟在线广播）；领地路线连接共享与 canAttack 连通性已实现（ImperiumMapHelper.CanAttack/HasLink/OwnerOf/IsSameCampOrOwnerless 与客户端 ImperialSys.canAttack 同源，147/2 派兵前置校验未连通返回 errorCode=8，同盟阵营占领城共享路线连接）；147/3..7 联盟申请/同意/拒绝/真实视图与藩王/副指挥职位、联盟共享攻城值累加（SiegeKeyOf：city.allianceId=城主联盟码、campAllianceAttackList 按联盟合并宗主/藩国攻城值、到达结算与皇城日结按联盟累计判定归属）已实现；147/10..15 物权/首占/每日/农田奖励领取（同盟共同占领城池/农田与藩国 50% 每日/农田奖励由 ImperiumAllianceHelper.IsVassalCamp/VassalRewards 接入：宗主国/未结盟全额 dayOverlord，藩国 dayVassal）、147/16 真实日志、147/24 真实派兵记录、147/23 playerName 阵营名.角色名前缀、皇城非决战每日 24 点结算（KingSettles/ResolveKingCityAtDay）已实现；147/* 皇图霸业系统按本地 1460 配置与客户端 bundle 消费逻辑对齐，未登录线上 9377 抓包核对实际时序/界面（不伪造）。"
        };
    }

    /// <summary>读取 ImperiumBattlePassConfig 顶层轮次键并升序排列。</summary>
    private static int[] RoundIds(GameConfig config) => config.Table("ImperiumBattlePassConfig")
        .EnumerateObject()
        .Select(pair => int.TryParse(pair.Name, out int id) ? id : 0)
        .Where(id => id > 0).Order().ToArray();

    /// <summary>读取整数配置字段，缺失时返回零。</summary>
    private static int Int(JsonElement row, string name) =>
        row.TryGetProperty(name, out JsonElement value) && value.TryGetInt32(out int result) ? result : 0;

    /// <summary>读取整数配置字段，不存在时返回零。</summary>
    private static int TryInt(JsonElement row, string name) => Int(row, name);

    /// <summary>解析配置中的 H:mm 时刻字符串，如 "12:00" 与 "0:00"。</summary>
    private static bool TryHour(JsonElement row, string name, out int hour, out int minute)
    {
        hour = 0;
        minute = 0;
        if (!row.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.String)
            return false;
        string? text = value.GetString();
        if (string.IsNullOrWhiteSpace(text))
            return false;
        string[] parts = text.Trim().Split(':');
        if (parts.Length is < 2 or > 3 ||
            !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out hour) ||
            !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out minute))
            return false;
        return hour is >= 0 and <= 23 && minute is >= 0 and <= 59;
    }
}
