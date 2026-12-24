import fs from "node:fs/promises";
import path from "node:path";
import crypto from "node:crypto";
import { fileURLToPath } from "node:url";

const directory = path.dirname(fileURLToPath(import.meta.url));
const tablesDirectory = path.join(directory, "decoded-config", "tables");
const sourceNames = ["ItemConfig", "ItemDescConfig", "OptionalGiftConfig", "MoneyConfig",
  "EquipConfig", "TeQuanConfig", "OpenSystemConfig", "EffectsConfig"];
const tables = new Map();
const sources = [];
for (const name of sourceNames) {
  const bytes = await fs.readFile(path.join(tablesDirectory, name + ".json"));
  tables.set(name, JSON.parse(bytes.toString("utf8")));
  sources.push({ file: "decoded-config/tables/" + name + ".json",
    sha256: crypto.createHash("sha256").update(bytes).digest("hex") });
}
const items = tables.get("ItemConfig");
const descriptions = tables.get("ItemDescConfig");
const optionalGifts = tables.get("OptionalGiftConfig");
const money = tables.get("MoneyConfig");
const equipment = tables.get("EquipConfig");
const names = new Map();
const groups = new Map();
const records = [];
const issues = [];
const conditionFields = ["properyLimit", "cond", "useCond", "useCount", "cost", "sysId",
  "levelTypeLimit", "levelTypeUp", "isSingleUse", "autoUse"];
const dependencies = {
  0: "材料、展示或系统入口；不能作为通用消耗品",
  1: "随机礼包产出、概率及领取通知",
  2: "称号激活、期限、属性及外观通知",
  3: "配置奖励展开；需核对自动使用和绑定语义",
  4: "直升等级及超过目标等级后的经验转换",
  5: "同类型含经验卷与随机技能书；必须按参数和说明区分",
  6: "多种养成系统的直升及补偿规则",
  7: "自选礼包选项、职业条件及原始选项索引",
  8: "系统解锁及其附加奖励",
  9: "配置奖励展开；旧枚举名不能代表实际效果",
  20: "技能觉醒及技能效果系统",
  21: "伙伴或红颜激活系统",
  24: "神祇部件或变身系统",
  26: "技能学习等级、职业、转职及成本",
  27: "药品效果、效果类型和恢复限制",
  28: "随机传送、回城和副本场景准入",
  29: "拾取精灵持续时间及功能系统",
  30: "会员或渡劫等级及上限",
  33: "神祇激活及变身系统",
  34: "组队、行会召唤及接受者权限",
  35: "未鉴定装备生成规则",
  36: "跟宠激活及持续事实",
  37: "装扮、坐骑和外观激活穿戴系统",
  38: "特权激活、续期、次数限制及实际属性效果",
  42: "跨服争霸准入与次数",
  43: "专属外观或特殊系统激活",
  44: "离线挂机时长与收益系统",
  45: "专属副本准入及次数",
  46: "精英赛准入及次数",
  48: "特殊宝箱产出、开启状态与反馈",
  49: "魔族材料对应玩法，参数缺失不能猜测",
  50: "仙环装备直升、超阶补偿及装备替换",
  52: "行会或全服红包发送、资格及领取",
  53: "步影装备直升、超阶补偿及装备替换",
  54: "指定BOSS墓碑、召唤位置和复生生命周期",
  56: "指定副本次数增加",
  58: "灵符奖励的领取条件及产出规则",
  59: "至尊外观或签名系统",
  60: "矿工、矿锄持续时间和矿洞玩法",
  61: "按等级增量及上限使用",
  62: "通天之路准入及次数",
  63: "真实充值语义，不得当普通货币直接增加",
  64: "大陆直飞准入、目标和传送规则",
  65: "转生增量、上限及超阶补偿",
  66: "矿洞特权、矿工等级及收益系统",
  67: "最终转生独立成长系统",
  68: "白嫖会员档位激活及领奖系统",
  69: "多种养成丹药所对应系统",
  71: "法象个人BOSS准入及次数",
  72: "法象高级个人BOSS准入及次数",
  73: "怪物图鉴或对应养成系统",
  74: "魔盒概率、完整奖池及开启通知",
  75: "鬼域或古器独立养成系统",
  76: "丹药对应成长系统",
  77: "古器直升、附加奖励及满级补偿",
  78: "福利BOSS次数系统",
  79: "大陆任务完成条件及奖励",
  80: "登仙台神魂系统",
  81: "天罚殿准入与次数",
  82: "登仙台个人副本准入与次数",
  83: "轩辕剑魄对应系统",
  84: "飞剑经验和等级上限系统",
  86: "神话技能、职业和技能效果",
  87: "兽魂、兽骨及相关养成穿戴系统",
  88: "专属副本体力、上限及回复",
  89: "跨服战令经验和等级系统",
  90: "圣龙目标传送及地图条件",
  91: "五域争霸灵力及上限",
  92: "不灭战魂激活穿戴系统",
  93: "国战武将激活、碎片和计划",
  94: "国战战令经验等级",
  95: "宝彩加注次数及玩法",
  96: "国战征兵与兵力",
  97: "创灭龙魂养成系统",
  98: "专属战令经验",
  99: "自动拾取体验卡期限及特权系统"
};

/// <summary>去除客户端富文本标记，保留说明文字和换行，不把文案直接变成执行规则。</summary>
/// <param name="value">原始名称或说明。</param>
/// <returns>可检索的纯文本。</returns>
function plain(value) {
  return typeof value === "string" ? value.replace(/\|C:[^|]*?&T:/g, "").replace(/\|/g, "")
    .replace(/\r/g, "").trim() : "";
}

/// <summary>标记参数结构，避免把数字、对象和数组共用同一套含义。</summary>
/// <param name="value">useArg原始值。</param>
/// <returns>参数结构标签。</returns>
function shape(value) {
  if (value === undefined) return "missing";
  if (value === null) return "null";
  if (Array.isArray(value)) return "array";
  return typeof value;
}

/// <summary>读取具有真实type、id和count字段的标准奖励，其他id引用不推断为奖励。</summary>
/// <param name="value">待检查的参数或奖励数组。</param>
/// <param name="source">原配置字段路径。</param>
/// <param name="target">收集奖励引用的数组。</param>
function rewardReferences(value, source, target) {
  if (!value || typeof value !== "object") return;
  if (Array.isArray(value)) {
    value.forEach((entry, index) => rewardReferences(entry, source + "[" + index + "]", target));
    return;
  }
  if (Number.isInteger(value.type) && Number.isInteger(value.id) && Number.isFinite(value.count))
    target.push({ source, type: value.type, id: value.id, count: value.count,
      exists: value.type === 1 ? Boolean(items[value.id]) : value.type === 0 ? Boolean(money[value.id]) : null });
  // 子字段只做引用检查，不决定最终奖励或隐式执行次序。
  for (const [key, child] of Object.entries(value))
    if (child && typeof child === "object") rewardReferences(child, source + "." + key, target);
}

/// <summary>结合名字、说明、参数和关联表生成静态候选分类，不代表运行时已经支持。</summary>
/// <param name="item">ItemConfig条目。</param>
/// <param name="description">ItemDescConfig条目，缺失时为空。</param>
/// <returns>分类、证据和仍需核对的规则。</returns>
function classify(item, description) {
  const text = plain(item.name) + "\n" + plain(item.desc);
  const evidence = ["ItemConfig[" + item.id + "]"];
  const missing = [];
  let semanticHint = "system-specific";
  let candidate = false;
  if (description) evidence.push("ItemDescConfig[" + item.descIndex + "].type=" + description.type);
  else missing.push("ItemDescConfig引用缺失");
  if (equipment[item.id]) {
    semanticHint = "equipment";
    evidence.push("EquipConfig[" + item.id + "]");
    missing.push("走装备穿戴和槽位条件，不能当作消耗品直接扣除");
  } else if (item.useType === undefined || item.useType === 0) {
    semanticHint = /合成|材料|消耗|升级|进阶/.test(text) ? "material-or-system-entry" : "display-or-system-entry";
    missing.push("没有显式通用使用效果；需追踪所属系统或客户端特殊入口");
  } else if ([3, 9].includes(item.useType) && Array.isArray(item.useArg) &&
    item.useArg.length && item.useArg.every(entry => [0, 1].includes(entry?.type) &&
      Number.isInteger(entry.id) && Number.isSafeInteger(entry.count) && entry.count > 0)) {
    semanticHint = "fixed-config-rewards";
    candidate = true;
    evidence.push("useArg为完整type/id/count奖励数组");
    missing.push("核对实际发奖、自动使用、绑定和嵌套道具链");
  } else if (item.useType === 5 && Number.isSafeInteger(item.useArg) && item.useArg > 0 &&
    /经验/.test(text)) {
    semanticHint = "experience";
    candidate = true;
    evidence.push("说明含经验且useArg为正整数");
    missing.push("核对使用前等级边界、经验批次及全部条件");
  } else if (item.useType === 4 && Number.isInteger(item.useArg?.maxLv) &&
    Number.isSafeInteger(item.useArg?.exp)) {
    semanticHint = "set-level-or-experience";
    candidate = true;
    evidence.push("useArg.maxLv/exp与直升等级文案交叉核对");
    missing.push("核对文案中的旧等级、超等级补偿及批量使用语义");
  } else if (item.useType === 61 && Array.isArray(item.useArg) && item.useArg.length === 2 &&
    item.useArg.every(Number.isInteger)) {
    semanticHint = "add-level-with-cap";
    candidate = true;
    evidence.push("useArg为等级增量及上限双整数");
    missing.push("核对等级配置、上限边界及批量使用");
  } else if (item.useType === 7 && Array.isArray(optionalGifts[item.id]?.options)) {
    semanticHint = "optional-gift";
    candidate = true;
    evidence.push("OptionalGiftConfig[" + item.id + "].options");
    missing.push("按原始1基索引验证候选资格；不能直接发awardPreview");
  } else if ([1, 74].includes(item.useType)) {
    semanticHint = "random-gift";
    if (/\d+(?:\.\d+)?%\s*概率|概率[^%\n]*\d+(?:\.\d+)?%/.test(text))
      evidence.push("说明含明确概率文字");
    if (/概率相等|概率均等|概率一样/.test(text)) evidence.push("说明声明部分或全部候选等概率");
    if (item.useArg?.dropId !== undefined) evidence.push("useArg.dropId=" + item.useArg.dropId);
    missing.push("确认奖池完整性、各候选概率及单抽或多项独立判定；只按文案列出候选");
  } else if (item.useType === 8 && Number.isInteger(item.useArg?.id)) {
    semanticHint = "system-unlock";
    evidence.push("OpenSystemConfig[" + item.useArg.id + "]" +
      (tables.get("OpenSystemConfig")[item.useArg.id] ? "" : "不存在"));
    missing.push("系统本身及首次解锁、额外奖励和重复使用语义");
  } else if (item.useType === 38 && Number.isInteger(item.useArg)) {
    semanticHint = "privilege";
    evidence.push("TeQuanConfig[" + item.useArg + "]" +
      (tables.get("TeQuanConfig")[item.useArg] ? "" : "不存在"));
    missing.push("期限、重复激活、次数补偿以及特权对应玩法");
  } else if (item.useType === 27) {
    semanticHint = "medicine-effects";
    for (const id of Array.isArray(item.useArg) ? item.useArg : [])
      evidence.push("EffectsConfig[" + id + "]" + (tables.get("EffectsConfig")[id] ? "" : "不存在"));
    missing.push("完整效果语义、当前血蓝边界、药品冷却及协议反馈");
  } else if ([20, 26, 86].includes(item.useType)) {
    semanticHint = "skill-book";
    missing.push("职业、技能索引、技能等级、转职和消耗验证");
  } else if (item.useType === 5 && /技能书|技能/.test(text)) {
    semanticHint = "random-skill-book";
    evidence.push("与经验卷同为useType5，但文案为随机技能书，禁止套用经验处理");
    missing.push("真实技能书候选、职业筛选与抽取概率");
  } else {
    missing.push(dependencies[item.useType] ?? "没有已确认的使用类型语义");
  }
  if (/每秒|直到/.test(text)) evidence.push("文案包含周期或停止条件，不能立即按最终值结算");
  if (/小时|分钟|永久/.test(plain(item.name))) evidence.push("名称包含期限，需和结构参数核对");
  return { semanticHint, candidate, evidence, missingPrerequisites: missing };
}

/// <summary>保存有来源的缺口，缺少引用不自动补造配置。</summary>
/// <param name="id">道具编号。</param>
/// <param name="kind">缺口分类。</param>
/// <param name="detail">定位详情。</param>
function issue(id, kind, detail) {
  issues.push({ id, kind, detail });
}

for (const item of Object.values(items)) {
  const name = plain(item.name);
  if (name) names.set(name, [...(names.get(name) ?? []), item.id]);
}
for (const [key, item] of Object.entries(items)) {
  const description = descriptions[item.descIndex];
  const semantic = classify(item, description);
  const conditions = Object.fromEntries(conditionFields.filter(field => item[field] !== undefined)
    .map(field => [field, item[field]]));
  if (["cond", "useCond", "useCount", "cost", "levelTypeLimit", "levelTypeUp"].some(field => field in conditions))
    semantic.missingPrerequisites.push("存在额外使用条件、次数、成本或成长阶段，需逐字段实现");
  if (String(item.id) !== key) issue(item.id, "key-mismatch", "ItemConfig键与id不一致：" + key);
  if (!description) issue(item.id, "missing-description", item.descIndex);
  const references = [];
  rewardReferences(item.useArg, "useArg", references);
  rewardReferences(item.awardPreview, "awardPreview", references);
  const gift = optionalGifts[item.id];
  if (Array.isArray(gift?.options))
    for (const [index, option] of gift.options.entries())
      if (Number.isInteger(option.itemid))
        references.push({ source: "OptionalGiftConfig.options[" + index + "]", type: 1,
          id: option.itemid, count: option.itemcount, exists: Boolean(items[option.itemid]) });
  for (const reference of references)
    if (reference.exists === false) issue(item.id, "missing-reward-reference", reference);
  const argShape = shape(item.useArg);
  const typeKey = item.useType === undefined ? "missing" : String(item.useType);
  let group = groups.get(typeKey);
  if (!group) {
    group = { useType: item.useType ?? null, count: 0, parameterShapes: {}, semanticHints: {},
      candidates: 0, examples: [], conditions: {}, dependency: item.useType === undefined
        ? "装备、材料、展示模板或独立协议入口；缺useType不代表没有用途"
        : dependencies[item.useType] ?? "需恢复实际客户端分支和所属玩法" };
    groups.set(typeKey, group);
  }
  group.count++;
  group.parameterShapes[argShape] = (group.parameterShapes[argShape] ?? 0) + 1;
  group.semanticHints[semantic.semanticHint] = (group.semanticHints[semantic.semanticHint] ?? 0) + 1;
  if (semantic.candidate) group.candidates++;
  if (group.examples.length < 3) group.examples.push({ id: item.id, name: item.name });
  for (const field of Object.keys(conditions)) group.conditions[field] = (group.conditions[field] ?? 0) + 1;
  records.push({ id: item.id, name: item.name ?? "", useType: item.useType ?? null,
    descIndex: item.descIndex, descType: description?.type ?? null, argShape,
    ...semantic, description: plain(item.desc), conditions, references });
}
const duplicateNames = [...names].filter(([, ids]) => ids.length > 1).map(([name, ids]) => ({ name, ids }));
const typeGroups = [...groups.values()].sort((left, right) =>
  (left.useType ?? -1) - (right.useType ?? -1));
const summary = {
  totalItems: records.length,
  explicitUseTypeItems: records.filter(item => item.useType !== null).length,
  explicitUseTypes: typeGroups.filter(group => group.useType !== null).length,
  noExplicitUseTypeItems: groups.get("missing")?.count ?? 0,
  explicitUseTypeZeroItems: groups.get("0")?.count ?? 0,
  structuredCandidates: records.filter(item => item.candidate).length,
  optionalGiftTables: Object.keys(optionalGifts).length,
  duplicateNameGroups: duplicateNames.length,
  missingRewardReferences: issues.filter(item => item.kind === "missing-reward-reference").length
};
const report = {
  generatedAt: new Date().toISOString(),
  scope: "静态配置分析候选；不是运行支持清单，不代表已实现或已验证所有道具正确使用。",
  sources, summary, typeGroups, duplicateNames, issues, items: records
};
await fs.writeFile(path.join(directory, "item-use-config-audit.json"), JSON.stringify(report, null, 2) + "\n");

/// <summary>清理Markdown表格中的名称，保持每个使用类型一行。</summary>
/// <param name="value">待展示文字。</param>
/// <returns>不破坏表格的简短文字。</returns>
function cell(value) {
  return String(value).replace(/\|/g, "/").replace(/[\r\n]+/g, " ");
}

const lines = [
  "# 全量道具使用配置静态分析",
  "",
  "**这是静态分析候选，不是运行支持清单；不能据此宣称全部道具已经正确实现。**",
  "由 `node analysis/baidu-121549018/audit-item-use-configs.mjs` 离线生成；只读解码配置，不访问原服或数据库。",
  "JSON保留全部道具的类别、文案、结构证据、条件、缺口与奖励引用；来源文件SHA256列在JSON的sources。",
  "",
  `- 道具总数：${summary.totalItems}；显式useType：${summary.explicitUseTypeItems}；类型数：${summary.explicitUseTypes}。`,
  `- 无显式useType：${summary.noExplicitUseTypeItems}；显式useType=0：${summary.explicitUseTypeZeroItems}。其中包括装备、材料、展示和独立协议入口。`,
  `- 结构较明确的候选：${summary.structuredCandidates}，仍须核对全部条件与真实同步；这不是已支持数量。`,
  `- 自选配置：${summary.optionalGiftTables}；重复名称组：${summary.duplicateNameGroups}；奖励引用缺失次数：${summary.missingRewardReferences}。`,
  "",
  "## 全部使用类型",
  "",
  "| useType | 道具数 | useArg结构 | 结构候选数 | 样本 | 需接入或核对的规则 |",
  "| --- | ---: | --- | ---: | --- | --- |"
];
for (const group of typeGroups)
  lines.push(`| ${group.useType ?? "未配置"} | ${group.count} | ${
    Object.entries(group.parameterShapes).map(([key, count]) => key + ":" + count).join(" / ")
  } | ${group.candidates} | ${cell(group.examples.map(item => item.id + " " + item.name).join("；"))} | ${cell(group.dependency)} |`);
lines.push("", "## 名称和文案辅助分析边界", "",
  "- 280310名为1000级直升丹，但说明是每秒10万经验到1000级；useType8/id685指向系统解锁，不能立即设置等级。",
  "- 26120018说明四种龙神珍宝各25%，可与预览交叉定位；26120034只给等级分组概率，组内四种概率不能自行均分。",
  "- 10025红包只给888至8888灵符范围，未说明均匀整数、固定档位或权重；不自动生成概率。",
  "- 13421精致魔盒文字给八项概率，合计100%；实际奖励须按名称和数量对应预览ID，不能依赖预览顺序。",
  "- 10150选项320221是388万灵符道具，useArg再转换为货币33；预览和选项不同可来自子道具展开，不能一概判为错误。",
  "- 10040主表预览与自选选项不同，说明里的阵法灵石对应现配置名天地金丹；客户端读取options，原服实发仍须核对。",
  "- useType5同时包含经验卷和随机技能书，旧枚举名及相同数字都不能代替参数、文案与协议的联合判断。",
  "- 同名道具可能有多个ID；不得仅凭名称选择第一个配置，缺失引用也不能自动补造。",
  "", "## 输出与验证", "",
  "- `item-use-config-audit.json`：全量items、76种typeGroups及未配置组、重复名称、引用缺失、来源指纹。",
  "- 没有运行服务端、连接数据库、编译或测试；报告不修改源采集对象、解码配置及玩家存档。",
  "- 后续运行覆盖情况以通用道具注册表及逐项验收为准；本报告只提供原配置证据和未恢复条件。");
await fs.writeFile(path.join(directory, "item-use-config-audit.md"), lines.join("\n") + "\n");
console.log(JSON.stringify(summary, null, 2));
