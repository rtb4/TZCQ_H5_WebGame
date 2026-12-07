using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>奇遇解锁、三选一、锁定及本轮来源；所有方法只修改调用方候选。</summary>
internal static partial class FlyingSwordAdventureHelper
{
    private static readonly Lazy<JsonElement> LocalRules = new(() => JsonSerializer.Deserialize<JsonElement>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "local-flying-sword-rules.json"))));

    /// <summary>客户端缺少原服依据的明确本地规则，不承载角色或公共存档。</summary>
    internal static JsonElement Rules => LocalRules.Value;

    /// <summary>读取本轮准确选择事实，候选和已重置历史不能提供效果。</summary>
    /// <param name="role">角色事实。</param><param name="libId">奇遇库编号。</param>
    /// <returns>本轮已经选定时为真。</returns>
    internal static bool Has(RoleInfo role, int libId) =>
        role.Game.FlyingSword.Adventure.Slots.Values.Any(slot => slot.LibId == libId);

    /// <summary>读取固定表的准确编号，非法请求不回退其他配置。</summary>
    /// <param name="config">固定配置。</param><param name="table">表名。</param>
    /// <param name="id">编号。</param><returns>对应配置。</returns>
    private static JsonElement Row(GameConfig config, string table, int id) =>
        config.Table(table).GetProperty(id.ToString(CultureInfo.InvariantCulture));

    /// <summary>读取已有槽位，拒绝未配置的客户端编号。</summary>
    /// <param name="role">角色候选。</param><param name="id">槽位编号。</param>
    /// <returns>已有准确槽位。</returns>
    private static FlyingSwordAdventureSlotInfo Slot(RoleInfo role, int id) =>
        role.Game.FlyingSword.Adventure.Slots.TryGetValue(id, out var value) ? value :
            throw new GameplayException("飞剑奇遇槽位不存在。");

    /// <summary>刷新绝对条件和成长状态，不抽奖、不扣费、不领取经济奖励。</summary>
    /// <param name="role">角色候选或缓存。</param><param name="config">固定配置。</param>
    internal static void Refresh(RoleInfo role, GameConfig config)
    {
        FlyingSwordAdventureStateInfo state = role.Game.FlyingSword.Adventure;
        state.Validate();
        foreach (var property in config.Table("HDWPRandBaseConfig").EnumerateObject())
        {
            int id = int.Parse(property.Name, CultureInfo.InvariantCulture);
            if (!state.Slots.TryGetValue(id, out var slot))
                state.Slots[id] = slot = new() { Id = id };
            JsonElement[] conditions = property.Value.GetProperty("cond").EnumerateArray().ToArray();
            if (slot.TaskProgress.Count == 0) slot.TaskProgress.AddRange(new double[conditions.Length]);
            if (slot.TaskProgress.Count != conditions.Length)
                throw new InvalidDataException("飞剑奇遇条件数量与配置不一致。");
            for (int index = 0; index < conditions.Length; index++)
            {
                JsonElement condition = conditions[index];
                int type = AppearanceConfigHelper.Int(condition, "tasktype");
                double actual = type switch
                {
                    394 => LevelGrowthHelper.Level(role, 208, condition.GetProperty("param")[0].GetInt32() % 1000),
                    437 => role.Game.FlyingSword.Level,
                    _ => condition.TryGetProperty("property", out var field)
                        ? GameplayConditionHelper.Appearance(role, field.GetInt32(), config) : slot.TaskProgress[index]
                };
                slot.TaskProgress[index] = Math.Max(slot.TaskProgress[index],
                    Math.Min(condition.GetProperty("target").GetDouble(), actual));
            }
        }
        HashSet<int> expectedGrowth = [];
        foreach (int selected in state.Slots.Values.Where(slot => slot.LibId > 0).Select(slot => slot.LibId))
            if (Row(config, "HDWPRandLibConfig", selected).TryGetProperty("taskIndex", out var tasks))
                foreach (var task in tasks.EnumerateArray()) expectedGrowth.Add(task.GetInt32());
        if (!expectedGrowth.SetEquals(state.Growth.Keys))
            throw new InvalidDataException("飞剑奇遇成长与本轮选择来源不一致。");
        foreach (int dress in Enumerable.Range(790, 6))
            if (role.Game.Dress.Activated.ContainsKey(dress) != Has(role, dress - 720))
                throw new InvalidDataException("飞剑幻化与本轮UR来源不一致。");
        RefreshGrowth(role, config);
    }

    /// <summary>领取已达到配置条件的抽取资格，前置槽位必须已经领取。</summary>
    /// <param name="role">角色候选。</param><param name="config">固定配置。</param>
    /// <param name="id">准确槽位。</param>
    internal static void ClaimSlot(RoleInfo role, GameConfig config, int id)
    {
        FlyingSwordHelper.RequireOpen(role);
        Refresh(role, config);
        var slot = Slot(role, id);
        if (slot.Unlocked) return;
        JsonElement row = Row(config, "HDWPRandBaseConfig", id);
        int previous = AppearanceConfigHelper.Int(row, "preId");
        if (previous > 0 && !Slot(role, previous).Unlocked)
            throw new GameplayException("请先领取前置奇遇槽位。");
        JsonElement[] conditions = row.GetProperty("cond").EnumerateArray().ToArray();
        if (conditions.Where((condition, index) =>
                slot.TaskProgress[index] < condition.GetProperty("target").GetDouble()).Any())
            throw new GameplayException("飞剑奇遇解锁条件尚未完成。");
        slot.Unlocked = true;
    }

    /// <summary>按配置成本刷新尚未选择的槽位；随机结果与扣费同时保存在候选。</summary>
    /// <param name="role">角色候选。</param><param name="config">固定配置。</param>
    /// <param name="id">槽位编号。</param>
    internal static void Draw(RoleInfo role, GameConfig config, int id)
    {
        FlyingSwordHelper.RequireOpen(role);
        Refresh(role, config);
        var state = role.Game.FlyingSword.Adventure;
        var slot = Slot(role, id);
        if (!slot.Unlocked || slot.LibId > 0)
            throw new GameplayException("该奇遇尚未解锁或已经选定。");
        int draw = checked(slot.DrawCount + 1);
        JsonElement costs = Row(config, "HDWPRandConfig", id);
        int last = costs.EnumerateObject().Max(pair => int.Parse(pair.Name, CultureInfo.InvariantCulture));
        JsonElement rule = costs.GetProperty(Math.Min(last, draw).ToString(CultureInfo.InvariantCulture));
        bool paid = rule.TryGetProperty("cost", out var cost) && cost.GetArrayLength() > 0;
        if (paid) RewardHelper.Consume(role, config, RewardHelper.Read(cost));
        var chosen = state.Slots.Values.Where(value => value.LibId > 0).Select(value => value.LibId).ToHashSet();
        var candidates = slot.Candidates.Count == 0
            ? Enumerable.Range(0, 3).Select(_ => new FlyingSwordAdventureCandidateInfo()).ToList()
            : slot.Candidates;
        HashSet<int> excluded = [.. chosen, .. candidates.Where(value => value.Locked).Select(value => value.LibId)];
        int[] refresh = Enumerable.Range(0, 3).Where(index => !candidates[index].Locked).ToArray();
        if (refresh.Length == 0) throw new GameplayException("至少保留一个未锁定的奇遇。");
        foreach (int index in refresh)
        {
            int[] qualityWeights = Rules.GetProperty("adventureQualityWeights").EnumerateArray()
                .Select((value, qualityIndex) => config.Table("HDWPRandLibConfig").EnumerateObject().Any(pair =>
                    AppearanceConfigHelper.Int(pair.Value, "quality") == qualityIndex + 1 &&
                    !excluded.Contains(pair.Value.GetProperty("id").GetInt32())) ? value.GetInt32() : 0).ToArray();
            int quality = WeightedAvailableQuality(qualityWeights) + 1;
            candidates[index].LibId = PickLibrary(config, quality, excluded);
            excluded.Add(candidates[index].LibId);
        }
        if (paid)
        {
            int count = state.PaidRefreshCount + 1;
            if (count >= Rules.GetProperty("paidRefreshGuarantee").GetInt32())
            {
                // 本次重抽结果至少SR；历史锁住的高品质不抵扣本次保底，自然UR不降级。
                if (!refresh.Any(index => AppearanceConfigHelper.Int(
                        Row(config, "HDWPRandLibConfig", candidates[index].LibId), "quality") >= 3))
                {
                    int index = refresh[0];
                    excluded.Remove(candidates[index].LibId);
                    candidates[index].LibId = PickLibrary(config, 3, excluded);
                }
                state.PaidRefreshCount = 0;
            }
            else state.PaidRefreshCount = count;
        }
        slot.Candidates = candidates;
        slot.DrawCount = draw;
    }

    /// <summary>同品质内等概率选取，排除本轮已选择及同组重复候选。</summary>
    /// <param name="config">固定奇遇库。</param><param name="quality">准确品质。</param>
    /// <param name="excluded">不可重复编号。</param><returns>真实奇遇编号。</returns>
    private static int PickLibrary(GameConfig config, int quality, HashSet<int> excluded)
    {
        int[] pool = config.Table("HDWPRandLibConfig").EnumerateObject().Select(value => value.Value)
            .Where(value => AppearanceConfigHelper.Int(value, "quality") == quality &&
                !excluded.Contains(value.GetProperty("id").GetInt32()))
            .Select(value => value.GetProperty("id").GetInt32()).ToArray();
        if (pool.Length == 0)
            throw new GameplayException("该品质已无可选择奇遇，请重置后再试。");
        return pool[Random.Shared.Next(pool.Length)];
    }

    /// <summary>按正权重抽取数组索引，本地概率不伪称原服概率。</summary>
    /// <param name="weights">权重数组。</param><returns>零基位置。</returns>
    internal static int Weighted(JsonElement weights)
    {
        int[] values = weights.EnumerateArray().Select(value => value.GetInt32()).ToArray();
        int number = Random.Shared.Next(values.Sum());
        for (int index = 0; index < values.Length; index++)
            if ((number -= values[index]) < 0) return index;
        throw new InvalidDataException("飞剑随机权重无效。");
    }

    /// <summary>品质库耗尽后只在仍有未选奇遇的品质间按原权重归一化。</summary>
    /// <param name="weights">无可用候选的品质权重为零。</param><returns>可用品质零基索引。</returns>
    private static int WeightedAvailableQuality(int[] weights)
    {
        int sum = weights.Sum();
        if (sum <= 0) throw new GameplayException("本轮已经没有可选择的奇遇。");
        int random = Random.Shared.Next(sum);
        for (int index = 0; index < weights.Length; index++)
            if ((random -= weights[index]) < 0) return index;
        throw new InvalidDataException("飞剑奇遇品质权重越界。");
    }

    /// <summary>选择已经保存的一个候选；先落选择事实，再兑现奖励防事件重入。</summary>
    /// <param name="role">角色候选。</param><param name="config">固定配置。</param>
    /// <param name="id">槽位编号。</param><param name="libId">真实库编号。</param>
    internal static void Select(RoleInfo role, GameConfig config, int id, int libId)
    {
        AdvanceOffline(role, config);
        var slot = Slot(role, id);
        if (slot.LibId == libId && libId > 0) return;
        if (!slot.Unlocked || slot.LibId != 0 ||
            !slot.Candidates.Any(value => value.LibId == libId) || Has(role, libId))
            throw new GameplayException("该奇遇不是当前可选结果。");
        if (libId is 37 or 54 && Currency(role, 33) < 5000000)
            throw new GameplayException("灵符达到5000000后才能选择赌神。");
        slot.LibId = libId;
        slot.Candidates.Clear();
        if (libId == 15)
            role.Game.FlyingSword.Adventure.LevelRewardBaseline = Math.Max(10, ExpHelper.DisplayLevel(role) / 100);
        InitializeGrowth(role, config, libId);
        ApplyImmediateReward(role, config, libId);
        if (libId is >= 70 and <= 75)
        {
            int dress = Row(config, "HDWPRandLibConfig", libId).GetProperty("zbId").GetInt32();
            AppearanceConfigHelper.Activate(role.Game.Dress.Activated,
                role.Game.Dress.PermanentActivatedIds, role.Game.Dress.AcquiredIds, dress, 0);
            DressHelper.Refresh(role, config);
        }
        Refresh(role, config);
    }

    /// <summary>修改已经保存候选的锁定位，客户端不能锁住三个结果。</summary>
    /// <param name="role">角色候选。</param><param name="config">固定配置。</param>
    /// <param name="id">槽位。</param><param name="position">零基候选位置。</param>
    /// <param name="locked">目标锁定状态。</param>
    internal static void ToggleLock(RoleInfo role, GameConfig config, int id, int position, bool locked)
    {
        _ = config;
        var slot = Slot(role, id);
        if (!slot.Unlocked || slot.LibId != 0 || position < 0 || position >= slot.Candidates.Count)
            throw new GameplayException("奇遇锁定位置无效。");
        if (locked && !slot.Candidates[position].Locked &&
            slot.Candidates.Count(value => value.Locked) >= Rules.GetProperty("maxLockedCandidates").GetInt32())
            throw new GameplayException("最多只能锁定两个奇遇。");
        slot.Candidates[position].Locked = locked;
    }

    /// <summary>消耗重置符并清除本轮来源；已到账物品不追回，已解锁槽位保留。</summary>
    /// <param name="role">角色候选。</param><param name="config">固定配置。</param>
    internal static void Reset(RoleInfo role, GameConfig config)
    {
        AdvanceOffline(role, config);
        RewardHelper.Consume(role, config, [new RewardInfo(1, 21291, 1)]);
        var state = role.Game.FlyingSword.Adventure;
        foreach (var slot in state.Slots.Values)
        {
            slot.LibId = 0;
            slot.DrawCount = 0;
            slot.Candidates.Clear();
            if (!slot.Unlocked)
                for (int index = 0; index < slot.TaskProgress.Count; index++) slot.TaskProgress[index] = 0;
        }
        state.PaidRefreshCount = 0;
        state.Growth.Clear();
        state.LevelRewardBaseline = 0;
        state.LastTrainingAtUnixSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        state.TrainingExperienceRemainder = 0;
        // 六件幻化来源仅在本轮有效，收藏历史不能继续赋予激活或战斗效果。
        foreach (int id in Enumerable.Range(790, 6))
        {
            role.Game.Dress.Activated.Remove(id);
            role.Game.Dress.PermanentActivatedIds.Remove(id);
            role.Game.Dress.Growth.Remove(id);
            foreach (int position in role.Game.Dress.WornByPosition
                         .Where(pair => pair.Value == id).Select(pair => pair.Key).ToArray())
                role.Game.Dress.WornByPosition.Remove(position);
        }
        DressHelper.Refresh(role, config);
    }

    /// <summary>读取准确货币余额，不将流通灵符或充值卡额度混入。</summary>
    /// <param name="role">角色事实。</param><param name="id">MoneyConfig编号。</param>
    /// <returns>当前实际余额。</returns>
    private static long Currency(RoleInfo role, int id) =>
        role.Game.Currencies.FirstOrDefault(value => value.Type == id)?.Amount ?? 0;
}
