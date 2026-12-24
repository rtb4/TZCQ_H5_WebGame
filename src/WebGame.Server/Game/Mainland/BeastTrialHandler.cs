namespace WebGame.Server;

/// <summary>兽祖神试 SmallFunc80：C80/196 祭坛抽奖（c2sBeastTrialDraw{pos}），回 S80/196 全量状态与 S80/197 本次结果。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>登记 80/196 祭坛抽奖请求；S80/196 入图与抽奖后主动下发。</summary>
    private void RegisterBeastTrialHandlers()
    {
        RegisterBinary(80, 196, DrawBeastTrialAsync);
    }

    /// <summary>按 c2sBeastTrialDraw 仅含可选 int32 pos=1 的线格式严格解析并提交抽奖，随后同步全量章节与本次结果。</summary>
    /// <param name="session">持账号门的入游连接。</param><param name="body">c2sBeastTrialDraw 请求正文。</param>
    /// <returns>S80/196 与 S80/197 发送完成的任务。</returns>
    private async Task DrawBeastTrialAsync(ClientSession session, byte[] body)
    {
        Dictionary<int, object> fields = PacketHelper.Read(body);
        if (fields.Keys.Any(number => number != 1))
            throw new InvalidDataException("请求包含未知Protobuf字段。");
        int pos = PacketHelper.Int(fields, 1);
        BeastTrialResult result = default;
        RoleInfo role = await CommitGameplayAsync(session, candidate => result = BeastTrialHelper.Draw(candidate, config, pos));
        // 先全量 S80/196 更新 curChapterId/chapterDataMap，再回 S80/197 本次结果：客户端 postDrawResult 与结果窗用最新 chapterDataMap 计算进度。
        await SendAsync(session, 80, 196, BeastTrialHelper.InfoState(role));
        await SendAsync(session, 80, 197, BeastTrialHelper.DrawResultState(result));
    }
}
