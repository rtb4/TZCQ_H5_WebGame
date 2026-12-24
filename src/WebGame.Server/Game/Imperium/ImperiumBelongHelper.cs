using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 皇图霸业归属加成（占领保护期）：
/// ImperiumBaseConfig.belongAdd={time:1800,add:2000}；
/// ImperiumTabConfig[2]「刚占领时，可获得防守保护期，期间本方可额外获得士气加成」；
/// ImperiumTabConfig[5]「皇城归属发生变化后，没有守护加成时间的阶段」；
/// ImperiumBaseConfig.finalBattleStrArr「[取消保护]：领地归属变更后，无守护加成时间阶段」。
/// 147/17/27 imperiumCityProto.belongAddTime（字段 10）下发保护期截止 Unix 秒（=occupyTime+time）；
/// 保护期内（nowUnix &lt; belongAddTime）城池归属阵营及其同盟成员（本盟）额外获得士气加成 +add
/// （与 defenderBonusPct 同单位 100=1%，2000=+20 个百分点）：147/27/147/17 defenderBonusPct 在
/// ImperiumMoraleHelper.CalculatePct（含 544 特权下限 125%）基础上叠加，147/2 派兵记录 MoralePct 与
/// 147/24 moraleValue/troops、dispatchList.troops、到达攻城值同源；敌方/未结盟非同盟无加成。
/// 皇城（nodeType=1）与决战阶段（赛季最后 openFinalAtkDay 天）归属变更后无守护加成，belongAddTime=0。
/// 断路保护已由 ImperiumBreakHelper 实现；兵力（驻军/兵力补充）系统已由 ImperiumTroopsHelper 实现（secondRecover/limitTroops/每日24点超限清零/征兵令/147-1 lastRecoverTime）。
/// </summary>
internal static class ImperiumBelongHelper
{
    /// <summary>belongAdd.time 缺失/非法时的回退保护期秒数（1460 配置 1800=30 分钟）。</summary>
    public const int FallbackTimeSeconds = 1800;

    /// <summary>belongAdd.add 缺失/非法时的回退额外士气加成（1460 配置 2000=+20%，与 defenderBonusPct 同单位）。</summary>
    public const int FallbackAddValue = 2000;

    /// <summary>保护期秒数允许范围上限（30 天）。</summary>
    public const int MaxTimeSeconds = 2592000;

    /// <summary>额外士气加成值允许范围上限（1000%）。</summary>
    public const int MaxAddValue = 100000;

    /// <summary>百分比单位上限（1000%，100 单位=1%）。</summary>
    public const int MaxPct = 100000;

    /// <summary>解析后的 belongAdd 配置。</summary>
    public readonly record struct BelongConfig(int TimeSeconds, int AddValue, bool Fallback)
    {
        public bool Valid => TimeSeconds > 0 && AddValue > 0;

        /// <summary>折算为整数百分点（100 单位=1%，add=2000→20 个百分点）。</summary>
        public int AddPercentPoints => AddValue / 100;
    }

    /// <summary>
    /// 读取 ImperiumBaseConfig.belongAdd.time/add（整数）；配置缺失、类型不符或非正值时回退默认
    /// {time:1800,add:2000} 并标记 Fallback=true。
    /// </summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>归属加成配置。</returns>
    public static BelongConfig ReadConfig(GameConfig config)
    {
        BelongConfig fallback = new(FallbackTimeSeconds, FallbackAddValue, true);
        if (config is null)
            return fallback;
        JsonElement row = config.Table("ImperiumBaseConfig");
        if (!row.TryGetProperty("belongAdd", out JsonElement belong) || belong.ValueKind != JsonValueKind.Object)
            return fallback;
        if (!TryInt(belong, "time", out int time) || !TryInt(belong, "add", out int add))
            return fallback;
        if (time <= 0 || add <= 0)
            return fallback;
        return new BelongConfig(Math.Clamp(time, 1, MaxTimeSeconds), Math.Clamp(add, 1, MaxAddValue), false);
    }

    /// <summary>
    /// 计算一次归属变化写入的 belongAddTime 截止 Unix 秒：
    /// 领地为皇城（nodeType=1）或处于决战阶段（isBattleReady）时不产生守护加成返回 0；
    /// 其余普通/主城/墟/关/和平城返回 occupyTime + belongAdd.time。
    /// </summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="nodeId">城池节点编号。</param>
    /// <param name="isBattleReady">占领时刻是否处于决战阶段（ImperiumSettlementHelper.IsBattleReady）。</param>
    /// <param name="occupyTime">占领业务时间（Unix 秒）。</param>
    /// <returns>保护期截止 Unix 秒；无守护加成时为 0。</returns>
    public static int ComputeBelongAddTime(GameConfig config, int nodeId, bool isBattleReady, int occupyTime)
    {
        if (config is null || nodeId <= 0 || occupyTime <= 0 || isBattleReady)
            return 0;
        if (!ImperiumSettlementHelper.TryNode(config, nodeId, out JsonElement row) || Int(row, "nodeType") == 1)
            return 0;
        BelongConfig cfg = ReadConfig(config);
        if (!cfg.Valid)
            return 0;
        long end = (long)occupyTime + cfg.TimeSeconds;
        return end > int.MaxValue ? 0 : (int)end;
    }

    /// <summary>保护期是否仍在生效：belongAddTime&gt;0 且业务当前时间早于截止时间（同客户端 disconnectTime 时间窗口语义）。</summary>
    /// <param name="belongAddTime">保护期截止 Unix 秒。</param>
    /// <param name="nowUnix">业务当前 Unix 秒。</param>
    /// <returns>生效时为 true。</returns>
    public static bool IsActive(int belongAddTime, int nowUnix) =>
        belongAddTime > 0 && nowUnix >= 0 && nowUnix < belongAddTime;

    /// <summary>保护期剩余秒数（未生效返回 0）。</summary>
    /// <param name="belongAddTime">保护期截止 Unix 秒。</param>
    /// <param name="nowUnix">业务当前 Unix 秒。</param>
    /// <returns>剩余秒数。</returns>
    public static int RemainingSeconds(int belongAddTime, int nowUnix) =>
        IsActive(belongAddTime, nowUnix) ? belongAddTime - nowUnix : 0;

    /// <summary>
    /// 判断请求角色是否属于城池归属阵营或其同盟（本盟）：ownerCampId&gt;0 且 viewerCampId 同阵营或
    /// ImperiumAllianceHelper.IsAlliedCamp 成立；无主城池或无效阵营返回 false。
    /// </summary>
    /// <param name="alliances">当前赛季联盟关系记录；null 表示未结盟。</param>
    /// <param name="seasonId">当前赛季编号。</param>
    /// <param name="viewerCampId">请求角色当前阵营编号。</param>
    /// <param name="ownerCampId">城池当前归属阵营编号（0 无主）。</param>
    /// <returns>属于本盟时为 true。</returns>
    public static bool IsBelongCamp(IReadOnlyList<ImperiumPublicState.AllianceRecord>? alliances, int seasonId,
        int viewerCampId, int ownerCampId)
    {
        if (ownerCampId <= 0 || viewerCampId <= 0)
            return false;
        if (ownerCampId == viewerCampId)
            return true;
        return ImperiumAllianceHelper.IsAlliedCamp(alliances, seasonId, viewerCampId, ownerCampId);
    }

    /// <summary>
    /// 在基础士气百分比上叠加归属加成：仅当请求角色属于本盟且保护期生效（nowUnix &lt; belongAddTime）时
    /// 额外 +belongAdd.add（2000=+20 个百分点）；否则原样返回；上限 clamp 到 100000（1000%）。
    /// </summary>
    /// <param name="basePct">ImperiumMoraleHelper.CalculatePct 计算的基础百分比（100=1%）。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="isBelongCamp">请求角色是否属于城池归属阵营/同盟。</param>
    /// <param name="belongAddTime">城池保护期截止 Unix 秒（无保护为 0）。</param>
    /// <param name="nowUnix">业务当前 Unix 秒。</param>
    /// <returns>叠加归属加成后的士气百分比（100=1%）。</returns>
    public static int ApplyBonus(int basePct, GameConfig config, bool isBelongCamp, int belongAddTime, int nowUnix)
    {
        int clamped = Math.Clamp(basePct, 1, MaxPct);
        if (!isBelongCamp || !IsActive(belongAddTime, nowUnix))
            return clamped;
        BelongConfig cfg = ReadConfig(config);
        if (!cfg.Valid)
            return clamped;
        return (int)Math.Clamp((long)clamped + cfg.AddValue, 1, MaxPct);
    }

    /// <summary>只读诊断：belongAdd 配置、归属加成规则、协议字段与相关已实现业务（兵力/断路由对应 Helper 实现）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>可序列化诊断对象。</returns>
    public static object Status(GameConfig config)
    {
        BelongConfig cfg = ReadConfig(config);
        return new
        {
            implemented = true,
            config = new
            {
                source = "ImperiumBaseConfig.belongAdd",
                timeSeconds = cfg.TimeSeconds,
                addValue = cfg.AddValue,
                addPercentPoints = cfg.AddPercentPoints,
                unit = "belongAdd.add 与 defenderBonusPct 同单位（100=1%，2000=+20 个百分点）；belongAddTime 为 Unix 秒",
                fallbackUsed = cfg.Fallback,
                configValid = !cfg.Fallback
            },
            rules = new
            {
                trigger = "领地归属变化（普通/决战阶段皇城即时占领与皇城每日 24 点结算占领）时，CityRecord.BelongAddTime=occupyTime+belongAdd.time；持久化于公共实体 Cities 子表",
                effect = "保护期内（nowUnix < belongAddTime，且 belongAddTime>0）城池归属阵营及其同盟成员（本盟）额外获得士气加成 +belongAdd.add（2000=+20 个百分点）：147/27/147/17 defenderBonusPct 在 ImperiumMoraleHelper.CalculatePct 基础上叠加；147/2 派兵记录 MoralePct 含该加成，147/24 moraleValue/troops、dispatchList.troops 与到达结算攻城值同源；敌方/非同盟成员无加成",
                duration = "belongAdd.time=" + cfg.TimeSeconds + " 秒（1800=30 分钟），由 147/17/27 city.belongAddTime 下发截止时间戳",
                belongAddTimeRule = "belongAddTime=保护期截止 Unix 秒；无归属记录/初始出生点/无主城池为 0；过期后保留原截止时间戳但不再叠加",
                kingCityRule = "轩辕皇城（nodeType=1）归属变更后无守护加成（ImperiumTabConfig[5]「皇城归属发生变化后，没有守护加成时间的阶段」）：占领时 belongAddTime=0 且不叠加归属加成",
                finalBattleRule = "赛季最后 openFinalAtkDay 天为决战阶段（ImperiumSettlementHelper.IsBattleReady），领地归属变更后无守护加成（ImperiumBaseConfig.finalBattleStrArr「[取消保护]」）：占领时 belongAddTime=0",
                stackWithMoralePrivilege = "先按 ImperiumMoraleHelper.CalculatePct（含 544 特权下限 125%）计算基础士气百分比，再由 ImperiumBelongHelper.ApplyBonus 叠加归属加成 +add；示例：基础 100%→120%，544 下限 125%→145%",
                expiry = "nowUnix >= belongAddTime 后自动失效；不改写历史记录时间戳"
            },
            clientContract = "147/17/27 imperiumCityProto.belongAddTime（proto 字段 10，客户端 ImperiumSys.parseCitySnapshot 写入 ImperialCitySnapshot.belongAddTime）；ImperiumTabConfig[2]「刚占领时，可获得防守保护期，期间本方可额外获得士气加成」、ImperiumTabConfig[5]「皇城归属发生变化后，没有守护加成时间的阶段」、ImperiumBaseConfig.finalBattleStrArr「[取消保护]：领地归属变更后，无守护加成时间阶段」；当前客户端 bundle 仅解析存储 belongAddTime 字段，未在 UI 直接渲染倒计时",
            onlineBasis = "本地 1460 配置 ImperiumBaseConfig.belongAdd={time:1800,add:2000}、ImperiumTabConfig[2]/[5]、ImperiumBaseConfig.finalBattleStrArr、imperium.proto/客户端 bundle belongAddTime 字段；未登录线上 9377 抓包核对实际数值/界面倒计时",
            notImplemented = "断路保护已由 ImperiumBreakHelper 实现（disconnectTime 实时下发/到期清空重算归属）；兵力（驻军/兵力补充）系统已由 ImperiumTroopsHelper 实现（secondRecover=7/分钟自然恢复、limitTroops+581 上限、每日24点清除超限、征兵令、147/1 lastRecoverTime）；归属加成已由本 Helper 实现（belongAddTime 已下发）"
        };
    }

    /// <summary>读取整数配置字段；允许 JSON 整数或整值浮点数，缺失/类型不符返回 false。</summary>
    private static bool TryInt(JsonElement row, string name, out int value)
    {
        value = 0;
        if (!row.TryGetProperty(name, out JsonElement element) || element.ValueKind != JsonValueKind.Number)
            return false;
        if (element.TryGetInt32(out value))
            return true;
        if (element.TryGetDouble(out double number) && double.IsFinite(number) && number >= 1 &&
            number <= int.MaxValue && Math.Abs(number - Math.Round(number)) < 1e-9)
        {
            value = (int)Math.Round(number);
            return true;
        }
        return false;
    }

    /// <summary>读取整数配置字段，缺失或类型不符时返回零。</summary>
    private static int Int(JsonElement row, string name) =>
        row.TryGetProperty(name, out JsonElement value) && value.TryGetInt32(out int result) ? result : 0;
}
