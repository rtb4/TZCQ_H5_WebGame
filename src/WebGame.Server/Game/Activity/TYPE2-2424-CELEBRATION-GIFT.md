# 庆典礼包 2424（type2/showType3，15 档）对齐说明 — round 154（2026-12-22）

## 1. 线上只读依据（9377 九霄30服，账号 3820568 只读）

- 只读 CDP 9237（2026-12-22 10:26–10:28 +08，Runtime.evaluate，未点击/未写入/未充值/未改线上驱动），证据：`analysis/9377/celebration-gift-r153-20261222/online-act41-2424-probe-20261222.json`。
- `openDayAddOne=5 / serverOpenDay=4`；playOpenIds 含 2424。
- `act2424`：`exists=true/open=true/startTime=1797868800/endTime=1797955200`（当天 00:00~次日 00:00 每日窗）、`dailyData/lifetimeBuyData[3]=3`（档3 已购3次）、`sumRMB=7000`、`trueByIndex=0`、`canReward=true`、`condHide=false/isShow=true/isOpen=true`。
- 线上 `Recharge.dayRmbCard=7000`（dayRmb=0、dayRmbItem=2570000）→ sumRMB=7000 与当日卡充口径一致；`sumRMB` 读取本地 `RechargeHelper.DayRealAmount(role)`（= DayCardAmount 当日值）。

## 2. 本地 1460 配置

- `ActivityConfig[2424]`：`tabName=庆典礼包`、`activityType=2`、`timeType=3`、`startTime=2-0:0`、`endTime=1-1`、`openLevel=602`、`pageSkin=OSADailyType3Skin3`。
- `ActivityBtnConfig[2424]`：`type=2`、`classify=22`、`sort=11`、`activityHide=1`、`showType=2`、`tableName=庆典礼包`、`title=act2show3_bg4_jpg`、`tapImg=titileImg_bimai`。
- `ActivityType2Config[2424]` 15 档：

| 档 | 费用 | 条件 cond | 限购 | 奖励 |
|---|---|---|---|---|
| 1 | 灵符33×98000 | type3 开服日>=3 | dayCount 5 | 202000×88、201000×88、元宝×2,000,000 |
| 2 | 灵符33×198000 | type3 开服日>=3 | dayCount 5 | 300030×100、元宝×3,000,000 |
| 3 | 灵符33×298000 | type3 开服日>=3（rpOpenDayRange 1..14） | dayCount 30 | 20444×1、元宝×3,000,000 |
| 4 | payId 1013（98元） | type3 开服日>=3 | dayCount 1 | 20444×30、10572×196、270329×1 |
| 5 | payId 1013 | type28 dayRange[3,11] + type21 属性165>=15 | dayCount 10 | 300032×900、270330×1、10572×98、元宝×500,000 |
| 6 | payId 1013 | type28 [12,16] + type21 165>=15 | dayCount 10 | 43007×1、270330×1、10572×98、元宝×500,000 |
| 7 | payId 1013 | type28 [17,19] | dayCount 10 | 43008×1、270330×1、10572×98、元宝×500,000 |
| 8 | payId 1013 | type28 [20,20] | dayCount 10 | 43009×1、270330×1、10572×98、元宝×500,000 |
| 9 | payId 1013 | type28 [21,39] | dayCount 10 | 43006×1、270330×1、10572×98、元宝×500,000 |
| 10 | payId 1013 | type3 开服日>=40 | dayCount 10 | 43010×1、270330×1、10572×98、元宝×500,000 |
| 11 | payId 1013 | type3 开服日>=50 | dayCount 10 | 3100072×1、13403×10、10572×98、元宝×5,000,000 |
| 12 | payId 1013 | type28 [3,7] | dayCount 3 | 40010×1、270329×1、10572×588、202000×128、201000×128 |
| 13 | payId 1013 | type3 开服日>=8 | dayCount 3 | 43011×1、270329×1、10572×588、202000×128、201000×128 |
| 14 | payId 316（328元） | type28 [3,14] | dayCount 1 | 20444×50、300014×2000、10572×688、10081×1088、270374×1 |
| 15 | payId 316 | type3 开服日>=15 | dayCount 1 | 10084×1500、300014×2000、10572×688、10081×1088、270374×1 |

## 3. 客户端契约与协议

- `ActivityType2Data`（主包模块 174846）：`init` 读 `short count`，每档读 `int lifetime + int serverBuy + 5×int(areaBuy, areabuyReward, bargainData, dailyData, guildBuyData)`，末尾 `int sumRMB + int trueByIndex`；`lifetimeBuyData/dailyData` 为 1 基数组（下标 1..15）。
- 条件：`getGiftShow/checkRp` 通过 `MapEnterCondData.checkCond` 校验每档 `cond`（type3 开服日、type28 开服日闭区间、type21 `Appearance(165)` 最高大陆等级）；不满足时客户端隐藏档位，服务端 `RequireCelebrationCondition` 同步拒绝。
- 灵符档：`sendBuy(index)` → `iActivity.sendReward(2424,index)` → `C25/2{int id, short index, short 0, short 1}`（10 字节）；服务端回 `S25/2=bool(1)+int(id)+short(index)+5×int` 并重推 `S25/7` type2 全量状态。
- 直购档：`Recharge.showReCharge(payId, 1, 2424*1000+index)` → `C27/110` 预检（`RechargePurchaseHelper.Resolve/Validate` → `Type2DailyPurchaseHelper.ValidateDirect` 校验开放/档位/payId/cond/日限购/累计限购）→ `C3/19` 本地内购确认（测试环境模拟，不产生真实支付）→ `Type2DailyPurchaseHelper.BuyDirect` 发奖并累计 `2424:{index}:total/daily` → 重推 `S25/7`。
- `S25/7` type2 状态：`short count(15) + 15×(7×int) + int sumRMB + int trueByIndex`；2424 的 `sumRMB` 输出当日卡充 `RechargeHelper.DayRealAmount(role)`，其余 Type2 活动维持既有 0；`trueByIndex` 保持 0。
- 每日窗口：`ActivityHelper.Times` 经 `Type2DailyPurchaseHelper.Times(2424)`，个人开服第 3 天（建角日零点 +2 天）起每日 UTC+8 00:00~次日 00:00；个人第 1~2 天返回未来窗口使 `IsOpen=false`。
- 跨日重置：`Progress` 键 `2424:day(yyyyMMdd)`、`2424:{index}:daily`、`2424:{index}:total`；`NormalizeDay` 检测 `2424:day` 变化时清零全部 `daily` 并更新 `2424:day`，`total` 保留。

## 4. 代码改动（round 154）

- `src/WebGame.Server/Game/Activity/Type2DailyPurchaseHelper.cs`：`CelebrationGiftId=2424`、`Ids/Name`、`ValidateCelebrationConfig`、`RequireCelebrationCondition`、`Times` 每日窗、`PurchaseC25`/`ValidateDirect`/`BuyDirect` 的 2424 条件与写 `sumRMB`；本轮新增 `StatusCelebration(GameConfig)` 只读诊断（15档 payId/rmb/cost/cond/rewards、activity/button/timeWindow/clientContract/onlineDay5/rules/notImplemented/verification）。
- `src/WebGame.Server/Game/Activity/ActivityHelper.cs`：`SupportedIds` 加入 `2424`（注释）；`IsOpen/Times` 沿用 `Type2DailyPurchaseHelper.IsSupported` 分支。
- `src/WebGame.Server/Game/Activity/ActivityHandler.cs`：`SendActivityChangesAsync` 增加 2424 分支（`DayRealAmount` 变化或 `2424:` 前缀 Progress 键变化 → 重推 `S25/7`）；`SendActivityAsync` 沿用 `Type2DailyPurchaseHelper.IsSupported` 的 type2 分支；C25/2 灵符档/直购档拒绝沿用既有分支。
- `src/WebGame.Server/WebService/WebServiceEngine.cs`：注册 `GET /api/celebration-gift/status`。
- 未改游戏配置/decoded-config/WebRoot/proto/Generated/DB schema。

## 5. 构建与实测（2026-12-22）

- 构建：`dotnet build src\WebGame.Server\WebGame.Server.csproj -c Release` 退出码 0，**0 错误 10 既有警告**，`00:02:12.66`（`analysis/9377/celebration-gift-2424-r154-20261222/build.log`）。
- 静音无头实测：`--headless=new --mute-audio --disable-gpu --disable-extensions --window-size=1280,720`；Port=9420 临时 config、CDP 9510/9511、profile `TEMP/opencode/r154/*` 已清理；两阶段 `muted=true`、`exceptions=[]`、`consoleErrors=[]`、`logErrors` 仅既有 favicon.ico 404；`testuser01/test123456`（ActorId=1，个人第 6 天），origin 协议 `act.sendReward(2424,index)` 与 `Recharge.showReCharge(payId,1,2424000+index)`。
  - **Phase A（24/24）**：fixture `dayRmbCard=7000 + dayRmbItem=2570000`（对齐线上 day5，sumRMB=7000）、`mainland:land=1`、灵符33=2,000,000、Progress 2424:* 清空。2424 inList/openAct/cls2424/isOpen=true、窗口 1797868800~1797955200、15 档全 0；档 0/16 拒「庆典礼包档位不存在。」；档4 走 C25/2 拒「该档位需通过充值直购购买。」；cond 档5/6/10/13/15 拒「尚未满足庆典礼包该档位的购买条件。」；灵符档 1/2/3 成功（灵符 -98,000/-198,000/-298,000；元宝 +2M/+3M/+3M；奖励 202000/201000×88、300030×100、20444×1）；直购档4 成功（98元，20444×30/10572×196/270329×1，dayRmbCard+98,000，sumRMB 105,000），重复拒日限购；直购档12 三次成功（每次 40010×1/270329×1/10572×588/202000×128/201000×128，dayRmbCard +98,000，sumRMB 203,000/301,000/399,000），第4次拒日限购；直购档14 成功（328元，20444×50/300014×2000/10572×688/10081×1088/270374×1，sumRMB 727,000），重复拒日限购；档1 误配 payId1013 拒「活动直购档位与支付档不匹配。」；final lifetime/daily=[1,1,1,1,0,0,0,0,0,0,0,3,0,1,0]、元宝 8,060,000、灵符 1,406,000。
  - **Phase B（15/15）**：保留 A 存档；fixture `2424:day=20261221`（昨日）、当日真充 0、`mainland:land=15`。重登后 dailyData 全 0（跨日清零）、lifetime 保留、sumRMB=0；跨日重买档1 成功（lifetime→2、灵符 -98,000、元宝+2,000,000）；跨日重买档4 成功（lifetime→2、dayRmbCard+98,000、sumRMB 98,000）后再拒日限购；档5 cond 满足（land=15 + dayRange[3,11]）直购成功（300032×900/270330×1/10572×98、元宝+500,000、dayRmbCard+98,000、sumRMB 196,000）；档6/7/13/15 仍拒条件；final lifetime=[2,1,1,2,1,0,0,0,0,0,0,3,0,1,0]、daily=[1,0,0,1,1,0,0,0,0,0,0,0,0,0,0]、元宝 10,560,000、灵符 1,308,000。
- DB：A-final rows=5/sumLen=317308/id1StateLen=105320/元宝 8,060,000+灵符 1,406,000/Recharge 20261222/727000/5720000；B-final rows=5/sumLen=317883/id1StateLen=105895/元宝 10,560,000+灵符 1,308,000/Recharge 20261222/196000/5916000/mainland:land=15；restore baseline 一致（Rows=5/SUM=276029/Id1=64041/CreatedAt=1797504144/货币 60000+74000/Progress2424={}/MainlandLand=1/Marker=0/ConfigSha256=22985C22...）。
- 正式服务：WMI 启动 **PID 24820**（wrapper 21424，2026-12-22 11:19:07 +08:00）；18080 HTTP 200 root 978B；**26/26 status API 200**（新增 `celebration-gift` 10524B）。
- 证据：`analysis/9377/celebration-gift-2424-r154-verification-20261222.json`、`analysis/9377/celebration-gift-2424-r154-20261222/`（含 `attempts/attempt1/` 首跑与第二次补 init 快照后 DB 一致的留档）。

## 6. 限制（不虚报）

- 线上仅只读；未抓 2424 线上写协议回包，未在线上做购买/充值。
- cond 仅档5 实测「拒绝→满足」双向；档6..15 仅测拒绝（条件满足后均为同一直购代码路径，未逐个满足个人日/开服日去实测）。
- 直购为本地内购确认流程模拟（不产生真实支付）；跨日为 fixture 昨日键+重启重登模拟，未真实等待零点或测 0 点并发。
- 未做原生面板真实鼠标点击（openWin 冒烟 + 原生协议 + 状态/提示/DB 验证）；仅 testuser01；未跑其它玩法全量回归。
