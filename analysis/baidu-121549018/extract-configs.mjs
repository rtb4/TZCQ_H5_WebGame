import fs from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { createHash } from "node:crypto";
import { inflateSync } from "node:zlib";

const analysisDirectory = path.dirname(fileURLToPath(import.meta.url));
// 测试导入可重定向输入根和输出目录，避免覆盖项目内的 decoded-config。
const projectDirectory = path.resolve(process.env.WEBGAME_PROJECT_ROOT || path.resolve(analysisDirectory, "../.."));
const outputDirectory = path.resolve(process.env.WEBGAME_DECODED_CONFIG_DIR || path.join(analysisDirectory, "decoded-config"));
const captureRoot = path.resolve(process.env.WEBGAME_CAPTURE_ROOT || path.join(projectDirectory, "captures"));
const snapshotFile = path.resolve(process.env.WEBGAME_CLIENT_SNAPSHOT ||
  path.join(analysisDirectory, "client-snapshot.json"));
// 由快照决定本次解包的客户端对象，不再固定版本目录和对象哈希。
let snapshot;
try {
  snapshot = JSON.parse(await fs.readFile(snapshotFile, "utf8"));
} catch {
  throw new Error(`无法读取客户端快照 ${snapshotFile}，请先运行 build-client-snapshot.mjs。`);
}
const sourcePins = {
  main: snapshot.sources?.main,
  config: snapshot.sources?.config,
  areas: snapshot.sources?.areas,
  maps: snapshot.sources?.maps
};
const sources = Object.fromEntries(Object.entries(sourcePins)
  .filter(([, pin]) => pin && pin.objectPath)
  .map(([name, pin]) => [name, "objects/" + pin.objectPath]));

/// <summary>读取并核对快照声明的对象，避免混入其他游戏版本。</summary>
/// <param name="name">快照 sources 中的对象名。</param>
/// <returns>对象正文。</returns>
async function readSource(name) {
  const pin = sourcePins[name];
  // 快照缺项时直接报错，不退回任何固定路径。
  if (!pin || !pin.objectPath) throw new Error(`客户端快照缺少 ${name} 对象：${snapshotFile}`);
  const bytes = await fs.readFile(path.join(captureRoot, "objects", pin.objectPath));
  const actual = createHash("sha256").update(bytes).digest("hex");
  // 正文必须与快照哈希一致，拒绝被替换的对象。
  if (actual !== pin.sha256) throw new Error(`对象哈希不符：${sources[name]}`);
  return bytes;
}

/// <summary>按已采集客户端的 AMF3 实现读取配置，不执行游戏 JS。</summary>
class ConfigReader {
  /// <summary>初始化正文、游标和当前对象的引用表。</summary>
  constructor(bytes) {
    this.bytes = bytes;
    this.pos = 0;
    this.objects = [];
    this.strings = [];
    this.traits = [];
  }

  /// <summary>检查读取边界，截断数据明确报错。</summary>
  need(length) {
    if (length < 0 || this.pos + length > this.bytes.length)
      throw new Error(`配置越界：${this.pos}+${length}/${this.bytes.length}`);
  }

  /// <summary>读取一个无符号字节。</summary>
  u8() {
    this.need(1);
    return this.bytes[this.pos++];
  }

  /// <summary>读取大端十六位长度。</summary>
  u16() {
    this.need(2);
    const value = this.bytes.readUInt16BE(this.pos);
    this.pos += 2;
    return value;
  }

  /// <summary>读取大端三十二位长度或偏移。</summary>
  u32() {
    this.need(4);
    const value = this.bytes.readUInt32BE(this.pos);
    this.pos += 4;
    return value;
  }

  /// <summary>读取指定长度的 UTF8 字符串。</summary>
  text(length) {
    this.need(length);
    const value = this.bytes.subarray(this.pos, this.pos + length).toString("utf8");
    this.pos += length;
    return value;
  }

  /// <summary>读取带大端十六位长度的表名或记录键。</summary>
  utf() {
    return this.text(this.u16());
  }

  /// <summary>读取 AMF3 二十九位可变长度整数。</summary>
  u29() {
    let value = 0;
    for (let index = 0; index < 3; index++) {
      const byte = this.u8();
      if (byte < 128) return value * 128 + byte;
      value = value * 128 + (byte & 127);
    }
    return value * 256 + this.u8();
  }

  /// <summary>读取 AMF3 字符串或其引用。</summary>
  string() {
    const header = this.u29();
    if (!(header & 1)) {
      if ((header >> 1) >= this.strings.length) throw new Error("无效字符串引用");
      return this.strings[header >> 1];
    }
    const length = header >> 1;
    if (!length) return "";
    const value = this.text(length);
    this.strings.push(value);
    return value;
  }

  /// <summary>读取大端双精度浮点数。</summary>
  double() {
    this.need(8);
    const value = this.bytes.readDoubleBE(this.pos);
    this.pos += 8;
    return value;
  }

  /// <summary>读取客户端实际使用的 AMF3 类型，未知类型不静默跳过。</summary>
  value(depth = 0) {
    if (depth > 150) throw new Error("配置嵌套过深");
    const type = this.u8();
    switch (type) {
      case 0: return undefined;
      case 1: return null;
      case 2: return false;
      case 3: return true;
      case 4: return this.u29() << 3 >> 3;
      case 5: return this.double();
      case 6: return this.string();
      case 7: return this.text(this.u32());
      case 8: {
        const header = this.u29();
        if (!(header & 1)) return this.objects[header >> 1];
        const value = new Date(this.double());
        this.objects.push(value);
        return value;
      }
      case 9: {
        const header = this.u29();
        if (!(header & 1)) return this.objects[header >> 1];
        const count = header >> 1;
        let key = this.string();
        // 沿用客户端实现：数组不登记对象引用，关联数组保留字符串键。
        if (!key) {
          const result = [];
          for (let index = 0; index < count; index++) result.push(this.value(depth + 1));
          return result;
        }
        const result = Object.create(null);
        while (key) {
          result[key] = this.value(depth + 1);
          key = this.string();
        }
        for (let index = 0; index < count; index++) result[index] = this.value(depth + 1);
        return result;
      }
      case 10: {
        // 客户端在读取引用头之前登记对象；不能改用标准库的引用编号。
        const result = Object.create(null);
        this.objects.push(result);
        const header = this.u29();
        if (!(header & 1)) return this.objects[header >> 1];
        let trait;
        if ((header & 3) === 1) {
          trait = this.traits[header >> 2];
          if (!trait) throw new Error("无效类型引用");
        } else {
          trait = {
            external: !!(header & 4), dynamic: !!(header & 8),
            className: this.string(), keys: []
          };
          this.traits.push(trait);
          for (let index = 0; index < (header >> 4); index++) trait.keys.push(this.string());
        }
        if (trait.external) return this.value(depth + 1);
        for (const key of trait.keys) result[key] = this.value(depth + 1);
        if (trait.dynamic) {
          let key = this.string();
          while (key) {
            result[key] = this.value(depth + 1);
            key = this.string();
          }
        }
        return result;
      }
      case 11:
      case 12: {
        const header = this.u29();
        if (!(header & 1)) return this.objects[header >> 1];
        const length = header >> 1;
        this.need(length);
        const value = type === 11
          ? this.text(length) : this.bytes.subarray(this.pos, this.pos + length);
        if (type === 12) this.pos += length;
        this.objects.push(value);
        return value;
      }
      default: throw new Error(`未知 AMF 类型 ${type}，位置 ${this.pos - 1}`);
    }
  }

  /// <summary>读取一个完整对象后清空引用表，与客户端 clean 保持一致。</summary>
  object() {
    const value = this.value();
    this.objects = [];
    this.strings = [];
    this.traits = [];
    return value;
  }
}

/// <summary>按延迟记录封装读取对象，并验证每条记录完整消费。</summary>
function readLazyEntries(reader) {
  const count = reader.u16();
  const entries = Object.create(null);
  for (let index = 0; index < count; index++) {
    const key = reader.utf();
    const length = reader.u32();
    reader.need(length);
    const child = new ConfigReader(reader.bytes.subarray(reader.pos, reader.pos + length));
    entries[key] = child.object();
    if (child.pos !== length) throw new Error(`记录 ${key} 存在未解析尾部`);
    reader.pos += length;
  }
  if (reader.pos !== reader.bytes.length) throw new Error("配置分段存在未解析尾部");
  return entries;
}

/// <summary>解码普通命名对象包或按记录延迟读取的配置包。</summary>
function decodeSection(bytes, section, specialNames) {
  const plain = inflateSync(bytes.subarray(section.offset, section.offset + section.length));
  const reader = new ConfigReader(plain);
  if (specialNames.has(section.name)) return readLazyEntries(reader);
  const count = reader.u16();
  const entries = Object.create(null);
  for (let index = 0; index < count; index++) {
    const name = reader.utf();
    entries[name] = reader.object();
  }
  if (reader.pos !== plain.length) throw new Error(`分段 ${section.name} 存在未解析尾部`);
  return entries[section.name] ?? entries;
}

/// <summary>按客户端表深度恢复双下划线字段的映射值。</summary>
function resolveReferences(value, depth, map, missing) {
  if (depth > 0 && value && typeof value === "object") {
    return Object.fromEntries(Object.entries(value)
      .map(([key, child]) => [key, resolveReferences(child, depth - 1, map, missing)]));
  }
  if (!value || typeof value !== "object" || Array.isArray(value)) return value;
  const result = Object.create(null);
  for (const [key, child] of Object.entries(value)) {
    const match = /__(\w+)$/.exec(key);
    if (!match) result[key] = child;
    else if (map && Object.hasOwn(map, String(child))) result[match[1]] = map[child];
    else {
      missing.push({ key, reference: child });
      result[key] = child;
    }
  }
  return result;
}

/// <summary>按声明的索引深度枚举业务记录，区分分组数量和记录数量。</summary>
function rowsAt(value, depth, prefix = []) {
  if (depth <= 0) return [{ key: prefix.join("/"), value }];
  return Object.entries(value ?? {})
    .flatMap(([key, child]) => rowsAt(child, depth - 1, [...prefix, key]));
}

/// <summary>仅向分析输出目录写入导出结果，不更改原始采集文件。</summary>
async function writeJson(relativePath, value, pretty = true) {
  const file = path.join(outputDirectory, relativePath);
  await fs.mkdir(path.dirname(file), { recursive: true });
  await fs.writeFile(file, JSON.stringify(value, null, pretty ? 2 : undefined) + "\n", "utf8");
}

/// <summary>导出地图索引与尺寸，保留尚未解释的网格尾部长度。</summary>
function decodeMapIndex(packed) {
  const plain = inflateSync(packed);
  const reader = new ConfigReader(plain);
  const count = reader.u32();
  const index = [];
  for (let entry = 0; entry < count; entry++)
    index.push({ name: reader.utf(), begin: reader.u32(), end: reader.u32() });
  const baseOffset = reader.pos;
  return index.map(entry => {
    if (entry.end <= entry.begin || baseOffset + entry.end > plain.length)
      throw new Error(`地图分段越界：${entry.name}`);
    const bytes = inflateSync(plain.subarray(baseOffset + entry.begin, baseOffset + entry.end));
    const map = new ConfigReader(bytes);
    map.need(9);
    map.pos = 5;
    const version = map.u32();
    const cellWidth = map.u8();
    const cellHeight = version === 12 || version === 2017 ? map.u8() : cellWidth;
    const width = map.u32(), height = map.u32(), col = map.u32(), row = map.u32();
    return {
      ...entry, version, cellWidth, cellHeight, width, height, col, row,
      nodeOffset: map.pos, remainingBytes: bytes.length - map.pos,
      expectedNodeBytes: col * row,
      // 只导出源码证实的头信息，不把尾部扩展数据声称为完整寻路格式。
      extraBytes: bytes.length - map.pos - col * row
    };
  });
}

/// <summary>解析本次导入快照，导出全部配置和可复核的分类索引。</summary>
/// <returns>全部配置导出完成的任务；格式变化时明确报错，不执行主包代码。</returns>
async function extract() {
  const main = (await readSource("main")).toString("utf8");
  const config = await readSource("config");
  const header = new ConfigReader(config);
  const specialNames = new Set(header.utf().split(","));
  const count = header.u16();
  const sections = [];
  for (let index = 0; index < count; index++) {
    const name = header.utf();
    const length = header.u32();
    header.need(length);
    sections.push({ name, offset: header.pos, length });
    header.pos += length;
  }
  if (header.pos !== config.length) throw new Error("主配置包未完整消费");
  // 按导出名称定位，避免打包器重新编号模块后无法解包；禁止 eval 游戏脚本。
  const globalStart = main.search(/\.GlobalConfig\s*=\s*void 0/);
  if (globalStart < 0) throw new Error("未找到 GlobalConfig 模块");
  const globalTail = main.slice(globalStart);
  const boundary = /\},\d+:\(/.exec(globalTail);
  const globalModule = boundary ? globalTail.slice(0, boundary.index + 1) : globalTail;
  const depthText = /[A-Za-z_$][\w$]*\.keys\s*=\s*(\{[^{};]*\})\s*,/.exec(globalModule)?.[1];
  if (!depthText) throw new Error("未找到配置索引深度");
  const depths = Object.fromEntries([...depthText.matchAll(/(\w+):(\d+)/g)]
    .map(match => [match[1], Number(match[2])]));
  const decoded = new Map(sections.map(section =>
    [section.name, decodeSection(config, section, specialNames)]));
  const inventory = [];
  for (const section of sections) {
    const isMap = section.name.endsWith("_map");
    const depth = isMap ? 0 : depths[section.name] ?? 0;
    const missing = [];
    const data = isMap ? decoded.get(section.name) : resolveReferences(
      decoded.get(section.name), depth, decoded.get(section.name + "_map"), missing);
    const rows = rowsAt(data, depth);
    const file = `${isMap ? "maps" : "tables"}/${section.name}.json`;
    await writeJson(file, data, false);
    inventory.push({
      name: section.name, file, ...section, kind: isMap ? "reference-map" : "table",
      depth, topLevelKeys: Object.keys(data ?? {}).length, records: rows.length,
      fields: [...new Set(rows.flatMap(row =>
        row.value && typeof row.value === "object" ? Object.keys(row.value) : []))].sort(),
      missingReferences: missing
    });
  }
  const areas = readLazyEntries(new ConfigReader(inflateSync(await readSource("areas"))));
  const mapIndex = decodeMapIndex(await readSource("maps"));
  await writeJson("ScenesAreaConfig.json", areas);
  await writeJson("map-index.json", mapIndex);
  const areaStats = { scenes: Object.keys(areas).length, translators: 0, born: 0, npcs: 0 };
  for (const area of Object.values(areas)) {
    areaStats.translators += (area.translator ?? []).length;
    areaStats.born += (area.born ?? []).length;
    areaStats.npcs += (area.npc ?? []).length;
  }
  // 将未恢复的引用数同时写入清单，供导入脚本的最终报告读取。
  const missingReferences = inventory.reduce((sum, item) => sum + item.missingReferences.length, 0);
  await writeJson("inventory.json", {
    generatedAt: new Date().toISOString(), clientVersion: snapshot.version, sources, sections: count,
    tables: inventory.filter(item => item.kind === "table").length,
    referenceMaps: inventory.filter(item => item.kind === "reference-map").length,
    areaStats, mapFiles: mapIndex.length, missingReferences,
    notes: [
      "表内容来自本地客户端配置；记录数不表示正式服全部启用。",
      "已恢复 __字段 引用；maps 目录保留原映射值。",
      "未注入客户端类构造器默认值；缺失字段不能一律解释为零。",
      "AMF 引用规则沿用该客户端实现；不是通用 AMF 解码器。",
      "born 不能直接解释为怪物刷新点。",
      "地图已解码索引与头部；未全面解释寻路网格尾部扩展。",
      "未还原服务端脚本、动态活动状态、完整掉落概率或全地图刷怪规则。"
    ],
    inventory
  });
  console.log(JSON.stringify({ sections: count, areaStats, mapFiles: mapIndex.length,
    missingReferences, outputDirectory }, null, 2));
}

await extract();
