# 财神日签活动编号 888 → 899 对齐（round 143）

## 依据

- 线上 9377 九霄30服只读证据：`analysis/9377/day5-373-online-r137-20261222/online-day5-20261222.json`（openDayAddOne=5，openCount=93，`openIds` 含 899、不含 888；`open` 中 `899` 财神日签 type=888）、`captures-9377-compare/online-ascended-20261219/online-day4-20261221.json`（day4 openIds 同样含 899 不含 888）、`analysis/9377/day3-login19-r92-20261220/online-readonly.json`（day3 openIds 含 899 不含 888）、`captures-9377-compare/online-day2-20261219/online-day2-active-activities-list.txt`（`899 | 财神日签 | type=888 | timeType=0 | cfg=1-0:0~999-0:0 | open=12-19 00:00~09-12 00:00`）。
- 本地 1460 配置：`ActivityConfig[888]` 与 `[899]` 同为财神日签/timeType0/1-0:0~999-0:0/openLevel602/activityType888；`ActivityBtnConfig` 两者相同；`ActivityType888Config` 与 `ActivityType888_2Config` 均同时含 888 与 899 两套 25 轮配置（899 各轮 15 项 id=899、大奖表 id=899/round 一致）；线上实际使用 899 一套（如 round1 index3 奖励 10280×1、index8 10081×80）。
- 客户端主包：`ActivityType888Data.init` 读 6 ints + count + 索引列表，`configId=e[0]` 决定读取配置表 [configId]；`OSATarget888Panel` 以 activityID 传 C25/131/132/2。服务端仅需以 899 下发 S25/1 与 S25/7 并将 C25/131/132/2 的 id 校验改为 899。

## 代码改动

- `Game/Activity/FortuneSignHelper.cs`：`ActivityId` 888→899（public const），新增 `IsSupported(id)=id==899`；`ReadRound`/`SelectBigAward` 从 `ActivityType888Config[899]`/`ActivityType888_2Config[899]` 读取并按 899 校验；`WriteState` 写 configId=899。
- `Game/Activity/ActivityHandler.cs`：C25/2 财神日签分支、C25/131 刷新、C25/132 大奖选择、S25/133 回执、S25/7 变化检测与 type888 编码全部改用 `FortuneSignHelper.ActivityId`/`IsSupported`。
- `Game/Activity/ActivityHelper.cs`：`SupportedIds` 移除 888 加入 899；`IsOpen` 与 `Times` 的财神日签分支改用 `FortuneSignHelper.IsSupported(id)` 并读取 `ActivityConfig[id]`（1-0:0~999-0:0）。
- `Game/Equip/PROTOCOL.md`、`Game/Recharge/PROTOCOL.md` 同步说明。

## 验证（静音无头，round 143）

`analysis/9377/day5-entrycheck-r143-20261222/`：Phase A 27/27、Phase B 28/28 全绿（详见 `analysis/9377/day5-entrycheck-r143-verification-20261222.json`）。

- 入口：`899` inList/openAct/ActivityType888Data/configId=899、start=1797609600/end=1883836800（与线上 12-19 00:00 ~ 09-12 00:00 一致）；`888` 不在 S25/1/actData/openAct；`openIds` 含 899 不含 888。
- 资格拒绝：Phase A 当日黄金购物额 0 时 `sendReward(899,0)` 被拒「今日黄金购物金额未达到财神日签抽奖条件。」且状态/背包/货币无变化。
- 真实抽奖与幂等：Phase B 保留 Phase A 购买后的当日购物额度（156000≥8000）后 `sendReward(899,0)` 成功（来财：todayIsLiteral 0→1、awardCount 0→1、飘字“斗笠碎片 x30”）；重复调用不重复发奖、状态与背包不变（服务端返回保存结果并重推 S25/7）。
- 同时复核：day5 入口 3285 每日必买（open=true、start=1797868800/end=1798041600、4档 dataMap 全0；4档直购+合集领取按 land 1/15 条件组发奖、重复购买拒绝）、3284 下线（不在列表无数据）、182 招财进宝（exists=true/open=false，客户端 condHide=true 与线上一致，服务端 Push/Claim 拒绝）。

未改游戏配置/decoded-config/WebRoot/proto/Generated/DB schema；本地直购通过内购确认模拟，不涉及真实支付；线上仅只读复用既有抓包，未登录、未点击、未写操作。
