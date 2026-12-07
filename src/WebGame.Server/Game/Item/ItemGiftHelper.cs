using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WebGame.Server;

/// <summary>只解析有明确配置依据的礼包奖励，不扣物、保存或发送消息。</summary>
internal static class ItemGiftHelper
{
    private static readonly Regex Markup = new(@"\|C:[^&|]*&T:", RegexOptions.CultureInvariant);
    private static readonly Regex ProbabilityLine = new(
        @"(?m)^\s*(?<probability>\d+(?:\.\d+)?)\s*%\s*概率(?:获得|获取|得到)\s*(?<name>[^\r\n*×]+?)(?:\s*[*×]\s*(?<count>\d+))?\s*$",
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
        // 未接通转生与转职事实前，不能将101等复合职业号猜成普通职业号。
        if (option.TryGetProperty("job", out JsonElement job) &&
            (!job.TryGetInt32(out int requiredJob) || requiredJob != 0 && requiredJob != role.Job))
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
                    !long.TryParse(line.Groups["count"].Value, NumberStyles.None, CultureInfo.InvariantCulture,
                        out amount))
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
        if (!description.Contains("概率相等", StringComparison.Ordinal) ||
            description.Contains("各阶", StringComparison.Ordinal) ||
            description.Contains("各等级", StringComparison.Ordinal) ||
            !Regex.IsMatch(description, @"(?:随机获得|随机到)[^\r\n]*(?:一件|一个)|下列一件",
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
        Match level = Regex.Match(actual, @"^(?<level>\d+级)(?<name>.+)$", RegexOptions.CultureInvariant);
        return level.Success && level.Groups["name"].Value == name &&
            description.Contains(level.Groups["level"].Value, StringComparison.Ordinal);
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
