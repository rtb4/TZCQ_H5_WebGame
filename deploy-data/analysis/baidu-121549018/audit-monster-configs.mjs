import fs from "node:fs/promises";
import path from "node:path";
import { inflateSync } from "node:zlib";
import { fileURLToPath } from "node:url";

const directory = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(directory, "../..");
const tablesDirectory = path.join(directory, "decoded-config/tables");
// 主包与地图对象按导入快照读取，版本变化后不再指向旧对象。
const snapshot = JSON.parse(await fs.readFile(path.join(directory, "client-snapshot.json"), "utf8"));
const mainFile = "captures/objects/" + snapshot.sources.main.objectPath;
const mapsFile = "captures/objects/" + snapshot.sources.maps.objectPath;
const files = (await fs.readdir(tablesDirectory)).filter(file => file.endsWith(".json")).sort();
const tables = new Map();
for (const file of files)
  tables.set(path.basename(file, ".json"), JSON.parse(await fs.readFile(path.join(tablesDirectory, file), "utf8")));
const monsters = new Set(Object.keys(tables.get("MonstersConfig")).map(Number));
const instances = tables.get("InstanceConfig");
const scenes = tables.get("ScenesConfig");
const records = [];
const candidates = [];
const sourceCounts = {};
const referencePattern = /^(?:monster(?:id|ids)?|monid|bossid|bossids|boosid|idmonster|mons|monsterlist|minmapshowids)$/i;
const contextPattern = /^(?:fbid|fubenid|instanceid|sceneid|scene|scenes)$/i;
const timingPattern = /(?:refresh|refesh|relive|flushtime|openday|opentime|week|round|maxtime|needrage|wave)/i;
const positionPattern = /^(?:pos|position|refreshpos|boosscenepos|bosspos|posx|posy|x|y|bossposx|bossposy)$/i;

/// <summary>提取显式怪物字段的数值引用，缺模板的编号也保留为审计缺口。</summary>
/// <param name="value">原始标量或引用数组。</param>
/// <returns>去重的正整数编号；对象子树交给递归遍历。</returns>
function monsterIds(value) {
  if (typeof value === "number") return Number.isSafeInteger(value) && value > 0 ? [value] : [];
  if (!Array.isArray(value)) return [];
  return [...new Set(value.flat(2).filter(item => Number.isSafeInteger(item) && item > 0))];
}

/// <summary>找到当前节点或最近父节点的副本与场景关联，不任意挑选多场景副本。</summary>
/// <param name="chain">从当前节点到根节点的祖先链。</param>
/// <returns>可核实的副本场景对；缺失引用以零保留。</returns>
function resolvePairs(chain) {
  let instanceId = 0;
  let sceneId = 0;
  for (const node of chain) {
    for (const [key, value] of Object.entries(node)) {
      if (!instanceId && /^(?:fbid|fubenid|instanceid)$/i.test(key) && Number.isInteger(value) && instances[value])
        instanceId = value;
      if (!sceneId && /^(?:sceneid|scene)$/i.test(key) && Number.isInteger(value) && scenes[value])
        sceneId = value;
      // 主包 LeadFuBenCC.getSceneListData 明确解构 [sceneId, fbId, npcId, ...]。
      if (key === "scene" && Array.isArray(value) && Array.isArray(value[0])) {
        const pairs = value.filter(item => scenes[item[0]] && instances[item[1]])
          .map(item => ({ instanceId: item[1], sceneId: item[0] }));
        if (pairs.length) return pairs;
      }
    }
    if (instanceId || sceneId) break;
  }
  if (instanceId && !sceneId && instances[instanceId].scenes?.length === 1)
    sceneId = instances[instanceId].scenes[0];
  return [{ instanceId, sceneId }];
}

/// <summary>保留坐标原值及证据等级，UI坐标不得转换为运行刷怪点。</summary>
/// <param name="table">配置表名。</param>
/// <param name="node">含怪物引用的当前节点。</param>
/// <param name="sourcePath">当前节点路径。</param>
/// <returns>坐标值与客户端证据等级。</returns>
function positionOf(table, node, sourcePath) {
  if (table === "BossPlazeConfig" && Array.isArray(node.boosScenePos))
    return { x: node.boosScenePos[0], y: node.boosScenePos[1], semantic: "confirmedScenePosition", field: "boosScenePos" };
  if (table === "DragonGateConfig" && sourcePath.includes("/bossPos/"))
    return { x: node.x, y: node.y, semantic: "confirmedScenePosition", field: "bossPos[].x/y" };
  if (table === "CityWelfareBossBaseConfig" && sourcePath.includes("/bossGroup/"))
    return { x: node.posX, y: node.posY, semantic: "confirmedScenePosition", field: "bossGroup[].posX/posY" };
  if (/^NewLead(?:Boss|EliteBoss|DhramaBoss)Config$/.test(table) || table === "FairylandBossConfig")
    return { x: -1, y: -1, semantic: "confirmedUiPosition", field: "pos" };
  const x = node.posX ?? node.x;
  const y = node.posY ?? node.y;
  if (Number.isFinite(x) && Number.isFinite(y))
    return { x, y, semantic: "unconfirmedPosition", field: "x/y or posX/posY" };
  for (const key of ["refreshPos", "pos", "bossPos"]) {
    if (Array.isArray(node[key]) && node[key].length === 2 && node[key].every(Number.isFinite))
      return { x: node[key][0], y: node[key][1], semantic: "unconfirmedPosition", field: key };
  }
  return { x: -1, y: -1, semantic: "missingPosition", field: "" };
}

/// <summary>递归扫描全部表的实际对象结构，不以表名替代字段检查。</summary>
/// <param name="table">来源表。</param>
/// <param name="value">当前对象或数组。</param>
/// <param name="sourcePath">JSON路径。</param>
/// <param name="parents">最近父节点优先的祖先链。</param>
function visit(table, value, sourcePath = "", parents = []) {
  if (!value || typeof value !== "object") return;
  if (Array.isArray(value)) {
    for (let index = 0; index < value.length; index++)
      visit(table, value[index], `${sourcePath}/${index}`, parents);
    return;
  }
  const references = Object.entries(value).filter(([key]) =>
    referencePattern.test(key) || (table === "GodTempleMonsterConfig" && key === "id"));
  const ids = [...new Set(references.flatMap(([key, child]) =>
    monsterIds(child).filter(id => key.toLowerCase() !== "minmapshowids" || monsters.has(id))))];
  if (ids.length && table !== "MonstersConfig") {
    const chain = [value, ...parents];
    const pairs = resolvePairs(chain);
    const position = positionOf(table, value, sourcePath);
    const ownFields = Object.fromEntries(Object.entries(value).filter(([key]) =>
      contextPattern.test(key) || timingPattern.test(key) || positionPattern.test(key) || /^(max|count|num|limit|layer|index|type|bossId|monId|monsterId)$/i.test(key)));
    const inheritedFields = chain.slice(1, 4).map(node => Object.fromEntries(Object.entries(node).filter(([key, child]) =>
      (contextPattern.test(key) || timingPattern.test(key)) && (typeof child !== "object" || Array.isArray(child) && child.length < 30))))
      .filter(node => Object.keys(node).length);
    const source = `${table}${sourcePath}`;
    records.push({ source, table, path: sourcePath, monsterIds: ids, pairs, position, fields: ownFields, inheritedFields });
    sourceCounts[table] = (sourceCounts[table] ?? 0) + 1;
    for (const pair of pairs) {
      for (const monsterId of ids) {
        const config = instances[pair.instanceId];
        const blockers = [];
        if (!monsters.has(monsterId)) blockers.push("固定MonstersConfig缺少该模板");
        if (!pair.instanceId || !pair.sceneId) blockers.push("缺少明确的副本场景绑定");
        if (position.semantic !== "confirmedScenePosition")
          blockers.push(position.semantic === "confirmedUiPosition" ? "pos是UI模型偏移，缺少场景刷新坐标" : "缺少经客户端消费逻辑确认的场景刷新坐标");
        if (!config || ![0, 20].includes(config.type) || config.isPublic !== 1 || config.cross)
          blockers.push("专属副本/非公开/跨服生命周期尚未接通");
        const respawnSeconds = table === "BossPlazeConfig" && Number.isInteger(value.reliveCD) ? value.reliveCD : 0;
        if (!respawnSeconds) blockers.push("缺少已确认单位及触发条件的重生规则");
        if (table === "CityWelfareBossBaseConfig") blockers.push("NewCityCC按actRount/actTime推进福利BOSS，不能全天同时刷新");
        if (table === "DragonGateConfig") blockers.push("位置已由导航确认，普通死亡重生周期尚无证据");
        // 数量缺证据时仅作一条候选标记；只有19条固定Boss广场点能启用。
        candidates.push({
          ...pair, monsterId,
          x: position.semantic === "confirmedScenePosition" ? position.x : -1,
          y: position.semantic === "confirmedScenePosition" ? position.y : -1,
          count: 1, respawnSeconds, enabled: blockers.length === 0,
          blockers, source,
          evidence: table === "BossPlazeConfig"
            ? "主包boosScenePos用于墓碑/寻路；reliveCD经fmtBySec确认秒；单个配置为固定BOSS位置"
            : "候选记录，仅保留已证实引用；count=1不声称原服数量"
        });
      }
    }
  }
  for (const [key, child] of Object.entries(value))
    visit(table, child, `${sourcePath}/${key}`, [value, ...parents]);
}

/// <summary>复核360份地图网格尾部，检查是否隐藏可恢复的静态实体记录。</summary>
/// <returns>按客户端MapData头解析的网格与全零尾部统计。</returns>
async function auditMapTails() {
  const packed = inflateSync(await fs.readFile(path.join(root, mapsFile)));
  const entries = [];
  let offset = 4;
  for (let count = packed.readUInt32BE(0), index = 0; index < count; index++) {
    const length = packed.readUInt16BE(offset);
    offset += 2;
    const name = packed.toString("utf8", offset, offset + length);
    offset += length;
    entries.push({ name, begin: packed.readUInt32BE(offset), end: packed.readUInt32BE(offset + 4) });
    offset += 8;
  }
  const result = { maps: entries.length, withTail: 0, allZeroTail: 0, nonZeroTails: [] };
  for (const entry of entries) {
    const bytes = inflateSync(packed.subarray(offset + entry.begin, offset + entry.end));
    const version = bytes.readUInt32BE(5);
    const nodeOffset = version === 12 || version === 2017 ? 27 : 26;
    const cols = bytes.readUInt32BE(nodeOffset - 8);
    const rows = bytes.readUInt32BE(nodeOffset - 4);
    const tail = bytes.subarray(nodeOffset + cols * rows);
    if (tail.length) {
      result.withTail++;
      if (tail.every(byte => byte === 0)) result.allZeroTail++;
      else result.nonZeroTails.push({ name: entry.name, tailBytes: tail.length });
    }
  }
  return result;
}

// 固定快照全表扫描；生成文件均限制在analysis目录，原始资源只读。
for (const [table, data] of tables) visit(table, data);
const mapTails = await auditMapTails();
const hpAudit = { total: monsters.size, exceedsInt32: 0, noPositiveHp: [] };
for (const [id, template] of Object.entries(tables.get("MonstersConfig"))) {
  const hp = (template.attrs ?? []).filter(attribute => attribute.type === 2)
    .reduce((sum, attribute) => sum + attribute.value, 0);
  if (hp > 2147483647) hpAudit.exceedsInt32++;
  if (!(hp > 0)) hpAudit.noPositiveHp.push(Number(id));
}
const report = {
  sourceClient: mainFile,
  scannedTables: files.length,
  monsterTemplates: monsters.size,
  matchedTables: Object.keys(sourceCounts).length,
  sourceRecords: records.length,
  candidateCount: candidates.length,
  enabledCandidates: candidates.filter(record => record.enabled).length,
  mapTails,
  hpAudit,
  sourceCounts,
  records
};
await fs.writeFile(path.join(directory, "monster-config-sources.json"), JSON.stringify(report, null, 2) + "\n");
await fs.writeFile(path.join(directory, "monster-config-spawn-candidates.json"), JSON.stringify(candidates, null, 2) + "\n");
const lines = [
  "# 全量怪物配置来源审计",
  "",
  `扫描 ${files.length} 张表，匹配 ${report.matchedTables} 张表、${records.length} 条怪物引用记录，生成 ${candidates.length} 条候选；可启用固定点 ${report.enabledCandidates} 条。`,
  "",
  "候选不等于刷新表。每条保留副本、场景、模板、坐标证据与禁用原因；未知坐标用 -1，未知重生用 0。缺证据的 count=1 仅为候选占位，不代表原服数量。",
  "",
  "## 已确认来源",
  "",
  "- BossPlazeConfig：19条固定点，副本261401—261404，type0/public1；261401的5点无cross，其余14点cross=1仍禁用。boosScenePos用于主包墓碑与寻路，reliveCD通过fmtBySec确认秒，原值2400—14400。pos及bossImgPos另属UI，不能使用。运行前仍需服务端按对应地图阻挡验证坐标。",
  "- DragonGateConfig：40条bossPos，由NavDragonGateBossView的MoveCC.myMoveTo(x,y)确认地图坐标；缺死亡重生周期，禁用等待规则证据。",
  "- NewLeadBossConfig / NewLeadEliteBossConfig：scene为[sceneId,fbId,npcId]，bossId/max/refeshTime可关联；pos被modelGroup.x/y使用，属于UI，不能当地图位置。refeshTime另有openDay/refeshTimeChange及活动折减分支。",
  "- CityWelfareBossBaseConfig：50003/7003，39080—39082位于(404,330)，flushTime=120。NewCityCC通过actRount/actTime驱动阶段，不能把三只同时常驻。",
  "- WorldLeaderFlushConfig、FiveRegionBossConfig、MonsterAtkRefConfig、PaTaFubenConfig、CrossPushTowerFbConfig等保留专属/跨服/波次/层数阻塞原因，未伪装成普通全天刷新。",
  "",
  "## 地图二进制复核",
  "",
  `maps.data ${mapTails.maps}张：${mapTails.withTail}张网格后存在尾部，${mapTails.allZeroTail}张尾部全部为零，非零尾部${mapTails.nonZeroTails.length}张。固定主包446988只保存MapData网格起点并按单字节读取，没有尾部实体消费者。尾部不存在可提取的怪物位置。`,
  "",
  "## 生命属性复核",
  "",
  `MonstersConfig共${hpAudit.total}条模板，按attrs中type=2求和，其中${hpAudit.exceedsInt32}条超过Int32.MaxValue，${hpAudit.noPositiveHp.length}条没有正生命。缺正生命模板：${hpAudit.noPositiveHp.join("、")}。运行模块必须拒绝缺正生命模板，不能用默认1点血或裁剪int代替原配置；内部decimal结算，发送仍保持客户端double线类型。`,
  "",
  "## 字段命中统计",
  "",
  "| 来源表 | 怪物引用记录 |",
  "|---|---:|",
  ...Object.entries(sourceCounts).sort((a, b) => b[1] - a[1]).map(([name, count]) => `| ${name} | ${count} |`),
  "",
  "## 输出与限制",
  "",
  "monster-config-sources.json保留递归命中的原始相关字段及最近父级约束；monster-config-spawn-candidates.json提供统一候选格式。显式怪物字段引用即使缺模板也保留并标记；奖励、展示、地图导航中的模板引用仍可能命中，因此只有明确证据记录启用。主包727368明确MonsterType：10领主、11精英、12守卫、24mtEidolon。守卫不得套普通可杀怪生命周期。未编译、启动或测试服务端。"
];
await fs.writeFile(path.join(directory, "monster-config-audit.md"), lines.join("\n") + "\n");
console.log(JSON.stringify({
  scannedTables: report.scannedTables, matchedTables: report.matchedTables,
  sourceRecords: report.sourceRecords, candidateCount: report.candidateCount,
  enabledCandidates: report.enabledCandidates, mapTails
}));
