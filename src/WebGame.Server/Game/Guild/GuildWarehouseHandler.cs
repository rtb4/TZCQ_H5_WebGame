using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>行会64号系统（GuildWarehouse）的顺序二进制协议，正文布局对照客户端 GuildWarehouseCC。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>仓库操作记录保留条数，避免一行的JSON无限增长。</summary>
    private const int DepotLogLimit = 60;

    /// <summary>仓库写操作允许的最大批量条数，防止异常正文一次删空。</summary>
    private const int DepotBatchLimit = 200;

    /// <summary>注册行会仓库请求；子号与客户端 regNetMsg 一一对应。</summary>
    private void RegisterGuildWarehouseHandlers()
    {
        RegisterEmpty(64, 1, HandleDepotListAsync);
        RegisterEmpty(64, 2, HandleDepotRecordsAsync);
        RegisterBinary(64, 3, HandleDepotStoreAsync);
        RegisterBinary(64, 4, HandleDepotTakeAsync);
        RegisterBinary(64, 5, HandleDepotDestroyAsync);
        RegisterEmpty(64, 6, HandleDepotBuyAsync);
        RegisterEmpty(64, 7, HandleDepotRecycleStatesAsync);
        RegisterBinary(64, 8, HandleDepotSetRecycleAsync);
        RegisterBinary(64, 9, HandleDepotShowUpAsync);
        RegisterBinary(64, 10, HandleDepotSingleAsync);
        RegisterBinary(64, 11, HandleDepotAutoRecycleAsync);
    }

    /// <summary>读取仓库物品配置；不在 GuildDepotItemConfig 里的物品不允许进出仓库。</summary>
    /// <param name="itemId">物品编号。</param><returns>配置项；不可存入时为空。</returns>
    private JsonElement DepotItemConfig(int itemId) =>
        config.TryEntry("GuildDepotItemConfig", itemId,
            out JsonElement entry) ? entry : default;

    /// <summary>读取仓库容量上限，配置缺失时按999格。</summary>
    /// <returns>仓库格数上限。</returns>
    private int DepotCapacity() =>
        config.Table("GuildDepotBaseconfig").TryGetProperty("limit", out JsonElement limit) &&
        limit.TryInt32(out int value) ? value : 999;

    /// <summary>下发仓库全量：首字节零表示客户端清空重建，随后是件数与每件三项。</summary>
    /// <param name="session">当前会话。</param><param name="guild">所属行会，未入会为空。</param>
    /// <returns>发送任务。</returns>
    private Task SendDepotListAsync(ClientSession session, GuildRecord? guild)
    {
        using GameByteWriter writer = new();
        writer.Int(0);
        List<GuildDepotItem> items = guild?.Depot() ?? [];
        writer.Int(items.Count);
        foreach (GuildDepotItem item in items)
        {
            writer.Double(item.Handle);
            writer.Int(item.ItemId);
            writer.Int(item.Count);
        }
        return SendAsync(session, 64, 1, writer.ToArray());
    }

    /// <summary>处理64/1请求：按行会公共记录下发仓库全量。</summary>
    /// <param name="session">当前会话。</param><returns>处理任务。</returns>
    private async Task HandleDepotListAsync(ClientSession session)
    {
        await SyncGuildMembershipAsync(session);
        GuildRecord? guild = guildStore.ByRole(roles.Get(session).ActorId);
        await SendDepotListAsync(session, guild);
        await SendDepotSettingsAsync(session, 6, guild);
    }

    /// <summary>下发64/6三项设置：无限购买次数、只显示可提升、单件领取。</summary>
    /// <param name="session">当前会话。</param><param name="system">消息号。</param>
    /// <param name="guild">所属行会。</param><returns>发送任务。</returns>
    private Task SendDepotSettingsAsync(ClientSession session, byte system, GuildRecord? guild)
    {
        using GameByteWriter writer = new();
        writer.Int(guild?.DepotBuyTime ?? 0);
        writer.Int(guild?.DepotShowUp ?? 0);
        writer.Int(guild?.DepotSingle ?? 0);
        return SendAsync(session, 64, system, writer.ToArray());
    }

    /// <summary>处理64/2请求：下发最近若干条仓库操作记录。</summary>
    /// <param name="session">当前会话。</param><returns>处理任务。</returns>
    private async Task HandleDepotRecordsAsync(ClientSession session)
    {
        GuildRecord? guild = guildStore.ByRole(roles.Get(session).ActorId);
        using GameByteWriter writer = new();
        List<GuildDepotLog> logs = guild?.DepotLogs() ?? [];
        int take = Math.Min(logs.Count, DepotLogLimit);
        writer.Int(take);
        foreach (GuildDepotLog log in logs.Skip(logs.Count - take))
        {
            writer.Int(log.OptType);
            writer.Int(log.ItemId);
            writer.Double(log.Time);
            writer.String(log.Name ?? "");
            writer.Int(log.Count);
        }
        await SendAsync(session, 64, 2, writer.ToArray());
    }

    /// <summary>处理64/3请求：把背包实例存入行会仓库，同一物品编号合并数量。</summary>
    /// <param name="session">当前会话。</param><param name="body">正文：double实例 + int数量。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleDepotStoreAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 12)
            throw new InvalidDataException("仓库存放请求长度无效。");
        double handleValue = ReadDouble(body, 0);
        int count = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8));
        if (handleValue <= 0 || handleValue > BagHelper.MaximumExactInteger || count <= 0)
            throw new GameplayException("仓库存放参数无效。");
        long handle = (long)handleValue;
        GuildRecord guild = RequireGuild(roles.Get(session));
        RoleInfo current = roles.Get(session);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        GuildDepotItem? stored = null;
        bool recycled = false;
        await CommitGameplayAsync(session, candidate =>
        {
            ItemInfo item = candidate.Game.Items.FirstOrDefault(value => value.Uid == handle && value.BagType == 1 &&
                value.EquipSlot < 0) ?? throw new GameplayException("仓库只能存放主背包里未穿戴的物品。");
            if (item.Bind)
                throw new GameplayException("绑定物品不能存入行会仓库。");
            JsonElement definition = DepotItemConfig(item.ItemId);
            if (definition.ValueKind != JsonValueKind.Object)
                throw new GameplayException("该物品不能存入行会仓库。");
            if (count > item.Count)
                throw new GameplayException("存放数量超过拥有数量。");
            int index = definition.TryGetProperty("index", out JsonElement indexValue) &&
                indexValue.TryInt32(out int parsedIndex) ? parsedIndex : 0;
            recycled = guild.DepotAutoRecycle == 1 && DepotSelected(guild.DepotRecycle(), index);
            if (recycled)
            {
                // 开了自动回收且该品类被勾选：不进仓库，直接按配置换成行会积分。
                RewardHelper.Apply(candidate, config, DepotRewards(definition, count));
                guildStore.Mutate(guild, record =>
                    AppendDepotLog(record, 2, item.ItemId, current.Name, count, now));
            }
            else
            {
                guildStore.Mutate(guild, record =>
                {
                    List<GuildDepotItem> items = record.Depot();
                    GuildDepotItem? slot = items.FirstOrDefault(value => value.ItemId == item.ItemId);
                    if (slot is null)
                    {
                        if (items.Count >= DepotCapacity())
                            throw new GameplayException("行会仓库已满。");
                        slot = new GuildDepotItem
                        {
                            Handle = NextDepotHandle(items),
                            ItemId = item.ItemId,
                            Count = 0
                        };
                        items.Add(slot);
                    }
                    slot.Count = checked(slot.Count + count);
                    slot.Time = now;
                    record.SetDepot(items);
                    AppendDepotLog(record, 1, item.ItemId, current.Name, count, now);
                    stored = slot;
                });
            }
            BagHelper.Remove(candidate, handle, count);
        }, notify: true);
        if (recycled || stored is null)
            return;
        using GameByteWriter writer = new();
        writer.Double(stored.Handle);
        writer.Int(stored.ItemId);
        writer.Int(stored.Count);
        await SendAsync(session, 64, 3, writer.ToArray());
    }

    /// <summary>处理64/4请求：从仓库取出到主背包，按配置扣取出成本并校验大陆门槛。</summary>
    /// <param name="session">当前会话。</param><param name="body">正文：double实例 + int数量。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleDepotTakeAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 12)
            throw new InvalidDataException("仓库取出请求长度无效。");
        double handleValue = ReadDouble(body, 0);
        int count = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8));
        if (handleValue <= 0 || handleValue > BagHelper.MaximumExactInteger || count <= 0)
            throw new GameplayException("仓库取出参数无效。");
        long handle = (long)handleValue;
        RoleInfo current = roles.Get(session);
        GuildRecord guild = RequireGuild(current);
        string roleName = current.Name;
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        int remaining = 0;
        await CommitGameplayAsync(session, candidate =>
        {
            GuildDepotItem slot = guild.Depot().FirstOrDefault(value => value.Handle == handle) ??
                throw new GameplayException("仓库物品不存在。");
            if (count > slot.Count)
                throw new GameplayException("取出数量超过仓库数量。");
            JsonElement definition = DepotItemConfig(slot.ItemId);
            if (definition.ValueKind != JsonValueKind.Object)
                throw new GameplayException("该物品不能从行会仓库取出。");
            if (definition.TryGetProperty("mainLand", out JsonElement mainLand) && mainLand.TryInt32(out int land) &&
                land > 0 && GameplayConditionHelper.Appearance(candidate, 165, config) < land)
                throw new GameplayException("大陆进度不足，不能取出该物品。");
            if (definition.TryGetProperty("costs", out JsonElement costs) && costs.ValueKind == JsonValueKind.Array)
                RewardHelper.Consume(candidate, config, RewardHelper.Read(costs));
            BagHelper.Add(candidate, config, slot.ItemId, count);
            guildStore.Mutate(guild, record =>
            {
                List<GuildDepotItem> items = record.Depot();
                GuildDepotItem? target = items.FirstOrDefault(value => value.Handle == handle);
                if (target is null)
                    throw new GameplayException("仓库物品不存在。");
                target.Count -= count;
                remaining = Math.Max(0, target.Count);
                if (target.Count <= 0)
                    items.Remove(target);
                record.SetDepot(items);
                AppendDepotLog(record, 0, target.ItemId, roleName, count, now);
            });
        }, notify: true);
        using GameByteWriter writer = new();
        writer.Double(handleValue);
        writer.Int(remaining);
        await SendAsync(session, 64, 4, writer.ToArray());
        // 客户端取出后总会整条删掉仓库格，部分取出时补发一次全量，避免剩余数量显示成零。
        if (remaining > 0)
            await SendDepotListAsync(session, guild);
    }

    /// <summary>处理64/5请求：回收选中的仓库物品，按配置换成行会积分并写记录。</summary>
    /// <param name="session">当前会话。</param><param name="body">正文：int条数 + 若干double实例。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleDepotDestroyAsync(ClientSession session, byte[] body)
    {
        if (body.Length < 4)
            throw new InvalidDataException("仓库销毁请求长度无效。");
        int total = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(0));
        if (total <= 0 || total > DepotBatchLimit || body.Length != 4 + total * 8)
            throw new InvalidDataException("仓库销毁请求条数无效。");
        List<long> handles = [];
        for (int index = 0; index < total; index++)
        {
            double value = ReadDouble(body, 4 + index * 8);
            if (value <= 0 || value > BagHelper.MaximumExactInteger)
                throw new GameplayException("仓库销毁参数无效。");
            handles.Add((long)value);
        }
        RoleInfo current = roles.Get(session);
        GuildRecord guild = RequireGuild(current);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        List<long> removed = [];
        List<RewardInfo> rewards = [];
        await CommitGameplayAsync(session, candidate =>
        {
            guildStore.Mutate(guild, record =>
            {
                List<GuildDepotItem> items = record.Depot();
                foreach (long handle in handles)
                {
                    GuildDepotItem? target = items.FirstOrDefault(value => value.Handle == handle);
                    if (target is null)
                        continue;
                    items.Remove(target);
                    removed.Add(handle);
                    rewards.AddRange(DepotRewards(DepotItemConfig(target.ItemId), target.Count));
                    AppendDepotLog(record, 2, target.ItemId, current.Name, target.Count, now);
                }
                record.SetDepot(items);
            });
            if (rewards.Count > 0)
                RewardHelper.Apply(candidate, config, rewards);
        }, notify: true);
        using GameByteWriter writer = new();
        writer.Int(removed.Count);
        foreach (long handle in removed)
            writer.Double(handle);
        await SendAsync(session, 64, 5, writer.ToArray());
    }

    /// <summary>处理64/6请求：购买仓库“无限购买”下一档，扣元宝后发奖励。</summary>
    /// <param name="session">当前会话。</param><returns>处理任务。</returns>
    private async Task HandleDepotBuyAsync(ClientSession session)
    {
        RoleInfo current = roles.Get(session);
        GuildRecord guild = RequireGuild(current);
        JsonElement table = config.Table("GuildDepotFirstConfig");
        int next = guild.DepotBuyTime + 1;
        if (!table.TryGetProperty(next.ToString(CultureInfo.InvariantCulture), out JsonElement tier))
        {
            int max = config.Table("GuildDepotBaseconfig").TryGetProperty("buyMaxCfgId",
                out JsonElement maxValue) && maxValue.TryInt32(out int maxId) ? maxId : next;
            if (!table.TryGetProperty(max.ToString(CultureInfo.InvariantCulture), out tier))
                throw new GameplayException("仓库无限购买配置不存在。");
        }
        await CommitGameplayAsync(session, candidate =>
        {
            if (tier.TryGetProperty("cost", out JsonElement cost) && cost.ValueKind == JsonValueKind.Array)
                RewardHelper.Consume(candidate, config, RewardHelper.Read(cost));
            if (tier.TryGetProperty("rewards", out JsonElement rewards) && rewards.ValueKind == JsonValueKind.Array)
                RewardHelper.Apply(candidate, config, RewardHelper.Read(rewards));
            guildStore.Mutate(guild, record => record.DepotBuyTime = checked(record.DepotBuyTime + 1));
        }, notify: true);
        await SendDepotSettingsAsync(session, 6, guild);
    }

    /// <summary>处理64/7请求：下发仓库回收勾选位图，按32位一段只回非零段。</summary>
    /// <param name="session">当前会话。</param><returns>处理任务。</returns>
    private async Task HandleDepotRecycleStatesAsync(ClientSession session)
    {
        GuildRecord? guild = guildStore.ByRole(roles.Get(session).ActorId);
        List<long> words = guild?.DepotRecycle() ?? [];
        using GameByteWriter writer = new();
        int count = words.Count(value => value != 0);
        writer.Int(count);
        for (int word = 0; word < words.Count; word++)
        {
            if (words[word] == 0)
                continue;
            writer.Int(word + 1);
            writer.Double(words[word]);
        }
        await SendAsync(session, 64, 7, writer.ToArray());
    }

    /// <summary>处理64/8请求：保存回收勾选位图，正文为若干对“配置序号+是否勾选”。</summary>
    /// <param name="session">当前会话。</param><param name="body">正文：int对数 + 对数组 Ints(2)。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleDepotSetRecycleAsync(ClientSession session, byte[] body)
    {
        if (body.Length < 4)
            throw new InvalidDataException("仓库回收勾选请求长度无效。");
        int total = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(0));
        if (total < 0 || total > DepotBatchLimit * 10 || body.Length != 4 + total * 8)
            throw new InvalidDataException("仓库回收勾选请求条数无效。");
        GuildRecord guild = RequireGuild(roles.Get(session));
        guildStore.Mutate(guild, record =>
        {
            List<long> words = record.DepotRecycle();
            for (int index = 0; index < total; index++)
            {
                int slot = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4 + index * 8));
                int selected = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8 + index * 8));
                if (slot <= 0)
                    continue;
                int word = (slot - 1) / 32;
                while (words.Count <= word)
                    words.Add(0);
                long bit = 1L << ((slot - 1) % 32);
                words[word] = selected != 0 ? words[word] | bit : words[word] & ~bit;
            }
            record.SetDepotRecycle(words);
        });
    }

    /// <summary>处理64/9请求：保存“只显示可提升物品”开关并回包。</summary>
    /// <param name="session">当前会话。</param><param name="body">正文：int开关。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleDepotShowUpAsync(ClientSession session, byte[] body)
    {
        int value = ReadSwitch(body, "仓库显示");
        GuildRecord guild = RequireGuild(roles.Get(session));
        guildStore.Mutate(guild, record => record.DepotShowUp = value);
        await SendDepotSettingsAsync(session, 6, guild);
    }

    /// <summary>处理64/10请求：保存“单件领取”开关并回包。</summary>
    /// <param name="session">当前会话。</param><param name="body">正文：int开关。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleDepotSingleAsync(ClientSession session, byte[] body)
    {
        int value = ReadSwitch(body, "仓库单件领取");
        GuildRecord guild = RequireGuild(roles.Get(session));
        guildStore.Mutate(guild, record => record.DepotSingle = value);
        await SendDepotSettingsAsync(session, 6, guild);
    }

    /// <summary>处理64/11请求：保存仓库自动回收开关并原样回包。</summary>
    /// <param name="session">当前会话。</param><param name="body">正文：int开关。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleDepotAutoRecycleAsync(ClientSession session, byte[] body)
    {
        int value = ReadSwitch(body, "仓库自动回收");
        GuildRecord guild = RequireGuild(roles.Get(session));
        guildStore.Mutate(guild, record => record.DepotAutoRecycle = value);
        using GameByteWriter writer = new();
        writer.Int(value);
        await SendAsync(session, 64, 11, writer.ToArray());
    }

    /// <summary>读取开关正文，只接受零或一。</summary>
    /// <param name="body">请求正文。</param><param name="name">错误提示中的功能名。</param>
    /// <returns>规范化后的开关值。</returns>
    private static int ReadSwitch(byte[] body, string name)
    {
        if (body.Length != 4)
            throw new InvalidDataException($"{name}开关请求长度无效。");
        int value = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(0));
        if (value is not (0 or 1))
            throw new GameplayException($"{name}开关参数无效。");
        return value;
    }

    /// <summary>为新仓库物品分配实例编号，仓库内唯一且与角色背包编号不冲突。</summary>
    /// <param name="items">当前仓库物品。</param><returns>新的实例编号。</returns>
    private static long NextDepotHandle(List<GuildDepotItem> items)
    {
        long handle = 1;
        foreach (GuildDepotItem item in items)
            handle = Math.Max(handle, item.Handle + 1);
        return handle;
    }

    /// <summary>追加一条仓库操作记录，超出上限时丢掉最旧的。</summary>
    /// <param name="record">所属行会。</param><param name="optType">0取出、1存放、2销毁。</param>
    /// <param name="itemId">物品编号。</param><param name="name">操作人。</param>
    /// <param name="count">数量。</param><param name="now">操作时刻。</param>
    private static void AppendDepotLog(GuildRecord record, int optType, int itemId, string name, int count, long now)
    {
        List<GuildDepotLog> logs = record.DepotLogs();
        logs.Add(new GuildDepotLog { OptType = optType, ItemId = itemId, Time = now, Name = name, Count = count });
        if (logs.Count > DepotLogLimit)
            logs.RemoveRange(0, logs.Count - DepotLogLimit);
        record.SetDepotLogs(logs);
    }

    /// <summary>判断配置序号是否被勾选回收。</summary>
    /// <param name="words">32位一段的位图。</param><param name="index">GuildDepotItemConfig.index，1基。</param>
    /// <returns>勾选为真。</returns>
    private static bool DepotSelected(List<long> words, int index)
    {
        if (index <= 0)
            return false;
        int word = (index - 1) / 32;
        return word < words.Count && (words[word] & (1L << ((index - 1) % 32))) != 0;
    }

    /// <summary>按配置的回收奖励换算件数，得到应发的行会积分。</summary>
    /// <param name="definition">GuildDepotItemConfig 配置项。</param><param name="count">回收件数。</param>
    /// <returns>奖励列表，配置缺失时为空。</returns>
    private static RewardInfo[] DepotRewards(JsonElement definition, int count)
    {
        if (definition.ValueKind != JsonValueKind.Object || count <= 0 ||
            !definition.TryGetProperty("rewards", out JsonElement rewards) ||
            rewards.ValueKind != JsonValueKind.Array)
            return [];
        List<RewardInfo> result = [];
        foreach (RewardInfo unit in RewardHelper.Read(rewards))
            result.Add(unit with { Count = unit.Count * count });
        return [.. result];
    }

    /// <summary>取出当前角色所属行会，未入会时直接拒绝。</summary>
    /// <param name="role">当前角色。</param><returns>所属行会记录。</returns>
    private GuildRecord RequireGuild(RoleInfo role) =>
        guildStore.ByRole(role.ActorId) ?? throw new GameplayException("尚未加入行会。");
}
