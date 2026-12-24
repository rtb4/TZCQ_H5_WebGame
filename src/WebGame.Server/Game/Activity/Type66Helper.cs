using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 幸运转盘（type66，活动86；客户端 OSATarget66Panel / ActivityType66CC / ActivityType66Data / ActivityType66AwardData）。
/// 对齐依据：ActivityConfig[86]={tabName:"幸运转盘",openLevel:602,startTime:"4-0:0",endTime:"9-0:0",timeType:0,activityType:66}；
/// ActivityBtnConfig[86]={type:66,classify:142,sort:31,helpId:212,clsStr:"OSATarget66Panel",activityHide:0,tableName:"幸运转盘"}；
/// ActivityType66Config[86] 十档顺序抽取：第 n 轮消耗 cost（火龙奖券 360101×1/2/3/4/5/7/8/9/10/12）并发放固定 rewards；
/// ActivityType66_1Config[86] 十档累计充值达标赠送火龙奖券（recharge=2,000,000..40,000,000，单位与
/// ChongZhiBaseConfig.rechargeRatio=1000、客户端 toRMB 一致，即 2,000..40,000 元档）。
/// 协议：ActivityType66CC.sendTurn(id) → BaseSystem.sendInts(47,id) → C25/47{int id}；
/// 充值达标档领取 iActivity.sendReward(id,index) → C25/2{int id, short index}；
/// 回执 S25/2 = byte(1)+int(id)+short(index)（Activity.handleAwardLogic 默认分支）；
/// S25/7 正文 type66 = int rechargeNum + int receiveState + int count + count×int hasGetIndexsArr
/// （ActivityType66Data.init readInts(2)+readInt+loop readInt；receiveState bit(e-1) 表示第 e 档已领取）。
/// 本地不创建外部支付流水，rechargeNum 取角色累计真实充值（Recharge.TotalItemAmount+TotalCardAmount，与 ChosenHelper.RealRecharge 同口径）。
/// </summary>
internal static class Type66Helper
{
    /// <summary>幸运转盘活动编号（ActivityConfig[86]：4-0:0~9-0:0，个人第5~9天开放，openLevel=602）。</summary>
    public const int ActivityId = 86;

    /// <summary>C25/47 抽奖子协议号（ActivityType66CC.sendTurn → BaseSystem.sendInts(47, id)）。</summary>
    public const int TurnMessage = 47;

    /// <summary>是否为已核实的幸运转盘活动（ActivityType66Config 共 76 个活动，本轮仅接入线上第5天开放的 86）。</summary>
    public static bool IsSupported(int id) => id == ActivityId;

    private static int Int(JsonElement row, string name) => row.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int result) ? result : 0;

    private static long Int64(JsonElement row, string name) => row.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long result) ? result : 0;

    private static JsonElement Rows(GameConfig config, string table, int id)
    {
        if (!config.Table(table).TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out JsonElement rows) ||
            rows.ValueKind != JsonValueKind.Object)
            throw new GameplayException("幸运转盘配置缺失。");
        return rows;
    }

    /// <summary>读取 ActivityType66Config[id] 十档顺序抽取配置（按 index 升序，校验 index 连续、cost/rewards 非空）。</summary>
    private static JsonElement[] DrawRows(GameConfig config, int id)
    {
        if (!IsSupported(id))
            throw new GameplayException("幸运转盘活动不存在。");
        JsonElement[] rows = Rows(config, "ActivityType66Config", id).EnumerateObject()
            .Select(pair => pair.Value)
            .OrderBy(row => Int(row, "index")).ToArray();
        if (rows.Length == 0)
            throw new InvalidDataException("幸运转盘抽取档位配置为空。");
        for (int offset = 0; offset < rows.Length; offset++)
        {
            JsonElement row = rows[offset];
            if (Int(row, "id") != id || Int(row, "index") != offset + 1 ||
                !row.TryGetProperty("cost", out JsonElement cost) || cost.ValueKind != JsonValueKind.Array ||
                cost.GetArrayLength() == 0 ||
                !row.TryGetProperty("rewards", out JsonElement rewards) || rewards.ValueKind != JsonValueKind.Array ||
                rewards.GetArrayLength() == 0)
                throw new InvalidDataException("幸运转盘抽取档位配置结构无效。");
        }
        return rows;
    }

    /// <summary>读取 ActivityType66_1Config[id] 累计充值达标档（按 index 升序，校验 recharge 与 rewards）。</summary>
    private static JsonElement[] GiftRows(GameConfig config, int id)
    {
        if (!IsSupported(id))
            throw new GameplayException("幸运转盘活动不存在。");
        JsonElement[] rows = Rows(config, "ActivityType66_1Config", id).EnumerateObject()
            .Select(pair => pair.Value)
            .OrderBy(row => Int(row, "index")).ToArray();
        if (rows.Length == 0)
            throw new InvalidDataException("幸运转盘充值奖励配置为空。");
        for (int offset = 0; offset < rows.Length; offset++)
        {
            JsonElement row = rows[offset];
            if (Int(row, "id") != id || Int(row, "index") != offset + 1 || Int64(row, "recharge") <= 0 ||
                !row.TryGetProperty("rewards", out JsonElement rewards) || rewards.ValueKind != JsonValueKind.Array ||
                rewards.GetArrayLength() == 0)
                throw new InvalidDataException("幸运转盘充值奖励配置结构无效。");
        }
        return rows;
    }

    /// <summary>已抽取轮数（hasGetIndexsArr 长度）。</summary>
    private static int Drawn(RoleInfo role, int id) => role.Game.Counters.GetValueOrDefault($"act66:count:{id}");

    /// <summary>充值达标奖励领取位图（receiveState，bit(e-1) 对应 66_1Config 第 e 档）。</summary>
    public static int Received(RoleInfo role, int id) => role.Game.Counters.GetValueOrDefault($"act66:receive:{id}");

    /// <summary>累计真实充值（千分之一元），与 ChosenHelper.RealRecharge 同口径（TotalItemAmount+TotalCardAmount）并截断为协议 int。</summary>
    public static int RechargeAmount(RoleInfo role) =>
        (int)Math.Min(int.MaxValue, Math.Max(0L,
            checked(role.Game.Recharge.TotalItemAmount + role.Game.Recharge.TotalCardAmount)));

    private static long NowUnix() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>编码 S25/7 type66 正文：rechargeNum int + receiveState int + int count + count×int hasGetIndexsArr。</summary>
    public static void WriteState(GameByteWriter writer, RoleInfo role, GameConfig config, int id)
    {
        JsonElement[] rows = DrawRows(config, id);
        int count = Math.Clamp(Drawn(role, id), 0, rows.Length);
        writer.Int(RechargeAmount(role));
        writer.Int(Received(role, id));
        writer.Int(count);
        for (int offset = 0; offset < count; offset++)
            writer.Int(Int(rows[offset], "index"));
    }

    /// <summary>处理 C25/47 抽奖：按当前轮次（已抽数+1）消耗 cost 并发放固定 rewards，追加 hasGetIndexsArr。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param><param name="id">活动编号。</param>
    /// <returns>抽中的档位 index，供 S25/7 重推与日志核对。</returns>
    public static int Turn(RoleInfo role, GameConfig config, int id)
    {
        if (!IsSupported(id) || !ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("幸运转盘尚未开放或已经结束。");
        JsonElement[] rows = DrawRows(config, id);
        int count = Drawn(role, id);
        if (count < 0 || count >= rows.Length)
            throw new GameplayException("幸运转盘已经全部抽完。");
        JsonElement row = rows[count];
        RewardInfo[] cost = RewardHelper.Read(row.GetProperty("cost"));
        RewardInfo[] rewards = RewardHelper.Read(row.GetProperty("rewards"));
        RewardHelper.Consume(role, config, cost);
        RewardHelper.Apply(role, config, rewards);
        int index = Int(row, "index");
        long now = NowUnix();
        role.Game.Counters[$"act66:count:{id}"] = count + 1;
        role.Game.Counters[$"act66:lasttime:{id}"] = checked((int)now);
        UIMessage.SendLogger($"幸运转盘抽奖：角色{role.ActorId}（{role.Name}）活动{id}第{count + 1}轮消耗 " +
            string.Join("+", cost.Select(item => $"{item.Count}×{item.Id}")) + "，获得 " +
            string.Join("+", rewards.Select(item => $"{item.Count}×{item.Id}")) +
            $"，hasGetIndexsArr=[{string.Join(",", Enumerable.Range(1, count + 1))}]。");
        return index;
    }

    /// <summary>处理 C25/2 充值达标档领取：累计充值达到 66_1Config 档位 recharge 且未领取时发放火龙奖券。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param><param name="id">活动编号。</param>
    /// <param name="giftIndex">客户端 OSATarget66Panel.onRechargeBtn 传入的 66_1Config 档位 index。</param>
    public static void ClaimGift(RoleInfo role, GameConfig config, int id, int giftIndex)
    {
        if (!IsSupported(id) || !ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("幸运转盘尚未开放或已经结束。");
        JsonElement[] rows = GiftRows(config, id);
        JsonElement gift = rows.FirstOrDefault(row => Int(row, "index") == giftIndex);
        if (gift.ValueKind != JsonValueKind.Object)
            throw new GameplayException("幸运转盘充值奖励档位无效。");
        int mask = Received(role, id);
        int bit = 1 << (giftIndex - 1);
        if ((mask & bit) != 0)
            throw new GameplayException("该幸运转盘充值奖励已经领取。");
        int rechargeNum = RechargeAmount(role);
        long required = Int64(gift, "recharge");
        if (rechargeNum < required)
            throw new GameplayException("累计充值未达到该幸运转盘奖励档位要求。");
        RewardInfo[] rewards = RewardHelper.Read(gift.GetProperty("rewards"));
        RewardHelper.Apply(role, config, rewards);
        long now = NowUnix();
        role.Game.Counters[$"act66:receive:{id}"] = mask | bit;
        role.Game.Counters[$"act66:receivetime:{id}:{giftIndex}"] = checked((int)now);
        UIMessage.SendLogger($"幸运转盘充值奖励领取：角色{role.ActorId}（{role.Name}）活动{id}第{giftIndex}档" +
            $"（累计充值 {rechargeNum}/{required} 千分之一元）获得 " +
            string.Join("+", rewards.Select(item => $"{item.Count}×{item.Id}")) +
            $"，receiveState={mask | bit}。");
    }

    /// <summary>只读诊断：幸运转盘86配置/档位/规则/协议契约与线上9377 day5取证结果，不写角色数据。</summary>
    public static object Status(GameConfig config)
    {
        JsonElement ac = config.Table("ActivityConfig").GetProperty("86");
        JsonElement btn = config.Table("ActivityBtnConfig").GetProperty("86");
        long ratio = config.Table("ChongZhiBaseConfig").GetProperty("rechargeRatio").GetInt64();
        long rechargeBase(long value) => value / Math.Max(1, ratio);
        JsonElement[] drawRows = DrawRows(config, ActivityId);
        JsonElement[] giftRows = GiftRows(config, ActivityId);
        object[] draw = drawRows.Select(row =>
        {
            RewardInfo[] cost = RewardHelper.Read(row.GetProperty("cost"));
            RewardInfo[] rewards = RewardHelper.Read(row.GetProperty("rewards"));
            return (object)new
            {
                index = Int(row, "index"),
                cost = cost.Select(item => new { item.Type, item.Id, item.Count }).ToArray(),
                rewards = rewards.Select(item => new { item.Type, item.Id, item.Count }).ToArray()
            };
        }).ToArray();
        object[] gifts = giftRows.Select(row =>
        {
            long recharge = Int64(row, "recharge");
            RewardInfo[] rewards = RewardHelper.Read(row.GetProperty("rewards"));
            return (object)new
            {
                index = Int(row, "index"),
                recharge,
                rechargeYuan = rechargeBase(recharge),
                gainWay = Int(row, "gainWay"),
                rewards = rewards.Select(item => new { item.Type, item.Id, item.Count }).ToArray()
            };
        }).ToArray();
        int[] day5 = config.Table("CalendarOpenDayConfig").GetProperty("5").GetProperty("dayList")
            .EnumerateArray().Select(value => value.GetInt32()).ToArray();
        int dayListIndex5 = Array.IndexOf(day5, ActivityId);
        int totalType66Ids = config.Table("ActivityType66Config").EnumerateObject().Count();
        JsonElement Misc = config.Table("MiscConfig");
        return new
        {
            implemented = true,
            activityId = ActivityId,
            activityType = 66,
            rechargeRatio = ratio,
            config = new
            {
                activityCount = totalType66Ids,
                draw = new
                {
                    tierCount = drawRows.Length,
                    hasCalendarDay5 = dayListIndex5 >= 0,
                    calendarDay5 = day5,
                    rows = draw
                },
                recharge = new
                {
                    tierCount = giftRows.Length,
                    rows = gifts,
                    act66JumpItemId = Int(Misc, "act66JumpItemId")
                }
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
                helpId = Int(btn, "helpId"),
                activityHide = Int(btn, "activityHide"),
                clsStr = btn.TryGetProperty("clsStr", out JsonElement cls) ? cls.GetString() : "",
                tableName = btn.TryGetProperty("tableName", out JsonElement tableName) ? tableName.GetString() : ""
            },
            clientContract = new
            {
                dataCls = "ActivityType66Data（模块422050）init(t): readInts(2) → rechargeNum, receiveState; readInt → count; loop readInt → hasGetIndexsArr；canReward(): getCurRound=hasGetIndexsArr.length+1（上限档数）取 ActivityType66Config[id][round].cost；66_1Config 未领档中 rechargeNum>=recharge 未领取则可领，或背包足 cost 且 hasGetIndexsArr.length<档数可抽",
                cc = "ActivityType66CC（模块966753）sendTurn(t)=sendInts(47,t) → C25/47{int id}；getCurRound；isReceived(receiveState,e)=(receiveState&(1<<(e-1)))!=0；getCurRcgCfgIndex=66_1Config 首个未领 index",
                panel = "OSATarget66Panel（模块563437，ActType66Skin，n行name='幸运转盘'）：onTurnBtn → isConsumeEnough(curCost) → sendTurn(id)；onRechargeBtn → 达标时 actBaseCC.sendReward(id, cfgIndex) → C25/2{int id, short index}，未达标 → iWarn.buyGoods(MiscConfig.act66JumpItemId=10099)；onRechargeBtn2 → gainItemTap(gainWay=1369)；updateData(id) 数据变更且 isClick → beginLottery(hasGetIndexsArr.slice(-1)[0]) 播放4秒旋转动画",
                serverToClient = "C25/47 无专用S25回执：抽奖提交成功后服务端重推 S25/7（type66 正文 rechargeNum/receiveState/count/hasGetIndexsArr），面板 updateData 播放动画并刷新红点；C25/2 领充值达标档回执 S25/2 = byte(1)+int(id)+short(index)（Activity.handleAwardLogic type66 默认分支），随后重推 S25/7",
                entry = "ActivityBtnConfig[86] classify=142/sort=31/helpId=212/type=66/activityHide=0；ActivityConfig[86] 4-0:0~9-0:0（个人第5~9天），openLevel=602"
            },
            rules = new
            {
                open = "ActivityHelper.IsOpen(86)：SupportedIds 含86 + OpenSystems 含602 + 个人日历 [start=建角日+4天0点, end=建角日+9天0点)",
                turn = "C25/47{int 86}：活动进行中且已抽轮数 count<10；消耗当前档 ActivityType66Config[86][count+1].cost 一次，发放该档 rewards，Counters act66:count:86 +1；全部抽完拒绝「幸运转盘已经全部抽完。」",
                claimGift = "C25/2{int 86, short index}：活动进行中、index 为 ActivityType66_1Config[86] 有效档位、receiveState 位未置、rechargeNum>=recharge；发放 rewards 并置位 Counters act66:receive:86",
                rechargeSource = "rechargeNum = Recharge.TotalItemAmount + Recharge.TotalCardAmount（千分之一元，与 ChosenHelper.RealRecharge 同口径）；本服不创建外部支付流水，测试以夹具累计真充额度验证",
                idempotent = "已领取档位再次领取由服务端拒绝「该幸运转盘充值奖励已经领取。」；抽完10轮后 C25/47 拒绝；计数/位图保存于角色 Counters act66:*（随角色存档持久化）",
                noRealPayment = "严禁真实充值/内购：本地仅读取角色已有累计真充账本，不发起任何外部支付"
            },
            day5Alignment = new
            {
                calendarDay2HasShaCheng2 = config.Table("CalendarOpenDayConfig").GetProperty("2").GetProperty("dayList")
                    .EnumerateArray().Any(value => value.GetInt32() == 2),
                calendarDay5 = day5,
                onlineDay5 = new
                {
                    at = "2026-12-22 00:20 +08:00（线上抓包 UTC 2026-12-21T16:21Z）",
                    openDayAddOne = 5,
                    openCount = 93,
                    added = new[] { 81, 83, 84, 85, 86, 3285, 20001 },
                    removed = new[] { 182, 3284 },
                    act86 = new { exists = true, open = true, rechargeNum = 0, receiveState = 0, hasGetIndexsArr = Array.Empty<int>() },
                    act373 = new { exists = false, open = false },
                    note = "day5 相对 day4(openCount=88) 新增 81火龙任务/83直购礼包/84火龙好礼/85火龙宝库/86幸运转盘/3285每日必买/20001闯关礼包，下线 182招财进宝与 3284每日必买；373 特权专场在线上 day3/day4/day5 均未下发，本地按 1460 配置保留 r89 入口。"
                }
            },
            onlineBasis = "线上 9377 九霄30服 2026-12-22 00:20 +08 只读 CDP(9237) 抓包：analysis/9377/day5-373-online-r137-20261222/online-day5-20261222.json 与 online-day5-newacts-20261222.json；本地 1460 配置 ActivityConfig[86]/ActivityBtnConfig[86]/ActivityType66Config[86]/ActivityType66_1Config[86]/MiscConfig.act66JumpItemId=10099 与客户端主包模块 966753/422050/563437/11006 消费逻辑。",
            notImplemented = new[]
            {
                "ActivityType66Config 其余 75 个 id（88/97/161/...）未逐一接入；本轮仅对齐线上 day5 开放的 86",
                "真实充值/支付严禁执行：66_1 累计充值档位在本地仅按角色已有累计真充账本（Recharge.TotalItemAmount+TotalCardAmount）判定，测试以夹具注入累计额度验证，不发起外部支付",
                "原生 OSATarget66Panel 真实鼠标点击与旋转动画截图未自动化（原生协议 C25/47/C25/2 + S25/7 状态 + openWin 冒烟 + 截图）",
                "day5 其余新增活动 81/83/84/85/20001 与 373 线上缺失为已知未接入/已记录项，后续轮次处理"
            },
            verification = new
            {
                round = 137,
                date = "2026-12-22",
                evidence = "analysis/9377/day5-luckywheel86-r137-verification-20261222.json",
                evidenceDir = "analysis/9377/day5-luckywheel86-r137-20261222/"
            }
        };
    }
}
