using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 皇图霸业 147/18 悬赏经验奖励：C147/18 c2sImperiumGetExpReward(rankId) →
/// S147/18 s2cImperiumGetExpReward(success,errorCode)。
/// 客户端 ImperialSys.getExpRewardState(id,target) 规则：
/// 1) 1&lt;=id&lt;=31 且 (expRewardFlag&gt;&gt;(id-1))&amp;1==1 时为已领取；
/// 2) 否则 experience&gt;=target 时可领取；3) 否则不可领取。
/// 服务端权威经验 experience 取当前赛季皇图霸业战令累计经验（由真实 150914 战令经验推进的
/// ImperiumBattlePass 等级/经验按当前轮次配置 exp 成本投影），赛季外归零；
/// 领取按 ImperiumTakeRewardsConfig.rewards 经 RewardHelper 真实发奖，位图 bit=(id-1) 随赛季切换在
/// ImperiumBattlePassStateInfo 重置，并随 S147/1 field10 experience / field11 expRewardFlag 下发。
/// </summary>
internal static class ImperiumTakeRewardHelper
{
    /// <summary>C147/18 c2sImperiumGetExpReward(rankId) 与 S147/18 s2cImperiumGetExpReward。</summary>
    public const int GetExpRewardMessage = 18;

    /// <summary>奖励领取成功错误码。</summary>
    public const int ErrorNone = 0;

    /// <summary>皇图霸业未开放、当前无赛季或战令赛季状态未同步。</summary>
    public const int ErrorNotOpen = 1;

    /// <summary>ImperiumTakeRewardsConfig 中不存在该奖励编号或奖励配置无效。</summary>
    public const int ErrorInvalidTarget = 2;

    /// <summary>当前赛季累计经验不足 target。</summary>
    public const int ErrorNotEnoughExperience = 3;

    /// <summary>该档位奖励本赛季已领取。</summary>
    public const int ErrorAlreadyClaimed = 4;

    /// <summary>校验通过但提交发奖失败（如背包已满或并发重复领取）。</summary>
    public const int ErrorRejected = 5;

    /// <summary>客户端 (expRewardFlag&gt;&gt;(id-1))&amp;1 对应位：bit=1&lt;&lt;(id-1)，仅支持 1..31。</summary>
    /// <param name="id">ImperiumTakeRewardsConfig.id。</param>
    /// <returns>位掩码；无效编号返回 0。</returns>
    public static int ExpFlagBit(int id) => id is >= 1 and <= 31 ? 1 << (id - 1) : 0;

    /// <summary>读取当前角色当前赛季下发的悬赏经验奖励位图；赛季外/赛季未同步返回 0。</summary>
    /// <param name="role">角色或权威快照。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>expRewardFlag 位图。</returns>
    public static int ExpRewardFlag(RoleInfo role, GameConfig config)
    {
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        ImperiumBattlePassStateInfo? state = role.Game.ImperiumBattlePass;
        if (season is null || state is null || state.SeasonId != season.Value.SeasonId)
            return 0;
        return Math.Max(0, state.ExpRewardFlag);
    }

    /// <summary>
    /// 只读计算当前赛季累计战令经验：当前轮次 1..Level-1 各级配置 exp 之和 + 当前等级内 Experience；
    /// 赛季外或战令状态赛季不符返回 0，不修改角色状态（与 S9/86 等级经验同步，来源为真实 150914 使用）。
    /// </summary>
    /// <param name="role">角色或权威快照。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>非负累计经验值。</returns>
    public static int SeasonExperience(RoleInfo role, GameConfig config)
    {
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        ImperiumBattlePassStateInfo? state = role.Game.ImperiumBattlePass;
        if (season is null || state is null || state.SeasonId != season.Value.SeasonId || state.Level < 1)
            return 0;
        long total = Math.Max(0, state.Experience);
        try
        {
            JsonElement rows = ImperiumBattlePassHelper.LevelRows(config, state.Round);
            foreach (JsonProperty pair in rows.EnumerateObject())
            {
                if (pair.Value.ValueKind != JsonValueKind.Object)
                    continue;
                int level = Int(pair.Value, "level");
                if (level < 1 || level >= state.Level)
                    continue;
                total += Math.Max(0, Int(pair.Value, "exp"));
            }
        }
        catch (Exception)
        {
            return 0;
        }
        return total > int.MaxValue ? int.MaxValue : checked((int)total);
    }

    /// <summary>读取 ImperiumTakeRewardsConfig 指定 id 的目标经验与奖励，并校验奖励为 RewardHelper 支持的正数项。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="id">请求 rankId 与配置 id。</param>
    /// <param name="target">奖励所需累计经验（&gt;0）。</param>
    /// <param name="rewards">配置 rewards 解析结果。</param>
    /// <returns>配置存在且有效时为 true。</returns>
    private static bool TryTarget(GameConfig config, int id, out int target, out RewardInfo[] rewards)
    {
        target = 0;
        rewards = [];
        if (ExpFlagBit(id) == 0)
            return false;
        if (!config.Table("ImperiumTakeRewardsConfig").TryGetProperty(
                id.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object)
            return false;
        if (row.TryGetProperty("id", out JsonElement idValue) &&
            (!idValue.TryGetInt32(out int rowId) || rowId != id))
            return false;
        if (!row.TryGetProperty("target", out JsonElement targetValue) ||
            !targetValue.TryGetInt32(out target) || target <= 0)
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

    /// <summary>只读校验 147/18 领取请求，返回 Error* 错误码（0 通过），不修改角色状态。</summary>
    /// <param name="role">权威角色或候选角色。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="rankId">客户端请求的奖励编号（ImperiumTakeRewardsConfig.id）。</param>
    /// <returns>ErrorNone 或对应错误码。</returns>
    public static int ErrorCode(RoleInfo role, GameConfig config, int rankId)
    {
        ImperiumBattlePassHelper.SeasonInfo? season = ImperiumBattlePassHelper.CurrentSeason(config);
        if (!role.Game.OpenSystems.Contains(ImperiumBattlePassHelper.SystemId) || season is null ||
            role.Game.ImperiumBattlePass?.SeasonId != season.Value.SeasonId)
            return ErrorNotOpen;
        if (!TryTarget(config, rankId, out int target, out _))
            return ErrorInvalidTarget;
        int flag = ExpRewardFlag(role, config);
        int bit = ExpFlagBit(rankId);
        if ((flag & bit) != 0)
            return ErrorAlreadyClaimed;
        if (SeasonExperience(role, config) < target)
            return ErrorNotEnoughExperience;
        return ErrorNone;
    }

    /// <summary>
    /// 领取指定档位悬赏经验奖励：要求皇图霸业开放且当前赛季进行中、档位有效、累计经验达到 target 且未领取；
    /// 在同一候选内按 ImperiumTakeRewardsConfig.rewards 真实发奖并写入位图，发奖失败（如背包满）整批回滚。
    /// </summary>
    /// <param name="role">独立候选角色。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="rankId">奖励编号。</param>
    public static void Claim(RoleInfo role, GameConfig config, int rankId)
    {
        ImperiumBattlePassHelper.RequireOpen(role, config);
        if (!TryTarget(config, rankId, out int target, out RewardInfo[] rewards))
            throw new GameplayException("皇图霸业悬赏经验奖励档位不存在或配置无效。");
        ImperiumBattlePassStateInfo state = role.Game.ImperiumBattlePass
            ?? throw new GameplayException("皇图霸业战令赛季状态尚未同步，请稍后重试。");
        int bit = ExpFlagBit(rankId);
        if (bit == 0)
            throw new GameplayException("皇图霸业悬赏经验奖励编号无效。");
        if ((state.ExpRewardFlag & bit) != 0)
            throw new GameplayException("该皇图霸业悬赏经验奖励已领取。");
        if (SeasonExperience(role, config) < target)
            throw new GameplayException("皇图霸业累计经验不足，无法领取该档位奖励。");
        RewardHelper.Apply(role, config, rewards);
        state.ExpRewardFlag |= bit;
    }

    /// <summary>保存前校验位图：不得为负且只能包含 ImperiumTakeRewardsConfig 中存在的档位位。</summary>
    /// <param name="role">待保存角色。</param>
    /// <param name="config">固定客户端配置。</param>
    public static void Validate(RoleInfo role, GameConfig config)
    {
        ImperiumBattlePassStateInfo? state = role.Game.ImperiumBattlePass;
        if (state is null)
            throw new InvalidDataException("皇图霸业战令存档状态缺失。");
        int flag = state.ExpRewardFlag;
        if (flag < 0)
            throw new InvalidDataException("皇图霸业悬赏经验奖励位图无效。");
        int allowed = 0;
        foreach (JsonProperty pair in config.Table("ImperiumTakeRewardsConfig").EnumerateObject())
        {
            if (pair.Value.ValueKind != JsonValueKind.Object ||
                !int.TryParse(pair.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int key))
                continue;
            int id = key;
            if (pair.Value.TryGetProperty("id", out JsonElement idValue) &&
                idValue.TryGetInt32(out int rowId) && rowId > 0)
                id = rowId;
            allowed |= ExpFlagBit(id);
        }
        if ((flag & ~allowed) != 0)
            throw new InvalidDataException("皇图霸业悬赏经验奖励位图包含配置外档位。");
    }

    /// <summary>只读诊断：147/18 协议契约、错误码、档位目标/奖励与经验来源规则，不修改角色状态。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>可序列化诊断对象。</returns>
    public static object Status(GameConfig config)
    {
        List<object> targets = [];
        foreach (JsonProperty pair in config.Table("ImperiumTakeRewardsConfig").EnumerateObject())
        {
            if (pair.Value.ValueKind != JsonValueKind.Object ||
                !int.TryParse(pair.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int key) || key <= 0)
                continue;
            int id = pair.Value.TryGetProperty("id", out JsonElement idValue) &&
                idValue.TryGetInt32(out int rowId) && rowId > 0 ? rowId : key;
            bool valid = TryTarget(config, id, out int target, out RewardInfo[] rewards);
            targets.Add(new
            {
                id,
                bit = ExpFlagBit(id),
                valid,
                target = valid ? target : 0,
                rewards = rewards.Select(reward => new { type = reward.Type, id = reward.Id, count = reward.Count }).ToArray()
            });
        }
        return new
        {
            implemented = true,
            protocol = new
            {
                request = $"C{ImperiumBattlePassHelper.SystemId}/{GetExpRewardMessage} c2sImperiumGetExpReward(rankId)",
                response = $"S{ImperiumBattlePassHelper.SystemId}/{GetExpRewardMessage} s2cImperiumGetExpReward(success,errorCode)"
            },
            errorCodes = new
            {
                success = ErrorNone,
                notOpen = ErrorNotOpen,
                invalidTarget = ErrorInvalidTarget,
                notEnoughExperience = ErrorNotEnoughExperience,
                alreadyClaimed = ErrorAlreadyClaimed,
                rejected = ErrorRejected
            },
            flagRule = "expRewardFlag 与客户端 getExpRewardState(id,target) 一致：bit=1<<(id-1)，1<=id<=31；已领取显示 claimed，否则 experience>=target 显示 claimable；位图保存在 ImperiumBattlePass.ExpRewardFlag，随战令赛季切换重置；S147/1 field11 下发",
            experienceRule = "S147/1 field10 experience = 当前赛季战令累计经验：当前轮次等级 1..Level-1 的配置 exp 成本之和 + 当前等级 Experience；来源为真实 150914 战令经验道具推进（ImperiumBattlePass）；赛季外/赛季不符返回 0，不伪造经验",
            targets,
            blockers = Array.Empty<string>()
        };
    }

    /// <summary>读取整数配置字段，缺失或类型不符时返回零。</summary>
    /// <param name="row">配置行。</param><param name="name">字段名。</param>
    /// <returns>整数值或 0。</returns>
    private static int Int(JsonElement row, string name) =>
        row.TryGetProperty(name, out JsonElement value) && value.TryGetInt32(out int result) ? result : 0;
}
