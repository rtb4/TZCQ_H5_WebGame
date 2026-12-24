# 9377 九霄30服开服第 2 天（2026-12-19）今日活动 / 充值活动线上对比

> 抓包时间：2026-12-19 09:51–10:07（UTC+8）
> 线上账号：`3820568 / 3820567`（用户指定开服第 2 天可登录账号；只读操作，未充值/未购买/未领取）
> 线上角色：`烟雨浮生`（actorId `704970102`，等级 1001，`bornServerId 327030`）
> 服务器：`serverID=327030`（九霄30服），入口 `http://wvw.9377.com/game_login.php?game=tzcq&server=327030&username=3820568&46=0&new=0&registered=0`
> 抓包方式：临时无头 Edge（端口 9237，`--mute-audio`）CDP，进入嵌套 iframe 游戏客户端（`logpay.tzcq.longget.com` → `serverlist` → MainScene）。WebSocket 帧在挂载前已建立，故采用客户端运行时状态 + 配置表只读读取作为证据。
> 原始证据目录：`D:\Tianzun\captures-9377-compare\online-day2-20261219\`

## 1. 服务器开服时间（客户端 `GameServer` 静态字段）

| 字段 | 值 |
|---|---|
| `serverID` | 327030 |
| `_serverTime` | 1797645485000 → 2026-12-19 09:58 +08 |
| `_serverZeroTime` | 1797523200 → 2026-12-18 00:00:00 +08 |
| `serverOpenTime` | 1797550754 → 2026-12-18 07:39:14 +08 |
| `serverOpenDay` | 1（从 0 计数，表示开服第 2 天） |
| `openDayAddOne` | 2（从 1 计数，供客户端各系统判断天数） |
| 今日 | 2026-12-19（周六），开服第 2 天 |

证据：`online-day2-activity-state.json`、`online-day2-dayrecharge.json`

## 2. 今日活动（CalendarCC）

### 2.1 当日限时活动列表 `CalendarCC.getOnTimeActivityList()`

| 活动 id | 名称 | showDay | 时间 |
|---|---|---|---|
| 7 | 荡妖除魔 | 2 | 12:00–12:20 |
| 8 | 双倍挖矿 | 1 | 12:20–14:20 |
| 25 | 岁典夺宝 | 1 | 16:00–16:30 |
| 1 | 神剑塔 | 1 | 19:25–19:55 |
| 26 | 岁典夺宝 | 1 | 21:00–21:30 |
| 9 | 双倍挖矿 | 1 | 21:00–23:00 |

### 2.2 开服开放日列表 `CalendarCC.getOpenDayConfig(day)` 与配置表 `CalendarOpenDayConfig.json`

- day1（2026-12-18）: `[16,5,8,17,25,6,1,26,9,19,35,36]`（12 项）
- **day2（2026-12-19）: `[16,5,7,8,17,25,6,1,26,9,19,35,36]`（13 项，新增 id=7 荡妖除魔）**
- day3（2026-12-20）: `[16,5,7,8,17,12,25,6,1,2,26,9,19,35,36]`（新增 12 必爆神宝、2 沙城争霸）

`CalendarActConfig[7]`：`荡妖除魔`，`showDay=2`，`startTime=12:00`，`endTime=12:20`，开启条件：开服第 2 天（提示“开启时间 11:45–12:05”）。
本地 1460 配置 `analysis/9377/decoded-config/tables/CalendarOpenDayConfig.json` day1/day2/day3 列表与线上逐项一致。

**结论（今日活动）**：第 2 天与第 1 天不同——新增限时活动 **荡妖除魔（id=7，12:00–12:20）**，日历开放日新增 id 7；其他限时活动相同。

## 3. 充值活动

### 3.1 每日充值 `DayRechargeCC`（按开服天数逐日开放阶段）

客户端实现：`captures-9377/objects/2d/2d0e0a...js` 中 `DayRechargeCC`：
- `regNetMsg(82, postUpdateInfo)`：`count` + 重复 `(id:int, getCount:int)` → `getInfo[id] = DayRechargeData(id, getCount)`
- `sendGetGift(id)` → `sendInts(83, id)`（C27/83 领取）
- `getDayCfg(stage)`：读取 `RechargeDailyConfig[stage]` 中满足 `openDayAddOne ∈ [dayRange[0], dayRange[1]]` 的条目
- `getDayCfgIds()`：对每个 stage，用 `checkOpenDayAddOne(dayRange[0])` 过滤
- `getRoundNum()`：从后向前取已开放 stage 的 `recharge`，作为“今日累充 X 元”显示

线上实测（2026-12-19，`openDayAddOne=2`）：
- `DayRechargeCC.getDayCfgIds()` = `[1, 2]`
- `DayRechargeCC.getRoundNum()` = `198`
- `DayRechargeCC.getInfo` = `{1:{id:1,getCount:0}, 2:{id:2,getCount:0}, 3:{id:3,getCount:0}}`

本地配置表 `RechargeDailyConfig.json`：

| 阶段 stage | dayRange | 今日累充门槛 recharge | 奖励 rewards |
|---|---|---|---|
| 1 | [1, 9999] | 98 元 | 202000×45, 201000×45, 10081×30, 元宝(33)×100000 |
| 2 | [2, 9999] | 198 元 | 202000×50, 201000×50, 10081×30, 元宝(33)×125000 |
| 3 | [3, 9999] | 298 元 | 202000×55, 201000×55, 元宝(1)×10000000, 元宝(33)×150000 |

客户端语言 `Lang.dayRecharge*`：`今日累充 $$ 元`、`可领取 $$ 次`、`每充值 $$ 元以下奖励可重复领取一次`。
客户端 `MiscConfig.dayRecharge=[91,1]` 对应任务 `SystemTypeTaskConfig[91][1]`（type=341、taskType=91、target 1/3/5/10/15/20/25…，奖励 382301、元宝×200000、213101、213102、元宝×300000、213103…）。

**结论（每日充值）**：第 2 天与第 1 天不同——第 1 天仅开放阶段 1（`getDayCfgIds=[1]`，`getRoundNum=98`）；第 2 天开放阶段 1+2（`[1,2]`，`getRoundNum=198`，新增 198 元档奖励）；第 3 天起再加阶段 3（298 元档）。每阶段按“今日累计真实充值 / recharge 元”提供可重复领取次数 `getCount`，未领取次数在当日有效。
**本地缺口**：服务端 `Game/Recharge` 未读取 `RechargeDailyConfig`，无 S27/82 推送、无 C27/83 领取与持久化 → 本地端第 1/2 天该充值活动完全缺失。

### 3.2 十倍充值 / 每日充值档位 `Recharge.getCurConfig()`

客户端 `Recharge.prototype.getCurConfig`（线上源码已保存）：
```js
var t = this.getData(0).round,
    e = iConf.DailyRechargeConfig[t],
    i = iCfgLen(e),
    o = GameServer.openDayAddOne;
if (o <= i) return e[o];
var n = iConf.LoopRechargeConfig[t];
return n ? n[iCfgLen(n)] : void 0;
```
线上第 2 天实测 `Recharge.getCurConfig()`（`round=1, day=2`）：
- 10 元：570000×10、210000×3、元宝 10000、612006×1
- 30 元：570000×10、210000×5、元宝 20000、612007×1
- 50 元：560001×1、210000×5、元宝 50000、612008×1
- 70 元：560002×1、210000×5、元宝 100000、612009×1
- 100 元：210002×1、210000×8、元宝 200000、612010×1

配置表核对：`DailyRechargeConfig` 有 round 1/2，各有 day 1..35；**逐项比较 day1..day35（RMBvalue/pay/round/index/awardList）无任何差异（diffDays=NONE）**，仅 `day` 字段随天数变为 2。
**结论**：十倍充值面板的 `getCurConfig` 会随 `openDayAddOne` 取 `DailyRechargeConfig[round][day]`，但第 1 天与第 2 天档位奖励完全相同（35 天内均相同）；规则是“按开服天数取对应 day 条目”。

### 3.3 充值/礼包类活动按开服天数开放（`ActivityConfig.timeType=0`）

线上第 2 天 `activityData` 下发 `startTime`（2026-12-19 00:00 = 1797609600）的充值/消费类活动：

| id | 名称 | 配置时间（个人开服日 0=首日） | 线上第 2 天实际开放 | 本地现状 |
|---|---|---|---|---|
| 3284 | 每日必买 | `1-0:0 ~ 4-0:0`（第 2~4 天） | 12-19 00:00 ~ 12-22 00:00 | 已在 `SupportedIds` + `DailyGiftPurchaseHelper` 支持 |
| 1188 | 沙城礼包 | `1-0:0 ~ 3-0:0`（第 2~3 天） | 12-19 00:00 ~ 12-21 00:00 | **未支持**（type2 礼包） |
| 16 | 零元购 | `1-0:0 ~ 2-0:0`（仅第 2 天） | 第 2 天（activityData 未下发 startTime，按配置） | **未支持**（Type40 仅 1606/1302） |
| 175 | 零元购 | `0-0:0 ~ 2-0:0`（第 1~2 天） | 第 1~2 天 | **未支持** |
| 1606 | 零元购 | `0-0:0 ~ 2-0:0` | 12-18 00:00 ~ 12-20 00:00 | 已支持 |
| 1302 | 零元购 | `3-0:0 ~ 23-0:0`（第 4~24 天） | 12-21 00:00 ~ 2027-01-10 | 已支持（未到开放日） |
| 1 | 开服特惠 | `0-0:0 ~ 999-0:0` | 12-18 00:00 ~ 2029-09-12 | 已支持（Type65 1/174） |
| 8888/8889 | 庆典献礼/商店 | `0-0:0 ~ 7-0:0` | 12-18 ~ 12-25 | 已支持 |
| 32/1321/1602 | 超倍返利 | `2-0:0 ~ 6-0:0`（第 3~6 天） | 第 3 天起（day2 未开放） | 后续天数待补 |

另：`ActivityConfig.timeType=3` 的 `18 材料礼包`、`61 神石特惠`、`11 土豪排行`、`1311..1314 龙宫系列` 配置为 `0-0:0 ~ 1-1`，线上实际 open 均为 12-19 00:00 ~ 12-20 00:00（每日 0 点刷新当天窗口），属于**每日循环活动**，不是第 2 天专属；本地对 18/61/11 的常驻/特判与线上每日开放行为一致（时间窗展示差异不影响开放）。

### 3.4 其他充值配置核对

- `RechargeDaysAwardsConfig`：按累计充值天数 `sum` 分组奖励，不随开服天数判定。
- `ContinuousRechargeRewardConfig`：按服务端下发的 `round/rechargeDay`（连充天数 needDay 1..7）发奖，不按开服天数静态判定。
- `RechargeDailyFreeConfig`：`openDayRange=[9999,9999]`，第 2 天不开放。
- `FirstRechargeRewardConfig/2`：按职业角色，不按开服天数。

## 4. 本轮本地端对齐清单

1. **每日充值 DayRecharge（核心，按开服天数阶段开放）**
   - 新增 `Game/Recharge/DayRechargeHelper.cs`：读取 `RechargeDailyConfig`；按 `PersonalOpenDay`（本地个人开服日，对应线上 `openDayAddOne`）决定开放阶段 `dayRange[0] <= day <= dayRange[1]`；每日可领取次数 `floor(DayRealAmount / (recharge*1000)) - claimedToday[id]`；领取校验开放阶段 + 今日次数，发放 rewards 并写入今日已领取次数；构造 S27/82 数据（全部阶段 id + getCount）。
   - `Models/RechargeInfo.cs`：新增 `DayRechargeDayStamp`、`DayRechargeClaimed` 持久化字段，`Clone` 深拷贝、`Validate` 校验。
   - `RechargeHandler.cs`：在 `SendRechargeStateAsync`/`SendRechargePurchaseStateAsync` 中推送 S27/82；注册 C27/83（`RegisterBinary(27, 83, ClaimDayRechargeGiftAsync)`，body 4 字节 int = 阶段 id）。
   - 充值后 `CardDayAmount/CardDayStamp` 变化已通过 `SendRechargeChangesAsync` → `SendRechargeStateAsync` 触发刷新，S27/82 随之下发最新可领次数。
   - 验证（静音无头 Edge）：
     - 第 1 天（PersonalOpenDay=1）`DayRechargeCC.getDayCfgIds()=[1]`、`getRoundNum()=98`；充值前 getInfo 全 0；充值 98 元后阶段 1 getCount=1；C27/83 领取后 getCount=0 且奖励入包；重复领取不成功。
     - 第 2 天（PersonalOpenDay=2）`getDayCfgIds()=[1,2]`、`getRoundNum()=198`；阶段 3 未开放 getCount=0；充值 198 元后阶段 1 getCount=2、阶段 2 getCount=1；分别领取阶段 1/2 成功、奖励入包；重登持久化一致。
     - 第 3 天（可选 override）`getDayCfgIds()=[1,2,3]`、`getRoundNum()=298`。
2. **零元购 type40 扩展 16/175**：`Type40Helper.IsSupported` 与 `ActivityHelper` 支持清单加入 16/175，按 `ActivityConfig.timeType=0` 时间窗（16 仅第 2 天；175 第 1~2 天）开放；验证第 2 天可见/可买，第 1 天 16 不可买、175 可买，第 3 天两者均关闭。
3. **沙城礼包 1188（type2）**：按 `ActivityConfig` 时间窗（第 2~3 天）在 `ActivityHelper.IsOpen`/`ActivityHandler` 中接入，验证第 2 天开放并可见（购买逻辑视表结构可复用 Type2 通用礼包路径）。
4. **今日活动日历验证**：本地 1460 第 2 天 `CalendarCC.getOpenDayConfig(2)` 与 `getOnTimeActivityList()` 应包含 id=7 荡妖除魔（12:00–12:20），并与线上 6 项列表一致（本地日历适配已有，需无头实测留证）。
5. **未纳入本轮（继续留待后续自动轮）**：每日充值任务 `taskType=91`（累计次数 1/3/5/10/15/20/25 奖励）、`ActivityType40` 的 1302/16/175 邮件返还与杀怪白嫖完整掉落、3284 每日必买奖励细节验证、第 3 天起超倍返利 32/1321/1602、`DailyRechargeConfig` round>1/第 36 天后 `LoopRechargeConfig`。

## 5. 原始证据文件

- `D:\Tianzun\captures-9377-compare\online-day2-20261219\online-day2-activity-state.json`（GameServer 字段、CalendarCC 日列表与限时活动列表、76 个活动状态）
- `D:\Tianzun\captures-9377-compare\online-day2-20261219\online-day2-recharge-probe.json`（Recharge 数据/方法探测）
- `D:\Tianzun\captures-9377-compare\online-day2-20261219\online-day2-recharge-detail.json`（`Recharge.getCurConfig()`、DailyLimit 等）
- `D:\Tianzun\captures-9377-compare\online-day2-20261219\online-day2-dayrecharge.json`（`DayRechargeCC` 实例：dayCfgIds/roundNum/getInfo、`checkOpenDayAddOne`、iConf 配置、Lang）
- `D:\Tianzun\captures-9377-compare\online-day2-20261219\online-day2-recharge-src.json`（`getCurConfig`/`getDayReward` 等客户端源码）
- `D:\Tianzun\captures-9377-compare\online-day2-20261219\online-day2-active-activities-list.txt`、`online-day2-new-or-not-day1-activities.txt`、`online-day1-vs-day2-recharge-activities.txt`
- 线上进游戏截图：`C:\Users\Administrator\AppData\Local\Temp\opencode\online-3820568-ingame.png`（可复制入证据目录）

## 6. 第59轮实测落地结果与暂停状态

- **本轮选题说明**：接续 round 58 之后；主会话完成线上开服第 2 天（2026-12-19，账号 3820568 只读）今日活动/充值活动差异抓包，并将“随开服天数变化”规则落地本地 1460 端：每日充值 DayRecharge 按天阶段（第 1 天 98 元档 → 第 2 天 198 元档 → 第 3 天 298 元档）、零元购 type40 16/175 按天开放、验证第 2 天日历/今日活动与“荡妖除魔”。同时生成未解锁内容按天路线图。按用户指示本轮完成后暂停自动修复（计划任务禁用），等待用户线上角色升级/转生。

- **线上依据（账号 3820568/3820567 只读，9377 九霄30服 serverID 327030，2026-12-19 09:51–10:07 抓包）**：
  - `GameServer.openDayAddOne=2`（`serverOpenDay=1`；`_serverZeroTime=1797523200`=2026-12-18 00:00；`serverOpenTime=1797550754`=2026-12-18 07:39:14；`_serverTime=1797645485000`=2026-12-19 09:58）。
  - 今日活动：`CalendarOpenDayConfig` day1=`[16,5,8,17,25,6,1,26,9,19,35,36]` → day2=`[16,5,7,8,17,25,6,1,26,9,19,35,36]`（新增 id=7 荡妖除魔，12:00–12:20）；day3 新增 12 必爆神宝、2 沙城争霸。线上 day2 `CalendarCC.getOnTimeActivityList()`：7 荡妖除魔(12:00-12:20)、8 双倍挖矿、25 岁典夺宝(16:00)、1 神剑塔(19:25)、26 岁典夺宝(21:00)、9 双倍挖矿(21:00-23:00)。
  - 每日充值 `DayRechargeCC`（客户端 `regNetMsg(82)`、`sendInts(83,id)`、`getDayCfgIds()` 用 `GameServer.checkOpenDayAddOne(dayRange[0])`、`getDayCfg(stage)` 遍历子档位、`getRoundNum()` 取最后开放阶段 recharge）：`RechargeDailyConfig` 为 `stage→index→row` 两层结构。阶段 1 dayRange[1,9999] recharge 98 元，奖励 202000×45、201000×45、10081×30、元宝(33)×100000；阶段 2 [2,9999] 198 元，奖励 202000×50、201000×50、10081×30、元宝(33)×125000；阶段 3 [3,9999] 298 元，奖励 202000×55、201000×55、元宝(1)×10000000、元宝(33)×150000。线上 day2 实测 `getDayCfgIds()=[1,2]`、`getRoundNum()=198`、`getInfo`={1:0,2:0,3:0}。客户端 `Lang.dayRecharge3`“每充值$$元以下奖励可重复领取一次”；`MiscConfig.dayRecharge=[91,1]` 为 taskType=91 累计充值次数任务（1/3/5/10/15/20/25 次奖励），本轮未实现。
  - 十倍充值 `Recharge.getCurConfig()` 源码：`getData(0).round` + `iConf.DailyRechargeConfig[round][GameServer.openDayAddOne]`，超过 35 天用 `LoopRechargeConfig`；线上 day2（round=1,day=2）5 档 10/30/50/70/100 元（含 612006–612010 等）。配置核对 `DailyRechargeConfig` round1/2 的 day1..day35 档位奖励逐项一致（仅 `day` 字段变化，diffDays=NONE），但取数确实随 `openDayAddOne` 变化。`RechargeDailyFreeConfig` openDayRange=[9999,9999] 不开放；`ContinuousRechargeRewardConfig[round].needDay` 连充与 `RechargeDaysAwardsConfig[sum]` 不按开服天静态判定。
  - 按开服天数开放的活动（`ActivityConfig.timeType=0`）：第 2 天新增 `3284 每日必买`（1-0:0~4-0:0，线上 open 12-19~12-22）、`1188 沙城礼包`（1-0:0~3-0:0，12-19~12-21）、`16 零元购`（1-0:0~2-0:0，仅第 2 天）、`175 零元购`（0-0:0~2-0:0，第 1~2 天）；`1606 零元购`（0~2 天）、`1302 零元购`（3~23 天，第 4 天起）；已验证 `18 材料礼包`、`61 神石特惠`、`11 土豪排行`、`1311..1314 龙宫` 为 `timeType=3` `0-0:0~1-1` 每日循环开窗（线上 open 12-19 00:00~12-20 00:00）。
  - 未解锁路线图：`analysis/9377/unlocked-roadmap-by-openday-20261219.md` 与 `captures-9377-compare/online-day2-20261219/unlocked-roadmap-by-openday-20261219.json`。`ActivityConfig` 2765 项（timeType0=471、1=1959、2=48、3=244、5=38、6=5）；`OpenSystemConfig` 858 项（字段 funName/openlevel/openday/openzs/click/opencheck/than）；按天起始日共 47 个（第 1..90 天）；未来固定节日/限时最近 2026-12-22 八荒神装/充值排行/神秘商店/奇遇商人/万界好礼/至尊累充/怪物狂欢、12-24 登录豪礼/节日助力/节日累充等；合服/跨服 timeType2 48 项、周期 timeType5 38 项、`CycleRechargeConfig` 转盘/循环充值；`FirstRechargeRewardConfig/2`、`RechargeDaysAwardsConfig`、`ContinuousRechargeRewardConfig`、`MonthRechargeConfig` 等表均可读。详细对比：`analysis/9377/online-day2-compare-20261219.md`。

- **代码（Release 构建 0 个错误、10 个既有警告；未修改任何游戏配置/decoded-config/WebRoot）**：
  - 新增 `src/WebGame.Server/Game/Recharge/DayRechargeHelper.cs`：`RechargeDailyConfig` 两层解析（`TryEntries`/`SelectRow` 按 `dayRange` 选择子档位，未命中取最后一条与客户端 `getDayCfg` 一致）；`IsOpen(day,row)`；`Available = floor(DayRealAmount / (recharge*1000)) - ClaimedToday(stage)`（未开放为 0）；`BuildUpdate` 生成 S27/82（`int 阶段数` + 每阶段 `(stage,getCount)`）；`Claim` 校验阶段存在/已开放/今日次数>0 后发放 `rewards` 并写 `DayRechargeClaimed[stage]`；`DayStamp` UTC+8 yyyyMMdd。
  - `src/WebGame.Server/Models/RechargeInfo.cs`：新增 `DayRechargeDayStamp`、`DayRechargeClaimed`（Dictionary&lt;int,int&gt;）字段；`Clone` 深拷贝；`Validate` 校验非空、键 1..999、次数≥0、条数≤64、日戳≥0。
  - `src/WebGame.Server/Game/Recharge/RechargeHandler.cs`：`using System.Buffers.Binary`；`RegisterBinary(27, 83, ClaimDayRechargeAsync)`；`SendRechargeStateAsync` 追加 `SendDayRechargeStateAsync`（登录及充值变化均推送 S27/82）；`ClaimDayRechargeAsync` 严格 4 字节小端阶段 id → `CommitGameplayAsync(Claim)` → 重新推送 82。
  - `src/WebGame.Server/Game/Activity/MiscActivityHelpers.cs`：`Type40Helper.IsSupported` 增加 `16`、`175`（零元购复用状态/购买）；`src/WebGame.Server/Game/Activity/ActivityHelper.cs`：`SupportedIds` 增加 `16`、`175`。
  - 修复过程记录：首次构建后阶段 A 登录报 `InvalidDataException“每日充值阶段开放日范围无效”`（把 stage 行直接当配置行）；修正两层结构后正常，后续三阶段+重登全部通过。

- **静音无头实测（`--headless=new --mute-audio --disable-gpu`，每阶段独立临时 profile，`window.__localAudioMuted=true`；测试服务无 override，`testuser01/test123456` ActorId=1；通过 `RoleInfo.CreatedAt` 列注入映射个人第 1/2/3 天，测后恢复基线；每阶段充值走本地内购 `Recharge.ins().showReCharge` → C27/110 → C3/19）**：
  1. **阶段 A（day1，CreatedAt=2026-12-19 00:00:00 +08，测试服务 PID 700，`phase-a-browser.json`）**：`openDayAddOne=1`；`before: getDayCfgIds=[1], getRoundNum=98, info={1:0,2:0,3:0}`；`showReCharge(18,0,4)`（98 元普通充值档，payId=18/type=0/param=4）后 `dayRmbCard=98000`、S27/82 刷新 `info={1:1,2:0,3:0}`；`DayRechargeCC.sendGetGift(1)`（C27/83）后 `info={1:0,2:0,3:0}`、背包 202000 5→50、201000 5→50、10081 0→30（各 +45/+45/+30）；重复 `sendGetGift(1)` 不变；未开放阶段 `sendGetGift(2)` 被拒不变。活动：18、61、175、1606 开放并出现在 `actIdList`（175/1606 `startTime=1797609600,endTime=1797782400`=12-19~12-21）；16、1188、3284、1302 未出现/未开放。日历 openDay1/2/3 与线上一致。DB：`DayRechargeDayStamp=20261219, DayRechargeClaimed={"1":1}, CardDayStamp=20261219, DayCardAmount=98000, TotalCardAmount=100000`。`exceptions=[]`、`consoleErrors` 仅 favicon 404、`muted=true`。
  2. **阶段 B（day2，CreatedAt=2026-12-18 00:00:00 +08，测试服务 PID 6992，`phase-b-browser.json`）**：`openDayAddOne=2`；`before: getDayCfgIds=[1,2], getRoundNum=198, info={1:0,2:0,3:0}`；98 元后 `dayRmbCard=98000, info={1:1,2:0,3:0}`；+50 元（payId=3/type=0/param=3）后 148000 保持 `{1:1,2:0,3:0}`；再 +50 元后 198000 → `info={1:2,2:1,3:0}`。领取阶段 1 → `info={1:1,2:1,3:0}`、背包 202000/201000 5→50（+45）、10081 0→30；领取阶段 2 → `info={1:1,2:0,3:0}`、背包 50→100（+50）、10081 30→60；未开放阶段 3 被拒不变；重复领取阶段 2 被拒不变。活动：16、18、61、175、3284、1606 开放且 `actIdList` 含；**1188 未接/未出现（本地缺口）**、1302 未开放（第 4 天起）；3284 `startTime=1797609600,endTime=1797868800`=12-19~12-22，16 `12-19~12-20`。**日历 `getOnTimeActivityList()` 与线上 day2 完全一致：7 荡妖除魔(12:00-12:20)、8 双倍挖矿、25 岁典夺宝、1 神剑塔、26 岁典夺宝、9 双倍挖矿**；openDay1/2/3 列表一致。DB：`DayRechargeClaimed={"1":1,"2":1}, DayCardAmount=198000, TotalCardAmount=200000`。
  3. **阶段 B 重登（重启测试服务 PID 8924 后新 profile 登录，`phase-b-relogin-browser.json`）**：`stateAfterRestart={dayCfgIds:[1,2], roundNum:198, info:{1:1,2:0,3:0}}`、`dayRmbCard=198000`；领取剩余阶段 1 → `info={1:0,2:0,3:0}`、背包 202000/201000/10081 → 145/145/90；DB：`DayRechargeClaimed={"1":2,"2":1}`、`DayCardAmount=198000` 持久化一致。
  4. **阶段 C（day3，CreatedAt=2026-12-17 00:00:00 +08，测试服务 PID 19152，`phase-c-browser.json`）**：`openDayAddOne=3`；`before: getDayCfgIds=[1,2,3], getRoundNum=298, info={1:0,2:0,3:0}`；`showReCharge(330,0,5)`（328 元档，payId=330/type=0/param=5）后 `dayRmbCard=328000`、`info={1:3,2:1,3:1}`；领取阶段 3 → `info={1:3,2:1,3:0}`、背包 202000/201000 5→60（+55）、10081 不变（阶段 3 奖励无 10081）。活动：16/175/1606 关闭（不在 actIdList），3284 仍开，18/61 每日开，1188 未接、1302 未到（第 4 天起）。日历 day3 列表与限时活动含 7/12 等（`openDay3=[16,5,7,8,17,12,25,6,1,2,26,9,19,35,36]`）。DB：`DayRechargeClaimed={"3":1}, DayCardAmount=328000, TotalCardAmount=330000`。

- **恢复与清理**：阶段 C 后 `SOURCE roleinfo-baseline.sql`（316089 bytes，round 58 恢复后的原始基线）恢复 RoleInfo；核对正式库 `rows=5, SUM(CHAR_LENGTH(StateJson))=276029, Id1 CreatedAt=1797504144 StateLen=64041, Id2-5=50312/51481/56822/53373`（`restore-final-db.txt`）；WMI 无 override 启动正式服务 **PID 22668**（10:53:25 启动，10:53:41 监听 18080，HTTP 200；10:55 API `now=2026-12-19 10:55:14 +08:00, overrideActive=false, activeSeasonId=0, isOpen=false, round=0`）；MySQL 3306 LISTEN PID 20796 保留；用户可见 Edge 保留；无头测试 Edge/profile 清理。计划任务 `TianzunAutoRepairWatchdog` 保持禁用（`watchdog.status=disabled`、`currentWork.status=paused-by-user`、`pausedByUser=true`），不启动 round 59 自动轮，等待用户线上角色升级/转生。

- **证据**：`analysis/9377/dayrecharge-verification-20261219.json`；`analysis/9377/dayrecharge-20261219/`（`phase-a-browser.json/.png`、`phase-b-browser.json/.png`、`phase-b-relogin-browser.json/.png`、`phase-c-browser.json/.png`、`phase-a-db.txt`、`phase-b-db1.txt`、`phase-b-db2.txt`、`phase-c-db.txt`、`restore-final-db.txt`、`roleinfo-baseline.sql`、`harness.log`）；`analysis/9377/online-day2-compare-20261219.md`、`analysis/9377/unlocked-roadmap-by-openday-20261219.md`；`captures-9377-compare/online-day2-20261219/`（activity-state/dayrecharge/recharge-detail/活动列表/未解锁路线图 JSON 及 WS 抓包帧）。

- **本轮未完成（不虚报）**：`1188 沙城礼包`（type2，第 2~3 天）接入与验证；`3284 每日必买` 购买/领奖流程实测（仅验证开放）；`MiscConfig.dayRecharge=[91,1]` 每日充值任务 taskType=91（累计充值次数 1/3/5/10/15/20/25 奖励）；第 3 天起 `32/1321/1602 超倍返利`（timeType0 2~6 天）；第 4 天起 19 登录奖励等；未解锁的等级/转生/跨服/节日/转盘内容仅保存配置与按天路线图，待用户线上角色升级/转生后重新只读抓包实测；原目标全部保留（T15 皇图霸业 147/14/15 农田、147/16 日志、147/24 攻击令、147/3..6/9 联盟与藩王/副指挥、士气/归属/断路/护盾、皇城 24 点、mail=889、连通扩张、147/10..15、126 余 10 type、3367；T15 其余项；T08b；T11；T16；T12/T13）。

## 7. 未解锁路线图

- `analysis/9377/unlocked-roadmap-by-openday-20261219.md`
- `captures-9377-compare/online-day2-20261219/unlocked-roadmap-by-openday-20261219.json`
