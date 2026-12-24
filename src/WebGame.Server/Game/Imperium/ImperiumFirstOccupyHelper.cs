using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 皇图霸业 147/10 首占奖励列表 + 147/11 首占奖励领取：
/// C147/10 c2sImperiumFirstOccupyList(空) → S147/10 s2cImperiumFirstOccupyList{firstOccupyList: keyValueProto(key=奖励档位 id 1..8, value=状态)}；
/// C147/11 c2sImperiumGetFirstOccupyReward{required int32 nodeType=1}；
/// 客户端 ImperialSys.postFirstOccupyList 以 ImperialRewardEntry.buildList 读取 key/value：
/// state 0=unavailable、1=claimable、2=claimed（ImperialRewardState）；
/// ImperialFirstOccupyRewardBuilder 依据同阵营当前占领城池的 nodeType 展示 ImperiumFirstOccupyRewardConfig[id]，点击发送 nodeType=id。
/// 奖励与档位来自固定配置 ImperiumFirstOccupyRewardConfig 1..8（皇城/主城/墟/关/谷/岭/坡/村），
/// 领取位图 bit=1&lt;&lt;(id-1) 写入角色存档 ImperiumFirstOccupyFlag；
/// 可领条件：当前赛季内本阵营（本地未结盟即 ownerCampId==角色 campId）在 ImperiumPublicInfo.Cities 中占领了对应 nodeType 的可占领城池。
/// 每日占领奖励(147/12/13)由 ImperiumDailyRewardHelper 实现；农田奖励(147/14/15)与 147/16/24 仍未实现，不伪造。
/// </summary>
internal static class ImperiumFirstOccupyHelper
{
    /// <summary>C147/10 首占奖励列表请求与 S147/10 列表响应。</summary>
    public const int FirstOccupyListMessage = 10;

    /// <summary>C147/11 首占奖励领取请求。</summary>
    public const int GetFirstOccupyRewardMessage = 11;

    /// <summary>领取成功错误码。</summary>
    public const int ErrorNone = 0;

    /// <summary>皇图霸业未开放、无当前赛季或角色无赛季阵营。</summary>
    public const int ErrorNotOpen = 1;

    /// <summary>nodeType 不在 ImperiumFirstOccupyRewardConfig 1..8 或配置奖励非法。</summary>
    public const int ErrorInvalidType = 2;

    /// <summary>本阵营当前尚未占领该类型城池。</summary>
    public const int ErrorNotOccupied = 3;

    /// <summary>该类型首占奖励已领取。</summary>
    public const int ErrorAlreadyClaimed = 4;

    /// <summary>校验通过但发奖提交失败（如背包已满）。</summary>
    public const int ErrorRejected = 5;

    /// <summary>客户端 ImperialRewardState：不可领取（未占领）。</summary>
    public const int StateUnavailable = 0;

    /// <summary>客户端 ImperialRewardState：可领取。</summary>
    public const int StateClaimable = 1;

    /// <summary>客户端 ImperialRewardState：已领取。</summary>
    public const int StateClaimed = 2;

    /// <summary>读取角色已领取首占奖励位图。</summary>
    /// <param name="role">当前角色或权威快照。</param>
    /// <returns>位图，bit=1&lt;&lt;(id-1)。</returns>
    public static int ReadFlag(RoleInfo role) => role.Game.ImperiumFirstOccupyFlag;

    /// <summary>首占奖励档位位：bit = 1 &lt;&lt; (id-1)（id 1..8）。</summary>
    /// <param name="id">ImperiumFirstOccupyRewardConfig.id（同时等于城池 nodeType）。</param>
    /// <returns>位掩码；非法档位返回 0。</returns>
    public static int FlagBit(int id) => id is >= 1 and <= 8 ? 1 << (id - 1) : 0;

    /// <summary>读取 ImperiumFirstOccupyRewardConfig 指定档位并校验奖励列表可真实发放。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="id">档位编号（1..8）。</param>
    /// <param name="rewards">配置奖励列表。</param>
    /// <returns>档位存在且 rewards 合法时为 true。</returns>
    private static bool TryRewards(GameConfig config, int id, out RewardInfo[] rewards)
    {
        rewards = [];
        if (FlagBit(id) == 0)
            return false;
        if (!config.Table("ImperiumFirstOccupyRewardConfig").TryGetProperty(
                id.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object)
            return false;
        if (row.TryGetProperty("id", out JsonElement idValue) &&
            (!idValue.TryGetInt32(out int rowId) || rowId != id))
            return false;
        if (!row.TryGetProperty("rewards", out JsonElement array) ||
            array.ValueKind != JsonValueKind.Array || array.GetArrayLength() == 0)
            return false;
        RewardInfo[] parsed = RewardHelper.Read(array);
        if (parsed.Length == 0 || parsed.Any(reward =>
                reward.Count <= 0 || reward.Id <= 0 || reward.Type is not (0 or 1) ||
                reward.Count > (reward.Type == 1 ? int.MaxValue : BagHelper.MaximumExactInteger)))
            return false;
        rewards = parsed;
        return true;
    }

    /// <summary>
    /// 计算当前赛季本阵营已占领的城池类型集合（nodeType 1..8）：
    /// 读取 ImperiumPublicInfo.Cities 中当前赛季、OwnerCampId==角色 campId 的记录，并查询其 ImperiumMapConfig.nodeType。
    /// </summary>
    /// <param name="state">推进结算后的公共状态快照。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="seasonId">当前赛季编号。</param>
    /// <param name="campId">角色赛季阵营 1..16。</param>
    /// <returns>已占领的可领奖 nodeType 集合。</returns>
    private static HashSet<int> OccupiedNodeTypes(ImperiumPublicState.State state, GameConfig config,
        int seasonId, int campId)
    {
        HashSet<int> types = [];
        if (seasonId <= 0 || campId <= 0)
            return types;
        foreach (ImperiumPublicState.CityRecord city in state.Cities)
        {
            if (city.SeasonId != seasonId || city.OwnerCampId != campId)
                continue;
            if (!ImperiumSettlementHelper.TryNode(config, city.NodeId, out JsonElement row))
                continue;
            int nodeType = Int(row, "nodeType");
            if (nodeType is >= 1 and <= 8)
                types.Add(nodeType);
        }
        return types;
    }

    /// <summary>计算单个档位下发状态：已领=2、本阵营已占领=1、否则=0。</summary>
    /// <param name="id">档位编号。</param>
    /// <param name="flag">角色已领取位图。</param>
    /// <param name="ownedTypes">本阵营当前赛季已占领的 nodeType 集合。</param>
    /// <returns>0/1/2。</returns>
    private static int StateOf(int id, int flag, HashSet<int> ownedTypes)
    {
        if ((flag & FlagBit(id)) != 0)
            return StateClaimed;
        return ownedTypes.Contains(id) ? StateClaimable : StateUnavailable;
    }

    /// <summary>
    /// 构建 S147/10 s2cImperiumFirstOccupyList：按配置 1..8 档位返回 key=id、value=状态（0/1/2）。
    /// 赛季外、无阵营或无配置时返回空列表（客户端显示全不可领）。
    /// </summary>
    /// <param name="role">权威角色快照。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="state">推进结算后的公共状态快照。</param>
    /// <returns>S147/10 响应消息。</returns>
    public static ImperiumProtocol.ImperiumFirstOccupyResponse BuildList(RoleInfo role, GameConfig config,
        ImperiumPublicState.State state)
    {
        ImperiumProtocol.ImperiumFirstOccupyResponse response = new();
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null)
            return response;
        (int campSeason, int _, int campId) = ImperiumCampHelper.Read(role, config);
        if (campSeason <= 0 || campId <= 0 || campSeason != season.Value.SeasonId)
            return response;
        HashSet<int> ownedTypes = OccupiedNodeTypes(state, config, season.Value.SeasonId, campId);
        int flag = ReadFlag(role);
        for (int id = 1; id <= 8; id++)
        {
            if (!TryRewards(config, id, out _))
                continue;
            response.FirstOccupyList.Add(new ImperiumProtocol.ImperiumKeyValuePair
            {
                Key = id,
                Value = StateOf(id, flag, ownedTypes)
            });
        }
        return response;
    }

    /// <summary>只读校验领取请求，返回 Error* 错误码（0 表示通过），不修改角色状态。</summary>
    /// <param name="role">权威角色快照。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="state">推进结算后的公共状态快照。</param>
    /// <param name="nodeType">客户端请求的城池类型/奖励档位编号。</param>
    /// <returns>ErrorNone 或对应错误码。</returns>
    public static int ErrorCode(RoleInfo role, GameConfig config, ImperiumPublicState.State state, int nodeType)
    {
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (!role.Game.OpenSystems.Contains(ImperiumBattlePassHelper.SystemId) || season is null)
            return ErrorNotOpen;
        (int campSeason, int _, int campId) = ImperiumCampHelper.Read(role, config);
        if (campSeason != season.Value.SeasonId || campId <= 0)
            return ErrorNotOpen;
        if (!TryRewards(config, nodeType, out _))
            return ErrorInvalidType;
        if ((ReadFlag(role) & FlagBit(nodeType)) != 0)
            return ErrorAlreadyClaimed;
        HashSet<int> ownedTypes = OccupiedNodeTypes(state, config, season.Value.SeasonId, campId);
        if (!ownedTypes.Contains(nodeType))
            return ErrorNotOccupied;
        return ErrorNone;
    }

    /// <summary>
    /// 领取指定类型的首占奖励：要求皇图霸业开放且当前赛季进行中、角色有赛季阵营、本阵营已占领该类型城池、
    /// 该档位未领取；按 ImperiumFirstOccupyRewardConfig.rewards 真实发奖并写入位图。
    /// </summary>
    /// <param name="role">独立候选角色。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="state">推进结算后的公共状态快照。</param>
    /// <param name="nodeType">城池类型/奖励档位编号 1..8。</param>
    public static void Claim(RoleInfo role, GameConfig config, ImperiumPublicState.State state, int nodeType)
    {
        ImperiumBattlePassHelper.RequireOpen(role, config);
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (season is null)
            throw new GameplayException("皇图霸业尚未开放或当前没有进行中的赛季。");
        (int campSeason, int _, int campId) = ImperiumCampHelper.Read(role, config);
        if (campSeason != season.Value.SeasonId || campId <= 0)
            throw new GameplayException("当前角色尚未分配皇图霸业赛季阵营。");
        if (!TryRewards(config, nodeType, out RewardInfo[] rewards))
            throw new GameplayException("首占奖励档位不存在或配置无效。");
        int bit = FlagBit(nodeType);
        int flag = ReadFlag(role);
        if ((flag & bit) != 0)
            throw new GameplayException("该类型城池首占奖励已领取。");
        HashSet<int> ownedTypes = OccupiedNodeTypes(state, config, season.Value.SeasonId, campId);
        if (!ownedTypes.Contains(nodeType))
            throw new GameplayException("本阵营尚未占领该类型城池，无法领取首占奖励。");
        RewardHelper.Apply(role, config, rewards);
        role.Game.ImperiumFirstOccupyFlag = flag | bit;
    }

    /// <summary>保存前校验首占奖励位图：不得为负且只能包含 ImperiumFirstOccupyRewardConfig 中存在的档位位。</summary>
    /// <param name="role">待保存角色。</param>
    /// <param name="config">固定客户端配置。</param>
    public static void Validate(RoleInfo role, GameConfig config)
    {
        int flag = role.Game.ImperiumFirstOccupyFlag;
        if (flag < 0)
            throw new InvalidDataException("皇图霸业首占奖励位图无效。");
        int allowed = 0;
        foreach (JsonProperty pair in config.Table("ImperiumFirstOccupyRewardConfig").EnumerateObject())
        {
            if (pair.Value.ValueKind != JsonValueKind.Object ||
                !int.TryParse(pair.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int key))
                continue;
            int id = key;
            if (pair.Value.TryGetProperty("id", out JsonElement idValue) &&
                idValue.TryGetInt32(out int rowId) && rowId > 0)
                id = rowId;
            allowed |= FlagBit(id);
        }
        if ((flag & ~allowed) != 0)
            throw new InvalidDataException("皇图霸业首占奖励位图包含配置外档位。");
    }

    /// <summary>只读诊断：首占奖励档位、规则依据与协议，不修改角色状态。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>可序列化诊断对象。</returns>
    public static object Status(GameConfig config)
    {
        List<object> tiers = [];
        for (int id = 1; id <= 8; id++)
        {
            bool valid = TryRewards(config, id, out RewardInfo[] rewards);
            tiers.Add(new
            {
                id,
                nodeType = id,
                bit = FlagBit(id),
                hasRewards = valid,
                rewards = rewards.Select(reward => new { type = reward.Type, id = reward.Id, count = reward.Count }).ToArray()
            });
        }
        return new
        {
            implemented = true,
            protocol = new
            {
                listRequest = $"C{ImperiumBattlePassHelper.SystemId}/{FirstOccupyListMessage} c2sImperiumFirstOccupyList(empty)",
                listResponse = $"S{ImperiumBattlePassHelper.SystemId}/{FirstOccupyListMessage} s2cImperiumFirstOccupyList{{firstOccupyList: keyValueProto{{key=档位 id 1..8, value=state(0 unavailable/1 claimable/2 claimed)}}}}",
                claimRequest = $"C{ImperiumBattlePassHelper.SystemId}/{GetFirstOccupyRewardMessage} c2sImperiumGetFirstOccupyReward{{required int32 nodeType=1}}",
                claimFeedback = "无独立 147/11 下行包（主包无 s2cImperiumGetFirstOccupyReward）；领取成功/失败后服务端重发 S147/10 刷新 firstOccupyList 状态"
            },
            errorCodes = new
            {
                success = ErrorNone,
                notOpen = ErrorNotOpen,
                invalidType = ErrorInvalidType,
                notOccupied = ErrorNotOccupied,
                alreadyClaimed = ErrorAlreadyClaimed,
                rejected = ErrorRejected
            },
            tiers,
            tierCount = tiers.Count,
            flagRule = "角色存档 ImperiumFirstOccupyFlag：bit=1<<(id-1)（档位1→1、档位8→128）；领取成功写入并随存档持久化，不随旧赛季数据污染",
            claimRule = "可领条件：ImperiumBattlePassHelper.CurrentSeason 当前赛季内，角色 ImperiumCamp 阵营 campId 与 ImperiumPublicInfo.Cities 当前赛季 OwnerCampId 一致（本地未结盟，isSameAllianceCamp=同阵营），且该城 ImperiumMapConfig.nodeType==id（1..8 可占领城池，2/3/4/5/6/7/8/1 对应 ImperiumFirstOccupyRewardConfig.id）；已领状态优先；未占不可领",
            onlineBasis = "固定主包 proto s2cImperiumFirstOccupyList(offset 15495504) / c2sImperiumGetFirstOccupyReward(15496679) / keyValueProto(14858056)；客户端 ImperialSys.sendFirstOccupyList/sendGetFirstOccupyReward/postFirstOccupyList、ImperialFirstOccupyRewardBuilder/ImperialRewardEntry.buildList/getState、ImperialFirstOccupyRewardItem.onGetReward(config.id)；品质配置 ImperiumFirstOccupyRewardConfig 1..8 rewards；HelpInfoConfig 与 ImperiumTabConfig tab2/6/7 说明",
            notImplemented = "147/12/13/14/15 奖励与 147/16 日志、147/24 真实派兵记录已实现；联盟 147/3..7、藩王/副指挥与联盟共享攻城值累加已实现；同盟共同占领城池/农田与藩国 50% 每日/农田奖励已实现（ImperiumAllianceHelper.IsVassalCamp/VassalRewards）；终占奖励(finalOverlord/finalVassal)发放已实现（ImperiumFinalRewardHelper：赛季结束惰性结算 FinalSettles/FinalRewards 快照 + C147/1 幂等系统邮件投递，宗主国全额/藩国成员配置 50% 档）；皇城个人归属 finalMaxTroops 已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalPersonalRewards，C147/1 幂等邮件投递）/天下共主 finalKing=887 与 txgzRewards 已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalUltimateRewards，C147/1 幂等邮件投递）/赛季排名奖励已实现（ImperiumFinalRewardHelper 赛季结束写入 FinalRankRewards，C147/1 幂等邮件投递）"
        };
    }

    /// <summary>读取整数配置字段，缺失或类型不符时返回零。</summary>
    private static int Int(JsonElement row, string name) =>
        row.TryGetProperty(name, out JsonElement value) && value.TryGetInt32(out int result) ? result : 0;
}
