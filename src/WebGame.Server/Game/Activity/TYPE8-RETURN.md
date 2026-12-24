# 开服第3天 type8 投资活动（超倍返利32/1321/1602、福星高照1604）

## 配置与客户端依据
- `ActivityConfig`：32/1321/1602（超倍返利）、1604（福星高照）均 `activityType=8`、`timeType=0`、`startTime=2-0:0`、`endTime=6-0:0`（个人第3天00:00至第7天00:00，即第3~6天可领）、`openLevel=602`；`ActivityBtnConfig` 对应 `type=8, classify=22`。
- `ActivityType8Config`：四个活动均为单档 `tab=1`，`day=1..4`，无 `cost`/`only`/`freeInvest`；`payId`：32/1321/1602=17（98元）、1604=311（328元）。`RechargeListConfig[17].rmb=98`、`[311].rmb=328`。
- 客户端 `ActivityType8CC`（模块469411）：`sendBuyAct8Award(t,e)` → `C25/39 {id,index}`（仅当档位配置带 `cost` 道具购买时由面板调用）；四个活动均为 `payId` 付费档（无 `cost`），`OSATarget8Panel.payBuy` 走 `Recharge.showReCharge(payId, RechargeType.activity=1, 1000*id+index)` → 客户端 `C27/110` 检查 → 本地 `recharge-adapter.js` 内购模式自动发送 `C3/19` 确认（不涉及真实支付）。
- 客户端 `ActivityType8Data.init`（模块404115）：`int 档位数`，每档 `ActivityType8SingleData.parse` 读 4 个 int：`index, isBuy, nowDay, isGet(位图)`。
- 客户端 `Activity.handleAwardLogic`（模块109871）type8 分支写 `int id + short index + short day`；`OSATarget8GetItem` 领奖调用 `iActivity.sendReward(id, index, day)` → `C25/2`。

## 服务端实现（round 88）
- `Type8ReturnHelper`：`Ids=[32,1321,1602,1604]`；`TryPayId/PayId` 从配置 day1 行读 payId；`NowDay=clamp(PersonalOpenDay-2,0,天数)`；购买事实 `Activities.Progress[id:buy:index]=1`；领取事实 `Activities.Claimed` 的 `id:index:day`；`WriteState` 编码 S25/7 type8 正文。
- `ActivityHelper.SupportedIds` 加入四个活动，使用通用 `IsOpen/Times`（timeType0 + openLevel602）。
- `ActivityHandler`：
  - `C25/2` 对 type8 校验 body=8 字节、活动开放、已购、天档合法、`day<=nowDay`、未领，再经 `RewardHelper.Apply` 发放配置 `rewards`，回 `S25/2 {byte 1,int id}` 并推送 `S25/7`。
  - `S25/7` type8 分支输出 `WriteState`。
- `C25/39`：`CheckFlyingSwordInvestmentAsync` 在 578 之外分发四个活动到 `C27/110` 检查（`PayId=配置day1.payId`，`RechargeType=1`，`Param=id*1000+index`）。
- `RechargePurchaseHelper`：`type=1, param=id*1000+index` 时 Resolve 校验配置 payId，Check 校验活动开放与未购，Buy 记录购买事实（本地内购确认后直接到账并计真充；不扣除抵扣道具、不执行真实支付），随后 `RechargePurchaseHandler` 推送对应活动 `S25/7`（含幂等重传分支）。

## 错误提示
- 未购领奖：“请先购买该投资档位。”
- 重复购买：“该投资档位已经购买。”
- 未开放天档：“该投资奖励尚未开放。”
- 非法天档：“投资活动奖励天档无效。”
- 重复领取：“该投资奖励已经领取。”
- 无效档位 C25/39：“投资活动档位无效。”

## 范围与未覆盖
- 578 飞剑投资保留原专用实现（含 `ActivityType8_1Config` 七日分支与免费合集）。
- 32/1321/1602/1604 线上 9377 day3 实际返回 1602/1604；32/1321 线上未返回原因未取证，本地按 1460 配置一并开放支持。
- 第 4 天 1302 零元购 / 373 特权专场、day3 日历 12 必爆神宝 / 2 沙城争霸等为后续待办。
