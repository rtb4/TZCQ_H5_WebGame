using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 九转龙神的「珍宝」镶嵌（客户端 DragonSonInlayCC，网络包 80 系）。
/// </summary>
/// <remarks>
/// 客户端 regPb(175)=s2cDragonSonInlayInfo、regPb(178)=s2cDragonSonInlayPos；
/// 上行 C80/175 空包取全量、C80/176{uid,bagType,pos} 镶嵌、C80/177{pos} 卸下。
/// 宝石本体是 ItemConfig.bagType=14 的 21610xxx 珍宝，放在容器 14（BagType.DragonSonInlay）；
/// 镶嵌事实存 Counters["dragon-son-inlay:{pos}"]=物品编号，与铭文宝石一样把宝石从背包移走，
/// 卸下时按 14 号袋发回，避免同一件珍宝同时显示在背包和孔位上。
/// 孔位 1..45 来自 DragonSonInlayConfig：每个孔位声明所属九子 type、对应面甲 equipPos、
/// 可镶嵌珍宝跳转 jumpId，以及 actLv/actAttr（珍宝等级达到 actLv 才额外激活的孔位属性）。
/// </remarks>
internal static class DragonSonInlayHelper
{
    /// <summary>客户端 PackageID.SmallFunc：龙神镶嵌全部协议在 80 系。</summary>
    public const byte SystemId = 80;

    /// <summary>s2cDragonSonInlayInfo：全部孔位与已镶嵌编号。</summary>
    public const byte InfoMessage = 175;

    /// <summary>c2sDragonSonInlayPutOn：镶嵌请求。</summary>
    public const byte PutOnMessage = 176;

    /// <summary>c2sDragonSonInlayTakeoff：卸下请求。</summary>
    public const byte TakeoffMessage = 177;

    /// <summary>s2cDragonSonInlayPos：单个孔位变更推送。</summary>
    public const byte PosMessage = 178;

    /// <summary>珍宝专用容器编号（客户端 BagType.DragonSonInlay）。</summary>
    public const int BagType = 14;

    private const string KeyPrefix = "dragon-son-inlay:";

    /// <summary>孔位事实键。</summary>
    /// <param name="pos">DragonSonInlayConfig 的一基孔位号。</param>
    /// <returns>角色状态里持久化的键名。</returns>
    public static string Key(int pos) =>
        KeyPrefix + pos.ToString(CultureInfo.InvariantCulture);

    /// <summary>读取某孔位已镶嵌的珍宝编号，零表示空孔。</summary>
    /// <param name="role">角色事实。</param><param name="pos">孔位号。</param>
    /// <returns>珍宝物品编号或零。</returns>
    public static int Inlaid(RoleInfo role, int pos) =>
        role.Game.Counters.GetValueOrDefault(Key(pos));

    /// <summary>按配置列出全部孔位号，升序。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>可镶嵌的孔位号数组。</returns>
    public static int[] Positions(GameConfig config)
    {
        JsonElement table = config.Table("DragonSonInlayConfig");
        if (table.ValueKind != JsonValueKind.Object)
            return [];
        return table.EnumerateObject()
            .Select(property => int.TryParse(property.Name, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int pos) ? pos : 0)
            .Where(pos => pos > 0)
            .OrderBy(pos => pos)
            .ToArray();
    }

    /// <summary>读取单个孔位配置；不存在时返回 false。</summary>
    /// <param name="config">固定配置。</param><param name="pos">孔位号。</param>
    /// <param name="row">输出的孔位节点。</param>
    /// <returns>配置存在时为 true。</returns>
    public static bool TryPosition(GameConfig config, int pos, out JsonElement row)
    {
        row = default;
        return pos > 0 && config.TryEntry("DragonSonInlayConfig", pos, out row) &&
            row.ValueKind == JsonValueKind.Object;
    }

    /// <summary>把指定珍宝镶进孔位：校验后可镶嵌关系，然后扣除实例并记录编号。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    /// <param name="uid">客户端选中的珍宝实例编号。</param><param name="bagType">实例所在容器。</param>
    /// <param name="pos">目标孔位。</param>
    /// <exception cref="GameplayException">孔位、实例或可镶嵌关系不合法。</exception>
    public static void PutOn(RoleInfo role, GameConfig config, long uid, int bagType, int pos)
    {
        if (!TryPosition(config, pos, out _))
            throw new GameplayException("该龙神珍宝孔位不存在。");
        if (Inlaid(role, pos) > 0)
            throw new GameplayException("该孔位已镶嵌珍宝，请先卸下。");
        ItemInfo item = role.Game.Items.FirstOrDefault(candidate => candidate.Uid == uid &&
            candidate.EquipSlot < 0 && (bagType <= 0 || candidate.BagType == bagType))
            ?? throw new GameplayException("背包中找不到该珍宝。");
        RequireInlayItem(config, item.ItemId, pos);
        item.Count--;
        if (item.Count <= 0)
            role.Game.Items.Remove(item);
        role.Game.Counters[Key(pos)] = item.ItemId;
    }

    /// <summary>从孔位卸下珍宝：按 14 号袋发回实例并清除孔位事实。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param><param name="pos">孔位号。</param>
    /// <exception cref="GameplayException">该孔位没有镶嵌。</exception>
    public static void Takeoff(RoleInfo role, GameConfig config, int pos)
    {
        int itemId = Inlaid(role, pos);
        if (itemId <= 0)
            throw new GameplayException("该孔位没有镶嵌珍宝。");
        BagHelper.Add(role, config, itemId, 1, BagType);
        role.Game.Counters.Remove(Key(pos));
    }

    /// <summary>校验物品确实是该孔位能收的珍宝：容器 14 族，且描述表 pos 含该孔位。</summary>
    /// <param name="config">固定配置。</param><param name="itemId">物品编号。</param><param name="pos">孔位号。</param>
    /// <exception cref="GameplayException">不是珍宝或该孔位不接受。</exception>
    private static void RequireInlayItem(GameConfig config, int itemId, int pos)
    {
        if (!BagHelper.IsDragonSonInlayItem(config, itemId))
            throw new GameplayException("该道具不是龙神珍宝。");
        if (!TalismanPositions(config, itemId).Contains(pos))
            throw new GameplayException("该珍宝不能镶嵌在这个孔位。");
    }

    /// <summary>读取珍宝描述表里声明的可镶嵌孔位集合。</summary>
    /// <param name="config">固定配置。</param><param name="itemId">物品编号。</param>
    /// <returns>孔位号数组；不可镶嵌时为空。</returns>
    private static int[] TalismanPositions(GameConfig config, int itemId)
    {
        if (!config.TryEntry("ItemConfig", itemId, out JsonElement entry) ||
            !entry.TryGetProperty("descIndex", out JsonElement index) || !index.TryInt32(out int desc) ||
            !config.TryEntry("ItemDescConfig", desc, out JsonElement description) ||
            !description.TryGetProperty("pos", out JsonElement positions) ||
            positions.ValueKind != JsonValueKind.Array)
            return [];
        return positions.EnumerateArray()
            .Where(value => value.ValueKind == JsonValueKind.Number)
            .Select(value => value.GetInt32())
            .ToArray();
    }

    /// <summary>编码 s2cDragonSonInlayInfo：字段一为重复 {pos,id}，空孔也发零值。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定配置。</param>
    /// <returns>可直接发送的包体。</returns>
    public static byte[] InfoBody(RoleInfo role, GameConfig config)
    {
        List<byte> body = new(256);
        foreach (int pos in Positions(config))
            ProtoBody.WriteMessage(body, 1, PosBody(role, pos));
        return [.. body];
    }

    /// <summary>编码 s2cDragonSonInlayPos：字段一为单个 {pos,id}。</summary>
    /// <param name="role">权威角色。</param><param name="pos">孔位号。</param>
    /// <returns>可直接发送的包体。</returns>
    public static byte[] PosMessageBody(RoleInfo role, int pos)
    {
        List<byte> body = new(16);
        ProtoBody.WriteMessage(body, 1, PosBody(role, pos));
        return [.. body];
    }

    /// <summary>编码单个 dragonSonInlayProto：pos=1、id=2，均为必填。</summary>
    /// <param name="role">权威角色。</param><param name="pos">孔位号。</param>
    /// <returns>子消息包体。</returns>
    private static byte[] PosBody(RoleInfo role, int pos)
    {
        List<byte> item = new(12);
        ProtoBody.WriteInt32(item, 1, pos);
        ProtoBody.WriteInt32(item, 2, Inlaid(role, pos));
        return [.. item];
    }

    /// <summary>汇总已镶嵌珍宝的固定属性、专属属性与达级孔位属性。</summary>
    /// <remarks>
    /// 珍宝配置的属性在 ItemConfig.attr / exclusiveAttr（与装备的 attrs/addAttr 不同名），
    /// 孔位配置的 actAttr 只在珍宝 itemRank ≥ actLv 时生效，按客户端面板同一判定。
    /// </remarks>
    /// <param name="role">权威角色。</param><param name="config">固定配置。</param>
    /// <returns>按孔位顺序排列的独立属性来源。</returns>
    public static KeyValuePair<int, double>[] Attributes(RoleInfo role, GameConfig config)
    {
        List<KeyValuePair<int, double>> result = [];
        foreach (int pos in Positions(config))
        {
            int itemId = Inlaid(role, pos);
            if (itemId <= 0 || !config.TryEntry("ItemConfig", itemId, out JsonElement entry))
                continue;
            string job = role.Job.ToString(CultureInfo.InvariantCulture);
            foreach (string field in new[] { "attr", "exclusiveAttr" })
                if (entry.TryGetProperty(field, out JsonElement groups))
                    ReadRows(result, groups, job);
            int rank = entry.TryGetProperty("itemRank", out JsonElement rankValue) && rankValue.TryInt32(out int value)
                ? value : 0;
            if (!TryPosition(config, pos, out JsonElement row) ||
                !row.TryGetProperty("actLv", out JsonElement actLv) || !actLv.TryInt32(out int need) ||
                need <= 0 || rank < need || !row.TryGetProperty("actAttr", out JsonElement actAttr))
                continue;
            ReadRows(result, actAttr, job);
        }
        return [.. result];
    }

    /// <summary>读取一组按职业分组、每行为 {type,value} 的属性节点。</summary>
    /// <param name="target">累加目标。</param><param name="groups">属性节点。</param><param name="job">当前职业编号。</param>
    private static void ReadRows(List<KeyValuePair<int, double>> target, JsonElement groups, string job)
    {
        if (groups.ValueKind != JsonValueKind.Object)
            return;
        foreach (string key in new[] { "0", job }.Distinct())
        {
            if (!groups.TryGetProperty(key, out JsonElement rows) || rows.ValueKind != JsonValueKind.Array)
                continue;
            foreach (JsonElement row in rows.EnumerateArray())
            {
                if (!row.TryGetProperty("type", out JsonElement type) || !type.TryInt32(out int attribute) ||
                    !row.TryGetProperty("value", out JsonElement amount) ||
                    amount.ValueKind != JsonValueKind.Number)
                    continue;
                target.Add(new(attribute, Math.Truncate(amount.GetDouble())));
            }
        }
    }
}
