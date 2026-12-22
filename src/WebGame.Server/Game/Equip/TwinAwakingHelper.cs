using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 阴阳觉醒（客户端 OriginAntiqueSys / OriginAntiqueAwakePanel，网络包 4 系 142/143/144）。
/// </summary>
/// <remarks>
/// 客户端 regPb(142)=s2cTwinAwakingInfo、143=s2cTwinAwaking、144=s2cTwinAwakingInput；
/// 上行 C4/142 空包取全量、C4/143{pos,side} 觉醒、C4/144{pos,side,index} 逐项投入材料。
/// 配置 TwinAwakingConfig[pos][side]：pos 725~730 是盘古神装的六个部位槽（客户端按
/// getEquipByPos 校验是否穿戴），side 1=太阴、2=太阳；costs 固定三段，index 从 1 起。
/// 三段材料可先逐项投入（inputMark 的 bit index 置位），再点觉醒；也可以直接点觉醒
/// 一次扣齐没投入的那几段，两种路径都由服务端按同一份配置结算，避免客户端重登后
/// 投入进度与材料扣除对不上。
/// 觉醒事实存 Counters["twin-awake:{pos}:{side}"]、投入进度存
/// Counters["twin-awake-input:{pos}:{side}"]，与珍宝镶嵌同样的计数事实写法。
/// </remarks>
internal static class TwinAwakingHelper
{
    /// <summary>客户端 PackageID.Equip：阴阳觉醒全部协议在 4 系。</summary>
    public const byte SystemId = 4;

    /// <summary>c2sTwinAwakingInfo / s2cTwinAwakingInfo：全量觉醒状态。</summary>
    public const byte InfoMessage = 142;

    /// <summary>c2sTwinAwaking / s2cTwinAwaking：请求觉醒与觉醒成功回执。</summary>
    public const byte AwakeMessage = 143;

    /// <summary>c2sTwinAwakingInput / s2cTwinAwakingInput：单段材料投入与回执。</summary>
    public const byte InputMessage = 144;

    private const string AwakePrefix = "twin-awake:";

    private const string InputPrefix = "twin-awake-input:";

    /// <summary>位图口径版本；1 = 早期按 1 起段号当 bit（错位），2 = 与客户端一致按 bit(index-1)。</summary>
    private const string MarkVersionKey = "twin-awake-input-ver";

    private const int MarkVersion = 2;

    /// <summary>觉醒事实键。</summary>
    /// <param name="pos">盘古神装部位槽。</param><param name="side">1 太阴 / 2 太阳。</param>
    /// <returns>角色状态里持久化的键名。</returns>
    public static string AwakeKey(int pos, int side) =>
        AwakePrefix + pos.ToString(CultureInfo.InvariantCulture) + ":" +
        side.ToString(CultureInfo.InvariantCulture);

    /// <summary>投入进度键。</summary>
    /// <param name="pos">盘古神装部位槽。</param><param name="side">1 太阴 / 2 太阳。</param>
    /// <returns>角色状态里持久化的键名。</returns>
    public static string InputKey(int pos, int side) =>
        InputPrefix + pos.ToString(CultureInfo.InvariantCulture) + ":" +
        side.ToString(CultureInfo.InvariantCulture);

    /// <summary>该部位该侧是否已觉醒。</summary>
    /// <param name="role">角色事实。</param><param name="pos">部位槽。</param><param name="side">阴阳侧。</param>
    /// <returns>已觉醒为 true。</returns>
    public static bool Awoken(RoleInfo role, int pos, int side) =>
        role.Game.Counters.GetValueOrDefault(AwakeKey(pos, side)) > 0;

    /// <summary>旧位图是否需要按新口径归一。</summary>
    /// <param name="role">角色事实。</param>
    /// <returns>需要迁移时为 true。</returns>
    public static bool NeedsMarkMigration(RoleInfo role) =>
        role.Game.Counters.GetValueOrDefault(MarkVersionKey) < MarkVersion;

    /// <summary>
    /// 把早期 bit(index) 写法的投入位图整体右移一位，改成客户端读取的 bit(index-1)。
    /// 旧数据没有版本键，且本次改动前只有这一种写法，因此右移即等价于重新对齐段号。
    /// </summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    public static void MigrateMarks(RoleInfo role, GameConfig config)
    {
        foreach (int pos in Positions(config))
            foreach (int side in new[] { 1, 2 })
            {
                if (!TryRow(config, pos, side, out _))
                    continue;
                string key = InputKey(pos, side);
                int mark = role.Game.Counters.GetValueOrDefault(key) >> 1;
                if (mark != 0)
                    role.Game.Counters[key] = mark;
                else
                    role.Game.Counters.Remove(key);
            }
        role.Game.Counters[MarkVersionKey] = MarkVersion;
    }

    /// <summary>读取已投入材料的位图，bit index 置位表示第 index 段已投入。</summary>
    /// <param name="role">角色事实。</param><param name="pos">部位槽。</param><param name="side">阴阳侧。</param>
    /// <returns>投入位图。</returns>
    public static int InputMark(RoleInfo role, int pos, int side) =>
        role.Game.Counters.GetValueOrDefault(InputKey(pos, side));

    /// <summary>按配置列出全部可觉醒部位，升序。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>部位槽数组。</returns>
    public static int[] Positions(GameConfig config)
    {
        JsonElement table = config.Table("TwinAwakingConfig");
        if (table.ValueKind != JsonValueKind.Object)
            return [];
        return table.EnumerateObject()
            .Select(property => int.TryParse(property.Name, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int pos) ? pos : 0)
            .Where(pos => pos > 0)
            .OrderBy(pos => pos)
            .ToArray();
    }

    /// <summary>读取单侧配置；不存在时返回 false。</summary>
    /// <param name="config">固定配置。</param><param name="pos">部位槽。</param><param name="side">阴阳侧。</param>
    /// <param name="row">输出的配置节点。</param>
    /// <returns>配置存在时为 true。</returns>
    public static bool TryRow(GameConfig config, int pos, int side, out JsonElement row)
    {
        row = default;
        if (pos <= 0 || side <= 0 || !config.TryEntry("TwinAwakingConfig", pos, out JsonElement group) ||
            group.ValueKind != JsonValueKind.Object)
            return false;
        return group.TryGetProperty(side.ToString(CultureInfo.InvariantCulture), out row) &&
               row.ValueKind == JsonValueKind.Object;
    }

    /// <summary>读取该侧配置的三段材料成本。</summary>
    /// <param name="row">单侧配置。</param>
    /// <returns>按配置顺序排列的成本，索引0对应 index=1。</returns>
    private static RewardInfo[] Costs(JsonElement row) =>
        row.TryGetProperty("costs", out JsonElement costs) && costs.ValueKind == JsonValueKind.Array
            ? RewardHelper.Read(costs)
            : [];

    /// <summary>投入第 index 段材料：扣除该段成本并把进度位图对应位置 1。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    /// <param name="pos">部位槽。</param><param name="side">阴阳侧。</param><param name="index">1 起的材料段号。</param>
    /// <exception cref="GameplayException">配置、状态或材料不合法。</exception>
    public static void Input(RoleInfo role, GameConfig config, int pos, int side, int index)
    {
        if (!TryRow(config, pos, side, out JsonElement row))
            throw new GameplayException("该阴阳觉醒部位不存在。");
        if (Awoken(role, pos, side))
            throw new GameplayException("该部位已经完成觉醒。");
        RewardInfo[] costs = Costs(row);
        if (index < 1 || index > costs.Length)
            throw new GameplayException("该觉醒材料序号不存在。");
        if (NeedsMarkMigration(role))
            MigrateMarks(role, config);
        int mark = InputMark(role, pos, side);
        // 客户端 OriginAntiqueInputItem 用 bitIsOne(inputMark, 0起段号) 读进度，
        // 这里必须写 bit(index-1)；早先按 bit(index) 写，段1落在bit1，
        // 客户端就显示“未投入”，再点却被服务端判成已投入。
        if ((mark & (1 << (index - 1))) != 0)
            throw new GameplayException("该段觉醒材料已经投入。");
        RewardHelper.Consume(role, config, [costs[index - 1]]);
        role.Game.Counters[InputKey(pos, side)] = mark | (1 << (index - 1));
    }

    /// <summary>完成觉醒：扣齐尚未投入的材料，标记觉醒并发下 mergeId 产物。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    /// <param name="pos">部位槽。</param><param name="side">阴阳侧。</param>
    /// <exception cref="GameplayException">配置、状态、穿戴或材料不合法。</exception>
    public static void Awake(RoleInfo role, GameConfig config, int pos, int side)
    {
        if (!TryRow(config, pos, side, out JsonElement row))
            throw new GameplayException("该阴阳觉醒部位不存在。");
        if (Awoken(role, pos, side))
            throw new GameplayException("该部位已经完成觉醒。");
        // 客户端觉醒按钮依赖 getEquipByPos(pos).hasEquip()，服务端同口径校验穿戴，
        // 避免没有盘古神装的空部位也能凭空觉醒出属性。
        if (!role.Game.Items.Any(item => item.EquipSlot == pos))
            throw new GameplayException("请先穿戴对应的盘古神装。");
        RewardInfo[] costs = Costs(row);
        if (NeedsMarkMigration(role))
            MigrateMarks(role, config);
        int mark = InputMark(role, pos, side);
        RewardInfo[] remaining = costs.Where((_, offset) => (mark & (1 << offset)) == 0).ToArray();
        if (remaining.Length > 0)
            RewardHelper.Consume(role, config, remaining);
        role.Game.Counters[AwakeKey(pos, side)] = 1;
        // mergeId 是这一侧觉醒后落袋的产物，配置缺失时不发，只记录觉醒事实。
        if (row.TryGetProperty("mergeId", out JsonElement merge) && merge.TryInt32(out int itemId) && itemId > 0)
            BagHelper.Add(role, config, itemId, 1);
    }

    /// <summary>编码 s2cTwinAwakingInfo：重复 twinAwakingProto{pos, 重复 side{side,awake,inputMark}}。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定配置。</param>
    /// <returns>可直接发送的包体。</returns>
    public static byte[] InfoBody(RoleInfo role, GameConfig config)
    {
        List<byte> body = new(64);
        foreach (int pos in Positions(config))
        {
            List<byte> item = new(24);
            ProtoBody.WriteInt32(item, 1, pos);
            foreach (int side in new[] { 1, 2 })
            {
                if (!TryRow(config, pos, side, out _))
                    continue;
                List<byte> entry = new(16);
                ProtoBody.WriteInt32(entry, 1, side);
                ProtoBody.WriteInt32(entry, 2, Awoken(role, pos, side) ? 1 : 0);
                ProtoBody.WriteInt32(entry, 3, InputMark(role, pos, side));
                ProtoBody.WriteMessage(item, 2, [.. entry]);
            }
            ProtoBody.WriteMessage(body, 1, [.. item]);
        }
        return [.. body];
    }

    /// <summary>编码 s2cTwinAwaking：pos=1、side=2。</summary>
    /// <param name="pos">部位槽。</param><param name="side">阴阳侧。</param>
    /// <returns>可直接发送的包体。</returns>
    public static byte[] AwakeBody(int pos, int side)
    {
        List<byte> body = new(8);
        ProtoBody.WriteInt32(body, 1, pos);
        ProtoBody.WriteInt32(body, 2, side);
        return [.. body];
    }

    /// <summary>编码 s2cTwinAwakingInput：pos=1、side=2、index=3、inputMark=4。</summary>
    /// <param name="pos">部位槽。</param><param name="side">阴阳侧。</param>
    /// <param name="index">1 起的材料段号。</param><param name="mark">投入位图。</param>
    /// <returns>可直接发送的包体。</returns>
    public static byte[] InputBody(int pos, int side, int index, int mark)
    {
        List<byte> body = new(16);
        ProtoBody.WriteInt32(body, 1, pos);
        ProtoBody.WriteInt32(body, 2, side);
        ProtoBody.WriteInt32(body, 3, index);
        ProtoBody.WriteInt32(body, 4, mark);
        return [.. body];
    }

    /// <summary>汇总已觉醒部位的常驻属性。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定配置。</param>
    /// <returns>按部位与阴阳侧顺序排列的属性来源。</returns>
    public static KeyValuePair<int, double>[] Attributes(RoleInfo role, GameConfig config)
    {
        List<KeyValuePair<int, double>> result = [];
        foreach (int pos in Positions(config))
            foreach (int side in new[] { 1, 2 })
            {
                if (!Awoken(role, pos, side) || !TryRow(config, pos, side, out JsonElement row) ||
                    !row.TryGetProperty("attrs", out JsonElement groups) ||
                    groups.ValueKind != JsonValueKind.Object)
                    continue;
                string job = role.Job.ToString(CultureInfo.InvariantCulture);
                foreach (string key in new[] { "0", job }.Distinct())
                {
                    if (!groups.TryGetProperty(key, out JsonElement rows) ||
                        rows.ValueKind != JsonValueKind.Array)
                        continue;
                    foreach (JsonElement attribute in rows.EnumerateArray())
                    {
                        if (!attribute.TryGetProperty("type", out JsonElement type) ||
                            !type.TryInt32(out int attributeType) ||
                            !attribute.TryGetProperty("value", out JsonElement amount) ||
                            amount.ValueKind != JsonValueKind.Number)
                            continue;
                        result.Add(new(attributeType, Math.Truncate(amount.GetDouble())));
                    }
                }
            }
        return [.. result];
    }
}
