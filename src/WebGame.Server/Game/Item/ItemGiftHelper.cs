using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WebGame.Server;

/// <summary>只解析有明确配置依据的礼包奖励，不扣物、保存或发送消息。</summary>
internal static partial class ItemGiftHelper
{
    private static readonly Regex Markup = new(@"\|C:[^&|]*&T:", RegexOptions.CultureInvariant);
    private static readonly Regex ProbabilityLine = new(
        @"(?m)^\s*(?<probability>\d+(?:\.\d+)?)\s*%\s*概率\s*(?:获得|获取|得到)?\s*(?<name>[^\r\n*×]+?)(?:\s*[*×]\s*(?<count>\d+百\d*万|\d+千万|\d+(?:\.\d+)?[万wW]?))?\s*$",
        RegexOptions.CultureInvariant);
    private static readonly HashSet<string> RewardFields = ["type", "id", "count"];
    private static readonly HashSet<string> OptionFields =
        ["itemid", "itemcount", "level", "zslimit", "job", "sex", "useGrid", "id", "type", "bindType"];

    /// <summary>读取直接奖励数组并按使用数量放大，拒绝带有未确认分支条件的条目。</summary>
    /// <param name="config">固定配置缓存，用于核对奖励编号。</param>
    /// <param name="entry">包含useArg数组的道具配置。</param>
    /// <param name="count">一次使用的正数数量，最大500。</param>
    /// <returns>全部经过编号、类型及数量校验的奖励。</returns>
    /// <exception cref="GameplayException">参数不完整、数量溢出或存在未知奖励字段。</exception>
    public static RewardInfo[] ResolveFixed(GameConfig config, JsonElement entry, int count)
    {
        ValidateCount(count);
        if (!entry.TryGetProperty("useArg", out JsonElement arguments))
            throw new GameplayException("礼包缺少固定奖励参数，物品已保留。");
        return ReadRewards(config, arguments, count);
    }

    /// <summary>按客户端原始一基索引读取自选项，职业筛选后也不得重新编号。</summary>
    /// <param name="role">独立角色快照，提供职业、性别事实。</param>
    /// <param name="config">固定配置缓存。</param>
    /// <param name="itemId">礼包配置编号。</param>
    /// <param name="count">本次使用数量，最大500。</param>
    /// <param name="selection">OptionalGiftConfig.options原数组中的一基索引。</param>
    /// <returns>该选项对应的实际物品奖励，保留中间道具而不以展示货币替换。</returns>
    /// <exception cref="GameplayException">选项越界、条件不符或包含尚未确认的特殊规则。</exception>
    public static RewardInfo[] ResolveOptional(RoleInfo role, GameConfig config, int itemId, int count,
        int selection)
    {
        ValidateCount(count);
        if (!config.Table("OptionalGiftConfig").TryGetProperty(
                itemId.ToString(CultureInfo.InvariantCulture), out JsonElement gift) ||
            !gift.TryGetProperty("options", out JsonElement options) ||
            options.ValueKind != JsonValueKind.Array ||
            selection < 1 || selection > options.GetArrayLength())
            throw new GameplayException("自选礼包选项无效，物品已保留。");

        JsonElement option = options[selection - 1];
        if (option.ValueKind != JsonValueKind.Object ||
            option.EnumerateObject().Any(field => !OptionFields.Contains(field.Name)))
            throw new GameplayException("该自选项包含尚未确认的附加规则，物品已保留。");
        // 选项职业语义与客户端 ChangeJobCC.getRewardJobArr(job, subJob) 一致：
        // 基础职业与 Number(job+"0"+subJob)（未转职 100/200/300 占位、转职分支 101..303）均可见可领；
        // 先前只接受 requiredJob==role.Job，会误拒已转职角色本分支的火龙铭纹·任选（41011-41019）。
        if (option.TryGetProperty("job", out JsonElement job) &&
            (!job.TryGetInt32(out int requiredJob) || !OptionalJobMatches(role, requiredJob)))
            throw new GameplayException("该自选奖励不适用于当前职业，物品已保留。");
        if (option.TryGetProperty("sex", out JsonElement sex) &&
            (!sex.TryGetInt32(out int requiredSex) || requiredSex != role.Sex))
            throw new GameplayException("该自选奖励不适用于当前性别，物品已保留。");
        // 当前选项level全为1且客户端未见消费，不能猜成角色最低等级条件。
        if (option.TryGetProperty("level", out JsonElement level) &&
            (!level.TryGetInt32(out int optionLevel) || optionLevel != 1))
            throw new GameplayException("该自选奖励的等级分支尚未恢复，物品已保留。");
        if (option.TryGetProperty("zslimit", out JsonElement reincarnation) &&
            (!reincarnation.TryGetInt32(out int requiredReincarnation) || requiredReincarnation != 0))
            throw new GameplayException("该自选奖励需要尚未接通的转生条件，物品已保留。");
        if (option.TryGetProperty("useGrid", out JsonElement grid) &&
            (!grid.TryGetInt32(out int useGrid) || useGrid is not (0 or 1)))
            throw new GameplayException("自选奖励格数参数无效，物品已保留。");
        // BagGift2Item的id/type只用于成长展示；绑定选项仍沿用RewardHelper的绑定发放。
        foreach (string field in new[] { "id", "type" })
            if (option.TryGetProperty(field, out JsonElement metadata) &&
                (!metadata.TryGetInt32(out int value) || value < 0))
                throw new GameplayException("自选奖励展示参数无效，物品已保留。");
        if (option.TryGetProperty("bindType", out JsonElement bind) &&
            (!bind.TryGetInt32(out int binding) || binding != 1))
            throw new GameplayException("该自选奖励的绑定规则尚未恢复，物品已保留。");
        if (!ReadInt(option, "itemid", out int rewardId) ||
            !ReadLong(option, "itemcount", out long rewardCount))
            throw new GameplayException("自选奖励配置不完整，物品已保留。");

        RewardInfo reward = new(1, rewardId, Scale(rewardCount, count));
        ValidateReward(config, reward);
        return [reward];
    }

    /// <summary>按客户端 ChangeJobCC.getRewardJobArr 规则判断自选选项的职业条件。</summary>
    /// <param name="role">独立角色快照，提供基础职业与首次转职分支。</param>
    /// <param name="requiredJob">OptionalGiftConfig.options[].job 原始值。</param>
    /// <returns>0、当前基础职业、或 job*100+subJob（含未转职 100/200/300 与转职 101..303）时返回true。</returns>
    private static bool OptionalJobMatches(RoleInfo role, int requiredJob)
    {
        if (requiredJob == 0 || requiredJob == role.Job)
            return true;
        return role.Job is 1 or 2 or 3 && role.Game.SubJob is >= 0 and <= 3 &&
            requiredJob == role.Job * 100 + role.Game.SubJob;
    }

    /// <summary>从明确文案与完整预览建立单项随机规则；缺失概率、候选或对应关系时拒绝猜测。</summary>
    /// <param name="config">固定配置缓存，用于核对预览奖励的真实名称。</param>
    /// <param name="entry">随机礼包配置，包括desc及awardPreview。</param>
    /// <param name="rule">解析成功后的独立奖励及整数权重。</param>
    /// <param name="reason">失败的具体原因；成功时为空字符串。</param>
    /// <returns>只有能够完整核对单次抽奖规则时返回true。</returns>
    public static bool TryResolveRandom(GameConfig config, JsonElement entry, out ItemRandomRule? rule,
        out string reason)
    {
        rule = null;
        reason = "随机礼包缺少可核对的完整候选或概率。";
        if (!entry.TryGetProperty("desc", out JsonElement rawDescription) ||
            rawDescription.ValueKind != JsonValueKind.String ||
            !entry.TryGetProperty("awardPreview", out JsonElement preview))
            return false;
        string description = PlainText(rawDescription.GetString()!);
        if (description.Contains("额外", StringComparison.Ordinal) ||
            description.Contains("必定", StringComparison.Ordinal) ||
            description.Contains("同时", StringComparison.Ordinal) ||
            description.Contains("最高", StringComparison.Ordinal))
        {
            reason = "礼包包含保底、额外奖励或范围预览，尚不能确定单次抽奖规则。";
            return false;
        }

        RewardInfo[] candidates;
        try { candidates = ReadRewards(config, preview, 1); }
        catch (GameplayException exception)
        {
            reason = exception.Message;
            return false;
        }
        if (candidates.Length < 2 || candidates.Distinct().Count() != candidates.Length)
        {
            reason = "随机礼包预览为空、只有一个候选或含重复候选。";
            return false;
        }

        MatchCollection explicitLines = ProbabilityLine.Matches(description);
        if (explicitLines.Count > 0)
        {
            if (explicitLines.Count != candidates.Length)
            {
                reason = "礼包说明中的概率条目数与预览候选数不同。";
                return false;
            }
            List<RewardInfo> resolved = [];
            List<int> weights = [];
            foreach (Match line in explicitLines)
            {
                if (!decimal.TryParse(line.Groups["probability"].Value, NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture, out decimal percentage) ||
                    percentage <= 0 || percentage > 100 || percentage * 10_000 != decimal.Truncate(percentage * 10_000))
                {
                    reason = "礼包概率不是可精确表示的正数百分比。";
                    return false;
                }
                long amount = 1;
                if (line.Groups["count"].Success &&
                    !TryParseFixedQuantity(line.Groups["count"].Value, out amount))
                {
                    reason = "礼包文案中的奖励数量无效。";
                    return false;
                }
                string name = line.Groups["name"].Value.Trim();
                RewardInfo[] matches = candidates.Where(candidate => candidate.Count == amount &&
                    RewardNameMatches(config, candidate, name, description)).ToArray();
                // 只接受唯一对应；名称、数量和编号不可凭数组位置拼接。
                if (matches.Length != 1 || resolved.Contains(matches[0]))
                {
                    reason = $"礼包文案奖励“{name}”不能唯一对应预览编号与数量。";
                    return false;
                }
                resolved.Add(matches[0]);
                weights.Add((int)(percentage * 10_000));
            }
            if (weights.Sum(weight => (long)weight) != 1_000_000)
            {
                reason = "礼包文案中的各项概率合计不是100%。";
                return false;
            }
            rule = new ItemRandomRule(resolved.ToArray(), weights.ToArray(),
                "ItemConfig.desc逐项名称、数量及百分比与awardPreview对应，按单次抽取一项恢复。");
            reason = "";
            return true;
        }

        // “各阶数均等”只说明等级组概率，不能直接扩展成每件装备等概率。
        // 100004/100006-100009/280411-280416/26120006-26120011 的明确等概率写法：
        // 概率相等/概率均相等 + 随机获得一件/一个/一种/N个、获得一件随机 或 下列一件。
        if (!Regex.IsMatch(description, @"概率均?相等", RegexOptions.CultureInvariant) ||
            description.Contains("各阶", StringComparison.Ordinal) ||
            description.Contains("各等级", StringComparison.Ordinal) ||
            !Regex.IsMatch(description, @"(?:随机获得|随机到)[^\r\n]*(?:一件|一个|一种|\d+个)|下列一件|获得一件随机",
                RegexOptions.CultureInvariant))
            return false;
        Match common = Regex.Match(description, @"均为\s*(\d+(?:\.\d+)?)\s*%",
            RegexOptions.CultureInvariant);
        if (common.Success &&
            (!decimal.TryParse(common.Groups[1].Value, NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out decimal percentageEach) ||
             percentageEach * candidates.Length != 100))
        {
            reason = "礼包统一概率与预览数量不能对应100%。";
            return false;
        }
        rule = new ItemRandomRule(candidates, Enumerable.Repeat(1, candidates.Length).ToArray(),
            "ItemConfig.desc明确下列候选随机获得一件且概率相等，候选来自awardPreview。");
        reason = "";
        return true;
    }

    /// <summary>每使用一个礼包独立抽取一次，合并同类奖励后返回，不修改角色。</summary>
    /// <param name="rule">已经完整验证的候选与正整数权重。</param>
    /// <param name="count">正数礼包数量，最大500。</param>
    /// <returns>按类型和编号合并后的奖励，数量相加使用溢出检查。</returns>
    /// <exception cref="GameplayException">规则损坏、数量过大或累计奖励溢出。</exception>
    public static RewardInfo[] Roll(ItemRandomRule rule, int count)
    {
        ValidateCount(count);
        if (rule.Rewards.Length < 2 || rule.Rewards.Length != rule.Weights.Length ||
            rule.Weights.Any(weight => weight <= 0))
            throw new GameplayException("随机礼包规则无效，物品已保留。");
        long total = rule.Weights.Sum(weight => (long)weight);
        Dictionary<(int Type, int Id), long> rewards = [];
        for (int roll = 0; roll < count; roll++)
        {
            long value = Random.Shared.NextInt64(total);
            for (int index = 0; index < rule.Weights.Length; index++)
            {
                value -= rule.Weights[index];
                if (value >= 0)
                    continue;
                RewardInfo reward = rule.Rewards[index];
                (int Type, int Id) key = (reward.Type, reward.Id);
                long current = rewards.GetValueOrDefault(key);
                if (reward.Count <= 0 || current > BagHelper.MaximumExactInteger - reward.Count)
                    throw new GameplayException("礼包累计奖励数量超出范围，物品已保留。");
                rewards[key] = current + reward.Count;
                break;
            }
        }
        return rewards.Select(reward => new RewardInfo(reward.Key.Type, reward.Key.Id, reward.Value)).ToArray();
    }

    // ===================== useType=1 固定奖励文案礼包 =====================
    private static readonly Regex FixedLead = new(
        @"^(?:打开|使用后|使用时可|打开后)(?:可)?获得[：:]?\s*(?<body>[\s\S]*)$", RegexOptions.CultureInvariant);
    private static readonly Regex FixedRandomHints = new(
        @"随机|概率|之一|中的一项|中的任一|以下任一|任一|机会|有可能|可能|额外|保底|必得|最高|最低|~|%|百分之|数值|\d+\s*-\s*\d+",
        RegexOptions.CultureInvariant);
    private static readonly Regex FixedMaterialLine = new(
        @"^\[(?<name>[^\]\d]+)\]\s*[*×]\s*(?<num>\d+)$", RegexOptions.CultureInvariant);
    private static readonly Regex FixedItemNameAndNumber = new(
        @"^(?<name>[^\s\d\[\]*×]+)\s*[*×]\s*(?<num>\d+)$", RegexOptions.CultureInvariant);
    private static readonly Regex FixedQuantityAndName = new(
        @"^(?<qty>\d+百\d*万|\d+千万|\d+(?:\.\d+)?[万千百wW]?)(?<name>[^\s\d\[\]*×]+)$",
        RegexOptions.CultureInvariant);
    private static readonly Regex FixedNameSuffix = new(
        @"[*×](?<num>\d+)$", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> FixedUseArgFields = ["dropId", "way", "show", "useGrid"];
    private static readonly ConcurrentDictionary<GameConfig, FixedNameIndex> FixedNameIndexes = [];

    private sealed record FixedNameIndex(
        IReadOnlyDictionary<string, int> MoneyNames, IReadOnlyDictionary<string, int> ItemNames);

    /// <summary>从明确写明固定奖励的说明解析礼包奖励，随机/范围/多选项文案一律保持预留。</summary>
    /// <param name="config">固定配置缓存，用于唯一匹配货币和物品名称。</param>
    /// <param name="entry">随机礼包 useType=1 的原始配置。</param>
    /// <param name="count">本次使用数量，结果按数量放大。</param>
    /// <param name="rewards">解析成功时按数量放大的固定奖励数组。</param>
    /// <param name="reason">失败时保留原预留分支的具体原因。</param>
    /// <returns>只有说明与名称均能完整核对时返回true。</returns>
    public static bool TryResolveFixedText(GameConfig config, JsonElement entry, int count,
        out RewardInfo[] rewards, out string reason)
    {
        rewards = [];
        reason = "该礼包描述不是明确的固定奖励。";
        if (count is < 1 or > 500 || !entry.TryGetProperty("useType", out JsonElement useType) ||
            useType.GetInt32() != 1 ||
            !entry.TryGetProperty("desc", out JsonElement rawDescription) ||
            rawDescription.ValueKind != JsonValueKind.String)
            return false;
        // useArg 只允许已核实的随机礼包公共字段，其它开关保持预留。
        if (entry.TryGetProperty("useArg", out JsonElement useArg) &&
            (useArg.ValueKind != JsonValueKind.Object ||
             useArg.EnumerateObject().Any(field => !FixedUseArgFields.Contains(field.Name))))
            return false;
        string description = PlainText(rawDescription.GetString()!);
        Match lead = FixedLead.Match(description);
        if (!lead.Success)
            return false;
        // 只要出现随机、概率、范围或多选字样就不按固定奖励处理，绝不猜测。
        if (FixedRandomHints.IsMatch(description))
        {
            reason = "礼包说明包含随机、概率、范围或多选字样，不能按固定奖励处理。";
            return false;
        }
        if (!TryReadFixedRewards(config, lead.Groups["body"].Value.Trim(), out List<RewardInfo> single,
                out reason))
            return false;
        // 道具名称明确写出 *数量 或 数量+资源名 时必须与说明解析结果一致。
        string entryName = entry.TryGetProperty("name", out JsonElement rawName) &&
            rawName.ValueKind == JsonValueKind.String ? PlainText(rawName.GetString()!).Trim() : "";
        if (entryName.Length > 0)
        {
            long nameAmount = 0;
            RewardInfo? nameTemplate = null;
            Match suffix = FixedNameSuffix.Match(entryName);
            if (suffix.Success)
            {
                string prefix = entryName[..suffix.Index].Trim();
                if (long.TryParse(suffix.Groups["num"].Value, NumberStyles.None, CultureInfo.InvariantCulture,
                        out nameAmount) && TryResolveFixedName(config, prefix, out RewardInfo template))
                    nameTemplate = template;
            }
            else
            {
                Match front = FixedQuantityAndName.Match(entryName);
                if (front.Success && TryParseFixedQuantity(front.Groups["qty"].Value, out nameAmount) &&
                    TryResolveFixedName(config, front.Groups["name"].Value, out RewardInfo template))
                    nameTemplate = template;
            }
            if (nameTemplate is not null)
            {
                RewardInfo expected = new(nameTemplate.Type, nameTemplate.Id, nameAmount);
                if (single.Count != 1 || single[0] != expected)
                {
                    reason = "道具名称标注的数量与说明解析出的固定奖励不一致。";
                    return false;
                }
            }
        }
        rewards = single.Select(reward => new RewardInfo(reward.Type, reward.Id, Scale(reward.Count, count)))
            .ToArray();
        reason = "";
        return true;
    }

    // ===================== useType=1 明确全量发放礼包（以下所有/全部） =====================
    private static readonly Regex AllRewardPhrase = new(
        @"(?:获得|获取|得到|领取)[^\r\n]{0,24}(?:以下\s*)?(?:所有|全部)\s*(?:极品|稀有|丰厚)?\s*(?:道具|宝贝|奖励|物品|装扮|材料)",
        RegexOptions.CultureInvariant);
    private static readonly Regex ListedRewardLine = new(
        @"^\s*(?<name>[^\r\n*×]+?)\s*[*×]\s*(?<num>\d+)\s*$", RegexOptions.CultureInvariant);

    /// <summary>按说明明确写出的“以下所有/全部”语义，把 awardPreview 的全部奖励一次发放。</summary>
    /// <param name="config">固定配置缓存，用于校验奖励编号。</param>
    /// <param name="entry">随机礼包 useType=1 的原始配置。</param>
    /// <param name="count">本次使用数量，结果按数量放大。</param>
    /// <param name="rewards">解析成功时按数量放大的全部奖励数组。</param>
    /// <param name="reason">失败时保留原预留分支的具体原因。</param>
    /// <returns>只有说明明确表示全量发放且预览完整可核对时返回true。</returns>
    public static bool TryResolveAllPreview(GameConfig config, JsonElement entry, int count,
        out RewardInfo[] rewards, out string reason)
    {
        rewards = [];
        reason = "该礼包描述不是明确的全量固定奖励。";
        if (count is < 1 or > 500 || !entry.TryGetProperty("useType", out JsonElement useType) ||
            useType.GetInt32() != 1 ||
            !entry.TryGetProperty("desc", out JsonElement rawDescription) ||
            rawDescription.ValueKind != JsonValueKind.String)
            return false;
        // useArg 只允许已核实的随机礼包公共字段，其它开关保持预留。
        if (entry.TryGetProperty("useArg", out JsonElement useArg) &&
            (useArg.ValueKind != JsonValueKind.Object ||
             useArg.EnumerateObject().Any(field => !FixedUseArgFields.Contains(field.Name))))
        {
            reason = "该礼包 useArg 含未确认的附加字段。";
            return false;
        }
        string description = PlainText(rawDescription.GetString()!);
        if (!AllRewardPhrase.IsMatch(description))
            return false;
        // 只要出现随机、概率、范围或多选字样就不按全量固定奖励处理，绝不猜测。
        if (FixedRandomHints.IsMatch(description))
        {
            reason = "礼包说明包含随机、概率、范围或多选字样，不能按全量固定奖励处理。";
            return false;
        }
        if (!entry.TryGetProperty("awardPreview", out JsonElement preview) ||
            preview.ValueKind != JsonValueKind.Array || preview.GetArrayLength() == 0)
        {
            reason = "礼包没有 awardPreview 奖励预览，无法核对全量奖励。";
            return false;
        }
        // 说明逐行写“名称*数量”时只核对行数与各项数量；宣传名与实际物品名可能不同，不按宣传名猜测。
        long[]? listed = ReadListedRewardQuantities(description);
        if (listed is not null)
        {
            long[] previewCounts = preview.EnumerateArray()
                .Select(item => item.ValueKind == JsonValueKind.Object &&
                    item.TryGetProperty("count", out JsonElement amount) && amount.TryGetInt64(out long parsed)
                    ? parsed : -1)
                .OrderBy(value => value).ToArray();
            if (listed.Length != preview.GetArrayLength() ||
                !listed.OrderBy(value => value).SequenceEqual(previewCounts))
            {
                reason = "礼包说明列出的奖励数量与实际预览不一致。";
                return false;
            }
        }
        RewardInfo[] parsedRewards;
        try { parsedRewards = ReadRewards(config, preview, count); }
        catch (GameplayException exception)
        {
            reason = exception.Message;
            return false;
        }
        rewards = parsedRewards;
        reason = "";
        return true;
    }

    /// <summary>读取说明逐行“名称*数量”的数量；没有逐行列表时返回null。</summary>
    /// <param name="description">已移除颜色标记的完整说明。</param>
    /// <returns>各行数量；没有数量行时为null。</returns>
    private static long[]? ReadListedRewardQuantities(string description)
    {
        List<long> amounts = [];
        foreach (string rawLine in description.Split('\n',
                     StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            Match line = ListedRewardLine.Match(rawLine);
            if (!line.Success ||
                !long.TryParse(line.Groups["num"].Value, NumberStyles.None, CultureInfo.InvariantCulture,
                    out long amount))
                continue;
            amounts.Add(amount);
        }
        return amounts.Count == 0 ? null : amounts.ToArray();
    }

    /// <summary>只读诊断：列出明确全量发放礼包解析覆盖与保留的“以下所有/全部”条目。</summary>
    /// <param name="config">固定配置缓存。</param>
    /// <returns>可序列化的实现范围、匹配清单和限制说明。</returns>
    public static object AllPreviewStatus(GameConfig config)
    {
        List<object> matched = [];
        List<object> rejected = [];
        foreach (JsonProperty property in config.Table("ItemConfig").EnumerateObject())
        {
            JsonElement entry = property.Value;
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("useType", out JsonElement type) ||
                type.GetInt32() != 1)
                continue;
            int itemId = entry.TryGetProperty("id", out JsonElement idValue) ? idValue.GetInt32() : 0;
            string name = entry.TryGetProperty("name", out JsonElement nameValue) ? nameValue.GetString() ?? "" : "";
            string desc = entry.TryGetProperty("desc", out JsonElement descValue) && descValue.ValueKind == JsonValueKind.String
                ? PlainText(descValue.GetString()!).Trim() : "";
            if (TryResolveAllPreview(config, entry, 1, out RewardInfo[] rewards, out string reason))
                matched.Add(new
                {
                    itemId, name,
                    rewards = rewards.Select(r => new { type = r.Type, id = r.Id, count = r.Count }).ToArray(),
                    desc
                });
            else if (desc.Contains("以下所有", StringComparison.Ordinal) ||
                     desc.Contains("以下全部", StringComparison.Ordinal))
                rejected.Add(new { itemId, name, reason, desc });
        }
        return new
        {
            implemented = "useType=1 明确全量发放礼包（说明含 获得/获取 + 以下所有/全部 道具/宝贝/奖励，且无随机/概率/多选字样；按 awardPreview 全部发放）",
            matchedCount = matched.Count,
            matched,
            rejectedCount = rejected.Count,
            rejected = rejected.Take(80).ToArray(),
            rules = new[]
            {
                "仅 useType=1 且 useArg 只允许 dropId/way/show/useGrid；必须存在可解析的 awardPreview。",
                "说明必须明确出现 获得/获取/得到/领取 + 以下所有/全部 + 道具/宝贝/奖励/物品/装扮/材料；整段含 随机/概率/之一/任一/可能/额外/保底/最高/最低/百分比/数字范围 一律拒绝。",
                "说明逐行列出 名称*数量 时，行数与排序后的各项数量必须与 awardPreview 一致（宣传名与实际物品名可不同，不按宣传名猜测）。",
                "运行时顺序：BuffItemHelper → TryResolveRandom → 神宝箱/元宝箱 → TryResolveFixedText（固定单/材料奖励）→ 本全量解析；前序已支持行为不变。",
                "未改游戏配置/decoded-config/WebRoot/proto/Generated/DB schema。"
            },
            limitations = new[]
            {
                "未登录线上 9377 抓包；依据本地 1460 ItemConfig.desc 与 awardPreview 核对。",
                "仅覆盖说明明确写 以下所有/全部 且带 awardPreview 的礼包；无 awardPreview 的转生饰品宝箱（280001-280030 等）因说明物品名在当前 decoded-config 无法匹配保持原预留拒绝。",
                "未写“所有/全部”的“使用后获得以下社交装扮”（22002/800219）与“以下任意一项”（400011）不纳入本规则，保持原预留拒绝。"
            }
        };
    }

    // ===================== useType=1 固定清单礼包（打开可获得以下极品道具：+ awardPreview 全量） =====================
    private static readonly Regex FixedListLead = new(
        @"^(?:[^，。\r\n]{1,40}，)?打开可获得以下极品道具[：:]$", RegexOptions.CultureInvariant);

    /// <summary>按说明“打开可获得以下极品道具：”的固定清单语义，把 awardPreview 的全部奖励一次发放。</summary>
    /// <param name="config">固定配置缓存，用于校验奖励编号。</param>
    /// <param name="entry">随机礼包 useType=1 的原始配置。</param>
    /// <param name="count">本次使用数量，结果按数量放大。</param>
    /// <param name="rewards">解析成功时按数量放大的全部奖励数组。</param>
    /// <param name="reason">失败时保留原预留分支的具体原因。</param>
    /// <returns>只有说明为固定清单句式且预览完整可核对时返回true。</returns>
    public static bool TryResolveFixedList(GameConfig config, JsonElement entry, int count,
        out RewardInfo[] rewards, out string reason)
    {
        rewards = [];
        reason = "该礼包描述不是明确的固定清单奖励。";
        if (count is < 1 or > 500 || !entry.TryGetProperty("useType", out JsonElement useType) ||
            useType.GetInt32() != 1 ||
            !entry.TryGetProperty("desc", out JsonElement rawDescription) ||
            rawDescription.ValueKind != JsonValueKind.String)
            return false;
        // useArg 只允许已核实的随机礼包公共字段，其它开关保持预留。
        if (entry.TryGetProperty("useArg", out JsonElement useArg) &&
            (useArg.ValueKind != JsonValueKind.Object ||
             useArg.EnumerateObject().Any(field => !FixedUseArgFields.Contains(field.Name))))
        {
            reason = "该礼包 useArg 含未确认的附加字段。";
            return false;
        }
        string description = PlainText(rawDescription.GetString()!).Trim();
        if (!FixedListLead.IsMatch(description))
            return false;
        // 只要出现随机、概率、范围或多选字样就不按固定清单奖励处理，绝不猜测。
        if (FixedRandomHints.IsMatch(description))
        {
            reason = "礼包说明包含随机、概率、范围或多选字样，不能按固定清单奖励处理。";
            return false;
        }
        if (!entry.TryGetProperty("awardPreview", out JsonElement preview) ||
            preview.ValueKind != JsonValueKind.Array || preview.GetArrayLength() == 0)
        {
            reason = "礼包没有 awardPreview 奖励预览，无法核对固定清单奖励。";
            return false;
        }
        HashSet<(int Type, int Id)> seen = [];
        foreach (JsonElement element in preview.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object ||
                element.EnumerateObject().Any(field => !RewardFields.Contains(field.Name)) ||
                !ReadInt(element, "type", out int type) || !ReadInt(element, "id", out int id) ||
                !ReadLong(element, "count", out long amount) || amount <= 0 || !seen.Add((type, id)))
            {
                reason = "礼包 awardPreview 含未知字段、非正数量或重复候选，无法核对固定清单奖励。";
                return false;
            }
        }
        RewardInfo[] parsedRewards;
        try { parsedRewards = ReadRewards(config, preview, count); }
        catch (GameplayException exception)
        {
            reason = exception.Message;
            return false;
        }
        rewards = parsedRewards;
        reason = "";
        return true;
    }

    /// <summary>只读诊断：列出固定清单礼包（打开可获得以下极品道具：）解析覆盖与保留条目。</summary>
    /// <param name="config">固定配置缓存。</param>
    /// <returns>可序列化的实现范围、匹配清单和限制说明。</returns>
    public static object FixedListStatus(GameConfig config)
    {
        List<object> matched = [];
        List<object> rejected = [];
        foreach (JsonProperty property in config.Table("ItemConfig").EnumerateObject())
        {
            JsonElement entry = property.Value;
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("useType", out JsonElement type) ||
                type.GetInt32() != 1)
                continue;
            int itemId = entry.TryGetProperty("id", out JsonElement idValue) ? idValue.GetInt32() : 0;
            string name = entry.TryGetProperty("name", out JsonElement nameValue) ? nameValue.GetString() ?? "" : "";
            string desc = entry.TryGetProperty("desc", out JsonElement descValue) && descValue.ValueKind == JsonValueKind.String
                ? PlainText(descValue.GetString()!).Trim() : "";
            if (TryResolveFixedList(config, entry, 1, out RewardInfo[] rewards, out string reason))
                matched.Add(new
                {
                    itemId, name,
                    rewards = rewards.Select(r => new { type = r.Type, id = r.Id, count = r.Count }).ToArray(),
                    desc
                });
            else if (FixedListLead.IsMatch(desc))
                rejected.Add(new { itemId, name, reason, desc });
        }
        return new
        {
            implemented = "useType=1 固定清单礼包（说明为 打开可获得以下极品道具： 且无随机/概率/范围/多选字样；按 awardPreview 全量发放并按使用数量放大）",
            matchedCount = matched.Count,
            matched,
            rejectedCount = rejected.Count,
            rejected = rejected.Take(80).ToArray(),
            rules = new[]
            {
                "仅 useType=1 且 useArg 只允许 dropId/way/show/useGrid；说明去颜色标记并 Trim 后须为 打开可获得以下极品道具： 或 <前缀>，打开可获得以下极品道具：。",
                "整段说明含 随机/概率/之一/一项/任一/可能/额外/保底/必得/最高/最低/范围/% 等字样一律不按固定清单处理；已由 FixedText/PairFixed/AllPreview 覆盖的礼包优先走既有分支。",
                "awardPreview 非空、每项仅允许 type/id/count、数量为正整数、候选不重复，且全部编号在 MoneyConfig/ItemConfig 存在；按本次使用数量放大。",
                "运行时顺序：BuffItemHelper → TryResolveRandom → 神宝箱/元宝箱 → TryResolveFixedText → TryResolvePairFixed → TryResolveAllPreview → 本固定清单解析 → TryResolveTruthBox → TryResolveGroupedRandom → TryResolveTieredRune；前序已支持礼包行为不变。",
                "未改游戏配置/decoded-config/WebRoot/proto/Generated/DB schema。"
            },
            limitations = new[]
            {
                "未登录线上 9377 抓包；依据本地 1460 ItemConfig.desc 与 awardPreview 核对。",
                "仅覆盖说明写 打开可获得以下极品道具： 且无随机/概率字样的 10478 武神个人·神殿宝箱、10479 武神个人·权柄宝箱；同系列 10473-10477 写 打开可随机获得以下极品道具，必得... 仍走原预留拒绝。",
                "10478 预览含 720300 武神殿秘宝（自身为随机秘宝），本规则只发放秘宝本身，不预开；10478/10479 说明前缀与名称错位按配置原文保留，不据此改写奖励。"
            }
        };
    }

    // ===================== useType=1 固定双物品宝袋（使用后可获得N个A和M个B：） =====================
    private static readonly Regex TwoItemBundleLead = new(
        @"^使用后可获得(?<qtyA>\d+)个(?<nameA>[^\r\n和，,：:]+?)和(?<qtyB>\d+)个(?<nameB>[^\r\n和，,：:]+?)[：:]?$",
        RegexOptions.CultureInvariant);

    /// <summary>按说明“使用后可获得N个A和M个B”核对并发放 awardPreview 的两项固定物品奖励。</summary>
    /// <param name="config">固定配置缓存，用于核对物品名称与编号。</param>
    /// <param name="entry">随机礼包 useType=1 的原始配置。</param>
    /// <param name="count">本次使用数量，结果按数量放大。</param>
    /// <param name="rewards">解析成功时按数量放大的两项物品奖励。</param>
    /// <param name="reason">失败时保留原预留分支的具体原因。</param>
    /// <returns>只有说明、预览数量与物品名称均可严格核对时返回 true。</returns>
    public static bool TryResolveTwoItemBundle(GameConfig config, JsonElement entry, int count,
        out RewardInfo[] rewards, out string reason)
    {
        rewards = [];
        reason = "该礼包描述不是明确的固定双物品奖励。";
        if (count is < 1 or > 500 || !entry.TryGetProperty("useType", out JsonElement useType) ||
            useType.GetInt32() != 1 ||
            !entry.TryGetProperty("desc", out JsonElement rawDescription) ||
            rawDescription.ValueKind != JsonValueKind.String)
            return false;
        // useArg 只允许已核实的随机礼包公共字段，其它开关保持预留。
        if (entry.TryGetProperty("useArg", out JsonElement useArg) &&
            (useArg.ValueKind != JsonValueKind.Object ||
             useArg.EnumerateObject().Any(field => !FixedUseArgFields.Contains(field.Name))))
        {
            reason = "该礼包 useArg 含未确认的附加字段。";
            return false;
        }
        string description = PlainText(rawDescription.GetString()!).Trim();
        Match lead = TwoItemBundleLead.Match(description);
        if (!lead.Success)
            return false;
        // 只要出现随机、概率、范围或多选字样就不按固定双物品奖励处理，绝不猜测。
        if (FixedRandomHints.IsMatch(description))
        {
            reason = "礼包说明包含随机、概率、范围或多选字样，不能按固定双物品奖励处理。";
            return false;
        }
        if (!long.TryParse(lead.Groups["qtyA"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out long qtyA) ||
            qtyA <= 0 ||
            !long.TryParse(lead.Groups["qtyB"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out long qtyB) ||
            qtyB <= 0)
        {
            reason = "礼包说明标注的物品数量无法核对。";
            return false;
        }
        if (!entry.TryGetProperty("awardPreview", out JsonElement preview) ||
            preview.ValueKind != JsonValueKind.Array || preview.GetArrayLength() != 2)
        {
            reason = "礼包 awardPreview 不是恰好两项奖励，无法核对固定双物品奖励。";
            return false;
        }
        foreach (JsonElement element in preview.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object ||
                element.EnumerateObject().Any(field => !RewardFields.Contains(field.Name)) ||
                !ReadInt(element, "type", out int type) || type != 1 ||
                !ReadInt(element, "id", out int id) ||
                !ReadLong(element, "count", out long amount) || amount <= 0)
            {
                reason = "礼包 awardPreview 必须恰好为两项物品(type=1,数量>0)且字段仅 type/id/count。";
                return false;
            }
        }
        RewardInfo[] parsed;
        try { parsed = ReadRewards(config, preview, 1); }
        catch (GameplayException exception)
        {
            reason = exception.Message;
            return false;
        }
        if (parsed.Length != 2 || parsed[0].Id == parsed[1].Id || parsed.Any(reward => reward.Type != 1))
        {
            reason = "礼包 awardPreview 必须为两项不同物品。";
            return false;
        }
        string copyA = lead.Groups["nameA"].Value.Trim();
        string copyB = lead.Groups["nameB"].Value.Trim();
        RewardInfo? first = parsed.FirstOrDefault(reward =>
            reward.Count == qtyA && string.Equals(ItemDisplayName(config, reward), copyA, StringComparison.Ordinal));
        RewardInfo? second = parsed.FirstOrDefault(reward =>
            reward.Count == qtyB && string.Equals(ItemDisplayName(config, reward), copyB, StringComparison.Ordinal));
        if (first is null || second is null || first.Id == second.Id)
        {
            reason = $"礼包说明“{qtyA}个{copyA}和{qtyB}个{copyB}”与 awardPreview 物品名称或数量不一致。";
            return false;
        }
        rewards = parsed.Select(reward => new RewardInfo(reward.Type, reward.Id, Scale(reward.Count, count)))
            .ToArray();
        reason = "";
        return true;
    }

    /// <summary>只读诊断：列出固定双物品宝袋（使用后可获得N个A和M个B）的解析覆盖与拒绝项。</summary>
    /// <param name="config">固定配置缓存。</param>
    /// <returns>可序列化的实现范围、匹配清单和限制说明。</returns>
    public static object TwoItemBundleStatus(GameConfig config)
    {
        List<object> matched = [];
        List<object> rejected = [];
        foreach (JsonProperty property in config.Table("ItemConfig").EnumerateObject())
        {
            JsonElement entry = property.Value;
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("useType", out JsonElement type) ||
                type.GetInt32() != 1)
                continue;
            int itemId = entry.TryGetProperty("id", out JsonElement idValue) ? idValue.GetInt32() : 0;
            string name = entry.TryGetProperty("name", out JsonElement nameValue) ? nameValue.GetString() ?? "" : "";
            string desc = entry.TryGetProperty("desc", out JsonElement descValue) &&
                          descValue.ValueKind == JsonValueKind.String ? PlainText(descValue.GetString()!).Trim() : "";
            Match lead = TwoItemBundleLead.Match(desc);
            if (!lead.Success)
                continue;
            if (TryResolveTwoItemBundle(config, entry, 1, out RewardInfo[] rewards, out string reason))
                matched.Add(new
                {
                    itemId, name,
                    copyA = lead.Groups["nameA"].Value.Trim(),
                    qtyA = lead.Groups["qtyA"].Value,
                    copyB = lead.Groups["nameB"].Value.Trim(),
                    qtyB = lead.Groups["qtyB"].Value,
                    rewards = rewards.Select(reward => new
                    {
                        type = reward.Type, id = reward.Id, count = reward.Count,
                        name = ItemDisplayName(config, reward)
                    }).ToArray(),
                    desc
                });
            else
                rejected.Add(new { itemId, name, reason, desc });
        }
        return new
        {
            implemented = "useType=1 固定双物品宝袋：说明“使用后可获得<N>个<物品A>和<M>个<物品B>：”（无随机/概率字样）；awardPreview 恰好两项不同物品(type=1,数量>0)，名称与数量须与说明一致，按使用数量放大、不预开物品。",
            matchedCount = matched.Count,
            matched,
            rejectedCount = rejected.Count,
            rejected = rejected.Take(40).ToArray(),
            rules = new[]
            {
                "仅 useType=1 且 useArg 只允许 dropId/way/show/useGrid；说明去颜色标记并 Trim 后须匹配 使用后可获得<N>个<物品A>和<M>个<物品B>：。",
                "说明出现 随机/概率/之一/任一/可能/额外/保底/必得/最高/最低/范围/% 等字样一律不按固定双物品处理；已由前序分支覆盖的礼包保持前序优先级。",
                "awardPreview 必须恰好2项且字段仅 type/id/count、两项均为 type=1、数量>0、编号不同且存在；两项物品的真实名称与数量须与说明完全一致（顺序可互换），按本次使用数量放大。",
                "运行时顺序：BuffItemHelper → TryResolveRandom → 神宝箱/元宝箱 → TryResolveFixedText → TryResolvePairFixed → TryResolveAllPreview → TryResolveFixedList → 本固定双物品解析 → TryResolveTruthBox → TryResolveGroupedRandom → TryResolveTieredRune；前序已支持礼包行为不变。",
                "未改游戏配置/decoded-config/WebRoot/proto/Generated/DB schema。"
            },
            limitations = new[]
            {
                "未登录线上 9377 抓包；依据本地 1460 ItemConfig.desc/awardPreview 与同版本客户端 C3/8 协议核对。",
                "仅覆盖“使用后可获得N个A和M个B：”模板；当前 1 条：43104 刻印石宝袋（20个剑甲刻印石 13441 + 30个首饰刻印石 13442）。",
                "同系列 43022-43025 封神圣装随机箱写“有5%概率直接获得A或B”属保底+概率，不纳入本规则保持原预留拒绝；43027-43031 仙环/魔环随机箱为逐行概率文案，由 TryResolveXianhuanBox 单独处理。"
            }
        };
    }

    // ===================== useType=1 固定两项礼包（打开后可获得<资源>和一个<物品>） =====================
    private static readonly Regex PairFixedLead = new(
        @"^打开后可获得(?<resource>[^\r\n和]+?)和一个(?<item>[^\r\n]+?)[。!！]?$", RegexOptions.CultureInvariant);
    private static readonly string[] PairCurrencyModifiers = ["大额", "海量", "大量", "巨额", "流通", "绑定", "非绑"];

    /// <summary>按说明“打开后可获得&lt;货币&gt;和一个&lt;物品&gt;”核对并发放 awardPreview 的固定两项奖励。</summary>
    /// <param name="config">固定配置缓存，用于核对货币与物品名称。</param>
    /// <param name="entry">随机礼包 useType=1 的原始配置。</param>
    /// <param name="count">本次使用数量，结果按数量放大。</param>
    /// <param name="rewards">解析成功时按数量放大的两项奖励。</param>
    /// <param name="reason">失败时保留原预留分支的具体原因。</param>
    /// <returns>只有说明、预览数量与货币/物品名称均可严格核对时返回 true。</returns>
    public static bool TryResolvePairFixed(GameConfig config, JsonElement entry, int count,
        out RewardInfo[] rewards, out string reason)
    {
        rewards = [];
        reason = "该礼包描述不是明确的固定两项奖励。";
        if (count is < 1 or > 500 || !entry.TryGetProperty("useType", out JsonElement useType) ||
            useType.GetInt32() != 1 ||
            !entry.TryGetProperty("desc", out JsonElement rawDescription) ||
            rawDescription.ValueKind != JsonValueKind.String)
            return false;
        // useArg 只允许已核实的随机礼包公共字段，其它开关保持预留。
        if (entry.TryGetProperty("useArg", out JsonElement useArg) &&
            (useArg.ValueKind != JsonValueKind.Object ||
             useArg.EnumerateObject().Any(field => !FixedUseArgFields.Contains(field.Name))))
        {
            reason = "该礼包 useArg 含未确认的附加字段。";
            return false;
        }
        string description = PlainText(rawDescription.GetString()!).Trim();
        Match lead = PairFixedLead.Match(description);
        if (!lead.Success)
            return false;
        // 只要出现随机、概率、范围或多选字样就不按固定两项奖励处理，绝不猜测。
        if (FixedRandomHints.IsMatch(description))
        {
            reason = "礼包说明包含随机、概率、范围或多选字样，不能按固定两项奖励处理。";
            return false;
        }
        if (!entry.TryGetProperty("awardPreview", out JsonElement preview) ||
            preview.ValueKind != JsonValueKind.Array || preview.GetArrayLength() != 2)
        {
            reason = "礼包 awardPreview 不是恰好两项奖励，无法核对固定两项奖励。";
            return false;
        }
        RewardInfo[] parsed;
        try { parsed = ReadRewards(config, preview, 1); }
        catch (GameplayException exception)
        {
            reason = exception.Message;
            return false;
        }
        RewardInfo? currency = parsed.FirstOrDefault(reward => reward.Type == 0);
        RewardInfo? item = parsed.FirstOrDefault(reward => reward.Type == 1);
        if (currency is null || item is null || parsed.Count(reward => reward.Type == 0) != 1 ||
            parsed.Count(reward => reward.Type == 1) != 1 || currency.Count <= 0 || item.Count != 1)
        {
            reason = "礼包 awardPreview 必须恰好为一项货币(数量>0)与一项物品(数量=1)。";
            return false;
        }
        string currencyName = ItemDisplayName(config, currency);
        string itemName = ItemDisplayName(config, item);
        string resource = lead.Groups["resource"].Value.Trim();
        string copyItem = lead.Groups["item"].Value.Trim();
        if (!PairCurrencyNameMatches(resource, currencyName))
        {
            reason = $"礼包资源“{resource}”与 awardPreview 货币“{currencyName}”不一致。";
            return false;
        }
        if (!PairItemNameMatches(copyItem, itemName))
        {
            reason = $"礼包物品“{copyItem}”与 awardPreview 物品“{itemName}”不一致。";
            return false;
        }
        rewards = parsed.Select(reward => new RewardInfo(reward.Type, reward.Id, Scale(reward.Count, count)))
            .ToArray();
        reason = "";
        return true;
    }

    private static string NormalizePairCurrency(string name)
    {
        string result = name.Trim();
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (string modifier in PairCurrencyModifiers)
            {
                if (result.Length > modifier.Length && result.StartsWith(modifier, StringComparison.Ordinal))
                {
                    result = result[modifier.Length..];
                    changed = true;
                    break;
                }
            }
        }
        return result;
    }

    private static bool PairCurrencyNameMatches(string copy, string actual)
    {
        string left = NormalizePairCurrency(copy);
        string right = NormalizePairCurrency(actual);
        return left.Length > 0 && string.Equals(left, right, StringComparison.Ordinal);
    }

    private static bool PairItemNameMatches(string copy, string actual)
    {
        if (string.Equals(copy, actual, StringComparison.Ordinal))
            return true;
        // 只允许文案“X宝箱”对应实际物品“X箱”（如 八奇技自选宝箱 ↔ 八奇技自选箱）。
        return copy.EndsWith("宝箱", StringComparison.Ordinal) && actual.Length >= 2 &&
            actual.EndsWith("箱", StringComparison.Ordinal) &&
            string.Equals(copy[..^2], actual[..^1], StringComparison.Ordinal);
    }

    /// <summary>只读诊断：列出固定两项礼包（打开后可获得&lt;资源&gt;和一个&lt;物品&gt;）的解析覆盖与拒绝项。</summary>
    /// <param name="config">固定配置缓存。</param>
    /// <returns>可序列化的实现范围、匹配清单和限制说明。</returns>
    public static object PairFixedStatus(GameConfig config)
    {
        List<object> matched = [];
        List<object> rejected = [];
        foreach (JsonProperty property in config.Table("ItemConfig").EnumerateObject())
        {
            JsonElement entry = property.Value;
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("useType", out JsonElement type) ||
                type.GetInt32() != 1)
                continue;
            int itemId = entry.TryGetProperty("id", out JsonElement idValue) ? idValue.GetInt32() : 0;
            string name = entry.TryGetProperty("name", out JsonElement nameValue) ? nameValue.GetString() ?? "" : "";
            string desc = entry.TryGetProperty("desc", out JsonElement descValue) &&
                          descValue.ValueKind == JsonValueKind.String ? PlainText(descValue.GetString()!).Trim() : "";
            Match lead = PairFixedLead.Match(desc);
            if (!lead.Success)
                continue;
            if (TryResolvePairFixed(config, entry, 1, out RewardInfo[] rewards, out string reason))
                matched.Add(new
                {
                    itemId, name,
                    resource = lead.Groups["resource"].Value.Trim(),
                    copyItem = lead.Groups["item"].Value.Trim(),
                    rewards = rewards.Select(reward => new
                    {
                        type = reward.Type, id = reward.Id, count = reward.Count,
                        name = ItemDisplayName(config, reward)
                    }).ToArray(),
                    desc
                });
            else
                rejected.Add(new { itemId, name, reason, desc });
        }
        return new
        {
            implemented = "useType=1 固定两项礼包：说明“打开后可获得<资源>和一个<物品>”，无随机/概率字样；awardPreview 恰好一项货币(数量>0) + 一项物品(数量1)，按预览精确发放并按使用数量放大；物品名允许文案“X宝箱”对应实际“X箱”，货币名允许大额/海量/大量/巨额/流通/绑定/非绑修饰前缀。",
            matchedCount = matched.Count,
            matched,
            rejectedCount = rejected.Count,
            rejected = rejected.Take(40).ToArray(),
            rules = new[]
            {
                "仅 useType=1 且 useArg 只允许 dropId/way/show/useGrid；说明整段匹配 打开后可获得<资源>和一个<物品>。",
                "说明出现 随机/概率/之一/任一/可能/范围/百分比 等字样一律拒绝；awardPreview 必须恰好2项且字段仅 type/id/count。",
                "awardPreview 必须恰好一项货币(type=0,count>0)与一项物品(type=1,count=1)；货币与物品名称去除已知修饰前缀后须与文案一致；只发放预览本身，不预开子宝箱/自选箱。",
                "运行时顺序：BuffItemHelper → TryResolveRandom → 神宝箱/元宝箱 → TryResolveFixedText → 本固定两项解析 → TryResolveAllPreview → TryResolveTruthBox → TryResolveGroupedRandom；前序已支持礼包行为不变。",
                "未改游戏配置/decoded-config/WebRoot/proto/Generated/DB schema。"
            },
            limitations = new[]
            {
                "未登录线上 9377 抓包；依据本地 1460 ItemConfig.desc/awardPreview、MoneyConfig 名称与同版本客户端 C3/8 协议核对。",
                "仅覆盖“打开后可获得<资源>和一个<物品>”模板；当前 6 条：10703-10706 初级/中级/高级/超级神技宝箱（货币2 流通灵符 + 10702 八奇技自选箱）、10780 特级神技宝箱（货币33 灵符 + 2000701 八奇技の风后奇门）、10781 究极神技宝箱（货币33 灵符 + 2000801 八奇技の炁体源流）。",
                "10702 八奇技自选箱含 6 个八奇技候选（2000101..2000601），仅发放到账不预开自选；2000701/2000801 为 1 阶风后奇门/炁体源流，仅发放到账。"
            }
        };
    }

    // ===================== useType=1 天罚殿悬赏宝箱（必得奖励 + 神雷真言分组概率） =====================
    private static readonly Regex TruthBoxLead = new(
        @"^使用后必得(?<name>[^\s*×]+?)\s*[*×]\s*(?<num>\d+)和(?<series>[^\s\d]+?)神雷随机(?<level>\d+)(?:~(?<maxLevel>\d+))?品真言\s*[*×]\s*(?<truthCount>\d+)\s*$",
        RegexOptions.CultureInvariant);
    private static readonly Regex TruthBoxProbabilityLine = new(
        @"^(?<probability>\d+(?:\.\d+)?)\s*%\s*概率获得(?<level>\d+)品真言$", RegexOptions.CultureInvariant);
    private static readonly Regex TruthWordItemName = new(
        @"^\[雷帝真言\](?<series>[^·]+)·(?<attribute>.+)$", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> TruthBoxUseArgFields = ["dropId", "way", "show", "useGrid"];

    /// <summary>解析天罚殿悬赏宝箱：必得固定货币，再按品级概率且组内等概率抽取一个雷帝真言。</summary>
    /// <param name="config">固定配置缓存，用于校验固定奖励与真言候选。</param>
    /// <param name="entry">随机礼包 useType=1 的原始配置。</param>
    /// <param name="count">本次使用数量，固定奖励按数量放大。</param>
    /// <param name="fixedRewards">解析成功时的必得奖励（已按数量放大）。</param>
    /// <param name="rule">解析成功时的真言候选与整数权重（每个礼包独立抽一次）。</param>
    /// <param name="reason">失败时保留原预留分支的具体原因。</param>
    /// <returns>只有说明、概率行与 awardPreview 同系列品级分组全部核对一致时返回true。</returns>
    public static bool TryResolveTruthBox(GameConfig config, JsonElement entry, int count,
        out RewardInfo[] fixedRewards, out ItemRandomRule? rule, out string reason)
    {
        fixedRewards = [];
        rule = null;
        reason = "该礼包不是可核对的天罚殿悬赏宝箱。";
        if (count is < 1 or > 500 || !entry.TryGetProperty("useType", out JsonElement useType) ||
            useType.GetInt32() != 1 ||
            !entry.TryGetProperty("desc", out JsonElement rawDescription) ||
            rawDescription.ValueKind != JsonValueKind.String)
            return false;
        // useArg 只允许已核实的随机礼包公共字段，其它开关保持预留。
        if (entry.TryGetProperty("useArg", out JsonElement useArg) &&
            (useArg.ValueKind != JsonValueKind.Object ||
             useArg.EnumerateObject().Any(field => !TruthBoxUseArgFields.Contains(field.Name))))
        {
            reason = "该礼包 useArg 含未确认的附加字段。";
            return false;
        }
        string description = PlainText(rawDescription.GetString()!);
        string[] lines = description.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0)
            return false;
        Match lead = TruthBoxLead.Match(lines[0]);
        if (!lead.Success)
            return false;
        if (!TryParseFixedQuantity(lead.Groups["num"].Value, out long currencyAmount) ||
            !TryParseFixedQuantity(lead.Groups["truthCount"].Value, out long truthCount) ||
            truthCount != 1 || currencyAmount <= 0)
        {
            reason = "天罚殿悬赏宝箱的固定奖励或真言数量格式不在已核实范围内。";
            return false;
        }
        string fixedName = lead.Groups["name"].Value.Trim();
        // 固定奖励名称必须唯一匹配货币或物品配置；当前配置为灵符(货币33)。
        if (!TryResolveFixedName(config, fixedName, out RewardInfo currencyTemplate))
        {
            reason = $"天罚殿悬赏宝箱的固定奖励“{fixedName}”无法唯一匹配。";
            return false;
        }
        if (!int.TryParse(lead.Groups["level"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int minLevel) ||
            minLevel < 1)
            return false;
        int maxLevel = minLevel;
        if (lead.Groups["maxLevel"].Success &&
            (!int.TryParse(lead.Groups["maxLevel"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out maxLevel) ||
             maxLevel < minLevel))
            return false;
        int levelCount = maxLevel - minLevel + 1;
        if (levelCount > 5)
        {
            reason = "天罚殿悬赏宝箱的品级范围超出已核实范围。";
            return false;
        }
        string series = lead.Groups["series"].Value.Trim();
        // 概率行：单层箱没有概率行时默认100%取唯一品级；多层箱必须逐档列出且合计100%。
        Dictionary<int, decimal> probabilities = [];
        if (lines.Length == 1)
        {
            if (levelCount != 1)
            {
                reason = "天罚殿悬赏宝箱包含多档品级但说明未列出概率。";
                return false;
            }
            probabilities[minLevel] = 100m;
        }
        else
        {
            foreach (string line in lines.Skip(1))
            {
                Match probabilityLine = TruthBoxProbabilityLine.Match(line);
                if (!probabilityLine.Success ||
                    !int.TryParse(probabilityLine.Groups["level"].Value, NumberStyles.None,
                        CultureInfo.InvariantCulture, out int level) ||
                    level < minLevel || level > maxLevel || probabilities.ContainsKey(level) ||
                    !decimal.TryParse(probabilityLine.Groups["probability"].Value, NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture, out decimal percentage) ||
                    percentage <= 0 || percentage > 100 || percentage * 100 != decimal.Truncate(percentage * 100))
                {
                    reason = "天罚殿悬赏宝箱的概率行不完整、重复、越界或精度未确认。";
                    return false;
                }
                probabilities[level] = percentage;
            }
            if (probabilities.Count != levelCount || probabilities.Values.Sum() != 100m)
            {
                reason = "天罚殿悬赏宝箱的概率档位数或合计不是100%。";
                return false;
            }
        }
        // awardPreview 必须按品级分组：同系列 [雷帝真言]<系列>·<属性>、quality=品级+1、每组候选数相同且属性不重复。
        if (!entry.TryGetProperty("awardPreview", out JsonElement preview) ||
            preview.ValueKind != JsonValueKind.Array || preview.GetArrayLength() == 0)
        {
            reason = "天罚殿悬赏宝箱缺少 awardPreview，无法核对真言候选。";
            return false;
        }
        Dictionary<int, List<RewardInfo>> groups = [];
        Dictionary<int, HashSet<string>> attributes = [];
        foreach (JsonElement candidate in preview.EnumerateArray())
        {
            if (candidate.ValueKind != JsonValueKind.Object ||
                candidate.EnumerateObject().Any(field => !RewardFields.Contains(field.Name)) ||
                !ReadInt(candidate, "type", out int type) || type != 1 ||
                !ReadInt(candidate, "id", out int id) ||
                !ReadLong(candidate, "count", out long candidateCount) || candidateCount != truthCount)
            {
                reason = "天罚殿悬赏宝箱预览候选字段或数量不在已核实范围内。";
                return false;
            }
            RewardInfo reward = new(type, id, truthCount);
            ValidateReward(config, reward);
            JsonElement itemEntry = config.Table("ItemConfig").GetProperty(id.ToString(CultureInfo.InvariantCulture));
            string itemName = itemEntry.TryGetProperty("name", out JsonElement rawName) &&
                              rawName.ValueKind == JsonValueKind.String ? PlainText(rawName.GetString()!).Trim() : "";
            Match nameMatch = TruthWordItemName.Match(itemName);
            if (!nameMatch.Success || nameMatch.Groups["series"].Value != series ||
                !itemEntry.TryGetProperty("quality", out JsonElement rawQuality) ||
                !rawQuality.TryGetInt32(out int quality))
            {
                reason = $"天罚殿悬赏宝箱候选 {id} 不是“{series}”系列雷帝真言。";
                return false;
            }
            int level = quality - 1;
            if (level < minLevel || level > maxLevel)
            {
                reason = $"天罚殿悬赏宝箱候选 {id} 的 quality 不在品级范围内。";
                return false;
            }
            if (!groups.TryGetValue(level, out List<RewardInfo>? group))
            {
                group = [];
                groups[level] = group;
                attributes[level] = [];
            }
            if (!attributes[level].Add(nameMatch.Groups["attribute"].Value) || group.Contains(reward))
            {
                reason = $"天罚殿悬赏宝箱品级 {level} 的候选出现重复属性或编号。";
                return false;
            }
            group.Add(reward);
        }
        if (groups.Count != levelCount || Enumerable.Range(minLevel, levelCount).Any(level => !groups.ContainsKey(level)))
        {
            reason = "天罚殿悬赏宝箱预览未覆盖全部概率品级。";
            return false;
        }
        int[] groupSizes = groups.OrderBy(pair => pair.Key).Select(pair => pair.Value.Count).ToArray();
        if (groupSizes.Distinct().Count() != 1 || groupSizes[0] < 2)
        {
            reason = "天罚殿悬赏宝箱各品级的真言候选数量不一致或不足两个。";
            return false;
        }
        // 各品级必须包含同一组属性（当前为6种），否则组内等概率语义不能核对。
        string firstAttributes = string.Join("\u0001", attributes[minLevel].OrderBy(value => value, StringComparer.Ordinal));
        if (Enumerable.Range(minLevel, levelCount).Any(level =>
                string.Join("\u0001", attributes[level].OrderBy(value => value, StringComparer.Ordinal)) != firstAttributes))
        {
            reason = "天罚殿悬赏宝箱各品级的真言属性集合不一致。";
            return false;
        }
        List<RewardInfo> candidates = [];
        List<int> weights = [];
        foreach (int level in Enumerable.Range(minLevel, levelCount))
        {
            // 每个候选取权重=百分比×100（整数），组内等概率：组权重=百分比×100×组内数量。
            int weight = (int)(probabilities[level] * 100);
            foreach (RewardInfo candidate in groups[level])
            {
                candidates.Add(candidate);
                weights.Add(weight);
            }
        }
        RewardInfo fixedReward = new(currencyTemplate.Type, currencyTemplate.Id, Scale(currencyAmount, count));
        ValidateReward(config, fixedReward);
        fixedRewards = [fixedReward];
        rule = new ItemRandomRule(candidates.ToArray(), weights.ToArray(),
            "天罚殿悬赏宝箱：说明写明“使用后必得<固定奖励>*N和<系列>神雷随机X~Y品真言*1”与逐档概率，awardPreview为同系列[雷帝真言]各品级6属性且quality=品级+1；每次先发必得奖励，再按品级概率×组内等概率抽1个真言。");
        reason = "";
        return true;
    }

    /// <summary>只读诊断：列出天罚殿悬赏宝箱（必得奖励 + 神雷真言分组概率）的解析覆盖与拒绝项。</summary>
    /// <param name="config">固定配置缓存。</param>
    /// <returns>可序列化的实现范围、匹配清单和限制说明；不写角色数据。</returns>
    public static object TruthBoxStatus(GameConfig config)
    {
        List<object> matched = [];
        List<object> rejected = [];
        foreach (JsonProperty property in config.Table("ItemConfig").EnumerateObject())
        {
            JsonElement entry = property.Value;
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("useType", out JsonElement type) ||
                type.GetInt32() != 1)
                continue;
            string desc = entry.TryGetProperty("desc", out JsonElement descValue) && descValue.ValueKind == JsonValueKind.String
                ? PlainText(descValue.GetString()!).Trim() : "";
            if (!desc.Contains("神雷随机", StringComparison.Ordinal) || !desc.Contains("真言", StringComparison.Ordinal))
                continue;
            int itemId = entry.TryGetProperty("id", out JsonElement idValue) ? idValue.GetInt32() : 0;
            string name = entry.TryGetProperty("name", out JsonElement nameValue) ? nameValue.GetString() ?? "" : "";
            if (TryResolveTruthBox(config, entry, 1, out RewardInfo[] fixedRewards, out ItemRandomRule? rule,
                    out string reason) && rule is not null)
            {
                matched.Add(new
                {
                    itemId, name,
                    fixedRewards = fixedRewards.Select(r => new { type = r.Type, id = r.Id, count = r.Count }).ToArray(),
                    candidates = rule.Rewards.Select(r => new { type = r.Type, id = r.Id, count = r.Count }).ToArray(),
                    weights = rule.Weights,
                    desc
                });
            }
            else
                rejected.Add(new { itemId, name, reason, desc });
        }
        return new
        {
            implemented = "useType=1 天罚殿悬赏宝箱：说明写明“使用后必得<固定奖励>*N和<系列>神雷随机X~Y品真言*1”并按品级列出概率（单层默认100%）时，每次先发必得奖励，再按品级概率×组内等概率从 awardPreview 的雷帝真言候选抽1个；候选须同系列、quality=品级+1、各品级候选数相同且属性集合一致。",
            matchedCount = matched.Count,
            matched,
            rejectedCount = rejected.Count,
            rejected = rejected.Take(40).ToArray(),
            rules = new[]
            {
                "仅 useType=1；useArg 只允许 dropId/way/show/useGrid。",
                "说明首行匹配 使用后必得<名称>*<数量>和<系列>神雷随机<X>[~<Y>]品真言*<数量>；真言数量固定为1，固定奖励名称须在 MoneyConfig/ItemConfig 唯一匹配（MoneyConfig 优先，灵符=货币33）。",
                "单层箱无概率行按100%；多层箱必须逐档概率行“N%概率获得N品真言”，档位覆盖X..Y、不重复、合计100%，百分比最多两位小数。",
                "awardPreview 候选仅允许 type/id/count 且 count=1；须为 type=1物品、名称 [雷帝真言]<系列>·<属性>、quality=品级+1（1品=2..5品=6），各品级组候选数相同且>=2，组内属性/编号不重复，跨品级属性集合一致。",
                "权重：每个候选=该品级百分比×100（整数），组内等概率；必得奖励按使用数量放大，随机真言每个礼包独立抽一次并合并。",
                "运行时顺序：BuffItemHelper → TryResolveRandom → 神宝箱/元宝箱 → TryResolveFixedText → TryResolveAllPreview → 本天罚殿规则；前序已支持礼包行为不变。",
                "未改游戏配置/decoded-config/WebRoot/proto/Generated/DB schema。"
            },
            limitations = new[]
            {
                "未登录线上 9377 抓包；依据本地 1460 ItemConfig.desc/awardPreview 与 quality 字段核对（45 个天罚殿 N 层悬赏宝箱 32201-32245）。",
                "仅覆盖“天罚殿 N 层悬赏宝箱”这一模板；其它随机礼包（如 useType=48 的 274601 随机宝石、useType=1 其余无概率/范围文案条目）不纳入本规则。",
                "必得灵符数量 880000 来自 ItemConfig.desc 文案，awardPreview 不包含该货币；awardPreview 仅用于核对随机真言候选。"
            }
        };
    }

    // ===================== useType=1 分组概率随机礼包（分组百分比 + 组内等概率） =====================
    private static readonly Regex GroupedRandomLead = new(
        @"^(?:使用后?|打开后?)可?随机获得以下(?:道具|物品)之一[：:]?$", RegexOptions.CultureInvariant);
    private static readonly Regex GroupedProbabilityLine = new(
        @"^(?<probability>\d+(?:\.\d+)?)\s*%\s*概率获得\s*(?<group>[^（(]+?)\s*(?:[（(]\s*不包含\s*(?<excluded>[^）)]+?)\s*[）)])?$",
        RegexOptions.CultureInvariant);
    private static readonly Regex GroupedExcludedSeparator = new(@"\s*(?:和|与|及|、|,|，)\s*", RegexOptions.CultureInvariant);
    private static readonly ConcurrentDictionary<GameConfig, GroupedCandidateIndex> GroupedCandidateIndexes = [];

    private sealed record GroupedCandidateIndex(IReadOnlyList<(int Id, string Name, string Description)> Items);
    private sealed record GroupedGroupSpec(string Group, int BasisPoints, string[] Excluded, RewardInfo[] Candidates);
    private sealed record GroupedRandomSpec(GroupedGroupSpec[] Groups);

    /// <summary>解析分组概率随机礼包：逐组百分比 + 组内等概率，候选与排除清单全部按配置核对。</summary>
    /// <param name="config">固定配置缓存，用于校验候选和排除项。</param>
    /// <param name="entry">随机礼包 useType=1 的原始配置。</param>
    /// <param name="rule">解析成功时的候选与整数权重（每个礼包独立抽一次）。</param>
    /// <param name="reason">失败时保留原预留分支的具体原因。</param>
    /// <returns>只有说明、概率组、候选归类与排除清单全部核对一致时返回true。</returns>
    public static bool TryResolveGroupedRandom(GameConfig config, JsonElement entry,
        out ItemRandomRule? rule, out string reason)
    {
        rule = null;
        if (!TryParseGroupedRandom(config, entry, out GroupedRandomSpec? spec, out reason) || spec is null)
            return false;
        // 先按分组百分比选组，再在组内等概率抽取；用组内候选数的最小公倍数把“每候选权重”化为整数。
        long common = 1;
        foreach (GroupedGroupSpec group in spec.Groups)
        {
            common = common / Gcd(common, group.Candidates.Length) * group.Candidates.Length;
            if (common > int.MaxValue)
            {
                reason = "分组概率随机礼包的组内候选数最小公倍数超出已核实范围。";
                return false;
            }
        }
        List<RewardInfo> rewards = [];
        List<int> weights = [];
        foreach (GroupedGroupSpec group in spec.Groups)
        {
            long weight = (long)group.BasisPoints * common / group.Candidates.Length;
            if (weight <= 0 || weight > int.MaxValue)
            {
                reason = "分组概率随机礼包的分组权重超出已核实范围。";
                return false;
            }
            foreach (RewardInfo candidate in group.Candidates)
            {
                rewards.Add(candidate);
                weights.Add((int)weight);
            }
        }
        if ((long)weights.Sum(weight => (long)weight) != 10_000L * common)
        {
            reason = "分组概率随机礼包的权重合计与分组概率不一致。";
            return false;
        }
        rule = new ItemRandomRule(rewards.ToArray(), weights.ToArray(),
            "分组概率随机礼包：说明首行“随机获得以下道具之一”+逐行“N%概率获得<分组>[（不包含...）]”；awardPreview 候选按名称/描述唯一归入一个分组，概率合计100%，排除清单须在 ItemConfig 中真实存在且不在候选表内；先按分组百分比选组，再在组内等概率抽1项。");
        reason = "";
        return true;
    }

    private static bool TryParseGroupedRandom(GameConfig config, JsonElement entry,
        out GroupedRandomSpec? spec, out string reason)
    {
        spec = null;
        reason = "该礼包不是可核对的分组概率随机礼包。";
        if (!entry.TryGetProperty("useType", out JsonElement useType) || useType.GetInt32() != 1 ||
            !entry.TryGetProperty("desc", out JsonElement rawDescription) ||
            rawDescription.ValueKind != JsonValueKind.String)
            return false;
        // useArg 只允许已核实的随机礼包公共字段，其它开关保持预留。
        if (entry.TryGetProperty("useArg", out JsonElement useArg) &&
            (useArg.ValueKind != JsonValueKind.Object ||
             useArg.EnumerateObject().Any(field => !TruthBoxUseArgFields.Contains(field.Name))))
        {
            reason = "该礼包 useArg 含未确认的附加字段。";
            return false;
        }
        string description = PlainText(rawDescription.GetString()!);
        string[] lines = description.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length < 2 || !GroupedRandomLead.IsMatch(lines[0]))
            return false;
        List<(string Group, int BasisPoints, string[] Excluded)> groups = [];
        foreach (string line in lines.Skip(1))
        {
            Match parsed = GroupedProbabilityLine.Match(line);
            if (!parsed.Success ||
                !decimal.TryParse(parsed.Groups["probability"].Value, NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out decimal percentage) ||
                percentage <= 0 || percentage > 100 || percentage * 100 != decimal.Truncate(percentage * 100))
            {
                reason = "分组概率随机礼包的说明行不是“N%概率获得<分组>[（不包含...）]”。";
                return false;
            }
            string group = parsed.Groups["group"].Value.Trim();
            if (group.Length == 0 || groups.Any(item => item.Group == group))
            {
                reason = "分组概率随机礼包的分组名为空或重复。";
                return false;
            }
            string[] excluded = parsed.Groups["excluded"].Success
                ? GroupedExcludedSeparator.Split(parsed.Groups["excluded"].Value.Trim())
                    .Where(value => value.Length > 0).ToArray()
                : [];
            if (parsed.Groups["excluded"].Success && excluded.Length == 0)
            {
                reason = "分组概率随机礼包的排除清单为空。";
                return false;
            }
            groups.Add((group, (int)(percentage * 100), excluded));
        }
        if (groups.Count < 2 || groups.Sum(item => (long)item.BasisPoints) != 10000)
        {
            reason = "分组概率随机礼包至少需要两个分组且概率合计必须为100%。";
            return false;
        }
        if (!entry.TryGetProperty("awardPreview", out JsonElement preview) ||
            preview.ValueKind != JsonValueKind.Array || preview.GetArrayLength() < 2)
        {
            reason = "分组概率随机礼包缺少足够候选的 awardPreview。";
            return false;
        }
        GroupedCandidateIndex index = GroupedCandidateIndexes.GetOrAdd(config, BuildGroupedCandidateIndex);
        List<RewardInfo>[] groupCandidates = Enumerable.Range(0, groups.Count).Select(_ => new List<RewardInfo>()).ToArray();
        HashSet<int> previewIds = [];
        foreach (JsonElement candidate in preview.EnumerateArray())
        {
            if (candidate.ValueKind != JsonValueKind.Object ||
                candidate.EnumerateObject().Any(field => !RewardFields.Contains(field.Name)) ||
                !ReadInt(candidate, "type", out int type) || type != 1 ||
                !ReadInt(candidate, "id", out int id) ||
                !ReadLong(candidate, "count", out long amount) || amount != 1)
            {
                reason = "分组概率随机礼包预览候选字段或数量不在已核实范围内。";
                return false;
            }
            RewardInfo reward = new(type, id, 1);
            ValidateReward(config, reward);
            if (!previewIds.Add(id))
            {
                reason = "分组概率随机礼包预览候选重复。";
                return false;
            }
            JsonElement itemEntry = config.Table("ItemConfig").GetProperty(id.ToString(CultureInfo.InvariantCulture));
            string itemName = itemEntry.TryGetProperty("name", out JsonElement rawName) &&
                              rawName.ValueKind == JsonValueKind.String ? PlainText(rawName.GetString()!).Trim() : "";
            string itemText = itemEntry.TryGetProperty("desc", out JsonElement rawItemDesc) &&
                              rawItemDesc.ValueKind == JsonValueKind.String ? PlainText(rawItemDesc.GetString()!).Trim() : "";
            int matchedGroup = -1;
            for (int gi = 0; gi < groups.Count; gi++)
            {
                if (!itemName.Contains(groups[gi].Group, StringComparison.Ordinal) &&
                    !itemText.Contains(groups[gi].Group, StringComparison.Ordinal))
                    continue;
                if (matchedGroup >= 0)
                {
                    reason = $"分组概率随机礼包候选 {id} 同时归入多个概率分组。";
                    return false;
                }
                matchedGroup = gi;
            }
            if (matchedGroup < 0)
            {
                reason = $"分组概率随机礼包候选 {id} 无法归入任何概率分组。";
                return false;
            }
            if (groups[matchedGroup].Excluded.Any(name =>
                    itemName.Contains(name, StringComparison.Ordinal) ||
                    itemText.Contains(name, StringComparison.Ordinal)))
            {
                reason = $"分组概率随机礼包候选 {id} 落在排除清单内。";
                return false;
            }
            groupCandidates[matchedGroup].Add(reward);
        }
        List<GroupedGroupSpec> groupSpecs = [];
        for (int gi = 0; gi < groups.Count; gi++)
        {
            if (groupCandidates[gi].Count == 0)
            {
                reason = $"分组概率随机礼包的分组“{groups[gi].Group}”没有对应 awardPreview 候选。";
                return false;
            }
            foreach (string excludedName in groups[gi].Excluded)
            {
                // 排除项须在 ItemConfig 同组命名空间（名称同时含分组名与排除名）至少存在一个（如八奇技の风后奇门1~10阶），且全部不在候选表内。
                (int Id, string Name, string Description)[] existing = index.Items.Where(item =>
                    item.Name.Contains(groups[gi].Group, StringComparison.Ordinal) &&
                    item.Name.Contains(excludedName, StringComparison.Ordinal)).ToArray();
                if (existing.Length == 0 || existing.Any(item => previewIds.Contains(item.Id)))
                {
                    reason = $"分组概率随机礼包的排除项“{excludedName}”无法在 ItemConfig 中核对或仍在候选表内。";
                    return false;
                }
            }
            groupSpecs.Add(new GroupedGroupSpec(groups[gi].Group, groups[gi].BasisPoints,
                groups[gi].Excluded, groupCandidates[gi].ToArray()));
        }
        spec = new GroupedRandomSpec(groupSpecs.ToArray());
        reason = "";
        return true;
    }

    private static GroupedCandidateIndex BuildGroupedCandidateIndex(GameConfig config)
    {
        List<(int Id, string Name, string Description)> items = [];
        foreach (JsonProperty property in config.Table("ItemConfig").EnumerateObject())
        {
            JsonElement value = property.Value;
            if (value.ValueKind != JsonValueKind.Object ||
                !int.TryParse(property.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int id) ||
                !value.TryGetProperty("name", out JsonElement nameValue) ||
                nameValue.ValueKind != JsonValueKind.String)
                continue;
            string name = PlainText(nameValue.GetString()!).Trim();
            string description = value.TryGetProperty("desc", out JsonElement descValue) &&
                                 descValue.ValueKind == JsonValueKind.String
                ? PlainText(descValue.GetString()!).Trim() : "";
            items.Add((id, name, description));
        }
        return new GroupedCandidateIndex(items);
    }

    private static long Gcd(long left, long right)
    {
        while (right != 0)
            (left, right) = (right, left % right);
        return left;
    }

    /// <summary>只读诊断：列出分组概率随机礼包的解析覆盖与拒绝项。</summary>
    /// <param name="config">固定配置缓存。</param>
    /// <returns>可序列化的实现范围、匹配分组与限制说明。</returns>
    public static object GroupedRandomStatus(GameConfig config)
    {
        List<object> matched = [];
        List<object> rejected = [];
        foreach (JsonProperty property in config.Table("ItemConfig").EnumerateObject())
        {
            JsonElement entry = property.Value;
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("useType", out JsonElement type) ||
                type.GetInt32() != 1)
                continue;
            string desc = entry.TryGetProperty("desc", out JsonElement descValue) &&
                          descValue.ValueKind == JsonValueKind.String ? PlainText(descValue.GetString()!).Trim() : "";
            string firstLine = desc.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault() ?? "";
            if (!GroupedRandomLead.IsMatch(firstLine))
                continue;
            int itemId = entry.TryGetProperty("id", out JsonElement idValue) ? idValue.GetInt32() : 0;
            string name = entry.TryGetProperty("name", out JsonElement nameValue) ? nameValue.GetString() ?? "" : "";
            if (TryParseGroupedRandom(config, entry, out GroupedRandomSpec? spec, out string reason) &&
                spec is not null && TryResolveGroupedRandom(config, entry, out ItemRandomRule? rule, out reason) &&
                rule is not null)
            {
                matched.Add(new
                {
                    itemId, name,
                    totalBasisPoints = spec.Groups.Sum(group => group.BasisPoints),
                    groups = spec.Groups.Select(group => new
                    {
                        group = group.Group,
                        basisPoints = group.BasisPoints,
                        excluded = group.Excluded,
                        candidateCount = group.Candidates.Length,
                        candidates = group.Candidates.Select(reward => new
                        {
                            type = reward.Type, id = reward.Id, count = reward.Count,
                            name = ItemDisplayName(config, reward)
                        }).ToArray()
                    }).ToArray(),
                    weights = rule.Weights,
                    desc
                });
            }
            else
                rejected.Add(new { itemId, name, reason, desc });
        }
        return new
        {
            implemented = "useType=1 分组概率随机礼包：说明首行“随机获得以下道具之一”+逐行“N%概率获得<分组>[（不包含<排除1>和<排除2>）]”；awardPreview 候选按名称/描述唯一归入一个分组，候选字段仅 type/id/count=1；概率合计100%，排除项须在 ItemConfig 同组命名空间真实存在且不在候选表内；每次先按分组百分比、再组内等概率抽1项。",
            matchedCount = matched.Count,
            matched,
            rejectedCount = rejected.Count,
            rejected = rejected.Take(40).ToArray(),
            rules = new[]
            {
                "仅 useType=1；useArg 只允许 dropId/way/show/useGrid。",
                "说明首行匹配 使用后/打开/打开后可随机获得以下道具/物品之一；其余每行匹配 N%概率获得<分组名>[（不包含<排除项>和<排除项>）]，百分比最多两位小数、分组名不重复、至少两个分组、合计100%。",
                "awardPreview 每项仅允许 type/id/count 且 type=1、count=1、编号不重复且存在；每个候选的物品名称或说明必须恰好包含一个分组名；候选不得包含任何本组排除项。",
                "排除项须在该分组的 ItemConfig 命名空间（名称同时含分组名与排除名）中至少存在一个真实物品（如八奇技の风后奇门/炁体源流 1~10 阶），且这些物品全部不在 awardPreview 候选表内。",
                "权重：组内候选数的最小公倍数 common；每候选权重=分组万分比×common/组内候选数（整数），等价于先按分组百分比选组、再组内等概率；每个礼包独立抽1项并合并同类奖励。",
                "运行时顺序：BuffItemHelper → TryResolveRandom → 神宝箱/元宝箱 → TryResolveFixedText → TryResolveAllPreview → TryResolveTruthBox → 本分组概率规则；前序已支持礼包行为不变。",
                "未改游戏配置/decoded-config/WebRoot/proto/Generated/DB schema。"
            },
            limitations = new[]
            {
                "未登录线上 9377 抓包；依据本地 1460 ItemConfig.desc/awardPreview 与 ItemConfig 名称/说明核对。",
                "仅覆盖首行“随机获得以下道具之一”+“N%概率获得<分组>”模板的分组概率礼包；其它 useType=1 无完整概率/范围/多选/无 awardPreview 的条目保持原预留拒绝。",
                "候选归类依据物品名称或说明包含分组名；本模板当前匹配到 10742 上古神技随机箱（传承宝术 4 项 / 八奇技 6 项，排除风后奇门与炁体源流）。",
                "排除项真实存在性以 ItemConfig 名称同时包含分组名与排除名核对（风后奇门=2000701-2000710、炁体源流=2000801-2000810，均不在 awardPreview 候选中），不推断排除项在游戏中的其它获取途径。"
            }
        };
    }

    // ===================== useType=1 品质阶梯概率礼包（飞升符文 332003-332006） =====================
    private static readonly Regex TieredRuneLead = new(
        @"^打开后可随机获得下列一件(?<series>[^\r\n：:]+?)：$", RegexOptions.CultureInvariant);
    private static readonly Regex TieredRuneTopLine = new(
        @"^最高可获得(?<quality>[^\r\n：:]+?)符文$", RegexOptions.CultureInvariant);
    private static readonly Regex TieredRuneProbabilityLine = new(
        @"^(?<quality>[^\r\n：:]+?)符文[：:]\s*(?<probability>\d+(?:\.\d+)?)\s*%$", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> TieredRuneUseArgFields = ["dropId", "way", "show", "useGrid"];

    private sealed record TieredRuneRow(string Quality, int BasisPoints, RewardInfo Reward, string ActualName);
    private sealed record TieredRuneSpec(string Series, TieredRuneRow[] Rows);

    /// <summary>解析品质阶梯概率礼包：最高品质 + 逐品质百分比，候选按品质名唯一对应。</summary>
    /// <param name="config">固定配置缓存，用于校验预览候选与真实名称。</param>
    /// <param name="entry">随机礼包 useType=1 的原始配置。</param>
    /// <param name="rule">解析成功时的候选与整数权重（每礼包独立抽一次）。</param>
    /// <param name="reason">失败时保留原预留分支的具体原因。</param>
    /// <returns>只有说明、概率行与预览候选全部按品质名核对一致时返回true。</returns>
    public static bool TryResolveTieredRune(GameConfig config, JsonElement entry,
        out ItemRandomRule? rule, out string reason)
    {
        rule = null;
        if (!TryParseTieredRune(config, entry, out TieredRuneSpec? spec, out reason) || spec is null)
            return false;
        rule = new ItemRandomRule(
            spec.Rows.Select(row => row.Reward).ToArray(),
            spec.Rows.Select(row => (int)(row.BasisPoints * 100L)).ToArray(),
            "品质阶梯概率礼包：说明“打开后可随机获得下列一件<系列>：/最高可获得<品质>符文/<品质>符文：N%”，逐行百分比合计100%，awardPreview 候选按品质名唯一对应（允许 品质符文 ↔ 品质流派符文），每箱独立按行百分比抽1项。");
        reason = "";
        return true;
    }

    private static bool TryParseTieredRune(GameConfig config, JsonElement entry,
        out TieredRuneSpec? spec, out string reason)
    {
        spec = null;
        reason = "该礼包不是可核对的品质阶梯概率礼包。";
        if (!entry.TryGetProperty("useType", out JsonElement useType) || useType.ValueKind != JsonValueKind.Number ||
            useType.GetInt32() != 1 ||
            !entry.TryGetProperty("desc", out JsonElement rawDescription) ||
            rawDescription.ValueKind != JsonValueKind.String ||
            !entry.TryGetProperty("awardPreview", out JsonElement preview))
            return false;
        if (entry.TryGetProperty("useArg", out JsonElement useArg) &&
            (useArg.ValueKind != JsonValueKind.Object ||
             useArg.EnumerateObject().Any(field => !TieredRuneUseArgFields.Contains(field.Name))))
        {
            reason = "品质阶梯概率礼包 useArg 含未确认的附加字段。";
            return false;
        }
        string description = PlainText(rawDescription.GetString()!);
        string[] lines = description.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0)
            return false;
        Match lead = TieredRuneLead.Match(lines[0]);
        if (!lead.Success)
            return false;
        string series = lead.Groups["series"].Value.Trim();
        if (!series.EndsWith("符文", StringComparison.Ordinal) || series.Length <= 2)
        {
            reason = "品质阶梯概率礼包的系列名不是符文。";
            return false;
        }
        if (lines.Length < 3)
        {
            reason = "品质阶梯概率礼包的说明行不足（需要最高可获得与逐品质概率行）。";
            return false;
        }
        Match top = TieredRuneTopLine.Match(lines[1]);
        if (!top.Success)
        {
            reason = "品质阶梯概率礼包缺少“最高可获得<品质>符文”说明行。";
            return false;
        }
        string topQuality = top.Groups["quality"].Value.Trim();
        List<(string Quality, int BasisPoints)> probabilityRows = [];
        foreach (string line in lines.Skip(2))
        {
            Match parsed = TieredRuneProbabilityLine.Match(line);
            if (!parsed.Success)
            {
                reason = "品质阶梯概率礼包的说明行不是“<品质>符文：N%”。";
                return false;
            }
            string quality = parsed.Groups["quality"].Value.Trim();
            if (quality.Length == 0 || probabilityRows.Any(row => row.Quality == quality))
            {
                reason = "品质阶梯概率礼包的品质名为空或重复。";
                return false;
            }
            if (!decimal.TryParse(parsed.Groups["probability"].Value, NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out decimal percentage) ||
                percentage <= 0 || percentage > 100 || percentage * 100 != decimal.Truncate(percentage * 100))
            {
                reason = "品质阶梯概率礼包的概率不是可精确表示的正数百分比。";
                return false;
            }
            probabilityRows.Add((quality, (int)(percentage * 100)));
        }
        if (probabilityRows.Count < 2 || probabilityRows[0].Quality != topQuality)
        {
            reason = "品质阶梯概率礼包至少需两档，且首行概率品质必须与“最高可获得”一致。";
            return false;
        }
        if (probabilityRows.Sum(row => (long)row.BasisPoints) != 10_000)
        {
            reason = "品质阶梯概率礼包的各项概率合计不是100%。";
            return false;
        }
        if (preview.ValueKind != JsonValueKind.Array || preview.GetArrayLength() != probabilityRows.Count)
        {
            reason = "品质阶梯概率礼包的说明概率行数与 awardPreview 候选数不同。";
            return false;
        }
        RewardInfo[] candidates;
        try { candidates = ReadRewards(config, preview, 1); }
        catch (GameplayException exception)
        {
            reason = exception.Message;
            return false;
        }
        if (candidates.Any(candidate => candidate.Type != 1 || candidate.Count != 1))
        {
            reason = "品质阶梯概率礼包的 awardPreview 候选必须是数量为1的物品。";
            return false;
        }
        List<TieredRuneRow> rows = [];
        List<RewardInfo> used = [];
        foreach ((string quality, int basisPoints) in probabilityRows)
        {
            RewardInfo[] matches = candidates.Where(candidate => !used.Contains(candidate) &&
                TieredRuneNameMatches(config, candidate, quality)).ToArray();
            if (matches.Length != 1)
            {
                reason = $"品质阶梯概率礼包文案“{quality}符文”不能唯一对应 awardPreview 候选。";
                return false;
            }
            RewardInfo reward = matches[0];
            used.Add(reward);
            rows.Add(new TieredRuneRow(quality, basisPoints, reward, ItemDisplayName(config, reward)));
        }
        if (used.Count != candidates.Length)
        {
            reason = "品质阶梯概率礼包的 awardPreview 候选未被说明行全部覆盖。";
            return false;
        }
        spec = new TieredRuneSpec(series, rows.ToArray());
        reason = "";
        return true;
    }

    private static bool TieredRuneNameMatches(GameConfig config, RewardInfo reward, string quality)
    {
        string actual = ItemDisplayName(config, reward);
        return string.Equals(actual, quality + "符文", StringComparison.Ordinal) ||
            string.Equals(actual, quality + "流派符文", StringComparison.Ordinal);
    }

    /// <summary>只读诊断：列出品质阶梯概率礼包的匹配、逐档权重与保留的同首行条目。</summary>
    /// <param name="config">固定配置缓存。</param>
    /// <returns>可序列化的匹配清单、权重、规则与限制说明。</returns>
    public static object TieredRuneStatus(GameConfig config)
    {
        List<object> matched = [];
        List<object> rejected = [];
        foreach (JsonProperty property in config.Table("ItemConfig").EnumerateObject())
        {
            JsonElement entry = property.Value;
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("useType", out JsonElement type) ||
                type.GetInt32() != 1)
                continue;
            string desc = entry.TryGetProperty("desc", out JsonElement descValue) &&
                          descValue.ValueKind == JsonValueKind.String ? PlainText(descValue.GetString()!).Trim() : "";
            string firstLine = desc.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault() ?? "";
            Match lead = TieredRuneLead.Match(firstLine);
            if (!lead.Success || !lead.Groups["series"].Value.Trim().EndsWith("符文", StringComparison.Ordinal))
                continue;
            int itemId = entry.TryGetProperty("id", out JsonElement idValue) ? idValue.GetInt32() : 0;
            string name = entry.TryGetProperty("name", out JsonElement nameValue) ? nameValue.GetString() ?? "" : "";
            if (TryParseTieredRune(config, entry, out TieredRuneSpec? spec, out string reason) && spec is not null)
            {
                matched.Add(new
                {
                    itemId, name, series = spec.Series,
                    totalBasisPoints = spec.Rows.Sum(row => row.BasisPoints),
                    totalWeight = spec.Rows.Sum(row => row.BasisPoints * 100L),
                    candidates = spec.Rows.Select(row => new
                    {
                        quality = row.Quality,
                        percent = row.BasisPoints / 100m,
                        basisPoints = row.BasisPoints,
                        weight = row.BasisPoints * 100L,
                        type = row.Reward.Type, id = row.Reward.Id, count = row.Reward.Count,
                        name = row.ActualName
                    }).ToArray(),
                    desc
                });
            }
            else
                rejected.Add(new { itemId, name, reason, desc });
        }
        return new
        {
            implemented = "useType=1 品质阶梯概率礼包：首行“打开后可随机获得下列一件<系列>：”、第二行“最高可获得<品质>符文”、其余行“<品质>符文：N%”；概率合计100%，awardPreview 候选按品质名唯一对应（允许 品质符文 ↔ 品质流派符文），awardPreview 仅 type=1/count=1，每箱独立按行百分比抽1项。",
            matchedCount = matched.Count,
            matched,
            rejectedCount = rejected.Count,
            rejected = rejected.Take(40).ToArray(),
            rules = new[]
            {
                "仅 useType=1 且 useArg 只允许 dropId/way/show/useGrid；首行系列名须以“符文”结尾。",
                "至少两个品质概率行，概率为可精确表示的正数百分比（最多两位小数），合计100%；首行概率品质必须等于“最高可获得<品质>符文”。",
                "awardPreview 每项仅允许 type/id/count 且 type=1、count=1、编号不重复且存在；行数等于候选数，全部候选必须被覆盖。",
                "每行“<品质>符文：N%”在未使用候选中按真实名称唯一匹配“<品质>符文”或“<品质>流派符文”，不按数组位置拼接；每箱独立按行百分比抽1项并合并同类奖励。",
                "运行时顺序：BuffItemHelper → TryResolveRandom → 神宝箱/元宝箱 → TryResolveFixedText → TryResolvePairFixed → TryResolveAllPreview → TryResolveTruthBox → TryResolveGroupedRandom → 本品质阶梯规则；前序已支持礼包行为不变。",
                "未改游戏配置/decoded-config/WebRoot/proto/Generated/DB schema。"
            },
            limitations = new[]
            {
                "未登录线上 9377 抓包；依据本地 1460 ItemConfig.desc/awardPreview 与名称核对。",
                "仅覆盖首行“打开后可随机获得下列一件飞升符文：”+“最高可获得<品质>符文”+“<品质>符文：N%”模板；同首行的其它 5 条（332001/332002/332007-332009）为“随机到各X符文的概率相等”，继续由 TryResolveRandom 等概率候选分支处理。",
                "候选允许 品质符文 ↔ 品质流派符文 的修饰差异，仍要求每行唯一匹配；其它随机礼包/无概率文案/范围/多选条目保持原预留拒绝。"
            }
        };
    }

    // ===================== useType=1 仙环/魔环随机箱（仙阶百分比 + 组内仙环/魔环等概率） =====================
    private static readonly Regex XianhuanBoxLead = new(
        @"^使用后有(?<body>\d+(?:\.\d+)?%概率获得[\s\S]*?)[：:]$", RegexOptions.CultureInvariant);
    private static readonly Regex XianhuanBoxRow = new(
        @"^(?<probability>\d+(?:\.\d+)?)\s*%\s*概率获得(?:一件(?<single>[^\r\n，,：:]+)|(?<qty>\d+)个(?<stack>[^\r\n，,：:]+))$",
        RegexOptions.CultureInvariant);
    private static readonly Regex XianhuanSeparator = new(@"[，,]", RegexOptions.CultureInvariant);

    private sealed record XianhuanGroupSpec(string Copy, string Tier, bool Blueprint, bool RingPair, int BasisPoints,
        long Quantity, RewardInfo[] Candidates);
    private sealed record XianhuanBoxSpec(XianhuanGroupSpec[] Groups);

    /// <summary>解析仙环/魔环随机箱：逐项仙阶百分比与仙环/魔环成对预览核对一致后按组内等概率抽取。</summary>
    /// <param name="config">固定配置缓存，用于校验物品名称、仙环/魔环装扮标记与编号。</param>
    /// <param name="entry">随机礼包 useType=1 的原始配置。</param>
    /// <param name="rule">解析成功时的候选与整数权重（每箱独立抽一次）。</param>
    /// <param name="reason">失败时保留原预留分支的具体原因。</param>
    /// <returns>只有说明、概率、仙阶分组与全部预览候选核对一致时返回 true。</returns>
    public static bool TryResolveXianhuanBox(GameConfig config, JsonElement entry,
        out ItemRandomRule? rule, out string reason)
    {
        rule = null;
        if (!TryParseXianhuanBox(config, entry, out XianhuanBoxSpec? spec, out reason) || spec is null)
            return false;
        // 先按仙阶百分比选组，再在组内等概率抽取（仙环本体组为武帝仙环/商皇魔环两件，图纸与本源为单件）。
        long common = 1;
        foreach (XianhuanGroupSpec group in spec.Groups)
        {
            common = common / Gcd(common, group.Candidates.Length) * group.Candidates.Length;
            if (common > int.MaxValue)
            {
                reason = "仙环随机箱的组内候选数最小公倍数超出已核实范围。";
                return false;
            }
        }
        List<RewardInfo> rewards = [];
        List<int> weights = [];
        foreach (XianhuanGroupSpec group in spec.Groups)
        {
            long weight = (long)group.BasisPoints * common / group.Candidates.Length;
            if (weight <= 0 || weight > int.MaxValue)
            {
                reason = "仙环随机箱的分组权重超出已核实范围。";
                return false;
            }
            foreach (RewardInfo candidate in group.Candidates)
            {
                rewards.Add(candidate);
                weights.Add((int)weight);
            }
        }
        if ((long)weights.Sum(weight => (long)weight) != 10_000L * common)
        {
            reason = "仙环随机箱的权重合计与仙阶百分比不一致。";
            return false;
        }
        rule = new ItemRandomRule(rewards.ToArray(), weights.ToArray(),
            "仙环/魔环随机箱：说明“使用后有N%概率获得一件<仙阶>仙环/图纸 或 M个<物品>：”，逐项百分比合计100%；awardPreview 候选按仙阶唯一归组（仙环本体组=武帝仙环装扮+商皇魔环装扮两件，组内等概率；图纸/封神圣之本源单件），先按组百分比选组再组内等概率抽1项。");
        reason = "";
        return true;
    }

    private static bool TryParseXianhuanBox(GameConfig config, JsonElement entry,
        out XianhuanBoxSpec? spec, out string reason)
    {
        spec = null;
        reason = "该礼包不是可核对的仙环/魔环随机箱。";
        if (!entry.TryGetProperty("useType", out JsonElement useType) || useType.GetInt32() != 1 ||
            !entry.TryGetProperty("desc", out JsonElement rawDescription) ||
            rawDescription.ValueKind != JsonValueKind.String)
            return false;
        if (entry.TryGetProperty("useArg", out JsonElement useArg) &&
            (useArg.ValueKind != JsonValueKind.Object ||
             useArg.EnumerateObject().Any(field => !FixedUseArgFields.Contains(field.Name))))
        {
            reason = "该礼包 useArg 含未确认的附加字段。";
            return false;
        }
        string description = PlainText(rawDescription.GetString()!).Trim();
        Match lead = XianhuanBoxLead.Match(description);
        if (!lead.Success)
            return false;
        string[] segments = XianhuanSeparator.Split(lead.Groups["body"].Value);
        if (segments.Length < 2)
        {
            reason = "仙环随机箱至少需要两个仙阶概率项。";
            return false;
        }
        List<(string Copy, string Tier, bool Blueprint, bool RingPair, int BasisPoints, long Quantity)> rows = [];
        foreach (string rawSegment in segments)
        {
            string segment = rawSegment.Trim();
            Match parsed = XianhuanBoxRow.Match(segment);
            if (!parsed.Success ||
                !decimal.TryParse(parsed.Groups["probability"].Value, NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out decimal percentage) ||
                percentage <= 0 || percentage > 100 || percentage * 100 != decimal.Truncate(percentage * 100))
            {
                reason = "仙环随机箱的说明行不是“N%概率获得一件<仙阶>仙环/图纸 或 M个<物品>”。";
                return false;
            }
            string copy = parsed.Groups["single"].Success
                ? parsed.Groups["single"].Value.Trim() : parsed.Groups["stack"].Value.Trim();
            long quantity = 1;
            if (parsed.Groups["qty"].Success &&
                (!long.TryParse(parsed.Groups["qty"].Value, NumberStyles.None, CultureInfo.InvariantCulture,
                    out quantity) || quantity <= 0 || quantity > int.MaxValue))
            {
                reason = "仙环随机箱说明中的物品数量无效。";
                return false;
            }
            if (copy.Length == 0 || rows.Any(row => row.Copy == copy))
            {
                reason = "仙环随机箱的仙阶/物品名为空或重复。";
                return false;
            }
            bool blueprint = copy.EndsWith("仙环图纸", StringComparison.Ordinal);
            bool ringPair = !blueprint && copy.EndsWith("仙环", StringComparison.Ordinal);
            string tier = blueprint ? XianhuanTierAlias(copy[..^4])
                : ringPair ? XianhuanTierAlias(copy[..^2]) : "";
            if ((blueprint || ringPair) && tier.Length == 0)
            {
                reason = $"仙环随机箱的仙阶“{copy}”无法核对。";
                return false;
            }
            rows.Add((copy, tier, blueprint, ringPair, (int)(percentage * 100), quantity));
        }
        if (rows.Sum(row => (long)row.BasisPoints) != 10000)
        {
            reason = "仙环随机箱的仙阶百分比合计不是100%。";
            return false;
        }
        if (!entry.TryGetProperty("awardPreview", out JsonElement preview) ||
            preview.ValueKind != JsonValueKind.Array || preview.GetArrayLength() < 2)
        {
            reason = "仙环随机箱缺少足够候选的 awardPreview。";
            return false;
        }
        RewardInfo[] candidates;
        try { candidates = ReadRewards(config, preview, 1); }
        catch (GameplayException exception)
        {
            reason = exception.Message;
            return false;
        }
        if (candidates.Distinct().Count() != candidates.Length)
        {
            reason = "仙环随机箱的 awardPreview 候选重复。";
            return false;
        }
        List<RewardInfo>[] grouped = Enumerable.Range(0, rows.Count).Select(_ => new List<RewardInfo>()).ToArray();
        foreach (RewardInfo candidate in candidates)
        {
            int matchedRow = -1;
            for (int ri = 0; ri < rows.Count; ri++)
            {
                if (!XianhuanCandidateMatches(config, candidate, rows[ri].Copy, rows[ri].Tier, rows[ri].Blueprint,
                        rows[ri].RingPair, rows[ri].Quantity))
                    continue;
                if (matchedRow >= 0)
                {
                    reason = $"仙环随机箱候选 {candidate.Id} 同时匹配多个仙阶概率项。";
                    return false;
                }
                matchedRow = ri;
            }
            if (matchedRow < 0)
            {
                reason = $"仙环随机箱候选 {candidate.Id} 无法归入任何仙阶概率项。";
                return false;
            }
            grouped[matchedRow].Add(candidate);
        }
        List<XianhuanGroupSpec> groups = [];
        for (int ri = 0; ri < rows.Count; ri++)
        {
            RewardInfo[] rowCandidates = grouped[ri].ToArray();
            if (rows[ri].RingPair)
            {
                int ringCount = rowCandidates.Count(candidate => XianhuanEntryKind(config, candidate.Id) == 1);
                int demonCount = rowCandidates.Count(candidate => XianhuanEntryKind(config, candidate.Id) == 2);
                if (rowCandidates.Length != 2 || ringCount != 1 || demonCount != 1)
                {
                    reason = $"仙环随机箱的仙阶“{rows[ri].Copy}”必须恰好对应仙环装扮与魔环装扮各一件。";
                    return false;
                }
            }
            else if (rowCandidates.Length != 1)
            {
                reason = $"仙环随机箱的“{rows[ri].Copy}”必须恰好对应一个 awardPreview 候选。";
                return false;
            }
            groups.Add(new XianhuanGroupSpec(rows[ri].Copy, rows[ri].Tier, rows[ri].Blueprint, rows[ri].RingPair,
                rows[ri].BasisPoints, rows[ri].Quantity, rowCandidates));
        }
        if (groups.Sum(group => group.Candidates.Length) != candidates.Length)
        {
            reason = "仙环随机箱的 awardPreview 候选未被仙阶概率项完整覆盖。";
            return false;
        }
        spec = new XianhuanBoxSpec(groups.ToArray());
        reason = "";
        return true;
    }

    private static string XianhuanTierAlias(string tier) => tier switch
    {
        "太罗" => "大罗",
        "混元" => "混元金仙",
        "太罗金仙" => "大罗金仙",
        _ => tier
    };

    private static int XianhuanEntryKind(GameConfig config, int itemId)
    {
        JsonElement itemEntry = config.Table("ItemConfig").GetProperty(itemId.ToString(CultureInfo.InvariantCulture));
        if (!itemEntry.TryGetProperty("entry", out JsonElement entryValue) ||
            entryValue.ValueKind != JsonValueKind.Array)
            return 0;
        bool ring = false, demon = false;
        foreach (JsonElement label in entryValue.EnumerateArray())
        {
            if (label.ValueKind != JsonValueKind.String)
                continue;
            string text = PlainText(label.GetString()!).Trim();
            if (text.Contains("仙环装扮", StringComparison.Ordinal)) ring = true;
            if (text.Contains("魔环装扮", StringComparison.Ordinal)) demon = true;
        }
        return ring && !demon ? 1 : demon && !ring ? 2 : 0;
    }

    private static bool XianhuanCandidateMatches(GameConfig config, RewardInfo reward, string copy, string tier,
        bool blueprint, bool ringPair, long quantity)
    {
        if (reward.Type != 1 || reward.Count != quantity)
            return false;
        JsonElement itemEntry = config.Table("ItemConfig").GetProperty(reward.Id.ToString(CultureInfo.InvariantCulture));
        string actual = itemEntry.TryGetProperty("name", out JsonElement rawName) &&
                        rawName.ValueKind == JsonValueKind.String ? PlainText(rawName.GetString()!).Trim() : "";
        if (actual.Length == 0)
            return false;
        if (blueprint)
            return quantity == 1 && actual.EndsWith("仙环锻造图", StringComparison.Ordinal) &&
                actual.Contains(tier, StringComparison.Ordinal);
        if (ringPair)
            return quantity == 1 && XianhuanEntryKind(config, reward.Id) != 0 &&
                actual.Contains(tier, StringComparison.Ordinal);
        return string.Equals(actual, copy, StringComparison.Ordinal);
    }

    /// <summary>只读诊断：列出仙环/魔环随机箱的仙阶分组、候选与权重。</summary>
    /// <param name="config">固定配置缓存。</param>
    /// <returns>可序列化的匹配清单、权重、规则与限制说明。</returns>
    public static object XianhuanBoxStatus(GameConfig config)
    {
        List<object> matched = [];
        List<object> rejected = [];
        foreach (JsonProperty property in config.Table("ItemConfig").EnumerateObject())
        {
            JsonElement entry = property.Value;
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("useType", out JsonElement type) ||
                type.GetInt32() != 1)
                continue;
            string desc = entry.TryGetProperty("desc", out JsonElement descValue) &&
                          descValue.ValueKind == JsonValueKind.String ? PlainText(descValue.GetString()!).Trim() : "";
            if (!XianhuanBoxLead.IsMatch(desc))
                continue;
            int itemId = entry.TryGetProperty("id", out JsonElement idValue) ? idValue.GetInt32() : 0;
            string name = entry.TryGetProperty("name", out JsonElement nameValue) ? nameValue.GetString() ?? "" : "";
            if (TryParseXianhuanBox(config, entry, out XianhuanBoxSpec? spec, out string reason) && spec is not null &&
                TryResolveXianhuanBox(config, entry, out ItemRandomRule? rule, out reason) && rule is not null)
            {
                matched.Add(new
                {
                    itemId, name,
                    totalBasisPoints = spec.Groups.Sum(group => group.BasisPoints),
                    groups = spec.Groups.Select(group => new
                    {
                        copy = group.Copy,
                        tier = group.Tier,
                        kind = group.Blueprint ? "blueprint" : group.RingPair ? "ringPair" : "item",
                        basisPoints = group.BasisPoints,
                        percent = group.BasisPoints / 100m,
                        candidateCount = group.Candidates.Length,
                        candidates = group.Candidates.Select(candidate => new
                        {
                            type = candidate.Type, id = candidate.Id, count = candidate.Count,
                            name = ItemDisplayName(config, candidate),
                            entryKind = XianhuanEntryKind(config, candidate.Id)
                        }).ToArray()
                    }).ToArray(),
                    weights = rule.Weights,
                    totalWeight = rule.Weights.Sum(),
                    desc
                });
            }
            else
                rejected.Add(new { itemId, name, reason, desc });
        }
        return new
        {
            implemented = "useType=1 仙环/魔环随机箱：说明“使用后有N%概率获得一件<仙阶>仙环/图纸 或 M个<物品>：”逐项百分比合计100%；awardPreview 按仙阶唯一归组且全部候选被完整覆盖，仙环本体组必须恰好为仙环装扮+魔环装扮各一件，封神々圣之本源为单件；先按仙阶百分比选组、组内等概率抽1项。",
            matchedCount = matched.Count,
            matched,
            rejectedCount = rejected.Count,
            rejected = rejected.Take(40).ToArray(),
            rules = new[]
            {
                "仅 useType=1 且 useArg 只允许 dropId/way/show/useGrid；说明去颜色标记并 Trim 后须为 使用后有N%概率获得...：。",
                "每项为 N%概率获得一件<名称> 或 N%概率获得<数量>个<名称>，百分比为正且最多两位小数，至少两项，合计必须精确为100%。",
                "awardPreview 每项仅允许 type/id/count 且 type=1、数量>0、编号不重复且存在；每个候选必须恰好归入一个概率项，全部候选被完整覆盖。",
                "仙环本体组按 ItemConfig.entry 区分 仙环装扮(1)/魔环装扮(2)，每组必须恰好一仙环一魔环；名称须含对应仙阶（文案 太罗↔大罗、混元↔混元金仙、太罗金仙↔大罗金仙，均唯一对应 ItemConfig 中的仙环/图纸）。",
                "图纸组必须恰好对应一件名称以 仙环锻造图 结尾且含对应仙阶的物品；其它物品组必须与 ItemConfig 实际名称及数量完全一致。",
                "权重：组内候选数的最小公倍数 common；每候选权重=仙阶万分比×common/组内候选数（整数），等价于先按仙阶百分比选组、再组内等概率；每箱独立抽1项并合并同类奖励。",
                "运行时顺序：BuffItemHelper → TryResolveRandom → 神宝箱/元宝箱 → TryResolveFixedText → TryResolvePairFixed → TryResolveAllPreview → TryResolveFixedList → TryResolveTwoItemBundle → TryResolveTruthBox → TryResolveGroupedRandom → TryResolveTieredRune → 本仙环随机箱规则 → 分组名百分比规则（213244）；前序已支持礼包行为不变。",
                "未改游戏配置/decoded-config/WebRoot/proto/Generated/DB schema。"
            },
            limitations = new[]
            {
                "未登录线上 9377 抓包；依据本地 1460 ItemConfig.desc/awardPreview、entry 装扮标记与仙环图纸名称核对。",
                "当前覆盖 43027 仙环/魔环随机箱·壹与 43028 仙环/魔环随机箱·贰；43029-43031 因 awardPreview 与说明档位不一致被拒绝（43029/43030 预览多出未在说明中列出的太乙金仙仙环 13507/13508；43031 预览多出太乙金仙 13507/13508 且缺少说明中的 50% 人仙仙环 13501/13502；三箱说明概率合计均已满 100%，无法为额外组分配概率）。",
                "43022-43025 封神圣装随机箱（保底+5%概率直接获得A或B）与 43026/useType=48 等保持原预留拒绝。",
                "仙环本体组内两件（武帝仙环装扮/商皇魔环装扮）按组内等概率恢复（沿用 10742 分组概率规则）；未改写配置。"
            }
        };
    }

    // ===================== useType=1 分组名百分比随机箱（213244 冥王圣衣随机箱） =====================
    private static readonly Regex NamedGroupBoxLead = new(
        @"^使用后随机下列一件(?<series>[^\r\n：:]+?)装备[：:]$", RegexOptions.CultureInvariant);
    private static readonly Regex NamedGroupProbabilityLine = new(
        @"^(?<group>[^\r\n：:]+?)[：:]\s*(?<probability>\d+(?:\.\d+)?)\s*%$", RegexOptions.CultureInvariant);

    private sealed record NamedGroupSpec(string Group, int BasisPoints, RewardInfo[] Candidates, int OptionalGiftId);
    private sealed record NamedGroupBoxSpec(string Series, NamedGroupSpec[] Groups);

    /// <summary>解析“随机下列一件&lt;系列&gt;装备”+“&lt;组名&gt;：N%”随机箱：按同系列自选箱的选项集合核对分组并组内等概率抽取。</summary>
    /// <param name="config">固定配置缓存，用于核对同系列自选箱及其 OptionalGiftConfig.options。</param>
    /// <param name="entry">随机礼包 useType=1 的原始配置。</param>
    /// <param name="rule">解析成功时的候选与整数权重（每箱独立抽一次）。</param>
    /// <param name="reason">失败时保留原预留分支的具体原因。</param>
    /// <returns>只有说明、分组百分比、awardPreview 与同系列自选箱选项集合全部核对一致时返回 true。</returns>
    public static bool TryResolveNamedGroupBox(GameConfig config, JsonElement entry,
        out ItemRandomRule? rule, out string reason)
    {
        rule = null;
        if (!TryParseNamedGroupBox(config, entry, out NamedGroupBoxSpec? spec, out reason) || spec is null)
            return false;
        // 先按分组百分比选组，再在组内等概率抽取；用组内候选数的最小公倍数把“每候选权重”化为整数。
        long common = 1;
        foreach (NamedGroupSpec group in spec.Groups)
        {
            common = common / Gcd(common, group.Candidates.Length) * group.Candidates.Length;
            if (common > int.MaxValue)
            {
                reason = "分组名百分比随机箱的组内候选数最小公倍数超出已核实范围。";
                return false;
            }
        }
        List<RewardInfo> rewards = [];
        List<int> weights = [];
        foreach (NamedGroupSpec group in spec.Groups)
        {
            long weight = (long)group.BasisPoints * common / group.Candidates.Length;
            if (weight <= 0 || weight > int.MaxValue)
            {
                reason = "分组名百分比随机箱的分组权重超出已核实范围。";
                return false;
            }
            foreach (RewardInfo candidate in group.Candidates)
            {
                rewards.Add(candidate);
                weights.Add((int)weight);
            }
        }
        if ((long)weights.Sum(weight => (long)weight) != 10_000L * common)
        {
            reason = "分组名百分比随机箱的权重合计与分组百分比不一致。";
            return false;
        }
        rule = new ItemRandomRule(rewards.ToArray(), weights.ToArray(),
            "分组名百分比随机箱：说明“使用后随机下列一件<系列>装备：”+逐行“<组名>：N%”，百分比合计100%；分组依据同系列 useType=7 自选箱“<系列>·<组名>自选箱”的 OptionalGiftConfig.options 选项集合（须与主箱 awardPreview 完整互斥覆盖），先按组百分比选组再组内等概率抽1项。");
        reason = "";
        return true;
    }

    private static bool TryParseNamedGroupBox(GameConfig config, JsonElement entry,
        out NamedGroupBoxSpec? spec, out string reason)
    {
        spec = null;
        reason = "该礼包不是可核对的分组名百分比随机箱。";
        if (!entry.TryGetProperty("useType", out JsonElement useType) || useType.GetInt32() != 1 ||
            !entry.TryGetProperty("desc", out JsonElement rawDescription) ||
            rawDescription.ValueKind != JsonValueKind.String)
            return false;
        if (entry.TryGetProperty("useArg", out JsonElement useArg) &&
            (useArg.ValueKind != JsonValueKind.Object ||
             useArg.EnumerateObject().Any(field => !FixedUseArgFields.Contains(field.Name))))
        {
            reason = "该礼包 useArg 含未确认的附加字段。";
            return false;
        }
        string description = PlainText(rawDescription.GetString()!).Trim();
        string[] lines = description.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length < 3)
            return false;
        Match lead = NamedGroupBoxLead.Match(lines[0]);
        if (!lead.Success)
            return false;
        string series = lead.Groups["series"].Value.Trim();
        if (series.Length == 0)
        {
            reason = "分组名百分比随机箱缺少系列名。";
            return false;
        }
        List<(string Group, int BasisPoints)> rows = [];
        foreach (string line in lines.Skip(1))
        {
            Match parsed = NamedGroupProbabilityLine.Match(line);
            if (!parsed.Success ||
                !decimal.TryParse(parsed.Groups["probability"].Value, NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out decimal percentage) ||
                percentage <= 0 || percentage > 100 || percentage * 100 != decimal.Truncate(percentage * 100))
            {
                reason = "分组名百分比随机箱的说明行不是“<组名>：N%”。";
                return false;
            }
            string group = parsed.Groups["group"].Value.Trim();
            if (group.Length == 0 || rows.Any(row => row.Group == group))
            {
                reason = "分组名百分比随机箱的分组名为空或重复。";
                return false;
            }
            rows.Add((group, (int)(percentage * 100)));
        }
        if (rows.Count < 2 || rows.Sum(row => (long)row.BasisPoints) != 10000)
        {
            reason = "分组名百分比随机箱至少需要两个分组且百分比合计必须为100%。";
            return false;
        }
        if (!entry.TryGetProperty("awardPreview", out JsonElement preview) ||
            preview.ValueKind != JsonValueKind.Array || preview.GetArrayLength() < 2)
        {
            reason = "分组名百分比随机箱缺少足够候选的 awardPreview。";
            return false;
        }
        RewardInfo[] candidates;
        try { candidates = ReadRewards(config, preview, 1); }
        catch (GameplayException exception)
        {
            reason = exception.Message;
            return false;
        }
        if (candidates.Any(candidate => candidate.Type != 1 || candidate.Count != 1) ||
            candidates.Distinct().Count() != candidates.Length)
        {
            reason = "分组名百分比随机箱的 awardPreview 候选必须为不重复的单件物品。";
            return false;
        }
        Dictionary<int, RewardInfo> previewById = candidates.ToDictionary(candidate => candidate.Id);
        JsonElement items = config.Table("ItemConfig");
        JsonElement optional = config.Table("OptionalGiftConfig");
        List<NamedGroupSpec> groups = [];
        HashSet<int> covered = [];
        foreach ((string group, int basisPoints) in rows)
        {
            // 分组依据为同系列 useType=7 自选箱：名称严格等于“<系列>·<组名>自选箱”。
            string expectedName = $"{series}·{group}自选箱";
            List<int> giftIds = [];
            foreach (JsonProperty property in items.EnumerateObject())
            {
                JsonElement item = property.Value;
                if (item.ValueKind != JsonValueKind.Object ||
                    !item.TryGetProperty("useType", out JsonElement itemType) ||
                    itemType.ValueKind != JsonValueKind.Number || !itemType.TryGetInt32(out int itemUseType) ||
                    itemUseType != 7)
                    continue;
                string itemName = item.TryGetProperty("name", out JsonElement nameValue) &&
                                  nameValue.ValueKind == JsonValueKind.String
                    ? PlainText(nameValue.GetString()!).Trim() : "";
                if (!string.Equals(itemName, expectedName, StringComparison.Ordinal))
                    continue;
                if (!item.TryGetProperty("id", out JsonElement idValue) || !idValue.TryGetInt32(out int giftId))
                    continue;
                giftIds.Add(giftId);
            }
            if (giftIds.Count != 1)
            {
                reason = $"分组名百分比随机箱的分组“{group}”需要唯一对应的同系列自选箱“{expectedName}”。";
                return false;
            }
            int sourceGiftId = giftIds[0];
            if (!optional.TryGetProperty(sourceGiftId.ToString(CultureInfo.InvariantCulture), out JsonElement gift) ||
                !gift.TryGetProperty("options", out JsonElement options) || options.ValueKind != JsonValueKind.Array ||
                options.GetArrayLength() == 0)
            {
                reason = $"分组名百分比随机箱的自选箱 {sourceGiftId} 缺少 OptionalGiftConfig.options。";
                return false;
            }
            List<RewardInfo> members = [];
            HashSet<int> memberIds = [];
            foreach (JsonElement option in options.EnumerateArray())
            {
                if (option.ValueKind != JsonValueKind.Object || !ReadInt(option, "itemid", out int memberId) ||
                    memberId <= 0 || !memberIds.Add(memberId) || !previewById.TryGetValue(memberId, out RewardInfo? member))
                {
                    reason = $"分组名百分比随机箱的自选箱 {sourceGiftId} 的选项与 awardPreview 不一致。";
                    return false;
                }
                if (option.TryGetProperty("itemcount", out JsonElement optionCount) &&
                    (!optionCount.TryGetInt32(out int memberCount) || memberCount != 1))
                {
                    reason = $"分组名百分比随机箱的自选箱 {sourceGiftId} 存在非单件选项。";
                    return false;
                }
                if (!ItemDisplayName(config, member).Contains(series, StringComparison.Ordinal))
                {
                    reason = $"分组名百分比随机箱的候选 {memberId} 不属于系列“{series}”。";
                    return false;
                }
                members.Add(member);
            }
            // 自选箱自身的 awardPreview（若配置）须与 OptionalGiftConfig.options 的集合完全一致。
            JsonElement giftEntry = items.GetProperty(sourceGiftId.ToString(CultureInfo.InvariantCulture));
            if (giftEntry.TryGetProperty("awardPreview", out JsonElement giftPreview) &&
                giftPreview.ValueKind == JsonValueKind.Array)
            {
                RewardInfo[] giftCandidates;
                try { giftCandidates = ReadRewards(config, giftPreview, 1); }
                catch (GameplayException exception)
                {
                    reason = exception.Message;
                    return false;
                }
                if (giftCandidates.Any(candidate => candidate.Type != 1 || candidate.Count != 1) ||
                    !giftCandidates.Select(candidate => candidate.Id).OrderBy(id => id)
                        .SequenceEqual(memberIds.OrderBy(id => id)))
                {
                    reason = $"分组名百分比随机箱的自选箱 {sourceGiftId} 的 awardPreview 与 options 不一致。";
                    return false;
                }
            }
            foreach (int memberId in memberIds)
            {
                if (!covered.Add(memberId))
                {
                    reason = $"分组名百分比随机箱的候选 {memberId} 同时归入多个分组。";
                    return false;
                }
            }
            groups.Add(new NamedGroupSpec(group, basisPoints, members.ToArray(), sourceGiftId));
        }
        if (covered.Count != previewById.Count)
        {
            reason = "分组名百分比随机箱的 awardPreview 候选未被分组自选箱完整覆盖。";
            return false;
        }
        spec = new NamedGroupBoxSpec(series, groups.ToArray());
        reason = "";
        return true;
    }

    /// <summary>只读诊断：列出分组名百分比随机箱的分组、来源自选箱、候选与权重。</summary>
    /// <param name="config">固定配置缓存。</param>
    /// <returns>可序列化的匹配清单、权重、规则与限制说明。</returns>
    public static object NamedGroupBoxStatus(GameConfig config)
    {
        List<object> matched = [];
        List<object> rejected = [];
        foreach (JsonProperty property in config.Table("ItemConfig").EnumerateObject())
        {
            JsonElement entry = property.Value;
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("useType", out JsonElement type) ||
                type.ValueKind != JsonValueKind.Number || !type.TryGetInt32(out int useType) || useType != 1)
                continue;
            string desc = entry.TryGetProperty("desc", out JsonElement descValue) &&
                          descValue.ValueKind == JsonValueKind.String ? PlainText(descValue.GetString()!).Trim() : "";
            string[] descLines = desc.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            // 只统计带百分比行的同名模板；同系列“随机到各圣衣的概率相等”箱（213220/213241-213243/213245）由 TryResolveRandom 等概率分支处理，不列入本规则拒绝。
            if (descLines.Length < 2 || !NamedGroupBoxLead.IsMatch(descLines[0]) ||
                !descLines.Skip(1).Any(line => line.Contains('%')))
                continue;
            int itemId = entry.TryGetProperty("id", out JsonElement idValue) ? idValue.GetInt32() : 0;
            string name = entry.TryGetProperty("name", out JsonElement nameValue) ? nameValue.GetString() ?? "" : "";
            if (TryParseNamedGroupBox(config, entry, out NamedGroupBoxSpec? spec, out string reason) && spec is not null &&
                TryResolveNamedGroupBox(config, entry, out ItemRandomRule? rule, out reason) && rule is not null)
            {
                matched.Add(new
                {
                    itemId, name,
                    series = spec.Series,
                    totalBasisPoints = spec.Groups.Sum(group => group.BasisPoints),
                    groups = spec.Groups.Select(group => new
                    {
                        group = group.Group,
                        basisPoints = group.BasisPoints,
                        percent = group.BasisPoints / 100m,
                        sourceOptionalGiftId = group.OptionalGiftId,
                        candidateCount = group.Candidates.Length,
                        candidates = group.Candidates.Select(candidate => new
                        {
                            type = candidate.Type, id = candidate.Id, count = candidate.Count,
                            name = ItemDisplayName(config, candidate)
                        }).ToArray()
                    }).ToArray(),
                    weights = rule.Weights,
                    totalWeight = rule.Weights.Sum(),
                    desc
                });
            }
            else
                rejected.Add(new { itemId, name, reason, desc });
        }
        return new
        {
            implemented = "useType=1 分组名百分比随机箱：说明“使用后随机下列一件<系列>装备：”+逐行“<组名>：N%”，百分比合计100%；awardPreview 为不重复单件候选，分组按同系列 useType=7 自选箱“<系列>·<组名>自选箱”的 OptionalGiftConfig.options 选项集合核对（各组互斥且完整覆盖 awardPreview），先按组百分比选组、组内等概率抽1项。",
            matchedCount = matched.Count,
            matched,
            rejectedCount = rejected.Count,
            rejected = rejected.Take(40).ToArray(),
            rules = new[]
            {
                "仅 useType=1 且 useArg 只允许 dropId/way/show/useGrid；说明去颜色标记并 Trim 后首行匹配 使用后随机下列一件<系列>装备：，其后每行匹配 <组名>：N%。",
                "百分比为正且最多两位小数，至少两个分组、组名不重复、合计必须精确为100%。",
                "awardPreview 每项仅允许 type/id/count 且 type=1、count=1、编号不重复且存在；必须全部被各组自选箱的选项覆盖。",
                "分组依据：ItemConfig 中名称严格等于“<系列>·<组名>自选箱”的 useType=7 自选箱必须唯一存在，且其 OptionalGiftConfig.options.itemid 集合非空、不重复、itemcount=1、与主箱 awardPreview 的对应项一致；该自选箱若配置 awardPreview，其集合也须与 options 完全一致。",
                "各组候选须互斥，所有组成员并集必须等于主箱 awardPreview 全集；组成员物品名称须包含系列名。",
                "权重：组内候选数的最小公倍数 common；每候选权重=组万分比×common/组内候选数（整数），等价于先按组百分比选组、再组内等概率；每箱独立抽1项并合并同类奖励。",
                "运行时顺序：BuffItemHelper → TryResolveRandom → 神宝箱/元宝箱 → TryResolveFixedText → TryResolvePairFixed → TryResolveAllPreview → TryResolveFixedList → TryResolveTwoItemBundle → TryResolveTruthBox → TryResolveGroupedRandom → TryResolveTieredRune → TryResolveXianhuanBox → 本分组名百分比规则；前序已支持礼包行为不变。",
                "未改游戏配置/decoded-config/WebRoot/proto/Generated/DB schema。"
            },
            limitations = new[]
            {
                "未登录线上 9377 抓包；依据本地 1460 ItemConfig（213244 desc/awardPreview，213231-213233 自选箱名称/awardPreview/useType=7）与 OptionalGiftConfig（213231-213233 options）核对。",
                "当前覆盖 213244 冥王圣衣随机箱（冥斗士87%/三巨头12%/双神1%，分组来源 213231/213232/213233 自选箱：7/3/2 件，合计12件）。同系列 213241/213242/213243/213245 为“随机到各圣衣的概率相等”，由 TryResolveRandom 等概率候选分支处理，不在本规则内。",
                "分组内等概率沿用 10742/43027-43028 分组概率先例；未线上抓包验证原服掉落表，decoded-config 无 DropConfig 表可查。",
                "其它带百分比或分组文案但缺少同系列自选箱映射依据的礼包保持原预留拒绝。"
            }
        };
    }

    // ===================== useType=1 唯一候选孵化蛋（30024-30027 荒古·神明/至尊/超脱/混沌孵化蛋） =====================
    private static readonly Regex SingleHatchDesc = new(
        @"^可随机孵化出以下(?<kind>[^\r\n，。；：:]{1,8}?)坐骑$", RegexOptions.CultureInvariant);
    private static readonly Regex SingleHatchName = new(
        @"^荒古·(?<kind>[^\r\n，。；：:]{1,8}?)孵化蛋$", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> SingleHatchUseArgFields = ["dropId", "way", "show", "useGrid"];

    /// <summary>解析唯一候选孵化蛋：说明与名称同品质、预览恰好一个坐骑，按使用数量放大。</summary>
    /// <param name="config">固定配置缓存，用于核对唯一候选为真实坐骑类物品。</param>
    /// <param name="entry">随机礼包 useType=1 的原始配置。</param>
    /// <param name="count">本次使用数量，结果按数量放大。</param>
    /// <param name="rewards">解析成功时按数量放大的奖励数组。</param>
    /// <param name="reason">失败时保留原预留分支的具体原因。</param>
    /// <returns>只有模板、品质与唯一候选全部核对通过时返回true。</returns>
    public static bool TryResolveSingleHatch(GameConfig config, JsonElement entry, int count,
        out RewardInfo[] rewards, out string reason)
    {
        rewards = [];
        reason = "该礼包描述不是已核实的唯一候选孵化蛋。";
        if (count is < 1 or > 500 || !entry.TryGetProperty("useType", out JsonElement useType) ||
            useType.GetInt32() != 1 ||
            !entry.TryGetProperty("desc", out JsonElement rawDescription) ||
            rawDescription.ValueKind != JsonValueKind.String ||
            !entry.TryGetProperty("name", out JsonElement rawName) || rawName.ValueKind != JsonValueKind.String ||
            !entry.TryGetProperty("awardPreview", out JsonElement preview) || preview.ValueKind != JsonValueKind.Array)
            return false;
        if (entry.TryGetProperty("useArg", out JsonElement useArg) &&
            (useArg.ValueKind != JsonValueKind.Object ||
             useArg.EnumerateObject().Any(field => !SingleHatchUseArgFields.Contains(field.Name))))
            return false;
        string description = PlainText(rawDescription.GetString()!).Trim();
        string name = PlainText(rawName.GetString()!).Trim();
        Match descMatch = SingleHatchDesc.Match(description);
        Match nameMatch = SingleHatchName.Match(name);
        if (!descMatch.Success || !nameMatch.Success ||
            !string.Equals(descMatch.Groups["kind"].Value, nameMatch.Groups["kind"].Value, StringComparison.Ordinal))
        {
            reason = "说明或名称不是“可随机孵化出以下<品质>坐骑”/“荒古·<品质>孵化蛋”的同品质模板。";
            return false;
        }
        if (preview.GetArrayLength() != 1)
        {
            reason = "孵化蛋预览不是唯一候选，不能按确定奖励发放。";
            return false;
        }
        RewardInfo[] candidates;
        try { candidates = ReadRewards(config, preview, 1); }
        catch (GameplayException exception)
        {
            reason = exception.Message;
            return false;
        }
        RewardInfo candidate = candidates[0];
        if (candidate.Type != 1 || candidate.Count != 1 || !IsMountItem(config, candidate.Id))
        {
            reason = "孵化蛋唯一候选不是已核实的坐骑类物品或数量不是1。";
            return false;
        }
        rewards = [new RewardInfo(candidate.Type, candidate.Id, Scale(candidate.Count, count))];
        reason = "";
        return true;
    }

    /// <summary>确认候选为 ItemConfig 中真实存在的坐骑类物品（itemEff=mountitem_* 且说明含“坐骑”）。</summary>
    private static bool IsMountItem(GameConfig config, int itemId)
    {
        if (!config.Table("ItemConfig").TryGetProperty(itemId.ToString(CultureInfo.InvariantCulture),
                out JsonElement entry) || entry.ValueKind != JsonValueKind.Object)
            return false;
        string itemEff = entry.TryGetProperty("itemEff", out JsonElement eff) && eff.ValueKind == JsonValueKind.String
            ? eff.GetString() ?? "" : "";
        string desc = entry.TryGetProperty("desc", out JsonElement descValue) && descValue.ValueKind == JsonValueKind.String
            ? PlainText(descValue.GetString()!) : "";
        return itemEff.StartsWith("mountitem_", StringComparison.Ordinal) &&
            desc.Contains("坐骑", StringComparison.Ordinal);
    }

    /// <summary>只读诊断：列出唯一候选孵化蛋的匹配/拒绝清单，不写角色数据。</summary>
    /// <param name="config">固定配置缓存。</param>
    /// <returns>可序列化的实现范围、匹配清单、拒绝项与限制说明。</returns>
    public static object SingleHatchStatus(GameConfig config)
    {
        List<object> matched = [];
        List<object> rejected = [];
        foreach (JsonProperty property in config.Table("ItemConfig").EnumerateObject())
        {
            JsonElement entry = property.Value;
            if (entry.ValueKind != JsonValueKind.Object ||
                !entry.TryGetProperty("useType", out JsonElement typeValue) ||
                !typeValue.TryGetInt32(out int useType) || useType != 1)
                continue;
            int itemId = entry.TryGetProperty("id", out JsonElement idValue) ? idValue.GetInt32() : 0;
            string name = entry.TryGetProperty("name", out JsonElement nameValue) &&
                nameValue.ValueKind == JsonValueKind.String ? nameValue.GetString() ?? "" : "";
            string desc = entry.TryGetProperty("desc", out JsonElement descValue) &&
                descValue.ValueKind == JsonValueKind.String ? PlainText(descValue.GetString()!).Trim() : "";
            Match lead = SingleHatchDesc.Match(desc);
            if (!lead.Success)
                continue;
            if (TryResolveSingleHatch(config, entry, 1, out RewardInfo[] rewards, out string reason))
            {
                RewardInfo reward = rewards[0];
                matched.Add(new
                {
                    itemId, name, desc,
                    quality = lead.Groups["kind"].Value,
                    reward = new
                    {
                        type = reward.Type, id = reward.Id, count = reward.Count,
                        name = ItemDisplayName(config, reward)
                    }
                });
            }
            else
                rejected.Add(new { itemId, name, desc, reason });
        }
        return new
        {
            implemented = "useType=1 唯一候选孵化蛋：说明“可随机孵化出以下<品质>坐骑”与名称“荒古·<品质>孵化蛋”同品质，awardPreview 恰好 1 项 type=1/count=1 且为坐骑类物品（itemEff=mountitem_*、desc 含“坐骑”）；无概率分支，按唯一候选发放并按使用数量放大、不预开物品。",
            matchedCount = matched.Count,
            matched,
            rejectedCount = rejected.Count,
            rejected,
            rules = new[]
            {
                "仅 useType=1，useArg 只允许 dropId/way/show/useGrid。",
                "说明必须匹配“可随机孵化出以下<品质>坐骑”，名称必须匹配“荒古·<品质>孵化蛋”且品质一致。",
                "awardPreview 必须恰好 1 项，字段仅 type/id/count，type=1、count=1，候选存在且为坐骑类物品。",
                "唯一候选不存在概率或分组分支，每使用1个孵化蛋发放1个该坐骑，按使用数量放大；不预开/不自动使用产出坐骑。",
                "多候选孵化蛋（30021 蛮兽/30022 纯血/30023 太古）因缺少概率或等概率文案保持原预留拒绝。",
                "运行时顺序：BuffItemHelper → TryResolveRandom → 神宝箱/元宝箱 → TryResolveFixedText → TryResolvePairFixed → TryResolveAllPreview → TryResolveFixedList → TryResolveTwoItemBundle → TryResolveTruthBox → TryResolveGroupedRandom → TryResolveTieredRune → TryResolveXianhuanBox → TryResolveNamedGroupBox → 本唯一候选孵化蛋；前序已支持礼包行为不变。",
                "未改游戏配置/decoded-config/WebRoot/proto/Generated/DB schema。"
            },
            limitations = new[]
            {
                "未登录线上 9377 抓包；依据本地 1460 ItemConfig.desc/awardPreview/name/itemEff 与同版本客户端 C3/8 使用协议。",
                "仅覆盖 30024-30027 四条唯一候选孵化蛋；30021-30023 多候选、43026 封神圣装随机箱（useType=48，8 候选无概率）等保持原拒绝。",
                "awardPreview 中 30025/30026/30027 均只展示 30122【神明】δ蓝煌天龙δ（与说明“至尊/超脱/混沌坐骑”名称不同，按配置原文以预览为准）；decoded-config 无 DropConfig 表可查。",
                "实测仅 testuser01；产出 30122 仅验证到账未验证坐骑激活/附体。"
            }
        };
    }

    // ===================== useType=7 自选礼包职业条件（转职分支 41011-41019） =====================
    private static bool IsBranchJob(int job) =>
        job is >= 101 and <= 303 && job / 100 is >= 1 and <= 3 && job % 100 is >= 1 and <= 3;

    /// <summary>只读诊断：统计 useType=7 自选礼包配置、分支职业选项与缺配置条目。</summary>
    /// <param name="config">固定配置缓存。</param>
    /// <returns>可序列化的覆盖统计、分支职业分组与规则说明。</returns>
    public static object OptionalGiftStatus(GameConfig config)
    {
        JsonElement gifts = config.Table("OptionalGiftConfig");
        JsonElement items = config.Table("ItemConfig");
        List<object> branchJobItems = [];
        List<object> missingConfig = [];
        List<int> missingIds = [];
        List<object> unsupportedJobs = [];
        int totalUseType7 = 0, configuredCount = 0;
        string? firstBranchOptions = null;
        bool allBranchOptionsIdentical = true;
        foreach (JsonProperty property in items.EnumerateObject())
        {
            JsonElement entry = property.Value;
            if (entry.ValueKind != JsonValueKind.Object ||
                !entry.TryGetProperty("useType", out JsonElement useTypeValue) ||
                useTypeValue.ValueKind != JsonValueKind.Number || !useTypeValue.TryGetInt32(out int useType) ||
                useType != 7 || !int.TryParse(property.Name, NumberStyles.None, CultureInfo.InvariantCulture,
                    out int itemId))
                continue;
            totalUseType7++;
            string name = entry.TryGetProperty("name", out JsonElement nameValue) &&
                          nameValue.ValueKind == JsonValueKind.String
                ? PlainText(nameValue.GetString()!).Trim() : "";
            if (!gifts.TryGetProperty(property.Name, out JsonElement gift) || gift.ValueKind != JsonValueKind.Object ||
                !gift.TryGetProperty("options", out JsonElement options) ||
                options.ValueKind != JsonValueKind.Array)
            {
                missingIds.Add(itemId);
                missingConfig.Add(new { itemId, name });
                continue;
            }
            configuredCount++;
            SortedDictionary<int, int> jobCounts = [];
            bool anyJob = false, fieldsSupported = true, itemsExist = true, countsAreOne = true;
            HashSet<int> rewardIds = [];
            int firstRewardId = 0, lastRewardId = 0;
            foreach (JsonElement option in options.EnumerateArray())
            {
                if (option.ValueKind != JsonValueKind.Object)
                {
                    fieldsSupported = false;
                    continue;
                }
                if (option.EnumerateObject().Any(field => !OptionFields.Contains(field.Name)))
                    fieldsSupported = false;
                if (option.TryGetProperty("job", out JsonElement job) && job.TryGetInt32(out int jobValue) &&
                    jobValue != 0)
                {
                    anyJob = true;
                    jobCounts[jobValue] = jobCounts.GetValueOrDefault(jobValue) + 1;
                }
                if (!option.TryGetProperty("itemid", out JsonElement rewardValue) ||
                    !rewardValue.TryGetInt32(out int rewardId) ||
                    !items.TryGetProperty(rewardId.ToString(CultureInfo.InvariantCulture), out _))
                {
                    itemsExist = false;
                }
                else
                {
                    rewardIds.Add(rewardId);
                    if (firstRewardId == 0)
                        firstRewardId = rewardId;
                    lastRewardId = rewardId;
                }
                if (!option.TryGetProperty("itemcount", out JsonElement countValue) ||
                    !countValue.TryGetInt32(out int optionCount) || optionCount != 1)
                    countsAreOne = false;
            }
            if (!anyJob)
                continue;
            if (jobCounts.Keys.Any(job => !IsBranchJob(job)))
            {
                unsupportedJobs.Add(new
                {
                    itemId, name,
                    jobs = jobCounts.Select(pair => new { job = pair.Key, count = pair.Value }).ToArray()
                });
                continue;
            }
            string rawOptions = options.GetRawText();
            firstBranchOptions ??= rawOptions;
            if (!string.Equals(firstBranchOptions, rawOptions, StringComparison.Ordinal))
                allBranchOptionsIdentical = false;
            int isJobFlag = gift.TryGetProperty("isJob", out JsonElement isJobValue) &&
                            isJobValue.TryGetInt32(out int isJobInt) ? isJobInt : 0;
            branchJobItems.Add(new
            {
                itemId, name,
                optionCount = options.GetArrayLength(),
                uniqueRewardItemCount = rewardIds.Count,
                allRewardItemsExist = itemsExist,
                fieldsSupported,
                allCountsAreOne = countsAreOne,
                isJob = isJobFlag,
                firstRewardItemId = firstRewardId,
                lastRewardItemId = lastRewardId,
                jobs = jobCounts.Select(pair => new { job = pair.Key, count = pair.Value }).ToArray()
            });
        }
        return new
        {
            implemented = "useType=7 自选礼包职业条件：按客户端 ChangeJobCC.getRewardJobArr(job, subJob) 允许 0、基础职业 job、job*100+subJob（含未转职 100/200/300 占位与转职分支 101..303）；选项继续使用 OptionalGiftConfig.options 原始数组一基索引，不重新编号。",
            totalUseType7,
            configuredCount,
            missingConfigCount = missingConfig.Count,
            missingConfigIds = missingIds,
            missingConfig,
            branchJobMatchedCount = branchJobItems.Count,
            branchJobItems,
            allBranchOptionsIdentical,
            unsupportedJobCount = unsupportedJobs.Count,
            unsupportedJobs,
            legacyConfiguredCount = configuredCount - branchJobItems.Count - unsupportedJobs.Count,
            supportedOptionFields = OptionFields.OrderBy(field => field, StringComparer.Ordinal).ToArray(),
            rules = new[]
            {
                "职业匹配仅针对带 job 的选项；job=0 视为全部职业可选。",
                "客户端 ChangeJobCC.getRewardJobArr(job, subJob)：allowed=[0] + (job∈JobConst ? job) + (Number(job+\"0\"+subJob)∈JobConst ? 该值)；本服 role.Job 为基础职业1/2/3，role.Game.SubJob 为首次转职分支0..3。",
                "未转职 subJob=0 允许 0/job/100/200/300（unBran 占位），不含 101..303；转职 subJob=1..3 允许 0/job/本职业分支 job*100+subJob（如道士 subJob=1 → 301 亡灵术士）。",
                "41011-41019 火龙铭纹·任选：每个礼包 180 项=9 个转职分支×20 个技能纹章，均带 job=101..303 且 isJob=1；未转职角色客户端列表为空、服务端拒绝；转职角色只能领本分支 20 项，以原始数组一基索引提交（101:1-20,102:21-40,103:41-60,201:61-80,202:81-100,203:101-120,301:121-140,302:141-160,303:161-180）。",
                "其它选项字段（level=1、zslimit=0、useGrid=0/1、sex、itemid/itemcount、id/type/bindType）保持既有 ResolveOptional 校验与发奖路径；未改游戏配置/DB schema。"
            },
            limitations = new[]
            {
                "未登录线上 9377 抓包；依据本地 1460 OptionalGiftConfig/ItemConfig 与同版本客户端 ChangeJobCC.getRewardJobArr、BagGiftMoreWin2.onGetOrigin/findIndex 与列表过滤逻辑核对。",
                "仅处理首次转职分支（ChangeJobHelper.FirstChange，SubJob 0..3）；配置中没有 >303 或复合职业号以外的选项。",
                "8 个缺 OptionalGiftConfig 的 useType=7 条目（10158/20027/30130/30131/30133/30134/30135/273401）无 options 数据，继续按既有行为拒绝并保留物品。"
            }
        };
    }

    private static string ItemDisplayName(GameConfig config, RewardInfo reward)
    {
        JsonElement source = config.Table(reward.Type == 1 ? "ItemConfig" : "MoneyConfig")
            .GetProperty(reward.Id.ToString(CultureInfo.InvariantCulture));
        return source.TryGetProperty("name", out JsonElement rawName) && rawName.ValueKind == JsonValueKind.String
            ? PlainText(rawName.GetString()!).Trim() : "";
    }

    /// <summary>只读诊断：列出由 TryResolveRandom 接受的 useType=1 逐行概率与等概率候选礼包。</summary>
    /// <param name="config">固定配置缓存。</param>
    /// <returns>可序列化的匹配清单、权重、规则与限制说明。</returns>
    public static object RandomRuleStatus(GameConfig config)
    {
        List<(int ItemId, object Row)> matched = [];
        foreach (JsonProperty property in config.Table("ItemConfig").EnumerateObject())
        {
            JsonElement entry = property.Value;
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("useType", out JsonElement type) ||
                type.GetInt32() != 1)
                continue;
            int itemId = entry.TryGetProperty("id", out JsonElement idValue) ? idValue.GetInt32() : 0;
            string name = entry.TryGetProperty("name", out JsonElement nameValue) ? nameValue.GetString() ?? "" : "";
            if (!TryResolveRandom(config, entry, out ItemRandomRule? rule, out _) || rule is null)
                continue;
            string desc = entry.TryGetProperty("desc", out JsonElement descValue) && descValue.ValueKind == JsonValueKind.String
                ? PlainText(descValue.GetString()!).Trim() : "";
            bool explicitProbability = rule.Evidence.Contains("百分比", StringComparison.Ordinal);
            object row = new
            {
                itemId, name,
                mode = explicitProbability ? "explicitProbability" : "equalCandidates",
                totalWeight = rule.Weights.Sum(),
                rewards = rule.Rewards.Select((reward, index) => new
                {
                    type = reward.Type, id = reward.Id, count = reward.Count, weight = rule.Weights[index]
                }).ToArray(),
                desc
            };
            matched.Add((itemId, row));
        }
        matched.Sort((left, right) => left.ItemId.CompareTo(right.ItemId));
        return new
        {
            implemented = "useType=1 随机礼包 TryResolveRandom（说明逐行概率与 awardPreview 一一对应，或明确候选随机一件且概率相等/均相等；支持 N%概率获得名称 与 N%概率 名称*数量 两种行写法、随机获得一件/一个/一种/N个/获得一件随机；名称允许 宝箱 后缀省略与 随机 前后缀语序互换；数量支持 万/w 等，货币文案支持 绑定/非绑/大额等修饰前缀）",
            matchedCount = matched.Count,
            matched = matched.Select(item => item.Row).ToArray(),
            rules = new[]
            {
                "逐行概率：每行 N%概率获得名称[*数量] 或 N%概率 名称*数量（如 100005/100012/615101），百分比合计100%，行数与 awardPreview 候选数相同；每个名称+数量唯一匹配未使用预览项。",
                "数量支持纯数字、百x万、千万、万/w（如 绑定灵符*30万=300000）；货币文案去除 大额/海量/大量/巨额/绑定/非绑 前缀后与 MoneyConfig 名称一致（绑定灵符→货币33 灵符），不剥离流通。",
                "名称匹配允许：实际物品名末尾“宝箱”省略（随机帝兵兵器→随机帝兵兵器宝箱）；文案“随机X”与物品名“X随机”语序互换（随机4级宝石→4级宝石随机）；仍要求名称+数量唯一匹配。",
                "等概率候选：说明含 概率相等 或 概率均相等，且明确 随机获得/随机到 一件/一个/一种/N个、获得一件随机 或 下列一件，无 各阶/各等级，统一概率（均为N%）须满足 单件概率×候选数=100%。",
                "运行时顺序：BuffItemHelper → TryResolveRandom → 神宝箱/元宝箱 → FixedText/PairFixed/AllPreview/TruthBox/GroupedRandom；本分支行为不变。"
            },
            limitations = new[]
            {
                "未登录线上 9377 抓包；依据本地 1460 ItemConfig.desc/awardPreview、MoneyConfig 名称与同版本客户端 C3/8。",
                "仅接受逐行概率或明确等概率候选两类；含 最高/额外/必定/同时/各阶/各等级、名称无法唯一匹配或分组概率的礼包（如 100014/100015/72022/73003/10740/40003/1010001-1010092/362011-362015）仍保持原预留拒绝。"
            }
        };
    }

    /// <summary>只读诊断：列出当前由固定奖励文案解析覆盖的 useType=1 礼包与保留的说明条目。</summary>
    /// <param name="config">固定配置缓存。</param>
    /// <returns>可序列化的实现范围、匹配清单和限制说明。</returns>
    public static object FixedTextStatus(GameConfig config)
    {
        List<object> matched = [];
        List<object> rejected = [];
        foreach (JsonProperty property in config.Table("ItemConfig").EnumerateObject())
        {
            JsonElement entry = property.Value;
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("useType", out JsonElement type) ||
                type.GetInt32() != 1)
                continue;
            int itemId = entry.TryGetProperty("id", out JsonElement idValue) ? idValue.GetInt32() : 0;
            string name = entry.TryGetProperty("name", out JsonElement nameValue) ? nameValue.GetString() ?? "" : "";
            string desc = entry.TryGetProperty("desc", out JsonElement descValue) && descValue.ValueKind == JsonValueKind.String
                ? PlainText(descValue.GetString()!).Trim() : "";
            if (TryResolveFixedText(config, entry, 1, out RewardInfo[] rewards, out string reason))
                matched.Add(new
                {
                    itemId, name,
                    rewards = rewards.Select(r => new { type = r.Type, id = r.Id, count = r.Count }).ToArray(),
                    desc,
                    existingPriority = itemId == 12010 || itemId is >= 320231 and <= 320244
                        ? "运行时先由未改动的元宝箱分支处理，结果相同" : null
                });
            else if (FixedLead.IsMatch(desc))
                rejected.Add(new { itemId, name, reason, desc });
        }
        return new
        {
            implemented = "useType=1 固定奖励文案礼包（说明明确写固定资源，无随机/概率/范围/多选项字样；按说明唯一匹配 MoneyConfig 或 ItemConfig 名称）",
            matchedCount = matched.Count,
            matched,
            rejectedLeadCount = rejected.Count,
            rejectedLead = rejected.Take(80).ToArray(),
            rules = new[]
            {
                "仅 useType=1 且说明以 打开/使用后/打开后/使用时可 + (可)获得 开头；useArg 只允许 dropId/way/show/useGrid。",
                "说明出现 随机/概率/之一/中的一项/任一/机会/有可能/可能/额外/保底/必得/最高/最低/百分比/数值/数字范围 一律保持原预留拒绝。",
                "奖励名称必须与 MoneyConfig 或 ItemConfig 唯一精确匹配（MoneyConfig 优先）；道具名标注的 *数量 或 数量+名称 必须与说明解析值一致。",
                "运行时顺序：BuffItemHelper → TryResolveRandom → 神宝箱/元宝箱既有分支 → 本固定奖励解析；前序已支持礼包行为不变。",
                "未改游戏配置/decoded-config/WebRoot/proto/Generated/DB schema。"
            },
            limitations = new[]
            {
                "未登录线上 9377 抓包；依据本地 1460 ItemConfig.desc 与 MoneyConfig/ItemConfig 名称核对。",
                "含随机/范围/多选文案或名称数量冲突的礼包仍走原预留拒绝；仅覆盖固定奖励文案类，不代表审计中其它 367/455 类全部完成。",
                "说明首行之外只做随机字样过滤，不解析用途说明段落；多行仅支持“以下材料：[名称]*数量”。"
            },
            allPreview = AllPreviewStatus(config),
            fixedList = FixedListStatus(config),
            twoItemBundle = TwoItemBundleStatus(config),
            xianhuanBox = XianhuanBoxStatus(config),
            namedGroupBox = NamedGroupBoxStatus(config),
            singleHatch = SingleHatchStatus(config),
            truthBox = TruthBoxStatus(config),
            probabilityBox = ProbabilityBoxHelper.Status(config),
            groupedRandom = GroupedRandomStatus(config),
            pairFixed = PairFixedStatus(config),
            randomRule = RandomRuleStatus(config),
            tieredRune = TieredRuneStatus(config),
            optionalGift = OptionalGiftStatus(config)
        };
    }

    private static bool TryReadFixedRewards(GameConfig config, string body, out List<RewardInfo> rewards,
        out string reason)
    {
        rewards = [];
        reason = "该礼包描述不是明确的固定奖励。";
        if (body.Length == 0)
            return false;
        string[] lines = body.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0)
            return false;
        // 模板B：打开可获得以下材料：[名称]*数量（全部行均为材料行）。
        if (lines[0].StartsWith("以下材料", StringComparison.Ordinal))
        {
            string first = lines[0];
            int colon = first.IndexOfAny(['：', ':']);
            if (colon < 0 || colon != first.Length - 1 || lines.Length < 2)
                return false;
            for (int index = 1; index < lines.Length; index++)
                if (!TryReadFixedMaterial(config, lines[index], rewards, out reason))
                    return false;
            return rewards.Count > 0;
        }
        // 模板A/C/D：说明首行就是唯一奖励，其余行只能是已过滤随机字样的用途说明。
        return TryReadFixedMaterial(config, lines[0], rewards, out reason);
    }

    private static bool TryReadFixedMaterial(GameConfig config, string rawLine, List<RewardInfo> rewards,
        out string reason)
    {
        reason = "该礼包描述不是已核实的固定奖励格式。";
        string line = rawLine.Trim().TrimEnd('!', '！', '。', ' ');
        if (line.Length == 0)
            return false;
        string name, quantityText;
        Match bracket = FixedMaterialLine.Match(line);
        if (bracket.Success)
        {
            name = bracket.Groups["name"].Value.Trim();
            quantityText = bracket.Groups["num"].Value;
        }
        else
        {
            Match item = FixedItemNameAndNumber.Match(line);
            if (item.Success)
            {
                name = item.Groups["name"].Value.Trim();
                quantityText = item.Groups["num"].Value;
            }
            else
            {
                Match quantity = FixedQuantityAndName.Match(line);
                if (!quantity.Success)
                    return false;
                name = quantity.Groups["name"].Value.Trim();
                quantityText = quantity.Groups["qty"].Value;
            }
        }
        if (name.Length == 0 || !TryParseFixedQuantity(quantityText, out long amount) || amount <= 0)
        {
            reason = "固定奖励名称或数量无法核对。";
            return false;
        }
        if (!TryResolveFixedName(config, name, out RewardInfo template))
        {
            reason = $"固定奖励“{name}”在货币与物品配置中无法唯一匹配。";
            return false;
        }
        RewardInfo reward = new(template.Type, template.Id, amount);
        ValidateReward(config, reward);
        rewards.Add(reward);
        return true;
    }

    private static bool TryResolveFixedName(GameConfig config, string name, out RewardInfo reward)
    {
        reward = null!;
        FixedNameIndex index = FixedNameIndexes.GetOrAdd(config, BuildFixedNameIndex);
        if (index.MoneyNames.TryGetValue(name, out int moneyId))
        {
            reward = new RewardInfo(0, moneyId, 1);
            return true;
        }
        if (index.ItemNames.TryGetValue(name, out int itemId))
        {
            reward = new RewardInfo(1, itemId, 1);
            return true;
        }
        return false;
    }

    private static FixedNameIndex BuildFixedNameIndex(GameConfig config)
    {
        Dictionary<string, int> money = UniqueNames(config.Table("MoneyConfig"));
        Dictionary<string, int> items = UniqueNames(config.Table("ItemConfig"));
        return new FixedNameIndex(money, items);
    }

    private static Dictionary<string, int> UniqueNames(JsonElement table)
    {
        Dictionary<string, int> names = [];
        HashSet<string> ambiguous = [];
        foreach (JsonProperty property in table.EnumerateObject())
        {
            JsonElement value = property.Value;
            if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("name", out JsonElement nameValue) ||
                nameValue.ValueKind != JsonValueKind.String ||
                !int.TryParse(property.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int id))
                continue;
            string name = (nameValue.GetString() ?? "").Trim();
            if (name.Length == 0 || ambiguous.Contains(name))
                continue;
            if (names.ContainsKey(name))
            {
                names.Remove(name);
                ambiguous.Add(name);
            }
            else
                names[name] = id;
        }
        return names;
    }

    private static bool TryParseFixedQuantity(string text, out long amount)
    {
        amount = 0;
        decimal value;
        Match hundred = Regex.Match(text, @"^(?<a>\d+)百(?<b>\d*)万$", RegexOptions.CultureInvariant);
        if (hundred.Success)
        {
            decimal a = decimal.Parse(hundred.Groups["a"].Value, CultureInfo.InvariantCulture);
            decimal b = hundred.Groups["b"].Value.Length == 0 ? 0 :
                decimal.Parse(hundred.Groups["b"].Value, CultureInfo.InvariantCulture);
            value = (a * 100 + b) * 10000;
        }
        else
        {
            Match thousand = Regex.Match(text, @"^(?<a>\d+)千万$", RegexOptions.CultureInvariant);
            if (thousand.Success)
                value = decimal.Parse(thousand.Groups["a"].Value, CultureInfo.InvariantCulture) * 10000000;
            else
            {
                Match unit = Regex.Match(text, @"^(?<a>\d+(?:\.\d+)?)(?:万|[wW])$", RegexOptions.CultureInvariant);
                if (unit.Success)
                    value = decimal.Parse(unit.Groups["a"].Value, CultureInfo.InvariantCulture) * 10000;
                else if (Regex.IsMatch(text, @"^\d+$", RegexOptions.CultureInvariant))
                    value = decimal.Parse(text, CultureInfo.InvariantCulture);
                else
                    return false;
            }
        }
        if (value <= 0 || value > long.MaxValue || value != decimal.Truncate(value))
            return false;
        amount = (long)value;
        return true;
    }

    /// <summary>读取完整的标准奖励数组，不将职业、性别或其他未知字段静默丢弃。</summary>
    /// <param name="config">固定配置缓存。</param><param name="array">标准type/id/count数组。</param>
    /// <param name="count">放大奖励的使用数量。</param><returns>经过验证的奖励数组。</returns>
    private static RewardInfo[] ReadRewards(GameConfig config, JsonElement array, int count)
    {
        if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() == 0)
            throw new GameplayException("礼包奖励数组为空或格式不正确，物品已保留。");
        List<RewardInfo> result = [];
        foreach (JsonElement element in array.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object ||
                element.EnumerateObject().Any(field => !RewardFields.Contains(field.Name)) ||
                !ReadInt(element, "type", out int type) || !ReadInt(element, "id", out int id) ||
                !ReadLong(element, "count", out long amount))
                throw new GameplayException("礼包奖励含未知条件或不完整字段，物品已保留。");
            RewardInfo reward = new(type, id, Scale(amount, count));
            ValidateReward(config, reward);
            result.Add(reward);
        }
        return result.ToArray();
    }

    /// <summary>核对奖励类型、编号和同步精度上限，避免消耗礼包后才发现无法发奖。</summary>
    /// <param name="config">固定配置缓存。</param><param name="reward">需要检查的单项奖励。</param>
    private static void ValidateReward(GameConfig config, RewardInfo reward)
    {
        if (reward.Count <= 0 || reward.Count > BagHelper.MaximumExactInteger ||
            reward.Type is not (0 or 1) || reward.Id < 0 || reward.Type == 1 && reward.Id == 0 ||
            reward.Type == 1 && (reward.Count > int.MaxValue || !config.Table("ItemConfig").TryGetProperty(
                reward.Id.ToString(CultureInfo.InvariantCulture), out _)) ||
            reward.Type == 0 && !config.Table("MoneyConfig").TryGetProperty(
                reward.Id.ToString(CultureInfo.InvariantCulture), out _))
            throw new GameplayException("礼包奖励类型、编号或数量无效，物品已保留。");
    }

    /// <summary>按预览编号读取真实名称，只允许明确同级前缀的省略，拒绝模糊包含匹配。</summary>
    /// <param name="config">固定配置缓存。</param><param name="reward">待匹配的预览奖励。</param>
    /// <param name="name">概率文案中的奖励名称。</param><param name="description">完整说明，用于核实省略等级。</param>
    /// <returns>名称严格匹配或明确等级前缀一致时返回true。</returns>
    private static bool RewardNameMatches(GameConfig config, RewardInfo reward, string name, string description)
    {
        JsonElement source = config.Table(reward.Type == 1 ? "ItemConfig" : "MoneyConfig")
            .GetProperty(reward.Id.ToString(CultureInfo.InvariantCulture));
        if (!source.TryGetProperty("name", out JsonElement rawName) ||
            rawName.ValueKind != JsonValueKind.String)
            return false;
        string actual = PlainText(rawName.GetString()!).Trim();
        if (string.Equals(actual, name, StringComparison.Ordinal))
            return true;
        if (reward.Type == 0 && ProbabilityCurrencyNameMatches(name, actual))
            return true;
        // 100012 文案“随机帝兵兵器”省略实际物品名末尾“宝箱”（随机帝兵兵器宝箱）。
        string actualCore = actual.EndsWith("宝箱", StringComparison.Ordinal) ? actual[..^2] : actual;
        if (actualCore.Length > 0 && string.Equals(actualCore, name, StringComparison.Ordinal))
            return true;
        // 100005 文案“随机4级宝石/随机5级宝石”与物品名“4级宝石随机/5级宝石随机”仅“随机”前后缀语序互换。
        if (name.StartsWith("随机", StringComparison.Ordinal) && actualCore.EndsWith("随机", StringComparison.Ordinal) &&
            actualCore.Length > 2 && string.Equals(name[2..], actualCore[..^2], StringComparison.Ordinal))
            return true;
        Match level = Regex.Match(actual, @"^(?<level>\d+级)(?<name>.+)$", RegexOptions.CultureInvariant);
        return level.Success && level.Groups["name"].Value == name &&
            description.Contains(level.Groups["level"].Value, StringComparison.Ordinal);
    }

    private static readonly string[] ProbabilityCurrencyModifiers = ["大额", "海量", "大量", "巨额", "绑定", "非绑"];

    /// <summary>概率文案的货币展示名允许带绑定/大额等修饰前缀；实际货币名保持不变，避免流通/非流通混配。</summary>
    /// <param name="copy">概率行中的货币文案名。</param>
    /// <param name="actual">MoneyConfig 中的实际货币名。</param>
    /// <returns>去除修饰前缀后与真实货币名完全一致时返回 true。</returns>
    private static bool ProbabilityCurrencyNameMatches(string copy, string actual)
    {
        string result = copy.Trim();
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (string modifier in ProbabilityCurrencyModifiers)
            {
                if (result.Length > modifier.Length && result.StartsWith(modifier, StringComparison.Ordinal))
                {
                    result = result[modifier.Length..];
                    changed = true;
                    break;
                }
            }
        }
        return result.Length > 0 && string.Equals(result, actual, StringComparison.Ordinal);
    }

    /// <summary>移除客户端颜色标记并统一换行，不删除文案里的数量、百分号或名称。</summary>
    /// <param name="value">原始客户端说明。</param><returns>便于逐行核对的文本。</returns>
    private static string PlainText(string value) => Markup.Replace(value, "")
        .Replace("|", "", StringComparison.Ordinal).Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>以无损整数形式读取必填配置字段。</summary>
    /// <param name="entry">配置对象。</param><param name="name">字段名。</param>
    /// <param name="value">成功后的整数值。</param><returns>存在且为Int32数字时返回true。</returns>
    private static bool ReadInt(JsonElement entry, string name, out int value)
    {
        value = 0;
        return entry.TryGetProperty(name, out JsonElement field) &&
            field.ValueKind == JsonValueKind.Number && field.TryGetInt32(out value);
    }

    /// <summary>以无损长整数形式读取必填配置字段。</summary>
    /// <param name="entry">配置对象。</param><param name="name">字段名。</param>
    /// <param name="value">成功后的长整数值。</param><returns>存在且为Int64数字时返回true。</returns>
    private static bool ReadLong(JsonElement entry, string name, out long value)
    {
        value = 0;
        return entry.TryGetProperty(name, out JsonElement field) &&
            field.ValueKind == JsonValueKind.Number && field.TryGetInt64(out value);
    }

    /// <summary>以本服500个上限限制单次工作量；C3/8、C3/18客户端不保证自动分包。</summary>
    /// <param name="count">本次使用数量。</param>
    private static void ValidateCount(int count)
    {
        if (count is < 1 or > 500)
            throw new GameplayException("单次礼包使用数量应在1到500之间。");
    }

    /// <summary>在乘法之前检查奖励精度边界，避免整数溢出后生成错误奖励。</summary>
    /// <param name="amount">单个礼包的正数奖励。</param><param name="count">有效使用数量。</param>
    /// <returns>保持double整数精度的批量奖励数量。</returns>
    private static long Scale(long amount, int count)
    {
        if (amount <= 0 || amount > BagHelper.MaximumExactInteger / count)
            throw new GameplayException("礼包奖励数量超出范围，物品已保留。");
        return amount * count;
    }
}

/// <summary>由明确配置文案恢复的单项随机规则；权重只表示已确认的相对概率。</summary>
/// <param name="Rewards">按概率文案对应的候选奖励。</param>
/// <param name="Weights">与奖励逐项对应的正整数权重。</param>
/// <param name="Evidence">规则依据及恢复边界。</param>
internal sealed record ItemRandomRule(RewardInfo[] Rewards, int[] Weights, string Evidence);
