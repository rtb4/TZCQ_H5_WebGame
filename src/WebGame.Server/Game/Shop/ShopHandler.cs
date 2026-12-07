using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>固定客户端限购商店16号协议的购买、刷新及状态同步入口。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>注册限购列表刷新与购买请求。</summary>
    private void RegisterShopHandlers()
    {
        RegisterBinary(16, 13, QueryLimitShopAsync);
        RegisterBinary(16, 14, BuyLimitShopAsync);
    }

    /// <summary>发送角色全部限购购买行及累计商店消耗。</summary>
    /// <param name="session">准确在线会话。</param><param name="role">权威角色快照。</param>
    /// <returns>全部原生状态包发送完成。</returns>
    private async Task SendShopStateAsync(ClientSession session, RoleInfo role)
    {
        int[] shops = ShopHelper.Rows(config).Select(item => ShopInt(item, "shopType")).Distinct().Order().ToArray();
        foreach (int shop in shops) await SendLimitShopListAsync(session, role, shop);
        await SendShopQuotesAsync(session, role);
        using GameByteWriter costs = new();
        var totals = role.Game.Counters.Where(pair => pair.Key.StartsWith("shop:cost:", StringComparison.Ordinal))
            .Select(pair => (Id: int.Parse(pair.Key[10..], System.Globalization.CultureInfo.InvariantCulture), Count: pair.Value)).OrderBy(pair => pair.Id).ToArray();
        costs.Int(totals.Length);
        foreach (var total in totals) { costs.Int(total.Id); costs.Int(total.Count); }
        await SendAsync(session, 16, 23, costs.ToArray());
    }

    /// <summary>在提交后只同步发生变化的购买行和额度。</summary>
    /// <param name="session">准确在线会话。</param><param name="before">提交前快照。</param><param name="after">保存后快照。</param>
    /// <returns>变更包发送完成。</returns>
    private async Task SendShopChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        string[] changes = before.Game.Counters.Keys.Union(after.Game.Counters.Keys)
            .Where(key => key.StartsWith("shop:", StringComparison.Ordinal) &&
                before.Game.Counters.GetValueOrDefault(key) != after.Game.Counters.GetValueOrDefault(key)).ToArray();
        foreach (string key in changes.Where(key => key.Split(':').Length == 4)
                     .Select(key => key[..key.LastIndexOf(':')]).Distinct())
        {
            string[] parts = key.Split(':');
            if (int.TryParse(parts[1], out int shop) && int.TryParse(parts[2], out int index))
            {
                using GameByteWriter writer = new();
                writer.Int(shop); writer.Int(index); writer.Int(ShopHelper.State(after, config, shop)
                    .FirstOrDefault(row => row.Index == index).Count); writer.Int(after.Game.Counters.GetValueOrDefault($"shop:{shop}:{index}:time"));
                await SendAsync(session, 16, 14, writer.ToArray());
            }
        }
        foreach (string key in changes)
        {
            string[] parts = key.Split(':');
            if (parts.Length == 3 && parts[1] == "cost" && int.TryParse(parts[2], out int shop))
            {
                using GameByteWriter writer = new(); writer.Int(1); writer.Int(shop);
                writer.Int(after.Game.Counters.GetValueOrDefault(key)); await SendAsync(session, 16, 23, writer.ToArray());
            }
        }
        // 余额、折扣资格变化都可能改变当前展示币种；只在报价真正变化时覆盖客户端缓存。
        if (ShopHelper.MainRows(config).Any(item =>
            !ShopHelper.Quote(before, config, item).SequenceEqual(ShopHelper.Quote(after, config, item))))
            await SendShopQuotesAsync(session, after);
    }

    /// <summary>处理客户端按限购周期类型发起的列表刷新。</summary>
    /// <param name="session">当前会话。</param><param name="body">原生单int限购周期编号。</param>
    /// <returns>权威商店状态发送完成。</returns>
    private async Task QueryLimitShopAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4) throw new InvalidDataException("商店刷新请求长度无效。");
        int value = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (value != 4) throw new GameplayException("商店刷新周期无效。");
        RoleInfo role = roles.Get(session);
        int[] shops = ShopHelper.Rows(config).Where(item => ShopInt(ShopProp(item, "limitInfo"), "type") == value)
            .Select(item => ShopInt(item, "shopType")).Distinct().Order().ToArray();
        // 当前无type4商品，仍重发报价以恢复面板成本缓存。
        foreach (int shop in shops) await SendLimitShopListAsync(session, role, shop);
        await SendShopQuotesAsync(session, role);
    }

    /// <summary>校验配置行并在独立快照中完成购买及原生回执。</summary>
    /// <param name="session">持有账号门的准确会话。</param><param name="body">shopType、index、count三个int。</param>
    /// <returns>保存与购买状态同步完成。</returns>
    private async Task BuyLimitShopAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 12) throw new InvalidDataException("商店购买请求长度无效。");
        int shop = BinaryPrimitives.ReadInt32LittleEndian(body), index = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        int count = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8));
        await CommitGameplayAsync(session, candidate => ShopHelper.Buy(candidate, config, shop, index, count));
    }

    /// <summary>发送一个商店完整的原生购买状态，空列表用于清除客户端旧周期记录。</summary>
    /// <param name="session">当前会话。</param><param name="role">权威角色。</param><param name="shop">商店编号。</param>
    /// <returns>S16/13发送完成。</returns>
    private Task SendLimitShopListAsync(ClientSession session, RoleInfo role, int shop)
    {
        var rows = ShopHelper.State(role, config, shop);
        using GameByteWriter writer = new(); writer.Int(shop); writer.Int(rows.Length);
        foreach (var row in rows) { writer.Int(row.Index); writer.Int(row.Count); writer.Int(row.Time); }
        return SendAsync(session, 16, 13, writer.ToArray());
    }

    /// <summary>下发商城五页的本地权威成本，覆盖两条PHP商品及前端自行替换币种的缓存。</summary>
    /// <param name="session">准确在线会话。</param><param name="role">权威角色。</param>
    /// <returns>S16/24报价全量发送完成。</returns>
    private Task SendShopQuotesAsync(ClientSession session, RoleInfo role)
    {
        var shops = ShopHelper.MainRows(config).GroupBy(item => ShopInt(item, "shopType")).OrderBy(group => group.Key).ToArray();
        using GameByteWriter writer = new();
        writer.Int(shops.Length);
        foreach (var shop in shops)
        {
            var rows = shop.OrderBy(item => ShopInt(item, "index")).ToArray();
            writer.Int(shop.Key);
            writer.Int(rows.Length);
            foreach (var row in rows)
            {
                RewardInfo[] costs = ShopHelper.Quote(role, config, row);
                writer.Int(ShopInt(row, "index"));
                writer.Int(costs.Length);
                foreach (RewardInfo cost in costs)
                {
                    if (cost.Count > int.MaxValue)
                        throw new InvalidDataException("商城报价超过客户端int32范围。");
                    writer.Int(cost.Type);
                    writer.Int(cost.Id);
                    writer.Int((int)cost.Count);
                }
            }
        }
        return SendAsync(session, 16, 24, writer.ToArray());
    }

    /// <summary>读取商店配置整数属性。</summary>
    /// <param name="item">配置行。</param><param name="name">字段。</param><returns>字段整数或零。</returns>
    private static int ShopInt(System.Text.Json.JsonElement item, string name)
    {
        var field = ShopProp(item, name);
        return field.ValueKind == System.Text.Json.JsonValueKind.Number && field.TryGetInt32(out int value) ? value : 0;
    }

    /// <summary>读取商店配置属性。</summary>
    /// <param name="item">配置行。</param><param name="name">字段名。</param><returns>属性值。</returns>
    private static System.Text.Json.JsonElement ShopProp(System.Text.Json.JsonElement item, string name) =>
        item.ValueKind == System.Text.Json.JsonValueKind.Object && item.TryGetProperty(name, out var value) ? value : default;
}
