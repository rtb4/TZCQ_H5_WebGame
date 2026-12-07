using System.Buffers.Binary;
using System.Globalization;

namespace WebGame.Server;

/// <summary>恢复模块344856的普通及仙玉回收、自动开关和逐项选择协议。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>按真实PB和自定义二进制分别注册回收入口，不使用消息号分支链。</summary>
    private void RegisterRecycleHandlers()
    {
        RegisterProtobuf(3, 9, Protocol.c2sRecycle.Parser, RecycleItemsAsync, rejectUnknownFields: true);
        RegisterBinary(3, 10, SetAutoRecycleAsync);
        RegisterBinary(3, 11, SelectRecycleItemsAsync);
    }

    /// <summary>将PB实例引用交给聚合事务，提交成功后分别发送实际基础和特权额外奖励。</summary>
    /// <param name="session">已持账号门的入游连接。</param><param name="request">真实c2sRecycle。</param>
    /// <returns>扣物发奖事务及S3/9结果发送完成的任务。</returns>
    private async Task RecycleItemsAsync(ClientSession session, Protocol.c2sRecycle request)
    {
        if (request.Items.Any(item => !item.HasUid))
            throw new GameplayException("回收请求缺少物品实例编号。");
        RecycleEntry[] entries = request.Items.Select(item => new RecycleEntry(item.Uid,
            item.HasType ? item.Type : null, item.HasId ? item.Id : null, item.HasCount ? item.Count : null)).ToArray();
        RecycleResult? rewards = null;
        await CommitGameplayAsync(session, role => rewards = RecycleHelper.Apply(role, config,
            request.BagType, request.Sort, request.Param, entries));
        if (rewards is null)
            throw new InvalidOperationException("回收已保存但缺少奖励结果。");
        // sort=1会压紧背包格位，完整列表同步也覆盖数量未变但索引已变化的实例。
        if (request.Sort == 1)
            await SendBagAsync(session, roles.Get(session), request.BagType);
        byte[] result = PacketHelper.Write(output =>
        {
            foreach ((int field, RewardInfo[] values) in new[]
                     { (1, rewards.Rewards), (2, rewards.AdditionalRewards) })
                foreach (RewardInfo reward in values)
                    PacketHelper.Nested(output, field, PacketHelper.Write(item =>
                {
                    PacketHelper.Int(item, 2, reward.Type);
                    PacketHelper.Int(item, 3, reward.Id);
                    PacketHelper.Int(item, 4, checked((int)reward.Count));
                }));
            PacketHelper.Int(output, 3, request.Param);
        });
        await SendAsync(session, 3, 9, result);
    }

    /// <summary>验证自动回收开关与功能特权，在候选快照中保存客户端自动提交模式。</summary>
    /// <param name="session">当前主角色连接。</param><param name="body">int状态零或一。</param>
    /// <returns>事务及统一S3/10状态同步完成的任务。</returns>
    private async Task SetAutoRecycleAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("自动回收开关请求长度无效。");
        int enabled = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (enabled is not (0 or 1))
            throw new GameplayException("自动回收开关参数无效。");
        RoleInfo current = roles.Get(session);
        Dictionary<int, int> attributes = PrivilegeHelper.SpecialAttributes(current, config);
        if (enabled == 1 && (attributes.GetValueOrDefault(3) < 1 || attributes.GetValueOrDefault(6) < 1))
            throw new GameplayException("尚未激活自动回收特权。");
        // 重复设置仍需回应客户端，但无需写库；真正变更由统一通知只发送一次。
        if (current.Game.Counters.GetValueOrDefault(RecycleHelper.AutoKey) == enabled)
        {
            await SendAsync(session, 3, 10, Integers(enabled));
            return;
        }
        await CommitGameplayAsync(session, role => role.Game.Counters[RecycleHelper.AutoKey] = enabled);
    }

    /// <summary>保存玩家实际选择；整类变更回全量，单项变更回客户端真实的S3/55。</summary>
    /// <param name="session">当前主角色连接。</param><param name="body">flag/type/index三个int。</param>
    /// <returns>事务及选择结果同步完成的任务。</returns>
    private async Task SelectRecycleItemsAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 12)
            throw new InvalidDataException("回收选择请求长度无效。");
        int flag = BinaryPrimitives.ReadInt32LittleEndian(body);
        int type = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        int index = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8));
        RoleInfo after = await CommitGameplayAsync(session, role => RecycleHelper.Select(role, config, flag, type, index));
        if (index == 0)
            await SendRecycleSelectionsAsync(session, after);
        else
        {
            int[] masks = RecycleHelper.Masks(after, config, type);
            using GameByteWriter writer = new();
            writer.Int(type);
            writer.Int(index);
            writer.Int(masks.Length);
            foreach (int mask in masks)
                writer.Double(mask);
            await SendAsync(session, 3, 55, writer.ToArray());
        }
    }

    /// <summary>登录时恢复自动开关及玩家选择，利用原客户端计时器提交回收请求。</summary>
    /// <param name="session">当前连接。</param><param name="role">已经加载的角色。</param>
    /// <returns>S3/10和S3/11状态发送完成的任务。</returns>
    private async Task SendRecycleStateAsync(ClientSession session, RoleInfo role)
    {
        await SendRecycleSelectionsAsync(session, role);
        await SendAsync(session, 3, 10, Integers(EffectiveAutoRecycle(role)));
        session.AutoRecycleSent = EffectiveAutoRecycle(role);
    }

    /// <summary>提交后同步自动模式及由熔炼互斥取消的回收选择；本方请求仍发送原生准确响应。</summary>
    /// <param name="session">当前连接。</param><param name="before">提交前状态。</param><param name="after">提交后状态。</param>
    /// <returns>必要S3/10及S3/11发送完成的任务。</returns>
    private async Task SendRecycleChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        if (session.AutoRecycleSent != EffectiveAutoRecycle(after) ||
            before.Game.Counters.GetValueOrDefault(RecycleHelper.AutoKey) !=
            after.Game.Counters.GetValueOrDefault(RecycleHelper.AutoKey))
        {
            await SendAsync(session, 3, 10, Integers(EffectiveAutoRecycle(after)));
            session.AutoRecycleSent = EffectiveAutoRecycle(after);
        }
        // 两种偏好同次变化来自互斥选择；熔炼入口不能漏掉被撤销的普通回收位图。
        if (RecycleSelectionChanged(before, after, RecycleHelper.ChoicePrefix))
            await SendRecycleSelectionsAsync(session, after);
    }

    /// <summary>按当前有效特权返回自动模式，过期后保留用户偏好但不让客户端继续自动提交。</summary>
    /// <param name="role">权威角色及特权事实。</param><returns>客户端可执行的零或一。</returns>
    private int EffectiveAutoRecycle(RoleInfo role)
    {
        Dictionary<int, int> attributes = PrivilegeHelper.SpecialAttributes(role, config);
        return role.Game.Counters.GetValueOrDefault(RecycleHelper.AutoKey) == 1 &&
            attributes.GetValueOrDefault(3) >= 1 && attributes.GetValueOrDefault(6) >= 1 ? 1 : 0;
    }

    /// <summary>比较一组持久化选择事实，避免无关计数器变更触发全量位图。</summary>
    /// <param name="before">提交前角色。</param><param name="after">提交后角色。</param>
    /// <param name="prefix">该组业务键前缀。</param><returns>选择事实发生变化时为真。</returns>
    private static bool RecycleSelectionChanged(RoleInfo before, RoleInfo after, string prefix) =>
        !before.Game.Counters.Where(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal))
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .SequenceEqual(after.Game.Counters.Where(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal))
                .OrderBy(pair => pair.Key, StringComparer.Ordinal));

    /// <summary>逐类发送完整double位图，未勾选类别明确发送零以清除旧连接缓存。</summary>
    /// <param name="session">当前连接。</param><param name="role">已持久化选择事实。</param>
    /// <returns>S3/11全量列表发送完成的任务。</returns>
    private Task SendRecycleSelectionsAsync(ClientSession session, RoleInfo role)
    {
        int[] types = config.Table("ItemRecycleConfig").EnumerateObject()
            .Select(property => int.Parse(property.Name, CultureInfo.InvariantCulture)).Order().ToArray();
        using GameByteWriter writer = new();
        writer.Int(types.Length);
        foreach (int type in types)
        {
            int[] masks = RecycleHelper.Masks(role, config, type);
            writer.Int(type);
            writer.Int(masks.Length);
            foreach (int mask in masks)
                writer.Double(mask);
        }
        return SendAsync(session, 3, 11, writer.ToArray());
    }
}
