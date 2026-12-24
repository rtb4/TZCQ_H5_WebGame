using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>122 图腾魂印（Primordial）只读诊断：成长 240..255、通灵套装 128..132、魂印容器与穿戴/回收规则。</summary>
internal static class PrimordialStatusHelper
{
    /// <summary>返回配置驱动的只读诊断对象；不读取角色存档、不写任何状态。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>可 JSON 序列化的诊断对象。</returns>
    public static object Status(GameConfig config)
    {
        JsonElement primordial = config.Table("PrimordialConfig");
        JsonElement levelBase = config.Table("LevelTypeBaseConfig");
        JsonElement itemConfig = config.Table("ItemConfig");
        JsonElement itemDesc = config.Table("ItemDescConfig");
        JsonElement suitConfig = config.Table("EquipTypeSuitConfig");
        JsonElement suitLevel = config.Table("EquipTypeSuitLevelConfig");
        JsonElement recycleConfig = config.Table("ItemRecycleConfig");
        JsonElement randConfig = config.Table("LevelTypeRandAttrConfig");
        JsonElement drawBase = config.Table("PrimordialBaseConfig");
        JsonElement drawPools = config.Table("PrimordialDrawPoolConfig");
        JsonElement drawRewards = config.Table("PrimordialRwardConfig");
        JsonElement bagConfig = config.Table("BagCapacityConfig");

        // 五祖灵图腾：id/名称/通灵套装/8 槽位/三成长类型（由 PrimordialConfig[1..5] 驱动）。
        var totems = new List<object>();
        var typeToTotem = new Dictionary<int, int>();
        var suitToTotem = new Dictionary<int, int>();
        var totemPosTypes = new Dictionary<int, int[]>();
        foreach (JsonProperty pair in primordial.EnumerateObject())
        {
            if (!int.TryParse(pair.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int fallbackId) ||
                pair.Value.ValueKind != JsonValueKind.Object)
                continue;
            JsonElement value = pair.Value;
            int id = Int(value, "id", fallbackId);
            int suitType = Int(value, "suitType", 0);
            int[] posType = Ints(value, "posType");
            int[] levelType = Ints(value, "levelType");
            foreach (int type in levelType)
                typeToTotem[type] = id;
            if (suitType > 0)
                suitToTotem[suitType] = id;
            totemPosTypes[id] = posType;
            totems.Add(new
            {
                id,
                name = Text(value, "nameLab", Text(value, "name", "")),
                suitType,
                posType,
                levelType
            });
        }

        // 成长类型 240..255：实际分支数、最高等级、所属图腾与升阶随机属性分支数。
        var growth = new List<object>();
        for (int type = 240; type <= 255; type++)
        {
            string tableName = "LevelTemplate" + Text(type);
            int branchCount = 0;
            int maxLevel = 0;
            if (config.HasTable(tableName) &&
                config.Table(tableName).TryGetProperty(Text(type), out JsonElement branches) &&
                branches.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty branch in branches.EnumerateObject())
                {
                    branchCount++;
                    if (branch.Value.ValueKind != JsonValueKind.Object)
                        continue;
                    foreach (JsonProperty level in branch.Value.EnumerateObject())
                        if (int.TryParse(level.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int number) &&
                            number > maxLevel)
                            maxLevel = number;
                }
            }
            string kind = type == 240 ? "unlock" : (type - 241) % 3 == 0 ? "enhance"
                : (type - 241) % 3 == 1 ? "upgrade" : "blood";
            int totemId = typeToTotem.GetValueOrDefault(type);
            int randBranches = 0;
            if (type is 242 or 245 or 248 or 251 or 254 &&
                randConfig.TryGetProperty(Text(type), out JsonElement rand) &&
                rand.ValueKind == JsonValueKind.Object)
                randBranches = rand.EnumerateObject().Count();
            growth.Add(new
            {
                type,
                name = levelBase.TryGetProperty(Text(type), out JsonElement baseRow)
                    ? Text(baseRow, "name", "") : "",
                kind,
                totemId,
                branchCount,
                maxLevel,
                posType = totemId > 0 && totemPosTypes.ContainsKey(totemId)
                    ? totemPosTypes[totemId] : null,
                randAttrEntries = randBranches
            });
        }

        // 通灵套装 128..132：8 槽位与 8 档（level 4/5 × point 2/4/6/8，needAct=1，技能 1534001/1534002/1534003）。
        var tongling = new List<object>();
        foreach (int id in new[] { 128, 130, 131, 132, 129 }.OrderBy(value => value))
        {
            int[] range = suitConfig.TryGetProperty(Text(id), out JsonElement suit) ? Ints(suit, "range") : [];
            var rules = new List<object>();
            if (suitLevel.TryGetProperty(Text(id), out JsonElement levels) && levels.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty level in levels.EnumerateObject()
                             .OrderBy(p => int.Parse(p.Name, CultureInfo.InvariantCulture)))
                {
                    if (level.Value.ValueKind != JsonValueKind.Object)
                        continue;
                    foreach (JsonProperty point in level.Value.EnumerateObject()
                                 .OrderBy(p => int.Parse(p.Name, CultureInfo.InvariantCulture)))
                    {
                        rules.Add(new
                        {
                            level = int.Parse(level.Name, CultureInfo.InvariantCulture),
                            point = int.Parse(point.Name, CultureInfo.InvariantCulture),
                            needAct = Int(point.Value, "needAct", 0),
                            skills = Ints(point.Value, "skills"),
                            attrs = point.Value.TryGetProperty("attrs", out JsonElement attrs) ? (object)attrs : null
                        });
                    }
                }
            }
            tongling.Add(new
            {
                suitId = id,
                totemId = suitToTotem.GetValueOrDefault(id),
                range,
                ruleCount = rules.Count,
                rules
            });
        }

        // 永恒魂印 150601..150608：逐件属性来源（attrs/addAttr/effAttr/showEffAttr）与可穿戴槽位。
        var eternalSouls = new List<object>();
        for (int id = 150601; id <= 150608; id++)
        {
            if (!itemConfig.TryGetProperty(Text(id), out JsonElement item) ||
                item.ValueKind != JsonValueKind.Object)
                continue;
            int descIndex = Int(item, "descIndex", 0);
            int[] positions = itemDesc.TryGetProperty(Text(descIndex), out JsonElement desc)
                ? Ints(desc, "pos") : [];
            eternalSouls.Add(new
            {
                id,
                name = Text(item, "name", ""),
                itemRank = Int(item, "itemRank", 0),
                quality = Int(item, "quality", 0),
                descIndex,
                positions,
                attrs = item.TryGetProperty("attrs", out JsonElement attrs) ? (object)attrs : null,
                addAttr = item.TryGetProperty("addAttr", out JsonElement addAttr) ? (object)addAttr : null,
                effAttr = item.TryGetProperty("effAttr", out JsonElement effAttr) ? (object)effAttr : null,
                showEffAttr = item.TryGetProperty("showEffAttr", out JsonElement showEffAttr) ? (object)showEffAttr : null,
                showEffAttrTitle = Text(item, "showEffAttrTitle", "")
            });
        }

        // 魂印容器：42 件 bagType=20 按品阶分布与可回收配置（4145/4146/4147/5151）。
        var soulRanks = new Dictionary<string, int>();
        int soulTotal = 0;
        foreach (JsonProperty pair in itemConfig.EnumerateObject())
        {
            if (pair.Value.ValueKind != JsonValueKind.Object || Int(pair.Value, "bagType", 0) != 20)
                continue;
            soulTotal++;
            string rank = Text(pair.Value, "itemRank", "0");
            soulRanks[rank] = soulRanks.GetValueOrDefault(rank) + 1;
        }
        int[] recycleIds = Ints(drawBase, "bagRecycleType");
        var soulRecycle = new List<object>();
        foreach (int id in recycleIds)
        {
            if (!itemConfig.TryGetProperty(Text(id), out JsonElement row) || row.ValueKind != JsonValueKind.Object)
                continue;
            soulRecycle.Add(new
            {
                id,
                itemIds = SoulItemIds(itemConfig, id),
                rewards = row.TryGetProperty("recycleRewards", out JsonElement rewards) ? (object)rewards : null,
                cond = row.TryGetProperty("cond", out JsonElement cond) ? (object)cond : null,
                hasRecycleConfig = recycleConfig.TryGetProperty(Text(id), out _)
            });
        }

        int maxBagCount = Int(drawBase, "maxBagCount", 100);
        var pools = new List<object>();
        foreach (JsonProperty pair in drawPools.EnumerateObject())
        {
            int poolId = Int(pair.Value, "id", int.TryParse(pair.Name, out int parsed) ? parsed : 0);
            pools.Add(new
            {
                id = poolId,
                name = Text(pair.Value, "name", ""),
                specialCost = pair.Value.TryGetProperty("specialCost", out JsonElement special) ? (object)special : null,
                rewards = drawRewards.TryGetProperty(Text(poolId), out JsonElement rewardRow) &&
                           rewardRow.TryGetProperty("rewards", out JsonElement list)
                    ? list.GetArrayLength() : 0
            });
        }
        object? bag20Capacity = bagConfig.TryGetProperty("20", out JsonElement cap20) &&
                                cap20.ValueKind == JsonValueKind.Object ? (object)cap20 : null;

        return new
        {
            implemented = true,
            systemId = 122,
            name = "图腾魂印（祖灵图腾 / 祖灵问卜 / 通灵套装 / 魂印）",
            gate = new
            {
                imperialSystem = 1104,
                rule = "240/1 为客户端登录自动免费解封，与客户端行为一致免 1104；其余 240..255 成长、通灵激活与祖灵问卜均要求皇图霸业 1104 已开放",
                unlockOrder = "240 按 PrimordialConfig[1..5] 顺序依次解封；241..255 仅对所归属图腾已解封的分支开放"
            },
            protocols = new
            {
                growth = "C127/1 S127/1 全量目录；C127/2 S127/2 升级（type 240..255，costType=1）",
                randAttrQuery = "C127/80 S127/80 查询升阶随机属性 242/245/248/251/254 各 8 分支已点亮编号",
                soulEquip = "C127/12 S127/12 魂印穿戴（bag=20 专用容器，槽位 150101..151008 共 10 组×8）",
                tongling = "C127/78 S127/79 通灵套装激活（128..132，level 4/5 × point 2/4/6/8）",
                draw = "C80/223 info、C80/224 draw、C80/225 poolUp、C80/226 record(1 个人/2 全服聚合)、C80/227 fetchReward",
                recycle = "C3/9 回收（bag=20 魂印容器，手动/自动 primordialSoulAutoRecycle 设置 369）",
                shop = "PrimordialShopPanel（ShopType.Primordial=44 / LimitStoreConfig，limitInfo.type=9）"
            },
            config = new
            {
                totems,
                growthTypes = growth,
                growthTypeCount = growth.Count,
                tonglingSuits = tongling,
                tonglingSuitCount = tongling.Count,
                eternalSouls,
                soulTotal,
                soulRanks,
                soulRecycle,
                bag20Capacity,
                draw = new
                {
                    drawCost = drawBase.TryGetProperty("drawCost", out JsonElement drawCost) ? (object)drawCost : null,
                    maxBagCount,
                    poolCount = pools.Count,
                    pools,
                    autoAdvanceConfigured = false
                }
            },
            rules = new
            {
                growth = "LevelGrowthHelper 对 240..255 统一解析 LevelTemplate：240 上限 1 级；强化 241/244/247/250/253 共 1000 级；升阶 242/245/248/251/254 共 10 级且每级按 randAttrWeight 点亮 1 条 LevelTypeRandAttrConfig；血祭 243/246/249/252/255 共 3 级；每层校验 posLimit 对应槽位已穿戴与 cond",
                maxLevelReject = "下一层不在 LevelTemplate 配置时抛「该成长已达当前配置上限。」，在扣费前校验，无资源/状态变化",
                randAttr = "primordial-rand:{type}:{id} 位掩码 10 位，Validate 要求 PopCount==当前等级且每条在 LevelTypeRandAttrConfig 中存在；属性由 DragonGrowthHelper/RoleAttrHelper 叠加",
                soulWear = "魂印槽 150101..151008 仅接受 bag=20 的 bagType=20 魂印；ItemDescConfig[descIndex].pos 必须包含目标槽位；替换/卸下归还 bag=20",
                soulAttrs = "EquipHelper.ConfiguredItemAttributes 读取 ItemConfig attrs/addAttr/effAttr 三字段；showEffAttr 为客户端面板展示；150601/150602 提供 effAttr 187/188 最终增伤/减免",
                tongling = "EquipTypeSuitLevelConfig[128..132] 8 档全部 needAct=1；ActCount 按已穿戴 8 槽 itemRank+AddRank>=level 计件；Effective 需件数满足且已激活；技能 1534001/1534002/1534003 永久效果由 PrimordialTonglingHelper.ApplySkillEffects 应用",
                drawPoolUp = "C80/225 仅接受目标池自身声明 specialCost 且高于当前 PoolId；1460 配置仅池4 轩辕氏 specialCost=[150906×1]，池2/3/5 拒绝「该祖灵无法使用召唤令提升。」"
            },
            clientContract = new
            {
                growth = "LevelTypeAttrSystem（PackageID.LevelTypeAttr=127）sendLevelUp→C127/2，postInit 解析 S127/1，sendPrimordiaAttrs→C127/80",
                tongling = "ZhouTianXingCC（733555）sendActivateSuit→C127/78，S127/79 激活列表；PrimordialTotemRedPoint.postTonglingRP 顺序红点",
                soul = "EquipTypeAttrSystem.sendChangeEquip(roleIdx,pos,uid,bag) C127/12；PrimordialWearPanel/FightSoulBag 使用 BagType.PrimordialSoul=20",
                draw = "PrimordialTotemSys（753308）initLogin→C80/223；PrimordialLotteryPanel/PrimordialLogWin；S80/224 全量暂存同步"
            },
            notImplemented = new[]
            {
                "祖灵问卜自动升降档：HelpInfoConfig[279] 描述每次问卜有概率进阶到下一档/未成功退回第一档，1460 Primordial 相关表无概率配置字段，未实现；poolId 仅由 C80/225 池4 提升",
                "池5 女娲氏无客户端合法入口：PrimordialLotteryItem 仅对声明 getSpecialCost() 的池显示召唤按钮，1460 配置仅池4 有 specialCost；池5 仅测试 fixture/未来自动进阶可进入"
            },
            onlineBasis = "本地 1460 decoded-config：PrimordialConfig[1..5]、LevelTemplate240..255、LevelTypeRandAttrConfig、EquipTypeSuitConfig/LevelConfig[128..132]、ItemConfig[150101..150608]、ItemDescConfig[581..588]、ItemRecycleConfig[4145/4146/4147/5151] 与主包客户端数据类；本轮未登录线上 9377 抓包",
            verification = new
            {
                round = 133,
                evidence = "analysis/9377/primordial-remainder-r133-verification-20261221.json",
                evidenceDir = "analysis/9377/primordial-remainder-r133-20261221/",
                covered = "静音无头两阶段（A 35/35、B 13/13）：8 件永恒魂印 150601..150608 逐件穿戴到 150101..150108 并核对 attrs/addAttr/effAttr 原始属性（187/188 各 +1200、280/281 各 +414,000,000）；240/2..5 顺序解封；图腾 2..5 共 32 槽穿满（累计 40 槽）；通灵 129/130/131/132 各 8 档共 32 档激活并核对逐档属性与技能 1534001/1534002/1534003；241..255 共 15 类型×8 分支各 0→1 升级 120 次逐次核对 cost1 扣费；升阶 242/245/248/251/254 的 C127/80 各 8 分支点亮 1 条随机属性且权重>0；重登验证 40 槽/32 档/等级/随机属性持久化；夹具注入满级后 241/244/247/250/253=1000、242/245/248/251/254=10、243/246/249/252/255=3 共 15 项满级升级全部拒绝「该成长已达当前配置上限。」且资源/等级/属性不变；非法分支 250/9 与消耗方式 246/1 cost2 拒绝",
                remaining = "祖灵问卜自动升降档无概率配置字段（HelpInfoConfig[279]）；池5 女娲氏无客户端合法召唤入口；五图腾 40 槽未长期承载不同魂印组合/随机大样本；未做真实鼠标坐标点击面板与原生截图 UI 断言（仅 openWin 冒烟+原生协议）"
            }
        };
    }

    /// <summary>读取指定回收类别下的 bagType=20 魂印编号。</summary>
    private static int[] SoulItemIds(JsonElement itemConfig, int recycleId)
    {
        var ids = new List<int>();
        foreach (JsonProperty pair in itemConfig.EnumerateObject())
        {
            if (pair.Value.ValueKind != JsonValueKind.Object || Int(pair.Value, "bagType", 0) != 20 ||
                Int(pair.Value, "recycle", 0) != recycleId)
                continue;
            if (int.TryParse(pair.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int id))
                ids.Add(id);
        }
        ids.Sort();
        return ids.ToArray();
    }

    /// <summary>读取 JSON 整数属性，缺失时返回默认值。</summary>
    private static int Int(JsonElement row, string name, int fallback)
    {
        if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty(name, out JsonElement value))
            return fallback;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) ? number : fallback;
    }

    /// <summary>读取 JSON 字符串属性，缺失时返回默认值。</summary>
    private static string Text(JsonElement row, string name, string fallback) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() ?? fallback : fallback;

    /// <summary>读取整数数组属性；缺失或非数组返回空数组。</summary>
    private static int[] Ints(JsonElement row, string name)
    {
        if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty(name, out JsonElement value) ||
            value.ValueKind != JsonValueKind.Array)
            return [];
        return value.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Number)
            .Select(item => item.GetInt32()).ToArray();
    }

    /// <summary>生成固定文化配置键。</summary>
    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);
}
