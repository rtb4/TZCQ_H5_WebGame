using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 皇图霸业 147/24 派兵记录（攻击令）：读取公共实体 ImperiumPublicInfo.Dispatches 中当前赛季、
/// 指定城池的真实已确认派兵记录，按派兵时间倒序下发 records[{attackTime,playerName,moraleValue,troops}]。
/// 客户端 ImperialSys.sendAttackOrder -> C147/24{nodeId=lastAttackNodeId}；postAttackOrder 读取 records
/// 构造 ImperialAttackOrderEntry 按 attackTime 降序存入 attackOrderMap[lastAttackNodeId]；
/// ImperialDispatchLogPanel（标题「派兵记录」）open 时主动请求并监听 postAttackOrder；
/// ImperialDispatchLogItem 显示 playerName（按是否包含「己方阵营名.」着色）、moraleValue%、troops、
/// ImperialOccupyLogItem.formatTime(attackTime)（Unix 秒）。
/// 每条派兵记录在派兵时按攻方角色生命值 vs 目标城守将生命值、ImperiumBaseConfig.attackBonus 三段与
/// 544 特权下限125% 计算士气百分比，若角色属于城池归属阵营/同盟且处于占领保护期（belongAddTime）
/// 再由 ImperiumBelongHelper 叠加归属加成 +belongAdd.add=2000（+20%）并随派兵事实持久化；147/24 的 moraleValue
/// 为该记录士气整数百分比，troops 为派出兵力按士气折算后的攻城值（旧记录 moralePct=0 按 100% 兼容）。
/// </summary>
internal static class ImperiumAttackOrderHelper
{
    /// <summary>C147/24 c2sImperiumAttackOrder(nodeId) 与 S147/24 s2cImperiumAttackOrder。</summary>
    public const int AttackOrderMessage = ImperiumTroopsHelper.AttackOrderMessage;

    /// <summary>旧记录/无士气字段时的兼容基准 100（100%）。</summary>
    public const int DefaultMoraleValue = 100;

    /// <summary>playerName 最大长度（阵营名+'.'+角色名，与公共实体/客户端显示一致）。</summary>
    public const int MaxPlayerNameLength = 160;

    /// <summary>单条记录兵力/攻城值上限（与 ImperiumPublicState.Validate 一致）。</summary>
    private const int MaxTroops = 1000000;

    /// <summary>与 ImperiumPublicState 过期保留窗口一致：到达时间后 1 天内的派兵记录仍展示。</summary>
    private const int ExpiredRetentionSeconds = 86400;

    /// <summary>校验下发记录字段合法性（时间/玩家名/士气/兵力）。</summary>
    /// <param name="attackTime">派兵时间（Unix 秒）。</param>
    /// <param name="playerName">阵营名.角色名。</param>
    /// <param name="moraleValue">士气加成百分比。</param>
    /// <param name="troops">派兵兵力/到达攻城值。</param>
    /// <returns>字段合法为 true。</returns>
    public static bool IsValidEntry(double attackTime, string? playerName, int moraleValue, int troops) =>
        double.IsFinite(attackTime) && attackTime > 0 && attackTime <= 4102444800d &&
        !string.IsNullOrWhiteSpace(playerName) && playerName.Length <= MaxPlayerNameLength &&
        moraleValue is >= 1 and <= 1000 && troops is >= 1 and <= MaxTroops;

    /// <summary>
    /// 生成客户端 ImperialDispatchLogItem.getColor 识别的玩家名：「阵营全名.角色名」（如 青龙1部.勇士3185）；
    /// 阵营名缺失或阵营编号非法时退回角色名。
    /// </summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="campId">派兵时角色所属阵营编号。</param>
    /// <param name="name">派兵记录中的角色名。</param>
    /// <returns>带阵营前缀的玩家名（截断到 160 字符）。</returns>
    public static string PlayerName(GameConfig config, int campId, string? name)
    {
        string safe = (name ?? "").Trim();
        if (safe.Length == 0)
            safe = "角色";
        string camp = campId > 0
            ? ImperiumCampHelper.CampName(config, campId, ImperiumCampHelper.ZoneId)
            : "";
        string full = camp.Length > 0 ? camp + "." + safe : safe;
        return full.Length > MaxPlayerNameLength ? full[..MaxPlayerNameLength] : full;
    }

    /// <summary>
    /// 构建 S147/24 s2cImperiumAttackOrder：仅当前赛季、指定城池、未超过到达后 1 天保留窗口的
    /// 真实已确认派兵记录，按派兵时间（CreatedAt）降序、同秒按公共实体追加顺序倒序（最新在前）；
    /// 每条 attackTime=CreatedAt（Unix 秒）、playerName=阵营名.角色名、moraleValue=100（本地生效基准）、
    /// troops=本次派兵兵力/到达攻城值（costTroops×次数）；赛季外或非法节点返回空列表。
    /// </summary>
    /// <param name="state">推进到达结算后的公共状态快照。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="nodeId">城池节点编号。</param>
    /// <param name="nowUnix">业务当前 Unix 秒（用于过期记录过滤）。</param>
    /// <returns>S147/24 响应。</returns>
    public static ImperiumProtocol.ImperiumAttackOrderResponse BuildResponse(ImperiumPublicState.State state,
        GameConfig config, int nodeId, int nowUnix)
    {
        ImperiumProtocol.ImperiumAttackOrderResponse response = new();
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null || state is null || nodeId <= 0)
            return response;
        int seasonId = season.Value.SeasonId;
        IEnumerable<(ImperiumPublicState.DispatchRecord Record, int Index)> rows = state.Dispatches
            .Select((record, index) => (Record: record, Index: index))
            .Where(item => item.Record.SeasonId == seasonId && item.Record.NodeId == nodeId &&
                item.Record.CreatedAt > 0 && item.Record.Troops > 0 &&
                item.Record.EndTime > nowUnix - ExpiredRetentionSeconds)
            .OrderByDescending(item => item.Record.CreatedAt)
            .ThenByDescending(item => item.Index);
        foreach ((ImperiumPublicState.DispatchRecord record, int _) in rows)
        {
            string playerName = PlayerName(config, record.CampId, record.Name);
            int moraleValue = ImperiumMoraleHelper.DisplayPercent(record.MoralePct);
            int attackValue = ImperiumMoraleHelper.ApplyMorale(record.Troops, record.MoralePct);
            if (!IsValidEntry(record.CreatedAt, playerName, moraleValue, attackValue))
                continue;
            response.Records.Add(new ImperiumProtocol.ImperiumAttackOrderEntry
            {
                AttackTime = record.CreatedAt,
                PlayerName = playerName,
                MoraleValue = moraleValue,
                Troops = attackValue
            });
        }
        return response;
    }

    /// <summary>只读诊断：147/24 协议契约、字段来源、排序与未实现边界。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>可序列化诊断对象。</returns>
    public static object Status(GameConfig config) => new
    {
        implemented = true,
        protocol = $"C{ImperiumBattlePassHelper.SystemId}/{AttackOrderMessage} c2sImperiumAttackOrder{{required int32 nodeId=1}} -> " +
            $"S{ImperiumBattlePassHelper.SystemId}/{AttackOrderMessage} s2cImperiumAttackOrder{{repeated imperiumAttackOrderProto records=1}}；" +
            "元素 attackTime(1) double Unix 秒、playerName(2) string、moraleValue(3) int32 百分比、troops(4) int32",
        source = "ImperiumPublicInfo.Dispatches（当前赛季、指定城池、已与角色行确认的真实派兵记录；EndTime>业务当前时间-86400 保留窗口内，含未到达与到达后1天内记录）",
        fields = new
        {
            attackTime = "record.CreatedAt（派兵时间 Unix 秒；客户端 ImperialOccupyLogItem.formatTime 按 1e3*t 显示 [月-日 时:分:秒]）",
            playerName = "ImperiumAttackOrderHelper.PlayerName = ImperiumCampHelper.CampName(record.CampId,ZoneId) + \".\" + record.Name（如 青龙1部.角色名；匹配客户端 ImperialDispatchLogItem.getColor 的「己方阵营名.」前缀判定）",
            moraleValue = "ImperiumMoraleHelper.DisplayPercent(record.MoralePct) = 派兵时按攻方角色生命值 vs 目标城守将生命值 + ImperiumBaseConfig.attackBonus 三段 + 544 特权下限125% 计算，本盟成员在占领保护期内另叠加归属加成 +belongAdd.add=2000（+20%）后的士气整数百分比（旧记录 0 按 100）",
            troops = "ImperiumMoraleHelper.ApplyMorale(record.Troops, record.MoralePct) = 派出兵力（costTroops×次数）× 士气加成/100% 四舍五入后的到达攻城值（与 147/27 dispatchList.troops、到达结算累加值同源；旧记录 0 按 100% 即派出兵力）"
        },
        ordering = "按 CreatedAt 降序、同秒按公共实体 Dispatches 追加顺序倒序（最新在前）；客户端 postAttackOrder 再按 attackTime 降序排序",
        seasonFilter = "仅返回当前赛季记录；赛季外/未知节点返回空列表",
        clientConsumers = "ImperialSys.sendAttackOrder/postAttackOrder/attackOrderMap；ImperialDispatchLogPanel.open 主动请求并监听 postAttackOrder；ImperialDispatchLogItem.dataChanged 显示 playerName 着色/moraleValue%/troops/formatTime(attackTime)",
        notImplemented = "断路保护已实现（ImperiumBreakHelper：cityBreakDelay=86400/disconnectTime/147-17/27/2/26/到期清空重算归属）、兵力（驻军/兵力补充）系统已实现（ImperiumTroopsHelper：secondRecover=7/分钟自然恢复、limitTroops+581 上限、每日24点清除超限、征兵令、147/1 lastRecoverTime；归属加成已实现：ImperiumBelongHelper 按 ImperiumBaseConfig.belongAdd={time:1800,add:2000} 在占领保护期 1800 秒内为本盟成员额外叠加 +2000（+20%）士气并随 147/2 派兵记录 MoralePct 持久化，147/24 moraleValue/troops 与 147/27 defenderBonusPct 同源；皇城/决战阶段无守护加成）；士气加成公式已实现（ImperiumMoraleHelper，moraleValue/troops 与 147/27/到达结算同源）；皇城非决战每日 24 点结算已实现（ImperiumSettlementHelper.ResolveKingCityAtDay）；联盟 147/3..7/藩王/副指挥与联盟共享攻城值累加已实现（SiegeKeyOf）；领地路线连接共享与 canAttack 连通性已实现（ImperiumMapHelper.CanAttack 接入 147/2 派兵校验，未连通 errorCode=8）"
    };
}
