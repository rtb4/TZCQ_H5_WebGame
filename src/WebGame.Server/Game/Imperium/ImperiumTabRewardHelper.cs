using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 皇图霸业 147/30 页签奖励领取：C147/30 c2sImperiumGetTabReward(tabId) →
/// S147/30 s2cImperiumGetTabReward(success,errorCode,tabId,tabRewardFlag)。
/// 奖励取固定配置 ImperiumTabConfig 的 rewards，经 RewardHelper 真实发放并把页签位写入
/// 角色存档 ImperiumTabRewardFlag；位图规则与客户端 ImperialSys.isTabRewardClaimed 一致：
/// bit = 1 &lt;&lt; tabId（如页签 1→2、页签 2→4），并随 S147/1 field18 tabRewardFlag 下发。
/// 赛季阵营分配 campId/zoneId 已由 ImperiumCamp 真实下发，客户端 hasUnclaimedTabReward 红点的
/// isServerOpenNotCheckTime()（lastState==1&amp;&amp;campId&amp;&amp;zoneId&amp;&amp;serverReady）前置条件原生满足。
/// </summary>
internal static class ImperiumTabRewardHelper
{
    /// <summary>C147/30 c2sImperiumGetTabReward(tabId) 与 S147/30 s2cImperiumGetTabReward。</summary>
    public const int TabRewardMessage = 30;

    /// <summary>页签奖励领取成功错误码。</summary>
    public const int ErrorNone = 0;

    /// <summary>皇图霸业未开放、赛季未开始或赛季状态未同步。</summary>
    public const int ErrorNotOpen = 1;

    /// <summary>页签编号不存在或配置没有可领取奖励。</summary>
    public const int ErrorInvalidTab = 2;

    /// <summary>页签奖励已领取。</summary>
    public const int ErrorAlreadyClaimed = 3;

    /// <summary>校验通过但提交发奖失败（如背包已满）。</summary>
    public const int ErrorRejected = 4;

    /// <summary>读取角色存档页签奖励位图。</summary>
    /// <param name="role">当前角色或权威快照。</param>
    /// <returns>tabRewardFlag 位图。</returns>
    public static int Read(RoleInfo role) => role.Game.ImperiumTabRewardFlag;

    /// <summary>客户端 bitIsOne(tabRewardFlag, tabId) 对应位：1 &lt;&lt; tabId（仅支持 1..30 避免符号位）。</summary>
    /// <param name="tabId">ImperiumTabConfig 页签编号。</param>
    /// <returns>位掩码；无效页签编号返回 0。</returns>
    public static int FlagBit(int tabId) => tabId is >= 1 and <= 30 ? 1 << tabId : 0;

    /// <summary>读取 ImperiumTabConfig 中指定页签的奖励配置，并校验为 RewardHelper 支持的正数奖励数组。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="tabId">页签编号。</param>
    /// <param name="rewards">配置奖励列表。</param>
    /// <returns>页签存在、id 一致且有合法奖励时为 true。</returns>
    private static bool TryRewards(GameConfig config, int tabId, out RewardInfo[] rewards)
    {
        rewards = [];
        if (FlagBit(tabId) == 0)
            return false;
        if (!config.Table("ImperiumTabConfig").TryGetProperty(
                tabId.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object)
            return false;
        if (row.TryGetProperty("id", out JsonElement idValue) &&
            (!idValue.TryGetInt32(out int rowId) || rowId != tabId))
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

    /// <summary>只读校验页签领取请求，返回 Error* 错误码（0 表示通过），不修改角色状态。</summary>
    /// <param name="role">权威角色或候选角色。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="tabId">客户端请求的页签编号。</param>
    /// <returns>ErrorNone 或对应错误码。</returns>
    public static int ErrorCode(RoleInfo role, GameConfig config, int tabId)
    {
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (!role.Game.OpenSystems.Contains(ImperiumBattlePassHelper.SystemId) || season is null ||
            role.Game.ImperiumBattlePass?.SeasonId != season.Value.SeasonId)
            return ErrorNotOpen;
        if (!TryRewards(config, tabId, out _))
            return ErrorInvalidTab;
        if ((Read(role) & FlagBit(tabId)) != 0)
            return ErrorAlreadyClaimed;
        return ErrorNone;
    }

    /// <summary>
    /// 领取指定页签奖励：要求皇图霸业开放且当前赛季进行中、页签配置有效且未领取，
    /// 在同一候选内按 ImperiumTabConfig.rewards 真实发奖并写入位图；发奖失败（如背包满）整批回滚。
    /// </summary>
    /// <param name="role">独立候选角色。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="tabId">页签编号。</param>
    public static void Claim(RoleInfo role, GameConfig config, int tabId)
    {
        ImperiumBattlePassHelper.RequireOpen(role, config);
        if (!TryRewards(config, tabId, out RewardInfo[] rewards))
            throw new GameplayException("皇图霸业页签不存在或没有可领取的奖励。");
        int bit = FlagBit(tabId);
        int flag = Read(role);
        if ((flag & bit) != 0)
            throw new GameplayException("该皇图霸业页签奖励已领取。");
        RewardHelper.Apply(role, config, rewards);
        role.Game.ImperiumTabRewardFlag = flag | bit;
    }

    /// <summary>保存前校验页签奖励位图：不得为负且只能包含 ImperiumTabConfig 中存在的页签位。</summary>
    /// <param name="role">待保存角色。</param>
    /// <param name="config">固定客户端配置。</param>
    public static void Validate(RoleInfo role, GameConfig config)
    {
        int flag = role.Game.ImperiumTabRewardFlag;
        if (flag < 0)
            throw new InvalidDataException("皇图霸业页签奖励位图无效。");
        int allowed = 0;
        foreach (JsonProperty pair in config.Table("ImperiumTabConfig").EnumerateObject())
        {
            if (pair.Value.ValueKind != JsonValueKind.Object ||
                !int.TryParse(pair.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int key) ||
                FlagBit(key) == 0)
                continue;
            int id = key;
            if (pair.Value.TryGetProperty("id", out JsonElement idValue) &&
                idValue.TryGetInt32(out int rowId) && rowId > 0)
                id = rowId;
            allowed |= FlagBit(id);
        }
        if ((flag & ~allowed) != 0)
            throw new InvalidDataException("皇图霸业页签奖励位图包含配置外页签。");
    }

    /// <summary>只读诊断：页签奖励配置、位图规则与已接入协议，不修改角色状态。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>可序列化诊断对象。</returns>
    public static object Status(GameConfig config)
    {
        List<object> tabs = [];
        foreach (JsonProperty pair in config.Table("ImperiumTabConfig").EnumerateObject()
                     .OrderBy(pair => int.TryParse(pair.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int order)
                         ? order : int.MaxValue))
        {
            if (pair.Value.ValueKind != JsonValueKind.Object ||
                !int.TryParse(pair.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int key) || key <= 0)
                continue;
            int id = pair.Value.TryGetProperty("id", out JsonElement idValue) &&
                idValue.TryGetInt32(out int rowId) && rowId > 0 ? rowId : key;
            bool hasRewards = TryRewards(config, id, out RewardInfo[] rewards);
            tabs.Add(new
            {
                id,
                bit = FlagBit(id),
                hasRewards,
                rewards = rewards.Select(reward => new { type = reward.Type, id = reward.Id, count = reward.Count }).ToArray()
            });
        }
        return new
        {
            implemented = true,
            protocol = new
            {
                request = $"C{ImperiumBattlePassHelper.SystemId}/{TabRewardMessage} c2sImperiumGetTabReward(tabId)",
                response = $"S{ImperiumBattlePassHelper.SystemId}/{TabRewardMessage} s2cImperiumGetTabReward(success,errorCode,tabId,tabRewardFlag)"
            },
            errorCodes = new
            {
                success = ErrorNone,
                notOpen = ErrorNotOpen,
                invalidTab = ErrorInvalidTab,
                alreadyClaimed = ErrorAlreadyClaimed,
                rejected = ErrorRejected
            },
            tabCount = tabs.Count,
            tabs,
            flagRule = "tabRewardFlag 位图与客户端 bitIsOne(tabRewardFlag, tabId)=(tabRewardFlag>>tabId)&1 一致：bit=1<<tabId（页签1→2、页签2→4…）；领取成功写入角色存档 ImperiumTabRewardFlag 并随 S147/1 field18 tabRewardFlag 下发；玩法说明页签一次性奖励不随赛季切换重置",
            campRequirementImplemented = true,
            redPointRule = "客户端 hasUnclaimedTabReward 要求 isOpen() && isServerOpenNotCheckTime()（lastState==1&&campId&&zoneId&&serverReady）：本轮 S147/1 已真实下发赛季内 campId(1..16)/zoneId(ServerId)/state=1/serverReady=true，页签有未领取 rewards 时红点原生为 true，原生 ImperialHelpWin 页签面板 onClaimTap→C147/30 可领取",
            blockers = Array.Empty<string>()
        };
    }
}
