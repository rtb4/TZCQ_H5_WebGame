# 跨服战令：付费面板空白与本服“黄金”抵扣购买

面板 `BattlePassActiveWin` 的两个付费档位在原服走充值通道（`RechargeListConfig` 里
`advancedPayId=387` 30元、`supremePayId=388` 98元）。本服没有支付通道，两个按钮点下去
既不会扣费也不会发货，面板两列付费奖励也一直是空的。改动只在本服服务端与适配层，
未改客户端主包、未接入任何真实支付。

## 客户端链路

- 系统号 `PackageID.Task = 9`，状态与上行都是消息 `82`：
  `BattlePassCC`（主包模块 839942）构造函数里 `regNetMsg(82, postInfo)`，
  因此**状态必须由服务端在登录时主动推**，客户端没有“拉取状态”的上行包。
- 面板按钮 `onTouchTap` → `buy(payId)` → `getSys("Recharge").showReCharge(payId, RechargeType.BattlePass)`。
  `RechargeType.BattlePass` 不在 `RechargePurchaseHelper.Check` 已支持的充值类型里，
  所以不能指望原生“检查→确认”抵扣链路顺手支持它。
- 领奖上行：`sendGetAward` 写 `round`、`count`，再逐个写要领取的等级。

## 协议正文（固定布局，不是 Protobuf）

`S9/82`（`postInfo`）：

1. `int` round
2. `int` level
3. `int` exp
4. `double` endTime
5. `int` 档位数
6. 每档：`int` 档位号（1 免费、2 高级、3 至尊）、`int` 段数，
   每段 `int` 段号 + `double` 位图（32级一段，按位表示已领等级）

`C9/82`：

- 首 `int` 为 `0` → 购买哨兵包，后接 `int payId`（本服新增，原服不会发）。
- 首 `int` 为轮次 → 后接 `int count` 与 `count` 个等级，按当前轮次领三档奖励。

## 服务端实现

| 文件 | 职责 |
| --- | --- |
| `Game/BattlePass/CrossBattlePassStateInfo.cs` | 轮次存档：PassCycle/Round/Level/Experience/EndTime/Bought 位图/三档已领集合 |
| `Game/BattlePass/CrossBattlePassHelper.cs` | 周期切换、经验推进、三档领取、黄金抵扣购买、82 正文编码、任务经验分流 |
| `Game/BattlePass/CrossBattlePassHandler.cs` | 注册 `9/82`、购买/领奖分支、登录与变化后推送 |

- 周期：`CrossBattlePassbaseConfig.roundDay=30`，按 `ServerOpenDay` 折算轮次序号，
  在 `CrossBattlePassConfig` 的 1~8 轮里循环取轮；切轮清空上一轮等级、购买与领取事实。
- 经验：`taskType=120` 的任务奖励里道具 `100024` 不再入包，直接折算战令经验
  （每级 `exp` 取 `CrossBattlePassConfig[轮][级].exp`，溢出经验保留到下一级）。
- 领奖：免费档恒可领；高级/至尊按 `Bought` 位判定，位图与已领集合同次提交。
- 购买：价格取 `RechargeListConfig[payId].rmb`，**1 黄金抵 1 元**，
  走与每日必买/商城同一套 `VoucherHelper`：绑定黄金 `270092` → 黄金 `270085` →
  如意宝钱 `270086`，按优先级选唯一足额币种，不混币凑款，不足时提示
  “可用于抵扣的黄金数量不足”。至尊购买同时赠送高级档，并按 `buyTips` 承诺直升 10 级。
- 适配层 `WebRoot/client-adapter.js` 包装 `Recharge.prototype.showReCharge`：
  命中 387/388 时用原生 `ComWarnWin` 确认“购买该档战令需 N 黄金”，确认后发送
  `[0, payId]`；其余充值类型原样回落原生逻辑。

## 已知缺口

- 付费档的“额外邮件奖励”（`CrossBattlePassbaseConfig.mail=776`）未发；
  现只发配置里三级 `freeAward/advancedAward/supremeAward`，`bigAward`（大奖层展示）
  也只用于面板展示，不做额外发放。
- 经验主要来自 `taskType=120` 的跨服玩法任务，本服能推进的只有“今日登录游戏”等少数，
  等级推进偏慢；按每级 100 经验、单条任务 10 经验估算，需要自行调整
  `CrossBattlePassConfig[轮][级].exp` 或补任务入口才接近原服节奏。
- 面板顶部“排行榜/战令任务”页签仍走原服跨服数据，本服没有对应下行包。
- 未做真实充值，“真充额度”（`MoneyConfig` 99）与首购双倍等充值侧联动不参与本流程。
