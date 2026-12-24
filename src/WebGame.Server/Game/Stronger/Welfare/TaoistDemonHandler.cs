using Google.Protobuf;
using WebGame.Server.StrongerWorldProtocol;

namespace WebGame.Server;

/// <summary>天师伏妖80/162..167原生强类型协议，奖励和暂存包均来自真实角色。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>
    /// 每个会话按动画批号(count)缓存十连的抽取结果字节，收齐1..10后按序回包。
    /// 客户端 postSubdueDemonsDraw 依赖 count=10 最后到达才把1..9聚合成一次十连展示；
    /// 服务端并发回包会让 count=10 抢先到达，客户端只显示零散结果，表现为"1次1次直到10次"。
    /// </summary>
    private readonly Dictionary<ClientSession, Dictionary<int, byte[]>> taoistDrawBatches = [];
    private readonly object taoistDrawBatchLock = new();

    /// <summary>显式绑定固定主包module425935的真实消息类型。</summary>
    private void RegisterTaoistDemonHandlers()
    {
        RegisterProtobuf(80, 162, c2sTaoistDemonDraw.Parser, DrawTaoistDemonAsync, rejectUnknownFields: true);
        RegisterProtobuf(80, 163, c2sTaoistDemonReach.Parser, ClaimTaoistDemonAsync, rejectUnknownFields: true);
        RegisterProtobuf(80, 164, c2sTaoistDemonRecycle.Parser, RecycleTaoistDemonAsync, rejectUnknownFields: true);
        RegisterProtobuf(80, 165, c2sTaoistDemonTake.Parser, TakeTaoistDemonAsync, rejectUnknownFields: true);
    }

    /// <summary>单抽扣1符；十连(count=11)在单事务连抽10次扣10符，再按1..10回包供客户端聚合成动画。</summary>
    /// <param name="session">持账号门会话。</param><param name="request">道符档和0单抽/1..10动画序号/11十连。</param><returns>真实奖励和伏妖状态。</returns>
    private async Task DrawTaoistDemonAsync(ClientSession session, c2sTaoistDemonDraw request)
    {
        // 客户端sendTenDraw连发count=1..10十个包，每次请求都是一次真实独立抽取（各扣一道符）。
        // 原生 postSubdueDemonsDraw 把 count=1..9 暂存、count=10 到达时合成一次十连动画；
        // 因此服务端必须保证 count=10 最后回包，否则客户端聚合错乱，表现为"1次1次直到10次"。
        // 这里按 count 缓存结果，收齐1..10后一次性按序发送；单抽(count=0)立即回包。
        // 本地客户端补丁把十连改为一个count=11包：一次请求里连抽10次扣10符，再合成1..10回包。
        if (request.Count is < 0 or > 11)
            throw new GameplayException("伏妖十次批号无效。");
        if (request.Count == 11)
        {
            // 单次十连：十次真实独立抽取放在同一事务里，一次请求共扣10张道符。
            // 道符不足时整个候选被丢弃，不产生部分抽取；十次奖励按动画批号逐条回包，
            // 由客户端原生 postSubdueDemonsDraw 聚合成一次十连展示。
            List<RewardInfo[]> batches = new(10);
            await CommitGameplayAsync(session, role =>
            {
                for (int i = 0; i < 10; i++)
                    batches.Add(TaoistDemonHelper.Draw(role, config, request.Index));
            });
            for (int i = 0; i < batches.Count; i++)
            {
                s2cTaoistDemonDrawResult batch = new() { Index = request.Index, Count = i + 1 };
                batch.Rewards.AddRange(batches[i].Select(p => new rewardProto
                {
                    Type = p.Type, Id = p.Id, Count = checked((int)p.Count)
                }));
                await SendAsync(session, 80, 162, batch.ToByteArray());
            }
            return;
        }
        RewardInfo[] rewards = [];
        await CommitGameplayAsync(session, role => rewards = TaoistDemonHelper.Draw(role, config, request.Index));
        s2cTaoistDemonDrawResult result = new() { Index = request.Index, Count = request.Count };
        result.Rewards.AddRange(rewards.Select(p => new rewardProto { Type = p.Type, Id = p.Id, Count = checked((int)p.Count) }));
        byte[] payload = result.ToByteArray();
        if (request.Count == 0)
        {
            await SendAsync(session, 80, 162, payload);
            return;
        }
        byte[][]? ordered = null;
        lock (taoistDrawBatchLock)
        {
            if (!taoistDrawBatches.TryGetValue(session, out Dictionary<int, byte[]>? batch))
            {
                batch = [];
                taoistDrawBatches[session] = batch;
            }
            batch[request.Count] = payload;
            // 十连收齐：1..10 全部到齐才按序回包，保证 count=10 最后到达触发客户端聚合。
            if (Enumerable.Range(1, 10).All(count => batch.ContainsKey(count)))
            {
                ordered = Enumerable.Range(1, 10).Select(count => batch[count]).ToArray();
                batch.Clear();
            }
        }
        if (ordered is not null)
            foreach (byte[] part in ordered)
                await SendAsync(session, 80, 162, part);
    }

    /// <summary>领取真实伏妖目标。</summary>
    /// <param name="session">当前会话。</param><param name="request">目标编号。</param><returns>保存及状态同步。</returns>
    private async Task ClaimTaoistDemonAsync(ClientSession session, c2sTaoistDemonReach request)
    {
        await CommitGameplayAsync(session, role => TaoistDemonHelper.Claim(role, config, request.Index));
    }

    /// <summary>回收请求明确列举的妖物，回收所得和经验随角色同次保存。</summary>
    /// <param name="session">当前会话。</param><param name="request">类型列表。</param><returns>保存及状态同步。</returns>
    private async Task RecycleTaoistDemonAsync(ClientSession session, c2sTaoistDemonRecycle request)
    {
        // 保留一条可追溯的入参记录：客户端「全选」会把45种妖物一起发上来，
        // 排查「点了没反应」时需要确认到底收了哪些类型。
        UIMessage.SendLogger($"伏妖回收请求 {request.List.Count} 项：{string.Join(',', request.List)}");
        await CommitGameplayAsync(session, role => TaoistDemonHelper.Recycle(role, config, request.List));
    }

    /// <summary>一次性领取暂存容器内奖励，容量不足时保持原样。</summary>
    /// <param name="session">当前会话。</param><param name="request">真实空消息。</param><returns>背包变动和状态同步。</returns>
    private async Task TakeTaoistDemonAsync(ClientSession session, c2sTaoistDemonTake request)
    {
        await CommitGameplayAsync(session, role => TaoistDemonHelper.Take(role, config));
    }

    /// <summary>初始化每日数、领取事实、永久经验和准确妖物存量。</summary>
    /// <param name="session">当前会话。</param><param name="role">已保存角色。</param><returns>S80/166与167。</returns>
    private async Task SendTaoistDemonStateAsync(ClientSession session, RoleInfo role)
    {
        s2cTaoistDemonInfo info = new()
        {
            DailyCount = TaoistDemonHelper.Read(role, "daily", true),
            Exp = TaoistDemonHelper.Read(role, "exp"), BoxCount = TaoistDemonHelper.Read(role, "boxes")
        };
        foreach (var p in config.Table("TaoistDemonReachConfig").EnumerateObject())
        {
            int index = p.Value.GetProperty("index").GetInt32();
            bool daily = p.Value.GetProperty("isRest").GetInt32() == 1;
            if (TaoistDemonHelper.Read(role, (daily ? "daily-claim:" : "claim:") + index, daily) != 0)
                info.ReachIndex.Add(index);
        }
        // r212：客户端 SubdueDemonsRecyclePanel 不筛选 count=0（直接展示 demonInfo 全量，空列表才显示 labNull），
        // SubdueDemonsCC.demonIsConsumeEnough 按 index/count 匹配；因此 S80/167 只下发真实持有 count>0 的妖物，
        // 与抽奖/回收/镇魔图鉴消耗后的持有集合一致（r212 镇魔图鉴 demonCost 联动）。
        s2cTaoistDemonMonsterInfo monsters = new();
        foreach (var p in config.Table("TaoistDemonMonsterConfig").EnumerateObject())
        {
            int index = p.Value.GetProperty("index").GetInt32();
            int count = TaoistDemonHelper.Read(role, "owned:" + index);
            if (count > 0)
                monsters.DemonInfo.Add(new demonMonsterProto { Index = index, Count = count });
        }
        await SendAsync(session, 80, 166, info.ToByteArray());
        await SendAsync(session, 80, 167, monsters.ToByteArray());
    }

    /// <summary>只在伏妖事实变化后刷新状态，物品实例差分由通用背包通知负责。</summary>
    /// <param name="session">当前角色会话。</param><param name="before">提交前角色快照。</param>
    /// <param name="after">已保存角色快照。</param><returns>必要的伏妖状态更新。</returns>
    private async Task SendTaoistDemonChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        bool changed = !before.Game.Counters.Where(p => p.Key.StartsWith(TaoistDemonHelper.Prefix, StringComparison.Ordinal))
            .OrderBy(p => p.Key).SequenceEqual(after.Game.Counters
                .Where(p => p.Key.StartsWith(TaoistDemonHelper.Prefix, StringComparison.Ordinal))
                .OrderBy(p => p.Key));
        if (changed && after.Game.OpenSystems.Contains(710))
            await SendTaoistDemonStateAsync(session, after);
    }

    /// <summary>移除准确会话的伏妖动画批号，不影响接管后的新角色连接。</summary>
    /// <param name="session">离开的连接。</param>
    private void CleanupTaoistDemon(ClientSession session) => taoistDrawBatches.Remove(session);
}
