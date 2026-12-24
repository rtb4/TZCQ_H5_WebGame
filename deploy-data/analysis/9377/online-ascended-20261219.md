# 线上 9377 角色升级/转生后解锁内容抓取与自动推进报告（2026-12-19）

生成时间：2026-12-19T05:08:57.778Z；账号：3820568/3820567 (仅登录/游戏内操作，不充值)；服务器：九霄30服 serverID=327030（openDayAddOne=2）。

## 1. 角色状态变化（抓包对比）
- 旧基线（2026-12-19 09:51 抓包）：烟雨浮生 actorId 704970102，level **1001**，job 1，未转生，地图 盟重省(一大陆)。
- 当前实时（iSubRoles.getRole(0)）：**lv=4000、zsLv=40、subJob=2、job=1、exp=0、power=1956661**；角色列表缓存 proto 显示 level=3910/zsLv=40/job=102。
- 当前/近期地图：青霭蜃阁(400018，40 转条件) → 自动进入 咒怨古冢(400019，4000 级条件)；主线追踪已完成（isAllMainTaskFinished=true）。
- 主界面已开放入口图标 MainUICC.getIconIdList() 数量：**393**。

## 2. 已解锁系统（线上 858 项逐项实测 OpenSystem.checkSysOpen）
- 总计 858 项：已开放 **207**，未开放 651，错误 0。
- 配置规则对比：旧角色（level1001/zs0/day2）应开 439 项 → 当前（level4000/zs40/day2）应开 456 项，理论新增 17 项；线上实际因升级/转生新开放 **17** 项，逐项一致：
  - [123] 好友（openlevel=60, openday=1, openzs=2）
  - [235] 挑战首领（openlevel=3000, openday=1, openzs=0）
  - [404] 云野仙境（openlevel=1, openday=2, openzs=10）
  - [516] 回收提示（openlevel=200, openday=1, openzs=20）
  - [533] 女儿国（openlevel=60, openday=1, openzs=18）
  - [534] 天乾大陆（openlevel=60, openday=1, openzs=18）
  - [535] 昆仑仙域（openlevel=60, openday=1, openzs=24）
  - [536] 狮驼国（openlevel=60, openday=1, openzs=24）
  - [537] 瑶池圣境（openlevel=60, openday=1, openzs=27）
  - [538] 神域大陆（openlevel=60, openday=1, openzs=27）
  - [611] 大陆镇守BOSS（openlevel=100, openday=0, openzs=7）
  - [629] 血脉（openlevel=60, openday=2, openzs=12）
  - [694] 沙城争霸（openlevel=2000, openday=1, openzs=0）
  - [791] 功能预告（openlevel=3000, openday=1, openzs=0）
  - [842] 瑶池仙境（openlevel=3000, openday=2, openzs=0）
  - [852] 神女装备（openlevel=3000, openday=2, openzs=0）
  - [1145] 战意熔炉（openlevel=2000, openday=1, openzs=0）

## 3. 活动数据对比
- 当前 activityData 116 项、旧第2天抓包 116 项，onlyNow=[]、onlyOld=[]。
- 结论：活动数据 id 集合与第2天旧抓包完全一致（116 项）；升级/转生未新增或移除活动数据 id，已开放活动以 activityDetails.open=true 为准。
- 当前 open=true 活动 102 项（含 10001.. 子活动/13011.. 等）；actIdList 76 项。

## 4. 已解锁/可达地图与大陆
- 第5大陆 WorldMapConfig[5]：sceneId=7006（万妖森林，五大?），fbId=50006，cond=佩戴12级火龙之宝 或 达到4000级+40转（当前角色 lv4000/zs40 满足）。
- 30–45 转可达场景（ScenesConfig 条件 id33 转生等级）共 14 个：
  - [7005] 禁语峡谷(四大陆)（需 30 转；前置 []；）
  - [26028] 天篆仙域·十七层（需 30 转；前置 []；）
  - [30000] 岁典夺宝（需 30 转；前置 []；）
  - [400014] 永冬圣所（需 30 转；前置 [7004]；角色达到30转）
  - [401002] 永冬圣所二层（需 30 转；前置 [7004]；角色达到30转）
  - [26029] 天篆仙域·十八层（需 31 转；前置 []；）
  - [400016] 悬门天堑（需 35 转；前置 [7005]；角色达到35转）
  - [401003] 悬门天堑二层（需 35 转；前置 [7005]；角色达到35转）
  - [36103] 仙古遗迹·深处（需 36 转；前置 []；）
  - [7006] 万妖森林(五大陆)（需 40 转；前置 []；）
  - [400018] 青霭蜃阁（需 40 转；前置 [7005]；角色达到40转）
  - [401004] 青霭蜃阁二层（需 40 转；前置 [7005]；角色达到40转）
  - [400020] 噬灵荒原（需 45 转；前置 [7006]；角色达到45转）
  - [401005] 噬灵荒原二层（需 45 转；前置 [7006]；角色达到45转）
- ScenesConfig 名称/条件含大陆/仙域/仙境/神域等共 72 个；主干大陆 7002–7021 覆盖二大陆(10转)…十八大陆(150转)。

## 5. 任务与自动推进（觉醒试炼 / 转职试炼）
- 任务面板初始 6 条：觉醒试炼(taskId=19,type27)、神器现世(360001)、领取第3大陆礼包(260003)、跨服频道发言一次(240006)、新服狂欢送真充(6)、抢首杀送充值卡(7)。
- 自动推进链：
  - task19(chapter 6) 觉醒试炼：青霭蜃阁(400018)，击杀任意怪物 3/50 → 50/50 → 已完成：sendTaskReward(19) 领任务奖励；smallGetStateArr 1..6；自动合成 iLevelAttr.sendLevelUp(0,223,3,1) 等级0→1（消耗480004×1+480001×100，获得1270019×1）
  - task20(chapter 7) 觉醒试炼：咒怨古冢(400019)，击杀任意怪物 0/50 → 自动进入副本并自动战斗中；后台驱动持续监控 → 完成后自动领奖/合成/下一章
- 自动方式（全程静音无头 Edge 9237，--mute-audio）：
  - 自动战斗：AiMgr.autoFindEnemy()（autoFight/killTarget 生效，任务19 从 3/50→50/50 约 6 分钟）；
  - 进入副本：iFb.enterFenben(400019,400019) 成功切换到咒怨古冢(400019) 并自动开打；
  - 领任务/章节奖励：GodTaskNewCC.sendTaskReward(taskId)、autoGetSmallAndBigReward()/sendSmallChapterReward(chapter)；
  - 合成升级：iLevelAttr.sendLevelUp(0,type,id,1)（主角色 roleIndex=0；实测 {223,3,1} 等级 0→1，消耗 480004×1+480001×100，得 1270019×1，任务推进到 task20 chapter7）；
  - 后台自动驱动脚本 PID 5056 仍在运行，按状态机自动完成剩余章节：进入下一副本→自动战斗→领奖→合成→下一章；日志：captures-9377-compare/online-ascended-20261219/auto-awake-state.jsonl 与 captures-9377-compare/online-ascended-20261219/auto-awake-actions.log。
  - 最新状态样本：{"ts":"2026-12-19T05:08:51.309Z","loop":37,"map":"咒怨古冢","mapID":400019,"autoFight":true,"killTarget":true,"lv":4000,"zsLv":40,"job":{"taskId":20,"state":0,"part":31,"str":"前往[咒怨古冢] 击杀任意怪物(22/50)","progress":{"cur":22,"max":50}},"cfg":{"id":20,"support":3,"chapter":7,"sceneIdLeft":400019,"targetScene":[{"fbId":400019,"sceneId":400019}]},"small":[1,2,3,4,5,6]}
  - 最近动作日志：
    - [2026-12-19T05:02:46.965Z] driver start
    - [2026-12-19T05:05:59.287Z] progress still 12/50 after 9 loops; refreshed autoFindEnemy
    - [2026-12-19T05:07:30.413Z] progress still 12/50 after 18 loops; refreshed autoFindEnemy

## 6. 第3大陆礼包（未充值限制）
- 配置 LandGiftConfig[3]：cost 灵符×120000；RMB 按钮条件 recharge=30000（不充值，不采用 type=2）；奖励 1260019×1、354035×1、119102×1、119107×1、119113×1、202000×30、201000×30、元宝×1000000。
- mainLandGiftList 当前：index1/2 已购（buyType=2,buyCount=1），index3 buyType=0/buyCount=0 未领；协议 sendBuyMainLandGift(3,1) 为灵符购买。
- 本轮未使用任何充值/支付接口；未确认灵符余额足够前不执行消耗，记录为待处理（用户授权可消耗灵币但不充值）。

## 7. 证据文件
- stateJson: `captures-9377-compare/online-ascended-20261219/ascended-state.json`
- detailJson: `captures-9377-compare/online-ascended-20261219/ascended-detail.json`
- openSystemsJson: `captures-9377-compare/online-ascended-20261219/open-systems.json`
- compareSummaryJson: `captures-9377-compare/online-ascended-20261219/ascended-compare-summary.json`
- scenesJson: `captures-9377-compare/online-ascended-20261219/ascended-scenes.json`
- autoFightLog: `captures-9377-compare/online-ascended-20261219/autofight-progress.jsonl`
- autoAwakeState: `captures-9377-compare/online-ascended-20261219/auto-awake-state.jsonl`
- autoAwakeActions: `captures-9377-compare/online-ascended-20261219/auto-awake-actions.log`

## 8. 最新自动进展（等级丹自动使用 / 转生 / 任务21）

更新时间：2026-12-19T06:11:15.066Z

- **用户新规则（已写入 AGENTS.md / REPAIR-RULES.md / tools/auto-repair-prompt.txt）**：线上角色有等级丹/经验丹且当前等级可提升时，必须自动使用等级丹直至不能提升，再继续自动挂机/任务；全程禁止充值/内购/支付。
- **等级丹自动使用实测**：`LevelSystemCC.ins().getCurCfg().id=283005`（5000级等级丹，lvLimit 4000–4999，MaxLv 5000），`canUse(283005)=true`；`setAutoUse(283005,1,1)`（数字 id；upIndex=1/branchUpIndex=1 = 1颗+5级）后内置 `autoUseLvDanTimer` 每 1 秒自动 `sendUseDan`，`checkIsAutoUse=true`，lv 实测 4000→4005→4025→……→**4645**（283005 存量 119 颗快速消耗中，预计至 ~4600 或耗尽/切换下一等级丹）。
- **转生实测**：`LevelTypeAttrLvType.zs=2`；`iLevelAttr.getData(0,2,1)` 初始 level=40/canUp=true（消耗 330005×10+元宝200000，下一档 300000）；连续 `sendLevelUp(0,2,1,1)` 后 level=**45**（canUp=false），`iFb.checkEnterFb(400020)` 由 false 变 **true**。
- **驱动 v2 PID 19668 状态**：自动进入噬灵荒原(400020)（task21 觉醒试炼 0/50），autoFight/killTarget=true；当前进度：{"map":"噬灵荒原","mapID":400020,"lv":4645,"zsData":{"level":45,"canUp":true},"job":{"taskId":21,"state":0,"part":32,"str":"前往[噬灵荒原] 击杀任意怪物(4/50)","progress":{"cur":4,"max":50}},"pill":{"id":283005,"canUse":false,"auto11":true},"pillBag":0}。
- 驱动会继续：毒丹用尽/不可提升→继续自动战斗；任务要求更高转生/等级时自动转生/用丹或记录阻塞；击杀满→自动领奖/章节奖励/合成→下一章；进入下一地图；日志继续追加 `auto-awake-state.jsonl` 与 `auto-awake-actions.log`。
- 最近动作：
  - [2026-12-19T06:01:15.200Z] enter task map task=21 from 400019 to 400020 {"ret":false}
  - [2026-12-19T06:01:23.344Z] enter task map task=21 from 400019 to 400020 {"ret":false}
  - [2026-12-19T06:01:31.463Z] enter task map task=21 from 400019 to 400020 {"ret":false}
  - [2026-12-19T06:01:39.601Z] enter task map task=21 from 400019 to 400020 {"ret":false}
  - [2026-12-19T06:01:47.704Z] enter task map task=21 from 400019 to 400020 {"ret":false}
  - [2026-12-19T06:01:55.849Z] enter task map task=21 from 400019 to 400020 {"ret":false}
  - [2026-12-19T06:02:03.865Z] driver end loops=420
  - [2026-12-19T06:10:15.262Z] driver v2 start
  - [2026-12-19T06:10:15.532Z] pill auto: {"id":283005,"canUse":true,"pick":{"up":1,"br":1},"already":true,"sent":true} lv=4540
  - [2026-12-19T06:10:15.617Z] enter task map task=21 from 400019 to 400020 ok

## 9. 18:29 +08 恢复自动推进（断魂崖 task23）

- 驱动恢复 PID 7712（driver-v3.pid）；转生 48→49→50（iLevelAttr zs type=2/id=1，50 后 canUp=false）；成功进入 断魂崖(400022)，task23 觉醒试炼 0/50 自动挂机中。
- 2026-12-19 18:27 实时：lv=5000、zsData.level=48→50、power=1999333、当前地图 断魂崖(400022)、背包 330005=90、当前等级丹配置 283006 背包 0/canUse=false（283005 已耗尽）。
- 最新状态：{"map":"断魂崖","mapID":400022,"lv":5000,"zsData":{"level":50,"canUp":false},"autoFight":true,"killTarget":true,"job":{"taskId":23,"state":0,"part":34,"str":"前往[断魂崖] 击杀任意怪物(3/50)","progress":{"cur":3,"max":50}},"pill":{"id":283006,"canUse":false,"auto11":false},"pillBag":0}

## 10. 驱动 v3 自愈等待型上线（PID 16816，2026-12-19 18:32 +08）

- 旧驱动 v2 PID 7712 已停并替换为 v3 PID 16816（同一 auto-awake-driver.mjs 升级版）；阻塞（转生材料不足/等级丹暂尽/进图失败/领取无进展/合成材料不足）不再退出，改为记录一次 WAITING(blocked) 后每 2 分钟自动重试；条件恢复后自动继续转生/吃丹/进图/战斗/领奖/合成。
- 当前：断魂崖(400022) task23 觉醒试炼 7/50（18:32:11），autoFight/killTarget=true，lv=5000，转生属性 50（canUp=false），当前等级丹配置 283006 背包 0 不可用（283005 已用尽）。
