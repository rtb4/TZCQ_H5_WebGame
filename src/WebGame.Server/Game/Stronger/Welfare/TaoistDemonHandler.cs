using Google.Protobuf;
using WebGame.Server.StrongerWorldProtocol;

namespace WebGame.Server;

/// <summary>天师伏妖80/162..167原生强类型协议，奖励和暂存包均来自真实角色。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>记录准确会话的十次动画下一批号。</summary>
    private readonly Dictionary<ClientSession, int> taoistDrawBatches = [];

    /// <summary>显式绑定固定主包module425935的真实消息类型。</summary>
    private void RegisterTaoistDemonHandlers()
    {
        RegisterProtobuf(80, 162, c2sTaoistDemonDraw.Parser, DrawTaoistDemonAsync, rejectUnknownFields: true);
        RegisterProtobuf(80, 163, c2sTaoistDemonReach.Parser, ClaimTaoistDemonAsync, rejectUnknownFields: true);
        RegisterProtobuf(80, 164, c2sTaoistDemonRecycle.Parser, RecycleTaoistDemonAsync, rejectUnknownFields: true);
        RegisterProtobuf(80, 165, c2sTaoistDemonTake.Parser, TakeTaoistDemonAsync, rejectUnknownFields: true);
    }

    /// <summary>逐次提交十次动画请求，重复或乱序批次不能再次扣费。</summary>
    /// <param name="session">持账号门会话。</param><param name="request">道符档和0/1..10动画序号。</param><returns>真实奖励和伏妖状态。</returns>
    private async Task DrawTaoistDemonAsync(ClientSession session, c2sTaoistDemonDraw request)
    {
        if (request.Count is < 0 or > 10 || request.Count > 0 && request.Count != taoistDrawBatches.GetValueOrDefault(session, 1))
            throw new GameplayException("伏妖十次批号无效。");
        RewardInfo[] rewards = [];
        await CommitGameplayAsync(session, role => rewards = TaoistDemonHelper.Draw(role, config, request.Index));
        if (request.Count > 0) taoistDrawBatches[session] = request.Count == 10 ? 1 : request.Count + 1;
        else taoistDrawBatches.Remove(session);
        s2cTaoistDemonDrawResult result = new() { Index = request.Index, Count = request.Count };
        result.Rewards.AddRange(rewards.Select(p => new rewardProto { Type = p.Type, Id = p.Id, Count = checked((int)p.Count) }));
        await SendAsync(session, 80, 162, result.ToByteArray());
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
        s2cTaoistDemonMonsterInfo monsters = new();
        foreach (var p in config.Table("TaoistDemonMonsterConfig").EnumerateObject())
        {
            int index = p.Value.GetProperty("index").GetInt32();
            monsters.DemonInfo.Add(new demonMonsterProto { Index = index, Count = TaoistDemonHelper.Read(role, "owned:" + index) });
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
