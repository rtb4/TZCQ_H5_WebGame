namespace WebGame.Server;

/// <summary>
/// 不灭龙魂（SmallFunc 80/152）提升入口。客户端 DragonSoulCC.sendLevelUp 发空包，
/// postLevelUp 读两int：nLv(万年等级)、exp(当前阶经验)。服务端扣除下一阶消耗、
/// 随机加经验并在事务内保存，等级/经验权威不信任客户端。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>绑定不灭龙魂的空包提升请求。</summary>
    private void RegisterDragonSoulHandlers() =>
        RegisterEmpty(DragonSoulHelper.SystemId, 152, LevelUpDragonSoulAsync);

    /// <summary>执行一次提升；等级/经验变化由统一提交通知按 80/152 回推面板。</summary>
    /// <param name="session">持账号门的查询会话。</param>
    /// <returns>提升提交完成的任务。</returns>
    private async Task LevelUpDragonSoulAsync(ClientSession session)
    {
        await CommitGameplayAsync(session, role => DragonSoulHelper.Upgrade(role, config));
    }

    /// <summary>按 DragonSoulCC.postLevelUp 的字段序恢复等级与经验。</summary>
    private Task SendDragonSoulStateAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, DragonSoulHelper.SystemId, 152,
            Integers(DragonSoulHelper.Level(role), DragonSoulHelper.Exp(role)));

    /// <summary>只在龙魂等级或经验变化后刷新面板，避免普通玩法重复播放提升特效。</summary>
    private async Task SendDragonSoulChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        if (DragonSoulHelper.Level(before) != DragonSoulHelper.Level(after) ||
            DragonSoulHelper.Exp(before) != DragonSoulHelper.Exp(after))
            await SendDragonSoulStateAsync(session, after);
    }
}
