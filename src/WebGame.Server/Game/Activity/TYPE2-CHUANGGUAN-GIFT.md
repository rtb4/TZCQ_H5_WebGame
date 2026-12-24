# 闯关礼包 20001（type2/showType19）接入说明（round 141）

## 对齐依据

- 线上 9377 day5 只读（2026-12-22 01:57 +08，CDP 9237 Runtime.evaluate，无点击/写操作）：
  - `analysis/9377/day5-chuangguan20001-r141-20261222/online-20001-recon.json`
  - `openDayAddOne=5`、`serverOpenDay=4`；`iSetting.dailyMainLandLv=9`、`iSubRoles.mainLandLv=9`、`zsLevel=90`。
  - `act20001`: `exists=true/open=true/isSendCreate=true/startTime=1797868800/endTime=1797955200`（窗口 86400s）、`lifetimeBuyData=[null,0,0,0,0,0,0]`、`dailyData` 同、`sumRMB=0/trueByIndex=0`、`canReward=false`、`condHide=false`。
  - `ActivityBtnConfig[20001]`: `type=2/sort=1/classify=160/activityHide=1/tableName=闯关礼包`；`ActivityConfig[20001]`: `闯关礼包/timeType=0/4-0:0~5-0:0/openLevel=602/activityType=2`。
  - `MiscConfig.chuangguanGiftPayId=[20001..20012]`；`ActivityType2Config[20001]` 6 档：`land=[7,7,7,8,8,8]`、`payId=[345,313,302,345,313,302]`、`count` 全 1、`showType` 全 19；`RechargeListConfig` rmb：345→6、313→12、302→30。
- 本地 1460 decoded-config：`ActivityConfig/ActivityBtnConfig/ActivityType2Config[20001]` 与线上一致（6 档、land 分组、count=1、payId 无 cost、showType=19）；`MiscConfig.chuangguanGiftPayId` 含 20001。
- 客户端主包（`captures-9377/objects/2d/2d0e0a...js`）：
  - 模块 146605 `Setting`（`sysId=PackageID.Default=0`）：`regNetMsg(96, postDailyMainLand)` 读取 `int dailyMainLandLv`；`regNetMsg(61, postUpdateClientData)`。
  - 模块 174846 `ActivityType2Data`：init/update/checkPurchaseLimit/sendBuy；`condHide()` 当 activityHide=1 时，遍历全部档位若存在 `lifetimeBuyData[idx] < count` 返回 false，全部购满才返回 true；`isOpen()` 仅校验时间/`checkOpenCond`。
  - 模块 968456 `ActivityType2CC`：`getOpenChuangGuanAct` 遍历 `MiscConfig.chuangguanGiftPayId` 中 `isOpen() && !condHide()` 的活动，取 `ActivityType2Config[i]` 过滤 `land == iSetting.dailyMainLandLv`；`checkShowBubble` 绑定 `iSetting.postDailyMainLand` 与活动变更。
  - 模块 898533 `OSATarget2Panel19`（皮肤 `ChuangGuanGiftSkin`）：`getList` 按 `t.land == iSetting.dailyMainLandLv` 过滤档位；`btnBuy` 用 `Recharge.ins().getRechargeConfig(n.payId).rmb + "元抢购"`；`lifetimeBuyData[index] >= count` 显示已购；`getLeftTime` 倒计时。
  - `ActivityType2Data.sendBuy(index)` 对带 payId 档调用 `Recharge.showReCharge(payId, 1, 1000 * id + index)`（param=20001001..20001006）。

## 代码改动（round 141）

- `Game/Activity/Type2DailyPurchaseHelper.cs`
  - 新增 `ChuangGuanGiftId=20001`，`Ids=[83,84,20001,1314]`，`Name(20001)="闯关礼包"`；`ValidateConfig` 校验存在 `land` 时为正整数。
  - `Times`：20001 为 `timeType=0` 个人开服日相对窗口（`4-0:0~5-0:0` → origin+4天00:00 至 origin+5天00:00，86400s）；83/84 保持 timeType=3；1314 保持本地常驻。
  - `ValidateDirect`：既校验档位/payId/限购，新增 `land` 必须等于 `MainlandHelper.DailyMainLandLevel(role)`（`Math.Max(1, Counters[mainland:land])`），否则拒绝「当前大陆等级无法购买闯关礼包该档位。」。
  - `PurchaseC25`：20001 全部档带 payId，普通 C25/2 被拒「该档位需通过充值直购购买。」（通用分支）。
  - `BuyDirect` / `WriteState` / `NormalizeDay` 复用通用逻辑：按档 `total` 累计限购（count=1），无 dayCount 不计 daily；S25/7 输出 short count + 每档 7 int + sumRMB/trueByIndex。
  - 新增只读 `StatusChuangGuan(config)`：6 档 land/payId/rmb/count/rewards、landGroups、时间窗、`dailyMainLand` 规则（S0/96）、客户端契约、线上只读证据、`notImplemented` 4 项、`verification.round=141`。
- `Game/Activity/ActivityHelper.cs`：`SupportedIds` 追加 20001（type2/timeType=0 窗口走 helper.Times）。
- `Game/Mainland/MainlandHelper.cs`：新增 `DailyMainLandLevel(role)`（与客户端 `EnProp.mainland=165 / iSubRoles.mainLandLv` 同口径）。
- `Game/Role/RoleHelper.cs`：登录初始化新增 `S0/96`（int dailyMainLandLv），置于 `S0/105` 之后。
- `Game/Mainland/MainlandHandler.cs`：`SendMainlandChangesAsync` 检测最高大陆等级变化时重推 `S0/96`。
- `WebService/WebServiceEngine.cs`：新增 `GET /api/chuangguan-gift/status`（正式 8555B）。
- 未改游戏配置/decoded-config/WebRoot/proto/Generated/DB schema。

## 协议与流程

- 登录：`S25/1` 活动列表 + `S25/7 type2` 状态；`S0/96 int dailyMainLandLv` 控制客户端 land 过滤/气泡。测试角色个人第5天（CreatedAt=2026-12-18 00:00 +08）时 S25/7 窗口 `1797868800..1797955200`。
- 购买：客户端 `showReCharge(payId, 1, 20001000+index)` → `C27/110` 预检（`RechargePurchaseHelper.Resolve/Check` → `Type2DailyPurchaseHelper.ValidateDirect`）→ `C3/19` 本地内购确认 → `RechargePurchaseHelper.Buy` → `Type2DailyPurchaseHelper.BuyDirect` 发 rewards、写 `20001:{index}:total` 计数、日志 → `RechargePurchaseHandler` 重推 `S25/7` 与充值状态。
- 拒绝：C25/2 普通购买（全部档带 payId）、档位 0/7/-1、payId 与档位不匹配、非法 index、跨 land 档位、档位已限购，均由事务回滚且无副作用。

## 实测（静音无头，不产生真实支付）

- Phase A（27/27）：day5 夹具（CreatedAt=1797523200、Counters[mainland:land]=7、marker `r141-chuangguan-marker=1`）。配置/窗口/S0/96=7、`OSATarget2Panel19.prototype.getList` 只返回档1..3、`getOpenChuangGuanAct` 返回档1..3、openWin 冒烟、C25/2 拒绝、支付档不匹配拒绝、跨 land 档4拒绝、档1(345,6元)+档2(313,12元)+档3(302,30元)购买成功、各档第2次限购拒绝。最终 `lifetime=[1,1,1,0,0,0]`、灵符 4,874,000、元宝 10,060,000、dayRmbCard=48,000、奖励物品与配置一致；DB 一致。
- Phase B（20/20）：保留 A 存档，仅 `mainland:land` 7→8 重登。S0/96=8、`getList`/气泡返回档4..6、档1跨 land 拒绝、档4(345,6元)+档5(313,12元)+档6(302,30元)购买成功与限购拒绝；最终 `lifetime=[1,1,1,1,1,1]`、`condHide=true`（客户端全部档购满隐藏入口/气泡，isOpen 仍 true）、灵符 9,674,000、元宝 30,060,000、dayRmbCard=96,000；DB 一致。

## 限制

- 仅接入 20001；`MiscConfig.chuangguanGiftPayId` 中 20002..20012 本地无配置/未开放；`ActivityType2Config` 其它直购档位未接。
- 线上仅只读观测初始状态与 `setting.dailyMainLandLv=9`，未做任何线上充值/购买写操作；本地支付走内购确认流程模拟（不产生真实支付）。
- 原生 `OSATarget2Panel19`/闯关礼包气泡/自定义 UI 536 真实鼠标点击未自动化（使用 `Recharge.showReCharge` 原生入口 + `openWin` 冒烟 + S25/7/S0/96 抓包 + 截图 + 客户端 `getList/getOpenChuangGuanAct` 直接调用）。
- 未实测真实跨零点/在线跨大陆切换（跨 land 通过夹具改 `mainland:land` 后重启重登验证）。
- 仅本地 testuser01；未跑其它玩法全量回归。
