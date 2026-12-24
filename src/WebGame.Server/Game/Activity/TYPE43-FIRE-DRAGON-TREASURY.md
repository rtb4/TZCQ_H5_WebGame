# 火龙宝库 type43（活动 85）协议与对齐说明（Round 138）

## 线上取证（9377 九霄30服 day5 只读）

- 2026-12-22 00:47 +08（UTC 2026-12-21T16:47Z）经现有 CDP 9237 只读 `Runtime.evaluate` 抓取：
  `analysis/9377/day5-recon-r138-20261222/online-r138-recon.json`（脚本 `scripts/grab-act85-readonly.cjs`）。
- `openDayAddOne=5`、`serverOpenDay=4`；`act85={exists:true,open:true,startTime:1797868800,endTime:1798300800}`。
- 关键字段 `act85.act43CC={1:1,2:1,3:1,4:2,5:3,6:4,7:2,8:10,9:10,10:1,11:15,12:1}`，逐档等于
  `ActivityType43Config[85][index].limit.count`。由此确认 `act43CC` 是**剩余可购次数**：新号初始=限购上限，购买后递减，为 0 时客户端提示购买次数已用完。
- 线上 `act85.canReward=false`（仅只读观测；线上账号 360102 龙焰币/条件未确认，不做任何写操作）。

## 本地配置与客户端契约

- `ActivityConfig[85]={tabName:"火龙宝库",openLevel:602,timeType:0,startTime:"4-0:0",endTime:"9-0:0",activityType:43}`（个人第 5~9 天）。
- `ActivityBtnConfig[85]={type:43,classify:142,sort:21,activityHide:0,showType:2,tableName:"火龙宝库"}`；`ActivityConfig[85].pageSkin="OSATarget43PanelSkin"`。
- `ActivityType43Config[85]` 12 档，全部 `limit={type:1,count:1..15}`、`showRp=1`、`costInfo=[{type:1,id:360102,count:...}]`：
  1. 5888 龙焰币 → 381395 ×1（限 1）
  2. 3888 → 271511 ×1（限 1）
  3. 3000 → 380253 ×1（限 1）
  4. 2888 → 41020 ×1（限 2）
  5. 2000 → 10734 ×1（限 3）
  6. 1288 → 300033 ×1（限 4）
  7. 688 → 11120 ×1（限 2）
  8. 500 → 320801 ×1（限 10）
  9. 500 → 10729 ×1（限 10）
  10. 888 → 641001 ×1（限 1）
  11. 800 → 270362 ×1（限 15）
  12. 3888 → 214401 ×1（限 1）
- 客户端主包（`captures-9377/objects/2d/2d0e0a...js`）：
  - 模块 926553 `ActivityType43CC`：`type=ActType.t43`；红点 `getRedTip/setRedTip`、`postShowItemEff` 定位商品。
  - 模块 924298 `ActivityType43Data.init(t)`：`var e=t.readInt(); loop e { readInts(2) → act43CC[index]=value }`；
    `update(t)`：先基类读回执头（bool+int id），再 `act43CC[e.readShort()] = e.readInt()`；
    `canReward()` / `isHaveRPByIndex` / `isHaveRPByGroup` 使用 `act43CC[index]>0`（type=1 时）与 cost/条件判断。
  - 模块 23086 `OSATarget43Panel`（`OSATarget43PanelSkin`）：按 `group/showType/showC/checkBuyLimit` 过滤列表。
  - 模块 865598 / OSATarget43Item：点击购买按钮 → `if(type==1 && act43CC[index]<=0) TipsRed(escort7)`，否则
    `iActivity.sendReward(id,index,1)` → `Activity.handleAwardLogic` type43 分支写 `int(id)+short(index)+short(1)` → C25/2。
  - `ActivityBCC.doAwardChange`：`bool success + int id` → `data.update(t)`。

## 服务端实现

- 新增 `src/WebGame.Server/Game/Activity/Type43Helper.cs`：
  - `Tiers`：读取 `ActivityType43Config[85]` 12 档并校验 `id/index/costInfo/goods/limit.type==1/limit.count>=1`。
  - `WriteState`（S25/7 type43）：`int count + count×(int index, int 剩余次数)`，剩余次数 = `limit.count - Counters act43:bought:85:<index>`。
  - `Purchase`（C25/2）：校验开放/`quantity==1`/index 有效/剩余>0 → `RewardHelper.Consume(costInfo)` + `Apply(goods)` →
    `act43:bought:85:<index>`+1、`act43:lasttime:85` → 日志 → 返回购买后剩余次数。
  - `Status` 只读诊断（`GET /api/fire-dragon-treasury/status`）。
- `ActivityHelper.SupportedIds` 追加 85；`ActivityHandler`：C25/2 新增 Type43 分支（回执
  `S25/2 = byte(1)+int(85)+short(index)+int(剩余次数)` 后重推 S25/7）、`SendActivityAsync` 新增 `activityType=43` 分支；
  `WebServiceEngine` 新增 `/api/fire-dragon-treasury/status`。

## 规则

- 开放：`ActivityHelper.IsOpen(85)` = SupportedIds 含 85 + OpenSystems 含 602 + 个人日历 `[建角日+4天0点, 建角日+9天0点)`。
- 兑换：活动进行中且该档剩余次数 > 0；每次固定兑换 1 次（`quantity` 必须为 1），扣 `costInfo` 发 `goods`，剩余次数减 1；售罄拒绝「火龙宝库该档位兑换次数已用完。」；非法档位/数量/不足/未开放均拒绝且不改存档。
- 持久化：已购次数存角色 `Counters act43:bought:85:<index>`，随角色存档保存，重登后 S25/7 恢复剩余次数。
- 不涉及充值/内购/真实支付；仅消耗游戏内道具 360102。
