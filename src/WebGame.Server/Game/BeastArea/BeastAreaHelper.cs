using System.Globalization;
using System.Text.Json;
using WebGame.Server.BeastAreaProtocol;

namespace WebGame.Server;

/// <summary>
/// 948 魂兽领域（PackageID.BeastArea=55）服务端事实（r221 基础；r222 第二批；r223 回收；r224 领域属性/技能）：
/// 专用容器 BagType.BeastArea=15、26 领域 × 7 部位槽位 1090..1271；
/// C55/1 战位解锁、C55/2 战位升级（BeastAreaLvConfig）、C55/3 战位突破（BeastAreaBreakthroughConfig selectCost 材料）、
/// C55/5 上阵领域（coreEquipId 位于 corePos 槽即 isActive；7 件全套才校验 belongJob，不符时客户端 showComWarn(beastArea4)
/// 确认后仍可上阵，仅属性生效、领域效果无法生效）、
/// C55/6 幻化领域/技能选择（EnProp.beastArea=190 / EnProp.areaSkill=191；技能取 BeastAreaAttrConfig[area][bLv].skill）；
/// r224：已上阵领域的 BeastAreaAttrConfig[area][<=bLv].attr 作为常驻属性进入面板；客户端 C2/1 固定发送 initSkill=140001000，
/// 服务端映射为当前可生效领域技能（150xxxxx，8 秒展开 Buff 与常驻属性同量 → 领域展开期间加成翻倍）；
/// 登录 S55/1 快照；战位等级与突破 attr 进入常驻角色面板（RoleAttrHelper）。
/// r225：C55/7 求助接入（c2sNoticeItems：校验领域核心/专属装备与对应槽位未穿戴、BeastAreaBaseConfig.helpCd 冷却，
/// 以客户端 ChatLinkEnum.Item_Tips=0 的 |E:0,itemId&T:itemName| 富文本链接向世界频道 S30/1 广播）。
/// 依据本地 1460 decoded-config 与同版本主包 910801 BeastAreaCC / 612880 BeastAreaWarPosData / 392804 BeastAreaData /
/// 11xxxx AiUtil.tryCastSkill / postSkillResult（initSkill→EnProp.areaSkill）/ mod-425935.js PB 字段。
/// 未接入：S55/5 他人查看（0/16 OtherPlayerData.beastAreaData 查看玩家协议整体未实现）、C55/4 未见调用。
/// </summary>
internal static class BeastAreaHelper
{
    /// <summary>PackageID.BeastArea=55（客户端 BeastAreaCC.sysId=55）。</summary>
    internal const byte PackageId = 55;
    /// <summary>OpenSystemConfig[948] 魂兽领域（openlevel=1/openday=10）。</summary>
    internal const int SystemId = 948;
    /// <summary>客户端 BagType.BeastArea=15（BagCapacityConfig[15].baseSize=1000）。</summary>
    internal const int BagType = 15;
    /// <summary>26 个领域各自 7 个装备槽位，覆盖 1090..1271（BeastAreaConfig[1..26].equipPosArr）。</summary>
    internal const int FirstEquipPos = 1090;
    internal const int EquipPosCount = 182;
    internal const int MaxWarPos = 26;
    /// <summary>EnProp.beastArea=190：当前幻化领域编号（主包 BeastAreaPanel.updateHuanhuaBtn 读取）。</summary>
    internal const int DisplayAreaProp = 190;
    /// <summary>EnProp.areaSkill=191：当前选中领域技能编号（主包 getCurAreaSkill 读取）。</summary>
    internal const int AreaSkillProp = 191;
    /// <summary>r225 C55/7 求助冷却 Unix 秒（角色 Counters）。</summary>
    internal const string HelpAtKey = "beast-area:help-at";
    /// <summary>r225 仅测试环境变量：覆盖 BeastAreaBaseConfig.helpCd 秒数（正式不设置）。</summary>
    internal const string HelpCooldownEnv = "WEBGAME_BEASTAREA_HELP_CD";

    /// <summary>判断槽位是否属于魂兽领域装备槽（1090..1271）。</summary>
    internal static bool IsEquipSlot(int position) => position is >= FirstEquipPos and < FirstEquipPos + EquipPosCount;

    /// <summary>判断物品是否为 useType=87 魂兽/兽骨装备（ItemConfig bagType=15）。</summary>
    /// <param name="config">固定客户端配置。</param><param name="itemId">物品配置编号。</param>
    /// <returns>配置为兽魂专用容器且 useType=87 时为真。</returns>
    internal static bool IsEquipItem(GameConfig config, int itemId) =>
        config.Table("ItemConfig").TryGetProperty(itemId.ToString(CultureInfo.InvariantCulture), out JsonElement entry) &&
        entry.TryGetProperty("bagType", out JsonElement bag) && bag.ValueKind == JsonValueKind.Number &&
        bag.GetInt32() == BagType &&
        entry.TryGetProperty("useType", out JsonElement use) && use.ValueKind == JsonValueKind.Number &&
        use.GetInt32() == 87;

    /// <summary>948 系统是否已对本角色开放（GameplaySystemHelper.Refresh 按 OpenSystemConfig[948] 计算）。</summary>
    internal static bool IsOpen(RoleInfo role) => role.Game.OpenSystems.Contains(SystemId);

    /// <summary>登录 S55/1 s2cBeastAreaData：按已解锁战位生成；已上阵领域进入 beastArea 列表（isWar=true）。</summary>
    internal static s2cBeastAreaData Snapshot(RoleInfo role)
    {
        s2cBeastAreaData data = new();
        foreach (KeyValuePair<int, BeastAreaWarPosInfo> pair in role.Game.BeastArea.WarPos.OrderBy(pair => pair.Key))
        {
            data.WarPos.Add(new beastAreaWarPosProto
            {
                Pos = pair.Key, Lv = pair.Value.Lv, BLv = pair.Value.BLv, Id = pair.Value.AreaId
            });
            if (pair.Value.AreaId > 0)
                data.BeastArea.Add(new beastAreaInfoProto { Id = pair.Value.AreaId, IsWar = true });
        }
        return data;
    }

    /// <summary>C55/1 战位解锁：校验系统开放/区间/已解锁/前置战位/prePos/cond 并按 cost 扣费后保存解锁。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定客户端配置。</param><param name="warPos">请求战位 1..26。</param>
    /// <returns>解锁后的战位状态。</returns>
    /// <exception cref="GameplayException">配置、开放、条件、前置或资源不足；调用方丢弃候选。</exception>
    internal static BeastAreaWarPosInfo OpenWarPos(RoleInfo role, GameConfig config, int warPos)
    {
        if (warPos < 1 || warPos > MaxWarPos)
            throw new GameplayException("战位编号无效。");
        if (!IsOpen(role))
            throw new GameplayException("魂兽领域尚未开放。");
        if (!config.Table("BeastAreaWarConfig").TryGetProperty(warPos.ToString(CultureInfo.InvariantCulture),
                out JsonElement entry) || entry.ValueKind != JsonValueKind.Object)
            throw new GameplayException("战位配置不存在。");
        if (role.Game.BeastArea.WarPos.ContainsKey(warPos))
            throw new GameplayException("该战位已解锁。");
        if (entry.TryGetProperty("prePos", out JsonElement pre) && pre.ValueKind == JsonValueKind.Number &&
            pre.GetInt32() > 0 && !role.Game.BeastArea.WarPos.ContainsKey(pre.GetInt32()))
            throw new GameplayException($"需先解锁前置战位{pre.GetInt32()}。");
        if (entry.TryGetProperty("cond", out JsonElement cond) && cond.ValueKind != JsonValueKind.Null &&
            cond.ValueKind != JsonValueKind.Undefined && !GameplayConditionHelper.Satisfied(role, config, cond))
        {
            string desc = entry.TryGetProperty("condDesc", out JsonElement d) && d.ValueKind == JsonValueKind.String
                ? (d.GetString() ?? "").Replace("\n", "") : "";
            throw new GameplayException(string.IsNullOrWhiteSpace(desc)
                ? "尚未满足战位解锁条件。" : "尚未满足战位解锁条件：" + desc);
        }
        if (entry.TryGetProperty("cost", out JsonElement cost) && cost.ValueKind == JsonValueKind.Array &&
            cost.GetArrayLength() > 0)
            RewardHelper.Consume(role, config, RewardHelper.Read(cost));
        BeastAreaWarPosInfo state = new() { Pos = warPos };
        role.Game.BeastArea.WarPos[warPos] = state;
        return state;
    }

    /// <summary>C55/5 上阵：校验战位已解锁、领域配置与激活（核心装备在 corePos 槽）、未在其他战位上阵，
    /// 全套时校验 belongJob；替换目标战位原有领域并返回旧领域供 S55/4 解除。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="warPos">战位 1..26。</param><param name="areaId">领域 1..26。</param>
    /// <returns>原上阵领域编号（无则 0）与新领域编号。</returns>
    internal static (int OldAreaId, int NewAreaId) Deploy(RoleInfo role, GameConfig config, int warPos, int areaId)
    {
        if (!IsOpen(role))
            throw new GameplayException("魂兽领域尚未开放。");
        if (warPos < 1 || warPos > MaxWarPos)
            throw new GameplayException("战位编号无效。");
        if (!role.Game.BeastArea.WarPos.TryGetValue(warPos, out BeastAreaWarPosInfo? state))
            throw new GameplayException("该战位未解锁。");
        if (areaId < 1 || areaId > MaxWarPos || !TryArea(config, areaId, out JsonElement area))
            throw new GameplayException("魂兽领域配置不存在。");
        if (!IsActive(role, config, areaId))
            throw new GameplayException("魂兽领域尚未激活，需先穿戴该领域的核心兽魂装备。");
        foreach (KeyValuePair<int, BeastAreaWarPosInfo> pair in role.Game.BeastArea.WarPos)
            if (pair.Key != warPos && pair.Value.AreaId == areaId)
                throw new GameplayException("该魂兽领域已在其他战位上阵。");
        if (state.AreaId == areaId)
            throw new GameplayException("该魂兽领域已在当前战位上阵。");
        // r224：对齐客户端 checkDeploy——7 件全套且 belongJob 不符时先 showComWarn(beastArea4) 再发 C55/5，
        // 上阵本身允许；该领域仅属性生效、领域效果无法生效（由 AreaJobAllowed/EffectiveAreaSkill 控制幻化与技能）。
        int oldArea = state.AreaId;
        state.AreaId = areaId;
        return (oldArea, areaId);
    }

    /// <summary>r224 领域效果是否可用：仅 7 件全套且 belongJob 非 0 时校验当前职业；非全套/全职业返回真。
    /// 对应客户端 beastArea4「当前魂兽领域仅属性可生效，领域效果无法生效」确认分支。</summary>
    /// <param name="role">角色快照。</param><param name="config">固定客户端配置。</param><param name="areaId">领域 1..26。</param>
    /// <returns>职业允许或无需校验时为真。</returns>
    internal static bool AreaJobAllowed(RoleInfo role, GameConfig config, int areaId)
    {
        if (!TryArea(config, areaId, out JsonElement area) || !IsAllExclusive(role, config, areaId))
            return true;
        int belong = area.TryGetProperty("belongJob", out JsonElement belongElement) &&
                     belongElement.ValueKind == JsonValueKind.Number ? belongElement.GetInt32() : 0;
        return belong == 0 || belong == role.Job;
    }

    /// <summary>C55/2 战位升级：要求已解锁且已上阵；当前 lv 档存在且 lv+1 档存在，扣除目标档 cost 后 lv+1。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定客户端配置。</param><param name="warPos">战位 1..26。</param>
    /// <returns>升级后的战位状态。</returns>
    internal static BeastAreaWarPosInfo Upgrade(RoleInfo role, GameConfig config, int warPos)
    {
        if (!IsOpen(role))
            throw new GameplayException("魂兽领域尚未开放。");
        if (warPos < 1 || warPos > MaxWarPos)
            throw new GameplayException("战位编号无效。");
        if (!role.Game.BeastArea.WarPos.TryGetValue(warPos, out BeastAreaWarPosInfo? state))
            throw new GameplayException("该战位未解锁。");
        if (state.AreaId <= 0)
            throw new GameplayException("上阵魂兽后才可升级领域。");
        if (!TryEntry(config, "BeastAreaLvConfig", warPos, out JsonElement levels) ||
            !levels.TryGetProperty(state.Lv.ToString(CultureInfo.InvariantCulture), out JsonElement current) ||
            current.ValueKind != JsonValueKind.Object)
            throw new GameplayException("该战位不可升级。");
        if (!levels.TryGetProperty((state.Lv + 1).ToString(CultureInfo.InvariantCulture), out JsonElement next) ||
            next.ValueKind != JsonValueKind.Object)
            throw new GameplayException("该战位已满级。");
        if (next.TryGetProperty("cost", out JsonElement cost) && cost.ValueKind == JsonValueKind.Array &&
            cost.GetArrayLength() > 0)
            RewardHelper.Consume(role, config, RewardHelper.Read(cost));
        state.Lv += 1;
        return state;
    }

    /// <summary>C55/3 战位突破：要求已解锁且已上阵；按 BeastAreaBreakthroughConfig[warPos][bLv+1] 扣除 cost 与
    /// selectCost 指定数量/部位/品质（LimitBoolean）的 BagType=15 兽魂装备实例，bLv+1。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="warPos">战位 1..26（配置 4..26 有突破档）。</param><param name="uids">客户端提交的材料装备 uid 列表。</param>
    /// <returns>突破后的战位状态。</returns>
    internal static BeastAreaWarPosInfo Breakthrough(RoleInfo role, GameConfig config, int warPos,
        IReadOnlyList<double> uids)
    {
        if (!IsOpen(role))
            throw new GameplayException("魂兽领域尚未开放。");
        if (warPos < 1 || warPos > MaxWarPos)
            throw new GameplayException("战位编号无效。");
        if (!role.Game.BeastArea.WarPos.TryGetValue(warPos, out BeastAreaWarPosInfo? state))
            throw new GameplayException("该战位未解锁。");
        if (state.AreaId <= 0)
            throw new GameplayException("上阵魂兽后才可突破领域。");
        if (!TryEntry(config, "BeastAreaBreakthroughConfig", warPos, out JsonElement levels) ||
            !levels.TryGetProperty(state.BLv.ToString(CultureInfo.InvariantCulture), out JsonElement current) ||
            current.ValueKind != JsonValueKind.Object)
            throw new GameplayException("该战位不可突破。");
        if (!levels.TryGetProperty((state.BLv + 1).ToString(CultureInfo.InvariantCulture), out JsonElement next) ||
            next.ValueKind != JsonValueKind.Object)
            throw new GameplayException("该战位已满突破。");
        if (!next.TryGetProperty("selectCost", out JsonElement select) || select.ValueKind != JsonValueKind.Object)
            throw new GameplayException("突破材料配置不存在。");
        int needCount = select.TryGetProperty("cnt", out JsonElement cnt) && cnt.ValueKind == JsonValueKind.Number
            ? cnt.GetInt32() : 0;
        int needQuality = select.TryGetProperty("quality", out JsonElement quality) &&
                          quality.ValueKind == JsonValueKind.Number ? quality.GetInt32() : 0;
        string cmp = select.TryGetProperty("cmp", out JsonElement cmpElement) &&
                     cmpElement.ValueKind == JsonValueKind.String ? cmpElement.GetString() ?? ">=" : ">=";
        HashSet<int> allowedPos = [];
        if (select.TryGetProperty("pos", out JsonElement posArray) && posArray.ValueKind == JsonValueKind.Array)
            foreach (JsonElement value in posArray.EnumerateArray())
                if (value.ValueKind == JsonValueKind.Number)
                    allowedPos.Add(value.GetInt32());
        if (needCount <= 0 || allowedPos.Count == 0)
            throw new GameplayException("突破材料配置无效。");
        if (uids.Count != needCount)
            throw new GameplayException("突破材料数量不符。");
        List<long> checkedUids = [];
        foreach (double raw in uids)
        {
            if (!double.IsFinite(raw) || raw <= 0 || raw != Math.Truncate(raw) || raw > long.MaxValue)
                throw new GameplayException("突破材料编号无效。");
            long uid = (long)raw;
            if (checkedUids.Contains(uid))
                throw new GameplayException("突破材料重复。");
            checkedUids.Add(uid);
        }
        // 先按配置校验全部材料，确认部位（posItemType 索引+1）与品质（BeastAreaEquipAttrConfig.quality cmp quality）。
        int[] posItemTypes = config.Table("BeastAreaBaseConfig").TryGetProperty("posItemType", out JsonElement types) &&
                              types.ValueKind == JsonValueKind.Array
            ? types.EnumerateArray().Select(value => value.GetInt32()).ToArray() : [];
        foreach (long uid in checkedUids)
        {
            ItemInfo? item = role.Game.Items.FirstOrDefault(candidate => candidate.Uid == uid &&
                candidate.EquipSlot < 0 && candidate.BagType == BagType);
            if (item is null)
                throw new GameplayException("突破材料不在魂兽背包中。");
            JsonElement itemConfig = BagHelper.ItemConfig(config, item.ItemId);
            if (!itemConfig.TryGetProperty("descIndex", out JsonElement descIndexElement) ||
                descIndexElement.ValueKind != JsonValueKind.Number)
                throw new GameplayException("突破材料配置不存在。");
            string descKey = descIndexElement.GetInt32().ToString(CultureInfo.InvariantCulture);
            if (!config.Table("ItemDescConfig").TryGetProperty(descKey, out JsonElement desc) ||
                !desc.TryGetProperty("equipType", out JsonElement equipTypeElement) ||
                equipTypeElement.ValueKind != JsonValueKind.Number)
                throw new GameplayException("突破材料装备类型不存在。");
            int equipType = equipTypeElement.GetInt32();
            int typeIndex = Array.IndexOf(posItemTypes, equipType);
            if (typeIndex < 0 || !allowedPos.Contains(typeIndex + 1))
                throw new GameplayException("突破材料部位不符。");
            if (!TryEntry(config, "BeastAreaEquipAttrConfig", item.ItemId, out JsonElement equipAttr) ||
                !equipAttr.TryGetProperty("quality", out JsonElement matQuality) ||
                matQuality.ValueKind != JsonValueKind.Number)
                throw new GameplayException("突破材料品质配置不存在。");
            if (!LimitBoolean(cmp, matQuality.GetInt32(), needQuality))
                throw new GameplayException("突破材料品质不符。");
        }
        if (next.TryGetProperty("cost", out JsonElement cost) && cost.ValueKind == JsonValueKind.Array &&
            cost.GetArrayLength() > 0)
            RewardHelper.Consume(role, config, RewardHelper.Read(cost));
        foreach (long uid in checkedUids)
            BagHelper.Remove(role, uid, 1);
        state.BLv += 1;
        return state;
    }

    /// <summary>C55/6 选择幻化领域与领域技能：beastArea=0/skill=0 清空；beastArea 1..26 必须已激活（核心装备在槽）
    /// 且 skillId 等于按当前上阵战位 bLv 与职业算出的 SkillFor；保存后由 Appearance 下发 190/191。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="skillId">客户端提交技能编号。</param><param name="beastAreaId">幻化领域编号；0 表示非魂兽领域（仅清空）。</param>
    /// <returns>该领域当前应生效的技能编号。</returns>
    internal static int SelectArea(RoleInfo role, GameConfig config, int skillId, int beastAreaId)
    {
        if (!IsOpen(role))
            throw new GameplayException("魂兽领域尚未开放。");
        if (beastAreaId == 0)
        {
            if (skillId != 0)
                throw new GameplayException("非魂兽领域技能选择尚未接入。");
            role.Game.BeastArea.DisplayArea = 0;
            role.Game.BeastArea.DisplaySkill = 0;
            return 0;
        }
        if (beastAreaId < 1 || beastAreaId > MaxWarPos || !TryArea(config, beastAreaId, out _))
            throw new GameplayException("魂兽领域编号无效。");
        if (!IsActive(role, config, beastAreaId))
            throw new GameplayException("该魂兽领域尚未激活。");
        // r224：全套归属职业不符时仅属性生效，禁止选择/幻化其领域技能（客户端确认上阵后仍会尝试默认幻化，
        // 服务端拒绝后 EnProp 190/191 保持原有效领域）。
        if (!AreaJobAllowed(role, config, beastAreaId))
            throw new GameplayException("当前魂兽领域仅属性可生效，领域效果无法生效。");
        int expected = SkillFor(role, config, beastAreaId);
        if (expected <= 0)
            throw new GameplayException("该魂兽领域技能配置不存在。");
        if (skillId != expected)
            throw new GameplayException("所选技能与当前魂兽领域不一致。");
        role.Game.BeastArea.DisplayArea = beastAreaId;
        role.Game.BeastArea.DisplaySkill = skillId;
        return skillId;
    }

    /// <summary>当前展示领域与技能：优先手动 C55/6 选择（领域仍激活且技能匹配），否则与客户端
    /// onMyBeastAreaChange 一致在所有已上阵且 7 件全套的领域中取 quality 最高者（同品质先序遍历保留低编号），
    /// 技能按上阵战位 bLv 与职业计算；无全套已上阵领域时返回 (0,0)。</summary>
    /// <param name="role">角色快照。</param><param name="config">固定客户端配置。</param>
    /// <returns>EnProp 190 幻化领域与 191 领域技能。</returns>
    internal static (int Area, int Skill) DisplayState(RoleInfo role, GameConfig config)
    {
        if (!IsOpen(role))
            return (0, 0);
        int savedArea = role.Game.BeastArea.DisplayArea;
        if (savedArea > 0 && IsActive(role, config, savedArea) && AreaJobAllowed(role, config, savedArea))
        {
            int expected = SkillFor(role, config, savedArea);
            int savedSkill = role.Game.BeastArea.DisplaySkill;
            if (expected > 0)
                return (savedArea, savedSkill == expected ? savedSkill : expected);
        }
        int bestArea = 0, bestQuality = 0;
        foreach (BeastAreaWarPosInfo state in role.Game.BeastArea.WarPos.OrderBy(pair => pair.Key)
                     .Select(pair => pair.Value))
        {
            if (state.AreaId <= 0 || !IsAllExclusive(role, config, state.AreaId) ||
                !AreaJobAllowed(role, config, state.AreaId))
                continue;
            int quality = TryArea(config, state.AreaId, out JsonElement area) &&
                          area.TryGetProperty("quality", out JsonElement qualityElement) &&
                          qualityElement.ValueKind == JsonValueKind.Number ? qualityElement.GetInt32() : 0;
            if (bestArea == 0 || quality > bestQuality)
            {
                bestArea = state.AreaId;
                bestQuality = quality;
            }
        }
        return bestArea > 0 ? (bestArea, SkillFor(role, config, bestArea)) : (0, 0);
    }

    /// <summary>按客户端 BeastAreaCC.getSkill 计算领域当前技能：核心档取 BeastAreaAttrConfig[area] 中不超过 bLv
    /// 的最大档；belongJob 非0时按 100*job+subJob → 100*job+1 → 100*belongJob+1 → （无）取首个非空数组首项，
    /// 否则取 "0" 数组首项。</summary>
    /// <param name="role">角色快照。</param><param name="config">固定客户端配置。</param><param name="areaId">领域 1..26。</param>
    /// <returns>技能编号；配置缺失返回 0。</returns>
    internal static int SkillFor(RoleInfo role, GameConfig config, int areaId)
    {
        if (!TryArea(config, areaId, out JsonElement area) ||
            !TryEntry(config, "BeastAreaAttrConfig", areaId, out JsonElement tiers))
            return 0;
        int bLv = 0;
        foreach (BeastAreaWarPosInfo state in role.Game.BeastArea.WarPos.Values)
            if (state.AreaId == areaId)
                bLv = state.BLv;
        int tier = -1;
        foreach (JsonProperty property in tiers.EnumerateObject())
            if (int.TryParse(property.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int lv) &&
                lv <= bLv && lv > tier)
                tier = lv;
        if (tier < 0 || !tiers.TryGetProperty(tier.ToString(CultureInfo.InvariantCulture), out JsonElement tierConfig) ||
            !tierConfig.TryGetProperty("skill", out JsonElement skills) || skills.ValueKind != JsonValueKind.Object)
            return 0;
        int belong = area.TryGetProperty("belongJob", out JsonElement belongElement) &&
                     belongElement.ValueKind == JsonValueKind.Number ? belongElement.GetInt32() : 0;
        if (belong > 0)
        {
            foreach (int key in new[] { 100 * role.Job + role.Game.SubJob, 100 * role.Job + 1, 100 * belong + 1 })
                if (skills.TryGetProperty(key.ToString(CultureInfo.InvariantCulture), out JsonElement list) &&
                    list.ValueKind == JsonValueKind.Array && list.GetArrayLength() > 0)
                    return list[0].GetInt32();
            return 0;
        }
        if (skills.TryGetProperty("0", out JsonElement zero) && zero.ValueKind == JsonValueKind.Array &&
            zero.GetArrayLength() > 0)
            return zero[0].GetInt32();
        return 0;
    }

    /// <summary>r224 判断请求技能是否为客户端领域技能按钮固定的 initSkill（BeastAreaBaseConfig.initSkill，
    /// 本地 1460=140001000）；客户端 postSkillResult 收到该编号时替换为 EnProp.areaSkill 展示。</summary>
    /// <param name="config">固定客户端配置。</param><param name="skill">请求技能编号。</param><returns>等于配置 initSkill 时为真。</returns>
    internal static bool IsInitAreaSkill(GameConfig config, int skill)
    {
        int init = InitSkillId(config);
        return init > 0 && skill == init;
    }

    /// <summary>r224 领域技能编号必须列入 SkillsConfig[initSkill].otherSkills（客户端 isBeastAreaSkill/AiUtil 同条件）。</summary>
    /// <param name="config">固定客户端配置。</param><param name="skill">待判定技能编号。</param>
    /// <returns>属于配置列出的领域技能时为真。</returns>
    internal static bool IsAreaSkillId(GameConfig config, int skill)
    {
        int init = InitSkillId(config);
        return init > 0 && skill > 0 && skill != init &&
               config.Table("SkillsConfig").TryGetProperty(init.ToString(CultureInfo.InvariantCulture),
                   out JsonElement root) &&
               root.TryGetProperty("otherSkills", out JsonElement list) && list.ValueKind == JsonValueKind.Array &&
               list.EnumerateArray().Any(item => item.ValueKind == JsonValueKind.Number && item.GetInt32() == skill);
    }

    /// <summary>r224 当前可实际释放的领域技能：EnProp 幻化技能有效且属于 otherSkills，该领域在当前战位已上阵、
    /// 7 件全套、归属职业允许（AreaJobAllowed）；否则返回 0。对齐客户端 isShowAreaSkillBtn（存在已上阵全套领域）
    /// 与 AiUtil.tryCastSkill（无 getCurAreaSkill 时禁止释放 initSkill）。</summary>
    /// <param name="role">角色快照。</param><param name="config">固定客户端配置。</param><returns>可释放领域技能编号或 0。</returns>
    internal static int EffectiveAreaSkill(RoleInfo role, GameConfig config)
    {
        if (!IsOpen(role))
            return 0;
        (int areaId, int skill) = DisplayState(role, config);
        if (areaId <= 0 || skill <= 0 || !IsAreaSkillId(config, skill))
            return 0;
        if (!AreaJobAllowed(role, config, areaId) || !IsAllExclusive(role, config, areaId))
            return 0;
        return role.Game.BeastArea.WarPos.Values.Any(state => state.AreaId == areaId) ? skill : 0;
    }

    /// <summary>r224 技能执行入口复用同一判定：仅当前可释放领域技能由 GetExecutableSkill 放行。</summary>
    /// <param name="role">角色快照。</param><param name="config">固定客户端配置。</param><param name="skill">请求或映射后的技能编号。</param>
    /// <returns>等于当前可释放领域技能时为真。</returns>
    internal static bool CanCastAreaSkill(RoleInfo role, GameConfig config, int skill) =>
        skill > 0 && EffectiveAreaSkill(role, config) == skill;

    private static int InitSkillId(GameConfig config) =>
        config.Table("BeastAreaBaseConfig").TryGetProperty("initSkill", out JsonElement init) &&
        init.ValueKind == JsonValueKind.Number ? init.GetInt32() : 0;

    /// <summary>汇总已解锁战位的等级属性（BeastAreaLvConfig[warPos][lv].attr）与突破属性
    /// （BeastAreaBreakthroughConfig[warPos][bLv].attr）；r224 追加已上阵领域的自身属性
    /// （BeastAreaAttrConfig[area][不超过 bLv 最大档].attr，属性与领域技能描述数值一致）进入常驻面板；
    /// 全套归属职业不符时仍保留属性（仅领域效果不可用）。按战位顺序稳定返回。</summary>
    /// <param name="role">角色快照。</param><param name="config">固定客户端配置。</param>
    /// <returns>按配置 attr.type/value 原始项（不提前展开或百分比）。</returns>
    internal static IEnumerable<(int Type, double Value)> GetAttributes(RoleInfo role, GameConfig config)
    {
        if (!IsOpen(role))
            yield break;
        foreach (BeastAreaWarPosInfo state in role.Game.BeastArea.WarPos.OrderBy(pair => pair.Key)
                     .Select(pair => pair.Value))
        {
            if (state.Pos < 1 || state.Pos > MaxWarPos)
                continue;
            if (TryLevelEntry(config, "BeastAreaLvConfig", state.Pos, state.Lv, out JsonElement level))
                foreach ((int type, double value) in ReadAttributes(level))
                    yield return (type, value);
            if (state.BLv > 0 &&
                TryLevelEntry(config, "BeastAreaBreakthroughConfig", state.Pos, state.BLv, out JsonElement breakthrough))
                foreach ((int type, double value) in ReadAttributes(breakthrough))
                    yield return (type, value);
            if (state.AreaId > 0 && TryAreaAttr(config, state.AreaId, state.BLv, out JsonElement areaAttr))
                foreach ((int type, double value) in ReadAttributes(areaAttr))
                    yield return (type, value);
        }
    }

    /// <summary>r224 取 BeastAreaAttrConfig[area] 中不超过当前战位突破等级 bLv 的最大档（0/1/50），
    /// 用于领域属性常驻与领域技能档位一致。</summary>
    private static bool TryAreaAttr(GameConfig config, int areaId, int bLv, out JsonElement entry)
    {
        entry = default;
        if (!TryEntry(config, "BeastAreaAttrConfig", areaId, out JsonElement tiers))
            return false;
        int tier = -1;
        foreach (JsonProperty property in tiers.EnumerateObject())
            if (int.TryParse(property.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int lv) &&
                lv <= bLv && lv > tier)
                tier = lv;
        return tier >= 0 &&
               tiers.TryGetProperty(tier.ToString(CultureInfo.InvariantCulture), out entry) &&
               entry.ValueKind == JsonValueKind.Object;
    }

    /// <summary>读取单个档位对象的 attr["0"] 数组，跳过零值与非数字项。</summary>
    private static IEnumerable<(int Type, double Value)> ReadAttributes(JsonElement entry)
    {
        if (!entry.TryGetProperty("attr", out JsonElement attrs) || attrs.ValueKind != JsonValueKind.Object ||
            !attrs.TryGetProperty("0", out JsonElement rows) || rows.ValueKind != JsonValueKind.Array)
            yield break;
        foreach (JsonElement row in rows.EnumerateArray())
        {
            if (!row.TryGetProperty("type", out JsonElement typeElement) ||
                typeElement.ValueKind != JsonValueKind.Number ||
                !row.TryGetProperty("value", out JsonElement valueElement) ||
                valueElement.ValueKind != JsonValueKind.Number)
                continue;
            double value = valueElement.GetDouble();
            if (value != 0)
                yield return (typeElement.GetInt32(), value);
        }
    }

    /// <summary>客户端 392804 BeastAreaData.isActive：该领域 equipPosArr[corePos-1] 槽穿戴 coreEquipId。</summary>
    private static bool IsActive(RoleInfo role, GameConfig config, int areaId) =>
        TryArea(config, areaId, out JsonElement area) && ActiveCoreSlots(config, area, out int slot, out int coreId) &&
        role.Game.Items.Any(item => item.EquipSlot == slot && item.ItemId == coreId);

    /// <summary>客户端 392804 BeastAreaData.isAllExclusiveEquip：corePos 槽为 coreEquipId，其余槽位均在 exclusiveEquipId 内。</summary>
    private static bool IsAllExclusive(RoleInfo role, GameConfig config, int areaId)
    {
        if (!TryArea(config, areaId, out JsonElement area))
            return false;
        int corePos = CorePos(config);
        if (!area.TryGetProperty("equipPosArr", out JsonElement slots) || slots.ValueKind != JsonValueKind.Array ||
            corePos < 1 || corePos > slots.GetArrayLength() || !area.TryGetProperty("coreEquipId", out JsonElement core) ||
            !area.TryGetProperty("exclusiveEquipId", out JsonElement exclusive) ||
            exclusive.ValueKind != JsonValueKind.Array)
            return false;
        int coreId = core.GetInt32();
        HashSet<int> exclusives = exclusive.EnumerateArray().Select(value => value.GetInt32()).ToHashSet();
        for (int index = 0; index < slots.GetArrayLength(); index++)
        {
            int slot = slots[index].GetInt32();
            ItemInfo? equipped = role.Game.Items.FirstOrDefault(item => item.EquipSlot == slot);
            int itemId = equipped?.ItemId ?? 0;
            if (index == corePos - 1)
            {
                if (itemId != coreId)
                    return false;
            }
            else if (!exclusives.Contains(itemId))
                return false;
        }
        return slots.GetArrayLength() > 0;
    }

    private static int CorePos(GameConfig config) =>
        config.Table("BeastAreaBaseConfig").TryGetProperty("corePos", out JsonElement corePos) &&
        corePos.ValueKind == JsonValueKind.Number ? corePos.GetInt32() : 1;

    private static bool ActiveCoreSlots(GameConfig config, JsonElement area, out int slot, out int coreId)
    {
        slot = 0;
        coreId = 0;
        int corePos = CorePos(config);
        if (corePos < 1 || !area.TryGetProperty("equipPosArr", out JsonElement slots) ||
            slots.ValueKind != JsonValueKind.Array || corePos > slots.GetArrayLength() ||
            !area.TryGetProperty("coreEquipId", out JsonElement core) || core.ValueKind != JsonValueKind.Number)
            return false;
        slot = slots[corePos - 1].GetInt32();
        coreId = core.GetInt32();
        return coreId > 0;
    }

    private static bool TryArea(GameConfig config, int areaId, out JsonElement area) =>
        TryEntry(config, "BeastAreaConfig", areaId, out area);

    private static bool TryEntry(GameConfig config, string table, int id, out JsonElement entry) =>
        config.Table(table).TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out entry) &&
        entry.ValueKind == JsonValueKind.Object;

    private static bool TryLevelEntry(GameConfig config, string table, int warPos, int level,
        out JsonElement entry)
    {
        entry = default;
        return TryEntry(config, table, warPos, out JsonElement levels) &&
               levels.TryGetProperty(level.ToString(CultureInfo.InvariantCulture), out entry) &&
               entry.ValueKind == JsonValueKind.Object;
    }

    /// <summary>客户端 GlobalFun.getLimitBoolean(cmp, value, need) 同一比较语义。</summary>
    private static bool LimitBoolean(string cmp, int value, int need) => cmp switch
    {
        ">" => value > need,
        ">=" => value >= need,
        "<" => value < need,
        "<=" => value <= need,
        "==" => value == need,
        "!=" => value != need,
        _ => value >= need
    };

    /// <summary>r225 C55/7 求助：校验请求中的缺失装备确为本领域核心/专属兽魂且分别未穿戴在对应槽位，
    /// 按 BeastAreaBaseConfig.helpCd（默认 30 秒；测试可用 WEBGAME_BEASTAREA_HELP_CD 覆盖）冷却后记录时间戳，
    /// 生成世界频道 S30/1 文本（物品采用 |E:0,itemId&T:itemName| 富文本链接，ChatLinkEnum.Item_Tips=0）。</summary>
    /// <param name="role">独立候选角色。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="items">客户端请求的缺失装备 ItemConfig 编号列表（来自 onHelpGrp 的 o）。</param>
    /// <param name="areaId">魂兽领域编号 1..26。</param>
    /// <returns>规范化后的求助结果（按槽位顺序的缺失装备与世界频道正文）。</returns>
    /// <exception cref="GameplayException">未开放、领域/装备无效、已穿戴、重复或冷却中；调用方丢弃候选。</exception>
    internal static BeastAreaHelpResult AskForEquips(RoleInfo role, GameConfig config, IReadOnlyList<int> items,
        int areaId)
    {
        if (!IsOpen(role))
            throw new GameplayException("魂兽领域尚未开放。");
        if (areaId < 1 || areaId > MaxWarPos || !TryArea(config, areaId, out JsonElement area))
            throw new GameplayException("魂兽领域配置不存在。");
        if (!area.TryGetProperty("equipPosArr", out JsonElement slots) || slots.ValueKind != JsonValueKind.Array)
            throw new GameplayException("魂兽领域装备槽位配置不存在。");
        if (!area.TryGetProperty("coreEquipId", out JsonElement coreElement) ||
            coreElement.ValueKind != JsonValueKind.Number)
            throw new GameplayException("魂兽领域核心装备配置不存在。");
        if (!area.TryGetProperty("exclusiveEquipId", out JsonElement exclusiveElement) ||
            exclusiveElement.ValueKind != JsonValueKind.Array)
            throw new GameplayException("魂兽领域专属装备配置不存在。");
        List<int> expected = [coreElement.GetInt32()];
        foreach (JsonElement value in exclusiveElement.EnumerateArray())
            if (value.ValueKind == JsonValueKind.Number)
                expected.Add(value.GetInt32());
        if (expected.Count == 0 || expected.Count > slots.GetArrayLength())
            throw new GameplayException("魂兽领域装备配置无效。");
        if (items.Count == 0)
            throw new GameplayException("请选择要求助的魂兽装备。");
        if (items.Count > expected.Count)
            throw new GameplayException("求助装备数量超过该魂兽领域专属装备数量。");
        HashSet<int> requested = [];
        foreach (int itemId in items)
        {
            if (itemId <= 0 || !expected.Contains(itemId))
                throw new GameplayException("求助装备不属于该魂兽领域专属装备。");
            if (!requested.Add(itemId))
                throw new GameplayException("求助装备重复。");
        }
        foreach (int itemId in requested)
        {
            int index = expected.IndexOf(itemId);
            int slot = slots[index].GetInt32();
            if (role.Game.Items.Any(item => item.EquipSlot == slot && item.ItemId == itemId))
                throw new GameplayException("该魂兽装备已穿戴，无需再求助。");
        }
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        int configuredCd = config.Table("BeastAreaBaseConfig").TryGetProperty("helpCd", out JsonElement cdElement) &&
                           cdElement.ValueKind == JsonValueKind.Number ? cdElement.GetInt32() : 30;
        if (int.TryParse(Environment.GetEnvironmentVariable(HelpCooldownEnv), out int overrideCd) && overrideCd >= 0)
            configuredCd = overrideCd; // 仅测试阶段覆盖冷却，正式不设置该环境变量。
        int cooldown = Math.Max(0, configuredCd);
        int last = role.Game.Counters.GetValueOrDefault(HelpAtKey);
        if (last > 0 && now >= last && now - last < cooldown)
            throw new GameplayException($"{(int)(cooldown - (now - last))}秒后可再次求助。");
        List<int> ordered = expected.Where(requested.Contains).ToList();
        string areaName = area.TryGetProperty("name", out JsonElement nameElement) &&
                          nameElement.ValueKind == JsonValueKind.String ? nameElement.GetString() ?? "" : "";
        if (areaName.Length == 0)
            areaName = $"领域{areaId}";
        List<string> links = [];
        foreach (int itemId in ordered)
        {
            string itemName = config.Table("ItemConfig")
                                  .TryGetProperty(itemId.ToString(CultureInfo.InvariantCulture), out JsonElement item) &&
                              item.TryGetProperty("name", out JsonElement itemNameElement) &&
                              itemNameElement.ValueKind == JsonValueKind.String
                ? itemNameElement.GetString() ?? ""
                : "";
            if (itemName.Length == 0)
                itemName = $"道具{itemId}";
            links.Add($"|E:0,{itemId}&T:{itemName}|");
        }
        string roleName = string.IsNullOrWhiteSpace(role.Name) ? $"角色{role.ActorId}" : role.Name;
        string text = $"【魂兽领域求助】{roleName} 缺少{areaName}专属装备，请各位勇士相助：{string.Join(" ", links)}";
        if (text.Length > 500)
            throw new GameplayException("求助消息过长。");
        role.Game.Counters[HelpAtKey] = checked((int)now);
        return new BeastAreaHelpResult(areaId, areaName, ordered, text, cooldown, now);
    }
}

/// <summary>r225 C55/7 求助结果：用于世界频道广播与日志记录。</summary>
internal sealed record BeastAreaHelpResult(int AreaId, string AreaName, IReadOnlyList<int> ItemIds, string Text,
    int CooldownSeconds, long AtUnix);
