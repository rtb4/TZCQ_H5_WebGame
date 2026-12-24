# 天罚殿 / 五行地狱 / 苍天神域：面板报错与“传送目标尚未开放”

三张实测截图分别是三类不同故障，根因与服务端改动记录如下。全部改动只在本服适配层与
WebGame.Server，未改采集资源、未改客户端主包。

## 天罚殿：面板一打开就抛 `Uncaught TypeError: Cannot read properties of undefined（e.updateList）`

- 报错位置 `main.min.js` 第2行，落在主包模块 `TianFaDianPanel` 的 `updateList` 里，
  不在通用 `ComScrollList`，也不是适配层拦截。
- `TianFaDianPanel.childrenCreated` 先构造 `smiteTempleAry`
  （`SmiteTempleConfig` 按 `showLimit` 与修为属性过滤），随即调用 `updateList()`：
  `setList(this.list, this.smiteTempleAry)` 后读 `this.cc.tianFaDianData.leftCount`。
- `TianFaDianCC.regPb(135, postTianFaDianInfo)` 只在收到 S1/135 时才 new `TianFaDianData`。
  服务端此前没有任何天罚殿协议处理器，`tianFaDianData` 恒为 undefined，
  于是每次打开面板都在 `updateList` 抛异常，右侧页签与层列表全部刷不出来。
- 已补：登录期与入场后推送 S1/135，上行 C1/136 领悬赏。
  - 正文是 Protobuf（固定客户端描述符 `clt2srv.s2cSmiteTempleInfo`）：
    field1 `leftCount`、field2 `huntIndex`、field3 `state`，均 int32。
  - 每日次数取 `SmiteTempleBaseConfig.dailyCnt`（当前配置为5）。
- 归属口径：原服“归属次数”按 BOSS 击杀归属结算，本服没有归属结算，
  改为**每次进入天罚殿层扣一次当日次数**（与福利BOSS 1/168 同口径）。
- 悬赏口径：`huntIndex` 记录当日进入的最深一层（无记录时指向第1层），
  `state` 0 可领、1 已领；C1/136 按该层 `huntRewards` 入包后回推 S1/135。
- 45层副本号 405101~405145 早已在 `MapEntryHelper.IsLocalFairyland` 放行，
  `GameConfig.Monsters.HighLandRanges` 也按 `InstanceConfig.minMapShowIds` 补过 BOSS 种子，
  因此本次只缺状态包。

## 五行地狱：点“前往挑战”弹“该传送目标或分支尚未开放”

- 该提示只来自本服适配层 `WebRoot/client-adapter.js`：`userFb.sendEnterFb` 用
  `/api/client-settings` 下发的 `canEnter` 白名单做闸门，未命中即 `unavailableTransfer()`。
- `FiveElementFbSelectPanel` 的挑战按钮传的是
  `CommonNpcFbConfig[149..153][层].fbId/sceneId`，即
  **葵水200101~200110、青木200201~200210、离火200301~200310、厚土200401~200410、
  庚金200501~200510 共50个独立层实例**，不是 200002。
- 此前 `IsLocalFairyland` 只放行了 200002，50个层实例都是 type102 + cross1，
  通用规则按“副本类型需专用流程/跨服副本”置 `canEnter=false`，所以点任意一层都被拦。
- 已补：50层实例统一放行；`HighLandRanges` 同时加这50段，
  由 `AddHighLandMinMapSeeds` 按各层 `minMapShowIds`（3501xx/3502xx…三组BOSS）
  补本地 BOSS 种子，避免放行后进空图。
- 层内门槛（`ScenesConfig.cond` 的 type27 五行之力 801~805）仍由客户端
  `FuncEnterCC.getPassCondIndex` 预检；本服未实装五行之力成长，实际只有第1层
  （全部 `>=0`）能通过预检，更高层会提示“五行属性不足，无法挑战”。

## 苍天神域：点“前往挑战”弹同一条提示

- 面板 `BlessRelicBossPanel` 已判定“副本已开启”（`getPassCondIndex` 通过），
  卡在适配层白名单：`InstanceConfig[26701]` 是 type0 + `isPublic=0`，跨服半区 26702
  再加 `cross=1`，`GetBlockers` 给出“非公开副本需要独立实例及归属”/“跨服副本需要跨服入口”。
- 已补：26701~26708（苍天神域、先天秘境、荒古禁地、混沌遗迹的本服/跨服图）放行，
  并按 `minMapShowIds`（781101~781148）补 BOSS 种子。
- 本服 `KFServerSys.isKF` 为假，客户端只会取本服半区（26701/26703/26705/26707）；
  跨服半区一并放行只为避免后续切换时再次被拦。

## 已知缺口

- 天罚殿的 45 层门槛来自角色属性 690（雷帝修为），本服尚未实装雷帝修为属性，
  客户端 `getMaxLayer` 恒为第1层，更高层会提示条件不足；`AttrPowerConfig` 257/258
  的增伤同理未接。
- 天罚殿 `ItemConfig[10096]` 挑战券（useType 81）已接入 `ItemUseHelper`（2026-12-20），
  原“用券加次数无效”已修；归属击杀计数同批接通。
- 五行地狱“归属次数 0/5”、苍天神域“归属奖励”仍无服务端状态包，面板显示的是客户端默认值；
  归属（首刀/击杀归属）与结算未接通。
- 三处入口只保证“能进图、图里有 BOSS、能打”；归属奖励、翻牌与掉落结算仍走通用
  掉落规则，不等同原服。

## 2026-12-20 天罚殿：归属计数、挑战券、面板资源与「立即完成」（实测）

- **归属计数**：`CombatAttackHandler.applyKillProgress` 里按 `SmiteTempleHelper.IsBossKill(config, sceneId, instanceId, monsterId)`
  判定“该层 BOSS 被击杀”，写 `role.Game.Counters["smite-temple:boss-owner"] += 1` 并 `TaskHelper.Refresh`。
  不比较出手实体，宝宝/飞剑/分身打死同记在出手角色身上；层内小怪与别处同号怪不计数。
- **摘掉的老错**：`GodsTransformTaskConfig/100` 的 `boss-owner` 原先只有事件消费方、没有生产方，
  任务永远 0/40。现在 `TaskHelper.Refresh` 的 `boss-owner` 分支读持久累计，不再走事件累加。
  实测日志：`天罚殿归属：逍遥 击杀 43105，累计 2 次` … `击杀 43220，累计 6 次`（43217~43220 是层内归属怪击杀）。
- **挑战券**：`ItemUseHelper.Registry` 新增 `Register(81, … SmiteTempleHelper.AddCount …)`，
  10096 天罚殿挑战券每次 +1 当日归属次数，`Left = dailyCnt + added - used`，跨日清 `add`。
- **面板图标空白**：`S1/175` 预览数据一直是对的（43108 的 8 项奖励：320002 / 2112301~2112306 / 10022×30），
  空白是首次请求时 `ResolveMissingResourceAsync` 同步补下载（日志 `静态请求卡住 9 秒/11 秒`）把客户端拖死。
  现在 `ServerEngine` 启动后 `resources.PrefetchAsync(SmiteTempleHelper.ResourceWarmupPaths(config))`，
  六路并发预取 45 层的 BOSS/小怪头像与 `award`、`huntRewards` 图标，实测日志：
  `资源预取开始：321 个路径。` → `资源预取完成：新增 22 个，已有 299 个。`（40 秒）。
  复核：`/h32/0/res/item/10433.png`、`2112301~2112306`、`200111`、`res/monsterHead/monhead2072|2073.png` 全部 200。
- **「立即完成」扣了材料却不完成**：`TaskHelper.FinishByCost` 扣完材料只把内存 `task.Progress` 置满，
  下一次 `Refresh` 又按绝对值（归属累计 6）重算回 6/40、状态 0。
  现在扣材料时同事务写 `Counters["task:skip:" + definition.Key] = 1`，
  `Refresh` 在状态判定前用该标记把 `Progress` 顶到 `Target`，状态落到 1（待领取）。
  实测日志：`立即完成 GodsTransformTaskConfig/100：已扣材料 270374×1，进度置 40，进入待领取。`
  随后 `天罚殿归属任务 … 进度=40/40 状态=2`（已领取）。
- 注意：`GodsTransformTaskConfig/100` 的 `cost` 是 `270374 3280元充值卡 ×1`，点一次扣一张，按配置原样保留。


## 2026-12-20 天罚殿：重登不再被踢回盟重（实测日志）

现象：`Log_20261220` 里出现过 `跨服地图登录归一：405108/405108 → 盟重 50003/7003`。
天罚殿 45 层的 `InstanceConfig` 带 `cross=1、isPublic=0、type=46`（原服走跨服战场承载），
`LoginHandler.NormalizeCrossBattleLogin` 把这套当成跨服实例，凡从 4051xx 掉线重登一律送回盟重，
当日归属次数已经扣掉、人却白跑一趟。

修复：`NormalizeCrossBattleLogin` 开头加白名单，`SmiteTempleHelper.IsMap(config, instance, scene)`
命中天罚殿层时直接返回（日志 `天罚殿登录保持：4051xx/4051xx 不归一，原地续玩。`），
其余真跨服实例（沙城等）行为不变。
