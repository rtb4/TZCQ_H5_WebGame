using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WebGame.Server;

/// <summary>useType=48 特殊宝箱中具备完整逐行概率文案且与 awardPreview 全量一一对应的抽取。</summary>
internal static class ProbabilityBoxHelper
{
    private enum LeadKind
    {
        RandomItems,
        OneOfItems
    }

    /// <summary>已逐项核对的箱型模板：useArg、预览条数、首行/概率行写法与名称展示差异。</summary>
    private sealed record BoxTemplate(int UseArg, int PreviewCount, LeadKind Lead, bool AllowBoxSuffixOmission);

    /// <summary>本次只开放已逐项核对的三个箱型：72005（useArg 46）、72006（useArg 47）与 100011 龙族宝箱（useArg 35）。</summary>
    private static readonly Dictionary<int, BoxTemplate> Supported = new()
    {
        [72005] = new(46, 13, LeadKind.RandomItems, false),
        [72006] = new(47, 12, LeadKind.RandomItems, false),
        [100011] = new(35, 4, LeadKind.OneOfItems, true)
    };
    private static readonly Regex Markup = new(@"\|C:[^&|]*&T:", RegexOptions.CultureInvariant);
    private static readonly Regex LeadRandomItems = new(@"^打开后可随机获得以下物品[：:]?$", RegexOptions.CultureInvariant);
    private static readonly Regex LeadOneOfItems = new(@"^使用后可获得以下道具之一[：:]?$", RegexOptions.CultureInvariant);
    private static readonly Regex ProbabilityLineObtain = new(
        @"^(?<percent>\d+(?:\.\d{1,2})?)%概率获得(?<body>[^\r\n]+?)$", RegexOptions.CultureInvariant);
    private static readonly Regex ProbabilityLineSpaced = new(
        @"^(?<percent>\d+(?:\.\d{1,2})?)%概率\s+(?<body>[^\r\n]+?)$", RegexOptions.CultureInvariant);
    private static readonly Regex QuantitySuffix = new(
        @"^(?<name>.+?)[*×](?<qty>\d+)(?<unit>万|亿)?$", RegexOptions.CultureInvariant);
    private static readonly Regex BracketTag = new(@"\[[^\]]*\]", RegexOptions.CultureInvariant);

    /// <summary>一次概率行；同一行用斜杠并列的名称共享该行概率并在组内等概率抽取。</summary>
    /// <param name="BasisPoints">该行百分比换算为万分比（100%=10000）。</param>
    /// <param name="Rewards">该行对应的预览奖励条目，每项仅计一次。</param>
    /// <param name="Text">原始概率行文案，便于诊断。</param>
    internal sealed record Entry(int BasisPoints, RewardInfo[] Rewards, string Text);

    /// <summary>完整校验后的概率宝箱规则；总权重固定10000。</summary>
    /// <param name="ItemId">道具编号。</param>
    /// <param name="Name">道具名称。</param>
    /// <param name="Entries">逐行概率分组。</param>
    /// <param name="Evidence">配置依据与恢复边界。</param>
    internal sealed record Rule(int ItemId, string Name, Entry[] Entries, string Evidence);

    /// <summary>运行时解析并独立抽取；参数或配置不一致时拒绝并保留物品。</summary>
    /// <param name="config">固定配置缓存。</param>
    /// <param name="entry">useType=48 宝箱配置。</param>
    /// <param name="count">本次使用数量，1至500。</param>
    /// <returns>按类型与编号合并的实际奖励。</returns>
    public static RewardInfo[] Resolve(GameConfig config, JsonElement entry, int count)
    {
        if (count is < 1 or > 500)
            throw new GameplayException("单次礼包使用数量应在1到500之间。");
        if (!TryResolve(config, entry, out Rule? rule, out string reason) || rule is null)
            throw new GameplayException($"该概率宝箱的说明与预览无法完整核对：{reason}物品已保留。");
        return Roll(rule, count);
    }

    /// <summary>严格解析逐行概率文案并与 awardPreview 全量核对；任何缺项、多项或无法对应都拒绝。</summary>
    /// <param name="config">固定配置缓存。</param>
    /// <param name="entry">道具配置。</param>
    /// <param name="rule">成功时的概率规则。</param>
    /// <param name="reason">失败时的具体原因。</param>
    /// <returns>只有概率合计100%且预览全部覆盖时返回true。</returns>
    public static bool TryResolve(GameConfig config, JsonElement entry, out Rule? rule, out string reason)
    {
        rule = null;
        reason = "尚未纳入已核对的逐行概率模板。";
        if (!entry.TryGetProperty("id", out JsonElement rawId) || !rawId.TryGetInt32(out int itemId) ||
            !Supported.TryGetValue(itemId, out BoxTemplate? template) || template is null)
            return false;
        reason = "宝箱基础字段与已核对模板不一致。";
        if (!entry.TryGetProperty("useType", out JsonElement useType) || !useType.TryGetInt32(out int type) ||
            type != 48 ||
            !entry.TryGetProperty("useArg", out JsonElement useArg) || !useArg.TryGetInt32(out int arg) ||
            arg != template.UseArg ||
            !entry.TryGetProperty("descIndex", out JsonElement descIndex) ||
            !descIndex.TryGetInt32(out int descType) || descType != 101 ||
            !entry.TryGetProperty("desc", out JsonElement rawDesc) || rawDesc.ValueKind != JsonValueKind.String ||
            !entry.TryGetProperty("awardPreview", out JsonElement preview) ||
            preview.ValueKind != JsonValueKind.Array || preview.GetArrayLength() != template.PreviewCount)
            return false;
        string name = entry.TryGetProperty("name", out JsonElement rawName) &&
            rawName.ValueKind == JsonValueKind.String ? PlainText(rawName.GetString()!) : "";
        if (name.Length == 0)
            return false;
        // 预览只允许 type/id/count 三项，所有类型与编号都必须真实存在。
        List<RewardInfo> previewRewards = [];
        foreach (JsonElement item in preview.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object ||
                item.EnumerateObject().Any(field => field.Name is not ("type" or "id" or "count")))
            {
                reason = "awardPreview 含未确认的附加字段。";
                return false;
            }
            if (!item.TryGetProperty("type", out JsonElement typeValue) || !typeValue.TryGetInt32(out int rewardType) ||
                rewardType is not (0 or 1) ||
                !item.TryGetProperty("id", out JsonElement idValue) || !idValue.TryGetInt32(out int rewardId) ||
                !item.TryGetProperty("count", out JsonElement countValue) || !countValue.TryGetInt64(out long rewardCount) ||
                rewardCount <= 0 || rewardCount > BagHelper.MaximumExactInteger)
            {
                reason = "awardPreview 条目字段无效。";
                return false;
            }
            if (!RewardExists(config, rewardType, rewardId) ||
                RewardActualName(config, rewardType, rewardId).Length == 0)
            {
                reason = $"awardPreview 引用的奖励不存在或缺少名称（type={rewardType},id={rewardId}）。";
                return false;
            }
            previewRewards.Add(new RewardInfo(rewardType, rewardId, rewardCount));
        }

        string description = PlainText(rawDesc.GetString()!);
        string[] lines = description.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        bool leadOk = template.Lead switch
        {
            LeadKind.RandomItems => lines.Length > 0 && LeadRandomItems.IsMatch(lines[0]),
            LeadKind.OneOfItems => lines.Length > 0 && LeadOneOfItems.IsMatch(lines[0]),
            _ => false
        };
        if (lines.Length < 2 || !leadOk)
        {
            reason = "说明不是已核对的首行格式（“打开后可随机获得以下物品：”或“使用后可获得以下道具之一：”）。";
            return false;
        }
        Regex probabilityRegex = template.Lead == LeadKind.OneOfItems ? ProbabilityLineSpaced : ProbabilityLineObtain;

        List<Entry> entries = [];
        bool[] used = new bool[previewRewards.Count];
        int totalBasisPoints = 0;
        foreach (string line in lines.Skip(1))
        {
            Match lineMatch = probabilityRegex.Match(line);
            if (!lineMatch.Success)
            {
                reason = $"存在无法核对的说明行：{line}";
                return false;
            }
            if (!decimal.TryParse(lineMatch.Groups["percent"].Value, NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out decimal percent) || percent <= 0)
            {
                reason = $"概率数值无效：{line}";
                return false;
            }
            decimal scaled = percent * 100m;
            if (scaled != decimal.Truncate(scaled) || scaled > 10000m)
            {
                reason = $"概率精度超过两位小数：{line}";
                return false;
            }
            int basisPoints = (int)scaled;
            string body = lineMatch.Groups["body"].Value.Trim();
            string namesPart = body;
            long quantity = 1;
            Match suffix = QuantitySuffix.Match(body);
            if (suffix.Success)
            {
                namesPart = suffix.Groups["name"].Value.Trim();
                if (!long.TryParse(suffix.Groups["qty"].Value, NumberStyles.None,
                        CultureInfo.InvariantCulture, out long rawQuantity) || rawQuantity <= 0)
                {
                    reason = $"数量数值无效：{line}";
                    return false;
                }
                long multiplier = suffix.Groups["unit"].Value switch { "万" => 10000L, "亿" => 100000000L, _ => 1L };
                if (rawQuantity > long.MaxValue / multiplier)
                {
                    reason = $"数量超出范围：{line}";
                    return false;
                }
                quantity = rawQuantity * multiplier;
                if (quantity > BagHelper.MaximumExactInteger)
                {
                    reason = $"数量超出范围：{line}";
                    return false;
                }
            }
            string[] names = namesPart.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (names.Length == 0)
            {
                reason = $"缺少奖励名称：{line}";
                return false;
            }
            // “女娲/瑶姬/嫦娥图鉴”这类共享后缀写法：前置名称继承末项的“图鉴”后缀。
            if (names.Length > 1 && names[^1].EndsWith("图鉴", StringComparison.Ordinal))
            {
                for (int index = 0; index < names.Length - 1; index++)
                    if (!names[index].EndsWith("图鉴", StringComparison.Ordinal))
                        names[index] += "图鉴";
            }
            List<RewardInfo> rewards = [];
            foreach (string candidateName in names)
            {
                if (!TryTakePreviewReward(config, previewRewards, used, candidateName, quantity,
                        template.AllowBoxSuffixOmission, out RewardInfo? found))
                {
                    reason = $"文案“{candidateName}”×{quantity} 无法唯一对应 awardPreview 中尚未使用的条目。";
                    return false;
                }
                rewards.Add(found!);
            }
            entries.Add(new Entry(basisPoints, rewards.ToArray(), line));
            totalBasisPoints += basisPoints;
        }
        if (totalBasisPoints != 10000)
        {
            reason = $"概率合计不是100%（实际{totalBasisPoints / 100m}%）。";
            return false;
        }
        if (used.Any(value => !value))
        {
            reason = "awardPreview 存在未被概率文案覆盖的条目。";
            return false;
        }
        string evidence = template.Lead == LeadKind.OneOfItems
            ? "ItemConfig.desc逐行“N%概率 名称[*数量]”合计100%，逐项唯一对应awardPreview；文案名称可省略实际名称末尾“宝箱”（随机圣兵兵器→随机圣兵兵器宝箱），每箱独立按行概率抽取1项。"
            : "ItemConfig.desc逐行“N%概率获得名称[*数量]”合计100%，逐项唯一对应awardPreview；同一行斜杠并列名称共享该行概率并在组内等概率抽取。";
        rule = new Rule(itemId, name, entries.ToArray(), evidence);
        reason = "";
        return true;
    }

    /// <summary>每个宝箱独立抽取一次；先按概率行选组，再在组内候选等概率选择。</summary>
    /// <param name="rule">已通过完整核对的概率规则。</param>
    /// <param name="count">正数宝箱数量，最大500。</param>
    /// <returns>按类型与编号合并后的实际奖励。</returns>
    public static RewardInfo[] Roll(Rule rule, int count)
    {
        if (count is < 1 or > 500)
            throw new GameplayException("单次礼包使用数量应在1到500之间。");
        int total = rule.Entries.Sum(entry => entry.BasisPoints);
        if (rule.Entries.Length < 2 || total != 10000 ||
            rule.Entries.Any(entry => entry.BasisPoints <= 0 || entry.Rewards.Length == 0))
            throw new GameplayException("概率宝箱规则无效，物品已保留。");
        Dictionary<(int Type, int Id), long> rewards = [];
        for (int draw = 0; draw < count; draw++)
        {
            int roll = Random.Shared.Next(10000);
            Entry? picked = null;
            foreach (Entry entry in rule.Entries)
            {
                roll -= entry.BasisPoints;
                if (roll < 0)
                {
                    picked = entry;
                    break;
                }
            }
            if (picked is null)
                throw new GameplayException("概率宝箱规则无效，物品已保留。");
            RewardInfo reward = picked.Rewards[Random.Shared.Next(picked.Rewards.Length)];
            (int Type, int Id) key = (reward.Type, reward.Id);
            long current = rewards.GetValueOrDefault(key);
            if (reward.Count <= 0 || current > BagHelper.MaximumExactInteger - reward.Count)
                throw new GameplayException("宝箱累计奖励数量超出范围，物品已保留。");
            rewards[key] = current + reward.Count;
        }
        return rewards.Select(pair => new RewardInfo(pair.Key.Type, pair.Key.Id, pair.Value)).ToArray();
    }

    /// <summary>只读诊断：列出 useType=48 中已覆盖与尚未覆盖的箱型，不写角色数据。</summary>
    /// <param name="config">固定配置缓存。</param>
    /// <returns>可序列化的实现范围、匹配清单与限制说明。</returns>
    public static object Status(GameConfig config)
    {
        List<object> matched = [];
        List<object> existing = [];
        List<object> notCovered = [];
        foreach (JsonProperty property in config.Table("ItemConfig").EnumerateObject())
        {
            JsonElement entry = property.Value;
            if (entry.ValueKind != JsonValueKind.Object ||
                !entry.TryGetProperty("useType", out JsonElement typeValue) ||
                !typeValue.TryGetInt32(out int useType) || useType != 48)
                continue;
            int itemId = entry.TryGetProperty("id", out JsonElement idValue) ? idValue.GetInt32() : 0;
            string name = entry.TryGetProperty("name", out JsonElement nameValue) &&
                nameValue.ValueKind == JsonValueKind.String ? nameValue.GetString() ?? "" : "";
            if (itemId == 12060)
            {
                existing.Add(new
                {
                    itemId, name,
                    handler = "FlippingFunHelper.BoxRewards（既有翻翻乐宝箱：必得20×10572与1×12056，额外5%概率12054）"
                });
                continue;
            }
            if (itemId == 73002)
            {
                existing.Add(new { itemId, name, handler = "火龙币（非宝箱兑换材料，无逐行概率文案，不纳入本规则）" });
                continue;
            }
            if (TryResolve(config, entry, out Rule? rule, out string reason) && rule is not null)
            {
                matched.Add(new
                {
                    itemId, name,
                    useArg = entry.GetProperty("useArg").GetInt32(),
                    totalBasisPoints = rule.Entries.Sum(item => item.BasisPoints),
                    entries = rule.Entries.Select(item => new
                    {
                        percent = item.BasisPoints / 100m,
                        basisPoints = item.BasisPoints,
                        groupSize = item.Rewards.Length,
                        text = item.Text,
                        rewards = item.Rewards.Select(reward => new
                        {
                            type = reward.Type,
                            id = reward.Id,
                            count = reward.Count,
                            name = RewardActualName(config, reward.Type, reward.Id)
                        }).ToArray()
                    }).ToArray()
                });
            }
            else
                notCovered.Add(new { itemId, name, reason });
        }
        return new
        {
            implemented = "useType=48 特殊宝箱：红金浮雕宝箱 72005、雪星银铸宝箱 72006（首行“打开后可随机获得以下物品：”+逐行“N%概率获得名称[*数量]”）与龙族宝箱 100011（首行“使用后可获得以下道具之一：”+逐行“N%概率 名称*数量”）；每行唯一对应 awardPreview 条目且合计100%、预览全部覆盖；同一行斜杠并列名称共享该行概率并在组内等概率抽取。",
            matchedCount = matched.Count,
            matched,
            existingHandlers = existing,
            notCoveredCount = notCovered.Count,
            notCovered = notCovered.Take(40).ToArray(),
            rules = new[]
            {
                "仅显式开放 72005（useType=48/useArg=46/descIndex=101/awardPreview 13项）、72006（useArg=47/12项）与 100011 龙族宝箱（useArg=35/4项）；其余 useType=48 宝箱保持原拒绝。",
                "首行必须匹配该箱型已核对的模板：72005/72006 为“打开后可随机获得以下物品：”，100011 为“使用后可获得以下道具之一：”；其后每一非空行必须匹配该模板的概率行格式（72005/72006“N%概率获得...”，100011“N%概率 名称*数量”），百分比为正且最多两位小数，合计必须精确=100%。",
                "名称后 “*数量” 支持万/亿单位（30万=300000）；每个名称+数量必须唯一对应 awardPreview 中一个尚未使用的 type/id/count 条目；最终所有预览条目都必须被覆盖。",
                "名称核对：与 ItemConfig/MoneyConfig 实际名称精确一致；允许文案“X图鉴”对应实际名去除[]标签后的“X”（[红颜]洛神↔洛神图鉴）；允许文案“绑定灵符”按 awardPreview 对应货币33灵符；100011 模板允许文案省略实际名称末尾“宝箱”（随机圣兵兵器↔随机圣兵兵器宝箱），仍要求唯一匹配。",
                "同一行以“/”并列多个名称（如 女娲/瑶姬/嫦娥图鉴）视为一组并共享末项后缀：先按该行百分比选中该组，再在组内等概率抽1项；每箱独立抽取，同一使用数量逐箱结算后合并同类奖励。",
                "运行时顺序：useType=48 的 12060 仍走既有 FlippingFunHelper.BoxRewards；72005/72006/100011 在其入口先分流至本规则；其余类型48原逻辑与提示保持不变。",
                "未改游戏配置/decoded-config/WebRoot/proto/Generated/DB schema。"
            },
            limitations = new[]
            {
                "未登录线上 9377 抓包；依据本地 1460 ItemConfig.desc/awardPreview、ItemDescConfig[101].type=29、MoneyConfig[33] 与同版本客户端 C3/8 使用协议。",
                "仅覆盖 useType=48 共34项中的 72005/72006/100011 三个宝箱；其余 29 个宝箱（10404/10405/43026/451068-451072/500000-500012/274601 等无概率文案或缺 awardPreview）与 12060 既有翻翻乐、73002 火龙币保持不动，继续留待后续轮次。",
                "组内等概率依据：各行百分比合计100%仅当“女娲/瑶姬/嫦娥图鉴”共享该行总额（如4%）时成立（若各4%则合计108%），配置未给出组内其它权重区别。",
                "文案“绑定灵符”按 awardPreview 的 type=0/id=33 货币“灵符”发放；100011 首行“以下道具之一”结合逐行概率合计100%按单次抽1项处理，奖励为随机兵器宝箱(100008/100007/100006)与兵器碎片(100013)本身，不预先打开子宝箱。"
            }
        };
    }

    /// <summary>在未使用的预览条目中按名称与数量寻找唯一匹配项并标记占用。</summary>
    private static bool TryTakePreviewReward(GameConfig config, List<RewardInfo> previewRewards, bool[] used,
        string candidateName, long quantity, bool allowBoxSuffixOmission, out RewardInfo? found)
    {
        found = null;
        int matchIndex = -1;
        for (int index = 0; index < previewRewards.Count; index++)
        {
            if (used[index])
                continue;
            RewardInfo reward = previewRewards[index];
            if (reward.Count != quantity)
                continue;
            if (!NameMatches(RewardActualName(config, reward.Type, reward.Id), candidateName, allowBoxSuffixOmission))
                continue;
            if (matchIndex >= 0)
                return false;
            matchIndex = index;
        }
        if (matchIndex < 0)
            return false;
        used[matchIndex] = true;
        found = previewRewards[matchIndex];
        return true;
    }

    /// <summary>文案名称核对规则；仅允许已说明的前缀/图鉴/绑定灵符/末尾宝箱展示差异。</summary>
    private static bool NameMatches(string actual, string text, bool allowBoxSuffixOmission)
    {
        string trimmed = text.Trim();
        if (trimmed.Length == 0 || actual.Length == 0)
            return false;
        if (string.Equals(actual, trimmed, StringComparison.Ordinal))
            return true;
        if (allowBoxSuffixOmission && actual.Length > 2 && actual.EndsWith("宝箱", StringComparison.Ordinal) &&
            string.Equals(trimmed, actual[..^2], StringComparison.Ordinal))
            return true;
        string core = BracketTag.Replace(actual, "").Trim();
        if (core.Length > 0 && string.Equals(trimmed, core + "图鉴", StringComparison.Ordinal))
            return true;
        return string.Equals(trimmed, "绑定" + actual, StringComparison.Ordinal);
    }

    /// <summary>读取预览条目的真实配置名称，缺失时返回空字符串。</summary>
    private static string RewardActualName(GameConfig config, int type, int id)
    {
        if (!RewardExists(config, type, id))
            return "";
        JsonElement source = config.Table(type == 1 ? "ItemConfig" : "MoneyConfig")
            .GetProperty(id.ToString(CultureInfo.InvariantCulture));
        return source.TryGetProperty("name", out JsonElement name) && name.ValueKind == JsonValueKind.String
            ? PlainText(name.GetString()!).Trim() : "";
    }

    /// <summary>确认奖励类型对应的配置表中存在该编号。</summary>
    private static bool RewardExists(GameConfig config, int type, int id) =>
        type is 0 or 1 && config.Table(type == 1 ? "ItemConfig" : "MoneyConfig")
            .TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out _);

    /// <summary>去掉客户端颜色标记并统一换行，保留百分比、名称与数量。</summary>
    private static string PlainText(string value) => Markup.Replace(value, "")
        .Replace("|", "", StringComparison.Ordinal).Replace("\r\n", "\n", StringComparison.Ordinal);
}
