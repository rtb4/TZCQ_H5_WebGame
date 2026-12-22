using System.Text.Json;

namespace WebGame.Server;

/// <summary>庆典献礼全服进度的公共实体，活动编号到累计捐献进度。</summary>
public sealed class CelebrationFeedPublicInfo : PublicStateInfo
{
    /// <summary>活动编号到全服累计进度的有序映射。</summary>
    public ListSafe<CelebrationFeedEntryInfo> Totals = [];
}

/// <summary>单个活动的全服累计进度，随公共图保存。</summary>
public sealed class CelebrationFeedEntryInfo
{
    /// <summary>数据库主键。</summary>
    public int Id;
    /// <summary>原列表顺序。</summary>
    public int Sequence;
    /// <summary>活动编号。</summary>
    public int EntryKey;
    /// <summary>全服累计进度。</summary>
    public int Value;
}

/// <summary>庆典献礼8888与全服进度8893共用的全服捐献账本，一条进度推两页签。</summary>
internal sealed class CelebrationFeedState
{
    private readonly PublicStateStore<CelebrationFeedPublicInfo> storage;
    private State state;

    /// <summary>读取本服全服捐献进度；数据损坏时拒绝继续，不静默清零。</summary>
    /// <param name="serverId">公共状态所属服务器编号。</param>
    public CelebrationFeedState(int serverId)
    {
        storage = new PublicStateStore<CelebrationFeedPublicInfo>(serverId);
        CelebrationFeedPublicInfo entity = storage.Load(() => ToEntity(new State()));
        if (entity.Totals is null ||
            entity.Totals.Any(row => row.EntryKey <= 0 || row.Value < 0) ||
            entity.Totals.Select(row => row.EntryKey).Distinct().Count() != entity.Totals.Count)
            throw new InvalidDataException("庆典献礼公共进度损坏。");
        state = new State
        {
            Totals = entity.Totals.OrderBy(row => row.EntryKey)
                .ToDictionary(row => row.EntryKey, row => row.Value)
        };
    }

    /// <summary>读取某活动的全服累计进度，未捐献过返回零。</summary>
    /// <param name="activityId">活动编号。</param>
    /// <returns>非负累计进度。</returns>
    public int Total(int activityId) => state.Totals.GetValueOrDefault(activityId);

    /// <summary>累加某活动的全服进度并立即发布，失败时不改内存值。</summary>
    /// <param name="activityId">活动编号。</param><param name="delta">本次增加的非负进度。</param>
    /// <returns>累加后的全服进度。</returns>
    public int Add(int activityId, int delta)
    {
        State candidate = new() { Totals = new(state.Totals) };
        int value = checked(candidate.Totals.GetValueOrDefault(activityId) + delta);
        candidate.Totals[activityId] = value;
        storage.Save(ToEntity(candidate));
        state = candidate;
        return value;
    }

    /// <summary>把运行时字典转为公共图所需的公开字段树。</summary>
    /// <param name="value">完整运行时状态。</param>
    /// <returns>主键全为零的新实体图。</returns>
    private static CelebrationFeedPublicInfo ToEntity(State value) => new()
    {
        Totals = value.Totals.OrderBy(row => row.Key).Select((row, index) => new CelebrationFeedEntryInfo
        {
            Sequence = index, EntryKey = row.Key, Value = row.Value
        }).ToListSafe()
    };

    /// <summary>运行时全服进度字典。</summary>
    internal sealed class State
    {
        /// <summary>活动编号到累计进度。</summary>
        public Dictionary<int, int> Totals = [];
    }
}

/// <summary>庆典献礼(72型)与全服进度(22型)的状态编码和领奖校验。</summary>
internal static class CelebrationFeedHelper
{
    /// <summary>庆典献礼活动编号。</summary>
    public const int DonateActivityId = 8888;
    /// <summary>全服进度活动编号。</summary>
    public const int ProgressActivityId = 8893;
    /// <summary>客户端 ActivityType72CC.sendDonate 使用的上行消息号，即 S25/140。</summary>
    public const int DonateMessage = 140;
    /// <summary>岁典夺宝活动编号，客户端为零长度正文并跳转重返蓝星。</summary>
    public const int ReliveTreasureActivityId = 8892;
    /// <summary>庆典商店活动编号，客户端 ActShopPanel 直接读 41 号限购商店，正文零长度。</summary>
    public const int ShopActivityId = 8889;

    /// <summary>欢庆周年已接入页签的活动编号，必须进 25/1 候选清单才会创建客户端数据对象。</summary>
    public static readonly int[] Ids = [DonateActivityId, ShopActivityId, ReliveTreasureActivityId, ProgressActivityId];

    /// <summary>判断活动是否走庆典献礼的72型正文。</summary>
    /// <param name="config">配置缓存。</param><param name="id">活动编号。</param>
    /// <returns>ActivityType72Config 中存在该活动编号。</returns>
    public static bool IsDonate(GameConfig config, int id) =>
        config.TryEntry("ActivityType72Config", id, out _);

    /// <summary>判断活动是否走全服进度的22型正文。</summary>
    /// <param name="config">配置缓存。</param><param name="id">活动编号。</param>
    /// <returns>ActivityType22Config 中存在该活动编号。</returns>
    public static bool IsProgress(GameConfig config, int id) =>
        config.TryEntry("ActivityType22Config", id, out _);

    /// <summary>按客户端 ActivityType72Data.init 顺序写正文：全服进度、条目数、每条的条目号与已领数。</summary>
    /// <param name="config">配置缓存。</param><param name="id">活动编号。</param>
    /// <param name="total">全服累计进度。</param><param name="state">角色活动事实。</param>
    /// <param name="data">活动状态写入器。</param>
    public static void WriteDonate(GameConfig config, int id, int total, ActivityStateInfo state, GameByteWriter data)
    {
        JsonElement[] ordered = Ordered(config, "ActivityType72Config", id);
        data.Int(total);
        data.Int(ordered.Length);
        foreach (JsonElement item in ordered)
        {
            int index = item.GetProperty("index").GetInt32();
            // 条目1是捐献循环：客户端用 allSelfNum - 已捐次数×每档进度 算本轮还差多少，回填整数次即可。
            int have = index == 1
                ? total / Math.Max(1, item.GetProperty("count").GetInt32())
                : state.Claimed.Contains(ActivityHelper.Key(id, index)) ? 1 : 0;
            data.Int(index);
            data.Int(have);
        }
    }

    /// <summary>按客户端 ActivityType22Data.init 顺序写正文：条目数、每条的条目号、进度与领取状态。</summary>
    /// <param name="config">配置缓存。</param><param name="id">活动编号。</param>
    /// <param name="total">全服累计进度。</param><param name="state">角色活动事实。</param>
    /// <param name="data">活动状态写入器。</param>
    public static void WriteProgress(GameConfig config, int id, int total, ActivityStateInfo state, GameByteWriter data)
    {
        JsonElement[] ordered = Ordered(config, "ActivityType22Config", id);
        data.Int(ordered.Length);
        foreach (JsonElement item in ordered)
        {
            int index = item.GetProperty("index").GetInt32();
            data.Int(index);
            data.Int(total);
            data.Int(state.Claimed.Contains(ActivityHelper.Key(id, index)) ? 1 : 0);
        }
    }

    /// <summary>领取按全服进度判定的档位；门槛、大陆限制与重复领取都按配置校验。</summary>
    /// <param name="role">独立角色候选。</param><param name="config">配置缓存。</param>
    /// <param name="id">活动编号。</param><param name="index">档位号。</param>
    /// <param name="total">当前全服累计进度。</param>
    /// <returns>发放完成。</returns>
    public static void Claim(RoleInfo role, GameConfig config, int id, int index, int total)
    {
        string table = IsDonate(config, id) ? "ActivityType72Config" : "ActivityType22Config";
        JsonElement rows = config.Table(table).GetProperty(id.ToString());
        if (!rows.TryGetProperty(index.ToString(), out JsonElement rule))
            throw new GameplayException("庆典档位不存在。");
        // 72型条目1是捐献循环本身，不是可领取档位。
        if (rule.TryGetProperty("isLoop", out JsonElement loop) && loop.GetInt32() != 0)
            throw new GameplayException("该档位是捐献档，不能直接领取。");
        int target = rule.GetProperty("count").GetInt32();
        string key = ActivityHelper.Key(id, index);
        if (role.Game.Activities.Claimed.Contains(key) || total < target)
            throw new GameplayException("全服进度尚未达成或奖励已经领取。");
        // 三、四档要求大陆等级，条件不满足时 CheckPropertyConditions 直接抛出可读提示。
        if (rule.TryGetProperty("propLimitInfo", out JsonElement limits))
            BagHelper.CheckPropertyConditions(role, limits, config);
        RewardHelper.Apply(role, config, RewardHelper.Read(rule.GetProperty("reward")));
        role.Game.Activities.Claimed.Add(key);
    }

    /// <summary>按配置 index 升序取出某活动的全部档位。</summary>
    /// <param name="config">配置缓存。</param><param name="table">配置表名。</param><param name="id">活动编号。</param>
    /// <returns>已排序的档位节点。</returns>
    private static JsonElement[] Ordered(GameConfig config, string table, int id) =>
        config.Table(table).GetProperty(id.ToString()).EnumerateObject().Select(pair => pair.Value)
            .OrderBy(item => item.GetProperty("index").GetInt32()).ToArray();
}
