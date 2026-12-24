using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 皇图霸业 147/14 农田奖励列表 + 147/15 农田奖励领取：
/// C147/14 c2sImperiumFarmRewardList(空) → S147/14 s2cImperiumFarmRewardList{farmRewardList: repeated imperiumFarmRewardProto}；
/// 元素字段与客户端 postFarmRewardList 一致：farmRewardCode(1)=farmId*10000+cityId、canClaim(2)=0 unavailable/1 claimable/2 claimed。
/// C147/15 c2sImperiumGetFarmReward{required int32 farmRewardCode=1}；
/// 主包无 s2cImperiumGetFarmReward 独立下行，领取成功/拒绝后重发 S147/14 刷新列表状态。
/// 客户端 ImperialFarmRewardEntry：farmId=farmRewardCode/10000（ImperiumMapConfig nodeType=10 农田 1901..1904）、
/// cityId=farmRewardCode%10000；ImperialFarmRewardBuilder.buildData 仅展示 farmRewardList 中 cityMap[cityId].ownerCampId&gt;0 且
/// isSameAllianceCamp(ownerCampId)（未结盟即 ownerCampId==campId，已结盟含同盟阵营共同占领城池）且 ImperiumFarmLinkConfig[farmId][cityId] 存在的条目；
/// ImperialFarmlandRewardPanel.onGetAll 对 claimable 条目发送 C147/15(farmRewardCode)；
/// ImperialFarmlandInfoWin.isVassal/getRewards 以 selfAllianceCode+campId 判定藩国成员展示 dayVassal，否则 dayOverlord；
/// ImperiumBaseConfig.allianceHelpStrArr 第5条：宗主国成员领取全额每日、终占、农田奖励，藩国成员可领取 50% 的上述奖励：
/// 服务端按 ImperiumAllianceHelper.IsVassalCamp 实发 dayVassal（未配置时按 dayOverlord /2 向下取整回退），宗主国/未结盟实发 dayOverlord。
/// 归属与 147/12/13 每日占领奖励共用 ImperiumPublicInfo.DailyCities 业务日锁存快照（r176）：仅读当日 (SeasonId,DayStamp,CityId)
/// 锁存的 OwnerCampId，不再读取当前 Cities/initialCampId；白天归属变化不影响当日列表/领取，下一业务日首次 147 请求重新锁存。
/// 每名角色每个 (farmId,cityId) 每业务日（UTC+8 YYYYMMDD，随测试时间覆盖）可领一次，领取事实持久化到角色存档
/// ImperiumFarmRewardDate/ImperiumFarmRewardCodes。
/// </summary>
internal static class ImperiumFarmRewardHelper
{
    /// <summary>C147/14 农田奖励列表请求与 S147/14 列表响应。</summary>
    public const int FarmRewardListMessage = 14;

    /// <summary>C147/15 农田奖励领取请求。</summary>
    public const int GetFarmRewardMessage = 15;

    /// <summary>farmRewardCode 中农田编号的缩放倍数（客户端 ImperialFarmRewardEntry：Math.floor(code/1e4)、code%1e4）。</summary>
    public const int FarmIdScale = 10000;

    /// <summary>领取成功错误码。</summary>
    public const int ErrorNone = 0;

    /// <summary>皇图霸业未开放、无当前赛季或角色无同赛季赛季阵营。</summary>
    public const int ErrorNotOpen = 1;

    /// <summary>farmRewardCode 不存在于 ImperiumFarmLinkConfig，或该条农田配置奖励非法。</summary>
    public const int ErrorInvalidCode = 2;

    /// <summary>该农田关联城池当日业务日锁存快照不属于本阵营或同盟阵营（未锁存、无主或敌方归属）。</summary>
    public const int ErrorNotOwned = 3;

    /// <summary>今日（UTC+8 业务日）该农田奖励已领取。</summary>
    public const int ErrorAlreadyClaimed = 4;

    /// <summary>校验通过但发奖提交失败（如背包已满）。</summary>
    public const int ErrorRejected = 5;

    /// <summary>客户端 ImperialRewardState：不可领取。</summary>
    public const int StateUnavailable = 0;

    /// <summary>客户端 ImperialRewardState：可领取（canClaim=1）。</summary>
    public const int StateClaimable = 1;

    /// <summary>客户端 ImperialRewardState：已领取（canClaim=2）。</summary>
    public const int StateClaimed = 2;

    /// <summary>按客户端规则编码农田奖励条目编号：farmId*10000+cityId。</summary>
    /// <param name="farmId">农田配置编号（1901..1904）。</param>
    /// <param name="cityId">农田关联领地城池节点编号。</param>
    /// <returns>客户端 farmRewardCode。</returns>
    public static int Encode(int farmId, int cityId) => checked(farmId * FarmIdScale + cityId);

    /// <summary>按客户端规则拆分 farmRewardCode：farmId=code/10000、cityId=code%10000，均为正数才有效。</summary>
    /// <param name="code">客户端 farmRewardCode。</param>
    /// <param name="farmId">农田配置编号。</param>
    /// <param name="cityId">农田关联领地城池节点编号。</param>
    /// <returns>编号合法时为 true。</returns>
    public static bool TryDecode(int code, out int farmId, out int cityId)
    {
        farmId = code / FarmIdScale;
        cityId = code % FarmIdScale;
        return code > 0 && farmId > 0 && cityId > 0;
    }

    /// <summary>解析并校验一条奖励数组（必须非空数组且所有项为 RewardHelper 支持的正数奖励）。</summary>
    /// <param name="array">奖励 JSON 数组。</param>
    /// <param name="rewards">解析后的奖励列表。</param>
    /// <returns>合法时为 true。</returns>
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
    /// 读取并校验一条农田配置 ImperiumFarmLinkConfig[farmId][cityId]：
    /// dayOverlord（本阵营/宗主国成员全额，必须存在且合法）与 dayVassal（藩国 50% 奖励，存在非空时必须合法）。
    /// </summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="farmId">农田编号（如 1901）。</param>
    /// <param name="cityId">农田关联城池编号（如 1101）。</param>
    /// <param name="overlord">dayOverlord 解析结果。</param>
    /// <param name="vassal">dayVassal 解析结果（可能为空数组）。</param>
    /// <returns>配置存在且合法时为 true。</returns>
    private static bool TryFarmConfig(GameConfig config, int farmId, int cityId, out RewardInfo[] overlord,
        out RewardInfo[] vassal)
    {
        overlord = [];
        vassal = [];
        if (farmId <= 0 || cityId <= 0)
            return false;
        JsonElement table = config.Table("ImperiumFarmLinkConfig");
        if (!table.TryGetProperty(farmId.ToString(CultureInfo.InvariantCulture), out JsonElement cities) ||
            cities.ValueKind != JsonValueKind.Object ||
            !cities.TryGetProperty(cityId.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object)
            return false;
        if (!row.TryGetProperty("dayOverlord", out JsonElement overlordArray) ||
            !TryArray(overlordArray, out overlord))
            return false;
        if (row.TryGetProperty("dayVassal", out JsonElement vassalArray) &&
            vassalArray.ValueKind == JsonValueKind.Array && vassalArray.GetArrayLength() > 0 &&
            !TryArray(vassalArray, out vassal))
            return false;
        if (Int(row, "farmId") is int configuredFarm && configuredFarm > 0 && configuredFarm != farmId)
            return false;
        if (Int(row, "cityId") is int configuredCity && configuredCity > 0 && configuredCity != cityId)
            return false;
        return true;
    }

    /// <summary>
    /// 枚举 ImperiumFarmLinkConfig 全部合法农田条目（按 farmId、cityId 升序）：
    /// 每个条目必须同时指向 ImperiumMapConfig 中存在的城市节点，且 dayOverlord 奖励合法。
    /// </summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>(farmId, cityId) 条目列表。</returns>
    public static List<(int FarmId, int CityId)> Entries(GameConfig config)
    {
        List<(int FarmId, int CityId)> result = [];
        foreach (JsonProperty farmPair in config.Table("ImperiumFarmLinkConfig").EnumerateObject())
        {
            if (farmPair.Value.ValueKind != JsonValueKind.Object ||
                !int.TryParse(farmPair.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int farmKey) ||
                farmKey <= 0)
                continue;
            foreach (JsonProperty cityPair in farmPair.Value.EnumerateObject())
            {
                if (cityPair.Value.ValueKind != JsonValueKind.Object ||
                    !int.TryParse(cityPair.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int cityKey) ||
                    cityKey <= 0)
                    continue;
                int farmId = Int(cityPair.Value, "farmId") is int farmValue && farmValue > 0 ? farmValue : farmKey;
                int cityId = Int(cityPair.Value, "cityId") is int cityValue && cityValue > 0 ? cityValue : cityKey;
                if (farmId != farmKey || cityId != cityKey)
                    continue;
                if (!TryNode(config, cityId, out _) || !TryFarmConfig(config, farmId, cityId, out _, out _))
                    continue;
                result.Add((farmId, cityId));
            }
        }
        return result.OrderBy(item => item.FarmId).ThenBy(item => item.CityId).ToList();
    }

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

    /// <summary>读取角色最近领取农田奖励的业务日戳。</summary>
    /// <param name="role">角色快照。</param>
    /// <returns>YYYYMMDD 日戳，0 表示尚未领取。</returns>
    public static int ReadDate(RoleInfo role) => role.Game.ImperiumFarmRewardDate;

    /// <summary>读取角色最近领取日的已领取农田编码列表（无效空引用按空表处理）。</summary>
    /// <param name="role">角色快照。</param>
    /// <returns>已领取的 farmRewardCode 列表。</returns>
    public static IReadOnlyList<int> ReadCodes(RoleInfo role) => role.Game.ImperiumFarmRewardCodes ?? [];

    /// <summary>判断给定业务日是否已领取该农田条目奖励。</summary>
    private static bool IsClaimed(RoleInfo role, int stamp, int code) =>
        ReadDate(role) == stamp && ReadCodes(role).Contains(code);

    /// <summary>
    /// 读取指定业务日锁存快照中农田关联城池归属阵营：从 ImperiumPublicInfo.DailyCities 按
    /// (SeasonId, DayStamp, NodeId) 精确读取当日锁存的 OwnerCampId，与 147/12/13 每日占领奖励共用同一快照；
    /// 不读取白天变化后的当前 Cities 归属或 ImperiumMapConfig.initialCampId；无当日锁存条目或城池无主返回 0。
    /// </summary>
    /// <param name="state">推进到达结算后的公共状态快照。</param>
    /// <param name="seasonId">当前赛季编号。</param>
    /// <param name="stamp">业务日戳 YYYYMMDD（UTC+8）。</param>
    /// <param name="cityId">农田关联城池节点编号。</param>
    /// <returns>当日锁存归属阵营编号，无锁存、无主或未知节点为 0。</returns>
    private static int CityOwner(ImperiumPublicState.State state, int seasonId, int stamp, int cityId)
    {
        if (seasonId <= 0 || stamp < 20000101 || cityId <= 0 || state.DailyCities is null)
            return 0;
        ImperiumPublicState.DailyCityRecord? row = state.DailyCities.FirstOrDefault(value =>
            value.SeasonId == seasonId && value.DayStamp == stamp && value.NodeId == cityId);
        return row is not null && row.OwnerCampId > 0 ? row.OwnerCampId : 0;
    }

    /// <summary>
    /// 构建 S147/14 s2cImperiumFarmRewardList：赛季进行中且角色有同赛季阵营时，逐条下发
    /// ImperiumFarmLinkConfig 中关联城池当日业务日锁存快照归属本阵营或同盟阵营（ImperiumAllianceHelper.IsAlliedCamp，读
    /// ImperiumPublicInfo.DailyCities，不读白天变化后的当前归属）的农田条目
    /// （farmRewardCode=farmId*10000+cityId，canClaim=今日已领?2:1）；赛季外、无阵营或未占领任何关联城池时返回空列表。
    /// </summary>
    /// <param name="role">权威角色快照。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="state">推进到达结算后的公共状态快照。</param>
    /// <returns>S147/14 响应消息。</returns>
    public static ImperiumProtocol.ImperiumFarmRewardListResponse BuildList(RoleInfo role, GameConfig config,
        ImperiumPublicState.State state)
    {
        ImperiumProtocol.ImperiumFarmRewardListResponse response = new();
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null)
            return response;
        (int campSeason, int _, int campId) = ImperiumCampHelper.Read(role, config);
        if (campSeason != season.Value.SeasonId || campId <= 0)
            return response;
        int stamp = ImperiumDailyRewardHelper.TodayStamp();
        foreach ((int farmId, int cityId) in Entries(config))
        {
            int ownerCampId = CityOwner(state, season.Value.SeasonId, stamp, cityId);
            if (ownerCampId <= 0 || (ownerCampId != campId && !ImperiumAllianceHelper.IsAlliedCamp(
                    state.Alliances, season.Value.SeasonId, ownerCampId, campId)))
                continue;
            int code = Encode(farmId, cityId);
            response.FarmRewardList.Add(new ImperiumProtocol.ImperiumFarmRewardEntry
            {
                FarmRewardCode = code,
                CanClaim = IsClaimed(role, stamp, code) ? StateClaimed : StateClaimable
            });
        }
        return response;
    }

    /// <summary>只读校验领取请求，返回 Error* 错误码（0 通过），不修改角色状态。</summary>
    /// <param name="role">权威角色或候选角色。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="state">推进到达结算后的公共状态快照。</param>
    /// <param name="farmRewardCode">客户端请求的农田奖励编码（farmId*10000+cityId）。</param>
    /// <returns>ErrorNone 或对应错误码。</returns>
    public static int ErrorCode(RoleInfo role, GameConfig config, ImperiumPublicState.State state, int farmRewardCode)
    {
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (!role.Game.OpenSystems.Contains(ImperiumBattlePassHelper.SystemId) || season is null)
            return ErrorNotOpen;
        (int campSeason, int _, int campId) = ImperiumCampHelper.Read(role, config);
        if (campSeason != season.Value.SeasonId || campId <= 0)
            return ErrorNotOpen;
        if (!TryDecode(farmRewardCode, out int farmId, out int cityId) ||
            !TryFarmConfig(config, farmId, cityId, out _, out _))
            return ErrorInvalidCode;
        int stamp = ImperiumDailyRewardHelper.TodayStamp();
        if (IsClaimed(role, stamp, farmRewardCode))
            return ErrorAlreadyClaimed;
        int ownerCampId = CityOwner(state, season.Value.SeasonId, stamp, cityId);
        if (ownerCampId <= 0 || (ownerCampId != campId && !ImperiumAllianceHelper.IsAlliedCamp(
                state.Alliances, season.Value.SeasonId, ownerCampId, campId)))
            return ErrorNotOwned;
        return ErrorNone;
    }

    /// <summary>
    /// 领取指定农田今日奖励：要求皇图霸业开放且当前赛季进行中、角色有同赛季阵营、
    /// farmRewardCode 对应 ImperiumFarmLinkConfig 合法条目、关联城池当日业务日锁存快照归属本阵营或同盟阵营且今日未领取；
    /// 宗主国成员/未结盟阵营发放全额 dayOverlord，藩国成员（ImperiumAllianceHelper.IsVassalCamp）发放 dayVassal
    /// （未配置时按 dayOverlord /2 向下取整回退），并写角色每日领取事实。
    /// </summary>
    /// <param name="role">独立候选角色。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="state">推进到达结算后的公共状态快照。</param>
    /// <param name="farmRewardCode">客户端请求的农田奖励编码。</param>
    public static void Claim(RoleInfo role, GameConfig config, ImperiumPublicState.State state, int farmRewardCode)
    {
        ImperiumBattlePassHelper.RequireOpen(role, config);
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null)
            throw new GameplayException("皇图霸业尚未开放或当前没有进行中的赛季。");
        (int campSeason, int _, int campId) = ImperiumCampHelper.Read(role, config);
        if (campSeason != season.Value.SeasonId || campId <= 0)
            throw new GameplayException("当前角色尚未分配皇图霸业赛季阵营。");
        if (!TryDecode(farmRewardCode, out int farmId, out int cityId) ||
            !TryFarmConfig(config, farmId, cityId, out RewardInfo[] overlord, out RewardInfo[] vassal))
            throw new GameplayException("农田奖励不存在或配置无效。");
        int stamp = ImperiumDailyRewardHelper.TodayStamp();
        if (IsClaimed(role, stamp, farmRewardCode))
            throw new GameplayException("该农田今日奖励已领取。");
        int ownerCampId = CityOwner(state, season.Value.SeasonId, stamp, cityId);
        if (ownerCampId <= 0 || (ownerCampId != campId && !ImperiumAllianceHelper.IsAlliedCamp(
                state.Alliances, season.Value.SeasonId, ownerCampId, campId)))
            throw new GameplayException("本阵营或同盟当日锁存未占领该农田关联城池，无法领取农田奖励。");
        bool isVassal = ImperiumAllianceHelper.IsVassalCamp(state.Alliances, season.Value.SeasonId, campId);
        RewardInfo[] rewards = isVassal
            ? ImperiumAllianceHelper.VassalRewards(overlord, vassal) : overlord;
        RewardHelper.Apply(role, config, rewards);
        if (role.Game.ImperiumFarmRewardDate != stamp || role.Game.ImperiumFarmRewardCodes is null)
        {
            role.Game.ImperiumFarmRewardDate = stamp;
            role.Game.ImperiumFarmRewardCodes = [];
        }
        if (!role.Game.ImperiumFarmRewardCodes.Contains(farmRewardCode))
            role.Game.ImperiumFarmRewardCodes.Add(farmRewardCode);
    }

    /// <summary>
    /// 保存前校验角色农田奖励领取事实：日戳为 0 或合法 YYYYMMDD；日戳为 0 时列表必须为空；
    /// 列表非空、条目数不超过上限、条目不重复且每个编码对应 ImperiumFarmLinkConfig 合法农田条目。
    /// </summary>
    /// <param name="role">待保存或加载后的角色。</param>
    /// <param name="config">固定客户端配置。</param>
    public static void Validate(RoleInfo role, GameConfig config)
    {
        int date = role.Game.ImperiumFarmRewardDate;
        List<int>? codes = role.Game.ImperiumFarmRewardCodes;
        if (date != 0 && (date < 20000101 || date > 99991231))
            throw new InvalidDataException("皇图霸业农田奖励领取日期无效。");
        if (codes is null || codes.Count > 200)
            throw new InvalidDataException("皇图霸业农田奖励领取编码列表无效。");
        if (date == 0 && codes.Count > 0)
            throw new InvalidDataException("皇图霸业农田奖励领取日期与编码列表不一致。");
        if (codes.Any(code => !TryDecode(code, out int farmId, out int cityId) ||
                !TryFarmConfig(config, farmId, cityId, out _, out _)) ||
            codes.Distinct().Count() != codes.Count)
            throw new InvalidDataException("皇图霸业农田奖励领取编码包含配置外或重复条目。");
    }

    /// <summary>只读诊断：147/14/15 协议、错误码、奖励规则与依据，不修改角色状态。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>可序列化诊断对象。</returns>
    public static object Status(GameConfig config)
    {
        List<(int FarmId, int CityId)> entries = Entries(config);
        return new
        {
            implemented = true,
            protocol = new
            {
                listRequest = $"C{ImperiumBattlePassHelper.SystemId}/{FarmRewardListMessage} c2sImperiumFarmRewardList(empty)",
                listResponse = $"S{ImperiumBattlePassHelper.SystemId}/{FarmRewardListMessage} s2cImperiumFarmRewardList{{farmRewardList: repeated imperiumFarmRewardProto{{farmRewardCode(1)=farmId*10000+cityId,canClaim(2:0/1/2)}}}}",
                claimRequest = $"C{ImperiumBattlePassHelper.SystemId}/{GetFarmRewardMessage} c2sImperiumGetFarmReward{{required int32 farmRewardCode=1}}",
                claimFeedback = "主包无 s2cImperiumGetFarmReward 独立下行；领取成功/拒绝后服务端重发 S147/14 刷新 farmRewardList 状态"
            },
            errorCodes = new
            {
                success = ErrorNone,
                notOpen = ErrorNotOpen,
                invalidCode = ErrorInvalidCode,
                notOwned = ErrorNotOwned,
                alreadyClaimed = ErrorAlreadyClaimed,
                rejected = ErrorRejected
            },
            rewardRule = "ImperiumFarmLinkConfig[farmId][cityId]：关联城池当日业务日锁存快照（ImperiumPublicInfo.DailyCities，与 147/12/13 每日占领奖励共用同一快照）归属本阵营或同盟阵营（ImperiumAllianceHelper.IsAlliedCamp，共同占领）即可领取（依据 ImperiumBaseConfig.allianceHelpStrArr 第5条“宗主国成员领取全额每日、终占、农田奖励；藩国成员可领取 50% 的上述奖励”）；宗主国成员与未结盟阵营每日发放全额 dayOverlord，藩国成员（IsVassalCamp）发放 dayVassal（未配置时按 dayOverlord /2 向下取整回退）；不读取白天变化后的当前 Cities 归属或 initialCampId",
            snapshotRule = "农田奖励归属与 147/12/13 每日占领奖励共用 ImperiumPublicInfo.DailyCities UTC+8 业务日锁存快照：AdvanceImperiumSnapshotAsync 在当日首次 147 请求时先推进已到期派兵到达/终占结算，再由 EnsureDailySnapshot 为每日奖励城池与全部农田关联城池写入 (SeasonId,DayStamp,NodeId,OwnerCampId,DefenderActorId,DefenderName)，仅在尚无当日条目时生成并公共门内保存，保留最近 7 个业务日；147/14 列表、147/15 校验与领取按 (SeasonId,TodayStamp,CityId) 读取当日锁存 OwnerCampId，白天归属变化不影响当日农田奖励，下一业务日首次请求重新锁存；当前 ImperiumFarmLinkConfig 4 农田 12 条目关联 8 座城池（1101/1102/1103/1104/1202/1204/1206/1208）均在 ImperiumMapConfig 93 座每日奖励城池内，锁存行数仍为 93 座/业务日（EnsureDailySnapshot 同时包含农田关联城以防未来配置变动遗漏）",
            claimStateRule = "角色存档 ImperiumFarmRewardDate（UTC+8 业务日 YYYYMMDD，随测试时间覆盖）+ ImperiumFarmRewardCodes（该日已领取 farmRewardCode=farmId*10000+cityId 列表）；每个农田条目每日一次，跨业务日自然重置；canClaim=2 已领、1 可领",
            configStats = new
            {
                farmCount = entries.Select(item => item.FarmId).Distinct().Count(),
                entryCount = entries.Count,
                farmLinkedCityCount = entries.Select(item => item.CityId).Distinct().Count(),
                farmLinkedCities = entries.Select(item => item.CityId).Distinct().OrderBy(cityId => cityId).ToArray(),
                entries = entries.Select(item => new { farmId = item.FarmId, cityId = item.CityId, code = Encode(item.FarmId, item.CityId) }).ToArray()
            },
            onlineBasis = "主包 ImperialSys.sendFarmRewardList->C147/14、postFarmRewardList、sendGetFarmReward->C147/15、postFarm、isSameAllianceCamp；ImperialFarmRewardEntry{farmId=floor(code/1e4),cityId=code%1e4,claimable=(canClaim===1)}；ImperialFarmRewardBuilder.buildData；ImperialFarmlandRewardPanel/ImperialFarmlandRewardItem/ImperialFarmlandInfoWin.isVassal/getRewards；ImperiumFarmLinkConfig 4 农田 12 条目（8 关联城池均在 93 座每日奖励城池内）；ImperiumMapConfig[1901..1904] nodeType=10 东北/东南/西南/西北农田；ImperiumBaseConfig.allianceHelpStrArr；ImperiumTabConfig[2]“每日0点结算后，可领取以下奖励：1.每日占领奖励…2.农田奖励”",
            notImplemented = "147/14/15 农田奖励归属已接入与 147/12/13 同一 UTC+8 业务日锁存快照（r176：CityOwner 读 ImperiumPublicInfo.DailyCities 当日 (SeasonId,DayStamp,CityId).OwnerCampId，不再读当前 Cities/initialCampId；EnsureDailySnapshot 同时包含每日奖励城池与农田关联城池）；未登录线上 9377 抓包核对原服 147/14/15 锁存时序；147/16 真实日志已由 ImperiumZoneLogHelper 实现；147/24 真实派兵记录已由 ImperiumAttackOrderHelper 实现；皇城非决战每日 24 点结算已实现（ImperiumPublicInfo.KingSettles/ImperiumSettlementHelper.ResolveKingCityAtDay）；联盟 147/3..6/9 与藩王/副指挥、联盟共享攻城值累加、同盟共同占领农田与藩国 50% 农田奖励已实现；终占奖励(finalOverlord/finalVassal)发放已实现（ImperiumFinalRewardHelper 赛季结束惰性结算快照 + C147/1 系统邮件投递）；皇城个人归属 finalMaxTroops 已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalPersonalRewards，C147/1 幂等邮件投递）/天下共主 finalKing=887 与 txgzRewards 已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalUltimateRewards，C147/1 幂等邮件投递）/赛季排名奖励已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalRankRewards，C147/1 幂等邮件投递）；士气加成已实现（ImperiumMoraleHelper：攻方生命值 vs 守将生命值 + attackBonus 三段 + 544 特权下限125%）；归属加成已实现（ImperiumBelongHelper：belongAdd={time:1800,add:2000}，占领保护期内本盟额外士气加成 +20%，belongAddTime 下发，皇城/决战阶段无守护加成）；断路保护已实现（ImperiumBreakHelper：cityBreakDelay=86400/disconnectTime/147-17/27/2/26 与到期清空重算归属）"
        };
    }

    /// <summary>读取整数配置字段，缺失或类型不符时返回零。</summary>
    private static int Int(JsonElement row, string name) =>
        row.TryGetProperty(name, out JsonElement value) && value.TryGetInt32(out int result) ? result : 0;
}
