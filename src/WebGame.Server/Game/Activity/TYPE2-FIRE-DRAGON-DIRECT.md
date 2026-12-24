# 火龙直购 83（type2/showType3，payId 直购）

## 依据

- 线上 9377 day5 只读抓包：`analysis/9377/day5-373-online-r137-20261222/online-day5-newacts-20261222.json`
  - `openDayAddOne=5`、`serverOpenDay=4`；`act83.exists=true/open=true/isSendCreate=true`，`startTime=1797868800/endTime=1798300800`（+5天=432000s），`lifetimeBuyData=[null,0,0,0,0]`、`dailyData=[null,0,0,0,0]`、`sumRMB=0`、`trueByIndex=0`、`canReward=false`。
- 本地 1460 配置：
  - `ActivityConfig[83]={tabName:"直购礼包",openLevel:602,timeType:3,startTime:"4-0:0",endTime:"5-7",activityType:2,pageSkin:"OSADailyType3Skin"}`。
  - `ActivityBtnConfig[83]={type:2,classify:142,sort:11,activityHide:0,showType:2,redPoint:1,tableName:"火龙直购",title:"act2show3_bg7_jpg",tapImg:"titileImg_chaozhi"}`。
  - `ActivityType2Config[83]` 4 档全部带 `payId`、无 `cost`：
    | index | giftName | payId | RechargeListConfig rmb | 限购 | rewards |
    | --- | --- | --- | --- | --- | --- |
    | 1 | 直购礼包1 | 1002 | 30 | dayCount=1（每日限购） | 360102×488、10572×588、10081×388、元宝33×3,000,000 |
    | 2 | 直购礼包2 | 17 | 98 | count=1（活动限购） | 10150×1、360101×2、360102×1288、270330×1、119131×1 |
    | 3 | 直购礼包3 | 311 | 328 | count=3（活动限购） | 360102×2888、360101×4、270374×1、300014×2000、10150×2 |
    | 4 | 直购礼包4 | 312 | 648 | count=5（活动限购） | 360102×4888、360101×10、270333×1、119131×2、10151×1 |
- 客户端主包（`captures-9377/objects/2d/2d0e0a...js`）：
  - 模块 174846 `ActivityType2Data`：`init` 读 `short count` + 每档 `int lifetime + int serverBuy + 5×int(areaBuy,areabuyReward,bargainData,dailyData,guildBuyData)` + `int sumRMB + int trueByIndex`；`checkPurchaseLimit` 优先 `dayCount` 用 `dailyData`，否则 `count` 用 `lifetimeBuyData`；`surplusBuyCount` 同时校验 `count` 与 `dayCount`；`sendBuy(index)` 对 `payId` 档调用 `Recharge.showReCharge(payId, RechargeType.activity=1, 1000*id+index)`，无 `payId` 档才走 `iActivity.sendReward`（C25/2）。
  - 模块 968456 `ActivityType2CC`：`type=ActType.t2`；`Activity.handleAwardLogic` type2 写 `int(id)+short(index)+short(0)+short(1)`（10 字节 C25/2）。
  - 模块 2239305 `OSATarget2Panel3`（皮肤 `OSADailyType3Skin`）+ 模块 340082 `OSATargetItemRender3`（点击 `btn_buy` → `s.sendBuy(index)`）；`OSATarget2Panel3.getList2()` 按配置展示 4 档。
  - `ActivityBCC.doAwardChange`：`bool + int(id)` → `ActivityType2Data.update` 读 `short index + 5×int`；S25/7 `doReceivedOneInfo` 重新 `init` 刷新 `dailyData`。

## 服务端实现

- `Game/Activity/Type2DailyPurchaseHelper.cs`
  - `Ids=[83,84,1314]`、`Name(83)="火龙直购"`。
  - `ValidateConfig`：带 `payId` 的档位无需 `cost`（83 全部档位、1314 第 5 档），其余档位仍要求合法 `cost` 与 `rewards`。
  - `Times`：83/84 使用 `timeType=3` 个人窗口（建角日零点+4天=第 5 天 00:00 起持续 5 天，`4-0:0` ~ `5-7`）；1314 保持常驻。
  - `ValidateDirect` / `BuyDirect`：支持 83 与 1314 直购档，校验活动开放、档位存在、`payId` 匹配、`dayCount` 每日限购（Progress `83:day`，UTC+8 yyyyMMdd；`83:{index}:daily`，跨日清零）与 `count` 活动累计限购（`83:{index}:total`）；通过后发 `rewards`、更新计数并记录日志。
  - `StatusDirect`：只读诊断 `GET /api/fire-dragon-direct/status`（4 档 payId/rmb/限购/奖励、窗口规则、客户端契约、线上 day5 取证、未实现项）。
- `Game/Activity/ActivityHelper.cs`：`SupportedIds` 追加 83；`Times` 优先调用本助手。
- `Game/Recharge/RechargePurchaseHelper.cs`：`Buy` 中 `Type2DailyPurchaseHelper.BuyDirect` 改传完整产品（校验 payId）。
- `Game/Recharge/RechargePurchaseHandler.cs` / `RechargePurchaseHelper.Resolve/Check`：既有 `type=1 + Type2DailyPurchaseHelper.IsSupported(param/1000)` 分支自动覆盖 83（`param=83001..83004`），购买成功后推送 S25/7 type2。
- `WebService/WebServiceEngine.cs`：新增 `GET /api/fire-dragon-direct/status`。
- `ActivityHandler.cs`：既有 C25/2 type2 分支覆盖 83；83 全部档带 payId，`PurchaseC25` 拒绝并提示「该档位需通过充值直购购买。」。

## 协议

- 客户端点击直购档位 → `Recharge.showReCharge(payId, 1, 83001..83004)`。
- `C27/110` `RechargeCheckRequest{payId,rechargeType=1,param=83*1000+index}` → `RechargeCheckResponse{canBuy=1|0}`。
- `C3/19`（本地内购确认）`payId,param,type,itemId` → `RechargePurchaseHelper.Buy` → `Type2DailyPurchaseHelper.BuyDirect` → 发奖/计数/记日志/写 `Recharge` 真实充值汇总 → 推 `S27/32/75/66/40` 与 `S25/7` type2 全量状态。
- 限购拒绝在 `C27/110` 预检阶段返回 `canBuy=0`（客户端提示可读错误）；重复 `C3/19` 因购买序列/意图失效拒绝。

## 实测（round 140）

- 静音无头 Edge（`--headless=new --mute-audio --disable-gpu`）+ 临时端口 9420 + 测试账号 `testuser01`（ActorId=1，本地内购确认模拟，无真实支付）。
- Phase A：配置/4档/窗口/初始状态/status API/面板冒烟/C25/2 拒绝/档1 每日限购/档2 count=1/档3 count=3/档4 count=5/支付档不匹配拒绝/最终状态与奖励核对。
- Phase B：模拟跨日（`83:day` 改为 20261221）+ 重启重登，daily 清零 total 保留，档1 可再购 1 次，各档上限仍拒绝，持久化一致。
- 详见 `analysis/9377/day5-firedirect83-r140-verification-20261222.json` 与 `analysis/9377/day5-firedirect83-r140-20261222/`。

## 限制（不虚报）

- 仅接入 83；`ActivityType2Config` 其余大量直购/活动（含 day5 81 火龙任务、20001 闯关礼包）未逐一接入。
- 线上仅只读抓取初始状态；未在线上做充值/购买写操作；本地直购测试为内购确认流程模拟，不涉及真实支付。
- 原生面板未自动化真实鼠标坐标点击（使用 `Recharge.showReCharge` 原生入口 + 协议回执 + `openWin('OSATarget2Panel3',83)` 冒烟 + 截图）。
- 跨日通过夹具把 `83:day` 改为前一日并重登验证，未测在线跨零点；1314 龙宫好礼既有行为除校验修复外未做全量回归。
