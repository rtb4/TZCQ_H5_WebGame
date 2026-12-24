using System.Buffers.Binary;
using System.Text.Json;
using WebGame.Server.EquipEnhanceProtocol;

namespace WebGame.Server;

/// <summary>模块423854的127系装备协议，不混用4/141辅助系统。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>注册已确认的普通装备穿脱请求，由统一入口保证入游状态和账号门。</summary>
    private void RegisterEquipHandlers()
    {
        RegisterBinary(127, 12, ChangeEquipmentAsync);
        // 122 图腾魂印升阶随机属性查询：EquipTypeAttrSystem(sysId=127) sendPrimordiaAttrs(type)=C127/80。
        RegisterBinary(127, 80, QueryPrimordialRandAttrsAsync);
        // 霸主神装（至尊装备257系统）：客户端UserEquip（PackageID.Equip=4）的sendSuperiorEquipMerge(123)/sendSuperiorEquipSplit(124)。
        RegisterBinary(4, 123, MergeSuperiorEquipAsync);
        RegisterBinary(4, 124, SplitSuperiorEquipAsync);
        // 装备投保（系统923 NewInsurePanel）：客户端NewInsureCC（sysId=PackageID.Equip=4）PB消息125投保/126自动续保。
        RegisterProtobuf(4, 125, c2sPosInsure.Parser, InsureEquipmentAsync, rejectUnknownFields: true);
        RegisterProtobuf(4, 126, c2sPosInsureAutoRenew.Parser, InsureAutoRenewAsync, rejectUnknownFields: true);
    }

    /// <summary>处理装备投保 C4/125：成功后由通用装备差分推送 S127/12（isInsured/insureFlag）。</summary>
    /// <param name="session">持有账号门的入游会话。</param><param name="request">待投保装备槽位。</param>
    /// <returns>投保事务提交与通知完成的任务。</returns>
    private async Task InsureEquipmentAsync(ClientSession session, c2sPosInsure request)
    {
        await CommitGameplayAsync(session, role => EquipInsureHelper.Insure(role, config, request.Pos));
    }

    /// <summary>处理装备自动续保开关 C4/126：成功后由通用装备差分推送 S127/12（isAutoInsure）。</summary>
    /// <param name="session">持有账号门的入游会话。</param><param name="request">槽位与 0/1 开关。</param>
    /// <returns>设置事务提交与通知完成的任务。</returns>
    private async Task InsureAutoRenewAsync(ClientSession session, c2sPosInsureAutoRenew request)
    {
        await CommitGameplayAsync(session, role =>
            EquipInsureHelper.SetAutoRenew(role, config, request.Pos, request.IsAutoRenew));
    }

    /// <summary>处理霸主神装融合：int槽位 + double背包物品handle + int来源容器（客户端仅主背包1）。</summary>
    /// <param name="session">持有账号门的入游会话。</param><param name="body">固定16字节融合正文。</param>
    /// <returns>融合事务提交、装备/背包差量及原生127/123回包完成的任务。</returns>
    private async Task MergeSuperiorEquipAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 16)
            throw new InvalidDataException("霸主神装融合请求长度无效。");
        int position = BinaryPrimitives.ReadInt32LittleEndian(body);
        long uid = ReadItemUid(body.AsSpan(4));
        int bag = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(12));
        if (uid == 0 || bag != 1)
            throw new GameplayException("霸主神装融合来源无效；只能使用主背包中的至尊装备。");
        await CommitGameplayAsync(session, role => EquipHelper.MergeSuperior(role, config, position, uid, bag));
        // UserEquip(4) doSuperiorEquipMerge关闭融合窗口并触发成功特效/红点刷新；槽位supId已由127/12与背包差量同步。
        await SendAsync(session, 4, 123, Integers(position));
    }

    /// <summary>处理霸主神装拆分：int槽位，返还配置sResolveCost对应槽位supId装备到主背包。</summary>
    /// <param name="session">持有账号门的入游会话。</param><param name="body">固定4字节槽位正文。</param>
    /// <returns>拆分事务提交、装备/背包差量及原生127/124回包完成的任务。</returns>
    private async Task SplitSuperiorEquipAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("霸主神装拆分请求长度无效。");
        int position = BinaryPrimitives.ReadInt32LittleEndian(body);
        await CommitGameplayAsync(session, role => EquipHelper.SplitSuperior(role, config, position));
        // UserEquip(4) doSuperiorEquipSplit读取int槽位并清mergeDMap、触发拆分成功特效。
        await SendAsync(session, 4, 124, Integers(position));
    }

    /// <summary>处理祖灵图腾升阶随机属性查询 C127/80：四字节升阶类型，回 S127/80 各槽位已点亮属性编号。</summary>
    /// <param name="session">持有账号门的入游会话。</param><param name="body">单个小端 int 升阶类型（242/245/248/251/254）。</param>
    /// <returns>随机属性查询回包完成的任务。</returns>
    private async Task QueryPrimordialRandAttrsAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("祖灵图腾升阶随机属性查询长度无效。");
        int type = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (!PrimordialTotemHelper.IsUpgradeType(type))
            throw new GameplayException("祖灵图腾升阶类型无效。");
        RoleInfo role = roles.Get(session);
        // 客户端 postPrimordialAttrsBack：type, 分支数, 循环[id, 属性数, 属性编号...]。
        using GameByteWriter writer = new();
        writer.Int(type);
        writer.Int(PrimordialTotemHelper.BranchIds.Length);
        foreach (int id in PrimordialTotemHelper.BranchIds)
        {
            int[] indexes = PrimordialTotemHelper.RandIndexes(role, type, id);
            writer.Int(id);
            writer.Int(indexes.Length);
            foreach (int index in indexes)
                writer.Int(index);
        }
        await SendAsync(session, 127, 80, writer.ToArray());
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
        if (roleId != 0 || bag is not (1 or 8 or 15 or 18 or 20) || parameter != 0 ||
            bag == 18 && !AstrolabeHelper.IsPosition(position) ||
            bag == 15 && !BeastAreaHelper.IsEquipSlot(position) ||
            bag == 20 && !EquipHelper.PrimordialSoulPositions.Contains(position))
            throw new GameplayException("穿脱角色或来源容器无效；星盘、魂兽领域与魂印装备请使用各自专用袋。");
        await CommitGameplayAsync(session, role => EquipHelper.Change(role, config, position, uid, bag));
    }

    /// <summary>登录发送已支持槽位完整状态，包括空槽，清除上次连接装备缓存。</summary>
    /// <param name="session">当前会话。</param><param name="role">已提交角色。</param>
    /// <returns>全量装备发送完成的任务。</returns>
    private Task SendEquipmentAsync(ClientSession session, RoleInfo role) => SendAsync(session, 127, 11,
        PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, 1);
            foreach (int position in EquipHelper.SupportedPositions)
                PacketHelper.Nested(output, 2, EquipmentState(role, position,
                    role.Game.Items.SingleOrDefault(item => item.EquipSlot == position)));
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
            if (old?.Uid == current?.Uid && old?.ItemId == current?.ItemId &&
                old?.WhiteStar == current?.WhiteStar && old?.GoldStar == current?.GoldStar &&
                old?.SupId == current?.SupId &&
                old?.Insured == current?.Insured && old?.AutoInsure == current?.AutoInsure &&
                old?.InsureFlag == current?.InsureFlag &&
                !openChanged && (!AstrolabeHelper.IsPosition(position) ||
                 (old is null || AstrolabeHelper.IsEffectiveEquipment(before, config, old)) ==
                 (current is null || AstrolabeHelper.IsEffectiveEquipment(after, config, current))))
                continue;
            await SendAsync(session, 127, 12, PacketHelper.Write(output =>
                PacketHelper.Nested(output, 1, EquipmentState(after, position, current))));
        }
    }

    /// <summary>按当前系统及星盘解锁事实编码槽位状态，其他已支持普通槽位保持开放。</summary>
    /// <param name="role">候选提交前或提交后的角色快照。</param><param name="position">准确装备槽。</param>
    /// <returns>槽位当前可穿戴时为真；配置化功能槽位遵循对应系统开放状态。</returns>
    private bool EquipmentSlotOpen(RoleInfo role, int position)
    {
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
        return config.Table("EquipTypeConfig").TryGetProperty(
                position.ToString(System.Globalization.CultureInfo.InvariantCulture), out JsonElement slot) &&
            slot.TryGetProperty("fnopenLimit", out JsonElement value) &&
            value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out system);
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
        // field4 supId：霸主神装（至尊装备257系统）融合到该槽位的装备配置ID，0为未融合。
        PacketHelper.Int(output, 4, item?.SupId ?? 0);
        PacketHelper.Int(output, 5, EquipmentSlotOpen(role, position) ? 1 : 0);
        PacketHelper.Int(output, 10, item is null ? 0 : 10000);
        PacketHelper.Text(output, 11, "");
        PacketHelper.Int(output, 12, item?.Bind == true ? 1 : 0);
        // field18/19/20 装备投保（系统923）：isInsured / isAutoInsure / insureFlag。
        PacketHelper.Int(output, 18, item?.Insured == true ? 1 : 0);
        PacketHelper.Int(output, 19, item?.AutoInsure == true ? 1 : 0);
        PacketHelper.Int(output, 20, item?.InsureFlag == true ? 1 : 0);
        PacketHelper.Int(output, 21, item?.WhiteStar ?? 0);
        PacketHelper.Int(output, 22, item?.GoldStar ?? 0);
        // 未持久化来源和神铸时，采用generated协议的零默认值；field4 supId与18/19/20投保字段已在上方真实写入。
        foreach (int field in new[] { 6, 7, 8, 9, 14, 15, 16, 17 })
            PacketHelper.Int(output, field, 0);
    });
}
