using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>还原模块59907/462848的背包消息，所有消耗经统一事务提交。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>注册已确认的背包二进制请求，由统一入口保证入游状态和账号门。</summary>
    private void RegisterItemHandlers()
    {
        RegisterBinary(3, 1, QueryBagAsync);
        RegisterBinary(3, 7, DiscardBagItemAsync);
        RegisterBinary(3, 8, UseItemByIdAsync);
        RegisterBinary(3, 14, UseItemByUidAsync);
        RegisterBinary(3, 18, UseOptionalGiftAsync);
    }

    /// <summary>按客户端BagType查询容器；未开放容器与官方一致返回空背包，未知编号只登记一次。</summary>
    /// <param name="session">已持有账号门的入游会话。</param><param name="body">仅包含int容器编号的正文。</param>
    /// <returns>发送背包数据或完成未实现登记的任务。</returns>
    private async Task QueryBagAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("背包查询长度无效。");
        int bag = BinaryPrimitives.ReadInt32LittleEndian(body);
        // 客户端登录后会逐个查询BagType容器(4藏宝阁、5爬塔、6寻宝、7离线等)，官方统一回标准空背包。
        bool known = bag is (>= 1 and <= 8) or (>= 10 and <= 19) or 21;
        if (!known)
        {
            // 保留旧LogUnsupported按路由去重的语义，不用未知容器生成空背包。
            if (session.UnknownMessages.Add((3 << 8) | 1))
                //UIMessage.SendLogger($"尚未实现 3/1 容器 {bag}，正文 {body.Length} 字节，不发送背包数据。");
            return;
        }
        RoleInfo role = roles.Get(session);
        if (bag == 3)
            StorageHelper.RequireAccess(role, config);
        await SendBagAsync(session, role, bag);
    }

    /// <summary>解析主背包丢弃请求，在统一事务内应用已确认的销毁分支。</summary>
    /// <param name="session">已持有账号门的入游会话。</param><param name="body">bag、double实例号和数量。</param>
    /// <returns>事务提交及背包差异同步完成的任务。</returns>
    private async Task DiscardBagItemAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 16)
            throw new InvalidDataException("丢弃道具长度无效。");
        int bag = BinaryPrimitives.ReadInt32LittleEndian(body);
        long uid = ReadItemUid(body.AsSpan(4));
        int count = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(12));
        if (bag is not (1 or 8))
            throw new GameplayException("当前只支持主背包或乾坤袋物品销毁，物品已保留。");
        ItemInfo? item = roles.Get(session).Game.Items.FirstOrDefault(value => value.Uid == uid &&
            value.BagType == bag && value.EquipSlot < 0);
        if (item is null)
            throw new GameplayException("物品不存在，物品已保留。");
        JsonElement description = config.Table("ItemDescConfig").GetProperty(
            BagHelper.ItemConfig(config, item.ItemId).GetProperty("descIndex").GetInt32()
                .ToString(CultureInfo.InvariantCulture));
        // 缺少交易/销毁规则时保留物品，不能把漏配解释为允许销毁。
        if (!description.TryGetProperty("deal", out JsonElement options) ||
            options.ValueKind != JsonValueKind.Array)
            throw new GameplayException("物品丢弃规则缺失，物品已保留。");
        bool canDeal = options.EnumerateArray().Any(value => value.GetInt32() == 1);
        if (canDeal && !item.Bind)
            await DropPlayerItemAsync(session, bag, uid, count);
        else
            await CommitGameplayAsync(session, role => DiscardItem(role, bag, uid, count));
    }

    /// <summary>按配置编号使用主角色道具，数量和效果由统一业务校验。</summary>
    /// <param name="session">已持有账号门的入游会话。</param>
    /// <param name="body">配置编号、数量和调用方参数；主角色通常传零，已核实数量窗传容器一或八。</param>
    /// <returns>事务提交及客户端同步完成的任务。</returns>
    private async Task UseItemByIdAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 12)
            throw new InvalidDataException("按编号使用道具长度无效。");
        int itemId = BinaryPrimitives.ReadInt32LittleEndian(body);
        int count = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        int argument = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8));
        // 微信/快捷容器只允许主背包或乾坤袋，其他附加参数仍拒绝；具体容器由统一扣物校验。
        if (argument is not (0 or 1 or 8))
            throw new GameplayException("当前只支持主角色使用道具。");
        await UseConfiguredItemAsync(session, new ItemUseRequest(itemId, count, BagType: argument), 0);
    }

    /// <summary>按实例使用主背包或快捷容器道具，拒绝串扣实例或解释未知附加参数。</summary>
    /// <param name="session">已持有账号门的入游会话。</param><param name="body">固定32字节实例使用正文。</param>
    /// <returns>指定实例事务提交及客户端同步完成的任务。</returns>
    private async Task UseItemByUidAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 32)
            throw new InvalidDataException("按实例使用道具长度无效。");
        long uid = ReadItemUid(body);
        double argument = BinaryPrimitives.ReadDoubleLittleEndian(body.AsSpan(8));
        int count = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(16));
        int roleId = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(20));
        int bag = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(24));
        int remaining = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(28));
        if (argument != 0 || roleId != 0 || bag is not (1 or 2 or 8) || remaining is < 0 or > 10000)
            throw new GameplayException("当前道具使用参数尚未支持。");
        ItemInfo? item = roles.Get(session).Game.Items.FirstOrDefault(item => item.Uid == uid &&
            item.BagType == bag && item.EquipSlot < 0);
        if (item is null)
            throw new GameplayException("对应容器中不存在该物品，物品已保留。");
        await UseConfiguredItemAsync(session, new ItemUseRequest(item.ItemId, count, uid, bag), remaining);
    }

    /// <summary>读取真实C3/18自选请求，全部options使用原数组一基索引；第四协议字段仅用于批次展示。</summary>
    /// <param name="session">持有账号门的主角色会话。</param>
    /// <param name="body">四个Int32：道具编号、数量、选项索引和剩余批次数。</param>
    /// <returns>候选变更、角色保存及实际奖励通知完成的任务。</returns>
    private async Task UseOptionalGiftAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 16)
            throw new InvalidDataException("自选礼包请求长度无效。");
        int itemId = BinaryPrimitives.ReadInt32LittleEndian(body);
        int count = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        int selection = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8));
        int remaining = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(12));
        if (selection <= 0 || remaining is < 0 or > 10000)
            throw new GameplayException("自选礼包选项或批次参数无效，物品已保留。");
        await UseConfiguredItemAsync(session,
            new ItemUseRequest(itemId, count, Selection: selection), remaining);
    }

    /// <summary>将全部通用使用入口接入同一候选保存链，提交完成后才展示真实奖励。</summary>
    /// <param name="session">持有账号门的准确会话。</param><param name="request">统一解码后的使用请求。</param>
    /// <param name="remaining">客户端分包剩余数，不参与权限校验、消耗或奖励计算。</param>
    /// <returns>保存、背包属性差异及必要奖励窗口同步完成的任务。</returns>
    private async Task UseConfiguredItemAsync(ClientSession session, ItemUseRequest request, int remaining)
    {
        if (MainlandTrialIsActive(session))
            throw new GameplayException("渡劫期间不能使用道具。");
        if (BagHelper.ItemConfig(config, request.ItemId).TryGetProperty("useType", out JsonElement type) &&
            type.GetInt32() == 28)
        {
            if (request.Selection != 0)
                throw new GameplayException("旅行道具不包含自选项，物品已保留。");
            // 传送必须先离场，再把扣石和坐标提交为同一候选，避免旧场景残留实体。
            await UseTravelItemAsync(session, request);
            return;
        }
        RoleInfo before = roles.Get(session);
        ItemUseResult? result = null;
        await CommitGameplayAsync(session, role => result = itemUses.Use(role, request));
        // 原生直升结果独立于普通奖励窗；保存成功后，即使没有资源奖励也必须通知。
        if (request.ItemId is 21154 or 21305)
        {
            JsonElement argument = BagHelper.ItemConfig(config, request.ItemId).GetProperty("useArg");
            bool converted = before.Game.Counters.GetValueOrDefault("doom-sphere:level") >=
                argument.GetProperty("maxLv").GetInt32();
            await SendDoomLevelItemResultAsync(session, converted);
        }
        if (result is null || session.InputStop.IsCancellationRequested ||
            result.Rewards.Length == 0 && request.Selection == 0)
            return;
        // 自选成功即需回执，客户端依赖S3/14结束批次；非自选无资源奖励时不补未知空包。
        // postUseItemBack读取四Int32奖励；effect=0已有实录依据，仅关闭额外表现特效。
        using GameByteWriter writer = new();
        writer.Int(remaining);
        writer.Int(result.Rewards.Length);
        foreach (RewardInfo reward in result.Rewards)
        {
            writer.Int(reward.Type);
            writer.Int(reward.Id);
            writer.Int(checked((int)reward.Count));
            writer.Int(0);
        }
        await SendAsync(session, 3, 14, writer.ToArray());
    }

    /// <summary>按客户端确认文案销毁绑定或不可交易物品，不将真正丢地请求变成销毁。</summary>
    /// <param name="role">事务内独立角色快照。</param><param name="bag">主背包或乾坤袋容器。</param>
    /// <param name="uid">真实物品实例编号。</param>
    /// <param name="count">不超过该实例持有数量的正数；丢弃窗口没有使用道具的500上限。</param>
    /// <exception cref="GameplayException">归属、数量、物品或安全区限制不满足时保留物品。</exception>
    private void DiscardItem(RoleInfo role, int bag, long uid, int count)
    {
        ItemInfo? item = role.Game.Items.FirstOrDefault(item => item.Uid == uid &&
            item.BagType == bag && item.EquipSlot < 0);
        if (item is null || count <= 0 || item.Count < count)
            throw new GameplayException("物品不存在或数量不足。");
        JsonElement entry = BagHelper.ItemConfig(config, item.ItemId);
        string descId = entry.GetProperty("descIndex").GetInt32().ToString(CultureInfo.InvariantCulture);
        if (!config.Table("ItemDescConfig").TryGetProperty(descId, out JsonElement description))
            throw new GameplayException("物品说明配置缺失，物品已保留。");
        if (description.GetProperty("type").GetInt32() == 74)
            throw new GameplayException("该物品不可丢弃。");
        if (!description.TryGetProperty("deal", out JsonElement options) ||
            options.ValueKind != JsonValueKind.Array)
            throw new GameplayException("物品销毁规则缺失，物品已保留。");
        bool canDeal = options.EnumerateArray().Any(value => value.GetInt32() == 1);
        if (!canDeal && options.EnumerateArray().Any(value => value.GetInt32() == 7))
            throw new GameplayException("该物品不可销毁。");

        // 客户端安全区来自区域配置逐格登记，不能根据地图名称或副本类型扩大范围。
        JsonElement area = config.GetMap(role.InstanceId, role.MapId).Area;
        if (area.TryGetProperty("safeArea", out JsonElement safeArea) &&
            safeArea.EnumerateArray().Any(point => point.GetProperty("posX").GetInt32() == role.X &&
                point.GetProperty("posY").GetInt32() == role.Y))
            throw new GameplayException("安全区域内不能丢弃物品。");
        BagHelper.Remove(role, uid, count);
    }

    /// <summary>读取客户端double实例编号，拒绝舍入、负数和非有限数。</summary>
    /// <param name="body">以double UID开始的请求正文。</param>
    /// <returns>可无损表示的整数；零值由穿脱业务单独解释。</returns>
    private static long ReadItemUid(ReadOnlySpan<byte> body)
    {
        double uid = BinaryPrimitives.ReadDoubleLittleEndian(body);
        if (!double.IsFinite(uid) || uid < 0 || uid > BagHelper.MaximumExactInteger || Math.Truncate(uid) != uid)
            throw new InvalidDataException("物品实例编号无效。");
        return (long)uid;
    }

    /// <summary>登录时发送本地支持的容器完整状态，准确清空客户端旧缓存。</summary>
    /// <param name="session">当前会话。</param><param name="role">已提交角色。</param>
    /// <returns>全部背包发送完成的任务。</returns>
    private async Task SendInventoryAsync(ClientSession session, RoleInfo role)
    {
        foreach (int bag in new[] { 1, 2, 3, 8, 12, 18 })
            await SendBagAsync(session, role, bag);
    }

    /// <summary>发送一个容器的全量包；大背包按正文上限分段。</summary>
    /// <param name="session">当前会话。</param><param name="role">已提交快照。</param>
    /// <param name="bag">已支持容器编号。</param><returns>发送完成的任务。</returns>
    private async Task SendBagAsync(ClientSession session, RoleInfo role, int bag)
    {
        ItemInfo[] items = role.Game.Items.Where(item => item.EquipSlot < 0 && item.BagType == bag)
            .OrderBy(item => item.Index).ToArray();
        // 每段最多200件，即使全部为184字节装备也低于应用包上限。
        int offset = 0;
        do
        {
            using GameByteWriter writer = new();
            writer.Byte(offset == 0 ? (byte)0 : (byte)1);
            writer.Byte((byte)bag);
            int length = Math.Min(200, items.Length - offset);
            writer.Int(length);
            for (int index = offset; index < offset + length; index++)
                WriteBagItem(writer, items[index]);
            await SendAsync(session, 3, 1, writer.ToArray());
            offset += length;
        } while (offset < items.Length);
    }

    /// <summary>提交后先删除离开背包的实例，再新增或更新实际变化的实例。</summary>
    /// <param name="session">当前会话。</param><param name="before">事务前快照。</param>
    /// <param name="after">已提交快照。</param><returns>物品差异发送完成的任务。</returns>
    private async Task SendItemChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        Dictionary<long, ItemInfo> old = before.Game.Items.Where(item => item.EquipSlot < 0)
            .ToDictionary(item => item.Uid);
        Dictionary<long, ItemInfo> current = after.Game.Items.Where(item => item.EquipSlot < 0)
            .ToDictionary(item => item.Uid);
        bool noviceGiftClaim = Enumerable.Range(1, 3).Select(NoviceGiftHelper.ClaimKey)
            .Any(key => after.Game.Claims.Contains(key) && !before.Game.Claims.Contains(key));
        foreach (ItemInfo item in old.Values)
            if (!current.TryGetValue(item.Uid, out ItemInfo? next) || next.BagType != item.BagType)
            {
                using GameByteWriter writer = new();
                writer.Int(item.BagType);
                writer.Double(item.Uid);
                writer.Int(1);
                await SendAsync(session, 3, 4, writer.ToArray());
            }
        foreach (ItemInfo item in current.Values.OrderBy(item => item.Index))
        {
            if (!old.TryGetValue(item.Uid, out ItemInfo? previous) || previous.BagType != item.BagType)
            {
                using GameByteWriter writer = new();
                writer.Int(item.BagType);
                WriteBagItem(writer, item);
                writer.Int(1);
                writer.Int(0);
                // 礼包实录普通奖励isFirst=0、两件外观=1；不把全部新实例都标成首次外观提示。
                writer.Int(previous is null &&
                    (!noviceGiftClaim || item.ItemId is 381229 or 381337) ? 1 : 0);
                await SendAsync(session, 3, 3, writer.ToArray());
            }
            else if (item.ItemId != previous.ItemId || item.Bind != previous.Bind ||
                     item.WhiteStar != previous.WhiteStar || item.GoldStar != previous.GoldStar ||
                     !item.Attributes.OrderBy(pair => pair.Key)
                         .SequenceEqual(previous.Attributes.OrderBy(pair => pair.Key)))
            {
                // 同UID升级可能改变配置或实例属性；先删旧视图，再按完整协议重建，避免客户端保留旧物品。
                using (GameByteWriter writer = new())
                {
                    writer.Int(previous.BagType);
                    writer.Double(previous.Uid);
                    writer.Int(1);
                    await SendAsync(session, 3, 4, writer.ToArray());
                }
                using (GameByteWriter writer = new())
                {
                    writer.Int(item.BagType);
                    WriteBagItem(writer, item);
                    writer.Int(1);
                    writer.Int(0);
                    writer.Int(0);
                    await SendAsync(session, 3, 3, writer.ToArray());
                }
            }
            else if (item.Count != previous.Count || item.Index != previous.Index)
            {
                using GameByteWriter writer = new();
                writer.Double(item.Uid);
                writer.Int(item.BagType);
                writer.Int(item.Index);
                writer.Int(item.Count);
                for (int index = 0; index < 9; index++)
                    writer.Int(index == 3 ? 10000 : 0);
                await SendAsync(session, 3, 2, writer.ToArray());
            }
        }
    }

    /// <summary>写入ItemData完整结构，装备和普通道具分别采用客户端对应分支。</summary>
    /// <param name="writer">当前小端正文。</param><param name="item">已提交且仍在背包的实例。</param>
    private void WriteBagItem(GameByteWriter writer, ItemInfo item)
    {
        // 实包1301..1308中基础装备也是msgType=0；只有独立词条才需要属性扩展分支。
        bool equipment = BagHelper.IsEquipment(config, item.ItemId) && item.Attributes.Count > 0;
        writer.Double(item.Uid);
        writer.Int(item.ItemId);
        writer.Int(item.Count);
        writer.Int(item.BagType);
        writer.Int(item.Bind ? 1 : 0);
        writer.Int(item.Index);
        writer.Int(equipment ? 1 : 0);
        writer.Int(0); // 合并装备编号。
        writer.Int(0); // 特殊经验玉经验。
        writer.Int(0); // 保险。
        writer.Int(10000); // 原协议随机品质万分比，未生成随机词条。
        writer.Int(0);
        if (equipment)
        {
            KeyValuePair<int, double>[] attributes = item.Attributes.OrderBy(pair => pair.Key).ToArray();
            if (attributes.Length > 8)
                throw new InvalidDataException("背包装备实例属性超过已实现协议的八项上限。");
            for (int index = 0; index < 8; index++)
            {
                writer.Int(index < attributes.Length ? attributes[index].Key : 0);
                double value = index < attributes.Length ? attributes[index].Value : 0;
                if (!double.IsFinite(value) || value < int.MinValue || value > int.MaxValue ||
                    value != Math.Truncate(value))
                    throw new InvalidDataException("背包装备实例属性超出int32。");
                writer.Int((int)value);
            }
            for (int index = 0; index < 16; index++)
                writer.Int(0);
            writer.Int(0);
        }
        else
        {
            // 无神技标记时后续恰好八个int，不插入技能数量字段。
            for (int index = 0; index < 9; index++)
                writer.Int(index == 7 ? item.WhiteStar : index == 8 ? item.GoldStar : 0);
        }
    }
}
