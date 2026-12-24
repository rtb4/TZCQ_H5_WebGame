using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 皇图霸业赛季阵营分配（S147/1 field5 zoneId、field6 campId）：
/// 线上主包确认 147 C2S 路由表没有选择/申请阵营协议，阵营与赛区由服务端权威下发；
/// ImperialSys.postBaseInfo 将 S147/1 的 zoneId/campId 写入客户端，isServerOpenNotCheckTime 要求
/// lastState==1 &amp;&amp; campId &amp;&amp; zoneId &amp;&amp; serverReady，ImperialEnterRule.checkShowIcon 要求 lastState==1 且 campId&amp;&amp;zoneId，
/// canAttack 要求目标可占领且 campId&gt;0：目标无主/己方/同盟直接允许，否则须存在己方/同盟/无主节点与目标存在地图连线；
/// 和平城 exclusiveCampId 需等于 campId；服务端 147/2 派兵校验由 ImperiumMapHelper.CanAttack 同源复刻（未连通 errorCode=8）。
/// 本地单区服以 ServerSettings.ServerId 为赛区编号（zoneId），赛季内按 ActorId 轮转 1..campCount 分配阵营并持久化到
/// 角色存档 ImperiumCamp；赛季外只读返回 0/0，不创建虚构阵营。
/// </summary>
internal static class ImperiumCampHelper
{
    /// <summary>赛区编号默认值（与 ServerSettings.ServerId 默认 1 一致）。</summary>
    public const int DefaultZoneId = 1;

    /// <summary>ImperiumBaseConfig.campName 缺失时的固定阵营数量（1460 为 16 个）。</summary>
    public const int DefaultCampCount = 16;

    /// <summary>当前本地服务端赛区编号；NetworkEngine 构造时以 ServerSettings.ServerId 初始化。</summary>
    private static int zoneId = DefaultZoneId;

    /// <summary>记录本地区服编号作为单服赛区编号（客户端显示为 campName 的 %d 赛区号）。</summary>
    /// <param name="serverId">配置中的区服编号。</param>
    public static void Initialize(int serverId)
    {
        if (serverId <= 0)
            throw new ArgumentOutOfRangeException(nameof(serverId));
        zoneId = serverId;
    }

    /// <summary>当前赛区编号（S147/1 zoneId）。</summary>
    public static int ZoneId => zoneId > 0 ? zoneId : DefaultZoneId;

    /// <summary>读取 ImperiumBaseConfig.campName 的合法阵营数量（1460 固定 16）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>阵营数量。</returns>
    public static int CampCount(GameConfig config)
    {
        if (!config.Table("ImperiumBaseConfig").TryGetProperty("campName", out JsonElement names) ||
            names.ValueKind != JsonValueKind.Array)
            return DefaultCampCount;
        int count = names.GetArrayLength();
        return count is >= 1 and <= DefaultCampCount ? count : DefaultCampCount;
    }

    /// <summary>
    /// 服务端权威阵营分配：按角色 ActorId 从 1 起稳定轮转 1..CampCount，令同赛区各阵营人数均衡，
    /// 并对应 ImperiumMapConfig 出生点 1801..1816 的 initialCampId/exclusiveCampId 1..16。
    /// </summary>
    /// <param name="actorId">角色持久编号（从 1 开始）。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>阵营编号 1..CampCount。</returns>
    public static int AssignedCampId(long actorId, GameConfig config)
    {
        int count = CampCount(config);
        long index = Math.Max(1, actorId) - 1;
        return checked((int)(index % count)) + 1;
    }

    /// <summary>按 ImperiumBaseConfig.campName 与赛区编号生成客户端一致的阵营名（如 青龙1部）。</summary>
    /// <param name="config">固定客户端配置。</param><param name="campId">阵营编号。</param><param name="zone">赛区编号。</param>
    /// <returns>阵营名；无效时为空字符串。</returns>
    public static string CampName(GameConfig config, int campId, int zone)
    {
        if (campId <= 0)
            return "";
        JsonElement row = config.Table("ImperiumBaseConfig");
        if (!row.TryGetProperty("campName", out JsonElement names) || names.ValueKind != JsonValueKind.Array ||
            campId > names.GetArrayLength())
            return "";
        string? template = names[campId - 1].GetString();
        return string.IsNullOrEmpty(template) ? "" :
            template.Replace("%d", Math.Max(1, zone).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    /// <summary>
    /// 取得当前赛季阵营分配：赛季切换时按新赛季重新写入 SeasonId/ZoneId/CampId（同 ActorId 阵营值稳定）；
    /// 赛季外保留旧记录不重置、也不创建虚构阵营，由 Read 只读返回 0/0。
    /// </summary>
    /// <param name="role">候选角色。</param><param name="config">固定客户端配置。</param>
    /// <returns>角色存档中的阵营状态。</returns>
    public static ImperiumCampStateInfo Ensure(RoleInfo role, GameConfig config)
    {
        ImperiumCampStateInfo state = role.Game.ImperiumCamp ??= new ImperiumCampStateInfo();
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null)
            return state;
        int assignedZone = ZoneId;
        int assignedCamp = AssignedCampId(role.ActorId, config);
        if (state.SeasonId != season.Value.SeasonId || state.ZoneId != assignedZone || state.CampId != assignedCamp)
        {
            state = role.Game.ImperiumCamp = new ImperiumCampStateInfo
            {
                SeasonId = season.Value.SeasonId,
                ZoneId = assignedZone,
                CampId = assignedCamp
            };
        }
        return state;
    }

    /// <summary>
    /// 只读返回当前赛季下发给客户端的阵营：赛季外返回 (0,0,0)；赛季内优先读取已保存的当前赛季记录，
    /// 尚未保存时按同一权威规则返回分配值（登录初始化会经 Ensure 写入存档）。
    /// </summary>
    /// <param name="role">当前角色或权威快照。</param><param name="config">固定客户端配置。</param>
    /// <returns>赛季编号、赛区编号（zoneId）与阵营编号（campId）。</returns>
    public static (int SeasonId, int ZoneId, int CampId) Read(RoleInfo role, GameConfig config)
    {
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null)
            return (0, 0, 0);
        ImperiumCampStateInfo? state = role.Game.ImperiumCamp;
        if (state is not null && state.SeasonId == season.Value.SeasonId && state.ZoneId > 0 &&
            state.CampId is >= 1 and <= DefaultCampCount)
            return (state.SeasonId, state.ZoneId, state.CampId);
        return (season.Value.SeasonId, ZoneId, AssignedCampId(role.ActorId, config));
    }

    /// <summary>只读读取存档原始阵营字段（不做赛季过滤），供提交通知比较前后变化以触发 S147/1。</summary>
    /// <param name="role">角色快照。</param>
    /// <returns>存档中的赛季编号、赛区编号与阵营编号。</returns>
    public static (int SeasonId, int ZoneId, int CampId) ReadStored(RoleInfo role)
    {
        ImperiumCampStateInfo? state = role.Game.ImperiumCamp;
        return state is null ? (0, 0, 0) : (state.SeasonId, state.ZoneId, state.CampId);
    }

    /// <summary>保存与加载时校验阵营存档：范围合法、非零阵营必须与角色 ActorId 的权威分配一致。</summary>
    /// <param name="role">待保存或读取的角色。</param><param name="config">固定客户端配置。</param>
    public static void Validate(RoleInfo role, GameConfig config)
    {
        ImperiumCampStateInfo state = role.Game.ImperiumCamp
            ?? throw new InvalidDataException("皇图霸业阵营存档状态缺失。");
        state.Validate();
        if (state.CampId == 0)
            return;
        if (state.CampId > CampCount(config) || state.CampId != AssignedCampId(role.ActorId, config))
            throw new InvalidDataException("皇图霸业阵营存档与角色分配不一致。");
    }

    /// <summary>只读诊断：赛区/阵营数量、权威分配规则与线上协议依据，不修改角色状态。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>可序列化诊断对象。</returns>
    public static object Status(GameConfig config)
    {
        int count = CampCount(config);
        int zone = ZoneId;
        return new
        {
            implemented = true,
            serverAssignment = true,
            clientSelectProtocol = false,
            zoneId = zone,
            zoneIdSource = "ServerSettings.ServerId（本地单区服作为赛区编号，客户端 getCampName(campId,zoneId) 将 campName[%d] 显示为赛区号）",
            campCount = count,
            campIds = Enumerable.Range(1, count).ToArray(),
            assignmentRule = "赛季内由服务端权威分配：campId=(ActorId-1)%campCount+1（ActorId 从 1 起轮转 1..16，对应 ImperiumMapConfig 出生点 1801..1816 initialCampId/exclusiveCampId 1..16），zoneId=ServerId；结果写入角色存档 ImperiumCamp{SeasonId,ZoneId,CampId} 并随 S147/1 field5 zoneId、field6 campId 下发；赛季切换更新 SeasonId，赛季外只读返回 0/0 不创建虚构阵营",
            onlineBasis = "主包 ImperialSys: regPb(1, postBaseInfo) 写入 zoneId/campId；147 C2S 路由表无选择阵营协议；isServerOpenNotCheckTime 要求 lastState==1&&campId&&zoneId&&serverReady；ImperialEnterRule.checkShowIcon 在 lastState==1 时要求 campId&&zoneId；canAttack 要求 campId>0 且己方阵营（或同盟）占据城池与目标存在 ImperiumMapLinkConfig 连线；和平城专属 exclusiveCampId 须等于 campId",
            camps = Enumerable.Range(1, count).Select(id => new
            {
                campId = id,
                name = CampName(config, id, zone)
            }).ToArray()
        };
    }
}
