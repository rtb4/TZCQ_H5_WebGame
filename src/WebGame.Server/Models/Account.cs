namespace WebGame.Server;

/// <summary>本地账号存档；认证秘密不保存在会话返回对象中。</summary>
public sealed class Account
{
    public int Id;
    public string AccountKey = "";
    public long CreatedAt;
    public long LastLoginAt;
}
