using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 皇图霸业兵力道具（150913 自动使用 useType=96/useArg=1、ImperiumBaseConfig.conscriptionItemId=150912 征兵令 useType=96/useArg=2000）的使用、
/// 147/2 派兵攻城真实扣除与 147/1、147/29 同步。
/// 兵力仅在皇图霸业系统开放且赛季进行中累加或消耗，存储上限为 ImperiumBaseConfig.limitTroops 加特殊属性 581（ImperialTroopMax）。
/// 派兵仅在本角色真实兵力上扣除并累计今日/赛季派兵兵力，派兵阵营取角色 ImperiumCamp 分配值；
/// 不虚构城市归属、到达结算或排行。
/// </summary>
internal static class ImperiumTroopsHelper
{
    /// <summary>皇图霸业兵力道具编号（ItemConfig[150913]：获得后自动使用，立即获得兵力）。</summary>
    public const int TroopsItemId = 150913;

    /// <summary>皇图霸业兵力道具使用类型（ItemConfig[150913].useType）。</summary>
    public const int TroopsUseType = 96;

    /// <summary>皇图霸业兵力道具每份增加的兵力（ItemConfig[150913].useArg=1）。</summary>
    public const int TroopsUseArg = 1;

    /// <summary>客户端 SpecialAttrType.ImperialTroopMax，对应 150916 特权 543 的 specAttr 581=10000。</summary>
    public const int TroopsMaxSpecialAttr = 581;

    /// <summary>S147/29 s2cImperiumTroopsChange(delta,troops)，用于兵力变化增量同步。</summary>
    public const int TroopsChangeMessage = 29;

    /// <summary>C147/2 c2sImperiumDispatch(nodeId,dispatchTimes)，派兵攻城请求。</summary>
    public const int DispatchRequestMessage = 2;

    /// <summary>S147/2 s2cImperiumDispatch(success,errorCode)，派兵结果。</summary>
    public const int DispatchResultMessage = 2;

    /// <summary>S147/25 s2cImperiumDispatchNotice(nodeId)，派兵成功后通知在线角色刷新城市与行军。</summary>
    public const int DispatchNoticeMessage = 25;

    /// <summary>C147/16 c2sImperiumZoneLogList(empty) 空请求与 S147/16 空日志列表。</summary>
    public const int ZoneLogListMessage = 16;

    /// <summary>C147/23 c2sImperiumCityAttackValues(nodeId) 与 S147/23 个人攻城值榜（playerName=阵营名.角色名，ImperiumSettlementHelper.BuildCityAttackValues）。</summary>
    public const int CityAttackValuesMessage = 23;

    /// <summary>C147/24 c2sImperiumAttackOrder(nodeId) 与 S147/24 s2cImperiumAttackOrder 真实派兵记录（ImperiumAttackOrderHelper）。</summary>
    public const int AttackOrderMessage = 24;

    /// <summary>C147/26 c2sImperiumCityCampAttackStats(nodeId) 与 S147/26 只读空阵营统计（无阵营攻城值数据）。</summary>
    public const int CityCampAttackStatsMessage = 26;

    /// <summary>角色个人派兵事实操作键前缀，与全服派兵公共实体预留键一致。</summary>
    public const string DispatchOperationPrefix = "imperium-dispatch:";

    /// <summary>角色存档保留的派兵历史条数上限（公共实体另行保存全服未过期记录）。</summary>
    public const int PersonalDispatchHistoryLimit = 32;

    /// <summary>ImperiumBaseConfig.troopsDelay 缺失或非正时的回退到达延迟秒数（1460 配置为 20）。</summary>
    public const int DefaultTroopsDelay = 20;

    /// <summary>兵力自然恢复结算周期（秒）：每满 60 秒按 ImperiumBaseConfig.secondRecover 恢复一次。</summary>
    public const int RecoverIntervalSeconds = 60;

    /// <summary>150916 特权道具对应 TeQuanConfig[543]；其 specAttr 581=10000 使兵力存储上限翻倍至 20000。</summary>
    public const int TroopsMaxPrivilegeId = 543;

    /// <summary>客户端 ImperialCityConsts.DISPATCH_ONCE：单次派兵。</summary>
    public const int DispatchOnce = 1;

    /// <summary>客户端 ImperialCityConsts.DISPATCH_FIVE_TIMES：五次派兵。</summary>
    public const int DispatchFive = 5;

    /// <summary>派兵成功错误码（s2cImperiumDispatch.errorCode）。</summary>
    public const int DispatchErrorNone = 0;

    /// <summary>皇图霸业未开放或当前没有进行中的赛季。</summary>
    public const int DispatchErrorNotOpen = 1;

    /// <summary>nodeId 不存在或不是可派兵城池（非出生点/农田且 canOccupy=1）。</summary>
    public const int DispatchErrorInvalidNode = 2;

    /// <summary>城池尚未到 openAtkCityDay 开放的赛季日。</summary>
    public const int DispatchErrorNotAttackDay = 3;

    /// <summary>dispatchTimes 不是客户端允许的 1 或 5。</summary>
    public const int DispatchErrorInvalidTimes = 4;

    /// <summary>当前可用兵力不足以支付 costTroops × dispatchTimes。</summary>
    public const int DispatchErrorInsufficientTroops = 5;

    /// <summary>专属阵营和平城池（exclusiveCampId&gt;0）与角色阵营不一致。</summary>
    public const int DispatchErrorCampMismatch = 6;

    /// <summary>提交阶段业务校验未通过（如并发导致状态变化）。</summary>
    public const int DispatchErrorRejected = 7;

    /// <summary>
    /// 目标城池与己方/同盟/无主连通源之间不存在 ImperiumMapLinkConfig 连线（客户端 ImperialSys.canAttack 同源；
    /// 对应客户端本地提示“该城池与己方城池未连通，无法派兵”）。
    /// </summary>
    public const int DispatchErrorNotConnected = 8;

    private static readonly TimeSpan ChinaOffset = TimeSpan.FromHours(8);

    /// <summary>返回 UTC+8 当前日期戳 yyyyMMdd，测试时随 ImperiumBattlePassHelper.Now 的覆盖时间变化。</summary>
    private static int NowStamp() => StampOf(ImperiumBattlePassHelper.Now());

    /// <summary>返回指定 UTC+8 时刻的日期戳 yyyyMMdd。</summary>
    private static int StampOf(DateTimeOffset value)
    {
        DateTimeOffset local = value.ToOffset(ChinaOffset);
        return local.Year * 10000 + local.Month * 100 + local.Day;
    }

    /// <summary>读取 ImperiumBaseConfig.limitTroops（1460 固定 10000）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>基础兵力存储上限。</returns>
    public static int BaseLimit(GameConfig config)
    {
        JsonElement row = config.Table("ImperiumBaseConfig");
        int limit = row.TryGetProperty("limitTroops", out JsonElement value) &&
            value.TryGetInt32(out int result) ? result : 0;
        if (limit <= 0)
            throw new InvalidDataException("ImperiumBaseConfig.limitTroops 配置无效。");
        return limit;
    }

    /// <summary>读取 ImperiumBaseConfig.costTroops（1460 固定 2000，客户端 getDispatchCost 同源）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>单次派兵消耗的兵力。</returns>
    public static int CostPerDispatch(GameConfig config)
    {
        JsonElement row = config.Table("ImperiumBaseConfig");
        int cost = row.TryGetProperty("costTroops", out JsonElement value) &&
            value.TryGetInt32(out int result) ? result : 0;
        if (cost <= 0)
            throw new InvalidDataException("ImperiumBaseConfig.costTroops 配置无效。");
        return cost;
    }

    /// <summary>读取 ImperiumBaseConfig.conscriptionItemId（1460 为 150912 征兵令，useType=96/useArg=2000）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>征兵令物品编号；配置缺失或非正时返回 0。</returns>
    public static int ConscriptionItemId(GameConfig config)
    {
        JsonElement row = config.Table("ImperiumBaseConfig");
        int id = row.TryGetProperty("conscriptionItemId", out JsonElement value) &&
            value.TryGetInt32(out int result) ? result : 0;
        return id > 0 ? id : 0;
    }

    /// <summary>读取 ImperiumBaseConfig.troopsDelay（1460 固定 20 秒），作为派兵行军的到达延迟。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>正整数延迟秒数；配置缺失或非正时使用 20。</returns>
    public static int TroopsDelay(GameConfig config)
    {
        JsonElement row = config.Table("ImperiumBaseConfig");
        int delay = row.TryGetProperty("troopsDelay", out JsonElement value) &&
            value.TryGetInt32(out int result) ? result : 0;
        return delay > 0 ? delay : DefaultTroopsDelay;
    }

    /// <summary>
    /// 读取 ImperiumBaseConfig.secondRecover（1460 为 7）：每满 60 秒自然恢复的兵力点数。
    /// 与客户端 ImperialReinforceTroopsWin.updateRecoverTime 使用字段同名同值；缺失/非正时关闭恢复（返回 0）。
    /// </summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>每分钟自然恢复兵力；配置无效时为 0。</returns>
    public static int RecoverPerMinute(GameConfig config)
    {
        JsonElement row = config.Table("ImperiumBaseConfig");
        int recover = row.TryGetProperty("secondRecover", out JsonElement value) &&
            value.TryGetInt32(out int result) ? result : 0;
        return recover > 0 ? recover : 0;
    }

    /// <summary>读取 ImperiumBaseConfig.saveMax（1460 为 100），用于状态诊断（客户端显示战令兵力存储上限 +100%）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>百分比；缺失时为 0。</returns>
    public static int SaveMaxPercent(GameConfig config)
    {
        JsonElement row = config.Table("ImperiumBaseConfig");
        return row.TryGetProperty("saveMax", out JsonElement value) && value.TryGetInt32(out int result) && result > 0
            ? result : 0;
    }

    /// <summary>读取 ImperiumBaseConfig.taskExAdd（1460 为 20），用于状态诊断（客户端显示悬赏兵力 +20%）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>百分比；缺失时为 0。</returns>
    public static int TaskExAddPercent(GameConfig config)
    {
        JsonElement row = config.Table("ImperiumBaseConfig");
        return row.TryGetProperty("taskExAdd", out JsonElement value) && value.TryGetInt32(out int result) && result > 0
            ? result : 0;
    }

    /// <summary>读取 ImperiumBaseConfig.initTroops（1460 为 0），新赛季兵力初始值。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>新赛季初始兵力；缺失或负值时为 0。</returns>
    public static int InitTroops(GameConfig config)
    {
        JsonElement row = config.Table("ImperiumBaseConfig");
        return row.TryGetProperty("initTroops", out JsonElement value) && value.TryGetInt32(out int result) && result > 0
            ? result : 0;
    }

    /// <summary>读取 TeQuanConfig[543].specAttr 中 581（ImperialTroopMax）的加成值（1460 为 10000）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>战令特权提供的兵力上限加成；缺失时为 0。</returns>
    public static int PrivilegeTroopMaxBonus(GameConfig config)
    {
        JsonElement teQuan = config.Table("TeQuanConfig");
        if (!teQuan.TryGetProperty(TroopsMaxPrivilegeId.ToString(CultureInfo.InvariantCulture),
                out JsonElement privilege) ||
            !privilege.TryGetProperty("specAttr", out JsonElement attrs) || attrs.ValueKind != JsonValueKind.Array)
            return 0;
        int bonus = 0;
        foreach (JsonElement attr in attrs.EnumerateArray())
        {
            if (attr.TryGetProperty("type", out JsonElement type) && type.TryGetInt32(out int parsedType) &&
                parsedType == TroopsMaxSpecialAttr &&
                attr.TryGetProperty("value", out JsonElement attrValue) &&
                attrValue.TryGetInt32(out int parsedValue) && parsedValue > 0)
                bonus = checked(bonus + parsedValue);
        }
        return bonus;
    }

    /// <summary>
    /// 计算角色兵力存储上限：ImperiumBaseConfig.limitTroops + 当前生效特殊属性 581（ImperialTroopMax）。
    /// 与客户端 ImperialSys.troopsMax 计算方式一致。
    /// </summary>
    /// <param name="role">候选角色。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>当前存储上限。</returns>
    public static int MaxTroops(RoleInfo role, GameConfig config)
    {
        int extra = PrivilegeHelper.SpecialAttributes(role, config)
            .GetValueOrDefault(TroopsMaxSpecialAttr);
        return checked(BaseLimit(config) + Math.Max(0, extra));
    }

    /// <summary>
    /// 取得当前赛季兵力状态：赛季切换时重置为 0（含今日/赛季派兵累计，恢复锚点记为当前业务时刻）；
    /// 同赛季跨 UTC+8 自然日清零今日派兵累计、保留可用兵力与赛季派兵累计，并按帮助说明清除超出当前存储上限的兵力；
    /// 每次调用按业务时钟惰性结算自然恢复（每满 60 秒 +secondRecover，封顶存储上限，满额停止恢复）；
    /// 赛季外保留旧赛季记录不重置、不恢复，与 ImperiumBattlePassHelper.Ensure 的赛季切换语义一致。
    /// </summary>
    /// <param name="role">候选角色。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>当前存档中的兵力状态。</returns>
    public static ImperiumTroopsStateInfo Ensure(RoleInfo role, GameConfig config)
    {
        ImperiumTroopsStateInfo state = role.Game.ImperiumTroops ??= new ImperiumTroopsStateInfo();
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null)
            return state;
        DateTimeOffset now = ImperiumBattlePassHelper.Now();
        int nowUnix = checked((int)now.ToUnixTimeSeconds());
        int stamp = StampOf(now);
        if (state.SeasonId != season.Value.SeasonId)
            return role.Game.ImperiumTroops = new ImperiumTroopsStateInfo
            {
                SeasonId = season.Value.SeasonId,
                Troops = InitTroops(config),
                DailyTroops = 0,
                SeasonTroops = 0,
                DailyStamp = stamp,
                YesterdayTroops = 0,
                YesterdayStamp = 0,
                LastRecoverTime = nowUnix
            };
        if (state.DailyStamp == 0)
        {
            state.DailyStamp = stamp;
            state.DailyTroops = 0;
        }
        else if (state.DailyStamp != stamp)
        {
            // 跨 UTC+8 自然日：把恰好属于昨日的今日累计滚动到 Yesterday（供 147 总指挥职位只读使用），
            // 然后清零今日累计；跨多日或旧存档无昨日记录时昨日按 0，不保留过期数据。
            int yesterdayStamp = StampOf(now.AddDays(-1));
            bool sameYesterday = state.DailyStamp == yesterdayStamp;
            state.YesterdayTroops = sameYesterday ? state.DailyTroops : 0;
            state.YesterdayStamp = sameYesterday ? state.DailyStamp : 0;
            state.DailyStamp = stamp;
            state.DailyTroops = 0;
            // 每日 24 点清除超出当前存储上限的兵力（仅清超出上限部分；战令特权失效/上限回落时生效）。
            state.Troops = Math.Min(state.Troops, MaxTroops(role, config));
        }
        ApplyRecovery(role, state, config, nowUnix);
        return state;
    }

    /// <summary>
    /// 只读判断当前角色是否需要在 C147/1 或在线周期回调中提交一次 Ensure（赛季初始化/跨日/恢复满 60 秒）；
    /// 不修改角色状态，避免每次请求都克隆保存。
    /// </summary>
    /// <param name="role">当前角色快照。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>需要推进并持久化时为 true。</returns>
    public static bool RecoveryDue(RoleInfo role, GameConfig config)
    {
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null)
            return false;
        ImperiumTroopsStateInfo? state = role.Game.ImperiumTroops;
        if (state is null || state.SeasonId != season.Value.SeasonId)
            return true;
        DateTimeOffset now = ImperiumBattlePassHelper.Now();
        int stamp = StampOf(now);
        if (state.DailyStamp == 0 || state.DailyStamp != stamp)
            return true;
        int max = MaxTroops(role, config);
        if (state.Troops >= max)
            return false;
        if (RecoverPerMinute(config) <= 0)
            return state.LastRecoverTime <= 0;
        int nowUnix = checked((int)now.ToUnixTimeSeconds());
        if (state.LastRecoverTime <= 0 || state.LastRecoverTime > nowUnix)
            return true;
        return (long)nowUnix - state.LastRecoverTime >= RecoverIntervalSeconds;
    }

    /// <summary>
    /// 按业务时钟结算自然恢复与锚点初始化：满 60 秒按 secondRecover 增加兵力、封顶存储上限；
    /// 余秒保留在 LastRecoverTime 供客户端计算剩余回满时间；达到/超过上限期间停止恢复且不累计离线进度。
    /// </summary>
    /// <param name="role">候选或权威角色（用于计算存储上限）。</param>
    /// <param name="state">当前赛季兵力存档。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="nowUnix">当前业务 Unix 秒。</param>
    private static void ApplyRecovery(RoleInfo role, ImperiumTroopsStateInfo state, GameConfig config, int nowUnix)
    {
        int max = MaxTroops(role, config);
        if (state.Troops >= max)
            return;
        if (state.LastRecoverTime <= 0 || state.LastRecoverTime > nowUnix)
        {
            state.LastRecoverTime = nowUnix;
            return;
        }
        int perMinute = RecoverPerMinute(config);
        if (perMinute <= 0)
            return;
        long elapsed = (long)nowUnix - state.LastRecoverTime;
        long ticks = elapsed / RecoverIntervalSeconds;
        if (ticks <= 0)
            return;
        long anchor = (long)state.LastRecoverTime + ticks * RecoverIntervalSeconds;
        state.LastRecoverTime = anchor > int.MaxValue ? nowUnix : checked((int)anchor);
        long missing = (long)max - state.Troops;
        long add = Math.Min(ticks * perMinute, missing);
        if (add > 0)
            state.Troops = checked((int)Math.Min(max, (long)state.Troops + add));
    }

    /// <summary>
    /// 只读读取昨日派兵攻城累计兵力（147 总指挥职位数据源：同阵营除国王外昨日派兵最多者）。
    /// 仅当前赛季且 YesterdayStamp 恰为业务当前时刻的前一天（UTC+8）时返回真实值，否则返回 0，不修改角色。
    /// </summary>
    /// <param name="role">角色快照。</param><param name="config">固定客户端配置。</param>
    /// <returns>昨日真实派兵累计兵力。</returns>
    public static int YesterdayDispatchTroops(RoleInfo role, GameConfig config)
    {
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        ImperiumTroopsStateInfo? state = role.Game.ImperiumTroops;
        if (season is null || state is null || state.SeasonId != season.Value.SeasonId)
            return 0;
        int yesterdayStamp = StampOf(ImperiumBattlePassHelper.Now().AddDays(-1));
        return state.YesterdayStamp == yesterdayStamp ? Math.Max(0, state.YesterdayTroops) : 0;
    }

    /// <summary>
    /// 只读读取当前赛季应下发给客户端的可用兵力：赛季外或存档赛季与当前赛季不一致时返回 0，不修改角色状态。
    /// </summary>
    /// <param name="role">当前角色。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>当前赛季编号与该赛季可用兵力。</returns>
    public static (int SeasonId, int Troops) Read(RoleInfo role, GameConfig config)
    {
        (int seasonId, int troops, _, _) = ReadProgress(role, config);
        return (seasonId, troops);
    }

    /// <summary>
    /// 只读读取当前赛季 147/1 下发的真实进度：可用兵力、今日派兵累计兵力（过期日期视为 0）与赛季派兵累计兵力。
    /// 赛季外或存档赛季与当前赛季不一致时返回当前赛季编号与 0，不修改角色状态。
    /// </summary>
    /// <param name="role">当前角色。</param><param name="config">固定客户端配置。</param>
    /// <returns>赛季编号、可用兵力、今日派兵累计、赛季派兵累计。</returns>
    public static (int SeasonId, int Troops, int DailyTroops, int SeasonTroops) ReadProgress(RoleInfo role,
        GameConfig config)
    {
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null)
            return (0, 0, 0, 0);
        ImperiumTroopsStateInfo? state = role.Game.ImperiumTroops;
        if (state is null || state.SeasonId != season.Value.SeasonId)
            return (season.Value.SeasonId, 0, 0, 0);
        int daily = state.DailyStamp == NowStamp() ? state.DailyTroops : 0;
        return (state.SeasonId, state.Troops, daily, state.SeasonTroops);
    }

    /// <summary>
    /// 只读读取当前赛季 147/1 下发的 lastRecoverTime：赛季外或存档赛季与当前赛季不一致时返回 0，不修改角色状态。
    /// </summary>
    /// <param name="role">当前角色。</param><param name="config">固定客户端配置。</param>
    /// <returns>恢复锚点 Unix 秒（无记录/赛季外为 0）。</returns>
    public static int ReadRecoverTime(RoleInfo role, GameConfig config)
    {
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        ImperiumTroopsStateInfo? state = role.Game.ImperiumTroops;
        if (season is null || state is null || state.SeasonId != season.Value.SeasonId)
            return 0;
        return Math.Max(0, state.LastRecoverTime);
    }

    /// <summary>
    /// 只读读取存档原始兵力字段（不做赛季与日期过滤），供提交通知比较前后变化以触发 S147/1/S147/29。
    /// </summary>
    /// <param name="role">角色快照。</param>
    /// <returns>存档中的赛季编号、可用兵力、今日派兵累计、赛季派兵累计、日期戳与恢复锚点。</returns>
    public static (int SeasonId, int Troops, int DailyTroops, int SeasonTroops, int DailyStamp, int LastRecoverTime)
        ReadStored(RoleInfo role)
    {
        ImperiumTroopsStateInfo? state = role.Game.ImperiumTroops;
        return state is null ? (0, 0, 0, 0, 0, 0) :
            (state.SeasonId, state.Troops, state.DailyTroops, state.SeasonTroops, state.DailyStamp,
                state.LastRecoverTime);
    }

    /// <summary>只读读取今日派兵攻城累计兵力（126 悬赏 462 重算进度来源，与 147/1 dailyTroops 同源）。</summary>
    /// <param name="role">当前角色。</param><param name="config">固定客户端配置。</param>
    /// <returns>今日派兵真实消耗累计兵力；跨日或赛季外返回 0。</returns>
    public static int DailyDispatchTroops(RoleInfo role, GameConfig config) =>
        ReadProgress(role, config).DailyTroops;

    /// <summary>
    /// 真实消耗 150913 后增加兵力：要求皇图霸业已开放、当前赛季进行中且赛季状态同步，
    /// 超过存储上限（基础 10000 + 特权 581）时整批拒绝并保留物品，不截断、不丢弃。
    /// </summary>
    /// <param name="role">候选角色。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="amount">本次应增加的正整数兵力。</param>
    public static void AddTroops(RoleInfo role, GameConfig config, int amount)
    {
        if (amount <= 0)
            throw new GameplayException("皇图霸业兵力数量无效，物品已保留。");
        ImperiumBattlePassHelper.RequireOpen(role, config);
        ImperiumTroopsStateInfo state = Ensure(role, config);
        int max = MaxTroops(role, config);
        long next = (long)state.Troops + amount;
        if (next > max)
            throw new GameplayException(
                $"皇图霸业兵力已达存储上限（{max}），无法继续使用兵力道具，物品已保留。");
        state.Troops = (int)next;
        // 加兵达到/超过存储上限后停止自然恢复；将锚点记为当前业务时刻，消耗降至上限以下时再从当时起算。
        if (state.Troops >= max)
            state.LastRecoverTime = checked((int)ImperiumBattlePassHelper.Now().ToUnixTimeSeconds());
    }

    /// <summary>
    /// 只读校验派兵请求并返回 s2cImperiumDispatch.errorCode（0 表示通过），不修改角色状态。
    /// 传入推进后的公共状态快照时，额外执行与客户端 ImperialSys.canAttack 同源的路线连通性校验
    /// （目标无主/己方/同盟可直接派兵；敌方城池须存在己方/同盟/无主连通源与目标存在 ImperiumMapLinkConfig 连线；
    /// 联盟后同盟阵营占领城共享路线连接，allianceHelpStrArr 第1条），未连通返回 DispatchErrorNotConnected(8)。
    /// </summary>
    /// <param name="role">权威角色或候选角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="nodeId">目标城池节点编号（ImperiumMapConfig 键）。</param>
    /// <param name="dispatchTimes">派兵次数（客户端常量 1 或 5）。</param>
    /// <param name="publicState">推进后的公共状态快照；null 时跳过路线连通性校验（仅兼容不涉及城市归属的旧调用）。</param>
    /// <returns>0=通过；非 0 为 DispatchError* 错误码。</returns>
    public static int DispatchErrorCode(RoleInfo role, GameConfig config, int nodeId, int dispatchTimes,
        ImperiumPublicState.State? publicState = null)
    {
        if (dispatchTimes is not (DispatchOnce or DispatchFive))
            return DispatchErrorInvalidTimes;
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (!role.Game.OpenSystems.Contains(ImperiumBattlePassHelper.SystemId) || season is null)
            return DispatchErrorNotOpen;
        if (!TryDispatchNode(config, nodeId, out JsonElement node))
            return DispatchErrorInvalidNode;
        int openDay = node.TryGetProperty("openAtkCityDay", out JsonElement openValue) &&
            openValue.TryGetInt32(out int parsedOpenDay) ? parsedOpenDay : 0;
        // 与客户端 ImperialSys.isAttackOpened 一致：openAtkCityDay<=0 立即开放，否则 赛季日>=openAtkCityDay。
        if (openDay > 0 && ImperiumBountyHelper.SeasonDay(config) < openDay)
            return DispatchErrorNotAttackDay;
        int exclusiveCamp = node.TryGetProperty("exclusiveCampId", out JsonElement exclusive) &&
            exclusive.TryGetInt32(out int parsedCamp) ? parsedCamp : 0;
        // 与客户端 sendDispatch 一致：和平城池（nodeType 5..8）仅 exclusiveCampId 对应阵营可派兵；
        // 角色阵营来自服务端权威分配的 ImperiumCamp（与 S147/1 campId 一致，1..16）。
        (int _, int _, int campId) = ImperiumCampHelper.Read(role, config);
        if (exclusiveCamp > 0 && (campId <= 0 || exclusiveCamp != campId))
            return DispatchErrorCampMismatch;
        // 与客户端 ImperialSys.canAttack 同源（领地路线连接共享）：目标无主/己方/同盟直接可派兵；
        // 敌方城池须存在己方/同盟/无主节点与目标存在 ImperiumMapLinkConfig 连线，否则拒绝。
        if (publicState is not null && !ImperiumMapHelper.CanAttack(publicState, config, season.Value.SeasonId, campId,
                nodeId))
            return DispatchErrorNotConnected;
        // 断路保护（ImperiumBreakHelper）：阵营对该城处于断路状态（未到期断路记录）时不可直接对其派兵，
        // 返回 DispatchErrorNotConnected(8)（客户端本地提示“该城池与己方城池未连通，无法派兵”），不扣兵力。
        if (publicState is not null && ImperiumBreakHelper.IsCampBroken(publicState, season.Value.SeasonId, campId,
                nodeId, checked((int)ImperiumBattlePassHelper.Now().ToUnixTimeSeconds())))
            return DispatchErrorNotConnected;
        int cost = checked(CostPerDispatch(config) * dispatchTimes);
        (int stateSeason, int troops, _, _) = ReadProgress(role, config);
        int available = season is not null && stateSeason == season.Value.SeasonId ? troops : 0;
        if (cost <= 0 || available < cost)
            return DispatchErrorInsufficientTroops;
        return DispatchErrorNone;
    }

    /// <summary>
    /// 147/2 派兵攻城：要求皇图霸业开放且赛季进行中，校验城池与开放日、派兵次数（1/5）、专属阵营、
    /// 路线连通性（传入 publicState 时，与客户端 canAttack 同源）与 costTroops×次数 的可用兵力，
    /// 在同一候选内真实扣减兵力并累加今日/赛季派兵累计，同时写入一条个人派兵事实
    /// （操作键、目标城、预计攻城值=消耗兵力、到达时间=当前+troopsDelay）。
    /// 提交流程会把该事实预留并发布到全服派兵公共实体，147/17/27 据此下发城市 dispatchList 并广播 147/25；
    /// 到达结算由 ImperiumSettlementHelper.Advance 完成。
    /// </summary>
    /// <param name="role">候选角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="nodeId">目标城池节点编号。</param><param name="dispatchTimes">派兵次数（1 或 5）。</param>
    /// <param name="publicState">推进后的公共状态快照；null 时跳过路线连通性校验。</param>
    public static void Dispatch(RoleInfo role, GameConfig config, int nodeId, int dispatchTimes,
        ImperiumPublicState.State? publicState = null)
    {
        ImperiumBattlePassHelper.RequireOpen(role, config);
        int code = DispatchErrorCode(role, config, nodeId, dispatchTimes, publicState);
        if (code != DispatchErrorNone)
            throw new GameplayException(DispatchErrorMessage(code));
        ImperiumTroopsStateInfo state = Ensure(role, config);
        int cost = checked(CostPerDispatch(config) * dispatchTimes);
        if (state.Troops < cost)
            throw new GameplayException(DispatchErrorMessage(DispatchErrorInsufficientTroops));
        DateTimeOffset now = ImperiumBattlePassHelper.Now();
        int createdAt = checked((int)now.ToUnixTimeSeconds());
        (int _, int _, int campId) = ImperiumCampHelper.Read(role, config);
        ImperiumPublicState.DefenderRecord? defender = publicState?.Defenders.FirstOrDefault(value =>
            value.SeasonId == state.SeasonId && value.NodeId == nodeId);
        int moralePct = ImperiumMoraleHelper.CalculatePct(config, role.Hp, defender?.Hp ?? 0,
            ImperiumMoraleHelper.HasMoralePrivilege(role, config));
        if (publicState is not null)
        {
            // 归属加成（占领保护期）：城池归属阵营及同盟成员在保护期内额外获得 +belongAdd.add 士气；
            // 与 147/17/27 defenderBonusPct、147/24 moraleValue/troops、到达攻城值同源（ImperiumBelongHelper）。
            ImperiumPublicState.CityRecord? targetCity = publicState.Cities.FirstOrDefault(value =>
                value.SeasonId == state.SeasonId && value.NodeId == nodeId);
            int ownerCampId = targetCity?.OwnerCampId ?? 0;
            bool belongCamp = ImperiumBelongHelper.IsBelongCamp(publicState.Alliances, state.SeasonId, campId,
                ownerCampId);
            moralePct = ImperiumBelongHelper.ApplyBonus(moralePct, config, belongCamp,
                targetCity?.BelongAddTime ?? 0, createdAt);
        }
        bool wasAtLimit = state.Troops >= MaxTroops(role, config);
        state.Troops -= cost;
        // 从满额/超限消耗下降到上限以下时，从此笔派兵业务时刻重新开始累计自然恢复（未满时保留原余秒锚点）。
        if (wasAtLimit)
            state.LastRecoverTime = createdAt;
        state.DailyTroops = checked(state.DailyTroops + cost);
        state.SeasonTroops = checked(state.SeasonTroops + cost);
        ImperiumPersonalDispatchInfo record = new()
        {
            OperationKey = DispatchOperationPrefix + Guid.NewGuid().ToString("N"),
            SeasonId = state.SeasonId,
            NodeId = nodeId,
            // 派兵记录写入角色当前真实阵营（服务端权威分配 1..16），与 S147/1 campId 一致。
            CampId = campId,
            Troops = cost,
            DispatchTimes = dispatchTimes,
            MoralePct = moralePct,
            CreatedAt = createdAt,
            EndTime = checked(createdAt + TroopsDelay(config))
        };
        state.Dispatches.Add(record);
        if (state.Dispatches.Count > PersonalDispatchHistoryLimit)
            state.Dispatches.RemoveRange(0, state.Dispatches.Count - PersonalDispatchHistoryLimit);
        state.LastDispatchOperation = record.OperationKey;
    }

    /// <summary>返回派兵错误码对应的服务端提示文案（客户端 postDispatchResult 当前不展示 errorCode 文案）。</summary>
    /// <param name="errorCode">DispatchError* 错误码。</param>
    /// <returns>中文提示。</returns>
    public static string DispatchErrorMessage(int errorCode) => errorCode switch
    {
        DispatchErrorNone => "派兵成功。",
        DispatchErrorNotOpen => "皇图霸业尚未开放或当前没有进行中的赛季。",
        DispatchErrorInvalidNode => "城池不存在或不可派兵。",
        DispatchErrorNotAttackDay => "该城池尚未到开放进攻的时间。",
        DispatchErrorInvalidTimes => "派兵次数无效。",
        DispatchErrorInsufficientTroops => "可用兵力不足。",
        DispatchErrorCampMismatch => "仅该阵营成员可向此和平城池派兵。",
        DispatchErrorNotConnected => "该城池与己方城池未连通，无法派兵。",
        _ => "派兵请求未通过校验。"
    };

    /// <summary>校验 nodeId 为 ImperiumMapConfig 中存在且可派兵的可占领城池（nodeType 1..8、canOccupy=1）。</summary>
    private static bool TryDispatchNode(GameConfig config, int nodeId, out JsonElement node)
    {
        node = default;
        if (nodeId <= 0)
            return false;
        JsonElement map = config.Table("ImperiumMapConfig");
        if (!map.TryGetProperty(nodeId.ToString(CultureInfo.InvariantCulture), out node) ||
            node.ValueKind != JsonValueKind.Object)
            return false;
        int canOccupy = node.TryGetProperty("canOccupy", out JsonElement occupy) &&
            occupy.TryGetInt32(out int parsedOccupy) ? parsedOccupy : 0;
        int nodeType = node.TryGetProperty("nodeType", out JsonElement type) &&
            type.TryGetInt32(out int parsedType) ? parsedType : 0;
        // nodeType 1 皇城、2 主城、3 废墟、4 关隘、5..8 和平城池；9 出生点、10 农田不可派兵。
        return canOccupy == 1 && nodeType is >= 1 and <= 8;
    }

    /// <summary>保存前校验兵力存档状态。</summary>
    /// <param name="role">待保存角色。</param><param name="config">固定客户端配置。</param>
    public static void Validate(RoleInfo role, GameConfig config)
    {
        ImperiumTroopsStateInfo state = role.Game.ImperiumTroops
            ?? throw new InvalidDataException("皇图霸业兵力存档状态缺失。");
        state.Validate();
        if (state.Troops > 1000000)
            throw new InvalidDataException("皇图霸业兵力超出允许范围。");
    }

    /// <summary>只读诊断：兵力道具配置、上限规则与已接入协议，不修改角色状态。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>可序列化诊断对象。</returns>
    public static object Status(GameConfig config)
    {
        JsonElement entry = config.Table("ItemConfig").GetProperty(
            TroopsItemId.ToString(CultureInfo.InvariantCulture));
        JsonElement map = config.Table("ImperiumMapConfig");
        int[] dispatchableIds = map.EnumerateObject()
            .Where(pair => pair.Value.ValueKind == JsonValueKind.Object &&
                pair.Value.TryGetProperty("canOccupy", out JsonElement occupy) &&
                occupy.TryGetInt32(out int occ) && occ == 1 &&
                pair.Value.TryGetProperty("nodeType", out JsonElement nodeType) &&
                nodeType.TryGetInt32(out int type) && type is >= 1 and <= 8)
            .Select(pair => int.TryParse(pair.Name, out int id) ? id : 0).Where(id => id > 0)
            .Order().ToArray();
        int[] exclusivePeaceNodeIds = map.EnumerateObject()
            .Where(pair => pair.Value.ValueKind == JsonValueKind.Object &&
                pair.Value.TryGetProperty("canOccupy", out JsonElement occupy) &&
                occupy.TryGetInt32(out int occ) && occ == 1 &&
                pair.Value.TryGetProperty("nodeType", out JsonElement nodeType) &&
                nodeType.TryGetInt32(out int type) && type is >= 1 and <= 8 &&
                pair.Value.TryGetProperty("exclusiveCampId", out JsonElement camp) &&
                camp.TryGetInt32(out int ex) && ex > 0)
            .Select(pair => int.TryParse(pair.Name, out int id) ? id : 0).Where(id => id > 0)
            .Order().ToArray();
        return new
        {
            implemented = true,
            itemId = TroopsItemId,
            useType = entry.TryGetProperty("useType", out JsonElement useType) ? useType.GetInt32() : 0,
            useArg = entry.TryGetProperty("useArg", out JsonElement useArg) ? useArg.GetInt32() : 0,
            autoUse = entry.TryGetProperty("autoUse", out JsonElement autoUse) ? autoUse.GetInt32() : 0,
            baseLimit = BaseLimit(config),
            maxSpecialAttr = TroopsMaxSpecialAttr,
            conscriptionItemId = ConscriptionItemId(config),
            rule = "150913（useType=96/useArg=1，获得后自动使用）与 ImperiumBaseConfig.conscriptionItemId=150912 征兵令（useType=96/useArg=2000，主动使用）均按 useArg×数量增加赛季兵力，要求 147 已开放且当前赛季进行中；存储上限=ImperiumBaseConfig.limitTroops(10000)+特殊属性581（150916 特权543 提供 581=10000，即 20000）；超上限整批拒绝并保留物品；赛季切换重置为 0，跨 UTC+8 自然日清零今日派兵累计，赛季外保留旧记录但只读返回 0",
            recovery = new
            {
                implemented = true,
                perMinute = RecoverPerMinute(config),
                intervalSeconds = RecoverIntervalSeconds,
                baseLimit = BaseLimit(config),
                saveMaxPercent = SaveMaxPercent(config),
                taskExAddPercent = TaskExAddPercent(config),
                initTroops = InitTroops(config),
                privilegeId = TroopsMaxPrivilegeId,
                privilegeItemId = 150916,
                specialAttrType = TroopsMaxSpecialAttr,
                privilegeLimitBonus = PrivilegeTroopMaxBonus(config),
                maxWithPrivilege = checked(BaseLimit(config) + PrivilegeTroopMaxBonus(config)),
                rule = "ImperiumBaseConfig.secondRecover=7 为每满 60 秒自然恢复兵力点数（与客户端 ImperialReinforceTroopsWin.updateRecoverTime 同名同值；HelpInfoConfig[290]「每分钟自动恢复7点兵力，达到存储上限后将会停止自动恢复」）；存储上限=limitTroops(10000)+特殊属性581（TeQuanConfig[543] / ItemConfig[150916] 提供 581=10000，即 20000）；兵力达到/超过上限期间停止恢复；每日 24 点（UTC+8 跨日首次 Ensure）清除超出当前存储上限的兵力（仅清超出部分，HelpInfoConfig[290]「每日24点将会清除超出上限的兵力」）；赛季切换重置为 initTroops(0) 且锚点记为当前业务时刻；赛季外不恢复；147/1 lastRecoverTime 下发恢复锚点 Unix 秒（余秒保留）；派兵（147/2）或征兵令/兵力道具使兵力由满额/超限降至上限以下时锚点重置为当次业务时刻，未满额消耗保留原余秒；在线角色 600×100ms 周期回调惰性推进，离线期间登录 Refresh/Ensure 按业务时间补算",
                clientContract = new
                {
                    field = "S147/1 lastRecoverTime(field9 int32)：上次恢复结算锚点 Unix 秒；赛季外或未初始化 0",
                    countdown = "ImperialReinforceTroopsWin.updateRecoverTime：o=Math.ceil((troopsMax-troops)/secondRecover)，s=Math.max(0,GameServer.serverTimeS-lastRecoverTime)%60，a=(s>0?60-s:60)+60*Math.max(0,o-1)，textFlow「全部回满耗时：fmtBySec(a,F1)」；troops>=troopsMax 时不显示倒计时",
                    troopsMax = "ImperialSys.troopsMax getter = ImperiumBaseConfig.limitTroops + iEntity.getSpecialAttrByType(SpecialAttrType.ImperialTroopMax=581)",
                    recruit = "ImperialReinforceTroopsWin.updateRecruitItem 读取 ImperiumBaseConfig.conscriptionItemId=150912 与 saveMax=100/taskExAdd=20 战令展示；使用 150912/150913 走 useType=96 分支",
                    dailyClear = "S147/1 dailyTroops 跨日清零同时清除超出当前上限的兵力；未发现独立护盾协议，客户端 bundle 无「驻军/护盾」文案（对应模块 ImperialReinforceTroopsWin 即兵力补充，HelpInfoConfig[290] 兵力说明）"
                }
            },
            protocols = new
            {
                baseInfoMessage = ImperiumBattlePassHelper.BaseInfoResponseMessage,
                troopsChangeMessage = TroopsChangeMessage,
                baseInfoFields = "S147/1 zoneId(5)=本地区服赛区编号(ServerId)；campId(6)=ImperiumCampHelper.Read(role,config) 权威分配阵营 1..16（赛季外 0）；troops(8)=可用兵力；lastRecoverTime(9)=自然恢复锚点 Unix 秒（与客户端 updateRecoverTime 同源）；dailyTroops(12)=今日派兵累计（跨日清零）；seasonTroops(13)=赛季派兵累计（赛季切换清零）；experience 等未实现字段保持 0，不虚构",
                troopsChangeFields = "S147/29 delta(本次变化量),troops(变化后兵力)；恢复/派兵改变兵力时发送，锚点变化同时重发 S147/1(lastRecoverTime)",
                dispatchRequestMessage = DispatchRequestMessage,
                dispatchResultMessage = DispatchResultMessage,
                dispatchNoticeMessage = DispatchNoticeMessage,
                dispatchNoticeFields = "S147/25 nodeId(1)=本次派兵目标城池；客户端收到后主界面 sendCityInfo(nodeId)，城市面板 sendCityCampAttackStats()"
            },
            dispatch = new
            {
                implemented = true,
                request = "C147/2 c2sImperiumDispatch(nodeId,dispatchTimes)",
                result = "S147/2 s2cImperiumDispatch(success,errorCode)",
                costPerDispatch = CostPerDispatch(config),
                allowedDispatchTimes = new[] { DispatchOnce, DispatchFive },
                errorCodes = new
                {
                    success = DispatchErrorNone,
                    notOpen = DispatchErrorNotOpen,
                    invalidNode = DispatchErrorInvalidNode,
                    notAttackDay = DispatchErrorNotAttackDay,
                    invalidTimes = DispatchErrorInvalidTimes,
                    insufficientTroops = DispatchErrorInsufficientTroops,
                    campMismatch = DispatchErrorCampMismatch,
                    rejected = DispatchErrorRejected,
                    notConnected = DispatchErrorNotConnected
                },
                candidateNodeIds = dispatchableIds,
                candidateNodeCount = dispatchableIds.Length,
                exclusivePeaceNodeIds = exclusivePeaceNodeIds,
                exclusivePeaceNodeCount = exclusivePeaceNodeIds.Length,
                connectivity = "路线连接共享与 canAttack 连通性已实现（allianceHelpStrArr 第1条）：147/2 校验前先推进公共结算快照，ImperiumMapHelper.CanAttack 与客户端 ImperialSys.canAttack 同源——目标无主/己方/同盟直接允许；敌方城池须存在己方/同盟/无主节点（含出生点、农田及全部 ImperiumMapConfig 节点，归属=Cities/initialCampId）与目标存在 ImperiumMapLinkConfig 连线；同盟阵营占领城共享路线连接；未连通返回 errorCode=8",
                troopsDelaySeconds = TroopsDelay(config),
                dispatchList = new
                {
                    implemented = true,
                    entity = "ImperiumPublicInfo（Dispatches/Pending 公共实体，与角色行同次预留/确认/撤销）",
                    personalHistoryLimit = PersonalDispatchHistoryLimit,
                    fields = "campId=角色当前阵营(1..16，来自 ImperiumCampHelper.Read 与 S147/1 一致), aid=ActorId(double), name=角色名, troops=本次派出兵力(costTroops×次数；147/17/27 dispatchList.troops 按 moralePct 折算为到达将获得的攻城值), dispatchTimes=1/5, moralePct=派兵时按攻方生命值与目标城守将生命值及 544 特权计算的士气百分比(10000=100%), endTime=CreatedAt+troopsDelay(20s)",
                    delivery = "S147/17 mapInfo 与 S147/27 cityInfo 对当前赛季且 endTime>业务当前时间的记录下发 dispatchList（troops=派出兵力×士气加成折算后的预计攻城值）；派兵成功后向在线已开放皇图霸业的会话广播 S147/25(nodeId)",
                    arrivalSettlement = "已实现（ImperiumSettlementHelper.Advance）：记录 EndTime<=业务当前时间 即到达结算，按派兵记录 moralePct 折算攻城值（Troops×MoralePct/10000 四舍五入；旧记录 0 按 100%）逐条累加阵营/个人攻城值（OperationKey 去重），任一攻方联盟累计>守方联盟累计（已结盟宗主国+藩国按联盟码聚合累加，未结盟=campId；有主城=守方联盟累计，无主=initShield）立即占领并写入 Cities/History/自动守将 Defenders（占领阵营=胜出联盟内本城累计最高阵营）；皇城非决战阶段每日 24 点（UTC+8 00:00 日界）结算：所有进攻方联盟攻城值总和>守方→最高攻方联盟内累计最高阵营占领并清空皇城攻城数据，否则归属不变且不清空，已结算日界存 KingSettles；决战阶段即时占领且不清空；士气加成已实现（ImperiumMoraleHelper：攻方生命值 vs 守将生命值 + attackBonus 三段 + 544 特权下限125%，147/27 defenderBonusPct 与 147/24 moraleValue 同源）；归属加成（占领保护期）已实现（ImperiumBelongHelper：占领后 belongAdd.time=1800 秒保护期内本盟成员 147/2 派兵/147/17/27 defenderBonusPct 额外 +belongAdd.add=2000（+20%），belongAddTime=occupyTime+time；皇城与决战阶段无守护加成）；断路保护已实现（ImperiumBreakHelper：cityBreakDelay=86400/disconnectTime/147-17/27/2/26 与到期清空重算归属）"
                },
                rule = "校验 147 开放/赛季进行中、ImperiumMapConfig 城池可占领（nodeType 1..8, canOccupy=1）、客户端 isAttackOpened 同源 openAtkCityDay 赛季日校验、dispatchTimes 仅 1 或 5、和平城专属阵营 exclusiveCampId>0 需等于角色当前 campId（来自 ImperiumCamp 权威分配 1..16，不一致返回 errorCode=6）、路线连通性（ImperiumMapHelper.CanAttack 与客户端 ImperialSys.canAttack 同源：目标无主/己方/同盟直接允许；敌方城池须存在己方/同盟/无主节点与目标存在 ImperiumMapLinkConfig 连线，联盟后同盟阵营占领城共享路线连接，未连通返回 errorCode=8）、可用兵力>=costTroops(2000)×次数；成功在同一候选扣兵力、累加 dailyTroops/seasonTroops 并写入个人派兵事实（操作键/目标城/阵营 campId/预计攻城值=消耗兵力/到达时间=当前+troopsDelay），预留并发布到全服派兵公共实体；提交后自动发 S147/29(delta<0,troops)、S147/1 更新 daily/season 与 S147/25(nodeId)；派兵记录到达(EndTime<=业务当前时间)后由 ImperiumSettlementHelper.Advance 结算到目标城攻城值与归属（147/17/27 下发 campAllianceAttackList/ownerCampId/occupyTime，147/22/23/26 下发真实历史/个人榜/阵营统计）；126 悬赏 type=462 今日派兵攻城累计兵力以 dailyTroops 重算；candidateNodeIds 列出全部配置可占领节点（含专属和平城），运行时按角色 campId 校验 exclusiveCampId",
                blockers = "兵力（驻军/兵力补充）系统已实现（ImperiumTroopsHelper：secondRecover=7/分钟自然恢复、limitTroops+581 上限、每日 24 点清除超限兵力、征兵令 150912/150913、147/1 lastRecoverTime、派兵/道具满额后重置恢复锚点）；断路保护已实现（ImperiumBreakHelper：cityBreakDelay=86400/disconnectTime/147-17/27/2/26/到期清空重算归属/断路派兵返回 errorCode=8）；归属加成已实现：ImperiumBelongHelper 按 ImperiumBaseConfig.belongAdd={time:1800,add:2000} 在占领保护期 1800 秒内为本盟成员额外叠加 +2000（+20%）士气并在 147/17/27 下发 belongAddTime=occupyTime+time，皇城/决战阶段无守护加成，与 147/2 派兵记录 MoralePct/147/24/到达攻城值同源；士气加成已实现：ImperiumMoraleHelper 按攻方生命值 vs 守将生命值与 ImperiumBaseConfig.attackBonus 三段计算 defenderBonusPct/moraleValue，544 特权下限 125%；147/17/27/24 与到达结算同源）；皇城个人归属 finalMaxTroops 已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalPersonalRewards，C147/1 幂等邮件投递）/天下共主 finalKing=887 与 txgzRewards 已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalUltimateRewards，C147/1 幂等邮件投递）/赛季排名奖励已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalRankRewards，C147/1 幂等邮件投递）；终占奖励(finalOverlord/finalVassal)发放已实现（ImperiumFinalRewardHelper：赛季结束惰性结算 FinalSettles/FinalRewards 快照 + C147/1 幂等系统邮件投递）；联盟聊天频道已实现（channel=15 同联盟在线广播）；赛季阵营分配 campId 1..16/zoneId=ServerId 已实现并持久化 ImperiumCamp、S147/1 真实下发、原生入口图标 checkShowIcon、页签红点 hasUnclaimedTabReward、和平城专属派兵校验、领地路线连接共享与 canAttack 连通性（ImperiumMapHelper.CanAttack/HasLink/OwnerOf/IsSameCampOrOwnerless 接入 147/2 派兵前置校验，未连通 errorCode=8；同盟阵营占领城共享为连通源并可直接攻击）、147/17 mapInfo 与 147/27 cityInfo 初始快照+真实派兵 dispatchList+到达结算归属攻城值、联盟共享攻城值累加（SiegeKeyOf 聚合 city.allianceId/campAllianceAttackList 与攻守判定）、联盟 147/3..6 申请/同意/拒绝与 147/7 真实视图/藩王/副指挥、同盟共同占领城池/农田与藩国 50% 每日/农田奖励（ImperiumAllianceHelper.IsVassalCamp/VassalRewards 接入 147/12/13/14/15）、皇城非决战每日 24 点结算（KingSettles/ResolveKingCityAtDay）、147/25 广播、147/19/21/20 排行/成员、147/28/8/9 职位与守将任命/罢免、147/10..15 物权奖励、147/16 真实日志、147/24 真实派兵记录均已实现"
            }
        };
    }
}
