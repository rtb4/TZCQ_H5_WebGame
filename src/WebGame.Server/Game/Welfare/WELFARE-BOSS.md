# 福利BOSS（FuLiBoss，系统 1 Guanqia 的 168/172）

## 固定依据

- 客户端 `FuLiBossCC.initLogin` 发 `sendBaseProto(168)`（空包）取次数，
  回包读两个 int：`leftCount`（今日剩余）、`addCount`（道具追加）。
  面板“剩余/总数”按 `leftCount / (dailyCnt + addCount)` 显示。
- 层详情 `FuLiBossPanel.requestBossRelive` 发 `sendInts(172, layer, bossId)`；
  回包由 `FuLiBossDetailData.parse` 顺序反解：
  `double preActorId / double curActorId / int[5] = {layer, monster, hp(百分比), preServerId, curServerId} /
  string preBelong / string curBelong`。
- 层配置 `WelfareBossConfig[1..11]`：`fbId` 与 `sceneId` 相同（303001~303011），
  `index` 为层号，`bossId` 为 40001~40011，`jumpId=1563` 为面板入口，
  `showCond` 决定该层在界面上是否展示（例：第 1 层要求 `dayRange=[1,7]` 且 `limit id=14 <= 4999`）。
- 杂项 `WelfareBossMiscConfig`：`dailyCnt=1`、`cntItem=10090`、`windowType=363`、
  `isShowHideDay=[999,9999]`、`enterEff=welfareboss_eff`。

## 本服实现

| 环节 | 行为 |
| --- | --- |
| 入口 | `1/68` 普通传送，`MapHandler.EnterMapAsync` 最前面拦截 `WelfareBossHelper.IsMap` |
| 归属 | **公共副本**（`ownerActorId == 0`），同服玩家共享同一只 BOSS 与血量 |
| 次数 | 每日 `WelfareBossMiscConfig.dailyCnt`（UTC+8 自然日重置）+ 道具追加次数 |
| 追加 | 道具 `10090`（`useType 78`）在 `ItemUseHelper.Registry` 注册，每用 1 个当日额度 +1 |
| 刷怪 | `WelfareBossHelper.Spawns` 按层生成单只 `bossId`，落点优先地图出生点，否则场景中心最近可通行格 |
| 扣次 | 入场前 `Consume`，次数不足抛 `今日福利BOSS挑战次数不足。`；已在该图不重复扣 |
| 状态 | 每次入场与使用 10090 后主动重发 `S1/168`，面板剩余次数即时刷新 |

## 关键字段与常量

- `WelfareBossHelper.SystemId = 1`、`CountItemId = 10090`
- 计数键：`welfare-boss:day`（当日）、`welfare-boss:used`（当日已用）、`welfare-boss:add`（追加，跨日保留）
- `Left = dailyCnt + add - used`，`Added` / `Used` 均按 `ItemUseCountHelper.CurrentDay()` 判跨日

## 已知边界

- 刷怪不走 `Data/monster-spawns.json`：该表里 303001~303011 只有 `enabled:false`、
  坐标 -1 的候选记录，套用普通可杀怪生命周期会被
  `归属型模板或守卫不能套用普通可杀怪生命周期` 挡掉，因此按 `WelfareBossConfig` 直接生成。
- BOSS 击杀奖励未按层发放独立掉落表（原服为全员归属结算），当前走通用怪物掉落。
- 层与层之间不做进度解锁校验，`showCond` 仅由客户端控制是否展示入口。
