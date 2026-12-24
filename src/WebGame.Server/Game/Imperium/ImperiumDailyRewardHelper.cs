using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 皇图霸业 147/12 每日占领奖励列表 + 147/13 每日占领奖励领取：
/// C147/12 c2sImperiumDailyRewardList(空) → S147/12 s2cImperiumDailyRewardList{dailyRewardList: repeated imperiumDailyRewardCityProto}；
/// 元素字段与客户端 buildDailyList 一致：nodeId(1)、canClaim(2)=0 unavailable/1 claimable/2 claimed、
/// defenderAid(3 double)=本城玩家守将 ActorId、defenderName(4)=本城玩家守将名。
/// C147/13 c2sImperiumGetDailyReward{required int32 nodeId=1}；
/// 主包无 s2cImperiumGetDailyReward 独立下行，领取成功/拒绝后重发 S147/12 刷新列表状态。
/// 客户端 ImperialFirstOccupyRewardBuilder.buildData 只展示 cityMap 中 ownerCampId&gt;0 且同阵营（
/// isSameAllianceCamp(ownerCampId)，已结盟即同阵营或同盟阵营共同占领）且配置含 dayOverlordRewards/dayVassalRewards 的城池，
/// 状态取自 dailyRewardList；ImperialDailyRewardPanel.onGetAll 对 state==1 的条目发送 C147/13(nodeId)。
/// 规则依据 HelpInfoConfig 287 第6条（成功镇守城池后全服每日可领取每日占领奖励，部分城池守将另有守将专属奖励）与
/// ImperiumBaseConfig.allianceHelpStrArr 第5条（宗主国成员领取全额每日、终占、农田奖励；藩国成员可领取 50% 的上述奖励）：
/// 可领城池=当日业务日（UTC+8）锁存快照（ImperiumPublicInfo.DailyCities，由 AdvanceImperiumSnapshotAsync 在当日首次请求、
/// 推进到达结算后生成）中归属本阵营或同盟阵营（ImperiumAllianceHelper.IsAlliedCamp，共同占领）；
/// 宗主国成员与未结盟阵营发全额 dayOverlordRewards，藩国成员（IsVassalCamp）发 dayVassalRewards（未配置时按 dayOverlord /2 向下取整回退）；
/// 若角色是该城当日锁存的玩家守将再叠加 defenderDailyReward（守将专属奖励与宗主/藩国比例无关）。
/// 每名角色每座已方/同盟占领且有每日奖励的城池每日（UTC+8 业务日，随测试时间覆盖）可领一次，
/// 领取事实持久化到角色存档 ImperiumDailyRewardDate/ImperiumDailyRewardNodes。
/// 农田奖励 147/14/15 已实现并接入同一业务日锁存快照（r176：ImperiumFarmRewardHelper.CityOwner 读 DailyCities 当日归属，不再读当前 Cities/initialCampId）；147/16 日志、147/24 派兵记录已实现；终占奖励(finalOverlord/finalVassal)发放已由 ImperiumFinalRewardHelper 实现（赛季结束惰性结算快照 + C147/1 系统邮件投递）；每日占领奖励归属与守将已按业务日首次请求锁存（r175）。
/// </summary>
internal static class ImperiumDailyRewardHelper
{
    /// <summary>C147/12 每日占领奖励列表请求与 S147/12 列表响应。</summary>
    public const int DailyRewardListMessage = 12;

    /// <summary>C147/13 每日占领奖励领取请求。</summary>
    public const int GetDailyRewardMessage = 13;

    /// <summary>领取成功错误码。</summary>
    public const int ErrorNone = 0;

    /// <summary>皇图霸业未开放、无当前赛季或角色无同赛季赛季阵营。</summary>
    public const int ErrorNotOpen = 1;

    /// <summary>nodeId 不存在于 ImperiumMapConfig 或该城未配置每日占领奖励。</summary>
    public const int ErrorInvalidNode = 2;

    /// <summary>该城当日锁存快照不属于本阵营或同盟同盟阵营（未锁存、无主或敌方归属）。</summary>
    public const int ErrorNotOwned = 3;

    /// <summary>今日（UTC+8 业务日）该城每日奖励已领取。</summary>
    public const int ErrorAlreadyClaimed = 4;

    /// <summary>校验通过但发奖提交失败（如背包已满）。</summary>
    public const int ErrorRejected = 5;

    /// <summary>客户端 ImperialRewardState：不可领取。</summary>
    public const int StateUnavailable = 0;

    /// <summary>客户端 ImperialRewardState：可领取（canClaim=1）。</summary>
    public const int StateClaimable = 1;

    /// <summary>客户端 ImperialRewardState：已领取（canClaim=2）。</summary>
    public const int StateClaimed = 2;

    /// <summary>当前业务日（UTC+8）的 YYYYMMDD 日戳；测试时间覆盖经 ImperiumBattlePassHelper.Now 生效。</summary>
    /// <returns>业务日戳。</returns>
    public static int TodayStamp()
    {
        DateTimeOffset now = ImperiumBattlePassHelper.Now();
        return checked(now.Year * 10000 + now.Month * 100 + now.Day);
    }

    /// <summary>指定赛季与业务日是否已经在公共实体锁存每日占领奖励快照。</summary>
    /// <param name="state">推进到达结算后的公共状态。</param>
    /// <param name="seasonId">赛季编号。</param>
    /// <param name="stamp">业务日戳 YYYYMMDD。</param>
    /// <returns>存在该业务日锁存条目时为 true。</returns>
    public static bool HasDailySnapshot(ImperiumPublicState.State state, int seasonId, int stamp) =>
        seasonId > 0 && stamp >= 20000101 && state.DailyCities is not null &&
        state.DailyCities.Any(value => value.SeasonId == seasonId && value.DayStamp == stamp);

    /// <summary>
    /// 在皇图霸业公共门内、已推进到达结算后，为当前赛季当日首次请求锁存每日占领/农田奖励快照：
    /// 逐座配置 dayOverlordRewards/dayVassalRewards 的城池以及全部 ImperiumFarmLinkConfig 农田关联城池记录当前归属 OwnerCampId
    /// （Cities 记录优先，否则 initialCampId）与当前玩家守将（Defenders 记录）；随后按业务日戳降序仅保留最近
    /// ImperiumPublicState.DailyRetentionDays 个业务日。当前配置下农田关联城池均属于每日奖励城池，锁存数量不变。
    /// 已存在当日条目时不做任何修改并返回 0。
    /// </summary>
    /// <param name="state">可写公共状态候选。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="seasonId">当前赛季编号。</param>
    /// <param name="stamp">业务日戳 YYYYMMDD（UTC+8）。</param>
    /// <returns>本次新增的城池锁存条目数；已锁存或无有效赛季时为 0。</returns>
    public static int EnsureDailySnapshot(ImperiumPublicState.State state, GameConfig config, int seasonId, int stamp)
    {
        if (seasonId <= 0 || stamp < 20000101)
            return 0;
        state.DailyCities ??= [];
        if (HasDailySnapshot(state, seasonId, stamp))
            return 0;
        int added = 0;
        HashSet<int> farmCities = ImperiumFarmRewardHelper.Entries(config).Select(item => item.CityId).ToHashSet();
        foreach ((int nodeId, JsonElement row) in ImperiumMapHelper.Nodes(config))
        {
            if (!HasDailyNodeReward(row) && !farmCities.Contains(nodeId))
                continue;
            ImperiumPublicState.CityRecord? city = state.Cities?.FirstOrDefault(value =>
                value.SeasonId == seasonId && value.NodeId == nodeId);
            int ownerCampId = city is not null && city.OwnerCampId > 0 ? city.OwnerCampId : Int(row, "initialCampId");
            ImperiumPublicState.DefenderRecord? defender = state.Defenders?.FirstOrDefault(value =>
                value.SeasonId == seasonId && value.NodeId == nodeId);
            state.DailyCities.Add(new ImperiumPublicState.DailyCityRecord
            {
                SeasonId = seasonId,
                DayStamp = stamp,
                NodeId = nodeId,
                OwnerCampId = ownerCampId,
                DefenderActorId = defender?.ActorId ?? 0,
                DefenderName = defender?.Name ?? ""
            });
            added++;
        }
        int[] keepDays = state.DailyCities.Select(value => value.DayStamp).Distinct()
            .OrderByDescending(day => day).Take(ImperiumPublicState.DailyRetentionDays).ToArray();
        if (keepDays.Length > 0)
        {
            HashSet<int> keep = [.. keepDays];
            state.DailyCities.RemoveAll(value => !keep.Contains(value.DayStamp));
        }
        return added;
    }

    /// <summary>读取指定赛季业务日某城锁存的玩家守将 (ActorId, Name)；无锁存或当日无守将返回 (0, "")。</summary>
    /// <param name="state">公共状态。</param>
    /// <param name="seasonId">赛季编号。</param>
    /// <param name="stamp">业务日戳。</param>
    /// <param name="nodeId">城池节点编号。</param>
    /// <returns>锁存守将编号与名称。</returns>
    public static (long ActorId, string Name) DefenderForDay(ImperiumPublicState.State state,
        int seasonId, int stamp, int nodeId)
    {
        ImperiumPublicState.DailyCityRecord? row = state.DailyCities?.FirstOrDefault(value =>
            value.SeasonId == seasonId && value.DayStamp == stamp && value.NodeId == nodeId);
        return row is null ? (0, "") : (row.DefenderActorId, row.DefenderName ?? "");
    }

    /// <summary>读取指定赛季业务日某城锁存的玩家守将角色编号（无守将返回 0）。</summary>
    /// <param name="state">公共状态。</param>
    /// <param name="seasonId">赛季编号。</param>
    /// <param name="stamp">业务日戳。</param>
    /// <param name="nodeId">城池节点编号。</param>
    /// <returns>守将角色编号。</returns>
    public static long DefenderActorIdForDay(ImperiumPublicState.State state, int seasonId, int stamp, int nodeId) =>
        DefenderForDay(state, seasonId, stamp, nodeId).ActorId;

    /// <summary>判断 nodeId 是否在 ImperiumMapConfig 中存在且配置了每日奖励（dayOverlordRewards 或 dayVassalRewards 非空，与客户端 hasDailyNodeReward 一致）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="nodeId">城池节点编号。</param>
    /// <returns>存在且配置每日奖励时为 true。</returns>
    public static bool HasDailyReward(GameConfig config, int nodeId) =>
        TryNode(config, nodeId, out JsonElement row) && HasDailyNodeReward(row);

    /// <summary>按 nodeId 在 ImperiumMapConfig 中定位配置行（与 ImperiumMapHelper.Nodes 相同，以 nodeId 字段优先、键回退）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="nodeId">城池节点编号。</param>
    /// <param name="row">配置行。</param>
    /// <returns>找到时为 true。</returns>
    private static bool TryNode(GameConfig config, int nodeId, out JsonElement row)
    {
        row = default;
        if (nodeId <= 0)
            return false;
        foreach (JsonProperty pair in config.Table("ImperiumMapConfig").EnumerateObject())
        {
            if (pair.Value.ValueKind != JsonValueKind.Object ||
                !int.TryParse(pair.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int key))
                continue;
            int rowId = Int(pair.Value, "nodeId");
            if ((rowId > 0 ? rowId : key) != nodeId)
                continue;
            row = pair.Value;
            return true;
        }
        return false;
    }

    /// <summary>客户端 hasDailyNodeReward：dayOverlordRewards 或 dayVassalRewards 任一非空。</summary>
    private static bool HasDailyNodeReward(JsonElement row)
    {
        bool overlord = row.TryGetProperty("dayOverlordRewards", out JsonElement over) &&
            over.ValueKind == JsonValueKind.Array && over.GetArrayLength() > 0;
        bool vassal = row.TryGetProperty("dayVassalRewards", out JsonElement vassalArray) &&
            vassalArray.ValueKind == JsonValueKind.Array && vassalArray.GetArrayLength() > 0;
        return overlord || vassal;
    }

    /// <summary>解析并校验一条奖励数组（必须非空数组且所有项为 RewardHelper 支持的正数奖励）。</summary>
    private static bool TryArray(JsonElement array, out RewardInfo[] rewards)
    {
        rewards = [];
        if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() == 0)
            return false;
        RewardInfo[] parsed;
        try
        {
            parsed = RewardHelper.Read(array);
        }
        catch (Exception)
        {
            return false;
        }
        if (parsed.Length == 0 || parsed.Any(reward =>
                reward.Count <= 0 || reward.Id <= 0 || reward.Type is not (0 or 1) ||
                reward.Count > (reward.Type == 1 ? int.MaxValue : BagHelper.MaximumExactInteger)))
            return false;
        rewards = parsed;
        return true;
    }

    /// <summary>
    /// 读取城池每日奖励配置：dayOverlordRewards（本阵营/宗主国全额，必须存在且合法）、可选的
    /// dayVassalRewards（藩国 50%，存在非空时必须合法；空数组/缺失时按 dayOverlord /2 回退）与可选的
    /// defenderDailyReward（守将专属，存在非空时必须合法；空数组/缺失视为无守将奖励）。
    /// </summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="nodeId">城池节点编号。</param>
    /// <param name="overlord">dayOverlordRewards 解析结果。</param>
    /// <param name="vassal">dayVassalRewards 解析结果（可能为空数组）。</param>
    /// <param name="defender">defenderDailyReward 解析结果（可能为空数组）。</param>
    /// <returns>配置存在且奖励合法时为 true。</returns>
    private static bool TryRewards(GameConfig config, int nodeId, out RewardInfo[] overlord,
        out RewardInfo[] vassal, out RewardInfo[] defender)
    {
        overlord = [];
        vassal = [];
        defender = [];
        if (!TryNode(config, nodeId, out JsonElement row) || !HasDailyNodeReward(row))
            return false;
        if (!row.TryGetProperty("dayOverlordRewards", out JsonElement overArray) ||
            !TryArray(overArray, out overlord))
            return false;
        if (row.TryGetProperty("dayVassalRewards", out JsonElement vassalArray) &&
            vassalArray.ValueKind == JsonValueKind.Array && vassalArray.GetArrayLength() > 0 &&
            !TryArray(vassalArray, out vassal))
            return false;
        if (row.TryGetProperty("defenderDailyReward", out JsonElement defenderArray) &&
            defenderArray.ValueKind == JsonValueKind.Array && defenderArray.GetArrayLength() > 0 &&
            !TryArray(defenderArray, out defender))
            return false;
        return true;
    }

    /// <summary>合并相同 (Type, Id) 的奖励并校验合计不超过奖励类型上限，保持首次出现顺序。</summary>
    private static RewardInfo[] Merge(RewardInfo[] overlord, RewardInfo[] defender)
    {
        List<(int Type, int Id, long Count)> merged = [];
        foreach (RewardInfo reward in overlord.Concat(defender))
        {
            int index = merged.FindIndex(item => item.Type == reward.Type && item.Id == reward.Id);
            if (index < 0)
            {
                merged.Add((reward.Type, reward.Id, reward.Count));
                continue;
            }
            (int type, int id, long count) = merged[index];
            long next = checked(count + reward.Count);
            if (next > (type == 1 ? int.MaxValue : BagHelper.MaximumExactInteger))
                throw new GameplayException("皇图霸业每日占领奖励数量超出上限。");
            merged[index] = (type, id, next);
        }
        return merged.Select(item => new RewardInfo(item.Type, item.Id, item.Count)).ToArray();
    }

    /// <summary>读取角色最近领取的业务日戳。</summary>
    public static int ReadDate(RoleInfo role) => role.Game.ImperiumDailyRewardDate;

    /// <summary>读取角色最近领取日的已领取城池节点列表（无效空引用按空表处理）。</summary>
    public static IReadOnlyList<int> ReadNodes(RoleInfo role) =>
        role.Game.ImperiumDailyRewardNodes ?? [];

    /// <summary>判断给定业务日是否已领取该城每日奖励。</summary>
    private static bool IsClaimed(RoleInfo role, int stamp, int nodeId) =>
        ReadDate(role) == stamp && ReadNodes(role).Contains(nodeId);

    /// <summary>
    /// 当前赛季指定业务日锁存快照中归属本阵营或同盟阵营且配置每日奖励的城池（按 nodeId 升序）：
    /// 仅取 ImperiumPublicInfo.DailyCities 当日锁存条目的 OwnerCampId 与 campId 比较（或 ImperiumAllianceHelper.IsAlliedCamp
    /// 判定同盟双方共同占领均可领，与客户端 buildData 的 isSameAllianceCamp(ownerCampId) 一致），
    /// 不读取白天变化后的当前归属或当前守将。
    /// </summary>
    /// <param name="state">推进到达结算后的公共状态快照。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="seasonId">当前赛季编号。</param>
    /// <param name="stamp">业务日戳 YYYYMMDD。</param>
    /// <param name="campId">角色赛季阵营 1..16。</param>
    /// <returns>本阵营/同盟当日锁存已占领且有每日奖励的城池节点列表。</returns>
    private static List<(int NodeId, JsonElement Row)> OwnedNodes(ImperiumPublicState.State state,
        GameConfig config, int seasonId, int stamp, int campId)
    {
        List<(int NodeId, JsonElement Row)> result = [];
        if (seasonId <= 0 || campId <= 0 || state.DailyCities is null)
            return result;
        foreach (ImperiumPublicState.DailyCityRecord snapshot in state.DailyCities
                     .Where(value => value.SeasonId == seasonId && value.DayStamp == stamp && value.OwnerCampId > 0)
                     .OrderBy(value => value.NodeId))
        {
            if (!TryNode(config, snapshot.NodeId, out JsonElement row) || !HasDailyNodeReward(row))
                continue;
            int ownerCampId = snapshot.OwnerCampId;
            if (ownerCampId == campId ||
                ImperiumAllianceHelper.IsAlliedCamp(state.Alliances, seasonId, ownerCampId, campId))
                result.Add((snapshot.NodeId, row));
        }
        return result;
    }

    /// <summary>
    /// 构建 S147/12 s2cImperiumDailyRewardList：赛季进行中且角色有同赛季阵营时，逐座下发本阵营当前赛季
    /// 已占领且配置每日奖励的城池条目（canClaim=今日已领?2:1），并携带该城当前玩家守将 defenderAid/defenderName；
    /// 赛季外、无阵营或未占领任何有奖励城池时返回空列表（客户端回退默认不可领取列表）。
    /// </summary>
    /// <param name="role">权威角色快照。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="state">推进到达结算后的公共状态快照。</param>
    /// <returns>S147/12 响应消息。</returns>
    public static ImperiumProtocol.ImperiumDailyRewardListResponse BuildList(RoleInfo role, GameConfig config,
        ImperiumPublicState.State state)
    {
        ImperiumProtocol.ImperiumDailyRewardListResponse response = new();
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null)
            return response;
        (int campSeason, int _, int campId) = ImperiumCampHelper.Read(role, config);
        if (campSeason != season.Value.SeasonId || campId <= 0)
            return response;
        int stamp = TodayStamp();
        foreach ((int nodeId, _) in OwnedNodes(state, config, season.Value.SeasonId, stamp, campId))
        {
            (long defenderAid, string defenderName) = DefenderForDay(state, season.Value.SeasonId, stamp, nodeId);
            response.DailyRewardList.Add(new ImperiumProtocol.ImperiumDailyRewardCity
            {
                NodeId = nodeId,
                CanClaim = IsClaimed(role, stamp, nodeId) ? StateClaimed : StateClaimable,
                DefenderAid = defenderAid,
                DefenderName = defenderName
            });
        }
        return response;
    }

    /// <summary>只读校验领取请求，返回 Error* 错误码（0 通过），不修改角色状态。</summary>
    /// <param name="role">权威角色或候选角色。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="state">推进到达结算后的公共状态快照。</param>
    /// <param name="nodeId">客户端请求的城池节点编号。</param>
    /// <returns>ErrorNone 或对应错误码。</returns>
    public static int ErrorCode(RoleInfo role, GameConfig config, ImperiumPublicState.State state, int nodeId)
    {
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (!role.Game.OpenSystems.Contains(ImperiumBattlePassHelper.SystemId) || season is null)
            return ErrorNotOpen;
        (int campSeason, int _, int campId) = ImperiumCampHelper.Read(role, config);
        if (campSeason != season.Value.SeasonId || campId <= 0)
            return ErrorNotOpen;
        if (!TryRewards(config, nodeId, out _, out _, out _))
            return ErrorInvalidNode;
        int stamp = TodayStamp();
        if (IsClaimed(role, stamp, nodeId))
            return ErrorAlreadyClaimed;
        List<(int NodeId, JsonElement Row)> owned = OwnedNodes(state, config, season.Value.SeasonId, stamp, campId);
        if (!owned.Any(item => item.NodeId == nodeId))
            return ErrorNotOwned;
        return ErrorNone;
    }

    /// <summary>
    /// 领取指定城池今日每日占领奖励：要求皇图霸业开放且当前赛季进行中、角色有同赛季阵营、
    /// 该城配置每日奖励、当前赛季归属本阵营或同盟阵营且今日未领取；
    /// 宗主国成员/未结盟阵营发放全额 dayOverlordRewards，藩国成员（IsVassalCamp）发放 dayVassalRewards
    /// （未配置时按 dayOverlord /2 向下取整回退）；若角色为该城当前玩家守将再叠加 defenderDailyReward
    /// （相同道具合并数量），并写角色每日领取事实。
    /// </summary>
    /// <param name="role">独立候选角色。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="state">推进到达结算后的公共状态快照。</param>
    /// <param name="nodeId">城池节点编号。</param>
    public static void Claim(RoleInfo role, GameConfig config, ImperiumPublicState.State state, int nodeId)
    {
        ImperiumBattlePassHelper.RequireOpen(role, config);
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null)
            throw new GameplayException("皇图霸业尚未开放或当前没有进行中的赛季。");
        (int campSeason, int _, int campId) = ImperiumCampHelper.Read(role, config);
        if (campSeason != season.Value.SeasonId || campId <= 0)
            throw new GameplayException("当前角色尚未分配皇图霸业赛季阵营。");
        if (!TryRewards(config, nodeId, out RewardInfo[] overlord, out RewardInfo[] vassal,
                out RewardInfo[] defenderRewards))
            throw new GameplayException("城池每日占领奖励不存在或配置无效。");
        int stamp = TodayStamp();
        if (IsClaimed(role, stamp, nodeId))
            throw new GameplayException("该城池今日每日占领奖励已领取。");
        List<(int NodeId, JsonElement Row)> owned = OwnedNodes(state, config, season.Value.SeasonId, stamp, campId);
        if (!owned.Any(item => item.NodeId == nodeId))
            throw new GameplayException("本阵营或同盟当日锁存未占领该城池，无法领取每日占领奖励。");
        bool isVassal = ImperiumAllianceHelper.IsVassalCamp(state.Alliances, season.Value.SeasonId, campId);
        RewardInfo[] baseRewards = isVassal
            ? ImperiumAllianceHelper.VassalRewards(overlord, vassal) : overlord;
        (long defenderActorId, _) = DefenderForDay(state, season.Value.SeasonId, stamp, nodeId);
        RewardInfo[] rewards = defenderActorId != 0 && defenderActorId == role.ActorId
            ? Merge(baseRewards, defenderRewards) : baseRewards;
        RewardHelper.Apply(role, config, rewards);
        if (role.Game.ImperiumDailyRewardDate != stamp || role.Game.ImperiumDailyRewardNodes is null)
        {
            role.Game.ImperiumDailyRewardDate = stamp;
            role.Game.ImperiumDailyRewardNodes = [];
        }
        if (!role.Game.ImperiumDailyRewardNodes.Contains(nodeId))
            role.Game.ImperiumDailyRewardNodes.Add(nodeId);
    }

    /// <summary>
    /// 保存前校验角色每日占领奖励领取事实：日戳为 0 或合法 YYYYMMDD；日戳为 0 时列表必须为空；
    /// 列表非空、节点数不超过配置上限、节点不重复且每个节点存在于 ImperiumMapConfig 并配置每日奖励。
    /// </summary>
    /// <param name="role">待保存或加载后的角色。</param>
    /// <param name="config">固定客户端配置。</param>
    public static void Validate(RoleInfo role, GameConfig config)
    {
        int date = role.Game.ImperiumDailyRewardDate;
        List<int>? nodes = role.Game.ImperiumDailyRewardNodes;
        if (date != 0 && (date < 20000101 || date > 99991231))
            throw new InvalidDataException("皇图霸业每日占领奖励领取日期无效。");
        if (nodes is null || nodes.Count > 200)
            throw new InvalidDataException("皇图霸业每日占领奖励领取城池列表无效。");
        if (date == 0 && nodes.Count > 0)
            throw new InvalidDataException("皇图霸业每日占领奖励领取日期与城池列表不一致。");
        if (nodes.Any(nodeId => !HasDailyReward(config, nodeId)) || nodes.Distinct().Count() != nodes.Count)
            throw new InvalidDataException("皇图霸业每日占领奖励领取城池包含配置外或重复节点。");
    }

    /// <summary>只读诊断：147/12/13 协议、错误码、奖励规则与依据，不修改角色状态。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>可序列化诊断对象。</returns>
    public static object Status(GameConfig config)
    {
        int dailyNodes = 0, defenderNodes = 0;
        foreach ((int nodeId, _) in ImperiumMapHelper.Nodes(config))
        {
            if (!HasDailyReward(config, nodeId))
                continue;
            dailyNodes++;
            if (TryRewards(config, nodeId, out _, out _, out RewardInfo[] defender) && defender.Length > 0)
                defenderNodes++;
        }
        return new
        {
            implemented = true,
            protocol = new
            {
                listRequest = $"C{ImperiumBattlePassHelper.SystemId}/{DailyRewardListMessage} c2sImperiumDailyRewardList(empty)",
                listResponse = $"S{ImperiumBattlePassHelper.SystemId}/{DailyRewardListMessage} s2cImperiumDailyRewardList{{dailyRewardList: repeated imperiumDailyRewardCityProto{{nodeId(1),canClaim(2:0/1/2),defenderAid(3 double),defenderName(4)}}}}",
                claimRequest = $"C{ImperiumBattlePassHelper.SystemId}/{GetDailyRewardMessage} c2sImperiumGetDailyReward{{required int32 nodeId=1}}",
                claimFeedback = "主包无 s2cImperiumGetDailyReward 独立下行；领取成功/拒绝后服务端重发 S147/12 刷新 dailyRewardList 状态"
            },
            errorCodes = new
            {
                success = ErrorNone,
                notOpen = ErrorNotOpen,
                invalidNode = ErrorInvalidNode,
                notOwned = ErrorNotOwned,
                alreadyClaimed = ErrorAlreadyClaimed,
                rejected = ErrorRejected
            },
            rewardRule = "本阵营或同盟阵营（ImperiumAllianceHelper.IsAlliedCamp：未结盟 campId==ownerCampId，已结盟宗主国+藩国共同占领）当日业务日锁存已占领且配置 dayOverlordRewards/dayVassalRewards 的城池，全阵营成员每日可领（依据 ImperiumTabConfig[2]「每日0点结算后，可领取以下奖励：…根据本联盟每日占领的城池…部分城池的守将可额外领取守将奖励」、ImperiumBaseConfig.allianceHelpStrArr 第5条与 HelpInfoConfig 287 第6条）：宗主国成员与未结盟阵营发放全额 dayOverlordRewards，藩国成员（IsVassalCamp）发放 dayVassalRewards（未配置时按 dayOverlord /2 向下取整回退）；该城当日锁存玩家守将本人额外叠加 defenderDailyReward（相同道具合并数量）",
            snapshotRule = "每日占领奖励按 UTC+8 业务日锁存：AdvanceImperiumSnapshotAsync 在当日首次皇图霸业请求时（先行推进已到期派兵到达结算/终占结算）为全部配置每日奖励城池与全部农田关联城池写入 ImperiumPublicInfo.DailyCities（SeasonId/DayStamp/NodeId/OwnerCampId/DefenderActorId/DefenderName），仅在尚无当日条目时生成并公共门内保存；保留最近 7 个业务日；147/12 列表与 147/13 领取只读当日锁存快照，白天归属/守将变化不影响当日奖励，下一业务日首次请求重新锁存；147/14/15 农田奖励已接入同一当日锁存快照（r176：农场关联城池读 DailyCities 当日 OwnerCampId，不再读当前 Cities/initialCampId；当前 8 座农田关联城池均在 93 座每日奖励城池内，锁存行数不变）",
            claimStateRule = "角色存档 ImperiumDailyRewardDate（UTC+8 业务日 YYYYMMDD，随测试时间覆盖）+ ImperiumDailyRewardNodes（该日已领取城池 nodeId 列表）；每城每日一次，跨业务日自然重置；canClaim=2 已领、1 可领、0 不可领",
            configStats = new { dailyRewardNodes = dailyNodes, defenderRewardNodes = defenderNodes },
            onlineBasis = "固定主包 proto s2cImperiumDailyRewardList(15434917)/imperiumDailyRewardCityProto(14962617,14963144)/c2sImperiumGetDailyReward(15436062)/c2sImperiumDailyRewardList(14807677 路由 12/13)；客户端 ImperialSys.sendDailyRewardList/postDailyRewardList/buildDefaultNodeRewardList/hasDailyNodeReward/sendGetDailyReward、ImperialRewardEntry.buildDailyList、ImperialFirstOccupyRewardBuilder.buildData、ImperialDailyRewardPanel/ImperialDailyRewardItem/ImperialRedPoint.postDailyOccupy；HelpInfoConfig 287；ImperiumBaseConfig.allianceHelpStrArr；ImperiumMapConfig dayOverlordRewards/dayVassalRewards/defenderDailyReward",
            notImplemented = "每日占领奖励归属与守将已按 UTC+8 业务日首次皇图霸业请求在公共门内锁存（ImperiumPublicInfo.DailyCities，先推进已到期派兵到达结算再生成，保留最近 7 个业务日；147/12/13 读取锁存快照，白天归属/守将变化不影响当日奖励，次日重新锁存）；147/14/15 农田奖励已由 ImperiumFarmRewardHelper 实现并接入同一 UTC+8 业务日锁存快照（r176：农场关联城池读 DailyCities 当日 OwnerCampId，不再读当前 Cities/initialCampId；当前 93 座每日奖励城池已含全部 8 座农田关联城池，锁存行数不变）、147/16 真实日志已由 ImperiumZoneLogHelper 实现、147/24 真实派兵记录已由 ImperiumAttackOrderHelper 实现；联盟 147/3..6/9 与藩王/副指挥、联盟共享攻城值累加、同盟共同占领城池与藩国 50% 每日/农田奖励已实现；终占奖励(finalOverlord/finalVassal)发放已实现（ImperiumFinalRewardHelper 赛季结束惰性结算 FinalSettles/FinalRewards 快照 + C147/1 幂等系统邮件投递）；皇城个人归属 finalMaxTroops 已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalPersonalRewards，C147/1 幂等邮件投递）/天下共主 finalKing=887 与 txgzRewards 已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalUltimateRewards，C147/1 幂等邮件投递）/赛季排名奖励已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalRankRewards，C147/1 幂等邮件投递）；锁存为惰性生成（非独立 0 点定时任务），未登录线上 9377 抓包核对原服 147/12、13、14、15 锁存时序"
        };
    }

    /// <summary>读取整数配置字段，缺失或类型不符时返回零。</summary>
    private static int Int(JsonElement row, string name) =>
        row.TryGetProperty(name, out JsonElement value) && value.TryGetInt32(out int result) ? result : 0;
}
