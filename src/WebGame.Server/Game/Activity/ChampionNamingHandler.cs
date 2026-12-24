using System.Buffers.Binary;
using System.Text;

namespace WebGame.Server;

/// <summary>冠名活动（type31）25号活动系统专用协议入口。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>注册当前冠名信息、提交冠名、免费奖励与充值排行榜四个协议。</summary>
    private void RegisterChampionNamingHandlers()
    {
        RegisterBinary(25, 105, HandleChampionFirstDataAsync);
        RegisterBinary(25, 106, HandleChampionSubmitAsync);
        RegisterBinary(25, 108, HandleChampionFreeRewardAsync);
        RegisterBinary(25, 139, HandleChampionRankListAsync);
    }

    /// <summary>处理C25/105当前冠名信息请求：活动号int。</summary>
    /// <param name="session">当前连接。</param><param name="body">四字节活动号。</param>
    /// <returns>冠名信息发送完成。</returns>
    private async Task HandleChampionFirstDataAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("冠名信息请求长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (!ChampionNamingHelper.IsSupported(id))
            throw new GameplayException("冠名活动编号无效。");
        RoleInfo role = roles.Get(session);
        if (!ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("冠名活动尚未开放。");
        using GameByteWriter writer = new();
        ChampionNamingHelper.WriteFirstData(writer, role, config, id);
        await SendAsync(session, 25, 105, writer.ToArray());
    }

    /// <summary>处理C25/106提交区服冠名：活动号int + GameByteArray字符串。</summary>
    /// <param name="session">当前连接。</param><param name="body">活动号与冠名文本。</param>
    /// <returns>提交后状态与冠名信息发送完成。</returns>
    private async Task HandleChampionSubmitAsync(ClientSession session, byte[] body)
    {
        if (body.Length < 7)
            throw new InvalidDataException("冠名提交请求长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (!ChampionNamingHelper.IsSupported(id))
            throw new GameplayException("冠名活动编号无效。");
        int length = BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(4));
        if (length > 200 || body.Length != 4 + 2 + length + 1 || body[4 + 2 + length] != 0)
            throw new InvalidDataException("冠名提交文本编码无效。");
        string text;
        try
        {
            text = new UTF8Encoding(false, true).GetString(body, 6, length);
        }
        catch (DecoderFallbackException)
        {
            throw new GameplayException("冠名文本编码无效。");
        }
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
            ChampionNamingHelper.SubmitNaming(candidate, config, id, text));
        using GameByteWriter first = new();
        ChampionNamingHelper.WriteFirstData(first, after, config, id);
        await SendAsync(session, 25, 105, first.ToArray());
        await SendActivityAsync(session, after, id);
    }

    /// <summary>处理C25/108领取活动免费开启奖励：活动号int。</summary>
    /// <param name="session">当前连接。</param><param name="body">四字节活动号。</param>
    /// <returns>领取后活动状态发送完成。</returns>
    private async Task HandleChampionFreeRewardAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("冠名免费奖励请求长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (!ChampionNamingHelper.IsSupported(id))
            throw new GameplayException("冠名活动编号无效。");
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
            ChampionNamingHelper.ClaimFreeReward(candidate, config, id));
        await SendActivityAsync(session, after, id);
    }

    /// <summary>处理C25/139充值排行榜查询（无参数）。</summary>
    /// <param name="session">当前连接。</param><param name="body">空正文。</param>
    /// <returns>排行榜数据发送完成。</returns>
    private async Task HandleChampionRankListAsync(ClientSession session, byte[] body)
    {
        _ = body;
        RoleInfo role = roles.Get(session);
        int id = ActivityHelper.IsOpen(role, config, 17) ? 17 : 10;
        if (!ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("冠名活动尚未开放。");
        using GameByteWriter writer = new();
        ChampionNamingHelper.WriteRankList(writer, role, config, id);
        await SendAsync(session, 25, 139, writer.ToArray());
    }
}
