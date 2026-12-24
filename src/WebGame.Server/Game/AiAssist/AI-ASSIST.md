# 智能辅助（AiSecretary，系统 80 SmallFunc 的 168/169/170）

## 固定依据

- 客户端 `AiSecretaryCC.initLogin` 调 `sendAiAssistantInfo()` = `sendPb(168,{})`（空包），
  回包由 `postAiAssistantInfo` 落到三处：
  ```js
  postAiAssistantInfo(t){ this.actCnt = t.actCnt; this.isDailyAwarded = t.isDailyAwarded; this.renewCnt = t.count; }
  ```
  故 `s2cAIAssistInfo`：`actCnt=1(int32，必填)`、`isDailyAwarded=2(int32，必填)`、
  `count=3(double，可选)`，`count` 的语义是**续费次数**（`renewCnt`），不是剩余天数。
- 面板可见性（`AiAssistantPanel.updateView`）：
  - `getBtn3`（30元绑定按钮）`visible = renewCnt < (TeQuanMiscConfig.renewLimit||0)`，`renewLimit=1`；
  - `grp_btn`（购买组）`visible = !DeviceUtils.IsAlipayGame`，即网页端走普通分组；
  - `getBtn2`（每日奖励）`visible = !isDailyAwarded`；
  - 剩余时间不走本协议，由 `ecc.postSpecialSingleCheckState` 读体验卡 `C2/30`。
- 购买链路（`AiAssistantPanel.reChargePay`）：
  ```js
  Recharge.ins().showReCharge(this.cfg.payId, RechargeType.addUpRecharge, 1e4*this.ais.getCfgType()+this.ais.id)
  ```
  即 `type = 12(addUpRecharge)`，`param = 10000*分组 + 1`；普通端分组 `48`、支付宝端 `118`。
- `AddUpConfig[48][1] = { payId:368, tequan:[256], id:1, sysId:878, noLimit:1, reward:[381451,21502003,270360] }`；
  `AddUpConfig[118][1] = { payId:1013, tequan:[447], reward:[300280,381451,21502010,270376] }`。
  `RechargeListConfig[368].rmb = 30`。
- 阶段 `TeQuanMiscConfig.AITequanActive`（3 段）：`t=1` 为 `SystemTypeTaskConfig[r][l][p]` 任务达标、
  `t=2` 为消耗 `v[0]` 灵符（货币 33）；`AiSecretaryCC.round = actCnt + 1`。
- 每日奖励 `TeQuanMiscConfig.AITequanDailyAward.awards[]`，按 `openDay=[起,止]` 分区间。

## 本服实现

| 环节 | 行为 |
| --- | --- |
| 查询 | `S80/168` 回 `actCnt / isDailyAwarded / count(renewCnt)`，`AiAssistHelper.ActCount/DailyAwarded/RenewCount` 取计数键 |
| 购买 | `RechargePurchaseHelper.Resolve` 新增分支，校验 `AddUpConfig[48|118][1].payId` 与请求 payId 一致 |
| 限次 | `Check` 按 `TeQuanMiscConfig.renewLimit`（=1）拒第二次绑定，与面板隐藏按钮同口径 |
| 发货 | `Grant` 激活 `tequan` 数组里的每张体验卡（普通端 256 持续 10 天、支付宝端 447 持续 30 天）并发档位 `reward`，`renewCnt+1` |
| 重发 | 购买成功与幂等重传两处都追加 `S80/168`，面板即时隐藏按钮并出现到期时间 |
| 推进 | `C80/169` 校验绑定有效 + 阶段条件（任务达标或扣灵符），通过后 `actCnt+1` 并重发 168 |
| 每日 | `C80/170` 每上海自然日一次，按 `PersonalOpenDay` 选区间奖励 |

## 关键常量

- `AiAssistHelper.SystemId = 80`、`PrivilegeId = 256`、`AlipayPrivilegeId = 447`
- `NormalConfigType = 48`、`AlipayConfigType = 118`、`LingFu = 33`
- 计数键：`ai-assist:act`（阶段）、`ai-assist:renew`（购买次数）、`ai-assist:daily-day`（领奖日）

## 已知边界

- 服务端不区分设备，`Bound` 只要 256 或 447 任一在有效期即视为已绑定；
  网页端与支付宝端各自独立计时，同时持有两张卡时会分别累加。
- `AddUpConfig.noLimit=1` 与 `TeQuanMiscConfig.renewLimit=1` 字面冲突，按 `renewLimit` 执行
  （面板按钮也用后者判断，超限后客户端本就不显示按钮）。
- 阶段奖励本身由 `169` 只推进计数，实际阶段奖励发放在 `AITequanActive` 段外的界面文案中未体现，
  如需按段发奖需再补 `v` 之外的奖励字段。
