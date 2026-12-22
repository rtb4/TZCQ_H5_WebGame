using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 武神权柄上阵（客户端 WuShenSys 26/7 sendDominionPlayed(dominionId,pos,id)）。
/// 客户端「裁决权柄」面板的每个台位都由 SummonDominionBattleConfig[权柄][位] 描述，
/// 带 qualityLimit（紫品以上=2、橙品以上=3…）与 battleLimit（权柄技能激活所需台位数）。
/// 服务端此前完全没有 26/7，点「上阵」没有任何回包，面板永远停在「+」。
/// 上阵事实落 Counters：wushen:played:权柄:位 = 武神编号，0/缺省为空位。
/// 同一尊武神能占几个台位由 SummonStarUpConfig[武神][星级].battleCnt 决定，
/// 与客户端 WuShenDominionPlayedItem 的「已上阵：m/n」口径一致。
/// </summary>
internal static class WuShenDominionHelper
{
    /// <summary>权柄台位上阵计数的键前缀，完整键为 wushen:played:权柄:位。</summary>
    internal const string PlayPrefix = "wushen:played";

    /// <summary>权柄台位上一尊武神的编号；0 表示空位。</summary>
    /// <param name="role">角色事实。</param><param name="dominionId">权柄编号。</param><param name="pos">台位号。</param>
    internal static int Played(RoleInfo role, int dominionId, int pos) =>
        role.Game.Counters.GetValueOrDefault($"{PlayPrefix}:{dominionId}:{pos}");

    /// <summary>该权柄当前已上阵的台位，交给 26/1 下发（客户端 postInfo 只认这些对）。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param><param name="dominionId">权柄编号。</param>
    /// <returns>台位与武神编号对，按台位升序。</returns>
    internal static List<(int Pos, int Id)> Records(RoleInfo role, GameConfig config, int dominionId)
    {
        List<(int, int)> result = [];
        foreach ((int pos, int _) in Slots(config, dominionId))
        {
            int id = Played(role, dominionId, pos);
            if (id > 0)
                result.Add((pos, id));
        }
        return result;
    }

    /// <summary>该权柄是否已激活：上阵台位数达到 SummonDominionSkillConfig[权柄].battleLimit。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param><param name="dominionId">权柄编号。</param>
    /// <returns>已激活为真。</returns>
    internal static bool Active(RoleInfo role, GameConfig config, int dominionId) =>
        Records(role, config, dominionId).Count >= Math.Max(1, Limit(config, dominionId));

    /// <summary>某尊武神当前占用的台位总数，对应客户端的 battleCnt 上限判断。</summary>
    /// <param name="role">角色事实。</param><param name="id">武神编号。</param><returns>占用台位数。</returns>
    internal static int PlaysOf(RoleInfo role, int id) => role.Game.Counters.Count(pair =>
        pair.Key.StartsWith(PlayPrefix + ":", StringComparison.Ordinal) && pair.Value == id);

    /// <summary>校验并记录上阵；编号 0 表示撤下该台位。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <param name="dominionId">权柄编号。</param><param name="pos">台位号。</param><param name="id">武神编号，0 为撤下。</param>
    internal static void Play(RoleInfo role, GameConfig config, int dominionId, int pos, int id)
    {
        if (!Slot(config, dominionId, pos, out int qualityLimit))
            throw new GameplayException("该武神权柄没有这个上阵位。");
        if (role.Game.Counters.GetValueOrDefault($"wushen:dominion:{dominionId}") <= 0)
            throw new GameplayException("需要先解锁权柄。");
        string key = $"{PlayPrefix}:{dominionId}:{pos}";
        if (id <= 0)
        {
            role.Game.Counters[key] = 0;
            return;
        }
        if (WuShenStarUpHelper.Level(role, id) <= 0)
            throw new GameplayException("尚未召唤该武神。");
        if (Quality(config, id) < qualityLimit)
            throw new GameplayException("武神品阶不足，无法上阵该权柄位。");
        // 同一座权柄上不能放两尊同一个武神，否则技能与属性会重复结算。
        foreach ((int other, int _) in Slots(config, dominionId))
            if (other != pos && Played(role, dominionId, other) == id)
                throw new GameplayException("该武神已在本权柄上阵。");
        // 一尊武神能占的台位总数受 battleCnt 限制（当前星级决定）。
        int capacity = Math.Max(1, BattleCount(config, id, WuShenStarUpHelper.Level(role, id)));
        int used = role.Game.Counters.Count(pair => pair.Key.StartsWith(PlayPrefix + ":", StringComparison.Ordinal) &&
            pair.Value == id && !pair.Key.Equals(key, StringComparison.Ordinal));
        if (used >= capacity)
            throw new GameplayException("该武神已上阵到上限。");
        role.Game.Counters[key] = id;
    }

    /// <summary>按 SummonDominionBattleConfig[权柄] 列出全部台位与品阶门槛。</summary>
    /// <param name="config">固定配置。</param><param name="dominionId">权柄编号。</param>
    /// <returns>台位号与 qualityLimit，按台位升序。</returns>
    internal static List<(int Pos, int Quality)> Slots(GameConfig config, int dominionId)
    {
        List<(int, int)> result = [];
        JsonElement table = config.Table("SummonDominionBattleConfig");
        if (!table.TryGetProperty(dominionId.ToString(CultureInfo.InvariantCulture), out JsonElement slots) ||
            slots.ValueKind != JsonValueKind.Object)
            return result;
        foreach (JsonProperty slot in slots.EnumerateObject())
        {
            if (slot.Value.ValueKind != JsonValueKind.Object)
                continue;
            int pos = Int(slot.Value, "pos", int.Parse(slot.Name, CultureInfo.InvariantCulture));
            result.Add((pos, Int(slot.Value, "qualityLimit", 0)));
        }
        result.Sort();
        return result;
    }

    /// <summary>权柄技能激活所需的台位数（SummonDominionSkillConfig[权柄].battleLimit）。</summary>
    /// <param name="config">固定配置。</param><param name="dominionId">权柄编号。</param><returns>台位数。</returns>
    internal static int Limit(GameConfig config, int dominionId)
    {
        JsonElement table = config.Table("SummonDominionSkillConfig");
        return table.TryGetProperty(dominionId.ToString(CultureInfo.InvariantCulture), out JsonElement row) &&
               row.ValueKind == JsonValueKind.Object ? Int(row, "battleLimit", 0) : 0;
    }

    /// <summary>武神品阶（SummonArrayConfig[id].quality），用于「紫品以上/橙品以上」判定。</summary>
    /// <param name="config">固定配置。</param><param name="id">武神编号。</param><returns>品阶；未配置为 0。</returns>
    internal static int Quality(GameConfig config, int id)
    {
        JsonElement table = config.Table("SummonArrayConfig");
        return table.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out JsonElement row) &&
               row.ValueKind == JsonValueKind.Object ? Int(row, "quality", 0) : 0;
    }

    /// <summary>该星级下这尊武神能同时占用的台位数（battleCnt）。</summary>
    /// <param name="config">固定配置。</param><param name="id">武神编号。</param><param name="level">星级。</param>
    /// <returns>可占用台位数；未配置时按 1。</returns>
    private static int BattleCount(GameConfig config, int id, int level)
    {
        JsonElement table = config.Table("SummonStarUpConfig");
        if (!table.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out JsonElement levels) ||
            levels.ValueKind != JsonValueKind.Object)
            return 1;
        if (!levels.TryGetProperty(Math.Max(1, level).ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object)
            return 1;
        return Math.Max(1, Int(row, "battleCnt", 1));
    }

    /// <summary>取某个权柄的某个台位门槛。</summary>
    /// <param name="config">固定配置。</param><param name="dominionId">权柄编号。</param><param name="pos">台位号。</param>
    /// <param name="qualityLimit">品阶门槛。</param><returns>存在该台位时为真。</returns>
    private static bool Slot(GameConfig config, int dominionId, int pos, out int qualityLimit)
    {
        qualityLimit = 0;
        foreach ((int slotPos, int quality) in Slots(config, dominionId))
            if (slotPos == pos)
            {
                qualityLimit = quality;
                return true;
            }
        return false;
    }

    /// <summary>读取整数字段，缺失时返回默认值。</summary>
    /// <param name="row">配置行。</param><param name="name">字段名。</param><param name="fallback">缺省值。</param>
    /// <returns>字段值。</returns>
    private static int Int(JsonElement row, string name, int fallback)
    {
        if (!row.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.Number)
            return fallback;
        return value.TryGetInt32(out int number) ? number : (int)value.GetDouble();
    }
}
