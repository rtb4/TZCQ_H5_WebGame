using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>主角色常规装备穿脱，只移动同一个物品实例，不直接修改面板。</summary>
internal static partial class EquipHelper
{
    private static readonly HashSet<int> DragonSoulRateAttributeTypes =
        [2, .. Enumerable.Range(4, 18), 179, 180];

    /// <summary>图腾魂印 80 个装备槽位（150101..150108、…、151001..151008）；这些槽仅接受 bag=20 的魂印容器实例。</summary>
    internal static readonly int[] PrimordialSoulPositions =
        Enumerable.Range(0, 10)
            .SelectMany(group => Enumerable.Range(0, 8).Select(index => 150101 + group * 100 + index))
            .ToArray();

    internal static readonly int[] SupportedPositions =
        [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 12, 13, 14, 117, 118, 119, 120, 121,
         // 134 斗战圣魂（EquipTypeConfig[134] composeType=4/composeTab=1）：支撑神格觉醒族3的槽134品阶门槛与穿戴/替换继承。
         134,
         135, 136, 137, 138, 139, 140, 141, 142, 143, 144, 145, 146,
         .. Enumerable.Range(227, 12), .. Enumerable.Range(632, 6), .. Enumerable.Range(648, 36),
         .. Enumerable.Range(712, 25), .. Enumerable.Range(738, 22), .. Enumerable.Range(780, 7), .. Enumerable.Range(852, 8),
         .. Enumerable.Range(861, 8), .. Enumerable.Range(870, 10), .. Enumerable.Range(928, 10),
         1296, 1297, 1298, 1299, 1300, 1301, 1302, 1303, .. Enumerable.Range(1304, 48),
         1475, 1476, 1477, 1478, 1479, 1480, 1481, 1482, 1483, 1484, 1485,
         // 1486 献祭魔鼎（ItemDescConfig[571].pos=[1486]，311205）与 1659 战意熔炉（ItemDescConfig[1357].pos=[1659]，311224）。
         1486, 1659,
         1493, 1494, 1495, 1496, 1497, 1498, 1499, 1500, 1501, 1502, 1503, 1504,
         // 150101..151008 图腾魂印（PrimordialConfig[1..5].posType 五图腾各8槽 × 10组；ItemDescConfig[581..588] 八属性各含10槽）。
         .. PrimordialSoulPositions,
         // r221 魂兽领域（948）：26 个领域各 7 个槽位，BeastAreaConfig[1..26].equipPosArr 连续覆盖 1090..1271。
         .. Enumerable.Range(BeastAreaHelper.FirstEquipPos, BeastAreaHelper.EquipPosCount)];

    /// <summary>穿上、替换或卸下装备，保留UID及实例属性并校验表现属性门槛；背包满时仍允许等格替换。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="position">客户端EquipTypeConfig槽位。</param><param name="uid">物品实例；零表示卸下。</param>
    /// <param name="bag">请求来源容器；普通装备为主背包或乾坤袋，星盘槽仅允许专用袋18。</param>
    /// <exception cref="GameplayException">来源或目标容量不合法；调用方须丢弃尚未发布的候选，不能提交部分穿脱。</exception>
    public static void Change(RoleInfo role, GameConfig config, int position, long uid, int bag = 1)
    {
        // 星盘拥有专用袋、堆叠拆分及核心资格规则，仍在当前角色候选中提交。
        if (AstrolabeHelper.IsPosition(position))
        {
            AstrolabeHelper.ChangeEquipment(role, config, position, uid, bag);
            return;
        }
        if (!SupportedPositions.Contains(position))
            throw new GameplayException("该装备部位尚未开放。");
        JsonElement slot = config.Table("EquipTypeConfig").GetProperty(
            position.ToString(CultureInfo.InvariantCulture));
        BagHelper.CheckPropertyLimits(role, slot, config);
        // 入口资格只阻止穿戴；卸下不应因角色条件变化把装备锁在身上。
        int requiredSystem = slot.TryGetProperty("fnopenLimit", out JsonElement open)
            ? open.GetInt32()
            : position is >= 928 and <= 937 ? 852
            : BeastAreaHelper.IsEquipSlot(position) ? BeastAreaHelper.SystemId : 0;
        if (uid != 0 && requiredSystem > 0 && !role.Game.OpenSystems.Contains(requiredSystem))
            throw new GameplayException("该装备部位的功能入口尚未开放。");
        if (uid != 0 && slot.TryGetProperty("taskLimit", out JsonElement tasks) &&
            !GameplayConditionHelper.TaskLimitsSatisfied(role, config, tasks))
            throw new GameplayException("尚未完成该装备部位的前置任务。");
        if (slot.TryGetProperty("cost", out _))
            throw new GameplayException("该部位的解锁或穿脱规则尚未实现。");
        bool primordialSlot = PrimordialSoulPositions.Contains(position);
        bool beastSlot = BeastAreaHelper.IsEquipSlot(position);
        if (bag is not (1 or 8 or 15 or 20))
            throw new GameplayException("当前只支持从主背包、乾坤袋、魂兽领域背包或图腾魂印容器穿戴装备。");
        // 魂印槽只接受 bag=20（客户端 PrimordialWearPanel 传 BagType.PrimordialSoul）；反向也不允许魂印容器穿普通槽。
        if (primordialSlot && bag != 20)
            throw new GameplayException("魂印装备只能从图腾魂印容器穿戴。");
        if (!primordialSlot && bag == 20)
            throw new GameplayException("当前容器只能用于穿戴图腾魂印装备。");
        // r221 魂兽领域（948）：槽位 1090..1271 只接受 bag=15（客户端 EquipCC.sendChangeEquip 传 BagType.BeastArea），反向亦然。
        if (beastSlot && uid != 0 && bag != 15)
            throw new GameplayException("兽魂装备只能从魂兽领域背包穿戴。");
        if (!beastSlot && bag == 15)
            throw new GameplayException("魂兽领域背包只用于穿戴兽魂与兽骨。");
        ItemInfo? previous = role.Game.Items.SingleOrDefault(item => item.EquipSlot == position);
        // 麻痹特戒等cdLimitLv槽位：当前装备品阶超过阈值后无法卸下，只能替换为不低于原品阶的装备（客户端checkCdMaxPos规则）。
        if (slot.TryGetProperty("cdLimitLv", out JsonElement cdLimitValue) &&
            cdLimitValue.ValueKind == JsonValueKind.Number)
        {
            int cdLimit = cdLimitValue.GetInt32();
            if (cdLimit > 0 && previous is not null)
            {
                JsonElement previousConfig = BagHelper.ItemConfig(config, previous.ItemId);
                int previousRank = previousConfig.TryGetProperty("itemRank", out JsonElement previousRankValue)
                    ? previousRankValue.GetInt32() : 0;
                if (previousRank > cdLimit)
                {
                    string tip = slot.TryGetProperty("cdLimitTip", out JsonElement tipValue) &&
                        tipValue.ValueKind == JsonValueKind.String
                        ? tipValue.GetString() ?? "该装备无法卸下或替换为更低品阶装备。"
                        : "该装备无法卸下或替换为更低品阶装备。";
                    if (uid == 0)
                        throw new GameplayException(tip);
                    ItemInfo? candidate = role.Game.Items.SingleOrDefault(item =>
                        item.Uid == uid && item.BagType == bag && item.EquipSlot < 0);
                    JsonElement candidateConfig = candidate is null ? default :
                        BagHelper.ItemConfig(config, candidate.ItemId);
                    int candidateRank = candidateConfig.ValueKind == JsonValueKind.Object &&
                        candidateConfig.TryGetProperty("itemRank", out JsonElement candidateRankValue)
                        ? candidateRankValue.GetInt32() : 0;
                    if (candidate is null || candidateRank < previousRank)
                        throw new GameplayException(tip);
                }
            }
        }
        if (uid == 0)
        {
            if (previous is null)
                return;
            ReleaseSuperiorOnChange(role, config, previous);
            // 卸装优先尝试当前合法容器：魂印回魂印容器20，魂兽回兽魂容器15，普通装备优先乾坤袋8，无容量时落回主背包。
            ReturnToInventory(role, config, previous, primordialSlot ? 20 : beastSlot ? 15 : 8);
            return;
        }
        if (previous?.Uid == uid)
            return;
        // 上古圣体缴械只阻止重新穿戴武器；原装备仍可通过卸下分支处理。
        if (uid != 0 && position == 0 && StrongerCombatHelper.Active(role, "disarm"))
            throw new GameplayException("当前处于缴械状态，无法穿戴武器。");
        // 创灭神装必须具备准确传承；卸下始终可用，不能因入口变化把物品锁在槽内。
        if (position is >= 1493 and <= 1504)
            CreationEquipmentHelper.RequirePosition(role, config, position);
        // 龙魂装备的资格来自当前穿戴的觉醒神格，背包中的预览神格不开放该套装备。
        if (position is >= 1475 and <= 1485 && !HasGodhead(role, config))
            throw new GameplayException("请先穿戴天道神格。");
        ItemInfo? incoming = role.Game.Items.SingleOrDefault(item =>
            item.Uid == uid && item.BagType == bag && item.EquipSlot < 0);
        if (incoming is null || incoming.Count != 1 || !BagHelper.IsEquipment(config, incoming.ItemId))
            throw new GameplayException("来源容器中没有对应的单件装备。");
        if (bag == 8 && !BagHelper.CanStoreInUniverse(role, config, incoming.ItemId))
            throw new GameplayException("乾坤袋当前等级不能存放该装备。");
        if (bag == 20 && !BagHelper.IsPrimordialSoulItem(config, incoming.ItemId))
            throw new GameplayException("魂印容器中只有图腾魂印装备可以穿戴。");
        if (bag == 15 && !BagHelper.IsBeastAreaItem(config, incoming.ItemId))
            throw new GameplayException("魂兽领域背包中只有兽魂与兽骨装备可以穿戴。");
        JsonElement item = BagHelper.ItemConfig(config, incoming.ItemId);
        BagHelper.CheckPropertyLimits(role, item, config);
        // 与客户端 MapEnterCondData 条件面板对齐：cond 不满足时给出具体条件（如第56章“完成战意通神章节”）而非统一泛化提示。
        if (item.TryGetProperty("cond", out JsonElement conditions) &&
            !GameplayConditionHelper.Satisfied(role, config, conditions))
            throw new GameplayException(GameplayConditionHelper.EquipmentRequirementTip(role, config, conditions));
        JsonElement description = config.Table("ItemDescConfig").GetProperty(
            item.GetProperty("descIndex").GetInt32().ToString(CultureInfo.InvariantCulture));
        if (!description.TryGetProperty("pos", out JsonElement positions) ||
            !positions.EnumerateArray().Any(value => value.GetInt32() == position))
            throw new GameplayException("装备部位不对应。");

        // 穿戴后旧装备优先复用来源容器的原格，避免主包满格阻止乾坤袋装备替换。
        int freed = incoming.Index;
        incoming.EquipSlot = position;
        incoming.Index = -1;
        if (previous is not null)
        {
            ReleaseSuperiorOnChange(role, config, previous);
            ReturnToInventory(role, config, previous, bag, freed);
        }
        GameplayEventObject(role, config, incoming);
    }

    /// <summary>槽位底座被卸下/替换/缴械时把霸主神装返还背包，避免supId随底座实例进入背包后被回收丢失。</summary>
    /// <param name="role">事务候选。</param><param name="config">固定配置。</param>
    /// <param name="host">即将离开槽位的底座实例。</param>
    /// <remarks>BagHelper.Add 在容量/编号检查失败时修改前抛 GameplayException；调用方在候选事务中或自行恢复候选字段。</remarks>
    internal static void ReleaseSuperiorOnChange(RoleInfo role, GameConfig config, ItemInfo host)
    {
        if (host.SupId <= 0) return;
        BagHelper.Add(role, config, host.SupId, 1, bagType: 1, bind: true);
        host.SupId = 0;
    }

    /// <summary>穿装事件占位，保持原生装备事件行为且不影响底座SupId。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param><param name="incoming">新穿上的装备实例。</param>
    private static void GameplayEventObject(RoleInfo role, GameConfig config, ItemInfo incoming) =>
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("equip", incoming.ItemId, 1, role.MapId));

    /// <summary>读取当前职业霸主神装可融合槽位（EquipTypeBaseConfig.superiorEquipPosArr[job-1]）。</summary>
    /// <param name="config">固定配置。</param><param name="job">角色职业1..3。</param>
    /// <returns>可为0..9常规主槽；配置缺失时退回同样十槽。</returns>
    internal static int[] SuperiorSlots(GameConfig config, int job)
    {
        if (config.Table("EquipTypeBaseConfig").TryGetProperty("superiorEquipPosArr", out JsonElement rows) &&
            rows.ValueKind == JsonValueKind.Array)
        {
            int index = job - 1;
            if (index >= 0 && index < rows.GetArrayLength() && rows[index].ValueKind == JsonValueKind.Array)
                return rows[index].EnumerateArray().Select(value => value.GetInt32()).ToArray();
        }
        return [0, 1, 2, 3, 4, 5, 6, 7, 8, 9];
    }

    /// <summary>判断物品是否为可融合到指定槽位的霸主神装（EquipConfig.type=2 Superior且ItemDescConfig.pos含槽位）。</summary>
    /// <param name="config">固定配置。</param><param name="itemId">背包物品编号。</param><param name="position">目标基础装备槽位。</param>
    /// <returns>配置确认属于至尊装备且部位匹配时为真。</returns>
    private static bool IsSuperiorEquip(GameConfig config, int itemId, int position)
    {
        if (!config.Table("EquipConfig").TryGetProperty(itemId.ToString(CultureInfo.InvariantCulture),
                out JsonElement equipment) ||
            CombatEffectHelper.Number(equipment, "type") != 2 ||
            !config.Table("ItemConfig").TryGetProperty(itemId.ToString(CultureInfo.InvariantCulture),
                out JsonElement item) ||
            !item.TryGetProperty("descIndex", out JsonElement descIndex) ||
            !config.Table("ItemDescConfig").TryGetProperty(descIndex.GetInt32().ToString(CultureInfo.InvariantCulture),
                out JsonElement description) ||
            !description.TryGetProperty("pos", out JsonElement positions) ||
            positions.ValueKind != JsonValueKind.Array)
            return false;
        return positions.EnumerateArray().Any(value => value.GetInt32() == position);
    }

    /// <summary>融合霸主神装：已穿戴基础装备的槽位获得supId并消耗主背包中对应至尊装备实例。</summary>
    /// <param name="role">事务候选。</param><param name="config">固定配置。</param>
    /// <param name="position">客户端槽位（当前职业superiorEquipPosArr）。</param>
    /// <param name="uid">主背包至尊装备实例UID。</param><param name="bag">来源容器，客户端仅主背包1。</param>
    /// <exception cref="GameplayException">槽位未穿基础装备、已有霸主神装、物品类型或部位不符时抛出。</exception>
    public static void MergeSuperior(RoleInfo role, GameConfig config, int position, long uid, int bag)
    {
        if (bag != 1 || !SuperiorSlots(config, role.Job).Contains(position))
            throw new GameplayException("该装备部位不支持霸主神装融合。");
        ItemInfo? host = role.Game.Items.SingleOrDefault(item => item.EquipSlot == position);
        if (host is null || host.ItemId <= 0)
            throw new GameplayException("请先装备对应部位的基础装备");
        if (host.SupId > 0)
            throw new GameplayException("该部位已融合霸主神装，请先拆分或升阶。");
        ItemInfo? material = role.Game.Items.SingleOrDefault(item =>
            item.Uid == uid && item.EquipSlot < 0 && item.BagType == bag);
        if (material is null || material.Count != 1)
            throw new GameplayException("主背包中没有对应的至尊装备。");
        if (!IsSuperiorEquip(config, material.ItemId, position))
            throw new GameplayException("该物品不是对应部位的霸主神装。");
        role.Game.Items.Remove(material);
        host.SupId = material.ItemId;
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("item-gain", material.ItemId, 1, role.MapId));
    }

    /// <summary>拆分霸主神装：按EquipBaseConfig.sResolveCost扣除（当前配置为空）并返还supId装备到背包。</summary>
    /// <param name="role">事务候选。</param><param name="config">固定配置。</param><param name="position">客户端槽位.</param>
    /// <exception cref="GameplayException">槽位非法、未融合霸主神装或拆分消耗/背包容量不足时抛出。</exception>
    public static void SplitSuperior(RoleInfo role, GameConfig config, int position)
    {
        if (!SuperiorSlots(config, role.Job).Contains(position))
            throw new GameplayException("该装备部位不支持霸主神装拆分。");
        ItemInfo? host = role.Game.Items.SingleOrDefault(item => item.EquipSlot == position);
        if (host is null || host.SupId <= 0)
            throw new GameplayException("该部位没有可拆分的霸主神装。");
        if (config.Table("EquipBaseConfig").TryGetProperty("sResolveCost", out JsonElement costs) &&
            costs.ValueKind == JsonValueKind.Array && costs.GetArrayLength() > 0)
            RewardHelper.Consume(role, config, RewardHelper.Read(costs));
        int superiorId = host.SupId;
        BagHelper.Add(role, config, superiorId, 1, bagType: 1, bind: true);
        host.SupId = 0;
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("item-gain", superiorId, 1, role.MapId));
    }

    /// <summary>读取槽位实际生效装备配置：融合霸主神装时以supId替代底座装备，否则使用底座自身。</summary>
    /// <param name="config">固定装备表。</param><param name="item">穿戴实例。</param><returns>生效的EquipConfig/ItemConfig编号。</returns>
    private static int EffectiveItemId(GameConfig config, ItemInfo item)
    {
        if (item.SupId > 0 &&
            config.Table("EquipConfig").TryGetProperty(item.SupId.ToString(CultureInfo.InvariantCulture), out _) &&
            config.Table("ItemConfig").TryGetProperty(item.SupId.ToString(CultureInfo.InvariantCulture), out _))
            return item.SupId;
        return item.ItemId;
    }

    /// <summary>将穿脱装备放入指定容器，满格或乾坤袋不再收纳时回退到主背包。</summary>
    /// <param name="role">装备候选角色。</param><param name="config">固定物品配置。</param>
    /// <param name="item">待放回的唯一穿戴实例。</param><param name="preferredBag">优先容器。</param>
    /// <param name="preferredIndex">替换时来源空格；卸装时为零并寻找首个空格。</param>
    /// <exception cref="GameplayException">乾坤袋不可接收且主背包无空格；保留原已提交状态。</exception>
    private static void ReturnToInventory(RoleInfo role, GameConfig config, ItemInfo item,
        int preferredBag, int preferredIndex = 0)
    {
        // r221 魂兽装备（槽位 1090..1271）必须回到 BagType.BeastArea=15；满格时由 FreeIndex 抛出并回滚，不落主背包。
        int targetBag = preferredBag == 20 ? 20 : preferredBag == 15 ? 15 :
            preferredBag == 8 && BagHelper.CanStoreInUniverse(role, config, item.ItemId) &&
            BagHelper.CanReceive(role, config, item, 8) ? 8 : 1;
        int index = targetBag == preferredBag && preferredIndex > 0 &&
                    !role.Game.Items.Any(other => other != item && other.EquipSlot < 0 &&
                        other.BagType == targetBag && other.Index == preferredIndex)
            ? preferredIndex
            : BagHelper.FreeIndex(role, targetBag, BagHelper.Capacity(role, config, targetBag));
        item.EquipSlot = -1;
        item.BagType = targetBag;
        item.Index = index;
    }

    /// <summary>从当前穿戴实例重建基础、专属及实例属性，原始组合属性交给唯一属性入口展开。</summary>
    /// <param name="role">候选或已提交角色。</param><param name="config">固定装备配置。</param>
    /// <param name="dragonSoulBaseBonus">本轮全部常驻来源的587值；不使用上轮面板或Buff。</param>
    /// <returns>按装备槽和UID稳定排列的独立属性来源。</returns>
    public static KeyValuePair<int, double>[] GetAttributes(RoleInfo role, GameConfig config,
        double dragonSoulBaseBonus = 0)
    {
        List<KeyValuePair<int, double>> result = [];
        foreach (ItemInfo item in role.Game.Items.Where(item => item.EquipSlot >= 0 &&
                     AstrolabeHelper.IsEffectiveEquipment(role, config, item))
                     .OrderBy(item => item.EquipSlot).ThenBy(item => item.Uid))
        {
            double starMultiplier = CreationEquipmentHelper.StarMultiplier(config, item);
            // 奇遇的baseRateAttr只放大本组真实穿戴装备的基础属性，不影响词条和独立套装来源。
            double flyingSwordMultiplier = FlyingSwordAdventureHelper.EquipmentMultiplier(role, config, item.EquipSlot);
            JsonElement entry = config.Table("EquipConfig").GetProperty(
                EffectiveItemId(config, item).ToString(CultureInfo.InvariantCulture));
            if (entry.TryGetProperty("baseAttr", out JsonElement bases))
            {
                if (!bases.TryGetProperty(role.Job.ToString(CultureInfo.InvariantCulture), out JsonElement source))
                    bases.TryGetProperty("0", out source);
                // 剑甲觉醒和兵道只放大基础来源；盘古按说明放大该件全部属性，不波及其它装备。
                if (source.ValueKind == JsonValueKind.Array)
                    foreach (JsonElement row in source.EnumerateArray())
                    {
                        int type = row.GetProperty("type").GetInt32();
                        // 587只放大确认的固定战斗属性，不影响百分比、特殊属性或自身倍率值。
                        double dragonSoulFactor = item.EquipSlot is >= 1475 and <= 1485
                            && DragonSoulRateAttributeTypes.Contains(type)
                            ? 1 + dragonSoulBaseBonus / 10000d : 1;
                        result.Add(new(type, Math.Truncate(row.GetProperty("value").GetDouble() *
                            PermanentItemRuleHelper.EquipmentMultiplier(role, item.EquipSlot, type) *
                            dragonSoulFactor * starMultiplier * flyingSwordMultiplier)));
                    }
            }
            List<KeyValuePair<int, double>> configuredExclusive = [];
            // exclusiveAttr为常规专属词条；exAttr为至尊龙装(633xxx)等特殊装备的附加属性字段。
            foreach (string attrField in new[] { "exclusiveAttr", "exAttr" })
                if (entry.TryGetProperty(attrField, out JsonElement extras) && extras.ValueKind == JsonValueKind.Object)
                    foreach (string key in new[] { "0", role.Job.ToString(CultureInfo.InvariantCulture) }.Distinct())
                        if (extras.TryGetProperty(key, out JsonElement source) &&
                            source.ValueKind == JsonValueKind.Array)
                            foreach (JsonElement row in source.EnumerateArray())
                            {
                                int type = row.GetProperty("type").GetInt32();
                                double value = Math.Truncate(row.GetProperty("value").GetDouble() *
                                    PermanentItemRuleHelper.EquipmentMultiplier(role, item.EquipSlot, type, false) *
                                    starMultiplier);
                                configuredExclusive.Add(new(type, value));
                                result.Add(new(type, value));
                            }
            // 装备词条可能存于ItemConfig；生肖的重复镜像只抵扣一次。
            result.AddRange(ConfiguredItemAttributes(role, config, item, starMultiplier, configuredExclusive));
            foreach ((int type, double value) in item.Attributes.OrderBy(pair => pair.Key))
                result.Add(new(type, Math.Truncate(value *
                    PermanentItemRuleHelper.EquipmentMultiplier(role, item.EquipSlot, type, false) *
                    starMultiplier)));
        }
        // 始祖法相只追加最高激活八件档，单件基础属性仍由上面的装备来源贡献。
        result.AddRange(DragonAncestralHelper.Attributes(role, config));
        result.AddRange(EquipSuitHelper.Attributes(role, config));
        result.AddRange(AstrolabeHelper.Attributes(role, config));
        // 祖灵通灵套装 128..132 需要 needAct=1 显式激活且件数实时满足，独立于普通 EquipSuitHelper。
        result.AddRange(PrimordialTonglingHelper.Attributes(role, config));
        return result.ToArray();
    }

    /// <summary>读取装备物品配置中的专属词条，并抵扣EquipConfig已提供的重复镜像。</summary>
    /// <param name="role">实际穿戴角色。</param><param name="config">固定物品配置。</param>
    /// <param name="item">真实穿戴实例。</param><param name="starMultiplier">当前装备星级倍率。</param>
    /// <param name="duplicates">已从EquipConfig计入的属性行。</param>
    /// <returns>当前职业适用且未重复计算的物品专属属性。</returns>
    private static IEnumerable<KeyValuePair<int, double>> ConfiguredItemAttributes(
        RoleInfo role, GameConfig config, ItemInfo item, double starMultiplier,
        List<KeyValuePair<int, double>> duplicates)
    {
        JsonElement itemConfig = BagHelper.ItemConfig(config, EffectiveItemId(config, item));
        // 对齐客户端角色面板 mergeAttr(getAttrWithJob(c.effAttr))：ItemConfig.effAttr 为装备生效属性
        // （魂印 150501/150502/150601/150602 提供 187 最终增伤 / 188 最终减免）；
        // 与 EquipConfig.exclusiveAttr/exAttr 的同号同值镜像由 duplicates 抵扣（如天道龙魂587、龍装S 187/188）。
        foreach (string field in new[] { "attrs", "addAttr", "effAttr" })
        {
            if (!itemConfig.TryGetProperty(field, out JsonElement attributes) ||
                attributes.ValueKind != JsonValueKind.Object)
                continue;
            foreach (string job in new[] { "0", role.Job.ToString(CultureInfo.InvariantCulture) }.Distinct())
            {
                if (!attributes.TryGetProperty(job, out JsonElement rows) ||
                    rows.ValueKind != JsonValueKind.Array)
                    continue;
                foreach (JsonElement row in rows.EnumerateArray())
                {
                    int type = row.GetProperty("type").GetInt32();
                    double multiplier = PermanentItemRuleHelper.EquipmentMultiplier(
                        role, item.EquipSlot, type, false) * starMultiplier;
                    double value = Math.Truncate(row.GetProperty("value").GetDouble() * multiplier);
                    int duplicate = duplicates.FindIndex(pair => pair.Key == type &&
                        Math.Abs(pair.Value - value) < 0.000001d);
                    if (duplicate >= 0)
                    {
                        duplicates.RemoveAt(duplicate);
                        continue;
                    }
                    yield return new(type, value);
                }
            }
        }
    }

    /// <summary>汇总全部已穿戴装备配置及实例中的587，供统一属性入口计算龙魂加成。</summary>
    /// <param name="role">角色快照。</param><param name="config">固定装备配置。</param>
    /// <returns>装备来源的587常驻值，衣柜、技能及其它常驻来源由调用方另行合计。</returns>
    public static double GetBaseRateBonus(RoleInfo role, GameConfig config) =>
        GetAttributes(role, config).Where(attribute => attribute.Key == 587).Sum(attribute => attribute.Value);

    /// <summary>判断槽10当前装备是否为真实觉醒神格，不以合成次数或当前地图代替穿戴事实。</summary>
    /// <param name="role">角色装备事实。</param><param name="config">固定物品配置。</param>
    /// <returns>当前穿戴ItemDesc12时为真。</returns>
    public static bool HasGodhead(RoleInfo role, GameConfig config)
    {
        ItemInfo? heart = role.Game.Items.SingleOrDefault(item => item.EquipSlot == 10);
        return heart is not null && BagHelper.ItemConfig(config, heart.ItemId)
            .GetProperty("descIndex").GetInt32() == 12;
    }

    /// <summary>取得正在穿戴装备的真实skills来源，卸下即失效，不写入永久已学技能。</summary>
    /// <param name="role">角色快照。</param><param name="config">固定装备表。</param>
    /// <returns>包含主动与被动的准确装备技能。</returns>
    public static int[] SkillIds(RoleInfo role, GameConfig config)
    {
        HashSet<int> result = [];
        foreach (ItemInfo item in role.Game.Items.Where(value => value.EquipSlot >= 0 &&
                     AstrolabeHelper.IsEffectiveEquipment(role, config, value)))
        {
            JsonElement entry = config.Table("EquipConfig").GetProperty(
                EffectiveItemId(config, item).ToString(CultureInfo.InvariantCulture));
            if (entry.TryGetProperty("skills", out JsonElement skills))
                foreach (JsonElement skill in skills.EnumerateArray())
                    result.Add(skill.GetInt32());
        }
        result.UnionWith(EquipSuitHelper.SkillIds(role, config));
        result.UnionWith(AstrolabeHelper.SkillIds(role, config));
        result.UnionWith(PrimordialTonglingHelper.SkillIds(role, config));
        return result.Order().ToArray();
    }

    /// <summary>为装备及其已继承刻印授予的技能定位准确实例；永久已学和成长同号技能不依赖装备。</summary>
    /// <param name="role">施法者当前装备及学习事实。</param><param name="config">固定配置。</param>
    /// <param name="skillId">实际发动技能编号。</param>
    /// <returns>来源装备UID；非装备独占来源返回零。</returns>
    public static long ExclusiveSkillSourceUid(RoleInfo role, GameConfig config, int skillId)
    {
        // 衣柜、成长与永久特权也可授予同号技能，卸装不能撤销这些独立来源产生的效果。
        if (DressHelper.SkillIds(role, config).Contains(skillId) ||
            TitleHelper.SkillIds(role, config).Contains(skillId) ||
            LevelGrowthHelper.SkillIds(role, config).Contains(skillId) ||
            PermanentItemRuleHelper.AdditionalSkillIds(role, config).Contains(skillId) ||
            AstrolabeHelper.SkillIds(role, config).Contains(skillId) ||
            PrimordialTonglingHelper.SkillIds(role, config).Contains(skillId))
            return 0;
        foreach (RoleSkillInfo skill in role.Game.Skills.Values.Where(value => value.Level > 0))
        {
            JsonElement level = SkillHelper.LevelConfig(config, skill.Index, skill.Level, role.Job, role.Game.SubJob);
            JsonElement ids = default;
            if (!(skill.IsGod > 0 && level.TryGetProperty("godskill", out ids) &&
                ids.ValueKind == JsonValueKind.Array && ids.GetArrayLength() > 0))
                level.TryGetProperty("skill", out ids);
            if (ids.ValueKind == JsonValueKind.Array && ids.EnumerateArray().Any(id => id.GetInt32() == skillId))
                return 0;
        }
        // 同号多件装备以稳定槽位和UID确定来源；刻印也须绑定本次真实穿戴实例。
        // 霸主神装融合后技能由supId配置提供，来源仍绑定承载底座实例以保持卸下/替换后的失效语义。
        foreach (ItemInfo item in role.Game.Items.Where(item => item.EquipSlot >= 0)
                     .OrderBy(item => item.EquipSlot).ThenBy(item => item.Uid))
            if ((config.Entry("EquipConfig", EffectiveItemId(config, item))
                    .TryGetProperty("skills", out JsonElement ids) &&
                ids.EnumerateArray().Any(id => id.GetInt32() == skillId)) ||
                MainlandEngravingHelper.SkillIds(role, config, item.EquipSlot, item.Uid).Contains(skillId))
                return item.Uid;
        return 0;
    }

    /// <summary>复制原始属性行，不在装备模块提前合并百分比或展开组合属性。</summary>
    /// <param name="target">本次独立来源清单。</param><param name="source">准确职业属性数组。</param>
    private static void AppendAttributes(List<KeyValuePair<int, double>> target, JsonElement source)
    {
        if (source.ValueKind == JsonValueKind.Undefined)
            return;
        foreach (JsonElement row in source.EnumerateArray())
            target.Add(new(row.GetProperty("type").GetInt32(), row.GetProperty("value").GetDouble()));
    }
}
