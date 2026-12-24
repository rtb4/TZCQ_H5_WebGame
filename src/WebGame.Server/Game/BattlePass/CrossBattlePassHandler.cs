using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>固定客户端跨服战令（系统9）：S9/82状态推送、C9/82三档领取与本服货币购买。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>登记跨服战令唯一上行消息；轮次为零表示本服货币购买，否则为领奖等级列表。</summary>
    private void RegisterCrossBattlePassHandlers() => RegisterBinary(9, 82, HandleCrossBattlePassAsync);

    /// <summary>解析82正文：首int为零走购买，否则按轮次加等级列表领奖。</summary>
    /// <param name="session">持账号门的会话。</param><param name="body">客户端正文。</param>
    /// <returns>提交与回推完成的任务。</returns>
    private async Task HandleCrossBattlePassAsync(ClientSession session, byte[] body)
    {
        if (body.Length < 8 || body.Length % 4 != 0)
            throw new InvalidDataException("跨服战令请求长度无效。");
        int round = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (round == 0)
        {
            // 客户端30/98两档按钮改成货币支付后发送[0, payId]。
            if (body.Length != 8) throw new InvalidDataException("跨服战令购买请求长度无效。");
            int payId = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
            RoleInfo bought = await CommitGameplayAsync(session,
                candidate => CrossBattlePassHelper.Buy(candidate, config, payId));
            await SendCrossBattlePassStateAsync(session, bought);
            return;
        }
        int count = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        if (count is < 1 or > 200 || body.Length != 8 + count * 4)
            throw new InvalidDataException("跨服战令领奖请求长度无效。");
        int[] levels = new int[count];
        for (int index = 0; index < count; index++)
            levels[index] = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8 + index * 4));
        RoleInfo role = await CommitGameplayAsync(session,
            candidate => CrossBattlePassHelper.Claim(candidate, config, round, levels));
        await SendCrossBattlePassStateAsync(session, role);
    }

    /// <summary>下发完整战令状态；只投影状态，不在保存流程外改写权威角色。</summary>
    /// <param name="session">目标会话。</param><param name="role">权威或刚提交的角色。</param>
    /// <returns>S9/82发送任务。</returns>
    private Task SendCrossBattlePassStateAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, CrossBattlePassHelper.SystemId, CrossBattlePassHelper.InfoMessage,
            CrossBattlePassHelper.Info(role.Clone(), config));

    /// <summary>登录与任务经验推进后仅在战令事实变化时补推状态。</summary>
    /// <param name="session">当前会话。</param><param name="before">保存前快照。</param><param name="after">保存后快照。</param>
    /// <returns>必要的S9/82发送。</returns>
    private async Task SendCrossBattlePassChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        CrossBattlePassStateInfo old = before.Game.CrossBattlePass;
        CrossBattlePassStateInfo current = CrossBattlePassHelper.Ensure(after.Clone(), config);
        if (old.PassCycle == current.PassCycle && old.Round == current.Round && old.Level == current.Level &&
            old.Experience == current.Experience && old.Bought == current.Bought &&
            old.EndTime == current.EndTime && old.FreeClaimed.SetEquals(current.FreeClaimed) &&
            old.AdvancedClaimed.SetEquals(current.AdvancedClaimed) &&
            old.SupremeClaimed.SetEquals(current.SupremeClaimed))
            return;
        await SendCrossBattlePassStateAsync(session, after);
    }
}
