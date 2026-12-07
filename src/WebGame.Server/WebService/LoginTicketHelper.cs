using System.Security.Cryptography;

namespace WebGame.Server;

/// <summary>签发本地 HTTP 登录到游戏握手之间的一次性短期凭据。</summary>
public sealed class LoginTicketHelper
{
    private sealed record LoginTicket(int AccountId, string Account, int ServerId, DateTimeOffset Expires);
    private readonly Dictionary<string, LoginTicket> tickets = new(StringComparer.Ordinal);
    private readonly int serverId;

    /// <summary>将票据限制在当前区服。</summary>
    /// <param name="serverId">配置中的区服编号。</param>
    public LoginTicketHelper(int serverId) => this.serverId = serverId;

    /// <summary>生成五分钟有效的随机票据，不将密码带入游戏启动地址。</summary>
    /// <param name="accountId">数据库账号主键。</param><param name="account">规范化后的账号。</param>
    /// <returns>不可预测且仅能成功消费一次的票据。</returns>
    public string Issue(int accountId, string account)
    {
        lock (tickets)
        {
            // 登录时清理过期凭据，避免为开发登录增加常驻计时器。
            DateTimeOffset now = DateTimeOffset.UtcNow;
            foreach (string key in tickets.Where(item => item.Value.Expires <= now).Select(item => item.Key).ToArray())
                tickets.Remove(key);
            if (tickets.Count >= 4096)
                throw new InvalidOperationException("待使用登录票据过多，请稍后重试。");
            string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            tickets.Add(token, new LoginTicket(accountId, account, serverId, now.AddMinutes(5)));
            return token;
        }
    }

    /// <summary>验证账号、区服及期限，原子消费一个票据。</summary>
    /// <param name="token">游戏账号校验包的凭据。</param><param name="account">包内账号。</param>
    /// <param name="serverId">包内区服。</param><param name="accountId">验证成功的账号主键。</param>
    /// <returns>成功消费时为 true。</returns>
    public bool TryConsume(string token, string account, int serverId, out int accountId)
    {
        accountId = 0;
        lock (tickets)
        {
            // 错误账号不得消费其他人的有效票据。
            if (!tickets.TryGetValue(token, out LoginTicket? ticket) ||
                ticket.Expires <= DateTimeOffset.UtcNow || ticket.ServerId != serverId ||
                !string.Equals(ticket.Account, account, StringComparison.Ordinal))
                return false;
            tickets.Remove(token);
            accountId = ticket.AccountId;
            return true;
        }
    }
}
