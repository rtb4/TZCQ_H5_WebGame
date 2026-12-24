using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>天选之人80号系统二进制协议入口。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>注册初始化、抽选、排行与补领四个二进制请求。</summary>
    private void RegisterChosenHandlers()
    {
        RegisterBinary(80, 141, ChosenInitAsync);
        RegisterBinary(80, 142, ChosenDrawAsync);
        RegisterBinary(80, 143, ChosenRankAsync);
        RegisterBinary(80, 144, ChosenSettleAsync);
    }

    /// <summary>响应C80/141天选之人初始化：活动号、累计真充与三轮状态。</summary>
    /// <param name="session">当前连接。</param><param name="body">客户端无附加参数（允许空正文）。</param>
    /// <returns>初始化状态发送完成。</returns>
    private async Task ChosenInitAsync(ClientSession session, byte[] body)
    {
        _ = body;
        RoleInfo role = roles.Get(session);
        using GameByteWriter writer = new();
        ChosenHelper.WriteInit(writer, role, config);
        await SendAsync(session, 80, 141, writer.ToArray());
    }

    /// <summary>处理C80/142抽选：活动号int + 轮次int。</summary>
    /// <param name="session">当前连接。</param><param name="body">八字节活动号与轮次。</param>
    /// <returns>抽选结果发送完成。</returns>
    private async Task ChosenDrawAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("天选之人抽选请求长度无效。");
        int actId = BinaryPrimitives.ReadInt32LittleEndian(body);
        int round = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        int count = 0;
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
            count = ChosenHelper.Draw(candidate, config, actId, round));
        using GameByteWriter writer = new();
        writer.Int(ChosenHelper.ActivityId);
        writer.Int(round);
        writer.Int(count);
        await SendAsync(session, 80, 142, writer.ToArray());
        // 抽选已同时领取达标奖励：再推一次初始化，令客户端刷新各轮领取位图与红点。
        using GameByteWriter init = new();
        ChosenHelper.WriteInit(init, after, config);
        await SendAsync(session, 80, 141, init.ToArray());
    }

    /// <summary>处理C80/143排行查询：活动号int + 轮次int。</summary>
    /// <param name="session">当前连接。</param><param name="body">八字节活动号与轮次。</param>
    /// <returns>排行数据发送完成。</returns>
    private async Task ChosenRankAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("天选之人排行请求长度无效。");
        int actId = BinaryPrimitives.ReadInt32LittleEndian(body);
        int round = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        RoleInfo role = roles.Get(session);
        using GameByteWriter writer = new();
        ChosenHelper.WriteRank(writer, role, config, actId, round);
        await SendAsync(session, 80, 143, writer.ToArray());
    }

    /// <summary>处理C80/144补领结算：活动号int + 轮次int。</summary>
    /// <param name="session">当前连接。</param><param name="body">八字节活动号与轮次。</param>
    /// <returns>最新领取位图发送完成。</returns>
    private async Task ChosenSettleAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("天选之人补领请求长度无效。");
        int actId = BinaryPrimitives.ReadInt32LittleEndian(body);
        int round = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        RoleInfo before = roles.Get(session);
        int oldRecharge = before.Game.Counters.GetValueOrDefault($"chosen:rget:{round}");
        int oldRank = before.Game.Counters.GetValueOrDefault($"chosen:kgget:{round}");
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
            _ = ChosenHelper.Settle(candidate, config, actId, round));
        int rechargeState = after.Game.Counters.GetValueOrDefault($"chosen:rget:{round}");
        int rankState = after.Game.Counters.GetValueOrDefault($"chosen:kgget:{round}");
        bool changed = rechargeState != oldRecharge || rankState != oldRank;
        using GameByteWriter writer = new();
        writer.Int(ChosenHelper.ActivityId);
        writer.Int(round);
        writer.Int(rechargeState);
        writer.Int(rankState);
        writer.Int(changed ? 1 : 0);
        await SendAsync(session, 80, 144, writer.ToArray());
    }
}
