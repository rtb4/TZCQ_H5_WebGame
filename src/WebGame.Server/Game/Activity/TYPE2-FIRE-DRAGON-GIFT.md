# 火龙好礼（活动84 / type2 / showType3 灵符购买）

## 对齐依据（线上 9377 day5 只读）
- 2026-12-22 00:22 +08:00 经现有线上 CDP 9237 只读 Runtime.evaluate 抓取（`analysis/9377/day5-373-online-r137-20261222/online-day5-newacts-20261222.json`，未触碰线上驱动、未做任何写/购买操作）：
  - `server.openDayAddOne=5`、`server.serverOpenDay=4`；day5 相对 day4 新增 `81/83/84/85/86/3285/20001`，下线 `182/3284`。
  - `act84={exists:true, open:true, isSendCreate:true, startTime:1797868800, endTime:1798300800, canReward:true}`；客户端实例状态 `lifetimeBuyData=[null,0,0,0]`、`dailyData=[null,0,0,0]`、`serverBuyData/areaBuyData/areabuyReward/bargainData/guildBuyData` 全 0、`sumRMB=0`、`trueByIndex=0`。
  - 线上窗口 `endTime-startTime=432000s=5天`。

## 本地 1460 配置
- `ActivityConfig[84]`：`tabName=火龙好礼`、`openLevel=602`、`timeType=3`、`startTime=4-0:0`、`endTime=5-7`、`activityType=2`、`pageSkin=OSADailyType3Skin4`。
- `ActivityBtnConfig[84]`：`type=2`、`classify=142`、`sort=12`、`activityHide=0`、`showType=2`、`tableName=火龙好礼`、`title=act2show3_bg8_jpg`。
- `ActivityType2Config[84]` 3 档（无 payId，全部为灵符购买）：

| index | giftName | cost | dayCount | showType | rpType | rewards |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 五折火龙宝箱 | 灵符(type0,id33)×68888 | 20 | 3 | 1 | 龙焰百宝箱 10152×1 + 元宝(type0,id1)×500000×3（合计 1,500,000） |
| 2 | 七折火龙宝箱 | 灵符×258888 | 10 | 3 | 1 | 龙焰百宝箱×3 + 元宝×2000000×3（合计 6,000,000） |
| 3 | 八折火龙宝箱 | 灵符×999999 | 5 | 3 | 1 | 龙焰百宝箱×10 + 元宝×8000000×3（合计 24,000,000） |

- `ActivityType2_1Config[84]` 不存在（无达标领取档位）。
- 全部档位每日限购合计消耗：20×68888 + 10×258888 + 5×999999 = 8,966,635 灵符。

## 客户端主包消费逻辑（1460 main.min.js）
- 模块 174846 `ActivityType2Data`：
  - `init(t)`：读 `short count`；每档读 `int lifetime + int serverBuy + 5×int(areaBuy, areabuyReward, bargainData, dailyData, guildBuyData)`；末尾 `int sumRMB + int trueByIndex`。`checkBuyPos` 检测 dailyData 变化后通知 CC。
  - `update(t)`：读 `short index + ints(5)`，更新 `lifetimeBuyData/serverBuyData/areaBuyData/areabuyReward/bargainData`（不更新 dailyData；dailyData 由随后的 S25/7 init 刷新）。
  - `checkPurchaseLimit(row)`：若配置有 `dayCount` 优先按 `dailyData[index]` 计算剩余次数；否则按 `count` 与 `lifetimeBuyData[index]`。
  - `checkRp(index)`：`rpType=1(moneyE)` → 剩余次数>0、`needRecharge(0)<=sumRMB(0)`、`iBag.isConsumeEnough(cost)`。
  - `sendBuy(index)`：无 `payId` → 校验背包/消耗后 `iActivity.sendReward(id,index)`。
- 模块 968456 `ActivityType2CC`（`type=ActType.t2`）：`Activity.handleAwardLogic` type2 写 `int(id)+short(index)+short(0)+short(1)`（10 字节）→ **C25/2**。
- `ActivityBCC.doAwardChange`：读 `bool(1)+int(id)` 后交 `ActivityType2Data.update`（short+5 int）→ **S25/2 回执** = `byte(1)+int(84)+short(index)+int(lifetime)+int(0)×4`。
- S25/7：`Activity.doReceivedOneInfo` 读 header `int[4]+short type+int len`，type=2 → `ActivityType2Data.init` 全量刷新（含 dailyData）。
- 面板：`OSATarget2Panel3`（模块 2239305，`OSADailyType3Skin`）+ `OSATargetItemRender3`（模块 340082，点击 `btn_buy` 校验 `cond` 后 `s.sendBuy(index)`）；`openWin('OSATarget2Panel3',84)` 冒烟通过。
- 其他模块 2224239/2237054 等 `showType=3` 面板与本活动面板不冲突。

## 服务端实现（round 139）
- `Game/Activity/Type2DailyPurchaseHelper.cs`：
  - 支持活动号 `Ids=[84,1314]`（84 火龙好礼 + 1314 龙宫好礼，1314 既有行为保持不变）；`Name(id)` 给出中文名。
  - `ValidateConfig`：校验 `activityType=2`、档位 `Id/index` 连续 1..N、`cost`（type/id/count>0）、`rewards` 非空。
  - `Times(role,config,id)`：1314 返回常驻 `[PersonalOpenTime, int.MaxValue)`；84 解析 `timeType=3` 窗口——`startTime` 首位=个人开服日零点偏移天（`4-0:0` → 建角日零点+4天=第5天00:00），`endTime` 首位=持续天数（`5-7` → start+5天）。测试角色建角日 2026-12-17 → `start=1797782400`、`end=1798214400`，与线上 5 天窗口一致。
  - `PurchaseC25`：校验活动开放/档位/无 `payId`/日限购（`dayCount`）/可选累计限购（`count`）；`RewardHelper.Consume` 扣 `cost`（货币33 灵符）→ `RewardHelper.Apply` 发 `rewards`（重复的 3 条元宝逐条累加）→ 写 `Activities.Progress`：`84:day`（UTC+8 yyyyMMdd）、`84:{index}:daily`、`84:{index}:total` → 写日志。
  - `NormalizeDay`：按配置档位遍历，跨日时清零各档 `daily`，保留 `total`/`day`；不触碰其它活动。
  - `WriteState`：S25/7 type2 全量状态（`short count + 每档 total + 0×4 + daily + 0 + sumRMB(0)/trueByIndex(0)`），并强制档位 1..N 连续。
  - `Status`：只读诊断（配置/3档/timeType=3 窗口规则/客户端契约/rules/onlineDay5/notImplemented 4项/verification）。
- `Game/Activity/ActivityHelper.cs`：`SupportedIds` 追加 84；`Times` 优先调用 `Type2DailyPurchaseHelper.Times`（84 走个人窗口，1314 保持常驻）。
- `Game/Activity/ActivityHandler.cs`：既有 `Type2DailyPurchaseHelper.IsSupported` 的 C25/2 分支覆盖 84（正文 10 字节，回执 `byte1+int id+short index+5×int`，随后重推 S25/7）；正文长度错误提示改用活动名。
- `WebService/WebServiceEngine.cs`：新增 `GET /api/fire-dragon-gift/status`（正式服务 5314B）。
- 未修改游戏配置/decoded-config/WebRoot/proto/Generated/DB schema。

## 风险与限制（不虚报）
- `ActivityType2Config` 中其它大量活动（含 83 直购礼包、20001 闯关礼包等 payId 充值档位）未接入；本轮仅对齐无 payId、可用游戏内货币实测的 84。
- 线上仅只读抓取初始状态，未在线上做购买写操作；购买后回执/计数/跨日语义按客户端逻辑实现并在本地黑盒实测。
- 跨日为夹具把 `84:day` 改为前一日并重登触发 `NormalizeDay` 模拟，未实测线上跨零点瞬间。
- 原生面板未自动化真实鼠标坐标点击（使用原生协议 C25/2 + openWin 冒烟 + 截图）。
- 仅本地 testuser01；未跑其它玩法全量回归。
