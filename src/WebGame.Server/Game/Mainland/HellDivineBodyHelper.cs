using System.Text.Json;

namespace WebGame.Server;

/// <summary>镇狱神躯（HellDivineBody）三档材料提交与完成，全部事实落在Counters，重登按同一来源重建。</summary>
internal static class HellDivineBodyHelper
{
    private const string LevelKey = "hell:body:level";

    /// <summary>读取当前已解锁层，零表示尚未完成提交。</summary>
    /// <param name="role">角色。</param><returns>已解锁层。</returns>
    public static int Level(RoleInfo role) => role.Game.Counters.GetValueOrDefault(LevelKey);

    /// <summary>判断某档材料是否已经提交。</summary>
    /// <param name="role">角色。</param><param name="index">材料档。</param><returns>是否已提交。</returns>
    public static bool Submitted(RoleInfo role, int index) =>
        role.Game.Counters.GetValueOrDefault(PutKey(index)) > 0;

    /// <summary>按index升序读取当前层全部材料档。</summary>
    /// <param name="config">配置。</param><returns>材料档列表。</returns>
    public static IReadOnlyList<(int Index, JsonElement Row)> Rows(GameConfig config)
    {
        List<(int Index, JsonElement Row)> rows = [];
        foreach (JsonProperty layer in config.Table("HellDivineBodyConfig").EnumerateObject())
        {
            if (layer.Value.ValueKind != JsonValueKind.Object)
                continue;
            foreach (JsonProperty item in layer.Value.EnumerateObject())
                if (item.Value.ValueKind == JsonValueKind.Object)
                    rows.Add((Int(item.Value, "index"), item.Value));
            break;
        }
        rows.Sort((left, right) => left.Index.CompareTo(right.Index));
        return rows;
    }

    /// <summary>提交一档材料，扣除配置消耗并记录档位，完成后不再接受提交。</summary>
    /// <param name="role">候选。</param><param name="config">配置。</param><param name="index">材料档。</param>
    public static void Submit(RoleInfo role, GameConfig config, int index)
    {
        (int Index, JsonElement Row) target = Rows(config).FirstOrDefault(row => row.Index == index);
        if (target.Row.ValueKind != JsonValueKind.Object)
            throw new GameplayException("镇狱神躯材料档位无效。");
        if (Level(role) >= Int(target.Row, "level"))
            throw new GameplayException("镇狱神躯已经完成，不能再提交材料。");
        if (Submitted(role, index))
            throw new GameplayException("该材料已经提交。");
        if (!target.Row.TryGetProperty("costs", out JsonElement costs) || costs.ValueKind != JsonValueKind.Array ||
            costs.GetArrayLength() == 0)
            throw new GameplayException("镇狱神躯材料配置缺失。");
        RewardHelper.Consume(role, config, RewardHelper.Read(costs));
        role.Game.Counters[PutKey(index)] = 1;
    }

    /// <summary>三档材料齐备后完成神躯，写入已解锁层并清空提交记录。</summary>
    /// <param name="role">候选。</param><param name="config">配置。</param>
    public static void Complete(RoleInfo role, GameConfig config)
    {
        IReadOnlyList<(int Index, JsonElement Row)> rows = Rows(config);
        if (rows.Count == 0)
            throw new GameplayException("镇狱神躯配置缺失。");
        int unlock = Int(rows[0].Row, "level");
        if (Level(role) >= unlock)
            throw new GameplayException("镇狱神躯已经解锁。");
        if (rows.Any(row => !Submitted(role, row.Index)))
            throw new GameplayException("请先提交全部神躯材料。");
        // 本地阶段与提交同一门槛：正式服的盘古神装10阶只在正式服校验，这里按真实材料推进。
        role.Game.Counters[LevelKey] = unlock;
        // 提交记录保留为属性来源，完成不回收，重登与重复完成都不会叠加或丢失。
    }

    /// <summary>已提交档位对应的常驻属性，只按真实提交事实累加。</summary>
    /// <param name="role">角色。</param><param name="config">配置。</param><returns>固定属性来源。</returns>
    public static IReadOnlyList<KeyValuePair<int, double>> Attributes(RoleInfo role, GameConfig config)
    {
        List<KeyValuePair<int, double>> result = [];
        foreach ((int index, JsonElement row) in Rows(config))
        {
            if (!Submitted(role, index) || !row.TryGetProperty("attrs", out JsonElement attrs))
                continue;
            foreach (string branch in new[] { "0", role.Job.ToString() })
            {
                if (!attrs.TryGetProperty(branch, out JsonElement values) ||
                    values.ValueKind != JsonValueKind.Array)
                    continue;
                foreach (JsonElement value in values.EnumerateArray())
                    result.Add(new(Int(value, "type"), Number(value, "value")));
            }
        }
        return result;
    }

    /// <summary>按客户端s2cHellDivineBodyUpInfo顺序编码层与已提交档位，字段走protobuf变长整数。</summary>
    /// <param name="role">角色。</param><param name="config">配置。</param><returns>80/203正文。</returns>
    public static byte[] StateBody(RoleInfo role, GameConfig config)
    {
        List<byte> buffer = [];
        WriteVarint(buffer, 1 << 3); // field1 level，wire type0
        WriteVarint(buffer, (ulong)Level(role));
        int[] submitted = Rows(config).Where(row => Submitted(role, row.Index)).Select(row => row.Index).ToArray();
        if (submitted.Length > 0)
        {
            List<byte> payload = [];
            foreach (int index in submitted)
                WriteVarint(payload, (ulong)index);
            WriteVarint(buffer, 2 << 3 | 2); // field2 putItemPos，packed
            WriteVarint(buffer, (ulong)payload.Count);
            buffer.AddRange(payload);
        }
        return [.. buffer];
    }

    /// <summary>按protobuf规则写入一个变长整数。</summary>
    /// <param name="buffer">目标缓冲。</param><param name="value">待写值。</param>
    private static void WriteVarint(List<byte> buffer, ulong value)
    {
        while (value >= 0x80)
        {
            buffer.Add((byte)(value | 0x80));
            value >>= 7;
        }
        buffer.Add((byte)value);
    }

    /// <summary>提交档位事实键。</summary>
    /// <param name="index">材料档。</param><returns>计数键。</returns>
    private static string PutKey(int index) => $"hell:body:put:{index}";

    /// <summary>读取可选整数。</summary><param name="node">对象。</param><param name="name">字段。</param>
    /// <returns>整数或零。</returns>
    private static int Int(JsonElement node, string name) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 0;

    /// <summary>读取可选数值。</summary><param name="node">对象。</param><param name="name">字段。</param>
    /// <returns>数值或零。</returns>
    private static double Number(JsonElement node, string name) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.Number ? value.GetDouble() : 0;
}
