using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>族 89 兽祖神试（ShouZuShenShi）只读诊断：5 池 60 祭坛、89 族 type70 章节门槛、生肖刻印 12 槽替代材料组。</summary>
internal static class BeastTrialStatusHelper
{
    /// <summary>返回配置驱动的只读诊断对象；不读取角色存档、不写任何状态。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>可 JSON 序列化的诊断对象。</returns>
    public static object Status(GameConfig config)
    {
        JsonElement systemConfig = config.Table("OpenSystemConfig");
        JsonElement poolConfig = config.Table("BeastTrialPoolConfig");
        JsonElement trialConfig = config.Table("BeastTrialConfig");
        JsonElement composeCost = config.Table("ItemComposeCostConfig");
        JsonElement engravingBase = config.Table("EquipEngravingBaseConfig");
        JsonElement itemConfig = config.Table("ItemConfig");
        JsonElement moneyConfig = config.Table("MoneyConfig");

        JsonElement system = systemConfig.TryGetProperty("1068", out JsonElement sys) && sys.ValueKind == JsonValueKind.Object
            ? sys : default;

        // 兽祖神试 5 池：解锁条件、12 祭坛顺序配置、消耗与奖励（图腾项 isTotem=1 → totemItemId×1）。
        var pools = new List<object>();
        for (int pool = 1; pool <= BeastTrialHelper.PoolCount; pool++)
        {
            string poolKey = pool.ToString(CultureInfo.InvariantCulture);
            JsonElement poolRow = poolConfig.TryGetProperty(poolKey, out JsonElement configuredPool) &&
                                  configuredPool.ValueKind == JsonValueKind.Object
                ? configuredPool
                : default;
            var entries = new List<object>();
            int totemCount = 0;
            if (trialConfig.TryGetProperty(poolKey, out JsonElement rows) && rows.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty entry in rows.EnumerateObject()
                             .OrderBy(pair => int.TryParse(pair.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : 0))
                {
                    JsonElement row = entry.Value;
                    int index = Int(row, "index",
                        int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) ? parsed : 0);
                    int isTotem = Int(row, "isTotem", 0);
                    if (isTotem == 1) totemCount++;
                    entries.Add(new
                    {
                        index,
                        isTotem = isTotem == 1,
                        totemItemId = isTotem == 1 ? Int(row, "totemItemId", 0) : 0,
                        costs = row.TryGetProperty("costs", out JsonElement costs) ? (object)costs : null,
                        rewards = row.TryGetProperty("rewards", out JsonElement rewards) ? (object)rewards : null
                    });
                }
            }
            pools.Add(new
            {
                pool,
                poolId = Int(poolRow, "pool", pool),
                equipLimit = poolRow.ValueKind == JsonValueKind.Object && poolRow.TryGetProperty("equipLimit", out JsonElement equipLimit)
                    ? (object)equipLimit : null,
                engravingLimit = poolRow.ValueKind == JsonValueKind.Object && poolRow.TryGetProperty("engravingLimit", out JsonElement engravingLimit)
                    ? (object)engravingLimit : null,
                unlockDesc = poolRow.ValueKind == JsonValueKind.Object ? Text(poolRow, "unlockDes", "") : "",
                entryCount = entries.Count,
                totemCount,
                entries
            });
        }

        // 族 89 神相觉醒：ItemComposeCostConfig[89][1][1..12]，cond 含 type18(槽位品阶) 与 type70(兽祖神试章节)。
        var composeRows = new List<object>();
        var chapterGates = new List<object>();
        if (composeCost.TryGetProperty("89", out JsonElement family) && family.ValueKind == JsonValueKind.Object &&
            family.TryGetProperty("1", out JsonElement recipes) && recipes.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty recipe in recipes.EnumerateObject()
                         .OrderBy(pair => int.TryParse(pair.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : 0))
            {
                JsonElement row = recipe.Value;
                int index = Int(row, "index",
                    int.TryParse(recipe.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) ? parsed : 0);
                int slotId = 0, slotRank = 0, chapterGate = 0;
                ReadCond(row, out slotId, out slotRank, out chapterGate);
                if (chapterGate > 0)
                    chapterGates.Add(new { index, slotId, slotRank, chapterGate });
                composeRows.Add(new
                {
                    index,
                    thirdTab = Text(row, "thirdTab", ""),
                    levelLimit = Int(row, "levelLimit", 0),
                    day = Int(row, "day", 0),
                    baseRate = Int(row, "baseRate", 0),
                    failRate = Int(row, "failRate", 0),
                    isWear = Int(row, "isWear", 0),
                    costItem = row.TryGetProperty("costItem", out JsonElement costItem) ? (object)costItem : null,
                    failCost = row.TryGetProperty("failCost", out JsonElement failCost) ? (object)failCost : null,
                    giveItem = row.TryGetProperty("giveItem", out JsonElement giveItem) ? (object)giveItem : null,
                    slotId,
                    slotRank,
                    chapterGate
                });
            }
        }

        // 生肖刻印槽 135..146：原成本与 supplement 替代材料组（索引0=count 1 组 [280401,320801]；索引1=count 160 组 [616001]）。
        var engravingSlots = new List<object>();
        bool allConsistent = true;
        foreach (int position in Enumerable.Range(135, 12))
        {
            string key = position.ToString(CultureInfo.InvariantCulture);
            if (!engravingBase.TryGetProperty(key, out JsonElement row) || row.ValueKind != JsonValueKind.Object)
            {
                allConsistent = false;
                engravingSlots.Add(new { position, configured = false });
                continue;
            }
            JsonElement cost = row.TryGetProperty("cost", out JsonElement configuredCost) ? configuredCost : default;
            int originalItemId = cost.ValueKind == JsonValueKind.Array && cost.GetArrayLength() > 0 &&
                                 cost[0].TryGetProperty("id", out JsonElement originalId) && originalId.TryGetInt32(out int parsedId)
                ? parsedId : 0;
            var groups = new List<object>();
            var signatures = new List<string>();
            if (row.TryGetProperty("supplement", out JsonElement supplement) && supplement.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty original in supplement.EnumerateObject())
                {
                    if (original.Value.ValueKind != JsonValueKind.Object) continue;
                    foreach (JsonProperty group in original.Value.EnumerateObject())
                    {
                        int[] ids = group.Value.ValueKind == JsonValueKind.Array
                            ? group.Value.EnumerateArray().Where(value => value.TryGetInt32(out _)).Select(value => value.GetInt32()).ToArray()
                            : Array.Empty<int>();
                        int count = int.TryParse(group.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int parsedCount) ? parsedCount : 0;
                        groups.Add(new { countKey = group.Name, count, itemIds = ids });
                        signatures.Add($"{group.Name}:{string.Join(",", ids)}");
                    }
                }
            }
            string signature = string.Join("|", signatures);
            bool consistent = originalItemId == 400101 + (position - 135) &&
                              groups.Count == 2 &&
                              signature == "1:280401,320801|160:616001";
            if (!consistent) allConsistent = false;
            engravingSlots.Add(new
            {
                position,
                configured = true,
                grpId = Int(row, "grpId", 0),
                levelLimit = Int(row, "levelLimit", 0),
                cost = cost.ValueKind == JsonValueKind.Array ? (object)cost : null,
                originalItemId,
                supplementGroups = groups,
                supplementSignature = signature,
                consistent
            });
        }

        int[] choiceZeroIds = ReadSupplementIds(engravingBase, "135", 0, [280401, 320801]);
        int[] choiceOneIds = ReadSupplementIds(engravingBase, "135", 1, [616001]);

        return new
        {
            schemaVersion = 1,
            implemented = true,
            systemId = BeastTrialHelper.SystemId,
            systemName = Text(system, "funName", "生肖神相觉醒"),
            familyId = 89,
            poolCount = BeastTrialHelper.PoolCount,
            positionsPerPool = BeastTrialHelper.PositionsPerPool,
            allCompletedChapter = BeastTrialHelper.AllCompletedChapter,
            chapterRule = "beast-trial:chapter 缺省 1；当前池 12 个祭坛顺序全部开启后推进到下一池，5 池完成（6）后全部开启请求被拒「兽祖神试已全部完成。」",
            systemGate = new
            {
                id = 1068,
                funName = Text(system, "funName", ""),
                openlevel = Int(system, "openlevel", 0),
                openday = Int(system, "openday", 0),
                openzs = Int(system, "openzs", 0),
                propLimitInfo = system.ValueKind == JsonValueKind.Object && system.TryGetProperty("propLimitInfo", out JsonElement limits)
                    ? (object)limits : null,
                chapterIds = system.ValueKind == JsonValueKind.Object && system.TryGetProperty("chapterIds", out JsonElement chapters)
                    ? (object)chapters : null,
                engravingSystems = new[] { 700, 714 },
                mapEnterCondType = new
                {
                    type = 70,
                    name = "ShouZuShenShi",
                    field = "ShouZuShenShiSys.curChapterId",
                    rule = "curChapterId >= cond.value（族89 index3..12 依次要求章节 2..6）"
                }
            },
            protocols = new
            {
                draw = "C80/196 c2sBeastTrialDraw{pos} → S80/196 s2cBeastTrialInfo{curChapterId=1, drawIndex=2[{key:pool, value:[{key:pos, value:index}]}]} + S80/197 s2cBeastTrialDrawResult{curPool=1, drawIndex=2[{key:pos, value:index}]}",
                engravingRoll = "C4/114 c2sEquipEngraving{pos, supplement[]} → S4/114 s2cEquipEngravingInfo",
                engravingReplace = "C4/115 c2sEquipEngravingReplace{pos} → S4/114",
                engravingCancel = "C4/116 cEquipEngravingCancel{} → S4/114",
                autoRecycle = "C3/9 RecycleCC（bag8，特权7 autoRecycle 达阈值自动回收兽祖神试消耗品 → 元宝）"
            },
            pools,
            family89 = new
            {
                familyId = 89,
                recipeGroup = "ItemComposeCostConfig[89][1]",
                count = composeRows.Count,
                slotRange = new[] { 135, 146 },
                chapterGateCount = chapterGates.Count,
                chapterGates,
                recipes = composeRows
            },
            engraving = new
            {
                slotRange = new[] { 135, 146 },
                slotCount = engravingSlots.Count,
                allSlotsConsistent = allConsistent,
                slots = engravingSlots,
                choiceIndex = new object[]
                {
                    new
                    {
                        index = 0,
                        countKey = "1",
                        count = 1,
                        itemIds = choiceZeroIds.Select(id => new
                        {
                            id,
                            name = ItemName(itemConfig, id),
                            isMoney = moneyConfig.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out _)
                        }).ToArray()
                    },
                    new
                    {
                        index = 1,
                        countKey = "160",
                        count = 160,
                        itemIds = choiceOneIds.Select(id => new
                        {
                            id,
                            name = ItemName(itemConfig, id),
                            isMoney = moneyConfig.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out _)
                        }).ToArray()
                    }
                },
                selectionRule = "EquipEngravingCC.calcSupplementCost：原成本库存足够时优先原成本；否则按 supplement[s.id] 组成员顺序，从 supplementIndex 选中的组（0=第一组 count 1 → 280401 后 320801；1=第二组 count 160 → 616001×160）中取第一个库存足够的 id；服务端按同一配置校验所选 (type,id,count) 并扣费",
                originalCostPriority = true
            },
            rules = new
            {
                chapter = "Chapters 1..6；每池 12 祭坛位置 1..12 不重复，抽中索引按 1..12 顺序固定（不随机），当前章节为 chapter，已完成池必须 12 条记录，未来池不得有记录",
                poolUnlock = "每池解锁要求 BeastTrialPoolConfig[pool].equipLimit 槽位已穿戴 itemRank>=5，且 EquipEngravingBaseConfig 已继承生肖刻印 showPre（zodiac）>=8000/9000",
                drawCostReward = "每次消耗 BeastTrialConfig[pool][index].costs（21401..21405×12，bag8 乾坤袋）；isTotem=1 发 totemItemId×1，否则发 rewards；全部成功后写入 beast-trial:pool:{pool}:pos:{pos}=index 并在第 12 次推进章节",
                supplement = "12 槽 135..146 原成本 400101..400112×1 + 灵符(type0 id33)×1000000；supplement 两组：count 1 → [280401,320801]，count 160 → [616001]；服务端拒绝非配置替代 (id,count,type) 与未知字段/UID",
                inherit = "4/114 仅保存待继承 rand 索引并扣费；4/115 继承为正式 perfect/attr/skill 并汇总 zodiac/属性/技能；4/116 清空全部待继承、不返还已扣成本"
            },
            clientContract = new
            {
                entry = "ShouZuShenShiSys（SmallFunc80，regPb 196/197）；ShouZuShenShiWin / ShouZuShenShiResultWin；系统 1068 由 ZodiacShenXiangAwakeningPanel canShow 与兽祖神试共用",
                engraving = "EquipEngravingCC（PackageID.Equip=4）sendRandInfo(pos,cost)→C4/114、sendSetInfo(pos)→C4/115、sendClearInfo()→C4/116；calcSupplementCost/supplementIndex",
                family89 = "ZodiacAwakeBasePanel.updateList 读取 ItemComposeCostConfig[89][1]；type70 由 FuncEnterCC/MapEnterCondData 读取 ShouZuShenShiSys.curChapterId",
                recycle = "RecycleCC.postAutoRecycleStatus(3/10)；isAutoRecycle 需特权7(type3=1,type6=1) 且 bag8 剩余格<=76 时自动提交 C3/9"
            },
            knownLimitations = new[]
            {
                "真实鼠标坐标点击祭坛/结果窗/Canvas 降级确认弹窗按钮未自动化（使用原生客户端方法与 openWin 冒烟+截图）",
                "在线连续跨零点刷新未单独实测；本轮以次日时间 override 重登验证章节/刻印/资源持久化"
            },
            onlineBasis = "本地 1460 decoded-config：OpenSystemConfig[1068/700/714]、BeastTrialPoolConfig[1..5]、BeastTrialConfig[1..5][1..12]、ItemComposeCostConfig[89][1][1..12]、EquipEngravingBaseConfig[135..146]、ItemConfig[21401..21422/280401/320801/616001]、MoneyConfig[33] 与客户端主包 ShouZuShenShiSys/EquipEngravingCC/RecycleCC 消费逻辑；本轮未登录线上 9377 抓包",
            verification = new
            {
                round = 134,
                evidence = "analysis/9377/beast-trial-closeout-r134-verification-20261221.json",
                evidenceDir = "analysis/9377/beast-trial-closeout-r134-20261221/"
            }
        };
    }

    private static void ReadCond(JsonElement row, out int slotId, out int slotRank, out int chapterGate)
    {
        slotId = 0;
        slotRank = 0;
        chapterGate = 0;
        if (!row.TryGetProperty("cond", out JsonElement groups) || groups.ValueKind != JsonValueKind.Array)
            return;
        foreach (JsonElement group in groups.EnumerateArray())
        {
            if (group.ValueKind != JsonValueKind.Array) continue;
            foreach (JsonElement cond in group.EnumerateArray())
            {
                if (cond.ValueKind != JsonValueKind.Object) continue;
                int type = Int(cond, "type", 0);
                if (type == 18)
                {
                    slotId = Int(cond, "id", 0);
                    slotRank = Int(cond, "value", 0);
                }
                else if (type == 70)
                {
                    chapterGate = Int(cond, "value", 0);
                }
            }
        }
    }

    private static int[] ReadSupplementIds(JsonElement engravingBase, string position, int groupIndex, int[] fallback)
    {
        if (!engravingBase.TryGetProperty(position, out JsonElement row) ||
            !row.TryGetProperty("supplement", out JsonElement supplement) ||
            supplement.ValueKind != JsonValueKind.Object)
            return fallback;
        foreach (JsonProperty original in supplement.EnumerateObject())
        {
            if (original.Value.ValueKind != JsonValueKind.Object) continue;
            int index = 0;
            foreach (JsonProperty group in original.Value.EnumerateObject())
            {
                if (index++ != groupIndex || group.Value.ValueKind != JsonValueKind.Array) continue;
                int[] ids = group.Value.EnumerateArray().Where(value => value.TryGetInt32(out _))
                    .Select(value => value.GetInt32()).ToArray();
                if (ids.Length > 0) return ids;
            }
        }
        return fallback;
    }

    private static string ItemName(JsonElement itemConfig, int itemId)
    {
        string key = itemId.ToString(CultureInfo.InvariantCulture);
        return itemConfig.TryGetProperty(key, out JsonElement item) ? Text(item, "name", "") : "";
    }

    private static int Int(JsonElement row, string field, int fallback) => row.ValueKind == JsonValueKind.Object &&
        row.TryGetProperty(field, out JsonElement value) && value.TryGetInt32(out int number) ? number : fallback;

    private static string Text(JsonElement row, string field, string fallback) => row.ValueKind == JsonValueKind.Object &&
        row.TryGetProperty(field, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? fallback : fallback;
}
