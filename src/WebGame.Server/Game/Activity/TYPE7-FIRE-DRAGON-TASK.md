# 火龙任务 81（type7）与关联火龙任务礼包 82（type2）

## 线上依据（9377 九霄30服 day5 只读抓包，未点击/未写操作）

- 证据：`analysis/9377/day5-373-online-r137-20261222/online-day5-newacts-20261222.json`、`online-day5-20261222.json`（2026-12-22 00:22 +08 CDP 9237 只读 Runtime.evaluate）。
- `openDayAddOne=5`、`serverOpenDay=4`；day5 相对 day4 新增 `81/83/84/85/86/3285/20001`，下线 `182/3284`；`openIds` 含 81、不含 82。
- `act81`：`exists=true, open=true, startTime=1797868800, endTime=1798300800`（432000s=5天）、`isUnlockCostReward=false, score=0`；初始 `listData` 17 条：index1 `num=1,isTaskFinsh=1`，index2..4 `num=1,isTaskFinsh=0`，index5..17 `num=0`，`totNum` 全 `-1`，`rewardState` 全 `[0,0]`。
- `act82`：`exists=true, open=false, startTime=1797868800, endTime=1798300800`、`lifetimeBuyData/dailyData=[null,0,0,0,0]`、`sumRMB=0, trueByIndex=0`。

## 本地 1460 配置与客户端消费

- `ActivityConfig[81]`：火龙任务 / timeType=3 / `4-0:0~5-7` / openLevel=602 / activityType=7 / pageSkin=`ActType7Panel11Skin`。
- `ActivityBtnConfig[81]`：type=7 / classify=142 / sort=1 / related=82 / clsStr=`OSATarget7Panel11` / activityHide=0 / tableName=火龙任务。
- `ActivityType7Config[81]` 17 档：
  - 1..4 `type=237` 累计登录 1..4 天（group2，target 1/2/3/4；奖励 360102×20/40/60/80 + 270321/270323/270325/270326）。
  - 5..9 `type=361` 盘古地图杀怪 1000/2000/4000/6000/10000（group3，param `[[39041,39101],[39401,39445]]`，turn=1346）。
  - 10..15 `type=357` 剑神密藏抽奖 100/200/500/1000/2000/4888 次（group4，turn=1184，GainItemConfig[1184].gainWay=[528,1]，系统 678）。
  - 16 `type=353` 购买其中 3 个礼包（group1，target=3，param `[82001..82004]` = 关联活动 82 第 1..4 档；奖励灵符33×3,880,000 + 270372×1）。
  - 17 `type=238` 完成全部任务（group5，target=16，param `[81001..81016]` = 81 第 1..16 档；奖励 360102×1288）。
- `ActivityConfig[82]`：火龙任务礼包 / timeType=3 / `4-0:0~5-7` / openLevel=602 / activityType=2；无 `ActivityBtnConfig[82]`；`ActivityRelatedIdConfig[82]={related:81,aId:82}`。
- `ActivityType2Config[82]` 4 档（`showGroup=1`、`sort=2..5`、`count=1`）：
  - 档1：`payId=313`（rmb 12），奖励 360102×388 + 270326×1 + 10572×188。
  - 档2：灵符33×1,880,000，奖励 320801×1 + 10572×100 + 10081×150。
  - 档3：灵符33×2,880,000，奖励 206001×1 + 10572×200 + 10081×180。
  - 档4：灵符33×4,880,000，奖励 202000×328 + 10572×300 + 10081×225。
- 客户端主包（`captures-9377/objects/2d/2d0e0a...js`）：
  - `ActivityType7Data`（模块 696944）：S25/7 读 `isUnlockCostReward(int)` + `count(int)` + 每档 `index(int)` + 4 ints（num / rewardBits / totNum / isTaskFinsh）+ score + scoreState；`sortN` 客户端计算 `num>=target ? 已领2:0 : 1`。
  - `ActivityType7ListData`（模块 295452）：`readInts(4)`，`rewardState[0]=bit0`、`rewardState[1]=bit1`；`isReceived()` 普通看 `rewardState[0]`。
  - `ActivityType7CC`（模块 679876）：type=t7。
  - `OSATarget7Panel11`（模块 853872）：`getListData` 合并 `tabMap[group]` 与 `ActivityType2Config[related=82]` 中 `showGroup==group` 的档位（type=2）；`OSATarget7Item11`（模块 584965）type1 点击 `sendReward(id,index)`，type2 点击 `sendBuy(index)`。
  - `ActivityBCC.doActInfo`：`checkSend` 对 `ActivityBtnConfig[id] || ActivityRelatedIdConfig[id]` 请求 C25/7，故 82 在 actIdList 中可被拉取数据；`isOpenAct(82)` 因 `ActivityBtnConfig[82]` 缺失返回 false，与线上 `open=false / openIds 不含 82` 一致。
  - 领奖 C25/2：`int(81) + short(index) + short(0) + int(1)`（12 字节）；回执 `S25/2 = byte(1)+int(81)+short(index)`，随后重推 S25/7。

## 服务端实现（round 142）

- 新增 `FireDragonTaskHelper.cs`：81 配置严格校验、timeType=3 五天窗口（个人第 5~9 天）、`OnRealLogin` 登录日位图 `fire-task:81:loginDays`、`OnMonsterKill` 真实击杀累计 `81:kills`（param 区间、上限 10000）、`81:draws` 预留（剑神密藏）、82 已购档数 `82:{index}:total>=count`、第 17 档按前 16 档已领取数（`Claimed 81:1..16`，口径同活动 62 完成全部目标）、`ClaimTarget`、`WriteState`（S25/7 type7）、只读 `Status`（`GET /api/fire-dragon-task/status`）。
- `ActivityHelper`：`SupportedIds` 加 81/82；`Times` 接 81；`ClaimTarget` 接 81；`OnEvent` 接 `OnMonsterKill`。
- `ActivityHandler`：`SendActivityAsync` 增加 81 type7 分支。
- `LoginHandler`：真人登录登记 81 登录日。
- `Type2DailyPurchaseHelper`：`Ids` 加 82、`Name(82)=火龙任务礼包`；82 第 1 档走既有直购链路（C27/110+C3/19 本地内购确认），第 2..4 档走 C25/2 灵符购买；购买后 `SyncGiftProgressKey` 写 `81:giftPurchases` 触发 `SendActivityChangesAsync` 自动重推 81 面板；无 `dayCount` 的档位 `dailyData` 保持 0（与 83 直购一致）。
- `WebServiceEngine`：新增 `GET /api/fire-dragon-task/status`。
- 未改游戏配置 / decoded-config / WebRoot / proto / Generated / DB schema。

## 实测（2026-12-22，静音无头 Edge `--mute-audio`，testuser01 Id=1）

- 证据：`analysis/9377/day5-firedragontask81-r142-verification-20261222.json`、`analysis/9377/day5-firedragontask81-r142-20261222/`。
- Phase A（29/29）：配置 17 档/4 档、81/82 S25/7 初始（81 窗口 1797868800..1798300800，登录 1 天 num=1、fin=1；82 lifetime/daily=0，openAct=false/inList=true/conf 缺失）、OSATarget7Panel11.getListData 合并（group1 5 项 [16,1,2,3,4]，group2 4，group3 5，group4 6，group5 1）、面板冒烟、status API 200；领档 1（360102+20/270321+1）、未达成/非法档/重复领拒绝；82 档 1 直购（rmb 12、真充 +12,000、360102+388/270326+1/10572+188）、档 2/3/4 灵符购买（-1,880,000/-2,880,000/-4,880,000）与限购拒绝；81 档 16 达成领取（灵符 +3,880,000、270372+1），档 17 进度 2 未达成拒绝。
- Phase B（22/22）：重登持久；夹具 `81:kills=4000`、`81:draws=100` → 档 5/6/7（1000/2000/4000）与档 10（100）达成并领取；档 8（6000）/11（200）/档 2（登录 2 天）/档 17（前 16 档已领 6）拒绝；重复领取与 82 限购拒绝。
- Phase C（8/8）：夹具补齐前 16 档已领取（2,3,4,8,9,11,12,13,14,15）与 `81:kills=10000`、`81:draws=4888` → 档 17 `num=16, isTaskFinsh=1`，领取成功（360102+1288），重复领拒绝。
- DB A/B/C-final 与客户端一致；restore 恢复 baseline（Rows=5/SUM=276029/Id1=64041/CreatedAt=1797504144/currencies 60000+74000/RulesSame=true）；config 恢复 Port=18080；WMI 正式服务 PID 14640（wrapper 16852），18080 HTTP 200，25/25 status API 200（fire-dragon-task 9234B）。

## 限制（不虚报）

- 剑神密藏抽奖系统（OpenSystemConfig[678]）本地未接入，type357 抽奖次数保持 0（预留 Progress `81:draws`）；本轮用夹具注入验证档位展示/领奖。
- 盘古地图杀怪怪物 39041..39445 本地 `monster-spawns.json` 候选 2230 条全部 `enabled=false`，未做真实进图击杀；`OnMonsterKill` 已接真实 `monster-kill` 事件，本轮用夹具 `81:kills` 验证。
- 第 17 档测试用夹具补齐未真实领取的 2,3,4,8,9,11,12,13,14,15 档已领取状态；真实路径已通过档 1/5/6/7/10/16 领取与档 17 进度计算验证。
- 原生 OSATarget7Panel11 真实鼠标坐标点击未自动化（使用原生协议 + getListData 直接调用 + openWin 冒烟 + 截图）。
- 未在线上 9377 做任何点击/购买/写操作；82 档 1 直购为本地内购确认流程模拟，不涉及真实支付。
