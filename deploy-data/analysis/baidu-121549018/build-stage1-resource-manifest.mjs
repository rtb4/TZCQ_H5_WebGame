import fs from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { createHash } from "node:crypto";

const analysisRoot = path.dirname(fileURLToPath(import.meta.url));
const projectRoot = path.resolve(analysisRoot, "../..");
const output = path.join(analysisRoot, "stage1-resource-supplement.jsonl");
const versionObject = path.join(projectRoot,
    "captures/objects/31/31aba563e784320665532433282394234d6c6d1971c080c16a4d2b535c73b079.json");
const dataRoot = path.join(projectRoot, "src/WebGame.Server/bin/Release/net10.0-windows/Data");
const candidates = new Map();

/// <summary>只读取离线 JSON，不执行客户端、连接数据库或发起网络请求。</summary>
/// <param name="file">现有配置文件。</param>
/// <returns>解析后的配置。</returns>
async function readJson(file) {
    return JSON.parse((await fs.readFile(file, "utf8")).replace(/^\uFEFF/, ""));
}

// 固定当前分析版本；零版本是版本表缺省行为，不借用其他版本填补资源。
const versionBytes = await fs.readFile(versionObject);
if (createHash("sha256").update(versionBytes).digest("hex") !== path.basename(versionObject, ".json")) {
    throw new Error("Fixed version table hash mismatch.");
}
const versions = JSON.parse(versionBytes.toString("utf8"));
const maps = await readJson(path.join(analysisRoot, "decoded-config/map-index.json"));
const appearances = await readJson(path.join(analysisRoot, "decoded-config/tables/AppearanceConfig.json"));
const appearanceBase = await readJson(path.join(analysisRoot, "decoded-config/tables/AppearanceBaseConfig.json"));
const areas = await readJson(path.join(analysisRoot, "decoded-config/ScenesAreaConfig.json"));
const npcs = await readJson(path.join(analysisRoot, "decoded-config/tables/NpcBaseConfig.json"));

/// <summary>按固定版本表构造白名单静态候选，保存依据并按完整地址去重。</summary>
/// <param name="relative">不含版本目录的原始资源路径。</param>
/// <param name="source">来自配置、客户端或缺失日志的依据。</param>
function add(relative, source) {
    if (!/^(map|res)\/[A-Za-z0-9_./-]+\.(jpg|png|json)$/.test(relative) ||
        relative.split("/").some(segment => segment === "." || segment === "..")) {
        throw new Error("Unexpected resource path: " + relative);
    }
    const version = String(versions[relative] || 0);
    if (!/^\d+$/.test(version)) throw new Error("Invalid resource version: " + relative);
    const url = `https://res.tzcq.longget.com/h32/${version}/${relative}`;
    if (!candidates.has(url)) {
        candidates.set(url, {
            relativePath: relative, version, url,
            mirrorPath: `h32/${version}/${relative}`,
            sources: [], preferred: true, status: "candidate"
        });
    }
    const sources = candidates.get(url).sources;
    if (!sources.includes(source)) sources.push(source);
}

// 348809 MapViewBg：512x256 像素，文件名先行后列；不是网格坐标，也不是正方形切片。
const map = maps.find(item => item.name === "map10076");
if (!map || map.width !== 7938 || map.height !== 5088) {
    throw new Error("Map dimensions do not match the fixed stage-one snapshot.");
}
for (let row = 0; row < Math.ceil(map.height / 256); row++) {
    for (let col = 0; col < Math.ceil(map.width / 512); col++) {
        add(`map/${map.name}/image/${row}_${col}.jpg`, "stage1MapTiles:348809");
    }
}

// 当前服务端 coat=1010002，与配置 defaultBody 一致；五方向镜像，第一阶段只站立、跑步、走路。
if (appearanceBase.defaultBody !== 1010002 || appearances[1010002]?.fileName !== "body10002") {
    throw new Error("Default body does not match the stage-one server.");
}
for (const sex of [0, 1]) {
    for (let direction = 0; direction <= 4; direction++) {
        for (const action of ["s", "r", "w"]) {
            add(`res/body/body10002_${sex}_${direction}${action}.json`, "stage1Body:748570");
        }
    }
}

// 782189 createNpcEntity：静态 NPC 用区域方向与配置 action，保留五个真实外观。
for (const placement of areas[7001].npc) {
    const npc = npcs[placement.npcId];
    if (!npc || npc.actType !== 0 || !/^\d+$/.test(npc.avatar) ||
        !Number.isInteger(placement.dir) || placement.dir < 0 || placement.dir > 7 ||
        !/^[srw]$/.test(npc.action)) {
        throw new Error("Unsupported stage-one NPC configuration: " + placement.npcId);
    }
    const direction = placement.dir > 4 ? 8 - placement.dir : placement.dir;
    add(`res/monster/monster${npc.avatar}_${direction}${npc.action}.json`, "stage1Npc:782189");
}
add("res/load_Reel.png", "stage1MissingLog");
add("res/eff/role_eff_dragon201.json", "stage1MissingLog");
add("res/eff/role_eff_dragon301.json", "stage1MissingLog");

// 缺失记录只用于补充静态路径；不读取网络认证日志，不改写运行中的诊断文件。
try {
    const missing = await fs.readFile(path.join(dataRoot, "missing-resources.jsonl"), "utf8");
    const missingLines = missing.split(/\r?\n/);
    for (let index = 0; index < missingLines.length; index++) {
        const line = missingLines[index];
        if (!line.trim()) continue;
        let record;
        try {
            record = JSON.parse(line);
        } catch (error) {
            // 服务端可能仍在追加末行；只忽略未完成的尾行，完整坏行仍应明确报错。
            if (error instanceof SyntaxError && index === missingLines.length - 1) break;
            throw error;
        }
        const match = /^\/h32\/\d+\/((?:map|res)\/[A-Za-z0-9_./-]+\.(?:jpg|png|json))$/.exec(record.path);
        if (match) add(match[1], "stage1MissingLog");
    }
} catch (error) {
    if (error.code !== "ENOENT") throw error;
}

// 这些目录的版本条目也带入下载器，递归图集图片按各自版本下载。
const prefixes = ["map/map10076/", "res/body/body10002_", "res/eff/role_eff_dragon201",
    "res/eff/role_eff_dragon301", "res/monster/monster130004", "res/monster/monster130008",
    "res/monster/monster130001", "res/monster/monster130011", "res/monster/monster130027"];
for (const relative of Object.keys(versions)) {
    if (prefixes.some(prefix => relative.startsWith(prefix))) add(relative, "versionMap");
}

const lines = [...candidates.values()].sort((a, b) => a.url.localeCompare(b.url));
await fs.writeFile(output, lines.map(item => JSON.stringify(item)).join("\n") + "\n", "utf8");
console.log(JSON.stringify({ file: output, candidates: lines.length,
    mapTiles: Math.ceil(map.width / 512) * Math.ceil(map.height / 256) }));
