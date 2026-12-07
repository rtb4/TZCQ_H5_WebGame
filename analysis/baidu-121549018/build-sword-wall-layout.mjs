import fs from "node:fs/promises";
import path from "node:path";
import { inflateSync } from "node:zlib";
import { fileURLToPath } from "node:url";

const directory = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(directory, "../..");
const data = path.join(root, "src/WebGame.Server/Data");
const fixedMaps = "captures/objects/03/039fc2d85e3ec7f4cdf2cb16d5b782bdb5a8459e8a054d68fef3a850691a5533.data";
const tables = path.join(directory, "decoded-config/tables");
const sub = JSON.parse(await fs.readFile(path.join(tables, "SwordWallSubConfig.json"), "utf8"));
const scenes = JSON.parse(await fs.readFile(path.join(tables, "ScenesConfig.json"), "utf8"));
const monsters = JSON.parse(await fs.readFile(path.join(tables, "MonstersConfig.json"), "utf8"));
const areas = JSON.parse(await fs.readFile(path.join(directory, "decoded-config/ScenesAreaConfig.json"), "utf8"));
const packed = inflateSync(await fs.readFile(path.join(root, fixedMaps)));
const index = [];
let offset = 4;
for (let n = packed.readUInt32BE(0), i = 0; i < n; i++) {
    const length = packed.readUInt16BE(offset);
    offset += 2;
    const name = packed.toString("utf8", offset, offset + length);
    offset += length;
    index.push({ name, begin: packed.readUInt32BE(offset), end: packed.readUInt32BE(offset + 4) });
    offset += 8;
}

/// <summary>读取固定地图列优先网格；仅解压离线对象，不访问网络或游戏进程。</summary>
/// <param name="name">原始地图名。</param><returns>真实网格和通行函数。</returns>
function grid(name) {
    const part = index.find(row => row.name === name);
    if (!part) throw new Error("Missing fixed map: " + name);
    const bytes = inflateSync(packed.subarray(offset + part.begin, offset + part.end));
    if (bytes.readUInt32BE(5) !== 2017) throw new Error("Unexpected grid format");
    const columns = bytes.readUInt32BE(19), rows = bytes.readUInt32BE(23);
    const walk = (x, y) => x >= 0 && y >= 0 && x < columns && y < rows &&
        (bytes[27 + x * rows + y] & 1) !== 0;
    return { columns, rows, walk };
}

/// <summary>按客户端八方向仅核目标格的规则寻找最大可达连通区，不跨阻挡补造位置。</summary>
/// <param name="map">真实网格。</param><returns>最大区域的全部格，稳定按扫描顺序处理并列。</returns>
function largestRegion(map) {
    const visited = new Uint8Array(map.columns * map.rows);
    let largest = [];
    for (let x = 0; x < map.columns; x++) {
        for (let y = 0; y < map.rows; y++) {
            const start = x * map.rows + y;
            if (visited[start] || !map.walk(x, y)) continue;
            const region = [[x, y]];
            visited[start] = 1;
            for (let cursor = 0; cursor < region.length; cursor++) {
                const [cx, cy] = region[cursor];
                for (let dx = -1; dx <= 1; dx++) for (let dy = -1; dy <= 1; dy++) {
                    const nx = cx + dx, ny = cy + dy, key = nx * map.rows + ny;
                    if ((!dx && !dy) || !map.walk(nx, ny) || visited[key]) continue;
                    visited[key] = 1;
                    region.push([nx, ny]);
                }
            }
            if (region.length > largest.length) largest = region;
        }
    }
    if (largest.length < 140) throw new Error("Largest region cannot hold complete local layout");
    return largest;
}

/// <summary>固定种子打散可达格，使同一配置重新生成保持完全一致。</summary>
/// <param name="points">独立候选格。</param><param name="seed">场景号。</param><returns>打散副本。</returns>
function shuffled(points, seed) {
    const result = points.slice();
    let state = seed >>> 0;
    for (let i = result.length - 1; i > 0; i--) {
        state = (Math.imul(state, 1664525) + 1013904223) >>> 0;
        const j = state % (i + 1);
        [result[i], result[j]] = [result[j], result[i]];
    }
    return result;
}

/// <summary>按最小格距逐级降档选择唯一位置，保留完整125小怪且不把走动历史合并为密度。</summary>
/// <param name="region">入口可达候选。</param><param name="entry">入口。</param>
/// <param name="count">完整实体数。</param><param name="seed">稳定场景种子。</param><returns>固定布局。</returns>
function positions(region, entry, count, seed) {
    const ordered = shuffled(region, seed);
    const selected = [];
    const used = new Set();
    for (const separation of [10, 8, 6, 4, 2, 1]) {
        for (const point of ordered) {
            if (selected.length === count) return selected;
            const key = point.join("/");
            if (used.has(key) || Math.max(Math.abs(point[0] - entry[0]), Math.abs(point[1] - entry[1])) < 7)
                continue;
            if (selected.some(other =>
                Math.max(Math.abs(point[0] - other[0]), Math.abs(point[1] - other[1])) < separation))
                continue;
            used.add(key);
            selected.push(point);
        }
    }
    if (selected.length !== count) throw new Error("Cannot place complete local population");
    return selected;
}

const matrix = [[1, 1, 2, 4], [2, 4, 3, 8], [4, 4, 4, 8], [4, 4, 4, 8],
    [4, 4, 4, 8], [1, 1, 1, 8], [1, 1, 1, 8], [1, 1, 1, 8], [1, 1, 1, 8]];
const derived = {
    version: 1,
    note: "已批准本地规则，不声称原服数量或坐标。固定客户端只证实场景/BOSS模板；怪物+1/+2/+3的三种蛮荒小怪绑定为本地约定。每图125只=42/42/41，BOSS数见matrix；全部位置在真实网格最大连通区，缺born使用该区中心。BOSS周期7200/9000/10800秒，小怪15秒。原216条禁用候选不启用。",
    fixedMaps, matrix, scenes: {}, entries: []
};
const report = {
    kind: "offline-layout-static-review",
    note: "仅离线配置及网格一致性审查；未编译、启动或测试游戏项目，未连接数据库。",
    matrix,
    scenes: [],
    totals: {}
};

for (const row of Object.values(sub).sort((a, b) => a.id - b.id)) {
    const [scene, instance] = row.scene, boss = row.boosId;
    const tier = Math.floor((row.id - 1) / 4), layer = (row.id - 1) % 4;
    const mapName = scenes[scene].mapfilename;
    const map = grid(mapName), region = largestRegion(map);
    const center = region.reduce((sum, point) => [sum[0] + point[0], sum[1] + point[1]], [0, 0])
        .map(value => value / region.length);
    region.sort((a, b) => ((a[0] - center[0]) ** 2 + (a[1] - center[1]) ** 2) -
        ((b[0] - center[0]) ** 2 + (b[1] - center[1]) ** 2) || a[0] - b[0] || a[1] - b[1]);
    const born = areas[scene].born.find(point => point.id === 0 && map.walk(point.posX, point.posY));
    const entry = born ? [born.posX, born.posY] : region[0];
    if (!region.some(point => point[0] === entry[0] && point[1] === entry[1]))
        throw new Error("Configured born outside largest reachable region");
    const bossCount = matrix[tier][layer], respawn = tier === 0 ? 7200 : tier === 1 ? 9000 : 10800;
    const small = [boss + 1, boss + 2, boss + 3];
    for (const id of small)
        if (monsters[id]?.type !== 11 || !monsters[id].name.startsWith("蛮荒"))
            throw new Error("Local small-monster mapping is not a real barbarian template: " + id);
    const points = positions(region, entry, bossCount + 125, scene);
    derived.scenes[scene] = {
        instanceId: instance, sceneId: scene, mapName, entry,
        entrySource: born ? "client-born0" : "local-largest-region-center",
        reachableCells: region.length, bossId: boss, bossCount, smallMonsterIds: small,
        smallCounts: [42, 42, 41], bossRespawnSeconds: respawn, smallRespawnSeconds: 15
    };
    for (let i = 0; i < points.length; i++) {
        const isBoss = i < bossCount, smallIndex = i - bossCount;
        const monster = isBoss ? boss : small[smallIndex < 42 ? 0 : smallIndex < 84 ? 1 : 2];
        derived.entries.push({
            key: `sword-wall:${scene}:${isBoss ? "boss" : "small"}:${isBoss ? i + 1 : smallIndex + 1}`,
            instanceId: instance, sceneId: scene, monsterId: monster, x: points[i][0], y: points[i][1],
            count: 1, respawnSeconds: isBoss ? respawn : 15, enabled: true, blockers: [],
            source: `sword-wall-layout.json/scenes/${scene}`,
            sourceKind: "sword-wall-local",
            evidence: "用户批准的本地数量、模板绑定、网格布置与周期；非原服刷新点实录"
        });
    }
    // 同一份真实连通区核验全部派生落点；报告写入仓库供交付静态复核。
    const reachable = new Set(region.map(point => point.join("/")));
    const local = derived.entries.filter(item => item.sceneId === scene);
    const unique = new Set(local.map(item => `${item.x}/${item.y}`));
    const actualBosses = local.filter(item => item.monsterId === boss);
    const actualSmall = small.map(id => local.filter(item => item.monsterId === id).length);
    const minimumEntryDistance = Math.min(...local.map(item =>
        Math.max(Math.abs(item.x - entry[0]), Math.abs(item.y - entry[1]))));
    if (instance !== scene + 225000 || unique.size !== local.length ||
        actualBosses.length !== bossCount || actualSmall.join("/") !== "42/42/41" ||
        minimumEntryDistance < 7 || !map.walk(...entry) || !reachable.has(entry.join("/")) ||
        local.some(item => !reachable.has(`${item.x}/${item.y}`) || !map.walk(item.x, item.y) ||
            item.count !== 1 || !item.enabled || !monsters[item.monsterId] ||
            item.respawnSeconds !== (item.monsterId === boss ? respawn : 15)))
        throw new Error("Static layout validation failed: " + scene);
    report.scenes.push({
        configId: row.id, tier: 4001 + tier, layer: ["一层", "二层", "三层", "禁地"][layer],
        matrixRowIndex: tier, matrixColumnIndex: layer,
        sceneId: scene, instanceId: instance, bossId: boss, bossCount,
        observedAliveLowerBound: scene === 36209 ? 0 : bossCount,
        countSource: scene === 36209 ? "local-supplement-two" : "S32/57-observed-alive-lower-bound",
        smallMonsterIds: small, smallCounts: actualSmall, total: local.length,
        bossRespawnSeconds: respawn, smallRespawnSeconds: 15,
        entry, entrySource: derived.scenes[scene].entrySource,
        reachableCells: region.length, uniquePositions: unique.size, minimumEntryDistance,
        connected: true, walkable: true
    });
}

// 仅替换本工具自己的派生键，保留所有原始候选及其他模块布置。
const destination = path.join(data, "monster-spawns.json");
const catalog = JSON.parse(await fs.readFile(destination, "utf8"));
catalog.entries = catalog.entries.filter(row => !row.key.startsWith("sword-wall:")).concat(derived.entries);
const suffix = " 剑气长城36图另使用已批准本地布置：125蛮荒小怪、按档BOSS矩阵及最大连通区位置，详见sword-wall-layout.json；不改变原始禁用候选。";
if (!catalog.note.includes("sword-wall-layout.json")) catalog.note += suffix;
const keys = new Set(derived.entries.map(row => row.key));
if (report.scenes.length !== 36 || keys.size !== derived.entries.length ||
    derived.entries.length !== 4629 || catalog.entries.filter(row => row.key.startsWith("sword-wall:")).length !== 4629)
    throw new Error("Static layout totals or stable keys are inconsistent");
report.totals = {
    scenes: report.scenes.length, entities: derived.entries.length, uniqueKeys: keys.size,
    bosses: report.scenes.reduce((sum, row) => sum + row.bossCount, 0),
    small: report.scenes.reduce((sum, row) => sum + row.smallCounts.reduce((a, b) => a + b, 0), 0),
    disabledOriginalCandidates: catalog.entries.filter(row => !row.key.startsWith("sword-wall:") &&
        Object.hasOwn(derived.scenes, row.sceneId) && !row.enabled).length
};
await fs.writeFile(path.join(data, "sword-wall-layout.json"), JSON.stringify(derived, null, 2) + "\n");
await fs.writeFile(destination, JSON.stringify(catalog, null, 2) + "\n");
await fs.writeFile(path.join(directory, "sword-wall-layout-static-review.json"), JSON.stringify(report, null, 2) + "\n");
console.log(JSON.stringify(report.totals));
