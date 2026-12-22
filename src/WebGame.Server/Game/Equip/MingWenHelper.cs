using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 铭文/宝石镶嵌（MingWenCC，客户端网络包122）。客户端把宝石放进装备上的
/// EpigraphPosConfig 槽位：S122/1 下发 int角色数，每角色 int槽位数 + 每条
/// int槽位、int宝石编号；C122/2 穿戴、C122/3 卸下、C122/4 升级、C122/5 一键。
/// 镶嵌事实存 Counters["mingwen:{装备槽}:{铭文槽}"]=宝石物品编号，宝石本身
/// 仍留在背包并标记占用，卸下恢复可用；物品丢失或槽位不合法时自动清除。
/// </summary>
internal static class MingWenHelper
{
    private const string KeyPrefix = "mingwen:";

    /// <summary>装备槽位上限；圣装位1272~1285在EpigraphEquipPosConfig中单独配置，不能按32截断。</summary>
    private const int MaximumEquipSlot = 1300;
    private const int MaximumGemSlot = 16;

    private static string Key(int equipSlot, int gemSlot) =>
        $"{KeyPrefix}{equipSlot.ToString(CultureInfo.InvariantCulture)}:" +
        gemSlot.ToString(CultureInfo.InvariantCulture);

    /// <summary>读取某装备已镶嵌的宝石编号，零表示空槽。</summary>
    /// <param name="role">角色事实。</param><param name="equipSlot">装备槽位。</param>
    /// <param name="gemSlot">铭文槽位。</param><returns>宝石物品编号或零。</returns>
    public static int Gem(RoleInfo role, int equipSlot, int gemSlot) =>
        role.Game.Counters.GetValueOrDefault(Key(equipSlot, gemSlot));

    /// <summary>读取宝石描述：描述表里同时声明可镶嵌部位(pos)与槽位(point)的才是宝石。</summary>
    /// <param name="config">固定配置。</param><param name="itemId">物品编号。</param>
    /// <param name="desc">输出描述节点。</param><returns>是铭文宝石时为true。</returns>
    private static bool TryGemDesc(GameConfig config, int itemId, out JsonElement desc)
    {
        desc = default;
        if (itemId <= 0 || !config.TryEntry("ItemConfig", itemId, out JsonElement item) ||
            !item.TryGetProperty("descIndex", out JsonElement index) ||
            index.ValueKind != JsonValueKind.Number)
            return false;
        if (!config.TryEntry("ItemDescConfig", index.GetInt32(), out desc))
            return false;
        // 宝石族在描述表里同时声明可镶嵌部位(pos)与槽位(point)：普通铭文石是type59，
        // 荒古圣装的帝皇血晶是type269，圣装/龙魂石还有type97/271，都走同一条122协议。
        // 旧实现写死type==59，于是「帝皇血晶」点镶嵌恒报“背包中没有可镶嵌的宝石”。
        // 装备描述只带pos+equipType、没有point，不会被误判成宝石。
        return desc.TryGetProperty("pos", out JsonElement positions) &&
            positions.ValueKind == JsonValueKind.Array &&
            desc.TryGetProperty("point", out JsonElement points) &&
            points.ValueKind == JsonValueKind.Array;
    }

    /// <summary>配置数组是否包含指定整数。</summary>
    /// <param name="array">原始数组。</param><param name="value">目标值。</param>
    /// <returns>包含时为true。</returns>
    private static bool Contains(JsonElement array, int value) =>
        array.ValueKind == JsonValueKind.Array &&
        array.EnumerateArray().Any(entry => entry.ValueKind == JsonValueKind.Number &&
            entry.GetInt32() == value);

    /// <summary>宝石槽位是否随该装备已开启；未开启的槽拒绝镶嵌。</summary>
    /// <param name="config">固定配置。</param><param name="equipSlot">装备槽位。</param>
    /// <param name="gemSlot">铭文槽位。</param><returns>允许时为true。</returns>
    private static bool SlotOpen(GameConfig config, int equipSlot, int gemSlot)
    {
        JsonElement positions = config.Table("EpigraphEquipTypeConfig");
        foreach (JsonProperty entry in positions.EnumerateObject())
        {
            if (!entry.Value.TryGetProperty("equipType", out JsonElement type) || type.GetInt32() != equipSlot)
                continue;
            if (!entry.Value.TryGetProperty("points", out JsonElement points) ||
                points.ValueKind != JsonValueKind.Array)
                return false;
            foreach (JsonElement point in points.EnumerateArray())
                if (point.GetInt32() == gemSlot) return true;
            return false;
        }
        // 没有专属类型配置时改查装备位表：stoneCnt 是该位可镶嵌的铭文槽数（0基）。
        if (config.TryEntry("EpigraphEquipPosConfig", equipSlot, out JsonElement position) &&
            position.TryGetProperty("stoneCnt", out JsonElement count) && count.TryInt32(out int slots))
            return gemSlot >= 0 && gemSlot < slots;
        // 两张表都没有该部位（如「天道祖师」老君·阴阳珏 pos=743）时用完整槽位范围放行：
        // 配置未声明该部位的孔位数，客户端按其自身表给出槽号；原来写死<5会让5号及以后的孔位
        // 都被判“该装备部位不可镶嵌此铭文槽”，表现为“阴阳珏孔位暂未解锁”。
        // 宝石自身的 pos/point 校验（ValidateGem）仍会约束真实可镶嵌关系，不会放任任意组合。
        return gemSlot is >= 0 and <= MaximumGemSlot;
    }

    /// <summary>装备槽上必须有真实穿戴的唯一装备实例；已镶嵌的宝石同槽不算装备。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param><param name="equipSlot">装备槽位。</param>
    /// <returns>存在可镶嵌装备时为true。</returns>
    private static bool HasEquipment(RoleInfo role, GameConfig config, int equipSlot) => role.Game.Items.Any(item =>
        item.EquipSlot == equipSlot && item.Count == 1 && item.Uid > 0 &&
        BagHelper.IsEquipment(config, item.ItemId));

    /// <summary>校验镶嵌参数与背包宝石实例，返回被占用宝石的Uid。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    /// <param name="equipSlot">装备槽位。</param><param name="gemSlot">铭文槽位。</param>
    /// <param name="uid">背包宝石实例Uid。</param><returns>匹配到的宝石实例。</returns>
    private static ItemInfo ValidateGem(RoleInfo role, GameConfig config, int equipSlot, int gemSlot, long uid)
    {
        if (equipSlot < 0 || equipSlot > MaximumEquipSlot || gemSlot < 0 || gemSlot > MaximumGemSlot ||
            !SlotOpen(config, equipSlot, gemSlot) || !HasEquipment(role, config, equipSlot))
            throw new GameplayException("该装备部位不可镶嵌此铭文槽。");
        ItemInfo? gem = role.Game.Items.SingleOrDefault(item => item.Uid == uid && item.Count > 0);
        if (gem is null || gem.EquipSlot >= 0 || !TryGemDesc(config, gem.ItemId, out JsonElement desc))
            throw new GameplayException("背包中没有可镶嵌的宝石。");
        // 客户端按ItemDescConfig.pos过滤可镶嵌部位、按point过滤铭文槽；服务端用同一份配置复核。
        if (!desc.TryGetProperty("pos", out JsonElement pos) || !Contains(pos, equipSlot) ||
            !desc.TryGetProperty("point", out JsonElement point) || !Contains(point, gemSlot))
            throw new GameplayException("该宝石不能镶嵌到这个部位或槽位。");
        return gem;
    }

    /// <summary>镶嵌一颗宝石；同槽已有宝石时先退回背包占用再放新宝石。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="equipSlot">装备槽位。</param><param name="gemSlot">铭文槽位。</param>
    /// <param name="uid">宝石实例Uid。</param>
    public static void Wear(RoleInfo role, GameConfig config, int equipSlot, int gemSlot, long uid)
    {
        ItemInfo gem = ValidateGem(role, config, equipSlot, gemSlot, uid);
        string key = Key(equipSlot, gemSlot);
        // 背包物品只有“装备中(槽位>=0)”和“背包中(-1)”两种合法状态；宝石镶嵌在装备上，
        // 实例必须离开背包，否则BagHelper.Validate会判定格位状态非法。
        if (role.Game.Counters.TryGetValue(key, out int previous) && previous > 0)
            ReturnGem(role, config, previous);
        // 叠放宝石只消耗一件；整栈移出会把未镶嵌的宝石一起吞掉。
        if (gem.Count > 1)
            gem.Count--;
        else
            role.Game.Items.Remove(gem);
        role.Game.Counters[key] = gem.ItemId;
    }

    /// <summary>按新实例把宝石放回背包，槽位记录只保存宝石编号。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param><param name="itemId">宝石编号。</param>
    private static void ReturnGem(RoleInfo role, GameConfig config, int itemId) =>
        BagHelper.AddInstance(role, config, new ItemInfo { ItemId = itemId, Count = 1 });

    /// <summary>升级（融合）已镶嵌宝石：按 EpigraphLevelUpConfig 扣材料与货币后换成高一阶宝石。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="equipSlot">装备槽位。</param><param name="gemSlot">铭文槽位。</param>
    /// <remarks>
    /// 客户端的「融合/升阶」弹窗（RoleOldGodGemUpgradeView）读 EpigraphLevelUpConfig[当前宝石]：
    /// levelUpItemId 是目标宝石，cost[0] 是融合材料（同一族宝石），cost[1] 起是货币。
    /// 原服务端只注册了 122/2、122/3、122/5，122/4 完全没接，所以帝皇血晶点融合没有任何反应。
    /// </remarks>
    public static void Upgrade(RoleInfo role, GameConfig config, int equipSlot, int gemSlot)
    {
        if (equipSlot < 0 || equipSlot > MaximumEquipSlot || gemSlot < 0 || gemSlot > MaximumGemSlot)
            throw new GameplayException("铭文槽参数无效。");
        if (!HasEquipment(role, config, equipSlot))
            throw new GameplayException("该装备部位不可镶嵌此铭文槽。");
        string key = Key(equipSlot, gemSlot);
        if (!role.Game.Counters.TryGetValue(key, out int gemId) || gemId <= 0)
            throw new GameplayException("该铭文槽尚未镶嵌宝石。");
        if (!config.TryEntry("EpigraphLevelUpConfig", gemId, out JsonElement rule) ||
            !rule.TryGetProperty("levelUpItemId", out JsonElement target) ||
            !target.TryInt32(out int nextId) || nextId <= 0)
            throw new GameplayException("已提升至满级。");
        if (rule.TryGetProperty("cost", out JsonElement cost) && cost.ValueKind == JsonValueKind.Array)
            RewardHelper.Consume(role, config, RewardHelper.Read(cost));
        role.Game.Counters[key] = nextId;
    }

    /// <summary>卸下铭文槽宝石，按新实例归还背包并清除槽位记录。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="equipSlot">装备槽位。</param><param name="gemSlot">铭文槽位。</param>
    public static void TakeOff(RoleInfo role, GameConfig config, int equipSlot, int gemSlot)
    {
        string key = Key(equipSlot, gemSlot);
        if (!role.Game.Counters.TryGetValue(key, out int itemId) || itemId <= 0)
            throw new GameplayException("该铭文槽尚未镶嵌宝石。");
        role.Game.Counters.Remove(key);
        ReturnGem(role, config, itemId);
    }

    /// <summary>构造S122/1全量初始化正文：角色数、每角色槽位数与槽位宝石。</summary>
    /// <param name="role">已提交角色。</param><returns>客户端MingWenData可解析的正文。</returns>
    public static byte[] State(RoleInfo role)
    {
        // 客户端MingWenCC.postInitData：读一个忽略位、角色数，每角色读roleId后交给MingWenData.parser；
        // parser外层是[装备位, 该位槽数]，内层才是[铭文槽, 宝石ID]，必须按这个嵌套写，否则一颗都不显示。
        List<(int EquipSlot, int GemSlot, int ItemId)> gems = role.Game.Counters
            .Where(pair => pair.Key.StartsWith(KeyPrefix, StringComparison.Ordinal))
            .Select(pair =>
            {
                string[] parts = pair.Key[KeyPrefix.Length..].Split(':');
                return (EquipSlot: int.Parse(parts[0], CultureInfo.InvariantCulture),
                    GemSlot: int.Parse(parts[1], CultureInfo.InvariantCulture), ItemId: pair.Value);
            })
            .Where(entry => entry.ItemId > 0 && entry.EquipSlot is >= 0 and <= MaximumEquipSlot &&
                entry.GemSlot is >= 0 and <= MaximumGemSlot)
            .OrderBy(entry => entry.EquipSlot).ThenBy(entry => entry.GemSlot)
            .ToList();
        List<int> values = [1, 1]; // 忽略位 + 角色数1。
        values.Add(0);             // 主角色编号，与客户端RoleIdType.role=0一致。
        var bySlot = gems.GroupBy(entry => entry.EquipSlot).ToList();
        values.Add(bySlot.Count);
        foreach (var group in bySlot)
        {
            values.Add(group.Key);
            values.Add(group.Count());
            foreach (var entry in group) { values.Add(entry.GemSlot); values.Add(entry.ItemId); }
        }
        return Integers(values.ToArray());
    }

    /// <summary>通用int正文编码，与GameByteWriter.Int同构。</summary>
    /// <param name="values">有符号整数序列。</param><returns>小端字节正文。</returns>
    private static byte[] Integers(int[] values)
    {
        byte[] body = new byte[values.Length * 4];
        for (int index = 0; index < values.Length; index++)
            BitConverter.TryWriteBytes(body.AsSpan(index * 4), values[index]);
        return body;
    }
}
