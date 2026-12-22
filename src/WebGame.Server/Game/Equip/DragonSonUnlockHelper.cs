using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 九转龙神「龙神装备」面甲的逐个开启。
/// 客户端 DragonSonPanel 的锁图标（imgLock）在 checkCanUnlock 成立后，对当前龙子的
/// 七个部位逐个发 127/13（EquipTypeAttrSystem.sendUnlock，正文 roleId+pos）；
/// 一个龙子（面甲本体 + 六件首饰）算一次「开启」，下一个龙子再按 DragonSonTypeConfig.unlockCond
/// 要求前一个龙子的首饰总阶级（unlockCond.lv）。
/// 本地服此前没有任何 127/13 上行处理，登录 127/11 又把 1001~1063 全部标成已开放，
/// 客户端就把九个面甲一次性当成全部开启。这里改为逐部位持久化开启事实。
/// </summary>
internal static class DragonSonUnlockHelper
{
    private const string KeyPrefix = "dragonson:unlock:";

    private static string Key(int position) => KeyPrefix + position.ToString(CultureInfo.InvariantCulture);

    /// <summary>该龙神部位是否已经被玩家点开过；未开启时登录快照按关闭下发。</summary>
    public static bool IsUnlocked(RoleInfo role, int position) =>
        role.Game.Counters.GetValueOrDefault(Key(position)) != 0;

    /// <summary>按 DragonSonTypeConfig 找到部位所属龙子（九子）编号。</summary>
    private static int TypeOf(GameConfig config, int position)
    {
        foreach (JsonProperty son in config.Table("DragonSonTypeConfig").EnumerateObject())
        {
            if (!int.TryParse(son.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int type) ||
                !son.Value.TryGetProperty("poss", out JsonElement poss) || poss.ValueKind != JsonValueKind.Array)
                continue;
            foreach (JsonElement pos in poss.EnumerateArray())
                if (pos.TryInt32(out int value) && value == position)
                    return type;
        }
        return 0;
    }

    /// <summary>某龙子的「首饰总阶级」：该龙子六件首饰（面甲本体除外）当前穿戴品阶之和。</summary>
    private static int AccessoryRanks(RoleInfo role, GameConfig config, int type)
    {
        if (!config.TryEntry("DragonSonTypeConfig", type, out JsonElement son) ||
            !son.TryGetProperty("poss", out JsonElement poss) || poss.ValueKind != JsonValueKind.Array)
            return 0;
        HashSet<int> faceplates = [];
        if (config.Table("DragonSonBaseConfig").TryGetProperty("sonPoss", out JsonElement sons) &&
            sons.ValueKind == JsonValueKind.Array)
            foreach (JsonElement son1 in sons.EnumerateArray())
                if (son1.TryInt32(out int face))
                    faceplates.Add(face);
        int total = 0;
        foreach (JsonElement pos in poss.EnumerateArray())
        {
            if (!pos.TryInt32(out int position) || faceplates.Contains(position))
                continue;
            ItemInfo? item = role.Game.Items.SingleOrDefault(entry => entry.EquipSlot == position);
            if (item is not null)
                total += EquipHelper.RankOf(config, item.ItemId);
        }
        return total;
    }

    /// <summary>逐个开启一个龙神部位：校验所属龙子的前置龙子首饰总阶级，并记下持久开启事实。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="position">DragonSonTypeConfig 中的真实部位编号。</param>
    public static void Unlock(RoleInfo role, GameConfig config, int position)
    {
        if (!EquipHelper.IsDragonSonPosition(position))
            throw new GameplayException("该部位不属于龙神装备。");
        if (IsUnlocked(role, position))
            return;
        int type = TypeOf(config, position);
        if (type <= 0)
            throw new GameplayException("龙神部位配置不存在。");
        JsonElement son = config.Entry("DragonSonTypeConfig", type);
        if (son.TryGetProperty("unlockCond", out JsonElement cond) && cond.ValueKind == JsonValueKind.Object)
        {
            int previous = cond.GetProperty("type").GetInt32();
            int need = cond.GetProperty("lv").GetInt32();
            int have = AccessoryRanks(role, config, previous);
            if (have < need)
            {
                string name = config.TryEntry("DragonSonTypeConfig", previous, out JsonElement prev) &&
                    prev.TryGetProperty("name", out JsonElement label) ? label.GetString() ?? "" : "";
                throw new GameplayException($"需先把{name}首饰总阶级提升到{need}（当前{have}）。");
            }
        }
        role.Game.Counters[Key(position)] = 1;
    }
}
