using System.Buffers.Binary;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>模块423854的127系装备协议，不混用4/141辅助系统。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>已记录过编码失败的装备槽，避免重复刷日志。</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, byte> equipSlotFaults = new();

    /// <summary>注册已确认的普通装备穿脱请求，由统一入口保证入游状态和账号门。</summary>
    private void RegisterEquipHandlers()
    {
        RegisterBinary(127, 12, ChangeEquipmentAsync);
        // 127/13 装备部位开启：客户端 DragonSonPanel 的锁图标按部位逐个上报（roleId+pos）。
        RegisterBinary(127, 13, UnlockEquipmentAsync);
        RegisterBinary(127, 73, AwakeDiqiAsync);
        RegisterBinary(127, 76, UnAwakeDiqiAsync);
        RegisterBinary(4, 123, MergeSuperiorEquipAsync);
        RegisterBinary(4, 124, SplitSuperiorEquipAsync);
    }

    /// <summary>登录推送 127/71：帝器觉醒等级，客户端不主动查询。</summary>
    /// <param name="session">入游会话。</param><param name="role">角色。</param>
    /// <returns>推送完成的任务。</returns>
    private Task SendDiqiAwakeStateAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, 127, 71, DiqiHelper.StateBody(config, role));

    /// <summary>127/73 帝器觉醒升级：正文为槽位，成功后回 127/72 单件状态。</summary>
    /// <param name="session">入游会话。</param><param name="body">4 字节槽位。</param>
    /// <returns>提交与回执完成的任务。</returns>
    private async Task AwakeDiqiAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("帝器觉醒请求长度无效。");
        int pos = BinaryPrimitives.ReadInt32LittleEndian(body);
        int level = 0;
        await CommitGameplayAsync(session, role => level = DiqiHelper.Awake(role, config, pos));
        await SendAsync(session, 127, 72, DiqiHelper.OneBody(pos, level));
    }

    /// <summary>127/76 退回觉醒：正文为槽位与目标等级，成功后回 127/72 单件状态。</summary>
    /// <param name="session">入游会话。</param><param name="body">8 字节槽位与等级。</param>
    /// <returns>提交与回执完成的任务。</returns>
    private async Task UnAwakeDiqiAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("帝器退回觉醒请求长度无效。");
        int pos = BinaryPrimitives.ReadInt32LittleEndian(body);
        int level = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        int applied = 0;
        await CommitGameplayAsync(session, role => applied = DiqiHelper.UnAwake(role, config, pos, level));
        await SendAsync(session, 127, 72, DiqiHelper.OneBody(pos, applied));
    }

    /// <summary>
    /// C4/123 上阶链接（客户端「铸龙」按钮）：int 部位 + double 实例编号 + int 容器号。
    /// 服务端此前完全不响应 4/123，客户端在 DragonEquipLinkWin 点「铸龙」没有任何回包。
    /// 原实现按“换一件更高阶装备顶上去”处理，但客户端界面的进度、属性与套装全部以
    /// equipBaseProto.supId（字段4）为准，服务端从不发这个字段，龙装的五行灵珠/八奇技/
    /// 龙御八荒三个页签永远显示 0 件、全部上锁。现在改为把本体装备链接到材料装备编号，
    /// 材料被吞掉，本体保留并记录 supId，登录与变更推送都会带上。
    /// </summary>
    /// <param name="session">持有账号门的入游会话。</param><param name="body">16字节上阶链接正文。</param>
    /// <returns>链接事务提交及原生成功回包完成的任务。</returns>
    private async Task MergeSuperiorEquipAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 16)
            throw new InvalidDataException("上阶链接请求长度无效。");
        int position = BinaryPrimitives.ReadInt32LittleEndian(body);
        long uid = ReadItemUid(body.AsSpan(4));
        int bag = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(12));
        if (bag is not (1 or 8 or 15))
            throw new GameplayException("上阶链接来源容器无效。");
        // 铸龙只是等阶提升，没有跨角色共享事实：先发布候选、由周期存档落库，
        // 避免每次点铸龙都同步写一份2MB角色JSON造成数秒卡顿。
        await CommitGameplayAsync(session, role => EquipHelper.LinkSuperior(role, config, position, uid),
            deferPersistence: true);
        // 客户端 doSuperiorEquipMerge 只读包号即关闭默认窗口并广播成功。
        await SendAsync(session, 4, 123, []);
    }

    /// <summary>
    /// C4/124 铸龙拆解：把已链接的上阶装备退回本体，正文 4 字节部位，回包回同一部位，
    /// 客户端 doSuperiorEquipSplit 读回包部位后广播 split 并刷新装备槽。
    /// </summary>
    /// <param name="session">持有账号门的入游会话。</param><param name="body">4 字节部位。</param>
    /// <returns>拆解事务提交与回执完成的任务。</returns>
    private async Task SplitSuperiorEquipAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("铸龙拆解请求长度无效。");
        int position = BinaryPrimitives.ReadInt32LittleEndian(body);
        await CommitGameplayAsync(session, role => EquipHelper.SplitSuperior(role, config, position),
            deferPersistence: true);
        await SendAsync(session, 4, 124, Integers(position));
    }

    /// <summary>处理主角色穿脱，普通装备使用主包或乾坤袋，星盘装备使用专用袋。</summary>
    /// <param name="session">持有账号门的入游会话。</param><param name="body">固定24字节穿脱正文。</param>
    /// <returns>穿脱事务提交及客户端同步完成的任务。</returns>
    private async Task ChangeEquipmentAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 24)
            throw new InvalidDataException("装备穿脱请求长度无效。");
        int roleId = BinaryPrimitives.ReadInt32LittleEndian(body);
        int position = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        long uid = ReadItemUid(body.AsSpan(8));
        int parameter = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(16));
        int bag = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(20));
        // 17 是武神装备专属容器：客户端从“武神专属背包”直接穿戴时上报的就是 17，
        // 不放行会让武神装备永远停在背包里、面板只能显示“未穿戴”。
        if (roleId != 0 || bag is not (1 or 8 or 13 or 15 or 17 or 18) || parameter != 0 ||
            bag == 18 && !AstrolabeHelper.IsPosition(position) ||
            bag == 13 && !EquipHelper.IsDragonSonPosition(position) ||
            bag == 15 && !EquipHelper.IsBeastAreaPosition(position))
            throw new GameplayException("穿脱角色或来源容器无效；星盘装备请使用专用袋。");
        // 穿脱是高频操作，走延迟保存：先发布为脏角色，由SaveIntervalSeconds周期批量落库。
        await CommitGameplayAsync(session, role => EquipHelper.Change(role, config, position, uid, bag),
            deferPersistence: true);
    }

    /// <summary>登录发送已支持槽位完整状态，包括空槽，清除上次连接装备缓存。</summary>
    /// <param name="session">当前会话。</param><param name="role">已提交角色。</param>
    /// <returns>全量装备发送完成的任务。</returns>
    private Task SendEquipmentAsync(ClientSession session, RoleInfo role) => SendAsync(session, 127, 11,
        PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, 1);
            foreach (int position in EquipHelper.SupportedPositions)
            {
                // 单个槽位的辅助配置（星盘/功能门槛/宝石）可能缺条目，不能让它整包入场初始化失败：
                // 缺配置时按“空槽 + 未开放”降级发送，并把首个失败槽位写进日志便于逐项补配置。
                byte[] nested;
                try
                {
                    nested = EquipmentState(role, position,
                        role.Game.Items.SingleOrDefault(item => item.EquipSlot == position));
                }
                catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or
                    InvalidDataException)
                {
                    if (equipSlotFaults.TryAdd(position, 0))
                        UIMessage.SendUIMsg($"装备槽 {position} 状态编码失败：{ex.GetType().Name} {ex.Message}");
                    nested = EquipmentState(role, position, null);
                }
                PacketHelper.Nested(output, 2, nested);
            }
        }));

    /// <summary>只同步实际变更槽位，由调用方安排在背包删除之后、面板之前。</summary>
    /// <param name="session">当前会话。</param><param name="before">事务前角色。</param>
    /// <param name="after">已提交角色。</param><returns>变更装备发送完成的任务。</returns>
    private async Task SendEquipmentChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        // 预先建立穿戴槽位索引，避免每个部位都线性扫描全部背包物品。
        Dictionary<int, ItemInfo> oldEquipped = new();
        foreach (ItemInfo item in before.Game.Items)
        {
            if (item.EquipSlot >= 0)
                oldEquipped[item.EquipSlot] = item;
        }
        Dictionary<int, ItemInfo> currentEquipped = new();
        foreach (ItemInfo item in after.Game.Items)
        {
            if (item.EquipSlot >= 0)
                currentEquipped[item.EquipSlot] = item;
        }
        foreach (int position in EquipHelper.SupportedPositions)
        {
            oldEquipped.TryGetValue(position, out ItemInfo? old);
            currentEquipped.TryGetValue(position, out ItemInfo? current);
            bool oldOpen = EquipmentSlotOpen(before, position);
            bool currentOpen = EquipmentSlotOpen(after, position);
            bool openChanged = oldOpen != currentOpen;
            // 所有配置化功能槽位都用原生通知同步开关，不能只刷新当前物品状态。
            if (openChanged && HasFunctionOpenLimit(position))
                await SendAsync(session, 127, 13, Integers(0, position, currentOpen ? 1 : 0));
            // 合成升级保留实例UID，仍需推送新配置，不能只用UID判断槽位未变。
            // 铸龙只改 supId（实例与本体都不变），漏掉这一项会让客户端铸龙后界面毫无变化。
            if (old?.Uid == current?.Uid && old?.ItemId == current?.ItemId &&
                old?.WhiteStar == current?.WhiteStar && old?.GoldStar == current?.GoldStar &&
                old?.SuperiorEquipId == current?.SuperiorEquipId &&
                !openChanged && (!AstrolabeHelper.IsPosition(position) ||
                 (old is null || AstrolabeHelper.IsEffectiveEquipment(before, config, old)) ==
                 (current is null || AstrolabeHelper.IsEffectiveEquipment(after, config, current))))
                continue;
            await SendAsync(session, 127, 12, PacketHelper.Write(output =>
                PacketHelper.Nested(output, 1, EquipmentState(after, position, current))));
        }
    }

    /// <summary>
    /// 127/13 装备部位开启（局部）：正文为 roleId + 部位。
    /// 九转龙神九个面甲必须逐个开启，不能一进服就把 1001~1063 全部标成已开放，
    /// 否则客户端 DragonSonPanel 的九个龙子会同时解锁。
    /// </summary>
    /// <param name="session">入游会话。</param><param name="body">8 字节 roleId 与部位。</param>
    /// <returns>提交与两个原生回执发送完成的任务。</returns>
    private async Task UnlockEquipmentAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("装备部位开启请求长度无效。");
        int roleId = BinaryPrimitives.ReadInt32LittleEndian(body);
        int position = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        if (roleId != 0 || !EquipHelper.IsDragonSonPosition(position))
            throw new GameplayException("该装备部位不支持开启。");
        await CommitGameplayAsync(session,
            role => DragonSonUnlockHelper.Unlock(role, config, position), deferPersistence: true);
        RoleInfo current = roles.Get(session);
        // 127/13 是原生开启回执（roleId/部位/是否开启），127/12 同步该槽位最新状态。
        await SendAsync(session, 127, 13, Integers(0, position, 1));
        await SendAsync(session, 127, 12, PacketHelper.Write(output => PacketHelper.Nested(output, 1,
            EquipmentState(current, position,
                current.Game.Items.SingleOrDefault(item => item.EquipSlot == position)))));
        UIMessage.SendLogger($"龙神装备：开启部位 {position}（槽位已开放）。");
    }

    /// <summary>按当前系统及星盘解锁事实编码槽位状态，其他已支持普通槽位保持开放。</summary>
    /// <param name="role">候选提交前或提交后的角色快照。</param><param name="position">准确装备槽。</param>
    /// <returns>槽位当前可穿戴时为真；配置化功能槽位遵循对应系统开放状态。</returns>
    private bool EquipmentSlotOpen(RoleInfo role, int position)
    {
        // 九转龙神九个面甲必须按部位逐个开启：未点开的部位保持关闭，
        // 否则登录快照会把 1001~1063 全标成开放，九个龙子一次性全开。
        if (EquipHelper.IsDragonSonPosition(position))
            return DragonSonUnlockHelper.IsUnlocked(role, position);
        if (AstrolabeHelper.IsPosition(position))
            return AstrolabeHelper.SlotOpen(role, config, position);
        if (position is >= 928 and <= 937)
            return role.Game.OpenSystems.Contains(852);
        return !TryFunctionOpenLimit(position, out int system) ||
            role.Game.OpenSystems.Contains(system);
    }

    /// <summary>判断装备槽是否声明功能系统门槛，用于同步原生槽位开关通知。</summary>
    /// <param name="position">客户端装备位置。</param>
    /// <returns>配置包含fnopenLimit时为真。</returns>
    private bool HasFunctionOpenLimit(int position) =>
        position is >= 928 and <= 937 || TryFunctionOpenLimit(position, out _);

    /// <summary>读取装备位置配置中的功能开放系统编号。</summary>
    /// <param name="position">客户端装备位置。</param>
    /// <param name="system">成功时返回系统编号。</param>
    /// <returns>位置配置存在且声明合法fnopenLimit时为真。</returns>
    private bool TryFunctionOpenLimit(int position, out int system)
    {
        system = 0;
        if (position is >= 928 and <= 937)
        {
            system = 852;
            return true;
        }
        return config.TryEntry("EquipTypeConfig", position, out JsonElement slot) &&
            slot.TryGetProperty("fnopenLimit", out JsonElement value) &&
            value.ValueKind == JsonValueKind.Number && value.TryInt32(out system);
    }

    /// <summary>按generated equipBaseProto字段号编码基础装备，不伪造来源和高级培养值。</summary>
    /// <param name="role">当前已提交角色及槽位资格。</param>
    /// <param name="position">真实槽位。</param><param name="item">穿戴实例；空引用表示空槽。</param>
    /// <returns>可供127/11或127/12嵌套的Protobuf正文。</returns>
    private byte[] EquipmentState(RoleInfo role, int position, ItemInfo? item) => PacketHelper.Write(output =>
    {
        PacketHelper.Int(output, 1, 0); // 主角色roleId。
        PacketHelper.Int(output, 2, position);
        PacketHelper.Int(output, 3, item?.ItemId ?? 0);
        PacketHelper.Int(output, 5, EquipmentSlotOpen(role, position) ? 1 : 0);
        PacketHelper.Int(output, 10, item is null ? 0 : 10000);
        PacketHelper.Text(output, 11, "");
        PacketHelper.Int(output, 12, item?.Bind == true ? 1 : 0);
        PacketHelper.Int(output, 21, item?.WhiteStar ?? 0);
        PacketHelper.Int(output, 22, item?.GoldStar ?? 0);
        // 字段4是 equipBaseProto.supId：客户端的龙装进度、上阶属性与套装全部读它，
        // 下发 0 会让五行灵珠/八奇技/龙御八荒三个页签永远停在“0/总数、全部上锁”。
        PacketHelper.Int(output, 4, item?.SuperiorEquipId ?? 0);
        // 未持久化来源、保险和神铸时，采用generated协议的零默认值。
        foreach (int field in new[] { 6, 7, 8, 9, 14, 15, 16, 17, 18, 19, 20 })
            PacketHelper.Int(output, field, 0);
    });
}
