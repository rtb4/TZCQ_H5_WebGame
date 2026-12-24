using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 火龙宝库（type43，活动85；客户端 ActivityType43CC / ActivityType43Data / OSATarget43Panel / OSATarget43Item(2)）。
/// 对齐依据：线上 9377 day5 只读抓包（analysis/9377/day5-recon-r138-20261222/online-r138-recon.json）：
/// act85={exists:true,open:true,startTime:1797868800,endTime:1798300800,act43CC:{1:1,2:1,3:1,4:2,5:3,6:4,7:2,8:10,9:10,10:1,11:15,12:1}}
/// ——逐档初始值等于 ActivityType43Config[85][index].limit.count，故 act43CC 语义为“剩余可购次数”，购买后递减。
/// 本地 1460 配置：ActivityConfig[85]={tabName:"火龙宝库",openLevel:602,timeType:0,startTime:"4-0:0",endTime:"9-0:0",activityType:43}；
/// ActivityBtnConfig[85]={type:43,classify:142,sort:21,activityHide:0,showType:2,tableName:"火龙宝库"}；
/// ActivityType43Config[85] 12 档：costInfo 消耗 360102（龙焰币），goods 发放兑换奖励，limit={type:1,count:1..15} 活动限购，showRp=1。
/// 客户端主包模块 926553 ActivityType43CC / 924298 ActivityType43Data / 23086 OSATarget43Panel / OSATarget43Item(865598)：
/// 购买：iActivity.sendReward(id,index,1) → Activity.handleAwardLogic type43 分支写 int(id)+short(index)+short(1) → C25/2；
/// 回执 S25/2 = bool(1)+int(id)+short(index)+int(新剩余次数)（ActivityBCC.doAwardChange 读 bool+int，
/// ActivityType43Data.update 再读 short index + int 并写入 act43CC[index]；基类 ActivityType43Data.init 不消费剩余字段）；
/// S25/7 正文 type43 = int count + count×(int index, int 剩余次数)（ActivityType43Data.init 循环 readInts(2)）。
/// </summary>
internal static class Type43Helper
{
    /// <summary>火龙宝库活动编号（ActivityConfig[85]：4-0:0~9-0:0，个人第5~9天开放，openLevel=602）。</summary>
    public const int ActivityId = 85;

    /// <summary>是否为已核实的火龙宝库活动（ActivityType43Config 共 199 个 id，本轮仅接入线上 day5 开放的 85）。</summary>
    public static bool IsSupported(int id) => id == ActivityId;

    private static int Int(JsonElement row, string name) => row.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int result) ? result : 0;

    private static JsonElement Rows(GameConfig config, string table, int id)
    {
        if (!config.Table(table).TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out JsonElement rows) ||
            rows.ValueKind != JsonValueKind.Object)
            throw new GameplayException("火龙宝库配置缺失。");
        return rows;
    }

    /// <summary>读取 ActivityType43Config[id] 全部兑换档（按 index 升序，校验档号连续、限购 type=1、成本与奖励非空）。</summary>
    private static JsonElement[] Tiers(GameConfig config, int id)
    {
        if (!IsSupported(id))
            throw new GameplayException("火龙宝库活动不存在。");
        JsonElement[] rows = Rows(config, "ActivityType43Config", id).EnumerateObject()
            .Select(pair => pair.Value)
            .OrderBy(row => Int(row, "index")).ToArray();
        if (rows.Length == 0)
            throw new InvalidDataException("火龙宝库兑换档配置为空。");
        for (int offset = 0; offset < rows.Length; offset++)
        {
            JsonElement row = rows[offset];
            if (Int(row, "id") != id || Int(row, "index") != offset + 1 ||
                !row.TryGetProperty("costInfo", out JsonElement cost) || cost.ValueKind != JsonValueKind.Array ||
                cost.GetArrayLength() == 0 ||
                !row.TryGetProperty("goods", out JsonElement goods) || goods.ValueKind != JsonValueKind.Array ||
                goods.GetArrayLength() == 0 ||
                !row.TryGetProperty("limit", out JsonElement limit) || limit.ValueKind != JsonValueKind.Object ||
                Int(limit, "type") != 1 || Int(limit, "count") < 1)
                throw new InvalidDataException("火龙宝库兑换档配置结构无效。");
        }
        return rows;
    }

    private static int LimitCount(JsonElement row) => Int(row.GetProperty("limit"), "count");

    /// <summary>已购次数（角色存档 Counters act43:bought:{id}:{index}，活动期内累计、随重登持久化）。</summary>
    private static int Bought(RoleInfo role, int id, int index) =>
        role.Game.Counters.GetValueOrDefault($"act43:bought:{id}:{index}");

    private static int Remaining(RoleInfo role, int id, JsonElement row) =>
        Math.Max(0, LimitCount(row) - Bought(role, id, Int(row, "index")));

    private static long NowUnix() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>编码 S25/7 type43 正文：int count + count×(int index, int 剩余次数)（ActivityType43Data.init 循环 readInts(2)）。</summary>
    public static void WriteState(GameByteWriter writer, RoleInfo role, GameConfig config, int id)
    {
        JsonElement[] rows = Tiers(config, id);
        writer.Int(rows.Length);
        foreach (JsonElement row in rows)
        {
            writer.Int(Int(row, "index"));
            writer.Int(Remaining(role, id, row));
        }
    }

    /// <summary>
    /// 处理 C25/2 火龙宝库兑换：校验档位、数量固定1、活动限购剩余次数>0，
    /// 扣除 costInfo 并发放 goods，累计该档已购次数；返回该档购买后的剩余次数（写入 S25/2 回执）。
    /// </summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param><param name="index">档位 index（1..12）。</param>
    /// <param name="quantity">客户端 sendReward 第三参数（固定 1 次兑换）。</param>
    /// <returns>购买后该档剩余可购次数（>=0）。</returns>
    public static int Purchase(RoleInfo role, GameConfig config, int id, int index, int quantity)
    {
        if (!IsSupported(id) || !ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("火龙宝库尚未开放或已经结束。");
        if (quantity != 1)
            throw new GameplayException("火龙宝库兑换数量无效。");
        JsonElement[] rows = Tiers(config, id);
        JsonElement row = rows.FirstOrDefault(item => Int(item, "index") == index);
        if (row.ValueKind != JsonValueKind.Object)
            throw new GameplayException("火龙宝库档位不存在。");
        int remaining = Remaining(role, id, row);
        if (remaining <= 0)
            throw new GameplayException("火龙宝库该档位兑换次数已用完。");
        RewardInfo[] cost = RewardHelper.Read(row.GetProperty("costInfo"));
        RewardInfo[] goods = RewardHelper.Read(row.GetProperty("goods"));
        RewardHelper.Consume(role, config, cost);
        RewardHelper.Apply(role, config, goods);
        int bought = Bought(role, id, index) + 1;
        long now = NowUnix();
        role.Game.Counters[$"act43:bought:{id}:{index}"] = bought;
        role.Game.Counters[$"act43:lasttime:{id}"] = checked((int)now);
        int after = Math.Max(0, LimitCount(row) - bought);
        UIMessage.SendLogger($"火龙宝库兑换：角色{role.ActorId}（{role.Name}）活动{id}第{index}档消耗 " +
            string.Join("+", cost.Select(item => $"{item.Count}×{item.Id}")) + "，获得 " +
            string.Join("+", goods.Select(item => $"{item.Count}×{item.Id}")) +
            $"，已购{bought}/{LimitCount(row)}，剩余{after}次。");
        return after;
    }

    /// <summary>只读诊断：火龙宝库85配置/12档/规则/协议契约与线上day5 act43CC剩余语义取证，不写角色数据。</summary>
    public static object Status(GameConfig config)
    {
        JsonElement ac = config.Table("ActivityConfig").GetProperty("85");
        JsonElement btn = config.Table("ActivityBtnConfig").GetProperty("85");
        JsonElement[] rows = Tiers(config, ActivityId);
        object[] tiers = rows.Select(row =>
        {
            RewardInfo[] cost = RewardHelper.Read(row.GetProperty("costInfo"));
            RewardInfo[] goods = RewardHelper.Read(row.GetProperty("goods"));
            JsonElement limit = row.GetProperty("limit");
            return (object)new
            {
                index = Int(row, "index"),
                sort = Int(row, "sort"),
                costInfo = cost.Select(item => new { item.Type, item.Id, item.Count }).ToArray(),
                goods = goods.Select(item => new { item.Type, item.Id, item.Count }).ToArray(),
                limit = new { type = Int(limit, "type"), count = Int(limit, "count") },
                showRp = Int(row, "showRp")
            };
        }).ToArray();
        int totalType43Ids = config.Table("ActivityType43Config").EnumerateObject().Count();
        int[] day5 = config.Table("CalendarOpenDayConfig").GetProperty("5").GetProperty("dayList")
            .EnumerateArray().Select(value => value.GetInt32()).ToArray();
        return new
        {
            implemented = true,
            activityId = ActivityId,
            activityType = 43,
            config = new
            {
                activityCount = totalType43Ids,
                tierCount = rows.Length,
                tiers,
                initialAct43CC = rows.ToDictionary(
                    row => Int(row, "index").ToString(CultureInfo.InvariantCulture),
                    row => LimitCount(row))
            },
            activity = new
            {
                tabName = ac.GetProperty("tabName").GetString(),
                timeType = Int(ac, "timeType"),
                startTime = ac.GetProperty("startTime").GetString(),
                endTime = ac.GetProperty("endTime").GetString(),
                openLevel = Int(ac, "openLevel")
            },
            button = new
            {
                type = Int(btn, "type"),
                classify = Int(btn, "classify"),
                sort = Int(btn, "sort"),
                activityHide = Int(btn, "activityHide"),
                showType = Int(btn, "showType"),
                tableName = btn.TryGetProperty("tableName", out JsonElement tableName) ? tableName.GetString() : "",
                pageSkin = ac.TryGetProperty("pageSkin", out JsonElement skin) ? skin.GetString() : ""
            },
            clientContract = new
            {
                dataCls = "ActivityType43Data（模块924298）：init(t) 读 int count 后循环 readInts(2) → act43CC[index]=value（线上取证 value=limit.count 初始剩余次数，购买后递减）；update(t) 读 short index + int value 更新 act43CC[index]；canReward() 检查 showRp+红点+剩余>0+cost足够+条件；getBuyCondDesc/checkBuyLimit 读 conds/properyLimit",
                cc = "ActivityType43CC（模块926553）：type=ActType.t43；红点 getRedTip/setRedTip 与 selectRpDs 客户端设置；postShowItemEff 定位商品",
                panel = "OSATarget43Panel（模块23086，OSATarget43PanelSkin）：getCanShowGoods 按 group/showType/showC/checkBuyLimit 过滤；getCanShowGoods(true) 用于 eList2；sortFun 按 act43CC[index] 排序",
                item = "OSATarget43Item/OSATarget43Item2（模块865598）：点击 eBtn → 校验 type=1 时 act43CC[index]>0（否则 TipsRed escort7「次数已用完」）→ 校验背包/条件 → iActivity.sendReward(id,index,1) → C25/2{int id, short index, short 1}",
                serverToClient = "C25/2 回执 S25/2 = bool(1)+int(id)+short(index)+int(剩余次数)（ActivityBCC.doAwardChange 读 bool+int，ActivityType43Data.update 读 short+int 写入 act43CC）；随后重推 S25/7 全量状态（type43 正文 int count + count×(int index, int 剩余次数)）",
                entry = "ActivityBtnConfig[85] type=43/classify=142/sort=21/showType=2/activityHide=0/tableName=火龙宝库；ActivityConfig[85] 4-0:0~9-0:0 个人第5~9天，openLevel=602"
            },
            rules = new
            {
                open = "ActivityHelper.IsOpen(85)：SupportedIds 含85 + OpenSystems 含602 + 个人日历 [start=建角日+4天0点, end=建角日+9天0点)",
                exchange = "C25/2{int 85, short index, short quantity}：quantity必须=1；index 必须为 ActivityType43Config[85] 有效档位；活动进行中",
                limit = "limit.type=1 活动限购：每档初始剩余=limit.count，购买1次剩余-1并写 Counters act43:bought:85:{index}；剩余<=0 拒绝「火龙宝库该档位兑换次数已用完。」",
                cost = "扣除 costInfo（360102 龙焰币）；不足由 RewardHelper.Consume 拒绝「道具数量不足。」；发放 goods 后保存角色存档",
                idempotent = "重复/越界/数量非1/材料不足/已售罄均拒绝且不改角色数据；已购次数与剩余次数随 Counters 持久化，重登 S25/7 恢复",
                noPayment = "仅消耗游戏内道具 360102 兑换，不涉及充值/内购/真实支付"
            },
            onlineDay5 = new
            {
                at = "2026-12-22 00:47 +08:00（只读 CDP 9237，Runtime.evaluate）",
                evidence = "analysis/9377/day5-recon-r138-20261222/online-r138-recon.json",
                openDayAddOne = 5,
                serverOpenDay = 4,
                act85 = new
                {
                    exists = true,
                    open = true,
                    startTime = 1797868800,
                    endTime = 1798300800,
                    act43CC = new Dictionary<string, int>
                    {
                        ["1"] = 1, ["2"] = 1, ["3"] = 1, ["4"] = 2, ["5"] = 3, ["6"] = 4,
                        ["7"] = 2, ["8"] = 10, ["9"] = 10, ["10"] = 1, ["11"] = 15, ["12"] = 1
                    },
                    note = "线上 act43CC 初始值逐档等于 limit.count，证明该字段为剩余可购次数；canReward=false（360102 不足或无满足条件档，仅观测未购买）"
                },
                calendarDay5 = day5,
                added = new[] { 81, 83, 84, 85, 86, 3285, 20001 },
                removed = new[] { 182, 3284 },
                note = "85 火龙宝库为 day5 相对 day4 新增活动；86 幸运转盘 r137 已完成，81/83/84/20001 为后续轮次"
            },
            notImplemented = new[]
            {
                "ActivityType43Config 其余 198 个 id 未逐一接入；本轮仅对齐线上 day5 开放的 85火龙宝库",
                "原生 OSATarget43Panel 真实鼠标点击与截图未自动化（原生协议 C25/2 + S25/7 状态 + openWin 冒烟 + 截图）",
                "未实测活动窗口关闭（个人第9天后 endTime）拒绝与跨日活动重置语义（配置为活动限购，按累计 Counters 持久化；线上仅抓取 day5 初始值）",
                "day5 其余新增活动 81火龙任务/83直购礼包/84火龙好礼/20001闯关礼包与 3285/3284/182 入口差异为后续轮次项"
            },
            verification = new
            {
                round = 138,
                date = "2026-12-22",
                evidence = "analysis/9377/day5-treasury85-r138-verification-20261222.json",
                evidenceDir = "analysis/9377/day5-treasury85-r138-20261222/"
            }
        };
    }
}
