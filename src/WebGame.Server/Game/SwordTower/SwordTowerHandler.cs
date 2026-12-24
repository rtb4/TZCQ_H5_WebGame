namespace WebGame.Server;

/// <summary>神剑塔（PackageID.SwordTower=51）旧二进制 S51/1～3 推送入口。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>每次进入场景后同步神剑塔活动开放状态；位于神剑塔层内时补发当前层/积分/拔剑标记。</summary>
    /// <param name="session">当前就绪会话</param>
    /// <param name="role">已完成入场的角色快照</param>
    private async Task SendSwordTowerStateAsync(ClientSession session, RoleInfo role)
    {
        await SendAsync(session, SwordTowerHelper.PackageId, 2, Integers(SwordTowerHelper.IsOpen(config) ? 1 : 0));
        if (SwordTowerHelper.IsMap(config, role.InstanceId, role.MapId))
            await SendAsync(session, SwordTowerHelper.PackageId, 1,
                SwordTowerHelper.InfoPayload(role, config, role.InstanceId));
    }

    /// <summary>击杀怪物获得神剑塔积分后推送最新 S51/1 状态与 S51/3 本次新增积分提示。</summary>
    /// <param name="session">当前会话</param>
    /// <param name="role">已提交击杀的角色快照</param>
    /// <param name="gained">本次新增积分（大于零）</param>
    private async Task SendSwordTowerScoreAsync(ClientSession session, RoleInfo role, int gained)
    {
        if (gained <= 0)
            return;
        await SendAsync(session, SwordTowerHelper.PackageId, 1,
            SwordTowerHelper.InfoPayload(role, config, role.InstanceId));
        await SendAsync(session, SwordTowerHelper.PackageId, 3, Integers(gained));
    }
}
