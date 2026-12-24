using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 荒古宝阁（客户端 ReXueLotterySys，系统号 82 = PackageID.ReXueLottery）的信息、抽奖、达标奖励、
/// 荒古圣境与抽奖记录。服务端此前完全不响应 82，面板只能空转。
/// 客户端协议依据 9589ea2b96...js 内的 pbjs 定义：
/// s2cHolyEquipDrawInfo 1 round / 2 luckyPoint / 3 bgDrawCnt / 4 bgDiaDrawCnt / 5 reachAwardedIdx /
/// 6 roundEndTime / 7 holyAwardedIdx；c2sHolyEquipBgDraw 1 drawType / 2 drawCnt；
/// s2cHolyEquipBgDraw 1 drawType / 2 bgDrawCnt / 3 bgDiaDrawCnt / 4 luckyPoint / 5 rewards；
/// c2sHolyEquipReachAward 1 index；s2cHolyEquipHolyDraw 1 rewardIdx；
/// 三个记录包与商店包都以 field1 的 list / buyList 承载。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>绑定荒古宝阁的信息、抽奖、达标、圣境、记录与商店请求。</summary>
    private void RegisterHolyEquipDrawHandlers()
    {
        RegisterBinary(HolyEquipDrawHelper.SystemId, 1, SendHolyEquipInfoAsync);
        RegisterBinary(HolyEquipDrawHelper.SystemId, 2, DrawHolyEquipAsync);
        RegisterBinary(HolyEquipDrawHelper.SystemId, 3, ClaimHolyEquipReachAsync);
        RegisterBinary(HolyEquipDrawHelper.SystemId, 4, DrawHolyEquipSanctumAsync);
        RegisterBinary(HolyEquipDrawHelper.SystemId, 5, SendHolyEquipSelfRecordAsync);
        RegisterBinary(HolyEquipDrawHelper.SystemId, 6, SendHolyEquipBigRecordAsync);
        RegisterBinary(HolyEquipDrawHelper.SystemId, 7, SendHolyEquipSanctumRecordAsync);
        RegisterBinary(HolyEquipDrawHelper.SystemId, 8, SendHolyEquipShopAsync);
    }

    /// <summary>把荒古宝阁奖励按归属投放：圣装与荒古材料进荒古背包16，货币与其他奖励维持原规则。</summary>
    /// <remarks>
    /// 客户端荒古面板的“荒古背包”页签只读 BagType.ReXueLottery(16)，落进主背包的圣装在那里
    /// 一件都看不到；玩家要求抽到的物品先进荒古背包，需要时再手动取到主背包。
    /// </remarks>
    /// <param name="role">事务内角色候选。</param>
    /// <param name="rewards">本次奖励列表。</param>
    private void ApplyHolyRewards(RoleInfo role, IEnumerable<RewardInfo> rewards)
    {
        foreach (RewardInfo reward in rewards)
            RewardHelper.Apply(role, config, [reward],
                reward.Type == 1 && BagHelper.IsHolyEquipItem(config, reward.Id) ? 16 : 1);
    }

    /// <summary>下发期次、幸运值、累计抽奖次数、本期货币抽次数与已领索引。</summary>
    /// <param name="session">当前会话。</param><param name="body">客户端正文，未使用。</param>
    /// <returns>82/1 发送完成的任务。</returns>
    private Task SendHolyEquipInfoAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        return SendAsync(session, HolyEquipDrawHelper.SystemId, 1,
            HolyEquipDrawHelper.InfoBody(role, config));
    }

    /// <summary>处理一次抽奖：核对消耗、按权重抽格、累计幸运值并在满值时送出保底剑甲。</summary>
    /// <param name="session">当前会话。</param><param name="body">c2sHolyEquipBgDraw 正文。</param>
    /// <returns>82/2 处理完成的任务。</returns>
    private async Task DrawHolyEquipAsync(ClientSession session, byte[] body)
    {
        Dictionary<int, object> fields = PacketHelper.Read(body);
        int drawType = PacketHelper.Int(fields, 1);
        int drawCnt = PacketHelper.Int(fields, 2);
        if (drawType is not (1 or 2))
            throw new GameplayException("抽奖方式无效。");
        if (drawCnt <= 0)
            drawCnt = 1;
        if (drawCnt is not (1 or 10))
            throw new GameplayException("抽奖次数无效。");
        RoleInfo before = roles.Get(session);
        HolyEquipState state = HolyEquipDrawHelper.Read(before, config);
        if (drawType == 1 && state.DiaCount + drawCnt > HolyEquipDrawHelper.CurrencyLimit(config, state.Round))
            throw new GameplayException("本期货币抽奖次数已用完。");
        RewardInfo[] costs = HolyEquipDrawHelper.Cost(config, state, drawType, drawCnt);
        if (costs.Length == 0)
            throw new GameplayException("该抽奖方式的消耗配置缺失。");
        if (drawType == 1)
        {
            long left = RewardHelper.Available(before, config, 33);
            long need = costs.Where(item => item.Type == 0).Sum(item => item.Count);
            if (need > 0 && left < need)
                throw new GameplayException("灵符不足，无法抽奖。");
        }
        List<RewardInfo> rewards = [];
        int lucky = state.Lucky;
        int count = state.Count;
        int diaCount = state.DiaCount;
        for (int take = 0; take < drawCnt; take++)
        {
            int index = HolyEquipDrawHelper.RollIndex(config, state.Round, count);
            rewards.AddRange(HolyEquipDrawHelper.Dampen(config, HolyEquipDrawHelper.DrawRewards(config, state.Round, index)));
            count++;
            if (drawType == 1)
                diaCount++;
            lucky = HolyEquipDrawHelper.AccumulateLucky(config, state.Round, ref lucky, rewards);
        }
        int finalLucky = lucky;
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            RewardHelper.Consume(candidate, config, costs);
            ApplyHolyRewards(candidate, rewards);
            HolyEquipDrawHelper.Save(candidate, state.Round, state.EndTime, count, diaCount, finalLucky);
        });
        await SendItemChangesAsync(session, before, after);
        foreach (int bag in new[] { 1, 16 })
            await SendBagAsync(session, after, bag);
        await SendAsync(session, HolyEquipDrawHelper.SystemId, 2, PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, drawType);
            PacketHelper.Int(output, 2, count);
            PacketHelper.Int(output, 3, diaCount);
            PacketHelper.Int(output, 4, finalLucky);
            foreach (RewardInfo reward in rewards)
                PacketHelper.Nested(output, 5, HolyEquipDrawHelper.RewardBody(reward));
        }));
        await SendAsync(session, HolyEquipDrawHelper.SystemId, 1,
            HolyEquipDrawHelper.InfoBody(roles.Get(session), config));
    }

    /// <summary>领取抽奖次数达标奖励，并把索引记入已领位掩码。</summary>
    /// <param name="session">当前会话。</param><param name="body">c2sHolyEquipReachAward 正文。</param>
    /// <returns>82/3 处理完成的任务。</returns>
    private async Task ClaimHolyEquipReachAsync(ClientSession session, byte[] body)
    {
        Dictionary<int, object> fields = PacketHelper.Read(body);
        int index = PacketHelper.Int(fields, 1);
        RoleInfo before = roles.Get(session);
        HolyEquipState state = HolyEquipDrawHelper.Read(before, config);
        if (index <= 0)
            throw new GameplayException("奖励档位无效。");
        if ((state.ReachMask & (1 << index)) != 0)
            throw new GameplayException("该档奖励已领取。");
        int need = HolyEquipDrawHelper.ReachNeed(config, state.Round, index);
        if (need <= 0)
            throw new GameplayException("该档奖励尚未配置。");
        if (state.Count < need)
            throw new GameplayException("抽奖次数不足，无法领取。");
        RewardInfo[] rewards = HolyEquipDrawHelper.ReachRewards(config, state.Round, index);
        if (rewards.Length == 0)
            throw new GameplayException("该档奖励配置为空。");
        int mask = state.ReachMask | (1 << index);
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            ApplyHolyRewards(candidate, rewards);
            HolyEquipDrawHelper.SaveReach(candidate, mask);
        });
        await SendItemChangesAsync(session, before, after);
        foreach (int bag in new[] { 1, 16 })
            await SendBagAsync(session, after, bag);
        await SendAsync(session, HolyEquipDrawHelper.SystemId, 1,
            HolyEquipDrawHelper.InfoBody(roles.Get(session), config));
    }

    /// <summary>进行荒古圣境抽奖：每满 50 次普通抽奖攒一次，抽一个未获得的格子。</summary>
    /// <param name="session">当前会话。</param><param name="body">客户端正文，未使用。</param>
    /// <returns>82/4 处理完成的任务。</returns>
    private async Task DrawHolyEquipSanctumAsync(ClientSession session, byte[] body)
    {
        RoleInfo before = roles.Get(session);
        HolyEquipState state = HolyEquipDrawHelper.Read(before, config);
        List<int> left = HolyEquipDrawHelper.SanctumLeft(config, state);
        if (left.Count == 0)
            throw new GameplayException("暂无可抽取的圣境奖励。");
        int pick = left[Random.Shared.Next(left.Count)];
        RewardInfo[] rewards = HolyEquipDrawHelper.DrawRewards(config, state.Round, pick);
        if (rewards.Length == 0)
            throw new GameplayException("圣境奖励配置为空。");
        int mask = state.HolyMask | (1 << pick);
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            ApplyHolyRewards(candidate, rewards);
            HolyEquipDrawHelper.SaveHoly(candidate, mask);
        });
        await SendItemChangesAsync(session, before, after);
        foreach (int bag in new[] { 1, 16 })
            await SendBagAsync(session, after, bag);
        await SendAsync(session, HolyEquipDrawHelper.SystemId, 4, PacketHelper.Write(output =>
            PacketHelper.Int(output, 1, pick)));
        await SendAsync(session, HolyEquipDrawHelper.SystemId, 1,
            HolyEquipDrawHelper.InfoBody(roles.Get(session), config));
    }

    /// <summary>回空列表，避免个人抽奖记录面板报错。</summary>
    /// <param name="session">当前会话。</param><param name="body">客户端正文，未使用。</param>
    /// <returns>82/5 发送完成的任务。</returns>
    private Task SendHolyEquipSelfRecordAsync(ClientSession session, byte[] body) =>
        SendAsync(session, HolyEquipDrawHelper.SystemId, 5, PacketHelper.Write(_ => { }));

    /// <summary>回空列表，避免全服大赏记录面板报错。</summary>
    /// <param name="session">当前会话。</param><param name="body">客户端正文，未使用。</param>
    /// <returns>82/6 发送完成的任务。</returns>
    private Task SendHolyEquipBigRecordAsync(ClientSession session, byte[] body) =>
        SendAsync(session, HolyEquipDrawHelper.SystemId, 6, PacketHelper.Write(_ => { }));

    /// <summary>回空列表，避免圣境记录面板报错。</summary>
    /// <param name="session">当前会话。</param><param name="body">客户端正文，未使用。</param>
    /// <returns>82/7 发送完成的任务。</returns>
    private Task SendHolyEquipSanctumRecordAsync(ClientSession session, byte[] body) =>
        SendAsync(session, HolyEquipDrawHelper.SystemId, 7, PacketHelper.Write(_ => { }));

    /// <summary>回当前期次荒古特惠各档位的已购次数；面板据此显示限购余量。</summary>
    /// <param name="session">当前会话。</param><param name="body">客户端正文，未使用。</param>
    /// <returns>82/8 发送完成的任务。</returns>
    private Task SendHolyEquipShopAsync(ClientSession session, byte[] body) =>
        SendAsync(session, HolyEquipDrawHelper.SystemId, 8,
            HolyEquipShopHelper.ShopBody(roles.Get(session), config));
}

/// <summary>荒古宝阁的期次推进、消耗计算、权重抽格与状态读写。</summary>
internal static class HolyEquipDrawHelper
{
    /// <summary>PackageID.ReXueLottery。</summary>
    internal const byte SystemId = 82;

    private const string RoundKey = "holy:round";
    private const string EndKey = "holy:end";
    private const string CountKey = "holy:cnt";
    private const string DiaKey = "holy:cur";
    private const string LuckyKey = "holy:lucky";
    private const string ReachKey = "holy:reach";
    private const string HolyKey = "holy:holy";
    /// <summary>灵符抽奖次数的所属日；跨日即清零次数，与 costCount1 的“每日可用”口径一致。</summary>
    private const string DiaDayKey = "holy:dia-day";

    /// <summary>读取当前期次状态；过期期次在读取时按配置天数滚到下一期。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定客户端配置。</param>
    /// <returns>期次、计数、幸运值与已领位掩码。</returns>
    internal static HolyEquipState Read(RoleInfo role, GameConfig config)
    {
        int rounds = RoundCount(config);
        int round = role.Game.Counters.GetValueOrDefault(RoundKey);
        if (round < 1 || round > rounds)
            round = 1;
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        int end = role.Game.Counters.GetValueOrDefault(EndKey);
        int count = Math.Max(0, role.Game.Counters.GetValueOrDefault(CountKey));
        int dia = Math.Max(0, role.Game.Counters.GetValueOrDefault(DiaKey));
        // costCount1 是“每日可用灵符次数”，原实现只在一整期结束时清零，
        // 第二天继续沿用昨天的次数，表现为“灵符开启第二天不重置”。
        if (role.Game.Counters.GetValueOrDefault(DiaDayKey) != ItemUseCountHelper.CurrentDay())
            dia = 0;
        int lucky = Math.Max(0, role.Game.Counters.GetValueOrDefault(LuckyKey));
        int reach = role.Game.Counters.GetValueOrDefault(ReachKey);
        int holy = role.Game.Counters.GetValueOrDefault(HolyKey);
        if (end <= 0)
        {
            end = checked((int)(now + RoundDays(config) * 86400L));
        }
        else if (now >= end)
        {
            int span = Math.Max(1, rounds);
            int advance = checked((int)Math.Min(span, (now - end) / Math.Max(1, RoundDays(config) * 86400L) + 1));
            round = (round - 1 + advance) % span + 1;
            end = checked((int)(now + RoundDays(config) * 86400L));
            count = 0;
            dia = 0;
            lucky = 0;
            reach = 0;
            holy = 0;
        }
        return new HolyEquipState(round, end, count, dia, lucky, reach, holy);
    }

    /// <summary>期次总数（HolyEquipDrawRoundConfig 的条目数）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>期次数量，至少为一。</returns>
    internal static int RoundCount(GameConfig config)
    {
        JsonElement table = config.Table("HolyEquipDrawRoundConfig");
        if (table.ValueKind != JsonValueKind.Object)
            return 1;
        int count = table.EnumerateObject().Count(entry => entry.Value.ValueKind == JsonValueKind.Object);
        return Math.Max(1, count);
    }

    /// <summary>单期持续天数（HolyEquipDrawMiscConfig.roundDays）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>天数，缺省十五。</returns>
    internal static int RoundDays(GameConfig config) =>
        Math.Max(1, Number(config.Table("HolyEquipDrawMiscConfig"), "roundDays", 15));

    /// <summary>本期货币抽奖次数上限（HolyEquipDrawRoundConfig.costCount1）。</summary>
    /// <param name="config">固定客户端配置。</param><param name="round">期次。</param>
    /// <returns>每日可用次数。</returns>
    internal static int CurrencyLimit(GameConfig config, int round) =>
        Round(config, round) is JsonElement entry ? Math.Max(0, Number(entry, "costCount1", 4)) : 4;

    /// <summary>计算本次抽奖的消耗；货币抽按折扣档位逐次累加。</summary>
    /// <param name="config">固定客户端配置。</param><param name="state">当前期次状态。</param>
    /// <param name="drawType">1 货币、2 道具。</param><param name="drawCnt">抽奖次数。</param>
    /// <returns>可直接交给 RewardHelper.Consume 的消耗列表。</returns>
    internal static RewardInfo[] Cost(GameConfig config, HolyEquipState state, int drawType, int drawCnt)
    {
        if (Round(config, state.Round) is not JsonElement entry)
            return [];
        if (drawType == 2)
        {
            if (!entry.TryGetProperty("cost2", out JsonElement cost2))
                return [];
            return Multiply(RewardHelper.Read(cost2), drawCnt);
        }
        if (!entry.TryGetProperty("cost1", out JsonElement cost1))
            return [];
        RewardInfo[] single = RewardHelper.Read(cost1);
        if (single.Length == 0)
            return [];
        int[] discounts = entry.TryGetProperty("costDiscount1", out JsonElement values) &&
            values.ValueKind == JsonValueKind.Array
            ? [.. values.EnumerateArray().Select(item => item.TryInt32(out int pct) ? pct : 100)]
            : [];
        List<RewardInfo> total = [];
        for (int take = 0; take < drawCnt; take++)
        {
            int position = state.DiaCount + take;
            int percent = position < discounts.Length ? discounts[position] : 100;
            if (percent <= 0)
                percent = 100;
            foreach (RewardInfo cost in single)
                total.Add(cost with { Count = Math.Max(1, cost.Count * percent / 100) });
        }
        return [.. total];
    }

    /// <summary>圣装格的实际落地概率（百分比）。</summary>
    /// <remarks>
    /// HolyEquipDrawConfig 的 weight 是“本期第几抽”的列向量，每列之和恰好 10000，
    /// 也就是原配置把每一抽都写成了必中：十连固定出 1 阶神饰×4、80605×1、81601/81501 各一，
    /// 十抽八件圣装，实机就是“装备掉率太高”。这里给圣装格加一道落地判定，
    /// 落空时折算成荒古精魄，材料格（82200/80205）不受影响。
    /// 想再调松紧只改这一个数：50 更松、20 更紧。
    /// </remarks>
    internal const int EquipmentChancePercent = 35;

    /// <summary>圣装格落空时折算的荒古精魄编号。</summary>
    internal const int FragmentId = 82200;

    /// <summary>圣装格落空时给出的荒古精魄数量。</summary>
    internal const int FragmentPerMiss = 20;

    /// <summary>把抽中的圣装格按落地概率结算，落空折算成荒古精魄。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="rewards">该格的原始奖励。</param>
    /// <returns>实际发放的奖励。</returns>
    internal static RewardInfo[] Dampen(GameConfig config, RewardInfo[] rewards)
    {
        if (rewards.Length == 0)
            return rewards;
        if (!rewards.Any(reward => reward.Type == 1 && BagHelper.IsEquipment(config, reward.Id)))
            return rewards;
        if (Random.Shared.Next(100) < EquipmentChancePercent)
            return rewards;
        return [new RewardInfo(1, FragmentId, FragmentPerMiss)];
    }

    /// <summary>把一份消耗按次数放大；货币项保持整除结果。</summary>
    /// <param name="rewards">单份消耗。</param><param name="times">次数。</param>
    /// <returns>放大后的消耗列表。</returns>
    private static RewardInfo[] Multiply(RewardInfo[] rewards, int times) =>
        [.. rewards.Select(item => item with { Count = item.Count * times })];

    /// <summary>按权重抽一个奖格；<paramref name="position"/> 是本期第几次抽奖（从零起）。</summary>
    /// <remarks>
    /// 每格的 weight 是十元向量，向量里的第 j 个位置对应“本期第 j 抽”的权重，整十循环：
    /// 第 1、2 抽只出碎片与 1 阶靴（各半），第 3~6 抽出四件 1 阶神饰，第 7 抽出 5 阶血晶，
    /// 第 8、9 抽再出 1 阶神装，第 10 抽出 isBest 的 5 阶帝皇斗笠，抽满十次即把各档走一遍。
    /// 此前把整行的和（每行恰好 10000）当作格权重，等价于十格各 10%，
    /// 于是探宝令每一下都有十分之一直接开出 5 阶帝皇装，表现为“开出的物品不合理”。
    /// </remarks>
    /// <param name="config">固定客户端配置。</param><param name="round">期次。</param><param name="position">本期第几次抽奖。</param>
    /// <returns>抽中的奖格编号。</returns>
    internal static int RollIndex(GameConfig config, int round, int position)
    {
        JsonElement table = config.Table("HolyEquipDrawConfig");
        if (table.ValueKind != JsonValueKind.Object ||
            !table.TryGetProperty(round.ToString(CultureInfo.InvariantCulture), out JsonElement pool) ||
            pool.ValueKind != JsonValueKind.Object)
            return 1;
        int column = ((position % 10) + 10) % 10;
        List<int> indexes = [];
        List<long> weights = [];
        List<int> all = [];
        List<long> allWeights = [];
        foreach (JsonProperty slot in pool.EnumerateObject().OrderBy(entry => Index(entry.Name)))
        {
            if (slot.Value.ValueKind != JsonValueKind.Object)
                continue;
            long rowSum = 0;
            long columnWeight = 0;
            if (slot.Value.TryGetProperty("weight", out JsonElement vector) &&
                vector.ValueKind == JsonValueKind.Array)
            {
                int at = 0;
                foreach (JsonElement value in vector.EnumerateArray())
                {
                    if (value.TryInt32(out int number) && number > 0)
                    {
                        rowSum += number;
                        if (at == column)
                            columnWeight = number;
                    }
                    at++;
                }
            }
            all.Add(Index(slot.Name));
            allWeights.Add(rowSum > 0 ? rowSum : 1);
            if (columnWeight > 0)
            {
                indexes.Add(Index(slot.Name));
                weights.Add(columnWeight);
            }
        }
        // 该列没有任何非零权重（配置缺列）时退回整行权重，至少不会抽不出东西。
        if (indexes.Count == 0)
        {
            indexes = all;
            weights = allWeights;
        }
        if (indexes.Count == 0)
            return 1;
        long total = weights.Sum();
        if (total <= 0)
            return indexes[Random.Shared.Next(indexes.Count)];
        long roll = Random.Shared.NextInt64(total);
        for (int at = 0; at < indexes.Count; at++)
        {
            roll -= weights[at];
            if (roll < 0)
                return indexes[at];
        }
        return indexes[^1];
    }

    /// <summary>读取某个奖格的奖励内容。</summary>
    /// <param name="config">固定客户端配置。</param><param name="round">期次。</param><param name="index">奖格编号。</param>
    /// <returns>该格奖励，缺配置时为空。</returns>
    internal static RewardInfo[] DrawRewards(GameConfig config, int round, int index)
    {
        if (Slot(config, round, index) is not JsonElement slot ||
            !slot.TryGetProperty("rewards", out JsonElement rewards) ||
            rewards.ValueKind != JsonValueKind.Array)
            return [];
        return RewardHelper.Read(rewards);
    }

    /// <summary>累计幸运值：每次抽奖累加，满值后送出保底剑甲并把幸运值清空。</summary>
    /// <param name="config">固定客户端配置。</param><param name="round">当前期次。</param>
    /// <param name="lucky">当前幸运值（按引用更新）。</param>
    /// <param name="rewards">本次抽到的奖励，可追加保底件。</param>
    /// <returns>结算后的幸运值。</returns>
    internal static int AccumulateLucky(GameConfig config, int round, ref int lucky, List<RewardInfo> rewards)
    {
        JsonElement misc = config.Table("HolyEquipDrawMiscConfig");
        int full = Math.Max(1, Number(misc, "fullLuckyPoint", 1200));
        int value = Math.Max(0, lucky) + 10;
        if (value < full)
            return value;
        if (Round(config, round) is JsonElement entry &&
            entry.TryGetProperty("luckyItem", out JsonElement item) && item.TryInt32(out int itemId) && itemId > 0)
        {
            int[] pair = LuckyBladeArmorPair(itemId);
            int granted = pair[Random.Shared.Next(pair.Length)];
            rewards.Add(new RewardInfo(1, granted, 1));
            // 保底必须能在日志里查到：面板“幸运值满必得剑甲之一”只显示读数，
            // 发没发只能靠这一行定位（本轮就是靠 luck 余数反推出已发过 4 次）。
            UIMessage.SendLogger($"荒古宝阁幸运值满：期次{round} 发放保底 {granted}" +
                (pair.Length > 1 ? $"（剑甲随机 {string.Join("/", pair)}）" : string.Empty));
        }
        return 0;
    }

    /// <summary>
    /// 保底剑甲对照：配置的 luckyItem 只有剑（80005 荒古※帝皇◆血斩·5阶），
    /// 而面板文案是「幸运值满必得剑甲之一」，这里按同阶甲（+100，80105 荒古※帝皇◆魔铠·5阶）
    /// 补成剑/甲各 50%。若某期配置本身不是该剑系编号，则原样单发，不做随机。
    /// </summary>
    /// <param name="luckyItem">配置里的保底物品编号。</param>
    /// <returns>可发放的候选编号集合。</returns>
    internal static int[] LuckyBladeArmorPair(int luckyItem) =>
        luckyItem is >= 80000 and < 80100 ? [luckyItem, luckyItem + 100] : [luckyItem];

    /// <summary>读取达标档位所需抽奖次数。</summary>
    /// <param name="config">固定客户端配置。</param><param name="round">期次。</param><param name="index">档位。</param>
    /// <returns>所需次数，缺配置时为零。</returns>
    internal static int ReachNeed(GameConfig config, int round, int index) =>
        Reach(config, round, index) is JsonElement entry ? Math.Max(0, Number(entry, "count", 0)) : 0;

    /// <summary>读取达标档位奖励。</summary>
    /// <param name="config">固定客户端配置。</param><param name="round">期次。</param><param name="index">档位。</param>
    /// <returns>奖励列表，缺配置时为空。</returns>
    internal static RewardInfo[] ReachRewards(GameConfig config, int round, int index)
    {
        if (Reach(config, round, index) is not JsonElement entry ||
            !entry.TryGetProperty("rewards", out JsonElement rewards) ||
            rewards.ValueKind != JsonValueKind.Array)
            return [];
        return RewardHelper.Read(rewards);
    }

    /// <summary>计算还能抽的圣境格：每抽满 drawCnt2HolyCnt 次攒一次机会，已抽过的格子不再进入。</summary>
    /// <param name="config">固定客户端配置。</param><param name="state">当前期次状态。</param>
    /// <returns>尚未获得的奖格编号。</returns>
    internal static List<int> SanctumLeft(GameConfig config, HolyEquipState state)
    {
        List<int> result = [];
        int per = Math.Max(1, Number(config.Table("HolyEquipDrawMiscConfig"), "drawCnt2HolyCnt", 50));
        int chances = state.Count / per;
        int used = Bits(state.HolyMask).Count();
        int available = chances - used;
        if (available <= 0)
            return result;
        foreach (int index in Slots(config, state.Round))
        {
            if ((state.HolyMask & (1 << index)) != 0)
                continue;
            result.Add(index);
        }
        return result.Count > available ? [.. result.Take(available)] : result;
    }

    /// <summary>把一个位掩码展开成编号列表。</summary>
    /// <param name="mask">位掩码。</param>
    /// <returns>置位的编号。</returns>
    private static IEnumerable<int> Bits(int mask)
    {
        for (int bit = 1; bit < 31; bit++)
        {
            if ((mask & (1 << bit)) != 0)
                yield return bit;
        }
    }

    /// <summary>编码 82/1 的面板信息。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定客户端配置。</param>
    /// <returns>s2cHolyEquipDrawInfo 正文。</returns>
    internal static byte[] InfoBody(RoleInfo role, GameConfig config)
    {
        HolyEquipState state = Read(role, config);
        return PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, state.Round);
            PacketHelper.Int(output, 2, state.Lucky);
            PacketHelper.Int(output, 3, state.Count);
            PacketHelper.Int(output, 4, state.DiaCount);
            foreach (int index in Bits(state.ReachMask))
                PacketHelper.Int(output, 5, index);
            PacketHelper.Int(output, 6, state.EndTime);
            foreach (int index in Bits(state.HolyMask))
                PacketHelper.Int(output, 7, index);
        });
    }

    /// <summary>编码单个奖励项，供 82/2 的 rewards 使用。</summary>
    /// <param name="reward">奖励项。</param>
    /// <returns>rewardProto 正文。</returns>
    internal static byte[] RewardBody(RewardInfo reward) => PacketHelper.Write(output =>
    {
        PacketHelper.Int(output, 1, reward.Type);
        PacketHelper.Int(output, 2, reward.Id);
        PacketHelper.Int(output, 3, checked((int)Math.Clamp(reward.Count, 0, int.MaxValue)));
    });

    /// <summary>写回当期计数事实。</summary>
    /// <param name="role">事务内的角色候选。</param><param name="round">期次。</param>
    /// <param name="end">期次结束时刻。</param><param name="count">累计抽奖次数。</param>
    /// <param name="dia">本期货币抽次数。</param><param name="lucky">幸运值。</param>
    internal static void Save(RoleInfo role, int round, int end, int count, int dia, int lucky)
    {
        role.Game.Counters[RoundKey] = round;
        role.Game.Counters[EndKey] = end;
        role.Game.Counters[CountKey] = Math.Max(0, count);
        role.Game.Counters[DiaKey] = Math.Max(0, dia);
        role.Game.Counters[DiaDayKey] = ItemUseCountHelper.CurrentDay();
        role.Game.Counters[LuckyKey] = Math.Max(0, lucky);
    }

    /// <summary>写回达标已领位掩码。</summary>
    /// <param name="role">事务内的角色候选。</param><param name="mask">新的位掩码。</param>
    internal static void SaveReach(RoleInfo role, int mask) => role.Game.Counters[ReachKey] = mask;

    /// <summary>写回圣境已抽位掩码。</summary>
    /// <param name="role">事务内的角色候选。</param><param name="mask">新的位掩码。</param>
    internal static void SaveHoly(RoleInfo role, int mask) => role.Game.Counters[HolyKey] = mask;

    /// <summary>读取某期的奖格集合。</summary>
    /// <param name="config">固定客户端配置。</param><param name="round">期次。</param>
    /// <returns>奖格编号。</returns>
    private static IEnumerable<int> Slots(GameConfig config, int round)
    {
        JsonElement table = config.Table("HolyEquipDrawConfig");
        if (table.ValueKind != JsonValueKind.Object ||
            !table.TryGetProperty(round.ToString(CultureInfo.InvariantCulture), out JsonElement pool) ||
            pool.ValueKind != JsonValueKind.Object)
            yield break;
        foreach (string name in pool.EnumerateObject().Select(entry => entry.Name).OrderBy(Index))
            yield return Index(name);
    }

    /// <summary>读取奖格配置。</summary>
    /// <param name="config">固定客户端配置。</param><param name="round">期次。</param><param name="index">奖格编号。</param>
    /// <returns>奖格对象，缺失时为空。</returns>
    private static JsonElement? Slot(GameConfig config, int round, int index)
    {
        JsonElement table = config.Table("HolyEquipDrawConfig");
        if (table.ValueKind != JsonValueKind.Object ||
            !table.TryGetProperty(round.ToString(CultureInfo.InvariantCulture), out JsonElement pool) ||
            pool.ValueKind != JsonValueKind.Object ||
            !pool.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement slot) ||
            slot.ValueKind != JsonValueKind.Object)
            return null;
        return slot;
    }

    /// <summary>读取达标档位配置。</summary>
    /// <param name="config">固定客户端配置。</param><param name="round">期次。</param><param name="index">档位。</param>
    /// <returns>档位对象，缺失时为空。</returns>
    private static JsonElement? Reach(GameConfig config, int round, int index)
    {
        JsonElement table = config.Table("HolyEquipReachConfig");
        if (table.ValueKind != JsonValueKind.Object ||
            !table.TryGetProperty(round.ToString(CultureInfo.InvariantCulture), out JsonElement pool) ||
            pool.ValueKind != JsonValueKind.Object ||
            !pool.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement entry) ||
            entry.ValueKind != JsonValueKind.Object)
            return null;
        return entry;
    }

    /// <summary>读取期次配置。</summary>
    /// <param name="config">固定客户端配置。</param><param name="round">期次。</param>
    /// <returns>期次对象，缺失时为空。</returns>
    private static JsonElement? Round(GameConfig config, int round)
    {
        JsonElement table = config.Table("HolyEquipDrawRoundConfig");
        if (table.ValueKind != JsonValueKind.Object ||
            !table.TryGetProperty(round.ToString(CultureInfo.InvariantCulture), out JsonElement entry) ||
            entry.ValueKind != JsonValueKind.Object)
            return null;
        return entry;
    }

    /// <summary>把配置键名解析成整数编号。</summary>
    /// <param name="name">配置键名。</param>
    /// <returns>编号，无法解析时为零。</returns>
    private static int Index(string name) =>
        int.TryParse(name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;

    /// <summary>读取对象字段中的整数。</summary>
    /// <param name="entry">配置对象。</param><param name="field">字段名。</param><param name="fallback">缺失默认值。</param>
    /// <returns>整数配置值。</returns>
    private static int Number(JsonElement entry, string field, int fallback) =>
        entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(field, out JsonElement value) &&
        value.TryInt32(out int number) ? number : fallback;
}

/// <summary>荒古宝阁的期次状态；索引集合用位掩码承载，避免新增存档字段。</summary>
/// <param name="Round">当前期次。</param><param name="EndTime">期次结束时刻（Unix 秒）。</param>
/// <param name="Count">累计抽奖次数。</param><param name="DiaCount">本期货币抽次数。</param>
/// <param name="Lucky">幸运值。</param><param name="ReachMask">已领达标档位位掩码。</param>
/// <param name="HolyMask">已抽圣境奖格位掩码。</param>
internal readonly record struct HolyEquipState(
    int Round, int EndTime, int Count, int DiaCount, int Lucky, int ReachMask, int HolyMask);
