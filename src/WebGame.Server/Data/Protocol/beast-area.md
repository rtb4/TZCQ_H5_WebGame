# 魂兽领域（BeastAreaCC）本服实现

客户端：`BeastAreaCC`（`systemId=55`）、面板 `BeastAreaPanel`；配置 `BeastAreaConfig`（26 个领域）、`BeastAreaWarConfig`（26 个出战位）、`BeastAreaLvConfig`（战位→等级）、`BeastAreaBreakthroughConfig`（战位→突破档）、`BeastAreaAttrConfig` / `BeastAreaEquipAttrConfig`（技能与材料品质）。

## 为什么以前永远提示“该战位未解锁”

`checkDeploy(pos)` 的第一个判断是 `getWarPosData(pos).unlock`，而 `unlock` 只在两处被置真：

- `postAllData`（S2C **55/1** `s2cBeastAreaData`）：收到 `warPos` 数组里的每个战位都 `unlock=true`；
- `postPosData`（S2C **55/2** `s2cWarPosInfo`）：单个战位变更后同样 `unlock=true`。

服务端此前一条 55 系协议都没有，`posMap` 恒空 → `getWarPosData` 现造一个 `unlock=false` 的对象 → 点出战、升级、突破全部走“该战位未解锁”。

## 协议

| 方向 | 编号 | 消息 | 字段 |
| --- | --- | --- | --- |
| C→S | 55/1 | `c2sWarPosOpen` | `int32 warPos=1` |
| S→C | 55/1 | `s2cBeastAreaData` | `repeated beastAreaInfoProto beastArea=1`、`repeated beastAreaWarPosProto warPos=2` |
| S→C | 55/2 | `s2cWarPosInfo` | `beastAreaWarPosProto warPos=1` |
| C→S | 55/2 | `c2sWarPosUpLv` | `int32 warPos=1` |
| C→S | 55/3 | `c2sWarPosBreakthrough` | `int32 warPos=1`、`repeated double uid=2` |
| S→C | 55/4 | `s2cBeastAreaInfo` | `beastAreaInfoProto info=1` |
| C→S | 55/4 | `c2sBeastAreaEquip` | `int32 id=1`、`int32 pos=2`、`double uid=3` |
| S→C | 55/5 | `s2cBeastAreaEquipInfo` | `int32 id`、`int32 pos`、`int32 equipId` |
| C→S | 55/5 | `c2sBeastAreaWar` | `int32 warPos=1`、`int32 id=2`（领域编号） |
| C→S | 55/6 | `c2sSetProperty` | 领域技能选择 |

子消息：

- `beastAreaInfoProto{ int32 id=1; bool isWar=2; repeated keyValueProto posData=3 }`
- `beastAreaWarPosProto{ int32 pos=1; int32 lv=2; int32 bLv=3; int32 id=4 }`（`id` 是该战位出战的领域编号，0 为空）
- `keyValueProto{ int32 key=1; int32 value=2 }`

所有 `required` 字段（`warPos` 的 pos/lv/bLv/id、`beastArea` 的 id/isWar）即使为 0 也必须写，否则客户端抛 `missing required`。

## 本服策略

- **26 个战位全部下发为已解锁**：`s2cBeastAreaData` 直接列出 `BeastAreaWarConfig` 的全部战位。原服要按 `cond`（法象 201/301/401）或 `cost`（战位 6：888W 灵符；战位 7~26：出战位拓展卡 710005）逐个解锁，而客户端 `canUnlock` 会先用 `getPassCondIndex` 卡住法象条件，本服没有法象进度会永久卡死。因此不做解锁门槛，`55/1` 只做幂等回执。
- **出战**：`55/5` 校验战位与领域编号存在、同一领域只能占一个战位，写入 `PosArea` 后回 `55/4`（领域 isWar）+ `55/2`（战位 id），客户端两处状态才会同时刷新。
- **升级**：`55/2` 要求该战位已有出战领域，扣 `BeastAreaLvConfig[warPos][lv+1].cost`（1 级起为魂兽之息 710019），等级 +1 后回 `55/2`。
- **未接通**：突破（55/3，需要按品质/部位挑兽骨作材料）、领域装备（55/4 C2S）、领域技能（55/6）。装备走的是常规装备协议（领域部位 EquipType 1090~1271，袋 15 已支持），面板里的装备操作仍可用。

## 出战的前置条件（客户端侧，不是服务端拦的）

`checkDeploy` 还要求所选领域 `isActive`：`BeastAreaConfig[id].equipPosArr[corePos-1]` 这一位上穿着的物品 id 必须等于 `coreEquipId`。例如玄龟御域要 1090 位穿着 700000「玄龟御域の兽魂」。没有核心兽魂时提示的是“领域未激活/请先激活”，与“战位未解锁”是两种提示。

## 存档

`BeastAreaStateInfo`：`PosLv`、`PosBLv`、`PosArea` 三个字典（战位→等级/突破/领域），随角色 JSON 持久化并在 `GameRepository.Validate` 校验；不存解锁位（恒全开）。
