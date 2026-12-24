using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>零元购type40与幸运女神type35的25号活动系统二进制协议。</summary>
public sealed partial class NetworkEngine
{
    private void RegisterMiscActivityHandlers()
    {
        RegisterBinary(25, 31, HandleType40AddedAwardAsync);
        RegisterBinary(25, 40, HandleType40DayAwardAsync);
        RegisterBinary(25, 41, HandleType40BackAwardAsync);
        RegisterBinary(25, 137, HandleType35RecordAsync);
        RegisterBinary(25, 138, HandleType35AwardAsync);
    }

    /// <summary>处理 C25/31 零元购额外奖励领取（send40Award：int 活动号），提交后推送最新 S25/7。</summary>
    /// <param name="session">当前连接。</param><param name="body">四字节活动号。</param>
    /// <returns>领取提交与活动状态推送完成。</returns>
    private async Task HandleType40AddedAwardAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("零元购额外奖励请求长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (!Type40Helper.IsSupported(id))
            throw new GameplayException("零元购活动编号无效。");
        RoleInfo role = await CommitGameplayAsync(session, candidate => Type40Helper.ClaimExt(candidate, config, id));
        await SendActivityAsync(session, role, id);
    }

    /// <summary>处理 C25/40 零元购每日奖励领取：四个活动配置均无 everyDayRewards，仅返回最新 S25/7。</summary>
    /// <param name="session">当前连接。</param><param name="body">十二字节活动号与档位。</param>
    /// <returns>活动状态刷新发送完成。</returns>
    private async Task HandleType40DayAwardAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 12)
            throw new InvalidDataException("零元购每日奖励请求长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (!Type40Helper.IsSupported(id))
            throw new GameplayException("零元购活动编号无效。");
        RoleInfo role = roles.Get(session);
        if (!ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("该活动尚未开放。");
        await SendActivityAsync(session, role, id);
    }

    /// <summary>处理 C25/41 零元购返还灵符领取（send40BackAward：int 活动号 + int 档位），提交后推送最新 S25/7。</summary>
    /// <param name="session">当前连接。</param><param name="body">八字节活动号与档位。</param>
    /// <returns>领取提交与活动状态推送完成。</returns>
    private async Task HandleType40BackAwardAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("零元购返还领取请求长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        int index = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        if (!Type40Helper.IsSupported(id))
            throw new GameplayException("零元购活动编号无效。");
        RoleInfo role = await CommitGameplayAsync(session, candidate => Type40Helper.ClaimBack(candidate, config, id, index));
        await SendActivityAsync(session, role, id);
    }

    /// <summary>处理C25/137幸运女神开奖记录查询：活动号int。</summary>
    /// <param name="session">当前连接。</param><param name="body">四字节活动号。</param>
    /// <returns>开奖记录发送完成。</returns>
    private async Task HandleType35RecordAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("幸运女神记录请求长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (!Type35Helper.IsSupported(id))
            throw new GameplayException("幸运女神活动编号无效。");
        RoleInfo role = roles.Get(session);
        if (!ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("该活动尚未开放。");
        using GameByteWriter writer = new();
        Type35Helper.WriteRecords(writer, role, config, id);
        await SendAsync(session, 25, 137, writer.ToArray());
    }

    /// <summary>处理C25/138幸运女神开奖：活动号int；返回今日新增号码并推送最新状态。</summary>
    /// <param name="session">当前连接。</param><param name="body">四字节活动号。</param>
    /// <returns>开奖号码发送完成。</returns>
    private async Task HandleType35AwardAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("幸运女神开奖请求长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (!Type35Helper.IsSupported(id))
            throw new GameplayException("幸运女神活动编号无效。");
        int[] drawn = [];
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
            drawn = Type35Helper.Draw(candidate, config, id));
        using GameByteWriter writer = new();
        writer.Int(id);
        writer.Int(drawn.Length);
        foreach (int value in drawn) writer.Int(value);
        await SendAsync(session, 25, 138, writer.ToArray());
        await SendActivityAsync(session, after, id);
    }
}
