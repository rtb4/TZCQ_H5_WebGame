namespace WebGame.Server;

/// <summary>管理工具复用在线角色业务和事务，不直接修改数据库表。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>读取在线角色的独立快照供管理窗口选择。</summary>
    /// <returns>按名称排列的在线角色；快照不携带账号凭据。</returns>
    public RoleInfo[] GetOnlineRoles() => accounts.Values.Where(session => session.Ready && !session.Superseded)
        .Select(session => roles.Find(session.ActorId)).OfType<RoleInfo>().OrderBy(role => role.Name).ToArray();

    /// <summary>给准确在线角色发物，稳定管理操作号与物品同事务防重。</summary>
    /// <param name="actorId">角色标识。</param><param name="itemId">配置物品编号。</param>
    /// <param name="count">数量。</param><param name="requestId">本次管理动作的幂等号。</param>
    /// <returns>发物保存完成。</returns>
    public async Task GrantItemAsync(long actorId, int itemId, int count, Guid requestId)
    {
        ClientSession session = FindOnlineRole(actorId);
        SemaphoreSlim gate = AccountGate(session.AccountId);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await CommitGameplayAsync(session, role =>
                RewardHelper.Apply(role, config, [new RewardInfo(1, itemId, count)]), "admin:" + requestId.ToString("N"));
            UIMessage.SendUIMsg($"管理发物已提交：角色 {actorId}，道具 {itemId}×{count}，操作 {requestId:N}。");
        }
        finally { gate.Release(); }
    }

    /// <summary>给准确在线角色发货币，稳定管理操作号与货币同事务防重。</summary>
    /// <param name="actorId">角色标识。</param><param name="currencyId">MoneyConfig货币编号。</param>
    /// <param name="count">数量。</param><param name="requestId">本次管理动作的幂等号。</param>
    /// <returns>货币发放保存完成。</returns>
    public async Task GrantCurrencyAsync(long actorId, int currencyId, int count, Guid requestId)
    {
        ClientSession session = FindOnlineRole(actorId);
        SemaphoreSlim gate = AccountGate(session.AccountId);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await CommitGameplayAsync(session, role =>
                RewardHelper.Apply(role, config, [new RewardInfo(0, currencyId, count)]), "admin:" + requestId.ToString("N"));
            UIMessage.SendUIMsg($"管理发货币已提交：角色 {actorId}，货币 {currencyId}×{count}，操作 {requestId:N}。");
        }
        finally { gate.Release(); }
    }

    /// <summary>向在线角色或全服发送已确认格式的系统通知。</summary>
    /// <param name="actorId">个人目标；零表示全服。</param><param name="text">纯文本消息。</param>
    /// <returns>通知发送完成。</returns>
    public async Task SendAdminNoticeAsync(long actorId, string text)
    {
        text = (text ?? "").Trim();
        if (text.Length is < 1 or > 200 || text.Any(character => char.IsControl(character) ||
                character is '<' or '>' or '|'))
            throw new GameplayException("通知须为1至200字纯文本，不能包含控制字符或富文本标记。");
        if (stopping)
            throw new GameplayException("服务正在停止。");
        if (actorId == 0)
            await BroadcastNoticeAsync(text);
        else
        {
            ClientSession session = FindOnlineRole(actorId);
            SemaphoreSlim gate = AccountGate(session.AccountId);
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (FindOnlineRole(actorId) != session)
                    throw new GameplayException("角色已重新登录，请刷新列表。");
                await SendNoticeAsync(session, text);
            }
            finally { gate.Release(); }
        }
    }

    /// <summary>选择当前在线角色会话，不接受已离场或被取代的连接。</summary>
    /// <param name="actorId">角色标识。</param><returns>当前在线会话。</returns>
    private ClientSession FindOnlineRole(long actorId)
    {
        if (stopping || actorId <= 0)
            throw new GameplayException("服务正在停止或角色无效。");
        return accounts.Values.FirstOrDefault(session => session.ActorId == actorId && session.Ready && !session.Superseded)
            ?? throw new GameplayException("角色已离线，请刷新列表。");
    }
}
