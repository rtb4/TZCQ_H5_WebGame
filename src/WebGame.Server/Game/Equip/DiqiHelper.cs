using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>极道帝器觉醒：127/71 全量状态、127/72 单件更新、127/73 升级、127/76 退回。</summary>
internal static class DiqiHelper
{
    /// <summary>觉醒等级存在Counters，重登按同一来源重建客户端侧觉醒数据。</summary>
    private const string AwakeKey = "diqi:awake:";

    /// <summary>读取单个帝器槽的觉醒等级，零表示尚未觉醒。</summary>
    /// <param name="role">角色。</param><param name="pos">帝器槽位（1286~1295）。</param>
    /// <returns>觉醒等级。</returns>
    public static int AwakeLevel(RoleInfo role, int pos) =>
        role.Game.Counters.GetValueOrDefault(AwakeKey + pos.ToString(CultureInfo.InvariantCulture));

    /// <summary>取该槽位已穿戴的帝器，未穿戴返回空。</summary>
    /// <param name="role">角色。</param><param name="pos">帝器槽位。</param>
    /// <returns>已穿戴装备。</returns>
    public static ItemInfo? Worn(RoleInfo role, int pos) =>
        role.Game.Items.FirstOrDefault(item => item.EquipSlot == pos);

    /// <summary>按DiQiBaseConfig.posAry判断是否极道帝器的十个槽位之一。</summary>
    /// <param name="config">配置。</param><param name="pos">待校验槽位。</param>
    /// <returns>是否合法槽位。</returns>
    public static bool IsPos(GameConfig config, int pos)
    {
        JsonElement table = config.Table("DiQiBaseConfig");
        if (!table.TryGetProperty("posAry", out JsonElement posAry) || posAry.ValueKind != JsonValueKind.Array)
            return false;
        foreach (JsonElement value in posAry.EnumerateArray())
            if (value.ValueKind == JsonValueKind.Number && value.GetInt32() == pos)
                return true;
        return false;
    }

    /// <summary>装备等阶：ItemConfig.itemRank决定该槽的觉醒成本目录。</summary>
    /// <param name="config">配置。</param><param name="itemId">装备编号。</param>
    /// <returns>等阶，零表示不是帝器。</returns>
    public static int Rank(GameConfig config, int itemId)
    {
        if (!config.TryEntry("ItemConfig", itemId,
                out JsonElement item) || item.ValueKind != JsonValueKind.Object)
            return 0;
        return TaskConfigCache.Int(item, "itemRank");
    }

    /// <summary>取觉醒到目标等级的成本行，缺少表示该等阶没有这一档。</summary>
    /// <param name="config">配置。</param><param name="pos">槽位。</param><param name="rank">装备等阶。</param>
    /// <param name="level">目标觉醒等级。</param><param name="row">命中的配置行。</param>
    /// <returns>是否命中。</returns>
    public static bool TryRow(GameConfig config, int pos, int rank, int level, out JsonElement row)
    {
        row = default;
        JsonElement table = config.Table("DiQiAwakenLevelConfig");
        if (!table.TryGetProperty(pos.ToString(CultureInfo.InvariantCulture), out JsonElement byPos) ||
            !byPos.TryGetProperty(rank.ToString(CultureInfo.InvariantCulture), out JsonElement byRank) ||
            !byRank.TryGetProperty(level.ToString(CultureInfo.InvariantCulture), out JsonElement found) ||
            found.ValueKind != JsonValueKind.Object)
            return false;
        row = found;
        return true;
    }

    /// <summary>觉醒升级：校验穿戴与材料后扣成本并把等级推进一格。</summary>
    /// <param name="role">尚未提交的角色候选。</param><param name="config">配置。</param><param name="pos">槽位。</param>
    /// <returns>升级后的觉醒等级。</returns>
    public static int Awake(RoleInfo role, GameConfig config, int pos)
    {
        if (!IsPos(config, pos))
            throw new GameplayException("帝器槽位无效。");
        ItemInfo item = Worn(role, pos) ?? throw new GameplayException("该帝器槽位还没有穿戴帝器。");
        int rank = Rank(config, item.ItemId);
        if (rank <= 0)
            throw new GameplayException("该槽位穿戴的不是帝器。");
        int target = AwakeLevel(role, pos) + 1;
        if (!TryRow(config, pos, rank, target, out JsonElement row))
            throw new GameplayException("该帝器已经达到最高觉醒等级。");
        if (!row.TryGetProperty("cost", out JsonElement cost) || cost.ValueKind != JsonValueKind.Array)
            throw new GameplayException("帝器觉醒成本配置缺失。");
        RewardInfo[] costs = RewardHelper.Read(cost);
        if (costs.Length == 0)
            throw new GameplayException("帝器觉醒成本配置缺失。");
        RewardHelper.Consume(role, config, costs);
        role.Game.Counters[AwakeKey + pos.ToString(CultureInfo.InvariantCulture)] = target;
        return target;
    }

    /// <summary>退回觉醒：只降低等级，已消耗材料不返还。</summary>
    /// <param name="role">角色候选。</param><param name="config">配置。</param><param name="pos">槽位。</param>
    /// <param name="level">退回后的觉醒等级。</param><returns>退回后的等级。</returns>
    public static int UnAwake(RoleInfo role, GameConfig config, int pos, int level)
    {
        if (!IsPos(config, pos))
            throw new GameplayException("帝器槽位无效。");
        int current = AwakeLevel(role, pos);
        if (level < 0 || level >= current)
            throw new GameplayException("帝器觉醒等级无效。");
        string key = AwakeKey + pos.ToString(CultureInfo.InvariantCulture);
        if (level == 0)
            role.Game.Counters.Remove(key);
        else
            role.Game.Counters[key] = level;
        return level;
    }

    /// <summary>127/71：全部已觉醒槽位的(pos,awakeLv,isSeal,sealCD)。</summary>
    /// <param name="config">配置。</param><param name="role">角色。</param><returns>正文。</returns>
    public static byte[] StateBody(GameConfig config, RoleInfo role)
    {
        List<(int Pos, int Level)> rows = [];
        JsonElement table = config.Table("DiQiBaseConfig");
        if (table.TryGetProperty("posAry", out JsonElement posAry) && posAry.ValueKind == JsonValueKind.Array)
            foreach (JsonElement value in posAry.EnumerateArray())
            {
                if (value.ValueKind != JsonValueKind.Number)
                    continue;
                int pos = value.GetInt32();
                int level = AwakeLevel(role, pos);
                if (level > 0)
                    rows.Add((pos, level));
            }
        byte[] body = new byte[4 + rows.Count * 16];
        BinaryPrimitives.WriteInt32LittleEndian(body, rows.Count);
        int offset = 4;
        foreach ((int pos, int level) in rows)
        {
            BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(offset), pos);
            BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(offset + 4), level);
            BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(offset + 8), 0);
            BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(offset + 12), 0);
            offset += 16;
        }
        return body;
    }

    /// <summary>127/72：单个槽位的(pos,awakeLv,isSeal,sealCD)。</summary>
    /// <param name="pos">槽位。</param><param name="level">觉醒等级。</param><returns>正文。</returns>
    public static byte[] OneBody(int pos, int level)
    {
        byte[] body = new byte[16];
        BinaryPrimitives.WriteInt32LittleEndian(body, pos);
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(4), level);
        return body;
    }
}
