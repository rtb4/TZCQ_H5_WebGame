# 幸运转盘 type66（活动 86）协议与对齐说明（Round 137）

## 线上取证（9377 九霄30服 day5）

- 只读 CDP 抓包（2026-12-22 00:20 +08，UTC 2026-12-21T16:21Z）：
  `analysis/9377/day5-373-online-r137-20261222/online-day5-20261222.json`、`online-day5-newacts-20261222.json`。
- `openDayAddOne=5`，`openCount=93`（day4=88）。相对 day4 新增：`81 火龙任务(type7)`、`83 直购礼包(type2)`、`84 火龙好礼(type2)`、`85 火龙宝库(type43)`、`86 幸运转盘(type66)`、`3285 每日必买(type65)`、`20001 闯关礼包(type2)`；下线：`182 招财进宝(type69)`、`3284 每日必买(type65)`。
- `act373 特权专场` 在线上 day3/day4/day5 均 `exists=false/open=false`（`openIds` 不含 373），本地 r89 按 1460 配置保留入口。
- `act86` 线上状态：`exists=true, open=true, startTime=1797868800, endTime=1798300800, rechargeNum=0, receiveState=0, hasGetIndexsArr=[]`。

## 本地配置与客户端契约

- `ActivityConfig[86]={tabName:"幸运转盘",openLevel:602,startTime:"4-0:0",endTime:"9-0:0",timeType:0,activityType:66}`（个人第 5~9 天）。
- `ActivityBtnConfig[86]={type:66,classify:142,sort:31,helpId:212,clsStr:"OSATarget66Panel",activityHide:0,tableName:"幸运转盘"}`。
- `ActivityType66Config[86]` 十档顺序抽取（每档 `cost=[{id:360101,type:1,count:1..12}]` 火龙奖券，`rewards` 固定）：
  1. 382017 [幻武]月华清影（cost 1）
  2. 10755 帝级神宝随机箱（cost 2）
  3. 382214（cost 3）
  4. 270375（cost 4）
  5. 300014 仙玉×588（cost 5）
  6. 300014 仙玉×3888（cost 7）
  7. 2000801（cost 8）
  8. 10754（cost 9）
  9. 380233（cost 10）
  10. 381190（cost 12）
- `ActivityType66_1Config[86]` 十档累计充值达标赠火龙奖券 360101×1..10：`recharge=2,000,000/5,000,000/8,000,000/12,000,000/16,000,000/20,000,000/24,000,000/28,000,000/34,000,000/40,000,000`（`rechargeRatio=1000`，即 2,000..40,000 元档；`gainWay=1369`；`MiscConfig.act66JumpItemId=10099`）。
- 客户端主包（`captures-9377/objects/2d/2d0e0a...js`）：
  - 模块 966753 `ActivityType66CC`：`sendTurn(t)=sendInts(47,t)` → C25/47{int id}；`getCurRound=hasGetIndexsArr.length+1`（上限档数）；`isReceived(state,e)=(state&(1<<(e-1)))!=0`；`getCurRcgCfgIndex`=首个未领取的 66_1 档位 index。
  - 模块 422050 `ActivityType66Data.init`：`readInts(2)` → `rechargeNum, receiveState`；`readInt` → `count`；循环 `readInt` → `hasGetIndexsArr`。
  - 模块 563437 `OSATarget66Panel`（`ActType66Skin`）：`onTurnBtn` 校验 `iBag.isConsumeEnough(curCost)` 后 `sendTurn(id)`；`onRechargeBtn` 达标时 `actBaseCC.sendReward(id, cfgIndex)` → C25/2{int id, short index}，未达标跳 `iWarn.buyGoods(10099)`；`onRechargeBtn2` → `gainItemTap(gainWay)`；`updateData` 数据变更且 `isClick` → `beginLottery(hasGetIndexsArr.slice(-1)[0])`。
  - `Activity.handleAwardLogic` type66 走默认分支 `{int id, short index}`。

## 服务端实现

- 新增 `Type66Helper.cs`：
  - `Turn`（C25/47）：校验开放/未抽完 → 取当前轮 `ActivityType66Config[86][count+1]` → `RewardHelper.Consume(cost)` + `Apply(rewards)` → Counters `act66:count:86` +1、`act66:lasttime:86` → 日志。
  - `ClaimGift`（C25/2）：校验开放/档位有效/`receiveState` 未置/`rechargeNum>=recharge` → 发 rewards → Counters `act66:receive:86` 位图、`act66:receivetime:86:<index>` → 日志。
  - `WriteState`（S25/7 type66）：`int rechargeNum + int receiveState + int count + count×int hasGetIndexsArr(1..count)`。
  - `RechargeAmount` = `RechargeHelper.RealRecharge(role)`（`TotalItemAmount+TotalCardAmount`，千分之一元）；不创建任何外部支付流水。
  - `Status` 只读诊断（`GET /api/lucky-wheel/status`）。
- `ActivityHelper.SupportedIds` 追加 86；`ActivityHandler` 注册 C25/47、C25/2 分支、S25/7 type66 分支；`WebServiceEngine` 新增路由。

## 规则

- 抽奖：活动进行中且已抽轮数 < 10；每轮按当前档扣 `cost` 一次并发放该档固定 `rewards`；抽完 10 轮后拒绝「幸运转盘已经全部抽完。」。
- 充值达标档：活动进行中、档位 1..10、位未置、`rechargeNum >= recharge`；重复领取拒绝「该幸运转盘充值奖励已经领取。」。
- 存储：角色 `Counters` 的 `act66:*` 随存档持久化；重启/重登恢复。
- 禁止真实充值/内购：本地不发起外部支付，测试通过夹具注入角色累计真充额度验证达标路径。
