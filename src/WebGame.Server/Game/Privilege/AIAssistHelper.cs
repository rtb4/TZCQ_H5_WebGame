using System.Globalization;
using System.Text.Json;
using WebGame.Server.AIAssistProtocol;

namespace WebGame.Server;

/// <summary>
/// 智能辅助系统（客户端 AiAssistantPanel / AiSecretaryCC，系统 168/169/170）：
/// - SystemType.aiAssistant=738（OpenSystemConfig[738]：智能辅助系统，openlevel=1、openday=2、taskLimit=[[92,1,7]]）；
/// - S168 s2cAIAssistInfo{required int32 actCnt=1; required int32 isDailyAwarded=2; optional double count=3}；
///   C168 查询、C169 激活（c2sAIAssistActivate）、C170 每日奖励（c2sAIAssistDailyAward）均为空消息；
/// - 绑定状态：AiSecretaryCC.getAiSecretaryActData 读取 AddUpConfig[48][1].tequan=[256] 对应的
///   ExperienceCardCC.dataMap[256]（由 S3/35、S3/36 下发 TeQuanConfig[256] 的有效期）；
/// - TeQuanMiscConfig.AITequanActive：第 1 轮 t=1 任务 96/1/1 累计登录 5 天；第 2/3 轮 t=2 消耗 freeLingFu
///   （MoneyConst.sponsor=33 灵符）18880000/28880000；第 3 轮之后沿用最后一轮（客户端 e[round-1]||e[last]）；
/// - TeQuanMiscConfig.AITequanDailyAward：mailId=685，按个人开服日（GameServer.openDayAddOne）
///   区间 openDay [0,15]/[16,25]/[26,999] 每日领取一次（客户顿 filterAwardByDay 匹配 openDayAddOne）；
/// - 绑定持续：普通渠道 AiSecretaryCC.type=48 为 10 天（LanguageConfig.aiAssistantTips2“绑定持续10天”），
///   支付宝渠道 alipayType=118 为 30 天（aiAssistantTips6“绑定持续30天”）；
/// - 付费直购：Recharge.showReCharge(payId, RechargeType.addUpRecharge=12, 1e4*type+1)；
///   普通 48→payId 368（rmb=30）、支付宝 118→payId 1013（rmb=98），AddUpConfig.reward/newReward 依 isSysOpen(878) 选择。
/// </summary>
internal static class AIAssistHelper
{
    /// <summary>客户端 SystemType.aiAssistant（OpenSystemConfig[738] 智能辅助系统）。</summary>
    public const int SystemId = 738;

    /// <summary>TeQuanConfig 中的智能辅助绑定特权编号（AITequanId=256，经验卡协议 S3/35/36；普通渠道 AddUpConfig[48][1].tequan）。</summary>
    public const int PrivilegeId = 256;

    /// <summary>支付宝渠道 AddUpConfig[118][1].tequan 引用的特权编号（TeQuanConfig[447] limitTime=1/noJump=1）。</summary>
    public const int AlipayPrivilegeId = 447;

    /// <summary>激活任务族（SystemTypeTaskConfig/96/1/1 累计登录天数）。</summary>
    public const int LoginTaskGroup = 96;

    /// <summary>激活任务分组索引。</summary>
    public const int LoginTaskIndex = 1;

    /// <summary>激活任务编号。</summary>
    public const int LoginTaskId = 1;

    /// <summary>激活任务 type=237（累计登录$$/$$天）。</summary>
    public const int LoginTaskType = 237;

    /// <summary>激活任务 target=5（累计登录 5 天）。</summary>
    public const int LoginTaskTarget = 5;

    /// <summary>任务框架中登录天数绝对进度事件名。</summary>
    public const string LoginTaskEventKind = "login-days";

    /// <summary>普通渠道 AddUpConfig 类型（AiSecretaryCC.type=48）。</summary>
    public const int NormalAddUpType = 48;

    /// <summary>支付宝渠道 AddUpConfig 类型（AiSecretaryCC.alipayType=118）。</summary>
    public const int AlipayAddUpType = 118;

    /// <summary>AddUpConfig[type] 下唯一礼包档位编号。</summary>
    public const int AddUpGiftId = 1;

    /// <summary>普通渠道绑定持续天数（aiAssistantTips2）。</summary>
    public const int NormalBindDays = 10;

    /// <summary>支付宝渠道绑定持续天数（aiAssistantTips6）。</summary>
    public const int AlipayBindDays = 30;

    /// <summary>客户端协议系统号 PackageID.SmallFunc=80（AiSecretaryCC.sysId）。</summary>
    public const int ProtocolSystem = 80;

    /// <summary>客户端查询状态 C168 / 服务端响应 S168。</summary>
    public const int InfoMessage = 168;

    /// <summary>客户端激活 C169（c2sAIAssistActivate）。</summary>
    public const int ActivateMessage = 169;

    /// <summary>客户端每日奖励 C170（c2sAIAssistDailyAward）。</summary>
    public const int DailyAwardMessage = 170;

    /// <summary>MoneyConst.sponsor=33（客户端 iCurrency.freeLingFu 读取的灵符货币）。</summary>
    public const int FreeLingFuCurrencyId = 33;

    /// <summary>AITequanDailyAward.mailId=685（MailIdConfig[685]）。</summary>
    public const int DailyRewardMailId = 685;

    /// <summary>测试专用业务日覆盖环境变量（yyyyMMdd）；正式服务不设置时按真实 UTC+8 业务日。</summary>
    public const string DayOverrideVariable = "WEBGAME_AI_ASSIST_DAY_OVERRIDE";

    /// <summary>协议与客户端消费入口说明，供状态诊断展示。</summary>
    public const string Protocol =
        "系统80（PackageID.SmallFunc）/消息168..170：S80/168 s2cAIAssistInfo、C80/169 激活、C80/170 每日奖励；" +
        "AiSecretaryCC 读 ExperienceCardCC S3/35/36 特权256；充值 RechargeType.addUpRecharge=12 param=1e4*48+1/1e4*118+1；每日奖励邮件 685";

    private static readonly HashSet<string> RewardFields = new(StringComparer.Ordinal)
    {
        "type", "id", "count"
    };

    /// <summary>单轮激活规则（AITequanActive 项）。</summary>
    internal sealed record ActiveRound(int Round, int Kind, int[] Values);

    /// <summary>每日奖励档位（openDay 闭区间与奖励）。</summary>
    internal sealed record DailyAwardTier(int StartDay, int EndDay, RewardInfo[] Rewards);

    /// <summary>每日奖励配置（mailId 与按个人开服日连续覆盖的档位）。</summary>
    internal sealed record DailyAwardRule(int MailId, DailyAwardTier[] Tiers);

    /// <summary>付费直购礼包（AddUpConfig[addUpType][1]）与绑定特权/天数。</summary>
    internal sealed record AddUpBinding(int AddUpType, int PayId, long Rmb, int PrivilegeId, int BindDays,
        int RewardChoiceSystemId, JsonElement Reward, JsonElement NewReward);

    /// <summary>通过校验的智能辅助配置快照。</summary>
    internal sealed record ParsedConfig(ActiveRound[] Rounds, DailyAwardRule Daily, int RenewLimit,
        AddUpBinding Normal, AddUpBinding Alipay);

    /// <summary>当前 UTC+8 业务日 yyyyMMdd，与客户端每日重置口径一致；测试进程可用环境变量覆盖为次日等场景。</summary>
    public static int TodayStamp()
    {
        string? overrideText = Environment.GetEnvironmentVariable(DayOverrideVariable);
        if (!string.IsNullOrEmpty(overrideText))
        {
            if (!DateTime.TryParseExact(overrideText, "yyyyMMdd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out DateTime overrideDate))
                throw new InvalidDataException("智能辅助测试业务日覆盖格式应为 yyyyMMdd。");
            return int.Parse(overrideDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture);
        }
        return int.Parse(
            DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).ToString("yyyyMMdd", CultureInfo.InvariantCulture),
            CultureInfo.InvariantCulture);
    }

    /// <summary>读取并严格校验 TeQuanMiscConfig/AddUpConfig/任务与货币配置；未知字段或缺失直接阻塞。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>配置快照。</returns>
    /// <exception cref="InvalidDataException">配置缺失或与已核对规则不符。</exception>
    public static ParsedConfig Parse(GameConfig config)
    {
        JsonElement misc = config.Table("TeQuanMiscConfig");
        if (misc.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("TeQuanMiscConfig 缺失或无效。");
        if (!config.Table("TeQuanConfig").TryGetProperty(
                PrivilegeId.ToString(CultureInfo.InvariantCulture), out JsonElement privilege) ||
            privilege.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("TeQuanConfig 缺少智能辅助特权 256。");

        // AITequanActive：第1轮为任务96/1/1累计登录5天，后续轮为消耗灵符（MoneyConst.sponsor=33）。
        JsonElement active = RequiredArray(misc, "AITequanActive", "TeQuanMiscConfig");
        if (active.GetArrayLength() is 0 or > 8)
            throw new InvalidDataException("AITequanActive 激活轮次数量无效。");
        List<ActiveRound> rounds = [];
        int roundNo = 0;
        foreach (JsonElement row in active.EnumerateArray())
        {
            roundNo++;
            if (row.ValueKind != JsonValueKind.Object ||
                row.EnumerateObject().Any(field => field.Name is not ("t" or "v")))
                throw new InvalidDataException($"AITequanActive 第{roundNo}轮字段无效。");
            int kind = StrictInt(row, "t");
            JsonElement valuesNode = row.TryGetProperty("v", out JsonElement values) ? values : default;
            if (valuesNode.ValueKind != JsonValueKind.Array || valuesNode.GetArrayLength() == 0 ||
                valuesNode.EnumerateArray().Any(value => value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out _)))
                throw new InvalidDataException($"AITequanActive 第{roundNo}轮参数无效。");
            int[] parameters = valuesNode.EnumerateArray().Select(value => value.GetInt32()).ToArray();
            if (kind == 1)
            {
                if (roundNo != 1 || parameters.Length != 3 || parameters[0] != LoginTaskGroup ||
                    parameters[1] != LoginTaskIndex || parameters[2] != LoginTaskId)
                    throw new InvalidDataException("AITequanActive 仅确认第1轮引用登录天数任务 96/1/1。");
                JsonElement task = Nested(config, "SystemTypeTaskConfig", LoginTaskGroup, LoginTaskIndex, LoginTaskId);
                if (StrictInt(task, "type") != LoginTaskType || StrictInt(task, "target") != LoginTaskTarget ||
                    StrictInt(task, "sysId") != SystemId)
                    throw new InvalidDataException("SystemTypeTaskConfig/96/1/1 与智能辅助激活条件不一致。");
            }
            else if (kind == 2)
            {
                if (roundNo == 1 || parameters.Length != 1 || parameters[0] <= 0)
                    throw new InvalidDataException($"AITequanActive 第{roundNo}轮灵符激活参数无效。");
                if (!config.Table("MoneyConfig").TryGetProperty(
                        FreeLingFuCurrencyId.ToString(CultureInfo.InvariantCulture), out _))
                    throw new InvalidDataException("MoneyConfig 缺少灵符货币 33（MoneyConst.sponsor）。");
            }
            else
                throw new InvalidDataException($"AITequanActive 第{roundNo}轮激活类型 {kind} 尚未确认。");
            rounds.Add(new ActiveRound(roundNo, kind, parameters));
        }

        // AITequanDailyAward：mailId=685；awards 的 openDay 从 0 起连续覆盖至 999。
        if (!misc.TryGetProperty("AITequanDailyAward", out JsonElement daily) || daily.ValueKind != JsonValueKind.Object ||
            daily.EnumerateObject().Any(field => field.Name is not ("mailId" or "awards")))
            throw new InvalidDataException("AITequanDailyAward 配置缺失或字段无效。");
        int mailId = StrictInt(daily, "mailId");
        if (mailId != DailyRewardMailId ||
            !config.Table("MailIdConfig").TryGetProperty(mailId.ToString(CultureInfo.InvariantCulture), out _))
            throw new InvalidDataException("AITequanDailyAward.mailId 与已核对的邮件编号 685 不一致。");
        JsonElement awards = daily.TryGetProperty("awards", out JsonElement awardRows) ? awardRows : default;
        if (awards.ValueKind != JsonValueKind.Array || awards.GetArrayLength() == 0)
            throw new InvalidDataException("AITequanDailyAward.awards 为空。");
        List<DailyAwardTier> tiers = [];
        int expectedStart = 0;
        foreach (JsonElement tier in awards.EnumerateArray())
        {
            if (tier.ValueKind != JsonValueKind.Object ||
                tier.EnumerateObject().Any(field => field.Name is not ("openDay" or "rewards")))
                throw new InvalidDataException("AITequanDailyAward.awards 条目字段无效。");
            JsonElement span = tier.TryGetProperty("openDay", out JsonElement openDay) ? openDay : default;
            if (span.ValueKind != JsonValueKind.Array || span.GetArrayLength() != 2 ||
                span[0].ValueKind != JsonValueKind.Number || span[1].ValueKind != JsonValueKind.Number)
                throw new InvalidDataException("AITequanDailyAward.openDay 区间无效。");
            int start = span[0].GetInt32(), end = span[1].GetInt32();
            if (start != expectedStart || end < start)
                throw new InvalidDataException($"AITequanDailyAward.openDay 区间必须从0连续，当前应从{expectedStart}开始。");
            RewardInfo[] rewards = ParseRewards(config, RequiredArray(tier, "rewards", "AITequanDailyAward"),
                $"AITequanDailyAward[{start}-{end}]");
            tiers.Add(new DailyAwardTier(start, end, rewards));
            expectedStart = checked(end + 1);
        }
        if (tiers[^1].EndDay < 999)
            throw new InvalidDataException("AITequanDailyAward.openDay 未覆盖至999。");

        int renewLimit = StrictInt(misc, "renewLimit");
        if (renewLimit is < 0 or > 100)
            throw new InvalidDataException("TeQuanMiscConfig.renewLimit 无效。");
        return new ParsedConfig(rounds.ToArray(), new DailyAwardRule(mailId, tiers.ToArray()), renewLimit,
            ParseAddUp(config, NormalAddUpType, PrivilegeId, NormalBindDays, requireNewReward: true),
            ParseAddUp(config, AlipayAddUpType, AlipayPrivilegeId, AlipayBindDays, requireNewReward: false));
    }

    /// <summary>解析单个渠道付费礼包并核对 tequan、payId 存在且价格有效、reward/(可选)newReward 合法。</summary>
    /// <param name="config">固定配置。</param><param name="addUpType">48 普通或 118 支付宝。</param>
    /// <param name="privilegeId">该渠道配置绑定的特权编号（48→256，118→447）。</param>
    /// <param name="bindDays">该渠道绑定持续天数。</param>
    /// <param name="requireNewReward">普通渠道要求 reward 与 newReward 同时存在；支付宝渠道仅核对 reward。</param>
    /// <returns>付费礼包快照。</returns>
    private static AddUpBinding ParseAddUp(GameConfig config, int addUpType, int privilegeId, int bindDays,
        bool requireNewReward)
    {
        JsonElement row = Nested(config, "AddUpConfig", addUpType, AddUpGiftId);
        if (row.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"AddUpConfig[{addUpType}][1] 无效。");
        if (StrictInt(row, "type") != addUpType || StrictInt(row, "id") != AddUpGiftId)
            throw new InvalidDataException($"AddUpConfig[{addUpType}][1] 类型或编号不一致。");
        if (!config.Table("TeQuanConfig").TryGetProperty(
                privilegeId.ToString(CultureInfo.InvariantCulture), out JsonElement privilegeConfig) ||
            privilegeConfig.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"TeQuanConfig 缺少渠道特权 {privilegeId}。");
        JsonElement tequan = row.TryGetProperty("tequan", out JsonElement privilege) ? privilege : default;
        if (tequan.ValueKind != JsonValueKind.Array || tequan.GetArrayLength() != 1 ||
            tequan[0].ValueKind != JsonValueKind.Number || tequan[0].GetInt32() != privilegeId)
            throw new InvalidDataException($"AddUpConfig[{addUpType}][1].tequan 必须为[{privilegeId}]。");
        int payId = StrictInt(row, "payId");
        if (payId <= 0 || !config.Table("RechargeListConfig").TryGetProperty(
                payId.ToString(CultureInfo.InvariantCulture), out JsonElement price) ||
            price.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"AddUpConfig[{addUpType}][1].payId 不存在于 RechargeListConfig。");
        long rmb = StrictInt(price, "rmb");
        if (rmb <= 0)
            throw new InvalidDataException($"AddUpConfig[{addUpType}][1].payId 价格无效。");
        // 普通渠道 48 有 sysId=878（客户端 isSysOpen(878) 选 reward/newReward）；支付宝渠道 118 配置无 sysId/newReward，直接发 reward。
        int choiceSystem = 0;
        if (row.TryGetProperty("sysId", out JsonElement choice) && choice.ValueKind != JsonValueKind.Null)
        {
            if (choice.ValueKind != JsonValueKind.Number || !choice.TryGetInt32(out choiceSystem) || choiceSystem <= 0)
                throw new InvalidDataException($"AddUpConfig[{addUpType}][1].sysId 无效。");
        }
        if (requireNewReward && choiceSystem <= 0)
            throw new InvalidDataException($"AddUpConfig[{addUpType}][1].sysId 无效。");
        JsonElement reward = RequiredArray(row, "reward", $"AddUpConfig[{addUpType}][1]");
        JsonElement clonedReward = reward.Clone();
        _ = ParseRewards(config, clonedReward, $"AddUpConfig[{addUpType}][1].reward");
        JsonElement clonedNewReward = clonedReward;
        if (requireNewReward || row.TryGetProperty("newReward", out _))
        {
            JsonElement newReward = RequiredArray(row, "newReward", $"AddUpConfig[{addUpType}][1]");
            clonedNewReward = newReward.Clone();
            _ = ParseRewards(config, clonedNewReward, $"AddUpConfig[{addUpType}][1].newReward");
        }
        return new AddUpBinding(addUpType, payId, rmb, privilegeId, bindDays, choiceSystem, clonedReward, clonedNewReward);
    }

    /// <summary>逐项校验标准奖励数组（仅 type/id/count，正数，配置存在）并返回强类型奖励。</summary>
    /// <param name="config">固定配置。</param><param name="array">奖励 JSON 数组。</param><param name="context">错误上下文。</param>
    /// <returns>奖励项。</returns>
    private static RewardInfo[] ParseRewards(GameConfig config, JsonElement array, string context)
    {
        if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() == 0)
            throw new InvalidDataException($"{context} 奖励为空。");
        foreach (JsonElement reward in array.EnumerateArray())
        {
            if (reward.ValueKind != JsonValueKind.Object ||
                reward.EnumerateObject().Any(field => !RewardFields.Contains(field.Name)))
                throw new InvalidDataException($"{context} 奖励条目字段无效。");
            int type = StrictInt(reward, "type"), id = StrictInt(reward, "id"), count = StrictInt(reward, "count");
            if (type is not (0 or 1) || id <= 0 || count <= 0)
                throw new InvalidDataException($"{context} 奖励数值无效。");
            if (type == 1 && !config.Table("ItemConfig").TryGetProperty(
                    id.ToString(CultureInfo.InvariantCulture), out _))
                throw new InvalidDataException($"{context} 物品 {id} 不存在于 ItemConfig。");
            if (type == 0 && !config.Table("MoneyConfig").TryGetProperty(
                    id.ToString(CultureInfo.InvariantCulture), out _))
                throw new InvalidDataException($"{context} 货币 {id} 不存在于 MoneyConfig。");
        }
        return RewardHelper.Read(array);
    }

    /// <summary>智能辅助绑定当前是否有效（Privileges[256] 尚未到期）。</summary>
    /// <param name="role">角色或候选。</param>
    /// <returns>有效期为真。</returns>
    public static bool IsBound(RoleInfo role) =>
        role.Game.Privileges.TryGetValue(PrivilegeId, out PrivilegeInfo? privilege) && PrivilegeHelper.IsActive(privilege);

    /// <summary>今日每日奖励是否已领取（按 UTC+8 业务日）。</summary>
    /// <param name="role">角色或候选。</param><param name="config">固定配置。</param>
    /// <returns>已领取为真。</returns>
    public static bool IsDailyAwarded(RoleInfo role, GameConfig config)
    {
        _ = Parse(config);
        return role.Game.AIAssist.DailyAwardDate == TodayStamp();
    }

    /// <summary>当前激活轮次：actCnt+1，超过配置轮数沿用最后一轮（与客户端 e[round-1]||e[last] 一致）。</summary>
    /// <param name="state">角色智能辅助状态。</param><param name="parsed">配置快照。</param>
    /// <returns>1..N 的配置轮次编号。</returns>
    public static int CurrentRound(AIAssistStateInfo state, ParsedConfig parsed) =>
        Math.Clamp(state.ActivateCount + 1, 1, parsed.Rounds.Length);

    /// <summary>按个人开服日选择每日奖励档位（openDay 闭区间，与客户端 filterAwardByDay 匹配 openDayAddOne 一致）。</summary>
    /// <param name="personalOpenDay">角色个人开服日（一基，GameServer.openDayAddOne）。</param>
    /// <param name="daily">每日奖励配置。</param>
    /// <returns>命中的档位。</returns>
    public static DailyAwardTier SelectDailyTier(int personalOpenDay, DailyAwardRule daily)
    {
        foreach (DailyAwardTier tier in daily.Tiers)
            if (personalOpenDay >= tier.StartDay && personalOpenDay <= tier.EndDay)
                return tier;
        throw new GameplayException("智能辅助每日奖励当前开服日没有对应档位。");
    }

    /// <summary>构造 S168 s2cAIAssistInfo；三个字段均显式写出（含 0），客户端 postAiAssistantInfo 直接消费。</summary>
    /// <param name="role">角色或候选。</param><param name="config">固定配置。</param>
    /// <returns>可序列化的响应消息。</returns>
    public static AIAssistInfoResponse BuildInfo(RoleInfo role, GameConfig config)
    {
        ParsedConfig parsed = Parse(config);
        AIAssistStateInfo state = role.Game.AIAssist;
        return new AIAssistInfoResponse
        {
            ActCnt = state.ActivateCount,
            IsDailyAwarded = state.DailyAwardDate == TodayStamp() ? 1 : 0,
            Count = state.RenewCount
        };
    }

    /// <summary>给候选角色续上绑定有效期：从当前有效剩余期限顺延，否则从当前时刻起算。</summary>
    /// <param name="role">候选角色。</param><param name="privilegeId">256 普通渠道或 447 支付宝渠道。</param>
    /// <param name="days">持续天数（普通10/支付宝30）。</param>
    private static void GrantBinding(RoleInfo role, int privilegeId, int days)
    {
        if (days is <= 0 or > 3650)
            throw new InvalidDataException("智能辅助绑定天数配置无效。");
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        double end = now + 86400d * days;
        if (role.Game.Privileges.TryGetValue(privilegeId, out PrivilegeInfo? existing) && PrivilegeHelper.IsActive(existing))
            end = Math.Max(end, existing.EndTime + 86400d * days);
        role.Game.Privileges[privilegeId] = new PrivilegeInfo { Id = privilegeId, EndTime = end, Count = 0 };
    }

    /// <summary>读取非经验货币余额。</summary>
    /// <param name="role">角色或候选。</param><param name="currencyId">货币编号。</param>
    /// <returns>余额，缺失为零。</returns>
    private static long CurrencyAmount(RoleInfo role, int currencyId) =>
        role.Game.Currencies.FirstOrDefault(item => item.Type == currencyId)?.Amount ?? 0;

    /// <summary>C169 激活：必须系统 738 已开放且未绑定；按当前轮次校验并消耗灵符/登录天数后绑定 10 天。</summary>
    /// <param name="role">事务候选角色。</param><param name="config">固定配置。</param>
    /// <returns>激活描述（写日志用）。</returns>
    public static string Activate(RoleInfo role, GameConfig config)
    {
        ParsedConfig parsed = Parse(config);
        AIAssistStateInfo state = role.Game.AIAssist;
        if (IsBound(role))
            throw new GameplayException("智能辅助系统已绑定，无需重复激活。");
        if (!role.Game.OpenSystems.Contains(SystemId))
            throw new GameplayException("智能辅助系统尚未开放。");
        int round = CurrentRound(state, parsed);
        ActiveRound rule = parsed.Rounds[round - 1];
        if (rule.Kind == 1)
        {
            TaskHelper.Refresh(role, config);
            string key = $"SystemTypeTaskConfig/{LoginTaskGroup}/{LoginTaskIndex}/{LoginTaskId}";
            if (!role.Game.Tasks.TryGetValue(key, out TaskInfo? task) || task.Progress < LoginTaskTarget)
                throw new GameplayException("累计登录天数不满足。");
            state.ActivateCount = checked(Math.Min(999, state.ActivateCount + 1));
            GrantBinding(role, parsed.Normal.PrivilegeId, parsed.Normal.BindDays);
            return $"第{round}轮按任务96/1/1登录天数({task.Progress}/{LoginTaskTarget})激活，绑定{parsed.Normal.BindDays}天";
        }
        if (rule.Kind == 2)
        {
            int cost = rule.Values[0];
            if (CurrencyAmount(role, FreeLingFuCurrencyId) < cost)
                throw new GameplayException("灵符不足。");
            RewardHelper.Consume(role, config, [new RewardInfo(0, FreeLingFuCurrencyId, cost)]);
            state.ActivateCount = checked(Math.Min(999, state.ActivateCount + 1));
            GrantBinding(role, parsed.Normal.PrivilegeId, parsed.Normal.BindDays);
            return $"第{round}轮消耗灵符{cost}激活，绑定{parsed.Normal.BindDays}天";
        }
        throw new GameplayException("智能辅助激活条件尚未确认。");
    }

    /// <summary>C170 每日奖励：需已绑定且今日未领；按个人开服日档位通过邮件 685 发放并写今日日戳。</summary>
    /// <param name="role">事务候选角色。</param><param name="config">固定配置。</param>
    /// <returns>本次实际发放为真；同一业务日重复请求幂等返回假。</returns>
    public static bool ClaimDaily(RoleInfo role, GameConfig config)
    {
        ParsedConfig parsed = Parse(config);
        AIAssistStateInfo state = role.Game.AIAssist;
        if (!IsBound(role))
            throw new GameplayException("智能辅助系统尚未绑定，无法领取每日奖励。");
        int today = TodayStamp();
        if (state.DailyAwardDate == today)
            return false;
        DailyAwardTier tier = SelectDailyTier(role.PersonalOpenDay, parsed.Daily);
        // 投递键与日戳共用同一业务日；若同键邮件已存在则拒绝，不写日戳也不静默吞掉奖励。
        if (!MailHelper.Add(role, config, $"ai-assist:daily:{today}",
                "智能辅助系统每日奖励",
                $"智能辅助系统每日绑定奖励（个人开服第{role.PersonalOpenDay}天，邮件编号{parsed.Daily.MailId}）：今日奖励已随本邮件发放，请查收附件。",
                tier.Rewards))
            throw new GameplayException("今日智能辅助奖励邮件已存在，无法重复发放。");
        state.DailyAwardDate = today;
        return true;
    }

    /// <summary>判断充值 RechargeType.addUpRecharge 的 AddUp 类型是否为智能辅助付费礼包（48/118）。</summary>
    /// <param name="addUpType">param/10000 对应的 AddUp 类型。</param>
    /// <returns>属于智能辅助为真。</returns>
    public static bool IsAddUpType(int addUpType) => addUpType is NormalAddUpType or AlipayAddUpType;

    /// <summary>校验智能辅助付费直购的档位（仅 1）与 payId 是否匹配对应渠道配置。</summary>
    /// <param name="config">固定配置。</param><param name="addUpType">48 或 118。</param>
    /// <param name="giftId">档位编号（仅 1）。</param><param name="payId">支付编号。</param>
    public static void ValidatePurchase(GameConfig config, int addUpType, int giftId, int payId)
    {
        ParsedConfig parsed = Parse(config);
        if (!IsAddUpType(addUpType) || giftId != AddUpGiftId)
            throw new GameplayException("智能辅助礼包参数无效。");
        AddUpBinding binding = addUpType == NormalAddUpType ? parsed.Normal : parsed.Alipay;
        if (binding.PayId != payId)
            throw new GameplayException("智能辅助礼包与支付编号不匹配。");
    }

    /// <summary>
    /// 付费直购智能辅助：按客户端 isSysOpen(AddUpConfig.sysId=878) 选 reward 或 newReward 发货，
    /// 累加 renewCnt 并延长绑定 10 天（普通 48）或 30 天（支付宝 118）；真充累计由外层统一 AddPurchaseReal。
    /// </summary>
    /// <param name="role">事务候选角色。</param><param name="config">固定配置。</param>
    /// <param name="addUpType">48 或 118。</param><param name="giftId">档位编号。</param><param name="payId">支付编号。</param>
    public static void Purchase(RoleInfo role, GameConfig config, int addUpType, int giftId, int payId)
    {
        ValidatePurchase(config, addUpType, giftId, payId);
        ParsedConfig parsed = Parse(config);
        AddUpBinding binding = addUpType == NormalAddUpType ? parsed.Normal : parsed.Alipay;
        JsonElement rewards = binding.RewardChoiceSystemId > 0 && role.Game.OpenSystems.Contains(binding.RewardChoiceSystemId)
            ? binding.Reward : binding.NewReward;
        RewardHelper.Apply(role, config, RechargePurchaseHelper.ReadRewards(role, rewards));
        AIAssistStateInfo state = role.Game.AIAssist;
        state.RenewCount = checked(Math.Min(999, state.RenewCount + 1));
        GrantBinding(role, binding.PrivilegeId, binding.BindDays);
    }

    /// <summary>存档加载与保存时校验智能辅助状态与配置一致性。</summary>
    /// <param name="role">角色存档。</param><param name="config">固定配置。</param>
    public static void Validate(RoleInfo role, GameConfig config)
    {
        _ = Parse(config);
        role.Game.AIAssist.Validate();
        foreach (int id in new[] { PrivilegeId, AlipayPrivilegeId })
            if (role.Game.Privileges.TryGetValue(id, out PrivilegeInfo? privilege) &&
                (!double.IsFinite(privilege.EndTime) || privilege.EndTime < 0))
                throw new InvalidDataException("角色智能辅助绑定结束时间无效。");
    }

    /// <summary>只读诊断：配置解析结果、协议与客户端消费说明，不接受写操作。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>可序列化为 /api/ai-assist/status 的对象。</returns>
    public static object Status(GameConfig config)
    {
        try
        {
            ParsedConfig parsed = Parse(config);
            object? openSystem = null;
            if (config.Table("OpenSystemConfig").TryGetProperty(SystemId.ToString(CultureInfo.InvariantCulture),
                    out JsonElement entry) && entry.ValueKind == JsonValueKind.Object)
                openSystem = new
                {
                    id = SystemId,
                    funName = entry.TryGetProperty("funName", out JsonElement name) ? name.GetString() : "",
                    openlevel = entry.TryGetProperty("openlevel", out JsonElement level) ? level.GetInt32() : 0,
                    openday = entry.TryGetProperty("openday", out JsonElement day) ? day.GetInt32() : 0,
                    taskLimit = entry.TryGetProperty("taskLimit", out JsonElement tasks) ? tasks.GetRawText() : "[]"
                };
            return new
            {
                implemented = true,
                valid = true,
                systemId = SystemId,
                privilegeId = PrivilegeId,
                openDayRule = $"OpenSystemConfig[{SystemId}] 按个人开服日评估（不在 server-calendar-rules.systemIds）",
                openSystem,
                loginTask = new
                {
                    group = LoginTaskGroup, index = LoginTaskIndex, id = LoginTaskId,
                    type = LoginTaskType, target = LoginTaskTarget, eventKind = LoginTaskEventKind,
                    progressSource = "role.Game.RedPacketActivities.LoginDays（真人入游按个人开服日去重+1）"
                },
                activateRounds = parsed.Rounds.Select(rule => new
                {
                    round = rule.Round, kind = rule.Kind, values = rule.Values,
                    condition = rule.Kind == 1
                        ? $"任务 {LoginTaskGroup}/{LoginTaskIndex}/{LoginTaskId} 累计登录天数达到 {LoginTaskTarget}"
                        : $"消耗货币 {FreeLingFuCurrencyId}（MoneyConst.sponsor 灵符）{rule.Values[0]}"
                }).ToArray(),
                dailyAward = new
                {
                    mailId = parsed.Daily.MailId,
                    tiers = parsed.Daily.Tiers.Select(tier => new
                    {
                        openDay = new[] { tier.StartDay, tier.EndDay },
                        rewards = tier.Rewards.Select(reward => new
                        {
                            type = reward.Type, id = reward.Id, count = reward.Count
                        }).ToArray()
                    }).ToArray(),
                    rule = "客户端 filterAwardByDay(awards, GameServer.openDayAddOne) 按个人开服日闭区间选档；每业务日一次"
                },
                renewLimit = parsed.RenewLimit,
                dayOverride = new
                {
                    variable = DayOverrideVariable,
                    active = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(DayOverrideVariable)),
                    value = Environment.GetEnvironmentVariable(DayOverrideVariable) ?? ""
                },
                bindingDays = new
                {
                    normal = parsed.Normal.BindDays, alipay = parsed.Alipay.BindDays,
                    evidence = "LanguageConfig.aiAssistantTips2=绑定持续10天（普通）；aiAssistantTips6=绑定持续30天（支付宝）"
                },
                recharge = new
                {
                    type = RechargePurchaseHelper.AddUpRechargeType,
                    normal = new
                    {
                        addUpType = parsed.Normal.AddUpType, payId = parsed.Normal.PayId, rmb = parsed.Normal.Rmb,
                        param = parsed.Normal.AddUpType * 10000 + AddUpGiftId, bindDays = parsed.Normal.BindDays,
                        rewardChoiceSystemId = parsed.Normal.RewardChoiceSystemId
                    },
                    alipay = new
                    {
                        addUpType = parsed.Alipay.AddUpType, payId = parsed.Alipay.PayId, rmb = parsed.Alipay.Rmb,
                        param = parsed.Alipay.AddUpType * 10000 + AddUpGiftId, bindDays = parsed.Alipay.BindDays,
                        rewardChoiceSystemId = parsed.Alipay.RewardChoiceSystemId
                    }
                },
                protobuf = "S168 s2cAIAssistInfo{required int32 actCnt=1; required int32 isDailyAwarded=2; optional double count=3}",
                protocol = Protocol
            };
        }
        catch (Exception ex) when (ex is InvalidDataException or GameplayException or KeyNotFoundException
            or InvalidOperationException or FormatException or OverflowException)
        {
            return new
            {
                implemented = true,
                valid = false,
                systemId = SystemId,
                privilegeId = PrivilegeId,
                error = ex.Message,
                protocol = Protocol
            };
        }
    }

    /// <summary>读取对象内必需字段并校验为整数。</summary>
    /// <param name="row">配置对象。</param><param name="name">字段名。</param>
    /// <returns>整数值。</returns>
    private static int StrictInt(JsonElement row, string name)
    {
        if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty(name, out JsonElement value) ||
            value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int result))
            throw new InvalidDataException($"配置缺少整数 {name}。");
        return result;
    }

    /// <summary>读取对象内必需的非空数组字段。</summary>
    /// <param name="row">配置对象。</param><param name="name">字段名。</param><param name="context">错误上下文。</param>
    /// <returns>数组元素。</returns>
    private static JsonElement RequiredArray(JsonElement row, string name, string context)
    {
        if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty(name, out JsonElement value) ||
            value.ValueKind != JsonValueKind.Array || value.GetArrayLength() == 0)
            throw new InvalidDataException($"{context}.{name} 缺失或为空。");
        return value;
    }

    /// <summary>按数字键逐层读取配置对象。</summary>
    /// <param name="config">固定配置。</param><param name="table">表名。</param><param name="path">数字键路径。</param>
    /// <returns>目标节点。</returns>
    private static JsonElement Nested(GameConfig config, string table, params int[] path)
    {
        JsonElement node = config.Table(table);
        foreach (int key in path)
        {
            if (node.ValueKind != JsonValueKind.Object ||
                !node.TryGetProperty(key.ToString(CultureInfo.InvariantCulture), out node))
                throw new InvalidDataException($"{table} 缺少路径 {string.Join('/', path)}。");
        }
        return node;
    }
}
