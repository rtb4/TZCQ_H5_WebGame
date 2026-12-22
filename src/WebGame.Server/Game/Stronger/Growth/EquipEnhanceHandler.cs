using WebGame.Server.EquipEnhanceProtocol;

namespace WebGame.Server;

/// <summary>固定客户端EquipUpLvCC的53系列普通强化入口，保存成功后发送真实结果。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>显式注册查询、强化和全身共鸣，不与127系列高级配饰共用协议。</summary>
    private void RegisterEquipEnhanceHandlers()
    {
        RegisterProtobuf(53, 1, EquipEnhanceQuery.Parser, QueryEquipEnhanceAsync, rejectUnknownFields: true);
        RegisterProtobuf(53, 2, EquipEnhanceUpgrade.Parser, UpgradeEquipEnhanceAsync, rejectUnknownFields: true);
        RegisterProtobuf(53, 3, EquipEnhanceSuitUpgrade.Parser, UpgradeEquipEnhanceSuitAsync, rejectUnknownFields: true);
    }

    /// <summary>响应客户端初始化查询，全部十部位包括零级，防止客户端最低等级漏算未强化槽位。</summary>
    /// <param name="session">准确当前会话。</param><param name="request">原生空PB。</param>
    /// <returns>53/1状态发送任务。</returns>
    private Task QueryEquipEnhanceAsync(ClientSession session, EquipEnhanceQuery request) =>
        SendEquipEnhanceStateAsync(session, roles.Get(session));

    /// <summary>提交一次强化并返回准确成功位与最终等级，失败也保留成本及降级事实。</summary>
    /// <param name="session">账号门内当前会话。</param><param name="request">真实pos/protect布局。</param>
    /// <returns>保存及53/2结果同步任务。</returns>
    private async Task UpgradeEquipEnhanceAsync(ClientSession session, EquipEnhanceUpgrade request)
    {
        int success = 0;
        RoleInfo after = await CommitGameplayAsync(session,
            role => success = EquipEnhanceHelper.Upgrade(role, config, request.Pos, request.Protect),
            deferPersistence: true);
        await SendAsync(session, 53, 2, PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, request.Pos);
            PacketHelper.Int(output, 2, EquipEnhanceHelper.Level(after, request.Pos));
            PacketHelper.Int(output, 3, success);
        }));
    }

    /// <summary>激活下一层全身强化共鸣，当前十部位最低星级不足时整体拒绝。</summary>
    /// <param name="session">当前角色会话。</param><param name="request">原生空PB。</param>
    /// <returns>保存及53/3共鸣状态任务。</returns>
    private async Task UpgradeEquipEnhanceSuitAsync(ClientSession session, EquipEnhanceSuitUpgrade request)
    {
        RoleInfo after = await CommitGameplayAsync(session,
            role => EquipEnhanceHelper.UpgradeSuit(role, config),
            deferPersistence: true);
        await SendAsync(session, 53, 3, PacketHelper.Write(output =>
            PacketHelper.Int(output, 1, EquipEnhanceHelper.SuitLevel(after))));
    }

    /// <summary>按固定s2cEnhanceInfo编码唯一共鸣和十个准确部位，不填入高级配饰等级。</summary>
    /// <param name="session">接收会话。</param><param name="role">已经保存的角色。</param>
    /// <returns>53/1状态同步任务。</returns>
    private Task SendEquipEnhanceStateAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, 53, 1, PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, EquipEnhanceHelper.SuitLevel(role));
            foreach (int position in EquipEnhanceHelper.Positions(config))
                PacketHelper.Nested(output, 2, PacketHelper.Write(part =>
                {
                    PacketHelper.Int(part, 1, position);
                    PacketHelper.Int(part, 2, EquipEnhanceHelper.Level(role, position));
                }));
        }));

    /// <summary>其他入口变更普通强化事实时同步全量；费用变化而星级不变仍由操作结果通知。</summary>
    /// <param name="session">当前会话。</param><param name="before">保存前独立快照。</param>
    /// <param name="after">保存后的真实快照。</param><returns>必要的53/1同步任务。</returns>
    private Task SendEquipEnhanceChangesAsync(ClientSession session, RoleInfo before, RoleInfo after) =>
        EquipEnhanceHelper.SuitLevel(before) != EquipEnhanceHelper.SuitLevel(after) ||
        EquipEnhanceHelper.Positions(config).Any(position =>
            EquipEnhanceHelper.Level(before, position) != EquipEnhanceHelper.Level(after, position))
            ? SendEquipEnhanceStateAsync(session, after) : Task.CompletedTask;
}
