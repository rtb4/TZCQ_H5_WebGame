using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>祖灵问卜（SmallFunc80 / 122 图腾魂印抽奖）的协议状态、抽奖、池进阶、暂存领取与记录。</summary>
internal static class PrimordialDrawHelper
{
    /// <summary>每类问卜记录最多保留条数（与客户端 PrimordialLogWin 展示上限一致）。</summary>
    internal const int MaxLogCount = 100;

    /// <summary>默认暂存上限兜底；实际读取 PrimordialBaseConfig.maxBagCount（1460 配置为 100）。</summary>
    internal const int DefaultMaxBagCount = 100;

    /// <summary>获取角色祖灵问卜状态；旧存档缺字段初始化为 PoolId=1 空列表。</summary>
    /// <param name="role">角色事实。</param>
    /// <returns>祖灵问卜持久化状态。</returns>
    internal static PrimordialDrawStateInfo State(RoleInfo role)
    {
        PrimordialDrawStateInfo? state = role.Game.PrimordialDraw;
        if (state is null)
            throw new InvalidDataException("祖灵问卜存档状态缺失。");
        return state;
    }

    /// <summary>校验 1104 皇图霸业开放；与客户端 PrimordialLotteryPanel / PrimordialTotemRedPoint 入口门槛一致。</summary>
    /// <param name="role">角色事实。</param>
    internal static void RequireAccess(RoleInfo role)
    {
        if (!role.Game.OpenSystems.Contains(PrimordialTotemHelper.ImperialSystem))
            throw new GameplayException("皇图霸业尚未开启，无法进行祖灵问卜。");
    }

    /// <summary>读取当前池的抽奖奖励配置 PrimordialRwardConfig[pool].rewards。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="pool">祖灵编号 1..5。</param>
    /// <returns>奖励权重条目数组。</returns>
    internal static JsonElement RewardEntries(GameConfig config, int pool)
    {
        if (!config.Table("PrimordialRwardConfig").TryGetProperty(Text(pool), out JsonElement entry) ||
            !entry.TryGetProperty("rewards", out JsonElement rewards) || rewards.ValueKind != JsonValueKind.Array ||
            rewards.GetArrayLength() == 0)
            throw new InvalidDataException("祖灵问卜奖励配置缺失或无效。");
        return rewards;
    }

    /// <summary>读取祖灵问卜暂存上限 PrimordialBaseConfig.maxBagCount。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>暂存条目上限。</returns>
    internal static int MaxBagCount(GameConfig config)
    {
        int value = Int(config.Table("PrimordialBaseConfig"), "maxBagCount", DefaultMaxBagCount);
        if (value < 1 || value > 1000)
            throw new InvalidDataException("祖灵问卜暂存上限配置无效。");
        return value;
    }

    /// <summary>读取每次问卜消耗 PrimordialBaseConfig.drawCost（150905 祈魂符×1）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>消耗列表。</returns>
    internal static RewardInfo[] DrawCost(GameConfig config)
    {
        JsonElement cost = config.Table("PrimordialBaseConfig").GetProperty("drawCost");
        RewardInfo[] costs = RewardHelper.Read(cost);
        if (costs.Length == 0)
            throw new InvalidDataException("祖灵问卜消耗配置缺失。");
        return costs;
    }

    /// <summary>
    /// 读取指定祖灵池的召唤令消耗：客户端 PrimordialLotteryItem.getSpecialCost 仅对配置了
    /// specialCost 的池显示“召唤”按钮并用该池 id 发送 C80/225；ItemConfig[150906] 说明
    /// “可直接向[祖灵-轩辕氏]进行问卜/指定[祖灵-轩辕氏]”，1460 配置中仅池4 轩辕氏声明 specialCost。
    /// </summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="targetPool">客户端 C80/225 目标祖灵编号。</param>
    /// <returns>该目标池自己的召唤令消耗列表。</returns>
    internal static RewardInfo[] PoolUpCost(GameConfig config, int targetPool)
    {
        if (!config.Table("PrimordialDrawPoolConfig").TryGetProperty(Text(targetPool), out JsonElement pool) ||
            !pool.TryGetProperty("specialCost", out JsonElement special) ||
            special.ValueKind != JsonValueKind.Array || special.GetArrayLength() == 0)
            throw new GameplayException("该祖灵无法使用召唤令提升。");
        RewardInfo[] costs = RewardHelper.Read(special);
        if (costs.Length == 0)
            throw new InvalidDataException("祖灵问卜召唤消耗配置缺失。");
        return costs;
    }

    /// <summary>抽取一条奖励：在指定祖灵池按 percent 权重随机选择。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="pool">祖灵编号 1..5。</param>
    /// <returns>本次抽中的奖励（未合并，保持配置顺序权重语义）。</returns>
    internal static PrimordialDrawRewardInfo Roll(GameConfig config, int pool)
    {
        JsonElement entries = RewardEntries(config, pool);
        List<(PrimordialDrawRewardInfo Reward, int Weight)> candidates = [];
        int total = 0;
        foreach (JsonElement entry in entries.EnumerateArray())
        {
            int type = Int(entry, "type", 0);
            int id = Int(entry, "id", 0);
            int count = Int(entry, "count", 0);
            int weight = Int(entry, "percent", 0);
            if (type != 1 || id <= 0 || count <= 0 || weight <= 0)
                throw new InvalidDataException("祖灵问卜奖励配置含无效条目。");
            if (weight > int.MaxValue - total)
                throw new InvalidDataException("祖灵问卜奖励权重合计溢出。");
            total += weight;
            candidates.Add((new PrimordialDrawRewardInfo { Type = type, Id = id, Count = count }, weight));
        }
        if (total <= 0 || candidates.Count == 0)
            throw new InvalidDataException("祖灵问卜奖励权重无效。");
        int roll = Random.Shared.Next(total);
        foreach ((PrimordialDrawRewardInfo reward, int weight) in candidates)
        {
            if (roll < weight)
                return reward;
            roll -= weight;
        }
        throw new InvalidDataException("祖灵问卜奖励权重抽取失败。");
    }

    /// <summary>问卜一次：校验开放/暂存上限，扣祈魂符，按当前祖灵权重抽取并暂存，写个人与全服记录。</summary>
    /// <param name="role">事务候选角色。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="nowUnixSeconds">当前 UTC Unix 秒（记录时间）。</param>
    /// <returns>本次抽中的奖励条目。</returns>
    internal static PrimordialDrawRewardInfo Draw(RoleInfo role, GameConfig config, int nowUnixSeconds)
    {
        RequireAccess(role);
        PrimordialDrawStateInfo state = State(role);
        int maxBag = MaxBagCount(config);
        if (state.Rewards.Count >= maxBag)
            throw new GameplayException("背包已满，请一键取出后再问卜。");
        RewardHelper.Consume(role, config, DrawCost(config));
        PrimordialDrawRewardInfo drawn = Roll(config, state.PoolId);
        state.Rewards.Add(drawn.Clone());
        PrimordialDrawLogInfo log = new()
        {
            Time = nowUnixSeconds,
            ActorName = role.Name ?? "",
            Rewards = [drawn.Clone()]
        };
        AppendLog(state.PersonalLogs, log);
        AppendLog(state.ServerLogs, log.Clone());
        return drawn;
    }

    /// <summary>追加记录并仅保留最近 MaxLogCount 条。</summary>
    /// <param name="logs">目标记录列表。</param>
    /// <param name="log">新记录。</param>
    private static void AppendLog(List<PrimordialDrawLogInfo> logs, PrimordialDrawLogInfo log)
    {
        logs.Add(log);
        while (logs.Count > MaxLogCount)
            logs.RemoveAt(0);
    }

    /// <summary>消耗目标祖灵池自身配置的召唤令，把当前祖灵提升到该目标（目标必须高于当前且配置了 specialCost）。</summary>
    /// <param name="role">事务候选角色。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="targetPool">目标祖灵编号 1..5。</param>
    internal static void PoolUp(RoleInfo role, GameConfig config, int targetPool)
    {
        RequireAccess(role);
        PrimordialDrawStateInfo state = State(role);
        if (targetPool < 1 || targetPool > 5 ||
            !config.Table("PrimordialDrawPoolConfig").TryGetProperty(Text(targetPool), out _) ||
            !config.Table("PrimordialRwardConfig").TryGetProperty(Text(targetPool), out _))
            throw new GameplayException("祖灵目标无效。");
        if (targetPool <= state.PoolId)
            throw new GameplayException("您当前的祖灵已经无比强大，无需使用该召唤令");
        // 召唤令只能指定声明了 specialCost 的祖灵（1460 仅池4 轩辕氏；池5 女娲氏无召唤令配置，界面无按钮）；
        // 防止用同一枚 150906 伪造 C80/225 跳到池2/3/5 并绕过池4 奖励口径。
        RewardHelper.Consume(role, config, PoolUpCost(config, targetPool));
        state.PoolId = targetPool;
    }

    /// <summary>
    /// 领取暂存奖励：index=0 领取全部，index=1..暂存数 领取对应条目；奖励按物品配置自动进入
    /// 主包/乾坤袋/魂印包（ItemConfig.bagType=20）。返回实际领取列表。
    /// </summary>
    /// <param name="role">事务候选角色。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="index">客户端 c2sPrimordialDrawFetchReward.index（0 为全部）。</param>
    /// <returns>本次领取并发放的奖励。</returns>
    internal static RewardInfo[] FetchReward(RoleInfo role, GameConfig config, int index)
    {
        RequireAccess(role);
        PrimordialDrawStateInfo state = State(role);
        if (state.Rewards.Count == 0)
            throw new GameplayException("当前没有可领取的祖灵问卜奖励。");
        if (index < 0 || index > state.Rewards.Count)
            throw new GameplayException("暂存奖励编号无效。");
        List<PrimordialDrawRewardInfo> taken;
        if (index == 0)
        {
            taken = state.Rewards;
            state.Rewards = [];
        }
        else
        {
            taken = [state.Rewards[index - 1]];
            state.Rewards.RemoveAt(index - 1);
        }
        RewardInfo[] rewards = taken.Select(reward => new RewardInfo(reward.Type, reward.Id, reward.Count)).ToArray();
        RewardHelper.Apply(role, config, rewards);
        return rewards;
    }

    /// <summary>校验问卜记录查询门槛与类型：需皇图霸业 1104 开放，logType 仅 1/2。</summary>
    /// <param name="role">角色事实。</param>
    /// <param name="logType">客户端 c2sPrimordialDrawRecord.logType。</param>
    internal static void RequireRecordAccess(RoleInfo role, int logType)
    {
        RequireAccess(role);
        if (logType is not (1 or 2))
            throw new GameplayException("记录类型无效。");
    }

    /// <summary>读取本角色的个人记录（logType=1）；全服记录统一通过 AggregateServerLogs 跨角色聚合。</summary>
    /// <param name="role">角色事实。</param>
    /// <param name="logType">客户端 c2sPrimordialDrawRecord.logType。</param>
    /// <returns>对应记录列表（按时间递增）。</returns>
    internal static List<PrimordialDrawLogInfo> Logs(RoleInfo role, int logType)
    {
        RequireRecordAccess(role, logType);
        PrimordialDrawStateInfo state = State(role);
        return logType == 1 ? state.PersonalLogs : state.ServerLogs;
    }

    /// <summary>
    /// 聚合全服问卜记录（logType=2）：合并本服所有角色存档中的 ServerLogs 与当前在线最新状态，
    /// 按时间升序仅保留最近 MaxLogCount(100) 条，与 PrimordialLogWin 展示上限一致。
    /// </summary>
    /// <param name="role">当前查询角色（会话权威事实）。</param>
    /// <param name="logType">客户端 c2sPrimordialDrawRecord.logType，必须为 2。</param>
    /// <param name="serverRoles">本服持久化角色快照与在线缓存合并结果。</param>
    /// <returns>跨角色聚合后的全服记录副本。</returns>
    internal static List<PrimordialDrawLogInfo> AggregateServerLogs(RoleInfo role, int logType,
        IEnumerable<RoleInfo> serverRoles)
    {
        if (logType != 2)
            throw new GameplayException("记录类型无效。");
        RequireRecordAccess(role, logType);
        Dictionary<long, List<PrimordialDrawLogInfo>> byActor = [];
        foreach (RoleInfo other in serverRoles)
        {
            PrimordialDrawStateInfo? state = other.Game.PrimordialDraw;
            if (state?.ServerLogs is not null)
                byActor[other.ActorId] = state.ServerLogs;
        }
        // 当前会话角色用内存最新状态覆盖（持久化快照可能落后于已提交但尚未落库的问卜记录）。
        byActor[role.ActorId] = State(role).ServerLogs;
        return byActor.Values.SelectMany(logs => logs)
            .OrderBy(log => log.Time).ThenBy(log => log.ActorName, StringComparer.Ordinal)
            .TakeLast(MaxLogCount).Select(log => log.Clone()).ToList();
    }

    /// <summary>编码 S80/223 与 S80/224 共用的 s2cPrimordialDrawInfo / s2cPrimordialDraw {poolId, rewards}。</summary>
    /// <param name="state">祖灵问卜状态。</param>
    /// <returns>Protobuf 消息体。</returns>
    internal static byte[] DrawInfoState(PrimordialDrawStateInfo state) => PacketHelper.Write(output =>
    {
        PacketHelper.Int(output, 1, state.PoolId);
        foreach (PrimordialDrawRewardInfo reward in state.Rewards)
            PacketHelper.Nested(output, 2, RewardState(reward));
    });

    /// <summary>编码 S80/225 s2cPrimordialDrawPoolUp {poolId}。</summary>
    /// <param name="poolId">提升后的祖灵编号。</param>
    /// <returns>Protobuf 消息体。</returns>
    internal static byte[] PoolUpState(int poolId) => PacketHelper.Write(output =>
        PacketHelper.Int(output, 1, poolId));

    /// <summary>编码 S80/226 s2cPrimordialDrawRecord {logType, list: primordialDrawRecordProto[]}。</summary>
    /// <param name="logType">记录类型 1=个人 2=全服。</param>
    /// <param name="logs">记录列表（按时间递增）。</param>
    /// <returns>Protobuf 消息体。</returns>
    internal static byte[] RecordState(int logType, List<PrimordialDrawLogInfo> logs) => PacketHelper.Write(output =>
    {
        PacketHelper.Int(output, 1, logType);
        foreach (PrimordialDrawLogInfo log in logs)
            PacketHelper.Nested(output, 2, PacketHelper.Write(entry =>
            {
                PacketHelper.Int(entry, 1, log.Time);
                PacketHelper.Text(entry, 2, log.ActorName);
                foreach (PrimordialDrawRewardInfo reward in log.Rewards)
                    PacketHelper.Nested(entry, 3, RewardState(reward));
            }));
    });

    /// <summary>编码客户端 rewardProto {type, id, count}。</summary>
    /// <param name="reward">奖励条目。</param>
    /// <returns>Protobuf 消息体。</returns>
    private static byte[] RewardState(PrimordialDrawRewardInfo reward) => PacketHelper.Write(output =>
    {
        PacketHelper.Int(output, 1, reward.Type);
        PacketHelper.Int(output, 2, reward.Id);
        PacketHelper.Int(output, 3, reward.Count);
    });

    /// <summary>保存前校验祖灵问卜持久化状态，拒绝被篡改或越界的数据。</summary>
    /// <param name="role">待保存角色。</param>
    /// <param name="config">固定客户端配置。</param>
    internal static void Validate(RoleInfo role, GameConfig config)
    {
        PrimordialDrawStateInfo state = State(role);
        if (state.Rewards is null || state.PersonalLogs is null || state.ServerLogs is null)
            throw new InvalidDataException("祖灵问卜存档列表缺失。");
        if (state.PoolId < 1 || state.PoolId > 5 ||
            !config.Table("PrimordialDrawPoolConfig").TryGetProperty(Text(state.PoolId), out _) ||
            !config.Table("PrimordialRwardConfig").TryGetProperty(Text(state.PoolId), out _))
            throw new InvalidDataException("祖灵问卜当前祖灵编号无效。");
        int maxBag = MaxBagCount(config);
        if (state.Rewards.Count > maxBag)
            throw new InvalidDataException("祖灵问卜暂存奖励超过上限。");
        foreach (PrimordialDrawRewardInfo reward in state.Rewards)
            ValidateReward(config, reward);
        ValidateLogs(config, state.PersonalLogs);
        ValidateLogs(config, state.ServerLogs);
    }

    /// <summary>校验记录列表：数量上限、时间、角色名与每条记录奖励。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="logs">记录列表。</param>
    private static void ValidateLogs(GameConfig config, List<PrimordialDrawLogInfo> logs)
    {
        if (logs.Count > MaxLogCount)
            throw new InvalidDataException("祖灵问卜记录数量超过上限。");
        foreach (PrimordialDrawLogInfo log in logs)
        {
            if (log is null || log.Time < 0 || log.ActorName is null || log.ActorName.Length > 64 ||
                log.Rewards is null || log.Rewards.Count is < 1 or > MaxLogCount)
                throw new InvalidDataException("祖灵问卜记录条目无效。");
            foreach (PrimordialDrawRewardInfo reward in log.Rewards)
                ValidateReward(config, reward);
        }
    }

    /// <summary>校验单条奖励：仅支持物品类型 1，数量与物品编号必须存在。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="reward">奖励条目。</param>
    private static void ValidateReward(GameConfig config, PrimordialDrawRewardInfo reward)
    {
        if (reward is null || reward.Type != 1 || reward.Id <= 0 || reward.Count <= 0 ||
            !config.Table("ItemConfig").TryGetProperty(reward.Id.ToString(CultureInfo.InvariantCulture), out _))
            throw new InvalidDataException("祖灵问卜奖励存档条目无效。");
    }

    /// <summary>读取 JSON 整数属性。</summary>
    /// <param name="row">配置行。</param>
    /// <param name="name">属性名。</param>
    /// <param name="fallback">属性缺失时的默认值。</param>
    /// <returns>整数值。</returns>
    internal static int Int(JsonElement row, string name, int fallback)
    {
        if (!row.TryGetProperty(name, out JsonElement value))
            return fallback;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number)
            ? number : throw new InvalidDataException($"祖灵问卜配置字段 {name} 不是有效整数。");
    }

    /// <summary>生成固定文化配置键。</summary>
    /// <param name="value">编号。</param>
    /// <returns>十进制文本。</returns>
    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);
}
