import fs from "node:fs/promises";
import { createReadStream } from "node:fs";
import readline from "node:readline";
import path from "node:path";
import { createHash } from "node:crypto";
import { fileURLToPath } from "node:url";

const analysisDirectory = path.dirname(fileURLToPath(import.meta.url));
// 允许测试或其它采集目录重定向输入与输出，不修改原始采集文件。
const projectDirectory = path.resolve(process.env.WEBGAME_PROJECT_ROOT || path.resolve(analysisDirectory, "../.."));
const options = parseOptions(process.argv.slice(2));
const captureRoot = path.resolve(options.capture || path.join(projectDirectory, "captures"));
const objectsRoot = path.join(captureRoot, "objects");
const snapshotPath = path.resolve(options.output || path.join(analysisDirectory, "client-snapshot.json"));
const baselinePath = path.resolve(options.baseline || path.join(analysisDirectory, "protocol-baseline.json"));
const diffPath = path.resolve(options.log || path.join(analysisDirectory, "protocol-diff.log"));
const initBaseline = options["init-baseline"] === true;
const forcedVersion = options.version ? String(options.version) : "";

// 启动必需的四个业务对象，名称同时作为快照 sources 的键。
const sourceKeys = [
  { name: "main", key: "main.min.js" },
  { name: "config", key: "resource/cfg/config.cfg" },
  { name: "areas", key: "resource/cfg/ScenesAreaConfig.cfg" },
  { name: "maps", key: "map/maps.data" }
];
// 客户端启动还会直接请求这些对象，与服务端钉住清单保持一致。
const extraPinKeys = ["lib.min.js", "thm.min.js", "resource/default.res.json", "gameEui.cfg"];
// 扫描索引前先按文本过滤，避免逐行解析上GB的无关资源记录。
const indexMarkers = ["main.min.js", "lib.min.js", "thm.min.js", "gameEui.cfg",
  "ScenesAreaConfig.cfg", "/resource/cfg/config.cfg", "resource/default.res.json", "maps.data"];

/// <summary>解析 `--名称 值` 与布尔开关，未给出的项由调用方使用默认路径。</summary>
/// <param name="args">命令行参数（不含 node 与脚本名）。</param>
/// <returns>以参数名为键的选项表。</returns>
function parseOptions(args) {
  const result = {};
  for (let index = 0; index < args.length; index++) {
    const name = args[index].replace(/^--/, "");
    const next = args[index + 1];
    // 布尔开关没有跟值，其余参数必须带一个值。
    if (next === undefined || next.startsWith("--")) result[name] = true;
    else { result[name] = next; index++; }
  }
  return result;
}

/// <summary>判断索引行是否可能与本次快照有关，减少大文件解析量。</summary>
/// <param name="line">原始 JSONL 行。</param>
/// <returns>是否需要继续解析该行。</returns>
function mayContainTarget(line) {
  // 只关心固定资源站的 h32 路径，其它站点不参与快照。
  if (!line.includes("/h32/")) return false;
  // 版本表路径形如 /h32/<版本>/<版本>.json，用反向引用识别。
  if (/\/h32\/(\d+)\/\1\.json/.test(line)) return true;
  return indexMarkers.some(marker => line.includes(marker));
}

/// <summary>校验 206 分段响应是否为完整正文，避免把半个文件当作资源。</summary>
/// <param name="response">采集记录中的响应元数据。</param>
/// <param name="length">磁盘正文长度。</param>
/// <returns>是否为可用的完整响应。</returns>
function isCompleteResponse(response, length) {
  // 缺少响应元数据或正文长度无效时不能判定为完整。
  if (!response || length <= 0) return false;
  const status = Number(response.status);
  // 200 表示完整响应，直接接受。
  if (status === 200) return true;
  // 只有从头到尾覆盖全文件的 206 才算完整。
  if (status !== 206 || !response.headers) return false;
  const rangeText = Object.entries(response.headers)
    .find(([key]) => key.toLowerCase() === "content-range")?.[1] ?? "";
  const match = /^bytes (\d+)-(\d+)\/(\d+)$/.exec(String(rangeText).trim());
  // 分段必须从0开始且结束位置与正文长度一致。
  if (!match) return false;
  return Number(match[1]) === 0 && Number(match[2]) + 1 === Number(match[3]) &&
    Number(match[3]) === length;
}

/// <summary>把索引中的相对路径转换为 objects 下的规范相对路径。</summary>
/// <param name="baseDirectory">当前索引文件所在目录。</param>
/// <param name="relative">索引记录的 path 字段。</param>
/// <returns>以正斜杠分隔的 objects 相对路径；越界时返回空串。</returns>
function toObjectPath(baseDirectory, relative) {
  const fullPath = path.resolve(baseDirectory, relative);
  const objectRelative = path.relative(objectsRoot, fullPath);
  // 只接受 objects 目录内的对象，拒绝索引把路径带到其它目录。
  if (objectRelative.startsWith("..") || path.isAbsolute(objectRelative)) return "";
  return objectRelative.split(path.sep).join("/");
}

/// <summary>读取一个 JSONL 索引，把完整且最新的对象记录合并到映射。</summary>
/// <param name="file">索引文件。</param>
/// <param name="baseDirectory">path 字段的相对基目录。</param>
/// <param name="cacheIndex">是否为持久缓存索引格式。</param>
/// <param name="records">URL 路径到对象记录的映射。</param>
/// <returns>读取完成的任务。</returns>
async function readIndex(file, baseDirectory, cacheIndex, records) {
  let stat;
  try {
    stat = await fs.stat(file);
  } catch {
    // 索引不存在表示该采集阶段未记录，继续使用其它索引。
    return;
  }
  // 空索引没有可合并的记录。
  if (stat.size === 0) return;
  const reader = readline.createInterface({
    input: createReadStream(file, { encoding: "utf8" }),
    crlfDelay: Infinity
  });
  for await (const line of reader) {
    // 与目标资源无关的行直接跳过，避免解析上百万条记录。
    if (!mayContainTarget(line)) continue;
    let item;
    try {
      item = JSON.parse(line);
    } catch {
      // 采集进程可能仍在追加，最后一条不完整记录直接忽略。
      continue;
    }
    const request = item.request;
    const url = String(request?.url ?? item.url ?? "");
    let parsed;
    try {
      parsed = new URL(url);
    } catch {
      // 非绝对地址的记录不参与快照。
      continue;
    }
    // 非 h32 路径不进入快照。
    if (!parsed.pathname.startsWith("/h32/")) continue;
    // 会话索引必须确认为 GET 且正文完整。
    if (request) {
      if (request.method !== "GET") continue;
      // saved/local/partial 之外的结果不视为可用对象。
      if (!["saved", "local", "partial"].includes(item.result)) continue;
      // local 记录的 path/length 已描述完整缓存对象，其余需完整响应。
      if (item.result !== "local" && !isCompleteResponse(item.response, Number(item.length))) continue;
    }
    const relative = String(item.path ?? "");
    // 缺少对象路径的记录无法定位正文。
    if (relative.length === 0) continue;
    const objectPath = toObjectPath(baseDirectory, relative);
    // 越界路径直接丢弃。
    if (objectPath.length === 0) continue;
    const length = Number(item.length);
    const sha256 = String(item.sha256 ?? path.basename(relative, path.extname(relative))).toLowerCase();
    // 长度与哈希必须可信，否则后续无法校验对象。
    if (!Number.isInteger(length) || length <= 0 || !/^[0-9a-f]{64}$/.test(sha256)) continue;
    const time = Date.parse(String(cacheIndex ? item.storedAt : item.result === "local"
      ? item.cacheStoredAt ?? item.time : item.time)) || 0;
    const previous = records.get(parsed.pathname);
    // 同一路径保留时间更新的一条，保证快照来自最近一次完整采集。
    if (previous && previous.time > time) continue;
    records.set(parsed.pathname, { urlPath: parsed.pathname, objectPath, sha256, length, time });
  }
}

/// <summary>扫描持久缓存与全部会话索引，建立 URL 路径到对象的映射。</summary>
/// <returns>URL 路径到最新对象记录的映射。</returns>
async function collectRecords() {
  const records = new Map();
  await readIndex(path.join(captureRoot, "cache-index.jsonl"), captureRoot, true, records);
  const entries = await fs.readdir(captureRoot, { withFileTypes: true });
  // 会话按名称排序后读取，名称含时间戳，顺序稳定。
  for (const entry of entries.sort((left, right) => left.name.localeCompare(right.name))) {
    // 只读取采集会话目录内的资源索引。
    if (!entry.isDirectory() || !entry.name.startsWith("session-")) continue;
    const directory = path.join(captureRoot, entry.name);
    await readIndex(path.join(directory, "resources.jsonl"), directory, false, records);
  }
  return records;
}

/// <summary>从全部版本表路径中收集候选版本，按从新到旧排列。</summary>
/// <param name="records">URL 路径到对象记录的映射。</param>
/// <returns>候选客户端版本号字符串。</returns>
function collectVersions(records) {
  const versions = new Set();
  for (const urlPath of records.keys()) {
    const match = /^\/h32\/(\d+)\/\1\.json$/.exec(urlPath);
    // 只有版本表自身才计入候选版本。
    if (match) versions.add(match[1]);
  }
  // 指定版本时只保留该版本，便于人工复现。
  if (forcedVersion) return [forcedVersion];
  return [...versions].sort((left, right) => Number(right) - Number(left));
}

/// <summary>确认对象文件存在且正文哈希与文件名一致。</summary>
/// <param name="record">索引记录。</param>
/// <returns>验证通过的对象绝对路径。</returns>
/// <exception cref="Error">文件缺失、长度或哈希不匹配。</exception>
async function verifyObject(record) {
  const fullPath = path.join(objectsRoot, record.objectPath);
  let stat;
  try {
    stat = await fs.stat(fullPath);
  } catch {
    throw new Error(`对象文件缺失：objects/${record.objectPath}（${record.urlPath}）`);
  }
  // 索引记录的长度必须与磁盘正文一致。
  if (stat.size !== record.length)
    throw new Error(`对象长度不符：objects/${record.objectPath}，索引 ${record.length}，实际 ${stat.size}`);
  const actual = createHash("sha256").update(await fs.readFile(fullPath)).digest("hex");
  // 正文哈希必须等于文件名，与服务端钉住规则一致。
  if (actual !== record.sha256)
    throw new Error(`对象哈希不符：objects/${record.objectPath}，索引 ${record.sha256}，实际 ${actual}`);
  return fullPath;
}

/// <summary>把索引记录转换为快照条目。</summary>
/// <param name="record">已校验的索引记录。</param>
/// <returns>快照中的路径、哈希与长度。</returns>
function toPin(record) {
  return {
    urlPath: record.urlPath,
    objectPath: record.objectPath,
    sha256: record.sha256,
    length: record.length
  };
}

/// <summary>按版本表解析主包、配置与地图对象，任一缺失即视为采集不完整。</summary>
/// <param name="records">URL 路径到对象记录的映射。</param>
/// <param name="version">客户端版本号。</param>
/// <returns>版本快照与主包正文。</returns>
/// <exception cref="Error">版本表缺失或必需对象不完整。</exception>
async function buildVersionSnapshot(records, version) {
  const tableUrl = `/h32/${version}/${version}.json`;
  const tableRecord = records.get(tableUrl);
  // 没有版本表就无法确定各资源子版本。
  if (!tableRecord) throw new Error(`缺少版本表 ${tableUrl}，请等待登录和首个地图加载完成`);
  const tablePath = await verifyObject(tableRecord);
  let table;
  try {
    table = JSON.parse(await fs.readFile(tablePath, "utf8"));
  } catch {
    throw new Error(`版本表不是有效 JSON：${tableUrl}`);
  }
  // 版本表内部声明的版本必须与目录号一致。
  if (table.__VERSION !== undefined && String(table.__VERSION) !== version)
    throw new Error(`版本表声明 ${table.__VERSION} 与目录 ${version} 不一致`);
  const pins = [toPin(tableRecord)];
  const sources = {};
  const missing = [];
  for (const item of [...sourceKeys, ...extraPinKeys.map(key => ({ name: "", key }))]) {
    // 表中缺省的资源按客户端规则回退到 0 目录。
    const sub = String(table[item.key] ?? 0);
    const urlPath = `/h32/${sub}/${item.key}`;
    const record = records.get(urlPath);
    // 未采集到该对象时记录缺失路径，稍后统一提示。
    if (!record) { missing.push(urlPath); continue; }
    await verifyObject(record);
    pins.push(toPin(record));
    // 只有四个业务对象需要写入 sources。
    if (item.name) sources[item.name] = toPin(record);
  }
  // 任一必需对象缺失都不能生成可用快照。
  if (missing.length > 0)
    throw new Error(`版本 ${version} 缺少对象：${missing.join("、")}`);
  const main = await fs.readFile(path.join(objectsRoot, sources.main.objectPath), "utf8");
  return { table, pins, sources, main };
}

/// <summary>按大括号配对截取 `名称={` 之后的完整对象文本。</summary>
/// <param name="text">主包正文。</param>
/// <param name="marker">定位标记。</param>
/// <returns>包含外层大括号的对象文本；未找到时返回空串。</returns>
function sliceObject(text, marker) {
  const start = text.indexOf(marker);
  // 标记不存在说明主包结构已变化。
  if (start < 0) return "";
  const open = text.indexOf("{", start);
  // 标记后必须紧跟对象起始括号。
  if (open < 0) return "";
  let depth = 0;
  let quote = "";
  for (let index = open; index < text.length; index++) {
    const char = text[index];
    // 字符串内部的大括号不参与配对。
    if (quote) {
      if (char === "\\") { index++; continue; }
      if (char === quote) quote = "";
      continue;
    }
    // 进入字符串时需要记录引号类型。
    if (char === "\"" || char === "'" || char === "`") { quote = char; continue; }
    // 只在对象层统计大括号。
    if (char === "{") depth++;
    else if (char === "}") {
      depth--;
      // 配对归零即为对象结尾。
      if (depth === 0) return text.slice(open, index + 1);
    }
  }
  return "";
}

/// <summary>解析一个方向的协议路由表。</summary>
/// <param name="body">路由对象文本。</param>
/// <returns>以 `系统号:消息号` 为键、消息名为值的映射。</returns>
function parseRoutes(body) {
  const routes = {};
  const groupPattern = /(\d+):\{([^{}]*)\}/g;
  let group;
  while ((group = groupPattern.exec(body))) {
    const sysId = group[1];
    const entryPattern = /(\d+):[\w$]+(?:\.[\w$]+)*\.([\w$]+)/g;
    let entry;
    while ((entry = entryPattern.exec(group[2]))) {
      // 同一方向的系统号加消息号唯一确定一个消息名。
      routes[`${sysId}:${entry[1]}`] = entry[2];
    }
  }
  return routes;
}

/// <summary>从主包提取全部 Protobuf 消息字段定义与嵌套引用。</summary>
/// <param name="text">主包正文。</param>
/// <returns>消息名到字段、嵌套引用的映射。</returns>
function extractMessages(text) {
  // 生成代码的构造函数具有固定形状；带数组默认值时中间会多出赋值，需容错匹配。
  const definition = /([A-Za-z_$][\w$]*)=function\(\)\{function t\(t\)\{if\([\s\S]{0,600}?for\(let e=Object\.keys\(t\),i=0;i<e\.length;\+\+i\)null!=t\[e\[i\]\]&&\(this\[e\[i\]\]=t\[e\[i\]\]\)\}/g;
  const starts = [];
  let match;
  while ((match = definition.exec(text))) starts.push({ name: match[1], index: match.index });
  const messages = {};
  for (let position = 0; position < starts.length; position++) {
    const current = starts[position];
    // 单条消息定义到下一个消息定义为止，最后一条限定窗口避免扫描整份主包。
    const end = position + 1 < starts.length
      ? starts[position + 1].index
      : Math.min(text.length, current.index + 400000);
    const body = text.slice(current.index, end);
    const decodeStart = body.indexOf("t.decode=function(");
    // 缺少解码函数说明该定义不是协议消息。
    if (decodeStart < 0) continue;
    const decodeText = body.slice(decodeStart);
    const fields = [];
    const casePattern = /case (\d+):([\s\S]*?)break;/g;
    let field;
    while ((field = casePattern.exec(decodeText))) {
      const statement = field[2];
      const number = Number(field[1]);
      const type = /\.(double|float|int32|uint32|sint32|fixed32|sfixed32|int64|uint64|sint64|fixed64|sfixed64|bool|string|bytes)\(\)/.exec(statement)?.[1]
        ?? (/\.decode\(/.test(statement) ? "message" : "other");
      const name = /o\.([A-Za-z_$][\w$]*)/.exec(statement)?.[1] ?? "";
      // 同一字段号只保留首次出现的定义。
      if (!fields.some(item => item.no === number)) fields.push({ no: number, name, type });
    }
    // 空字段消息仍需登记，才能检测字段新增。
    fields.sort((left, right) => left.no - right.no);
    // 记录嵌套消息引用，用于判断字段变化属于上行还是下行。
    const refs = [...new Set([...body.matchAll(/r\.clt2srv\.([A-Za-z_$][\w$]*)\.(?:decode|encode)\(/g)]
      .map(item => item[1]))].sort();
    messages[current.name] = { fields, refs };
  }
  return messages;
}

/// <summary>沿嵌套引用扩展消息集合，得到某个方向的完整消息闭包。</summary>
/// <param name="names">该方向路由直接引用的消息名。</param>
/// <param name="messages">全部消息定义。</param>
/// <returns>包含嵌套类型的消息名集合。</returns>
function collectReachable(names, messages) {
  const reached = new Set();
  const queue = [...names];
  while (queue.length > 0) {
    const name = queue.pop();
    // 已处理过的消息不再重复展开。
    if (reached.has(name)) continue;
    reached.add(name);
    for (const ref of messages[name]?.refs ?? []) {
      // 只为尚未处理的嵌套消息入队。
      if (!reached.has(ref)) queue.push(ref);
    }
  }
  return reached;
}

/// <summary>提取客户端版本号、协议摘要与双向路由及字段定义。</summary>
/// <param name="main">主包正文。</param>
/// <returns>协议指纹，供与基线比较。</returns>
function extractProtocol(main) {
  const clt2srv = sliceObject(main, "Clt2Srv={");
  const srv2clt = sliceObject(main, "Srv2Clt={");
  // 任一方向的路由表缺失都不能用于判断兼容性。
  if (!clt2srv || !srv2clt) throw new Error("主包中未找到协议路由表");
  const routes = { c2s: parseRoutes(clt2srv), s2c: parseRoutes(srv2clt) };
  const allMessages = extractMessages(main);
  const uplink = collectReachable(Object.values(routes.c2s), allMessages);
  const downlink = collectReachable(Object.values(routes.s2c), allMessages);
  const messages = {};
  // 两个方向的闭包合起来才是收发包实际用到的全部消息。
  for (const name of [...new Set([...uplink, ...downlink])].sort()) {
    // 主包缺少该消息定义时保留空字段，交给差异判定报告。
    messages[name] = allMessages[name] ?? { fields: [], refs: [] };
  }
  const fieldCount = Object.values(messages).reduce((sum, item) => sum + item.fields.length, 0);
  // 解析结果过少说明主包生成结构已变化，不能拿空字段参与兼容性判断。
  if (Object.keys(messages).length < 100 || fieldCount < 500)
    throw new Error(`协议定义解析结果异常：消息 ${Object.keys(messages).length} 个，字段 ${fieldCount} 个`);
  return { routes, messages, uplink: [...uplink].sort() };
}

/// <summary>比较两份字段列表，输出新增、删除、改名与类型变化。</summary>
/// <param name="before">基线字段。</param>
/// <param name="after">当前字段。</param>
/// <returns>字段差异列表。</returns>
function diffFields(before, after) {
  const changes = [];
  const beforeMap = new Map(before.map(field => [field.no, field]));
  const afterMap = new Map(after.map(field => [field.no, field]));
  for (const [number, field] of afterMap) {
    const previous = beforeMap.get(number);
    // 基线没有该编号即为新增字段。
    if (!previous) { changes.push({ kind: "added", field }); continue; }
    // 类型变化会破坏编解码，必须报告。
    if (previous.type !== field.type) changes.push({ kind: "type", previous, field });
    // 名称变化只影响可读性，但需要人工确认语义。
    else if (previous.name !== field.name && field.name && previous.name)
      changes.push({ kind: "renamed", previous, field });
  }
  for (const [number, field] of beforeMap) {
    // 当前版本缺少该编号即为删除字段。
    if (!afterMap.has(number)) changes.push({ kind: "removed", field });
  }
  return changes;
}

/// <summary>比较基线协议与当前协议，区分高风险与一般诊断项。</summary>
/// <param name="baseline">基线协议指纹。</param>
/// <param name="current">当前协议指纹。</param>
/// <returns>高风险与一般差异清单；两类均不阻断客户端导入。</returns>
function compareProtocol(baseline, current) {
  const blocking = [];
  const warnings = [];
  // 上行闭包内的任何字段新增都需要服务端先实现。
  const uplink = new Set(current.uplink ?? []);
  const directions = [["c2s", "上行"], ["s2c", "下行"]];
  // 路由删除会让对应方向的消息彻底消失；下行缺失会让客户端收不到已发消息。
  for (const [direction, label] of directions) {
    const before = baseline.routes[direction] ?? {};
    const after = current.routes[direction] ?? {};
    for (const [key, name] of Object.entries(before)) {
      const now = after[key];
      // 上行消息不再发送只影响本地处理器，提示即可。
      if (now === undefined && direction === "c2s") warnings.push(`${label}路由删除 ${key}=${name}`);
      // 下行消息删除可能影响客户端状态，列为服务端待适配项。
      else if (now === undefined) blocking.push(`${label}路由删除 ${key}=${name}`);
      // 消息号不变时改名不影响编解码，只提示确认语义。
      else if (now !== name) warnings.push(`${label}路由改名 ${key}：${name} → ${now}`);
    }
    for (const [key, name] of Object.entries(after)) {
      // 新增路由不会影响既有实现，仅提示。
      if (!(key in before)) warnings.push(`${label}路由新增 ${key}=${name}`);
    }
  }
  const messages = new Set([...Object.keys(baseline.messages), ...Object.keys(current.messages)]);
  for (const name of [...messages].sort()) {
    const before = baseline.messages[name];
    const after = current.messages[name];
    // 基线有而当前没有的消息已在上面的路由删除中体现。
    if (!before || !after) continue;
    // 消息本身是否由客户端发出，决定字段新增的严重程度。
    const sentByClient = uplink.has(name);
    for (const change of diffFields(before.fields, after.fields)) {
      const label = `${name}#${change.field?.no ?? change.previous?.no}`;
      // 新增字段：上行需要服务端解析，下行客户端可自行忽略空值。
      if (change.kind === "added") {
        const text = `${label} 新增 ${change.field.name}:${change.field.type}`;
        // 上行新增字段可能被服务端严格解析拒绝，列为待适配项。
        if (sentByClient) blocking.push(`上行消息新增字段 ${text}`);
        else warnings.push(`下行消息新增字段 ${text}`);
      } else if (change.kind === "removed") {
        const text = `${name}#${change.field.no} 删除字段 ${change.field.name}:${change.field.type}`;
        // 下行缺字段可能影响客户端渲染，列为服务端待适配项。
        if (sentByClient) warnings.push(`上行消息${text}`);
        else blocking.push(`下行消息${text}`);
      } else if (change.kind === "type") {
        blocking.push(`消息 ${name}#${change.previous.no} 类型变化 ${change.previous.type} → ${change.field.type}`);
      } else {
        warnings.push(`消息 ${label} 字段改名 ${change.previous.name} → ${change.field.name}`);
      }
    }
  }
  return { blocking, warnings };
}

/// <summary>把协议比较结果写入日志文件，便于后续复核。</summary>
/// <param name="lines">日志正文行。</param>
/// <returns>写入完成的任务。</returns>
async function writeDiffLog(lines) {
  await fs.mkdir(path.dirname(diffPath), { recursive: true });
  await fs.writeFile(diffPath, lines.join("\n") + "\n", "utf8");
}

/// <summary>仅向分析目录写入快照文件，不改动采集对象。</summary>
/// <param name="file">输出文件。</param>
/// <param name="value">快照内容。</param>
/// <returns>写入完成的任务。</returns>
async function writeJson(file, value) {
  await fs.mkdir(path.dirname(file), { recursive: true });
  await fs.writeFile(file, JSON.stringify(value, null, 2) + "\n", "utf8");
}

/// <summary>主流程：选版本、校验对象、比对协议并写出快照。</summary>
/// <returns>进程退出码：0 表示快照生成成功，1 表示资源或必要摘要无效等错误。</returns>
async function main() {
  const stat = await fs.stat(captureRoot).catch(() => null);
  // 采集目录不存在时无法生成快照。
  if (!stat || !stat.isDirectory()) {
    console.error(`[快照] 采集目录不存在：${captureRoot}`);
    return 1;
  }
  const records = await collectRecords();
  const versions = collectVersions(records);
  // 没有版本表说明登录或首图加载未完成。
  if (versions.length === 0) {
    console.error("[快照] 未找到任何客户端版本表，请等待登录和首个地图加载完成后再采集。");
    return 1;
  }
  console.log(`[快照] 候选客户端版本：${versions.join("、")}`);
  let selected = null;
  const failures = [];
  for (const version of versions) {
    try {
      // 逐个版本尝试，第一个完整的版本即为本次快照。
      selected = { version, ...await buildVersionSnapshot(records, version) };
      break;
    } catch (error) {
      failures.push(`${version}：${error.message}`);
    }
  }
  // 所有候选版本都缺少对象时输出具体缺口。
  if (!selected) {
    console.error("[快照] 没有可用的完整客户端版本：");
    for (const failure of failures) console.error("  " + failure);
    return 1;
  }
  const protoMd5 = /protoMd5\s*=\s*"([0-9a-f]{32})"/.exec(selected.main)?.[1] ?? "";
  // 主包摘要用于客户端握手；协议表解析失败只影响诊断，不阻断配置解包。
  if (!protoMd5) {
    console.error(`[快照] 主包中未找到 protoMd5，无法生成可供客户端握手的快照。`);
    return 1;
  }
  let protocol = null;
  let protocolError = "";
  try {
    protocol = extractProtocol(selected.main);
  } catch (error) {
    // 版本结构变化时仍允许解包；报告会提示协议差异无法自动分析。
    protocolError = error.message;
  }
  const snapshot = {
    formatVersion: 1,
    version: selected.version,
    protoMd5,
    generatedAt: new Date().toISOString(),
    captureRoot,
    selectionWarnings: failures,
    sources: selected.sources,
    pins: selected.pins,
    protocolReport: {
      status: "unavailable",
      baselineVersion: "",
      differences: 0,
      serverAdaptationCount: 0
    }
  };
  console.log(`[快照] 已识别客户端版本 ${selected.version}，主包 ${selected.sources.main.sha256.slice(0, 12)}…，` +
    `protoMd5 ${protoMd5}。`);

  // 基线仅用于生成差异报告，不作为导入或解密的准入条件。
  if (initBaseline) {
    if (!protocol) {
      console.error(`[快照] 无法初始化协议基线：${protocolError}`);
      return 1;
    }
    const baseline = {
      formatVersion: 1,
      version: selected.version,
      protoMd5,
      mainSha256: selected.sources.main.sha256,
      routes: protocol.routes,
      uplink: protocol.uplink,
      messages: protocol.messages
    };
    snapshot.protocolReport = { ...snapshot.protocolReport, status: "initialized" };
    await writeJson(baselinePath, baseline);
    await writeJson(snapshotPath, snapshot);
    await writeDiffLog([`基线已更新：版本 ${selected.version}，protoMd5 ${protoMd5}`,
      `主包 ${selected.sources.main.sha256}`, `快照 ${snapshotPath}`]);
    console.log(`[快照] 协议基线已写入 ${baselinePath}`);
    return 0;
  }

  let baseline;
  let baselineError = "";
  try {
    baseline = JSON.parse(await fs.readFile(baselinePath, "utf8"));
  } catch (error) {
    baselineError = error.message;
  }
  // 基线缺失或结构变化只关闭差异分析，不影响本次快照与配置解包。
  if (!baseline || baseline.formatVersion !== 1 || !baseline.routes || !baseline.messages) {
    baselineError ||= `协议基线缺失或格式无效：${baselinePath}`;
    baseline = null;
  }
  let result = null;
  if (protocol && baseline) {
    try {
      result = compareProtocol(baseline, protocol);
    } catch (error) {
      // 基线字段损坏等诊断错误不能变成解包门槛。
      baselineError = `协议基线比较失败：${error.message}`;
    }
  }
  const reportLines = [`当前客户端：${selected.version}（protoMd5 ${protoMd5}）`,
    ...failures.map(item => `较新候选不可用，已回退：${item}`)];
  if (protocolError) reportLines.push(`协议差异分析不可用：${protocolError}`);
  if (baselineError) reportLines.push(`协议基线不可用：${baselineError}`);
  if (result) {
    snapshot.protocolReport = {
      status: "compared",
      baselineVersion: String(baseline.version ?? ""),
      differences: result.blocking.length + result.warnings.length,
      serverAdaptationCount: result.blocking.length
    };
    reportLines.push(
      `协议差异：${snapshot.protocolReport.differences} 项；服务端待适配：${result.blocking.length} 项；提示：${result.warnings.length} 项`,
      ...result.blocking.map(item => "服务端待适配 " + item),
      ...result.warnings.map(item => "提示 " + item)
    );
  } else {
    reportLines.push("协议差异：未能自动分析，建议进入游戏验证并按需适配服务端。");
  }
  reportLines.push("协议差异仅供诊断，不阻断客户端资源导入与配置解包。");
  try {
    await writeDiffLog([`比较时间：${new Date().toISOString()}`, ...reportLines]);
  } catch (error) {
    // 诊断日志不可写不阻断快照生成，只把报告状态标为需要人工检查。
    snapshot.protocolReport.status = "report-unavailable";
    console.warn(`[快照] 协议诊断日志写入失败：${error.message}`);
  }
  await writeJson(snapshotPath, snapshot);
  console.log(`[快照] 快照已写入 ${snapshotPath}；协议差异仅记录，不阻断导入。`);
  // 控制台只给简要结果，逐项协议差异保留在日志，避免淹没最终报告。
  if (failures.length > 0) console.warn(`[快照] 较新候选资源不完整，已回退到版本 ${selected.version}。`);
  if (result) console.log(`[快照] 协议差异 ${snapshot.protocolReport.differences} 项，` +
    `其中服务端待适配 ${snapshot.protocolReport.serverAdaptationCount} 项。`);
  else console.warn(`[快照] 协议诊断不可用：${protocolError || baselineError}`);
  console.log(`[快照] 详细诊断：${diffPath}`);
  return 0;
}

process.exitCode = await main();
