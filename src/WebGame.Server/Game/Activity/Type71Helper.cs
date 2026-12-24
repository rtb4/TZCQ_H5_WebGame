using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 合服预告（type71，活动828；客户端 OSATarget71Panel / ActivityType71CC / ActivityType71Data / ActivityType71Config）。
/// 本地 1460 配置：ActivityConfig[828] 合服预告 3-0:0~5-0:0（个人开服第3~4天，timeType=0，openLevel=602，activityType=71，hfTimes=0）；
/// ActivityBtnConfig[828] classify=150（ActivityBtnClassConfig[150] 合服预告 ActPanelSkin10）、type=71、activityHide=0、sort=1；
/// ActivityType71Config[828] 两个天档：day1/day2 rewards=[type0 灵符33×50000, type1 10572×10, 201000×10, 202000×10]，
/// day1 timeStr="即将合服"。
/// 协议：S25/7 正文 int getState（ActivityType71Data.init/update readInt；canReward=!getState）；
/// 领奖 OSATarget71Panel.onGetBtn → iActivity.sendReward(cfg.Id, cfg.day) → C25/2{int id, short day}；
/// 回执 S25/2 = byte(1)+int(id)+int(getState)（ActivityBCC.doAwardChange → ActivityType71Data.update readInt），
/// 随后重推 S25/7 同步面板按钮与入口红点；getCurDay=ceil((serverTimeS-startTime)/86400) 对齐服务端活动天。
/// </summary>
internal static class Type71Helper
{
    /// <summary>合服预告活动编号（ActivityConfig[id].activityType=71，3-0:0~5-0:0）。</summary>
    public const int ActivityId = 828;

    /// <summary>是否为已核实的合服预告活动。</summary>
    public static bool IsSupported(int id) => id == ActivityId;

    private static int Int(JsonElement row, string name) => row.ValueKind == JsonValueKind.Object &&
        row.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out int result) ? result : 0;

    private static string String(JsonElement row, string name) => row.ValueKind == JsonValueKind.Object &&
        row.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? "" : "";

    private static JsonElement Config(GameConfig config, int id) =>
        config.Table("ActivityType71Config").GetProperty(id.ToString(CultureInfo.InvariantCulture));

    /// <summary>已领取标志（0/1），保存在角色 Counters act71:state:828，随角色存档持久化。</summary>
    private static int StateFlag(RoleInfo role, int id) => role.Game.Counters.GetValueOrDefault($"act71:state:{id}");

    /// <summary>客户端 ActivityType71Data.getState：单值表示是否已领取当日奖励。</summary>
    public static int GetState(RoleInfo role) => StateFlag(role, ActivityId) != 0 ? 1 : 0;

    /// <summary>已领取的活动天档（1..2），0 为尚未领取。</summary>
    public static int StoredDay(RoleInfo role, int id) => role.Game.Counters.GetValueOrDefault($"act71:day:{id}");

    /// <summary>领取 Unix 秒，0 为尚未领取。</summary>
    public static int StoredRewardTime(RoleInfo role, int id) =>
        role.Game.Counters.GetValueOrDefault($"act71:rewardtime:{id}");

    /// <summary>对齐客户端 ActivityType71Data.getCurDay：ceil((now-start)/86400)，最小1。</summary>
    public static int CurDay(long nowUnix, long startUnix) =>
        Math.Max(1, checked((int)Math.Ceiling(Math.Abs(nowUnix - startUnix) / 86400.0)));

    /// <summary>读取 ActivityType71Config[id] 中带奖励的有效天档并按 day 升序。</summary>
    private static JsonElement[] DayRows(GameConfig config, int id)
    {
        if (!IsSupported(id))
            return [];
        return Config(config, id).EnumerateObject().Select(pair => pair.Value)
            .Where(row => row.ValueKind == JsonValueKind.Object &&
                row.TryGetProperty("rewards", out JsonElement rewards) &&
                rewards.ValueKind == JsonValueKind.Array && rewards.GetArrayLength() > 0)
            .OrderBy(row => Int(row, "day")).ToArray();
    }

    private static long NowUnix() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>编码 S25/7 type71 正文：getState int。</summary>
    /// <param name="writer">响应写入器。</param><param name="role">活动状态所属角色。</param>
    public static void WriteState(GameByteWriter writer, RoleInfo role) => writer.Int(GetState(role));

    /// <summary>处理 C25/2 合服预告领奖：仅活动进行中、未领取且 day 等于当前活动天时按配置发奖一次。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param><param name="day">客户端 OSATarget71Panel 传入的 cfg.day。</param>
    /// <returns>领取的活动天档（1..2），供回执与日志核对。</returns>
    public static int Claim(RoleInfo role, GameConfig config, int id, int day)
    {
        if (!IsSupported(id))
            throw new GameplayException("合服预告活动编号无效。");
        if (!ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("合服预告尚未开放或已经结束。");
        if (StateFlag(role, id) != 0)
            throw new GameplayException("合服预告奖励已经领取。");
        (int start, _) = ActivityHelper.Times(role, config, id);
        long now = NowUnix();
        int currentDay = CurDay(now, start);
        JsonElement rule = DayRows(config, id).FirstOrDefault(row => Int(row, "day") == day);
        if (day <= 0 || day != currentDay || rule.ValueKind != JsonValueKind.Object)
            throw new GameplayException("合服预告领奖天数无效。");
        RewardInfo[] rewards = RewardHelper.Read(rule.GetProperty("rewards"));
        if (rewards.Length == 0)
            throw new GameplayException("合服预告奖励配置缺失。");
        RewardHelper.Apply(role, config, rewards);
        role.Game.Counters[$"act71:state:{id}"] = 1;
        role.Game.Counters[$"act71:day:{id}"] = day;
        role.Game.Counters[$"act71:rewardtime:{id}"] = checked((int)now);
        UIMessage.SendLogger($"合服预告领取：角色{role.ActorId}（{role.Name}）活动{id} 第{day}天" +
            $"（getCurDay={currentDay}），发放 " +
            string.Join("+", rewards.Select(item => $"{item.Count}×{item.Id}(type{item.Type})")) +
            "，getState=1。");
        return day;
    }

    /// <summary>只读诊断：合服预告配置/天档/规则/协议契约与线上 day4 未下发说明，不写角色数据。</summary>
    public static object Status(GameConfig config)
    {
        JsonElement ac = config.Table("ActivityConfig").GetProperty(ActivityId.ToString(CultureInfo.InvariantCulture));
        JsonElement btn = config.Table("ActivityBtnConfig").GetProperty(ActivityId.ToString(CultureInfo.InvariantCulture));
        string classify = Int(btn, "classify").ToString(CultureInfo.InvariantCulture);
        JsonElement classifyRow = config.Table("ActivityBtnClassConfig").TryGetProperty(classify, out JsonElement cls)
            ? cls : default;
        object[] days = DayRows(config, ActivityId).Select(row => (object)new
        {
            day = Int(row, "day"),
            timeStr = String(row, "timeStr"),
            rewards = RewardHelper.Read(row.GetProperty("rewards"))
                .Select(item => new { item.Type, item.Id, item.Count }).ToArray()
        }).ToArray();
        return new
        {
            implemented = true,
            activityId = ActivityId,
            activityType = 71,
            config = new
            {
                tabName = String(ac, "tabName"),
                timeType = Int(ac, "timeType"),
                startTime = String(ac, "startTime"),
                endTime = String(ac, "endTime"),
                openLevel = Int(ac, "openLevel"),
                hfTimes = Int(ac, "hfTimes"),
                activityType = Int(ac, "activityType")
            },
            button = new
            {
                type = Int(btn, "type"),
                classify = Int(btn, "classify"),
                classifyName = String(classifyRow, "name"),
                panelSkin = String(classifyRow, "panelSkin"),
                sort = Int(btn, "sort"),
                activityHide = Int(btn, "activityHide"),
                tableName = String(btn, "tableName"),
                title = String(btn, "title")
            },
            days,
            dayCount = days.Length,
            clientContract = new
            {
                dataCls = "ActivityType71Data：init readInt → getState；update(e){父类空更新后 readInt → getState}；getCurDay = ceil((serverTimeS-startTime)/86400)；canReward = !getState",
                panel = "OSATarget71Panel(ActType71Skin)：updateData 取 ActivityType71Config[828][getCurDay] 展示 rewards，getBtn.visible=!getState；onGetBtn → iActivity.sendReward(cfg.Id, cfg.day) → C25/2{int id, short day}；setTime 显示 ActivityType71Config[828][1].timeStr『即将合服』",
                serverToClient = "S25/7 正文 = getState int；S25/2 回执 = byte(1) + int id + int getState（ActivityBCC.doAwardChange → ActivityType71Data.update readInt），随后重推 S25/7 同步面板按钮与入口红点",
                entry = "ActivityBtnConfig[828] classify=150（ActivityBtnClassConfig[150] 合服预告 ActPanelSkin10）type=71 activityHide=0 sort=1；S25/1 列表含 828 后 ActivityBCC.checkSend 发 C25/7 拉取状态"
            },
            rules = new
            {
                open = "ActivityHelper.IsOpen(828)：SupportedIds 含 828 + OpenSystems 含 602 + 个人日历 [建角日+3天0点, 建角日+5天0点)（个人第3~4天开放，共两个天档）",
                claim = "C25/2{int 828, short day}：活动进行中、getState=0 且 day == ceil((now-start)/86400) 时按 ActivityType71Config[828][day].rewards 发放 灵符50000 + 10572×10 + 201000×10 + 202000×10，置 getState=1",
                idempotent = "领取后 getState=1 服务端拒绝再次领取；状态与领取天/时间存角色 Counters act71:state/day/rewardtime:828（随角色存档持久化）",
                dayMapping = "第1天(day1) 显示『即将合服』并领 day1 奖励；第2天(day2) 领 day2 奖励；个人第5天 0 点活动关闭（isOpen=false，C25/2 拒绝）"
            },
            onlineBasis = "本地 1460 配置 ActivityConfig[828]/ActivityBtnConfig[828]/ActivityType71Config[828] + 客户端主包 bundle（模块 49901 ActivityType71Data、模块 759665 OSATarget71Panel、模块 877846 ActivityType71CC 空壳）核对；未登录线上 9377 抓包（captures-9377-compare/online-ascended-20261219/online-day4-20261221.json：线上 2026-12-21 第4天 act828 exists=false/open=false 且 openIds 不含 828，因该服当日无合服计划未下发；本地按 1460 配置实现该入口可点击玩法）"
        };
    }
}
