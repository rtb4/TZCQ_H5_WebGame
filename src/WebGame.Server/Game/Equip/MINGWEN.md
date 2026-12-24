# 铭文/宝石镶嵌（122）

## 客户端真实布局（main.min.js MingWenCC / MingWenData）

- `sendWearMingWen(roleId, equipPos, posId, bagType, handle)`：`writeInts(0, roleId, equipPos, posId, bagType)` + `writeDouble(handle)`，共 28 字节。
- `sendTakeOffMingWen(roleId, equipPos, posId)`：`writeInts(3, roleId, equipPos, posId)`，共 16 字节。
- `sendWearAllMingWen(list)`：`writeInt(count)`，每条先 `writeInts(equipPos, posId, bagType)`
  （12 字节）再 `writeDouble(uid)`，每条 20 字节 —— **实例号在条目内偏移 12，不是 8**。
- `S122/1` 由 `postInitData` 解析：先 `readInt()` 忽略一位，再 `readInt()` 角色数；每角色 `readInt()` 取 `roleId`，随后 `MingWenData.parser`：
  - 外层 `readInt()` 次数，每次 `readInts(2)` = `[装备位, 该位槽数]`；
  - 内层 `槽数` 次 `readInts(2)` = `[铭文槽, 宝石物品ID]`；
  - 结果存入 `mingWensArr[装备位][铭文槽]`。

## 本服实现要点

- **实例编号必须是 double**：客户端 `handle` 来自背包 S 包的 `readDouble`，服务端按
  `BinaryPrimitives.ReadDoubleLittleEndian` 读回再转 `long`。早期用
  `BitConverter.ToInt64` 直接解释 8 字节，任何宝石都匹配不到实例，表现为
  “背包里明明有宝石，却提示背包中没有可镶嵌的宝石”。
- **一键镶嵌的条目偏移**：`count` 后面每条 20 字节，读装备位 +0、铭文槽 +4、背包类型 +8、
  实例号 **+12**。偏移写 8 会把 bagType 和 uid 高半字当双精度，报“铭文镶嵌的宝石实例编号无效”。
- **S122/1 必须按外层/内层嵌套写**：`[忽略, 角色数, roleId, 外层数, (装备位, 槽数, (铭文槽, 宝石ID)...)...]`。
  只写 `[槽数, (装备位, 宝石ID)...]` 会让客户端把槽数当成外层数，已镶嵌的宝石一颗都不显示。
- **宝石身份与槽位按配置复核**：`ItemDescConfig[descIndex].type == 59` 才是铭文宝石
  （`ItemConfig.descIndex=122` 的黄金也是 `ItemDescConfig` 记录，旧判定会把它当宝石）；
  再要求 `desc.pos` 含装备位、`desc.point` 含铭文槽，与客户端
  `getCanWearMingWens` / `isPosOfEquip` 用的是同一份字段。
- **装备位上限 1300**：`EpigraphEquipPosConfig` 含 1272~1285 圣装位，不能按 32 截断；
  槽位开放优先读 `EpigraphEquipTypeConfig[equipType].points`，再退回
  `EpigraphEquipPosConfig[pos].stoneCnt`，最后才是通用 0..4。
- **装备位必须有真实装备**：`HasEquipment` 额外要求 `BagHelper.IsEquipment`。
- **宝石实例离开背包**：镶嵌成功后实例从 `Game.Items` 移除（叠放只减一），槽位只记物品编号；
  卸下按新实例 `BagHelper.AddInstance` 归还。旧实现把宝石标成 `EquipSlot=装备位` 留在背包，
  `BagHelper.Validate` 会判“物品容器、格位或实例状态无效”（装备位物品要求 `Index=-1` 且必须是装备），
  单点镶嵌因此整包失败。
- **一键镶嵌是尽力而为**：客户端会把没有装备的部位、已被前一条消耗掉的宝石一起发来，
  单条不成立只跳过，不整批回滚；全部失败时才抛第一条原因。

## 诊断口径

`J:/tzcq_diag` 的 `⑤` 段会挑一件 `desc.type=59` 且 `pos/point` 命中 0/0 的真宝石，克隆角色执行
Wear → `BagHelper.Validate` → `State` 模拟解析 → TakeOff → 再校验，用于回归。
