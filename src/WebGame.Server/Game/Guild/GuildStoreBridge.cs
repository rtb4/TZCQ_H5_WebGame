namespace WebGame.Server;

/// <summary>
/// 分支新增玩法（飞剑、天骄争锋、神魔之战等）通过该字段读取行会目录。
/// 本文件仅提供兼容桥接；本地行会主流程仍以 GuildHandler/GuildPublicState 为准。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>分支新增玩法使用的行会目录快照。</summary>
    private readonly GuildStore guildStore = new();
}
