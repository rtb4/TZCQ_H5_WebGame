using Google.Protobuf;
using WebGame.Server.AIAssistProtocol;

namespace WebGame.Server;

/// <summary>
/// 智能辅助系统（客户端 AiSecretaryCC / AiAssistantPanel）协议处理：
/// C168 空请求 → S168 s2cAIAssistInfo{actCnt,isDailyAwarded,count}；
/// C169 激活（任务 96/1/1 登录天数或消耗灵符 33）→ 提交并重发 S168；
/// C170 每日奖励（邮件 685，按个人开服日档位）→ 提交并重发 S168。
/// 绑定有效期经现有 PrivilegeHandler 的 S3/36 与货币 S0/41、邮件 S8/5、任务 S9/33 差分同步。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>登记无正文的 C168/C169/C170；非空正文按既有 RegisterEmpty 规则拒绝。</summary>
    private void RegisterAIAssistHandlers()
    {
        RegisterEmpty((byte)AIAssistHelper.ProtocolSystem, (byte)AIAssistHelper.InfoMessage, HandleAIAssistInfoAsync);
        RegisterEmpty((byte)AIAssistHelper.ProtocolSystem, (byte)AIAssistHelper.ActivateMessage, HandleAIAssistActivateAsync);
        RegisterEmpty((byte)AIAssistHelper.ProtocolSystem, (byte)AIAssistHelper.DailyAwardMessage, HandleAIAssistDailyAwardAsync);
    }

    /// <summary>C168 查询：读取权威角色状态并回复 S168，不写存档。</summary>
    /// <param name="session">持账号门的当前连接。</param>
    /// <returns>S168 发送完成的任务。</returns>
    private Task HandleAIAssistInfoAsync(ClientSession session) =>
        SendAIAssistInfoAsync(session, roles.Get(session));

    /// <summary>C169 激活：在独立候选内校验条件、消耗灵符或使用登录天数并写入特权 256 绑定 10 天。</summary>
    /// <param name="session">持账号门的当前连接。</param>
    /// <returns>提交、差分通知与 S168 重发完成的任务。</returns>
    private async Task HandleAIAssistActivateAsync(ClientSession session)
    {
        string action = "";
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
        {
            action = AIAssistHelper.Activate(candidate, config);
        });
        double end = role.Game.Privileges.GetValueOrDefault(AIAssistHelper.PrivilegeId)?.EndTime ?? 0;
        UIMessage.SendLogger(
            $"智能辅助系统激活：角色{role.ActorId} {action}，actCnt={role.Game.AIAssist.ActivateCount}，绑定结束={end:F0}。");
        await SendAIAssistInfoAsync(session, role);
    }

    /// <summary>C170 每日奖励：校验已绑定与当日未领，按个人开服日档位向邮箱投递奖励邮件并写今日日戳。</summary>
    /// <param name="session">持账号门的当前连接。</param>
    /// <returns>提交、差分通知与 S168 重发完成的任务。</returns>
    private async Task HandleAIAssistDailyAwardAsync(ClientSession session)
    {
        bool granted = false;
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
        {
            granted = AIAssistHelper.ClaimDaily(candidate, config);
        });
        if (granted)
            UIMessage.SendLogger(
                $"智能辅助系统每日奖励：角色{role.ActorId} 个人开服第{role.PersonalOpenDay}天，已通过邮件 {AIAssistHelper.DailyRewardMailId} 发放，" +
                $"日戳={role.Game.AIAssist.DailyAwardDate}。");
        await SendAIAssistInfoAsync(session, role);
    }

    /// <summary>向当前会话发送 S168 s2cAIAssistInfo（数据库/任务变化后的权威重发亦复用）。</summary>
    /// <param name="session">目标会话。</param><param name="role">权威角色。</param>
    /// <returns>S168 发送完成的任务。</returns>
    private Task SendAIAssistInfoAsync(ClientSession session, RoleInfo role)
    {
        AIAssistInfoResponse response = AIAssistHelper.BuildInfo(role, config);
        return SendAsync(session, (byte)AIAssistHelper.ProtocolSystem, (byte)AIAssistHelper.InfoMessage, response.ToByteArray());
    }
}
