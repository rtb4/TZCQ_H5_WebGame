using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 跨服战令（客户端 BattlePassCC：系统9的S2C/C2S 82）的周期、经验、三档领取与付费购买。
/// </summary>
/// <remarks>
/// 原服两个档位走充值通道（RechargeListConfig[387]=30元、[388]=98元），本服没有支付通道，
/// 因此改成本服“黄金”抵扣：价格取商品配置的rmb，1黄金抵1元，与每日必买等礼包同一套
/// VoucherHelper 单币足额规则（绑定黄金270092、黄金270085、如意宝钱270086，不混币）。
/// 经验来源与原服一致：taskType 120 任务奖励里的道具100024只转成战令经验，不再入包。
/// 协议正文是固定客户端的readInt/readDouble布局，不是Protobuf：
/// 三个int（round/level/exp）、double endTime、int档位数，
/// 每档再接 int档位号、int段数、每段(int 32级段号, double 位图)。
/// </remarks>
internal static class CrossBattlePassHelper
{
    /// <summary>PackageID.Task：跨服战令与国战战令共用系统9，82为本系统专用消息号。</summary>
    internal const byte SystemId = 9;
    internal const byte InfoMessage = 82;

    /// <summary>客户端跨服战令购买使用的充值类型（RechargePullConf 里 387/388 记为 type33、params0）。</summary>
    internal const int RechargeType = 33;

    /// <summary>任务奖励里代表战令经验的道具，沿用客户端经验分流口径。</summary>
    internal const int ExperienceItemId = 100024;

    /// <summary>本服替代充值的“黄金”抵扣：1黄金抵1元，按VoucherHelper三币优先级单币足额扣除。</summary>
    internal const long VoucherPerRmb = 1;

    internal const int FreeType = 1;
    internal const int AdvancedType = 2;
    internal const int SupremeType = 3;
    internal const int AdvancedBit = 1;
    internal const int SupremeBit = 2;

    /// <summary>客户端hadGotReward按32级一段压缩位图。</summary>
    private const int SegmentLevels = 32;

    /// <summary>至尊购买按CrossBattlePassbaseConfig.buyTips承诺的直升等级。</summary>
    private const int SupremeFreeLevels = 10;

    /// <summary>按30天周期初始化轮次与截止时间；周期切换时清空上一轮进度与购买资格。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置与本服开服事实。</param>
    /// <returns>当前轮次状态。</returns>
    internal static CrossBattlePassStateInfo Ensure(RoleInfo role, GameConfig config)
    {
        int days = RoundDays(config);
        int cycle = checked((Math.Max(1, config.ServerOpenDay) - 1) / days + 1);
        int[] rounds = Rounds(config);
        int round = rounds[(cycle - 1) % rounds.Length];
        DateTime localDate = config.ServerOpenTime.ToOffset(TimeSpan.FromHours(8)).Date
            .AddDays(checked((cycle - 1) * days));
        long endTime = new DateTimeOffset(localDate.AddDays(days), TimeSpan.FromHours(8)).ToUnixTimeSeconds();
        CrossBattlePassStateInfo state = role.Game.CrossBattlePass;
        if (state.PassCycle != cycle || state.Round != round)
        {
            // 新一轮只认本轮的购买与领取事实，旧轮次进度不能顺延。
            state = role.Game.CrossBattlePass = new CrossBattlePassStateInfo
            {
                PassCycle = cycle, Round = round, EndTime = endTime
            };
        }
        else
            state.EndTime = endTime;
        return state;
    }

    /// <summary>读取roundDay并拒绝非法周期，避免建立虚构轮次。</summary>
    /// <param name="config">固定配置。</param><returns>正数周期天数。</returns>
    internal static int RoundDays(GameConfig config)
    {
        JsonElement baseConfig = config.Table("CrossBattlePassbaseConfig");
        if (!baseConfig.TryGetProperty("roundDay", out JsonElement value) ||
            !value.TryInt32(out int days) || days is <= 0 or > 366)
            throw new InvalidDataException("跨服战令roundDay配置无效。");
        return days;
    }

    /// <summary>读取配置中的轮次键并升序排列。</summary>
    /// <param name="config">固定配置。</param><returns>至少一个轮次号。</returns>
    internal static int[] Rounds(GameConfig config)
    {
        int[] rounds = [.. config.Table("CrossBattlePassConfig").EnumerateObject()
            .Where(pair => int.TryParse(pair.Name, out _))
            .Select(pair => int.Parse(pair.Name, CultureInfo.InvariantCulture)).Order()];
        if (rounds.Length == 0) throw new InvalidDataException("跨服战令轮次配置为空。");
        return rounds;
    }

    /// <summary>读取某轮的全部等级行。</summary>
    /// <param name="config">固定配置。</param><param name="round">轮次号。</param>
    /// <returns>以等级字符串索引的配置对象。</returns>
    internal static JsonElement LevelRows(GameConfig config, int round) =>
        config.TryEntry("CrossBattlePassConfig", round,
            out JsonElement rows) ? rows : throw new GameplayException("跨服战令轮次配置不存在。");

    /// <summary>本轮最高等级。</summary>
    /// <param name="config">固定配置。</param><param name="round">轮次号。</param><returns>配置等级上限。</returns>
    internal static int MaxLevel(GameConfig config, int round) =>
        LevelRows(config, round).EnumerateObject()
            .Select(pair => CombatEffectHelper.Number(pair.Value, "level")).Max();

    /// <summary>按等级经验成本推进等级，超出上限的经验不再累计。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="amount">正数经验。</param>
    internal static void AddExperience(RoleInfo role, GameConfig config, long amount)
    {
        if (amount <= 0) throw new GameplayException("战令经验必须大于零。");
        CrossBattlePassStateInfo state = Ensure(role, config);
        Promote(state, config, amount);
    }

    /// <summary>仅在真实任务族120的奖励里分流经验道具，其余任务族原样返回。</summary>
    /// <param name="role">候选角色。</param><param name="config">任务与战令配置。</param>
    /// <param name="taskType">服务端确认的任务族。</param><param name="rewards">任务原始奖励。</param>
    /// <returns>扣除战令经验道具后的奖励。</returns>
    internal static RewardInfo[] RouteTaskRewards(RoleInfo role, GameConfig config, int taskType,
        IEnumerable<RewardInfo> rewards)
    {
        RewardInfo[] values = rewards.ToArray();
        if (taskType != TaskGroup(config)) return values;
        long experience = values.Where(reward => reward.Type == 1 && reward.Id == ExperienceItemId)
            .Sum(reward => reward.Count);
        if (experience > 0)
        {
            CrossBattlePassStateInfo state = Ensure(role, config);
            Promote(state, config, experience);
        }
        return values.Where(reward => reward.Type != 1 || reward.Id != ExperienceItemId).ToArray();
    }

    /// <summary>领取指定等级三档奖励：免费恒可领，高级与至尊按购买位图判定。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="round">客户端当前轮次。</param><param name="levels">请求等级集合。</param>
    internal static void Claim(RoleInfo role, GameConfig config, int round, IEnumerable<int> levels)
    {
        CrossBattlePassStateInfo state = Ensure(role, config);
        int[] requested = levels.ToArray();
        if (round != state.Round || requested.Length is < 1 or > 200 ||
            requested.Any(level => level <= 0) || requested.Distinct().Count() != requested.Length)
            throw new GameplayException("战令奖励请求的轮次或等级无效。");
        JsonElement rows = LevelRows(config, state.Round);
        foreach (int level in requested.Order())
        {
            if (level > state.Level) throw new GameplayException("战令等级不足，奖励尚未解锁。");
            if (!rows.TryGetProperty(level.ToString(CultureInfo.InvariantCulture), out JsonElement row))
                throw new GameplayException("该战令等级没有配置。");
            bool granted = false;
            if (state.FreeClaimed.Add(level))
            {
                if (Apply(row, "freeAward", role, config)) granted = true;
                else state.FreeClaimed.Remove(level);
            }
            if ((state.Bought & AdvancedBit) != 0 && state.AdvancedClaimed.Add(level))
            {
                if (Apply(row, "advancedAward", role, config)) granted = true;
                else state.AdvancedClaimed.Remove(level);
            }
            if ((state.Bought & SupremeBit) != 0 && state.SupremeClaimed.Add(level))
            {
                if (Apply(row, "supremeAward", role, config)) granted = true;
                else state.SupremeClaimed.Remove(level);
            }
            // 客户端只会提交可领取的等级；全档都已领过时静默跳过而不是报错。
            if (!granted && !HasAward(row, "freeAward")) continue;
        }
    }

    /// <summary>判断支付编号是否为本轮的两档付费战令商品（高级387/至尊388）。</summary>
    /// <param name="config">固定配置。</param><param name="payId">支付编号。</param><returns>属于战令商品时为真。</returns>
    internal static bool IsPayId(GameConfig config, int payId)
    {
        JsonElement baseConfig = config.Table("CrossBattlePassbaseConfig");
        return payId == CombatEffectHelper.Number(baseConfig, "advancedPayId") ||
            payId == CombatEffectHelper.Number(baseConfig, "supremePayId");
    }

    /// <summary>把客户端 type33 的战令购买请求解析成唯一商品，价格取支付表的 rmb。</summary>
    /// <param name="role">权威角色或独立候选。</param><param name="config">固定配置。</param>
    /// <param name="payId">支付编号。</param><returns>type33 的战令商品。</returns>
    /// <remarks>
    /// 原生面板购买战令走的是 RechargePullConf[387/388] 的 type33、params0，
    /// 服务端此前把它当普通直购兜底只发元宝，表现为“买完战令只到账元宝、战令没激活”。
    /// </remarks>
    internal static RechargePurchaseProduct Resolve(RoleInfo role, GameConfig config, int payId)
    {
        if (payId <= 0 || role.PersonalOpenDay <= 0 || !IsPayId(config, payId))
            throw new GameplayException("跨服战令商品无效或尚未开放。");
        long rmb = Price(config, payId);
        if (rmb <= 0 || rmb > int.MaxValue)
            throw new GameplayException("跨服战令价格配置无效。");
        return new RechargePurchaseProduct(payId, RechargeType, 0, payId, rmb);
    }

    /// <summary>购买前核对档位尚未激活，重复购买直接拒绝。</summary>
    /// <param name="role">权威角色或独立候选。</param><param name="config">固定配置。</param><param name="payId">支付编号。</param>
    internal static void ValidatePurchase(RoleInfo role, GameConfig config, int payId)
    {
        if (!IsPayId(config, payId))
            throw new GameplayException("跨服战令商品无效。");
        CrossBattlePassStateInfo state = Ensure(role, config);
        JsonElement baseConfig = config.Table("CrossBattlePassbaseConfig");
        int bit = payId == CombatEffectHelper.Number(baseConfig, "advancedPayId") ? AdvancedBit : SupremeBit;
        if ((state.Bought & bit) != 0)
            throw new GameplayException("该档战令已经购买。");
    }

    /// <summary>黄金抵扣购买付费战令：至尊含高级并按配置承诺直升十级。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="payId">RechargeListConfig中的商品号。</param>
    internal static void Buy(RoleInfo role, GameConfig config, int payId)
    {
        CrossBattlePassStateInfo state = Ensure(role, config);
        JsonElement baseConfig = config.Table("CrossBattlePassbaseConfig");
        int advanced = CombatEffectHelper.Number(baseConfig, "advancedPayId");
        int supreme = CombatEffectHelper.Number(baseConfig, "supremePayId");
        if (payId != advanced && payId != supreme)
            throw new GameplayException("跨服战令商品无效。");
        int bit = payId == advanced ? AdvancedBit : SupremeBit;
        if ((state.Bought & bit) != 0)
            throw new GameplayException("该档战令已经购买。");
        long amount = Price(config, payId);
        // 与每日必买一致：先按三币优先级选定唯一足额币种，再在同一候选内扣除。
        int voucher = VoucherHelper.Select(role, amount);
        VoucherHelper.Consume(role, config, voucher, amount);
        state.Bought |= bit;
        if (bit == SupremeBit)
        {
            // buyTips承诺“购买至尊战令可免费赠送高级战令并获得直升10级”。
            state.Bought |= AdvancedBit;
            state.Level = Math.Min(MaxLevel(config, state.Round), state.Level + SupremeFreeLevels);
            state.Experience = 0;
        }
    }

    /// <summary>按商品配置的rmb折算黄金数量，缺失时拒绝成交。</summary>
    /// <param name="config">固定配置。</param><param name="payId">商品号。</param><returns>正整数黄金数量。</returns>
    internal static long Price(GameConfig config, int payId)
    {
        if (!config.TryEntry("RechargeListConfig", payId,
                out JsonElement product) || !product.TryGetProperty("rmb", out JsonElement rmb) ||
            !rmb.TryInt32(out int value) || value <= 0)
            throw new GameplayException("跨服战令商品价格配置缺失。");
        return checked(value * VoucherPerRmb);
    }

    /// <summary>编码S9/82：轮次、等级、经验、截止时间与各已购档位的32级段位图。</summary>
    /// <param name="role">已初始化状态的角色。</param><param name="config">固定配置。</param>
    /// <returns>82正文。</returns>
    internal static byte[] Info(RoleInfo role, GameConfig config)
    {
        CrossBattlePassStateInfo state = Ensure(role, config);
        using GameByteWriter writer = new();
        writer.Int(state.Round == 0 ? 1 : state.Round);
        writer.Int(state.Level);
        writer.Int(state.Experience);
        writer.Double(state.EndTime);
        bool advanced = (state.Bought & AdvancedBit) != 0;
        bool supreme = (state.Bought & SupremeBit) != 0;
        writer.Int(1 + (advanced ? 1 : 0) + (supreme ? 1 : 0));
        WriteType(writer, FreeType, state.FreeClaimed);
        if (advanced) WriteType(writer, AdvancedType, state.AdvancedClaimed);
        if (supreme) WriteType(writer, SupremeType, state.SupremeClaimed);
        return writer.ToArray();
    }

    /// <summary>写入一个档位的领取位图：段数、段号与位图值。</summary>
    /// <param name="writer">正文写入器。</param><param name="type">档位号。</param><param name="claimed">已领等级。</param>
    private static void WriteType(GameByteWriter writer, int type, HashSet<int> claimed)
    {
        IGrouping<int, int>[] segments = [.. claimed.Order().GroupBy(level => (level - 1) / SegmentLevels + 1)];
        writer.Int(type);
        writer.Int(segments.Length);
        foreach (IGrouping<int, int> segment in segments)
        {
            long mask = segment.Aggregate(0L, (bits, level) => bits | (1L << ((level - 1) % SegmentLevels)));
            writer.Int(segment.Key);
            writer.Double(mask);
        }
    }

    /// <summary>应用某一档奖励；配置为空时返回false表示该档无奖励。</summary>
    /// <param name="row">等级配置行。</param><param name="field">奖励字段名。</param>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <returns>确实发放了奖励时为真。</returns>
    private static bool Apply(JsonElement row, string field, RoleInfo role, GameConfig config)
    {
        if (!row.TryGetProperty(field, out JsonElement awards) || awards.ValueKind != JsonValueKind.Array ||
            awards.GetArrayLength() == 0) return false;
        RewardHelper.Apply(role, config, RewardHelper.Read(awards));
        return true;
    }

    /// <summary>判断配置行是否配置了某档奖励。</summary>
    /// <param name="row">等级配置行。</param><param name="field">奖励字段名。</param><returns>有非空奖励时为真。</returns>
    private static bool HasAward(JsonElement row, string field) =>
        row.TryGetProperty(field, out JsonElement awards) && awards.ValueKind == JsonValueKind.Array &&
        awards.GetArrayLength() > 0;

    /// <summary>按等级经验成本推进，保留溢出经验在下一级，达到上限后丢弃。</summary>
    /// <param name="state">当前状态。</param><param name="config">固定配置。</param><param name="amount">正数经验。</param>
    private static void Promote(CrossBattlePassStateInfo state, GameConfig config, long amount)
    {
        JsonElement rows = LevelRows(config, state.Round);
        int max = MaxLevel(config, state.Round);
        long remaining = amount;
        while (remaining > 0 && state.Level < max)
        {
            if (!rows.TryGetProperty(state.Level.ToString(CultureInfo.InvariantCulture), out JsonElement row))
                break;
            int cost = CombatEffectHelper.Number(row, "exp");
            if (cost <= 0) break;
            int needed = Math.Max(0, cost - state.Experience);
            if (remaining < needed)
            {
                state.Experience = checked(state.Experience + (int)remaining);
                remaining = 0;
            }
            else
            {
                remaining -= needed;
                state.Level++;
                state.Experience = 0;
            }
        }
    }

    /// <summary>读取baseConfig的任务族，缺失时按120处理，避免经验静默丢失。</summary>
    /// <param name="config">固定配置。</param><returns>战令经验对应的taskType。</returns>
    private static int TaskGroup(GameConfig config)
    {
        int value = CombatEffectHelper.Number(config.Table("CrossBattlePassbaseConfig"), "taskType");
        return value > 0 ? value : 120;
    }
}
