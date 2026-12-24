# 剑魂秘境（SilentFb，系统 61）

## 固定依据

- 客户端主包 `main.min.js` 中 `PackageID.SilentFb=61`，协议映射表为
  `61:{2:c2sSilentFbChallenge,3:c2sSilentFbSweep,8:c2sSilentRewardRecycles}` 与
  `61:{1:s2cSilentFbInfo,3:s2cSilentFbResult,4:s2cSilentFbMonsterCount,8:s2cSilentSweepResult}`。
- 字段号逐条取自客户端静态 protobuf 描述：`s2cSilentFbInfo.count=1/challenge=2`、
  `s2cSilentFbResult.success=1/layer=2/rewards=3/monsters=4`、
  `s2cSilentFbMonsterCount.monsterCount=1`、
  `s2cSilentSweepResult.layer=1/currency=2/items=3/monsters=4`。
- 层配置 `SilentFbConfig[1..10]`：`fbId=36801..36810`，场景号与副本号相同；
  `free` 标记首次进入免费，`cond` 为 `lvLimit(type155剑修/type180剑魂)`。
- 怪物 `SilentFbBossConfig[layer][index]`：`monsterId/x/y/uiShow/mapShow/showTomb`，
  每层 24~38 只，通关条件为清空该层全部实体。

## 本服实现

| 环节 | 行为 |
| --- | --- |
| 入口 | 只有 `C61/2` 可进入；`1/68` 普通传送被 `MapEntryHelper` 拒绝 |
| 归属 | 挑战者为个人副本归属，怪物按 `(副本, 场景, 角色)` 独占，离开即清理 |
| 次数 | 每日基础 `SilentFbBaseConfig.count` 加特殊属性 506(silentDaily)，UTC+8 自然日重置 |
| 免费 | 层配置 `free=1` 且该层未通关时不占次数 |
| 条件 | `cond` 在请求与保存候选上各校验一次，不能绕过界面直连 |
| 击杀 | 统一死亡入口登记，按刷新点去重；达标同事务发放 `passReward` |
| 结算 | 角色时钟推送 `S61/3` 结果窗后送回入场前地图或主城 50003/7003 |
| 扫荡 | 需已通关且持有特殊属性 85(silentFbSweep)，消耗一次次数，按真实怪物 `award` 抽取奖励后推送 `S61/8` |
| 回收 | `C61/8` 只确认连接；奖励已由服务端入包，不重复扣除 |

## 已知边界

- 扫荡结果中的 `recycles/smelts` 未接入统一回收规则，客户端请求被接受但不额外扣除道具。
- 未实现 20 分钟超时强制退出；玩家可主动退出或清完该层。
- `S61/4` 下发的是剩余怪物数，若原服语义为已击杀数需按实机文案再核对。

## 2026-12-11 16:05 入口点不开：被“进入第10大陆”里程碑任务挡住

- 现象：首领 → 剑神BOSS 页右下角「剑魂秘境」按钮点击后只弹提示
  `进入第10大陆开启沉默秘境`，面板完全不打开，服务端无任何协议日志。
- 客户端链路（主包模块 743629 / 775893）：
  1. `LeadFuBenSubPanel` 点击：`t.target==this.silentFbBtn && GlobalFun.gainItemTap(1567)`；
  2. `GainItemConfig[1567] = {gainWay:[363,3], sysId:741, des:"剑神々沉默秘境"}`；
  3. `gainItemTap` 先 `isSysOpen(741,true,true)`，未开则弹 `getNoOpenTips(741)`；
  4. `OpenSystemConfig[741]` 只有一条门槛 `taskLimit:[[92,1,10]]`，`checkSysTaskLimit`
     要求 `UserTask.getTaskData(92,1,10).isReceive()`，即 **state==2（已领取）**，
     停在“已完成(1)”同样不放行；
  5. 通过后走 `openCustomUI([363,3])`，363 才是 `SilentFbPanel`（皮肤名 SilentFbSkin、
     面板名“剑魂秘境”、Lang 键 `chenmomijing*`），也就是协议系统 61。
- 服务端两个缺口：
  1. `SystemTypeTaskConfig[92][1][1..18]` 是“进入第N大陆”里程碑，无 `awardList`、
     无任何领取界面；`TaskHelper.Refresh` 只把它置为可领取(1)且从不自动领取，
     客户端判定永远是 false。已改为进度达标即置 state=2 并写入领取键，
     `OnEvent` 的主轴同样当场置 2；
  2. `UserTask.initLogin` 只请求 0 组，92 族客户端自行生成 value/state=0 占位且不会补发请求，
     所以必须由服务端主动整族下发：`TaskHandler.AlwaysSystemGroups` 由 `[91]` 扩到 `[91,92]`。
  另把 `741` 加入 `GameplaySystemHelper` 的 required 白名单，使 `S0/68` 的开放系统列表
  也与客户端一致（此前 741 从未出现在 OpenSystems 中）。
- 诊断（account=1 逍遥人生，大陆12）：`92/1/1..12 state=2`、`741 ∈ OpenSystems`。

## 2026-12-11 16:20 进得去但场景不刷怪：个人副本分支漏了 SilentFb

- 现象：面板可以打开、`C61/2` 也成功下发 `S61/1`，但进图后场景空无一怪，
  小地图无 BOSS 目录，20 分钟内无从击杀，只能退出。
- 根因在 `CombatHandler.SendCombatSceneAsync` 的分支选择。剑魂秘境按个人副本承载，
  进图后 `SceneOwnerActorId(role)` 为角色 actorId（非零），而该方法的“个人副本/整层实体”
  分支此前只白名单了 `sceneOwner==0`、`DragonDungeonHelper.IsPrivateMap`、
  `StrongerTreasureMapHelper.IsPrivateMap` 三种情形。剑魂秘境全部不命中，于是落到
  “公共地图”分支——那条路径依赖同编号的共享怪物集合补发快照，个人副本根本没有这份集合，
  结果既不 `EnsureMonsters` 建实体，也不下发 `S0/4` 实体快照与 `S1/93` BOSS 目录。
- 修复：把 `SilentFbHelper.IsMap(role.InstanceId, role.MapId)` 并入该分支条件。
  于是 36801~36810 进图时统一走 `EnsureMonsters → StartMonsterTimer → S0/4 全量快照 → S1/93`；
  `MonsterSpawns` 里 `SilentFbHelper.IsMap` 那一段要求 `ownerActorId != 0` 才按
  `SilentFbBossConfig` 生成实体，个人副本恰好满足，公共归属时不会重复生成第二份。
- 连带收益：怪物实体建立后 `S61/4` 剩余数量、击杀登记与通关结算都恢复数据来源
  （此前没有实体，`silent-fb:killed` 永远为 0，清空判定不可能达成）。
