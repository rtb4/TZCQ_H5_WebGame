using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>主角色常规装备穿脱，只移动同一个物品实例，不直接修改面板。</summary>
internal static class EquipHelper
{
    private static readonly HashSet<int> DragonSoulRateAttributeTypes =
        [2, .. Enumerable.Range(4, 18), 179, 180];

    internal static readonly int[] SupportedPositions =
        [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 117, 118, 119, 120, 121,
         // 101~112 是神兽装备十二槽（EquipTypeBaseConfig.petEquipPosArr 逐项确认，
         // 210106夫诸/210206青龙/210306朱雀/210406白虎/210506玄武/210606貔貅 的
         // ItemDescConfig.pos 正是 101~106）。EquipTypeConfig 里这十二行缺失，
         // 登录 127/11 从不发送，客户端 checkUnLockByPos 恒假、dealspTypeUse 读 name 直接抛异常。
         .. Enumerable.Range(101, 12),
         135, 136, 137, 138, 139, 140, 141, 142, 143, 144, 145, 146,
         .. Enumerable.Range(227, 12), .. Enumerable.Range(632, 6),
         // 648..683为专属神装/会员神装等功能套装；684..696是沉默武器至沉默吊坠共13个槽位
         // （EquipTypeConfig名称逐项确认为沉默武器/衣服/头盔/项链/手镯左右/戒指左右/腰带/靴子/护肩/护膝/吊坠），
         // 旧区间到683截止，沉默装备因此被判定"部位尚未开放"而完全无法穿戴。
         .. Enumerable.Range(648, 49),
         .. Enumerable.Range(712, 25), .. Enumerable.Range(738, 22),
         // 760..779 是技能纹章的二十个孔位（EquipTypeConfig 760~779 名称全部为“技能纹章”，
         // 前置功能号 739）。旧区间从 738 直接跳到 780，这二十个孔位既不在登录 S127/11 快照里，
         // 也不接受穿戴，客户端因此一直提示“技能纹章孔位暂未解锁”。
         .. Enumerable.Range(760, 20),
         .. Enumerable.Range(780, 7), .. Enumerable.Range(852, 8),
         .. Enumerable.Range(861, 8), .. Enumerable.Range(870, 10),
         // 881..887 是剑胚修炼的混沌剑坯/大罗剑坯/剑气/剑意/剑域/剑界/剑道七个槽位
         // （EquipTypeConfig 逐项确认）。原区间到 879 截止，登录快照从不发送这七个槽，
         // 客户端 dataMap 缺项后 checkUnLockByPos 恒假，表现为“请完成对应任务解锁部位”。
         .. Enumerable.Range(881, 7),
         .. Enumerable.Range(928, 10),
         // 1001~1063 是九转龙神（DragonSonTypeConfig 九子）的九个面甲各七槽：面甲本体 1001/1002/…/1009，
         // 其后每子 6 个首饰孔（如囚牛 1010~1015 龙角/龙牙/龙鳞/龙瞳/龙爪/龙尾，睚眦 1016~1021）。
         // 这段槽位 EquipTypeConfig 里 1001/1010~1015 无任何前置条件，但登录 127/11 从不发送，
         // 客户端 dataMap 缺项后 checkUnLockByPos 恒假，表现为“≮龙神首饰≯々龙鳞孔位暂未解锁”，
         // 背包里的龙神首饰双击也穿不上。旧区间从 937 直接跳到 1064，正好漏掉这一整段。
         .. Enumerable.Range(1001, 63),
         // 1064~1068是[阵眼]天律诀等五个阵眼诀槽，1076~1089是剑神十二件装备槽
         // （EquipTypeConfig逐项确认）。旧区间到937后直接跳到1296，登录127/11从不发送
         // 这些槽，客户端checkPosOpen恒假，表现为“阵眼孔位暂未开放/剑神孔位无法开启”。
         .. Enumerable.Range(1064, 5), .. Enumerable.Range(1076, 14),
         // 1090~1271 是二十六个「域」兽骨套装的七部位：兽魂/头骨/胸骨/手臂/脊椎/腿骨/尾骨
         // （玄龟御域、狂熊震域…混沌祖龙域按 EquipTypeConfig 逐项确认为七槽一套连续排列，
         // 全部不含fnopenLimit/taskLimit/cost/cdLimitLv）。旧区间到1089截止，登录127/11
         // 从不发送这些槽，客户端dataMap缺项后checkUnLockByPos恒假，
         // 表现为“玄龟御域の手臂孔位暂未解锁”。这几段装备由魂兽领域袋15承载。
         .. Enumerable.Range(1090, 182),
         // 938..977 是四套神兵的十件套：苍天神兵(938~947)、先天神兵(948~957)、
         // 荒古神兵(958~967)、混沌神兵(968~977)；1464..1473 是万界〤开天的十件套
         // （EquipTypeConfig 逐项确认，均无cost/cdLimitLv，只有taskLimit）。
         // 旧区间到937后跳到1064，登录127/11从不发送这五十个槽，客户端dataMap缺项后
         // checkUnLockByPos恒假，表现为“苍天霸装/先天道装/荒古圣装/混沌神装/万界开天孔位点击无法开启”。
         .. Enumerable.Range(938, 40), .. Enumerable.Range(1464, 10),
         // 1272..1295 是荒古圣装的两套装备：荒古※帝皇◆(1272~1277，血斩/魔铠/斗笠/盾牌/宝石/披风)、
         // 荒古々神装◆(1278~1285) 与太皇剑一族(1286~1295)。HolyEquipMergeConfig 的打造产物
         // 80006~80034(武器)与80106~80116(铠甲) descIndex 的 pos 正是 1272/1273，
         // 旧区间 1271 就到头，登录127/11 从不发送这两段，客户端 checkUnLockByPos 恒假，
         // 表现为“荒古圣装装备孔位提示未开、神装打造出来的装备穿不上”。
         .. Enumerable.Range(1272, 24),
         1296, 1297, 1298, 1299, 1300, 1301, 1302, 1303, .. Enumerable.Range(1304, 48),
         // 787..841 是「雷帝真言」的55个真言孔（EquipTypeConfig 名称逐项确认为真/火/一/念…元婴，
         // 无 fnopenLimit/cost/cdLimitLv，OpenSystemConfig[780] 已全系统开放）。
         // 旧区间到 786 截止，登录127/11 从不发送这55个槽，客户端 checkPosOpen 恒假，
         // 表现为「雷帝真言孔位未开启」。
         .. Enumerable.Range(787, 55),
         // 132/133/134 七十二变/战魂之心/斗战圣魂，287 步影，368 幸运项链，860/869/880 终极合成件，
         // 1069 翅膀：都是单件独立槽位（无 cost/cdLimitLv），旧清单漏掉导致对应装备穿不上。
         132, 133, 134, 287, 368, 860, 869, 880, 1069,
         // 616~625 屠龙刀/祈祷之刃/霸者之刃/雷霆怒斩…赤明天帝（fnopenLimit=582，已开放），
         // 626~631 齐天大圣六件（凤翅紫金冠/点翠飞龙釬/四海九州旗/藕丝步云履/锁子黄金甲/如意金箍棒）。
         616, 617, 618, 619, 620, 621, 622, 623, 624, 625, .. Enumerable.Range(626, 6),
         // 1070~1075 沉默剑魂/屠龙刀/开山斧/城主玉玺/点石成金/虚天鼎。
         .. Enumerable.Range(1070, 6),
         // 1452~1463 冥王十二星（fnopenLimit=1018，OpenAllSystems 下已开放）。
         .. Enumerable.Range(1452, 12),
         // 1474 灭霸手套原初核心，1486~1492 献祭魔鼎/天刑神冠/玄冥神甲/烬灭神拳/裁决神环/渡厄神带/踏幽神履。
         1474, .. Enumerable.Range(1486, 7),
         // 1505~1528 炎烬/紫霄/风陨三套九件（焚天/雷劫/凌霄），1669 等同类套装的新槽。
         .. Enumerable.Range(1505, 24),
         // 1601~1658 是七个套系各八件（头盔/项链/左镯/右镯/左戒/右戒/腰带/鞋子，
         // 每套 8 件后留 2 个空号），1659 是战意熔炉；这些槽 EquipTypeConfig 全部存在且无 cost/cdLimitLv。
         .. Enumerable.Range(1601, 8), .. Enumerable.Range(1611, 8), .. Enumerable.Range(1621, 8),
         .. Enumerable.Range(1631, 8), .. Enumerable.Range(1641, 8), .. Enumerable.Range(1651, 8), 1659,
         // 9900~9905 是「武神专属」六件（破天弑神枪/不灭始源铠等）。EquipTypeConfig 里这六条的
         // name 为空，登录快照不发送时客户端 checkPosOpen 为假、iConf.EquipTypeConfig[k].name 为
         // undefined，双击背包里的武神装备就提示「undefined孔位暂未解锁」。
         .. Enumerable.Range(9900, 6),
         1475, 1476, 1477, 1478, 1479, 1480, 1481, 1482, 1483, 1484, 1485,
         1493, 1494, 1495, 1496, 1497, 1498, 1499, 1500, 1501, 1502, 1503, 1504];

    /// <summary>神兽装备十二槽的合成配置：EquipTypeConfig 缺行时用它代替，避免 KeyNotFound。</summary>
    /// <remarks>本版固定配置没有 101~112 行，也没有神兽装备界面。这里只提供名字与图标，
    /// 不带 fnopenLimit/taskLimit/cost/cdLimitLv，因此穿戴不再被「部位尚未开放」拦下，
    /// 装备自带的 baseAttr 会照常参与属性结算。</remarks>
    private static readonly JsonElement PetEquipSlotTemplate = JsonDocument.Parse(
        "{\"pos\":101,\"name\":\"神兽装备\",\"defaultImg\":\"equip_shadow0\",\"showInChat\":1," +
        "\"attackedDropWear\":0}").RootElement.Clone();

    /// <summary>读取槽位配置；神兽装备十二槽缺行时返回合成行。</summary>
    /// <param name="config">固定客户端配置。</param><param name="position">槽位号。</param>
    /// <returns>该槽位的配置对象。</returns>
    internal static JsonElement SlotConfig(GameConfig config, int position) =>
        config.TryEntry("EquipTypeConfig", position, out JsonElement slot)
            ? slot
            : IsPetEquipPosition(position)
                ? PetEquipSlotTemplate
                : throw new KeyNotFoundException($"EquipTypeConfig 缺少槽位 {position}。");

    /// <summary>判断槽位是否属于神兽装备十二槽。</summary>
    /// <param name="position">槽位号。</param><returns>落在 101~112 时为真。</returns>
    internal static bool IsPetEquipPosition(int position) => position is >= 101 and <= 112;

    /// <summary>判断槽位是否属于「域」兽骨；魂兽领域专用袋15只承载这一段部位的装备。</summary>
    /// <param name="position">客户端EquipTypeConfig槽位。</param>
    /// <returns>部位落在1090..1271的兽骨七槽时为真。</returns>
    internal static bool IsBeastAreaPosition(int position) => position is >= 1090 and <= 1271;

    /// <summary>判断槽位是否属于九转龙神：1001..1063 是九个龙子的面甲与六件首饰。</summary>
    /// <param name="position">客户端EquipTypeConfig槽位。</param>
    /// <returns>部位落在龙神九子段时为真。</returns>
    internal static bool IsDragonSonPosition(int position) => position is >= 1001 and <= 1063;

    /// <summary>判断槽位是否属于四套神兵与万界开天，本地服直接放开前置任务。</summary>
    /// <param name="position">客户端EquipTypeConfig槽位。</param>
    /// <returns>部位落在938..977或1464..1473时为真。</returns>
    /// <remarks>
    /// 这一段槽位的 taskLimit 指向主线/大陆任务链，本地单服的该链并未接通，
    /// 客户端只会提示“尚未完成该装备部位的前置任务”，孔位永远点不开。
    /// 这里只对这两段放行前置任务，其余槽位仍按原生任务条件校验。
    /// </remarks>
    internal static bool IsLocalOpenPosition(int position) =>
        // 1001..1063 是九转龙神的九个龙子面甲与首饰：配置里只有睚眦及之后的套装带
        // taskLimit([[111,1,1]] 之类的龙子主线)，本地单服这条龙神任务链没有接通，
        // 于是每一件首饰穿戴都报「尚未完成该装备部位的前置任务」，整套龙神装备等于穿不上。
        position is >= 938 and <= 977 or >= 1464 and <= 1473 or >= 1001 and <= 1063;

    /// <summary>背包里存在可由服务端兜底自动穿戴的装备时为真，只读当前角色。</summary>
    internal static bool HasAutoEquipCandidate(RoleInfo role, GameConfig config) =>
        role.Game.Items.Any(item => item.EquipSlot < 0 && item.BagType is 1 or 8 &&
            AutoEquipPosition(role, config, item) is >= 0);

    /// <summary>把背包中带autowear的装备主动穿到空槽或更高阶槽位，沿用正常穿戴校验。</summary>
    /// <remarks>原生自动装备只在获得新装备的短时间窗口内触发，登录后遗留装备、特戒与首饰不会补穿；
    /// 服务端按客户端同一autowear事实兜底，逐件走Change，条件不足的实例本轮跳过。</remarks>
    internal static void AutoEquipBackpack(RoleInfo role, GameConfig config)
    {
        HashSet<long> skipped = [];
        for (int attempt = 0; attempt < 64; attempt++)
        {
            ItemInfo? best = null;
            int target = -1, bestRank = int.MinValue;
            foreach (ItemInfo item in role.Game.Items)
            {
                if (item.EquipSlot >= 0 || item.BagType is not (1 or 8) || skipped.Contains(item.Uid))
                    continue;
                int position = AutoEquipPosition(role, config, item);
                if (position < 0) continue;
                int rank = ItemRank(config, item.ItemId);
                if (rank > bestRank)
                {
                    bestRank = rank;
                    best = item;
                    target = position;
                }
            }
            if (best is null) return;
            try
            {
                Change(role, config, target, best.Uid, best.BagType);
            }
            catch (GameplayException)
            {
                skipped.Add(best.Uid);
            }
            catch (InvalidDataException)
            {
                skipped.Add(best.Uid);
            }
        }
    }

    /// <summary>按客户端autowear与槽位开放事实求一个可穿戴槽位；未找到返回-1。</summary>
    private static int AutoEquipPosition(RoleInfo role, GameConfig config, ItemInfo item)
    {
        if (!BagHelper.IsEquipment(config, item.ItemId))
            return -1;
        JsonElement entry = BagHelper.ItemConfig(config, item.ItemId);
        if (!entry.TryGetProperty("descIndex", out JsonElement index) ||
            !config.TryEntry("ItemDescConfig", index.GetInt32(), out JsonElement description) ||
            !description.TryGetProperty("autowear", out JsonElement auto) ||
            !auto.TryInt32(out int autowear) || autowear <= 0 ||
            !description.TryGetProperty("pos", out JsonElement positions) ||
            positions.ValueKind != JsonValueKind.Array)
            return -1;
        // 与Change保持同一前置校验口径；条件不足的实例不进入候选，避免秒回调反复提交空事务。
        try
        {
            BagHelper.CheckPropertyLimits(role, entry, config);
            if (entry.TryGetProperty("cond", out JsonElement conditions))
                GameplayConditionHelper.Require(role, config, conditions);
        }
        catch (GameplayException)
        {
            return -1;
        }
        int rank = ItemRank(config, item.ItemId);
        foreach (JsonElement value in positions.EnumerateArray())
        {
            int position = value.GetInt32();
            if (!SupportedPositions.Contains(position)) continue;
            // 神兽装备槽 101~112 是合成行（配置表缺行），其余槽位沿用真实配置。
            JsonElement slot = SlotConfig(config, position);
            // 仍需任务或系统解锁的槽位不自动穿，避免绕过正常前置。
            if (slot.TryGetProperty("taskLimit", out _) ||
                slot.TryGetProperty("fnopenLimit", out JsonElement open) && open.GetInt32() > 0 &&
                    !role.Game.OpenSystems.Contains(open.GetInt32()))
                continue;
            try { BagHelper.CheckPropertyLimits(role, slot, config); }
            catch (GameplayException) { continue; }
            ItemInfo? worn = role.Game.Items.SingleOrDefault(other => other.EquipSlot == position);
            if (worn is null)
                return position;
            // 麻痹特戒不可脱下且只穿最高阶；已有穿戴时不在兜底里强制替换。
            if (position != 119 && ItemRank(config, worn.ItemId) < rank)
                return position;
        }
        return -1;
    }

    /// <summary>读取装备品阶用于选优，缺失时按零处理。</summary>
    private static int ItemRank(GameConfig config, int itemId)
    {
        JsonElement entry = BagHelper.ItemConfig(config, itemId);
        return entry.TryGetProperty("itemRank", out JsonElement rank) && rank.TryInt32(out int value)
            ? value : 0;
    }

    /// <summary>按道具编号取装备品阶，供龙神九个面甲的首饰总阶级校验复用。</summary>
    /// <param name="config">固定客户端配置。</param><param name="itemId">装备道具编号。</param>
    /// <returns>ItemConfig.itemRank；缺项时为 0。</returns>
    internal static int RankOf(GameConfig config, int itemId) => ItemRank(config, itemId);

    /// <summary>在背包里挑出该槽位品阶最高的一件单件装备，供快捷装备的实例编号兜底。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="position">目标装备槽。</param>
    /// <returns>可穿戴的最优实例；没有可穿物品时为空。</returns>
    internal static ItemInfo? BestItemForPosition(RoleInfo role, GameConfig config, int position)
    {
        ItemInfo? best = null;
        int bestRank = int.MinValue;
        foreach (ItemInfo item in role.Game.Items)
        {
            if (item.EquipSlot >= 0 || item.BagType is not (1 or 8) || item.Count != 1)
                continue;
            if (!BagHelper.IsEquipment(config, item.ItemId))
                continue;
            JsonElement entry = BagHelper.ItemConfig(config, item.ItemId);
            if (!entry.TryGetProperty("descIndex", out JsonElement index) || !index.TryInt32(out int desc) ||
                !config.TryEntry("ItemDescConfig", desc, out JsonElement description) ||
                !description.TryGetProperty("pos", out JsonElement positions) ||
                positions.ValueKind != JsonValueKind.Array ||
                !positions.EnumerateArray().Any(value => value.TryInt32(out int pos) && pos == position))
                continue;
            int rank = ItemRank(config, item.ItemId);
            if (rank > bestRank)
            {
                bestRank = rank;
                best = item;
            }
        }
        return best;
    }

    /// <summary>
    /// 上阶链接（客户端「铸龙」）：把背包里同部位、阶数更高的上阶装备吞掉，
    /// 本体装备保留并记下 supId（equipBaseProto 字段4）。
    /// 原实现是“用高阶装备顶替本体、旧件删除”，与客户端模型完全相反：
    /// 客户端进度（DragonEquipSystem.getTypeProgress）、上阶属性、神装/龙装套装
    /// 全部以 supId&gt;0 为准，所以铸龙成功了进度仍是 0/14，三页签永远全锁。
    /// </summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="position">目标装备槽。</param><param name="uid">客户端上报的材料实例编号。</param>
    /// <exception cref="GameplayException">部位未开放、没有穿戴、材料不合法或阶数不高于当前龙装。</exception>
    public static void LinkSuperior(RoleInfo role, GameConfig config, int position, long uid)
    {
        if (!SupportedPositions.Contains(position))
            throw new GameplayException("该装备部位尚未开放。");
        ItemInfo worn = role.Game.Items.SingleOrDefault(item => item.EquipSlot == position)
            ?? throw new GameplayException("请先穿戴该部位装备。");
        JsonElement slot = config.Entry("EquipTypeConfig", position);
        BagHelper.CheckPropertyLimits(role, slot, config);
        ItemInfo material = role.Game.Items.FirstOrDefault(item =>
                item.Uid == uid && item.EquipSlot < 0 && item.Count == 1)
            ?? throw new GameplayException("背包中没有该上阶装备。");
        if (!BagHelper.IsEquipment(config, material.ItemId) ||
            !IsSuperiorForPosition(config, material.ItemId, position))
            throw new GameplayException("该装备不属于这个部位的上阶装备。");
        // 链上阶数只看“已链接件”：未铸龙时基线是 0，和客户端 checkEquipRank 一致
        // （客户端拿 supId 的 itemRank，supId 为空按 0 算）。若拿本体阶数当基线，
        // 6 重的武器配 5 重的龙装件会被判“阶数不高于当前龙装”，而界面明明是允许的。
        int linkedRank = worn.SuperiorEquipId > 0 ? ItemRank(config, worn.SuperiorEquipId) : 0;
        if (ItemRank(config, material.ItemId) <= linkedRank)
            throw new GameplayException("该装备的阶数不高于当前龙装。");
        JsonElement item = BagHelper.ItemConfig(config, material.ItemId);
        BagHelper.CheckPropertyLimits(role, item, config);
        if (item.TryGetProperty("cond", out JsonElement conditions))
            GameplayConditionHelper.Require(role, config, conditions);
        // 材料被吞掉，本体保留并记录链接目标；客户端随后按 127/12 的 supId 重算进度与属性。
        role.Game.Items.Remove(material);
        worn.SuperiorEquipId = material.ItemId;
        GameplayEventHelper.OnEvent(role, config,
            new GameplayEvent("equip", worn.ItemId, 1, role.MapId));
    }

    /// <summary>铸龙拆解（C4/124）：把本体退回未铸龙状态，材料不返还，与客户端 split 口径一致。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="position">目标装备槽。</param>
    /// <returns>回执部位。</returns>
    /// <exception cref="GameplayException">没有穿戴或该部位本来就没有龙装。</exception>
    public static int SplitSuperior(RoleInfo role, GameConfig config, int position)
    {
        ItemInfo worn = role.Game.Items.SingleOrDefault(item => item.EquipSlot == position)
            ?? throw new GameplayException("请先穿戴该部位装备。");
        if (worn.SuperiorEquipId <= 0)
            throw new GameplayException("该部位没有可拆解的龙装。");
        worn.SuperiorEquipId = 0;
        return position;
    }

    /// <summary>判断装备是否为该部位配置链上的上阶装备（EquipConfig.type=2 且 descIndex 的 pos 含该部位）。</summary>
    /// <param name="config">固定客户端配置。</param><param name="itemId">装备编号。</param>
    /// <param name="position">目标部位。</param>
    /// <returns>属于该部位上阶装备时为真。</returns>
    private static bool IsSuperiorForPosition(GameConfig config, int itemId, int position)
    {
        if (!config.TryEntry("EquipConfig", itemId,
                out JsonElement equip) ||
            !equip.TryGetProperty("type", out JsonElement type) || !type.TryInt32(out int typeValue) ||
            typeValue != 2)
            return false;
        return PositionOfItem(config, itemId).Contains(position);
    }

    /// <summary>读取装备配置 descIndex 对应的全部可穿戴部位；缺失时为空。</summary>
    /// <param name="config">固定客户端配置。</param><param name="itemId">物品编号。</param>
    /// <returns>可穿戴部位列表。</returns>
    private static List<int> PositionOfItem(GameConfig config, int itemId)
    {
        List<int> result = [];
        if (!BagHelper.ItemConfig(config, itemId).TryGetProperty("descIndex", out JsonElement index) ||
            !index.TryInt32(out int desc) ||
            !config.TryEntry("ItemDescConfig", desc,
                out JsonElement description) ||
            !description.TryGetProperty("pos", out JsonElement positions) ||
            positions.ValueKind != JsonValueKind.Array)
            return result;
        foreach (JsonElement value in positions.EnumerateArray())
            if (value.TryInt32(out int pos))
                result.Add(pos);
        return result;
    }

    /// <summary>穿上、替换或卸下装备，保留UID及实例属性并校验表现属性门槛；背包满时仍允许等格替换。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="position">客户端EquipTypeConfig槽位。</param><param name="uid">物品实例；零表示卸下。</param>
    /// <param name="bag">请求来源容器；普通装备为主背包或乾坤袋，星盘槽仅允许专用袋18，域兽骨用魂兽领域袋15。</param>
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
        JsonElement slot = SlotConfig(config, position);
        BagHelper.CheckPropertyLimits(role, slot, config);
        // 入口资格只阻止穿戴；卸下不应因角色条件变化把装备锁在身上。
        int requiredSystem = slot.TryGetProperty("fnopenLimit", out JsonElement open)
            ? open.GetInt32() : position is >= 928 and <= 937 ? 852 : 0;
        if (uid != 0 && requiredSystem > 0 && !role.Game.OpenSystems.Contains(requiredSystem))
            throw new GameplayException("该装备部位的功能入口尚未开放。");
        if (uid != 0 && !IsLocalOpenPosition(position) &&
            slot.TryGetProperty("taskLimit", out JsonElement tasks) &&
            !GameplayConditionHelper.TaskLimitsSatisfied(role, config, tasks))
            throw new GameplayException("尚未完成该装备部位的前置任务。");
        // 麻痹特戒119的配置只有cdLimitLv/limitLv，语义是"不可脱下且只能穿戴最高阶"；
        // 其余含cost或cdLimitLv的部位仍保持未接通，避免把收费/解锁规则当作普通穿脱放行。
        if (position == 119)
        {
            if (uid == 0)
                throw new GameplayException("麻痹特戒穿戴后无法卸下。");
        }
        else if (slot.TryGetProperty("cost", out _) || slot.TryGetProperty("cdLimitLv", out _))
            throw new GameplayException("该部位的解锁或穿脱规则尚未实现。");
        // 17是武神装备专属容器：打造、掉落、卸装回包都只走17，所以9900..9905六个武神专属槽必须能从17穿；
        // 15是魂兽领域专用袋，只承载1090..1271的兽骨；其他部位仍只认主背包与乾坤袋。
        bool wuShenSource = bag == 17 && position is >= 9900 and <= 9905;
        // 13 是龙神背包（客户端 BagType.DragonSon）：龙神面甲与首饰就存在这里，
        // 不放行的话双击面甲只会得到「此容器不能通过个人背包移动」。
        bool dragonSonSource = bag == 13 && IsDragonSonPosition(position);
        if ((bag is not (1 or 8 or 15) && !wuShenSource && !dragonSonSource) || bag == 15 && !IsBeastAreaPosition(position))
            throw new GameplayException("当前只支持从主背包、乾坤袋、武神装备专属背包或魂兽领域背包穿戴装备。");
        ItemInfo? previous = role.Game.Items.SingleOrDefault(item => item.EquipSlot == position);
        // 客户端快捷穿戴偶尔固定上报戒指(左)槽6：若该槽已有戒指而右槽空着，
        // 改投右槽实现原生双戒指并存，避免新戒指被当作替换、看起来"只能戴一个"。
        if (uid != 0 && position is 6 or 7 && previous is not null)
        {
            int other = position == 6 ? 7 : 6;
            if (role.Game.Items.All(item => item.EquipSlot != other))
            {
                position = other;
                previous = role.Game.Items.SingleOrDefault(item => item.EquipSlot == position);
            }
        }
        if (uid == 0)
        {
            if (previous is null)
                return;
            // 卸装优先尝试当前合法乾坤袋；兽骨回到魂兽领域袋，武神装备只能回专属容器17，
            // 龙神装备回龙神背包13（客户端龙神面板只读这一格）。
            ReturnToInventory(role, config, previous, IsBeastAreaPosition(previous.EquipSlot) ? 15 :
                BagHelper.IsWushenEquip(config, previous.ItemId) ? 17 :
                IsDragonSonPosition(previous.EquipSlot) ? 13 : 8);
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
        // 原生快捷穿戴会把特戒袋(8)里的实例按主背包(1)上报，反向也会发生；
        // 容器号只作为首选，最终以准确实例编号在合法穿戴容器中解析，避免误报"来源容器没有对应的单件装备"。
        ItemInfo? incoming = role.Game.Items.FirstOrDefault(item =>
            item.Uid == uid && item.BagType == bag && item.EquipSlot < 0);
        if (incoming is null)
            incoming = role.Game.Items.FirstOrDefault(item =>
                item.Uid == uid && item.BagType is 1 or 8 or 13 or 15 && item.EquipSlot < 0);
        // 沉默/剑仙/剑神等成套装备由各自面板承载，原生面板会把实例上报成主包之外的容器号；
        // 全场实例编号唯一，因此最后一次按编号兜底，避免可穿装备被判成不存在。
        incoming ??= role.Game.Items.FirstOrDefault(item => item.Uid == uid && item.EquipSlot < 0);
        if (incoming is null)
        {
            // 服务端自动穿戴或客户端乐观穿戴后的重复点击：同槽同实例视为幂等成功。
            ItemInfo? equipped = role.Game.Items.FirstOrDefault(item => item.Uid == uid);
            if (equipped is not null && equipped.EquipSlot == position)
                return;
            // 快捷装备（客户端 getEquipByPos 取到的实例编号与权威存档不一致，例如掉落由客户端
            // 先乐观建实例后服务端另发编号）时请求 uid 在存档里根本不存在。此时按槽位兜底：
            // 挑同部位品阶最高的一件，让“剑/甲快捷装备”不再直接失败。
            // 旧实现还要求目标槽为空，身上已有武器/衣服时（最常见的一次换装）反而继续报错。
            ItemInfo? best = BestItemForPosition(role, config, position);
            if (best is not null)
            {
                int currentRank = previous is null ? int.MinValue : ItemRank(config, previous.ItemId);
                if (ItemRank(config, best.ItemId) >= currentRank)
                {
                    UIMessage.SendLogger($"装备按槽位兜底：position={position} 请求uid={uid} " +
                        $"实际uid={best.Uid} 物品={best.ItemId} 容器={best.BagType}");
                    incoming = best;
                }
                else
                {
                    // 背包里没有更好的替换件：按已穿戴成功处理，避免把身上高阶装备降级。
                    UIMessage.SendLogger($"装备按槽位兜底跳过：position={position} 请求uid={uid} " +
                        $"背包最高品阶={ItemRank(config, best.ItemId)} 低于已穿戴 {previous!.ItemId}");
                    return;
                }
            }
        }
        if (incoming is null)
        {
            ItemInfo? equipped = role.Game.Items.FirstOrDefault(item => item.Uid == uid);
            UIMessage.SendLogger($"装备穿戴定位失败：position={position} uid={uid} bag={bag} " +
                $"同编号实例={(equipped is null ? "无" : $"槽{equipped.EquipSlot}/容器{equipped.BagType}")}");
            throw new GameplayException("来源容器中没有对应的单件装备。");
        }
        if (incoming.Count != 1)
            throw new GameplayException("该装备实例不是单件，无法穿戴。");
        if (!BagHelper.IsEquipment(config, incoming.ItemId))
            throw new GameplayException("该物品不是可穿戴装备。");
        int sourceBag = incoming.BagType;
        if (sourceBag == 8 && !BagHelper.CanStoreInUniverse(role, config, incoming.ItemId))
            throw new GameplayException("乾坤袋当前等级不能存放该装备。");
        JsonElement item = BagHelper.ItemConfig(config, incoming.ItemId);
        BagHelper.CheckPropertyLimits(role, item, config);
        if (item.TryGetProperty("cond", out JsonElement conditions))
            GameplayConditionHelper.Require(role, config, conditions);
        JsonElement description = config.Entry("ItemDescConfig", item.GetProperty("descIndex").GetInt32());
        if (!description.TryGetProperty("pos", out JsonElement positions) ||
            !positions.EnumerateArray().Any(value => value.GetInt32() == position))
            throw new GameplayException("装备部位不对应。");

        // 穿戴后旧装备优先复用来源容器的原格，避免主包满格阻止乾坤袋装备替换。
        int freed = incoming.Index;
        incoming.EquipSlot = position;
        incoming.Index = -1;
        // 被替换的旧装备优先回到新装备实际所在容器，避免上报容器号不同造成回错包；
        // 兽骨只回魂兽领域袋15，不能落到主背包后从面板消失。
        if (previous is not null)
            ReturnToInventory(role, config, previous,
                IsBeastAreaPosition(previous.EquipSlot) ? 15 : sourceBag, freed);
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("equip", incoming.ItemId, 1, role.MapId));
    }

    /// <summary>将穿脱装备放入指定容器，满格或乾坤袋不再收纳时回退到主背包。</summary>
    /// <param name="role">装备候选角色。</param><param name="config">固定物品配置。</param>
    /// <param name="item">待放回的唯一穿戴实例。</param>
    /// <param name="preferredBag">优先容器；兽骨用魂兽领域袋15，普通装备用乾坤袋8。</param>
    /// <param name="preferredIndex">替换时来源空格；卸装时为零并寻找首个空格。</param>
    /// <exception cref="GameplayException">乾坤袋不可接收且主背包无空格；保留原已提交状态。</exception>
    private static void ReturnToInventory(RoleInfo role, GameConfig config, ItemInfo item,
        int preferredBag, int preferredIndex = 0)
    {
        int targetBag = preferredBag == 8 && BagHelper.CanStoreInUniverse(role, config, item.ItemId) &&
            BagHelper.CanReceive(role, config, item, 8) ? 8 :
            preferredBag == 15 && BagHelper.CanReceive(role, config, item, 15) ? 15 :
            // 武神装备只能回容器17：落回主背包后客户端“武神专属背包”立即丢失这一件。
            preferredBag == 17 && BagHelper.CanReceive(role, config, item, 17) ? 17 : 1;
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
            // 铸龙后的本体按链接到的上阶装备算基础与专属属性，未铸龙沿用本体；
            // 与客户端 getBaseEquipAttrData(supId) 的口径一致，否则铸龙只涨进度不涨战力。
            // 上阶编号在 EquipConfig 缺失时回退本体，避免整份角色属性因单条配置缺失而计算失败。
            JsonElement entryTable = config.Table("EquipConfig");
            int effectiveItemId = item.SuperiorEquipId > 0 &&
                entryTable.TryGetProperty(item.SuperiorEquipId.ToString(CultureInfo.InvariantCulture), out _)
                ? item.SuperiorEquipId : item.ItemId;
            JsonElement entry = entryTable.GetProperty(
                effectiveItemId.ToString(CultureInfo.InvariantCulture));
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
            if (entry.TryGetProperty("exclusiveAttr", out JsonElement extras))
                foreach (string key in new[] { "0", role.Job.ToString(CultureInfo.InvariantCulture) }.Distinct())
                    if (extras.TryGetProperty(key, out JsonElement source))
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
        JsonElement itemConfig = BagHelper.ItemConfig(config, item.ItemId);
        foreach (string field in new[] { "attrs", "addAttr" })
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
            JsonElement entry = config.Entry("EquipConfig", item.ItemId);
            if (entry.TryGetProperty("skills", out JsonElement skills))
                foreach (JsonElement skill in skills.EnumerateArray())
                    result.Add(skill.GetInt32());
        }
        result.UnionWith(EquipSuitHelper.SkillIds(role, config));
        result.UnionWith(AstrolabeHelper.SkillIds(role, config));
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
            AstrolabeHelper.SkillIds(role, config).Contains(skillId))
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
        foreach (ItemInfo item in role.Game.Items.Where(item => item.EquipSlot >= 0)
                     .OrderBy(item => item.EquipSlot).ThenBy(item => item.Uid))
            if ((config.Entry("EquipConfig", item.ItemId)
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
