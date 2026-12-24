namespace WebGame.Server;

/// <summary>根据模块324251和EntitySys恢复特权卡及功能属性同步。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>登录时清空并恢复体验卡列表，同时建立主角色特殊功能属性。</summary>
    /// <param name="session">当前会话。</param><param name="role">已加载角色。</param>
    /// <returns>3/35及0/62全量发送完成的任务。</returns>
    private async Task SendPrivilegesAsync(ClientSession session, RoleInfo role)
    {
        PrivilegeInfo[] active = role.Game.Privileges.Values.Where(PrivilegeHelper.IsActive)
            .OrderBy(item => item.Id).ToArray();
        using GameByteWriter writer = new();
        writer.Int(active.Length);
        foreach (PrivilegeInfo privilege in active)
            WritePrivilege(writer, privilege);
        await SendAsync(session, 3, 35, writer.ToArray());
        await SendSpecialAttributesAsync(session, PrivilegeHelper.SpecialAttributes(role, config));
    }

    /// <summary>事务提交后发送实际变更的体验卡和特殊属性，不在扣物前宣告激活成功。</summary>
    /// <param name="session">当前会话。</param><param name="before">提交前快照。</param><param name="after">已提交快照。</param>
    /// <returns>3/36及必要0/62更新发送完成的任务。</returns>
    private async Task SendPrivilegeChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        // 被移除的特权（如赛季结束/切换时的 543/544）显式发结束时间为零，客户端立即失效。
        foreach (PrivilegeInfo removed in before.Game.Privileges.Values.OrderBy(item => item.Id))
        {
            if (after.Game.Privileges.ContainsKey(removed.Id))
                continue;
            using GameByteWriter writer = new();
            WritePrivilege(writer, new PrivilegeInfo { Id = removed.Id, EndTime = 0, Count = 0 });
            await SendAsync(session, 3, 36, writer.ToArray());
        }
        foreach (PrivilegeInfo privilege in after.Game.Privileges.Values.OrderBy(item => item.Id))
        {
            if (before.Game.Privileges.TryGetValue(privilege.Id, out PrivilegeInfo? old) &&
                old.EndTime == privilege.EndTime && old.Count == privilege.Count)
                continue;
            using GameByteWriter writer = new();
            WritePrivilege(writer, privilege);
            await SendAsync(session, 3, 36, writer.ToArray());
        }
        Dictionary<int, int> previous = PrivilegeHelper.SpecialAttributes(before, config);
        Dictionary<int, int> current = PrivilegeHelper.SpecialAttributes(after, config);
        if (previous.OrderBy(pair => pair.Key).SequenceEqual(current.OrderBy(pair => pair.Key)))
            return;
        // 客户端0/62按键更新；离开来源的键也显式发零，防止遗留有效状态。
        foreach (int type in previous.Keys)
            current.TryAdd(type, 0);
        await SendSpecialAttributesAsync(session, current);
    }

    /// <summary>写入ExperienceCardData.parser确认的int、double、int字段。</summary>
    /// <param name="writer">小端正文写入器。</param><param name="privilege">真实持久化卡状态。</param>
    private static void WritePrivilege(GameByteWriter writer, PrivilegeInfo privilege)
    {
        writer.Int(privilege.Id);
        writer.Double(privilege.EndTime);
        writer.Int(privilege.Count);
    }

    /// <summary>发送主角色功能开关，严格区别于0/8的short类型普通属性。</summary>
    /// <param name="session">当前会话。</param><param name="attributes">特殊属性type/value整数集合。</param>
    /// <returns>0/62发送完成的任务。</returns>
    private Task SendSpecialAttributesAsync(ClientSession session, Dictionary<int, int> attributes)
    {
        using GameByteWriter writer = new();
        writer.Int(0);
        writer.Int(attributes.Count);
        foreach ((int type, int value) in attributes.OrderBy(pair => pair.Key))
        {
            writer.Int(type);
            writer.Int(value);
        }
        return SendAsync(session, 0, 62, writer.ToArray());
    }
}
