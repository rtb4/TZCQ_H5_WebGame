# 全部玩法开放（OpenAllInstances / OpenAllSystems）

本服是单进程本地复刻，原服的跨服组网、私有实例归属、专用结算流程与多周养成条件都不存在。
按"把未开放的玩法都开放"的运营目标，增加两个开关，把原服靠外部条件拦住的入口统一放开，
同时保证进图之后不是空场。

## 开关

| 位置 | 键 | 默认 | 作用 |
| --- | --- | --- | --- |
| `config.ini` `[GameSetting]` | `OpenAllInstances` | 1 | 放开全部副本实例入口 |
| `config.ini` `[GameSetting]` | `OpenAllSystems` | 1 | 放开 `OpenSystemConfig` 里的全部玩法系统 |

源码默认值同样是 1（`ServerSettings`），`bin/Release/net10.0-windows/config.ini` 已写入两个键。
置 0 即回到"按原服条件逐条校验"的旧行为，不需要回滚代码。

## 入口侧改动

- `MapEntryHelper.ComputeBlockers`：开关打开时不再产出任何静态阻断，只保留真实不可进的
  "没有可通行落点"。`/api/client-settings` 的 `canEnter` 全部为真，`blockers` 为空。
  实测 2,154 个副本场景条目全部 `canEnter=true`（改动前 1,359 条被拦）。
- `MapEntryHelper.ValidateEntry`：1/68 切图时的场景条件组（大陆章节、图鉴数量、五行之力、
  雷帝修为等）不再校验。次数、门票、死亡、渡劫等真实成本仍由各玩法自己的处理器核对。
- `GameplaySystemHelper.Refresh`：把 `OpenSystemConfig` 的全部系统号写入 `OpenSystems`，
  登录/变化推送的 S0/68 因此覆盖完整，客户端 `isSysOpen` 不再隐藏入口。
  例外：694「沙城争霸」仍被清除（活动日历已改用 773 作为入口）。
- `0/66` 系统点击（`DragonDungeonHandler.UnlockAncestralBossAsync`）：旧实现只接受始祖法象
  996，其余抛"该系统点击功能尚未接通"。现在对 `OpenSystemConfig` 内任意系统号都按
  "已点击且已开放"回执 S0/66，重复点击幂等；996 仍走原有八件装备 + 解锁事实校验。

## 客户端侧改动（`WebRoot/client-adapter.js`）

服务端放开后，客户端自己的场景条件预检仍会先拦一次：`FuncEnterCC.getPassCondIndex(scene)`
返回 0 表示不可进，调用点（聊天链接传送、NPC 传送、NPC 列表、自动寻路、配置筛选、图标锁）
都是 `0 === index ? 弹条件提示 : 发 1/68`。原服那套条件在本服恒不满足，表现为"面板写着
未开启，点了只弹字"。

适配层因此包装 `getPassCondIndex`：场景号命中本地目录中 `canEnter=true` 的条目时返回 1，
其余保持原判定。目录来源仍是 `/api/client-settings`（缓存 300 秒，改完需 Ctrl+F5）。

## 刷怪侧改动（`Data/GameConfig.Monsters.cs`）

`AddHighLandMinMapSeeds` 原来只遍历静态 `HighLandRanges`，开关打开后改为遍历 `InstanceConfig`
全部实例，按各自 `minMapShowIds` 补真实 BOSS/小怪模板种子。

新增两级兜底，只在"进得去但一怪没有"的私有副本上生效，公共场景（主城、野外）不处理：

1. `AddFamilyFallbackSeeds`：按 `InstanceConfig.type` 找同家族里第一个带 `minMapShowIds` 的副本，
   借它的可杀模板补怪，来源记为 `local-family-seed`。
2. `AddGenericFallbackSeeds`：家族也没有模板时（通天 28、法则之路 55、炼狱 93 这类原服由
   玩法处理器动态刷怪的图），用通用小怪模板补 3 只，来源记为 `local-generic-seed`。

落点始终由中心连通区可通行格决定，不伪造原服观测坐标。覆盖变化（同日重启对比）：

| 指标 | 改动前 | 改动后 |
| --- | --- | --- |
| 有刷怪配置的副本场景 | 589 | 1,729 |
| 实体位置 | 57,557 | 64,478 |

仍空场 425 个（当时），按类型：type0×117、type120×40、type98×40、type31×36、type93×31、type20×20、
type26×18、type80×11。这一版只能按各自玩法单独绑定刷怪点，不能靠兜底硬塞。

### 公共副本空场补种（收口）

380 个空场里 379 个是 `isPublic=1`（主城/野外/跨服秘境/图腾圣殿/炼狱/暗域/天帝迷宫…），
而上面两级兜底都显式跳过公共实例，于是这批图进场只有地板。新增 `AddPublicEmptyInstanceSeeds`，
放在所有专门补种之后、`ApplyMonsterDensity` 之前执行：

1. 同 `type` 家族有 `minMapShowIds` 模板 → 借模板补，来源 `local-family-seed`；
2. 家族也没有模板 → 按场景进入条件里的等级门槛（`ScenesConfig.cond` 的 `id=14`，即等级/转生）取等级阶梯：
   小怪 `100001~`（Lv10 起）、首领 `120101~`（1 阶『领主』BOSS，Lv30 起 10 级一阶），
   每图 6 小怪 + 1 首领（15 秒 / 120 秒重生），来源 `local-ladder-seed`，属本地占位；
   没有等级门槛的跨服/充值图按 Lv999 档取模板。
3. 主城/村庄 `type20`（盟重省、银杏村庄、遗忘之地等）按设计不刷怪，不参与补种。

2026-12-21 重启实测：家族模板 149 张、等级阶梯占位 211 张、主城/村庄 20 张跳过；
刷怪目录 2,134 个副本场景 / 86,871 个实体位置。启动日志拆成两行，便于持续核对：

- `主城/村庄按设计不刷怪 20 个：type20×20。`
- `战斗副本空场已清零：全部可进入副本均有刷怪点。`

## 代价与缺口

- 765 个 `isPublic=0` 私有实例、360 个 `cross=1` 跨服实例变成"所有人共享同一份场景"，
  没有独立重置与结算。单人本地服用可以接受，多人时会互相抢怪。
- 天罚殿 45 层依赖角色属性 690（雷帝修为）、五行地狱十层依赖 801~805（五行之力），
  服务端仍未实装，面板上的层数过滤与属性增伤显示可能为零。
- `ItemConfig[10096]` 天罚殿挑战券（useType 81）未接 `ItemUseHelper`，用券加次数无效。
- 五行地狱"归属次数 0/5"、苍天神域"归属奖励"仍无服务端状态包。
- 开放不等于实现：部分系统面板只有 UI，没有对应的处理协议，点进去可能是空面板或
  仍会收到"该系统点击功能尚未接通"以外的业务拒绝。

## 验证

1. `dotnet build -c Release --no-restore`（工作目录 `src\WebGame.Server`）。
2. 关掉管理窗口的旧实例，重新 `dotnet WebGame.Server.dll` 并在窗口点「启动服务」。
3. `http://127.0.0.1:18082/api/client-settings` 里 `maps` 全部 `canEnter=true`。
4. 浏览器 Ctrl+F5 重新拉 `/local/client-adapter.js`，再点原先进不去的入口。
5. 启动日志应出现"仍为空场的副本 …"一行，用于跟踪剩余缺口。

## 开服天数口径（世界地图「开服31天后开放」红字）

- 世界地图 `WorldMapConfig` 三个大陆节点的门槛：第16大陆 `type3 value=15`、第17大陆 `value=31`、第18大陆 `value=38`。
- 客户端两处判定：`MapEnterCondData.checkCond` 的 `MapEnterCondType.openDay=3` 分支原本读
  `GameServer.openDayAddOne`（= 0/23 首字段 + 1，本服下发的是角色个人建角天数），
  而 `client-adapter.js` 已把它改成优先读 `window.localServerOpenDay`
  （来自 `/api/client-settings` 的 `serverOpenDay`，即 `GameConfig.ServerOpenDay`）。
- 服务端 `GameplayConditionHelper` 的 `case 3` 用 `config.ServerOpenDay >= required` 判定。
- 本次实机是「运行目录 config.ini 的 OpenTime 与源码不一致」：
  `src\WebGame.Server\config.ini` 写 `2026-10-25`，`bin\Release\net10.0-windows\config.ini` 还停在 `2026-11-24`
  → `ServerOpenDay` 只有 27，31/38 两条都判不过，面板显示「开服31天后开放」红字。
- 处理：把运行目录 `OpenTime` 同步为 `2026-10-25T00:00:00+08:00`（备份 `config.ini.bak-opentime`），
  重启后 `/api/client-settings` 返回 `serverOpenDay=57`，15/31/38 三条同时满足。
- 口径提醒：`0/23` 首字段仍是角色个人建角日（活动/跨日刷新依赖它），
  世界地图与跨服入口的开服日一律以 `GameConfig.ServerOpenDay` 为准；两者不一致时以 HTTP 的 `serverOpenDay` 为准。
- 若以后要求更多开服天数门槛（如 60/100 天）通过，只改 `config.ini` 的 `OpenTime` 即可，两端会同时生效。
