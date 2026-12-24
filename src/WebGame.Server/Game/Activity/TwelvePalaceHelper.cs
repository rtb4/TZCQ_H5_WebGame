using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 黄金十二宫 / 堕·黄金十二宫：客户端 activityType=13 的抽奖面板（Golden12PalacesPanel / Hades12PalacesPanel）。
/// 原表期次是 2025 年绝对窗口，本地按「系统602已开 + 角色已开服」常开，与龙墟探宝同一口径。
/// 抽奖消耗取 ActivityType13Config[期次][次数档].cost（2016=黄金试炼令360106，2413=冥王试炼令360118）。
/// 奖池真值取 ActTreasureConfig[期次][1] 的两档 itemArr；原表只给 qualityImg 没有百分比文案，
/// 本地按「顶级档3 : 普通档17」分权，另在池内注入圣衣箱（权重1），使黄金圣衣/冥王圣衣真能抽出。
/// 十二宫进度来自 ActivityBtnConfig[期次].related 指向的 type7 期次（2017 / 2414），
/// 12 宫门槛是累计抽数，领奖沿用 ActivityHelper.ClaimTarget 的 type7 分支。
/// </summary>
internal static class TwelvePalaceHelper
{
    /// <summary>两个十二宫抽奖期次，均来自 ActivityBtnConfig.clsStr=Golden12PalacesPanel/Hades12PalacesPanel。</summary>
    public static readonly int[] LotteryIds = [2016, 2413];

    /// <summary>
    /// 圣衣箱注入：黄金池给黄金圣衣随机箱/自选箱，冥王池给冥王圣衣随机箱/自选箱。
    /// 这些箱子在本地配置里没有任何产出途径（GainItemConfig 只指向无入口的窗口468），只能由抽奖给。
    /// </summary>
    private static readonly Dictionary<int, int[]> SaintBoxes = new()
    {
        [2016] = [213220, 213200],
        [2413] = [213244, 213234],
    };

    /// <summary>顶级档与普通档的原始权重（原表无百分比，按 3:17 还原「大奖稀有」的手感）。</summary>
    private const int TopTierWeight = 3;

    /// <summary>普通档权重。</summary>
    private const int NormalTierWeight = 17;

    /// <summary>圣衣箱单件权重，单次约 7% 合计（本地验证强度，原服没有这条产出）。</summary>
    private const int SaintBoxWeight = 8;

    /// <summary>
    /// 本地便利：试炼令原服只走其它未接活动，本地不补来源面板永远「材料不足」。
    /// 每天首次打开对应面板送 20 个，便于验证抽奖链路；接上正式产出后可置 0 关闭。
    /// </summary>
    public static readonly int DailyTokenGift = 20;

    /// <summary>活动编号转配置键。</summary>
    /// <param name="id">活动编号。</param><returns>不变文化键。</returns>
    private static string Key(int id) => id.ToString(CultureInfo.InvariantCulture);

    /// <summary>已抽次数键。</summary>
    /// <param name="id">抽奖期次。</param><returns>稳定计数键。</returns>
    private static string CountKey(int id) => $"t12:{id}:count";

    /// <summary>累计抽数，是 12 宫进度的唯一来源。</summary>
    /// <param name="role">角色。</param><param name="id">抽奖期次。</param><returns>累计抽奖次数。</returns>
    public static int DrawCount(RoleInfo role, int id) => role.Game.Counters.GetValueOrDefault(CountKey(id));

    /// <summary>是否为十二宫抽奖期次。</summary>
    /// <param name="config">固定配置。</param><param name="id">活动编号。</param><returns>是抽奖期次。</returns>
    public static bool IsLottery(GameConfig config, int id) =>
        LotteryIds.Contains(id) && config.Table("ActivityType13Config").TryGetProperty(Key(id), out _);

    /// <summary>抽奖期次对应的 12 宫进度期次（ActivityBtnConfig.related）。</summary>
    /// <param name="config">固定配置。</param><param name="lotteryId">抽奖期次。</param>
    /// <returns>type7 期次号，未配置时为0。</returns>
    public static int PalaceId(GameConfig config, int lotteryId) =>
        config.Table("ActivityBtnConfig").TryGetProperty(Key(lotteryId), out JsonElement button) &&
        button.TryGetProperty("related", out JsonElement related) && related.TryGetInt32(out int value) ? value : 0;

    /// <summary>全部 12 宫进度期次。</summary>
    /// <param name="config">固定配置。</param><returns>期次号。</returns>
    public static IEnumerable<int> PalaceIds(GameConfig config) =>
        LotteryIds.Select(id => PalaceId(config, id)).Where(id => id > 0);

    /// <summary>是否为 12 宫进度期次。</summary>
    /// <param name="config">固定配置。</param><param name="id">活动编号。</param><returns>是进度期次。</returns>
    public static bool IsPalace(GameConfig config, int id) => PalaceIds(config).Contains(id);

    /// <summary>进度期次反查抽奖期次。</summary>
    /// <param name="config">固定配置。</param><param name="palaceId">进度期次。</param><returns>抽奖期次，0 表示不存在。</returns>
    public static int LotteryOf(GameConfig config, int palaceId) =>
        LotteryIds.FirstOrDefault(id => PalaceId(config, id) == palaceId);

    /// <summary>两个期次任一。</summary>
    /// <param name="config">固定配置。</param><param name="id">活动编号。</param><returns>属于十二宫域。</returns>
    public static bool IsSupported(GameConfig config, int id) => IsLottery(config, id) || IsPalace(config, id);

    /// <summary>
    /// 12 宫挑战奖励的圣衣箱追加：原表只给圣翼/称号/时装(382322/380301/381404 等)，
    /// 圣衣本体箱在配置里没有任何产出途径，这里按里程碑补进挑战奖励。
    /// 800 抽(天蝎宫)、1800 抽(摩羯宫)给随机箱，4500 抽(双鱼宫)给自选箱。
    /// </summary>
    private static readonly Dictionary<int, Dictionary<int, int>> PalaceBonusBoxes = new()
    {
        [2017] = new() { [8] = 213220, [10] = 213220, [12] = 213200 },
        [2414] = new() { [8] = 213244, [10] = 213244, [12] = 213234 },
    };

    /// <summary>取某宫位里程碑的追加圣衣箱奖励，没有配置时返回空数组。</summary>
    /// <param name="palaceId">12 宫进度期次。</param><param name="index">宫位序号。</param>
    /// <returns>追加奖励，调用方直接并入原表 reward 一起发放。</returns>
    public static RewardInfo[] PalaceBonus(int palaceId, int index) =>
        PalaceBonusBoxes.TryGetValue(palaceId, out Dictionary<int, int>? boxes) &&
        boxes.TryGetValue(index, out int boxId)
            ? [new RewardInfo(1, boxId, 1)]
            : [];

    /// <summary>系统602已开且角色已进入首日即开放，不看原表 2025 年窗口。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param><param name="id">活动编号。</param>
    /// <returns>当前可读可抽。</returns>
    public static bool IsOpen(RoleInfo role, GameConfig config, int id)
    {
        if (!IsSupported(config, id) || role.PersonalOpenDay < 1)
            return false;
        if (!config.Table("ActivityConfig").TryGetProperty(Key(id), out JsonElement entry))
            return false;
        return !entry.TryGetProperty("openLevel", out JsonElement system) ||
            role.Game.OpenSystems.Contains(system.GetInt32());
    }

    /// <summary>常开窗口：个人开服时刻起，不再因原表过期消失。</summary>
    /// <param name="role">角色事实。</param><returns>起止 Unix 秒。</returns>
    public static (int Start, int End) Times(RoleInfo role) =>
        (checked((int)role.PersonalOpenTime.ToUnixTimeSeconds()), int.MaxValue);

    /// <summary>
    /// 编码抽奖期次正文，顺序对齐客户端 ActivityType13Data.init：
    /// int actDoCount, int bigAwardCount, int param, int curRound, int curRoundDoCount,
    /// int recordCount, 然后 recordCount×(int 记录号, double 领取位图)。
    /// 十二宫的大奖走 12 宫进度（type7）领取，这里不重复记位图，recordCount 固定 0。
    /// </summary>
    /// <param name="role">角色事实。</param><param name="id">抽奖期次。</param><param name="data">已定位到正文起点的写入器。</param>
    public static void WriteState(RoleInfo role, int id, GameByteWriter data)
    {
        int draws = DrawCount(role, id);
        data.Int(draws);
        data.Int(0);
        data.Int(0);
        data.Int(1);
        data.Int(draws);
        data.Int(0);
    }

    /// <summary>
    /// 编码 12 宫进度正文，布局与既有 type7 一致：
    /// int 0, int 档数, 每档(int index, int 进度, int 已领, int -1, int 可领), int 0, int 0。
    /// 进度直接按累计抽数即时算，不落库，避免登录首帧出现 0/20 且无法领。
    /// </summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <param name="id">进度期次。</param><param name="data">已定位到正文起点的写入器。</param>
    public static void WritePalaceState(RoleInfo role, GameConfig config, int id, GameByteWriter data)
    {
        int draws = DrawCount(role, LotteryOf(config, id));
        JsonElement entries = config.Table("ActivityType7Config").GetProperty(Key(id));
        var ordered = entries.EnumerateObject().Select(pair => pair.Value)
            .OrderBy(item => item.GetProperty("index").GetInt32()).ToArray();
        data.Int(0);
        data.Int(ordered.Length);
        foreach (JsonElement item in ordered)
        {
            int index = item.GetProperty("index").GetInt32();
            int target = item.GetProperty("target").GetInt32();
            int progress = Math.Min(target, draws);
            bool claimed = role.Game.Activities.Claimed.Contains(ActivityHelper.Key(id, index));
            data.Int(index);
            data.Int(progress);
            data.Int(claimed ? 1 : 0);
            data.Int(-1); // 与既有 type7 期次一致：本批没有循环领取上限。
            data.Int(progress >= target ? 1 : 0);
        }
        data.Int(0);
        data.Int(0);
    }

    /// <summary>把累计抽数写回 12 宫进度字段，供 ActivityHelper.ClaimTarget 校验。</summary>
    /// <param name="role">候选角色（必须在角色事务内调用）。</param><param name="config">固定配置。</param>
    /// <param name="id">抽奖期次或进度期次。</param>
    public static void Sync(RoleInfo role, GameConfig config, int id)
    {
        int palaceId = IsPalace(config, id) ? id : PalaceId(config, id);
        if (palaceId <= 0 || !config.Table("ActivityType7Config").TryGetProperty(Key(palaceId), out JsonElement entries))
            return;
        int draws = DrawCount(role, LotteryOf(config, palaceId));
        foreach (JsonProperty entry in entries.EnumerateObject())
        {
            int index = entry.Value.GetProperty("index").GetInt32();
            int target = entry.Value.GetProperty("target").GetInt32();
            role.Game.Activities.Progress[ActivityHelper.Key(palaceId, index)] = Math.Min(target, draws);
        }
    }

    /// <summary>每日首次打开面板补发对应试炼令，返回是否真的发了。</summary>
    /// <param name="role">候选角色（必须在角色事务内调用）。</param><param name="config">固定配置。</param>
    /// <param name="id">抽奖期次。</param><returns>本日已发放过则为 false。</returns>
    public static bool GrantDailyToken(RoleInfo role, GameConfig config, int id)
    {
        if (DailyTokenGift <= 0)
            return false;
        RewardInfo[] cost = Cost(config, id, 1);
        int token = cost.Length > 0 ? cost[0].Id : 0;
        if (token <= 0)
            return false;
        string key = $"t12:{id}:gift:{DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)):yyyyMMdd}";
        if (role.Game.Counters.GetValueOrDefault(key) > 0)
            return false;
        RewardHelper.Apply(role, config, [new RewardInfo(1, token, DailyTokenGift)]);
        role.Game.Counters[key] = 1;
        return true;
    }

    /// <summary>读取该期次某次数档的消耗，count 必须是配置里存在的档位。</summary>
    /// <param name="config">固定配置。</param><param name="id">抽奖期次。</param><param name="count">1/10/100。</param>
    /// <returns>该档成本。</returns>
    public static RewardInfo[] Cost(GameConfig config, int id, int count)
    {
        JsonElement rounds = config.Table("ActivityType13Config").GetProperty(Key(id));
        if (!rounds.TryGetProperty(count.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            !row.TryGetProperty("cost", out JsonElement cost))
            throw new GameplayException("没有这个抽奖档位。");
        return RewardHelper.Read(cost);
    }

    /// <summary>抽奖池：原表两档按权重展开，再注入圣衣箱；返回本次各次结果。</summary>
    /// <param name="config">固定配置。</param><param name="id">抽奖期次。</param><param name="count">抽取次数。</param>
    /// <returns>逐次奖励，长度等于 count。</returns>
    public static RewardInfo[] Roll(GameConfig config, int id, int count)
    {
        if (!config.Table("ActTreasureConfig").TryGetProperty(Key(id), out JsonElement rounds) ||
            !rounds.TryGetProperty("1", out JsonElement pool))
            throw new GameplayException("该期十二宫没有奖池配置。");
        List<(RewardInfo Item, int Weight)> groups = [];
        foreach (JsonProperty tier in pool.EnumerateObject())
        {
            int index = tier.Value.GetProperty("index").GetInt32();
            int weight = index == 1 ? TopTierWeight : NormalTierWeight;
            foreach (JsonElement item in tier.Value.GetProperty("itemArr").EnumerateArray())
                groups.Add((new RewardInfo(item.GetProperty("type").GetInt32(), item.GetProperty("id").GetInt32(),
                    item.GetProperty("count").GetInt64()), weight));
        }
        if (SaintBoxes.TryGetValue(id, out int[]? boxes))
            foreach (int box in boxes)
                groups.Add((new RewardInfo(1, box, 1), SaintBoxWeight));
        if (groups.Count == 0)
            throw new GameplayException("该期十二宫奖池为空。");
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

    /// <summary>抽奖：扣该档试炼令、按奖池抽 count 次、发奖并累计抽数（同时推进 12 宫进度）。</summary>
    /// <param name="role">候选角色（角色事务内）。</param><param name="config">固定配置。</param>
    /// <param name="id">抽奖期次。</param><param name="count">抽取次数。</param>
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
        Sync(role, config, id);
        return rewards;
    }
}
