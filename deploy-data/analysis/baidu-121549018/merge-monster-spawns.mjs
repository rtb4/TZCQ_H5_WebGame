import fsp from "node:fs/promises";
import path from "node:path";
import zlib from "node:zlib";
import crypto from "node:crypto";
import { fileURLToPath } from "node:url";

const directory = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(directory, "../..");
const configDirectory = path.join(directory, "decoded-config/tables");
// --preserve-existing: 读取当前 Data 文件并按 key/source 更新或追加，保留剑气长城等已有条目。
const preserveExisting = process.argv.includes("--preserve-existing");

/// <summary>读取独立JSON数据，不执行抓包脚本或修改原始采集对象。</summary>
/// <param name="file">文件路径。</param><returns>解析后的数据。</returns>
async function json(file) {
  return JSON.parse(await fsp.readFile(file, "utf8"));
}

/// <summary>按客户端2017格式恢复全部共享网格，验证导入快照中的地图对象完整性。</summary>
/// <returns>按地图文件名索引的列优先网格。</returns>
async function grids() {
  // 地图对象由导入快照指定，版本变化后不再使用固定哈希路径。
  const snapshot = await json(path.join(directory, "client-snapshot.json"));
  const maps = snapshot.sources?.maps;
  // 快照缺地图对象时无法校验通行性。
  if (!maps) throw new Error("client_snapshot_maps_missing");
  const packed = await fsp.readFile(path.join(root, "captures/objects", maps.objectPath));
  if (crypto.createHash("sha256").update(packed).digest("hex") !== maps.sha256)
    throw new Error("fixed_map_snapshot_hash_mismatch");
  const bundle = zlib.inflateSync(packed, { maxOutputLength: 64 * 1024 * 1024 });
  let offset = 0;
  const count = bundle.readInt32BE(offset); offset += 4;
  if (count <= 0 || count > 10000) throw new Error("invalid_grid_count");
  const index = [];
  for (let item = 0; item < count; item++) {
    const length = bundle.readUInt16BE(offset); offset += 2;
    const name = bundle.toString("utf8", offset, offset + length); offset += length;
    const begin = bundle.readInt32BE(offset), end = bundle.readInt32BE(offset + 4); offset += 8;
    index.push({ name, begin, end });
  }
  const result = new Map();
  for (const item of index) {
    if (item.begin < 0 || item.end <= item.begin || offset + item.end > bundle.length)
      throw new Error("invalid_grid_segment");
    const bytes = zlib.inflateSync(bundle.subarray(offset + item.begin, offset + item.end),
      { maxOutputLength: 64 * 1024 * 1024 });
    if (bytes.readInt32BE(5) !== 2017) throw new Error("unsupported_grid_format");
    const columns = bytes.readInt32BE(19), rows = bytes.readInt32BE(23);
    if (columns <= 0 || rows <= 0 || columns * rows > bytes.length - 27)
      throw new Error("invalid_grid_dimensions");
    result.set(item.name, { columns, rows, nodes: bytes.subarray(27, 27 + columns * rows) });
  }
  return result;
}

/// <summary>验证整数坐标位于客户端列优先网格的可通行位。</summary>
/// <param name="grid">不可变网格。</param><param name="x">横坐标。</param>
/// <param name="y">纵坐标。</param><returns>是否可通行。</returns>
function walkable(grid, x, y) {
  return grid && Number.isSafeInteger(x) && Number.isSafeInteger(y) && x >= 0 && y >= 0 &&
    x < grid.columns && y < grid.rows && (grid.nodes[x * grid.rows + y] & 1) !== 0;
}

/// <summary>合并真实静态候选与单时点观测，持久化去重、模板、生命周期和网格阻断理由。</summary>
/// <returns>生成源码数据及完整地图覆盖审计。</returns>
async function main() {
  const maps = await grids();
  const monsters = await json(path.join(configDirectory, "MonstersConfig.json"));
  const instances = await json(path.join(configDirectory, "InstanceConfig.json"));
  const scenes = await json(path.join(configDirectory, "ScenesConfig.json"));
  const observed = await json(path.join(directory, "monster-spawn-snapshot.json"));
  const configured = await json(path.join(directory, "monster-config-spawn-candidates.json"));
  const candidates = [
    ...configured.map((entry, index) => ({
      ...entry, key: entry.key ?? `configured:${index + 1}`,
      sourceKind: entry.sourceKind ?? "client-config"
    })),
    ...observed.entries
  ];
  const entries = [], duplicates = [], groupedEntities = [], enabledPoints = new Map();
  for (const original of candidates) {
    const entry = { ...original, blockers: [...(original.blockers ?? [])] };
    const template = monsters[entry.monsterId];
    const instance = instances[entry.instanceId], scene = scenes[entry.sceneId];
    const grid = maps.get(scene?.mapfilename);
    if (!instance?.scenes?.includes(entry.sceneId)) entry.blockers.push("invalid-instance-scene-reference");
    if (!scene || !grid) entry.blockers.push("missing-scene-grid");
    else if (!walkable(grid, entry.x, entry.y)) entry.blockers.push("coordinate-blocked-or-out-of-bounds");
    if (!template) entry.blockers.push("missing-monster-template");
    else {
      const hp = template.attrs?.filter(value => value.type === 2).reduce((sum, value) => sum + value.value, 0);
      if (!Number.isFinite(hp) || hp <= 0 || hp > 7.922816251426433e28)
        entry.blockers.push("invalid-monster-maximum-hp");
      if (template.type === 12) entry.blockers.push("neutral-guard-lifecycle-not-restored");
      if ([3, 6].includes(template.type)) entry.blockers.push("unsupported-template-type");
    }
    if (instance && (![0, 20].includes(instance.type) || instance.isPublic !== 1 || (instance.cross ?? 0) !== 0))
      entry.blockers.push("special-instance-lifecycle-not-restored");
    if (!Number.isSafeInteger(entry.count) || entry.count < 1 || entry.count > 1000 ||
      !Number.isSafeInteger(entry.respawnSeconds) || entry.respawnSeconds < 0 || entry.respawnSeconds > 604800)
      entry.blockers.push("invalid-count-or-respawn-rule");
    entry.blockers = [...new Set(entry.blockers)];
    entry.enabled = entry.enabled === true && entry.blockers.length === 0;
    const identity = `${entry.instanceId}/${entry.sceneId}/${entry.monsterId}/${entry.x}/${entry.y}`;
    const previous = enabledPoints.get(identity);
    if (entry.enabled && previous) {
      if (previous.sourceKind === "observed-placement" && entry.sourceKind === "observed-placement" &&
        previous.evidence.originalHandle !== entry.evidence.originalHandle) {
        // 同一快照同格的不同真实句柄代表多个实体；只有跨来源重叠才去重，不能丢失真实数量。
        previous.count += entry.count;
        previous.coincidentEntities ??= [];
        previous.coincidentEntities.push({ source: entry.source, evidence: entry.evidence });
        groupedEntities.push({ identity, retained: previous.key, grouped: entry.key, source: entry.source });
        continue;
      }
      // 配置排在观测之前；同模板同位置只保留一份，不叠加两个来源的count。
      previous.alternateSources ??= [];
      previous.alternateSources.push(entry.source);
      duplicates.push({ identity, retained: previous.key, ignored: entry.key, source: entry.source });
      continue;
    }
    if (entry.enabled) enabledPoints.set(identity, entry);
    entries.push(entry);
  }
  const pairCounts = new Map();
  for (const entry of entries) {
    if (!entry.enabled) continue;
    const key = `${entry.instanceId}/${entry.sceneId}`;
    pairCounts.set(key, (pairCounts.get(key) ?? 0) + entry.count);
  }
  const mapEntries = [];
  for (const [id, instance] of Object.entries(instances)) {
    for (const sceneId of [...new Set(instance.scenes)]) {
      const scene = scenes[sceneId], grid = maps.get(scene?.mapfilename);
      const pair = `${id}/${sceneId}`;
      mapEntries.push({
        instanceId: Number(id), sceneId, mapName: scene?.mapfilename, instanceType: instance.type,
        columns: grid?.columns ?? 0, rows: grid?.rows ?? 0,
        configuredEntities: pairCounts.get(pair) ?? 0,
        status: pairCounts.has(pair) ? "有来源的本地刷新布置" : "缺少可运行刷新依据；不能判定原服无怪"
      });
    }
  }
  const note = "全量配置候选与历史会话单时点布置的合并目录。配置来源优先，同副本/场景/模板/坐标不重复增加数量。" +
    "观测布置不是原服出生点或全图数量，观测respawnSeconds=15是本地规则。静态候选周期保留其已确认规则。" +
    "未确认专属生命周期、归属实体、守卫、移动位置、阻挡位置保留禁用原因；不伪造未观测地图的数量及出生点。";
  const destination = path.join(root, "src/WebGame.Server/Data/monster-spawns.json");
  let finalEntries = entries;
  let finalNote = note;
  let preservedEntryCount = 0, updatedEntryCount = 0, appendedEntryCount = 0;
  // 增量模式先保留当前文件条目，再用本次提取结果更新或追加，避免丢失剑气长城等已有布置。
  if (preserveExisting) {
    let existingCatalog = null;
    try {
      existingCatalog = JSON.parse(await fsp.readFile(destination, "utf8"));
    } catch (error) {
      if (error.code !== "ENOENT") throw error;
    }
    if (existingCatalog) {
      const existingEntries = Array.isArray(existingCatalog.entries) ? existingCatalog.entries : [];
      const newByKey = new Map(entries.map(entry => [entry.key, entry]));
      const newBySource = new Map(entries
        .filter(entry => entry.sourceKind === "client-config" && entry.source)
        .map(entry => [entry.source, entry]));
      const merged = [];
      const consumed = new Set();
      for (const existing of existingEntries) {
        const byKey = existing.key ? newByKey.get(existing.key) : undefined;
        const bySource = (existing.sourceKind === "client-config" || !existing.sourceKind) && existing.source
          ? newBySource.get(existing.source) : undefined;
        const replacement = byKey ?? bySource;
        // 命中本次候选时用新结果覆盖原条目，否则原样保留。
        if (replacement) {
          if (!consumed.has(replacement.key)) {
            merged.push(replacement);
            consumed.add(replacement.key);
          }
          updatedEntryCount++;
        } else {
          merged.push(existing);
          preservedEntryCount++;
        }
      }
      // 本次新出现、旧文件没有的条目追加到末尾。
      for (const entry of entries) {
        if (!consumed.has(entry.key)) {
          merged.push(entry);
          appendedEntryCount++;
        }
      }
      finalEntries = merged;
      const swordWallSuffix = " 剑气长城36图另使用已批准本地布置：125蛮荒小怪、按档BOSS矩阵及最大连通区位置，详见sword-wall-layout.json；不改变原始禁用候选。";
      // 旧文件含剑气长城条目时保留说明，避免 Data 与 note 不一致。
      if (finalEntries.some(entry => entry.key?.startsWith("sword-wall:")) &&
          !finalNote.includes("sword-wall-layout.json"))
        finalNote += swordWallSuffix;
      await fsp.copyFile(destination, `${destination}.bak`);
    }
  }
  await fsp.writeFile(destination, JSON.stringify({ version: 1, note: finalNote, entries: finalEntries }, null, 2) + "\n");
  const audit = {
    note: finalNote, gridCount: maps.size, mapCount: mapEntries.length,
    sourceCandidateCount: candidates.length, retainedEntryCount: finalEntries.length,
    generatedEntryCount: entries.length, preservedEntryCount, updatedEntryCount, appendedEntryCount,
    enabledEntryCount: entries.filter(entry => entry.enabled).length,
    enabledEntityCount: [...pairCounts.values()].reduce((sum, count) => sum + count, 0),
    enabledMapCount: pairCounts.size, duplicateCount: duplicates.length, duplicates,
    groupedEntityCount: groupedEntities.length, groupedEntities,
    snapshotAudit: {
      entities: observed.entries.length,
      blockedCoordinates: observed.entries.filter(entry =>
        !walkable(maps.get(scenes[entry.sceneId]?.mapfilename), entry.x, entry.y)).length
    },
    maps: mapEntries
  };
  await fsp.writeFile(path.join(directory, "monster-spawn-coverage.json"), JSON.stringify(audit, null, 2) + "\n");
  const markdown = [
    "# 怪物刷新离线覆盖审计", "",
    "用固定配置、原始会话和地图对象生成；未启动服务端、未连接数据库。", "",
    `- 地图网格：${audit.gridCount}；副本场景组合：${audit.mapCount}。`,
    `- 原始候选：${audit.sourceCandidateCount}；启用条目/实体：${audit.enabledEntryCount}/${audit.enabledEntityCount}；覆盖组合：${audit.enabledMapCount}。`,
    `- 观测快照实体：${audit.snapshotAudit.entities}；阻挡或越界：${audit.snapshotAudit.blockedCoordinates}。`,
    `- 同位置重复启用来源：${audit.duplicateCount}；配置来源优先，不叠加数量。`,
    preserveExisting
      ? `- 增量更新：保留 ${preservedEntryCount} 条、更新 ${updatedEntryCount} 条、新增 ${appendedEntryCount} 条。`
      : `- 全量生成：${audit.generatedEntryCount} 条。`, "",
    "## 重建", "",
    "1. `node analysis/baidu-121549018/extract-monster-spawns.mjs`",
    preserveExisting
      ? "2. `node analysis/baidu-121549018/merge-monster-spawns.mjs --preserve-existing`"
      : "2. `node analysis/baidu-121549018/merge-monster-spawns.mjs`", "",
    "第1步只写analysis派生资料。第2步根据静态候选与单时点快照生成或增量更新源码Data/monster-spawns.json及本覆盖报告。", "",
    "## 边界", "", finalNote, "",
    "snapshot内的enabled是观测证据预筛，最终Data文件还排除私有/专属/跨服生命周期和中立守卫。",
    "全量地图状态见monster-spawn-coverage.json；每条候选的来源和阻断在Data/monster-spawns.json保留。",
    "没有可运行刷新依据的地图不填入猜测坐标；本报告不宣称完整复原原服刷新数量和周期。", ""
  ];
  await fsp.writeFile(path.join(directory, "monster-spawn-coverage.md"), markdown.join("\n"));
  console.log(JSON.stringify({
    gridCount: audit.gridCount, mapCount: audit.mapCount, candidates: candidates.length,
    retainedEntries: audit.retainedEntryCount, generatedEntries: audit.generatedEntryCount,
    preservedEntries: preservedEntryCount, updatedEntries: updatedEntryCount, appendedEntries: appendedEntryCount,
    enabledEntries: audit.enabledEntryCount, enabledEntities: audit.enabledEntityCount,
    enabledMaps: audit.enabledMapCount, duplicates: duplicates.length,
    blockedObservedCoordinates: audit.snapshotAudit.blockedCoordinates
  }, null, 2));
}

await main();
