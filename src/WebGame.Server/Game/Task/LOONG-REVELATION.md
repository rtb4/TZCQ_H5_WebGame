# 神龙启示录（LoongTheRevelation，任务族 99/100）

## 固定依据

- 客户端 `LoongTheRevelationCC` 读两族系统任务：`SystemTypeTaskConfig/99/*`（41 条）与
  `SystemTypeTaskConfig/100/*`（151 条），共 192 条，全部为 `family = "system"`。
- 页签取自 `TeQuanMiscConfig`/章节表提供的 `getMaxTabCfg`，判定条件是
  `sysId` 与 `showSysId` **同时** `isSysOpen`。章节任务的 `showSysId` 是 `821~830`，
  章节自身 `sysId` 是 `811~820`、`912`、`1024`、`929`、`930`、`932`、`933`、`936~938`。
  任一缺失时 14 章页签整块不出现，只剩空面板。
- 每章最后一条 `type = 11`（例：`99/1/12 type=11 target=11`）是**章节奖励**，
  进度语义为本章已完成（已领取）任务数占 `target` 的百分比，
  不是“本章共有多少条任务”。
- 章节内的任务类型分布（诊断实测）：`361` 击杀指定 BOSS 区间、`298` 击杀指定 BOSS 列表、
  `10` 进入指定地图、`11` 章节奖励，其余为装备、道具获取、NPC 对话。

## 本服实现

| 缺口 | 处理 |
| --- | --- |
| `type=11` 无事件语义 | `TaskConfigCache` 新增 `EventKind = "loong-chapter"` |
| `type=361/298` 被判为“未接入” | 分别按 `RangeIds(param)`（`[[起,止],…]` 展开，跨度上限 5000）与 `ParameterIds(param)` 归为 `monster-kill` |
| `type=10` 进图任务不推进 | 归为 `map-enter`，由 `MapHandler.TransferSceneAsync` 提交成功后发 `map-enter` 事件 |
| 99/100 整族不下发 | `TaskHandler.AlwaysSystemGroups = [91,92,99,100]`，登录即整族下发 |
| 页签系统未开放 | `GameplaySystemHelper` required 白名单追加 `811..820`、`821..830`、`912`、`1024`、`929/930/932/933`、`936/937/938` |

- 进度计算：`TaskHelper.Refresh` 对 `loong-chapter` 调 `LoongChapterDone`，
  统计同 `Group/Index` 下 `type != 11` 且已写入领取键的任务数；
  `OnEvent` 的绝对值跳过列表含 `"loong-chapter"`，避免事件计数覆盖章节进度。
- 进图事件载荷：`new GameplayEvent("map-enter", instanceId, 1, mapId, instanceType)`，
  在 `MainlandHelper.OnMapEntered` 之后发出，保证同一次传送里大陆里程碑与进图任务都能推进。

## 诊断（account=1 逍遥人生）

- `99 族任务=41 可执行=41`、`100 族任务=151 可执行=151`（修复前大量条目带
  `缺条件语义` blocker）。
- 事件分布：`100:equip=73 | 100:item-gain=1 | 100:loong-chapter=13 | 100:map-enter=7 |
  100:monster-kill=56 | 100:npc-dialog=1 | 99:equip=2 | 99:loong-chapter=14 |
  99:map-enter=9 | 99:monster-kill=16`。
- 抽样：`99/1/5 type=361 kind=monster-kill ids=4`、`99/1/6 type=10 kind=map-enter ids=1`、
  `99/1/12 type=11 kind=loong-chapter target=11`。

## 已知边界

- `type=11` 只按“已领取任务数”推进；若玩家把章节内任务做完但未领奖，章节奖励仍不可领，
  这是刻意与客户端“逐条领完再开宝箱”的交互一致。
- `RangeIds` 有 5000 跨度上限，异常超大区间会退化为空集合并被标记 blocker，不会静默推进。
- `type=68`（指定副本杀怪）曾按 `EventMaps` 过滤归类，但 `TaskHelper.OnEvent` 的 `EventMaps`
  只在 `Family == "main"` 生效，会造成“标记可执行却永不推进”的假通过，已移除该分支。
