# 祖灵问卜（SmallFunc80 / C80/223..227）PROTOCOL（第86轮）

客户端 `PrimordialTotemSys`（模块 753308，`PackageID.SmallFunc=80`）在登录 `initLogin` 调用 `sendInfo()` 发送 `C80/223`，
其余请求由祖灵问卜面板 `PrimordialLotteryPanel`（模块 376283）、记录窗 `PrimordialLogWin`（模块 607161）触发。

## 消息定义（来自 1460 客户端 bundle protobuf 编解码原文）

| 方向 | ID | 消息 | 字段 |
| --- | --- | --- | --- |
| C2S | 80/223 | `c2sPrimordialDrawInfo` | 空 |
| S2C | 80/223 | `s2cPrimordialDrawInfo` | 1 `poolId` int32（required），2 `rewards` repeated `rewardProto` |
| C2S | 80/224 | `c2sPrimordialDraw` | 空 |
| S2C | 80/224 | `s2cPrimordialDraw` | 1 `poolId` int32，2 `rewards` repeated `rewardProto`（暂存奖励全量列表） |
| C2S | 80/225 | `c2sPrimordialDrawPoolUp` | 1 `poolId` int32（目标祖灵） |
| S2C | 80/225 | `s2cPrimordialDrawPoolUp` | 1 `poolId` int32（提升后的祖灵） |
| C2S | 80/226 | `c2sPrimordialDrawRecord` | 1 `logType` int32（1=个人，2=全服） |
| S2C | 80/226 | `s2cPrimordialDrawRecord` | 1 `logType` int32，2 `list` repeated `primordialDrawRecordProto` |
| C2S | 80/227 | `c2sPrimordialDrawFetchReward` | 1 `index` optional int32（0=一键全部，1 起=单项） |
| S2C | — | 无 227 回包 | 领取后统一用 `S80/224` 全量暂存列表同步；物品/货币变化由提交差异推送 |

嵌套消息：
- `rewardProto`：1 `type` int32（物品类型，配置均为 1）、2 `id` int32、3 `count` int32。
- `primordialDrawRecordProto`：1 `time` int32（UTC Unix 秒）、2 `actorName` string、3 `rewards` repeated `rewardProto`。

## 配置与业务口径

- `PrimordialBaseConfig`：`drawCost=[{id:150905,type:1,count:1}]`（祈魂符×1）、`maxBagCount=100`（暂存上限）、
  `bagRecycleType=[4145,4146,4147,5151]`（魂印回收，未在本轮范围）。
- `PrimordialDrawPoolConfig[1..5]`：1 燧人氏、2 羲和氏、3 神农氏、4 轩辕氏（`specialCost=[{id:150906,type:1,count:1}]` 轩辕々祈魂符）、5 女娲氏。
- `PrimordialRwardConfig[pool].rewards`：每项 `{id,type:1,count,percent}`；按 `percent` 权重随机选 1 项加入暂存（一次问卜占一个暂存条目，不合并）。
- 祖灵进阶：`C80/225 poolId` 必须高于当前祖灵、为 1..5 配置内，且该目标池自身声明 `specialCost`（与客户端 `PrimordialLotteryItem.getSpecialCost` 只对声明池显示召唤按钮并 `sendPoolUp(该池id)` 一致）；1460 配置仅池4 轩辕氏声明 `specialCost=[{id:150906,type:1,count:1}]`，消耗该目标池自己的召唤令后直接设置当前祖灵；无 `specialCost` 的池2/3/5 以“该祖灵无法使用召唤令提升。”拒绝。第98轮修正了“取首个 specialCost 但接受任意更高 target”的过宽实现。
- 记录：每次问卜写入个人记录（logType=1）与全服记录（logType=2），各保留最近 100 条（`PrimordialLogWin` 倒序展示上限 100）。第96轮起 `C80/226 logType=2` 跨角色聚合：`NetworkEngine.QueryPrimordialDrawRecordAsync` 先校验 1104 与类型，再通过 `ReadRankingRolesAsync()`（`GameRepository.GetRankingRoles` + 在线缓存合并）读取本服全部角色，`PrimordialDrawHelper.AggregateServerLogs` 合并所有角色存档的 `ServerLogs`（当前会话角色以内存最新状态覆盖持久化快照），按 `Time` 升序（同秒按 `ActorName`）仅保留最近 100 条返回；`logType=1` 仍只返回本角色 `PersonalLogs`。
- 领取：`index=0` 领取全部暂存，`index=1..N` 领取第 N 条；`RewardHelper.Apply` 发放，物品按 `ItemConfig.bagType` 自动进入主包/乾坤袋/魂印包（20 魂印装备由 `BagHelper.Add` 路由）。
- 开放门槛：与客户端 `PrimordialTotemRedPoint.postLotteryRP` 一致要求系统 1104（皇图霸业）开放；`C80/223` 查询不校验（登录无条件发送），未开放时返回初始状态。
- 存档：`RoleGameState.PrimordialDraw`（`PoolId`、`Rewards`、`PersonalLogs`、`ServerLogs`），保存前 `PrimordialDrawHelper.Validate` 校验边界。

## 第86轮限制（未虚报）

- 帮助 `HelpInfoConfig[279]` 描述的“每次问卜有概率进阶到下一档祖灵，未成功则退回第一档”未找到对应概率配置字段，本轮未实现自动升降档；`poolId` 仅由 `C80/225` 特殊符提升。
- 全服记录仅保存在当前角色存档，未跨角色聚合（已由第96轮跨角色聚合修复：`AggregateServerLogs`，见上）。
- `C80/227` 领取后以 `S80/224` 同步（客户端无 227 回包处理）。

## 第96轮修复（全服记录跨角色聚合）

- 真实缺口：第86轮 `C80/226 logType=2` 直接返回 `PrimordialDrawHelper.Logs(role, 2)` 即当前角色自己的 `ServerLogs`，与“全服记录”语义不符；修复前静音无头探测中 `testuser02`（Id2）已写入一条 seed 记录，`testuser01` 抽 1 次后 `record2` 仍只有自身 1 条，seed 未出现。
- 修复：`PrimordialDrawHelper.RequireRecordAccess` 校验 1104 与 logType；`AggregateServerLogs` 跨角色合并并截取最近 100 条；`PrimordialDrawHandler.QueryPrimordialDrawRecordAsync` 对 `logType=2` 调用 `ReadRankingRolesAsync()` 获取本服角色快照后聚合，`logType=1` 维持原个人记录路径。
- 未改游戏配置/decoded-config/WebRoot/协议生成类型；每角色 `ServerLogs` 存档仍保留（用于跨角色聚合与旧存档兼容）。

## 第98轮修复（C80/225 召唤令只能提升到声明 specialCost 的祖灵池）

- 真实缺口（修正第86轮过宽口径）：`PrimordialDrawHelper.PoolUp` 原取 `PrimordialDrawPoolConfig` 中顺序首个 `specialCost`（池4 150906×1）作为统一消耗，但只校验 `targetPool` 为 1..5 且高于当前 `PoolId`，因此可用同一枚轩辕々祈魂符把池1 直接提升到池2/3/5（包括没有召唤令配置的池5 女娲氏）。修复前静音无头探测：fixture day90/1104 开放/`poolId=1`/150906×5，`sendPoolUp(3)` 成功后 `poolId=3`、150906 5→4，再 `sendPoolUp(5)` 成功后 `poolId=5`、150906 4→3（`gapObserved=true`）。
- 客户端/配置依据：`ItemConfig[150906]` 轩辕々祈魂符 `desc` 明确“可直接向[祖灵-轩辕氏]进行问卜…可在[领域-祖灵图腾-祖灵问卜]中指定[祖灵-轩辕氏]进行问卜”；`PrimordialDrawPoolConfig` 仅 `4` 号池声明 `specialCost=[{id:150906,type:1,count:1}]`，池2/3/5 无 specialCost；客户端 `PrimordialLotteryItem.dataChanged/refreshPoolState` 对无 `getSpecialCost()` 的池隐藏 `btnGrp`，`onDrawPool` 仅在 `poolId<this.data.id` 且 `getSpecialCost` 存在且材料足够时 `sendPoolUp(this.data.id)`，因此合法请求只可能为 `target=4`。
- 修复：`PoolUpCost(config, targetPool)` 读取目标池自身 `specialCost`；缺失/为空时抛 `GameplayException("该祖灵无法使用召唤令提升。")`（在 `RewardHelper.Consume` 前校验，无消耗/无状态变化）；`PoolUp` 先保留“祖灵目标无效。”（越界/无配置）与“您当前的祖灵已经无比强大，无需使用该召唤令”（target<=当前）提示，再按目标池消耗并写入 `PoolId=targetPool`。未改游戏配置/decoded-config/WebRoot/协议生成类型。

## 第133轮（只读诊断与剩余实测，2026-12-21）

- 新增只读 `GET /api/primordial/status`（`PrimordialStatusHelper.Status`）：配置驱动的 240..255 成长类型/分支数/最高等级/所属图腾与 8 槽位、通灵 128..132 的 8 槽位与 8 档（needAct/skills/attrs）、永恒魂印 150601..150608 的 attrs/addAttr/effAttr/showEffAttr 与可穿戴槽位、bagType=20 魂印 42 件按品阶分布与回收类别、问卜 5 池 specialCost/奖励数量、规则/客户端契约/未实现项/验证证据；不读取或写入角色存档。
- 静音无头实测（Day90/1104 开放夹具，testuser01）：8 件永恒魂印 150601..150608 逐件穿戴到 150101..150108，逐件核对槽位/bag20 与 attrs/addAttr/effAttr 原始属性（187/188 各 +1200，280/281 累计各 +414,000,000，54/55/56/57/60/93/94/215/216/276/292/293/294 精确匹配）；240/2..5 顺序解封；图腾 2..5 各 8 槽穿满共 40 槽；通灵 129/130/131/132 各 8 档共 32 档激活并逐档核对面板属性与技能 1534001/1534002/1534003；241..255 共 15 类型×8 分支各 0→1 升级 120 次并逐次核对 cost1 扣费；升阶 242/245/248/251/254 的 C127/80 各 8 分支点亮 1 条随机属性且对应层 randAttrWeight>0；重登（Phase B）验证 40 槽/32 档/等级/随机属性持久化；夹具注入满级后 241/244/247/250/253=1000、242/245/248/251/254=10、243/246/249/252/255=3 共 15 项满级升级全部拒绝「该成长已达当前配置上限。」且资源/等级/属性不变；非法分支 250/9 与消耗方式 246/1 cost2 拒绝。
- 证据：`analysis/9377/primordial-remainder-r133-verification-20261221.json`、`analysis/9377/primordial-remainder-r133-20261221/`。A 35/35、B 13/13；构建 0 错误 10 既有警告；测试与正式服务均静音（`--mute-audio`）。
- 限制：自动升降档仍无概率配置字段（`HelpInfoConfig[279]`）；池5 女娲氏无客户端合法召唤入口；未做真实鼠标坐标点击面板与原生截图 UI 断言（仅 `openWin` 冒烟+原生协议）；未登录线上 9377 抓包。
