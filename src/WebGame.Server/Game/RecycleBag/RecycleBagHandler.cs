namespace WebGame.Server;

/// <summary>恢复钱袋原生状态与领取入口，缺少累计依据时不把已直接发放的回收奖励再次入池。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>固定ItemRecycleSystem.sendTenRecovery只有一个空的127/50请求。</summary>
    private void RegisterRecycleBagHandlers() =>
        RegisterEmpty(127, 50, ClaimRecycleBagAsync);

    /// <summary>初始化原生钱袋余额事实；当前没有已证实的回收池来源，三种余额均为零。</summary>
    /// <param name="session">目标会话。</param><param name="role">真实角色，仅用于明确此通知属于当前角色。</param>
    /// <returns>固定四int的S127/50发送任务。</returns>
    private Task SendRecycleBagStateAsync(ClientSession session, RoleInfo role)
    {
        // 固定主会话102个S127/50均为四个零；本服未积累回收池，不能将钱包余额当成钱袋。
        return SendAsync(session, 127, 50, Integers(0, 0, 0, 0));
    }

    /// <summary>检查个人开放日、真实特权与可结算余额，不扣款也不重复发放已结算额外奖励。</summary>
    /// <param name="session">持账号门的准确会话。</param>
    /// <returns>权威余额通知及具体不可领取原因。</returns>
    private async Task ClaimRecycleBagAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        await SendRecycleBagStateAsync(session, role);
        int days = config.Table("BagBaseConfig").GetProperty("dayLimit").GetInt32();
        if (role.PersonalOpenDay <= 0 || role.PersonalOpenDay > days)
            throw new GameplayException("回收钱袋已经超过领取时间。");
        if (PrivilegeHelper.SpecialAttributes(role, config).GetValueOrDefault(35) < 1)
            throw new GameplayException("请先激活额外回收特权后领取钱袋。");
        // 普通回收已经按用户确认规则直接发secRecycleRewards，不能再按十倍文案重复发放。
        throw new GameplayException("当前没有已结算的钱袋余额，未扣除任何费用。");
    }
}
