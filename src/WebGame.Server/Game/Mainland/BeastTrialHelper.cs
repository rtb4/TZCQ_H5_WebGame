using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>兽祖神试抽奖结果：本次所在池、点击祭坛位置、顺序抽中的配置索引与推进后章节。</summary>
internal readonly record struct BeastTrialResult(int Pool, int Pos, int Index, int ChapterAfter);

/// <summary>
/// 兽祖神试（SmallFunc80）持久化与协议状态。
/// 客户端 ShouZuShenShiSys（系统1068）：C80/196 c2sBeastTrialDraw{pos}、S80/196 s2cBeastTrialInfo{curlPool, drawIndex:KeyKeyValueProto[]}、
/// S80/197 s2cBeastTrialDrawResult{curPool, drawIndex:keyValueProto[]}；每次按章节顺序取得 BeastTrialConfig[pool][已抽数+1]，
/// 消耗 costs（21401..21405×12，位于乾坤袋 bagType=8）并发放 rewards 或 isTotem 的 totemItemId，12 个祭坛全部开启后 chapter 推进到下一池。
/// </summary>
internal static class BeastTrialHelper
{
    /// <summary>当前进行中章节/池的持久键；与客户端 curChapterId 相同（1..5 进行中，6 全部完成）。</summary>
    public const string ChapterKey = GameplayConditionHelper.BeastTrialChapterKey;
    public const int SystemId = 1068;
    public const int PoolCount = 5;
    public const int PositionsPerPool = 12;
    public const int AllCompletedChapter = PoolCount + 1;
    private const string Prefix = "beast-trial:";
    private const string DrawPrefix = "beast-trial:pool:";

    /// <summary>客户端 ShouZuShenShiSys.curChapterId 的同一事实：缺省1，负数/0按1处理（与 type70 条件共用）。</summary>
    public static int Chapter(RoleInfo role) => GameplayConditionHelper.ShouZuShenShiChapter(role);

    /// <summary>读取某池已开启祭坛记录：点击位置 pos -> 顺序抽中的配置索引 index。</summary>
    public static SortedDictionary<int, int> Draws(RoleInfo role, int pool)
    {
        string prefix = $"{DrawPrefix}{pool.ToString(CultureInfo.InvariantCulture)}:pos:";
        SortedDictionary<int, int> draws = [];
        foreach (var pair in role.Game.Counters)
        {
            if (!pair.Key.StartsWith(prefix, StringComparison.Ordinal)) continue;
            if (!int.TryParse(pair.Key.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int pos) ||
                pos < 1 || pos > PositionsPerPool)
                throw new InvalidDataException("兽祖神试抽奖记录位置无效。");
            draws[pos] = pair.Value;
        }
        return draws;
    }

    private static string DrawKey(int pool, int pos) =>
        $"{DrawPrefix}{pool.ToString(CultureInfo.InvariantCulture)}:pos:{pos.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>
    /// 保存/加载校验：章节 1..6、每池抽中索引连续 1..N；已完成池（pool &lt; chapter）必须12条、
    /// 当前进行中池（pool == chapter）允许 0..11 条、未来池（pool &gt; chapter）必须为空且无未知记录。
    /// </summary>
    public static void Validate(RoleInfo role)
    {
        int chapter = Chapter(role);
        if (chapter < 1 || chapter > AllCompletedChapter)
            throw new InvalidDataException("兽祖神试章节数据无效。");
        for (int pool = 1; pool <= PoolCount; pool++)
        {
            SortedDictionary<int, int> draws = Draws(role, pool);
            int expected = 0;
            foreach (int value in draws.Values.OrderBy(value => value))
            {
                expected++;
                if (value != expected) throw new InvalidDataException("兽祖神试抽奖记录索引不连续。");
            }
            if (pool < chapter && expected != PositionsPerPool)
                throw new InvalidDataException("兽祖神试已完成章节记录不完整。");
            if (pool == chapter && expected >= PositionsPerPool)
                throw new InvalidDataException("兽祖神试当前章节已完成但尚未推进。");
            if (pool > chapter && expected != 0)
                throw new InvalidDataException("兽祖神试未开放章节存在抽奖记录。");
        }
        foreach (string key in role.Game.Counters.Keys)
        {
            if (!key.StartsWith(Prefix, StringComparison.Ordinal) || key == ChapterKey) continue;
            if (!TryParseDrawKey(key)) throw new InvalidDataException("兽祖神试存在未知持久化记录。");
        }
    }

    private static bool TryParseDrawKey(string key)
    {
        if (!key.StartsWith(DrawPrefix, StringComparison.Ordinal)) return false;
        string[] parts = key[DrawPrefix.Length..].Split(":pos:");
        return parts.Length == 2 &&
            int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int pool) &&
            int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int pos) &&
            pool >= 1 && pool <= PoolCount && pos >= 1 && pos <= PositionsPerPool;
    }

    /// <summary>
    /// 复刻客户端 ShouZuShenShiSys.checkCond(pool)/onItemTap 条件面板：对 BeastTrialPoolConfig[pool]
    /// 每个 equipLimit [槽位, 品阶] 与 engravingLimit [槽位, 完美度]，要求槽位已穿戴装备 itemRank 达标且已继承生肖刻印 showPre 达标。
    /// </summary>
    public static void RequirePoolUnlocked(RoleInfo role, GameConfig config, int pool)
    {
        JsonElement row = config.Table("BeastTrialPoolConfig").TryGetProperty(pool.ToString(CultureInfo.InvariantCulture),
            out JsonElement configured) ? configured : throw new InvalidDataException($"兽祖神试池配置缺失：{pool}。");
        JsonElement equipLimit = row.GetProperty("equipLimit"), engravingLimit = row.GetProperty("engravingLimit");
        if (equipLimit.GetArrayLength() != engravingLimit.GetArrayLength())
            throw new InvalidDataException("兽祖神试解锁条件配置不一致。");
        for (int index = 0; index < equipLimit.GetArrayLength(); index++)
        {
            int position = equipLimit[index][0].GetInt32();
            int requiredRank = equipLimit[index][1].GetInt32();
            int requiredEngraving = engravingLimit[index][1].GetInt32();
            string name = SlotName(config, position);
            ItemInfo? item = role.Game.Items.FirstOrDefault(value => value.EquipSlot == position && value.Count == 1);
            int rank = item is null ? 0 : ItemRank(config, item.ItemId);
            if (rank < requiredRank)
                throw new GameplayException($"兽祖神试解锁条件未满足：{name}品阶需达到{requiredRank}阶（当前{rank}阶）。");
            int engraving = MainlandEngravingHelper.Get(role, position, "zodiac");
            if (engraving < requiredEngraving)
                throw new GameplayException(
                    $"兽祖神试解锁条件未满足：{name}生肖刻印完美度需达到{requiredEngraving / 100}%（当前{engraving / 100}%）。");
        }
    }

    /// <summary>在当前章节顺序开启一个祭坛：校验开放/章节/位置/条件，扣池消耗品×12，发对应奖励并持久化记录与章节推进。</summary>
    public static BeastTrialResult Draw(RoleInfo role, GameConfig config, int pos)
    {
        if (!role.Game.OpenSystems.Contains(SystemId))
            throw new GameplayException("兽祖神试尚未开放。");
        int pool = Chapter(role);
        if (pool > PoolCount) throw new GameplayException("兽祖神试已全部完成。");
        SortedDictionary<int, int> draws = Draws(role, pool);
        if (draws.Count >= PositionsPerPool) throw new GameplayException("当前兽祖神试章节已全部开启。");
        if (pos < 1 || pos > PositionsPerPool) throw new GameplayException("祭坛位置无效。");
        if (draws.ContainsKey(pos)) throw new GameplayException("该祭坛已经开启。");
        RequirePoolUnlocked(role, config, pool);
        int index = draws.Count + 1;
        JsonElement row = config.Table("BeastTrialConfig")
            .GetProperty(pool.ToString(CultureInfo.InvariantCulture))
            .GetProperty(index.ToString(CultureInfo.InvariantCulture));
        RewardInfo[] costs = RewardHelper.Read(row.GetProperty("costs"));
        RewardInfo[] rewards = RewardOf(row);
        RewardHelper.Consume(role, config, costs);
        RewardHelper.Apply(role, config, rewards);
        role.Game.Counters[DrawKey(pool, pos)] = index;
        if (index >= PositionsPerPool)
            role.Game.Counters[ChapterKey] = Math.Min(AllCompletedChapter, pool + 1);
        return new BeastTrialResult(pool, pos, index, Chapter(role));
    }

    /// <summary>编码 S80/196 s2cBeastTrialInfo：curlPool + 每池 drawIndex（KeyKeyValueProto{key:pool, value:[keyValueProto{key:pos,value:index}]}）。</summary>
    public static byte[] InfoState(RoleInfo role) => PacketHelper.Write(output =>
    {
        PacketHelper.Int(output, 1, Chapter(role));
        for (int pool = 1; pool <= PoolCount; pool++)
        {
            SortedDictionary<int, int> draws = Draws(role, pool);
            if (draws.Count == 0) continue;
            PacketHelper.Nested(output, 2, PacketHelper.Write(entry =>
            {
                PacketHelper.Int(entry, 1, pool);
                foreach (var pair in draws)
                    PacketHelper.Nested(entry, 2, PacketHelper.Write(kv =>
                    {
                        PacketHelper.Int(kv, 1, pair.Key);
                        PacketHelper.Int(kv, 2, pair.Value);
                    }));
            }));
        }
    });

    /// <summary>编码 S80/197 s2cBeastTrialDrawResult：curPool=本次抽奖所在池，drawIndex=[{key:点击位置pos, value:抽中索引index}]。</summary>
    public static byte[] DrawResultState(BeastTrialResult result) => PacketHelper.Write(output =>
    {
        PacketHelper.Int(output, 1, result.Pool);
        PacketHelper.Nested(output, 2, PacketHelper.Write(kv =>
        {
            PacketHelper.Int(kv, 1, result.Pos);
            PacketHelper.Int(kv, 2, result.Index);
        }));
    });

    /// <summary>读取配置奖励；isTotem=1 时发放 totemItemId×1，否则发放 rewards 数组。</summary>
    private static RewardInfo[] RewardOf(JsonElement row)
    {
        if (TaskConfigCache.Int(row, "isTotem") == 1)
            return [new RewardInfo(1, row.GetProperty("totemItemId").GetInt32(), 1)];
        return RewardHelper.Read(row.GetProperty("rewards"));
    }

    private static int ItemRank(GameConfig config, int itemId)
    {
        JsonElement item = BagHelper.ItemConfig(config, itemId);
        return item.TryGetProperty("itemRank", out JsonElement rank) && rank.TryGetInt32(out int value) ? value : 0;
    }

    private static string SlotName(GameConfig config, int position) =>
        config.Table("EquipTypeConfig").TryGetProperty(position.ToString(CultureInfo.InvariantCulture), out JsonElement slot) &&
        slot.TryGetProperty("name", out JsonElement name) ? name.GetString() ?? position.ToString(CultureInfo.InvariantCulture)
        : position.ToString(CultureInfo.InvariantCulture);
}
