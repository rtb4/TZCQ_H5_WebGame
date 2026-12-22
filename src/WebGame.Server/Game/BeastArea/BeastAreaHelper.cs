using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>魂兽领域的战位解锁、出战、升级与 55 系包体编码。</summary>
/// <remarks>
/// 客户端 BeastAreaCC(systemId=55) 的判定链：
/// regPb(1)=s2cBeastAreaData、regPb(2)=s2cWarPosInfo、regPb(4)=s2cBeastAreaInfo；
/// checkDeploy 先看 warPos.unlock（来自 55/1 的 warPos 数组，收到即为已解锁），
/// 再看所选领域 isActive（核心位穿着 BeastAreaConfig.coreEquipId），然后发 55/5 出战。
/// 服务器此前一条 55 系协议都没有，posMap 恒空，所以永远提示“该战位未解锁”。
/// </remarks>
internal static class BeastAreaHelper
{
    /// <summary>客户端 PackageID，魂兽领域全部协议在 55 系。</summary>
    public const byte SystemId = 55;

    /// <summary>s2cBeastAreaData：全量领域与战位。</summary>
    public const byte DataMessage = 1;

    /// <summary>s2cWarPosInfo：单个战位变更。</summary>
    public const byte WarPosMessage = 2;

    /// <summary>s2cBeastAreaInfo：单个领域出战状态变更。</summary>
    public const byte AreaInfoMessage = 4;

    /// <summary>BeastAreaConfig / BeastAreaWarConfig 的固定战位与领域数量。</summary>
    public const int MaxId = 26;

    /// <summary>读取配置里的全部战位编号，按升序返回。</summary>
    /// <param name="config">已加载配置。</param><param name="table">表名。</param>
    /// <returns>排好序的编号数组，缺表返回空数组。</returns>
    public static int[] Ids(GameConfig config, string table)
    {
        JsonElement root = config.Table(table);
        if (root.ValueKind != JsonValueKind.Object)
            return [];
        return root.EnumerateObject()
            .Select(property => int.TryParse(property.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) ? id : 0)
            .Where(id => id is > 0 and <= MaxId)
            .OrderBy(id => id)
            .ToArray();
    }

    /// <summary>把魂兽领域出战到指定战位，同一领域只能占一个战位。</summary>
    /// <param name="role">正在计算的候选角色。</param><param name="config">已加载配置。</param>
    /// <param name="warPos">目标战位编号。</param><param name="areaId">魂兽领域编号。</param>
    public static void Deploy(RoleInfo role, GameConfig config, int warPos, int areaId)
    {
        RequireWarPos(config, warPos);
        RequireArea(config, areaId);
        BeastAreaStateInfo state = role.Game.BeastArea;
        int occupied = state.PosArea.FirstOrDefault(pair => pair.Value == areaId).Key;
        if (occupied > 0 && occupied != warPos)
            throw new GameplayException("该魂兽领域已在其他战位出战。");
        // 覆盖原战位时把旧领域的等级保留在该战位上，符合客户端“战位养成、领域可换”的模型。
        state.PosArea[warPos] = areaId;
        state.PosLv.TryAdd(warPos, 0);
        state.PosBLv.TryAdd(warPos, 0);
    }

    /// <summary>战位解锁：本服全部战位默认已解锁，重复调用只回执现状。</summary>
    /// <param name="role">正在计算的候选角色。</param><param name="config">已加载配置。</param>
    /// <param name="warPos">请求解锁的战位编号。</param>
    public static void Open(RoleInfo role, GameConfig config, int warPos)
    {
        RequireWarPos(config, warPos);
        role.Game.BeastArea.PosLv.TryAdd(warPos, 0);
        role.Game.BeastArea.PosBLv.TryAdd(warPos, 0);
    }

    /// <summary>升级战位对应领域：必须有出战领域，扣配置 cost，等级加一。</summary>
    /// <param name="role">正在计算的候选角色。</param><param name="config">已加载配置。</param>
    /// <param name="warPos">目标战位编号。</param>
    public static void UpLevel(RoleInfo role, GameConfig config, int warPos)
    {
        RequireWarPos(config, warPos);
        BeastAreaStateInfo state = role.Game.BeastArea;
        if (!state.PosArea.TryGetValue(warPos, out int areaId) || areaId <= 0)
            throw new GameplayException("上阵魂兽后才可升级领域。");
        int lv = state.PosLv.TryGetValue(warPos, out int current) ? current : 0;
        if (!TryGetRow(config, "BeastAreaLvConfig", warPos, lv + 1, out JsonElement next))
            throw new GameplayException("该领域已达最高等级。");
        if (next.TryGetProperty("cost", out JsonElement cost) && cost.ValueKind == JsonValueKind.Array)
            RewardHelper.Consume(role, config, RewardHelper.Read(cost));
        state.PosLv[warPos] = lv + 1;
    }

    /// <summary>突破战位领域星级：校验选中的魂兽装备，扣货币与材料后突破星级加一。</summary>
    /// <param name="role">正在计算的候选角色。</param><param name="config">已加载配置。</param>
    /// <param name="warPos">目标战位编号。</param><param name="uids">客户端选中的魂兽装备实例编号。</param>
    public static void BreakThrough(RoleInfo role, GameConfig config, int warPos, IReadOnlyList<long> uids)
    {
        RequireWarPos(config, warPos);
        BeastAreaStateInfo state = role.Game.BeastArea;
        if (!state.PosArea.TryGetValue(warPos, out int areaId) || areaId <= 0)
            throw new GameplayException("上阵魂兽后才可突破领域。");
        int star = state.PosBLv.TryGetValue(warPos, out int current) ? current : 0;
        if (!TryGetRow(config, "BeastAreaBreakthroughConfig", warPos, star + 1, out JsonElement next))
            throw new GameplayException("该领域已达最高突破星级。");
        // 先校验材料与硬性条件，全部通过后再扣货币，避免半途失败留下已扣资源。
        ConsumeMaterials(role, config, next, uids);
        if (next.TryGetProperty("cost", out JsonElement cost) && cost.ValueKind == JsonValueKind.Array)
            RewardHelper.Consume(role, config, RewardHelper.Read(cost));
        state.PosBLv[warPos] = star + 1;
    }

    /// <summary>校验并逐件扣除突破选中的魂兽装备，部位与品质必须匹配 selectCost。</summary>
    /// <param name="role">候选角色。</param><param name="config">已加载配置。</param>
    /// <param name="row">BeastAreaBreakthroughConfig 的下一档。</param><param name="uids">选中的实例编号。</param>
    private static void ConsumeMaterials(RoleInfo role, GameConfig config, JsonElement row, IReadOnlyList<long> uids)
    {
        if (!row.TryGetProperty("selectCost", out JsonElement select) || select.ValueKind != JsonValueKind.Object)
            return;
        int count = Number(select, "cnt");
        int quality = Number(select, "quality");
        string compare = select.TryGetProperty("cmp", out JsonElement cmp) && cmp.ValueKind == JsonValueKind.String
            ? cmp.GetString() ?? "=="
            : "==";
        int[] positions = select.TryGetProperty("pos", out JsonElement pos) && pos.ValueKind == JsonValueKind.Array
            ? [.. pos.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Number).Select(item => item.GetInt32())]
            : [];
        if (count <= 0)
            return;
        if (uids.Count != count)
            throw new GameplayException($"突破需要选择{count}件魂兽装备。");
        if (uids.Distinct().Count() != uids.Count)
            throw new GameplayException("突破材料不能重复选择。");
        int[] slots = PosItemTypes(config);
        foreach (long uid in uids)
        {
            ItemInfo? item = role.Game.Items.FirstOrDefault(entry => entry.Uid == uid && entry.EquipSlot < 0);
            if (item is null)
                throw new GameplayException("选中的突破材料不在背包中。");
            // 客户端按 posItemType 下标+1 与 selectCost.pos 比对部位，服务端用同一规则。
            int index = Array.IndexOf(slots, EquipType(config, item.ItemId));
            if (index < 0 || !positions.Contains(index + 1))
                throw new GameplayException("选中的装备部位不符合本次突破要求。");
            if (!Matches(EquipQuality(config, item.ItemId), quality, compare))
                throw new GameplayException("选中的装备品质不符合本次突破要求。");
        }
        foreach (long uid in uids)
            BagHelper.Remove(role, uid, 1);
    }

    /// <summary>读取 BeastAreaBaseConfig.posItemType，即允许作为突破材料的装备部位类型。</summary>
    /// <param name="config">已加载配置。</param><returns>部位类型数组，缺表时为空。</returns>
    private static int[] PosItemTypes(GameConfig config)
    {
        JsonElement baseConfig = config.Table("BeastAreaBaseConfig");
        return baseConfig.ValueKind == JsonValueKind.Object &&
            baseConfig.TryGetProperty("posItemType", out JsonElement types) &&
            types.ValueKind == JsonValueKind.Array
            ? [.. types.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Number).Select(item => item.GetInt32())]
            : [];
    }

    /// <summary>
    /// 读取物品的装备部位类型。魂兽装备（如 700000 玄龟御域の兽魂）的部位只写在
    /// ItemDescConfig[ItemConfig.descIndex].equipType 里，ItemConfig 本身没有 equipType，
    /// 旧实现拿 itemId 直接查描叙表必然落空，部位判成 -1，突破就报“部位不符合”。
    /// </summary>
    /// <param name="config">已加载配置。</param><param name="itemId">物品编号。</param><returns>部位类型，未知为零。</returns>
    private static int EquipType(GameConfig config, int itemId)
    {
        int descIndex = LookupInt(config, "ItemConfig", itemId, "descIndex");
        if (descIndex > 0)
        {
            int fromDesc = LookupInt(config, "ItemDescConfig", descIndex, "equipType");
            if (fromDesc > 0)
                return fromDesc;
        }
        return LookupInt(config, "ItemConfig", itemId, "equipType");
    }

    /// <summary>读取魂兽装备品质，先查 BeastAreaEquipAttrConfig 再退回 ItemConfig.quality。</summary>
    /// <param name="config">已加载配置。</param><param name="itemId">物品编号。</param><returns>品质档次，未知为零。</returns>
    private static int EquipQuality(GameConfig config, int itemId)
    {
        int quality = LookupInt(config, "BeastAreaEquipAttrConfig", itemId, "quality");
        return quality > 0 ? quality : LookupInt(config, "ItemConfig", itemId, "quality");
    }

    /// <summary>按表名与编号读取一行里的整数字段。</summary>
    /// <param name="config">已加载配置。</param><param name="table">表名。</param>
    /// <param name="id">行编号。</param><param name="field">字段名。</param><returns>字段值，缺失为零。</returns>
    private static int LookupInt(GameConfig config, string table, int id, string field)
    {
        JsonElement root = config.Table(table);
        return root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out JsonElement row) &&
            row.ValueKind == JsonValueKind.Object &&
            row.TryGetProperty(field, out JsonElement value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt32()
            : 0;
    }

    /// <summary>按配置的比较符判断实际品质是否满足要求。</summary>
    /// <param name="actual">装备实际品质。</param><param name="expected">配置要求品质。</param>
    /// <param name="compare">配置比较符。</param><returns>满足时为真。</returns>
    private static bool Matches(int actual, int expected, string compare) => compare switch
    {
        ">" => actual > expected,
        ">=" => actual >= expected,
        "<" => actual < expected,
        "<=" => actual <= expected,
        "!=" => actual != expected,
        _ => actual == expected
    };

    /// <summary>读取配置行里的整数字段。</summary>
    /// <param name="row">配置行。</param><param name="field">字段名。</param><returns>字段值，缺失为零。</returns>
    private static int Number(JsonElement row, string field) =>
        row.TryGetProperty(field, out JsonElement value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt32()
            : 0;

    /// <summary>编码 s2cBeastAreaData：全部领域出战标记与全部战位进度。</summary>
    /// <param name="role">权威角色。</param><param name="config">已加载配置。</param>
    /// <returns>可直接发送的包体。</returns>
    public static byte[] DataBody(RoleInfo role, GameConfig config)
    {
        BeastAreaStateInfo state = role.Game.BeastArea;
        List<byte> body = new(512);
        foreach (int areaId in Ids(config, "BeastAreaConfig"))
        {
            List<byte> item = new(8);
            ProtoBody.WriteInt32(item, 1, areaId);
            ProtoBody.WriteBool(item, 2, state.PosArea.ContainsValue(areaId));
            ProtoBody.WriteMessage(body, 1, [.. item]);
        }
        foreach (int warPos in Ids(config, "BeastAreaWarConfig"))
            ProtoBody.WriteMessage(body, 2, WarPosBody(state, warPos));
        return [.. body];
    }

    /// <summary>编码 s2cWarPosInfo：外层字段一包一个战位。</summary>
    /// <param name="role">权威角色。</param><param name="warPos">战位编号。</param>
    /// <returns>可直接发送的包体。</returns>
    public static byte[] WarPosMessageBody(RoleInfo role, int warPos)
    {
        List<byte> body = new(24);
        ProtoBody.WriteMessage(body, 1, WarPosBody(role.Game.BeastArea, warPos));
        return [.. body];
    }

    /// <summary>编码 s2cBeastAreaInfo：只带领域编号与出战标记，posData 客户端不读取。</summary>
    /// <param name="role">权威角色。</param><param name="areaId">领域编号。</param>
    /// <returns>可直接发送的包体。</returns>
    public static byte[] AreaInfoBody(RoleInfo role, int areaId)
    {
        List<byte> info = new(12);
        ProtoBody.WriteInt32(info, 1, areaId);
        ProtoBody.WriteBool(info, 2, role.Game.BeastArea.PosArea.ContainsValue(areaId));
        List<byte> body = new(24);
        ProtoBody.WriteMessage(body, 1, [.. info]);
        return [.. body];
    }

    /// <summary>构造单个 beastAreaWarPosProto，四个字段都是客户端 required。</summary>
    private static byte[] WarPosBody(BeastAreaStateInfo state, int warPos)
    {
        List<byte> item = new(20);
        ProtoBody.WriteInt32(item, 1, warPos);
        ProtoBody.WriteInt32(item, 2, state.PosLv.GetValueOrDefault(warPos));
        ProtoBody.WriteInt32(item, 3, state.PosBLv.GetValueOrDefault(warPos));
        ProtoBody.WriteInt32(item, 4, state.PosArea.GetValueOrDefault(warPos));
        return [.. item];
    }

    /// <summary>校验战位编号存在于 BeastAreaWarConfig。</summary>
    private static void RequireWarPos(GameConfig config, int warPos)
    {
        if (warPos is < 1 or > MaxId || !config.TryEntry("BeastAreaWarConfig", warPos, out _))
            throw new GameplayException("魂兽领域战位编号无效。");
    }

    /// <summary>校验领域编号存在于 BeastAreaConfig。</summary>
    private static void RequireArea(GameConfig config, int areaId)
    {
        if (areaId is < 1 or > MaxId || !config.TryEntry("BeastAreaConfig", areaId, out _))
            throw new GameplayException("魂兽领域编号无效。");
    }

    /// <summary>读取两级键的配置行，用于战位等级与突破档。</summary>
    private static bool TryGetRow(GameConfig config, string table, int first, int second, out JsonElement row)
    {
        row = default;
        JsonElement root = config.Table(table);
        return root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty(first.ToString(CultureInfo.InvariantCulture), out JsonElement levels) &&
            levels.ValueKind == JsonValueKind.Object &&
            levels.TryGetProperty(second.ToString(CultureInfo.InvariantCulture), out row) &&
            row.ValueKind == JsonValueKind.Object;
    }
}
