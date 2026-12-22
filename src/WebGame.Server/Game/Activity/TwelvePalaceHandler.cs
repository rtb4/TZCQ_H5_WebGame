using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>黄金十二宫 / 堕·黄金十二宫的抽奖入口，复用龙墟探宝的 25/2→25/36 抽奖回执。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>十二宫抽奖：校验次数档、扣试炼令、按奖池抽奖并回推 25/36 与最新状态。</summary>
    /// <param name="session">当前连接。</param>
    /// <param name="body">int actId + short 次数 + short 购买类型。</param>
    /// <param name="id">活动编号。</param>
    /// <returns>发放与回推完成。</returns>
    private async Task HandleTwelvePalaceDrawAsync(ClientSession session, byte[] body, int id)
    {
        if (body.Length < 8)
            throw new InvalidDataException("十二宫抽奖正文长度无效。");
        int count = BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(4));
        RoleInfo role = roles.Get(session);
        if (!ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("该活动尚未开放。");
        RewardInfo[] rewards = [];
        RoleInfo drawn = await CommitGameplayAsync(session, candidate =>
            rewards = TwelvePalaceHelper.Draw(candidate, config, id, count));
        // 客户端 Golden12PalacesPanel 观察 ActivityType13CC.postLotteryReward，与龙墟探宝同号。
        using GameByteWriter result = new();
        result.Int(id);
        result.Int(count);
        result.Int(rewards.Length);
        foreach (RewardInfo reward in rewards)
        {
            result.Int(reward.Type);
            result.Int(reward.Id);
            result.Int((int)Math.Min(int.MaxValue, reward.Count));
        }
        await SendAsync(session, 25, ActivityType13Helper.RewardMsg, result.ToArray());
        await SendActivityAsync(session, drawn, id);
        // 抽数变化要立刻刷新同面板的 12 宫进度，否则宫格还停在旧的 0/20。
        int palaceId = TwelvePalaceHelper.PalaceId(config, id);
        if (palaceId > 0 && ActivityHelper.IsOpen(drawn, config, palaceId))
            await SendActivityAsync(session, drawn, palaceId);
    }
}
