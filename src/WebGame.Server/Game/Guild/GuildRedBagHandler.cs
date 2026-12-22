using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>行会红包（37/69~74），协议与客户端 GuildRedBagCC 对齐。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>红包有效期，24小时后过期。</summary>
    private const int RedBagLifeSeconds = 86_400;

    /// <summary>单个红包最多保留的红包条数，超过时先清理过期再拒绝。</summary>
    private const int RedBagKeepLimit = 60;

    /// <summary>注册行会红包请求；请求与推送共用子号，故只登记客户端会主动发送的两条。</summary>
    private void RegisterGuildRedBagHandlers()
    {
        RegisterBinary(37, 69, HandleRedBagSendAsync);
        RegisterBinary(37, 70, HandleRedBagTakeAsync);
    }

    /// <summary>读取红包档位配置。</summary>
    /// <param name="taskId">GuildTaskConfig 编号。</param><returns>配置项；不存在时为空。</returns>
    private JsonElement RedBagTaskConfig(int taskId) =>
        config.TryEntry("GuildTaskConfig", taskId,
            out JsonElement entry) ? entry : default;

    /// <summary>读取红包档位的元宝总额、份数上下限与货币编号。</summary>
    /// <param name="entry">GuildTaskConfig 配置项。</param>
    /// <returns>总额、最小份数、最大份数、货币类型与编号。</returns>
    private static (int Total, int MinNum, int MaxNum, int CurrencyType, int CurrencyId) RedBagTerms(JsonElement entry)
    {
        int min = entry.TryGetProperty("redBagMin", out JsonElement minValue) && minValue.TryInt32(out int minNum)
            ? Math.Max(1, minNum) : 1;
        int max = entry.TryGetProperty("redBagMax", out JsonElement maxValue) && maxValue.TryInt32(out int maxNum)
            ? Math.Max(min, maxNum) : min;
        int total = 0;
        int type = 0;
        int id = 0;
        if (entry.TryGetProperty("ybTotal", out JsonElement yb))
        {
            if (yb.TryGetProperty("count", out JsonElement count) && count.TryInt32(out int amount))
                total = Math.Max(0, amount);
            if (yb.TryGetProperty("type", out JsonElement currencyType) && currencyType.TryInt32(out int parsedType))
                type = parsedType;
            if (yb.TryGetProperty("id", out JsonElement currencyId) && currencyId.TryInt32(out int parsedId))
                id = parsedId;
        }
        return (total, min, max, type, id);
    }

    /// <summary>下发当前行会全部未过期红包。</summary>
    /// <param name="session">当前会话。</param><param name="role">当前角色。</param>
    /// <param name="guild">所属行会。</param><returns>发送任务。</returns>
    private Task SendRedBagListAsync(ClientSession session, RoleInfo role, GuildRecord guild)
    {
        using GameByteWriter writer = new();
        int now = (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        List<GuildRedBag> live = guild.RedBags().Where(bag => bag.RemainNum > 0 && bag.EndTime > now).ToList();
        writer.Int(live.Count);
        foreach (GuildRedBag bag in live)
        {
            writer.Int(bag.Id);
            writer.Double(bag.BelongId);
            writer.String(bag.Name ?? "");
            writer.Int(bag.Job);
            writer.Int(bag.Sex);
            writer.Int(bag.SubJob);
            writer.Int(bag.TaskId);
            writer.Int(bag.TotalNum);
            writer.Int(bag.RemainNum);
            writer.Int(bag.EndTime);
            writer.Int(bag.TotalMoney);
            writer.Int(bag.Records.Any(record => record.RoleId == role.ActorId) ? 1 : 0);
            writer.Int(bag.Records.Count);
            foreach (GuildRedBagRecord record in bag.Records)
            {
                writer.Double(record.RoleId);
                writer.String(record.Name ?? "");
                writer.Int(record.Count);
            }
        }
        return SendAsync(session, 37, 69, writer.ToArray());
    }

    /// <summary>下发本角色还能发放的红包档位；已发过的档位不再下发，避免重复领取奖励。</summary>
    /// <param name="session">当前会话。</param><param name="role">当前角色。</param>
    /// <returns>发送任务。</returns>
    private async Task SendRedBagSlotsAsync(ClientSession session, RoleInfo role)
    {
        foreach (JsonProperty row in config.Table("GuildTaskConfig").EnumerateObject())
        {
            if (!int.TryParse(row.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int taskId))
                continue;
            if (!row.Value.TryGetProperty("isShow", out JsonElement show) || !show.TryInt32(out int isShow) ||
                isShow != 1)
                continue;
            if (role.Game.Claims.Contains(RedBagClaim(taskId)))
                continue;
            using GameByteWriter writer = new();
            writer.Int(taskId);
            writer.Int(taskId);
            await SendAsync(session, 37, 73, writer.ToArray());
        }
    }

    /// <summary>红包发放标记，按档位一次，写入角色存档。</summary>
    /// <param name="taskId">GuildTaskConfig 编号。</param><returns>存档标记键。</returns>
    private static string RedBagClaim(int taskId) => "guildred:" + taskId.ToString(CultureInfo.InvariantCulture);

    /// <summary>处理37/69请求：按档位发放一个行会红包。</summary>
    /// <param name="session">当前会话。</param><param name="body">正文：int档位 + int份数。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleRedBagSendAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("红包发放请求长度无效。");
        int taskId = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(0));
        int sendNum = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        JsonElement entry = RedBagTaskConfig(taskId);
        if (entry.ValueKind != JsonValueKind.Object)
            throw new GameplayException("红包档位配置不存在。");
        (int total, int minNum, int maxNum, int currencyType, int currencyId) = RedBagTerms(entry);
        if (total <= 0 || currencyId <= 0)
            throw new GameplayException("该红包档位没有可发放的奖励。");
        int count = Math.Clamp(sendNum, minNum, maxNum);
        RoleInfo current = roles.Get(session);
        GuildRecord guild = RequireGuild(current);
        int now = (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string name = entry.TryGetProperty("name", out JsonElement nameValue) &&
            nameValue.ValueKind == JsonValueKind.String ? nameValue.GetString() ?? "" : "";
        await CommitGameplayAsync(session, candidate =>
        {
            string claim = RedBagClaim(taskId);
            if (candidate.Game.Claims.Contains(claim))
                throw new GameplayException("该红包已经发放过了。");
            candidate.Game.Claims.Add(claim);
            guildStore.Mutate(guild, record =>
            {
                List<GuildRedBag> bags = record.RedBags();
                bags.RemoveAll(bag => bag.RemainNum <= 0 || bag.EndTime <= now);
                if (bags.Count >= RedBagKeepLimit)
                    throw new GameplayException("行会红包太多，等过期后再发。");
                bags.Add(new GuildRedBag
                {
                    Id = bags.Count == 0 ? 1 : bags.Max(bag => bag.Id) + 1,
                    BelongId = candidate.ActorId,
                    Name = candidate.Name,
                    Job = candidate.Job,
                    Sex = candidate.Sex,
                    SubJob = candidate.Game.SubJob,
                    TaskId = taskId,
                    TotalNum = count,
                    RemainNum = count,
                    EndTime = now + RedBagLifeSeconds,
                    TotalMoney = total
                });
                record.SetRedBags(bags);
            });
            UIMessage.SendLogger($"行会红包：{candidate.Name} 发放「{name}」{count}份/共{total}元宝。");
        }, notify: true);
        using (GameByteWriter writer = new())
        {
            writer.Int(taskId);
            await SendAsync(session, 37, 74, writer.ToArray());
        }
        RoleInfo role = roles.Get(session);
        await SendRedBagListAsync(session, role, guild);
    }

    /// <summary>处理37/70请求：领取一个行会红包，每人每包一次。</summary>
    /// <param name="session">当前会话。</param><param name="body">正文：int红包编号。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleRedBagTakeAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("抢红包请求长度无效。");
        int bagId = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(0));
        RoleInfo current = roles.Get(session);
        GuildRecord guild = RequireGuild(current);
        int now = (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        int amount = 0;
        int mine = 0;
        await CommitGameplayAsync(session, candidate =>
        {
            GuildRedBag bag = guild.RedBags().FirstOrDefault(value => value.Id == bagId) ??
                throw new GameplayException("红包不存在或已过期。");
            if (bag.EndTime > 0 && bag.EndTime <= now)
                throw new GameplayException("红包已过期。");
            if (bag.RemainNum <= 0)
                throw new GameplayException("红包已被抢完。");
            if (bag.Records.Any(record => record.RoleId == candidate.ActorId))
                throw new GameplayException("你已经抢过这个红包了。");
            JsonElement entry = RedBagTaskConfig(bag.TaskId);
            if (entry.ValueKind != JsonValueKind.Object)
                throw new GameplayException("红包档位配置不存在。");
            (_, _, _, int currencyType, int currencyId) = RedBagTerms(entry);
            if (currencyId <= 0)
                throw new GameplayException("红包货币配置无效。");
            int taken = bag.Records.Sum(record => record.Count);
            amount = bag.RemainNum <= 1
                ? Math.Max(0, bag.TotalMoney - taken)
                : Math.Max(1, bag.TotalMoney / bag.TotalNum);
            if (amount <= 0)
                throw new GameplayException("红包已经没有可领取的金额。");
            RewardHelper.Apply(candidate, config, [new RewardInfo(currencyType, currencyId, amount)]);
            guildStore.Mutate(guild, record =>
            {
                List<GuildRedBag> bags = record.RedBags();
                GuildRedBag? target = bags.FirstOrDefault(value => value.Id == bagId);
                if (target is null)
                    throw new GameplayException("红包不存在或已过期。");
                target.Records.Add(new GuildRedBagRecord
                {
                    RoleId = candidate.ActorId,
                    Name = candidate.Name,
                    Count = amount
                });
                target.RemainNum = Math.Max(0, target.RemainNum - 1);
                mine = target.Records.Where(value => value.RoleId == candidate.ActorId).Sum(value => value.Count);
                record.SetRedBags(bags);
            });
        }, notify: true);
        RoleInfo role = roles.Get(session);
        using (GameByteWriter writer = new())
        {
            writer.Int(bagId);
            writer.Double(role.ActorId);
            writer.String(role.Name ?? "");
            writer.Int(amount);
            await SendAsync(session, 37, 70, writer.ToArray());
        }
        using (GameByteWriter writer = new())
        {
            writer.Int(mine);
            await SendAsync(session, 37, 72, writer.ToArray());
        }
    }
}
