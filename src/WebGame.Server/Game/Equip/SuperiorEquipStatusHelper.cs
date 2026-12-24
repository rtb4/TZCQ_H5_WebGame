using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>霸主神装（至尊装备 257 系统）只读诊断：融合/拆分、六组至尊技能条件、顶装套装与未覆盖边界。</summary>
internal static class SuperiorEquipStatusHelper
{
    private static readonly int[] AccessorySlots = [117, 118, 119, 120];

    /// <summary>返回配置驱动的只读诊断对象；不读取角色存档、不写任何状态。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>可 JSON 序列化的诊断对象。</returns>
    public static object Status(GameConfig config)
    {
        JsonElement equipConfig = config.Table("EquipConfig");
        JsonElement itemConfig = config.Table("ItemConfig");
        JsonElement descConfig = config.Table("ItemDescConfig");
        JsonElement typeBase = config.Table("EquipTypeBaseConfig");
        JsonElement equipBase = config.Table("EquipBaseConfig");
        JsonElement skillsConfig = config.Table("SkillsConfig");
        JsonElement effectsConfig = config.Table("EffectsConfig");
        JsonElement skillDescConfig = config.Table("SkillsDescConfig");
        JsonElement systems = config.Table("OpenSystemConfig");

        JsonElement system = systems.TryGetProperty("497", out JsonElement sys) && sys.ValueKind == JsonValueKind.Object
            ? sys : default;
        int[] superiorPositions = typeBase.TryGetProperty("superiorEquipPosArr", out JsonElement arr) &&
                                   arr.ValueKind == JsonValueKind.Array && arr.GetArrayLength() > 0 &&
                                   arr[0].ValueKind == JsonValueKind.Array
            ? arr[0].EnumerateArray().Select(value => value.GetInt32()).ToArray() : [0, 1, 2, 3, 4, 5, 6, 7, 8, 9];

        // 统计 EquipConfig.type=2 的设备，按 ItemDescConfig[descIndex].pos 归类：
        // 槽位 0..9 可融合至尊装（60 件 633001..633096），117..120 直接穿戴至尊饰品（634001..634036 等）。
        var type2 = new List<(int Id, int Rank, int Slot, string Name)>();
        foreach (JsonProperty property in equipConfig.EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.Object ||
                Int(property.Value, "type", 0) != 2 ||
                !int.TryParse(property.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int id))
                continue;
            JsonElement item = itemConfig.TryGetProperty(property.Name, out JsonElement configuredItem) &&
                               configuredItem.ValueKind == JsonValueKind.Object ? configuredItem : default;
            int descIndex = Int(item, "descIndex", 0);
            JsonElement desc = descConfig.TryGetProperty(descIndex.ToString(CultureInfo.InvariantCulture), out JsonElement configuredDesc) &&
                               configuredDesc.ValueKind == JsonValueKind.Object ? configuredDesc : default;
            int[]? positions = desc.TryGetProperty("pos", out JsonElement pos) && pos.ValueKind == JsonValueKind.Array
                ? pos.EnumerateArray().Where(value => value.TryGetInt32(out _)).Select(value => value.GetInt32()).ToArray() : null;
            if (positions is not { Length: 1 }) continue;
            type2.Add((id, Int(item, "itemRank", 0), positions[0], Text(item, "name", "")));
        }
        int[] mergeableIds = type2.Where(entry => superiorPositions.Contains(entry.Slot))
            .Select(entry => entry.Id).Order().ToArray();
        int[] accessoryIds = type2.Where(entry => AccessorySlots.Contains(entry.Slot))
            .Select(entry => entry.Id).Order().ToArray();

        // 六组至尊技能各 6 阶：按 EquipConfig.skills 反查装备，输出被动条件与既定效果。
        var skillGroups = new List<object>();
        int supportedPassiveSkillCount = 0, unsupportedPassiveSkillCount = 0;
        for (int group = 1; group <= 6; group++)
        {
            int skillBase = 63000000 + group * 1000;
            var rows = new List<object>();
            foreach (int tier in Enumerable.Range(0, 6))
            {
                int skillId = skillBase + tier;
                if (!skillsConfig.TryGetProperty(skillId.ToString(CultureInfo.InvariantCulture), out JsonElement skill) ||
                    skill.ValueKind != JsonValueKind.Object) continue;
                JsonElement passive = skill.TryGetProperty("passive", out JsonElement configuredPassive) &&
                                      configuredPassive.ValueKind == JsonValueKind.Object ? configuredPassive : default;
                int rate = Int(passive, "rate", 0);
                int cond = Int(passive, "cond", -1);
                int subCond = Int(passive, "subCond", -1);
                int effectiveSubCond = subCond < 0 ? 0 : subCond;
                bool conditionEventSupported = cond switch
                {
                    0 or 1 or 2 or 6 or 10 or 13 or 21 or 31 or 35 or 36 => true,
                    _ => false
                };
                // PassiveSkillHelper.MatchesSubcondition 已登记的 subCond；7（麻痹/复活龙戒等）未恢复，保持不支持。
                bool subConditionSupported = effectiveSubCond is 0 or 1 or 2 or 4 or 6 or 12 or 16 or 17 or 21 or 22 or 23 or 28 or 35;
                bool conditionSupported = conditionEventSupported && subConditionSupported;
                if (conditionSupported) supportedPassiveSkillCount++; else unsupportedPassiveSkillCount++;
                int descId = Int(skill, "desc", 0);
                int cooldown = skillDescConfig.TryGetProperty(descId.ToString(CultureInfo.InvariantCulture), out JsonElement desc) &&
                               desc.ValueKind == JsonValueKind.Object ? Int(desc, "cd", 0) : 0;
                int[] selfEffects = ReadIntArray(skill, "selfEff");
                int[] targetEffects = ReadIntArray(skill, "tarEff");
                var effectRows = new List<object>();
                foreach (int effectId in selfEffects.Concat(targetEffects).Distinct().Order())
                    if (effectsConfig.TryGetProperty(effectId.ToString(CultureInfo.InvariantCulture), out JsonElement effect) &&
                        effect.ValueKind == JsonValueKind.Object)
                        effectRows.Add(new
                        {
                            id = effectId,
                            type = Int(effect, "type", 0),
                            duration = Int(effect, "duration", 0),
                            interval = Int(effect, "interval", 0),
                            group = Int(effect, "group", effectId),
                            isBuff = Int(effect, "isBuff", 0),
                            args = effect.TryGetProperty("args", out JsonElement args) ? (object)args : null
                        });
                int[] equips = type2.Where(entry => equipConfig.TryGetProperty(entry.Id.ToString(CultureInfo.InvariantCulture), out JsonElement e) &&
                                                     e.TryGetProperty("skills", out JsonElement list) &&
                                                     list.ValueKind == JsonValueKind.Array &&
                                                     list.EnumerateArray().Any(value => value.TryGetInt32(out int sid) && sid == skillId))
                    .Select(entry => entry.Id).Order().ToArray();
                rows.Add(new
                {
                    tier = tier + 1,
                    skillId,
                    equipIds = equips,
                    passive = passive.ValueKind == JsonValueKind.Object ? (object)new
                    {
                        rate,
                        cond,
                        subCond = subCond < 0 ? (int?)null : subCond,
                        s1 = passive.TryGetProperty("s1", out JsonElement s1) ? (object)s1 : null
                    } : null,
                    conditionSupported,
                    cooldownMilliseconds = cooldown,
                    selfEffectIds = selfEffects,
                    targetEffectIds = targetEffects,
                    effects = effectRows
                });
            }
            skillGroups.Add(new
            {
                group,
                skillBase,
                effectHints = group switch
                {
                    1 => "受击时 5% 概率发动：自身属性63/目标属性75 持续2秒（cond=1 已支持）",
                    2 => "受击时 5% 概率发动：自身 type4 args.i=60 状态持续2秒（cond=1 已支持）",
                    3 => "麻痹龙戒：受击时 100% 概率（subCond=7 未恢复语义，本服保持关闭）",
                    4 => "复活龙戒：复活时 100% 概率（subCond=7 未恢复语义，本服保持关闭）",
                    5 => "至尊龙鼓（槽118）：暴击时 100% 概率自身属性234增加，独立冷却30秒（cond=2 本轮接入）",
                    6 => "治疗龙珠（槽120）：cond=12 未恢复原服语义，本服保持关闭",
                    _ => ""
                },
                skills = rows
            });
        }

        int[] mergeSlots = superiorPositions;
        int[] baseItems = ReadIntArray(typeBase, "superiorBaseEquipArr");
        int[] resolveCost = ReadCosts(equipBase, "sResolveCost");
        int suit75points = 0;
        if (config.Table("EquipTypeSuitConfig").TryGetProperty("75", out JsonElement suit75) &&
            suit75.TryGetProperty("range", out JsonElement suitRange) && suitRange.ValueKind == JsonValueKind.Array)
            suit75points = suitRange.EnumerateArray().Count(value => value.TryGetInt32(out int pos) && superiorPositions.Contains(pos));

        return new
        {
            schemaVersion = 1,
            implemented = true,
            systemId = 257,
            displayName = "至尊装备 / 霸主神装",
            openSystem = new
            {
                id = 497,
                funName = Text(system, "funName", "至尊装备"),
                openlevel = Int(system, "openlevel", 0),
                openday = Int(system, "openday", 0),
                openzs = Int(system, "openzs", 0)
            },
            protocols = new
            {
                merge = "C4/123 int pos + double handle + int bagType(1) → S4/123 int pos",
                split = "C4/124 int pos → S4/124 int pos",
                equipState = "127/11 登录全量与 127/12 变更 equipBaseProto field4=supId（ItemInfo.SupId 持久化）"
            },
            equipment = new
            {
                type2Count = type2.Count,
                mergeSlots,
                mergeableCount = mergeableIds.Length,
                mergeableRange = mergeableIds.Length > 0 ? new[] { mergeableIds[0], mergeableIds[^1] } : Array.Empty<int>(),
                accessorySlots = AccessorySlots,
                accessoryCount = accessoryIds.Length,
                accessoryRange = accessoryIds.Length > 0 ? new[] { accessoryIds[0], accessoryIds[^1] } : Array.Empty<int>(),
                superiorBaseEquipArr = baseItems,
                sResolveCost = resolveCost,
                clientWindow = "CustomWinConf[257] = SuperiorEquipPanel (limitSysId=497)"
            },
            skillConditionCoverage = new
            {
                groupCount = skillGroups.Count,
                supportedPassiveSkillCount,
                unsupportedPassiveSkillCount,
                newInRound136 = "顶层 passive.cond=2 映射 SkillEventKind.CriticalHit（暴击后事件），使 63005000..63005005 至尊龙鼓生效，并统一接通暴怒 56016000..56016010/狂暴余震 56021000.. 等 cond=2 被动候选",
                stillClosed = new[]
                {
                    "63003000..63003005 麻痹龙戒：cond=1 但 passive.subCond=7 未恢复原服语义，TryCandidate 保持不触发",
                    "63004000..63004005 复活龙戒：cond=21 有事件映射但 subCond=7 未恢复，保持不触发",
                    "63006000..63006005 治疗龙珠：passive.cond=12 未恢复原服语义，保持不触发"
                },
                groups = skillGroups
            },
            suit = new
            {
                type = 2,
                rule = "EquipSuitHelper top(type=2) 套装按槽位 SupId 对应 EquipConfig.itemRank 判阶（客户端 getSuitBaseActCount 读取 superiorEquipId）；未融合时兼容 dragon-equip:{position}:id",
                suit75OverlapSlots = suit75points,
                note = "suit75 range=[676..683] 与至尊融合槽 0..9 无交集，当前配置无可达 rank 差异；直接穿戴饰品 117..120 仍按底座 itemRank"
            },
            rules = new
            {
                merge = "目标槽位 0..9 已穿基础装备、SupId=0，主背包(BagType=1)存在对应单件 EquipConfig.type=2 且 ItemDescConfig.pos 含目标槽位的至尊装备；消耗该实例并写 host.SupId=至尊装备ID",
                split = "槽位 SupId>0，扣除 sResolveCost（当前为空）后返还绑定至尊装备实例到主背包并清 SupId=0",
                attr = "EffectiveItemId 以 SupId 配置替代底座读取 baseAttr/exclusiveAttr/exAttr/skills；Saved 0 值键清客户端旧面板；ExclusiveSkillSourceUid 使用 EffectiveItemId 并绑定承载底座 UID",
                release = "底座卸下/替换/缴械时 ReleaseSuperiorOnChange 把 SupId 装备返还主背包并清 SupId；空间不足时整次换装/缴械回滚（缴械保留原武器）",
                compound18 = "族18诸神霸主25条（ComposeConfig[18] unlockCond 个人日99999）：槽位原位升阶优先继承槽位上成本主材实例（同一 ItemInfo 换配置，UID/槽位/SupId 保留）；18/3/2、18/3/3 成本顺序基础S在前、上一阶在后，背包无槽位主材时优先取输出前一阶（如 611352→611353）而非基础材料",
                passive = "PassiveSkillHelper 本服事件映射 cond0命中/1受击/2暴击/6死亡前/10击杀/13状态检查/15暴击或三毒/21或31复活/35连击/36充能；未知子条件不触发、不猜测",
                dragonSoul = "ItemConfig.textDec 声明死亡时龙装永不掉落；本服未实现玩家死亡爆装，不存在掉落/回收丢失 SupId 的路径"
            },
            clientContract = new
            {
                merge = "UserEquip.sendSuperiorEquipMerge(pos, uid, 1) → S4/123 doSuperiorEquipMerge 关闭窗口/成功特效",
                split = "UserEquip.sendSuperiorEquipSplit(pos) → S4/124 doSuperiorEquipSplit 清 mergeDMap",
                state = "EquipTypeSlotData.parserStructure 读取 equipBaseProto field4 t.supId 写入 superiorEquipId",
                passive = "63005000..63005005 selfEff type3 args {i:0,a:0,b:234,d:234,c:2000..7000} duration 2000ms isBuff=1，group=63005000..；独立 PassiveEnds 冷却取 SkillsDescConfig[63005].cd=30000ms"
            },
            rulesKeys = 7,
            implementedInRound = 136,
            lastUpdatedInRound = 144,
            verification = new
            {
                round = 144,
                date = "2026-12-22",
                evidence = "analysis/9377/overlord18-merge-r144-verification-20261222.json",
                evidenceDir = "analysis/9377/overlord18-merge-r144-20261222/"
            },
            notImplemented = new[]
            {
                "63003000..63003005 与 63004000..63004005 的 passive.subCond=7 原服语义未恢复（保持关闭）",
                "63006000..63006005 治疗龙珠 passive.cond=12（槽120）原服触发条件未恢复（保持关闭）",
                "原生 SuperiorEquipPanel/MergeWin/SplitWin 真实鼠标点击与 UI 截图未自动化（原生协议+openWin 冒烟+截图）",
                "满包替换底座/乾坤袋(8)内底座或材料/死亡掉落/回收真实边界未做端到端实测（至尊装 ItemConfig 未配置 ringLv，不能存入乾坤袋；死亡爆装本地未实现）",
                "ExclusiveSkillSourceUid 与 EquipSuitHelper top SupId 判阶仅源码构建，未单独黑盒触发/构造 rank 差异"
            },
            knownLimitations = new[]
            {
                "本轮实测 cond=2 对至尊龙鼓（634011 槽118 / 63005000）的暴击触发、buff 到期与30秒冷却；未逐一实测全部 cond=2 被动（56016xxx 暴怒/56021xxx 狂暴余震等依赖各自系统道具/技能获取）",
                "族18诸神霸主 25 条通过测试进程环境变量 WEBGAME_COMPOSE_OPEN_DAY_OVERRIDE=100000 放行服务端个人日99999门槛后实测 18/3/1、3/2、3/3、1/1、1/2、1/3、9/1（8条）与槽位/背包原位继承和拒绝；其余17条同构仅配置核对；未真实达到个人日99999，正式进程不设置该环境变量时 18 族保持配置原门槛隐藏/拒绝",
                "未修改配置/decoded-config/WebRoot/proto/Generated/DB schema"
            },
            onlineBasis = "本地 1460 decoded-config：OpenSystemConfig[497]、CustomWinConf[257]、EquipTypeBaseConfig.superiorEquipPosArr/superiorBaseEquipArr、EquipBaseConfig.sResolveCost、EquipConfig.type=2（633001..633096 可融合60件、634001..634036 直接穿戴饰品）、ItemConfig/ItemDescConfig、SkillsConfig/EffectsConfig 63001000..63006005、SkillsDescConfig 56016xxx/56021000；客户端主包 UserEquip/EquipTypeSlotData/EquipTypeAttrSystem；本轮未登录线上 9377 抓包。"
        };
    }

    private static int[] ReadIntArray(JsonElement row, string field) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(field, out JsonElement value) &&
        value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Where(item => item.TryGetInt32(out _)).Select(item => item.GetInt32()).ToArray()
            : Array.Empty<int>();

    private static int[] ReadCosts(JsonElement row, string field)
    {
        if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty(field, out JsonElement value) ||
            value.ValueKind != JsonValueKind.Array) return Array.Empty<int>();
        var result = new List<int>();
        foreach (JsonElement entry in value.EnumerateArray())
        {
            if (entry.ValueKind == JsonValueKind.Number && entry.TryGetInt32(out int id)) result.Add(id);
            else if (entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("id", out JsonElement idValue) &&
                     idValue.TryGetInt32(out int parsed)) result.Add(parsed);
        }
        return result.ToArray();
    }

    private static int Int(JsonElement row, string field, int fallback) => row.ValueKind == JsonValueKind.Object &&
        row.TryGetProperty(field, out JsonElement value) && value.TryGetInt32(out int number) ? number : fallback;

    private static string Text(JsonElement row, string field, string fallback) => row.ValueKind == JsonValueKind.Object &&
        row.TryGetProperty(field, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? fallback : fallback;
}
