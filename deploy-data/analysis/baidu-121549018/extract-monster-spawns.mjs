import fs from "node:fs";
import fsp from "node:fs/promises";
import path from "node:path";
import readline from "node:readline";
import { fileURLToPath } from "node:url";

const directory = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(directory, "../..");
const outputFile = path.join(directory, "monster-observations.json");
const reportFile = path.join(directory, "monster-observations.md");
const snapshotFile = path.join(directory, "monster-spawn-snapshot.json");
const monsters = JSON.parse(await fsp.readFile(path.join(directory, "decoded-config/tables/MonstersConfig.json"), "utf8"));
const instances = JSON.parse(await fsp.readFile(path.join(directory, "decoded-config/tables/InstanceConfig.json"), "utf8"));
const scenes = JSON.parse(await fsp.readFile(path.join(directory, "decoded-config/tables/ScenesConfig.json"), "utf8"));
const positions = new Map();
const sceneSummary = new Map();
const snapshots = new Map();
const sessionSummaries = [];
const errors = [];

/// <summary>读取有边界限制的Protobuf varint，不把double句柄转换成截断整数。</summary>
/// <param name="bytes">消息正文。</param><param name="state">可变读取位置。</param>
/// <returns>BigInt整数。</returns>
function varint(bytes, state) {
  let value = 0n;
  for (let count = 0; count < 10; count++) {
    if (state.offset >= bytes.length) throw new Error("protobuf_truncated");
    const byte = bytes[state.offset++];
    value |= BigInt(byte & 127) << BigInt(count * 7);
    if (!(byte & 128)) return value;
  }
  throw new Error("protobuf_varint_too_long");
}

/// <summary>保留重复字段的原始wire值，只解析已确认的场景和实体字段。</summary>
/// <param name="bytes">消息正文。</param><returns>字段号到值数组。</returns>
function fields(bytes) {
  const result = new Map();
  const state = { offset: 0 };
  while (state.offset < bytes.length) {
    const tag = Number(varint(bytes, state));
    const id = tag >>> 3;
    let value;
    if (!id) throw new Error("protobuf_invalid_tag");
    switch (tag & 7) {
      case 0: value = varint(bytes, state); break;
      case 1:
        if (state.offset + 8 > bytes.length) throw new Error("protobuf_fixed64_truncated");
        value = bytes.readDoubleLE(state.offset); state.offset += 8; break;
      case 2: {
        const length = Number(varint(bytes, state));
        if (!Number.isSafeInteger(length) || length < 0 || state.offset + length > bytes.length)
          throw new Error("protobuf_nested_truncated");
        value = bytes.subarray(state.offset, state.offset + length);
        state.offset += length;
        break;
      }
      case 5:
        if (state.offset + 4 > bytes.length) throw new Error("protobuf_fixed32_truncated");
        value = bytes.readUInt32LE(state.offset); state.offset += 4; break;
      default: throw new Error("protobuf_unsupported_wire");
    }
    if (!result.has(id)) result.set(id, []);
    result.get(id).push(value);
  }
  return result;
}

/// <summary>取得单个数值字段，缺失或不安全数值拒绝使用。</summary>
/// <param name="map">已解析字段。</param><param name="id">字段号。</param>
/// <returns>安全数值，或null。</returns>
function number(map, id) {
  const values = map.get(id);
  if (!values || values.length !== 1) return null;
  const result = Number(values[0]);
  return Number.isSafeInteger(result) ? result : null;
}

/// <summary>与GamePacketCodec相同的反射CRC16，不输出认证正文。</summary>
/// <param name="bytes">待校验字节。</param><returns>16位校验值。</returns>
function crc(bytes) {
  let value = 0;
  for (const byte of bytes) {
    value ^= byte;
    for (let bit = 0; bit < 8; bit++) value = (value >>> 1) ^ ((value & 1) ? 0x8408 : 0);
  }
  return value;
}

/// <summary>建立仅含来源位置的引用，不记录URL、账号、票据或包正文。</summary>
/// <param name="session">采集会话目录名。</param><param name="line">JSONL行号。</param>
/// <param name="packet">同帧应用包下标。</param><returns>可复查来源。</returns>
function source(session, line, packet) {
  return { session, line, packet };
}

/// <summary>保留每个副本场景的一份同时可见初始快照，禁止把不同时间的游走坐标合并成刷怪数量。</summary>
/// <param name="connection">准确连接的存活可见实体。</param><param name="origin">快照触发来源。</param>
/// <param name="time">抓包时间。</param>
function snapshot(connection, origin, time) {
  if (!connection.scene) return;
  const { instanceId, sceneId } = connection.scene;
  const current = [...connection.entities.values()].filter(entity => entity.visible !== false &&
    entity.deadAt === undefined && entity.instanceId === instanceId && entity.sceneId === sceneId);
  if (!current.length) return;
  const key = `${instanceId}/${sceneId}`;
  const initial = time - connection.sceneEnteredAt <= 1500;
  const eligible = current.filter(entity => !entity.moved && !entity.owned &&
    ![3, 6].includes(monsters[entity.monsterId].type)).length;
  const previous = snapshots.get(key);
  // 优先保留入图窗口中的可信数量；有初始快照时不使用后续战斗中的游走布局替换。
  if (previous && (previous.initial && !initial ||
    previous.initial === initial && (previous.eligible > eligible ||
      previous.eligible === eligible && previous.entities.length >= current.length))) return;
  snapshots.set(key, {
    instanceId, sceneId, initial, eligible, origin, elapsedMs: time - connection.sceneEnteredAt,
    entities: current.map(entity => ({ ...entity }))
  });
}

/// <summary>合并实体出现的观测位置，明确区分可见位置与服务端刷新点。</summary>
/// <param name="connection">连接场景及句柄状态。</param><param name="entity">真实entityProto。</param>
/// <param name="origin">会话行号。</param><param name="time">捕获时间毫秒。</param>
function appear(connection, entity, origin, time) {
  const type = number(entity, 1);
  if (type !== 3) return;
  const handle = number(entity, 2);
  const monsterId = number(entity, 3);
  const x = number(entity, 5), y = number(entity, 6);
  if (handle === null || monsterId === null || x === null || y === null || !connection.scene) {
    connection.summary.unattributedMonsters++;
    return;
  }
  const { instanceId, sceneId } = connection.scene;
  if (!monsters[monsterId] || !scenes[sceneId] || !instances[instanceId]?.scenes?.includes(sceneId)) {
    connection.summary.invalidMonsterReferences++;
    return;
  }
  const key = `${instanceId}/${sceneId}/${monsterId}/${x}/${y}`;
  let point = positions.get(key);
  if (!point) {
    point = {
      instanceId, sceneId, monsterId, x, y, appearanceCount: 0,
      initialEntryAppearances: 0, movedAppearanceCount: 0, deathReappearances: 0,
      minimumDeathReappearMs: null, maximumDeathReappearMs: null,
      sources: [], respawnSources: [], sessions: new Set(), handles: new Set()
    };
    positions.set(key, point);
  }
  const identity = `${origin.session}/${connection.identity}/${handle}`;
  const previous = connection.entities.get(handle);
  point.appearanceCount++;
  point.sessions.add(origin.session);
  point.handles.add(identity);
  if (point.sources.length < 8) point.sources.push(origin);
  if (time - connection.sceneEnteredAt <= 1500) point.initialEntryAppearances++;
  if (previous?.moved) point.movedAppearanceCount++;
  // 同句柄死亡后再次出现只是更强的重生样本，仍不宣称观察到全图所有出生点。
  if (previous?.deadAt !== undefined && previous.instanceId === instanceId &&
      previous.sceneId === sceneId && previous.monsterId === monsterId) {
    const elapsed = time - previous.deadAt;
    if (elapsed >= 0) {
      point.deathReappearances++;
      point.minimumDeathReappearMs = Math.min(point.minimumDeathReappearMs ?? elapsed, elapsed);
      point.maximumDeathReappearMs = Math.max(point.maximumDeathReappearMs ?? elapsed, elapsed);
      if (point.respawnSources.length < 8) point.respawnSources.push({ death: previous.deathSource, reappear: origin });
    }
  }
  const masterHandle = number(entity, 4), masterRoleId = number(entity, 10);
  let initialHp = null;
  for (const attribute of entity.get(8) ?? []) {
    const values = fields(attribute);
    if (number(values, 1) === 0) initialHp = number(values, 2);
  }
  // 初次可见时已经死亡的实体不能作为当前存活怪物数量。
  connection.entities.set(handle, {
    instanceId, sceneId, monsterId, handle, x, y, moved: false,
    appearanceSource: origin, coordinateSource: origin,
    masterHandle, masterRoleId, owned: masterHandle > 0 || masterRoleId > 0,
    deadAt: initialHp !== null && initialHp <= 0 ? time : undefined
  });
  connection.summary.monsterAppearances++;
  const sceneKey = `${instanceId}/${sceneId}`;
  if (!sceneSummary.has(sceneKey)) sceneSummary.set(sceneKey, {
    instanceId, sceneId, instanceType: instances[instanceId].type,
    appearances: 0, maxVisibleMonsters: 0, monsterIds: new Set(), sessionNames: new Set()
  });
  const summary = sceneSummary.get(sceneKey);
  summary.appearances++;
  summary.monsterIds.add(monsterId);
  summary.sessionNames.add(origin.session);
  summary.maxVisibleMonsters = Math.max(summary.maxVisibleMonsters,
    [...connection.entities.values()].filter(value => value.visible !== false &&
      value.deadAt === undefined && value.instanceId === instanceId && value.sceneId === sceneId).length);
  snapshot(connection, origin, time);
}

/// <summary>处理有明确客户端字段依据的服务端地图、出现、移动、血量和离场消息。</summary>
/// <param name="connection">连接状态。</param><param name="system">系统号。</param>
/// <param name="message">消息号。</param><param name="body">单应用包正文。</param>
/// <param name="origin">来源位置。</param><param name="time">捕获时间。</param>
function serverPacket(connection, system, message, body, origin, time) {
  if (system === 0 && message === 3) {
    const map = fields(body);
    const instanceId = number(map, 1), sceneId = number(map, 2);
    if (instanceId !== null && sceneId !== null) {
      connection.scene = { instanceId, sceneId };
      connection.sceneEnteredAt = time;
      connection.entities.clear();
      connection.summary.sceneEntries++;
      const key = `${instanceId}/${sceneId}`;
      connection.summary.enteredScenes.add(key);
    }
  } else if (system === 0 && message === 4) {
    const entity = fields(body).get(1);
    if (entity?.length === 1 && Buffer.isBuffer(entity[0]))
      appear(connection, fields(entity[0]), origin, time);
  } else if (system === 0 && message === 11) {
    const movement = fields(body), handle = number(movement, 1);
    const entity = connection.entities.get(handle);
    if (entity) {
      entity.moved = true;
      const target = movement.get(2);
      if (target?.length === 1 && Buffer.isBuffer(target[0])) {
        const point = fields(target[0]), x = number(point, 1), y = number(point, 2);
        if (x !== null && y !== null) {
          entity.x = x; entity.y = y; entity.coordinateSource = origin;
        }
      }
    }
  } else if (system === 0 && message === 24 && body.length >= 10) {
    const handle = body.readDoubleLE(0), count = body.readInt16LE(8);
    if (count < 0 || body.length !== 10 + count * 12) return;
    const entity = connection.entities.get(handle);
    if (!entity) return;
    for (let index = 0; index < count; index++) {
      if (body.readInt32LE(10 + index * 12) === 0 && body.readDoubleLE(14 + index * 12) <= 0) {
        entity.deadAt = time;
        entity.deathSource = origin;
        connection.summary.observedDeaths++;
      }
    }
  } else if (system === 0 && message === 10 && body.length === 8) {
    const entity = connection.entities.get(body.readDoubleLE(0));
    if (entity) entity.visible = false;
  }
}

/// <summary>逐方向积累CDP二进制消息并拆出应用合包，截断包保留到下一帧。</summary>
/// <param name="connection">准确WebSocket连接。</param><param name="sent">是否客户端方向。</param>
/// <param name="bytes">Base64解码后的二进制。</param><param name="origin">来源位置。</param>
/// <param name="time">捕获时间。</param>
function consume(connection, sent, bytes, origin, time) {
  const side = sent ? "clientPending" : "serverPending";
  if (!connection.handshakeDone) {
    if (sent && !connection.clientSalt && bytes.length === 4) {
      connection.clientSalt = bytes.readUInt32LE(0);
      return;
    }
    if (!sent && connection.clientSalt !== undefined && !connection.serverSalt && bytes.length === 4) {
      connection.serverSalt = bytes.readUInt32LE(0);
      connection.key = (8254 + (connection.clientSalt ^ connection.serverSalt)) >>> 0;
      return;
    }
    if (sent && connection.key !== undefined && bytes.length === 2) {
      const key = Buffer.alloc(4); key.writeUInt32LE(connection.key);
      connection.handshakeDone = bytes.readUInt16LE(0) === crc(key);
      if (!connection.handshakeDone) connection.summary.handshakeFailures++;
      return;
    }
    // 抓包可能开始于已建连接，仅当标记合法时恢复接收解包；不猜握手密钥。
    if (bytes.length >= 12 && bytes.readUInt32LE(0) === 0xccee) {
      connection.handshakeDone = true;
      connection.summary.partialHandshakes++;
    } else return;
  }
  connection[side] = Buffer.concat([connection[side], bytes]);
  let pending = connection[side], packet = 0;
  while (pending.length >= 12) {
    if (pending.readUInt32LE(0) !== 0xccee) {
      connection.summary.invalidPacketHeaders++;
      pending = Buffer.alloc(0);
      break;
    }
    const length = pending.readUInt32LE(4) + 12;
    if (length < (sent ? 18 : 14) || length > 65547) {
      connection.summary.invalidPacketHeaders++;
      pending = Buffer.alloc(0);
      break;
    }
    if (pending.length < length) break;
    const current = pending.subarray(0, length);
    pending = pending.subarray(length);
    packet++;
    connection.summary.applicationPackets++;
    if (sent) {
      if (connection.key !== undefined) {
        const header = Buffer.from(current.subarray(0, 12));
        for (let index = 8; index < 12; index++)
          header[index] ^= connection.key >>> ((index % 4) * 8) & 255;
        const bodyCrc = header.readUInt16LE(8), headerCrc = header.readUInt16LE(10);
        header.writeUInt16LE(30301, 10);
        if (bodyCrc !== crc(current.subarray(12)) || headerCrc !== crc(header))
          connection.summary.clientCrcFailures++;
      }
      continue;
    }
    try {
      serverPacket(connection, current[12], current[13], current.subarray(14),
        { ...origin, packet }, time);
    } catch (error) {
      connection.summary.decodeFailures++;
      if (errors.length < 50) errors.push({ ...origin, packet, reason: error.message });
    }
  }
  connection[side] = pending;
}

/// <summary>流式扫描一个原始JSONL，按CDP会话和请求号隔离连接且不修改采集数据。</summary>
/// <param name="session">采集目录名。</param><returns>扫描完成。</returns>
async function scanSession(session) {
  const file = path.join(root, "captures", session, "websocket.jsonl");
  if (!fs.existsSync(file)) return;
  const summary = {
    session, lines: 0, frames: 0, applicationPackets: 0, sceneEntries: 0,
    monsterAppearances: 0, unattributedMonsters: 0, invalidMonsterReferences: 0,
    observedDeaths: 0, handshakeFailures: 0, partialHandshakes: 0, clientCrcFailures: 0,
    invalidPacketHeaders: 0, decodeFailures: 0, enteredScenes: new Set()
  };
  const connections = new Map();
  const lines = readline.createInterface({ input: fs.createReadStream(file), crlfDelay: Infinity });
  for await (const text of lines) {
    summary.lines++;
    let row;
    try { row = JSON.parse(text); }
    catch { summary.decodeFailures++; continue; }
    const sent = row.method === "Network.webSocketFrameSent";
    if (!sent && row.method !== "Network.webSocketFrameReceived") continue;
    const params = row.parameters, response = params?.response;
    if (response?.opcode !== 2 && response?.opcode !== 0) continue;
    if (typeof response.payloadData !== "string") continue;
    const identity = `${row.tabId}/${row.sessionId}/${params.requestId}`;
    if (!connections.has(identity)) connections.set(identity, {
      identity, summary, scene: null, entities: new Map(),
      clientPending: Buffer.alloc(0), serverPending: Buffer.alloc(0), handshakeDone: false
    });
    summary.frames++;
    const bytes = Buffer.from(response.payloadData, "base64");
    consume(connections.get(identity), sent, bytes, source(session, summary.lines, 0), Date.parse(row.time));
  }
  summary.trailingIncompleteConnections = [...connections.values()].filter(connection =>
    connection.clientPending.length || connection.serverPending.length).length;
  summary.enteredScenes = [...summary.enteredScenes].sort();
  sessionSummaries.push(summary);
}

/// <summary>写出观测数据及完整性摘要，绝不将所有可见位置标记成原服刷新点。</summary>
/// <returns>输出生成完成。</returns>
async function main() {
  const sessions = (await fsp.readdir(path.join(root, "captures"), { withFileTypes: true }))
    .filter(value => value.isDirectory() && value.name.startsWith("session-")).map(value => value.name).sort();
  for (const session of sessions) await scanSession(session);
  const entries = [...positions.values()].map(point => ({
    ...point, sessions: [...point.sessions].sort(), uniqueHandles: point.handles.size, handles: undefined,
    evidence: point.deathReappearances > 0 ? "same_handle_death_reappear" : "appearance_only",
    automaticSpawnEligible: false
  })).sort((a, b) => a.instanceId - b.instanceId || a.sceneId - b.sceneId ||
    a.monsterId - b.monsterId || a.x - b.x || a.y - b.y);
  const maps = [...sceneSummary.values()].map(value => ({
    ...value, monsterIds: [...value.monsterIds].sort((a, b) => a - b),
    sessionNames: [...value.sessionNames].sort(),
    observedPositions: entries.filter(entry => entry.instanceId === value.instanceId && entry.sceneId === value.sceneId).length
  })).sort((a, b) => a.instanceId - b.instanceId || a.sceneId - b.sceneId);
  const result = {
    generatedAt: new Date().toISOString(),
    sourceVersion: "9589ea2b96a06fcff0190e214b810ad210505ecf9a4909e9cb911628e846cf03",
    note: "仅从历史通信提取怪物可见位置。首次进入视野、移动后重现和出生点并不等价；同句柄死亡重现也只证明该次重现位置与可见间隔，不能推出原服完整刷新数量或周期。不得不经人工依据核对直接载入为全量刷怪表。",
    scenes: maps, sessions: sessionSummaries, entries, errors
  };
  await fsp.writeFile(outputFile, JSON.stringify(result, null, 2) + "\n");
  const layouts = [...snapshots.values()].sort((a, b) => a.instanceId - b.instanceId || a.sceneId - b.sceneId);
  const runtimeEntries = layouts.flatMap(layout => layout.entities
    .sort((a, b) => a.monsterId - b.monsterId || a.x - b.x || a.y - b.y || a.handle - b.handle)
    .map((entity, index) => {
      const blockers = [];
      if (entity.owned) blockers.push("entity-owner-field-present");
      if ([3, 6].includes(monsters[entity.monsterId].type)) blockers.push("unsupported-template-type");
      if (entity.moved) blockers.push("movement-before-snapshot");
      if (!layout.initial) blockers.push("outside-initial-entry-window");
      const origin = entity.coordinateSource;
      return {
        key: `observed:${entity.instanceId}:${entity.sceneId}:${index + 1}`,
        instanceId: entity.instanceId, sceneId: entity.sceneId, monsterId: entity.monsterId,
        x: entity.x, y: entity.y, count: 1, respawnSeconds: 15,
        enabled: blockers.length === 0,
        source: `${origin.session}:${origin.line}`,
        sourceKind: "observed-placement", blockers,
        evidence: {
          appearanceSource: entity.appearanceSource, coordinateSource: entity.coordinateSource,
          snapshotSource: layout.origin, snapshotElapsedMs: layout.elapsedMs,
          originalHandle: entity.handle, templateType: monsters[entity.monsterId].type,
          masterHandle: entity.masterHandle, masterRoleId: entity.masterRoleId,
          moved: entity.moved
        }
      };
    }));
  const snapshotResult = JSON.stringify({
    version: 1,
    note: "历史会话的单时点同时可见怪物布置，并非原服出生点、全地图数量或原始刷新周期。每副本/场景优先选取入图1500ms内最大可信存活快照，不合并游走位置。respawnSeconds=15为本地规则。明确带归属字段、模板类型3/6、快照前已移动或非初始窗口的候选保留但禁用；地图边界/阻挡另由服务端校验。原始句柄仅作证据，运行时必须重新分配。",
    entries: runtimeEntries
  }, null, 2) + "\n";
  await fsp.writeFile(snapshotFile, snapshotResult);
  const report = [
    "# 历史怪物观测汇总", "",
    "由 `extract-monster-spawns.mjs` 流式解码全部原始WebSocket会话生成。原采集目录只读。", "",
    `场景组合：${maps.length}；唯一观测位置：${entries.length}；同句柄死亡重现位置：${entries.filter(value => value.deathReappearances > 0).length}。`, "",
    "| 副本 | 场景 | 类型 | 模板数 | 位置数 | 最大同时可见 | 出现消息数 |",
    "| --- | --- | --- | --- | --- | --- | --- |",
    ...maps.map(value => `| ${value.instanceId} | ${value.sceneId} | ${value.instanceType} | ${value.monsterIds.length} | ${value.observedPositions} | ${value.maxVisibleMonsters} | ${value.appearances} |`),
    "", "## 边界", "",
    "- 观测位置不直接等同原始出生点，不能据此按每个位置同时创建怪物。",
    "- 精确保留副本/场景及来源会话行号，不输出账号、票据、原始认证正文。",
    "- 以S0/3更新场景；S0/4仅收type3；S0/11追踪移动；S0/24追踪HP<=0；S0/10追踪离场。",
    "- 服务端CRC原客户端忽略且实录有零值；客户端包按已知握手派生key校验，并统计失败。",
    "- 本脚本是离线资料分析，不是项目运行或测试；未编译项目、未连接数据库。", ""
  ];
  report.push("## 同时可见布置", "",
    "`analysis/baidu-121549018/monster-spawn-snapshot.json`保留每个副本/场景单时点快照，禁止按上表全部位置创建怪物。",
    `共${runtimeEntries.length}个快照实体，其中${runtimeEntries.filter(entry => entry.enabled).length}个启用候选；其余带明确blockers。`,
    "刷新15秒属于本地设定，不从观测间隔推断。启用候选还需要服务端验证地图边界与阻挡。", "");
  await fsp.writeFile(reportFile, report.join("\n"));
  console.log(JSON.stringify({
    scenes: maps.length, positions: entries.length,
    deathReappearPositions: entries.filter(value => value.deathReappearances > 0).length,
    snapshotEntities: runtimeEntries.length, enabledSnapshotEntities: runtimeEntries.filter(entry => entry.enabled).length,
    sessions: sessionSummaries.map(value => ({
      session: value.session, lines: value.lines, packets: value.applicationPackets,
      decodeFailures: value.decodeFailures, invalidReferences: value.invalidMonsterReferences,
      crcFailures: value.clientCrcFailures
    }))
  }, null, 2));
}

await main();
