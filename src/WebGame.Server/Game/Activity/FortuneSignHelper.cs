using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>维护财神日签个人轮次、充值资格及配置奖项的原子开奖事实。</summary>
internal static class FortuneSignHelper
{
    /// <summary>财神日签活动编号：线上 9377 九霄30服第2~5天 openIds 均为 899（活动类888；配置表同时含 888/899 两套，本地对齐线上只开放899）。</summary>
    public const int ActivityId = 899;

    /// <summary>识别财神日签活动（仅线上实际开放的 899）。</summary>
    public static bool IsSupported(int id) => id == ActivityId;

    /// <summary>将UTC时钟映射为财神日签使用的UTC+8日期键。</summary>
    /// <returns>格式为yyyyMMdd的整数日键。</returns>
    public static int CurrentDayStamp()
    {
        DateTime date = DateTime.UtcNow.AddHours(8);
        return date.Year * 10000 + date.Month * 100 + date.Day;
    }

    /// <summary>读取并严格校验当前活动轮次的两个配置表。</summary>
    /// <param name="config">客户端固定配置。</param><param name="round">一至二十五轮。</param>
    /// <returns>轮次奖项表及抽奖资格、大奖候选表。</returns>
    private static (JsonElement Prizes, JsonElement Draw) ReadRound(GameConfig config, int round)
    {
        string key = ActivityId.ToString(CultureInfo.InvariantCulture);
        if (round is < 1 or > 25 ||
            !config.Table("ActivityType888Config").GetProperty(key).TryGetProperty(
                round.ToString(CultureInfo.InvariantCulture), out JsonElement prizes) ||
            !config.Table("ActivityType888_2Config").GetProperty(key).TryGetProperty(
                round.ToString(CultureInfo.InvariantCulture), out JsonElement draw))
            throw new GameplayException("财神日签当前轮次配置不存在。");
        JsonElement[] rows = prizes.EnumerateObject().Select(pair => pair.Value)
            .OrderBy(row => row.GetProperty("index").GetInt32()).ToArray();
        if (rows.Length != 15 || rows.Select(row => row.GetProperty("index").GetInt32())
                .Where((index, offset) => index != offset + 1).Any() ||
            rows.Any(row => row.GetProperty("id").GetInt32() != ActivityId ||
                row.GetProperty("round").GetInt32() != round ||
                row.GetProperty("layer").GetInt32() is < 1 or > 5 ||
                !row.TryGetProperty("reward", out JsonElement reward) || reward.ValueKind != JsonValueKind.Object) ||
            !draw.TryGetProperty("rewards", out JsonElement bigRewards) ||
            bigRewards.ValueKind != JsonValueKind.Array || bigRewards.GetArrayLength() is < 1 or > 3 ||
            draw.GetProperty("id").GetInt32() != ActivityId || draw.GetProperty("round").GetInt32() != round ||
            draw.GetProperty("recharge1").GetInt64() <= 0 || draw.GetProperty("recharge2").GetInt64() <= 0)
            throw new InvalidDataException("财神日签奖项或抽奖配置结构无效。");
        return (prizes, draw);
    }

    /// <summary>校验角色状态、轮次配置和动态大奖选择范围。</summary>
    /// <param name="role">已提交角色。</param><param name="config">客户端固定配置。</param>
    public static void Validate(RoleInfo role, GameConfig config)
    {
        FortuneSignStateInfo state = role.Game.FortuneSign;
        state.Validate();
        (JsonElement prizes, JsonElement draw) = ReadRound(config, state.Round);
        int bigCount = draw.GetProperty("rewards").GetArrayLength();
        if (state.SelectedBigAward > bigCount || state.AwardIndexes.Any(index =>
                !prizes.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out _)))
            throw new InvalidDataException("财神日签领取索引或大奖选择超出当前配置。");
    }

    /// <summary>按客户端字段次序编码配置编号、轮次、当天黄金购物额度和当前日使用位。</summary>
    /// <param name="role">角色状态。</param><param name="config">活动配置。</param>
    /// <param name="writer">目标协议写入器。</param>
    public static void WriteState(RoleInfo role, GameConfig config, GameByteWriter writer)
    {
        FortuneSignStateInfo state = role.Game.FortuneSign;
        Validate(role, config);
        int today = CurrentDayStamp();
        int recharge = checked((int)RechargeHelper.DayGoldShoppingAmount(role));
        writer.Int(ActivityId);
        writer.Int(state.Round);
        writer.Int(state.SelectedBigAward);
        writer.Int(recharge);
        writer.Int(state.DayStamp == today && state.TodayLiteralUsed ? 1 : 0);
        writer.Int(state.DayStamp == today && state.TodayPracticalUsed ? 1 : 0);
        writer.Int(state.AwardIndexes.Count);
        foreach (int index in state.AwardIndexes.Order())
            writer.Int(index);
    }

    /// <summary>验证并持久化本轮大奖候选，奖项数量严格取当前轮配置。</summary>
    /// <param name="role">独立角色候选。</param><param name="config">固定配置。</param>
    /// <param name="selected">客户端一基候选编号。</param>
    public static void SelectBigAward(RoleInfo role, GameConfig config, int selected)
    {
        ReadRound(config, role.Game.FortuneSign.Round);
        int count = config.Table("ActivityType888_2Config").GetProperty(ActivityId.ToString(CultureInfo.InvariantCulture))
            .GetProperty(role.Game.FortuneSign.Round.ToString(CultureInfo.InvariantCulture))
            .GetProperty("rewards").GetArrayLength();
        if (selected < 1 || selected > count)
            throw new GameplayException("财神日签大奖选择无效。");
        role.Game.FortuneSign.SelectedBigAward = selected;
    }

    /// <summary>全部十五项领完后切换下一配置轮；最后一轮不虚构第二十六轮。</summary>
    /// <param name="role">独立角色候选。</param><param name="config">固定配置。</param>
    public static void RefreshRound(RoleInfo role, GameConfig config)
    {
        FortuneSignStateInfo state = role.Game.FortuneSign;
        ReadRound(config, state.Round);
        if (state.AwardIndexes.Count != 15)
            return;
        if (state.Round >= 25)
            throw new GameplayException("财神日签全部轮次已完成。");
        state.Round++;
        state.SelectedBigAward = 1;
        state.AwardIndexes.Clear();
        state.LiteralResultRound = 0;
        state.LiteralResultIndexes.Clear();
        state.PracticalResultRound = 0;
        state.PracticalResultIndexes.Clear();
    }

    /// <summary>仅以当天有效黄金购物检查资格，结算抽奖并把奖励与恢复事实写入同一候选。</summary>
    /// <param name="role">独立角色候选。</param><param name="config">客户端固定配置。</param>
    /// <param name="drawType">零为来财，一为八方来财。</param>
    /// <returns>本次或同日重试时已保存的中奖索引。</returns>
    public static int[] Draw(RoleInfo role, GameConfig config, short drawType)
    {
        if (drawType is not (0 or 1))
            throw new GameplayException("财神日签抽奖类型无效。");
        FortuneSignStateInfo state = role.Game.FortuneSign;
        (JsonElement prizes, JsonElement draw) = ReadRound(config, state.Round);
        int today = CurrentDayStamp();
        NormalizeDay(state, today);
        bool practical = drawType == 1;
        bool used = practical ? state.TodayPracticalUsed : state.TodayLiteralUsed;
        int resultRound = practical ? state.PracticalResultRound : state.LiteralResultRound;
        List<int> savedResult = practical ? state.PracticalResultIndexes : state.LiteralResultIndexes;
        if (used)
        {
            if (resultRound != state.Round || savedResult.Count == 0)
                throw new InvalidDataException("财神日签已用资格缺少可恢复开奖结果。");
            return [.. savedResult];
        }

        long goldShopping = RechargeHelper.DayGoldShoppingAmount(role);
        long threshold = draw.GetProperty(practical ? "recharge2" : "recharge1").GetInt64();
        if (goldShopping < threshold)
            throw new GameplayException("今日黄金购物金额未达到财神日签抽奖条件。");
        if (state.AwardIndexes.Count >= 15)
            throw new GameplayException("请先刷新财神日签下一批奖励。");

        HashSet<int> claimed = [.. state.AwardIndexes];
        int currentLayer = CurrentLayer(prizes, claimed);
        int resultLayer = currentLayer;
        bool grand;
        if (practical)
        {
            (resultLayer, grand) = DrawPracticalOutcome(prizes, claimed);
        }
        else
        {
            grand = DrawLiteralGrand(currentLayer, prizes, claimed);
        }
        int[] result = grand
            ? GrandPrizeIndexes(prizes, claimed, resultLayer)
            : [ChooseOrdinaryIndex(prizes, claimed, resultLayer)];
        if (result.Length == 0)
            throw new InvalidDataException("财神日签当前层没有可领取奖项。");

        int selected = state.SelectedBigAward;
        JsonElement selectedBigReward = draw.GetProperty("rewards")[selected - 1];
        int selectedBigLayer = draw.GetProperty("layer").GetInt32();
        List<RewardInfo> rewards = [];
        foreach (int index in result)
        {
            JsonElement prize = prizes.GetProperty(index.ToString(CultureInfo.InvariantCulture));
            JsonElement reward = prize.GetProperty("layer").GetInt32() == selectedBigLayer &&
                prize.TryGetProperty("luck", out JsonElement luck) && luck.GetInt32() == 1
                ? selectedBigReward
                : prize.GetProperty("reward");
            rewards.Add(new RewardInfo(reward.GetProperty("type").GetInt32(),
                reward.GetProperty("id").GetInt32(), reward.GetProperty("count").GetInt64()));
        }
        RewardHelper.Apply(role, config, rewards);
        foreach (int index in result)
            if (!state.AwardIndexes.Contains(index))
                state.AwardIndexes.Add(index);
        if (practical)
        {
            state.TodayPracticalUsed = true;
            state.PracticalResultRound = state.Round;
            state.PracticalResultIndexes = [.. result];
        }
        else
        {
            state.TodayLiteralUsed = true;
            state.LiteralResultRound = state.Round;
            state.LiteralResultIndexes = [.. result];
        }
        return result;
    }

    /// <summary>跨UTC+8日清除当天抽奖位与结果回放，不改变永久轮次和获奖清单。</summary>
    /// <param name="state">候选角色财神日签状态。</param><param name="today">当前业务日。</param>
    private static void NormalizeDay(FortuneSignStateInfo state, int today)
    {
        if (state.DayStamp == today)
            return;
        state.DayStamp = today;
        state.TodayLiteralUsed = false;
        state.TodayPracticalUsed = false;
        state.LiteralResultRound = 0;
        state.LiteralResultIndexes.Clear();
        state.PracticalResultRound = 0;
        state.PracticalResultIndexes.Clear();
    }

    /// <summary>逐项复现客户端curLayer：取索引顺序中最后一个未领luck奖所在层。</summary>
    /// <param name="prizes">当前十五项奖池。</param><param name="claimed">已领取索引。</param>
    /// <returns>当前可抽层级。</returns>
    private static int CurrentLayer(JsonElement prizes, HashSet<int> claimed)
    {
        JsonElement[] ordered = prizes.EnumerateObject().Select(pair => pair.Value)
            .OrderBy(row => row.GetProperty("index").GetInt32()).ToArray();
        if (claimed.Count == 0)
            return 1;
        int layer = ordered[0].GetProperty("layer").GetInt32();
        foreach (JsonElement row in ordered)
            if (row.TryGetProperty("luck", out JsonElement luck) && luck.GetInt32() == 1 &&
                !claimed.Contains(row.GetProperty("index").GetInt32()))
                layer = row.GetProperty("layer").GetInt32();
        return layer;
    }

    /// <summary>来财按帮助说明的当前层大奖20%、普通奖励80%抽取。</summary>
    /// <param name="layer">客户端当前层。</param><param name="prizes">当前奖池。</param>
    /// <param name="claimed">已领取索引。</param><returns>本层大奖结果。</returns>
    private static bool DrawLiteralGrand(int layer, JsonElement prizes, HashSet<int> claimed)
    {
        bool hasGrand = prizes.EnumerateObject().Select(pair => pair.Value).Any(row =>
            row.GetProperty("layer").GetInt32() == layer &&
            row.TryGetProperty("luck", out JsonElement luck) && luck.GetInt32() == 1 &&
            !claimed.Contains(row.GetProperty("index").GetInt32()));
        bool hasOrdinary = prizes.EnumerateObject().Select(pair => pair.Value).Any(row =>
            row.GetProperty("layer").GetInt32() == layer &&
            (!row.TryGetProperty("luck", out JsonElement luck) || luck.GetInt32() != 1) &&
            !claimed.Contains(row.GetProperty("index").GetInt32()));
        return !hasOrdinary || hasGrand && RandomNumberGenerator.GetInt32(100) < 20;
    }

    /// <summary>八方来财按帮助文案全局分布抽取目标层及普通或大奖类别。</summary>
    /// <param name="prizes">当前轮奖池。</param><param name="claimed">已领取索引。</param>
    /// <returns>本次开奖结果层级及是否为大奖。</returns>
    private static (int Layer, bool Grand) DrawPracticalOutcome(JsonElement prizes, HashSet<int> claimed)
    {
        // 帮助173合计100%：1层大奖1%；2层大奖3%/普通7%；3层5%/15%；4层6%/24%；5层7%/32%。
        (int Layer, bool Grand, int Weight)[] outcomes =
        [ (1, true, 1), (2, true, 3), (2, false, 7), (3, true, 5), (3, false, 15),
          (4, true, 6), (4, false, 24), (5, true, 7), (5, false, 32) ];
        var available = outcomes.Where(outcome => prizes.EnumerateObject().Select(pair => pair.Value).Any(row =>
            row.GetProperty("layer").GetInt32() == outcome.Layer &&
            ((row.TryGetProperty("luck", out JsonElement luck) && luck.GetInt32() == 1) == outcome.Grand) &&
            !claimed.Contains(row.GetProperty("index").GetInt32()))).ToArray();
        int total = available.Sum(outcome => outcome.Weight);
        if (total <= 0)
            throw new GameplayException("财神日签没有可抽取的奖项。");
        int roll = RandomNumberGenerator.GetInt32(total);
        foreach (var outcome in available)
        {
            if (roll < outcome.Weight)
                return (outcome.Layer, outcome.Grand);
            roll -= outcome.Weight;
        }
        throw new InvalidDataException("财神日签概率抽取状态异常。");
    }

    /// <summary>中奖大奖时领取目标层及所有更低层的未获奖项。</summary>
    /// <param name="prizes">当前轮配置奖池。</param><param name="claimed">已领取索引快照。</param>
    /// <param name="layer">抽中的大奖层。</param><returns>有序且不重复的本次索引。</returns>
    private static int[] GrandPrizeIndexes(JsonElement prizes, HashSet<int> claimed, int layer) =>
        prizes.EnumerateObject().Select(pair => pair.Value)
            .Where(row => row.GetProperty("layer").GetInt32() <= layer &&
                !claimed.Contains(row.GetProperty("index").GetInt32()))
            .Select(row => row.GetProperty("index").GetInt32()).Order().ToArray();

    /// <summary>在指定层的未领取普通奖中均匀选择一个配置索引。</summary>
    /// <param name="prizes">当前奖池。</param><param name="claimed">已领取索引。</param>
    /// <param name="layer">目标层。</param><returns>唯一中奖索引。</returns>
    private static int ChooseOrdinaryIndex(JsonElement prizes, HashSet<int> claimed, int layer)
    {
        int[] candidates = prizes.EnumerateObject().Select(pair => pair.Value)
            .Where(row => row.GetProperty("layer").GetInt32() == layer &&
                (!row.TryGetProperty("luck", out JsonElement luck) || luck.GetInt32() != 1) &&
                !claimed.Contains(row.GetProperty("index").GetInt32()))
            .Select(row => row.GetProperty("index").GetInt32()).ToArray();
        if (candidates.Length == 0)
            throw new InvalidDataException("财神日签普通奖候选为空。");
        return candidates[RandomNumberGenerator.GetInt32(candidates.Length)];
    }
}
