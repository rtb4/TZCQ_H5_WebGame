# 游戏内充值卡、真充与累计

固定客户端对象：`9589ea2b96a06fcff0190e214b810ad210505ecf9a4909e9cb911628e846cf03.js`。
依据为模块887750 `Recharge`、59907 `UserBag`、`UseItemNumWin`，
固定 `ItemConfig/ChongZhiBaseConfig/MoneyConfig` 及本地历史通信。
充值单位 `rechargeRatio=1000`，1000内部额度代表1元。

## 两种道具不能混为一类

### 270331：游戏真充

- 配置类型63，`useArg=1000`，名称“1元真实充值”，正文“真实充值额度增加1元”。
- 主会话 `session-20261122-192801-dc137c20`：
  - 25968行C3/8为`[270331,1,0]`。
  - 25973行S27/66为`[0,1,1000,0]`。
  - 25975行S27/75为`[0,1000,0,0,0,1000,0,0]`。
  - 第二次使用后56326行对应两项变成2000。
- **更正旧分析中的位置误读：变化的是第二、第六double，即card分类；不是第三、第七item分类。**
  按14字节应用头之后的正文起点，每8字节一项读取可重复核对。
- 本实现增加`dayRmbCard/allRmbCard`。固定客户端`getRealRecharge()=allRmb+allRmbCard`，
  因此这是可由游戏道具增加的有效游戏真充；不要求外部支付订单才能生效。
- 该道具没有明确灵符数，实录没有伴随灵符余额增加，不凭替换文案`descTs`额外发灵符。
- 开服福利等配置奖励先发放270331实物，不在发物时提前记真充。
  固定主包模块297980定义`AutoUseType.normal=2`、`privilege=1`；
  因270331配置`autoUse=2`，固定前端`UserBag.checkAutoUse/checkAllAutoUse`按普通自动使用分支处理，
  不要求`checkSpAttr(useItem,1)`。实际使用仍经C3/8或C3/14扣除持有数量，
  只累计一次card额度，保存成功后同步27/75与27/66。
  不能在领取时先计入额度，又保留同一张可用卡造成二次记账。

### 财神日签的独立当日黄金购物资格

财神日签888不使用上述通用真充日账，也不使用历史累计金额。
只在当天游戏内完成有效黄金抵扣购物后，将配置实付元数乘以`rechargeRatio`
写入`RechargeInfo.DayGoldShoppingAmount`，所属UTC+8日期保存为`GoldShoppingDayStamp`。
统一从`AddPurchaseReal`登记，覆盖已接通的普通直购、材料礼包、每日必买、投资、五行、飞剑商品及黄金抵扣商城商品。
额度、抵扣消费、商品奖励、购买位和交易去重凭据在同一角色候选内保存。
黄金复购仍只等额返黄金、不计真充，也不增加日签资格；不能靠循环换黄金产生抽奖次数。
270331、普通充值卡、免费领奖、以前日期的黄金购物及历史真充累计均不计入此资格。
S25/7活动888的充值展示及抽奖校验均读取此独立日账；跨UTC+8日读取为零，
当日抽奖使用位仍由财神日签自身日期管理，历史轮次与已领奖励保留。
黄金购物额度只在候选保存确认后触发活动状态通知，重复确认原交易不重复记账。

### 每日必买：财神日签的原生购物入口

固定模块737310 `OSATarget888Panel`在充值资格不足时跳转`GainItemConfig[1563]`，
该配置指向窗口41“每日必买”，对应type65活动173、176–181、204、376–378、839、840。
不把该入口误认成类型27黄金充值页。

- 原生商品元组为充值type1、`param=activityId*1000+index`；四档支付编号15/1002/1003/309，分别8/30/50/68元。
- `index=0`为`allPayId=310`的128元合集。只补未购买档；剩余档配置总价必须至少128元，已买档不重复发。
- 当日各档都买完后，C25/2的零号档免费领取`allPayReward`，不增加日充。付费合集同时交付该附加奖励，共用当日领取位。
- 每档每日一次；UTC+8跨日清每日次数和合集领取位，终身购买数保留。活动按原配置个人开服日窗口开放，不填补配置中的阶段空档。
- S25/7 type65正文为int档数、各档三个int（giftId/dayBuy/totalBuy），再两个int（isAllPay/condBuyPos）。固定配置无条件奖励分支，condBuyPos为0。
- C25/2正文为int活动号+short索引，共6字节；type65继承空update，成功S25/2仅bool+int活动号，再以S25/7同步完整状态。
- 使用现有`Activities.Progress`与深复制候选，消费、奖励、次数、日充及交易去重同存。原生界面每次状态同步重读合集位，避免跨日沿用昨日已领缓存。

### 普通充值卡：灵符与累充

固定配置有114项 `useType=1,descIndex=155`，对象 `useArg` 包含
`dropId/rmb/useGrid/recharge`。例如270328“200元充值卡”明确说明获得200000灵符、累充增加200元。
部分同结构配置名为“100元充值”等，识别不依赖名称必须带“卡”。

第二会话 `session-20261123-011319-9032217f` 给出实际使用：

| 行 | 消息 | 结果 |
| --- | --- | --- |
| 6153 | C3/8 | `[270328,1,1]` |
| 6155 | S27/32 | totalYB从10624000变10824000，其余三项未变 |
| 6159 | S27/75 | dayRmbItem从1028000变1228000；allRmbItem从10344000变10544000；card和支付分类未变 |
| 6164 | S0/5 | 货币编号33的余额更新 |

6031、6096、6132、6170至6398行还包含270362、270462、270360、270389、
270371、270339及多种批量充值卡使用；相同金额与分类关系一致。

实现严格核对普通卡结构、充值文案、`recharge=rmb×ratio`及`useGrid=0`，
统一通过`RewardHelper`增加货币33，同时累计item分类。
`dropId`不作为额外掉落预览或奖励表编号猜发。未知附加字段拒绝并保留物品。

`UseItemNumWin`把`bagType`传给`sendUseItem`第三参，因此上述1代表主背包批量窗参数，
不能一律当成英雄角色。服务端只对已识别充值道具接受0或1，其他道具维持原验证。
批次仍最多500；持有数量、归属、容量和保存失败均由统一道具候选链处理。

## 通知与存档

S27/75八double依次为：

`dayRmb,dayRmbCard,dayRmbItem,numOfRecharge,allRmb,allRmbCard,allRmbItem,allRealRmb`。

S27/32四double依次为：

`totalYB,monthMaxYB,dayMaxYB,realRecharge`。

本服未实现外部支付，因此支付相关分类和未确认统计保持0；
`totalYB`由本服已确认普通卡总额填写，不受270331增加card影响。
普通卡、真充卡各自保存日键、日累计和总累计，随`RoleInfo.StateJson`深复制和单行保存。
不增加订单表，不连接支付，不生成虚构外部支付流水。
额度总和保持double整数精度；跨日采用本服UTC+8日界，只清日展示，不清总累计。
终身福利S27/66使用int真充金额，因此新增游戏真充还须满足`TotalCardAmount <= int.MaxValue`；
超过范围整批拒绝，不截断面板或消费源物品。普通充值卡仍沿double精度上限。

## 七日登录73的真充门槛

模块949006 `ActType62RewardWin`明确显示当天`dayRmb+dayRmbCard`，
读取`dayRmbItem`但没有加进去。配置门槛为200000，即200元。
因此200份270331可满足，单份270328不满足。

type62正文`isAllReceive`为真时，模块677659/854013同时跳过天档与在线时间限制。
本服达标后记录`SevenDayUnlocked`并通过25/7同步，允许提前领取1至7档。
此解锁事实持续保留是本服实现口径，尚无官方跨日解锁实录；
不会跨日清掉资格或把普通累充混入真充。
最终灵符仍按已经确定的第8天规则，不把预览全部额外发一遍。

## 终身福利：真充返利

S27/66头四int为`realTodayGet,realDay,realTrueRecharge,rebateCount`，
随后`rebateCount`组三int：`oldIndex,nowIndex,misCount`。
C27/67为当日领奖，C27/68为补发领奖，均无正文。

入口是NPC92318福利大使、系统558及模块692929的`RealRechargeWin`。
这与`LifetimeCardBaseConfig`的“终身无忧/征服异界”付费卡不是同一系统，
后者的27/71..74和专属任务不因本次恢复真充返利而开放。

固定`RealRechargeConfig`的五档如下；充值卡金额不在领取时直接写入真充。

| 真充门槛元 | 每日充值卡 | 每日返利面值元 |
| --- | --- | --- |
| 20 | 270321 | 10 |
| 68 | 270323 | 20 |
| 200 | 270335 | 30 |
| 500 | 270325 | 50 |
| 1000 | 270326 | 100 |

第二会话`session-20261123-011319-9032217f`：

- 第407行S27/66为`[0,5,380000,0]`。
- 第10121行C27/67无正文；10122行S3/3发放270335数量1。
- 第10123行S27/66变为`[1,5,380000,0]`，证实380元对应日返30元卡及当天标记。

`HelpInfoConfig[158]`明确达到真充档位可每日领取、终身受益，
并在达到新档位后按活动开启天数补领未领取的红包。
按用户确认的本服规则：活动天数采用角色个人开服日，离线天数照常累计，
所有漏领和升档差额均可补；不把未领取的今天混入补领。
该完整跨日、离线及升档规则来自UI说明和用户选择，没有宣称原服补领实测一致。

### 领取账本与补差

`RechargeInfo.RealClaimDay`保存最近一次成功日领的个人开服日，零表示未领取。
`RealBackfillPaidAmount`保存历次**日领加补领**已实际发出的全部面值元；
这不是另存的充值余额，也不是只记补领金额。

设`D`为个人开服日、`R`为当前最高达标档的日返元数、`P`为已发总面值：

```text
今日已领 = RealClaimDay == D
应结算天数 = max(0, D - 1) + (今日已领 ? 1 : 0)
可补领 = max(0, R × 应结算天数 - P)
```

- 日领发当前最高档`rewards`，成功后标记`RealClaimDay=D`并令`P+=R`。
- 补领按`RealRechargeBaseConfig.items`从大面值到小面值拆成充值卡，
  成功后令`P+=本次补发面值`，不改变`RealClaimDay`。
- 领取事实与奖励实物在候选角色内一起保存；背包不足、保存失败不消耗资格。
  重复日领和无欠领的补领请求只重发权威状态，不重复发奖。
- 额度、日领和补领改变后均发27/66；登录及所属角色跨日同步沿用完整充值通知，
  不创建额外Timer或全服逐角色扫描。

S27/66的`realTrueRecharge`直接使用当前`TotalCardAmount`；
`realDay`使用`PersonalOpenDay`。无补领时记录数为0；
有补领时统一发一条`oldIndex=0,nowIndex=当前实际达标档,misCount=补发总面值元`。
模块139655只解析`oldIndex`，福利UI没有读取它；`nowIndex`须能索引真实档位，
不能用0或固定第一档代替。`misCount`是元，不是10元卡的张数：
模块887750把它直接交给`getRealRewardArr`拆卡，导航栏也直接累加它。

外部`client-adapter.js`替换原`Recharge.getRealDayNum`升档预览：
使用`(目标档日返-当前档日返)×应结算天数+当前欠领`，
目标档不存在时返回0。这样不增加新协议、不修改原始主包，也不再出现
“建角当天未日领却预览补今天”或“跨多个档位只算相邻档差额”的偏差。

## 手工验收

1. 使用270331后27/75第二、第六项各加1000，灵符不额外增加。
2. 使用270328后灵符33和第三、第七项各加200000，27/32第一项增加200000。
3. 普通卡支持背包批量窗的C3/8第三参1；未知参数和超量整批拒绝。
4. 活动73当日200份270331解锁提前日档，普通200元卡不冒充游戏真充。
5. 断线重登、重启后额度分类与活动解锁保留；跨日只日累计归零。
6. 五档真充门槛前后显示一致，380元日领仅发270335数量1，重复请求不再发奖。
7. 第1天未日领时补领为0；领取当天后升档，仅能补差，日领按钮仍已领取。
8. 第3天首次达到20元真充，先补领20元再日领10元，或反向操作，最终总面值均为30元。
9. 第3天已领取10元后升到200元真充，应补80元，总已发90元；重复补领无奖励。
10. 多日离线及同日连续跨档后补领全部欠额，今日未领资格保留；面板预览与实物面值相同。
11. 普通福利充值卡使用后只加灵符和item类累充，不反向增加真充或提高返利档位。
12. 背包满、保存失败及重登后，日领与补领事实、实物和面值账本保持一致。
13. 开服福利领取270331先得到实物；前端按`autoUse=2`发送普通自动使用请求后才增加额度，
    无需自动使用特权。手动与自动入口都必须真实扣卡，重复请求不能复用已扣物品。
14. 跨日先发送充值与终身福利状态，再推进道具次数的已发送日标记；
    额度通知失败时保留次日刷新机会，不因道具次数已经刷新而漏掉福利重置。

代理仅作历史解码、静态源码与调用链审查，未编译、启动、测试或连接数据库。

## 黄金抵扣直购与商城充值页（2026-11-26）

固定主包模块887750 `Recharge`使用系统27，检查为 **C/S27/110**，不是0/110。
模块59907 `UserBag.sendOneYuanItem`发送 **C3/19**：
`payId、param、rechargeType、itemId`四个int32，正文16字节；
第二项是业务参数，不是客户端报价。

`c2sRechargeCheck`三个required int32按字段1、2、3分别为
`payId、rechargeType、param`；`s2cRechargeCheck`同前三字段，
第四字段为required int32 `canBuy`。新生成类型位于
`Game/Recharge/recharge-purchase.proto`及`Generated/RechargePurchase.cs`。
模块887750注册的`s2cGoldRechargeInfo`为S27/99，
字段1、2为optional int32 `historyMark、resetMark`，字段3为optional double `openTime`；
不能把该包写成三int二进制。

### 实际开放范围

| 类型 | 参数 | 权威业务表 | 行为 |
| --- | --- | --- | --- |
| 0 | 1至6，准确普通档位 | RechargeItemsConfig / RechargeAwardConfig | 首购完整首购奖，复购smallGift，每次按实付元数计游戏真充 |
| 1 | 18001至18005 | ActivityType2Config[18] | 复用材料礼包真实限购、奖励及已开放资格 |
| 1 | 每日必买活动号×1000+0至4 | ActivityType65Config | 四档每日限购及只补未买档的合集，按实付金额计当天购物 |
| 27 | 1至8，准确黄金档位 | GoldRechargeConfig / GoldRechargeAwardConfig | 首购完整奖并计游戏真充；复购只发等额270085，不计游戏真充 |
| 38 | 1至4，准确投资包 | LandMainlineInvestGiftConfig | 开通原投资购买事实，阶梯奖励继续经80/186领取 |

`payId`必须与上述行的支付字段完全一致，价格只从`RechargeListConfig[payId].rmb`读取。
PullConf是名称和拉起元数据，不当作发货或资格表。
本轮福利直购、独立十倍、其他未完成付费玩法明确返回未开放。
代币充值C27/107保留四int长度校验并明确未开放，不误扣黄金或300039。

三币按绑定黄金270092、黄金270085、如意宝钱270086的顺序选择，
只允许其中一种足额，不混币；只统计主包1和乾坤袋8。
检查不足和最终扣款不足均提示：`可用于抵扣的黄金数量不足`。
本地规则覆盖原客户端`noGold/noUseVoucher`及绑定黄金不计额度的旧文案：
本轮已开放商品使用任一币种均按实付计card类游戏真充，黄金复购除外。
外部支付统计仍为零，不产生虚构支付订单。

检查仅建立准确ClientSession的120秒内存意图，不提前扣物。
新检查替换旧意图，代表一笔新交易；确认必须匹配完整元组及显示币种。
余额优先级发生变化时拒绝并重新确认，不能静默改扣另一币种。
扣币、发货、购买事实、真充、PurchaseSequence和LastPurchaseKey同候选保存。
原C3/19重复包根据已提交键只刷新状态；重新执行完整检查及确认视为再次购买。
保存失败不发布候选；结果不明沿原冻结机制，不能把相同原包当成另一笔发货。

### 普通首购与附加礼包

普通六档首购使用`RechargeAwardConfig`对应个人周期，缺后续周期时沿UI取最后周期。
区服命中`rangeSid[].srv`时使用`pfAward`，否则使用`award`。
复购只使用`RechargeItemsConfig.smallGift`。
明确不将该表展示字段`amount/award/newYb`叠加发为基础灵符；
原文案和12元档smallGift有差异，以实际奖励数组为准。

S27/8为两个int：首购位图`costList`、`rechargeRank`。
首购位图按客户端`getBit(costList,id)`使用`1<<id`，不是`1<<(id-1)`。
本服未确认rechargeRank经济作用，保持0。
黄金S27/99的historyMark、resetMark同样按`1<<id`投影首购事实。
本地首购事实永久保存，不因重登、每日或再次检查重置。

`MiscConfig.payGuideInfo1/2`的`idLimit=[4]/[5]`与
`RechargeItemsConfig[5/6].limitTime=86400/172800`共同形成限时入口。
本轮采用明确本地规则：普通第4/5档首购分别激活第5/6档倒计时，
将截止秒持久化为NormalLimitGifts键5/6；复购不续期。
跳档已经完成下一档首购时，不再倒补激活其限时资格。
第5/6档首购在有效倒计时内额外发`limitAwards`并标记Claimed。
倒计时届满后可用C27/41按AddUp46[1/2]的真实灵符成本购买；
直接赠送和灵符购买共用Claimed，不能两条路径各领一次。
AddUp46[3]没有本轮六档UI的对应宿主，保持未开放。

S27/65是int条数，随后每条三个int：`普通档位、endTime、buyFlag`；
endTime是Unix秒，buyFlag投影是否已经取得该附加奖励。
C27/40为单int类型，0查询已开放集合，46查询本附加礼包。
S27/40按模块985637 `RechargeRewardData.parse`写入：

1. 七int头：`type、recharge、time、startTime、endTime、freeStatus、buyCount`。
2. buyCount组`id、state`两个int。
3. 单int getCount，随后getCount组`id、state`。
4. 单int buyTimeCount，随后buyTimeCount组`id、unixSeconds`。

本轮type46无RMB购买与公共时间窗，头部除type46均为0；
getMap写入已免费赠送或已付灵符领取的准确档位，buyMap、buyTimeMap为空。
C27/41为`type、id、count`三个int，仅允许46、1或2、1；
成功S27/41回`type、id`，不向未实现AddUp类型伪造可领奖状态。

每日免费档使用C27/87单int index，S27/86单int当日已领标记。
严格检查`RechargeDailyFreeConfig.openDayRange`与角色个人日，
零结束日仅表示准确起始当日；固定当前配置为第9999日，不能为展示提前放开。
免费奖与上海日领取键同存，不增加真充。

投资预览窗口模块`SprintInvestPreviewWin.buildPreviewItems`明确使用
`LandMainlineInvestGiftConfig.reward/reward2`作预览；
购买仅写`mainland:investment-bought:{id}`，不将总览再次发货。
购买成功显式发原S80/185的isBought及全部阶梯领取状态。

### 手工验收补充

1. 普通六档准确支付编号和param；非法档位、串用payId、未知type均不扣款。
2. 三币分别足额、优先级、不能混凑、仓库不计余额，以及确认后余额变动。
3. 所有已开放商品不足均只提示指定文案；不拉起外部支付。
4. 普通首购与复购逐项对配置；黄金8档首购和复购验证，反复黄金换黄金不得增加真充。
5. C3/19直接伪造、缺检查、过120秒、重复确认、重新检查、断线重登和保存失败。
6. 第4/5档触发下一档持久倒计时；第5/6档限时附加、到期灵符购买和两入口互斥。
7. C27/40七int头和三个字典，原窗口正确显示已领；未开放AddUp返回明确消息。
8. 每日免费档个人日资格、当天重复请求、跨日、满包、保存失败与重登事实一致。
9. 大陆四投资购买后不直接发总览，原免费与付费阶梯分开领取；重复购买拒绝。
10. 每笔成功含黄金复购均发送S27/75作为权威完成通知；额度不变不代表购买没有成功。

本轮只执行protoc生成协议源码，未编译、启动、运行测试或连接数据库。

## 2026-12-10 不灭之炎(AddUp94) 与每日累充单位

- 烈焰魔躯面板 `DevilBodyPanel` 的入口按钮读取 `MiscConfig.devilBodyGiftType=94`，
  `DevilBodyGiftWin` 打开时直接取 `RechargeRewardSys.dataMap[94]`；此前 C27/40 只认
  0/46/97/66，客户端拿不到该礼包状态，窗口取数即失败、购买检查也被拒绝。
  现 C27/40 接受 94（零号查询一并下发），购买走 `type12, param=940001, payId=361`，
  奖励取 `AddUpConfig[94][1].reward`（21256 直升200阶、21258/21259/21260 三项强化、270362 充值卡），
  购买事实存 `addup-devil:94:1`，重复购买拒绝，C27/41 只回原生领取提示不重复发奖。
- 每日充值 `S27/12` 的 `mRecNum` 与 `MultiDayRechargeConfig.num` 同为元宝（1元=1000元宝）。
  以前直购把元数直接累加（98 元只记 98），永远达不到第一档 500，表现为“累充98元无领取次数”。
  现直购按 `rmb*rechargeRatio`、充值卡与270331按面值累加；领取仍推进连充天数并清空当日额度。
- 客户端 `Currency.get` 把 `MoneyConfig.relation` 并入余额（灵符33含流通灵符2、元宝1含流通元宝3）。
  服务端 `RewardHelper.Consume` 现按同一语义先扣主货币、不足再由关联货币补足，
  `RewardHelper.Available` 与条件55改用合计余额，流通灵符不再“无法使用”。

## 2026-12-10 烈焰魔躯直升、每日累充与合成入口

- `C27/82` 缺失曾是"每日累充显示今日累充30918元但可领取0次"的唯一原因：`DayRechargeCC`
  只从 `S27/82` 读 `id -> getCount`，服务端从未发送该消息，面板三档恒为 0。
  现按 `RechargeDailyConfig` 的 `dayRange` 与今日累计下发 `S27/82`（int条数 + 每条 int id、int 次数），
  `C27/83`（int 档位）领取后重发；今日额度 = `S27/75` 的 dayRmbCard + dayRmbItem，
  档位 `recharge` 单位是元，比较前统一换算成元宝(×1000)。领取事实存
  `RechargeInfo.DayRechargeStamp/DayRechargeClaimed`，跨日自动清空。
- `useType 6` 原先只接受转生丹 `useArg=[[2,1,转生等级]]`，于是
  `21256 烈焰魔躯直升200阶`（`[[209,1,200]]`）被当成"目标分支未确认"拒绝。
  现 `ItemUseHelper` 按 `useArg` 首项分流转生丹与成长直升，成长直升由
  `LevelGrowthHelper.UseJumpItem` 直接写入 `level-system:{type}:{id}`，仍校验系统开放、
  `unLockLimit` 与总上限，跨过的中间层奖励不补发。
- `MainIconConf[3]`（`main_btn_hecheng`，`windowType [2]`）的显示条件是 `OpenSystemConfig[245] 合成`，
  `GameplaySystemHelper.required` 漏加 245 会让合成入口与背包合成页都不可用，现已补入。

## 2026-12-10 每日累充改为“每充X元一次”、转生条件、终极吞噬与觉醒章节刷怪

- `DayRechargeCC` 的 `getCount` 是**可领取次数**而不是“今天是否已领”。旧实现固定返回 0/1，
  领取一次后当天就再也领不到，玩家看到的正是“可领取次数只有一次”。
  现 `DailyRechargeHelper.State/Claim` 按 `floor(今日额度 / 档位recharge) - 今日已领次数` 计算，
  即每累计充值 `recharge` 元（默认 98/198/298）就增加一次领取机会；领取一次只减一次。
  领取事实由 `RechargeInfo.DayRechargeClaimCount`（档位->次数）保存，跨日清空；
  旧档中的 `DayRechargeClaimed` 数组由 Newtonsoft 忽略，不需要手工迁移。
- 普通转生 `LevelTemplate2` 第 100 层起的三组条件包含 `type 42`（剑魂成长 `lvLimit`）与
  `type 48`（章节领取），`RebirthHelper` 旧实现只认 18/21，导致 100 转后每组都判为不满足。
  现改调 `GameplayConditionHelper.Satisfied`，与地图进入/系统开放共用同一条件执行器。
- 终极吞噬 `LevelTemplate154` 四个分支的 `properyLimit` 分别是 50/51/52/53（治疗宝珠120、
  战鼓118、复活戒指117、麻痹戒指119），`BagHelper` 只实现了 46/47/50，
  分支 2/3/4 一律抛“当前尚未支持属性条件 5x”。现补齐 51/52/53 的部位映射。
- 觉醒试炼/进阶章节（第12章起）要求击杀 400041、400043、400044、400048~400056 等副本怪物，
  这些副本此前没有任何启用刷新点，任务进度只能是 0。现 `AddMissingInstanceMonsterSeeds`
  覆盖 400001~400199 全部实例副本：有 `100xxx/101xxx` 小怪模板就补本地种子，
  缺模板的副本直接跳过。

- 章节进度 → `CurrentChapter` 过去在“章节已领取但试炼合成(223/224/225)未达标”时直接返回 0，
  导致所有章节任务（含觉醒试炼 600 只怪）都不再累计击杀。已领取章节现视为已通过合成门槛，
  旧存档不会再被永久卡死在 0 章。
- 风云兵道「兵道觉醒」礼包 = `AddUpConfig[53][1..4]`（兵道之灵·风/林/火/山，payId 364），
  客户端走 `addUpRecharge(type12, param=530001..530004)`。新增 `BingDaoGiftHelper` 并接入
  27/110 检查、3/19 确认、27/40 状态、27/41 回执；此前该 type12/53 分支缺失，检查恒被
  “该直购业务尚未开放”拒绝，表现为礼包无法购买。

## 2026-12-11 追加修复（09:40）

- 每日累充（每日充值累计奖励）：`SendRechargeChangesAsync` 的变化比较链漏了 `DayRechargeStamp` 与 `DayRechargeClaimCount`，领取后27/82可能不重发，客户端仍显示旧的可领次数。已补齐比较。
- 开服特惠直购礼包：`ActivityType65Config` 活动1/7（直购礼包1 payId15/param7001、直购礼包2 payId1002/param7002、刀刀大攻 payId316/param7006）走 `RechargeType.activity(1)` + `param=1000*活动+档`。新增 `OpeningSpecialGiftHelper`，服务端此前type1只认材料礼包18和每日必买活动，7号活动恒被拒。已接入 Resolve/Check/Buy，限购按 totalCnt/dailyCnt 存 Counters。
- 宝石镶嵌（铭文）：`MingWenCC` 走网络包122（2穿戴/3卸下/5一键），S122/1下发全量。新增 `MingWenHelper` + `MingWenHandler`，镶嵌事实存 Counters[mingwen:装备槽:铭文槽]=宝石编号，登录时紧跟装备状态同步。
- 瑶池仙境/圣地无法进入：`OpenSystemConfig` 的537瑶池圣境/743瑶池圣地/842瑶池仙境条件均满足但未列入 `GameplaySystemHelper` 白名单，客户端 `isSysOpen(openId)` 恒假显示地图锁定。已加入白名单。
- 随机箱：`ItemGiftHelper.TryResolveRandom` 因描述含「最高」一刀切拒绝、且不明概率的候选箱无兜底，导致大量随机箱不可用。已移除「最高」拒绝，为无awardPreview的神宝/宝鉴箱按分级概率恢复，为无逐项概率的箱按awardPreview等概率抽取，并为10742按组概率拆分。
- 设置保存：`SaveDragonClientSettingAsync` 白名单仅十余个编号，其余ClientSet显示偏好全部被拒。已按客户端ClientSet枚举范围放行纯显示/引导编号（排除208自动熔炼与339动画的资格分支），登录时按已保存键恢复。

## 2026-12-11 收尾（沉默/剑神掉落、终极吞噬按钮）
- 「特殊沉默」2030101~2030113 在原始 `MonstersConfig.award` 中完全没有候选，服务端无法产出；数值再高也无意义。本地 `extraDropCandidates` 补到 `[剑神沉默]` 系列BOSS（281101/281111/281121/281131），并新增 `silenceHigh` 掉落族避免被普通沉默低阶候选按权重稀释。
- 剑神族候选虽存在于281xxx BOSS，但 `quality=6` 且 `itemRank>=300`，`qualityMultiplier*rankMultiplier=0.0064`，把 `swordGod` 的 baseBps 10 压成 0.064bps。`DropRuleHelper.Chance` 现对 `silence/silenceHigh/swordImmortal/swordGod` 保留族基准，品质/阶数仅用于族内选件权重；2050107补到281301/281331。
- 终极吞噬 `LevelTemplate154` 的按钮显示：`LevelTypeAttr_devour` 用 `posD && checkPropLimit()`，后者读取主角色 `EnProp 50/51/52/53`。此前服务端 0/42 只下发 EnProp46，客户端恒读0，按钮隐藏。`GameplayHandler.Appearance` 已补50~53，值来自 `GameplayConditionHelper.Appearance`（槽120/118/117/119的已穿戴阶数），装备变化重发0/42。

## 2026-12-11 实测反馈四项（10:25）
- 开服特惠直购购买报"充值仙玉礼包不存在"：`RechargePurchaseHelper.Buy` 中 `current.Type==1` 通用仙玉材料礼包(活动18)分支必须排在 `OpeningSpecialGiftHelper` 之后，否则 param7001/7002/7006 被误送 `MaterialGiftPurchaseHelper.Buy`，其 `Row` 只接受档1~5，直接抛"充值仙玉礼包不存在"。已将开服特惠 Buy 提到 type1 分组最前。Resolve/Check 分支顺序原本正确，仅 Buy 出错。
- 每日累充：`DailyRechargeHelper`(S27/82) 与 `MultiDayRechargeHelper`(S27/12) 状态经诊断均正确，累计不增加的表象源于直购购买失败未计入真充，购买路由修好后恢复。
- 铭文镶嵌：`MingWenCC` C122/2 主角 roleId=0（RoleIdType.role），服务端不能硬编码 roleId==1。S122/1 全量布局为 [忽略位=1, 角色数=1, roleId=0, 槽位数, (槽位,宝石)...]，roleId 必须为0才能与客户端 MingWenPanel 匹配。

## 2026-12-11 累计奖励次数恒为0（根因与修复）
- 用户截图「每日充值」窗口内「累计奖励」页签：档位累计1/3/5/10/15/20次、奖励20万/30万元宝，左下「累充次数0」。
- 真实数据源：这六档是 `SystemTypeTaskConfig/91/1` 的**系统任务**（type=341，desc=累计N次），不是 S27/82 的 getCount（那是"可领取次数"dayRecharge5）。进度来自累计领取每日累充礼包次数。
- 根因：`TaskConfigCache.ClassifySystemTask` 没有 type=341 分支，任务落 else → EventKind空+Blockers → `Executable=false`，进度永远0，客户端任务列表显示0。
- 修复：
  1) `TaskConfigCache` 为 group91/type341 映射 `EventKind="daily-recharge-claim"`。
  2) `RechargeInfo` 新增 `DayRechargeClaimTotal`（累计领取次数，跨日不清零），Clone/Validate 覆盖；旧档用 `DayRechargeClaimCount.Values.Sum()` 回填。
  3) `DailyRechargeHelper.Claim` 成功后 `DayRechargeClaimTotal++` 并发 `daily-recharge-claim` 事件。
  4) `TaskHelper.Refresh` 对该 EventKind 用绝对值回填进度，`OnEvent` 的通用累加排除该类，避免重复计数。
- 任务变化经 `CommitGameplayAsync` 的 387-391 比较链自动重发 S9/31，界面即时刷新。
- 诊断：6档任务全 Executable；角色已领31次，Refresh 后进度=1/3/5/10/15/20 全部 State=1（可领取）。

## 2026-12-11 点石成金与瑶池仙境105层（实测11:00）
- 点石成金无法合成：配置 `ItemComposeCostConfig/48/1/1`（thirdTab=点石成金，30个太初玄金21102→秘籍21114，limitMerge=1）。服务端 `CompoundHelper.Recipe/Recipes` 原硬限制 `type==48 && tab!=3`，只开放九五至尊(48/3/1-2)，导致 tab1 全部拒绝。已抽出 `AllowedRecipe(type,tab,index)`：48族放行 48/1/1点石成金 + 48/3/1-2九五至尊，tab1的开山斧(48/1/2)、城主玉玺(48/1/3)及tab3其余仍拒绝。通用Merge可直接处理该确定配方。
- 瑶池仙境(系统842)传送仍报"该传送分支尚未开放"：根因是 `YaochiFairylandHelper.IsMap` 只认 198001~198020（前20层瑶池圣境/圣殿），而瑶仙境实际是 `BossReminderBaseConfig.xIds=593..605,628..635` 共21组、`CommonNpcFbConfig` fbId 198001~198105 共105层。玩家进第5层以后 IsMap=false → MapHandler 的 yaochiEntry 不命中 → offset24/28 坐标被当未知分支。已把 IsMap 范围扩到 198001~198105（105图全复用5种地图资源、isPublic、type51，layout按资源名索引故全覆盖）。
- 配套修正高层 `Spawns` 的UI组号：原用 `593+layer` 推算，但21组入口真实组号由 `BossReminderConfig.gainParam[0]` 给出（593..605、628..635跳号），198021以后推算必错导致刷怪关联校验抛异常。已改为读 gainParam[0]，并移除 layer 变量。Source 说明同步用真实组号。`ValidateDropFacts` 层上限从20放宽到105。
- 诊断：点石成金放行、开山斧/城主玉玺/时装暗月仍拒绝、九五至尊保持；瑶池105层 IsMap全命中、刷怪5点全齐、入口条件组105/105无阻挡、落点Born齐全。编译0错误(12既有警告)。

## 地图进入条件 53（通关特权）

- 客户端 `MapEnterCondType.passPrivilege=53`，判定为“`Recharge.welfareGiftMap` 任一档
  `getCnt > 0`”，即 `RechargeWelfareGiftConfig` 任一档买过一次。
- 服务端 `GameplayConditionHelper.Satisfied` 早就用 `WelfareGiftHelper.Bought(role)` 实现了
  这一条，但 `MapEntryHelper.UnsupportedGroup` 的白名单漏了 52/53，导致
  瑶池圣地（36701~36703 的 cond 组1 就是 `[{type:53,value:1}]`）在进图时报
  “进入条件类型 53 尚未接入”。现在白名单含 52（装扮激活）与 53。

## 2026-12-11 14:58 复测：领取后「累充次数」仍为0（根因：组91从未下发）

- 现象：每日充值面板「累计奖励」左下角「累充次数 0」，点98元档「领取」后不增加；服务端日志出现过
  `请求被拒绝 27/83：今日累充未达到该档位的一次领取额度` —— 那是198档已领满(33/33)的正常拒绝，
  98档实际**领取成功**（诊断：`DayRechargeClaimCount[1]=48`，可再领19次）。
- 真正根因：面板的「累充次数」不是 S27/82 的 getCount，而是
  `DayRechargePanel.updatePro` → `UserTask.getTaskData(91,1,最后一档id).value`
  （`MiscConfig.dayRecharge=[91,1]`，任务族是 `SystemTypeTaskConfig[91][1]`，共236档，type=341）。
  客户端 `UserTask.initLogin` 只用 C9/31 请求 **0组**，其余族在 `getTaskByType` 里按配置就地生成
  `value=0` 的占位数据且**不会补发请求** → 服务端算得再对，页面也永远是0。
- 服务端原本还有第二处缺口：`Refresh` 只在 `IsAssigned` 成立时才写进度，而236档里只有47档
  （preCond 链已领）算“已分配”，最后一档 id=236 永远 progress=0 → 即使下发了也显示0。
- 修复：
  1) `TaskHelper.Refresh`：`daily-recharge-claim` 类型在**未分配**时也写入真实累计值（State保持0不可领），
     累计值 = `max(DayRechargeClaimTotal, 今日各档已领次数之和)`。
  2) `TaskHandler.AlwaysSystemGroups=[91]`：登录/每次任务变化时主动整族下发 C9/31，之后按差异发 C9/33；
     整族下发不按 IsAssigned 过滤（客户端本来就按配置渲染全部236档）。
- 诊断：`Refresh` 后组91全部236档 progress>0，最后一档 id=236 progress=82（=今日已领 49+33 的下限回填）。
- 客户端刷新链路：`postTaskData`(9/31) 建立 `taskDataList[91]`，`postSingleTaskData`(9/33) 单条更新，
  面板 `open()` 已 associated 该事件 → 领取后进度条与「累充次数」会即时 +1。

## 2026-12-11 15:18 唯一礼包「免费领取」被拒（门槛选中了 conf:0 行）

- 现象：唯一礼包面板 `灵符购买次数 50/50`、`总共购买次数 50/200`、`今日真实充值 6628元`、
  `当前可免费领取次数 150`，点「免费领取」报“当日真实充值未达到唯一礼包免费领取条件”，
  日志持续 `请求被拒绝 27/78`（客户端侧预检通过，是服务端拒的）。
- 客户端口径（`OnlyGifCC`）：
  - `postRecharge` 六整数 `[payCount, freeCount, count, rechargeLimitType, payCountLimit, totalCountLimit]`；
  - `getRecharge(pfRecharge, 1)` 遍历配置行，要求 **`conf > 0`** 并按数组顺序取最后一个匹配行；
    面板上“真实充值10元”= `conf/1000`，即 **conf 单位是元宝**，与 S27/75 的 dayRmb/dayRmbCard 同口径；
  - `checkFreeGet`：`trunc((dayRmb+dayRmbCard)/conf) - freeCount > 0` 才放行。
- 服务端两处偏差（均已修）：
  1. `SelectRow` 不筛 `conf>0`，第2档带一行 `{zsLv:100,lv:12000,conf:0}`，
     角色 16000 级命中该行 → 门槛 0 → `FreeAvailable` 直接返回 0；
  2. `RechargeThreshold` 把 conf 当“分”再 `/100`（得到100元），与客户端元宝口径不一致。
     改为直接返回 conf（元宝）。
- 另补：`FreeAvailable` 还要受 `uniqueGiftTotalLimit` 约束（`min(earned/threshold-free, total-(free+pay))`），
  该角色即 `min(662, 200-50)=150`，与面板显示的 150 一致。
- 诊断：`FreeAvailable=150`，模拟 `C78` 领取成功；编译 0 错误。

## 2026-12-19 13:35 充值活动审计：未接入的直购类型补齐（9 类）

- 审计口径：客户端 `RechargeType` 枚举 0~40 与 `RechargePullConf` 三元组（113 payId / 2909 条）对照
  `RechargePurchaseHelper.Resolve` 分发链。已接入：0/1(按活动)/12/21/24/25/27/29/32/33/35/37/38/62。
- 本次新增 `MiscRechargeGiftHelper`，按业务表直接接住以下类型（此前会抛「该直购业务尚未开放」，
  或落到通用直购只按 yb 发元宝）：
  | type | 业务 | 配置表 | 取行方式 | 次数 |
  |---|---|---|---|---|
  | 2 | 限时礼包/直通2·3层 | RechargePacketConfig(type=2) | payId | 1 |
  | 3 | 充值特权卡 1001~1004 | RechargePrivilegeConfig.reward | payId | 1 |
  | 7 | 超级切割大礼包 | RechargePacketConfig(type=1) | payId | 1 |
  | 10 | 连充/福利礼包 313·356 | TimeLimitGiftConfig.rewards | param=档位id，缺省按payId | limitTimes |
  | 16 | 无忧/轻松礼包 319 | EasyGiftConfig.reward | payId | 1 |
  | 22 | 亿万充值 361·362 | BillionsRechargeConfig.rewards | payId | 1 |
  | 30 | 大金特权礼包 202 | TeQuanGiftConfig.rewards | payId+轮次(1→2顺序解锁) | 1/轮 |
  | 31 | 代币充值 4007~4014 | TokenRechargeAwardConfig[组][payId].award | payId | 不限 |
  | 39 | 循环充值 10021~10054 | CycleRechargeConfig[类型][轮次][档位].reward | param=1000000*类型+10000*轮次+档位 | 1/档 |
- 发货口径与其他直购一致：`RechargeListConfig[payId].yb` 先发元宝，再发业务表 reward；
  购买计数写 `Game.Counters["misc-recharge:{type}:{payId}:{param}:{index}"]`，重复购买按次数拒绝。
- 特意保留原逻辑：type22 的 1009（亿倍返利）在 BillionsRechargeConfig 无行，`IsProduct` 按表存在性放行给
  `RechargePullGiftHelper.Grant` 走 `ChongZhiBaseConfig.billionsPackRewards`，避免被新分支抢走。
- 未接（需独立系统，暂维持显式拒绝/仅元宝）：9/18 战令激活、11 离线挂机特权、13 鞭炮盒(15·308)、
  14 月卡(1002，需到期时间+每日领取)、17 靠山、23 福利充值(buyPayId)、40 万界战令
  （`ImperiumBattlePass*` 表不在本服配置目录）。type31 的 313/314/310/201/203（1000*币种+档）无奖励行，仍拒绝。
- 编译 0 错误，服务端已重启（端口 18082 已验证监听）。

## 2026-12-19 直购礼包「每日/终身限购 x/y」恒满次数

- 现象：活动1「直购礼包1/2/刀刀大攻」已全买完，面板仍显示 3/3、10/10、1/1（客户端显示「剩余/上限」）。
- 根因一：S25/7 根本没带次数。活动1/7 是纯 payId 礼品包（配置无 cost），
  `ActivityType65Helper.IsSupported` 要求至少一档非空 cost → 恒假 → 不写正文，
  客户端 `ActivityType65Data.init` 读到 0 档 → dataMap 空 → remaining=上限。
  现在 `SendActivityAsync` 增加 `OpeningSpecialGiftHelper.IsActivity` 分支，直接出 type65 正文。
- 根因二：记账键与读取键不同源。`OpeningSpecialGiftHelper.Buy` 写
  `Counters[opening-special:65:{act}:{idx}:day:{stamp}/:total]`，
  `ActivityType65Helper.WriteState` 读 `Activities.Progress[{id}:{index}:daily/:total]`。
  现在统一写 Progress（新增 `ActivityType65Helper.Record/PurchasedDaily/PurchasedTotal`），
  `Validate` 也改读同一份计数。
- 老存档兼容：`OpeningSpecialGiftHelper.WriteState` 下发前把旧 Counters 次数一次性并入 Progress
  （`MigrateLegacy`），已购买的历史次数不会丢。
- 重推：`BuyRechargePurchaseAsync` 正常分支与「原包重传」分支都补
  `SendActivityAsync(session, role, OpeningSpecialGiftHelper.Activity(param))`，买完立刻刷新面板。
- 日志：购买成功打 `开服特惠购买 活动1 档7 今日1 终身1`，便于核对次数落库。
- 编译 0 错误，服务端已重启（pid 20684，18082 已监听）。

## 2026-12-19 面板「潜能：0」

- 客户端只有一处渲染潜能：AttrPowerConfig[0][61]「潜    能」，取值走 `smartFormat(value/100)`，
  即协议里 61 号属性必须是「点数×100」。
- 服务端 `PermanentItemHelper.GetAttributes` 原来直接写点数（如 3），客户端显示 3/100=0.03 ≈ 0。
  现在改为 `(61, 100*potential)`，所购潜能点会正常显示为整数。
- 潜能来源：119150→特权257(上限1000)、119153→特权318(上限4000)、119154→特权319，
  走 `PermanentItemHelper.Use` 叠加，超上限部分按 1 万非流通灵符回收；
  每点潜能已按 181/60/54 各 +100（=1% 三攻/双防/生命）计入面板。
- 编译 0 错误，服务端已重启（pid 19828，18082 已监听）。

## 2026-12-19 哪吒魔装首档「合成不读取身上装备」

- 现象：装备着 哪吒々混天绫·A(370701) 时，A→S 预览显示「0/1」，合成点不动。
- 配置根因：`ItemComposeCostConfig[22]`（哪吒魔装，ComposeTabConfig id=8）里，第一档 tab=1
  六条配方**漏写 `isWear`**，而 S→SS 及更高档（tab=2..5）全部是 `isWear:1`。
- 客户端后果：`getUpCostArr` 用 `judgeWear = !!recipe.isWear && 首项` 决定材料数量来源，
  缺这一位时数量只取背包，永远 0/1，本地预检直接拦掉请求 —— 服务端一条协议都收不到。
- 客户端修复：新增 `WebRoot/compound-wear-adapter.js`（boot.js 内 `/local/` 加载），
  启动即把 `iConf.ItemComposeCostConfig[22][1][*].isWear` 补成 1，并把补到的配方回传
  `/api/client-diag`；只影响首档六条，不改其它合成族。
- 服务端修复：`CompoundHelper` 新增 `SameSlotUpgrade(config, recipe, outputId)`：
  配方**没写** `isWear`、产物与首项主材料共用同一 `descIndex`（同部位装备升级）时，
  允许直接吃掉身上那件。`MergeEquipment` 与失败扣材 `PayFailure` 都走这条判定，
  否则成功路径能继承实例、失败路径却退回背包扣材并抛「材料不足」。
- 语义保持：主实例不卸装再穿，只在原实例上改 `ItemId`，实例养成与穿戴位置（632 段）不丢；
  失败按配置 `failCost` 扣掉身上那件与辅材。
- 编译 0 错误，服务端已重启（pid 37468，18082 已监听）；客户端需刷新页面重新加载 boot.js。

## 2026-12-19 三套礼包面板「没看到面板」——补三条纯下行

- 结论：限时礼包/无忧礼包/特权礼包都是**只有下行、没有查询**的推送，服务端一条都没发，
  客户端连数据对象都不建，所以「活动里点得到、面板里是空的」或干脆没有入口。
- S27/64 限时礼包（TimeLimitGiftConfig）：`int now`、`int count`，每条 `int id`、`int 已购`、`int endTime`；
  客户端只保留 `endTime-now>0` 的条目。整表 120 条 `openday=999`（老服返利档），
  本地服按「配置有档即展示」下发，限购仍严格（买满的档直接不发），倒计时固定 7 天。
- S27/42 无忧礼包（EasyGiftConfig 唯一一行）：`uint curGiftId`、`uint isBought`、`uint endTime`；
  客户端 `EasyGiftCC.isOpen()` 只判 `endTime>now`，收不到就恒为 false。
- S27/100 特权礼包（TeQuanGiftConfig 两轮，payId=202）：protobuf `s2cTeQuanGiftInfo`，
  字段1 `round`、字段3 `isBuy`（`teQuanRewards` 可省略）。按轮次顺序取第一个未购买的轮次，
  两轮都买完停在最后一轮并置 `isBuy=1`。手写 varint：`08 <round> 18 <isBuy>`。
- 推送时机：登录（RoleHelper 紧跟 S27/`SendRechargeStateAsync` 之后），以及 type10/16/30
  购买成功后重推一次（否则面板把刚买的档继续显示成可买）。
- 已购次数统一按 `Counters["misc-recharge:{type}:{payId}:{param}:{index}"]` 的 param 段汇总。
- 编译 0 错误，服务端已重启（pid 25580，18082 已监听）。

## 2026-12-19 限时礼包入口撤除
- 玩家反馈限时礼包 1~4 的档位奖励不合适，要求从开服活动里去掉。
- `WebRoot\gift-entry-adapter.js`：`LIMIT_TABS` 改为空数组，不再向 `ActivityBtnConfig` 注入 90602~90605；`patchPanel()` 在无 tab 时直接返回。
- 服务端 27/60 列表下发保留（无入口即无面板可见），27/42 无忧礼包入口（90699）不受影响。

## 2026-12-19 主界面「排行」入口补齐（A）
- 现象：主界面底部那一排（社交/进阶/境界/…/行会）没有「排行」，`MainIconConf[12]` 配了 `sysId=3`、`iconRuleCls=RankRule`，但缺 `pc_pos/pc_sort/pos`，`MainUI.getIconIdList(pos)` 永远选不到它。
- 第一轮补位没生效的原因：`game.html` 引用 `/local/boot.js` 无版本号，浏览器继续用旧 boot，`rank-icon-adapter.js` 根本没被执行。
- 处理：
  - `game.html` 改为 `/local/boot.js?v=20261219b`，强制重新拉 boot 与适配脚本。
  - `rank-icon-adapter.js` 补 `MainIconConf[12].pc_pos=9 / pc_sort=91 / pos=30 / hidden=0`（冻结时换行副本），并在主界面建好后用 `IconBaseRule.create(12)` 兜底补建。
  - 该行 `pc_icon=main_web_rank` 在本地 `iconSeet9` 图集里不存在（纹理 0x0），按钮占位空白且命中区为 0；适配脚本把占位图撑到 62x27 并在容器里补「排行」文字，点击仍走原生 `RankRule` → `openCustomUI([17])`。
- 实测（无头 Edge + CDP）：底排出现「排行」，点击打开排行榜，`25` 模块 `18/1` 数据正常（逍遥人生/逍遥/天天向上/法王/…）。
- 服务端 `Game\Rank\RankHandler.cs` 原有 18/1 无需改动。

## 2026-12-19 觉醒试炼/进阶三图杀怪进度恒为 0
- 现象：任务面板「前往燃火神殿杀怪 0/2000（达12000级）」「炼魂堂 0/2000（达105转）」「熔岩之地 0/2500（达13000级）」杀怪不涨。
- 任务来源：`GodsTransformTaskConfig/48、49、50`（sysId=695，`targetScene`=400057~400059 / 400060~400062 / 400063~400065），服务端已按 `targetScene` 归类为 `monster-kill` 且带 `EventMaps`，`TaskHelper` 的 `mapScopedKill` 也早已跳过章节门控——分类与计数链路不缺。
- 真因一（条件语义错）：这三行 `cond=[[{type:3,value:3}]]`。客户端 `MapEnterCondType.openDay` 读 `GameServer.checkOpenDayAddOne`（全服开服天数 `serverOpenDay+1`），服务端 `GameplayConditionHelper` 的 `case 3` 却按 `role.PersonalOpenDay`（个人建角天数）判定。本机开服 2026-11-24（第 26 天），而新角色只有 1~2 天，于是 `IsAssigned` 恒为 false，任务被分配到存档但事件永不累计，实机就是「能进图打怪、进度永远 0」。
  - 修复：`case 3: return config.ServerOpenDay >= required;`（`GameConfig.ServerOpenDay` 与客户端 `openDayAddOne` 同口径）。
- 真因二（地图刷怪密度不足）：400057~400065 在 `monster-spawns.json` 里全部是 `enabled=false`（缺坐标），旧 `AddMissingInstanceMonsterSeeds` 每图只按 100xxx/101xxx 各补 1 只，15 秒重生仅 8 只/分钟，2000/2500 只目标实际打不完。
  - 修复：新增 `TrialKillTargets()` 从 `GodsTransformTaskConfig` 读「targetScene + target>=100」得到场景→目标数；`AddMissingInstanceMonsterSeeds` 对这些场景改用 `AddRealmDensitySeed` 铺密度：每 40 只目标 1 份、单模板 4~30 份、15 秒重生，铺满最大连通区。
  - 400060 炼魂堂有 36 条真实观测刷新点，保持原样不再叠种子。
- 启动日志核对（16:51:55）：400057/58/59 各 60 实体，400061/62 各 60，400063/64/65 各 60，范围基本铺满整图；400053/55/56 等前序章节同步补到 30。
- 编译 0 错误，服务端已重启（pid 37168，18082 已监听）。


## 2026-12-19 瑶池圣地二三层不掉火龙铭纹、看不到BOSS刷新倒计时
- 现象：瑶池圣地二层（终末女神7000/电音女王8000/紫色魅影9000/梦幻玩偶10000/天使女神11000）、三层（流星溢彩12000/幻女王13000/御龙神女14000/先行者15000/神龙女皇16000）击杀BOSS后不掉火龙铭纹系列；面板上看不到「还有多久刷新」。
- 系统归属：`RuneLandPanel` / `RuneLandCC`，配置 `BossPlazeConfig[6]`，副本 261401~261404（场景 36701~36704），每层五只广场BOSS（2821xx/2822xx/2823xx）。
- 真因一（归属奖励没实现）：每只BOSS的 `belongAwardsShow` 按 101/102/103/201/202/203/301/302/303 九个职业分支各列一本火龙铭纹（如 282201 → 10010701/10020701/…/10090701），客户端面板 `rewardList1` 用 `filterAwardByJobAndSex` 只显示本职业那一本。服务端原先只把 `MonstersConfig.award` 当概率候选掷点（quality4 且概率族基准极低），实机等于永不掉落。
  - 修复：`YaochiShrineHelper.BelongAwards` 读取该层该BOSS的 `belongAwardsShow`，按 `DropRuleHelper.MatchesRole` 选本职业/性别一条；未转职（SubJob=0）按本职业第一分支兜底。击杀结算在 `CombatAttackHandler` 里直接 `RewardHelper.Apply` 入包，并发「瑶池归属奖励」日志。
- 真因二（1/93 对 cross 图直接返回空）：面板打开/切层时 `RuneLandPanel.getBossReliveData()` 发 **1/93**（`sendInts(93, fbId, sceneId)`），服务端 `AutoPlayBossHandler.QueryAutoPlayBossesAsync` 处理；该函数对 `ownerActorId==0 && (isPublic!=1 || cross!=0)` 直接回空包。`InstanceConfig` 里 261402/261403 是 `isPublic=1, cross=1`（原服走跨服组队），本服已按本地公共广场承载实体，于是回包恒 0 条，BOSS 卡片 `reliveLab` 永远拿不到 `relieveTime`。
  - 修复：该空包分支加 `&& !YaochiShrineHelper.IsMap(instance, scene)` 例外；回包仍按原布局 `[fbId,sceneId,count]` + 每项 `[bossId,x,y,leftBlood]` + `double relieveTime` + `int index`，`relieveTime` 用 `RespawnAt` 折算成绝对秒（与客户端 `GameServer.serverTimeS` 比较）。
- 编译 0 错误，服务端已重启（pid 3168，18082 已监听）。

## 2026-12-19 星空古路（星域探索）点「前往探索」无反应 / 表现为无法探索

- 现象：星域详情页（枯寂荒原 30 分钟/100%爆率、紫薇帝域 40 分钟/150%爆率）底部没有「前往探索」按钮，玩家判定为无法探索；服务端日志里也没有任何 142/4，说明请求根本没发出去。
- 真因：客户端 `StarryInvadeWin.updateView` 决定按钮显隐的唯一条件是 `this.info.flushTime`——
  `timeLab1.visible = inlayBtn.visible = false;` 之后只有 `flushTime <= 0` 才把 `inlayBtn`（前往探索）置为可见，`flushTime > 0` 时改成「距下次刷新 xx」倒计时。
  服务端 `StarryTrailHelper.NodeBody` 原实现无条件用配置 `flush` 推「下一次刷新时刻」（realm1 `{time:600}` → 10 分钟整点；realm2 `{hour:[11..23]}` → 下一个整点），于是任何时刻 `flushTime` 都是未来秒数，按钮在所有星域、所有时间都被隐藏。节点渲染 `StarryRealmItem.updateTime` 同理，列表里也一直显示倒计时。
- 修复：`NodeBody` 的 `flushTime` 固定发 0（本服不做刷新冷却，星域探索结束后即可再次进入）；删除原 `FlatTime` 计算函数。
- 实测（新建测试号 勇士8671）：142/3 下发 `count=5, realmType=0`；13 个节点 `flushTime` 全 0。打开枯寂荒原出现「前往探索」→ 二次确认 → 142/4 成功，`count` 5→4、`realmType` 1、节点 1 `endTime` 写入；紫薇帝域详情页同样出现「前往探索」。
- 编译 0 错误（14 warning），服务端重启后 pid 17644，18082 监听、HTTP 200。

## 2026-12-19 充值排行（activityType 67）服务端实现 + 主界面「排行」按钮点击无效

### A. 主界面「排行」只显示文字、点了没反应（客户端适配层）
- 现象：底部按钮排已有「排行」二字，点击无任何反应；服务端日志里没有任何一条「排行点击命中」。
- 真因：
  1. 该图标是 `rank-icon-adapter.js` 用 `IconBaseRule.create(12)` 自己补建的，没有 MainUI 的触摸注册；按钮命中区还依赖父容器尺寸。
  2. 上一版只给 `ic`/`label` 挂了 `TOUCH_TAP`。真实账号底部那排图标数量多，运行时排布后相邻按钮/容器会压在补建图标上方，TAP 的 target 变成别的节点，图标自身的监听永远收不到事件——所以「有文字、点了没反应」，且没有任何异常日志。
  3. 原生图标点击的真实入口是 `MainIcon.tapExecute` 里的 `iMainUI.ruleMap[id].tapExecute()`，补建图标不走这条路。
- 修复（只动 `WebRoot\rank-icon-adapter.js`，不改服务端逻辑）：
  - `openRank()` 首选 `iMainUI.ruleMap[12]`，先判 `isTapNotOpen()` 再 `tapExecute()`，与原生完全一致；取不到再按显示树找挂 `rankRule` 的节点，兜底 `openCustomUI([17])`，每步失败都上报诊断。
  - 点击改为 **舞台捕获阶段** 判定：`stage.addEventListener(TOUCH_TAP, …, capture=true)`，用图标 `localToGlobal` 矩形（含 4px 容差）判断，且只处理与该图标同属一个父容器的点击（弹窗遮住这一排时不会误开）；这样即使命中被相邻按钮吃掉也能开榜。
- 实测（无头 Edge，勇士8671）：底部按钮排「宝物 | 排行 | 神装」正常显示；`ruleMap[12].icon` 全局坐标 471,297、62×28；真实鼠标点击 (502,311) 打开排行榜（8 条：逍遥人生/…/勇士7550）。`iActivity.getOpenActData(142)` 返回 `[355]`。

### B. 充值排行（ActivityType67CC，25/129）
- 客户端协议：`ActivityType67CC.regNetMsg(129, postActivityType67Pro)`；`sendRequestRank(id) = sendInts(129, id)`（单个 int 活动号）。
  回包 `readInts(2)`（首元素为活动号，第二元素为条目数）→ 每条 `pos, realRecharge, allRecharge` 三 int + `double` 角色id + `string` 名字 → 末尾 `readInts(2)`（我的本期额度、我的名次）。`allRecharge` 在 `OSATarget67Item` 里按「$$元」显示，`ActivityType67Config[id][rank].totalRecharge` 同口径为元。
- 配置：`ActivityConfig` 中 activityType=67 的期次（162/355/363/371/385/672/680/688/926/934/942/950/958/966…，timeType0，openLevel 602）。名次行 `ActivityType67Config[id][rank] = {rank, totalRecharge, rewards}`，rank1 = 虚天鼎 `21105`×1 + `13442`×100 + `100004`×8（门槛 15000 元），共 20 档。
- 实现：
  - 期次时间用 **本服开服日** 解析（`config.ServerOpenTime` 的 0 点 + `startTime/endTime` 的“日-时:分”）。充值排行是全服比充值额，不能按角色建角日算，否则同一期每人时段不同、名次没有可比性；`ActivityHelper.Times` 对 type67 也转到这里，保证 25/7 下发的起止与开窗一致。当前 OpenTime=2026-11-24 → 今天是开服第 26 天 → **355 期（24-0:0 ~ 28-0:0，即 12/18~12/22）正在开放**。
  - `RechargeInfo.PeriodRecharge`（`Dictionary<int,long>`，键=活动号，单位元宝）记录期内累计；`RechargeHelper` 的五个真实入口（`AddPurchaseReal`/`AddDeclaredReal`/`UseRechargeCard`/`UseItem`/`UseRechargeQuota`）在原有 `Add` 之后调用 `ActivityType67Helper.Accrue`，只累加当前正在开放的期次，`Clone()`/`Validate()` 已同步。
  - `ActivityHelper.CandidateIds` 追加 type67 活动号、`IsOpen` 委托 `ActivityType67Helper.IsOpen`，25/1 列表里才会出现该活动；`SendActivityAsync` 补 `activityType=67` 的零长度正文分支（`ActivityType67Data.init` 为空）。
  - 25/129 由 `ActivityType67RankHandler` 注册：`ReadRankingRolesAsync` 取全量角色（含离线）→ `BuildRank` 按本期额度降序，额度不够当前名次门槛就顺延下一个名次（与龙宫排行同口径，名次空缺不留空名）→ 编码回包。
  - 结算：无领取协议，按邮件发。`SettleActivityType67RanksAsync` 在登录与每分钟巡检（与原龙宫排行同位置）里对“已结束且本期额度>0且未结算”的期次算榜，命中名次就把 `ActivityType67Config[id][rank].rewards` 走 `MailHelper.Add`（投递键 `type67:{id}:mail` 幂等），并在 `role.Game.Claims` 记 `type67:{id}`。
- 实测（pid 17820）：25/1 下发后 `iActivity.getActData(355)` 有数据；`ActivityType67CC.sendRequestRank(355)` 收包解析为 `rankInfoList[1]=[{pos:1,name:"勇士8671",allRecharge:16000,realRecharge:16000,id:8}]`、`myRealRecharge=16000`、`myPos=1`；活动大厅 classify 142 页返回 `[355]`（充值排行入口）。
- 口径说明：配置里 type67 全是 5~6 天一期，没有“每日重置”的日榜类型；若要自然日榜需要另定口径（日榜奖励档与 20 档门槛不一一对应）。

## 神龙启示录章节任务「激活N个/N阶」进度恒为 1/5、0/4（26/398 类条件编码）

- 现象：99/4/3「激活5个凡阶神宝」长期 1/5，99/4/9「风云兵道全部5阶」恒 0/4，99/8/9「激活1个圣阶以上兵器」恒 0/1；三条的「前往」都指向神龙启示录第 4/8 章（`sysId` 814/818）。
- 根因：`SystemTypeTaskConfig` 的 26/398 类 param 尾数是**门槛**，不是分支号：七位 `type*10000+门槛`（1360001 / 1560005 / 1810001）、十位 `type*10^7+分支*10^4+门槛`（1810170001）。旧实现把 26 与 211 一起按 `growth-level-sum` 求等级和，于是 1360001 只读 136 分支1 的等级（界面 1/5）；1560005 的分支 5 在 `LevelTemplate156`（只有 1~4 分支）里不存在，整条被判未接入（0/4）；398 没有分类，进度恒 0。实测各角色：5 号「天天向上」有 17 个凡阶神宝、界面仍显示 1/5，可证只读了第一条分支。
- 修复：
  - `LevelGrowthHelper.IsCountParam/CountParam/CountReached`：解析七位/十位编码，按“等级达到门槛的分支个数”计数（十位编码的指定分支达标记 1）；门槛必须在该类型等级表里真实存在。
  - `TaskConfigCache`：26 与 398 统一改为 `growth-level-count`（211 仍是 `growth-level-sum` 六位分支和）。
  - `TaskHelper`：`growth-level-count` 进度 = 各 param 达标分支数之和，封顶 target；升级事件（`level-growth`）后在 `Refresh` 里按持久等级重算，不靠事件累加。
- 实测（pid 4512，角色 8 临时注入 136:1~3=1、156:1~4=5、181:17=1 后登录）：
  `99/4/3 进度=3/5`、`99/4/9 进度=4/4 状态=1`、`99/8/9 进度=1/1 状态=1`、`99/8/6 进度=1/4`；18 条 26/398 任务全部 `可执行=True`，日志新增「成长计数任务 … 进度=x/y」便于复核。测试后已用备份还原角色 8 的 `StateJson`。

## 2026-12-19 「排行」入口改指充值排行（classify 142）

现象：主界面底部「排行」点开是永恒排行（等级/攻击/魔法/道术/火龙之心，openCustomUI([17])），产品要求这个位置进充值排行（活动 67，第 1 名虚天鼎 21105）。

结论（客户端适配层，服务端未改）：
- 充值排行本体在活动大厅里，大厅窗口是 `CustomWinConf[430][1] = { cls:"ActPanel", arg:142 }`，`arg` 就是活动分类 classify（`iActivity.getOpenActData(142)` 返回 [355] 期）。
- 正确打开方式：`openCustomUI([430,"ActPanel"], false, 142)`。注意参数格式——第一项必须是 `[窗口类型, 面板类名]`，classify 作为第 3 个参数跟在后面；写成 `[[430,"ActPanel"],false,142]` 会被当成「类型 = [430,'ActPanel']」，拼出的 key 是 `customType430,ActPanel`，`ViewManager.open` 里 Assert 后静默返回 null（无异常、无日志、窗口不出现），这是本次排查耗时最久的坑。
- 校验手段：`ViewManager.ins().canOpen("customType430","ActPanel",confArr,iConf.WindowConf[430],undefined,false,142)` 返回 true 并不能证明能开；真正生效的路径是 `ViewManager.ins().openEasy(key,args)`，用它可以确认窗口实例已创建并挂到舞台。
- 大厅窗口类实例是 `CustomWin`（`regByKeyName("customType430", CustomWin, UI_Main)`），ActPanel 是它内部的页签面板，所以按 `instanceof ActPanel` 在舞台树里找不到窗口本身，要看 `CustomWin` 或 `customType430` 这个 key。
- 实测：刷新（Ctrl+F5）后点「排行」→ 直接弹出「充值赢…送不停」充值排行（剩余时间 2天05时32分，第 1 名 勇士8671，第 2/3 名显示“充值 12000/10000 可上榜”），不再进等级榜。已开状态再次点击按原生行为关闭（走 `ViewManager.ins().close("customType430")`）。

改动：`WebRoot/rank-icon-adapter.js` 的 `openActPanelByClassify`（参数格式修正 + 改用 ViewManager 判断已开），已同步到运行目录 WebRoot。

## 2026-12-19 满包卡登录：登录期补发一律不得打断入场

现象：角色 6「逍遥」（账号 anysec，主包 288 容量、容器 1 已 379 件）每次登录都 `入场初始化未完成：GameplayException：背包空间不足。`，日志顺序固定为「选角成功(1) → 礼包面板下发 限时礼包/无忧礼包/特权礼包 → 抛异常」，栈首帧 `BagHelper.Add`（BagHelper.cs:89）。客户端表现为卡在“正在加载/进入游戏”，玩家无法上线。

根因：登录链路里 `SendGiftPanelStatesCoreAsync` 会先跑 `CompensateEasyGiftExtReward`，对买过无忧礼包的号补发 `extReward1`（6 条大额/月卡奖励）。该补发直接 `RewardHelper.Apply`，满包时 `BagHelper.Add` 抛 `GameplayException`，把整次 `InitializeGameAsync` 打断；同时它改的是 `roles.Get` 拿到的克隆且不提交，标记 `easygift-ext-compensated` 永不落库 → 每次登录都重试、每次都失败（死循环）。同批 `StarryTrailHandler.EnsureGuide/EnsurePrivilegeCards` 也是“先写防重键再 Apply”，一抛就永久不发。

修复：
- `RoleHelper.CompensateEasyGiftExtReward(role)` → `CompensateEasyGiftExtRewardAsync(session)`：走 `CommitGameplayAsync` 提交；先 `BagHelper.CanReceive(...,1)` 试算，能放直接入包，放不下改 `MailHelper.Add(..., "easygift-ext-compensate:1", "无忧礼包补发奖励", ...)` 投邮件；两种情况都写 `easygift-ext-compensated=1`（幂等，不重复发）。
- `StarryTrailHandler.EnsureGuide/EnsurePrivilegeCards`：先 `BagHelper.CanReceive` 整批预检，放不下当次跳过且**不写日键/防重键**，玩家清包后下次登录或跨天再补。
- `LoginHandler`：`入场初始化堆栈` 由只打首帧改为打前三帧，下次同类异常可直接看出调用者。

实测（pid 17916，协议级验证脚本 `.tmpdump/wslogin.js`，`POST /api/login` 取票据 → WS 盐值握手 → 255/1 → 255/5 actorId=6）：
- 日志：`选角成功(1)：actorId=6` → `礼包面板下发 限时礼包/无忧礼包/特权礼包` → `无忧礼包补发 extReward1 payId=319 背包已满，改投邮件` → 后续初始化继续下发（`刺探情报：入场后补推 133/1 与 133/57`），**不再出现「入场初始化未完成」**；`255/5 ret=1`、`0/1` 角色包正常到达。
- 存档复核（Id=6 StateJson 解码）：`Counters["easygift-ext-compensated"]=1`；`Mail.Mails[Uid=3]` = `DeliveryKey=easygift-ext-compensate:1`、Head「无忧礼包补发奖励」，附件 6 条（208000×500、33×9980000、300013×2830000、210206/210406/210606 各 1）。

遗留：该号主包容器 1 已 379 件（上限 288），玩家领邮件前仍需清包或另行扩容；这是玩法数值问题，未在本次改动中处理。

---

## 2026-12-19 「排行」按钮改为与邻居同样的石板底板

现象：主界面底部那排是「行会/装扮/合成/锻造/火龙/宝物/神装/武神」这类 62×27 的灰色金属底板 + 金色铭文按钮，唯独补位出来的「排行」只有一行金色文字、没有底板（截图 139×46）。

根因：邻居按钮的底板和铭文**烘焙在同一张图里**（`iconSeet9_json.btn_xxx_pc`），而 `MainIconConf[12].pc_icon = main_web_rank` 在本地图集里没有这条纹理（`RES.getRes` 返回 null），所以 eui.Image 是 0×0；此前适配脚本只是把占位图撑到 62×27 再叠一层 `egret.TextField("排行")` 当兜底，因此看起来是“纯文字”。

修复：
- 新增本地贴图 `WebRoot/rank-btn.png`（62×27）：底板取自同排「神装」按钮的原始 1:1 像素（把文字列用左侧干净竖列横向填充），铭文「排行」按邻居实测的墨迹框 30×15 重绘（Microsoft YaHei Bold + 竖向金色渐变 + 1px 深色描边，像素级、非抗锯齿缩放）。
- `WebServiceEngine` 的 `/local/{file}` 白名单加 `rank-btn.png => image/png`，仍只允许固定文件名。
- `rank-icon-adapter.js`：`loadRankTexture` 用 `Image` + `new egret.BitmapData(img)` + `new egret.Texture(); tex.bitmapData = bmd` 自建纹理（`RES.getResByUrl` 对本地路由返回 null，不能用），`decorateIcon` 里 `new egret.Bitmap(tex)` 以 62×27 插到图标容器第 0 层，原占位图设为 `alpha=0.001` 继续当点击层。
- 顺带修掉一处补建错位：显示树里选角预制体也有一个 `Grp9`（只有 1 个子节点），`findGrp9` 改为收集全部 `Grp9` 取子节点最多的那个，`lateInject` 再加 `<3 个子节点就跳过` 的护栏，避免图标被补到选角场景。

实测（9334 无头 Edge，1172×750 1:1，账号 starrytest → 勇士8671）：底排第二行「社交 | 排行」两块底板与字号一致；点「排行」正常打开火龙宝库→充值排行（勇士8671 16000 元第 1、逍遥 12060 元第 2，我的充值 16000 / 排名 1）。


## 2026-12-19 猎魔图鉴(354001~354112)按原服来源掉落

现象：宝物 → 猎魔图鉴 112 件（354001~354112）打怪一件都不掉，图鉴页永远是空的。

根因（结构性）：`MonstersConfig` 里**没有任何 3540xx 编号**（`"id":3540\d\d` 命中 0，裸数字 7 处全是 `attrs` 里的属性值巧合），`MonstersConfig.award` 因此天然不含图鉴，`CreateDrops` 的候选池里根本没有图鉴物品。图鉴的来源写在客户端 `TuJianConfig[id][0]`：`desc1`（如「1大陆以上怪物」「瑶池圣地2层」「盘古々轮回地狱」「封神试炼·一层」「11大陆礼包」「活动获取」）+ `gainParam`（大陆序号/场景），`GainItemConfig` 只是「获得途径」文案表，`LevelTemplateNNN.json` 里的 3540xx 全是各系统强化消耗，都不是掉落表。

修复（新增 `Game/Combat/AtlasDropHelper.cs`，不改 `MonstersConfig`、不另造怪物→图鉴表）：
- 启动后首次实战击杀时解析 `TuJianConfig`，把 `desc1` 归类成两种来源：大陆门槛（`^(\d+)大陆以上怪物$`，序号 1~17，实例名 `(N大陆)` ≥ N 即可掉）与专属场景（`瑶池圣地N层` / `封神试炼·X层` / `封神战场·地名` / `盘古々XX` / `修炼々XX界` 等，按 `InstanceConfig.name` 片段 + 层数匹配）。
- 物品编号规则：条目 i（图鉴 71~182）→ 物品 `354001 + (i - 71)`，与 `atlasId` 完全一致（165→354095、178→354108 已核对），且必须存在于 `ItemConfig` 才参与掉落。
- 「N大陆礼包」「活动获取」不做怪物掉落（礼包/活动来源），`血煞魔域` 这类本服未开放的实例自然不会命中。
- 每次击杀在原有 `RollDropRound` 之外单独掷一次（不进 common/装备族，不再稀释装备），命中后与装备同批落地。爆率写在 `Data/local-combat-rules.json` 的 `atlasDropRules`：`chanceBps`(大陆 1%)、`bossChanceBps`(大陆 BOSS 5%)、`sceneChanceBps`(专属场景 1.5%)、`sceneBossChanceBps`(专属场景 BOSS 8%)，可直接改数值不需要动代码。
- 诊断：日志里会打一行 `猎魔图鉴自检：可掉条目 99 件…`（42 件大陆 + 57 件场景；剩余 13 件是 9 件大陆礼包 + 4 件活动获取），每次命中再打 `猎魔图鉴掉落：实例…怪…命中…来源「…」`（前 200 条）。

实测：编译通过，进程重启后 `19:58:01 猎魔图鉴自检：可掉条目 99 件，大陆0.4%/BOSS2.5%，场景0.9%/BOSS5%`（当时默认值，随后上调为上表）；
离线按同一规则逐实例核对候选数：盟重省(一大陆)=1、遗忘之地(三大陆)=3、九霄云境(九大陆)=9、沧溟龙宫(十二大陆)=24、瑶池圣地·二层=5、封神试炼·四层=2、封神战场·牧野=1、轮回地狱二层=8、八九玄虚々圣界=1。

## 2026-12-19 千亿礼盒(12059)无法开启

现象：背包里的「千亿礼盒」点使用没有反应/报错，箱子打不开。

根因：12059 的 useType=0，只有 awardPreview 八项（58.8w/88.8w/188.8w灵符、300/680/980元充值卡、癞子戏法、癞子戏法碎片）和 jumpUse(type=10/jump=1066)，原服随机权重表不在客户端解密配置里；ItemUseHelper 先撞 jumpUse 分支，抛「道具 12059 的专属玩法入口尚未接通」。
修复：ItemUseHelper 在 jumpUse 拒绝分支之前加 12059 专属入口 UseQianyiGiftBox，按万分比权重逐个开箱（QianyiGiftBoxPool，合计10000）：58.8w灵符3600 / 88.8w灵符2000 / 188.8w灵符900 / 300元卡1800 / 680元卡900 / 980元卡400 / 癞子戏法250 / 碎片150；产物仍走正常发奖，充值卡(270360/270362/270376)可继续使用，日志打「千亿礼盒开启：角色…产物[…]]」。

## 乾坤袋（容器8）道具双击"没反应"/无法使用
- 现象：乾坤袋里的充值卡（270380 等）和等级丹（283xxx）、玄果等数量大于一的道具，双击没有任何反应，也没有提示。
- 真因（客户端主包 0b653e67…js）：`dealUseNum` 对"数量>1 或 useArg.rmb"的道具会打开 `BagUsageWin`，并且把容器**硬编码成 `BagType.Bag`(1)**：
  `openWin("BagUsageWin", t, s.BagType.Bag, ...)`；该窗口发 `3/8`（按编号使用，正文 itemId/count/argument），argument 即容器 1。
  服务端 `UseItemByIdAsync` 按容器 1 找实例找不到 → `ValidateSources` 抛"物品不存在、归属不符或数量不足"，日志表现为 `请求被拒绝 3/8`（20:26:44、20:26:49 两条即用户实际操作）。
  数量为 1 且无 rmb 的道具走 `3/14` 且带 `t.bagType||Bag`，所以那部分本来就能用。
- 修复：`ItemHandler.UseItemByIdAsync` 在 argument 为 1/8 时先核对指定容器是否真有该物品；没有则在主包(1)/乾坤袋(8)/万界(19) 中找真实归属容器并回落，同时落日志 `3/8 容器回落：itemId=… 请求容器=… 实际容器=…`。扣物仍由 `ItemUseHelper` 统一校验，不会跨容器错扣。
- 排查辅助：`StorageHandler.TransferStorageItemAsync` 入口新增 `3/13 移动：源[格] → 目标[格] ×数量`，用于区分"客户端本地拦下"与"服务端拒绝"。

## 五行地狱面板「归属次数」时间乱码
- 现象：面板显示「归属次数：0/5」后面跟着 `0-499356:0-29:0-12)`。
- 真因：客户端 BossRewardTimesData=[type,count,countTime]，countTime 是"下次恢复"的绝对秒；
  服务端此前只发 1/94 一条 `(7, 法象剩余, 0)`。countTime=0 时客户端 timeDiff 得到约 -1.79e9 秒，
  fmtBySec→format_1 的补零规则 `num<10 ? "0"+num : num` 把负号拼进前缀，于是出现 0-499356:0-29:0-12。
  五行地狱 NPC（CommonNpcConfig 149 水行地狱々深渊 / 153 金行地狱々堕神）bossTimesType=2，
  BossRewardConfig[2] = auto 14400 秒、autoLimit 5，正是面板上的 x/5。
- 修复：新增 Game/DragonDungeon/BossRewardTimesHelper.cs，按 BossRewardConfig 逐类型结算
  （计数器 boss-times:{type}、boss-times-at:{type}），并改发 1/92 全量列表（原生会先清空再装载）。
  countTime 一律给未来时刻，面板显示 "(HH:MM:SS后恢复1次)" 或 "次数已满"，不再出现负时间乱码。
- 未做：归属次数的真实消耗（击杀对应 BOSS 扣 1 次）尚未接入，当前只保证次数与倒计时显示正确。

## 千亿礼盒(12059)仍然打不开——真正缺的是客户端入口
- 现象：服务端 UseQianyiGiftBox 已就位，但双击仍然毫无反应，日志里连 3/14 都没有。
- 真因：12059 的 useType=0、itemDescConfig.type=1，原生 ItemData.canUse 对 useType=0 直接返回 false，
  双击进不了 ItemUseCC.comUse，请求根本没发出（服务端改一万遍也没用）。
  这与之前盘古神魂令(10280)、职业天赋丹(300222)等展示箱完全同一类问题。
- 修复：WebRoot/client-adapter.js 的 localPreviewGifts 集合加入 12059，
  由适配层把 canUse 放行并在 comUse 里走 sendLocalUse → iBag.sendUseItemByUid(handle,1,role,bagType)，
  再由服务端 UseQianyiGiftBox 按 QianyiGiftBoxPool 权重开箱。
  client-adapter.js 在 boot.js 里带 ?v=Date.now() 加载，无需手动清缓存，也不用重启服务端。

## 五行地狱默认页签落到金行地狱——按原服口径修客户端门槛判定
- 真因：client-adapter.js 里“本地已放行场景一律算条件通过”的兜底，把 200101~200510 五十层全判成已开启。
  面板默认页签取列表里最后一个已开启分组，FiveElementsFbBaseConfig.fiveEleId=[149,150,151,152,153]，
  于是默认落到 153 金行地狱，而不是 149 水行地狱。
- 原服口径：ScenesConfig[2001xx..2005xx].cond 是 type27 的五行之力下限（801庚金/802青木/803癸水/804离火/805厚土），
  逐族逐层抬高（庚金一层金之力157500）。本服没有五行之力成长，无法直接套数值。
- 改法：getPassCondIndex 对 200101~200510 不再走“已放行即通过”，改按服务端 WuxingHellHelper 的同一口径：
  穿戴五行装备 227~238 件数 ≥ 该层要求件数（order<=1→0件，之后 ceil(order*8/50)，上限8件）。
  角色6「逍遥」目前 0 件，只有葵水一层(order=1,0件)通过，默认页签回到水行地狱；
  穿着件数够了青木/离火/厚土/庚金会逐层自然开启，与“前往挑战”时服务端的报错口径一致。
- 纯客户端脚本，client-adapter.js 带 ?v=Date.now() 加载，刷新即生效，无需重启服务端。

## 星域特权改投资购买(1930「古路必买」)——不再登录白送五张卡
- 现象：星域特权（星空古路面板五个特权）在登录时就被一次性补发 21293~21297 各 1 张（StarryTrailHelper.EnsurePrivilegeCards，
  键 starry:tequan-grant），等于没买先有。
- 原服口径：五张卡只在开服活动 1930「古路必买」（activityType 8，ActivityType8Config[1930]）里产出，四档结构：
  档1 payId 314(30元)、档2 payId 1003(50元)、档3 payId 310(128元) 真充开通；
  档4 freeInvest 21280、allPayId 363(188元)，是免费档——判据是前三档全买（客户端 freeInvCheckAllNotFreeBuy），
  它的“一键买齐”按钮带 allPayId=363 和 1000*1930+4=1930004。
  每档按活动第 1~5 天逐日领奖（档4只有第1天），五张卡分别在档1~档4的第1天奖励里（21293+21294 / 21295 / 21296 / 21297）。
  原服窗口 74-0:0 ~ 81-0:0（7天）本地不可达，故改按角色个人第 1~7 天开放，长度一致。
- 协议：状态复用 25/7（int id/start/end/1/short type/int len/body），type8 body = int 档数 + 每档 4 个 int
  (index / isBuy / nowDay / isGet 位图)；领奖复用 25/2（int id + short index + short day）；
  购买走原生 27/110 → 3/19 直购链路，param = 1930000+档位，payId 为该档 payId（档4/合集取 allPayId 363）；
  25/39（int 活动号 + int 档位）也接受 1930，转成同一笔直购检查。
- 实现：新增 Game/Starry/StarryInvestmentHelper.cs（Times/Day/Open/Param/PayId/Resolve/ValidatePurchase/Buy/Bought/Claim/WriteState）；
  接线 ActivityHelper（SupportedIds/IsOpen/Times）、ActivityHandler（25/2 与 25/7 分支）、
  RechargePurchaseHelper（Resolve/Validate/Buy）、RechargePurchaseHandler（重传分支与购买后重推）、
  FlyingSwordCommerceHandler（25/39 支持 1930）。
  购买事实键 1930:buy:{index}，领奖事实键 1930:{index}:{day}。
- 同时移除 RoleHelper 里 EnsurePrivilegeCards 的调用与 StarryTrailHandler 里的该方法/键，五张卡不再登录补发。
- 待验收：需在客户端打开「古路必买」买档 → 领第1天 → 背包拿到特权卡双击激活。
## 五行地狱：五行之力真实下发 + 层门槛按原服 + BOSS 本地血量（2026-12-19 21:25）

- 新增 `Game/Map/WuxingPowerHelper.cs`：五行之力（801庚金/802青木/803癸水/804离火/805厚土）按**已穿戴五行装备（部位 227~238）的 ItemConfig.attrs2 说明文字**累加。
  - 全配置扫描确认 801~805 没有任何数值 attrs 投放，唯一出处是五行装备说明：410101「青木之力：10、葵水之力：5」，410150「青木之力：120000、葵水之力：60000」，411108/411208 为五系各 750。
  - 正则 `((?:庚金|青木|葵水|癸水|离火|厚土)之力)：(\\d+)`，脱装即归零；`RoleAttrHelper.BuildPermanentLayers` 把结果并入装备层，面板五系读数与门槛判定同源。
  - 每个角色每进程打一行 `五行之力：角色X 穿戴N件 …` 便于核对。
- `WuxingHellHelper` 重写：`ValidateEntry` 改读 `ScenesConfig[2001xx].cond` 中 type27 的 801~805 下限（葵水一层全零 → 庚金十层 262000），不再用“穿戴件数”近似；`type3 开服30天` 仍不校验。
- `MonsterHelper.SpawnHp` 新增五行地狱分支：模板生命 34.3 万亿~233.9 万亿按层压到 300 万（1~10层）/1000 万（11~30）/3000 万（31~50），与瑶池/腾龙/五域同一口径。
- 客户端 `client-adapter.js`：删除 2001xx 的“穿戴件数”覆写，`getPassCondIndex` 对 200101~200510 一律返回原生结果，默认页签随真实五行之力走。
- 实测（21:23:44 日志）：角色1 穿戴4件 → 庚金755/青木760/癸水755/离火760/厚土765；角色3 1件 → 癸水60/离火30；角色6 3件 → 10/15/15/5/0。

### 追加：五行地狱前几层被锁修复（2026-12-19 21:33）

- 原因1：801~805 只发大于零的元素，没穿厚土的角色没有 805，客户端 `role.getProp(805)` 返回 undefined，`0 >= 0` 判假，type27 整组失败 → 葵水一层都进不去。改为**五个属性恒定下发**（缺装备就发 0）。
- 原因2：每层 cond 是 `[[{type27},{type3 开服30天}]]` 同一组 AND，本服开服 2 天恒不满足。`client-adapter.js` 除了在条件判定期间放宽 openDay，再补一层兜底：原生返回 0 时用 `checkCondByType(27)` 只看五行之力。
- 实测 21:32:32：角色1 755/760/755/760/765、角色3 0/0/60/30/0、角色6 10/15/15/5/0（五个属性齐全）。

### 追加：点「前往挑战」无反应修复（2026-12-19 21:40）

- 现象：葵水三层高亮、按钮可点，点下去既无提示也不传送。服务端日志在 21:33:46~21:34:13 记录十余次
  `请求处理失败 1/68：InvalidOperationException，The requested operation requires an element of type 'Object', but the target element has type 'Array'.；正文 A5 0D 03 00 …(200101) / A7 0D 03 00 …(200103)`，
  即请求已到服务端、`instance=scene=200101/200103`、`condition=1`，在门槛读取阶段整包失败，客户端因此静默。
- 根因：`ScenesConfig[2001xx].cond` 的真实结构是**条件组数组** `[[{type27,…},{type3,value:30}]]`。
  `WuxingHellHelper.Thresholds` 之前直接对 `cond` 的元素取 `TryGetProperty("type")`，取到的元素是数组 → 抛 Object/Array 类型异常。
- 改法：先按组展开（`Array` 组则再展开组内条件，兼容直接是条件的写法），再筛 type27 汇总 801~805 下限；
  另加一行诊断日志 `五行地狱入口校验：角色X 场景Y「层名」需求 801≥n/… 当前 … 通过|拒绝：…`。
- 自查（离线按同一展开逻辑读配置）：200101/200103 门槛 801~805 全 0；200104 = 801≥25、803≥15、805≥15；200510 = 262000/237000/199500/199500/199500，与层级设计一致。
- 编译 0 错误，重启 pid 33960，21:39:13 服务已启动并监听 18082。

### 追加：混沌之地接入（五行·圣魂石/混沌石的唯一产出）（2026-12-19 22:00）

- 定位：`ItemConfig[10010] 五行·圣魂石`（获取途径 `GainItemConfig[554]`「五行地狱」）、`10011 五行·混沌石`，
  在 `MonstersConfig` 里只出现在 **35 只混沌鬼王**的 award 中：`350601~350605/350701~350705/350801~350805/350901~350905/351001~351005/351101~351105/351201~351205`
  （庚金/青木/癸水/离火/厚土/太阴/极阳七境各五层）。五行地狱 `200101~200510` 的 `3501xx~3505xx` 鬼王 award 里没有 10010，所以那里刷不到。
- 这套图是 `201101~201705`（`InstanceConfig` cross=1），入口是 `CommonNpcConfig[205..211]` 的「混沌之地★某境」，
  `BossReminderBaseConfig.fIds` 已列出 205~211，BOSS 面板可见；摆怪依据 `CommonNpcFbConfig[205..211][层].bossId`。
- 服务端改动：
  - 新增 `Game/Map/ChaosLandHelper.cs`：`IsMap(201101~201705)`、`BossId`（房间配置取）、`Thresholds`（cond 组展开后取 type27）、`ValidateEntry`、`BossHpCap`（5000 万 / 1 亿 / 2 亿）。
  - `Data/GameConfig.Monsters.cs` 新增 `AddChaosLandSeeds()`：每层出生点正前方 8 格摆 1 只混沌鬼王，按 `reliveWait` 复活，启动打「混沌之地：35 层各摆 1 只混沌鬼王」。
  - `MapEntryHelper.ValidateEntry` 增加混沌之地分支；`MonsterHelper.SpawnHp` 增加混沌之地血量封顶。
  - 掉落：非装备物品过去一律落 `otherRare`(1bps)，圣魂石品质 5 会被压成“永远不掉”。`Data/local-combat-rules.json` 新增
    `families.material = 10000/10000` 与 `materialDropItems: [10010,10011]`，`DropRuleHelper.Classify/Chance` 命中后按必掉处理（与原服 award 每只必给一致）。
  - 客户端 `client-adapter.js`：`getPassCondIndex` 的 openDay 放宽 + `checkCondByType(27)` 兜底范围从 200101~200510 扩到 201101~201705（原表这两套都并列「开服100天/30天」）。
- 门槛现状（原表）：1~2 层只有 type3 开服天数（已按本服口径跳过）；3 层起要 `103/106/107`（对炽炎法师增伤、受寒冰法师减伤、对亡灵术士增伤）与 `485/486`（太阴/极阳之力），
  这几项在本服没有产出源（`4113xx~4117xx` 五行法器在解包配置里缺失），因此**目前可刷的是七境的 1、2 层**。
- 实测：编译 0 错误，重启 pid 36704，21:56:18 日志「混沌之地：35 层各摆 1 只混沌鬼王（掉落五行·圣魂石/混沌石）」，21:56:25 服务已启动监听 18082。

## 五行地狱面板挂载混沌之地七境（2026-12-19）

- 现象：玩家在「首领」面板找不到「混沌之地★庚金境」，服务端已摆怪却无法进入。
- 原因：CommonNpcConfig[205~211] 只出现在 BossReminderBaseConfig.fIds，该列表由 FiveElementBossRevivePanel（BOSS复活提醒）渲染；五行地狱窗口 FiveElementFbSelectPanel 的族切换只读 FiveElementsFbBaseConfig.fiveEleId=[149,150,151,152,153]，因此界面上没有任何混沌之地入口。
- 改动：WebRoot/client-adapter.js 末尾新增补丁（150999B→151210B）：
  1. fiveEleId 追加 205~211，fiveUIBg 沿用庚金地狱背景，fiveEleEnter/fiveEleBack 按位置补齐，族切换可从庚金地狱继续右翻到混沌七境。
  2. 包装 FiveElementFbSelectPanel.selectBest：默认落点仍限制在五族内，避免追加后默认跳到极阳境。
  3. 包装 update：混沌页隐藏没有对应文字的「前往XX地狱」提示图。
- 进入仍由服务端校验：MapEntryHelper → ChaosLandHelper.ValidateEntry（type3 开服天数不校验，type27 属性照原表）。
- 未改服务端，无需重启；客户端 Ctrl+F5 刷新即可。

## 火龙一条链（达标172 → 任务81 → 宝库85，2026-12-19）

原服三段都是绝对排期：172 火龙达标 D0~D2、81 火龙任务为跨周周期、85 火龙宝库 D4~D9，
按本地节奏第 2 天起永远不会出现，所以只把“窗口”换成本地口径（角色个人开服 1~6 天），
内容/奖励/价格/限购一律照 ActivityType7Config、ActivityType43Config 原表，没有另造数值。

- 新增 `Game/Activity/FireDragonChainHelper.cs`：
  - `Open/Times` 本地窗口；`Refresh` 写真实进度；`OnKill` 累计盘古击杀；`WriteBankState` / `ExchangeBank`。
  - 172 的 type210 = 火龙之心等级，本地取 `AscensionHelper.TotalLevel`（境界等级，主线 265 的成长等级 + 计数器）。
  - 81 的 type237 = 累计登录天数（取个人开服天数）、type361 = 盘古地图真实击杀（场景 39041~39101 / 39401~39445）。
    357 剑神密藏抽奖、353 购买礼包、238 完成全部任务在本服没有对应系统，保持 0，不伪造。
- `ActivityHelper`：`SupportedIds` 加 172/81/85；`IsOpen`/`Times` 走 `FireDragonChainHelper`；
  `Refresh` 首行调 `FireDragonChainHelper.Refresh`；`OnEvent` 加 `OnKill`。
- `ActivityHandler`：
  - C25/7 type7 分支的 id 白名单加 172/81（与 62/63/64/65/1221 同编码）。
  - C25/7 新增 85 分支 → type43 正文：`Int(格子数)` + 每格 `Int(index),Int(剩余限购)`。
  - C25/2 新增 85 兑换：正文 8 字节（int id + short 格子 + short 数量），
    校验限购 → `RewardHelper.Consume(360102 龙焰币)` → 发奖 → 计数器 `fire-dragon-bank:{index}`，
    回执 `Byte(1),Int(85),Short(index),Int(剩余)`。
- `WebRoot/client-adapter.js`：把 ActivityConfig[172/81/85] 的 timeType/startTime/endTime
  改成 0 / “0-0:0” / “30-0:0”，否则客户端自己判“未开始/已结束”不显示页签。

**自测口径（待实机）**：火龙页签应出现「火龙达标/火龙任务/火龙宝库」三项；
达标进度 = 当前境界等级对照 10/13/16/19/22/25/28；
任务前四档随登录天数推进，5~9 档在盘古地图真实刷怪累加，领奖直接进 360102；
宝库 12 格显示剩余次数，兑换成功扣龙焰币、剩余次数-1。

**已知缺口（如实记录）**：81 期一周期最多只发 650 龙焰币（1~9 档 20+40+60+80+30+60+90+120+150），
而 85 期最低 500、最高 5888，仅靠一期任务只够买 500 的两格；10~17 档依赖的抽奖/礼包/任务链未接入，
若要提高产出必须另开口径（例如放开多期任务），不能改原表价格。
---

## 火龙任务 10~17 档依赖系统（2026-12-19 晚）

原缺口：81 期第 10~15 档（剑神密藏抽奖 100/200/500/1000/2000/4888 次）、第 16 档（购买其中3个礼包）、
第 17 档（完成全部16档）此前恒为 0，因为三个数据源都没接。

**取证结论**
- 第 10~15 档 type357 就是「剑神密藏」抽奖次数，本服即已有的天命赐福（DivineBlessing，sys80）：
  `DivineBlessingHelper` 已实现 80/154 抽奖、155 累计领奖、156 积分兑换、173/174/181 设置，
  累计次数存在 `role.Game.Counters["stronger:divine:total"]`。本轮补注册 80/153（面板信息请求，空包→回 153 全量）。
- 第 16 档 type353 param [82001..82004] 就是「火龙任务礼包 82」四档（82001 = 82×1000+1）：
  `ActivityType2Config[82]` 第 1 档 payId 313 充值档（奖励 龙焰币388 + 270326 + 剑神密钥10572×188），
  第 2~4 档金币 188万/288万/488万（奖励 320801/206001/202000×328 + 10572 + 10081），每档终身限购 1 次。
  充值档的真实奖励原本就由 `RechargePullGiftHelper.Grant` 按 param 回查 ActivityType2Config 发放。
- 第 17 档 type238 param [81001..81016] = 81×1000+1..16，即本活动第 1~16 档，进度 = 已领取档数。

**改动**
1. 新增 `Game/Activity/FireDragonPackHelper.cs`：82 四档状态（type2 编码：档数 short + 每档 7 Int + 末尾 2 Int）、
   金币档购买（扣 cost 发 rewards、终身限购写在 `fire-dragon-pack:{index}:total`）、
   充值档购买事实回写与重复购买校验、`BoughtCount` 供 81 第 16 档读。
2. `FireDragonChainHelper`：新增 `PackId=82` 并纳入 `IsSupported`（82 与 172/81/85 共用本地开服 1~6 天窗口与 602 系统判定）；
   `Refresh` 增加 type357（剑神密藏累计抽奖）、type353（已买礼包档数）、type238（前16档已领数）。
3. `ActivityHelper`：`SupportedIds` 加 82；`ClaimTarget` 白名单补 172/81（此前 81 领奖会被判「开服目标不存在」）。
4. `ActivityHandler`：C25/7 增加 82 的 type2 状态分支；C25/2 增加 82 购买分支（int 活动号 + short 档位，
   回执 Byte(1)+Int(id)+WriteChange）；打开 81 页签时先按真实计数提交一次 Refresh。
5. `RechargePurchaseHelper` / `RechargePullGiftHelper`：82001 充值档接入重复购买校验与购买事实回写。
6. `client-adapter.js` 第五段补丁的本地排期 IDS 加 82（否则客户端按 4-0:0~5-7 判未开始，页签不显示）。

**实测（角色6「逍遥」，无客户端造假数据）**
改前 81 只有 1~9 档有值（1/2/2/2/0…）；重启后进游戏请求 81 页签，服务端按真实计数结算并落库：
`81:10=100 81:11=200 81:12=500 81:13=1000 81:14=2000 81:15=2000`（剑神密藏累计 2000 次封顶），
`81:16=0`（尚未买礼包）、`81:17=0`（尚未领前 16 档）。18082 监听 pid 22124，编译 0 错误。

**仍受原表限制**：第 16 档要求买 3 档礼包，三档金币消耗合计约 964 万；第 17 档要前 16 档全领，
即龙焰币产出被 4888 档卡在剑神密藏抽奖 4888 次之后。这些是原服门槛，未改价。

---

## type43 同面板的另外五座宝库（2026-12-19 夜）

85 火龙宝库之外，原表还有 5 座「宝库」用完全相同的 type43 面板与协议（同一套 OSATarget43Panel /
ActivityType43Data），但排期都在开服 30 天以后（timeType 1 的 2025~2026 绝对日期，或 timeType 5 的 35 天起），
本地不可达。现在按火龙口径一并开放，各取首期：

| 活动 | 名称 | 货币 | 格数 |
|---|---|---|---|
| 572 | 八荒宝库 | 360109 至尊龍金 | 24 |
| 862 | 龙墟宝库 | 360112 炽黯之契 | 18 |
| 1803 | 武神宝库 | 100027 | 27 |
| 1991 | 庆典宝库 | 360902 | 23 |
| 2079 | 瞬灭宝库 | 360920 | 25 |

（其余 type43 都是这批宝库的后续期次；50 秘宝兑换、2020 时光甄选、2609 助威商店、2944 庆典宝库Skin9
使用不同 pageSkin 与条件结构，本轮未开。）

**改动**
1. `FireDragonChainHelper` 增加 `OtherBankIds = [572,862,1803,1991,2079]`，`IsBank`/`IsSupported` 一并识别；
   `WriteBankState` / `ExchangeBank` 改为按传入活动号读 ActivityType43Config 并校验，删掉 85 硬编码。
2. 限购计数键改为 `type43-bank:{活动号}:{格子}`，五座宝库互不占用次数（改前是 `fire-dragon-bank:{格子}`，
   角色存档里尚无该键，无迁移成本）。
3. `ActivityHelper.SupportedIds` 加这 5 个活动号（活动页签列表即由此生成）；
   `client-adapter.js` 第五段本地排期 IDS 追加 572/862/1803/1991/2079，避免客户端按原排期判「未开始」。

**验证**：编译 0 错误；18082 监听 pid 32828（新程序集）。五张表的 costInfo/goods/limit 结构与 85 一致
（limit.type 全为 1 期限购），因此状态与兑换走同一实现；各宝库仍需要自己的货币（八荒须至尊龍金等），
本服这些货币的来源活动尚未全接，属于「面板可开、货币待产」，与火龙宝库初期状态相同。

### 补：2020 时光甄选 / 2609 助威商店 / 2944 庆典宝库(Skin9)（2026-12-19 夜）

这三座与前面五座不同 pageSkin，且整表挂 `showC` 条件，但面板类与协议仍是同一套 type43
（OSATarget43Panel / ActivityType43Data），因此并入 `OtherBankIds` 一起走 `WriteBankState`/`ExchangeBank`。

| 活动 | 名称 | 货币 | 格数 | limit.type | showC 条件 |
|---|---|---|---|---|---|
| 2020 | 时光甄选 | 100028 | 38 | 1 期期 | 全表 `{type:3}` 开服 40/47/51 天 |
| 2609 | 助威商店 | 360922 | 17 | 1 期期 | `{type:3}` 开服 1 天 / 15 天 |
| 2944 | 庆典宝库 | 360926 | 10 | 2 每日 + 1 期期 | `{type:3}` 开服 8 天 |

**为这三张表补的两处实现**
1. `limit.type == 2` 是每日限购（与 50 号秘宝兑换一致，1 才是期期限购）：计数键加日期标记
   `type43-bank:day:{活动号}`，跨日读作零，兑换时回写当天日期。
2. 2944 首格 `costInfo` 的 `count` 是 0（原表免费格）：结算前过滤 Count<=0 的消耗项，不再按零数量扣费。

其余不变：条件仍按 `GameplayConditionHelper` 的 type3=全服开服天数判定（不绕过原服门槛）。

**当前本地开服天数**：config.ini 的 `Server:OpenTime=2026-11-24`，今天 2026-12-19 → 第 26 天。
因此 2609（1/15 天）与 2944（8 天）可直接兑换；2020 的 38 格全部要求 40/47/51 天，面板会显示条件未满足。
要立刻可玩只能改 OpenTime 或放宽该条件，未擅自处理，等确认。

**验证**：编译 0 错误；18082 监听 pid 20744（新程序集）。

## 2026-12-19 补：type43 宝库「货架全空」成因与全服开服天数口径

**现象**：2020 拾光赴春·限时兑换、2944 周年狂欢·福利商店 面板能开、右侧货架两层全空。
**根因**：`OSATarget43Panel.getCanShowGoods` 逐格要求 `!showC || 0 !== iFnc.getPassCondIndex(showC)`；
`showC` 的 type3 走 `MapEnterCondData.checkCond` → `GameServer.checkOpenDayAddOne`，读的是
**个人**开服日（本服 0/23 第 1 个 int 被适配成角色 CreatedAt 派生，角色6 = 第 2 天），
而 2944 每格要求第 8 天、2020 每格要求 40/47/51/57/73/76 天 → 全部被过滤。
服务端 `WriteBankState` 照发全部格子、`ExchangeBank` 用 `GameplayConditionHelper`（type3=全服开服天数）判定，
于是出现「服务端认为可换、客户端不显示」。

**口径统一（本次改动）**：
1. `/api/client-settings` 增加 `serverOpenDay`（= `GameConfig.ServerOpenDay`），`boot.js` 写入 `window.localServerOpenDay`。
2. 适配层 `MapEnterCondData.checkCond`：type3 除五行地狱/混沌之地（保持原放宽逻辑）外，
   一律按 `localServerOpenDay >= value` 判定，与 `GameplayConditionHelper` 完全同口径。
3. `FireDragonChainHelper.ServerDayBanks=[2020,2609,2944]`：这三座整表带 showC，个人第1~6天窗口
   与第8/40天条件互斥（个人窗口永远到不了），改按**全服**开服天数开放，窗口 第1~90天；
   `Times` 同步用 `config.ServerOpenTime` 零点起算，倒计时不再在第 7 天消失。
   其余六座（85/572/862/1803/1991/2079）仍用个人第 1~6 天不变。

**实测（serverDay=26）**：`/api/client-settings` 返回 `serverOpenDay=26`；
按表统计可见格数 85=12、572=24、862=18、1803=27、1991=23、2079=25、2609=17/17、2944=10/10、
2020=0/38（第 40 天 2027-01-02 起分批 47=01-09、51=01-13、57=01-19、73=02-04、76=02-07）。
**验证**：编译 0 错误；18082 监听 pid 16616。

**附带修**：`restart_server.ps1` 原来只 Start-Process、不杀旧实例，旧进程继续占 18082 时脚本会误报
「listening pid=旧pid」（本轮出现过 20744 与新进程并存）。现改为先按端口 Stop-Process 再启动。

## useType48 流光宝箱 271906「使用无效」成因与开箱口径

**现象**：`271906 流光宝箱`（uid 25192197，bag=1，品质6，周年累充产物 gainId 2659/活动 2951、2952）
在背包「快捷使用」点「使用」后无反应、道具不扣、无奖励窗。客户端链路已确认正常：
`ItemUseCC.dealUseType` 没有 48 的专用分支 → `dealUseNum`（isSingleUse=2）→ `3/14 sendUseItemByUid` 真发包。

**服务端实录**：`Log_20261219.txt` 23:38:36 `请求被拒绝 3/14：翻翻乐宝箱配置无效。`
即 `ItemUseHelper.ResolveEffect` → `Register(48, UseSpecialBox)` → 271906 既不是 274601 随机宝石、
不是 100011 龙族宝箱、不是 219000/219007 不朽装备箱，直接落到
`FlippingFunHelper.BoxRewards(config, entry, count)`；该方法只认 `id=12060 && useArg=53`，其余一律抛错。

**配置取证**：`ItemConfig[271906]` = useType 48 / useArg 60 / descIndex 114（`ItemDescConfig[114].type=8`）/
isSingleUse 2 / overlayCount 9999 / `gainIds [{2659},{1}]` / 无 useType 之外的跳转与权重。
- 全服 1365 张表里没有任何一行以 `useArg=60` 为键（只有 ItemConfig 自身出现 4 次该字段）；
- `BilndBoxBaseConfig` 只收 500000 起（对应钻石/大师/传奇盲盒），`ItemAdventureBoxConfig`、
  `FirecrackerBoxBaseConfig`、`FlippingFunBaseConfig` 均无此箱；
- 引用 `271906` 的表只有 ActivityType39/43、ActivityType7、InstanceConfig、ItemShowConfig、
  SecretAreaFloorConfig（都是产出/展示，不含抽取权重）。

**改动**（`Game/Item/ItemUseHelper.Registry.cs`）：`UseSpecialBox` 在翻翻乐兜底之前加
`PreviewRollBoxIds=[271906]` 分支，用 `ItemGiftHelper.TryResolvePreview`（要求候选≥2、互不重复）
把 `awardPreview` 十一项建成等概率规则，`ItemGiftHelper.Roll(rule, count)` 逐份各掷一次：
绑定黄金 270092×88/38/18/8、2026元灵符红包 271327×1、炽热龙晶 360926×10/8/5、
灵符 33×168888/88888/66666。清单不完整时抛「流光宝箱的奖励清单不完整：…物品已保留」而不是静默吞箱。
口径与同文件其余「预览箱」（UsePreviewGift：2010751/2090119/2090120/12059 等）一致。

**待办同类**：同为 useType48、只有 awardPreview、无任何权重表的还有 271901 点球大战优胜箱（useArg51）、
271902 点球大战参与箱（52）、451068~451072 天道龙魂殿宝箱 1~5 阶（54~58）——目前点开同样是
「翻翻乐宝箱配置无效」，需要逐个核对说明文后再决定是否加入 `PreviewRollBoxIds`。

## 火龙达标 172「火龙之心达到 N 级」恒 0/N 成因与数据源修正（2026-12-20）

**现象**：172 七档（10/13/16/19/22/25/28 级）全部显示 `0/N` + 灰「未完成」，
而角色 6 的火龙之心面板已是 37 阶。

**成因**：`FireDragonChainHelper.Refresh` 把 type210 的进度写成
`AscensionHelper.TotalLevel`（飞升等级 = 主线成长 265 的 `level-system:265:1` + `ascension:extra-level`）。
角色 6 这两个值都是 0，所以七档恒 0；火龙之心根本不是飞升，套错了数据源。

**火龙之心的真实载体**：装备合成 34 族（`ComposeConfig[34]` name 侧 `secTab/firstTab=火龙之心`，
客户端面板 `EquipComposeType_Hlzx`，`lbLv.text = ItemRank`）。
`ItemComposeCostConfig[34][1]` 共 66 阶，第 N 阶产物就是下一阶本体（1 阶 200001 … 37 阶 200034 … 66 阶），
配方 index 与该物品 `ItemConfig.itemRank` 完全一致。

**取证（角色 6 存档）**：`Items` 里只有一件火龙之心 —— `200034`（火龙之心々37 阶，itemRank 37，
EquipSlot 10 已穿戴，bag 1），`Counters` 里 `compound:34:1:19..37:count=1` 与之一致。
故面板显示 37，七档理应全达标。

**改动**（`Game/Activity/FireDragonChainHelper.cs`）：新增 `HeartLevel(role, config)`
把 `ItemComposeCostConfig[34][1]` 的 `giveItem.id → index` 建成映射，遍历 `role.Game.Items`
取命中物品的最大 index；`Refresh` 的 type210 分支改用它（仍按 `Math.Min(target, level)` 截断）。
没合出过任何一件时返回 0，不伪造进度。

**生效口径**：编译 0 错误，已重启（18082，pid 15268）。服务端进度在登录/活动刷新时重写，
角色 6 重新进游戏（F5 重连）后七档应变为 10/13/16/19/22/25/28，按钮转「领取」；
领奖仍走 `ActivityHelper.ClaimTarget`（`Progress >= target` 才允许，已领写 `Claimed`）。

**验证**：编译 0 错误；18082 监听 pid 14528。F5 后点「使用」应弹出奖励窗并扣掉 1 个箱子。


## 2026-12-20 瑶池圣地「已获得」重启后消失 / 修罗战域小地图BOSS时有时无
- 现象一：「瑶池圣地」面板三只BOSS卡片上绿色「已获得」，服务端重启后整块消失；现象二：修罗战域小地图上的BOSS图标与复活倒计时，人在图里能看到，回城开面板或换人看就没了。
- 真因一（「已获得」不在1/93里）：`RuneLandCom.setData` 里 `this.gotImg.visible = getSys("RuneLandCC").hadGotBelongAward(bossId)`，而 `hadGotBelongAward` 只读客户端 `remindMap2`；`remindMap2` 由 `checkNoBossReliveRemind` 按「背包里还有该BOSS的 belongAwardsShow 本职业那一本火龙铭纹」推导，再经 `iSetting.setDataByKey(ClientDataKey.RuneLandBossReliveRemind2=324)` 用 **0/61 `clientData_324`** 存回服务端。本服 `StrongerClientDataHandler` 只持久化 `clientData_333`，其余键直接丢弃，于是重启/重登后 map 为空；铭纹又是可消耗材料（实测角色1只剩 1 件 10020701），推导也补不回来，三个标记一起消失。
- 修复一：新增 `Game/Fairyland/RuneLandRemindHandler.cs`（`partial NetworkEngine`）：`MarkRuneLandGot` 在瑶池归属奖励入包时把 `runeLandGot:<bossId>` 写进 `role.Game.Claims`（角色持久事实）；0/61 收到 `clientData_324` 时解析 `{"<bossId>":true}`（只认 `BossPlazeConfig[6]` 里真实存在的 bossId）并入同一事实；登录与 0/71 查询时用 `SendRuneLandRemindAsync` 按原协议补发一次 `clientData_324`（`RoleHelper` 的 0/61 结束空包之前）。`CombatAttackHandler` 瑶池归属奖励分支同步 `MarkRuneLandGot`。
- 真因二（修罗战域白名单条件写错）：上一轮加的 `AutoPlayBossHandler.IsShuraBattleMap(instance, scene)` 写成 `instance == scene && 261401~261404`，但修罗战域是 **261404/36704**（场景 = 36100 偏移，与瑶池圣地同规则），副本号永远不等于场景号，白名单恒不命中。人在图里时 `ownerActorId != 0` 走实体分支，能看到怪；在城里开面板 `ownerActorId == 0` 就按 `isPublic/cross` 判成跨服目录回 0 条，表现正好是“有时有有时没有”。
- 修复二：`IsShuraBattleMap` 改为 `instance is >= 261401 and <= 261404 && scene == instance - 261401 + 36701`。
- 生效口径：编译 0 错误，已重启（18082，pid 32464）。已丢的三个旧标记服务端没有历史记录，无法回填；从本版起再击杀一次即永久记住。

## 2026-12-20 小地图BOSS图标与复活时间“时有时无”（焚烬魔殿/紫霄初径/风沙荒原等）
- 现象：焚烬魔殿111005、紫霄初径112001、风沙荒原113001（以及修罗战域等）小地图上的首领图标与「XX秒后复活」有时在、有时整块消失。
- 真因：1/93 有两条来源 —— 进图/首领状态变化时服务端主动推送完整快照（`CombatHandler.SceneBossStatePacket`），以及客户端打开小地图/切图时的查询（`UserFb.sendBossReliveData` → `AutoPlayBossHandler.QueryAutoPlayBossesAsync`）。查询分支原先把 `isPublic!=1 || cross!=0` 一律判成“跨服/私有目录”回 0 条，而这三张图是 `isPublic=1, cross=1`；`OpenAllInstances` 下它们各自已按 `InstanceConfig.minMapShowIds` 补了 10 只 `local-highland-seed`（坐标、60 秒复活齐备），进图推送能把图标画出来，随后查询回来的空包又把同 fb/scene 的缓存覆盖成空（`boss-map-adapter` 以完整快照为准），于是表现成时有时无。
- 修复：`AutoPlayBossHandler.QueryAutoPlayBossesAsync` 的空包条件去掉 `cross!=0`，只保留私有图判定 `isPublic!=1`（以及既有的西游/封神、圣体遗迹、瑶池圣地、修罗战域白名单）。公共图无论原服是否跨服，都按本服实体与本地种子回真实坐标/血量/复生时刻；未铺怪的公共图仍回 0 条，与之前一致。
- 生效口径：编译 0 错误，已重启（18082，pid 33584）。同一版本还包含「瑶池圣地已获得」持久化（见上一节）。

## 2026-12-20 屠龙战场打上古神龙「最后约5%血卡住」（场景门自我死锁）
- 现象：角色「逍遥人生」进 187001/26001 打 39301 ★上古神龙※无相应龙★，血量表停在最后约 5% 再也不动，技能/移动全部无响应，F5 重连回来照样打不动。
- 真因（自我死锁）：攻击结算 `CombatAttackHandler.SettleMonsterDamageAsync` 全程持有该场景的 `CombatGate(187001, 26001, 0)`，而击杀分支在同一个门里又调 `SlayDragonHolyHandler.SendSlayDragonHolyStateAsync`，该函数自己也要 `CombatGate(187001, 26001, 0).WaitAsync()`；`SemaphoreSlim(1,1)` 不可重入，于是请求永久挂起——账号门与场景门一起被占死，后续攻击包全部排队，客户端拿不到死亡广播(0/10)，血量表就冻结在最后一次收到的值（约 5%）。
- 证据：`Log_20261220.txt` 22:31:06「★上古神龙※无相应龙★ 血量到 50%，幸运ROLL点奖励发给 逍遥人生」之后再无任何「逍遥人生」/角色1 记录（`时钟回调持门` 最后一条角色1 是 22:30:05），22:33 起只有断线重连 `OperationCanceledException`；50% 幸运ROLL 之所以正常，是因为 `SlayDragonHalfRollAsync` 不取门。
- 修复：`SendSlayDragonHolyStateAsync(session, bool sceneGateHeld = false)` 增加“调用方已持门”开关；`CombatAttackHandler` 在自己就处于 187001/26001 场景门内时传 `sceneGateHeld: true`，跳过重复取门。另给未持门路径加 3 秒取门超时，超时只跳过本次 133/76 推包并留日志，绝不再把账号门一起锁死。
- 生效口径：编译 0 错误，已重启（18082，pid 21036）。五格面板刷新仍在击杀当包内完成，不会再卡。

## 2026-12-20 屠龙战场「异常：Cannot read properties of undefined (reading 'config')」
- 现象：进 187001/26001 打神龙（现在能打死了），页面弹「异常」，出错函数 `t.createKfAtkDefData`，位置 2 行 9833119 列。
- 真因（客户端归属分支串台）：`BelongDataFactory.createDynamicData` 的判断顺序是 `isFXBossFb → isShenlongjindiFb → KfAtkDefCC.isWastelandBelong()`，命中荒原归属才走 `createKfAtkDefData(bossId)`；而 `isWastelandBelong()` 只判 `GameMap.fbType == FbType.KfSpy(108)` + 身边有「归属守卫」+ 已有选中目标。屠龙战场 187001、诸天战场 187000 在客户端配置里**正是 type=108**（与风沙荒原同容器），于是被当成荒原归属：`createKfAtkDefData(39301)` 拿龙号去查 `CrossDigDropRewardConfig`（只有 610001/610010 两条荒原档），`getBossConfig` 返回 undefined，`.config` 立刻抛未捕获异常。导航栏同样因此错选 `CommonBelongView`，而不是原生 `NavSlayDragonHoly`。
- 修复（新增前端适配 `WebRoot/slay-dragon-ui-adapter.js`，boot.js 在 `egret.runEgret` 前加载）：
  1. 重写 `KfAtkDefCC.prototype.isWastelandBelong`：当前 `GameMap.fubenID` 属于 {187000,187001} 时直接返回 false，让导航与归属组件落到原生 `isKFSlayDragonHoly()` 的屠龙圣皇界面；
  2. 兜底重写 `BelongDataFactory.createKfAtkDefData`：`KFDigTreasureCC.getBossConfig(bossId)` 取不到配置时返回 undefined（与原生其它副本 default 分支一致），任何地图都不会再把未捕获异常弹成「异常」框。
  - `WebServiceEngine` 的 `/local/{file}` 白名单补 `slay-dragon-ui-adapter.js`（该路由只放行固定文件名，不补即 404）。
- 生效口径：编译 0 错误，已重启（18082，pid 35400），`/local/slay-dragon-ui-adapter.js` 返回 200。客户端需 `Ctrl+Shift+R` 强刷后重进屠龙战场：导航/归属显示屠龙圣皇五格，不再弹异常。
- 补记：适配首版 `inDragonField` 里把局部变量误写成 `fubenID`（声明是小写 d 的 `fubenId`），页面立刻弹 `Uncaught ReferenceError: fubenID is not defined`（出错函数 inDragonField）。已改为读 `global.GameMap.fubenID` 并统一用同一变量名；静态文件热替换，无需重启（`node --check` 通过，`/local/slay-dragon-ui-adapter.js` 现 2471 字节）。

## 2026-12-20 神龙大陆主线试炼七图：小地图无BOSS、图里怪数量不对（31350~31356）
- 现象：人皇古城31353、修罗战界31352、阴阳禁地31351、神龙天渊31350、万灵兽域31354、九幽地狱31355、神龙宫殿31356 七张小地图里既没有BOSS图标也没有复活倒计时；同时每张图里只有两只怪，整张图空旷。
- 定位一（这七图是同一套玩法）：`LandMainlineMapEnterConfig` 序1~7 的 `fbId` 正是 31350~31356（神龙大陆主线试炼，cond「完成开创纪元」），`ScenesConfig` 场景同号；`InstanceConfig[31350~31355]` = `type=31, personalFb=1, isPublic=0`，`31356` = `type=0, isPublic=0`，每张只有 `minMapShowIds` 两个首领模板（31350 267053/267054、31351 267056/267057、31352 267059/267060、31353 267062/267063、31354 267065/267066、31355 270001/270002、31356 271001/271002）。
- 真因一（1/93 回空包）：`SceneOwnerActorId` 对这七图返回 0（`MainlandSupportHelper.IsTrialMap` 只覆盖 26300~26308 的九重天劫），于是 `QueryAutoPlayBossesAsync` 里 `ownerActorId==0 && isPublic!=1 && 不在白名单` 命中，客户端打开小地图/切图查 1/93 一律收到 0 条，把进图推送画好的图标覆盖成空。与焚烬魔殿、修罗战域是同一个坑，只是这次是 `isPublic=0` 的私有图。
- 真因二（怪数量）：`MonstersConfig` 里这七图每张都是「双首领 + 一只同族普通怪」紧邻编号（267053/267054 → 267055「天渊弓手」、267056/267057 → 267058「阴妖阳怪」、267059/267060 → 267061「持斧骸骨」、267062/267063 → 267064「古城刀兵」、267065/267066 → 267067「暮森恶狼」、270001/270002 → 270003「异种狱卒」、271001/271002 → 271003「双尾麒麟」/271004「侍龙虎精」/271005「四趾蛟龙」）；这些 `type=0, lv9999` 模板在 `monster-spawns.json`/`monster-coverage-report.json` 里从来没有任何候选行或观测行（原服由主线玩法服务在这些图刷），本服不补种就只剩 `AddMinMapSeed` 按 `minMapShowIds` 每模板一只的两只首领。
- 修复一（小地图）：`AutoPlayBossHandler.QueryAutoPlayBossesAsync` 白名单新增 `IsMainlandTrialMap(instance, scene)` = `instance == scene && 31350~31356`，回包带真实坐标、血量百分比与绝对复生秒，小地图按 `minMapShowIds` 画两只首领并走原生倒计时。
- 修复二（数量）：`GameConfig.Monsters.cs` 新增 `AddMainlandTrialSeeds()`（在 `AddSingleMinMapSeed(36401, 4)` 之后调用），按 `MainlandTrialMinions` 表用 `AddRealmDensitySeed` 每类普通怪铺 8 份、15 秒重生（神龙宫殿三类共 24 只），首领仍每模板 1 只。
- 生效口径：编译 0 错误，已重启（18082，pid 17580）。启动日志 `神龙大陆试炼小怪补种` 七张图各 +8 只（31356 +24），`本地密度补种` 铺开范围分别为 31350 x58~116/y11~117、31351 x10~91/y6~101、31352 x21~80/y8~148、31353 x15~89/y5~133、31354 x15~71/y14~97、31355 x51~71/y24~79、31356 x21~85/y17~92。实机口径：进图小地图出现两只首领图标与「XX秒后复活」，图内为 2 首领 + 8 小怪（神龙宫殿 2 + 24）。
## 十八大陆（神龙大陆）每次进图都要加载动画、加载不出来就进不去

现象：点第18大陆（或主线NPC传送到神龙大陆）时每次都要等一段加载表现（黑屏/加载动画），有时候等到最后也进不到图里，角色仍停在原地图；服务端日志只有「客户端预检：适配诊断 sendEnterFb 50020/7020」，后面的「神龙进图任务 … 当前实例=」始终不变，说明 1/68 没落地或落地后又被改写。

取证：
- 十八大陆 = ScenesConfig 7019/7020/7021（名「神龙大陆(十八大陆)」），mapfilename 分别 map20068 / map10326 / map20068；InstanceConfig 50019/7020 组合里 50021 无配置，实际进图是 50019/7019 与 50020/7020。
- 客户端 `UserFb.sendEnterFb` 内部还会走 `Transmit.transmitJudge(target)`：目标命中 NpcTransmitConfig[1]（主线 NPC 大陆传送链）且 `index > mainTransmitIndex` 时，会把目标改写成链上旧节点；若 `GameMap.fubenID === getTransmitFbId()`（角色已站在该节点）则直接 `return null`，而 sendEnterFb 里是 `if (null !== y)` 才发包 —— 整次传送被静默取消，界面上点了毫无反应，服务端连 1/68 都收不到，日志只剩适配诊断。
- 进图资源：map10326/map20068 的切片本机原本没有，客户端 cut 图后逐块走 `/h32/0/map/<mapName>/image/<行>_<列>.jpg` 从官方站补下载，每块 1~2 秒；补下载失败时该路径 404，加载表现就停在原地。

修法：
1. `WebRoot/client-adapter.js`：新增 `isMainlandTarget(instance)`（WorldMapConfig 的 fbId + 50000~50030 神龙大陆分图），`sendEnterFb` 对大陆图目标按原生字段直发 1/68（副本、场景、NPC0、条件组、后续全 0），不再进入 `transmitJudge`；顺序闸与资格仍由服务端 `MapEntryHelper.ValidateMainlandProgress / ValidateEntry` 复验。日志会打「适配诊断 sendEnterFb 大陆图直发 1/68 50020/7020 条件组=1」。
2. 新增 `Game/Map/MainlandMapResourceWarmup.cs`：按 `SceneInfo.Columns/Rows/CellWidth/CellHeight` 与客户端 512×256 切片口径，展开 50019/7019（map20068，10列×13行=130块）与 50020/7020（map10326，16列×21行=336块）的 small.jpg + 全部切片，接进 `ServerEngine` 的开服后台预取链（现 803 个路径）。日志「十八大陆地图资源预热清单：…」。
3. `StaticResourceHelper.Download.cs`：补下载失败冷却 60 秒改为 5 秒，官方站偶发超时后同一次进图内可自行重试成功。
## 投资页补「武神特权投资」四档（活动1810，可点可买可发奖）

现象：用户要求「投资里加入武神特权」，指定的是投资页里的武神充值档位能点、能买、能正常发奖。原先打开武神投资只有空面板，档位点不动。

取证：
- 武神特权投资 = 活动 1810（ActivityConfig 1810 `activityType 8`、`openLevel 973`、原表窗口开服第 39~46 天），面板 ActivityBtnConfig 1810 → `OSATarget8Panel6` / 分类 176「武神投资」`ActPanelSkin11`。
- 奖励与档位全在 `ActivityType8Config[1810]`：1~3 档各 5 天（payId 314 30元 / 310 128元 / 311 328元），第 4 档只有 1 天，是 `allPayId 367`（388元）的合集档，首日奖励 83063/21280/83015/83021（带 list 分组展示）。
- `RechargePullConf` 四档对得上：314/1/1810001=武神投资Ⅰ、310/1/1810002=Ⅱ、311/1/1810003=Ⅲ、367/1/1810004=Ⅳ（388元合集）。角色1 OpenSystems 已含 973、602。
- 服务端此前只把 1930（星域特权投资）接进 type8 链路，1810 既不在 `SupportedIds`（客户端 25/1 根本不请求它的状态），也没有 25/2 领奖、25/39 购买检查与充值落库分支。

修法（完全照 1930 同构接线）：
1. 新增 `Game/Wushen/WushenInvestmentHelper.cs`：Id=1810、系统 973、四档读取 `ActivityType8Config[1810]`，`Open` 按「系统973已开 + 配置存在」常驻（原表 39~46 天窗口本地不可达），`Param(index)=1810000+档`、`PayId` 前三档取各行 payId、0/4 档取第4档 `allPayId`(367)，含 Resolve/ValidatePurchase/Buy/Bought/Claim/WriteState，购买事实键 `1810:buy:N`、领奖键 `1810:档:天`。
2. `ActivityHelper`：`SupportedIds` 增 1810（否则 25/1 列表不含它），`IsOpen`/`Times` 前置分支指向 WushenInvestmentHelper。
3. `ActivityHandler`：25/2 领奖分支（int 活动号 + short 档位 + short 活动日，回执 25/2 带 bool+活动号，再推 25/7 状态）与 WriteState 分支（activityType 8）。
4. `RechargePurchaseHelper`：Resolve / ValidatePurchase / Buy 三处接入（合集档要求未购前三档剩余总额 > 388，防重复买）。
5. `FlyingSwordCommerceHandler.CheckFlyingSwordInvestmentAsync`：25/39 购买检查支持 1810（ActivityType8 面板买档必经）。
6. `RechargePurchaseHandler`：原包重传与购买成功后重推 S25/7（1810 购买态与逐日领奖才会立刻刷新）。
## 武道之巅面板与神牌刷新（50/4、50/6、50/9 与台位怪补种）

现象：武道之巅面板的 5 个台位全是黑圆圈加「怪物名称名字」占位，右侧一律「爆率+125%」；底部「武道神意 0 点」、进图次数 3/3 正常，但神牌刷新一直是 0（用户描述「神牌不刷新」）。

取证：
- 客户端 `TopMartialGodCC`（系统号 50）注册 4/5/6/7/8/9/21/22/23/26；`TopMartialGodPanelSkin` 打开时依次发 5（次数）、6（刷新时刻）、7（武道神意），再按 `fbId` 发 4（台位）与 26（人数）。
- `TopMartialGodPanel.updatePeakInfoTimer`：`timeDiff(updateTime) >= 0` 显示「距下次刷新」，否则 `updateTime + WarGodPeakBaseConfig.keepTime(1800)` 仍在未来时显示「已刷新，保留中」并带 `getMaxRatePeakType()` 的名字图，两者都不成立就再发一次 50/6 —— 所以 50/6 恒 0 时面板永远不进入任何一种刷新状态。
- `TopMartialGodBossItem.setData(fbId, info)`：`info` 为 `warGodPeakFbInfo` 里按 `index` 匹配到的那一项，取 `WarGodPeakFb[fbId][index]` 的 `monId/nameIcon`，取 `WarGodPeakStele[info.type]` 的 `imgRate/rateDesc`（125%/150%/200%），头像用 `AssetMgr.getBossHead(MonstersConfig[monId].head)`。`info` 为空时整个过程直接 `return`，皮肤里美术占位文本「怪物名称名字」和空头像原样留在屏上。
- `WarGodPeakFb` 是「副本号 → 台号 → 台位」两层表：31601~31606 每层 5 台（index 1~5，monId 430001~430030，pos 依次 [40,45]、[71,16]、[35,95]、[72,63]、[74,114]），reward 每层 9 件。`WarGodPeakFbBase` 同 6 层（floor 1~6、cond 逐层加码）。`WarGodPeakStele` 四行：1 武碑(125%)、2 造化武碑(150%)、3/4 鸿蒙武碑(200%)，`type` 是神牌品质而不是通关标记。
- `WarGodPeakBaseConfig.refreshTime` 是 23 组 `[hour,0]`：0~18 整点 + 22、23（缺 19/20/21），`keepTime=1800`；`monster-spawns.json` 里 750 条 `WarGodPeakDrop/4300xx` 候选全部 `enabled:false`（缺坐标 + 专属副本生命周期未接通），所以进图空场。

真因：
1. `WarGodPeakHelper.FbStages/MatchBoss` 只遍历 `WarGodPeakFb` 外层，在外层行上找 `fbId/index/monId`，两层表根本匹配不到 —— 50/4 永远回空列表，台位卡片拿不到 `info`，占位文本与黑圈就是这一步的后果；击杀台位 BOSS 也从没发过奖。
2. 50/6 由 `SendWarGodPeakScalarAsync` 恒发 0，客户端两个刷新分支都不成立。
3. 50/4 的 `type` 被当成「是否已通关」只发 0/1，而 `WarGodPeakStele` 只有 1~4，0 级不存在。
4. 台位怪没有刷新点，地图里没有可打的 BOSS。

修法：
1. `Game/Wargod/WarGodPeakHandler.cs`：新增 `Stages(config, fbId)` 下钻到「台号 → 台位」读取 `index/monId/pos`；`FbStages` 改为按 `SteleType` 下发真正的神牌等级 1~4；`MatchBoss` 同样下钻，`Cleared/ClearedKey` 改成按台记录 `wargod:fb:<fbId>:<index>`，击杀按台发奖并回推 50/4。
2. 新增 50/6 处理器：`RefreshHours` 读 `refreshTime`、`LastRefreshPoint/NextRefreshPoint` 算整点，保留期（`keepTime` 1800 秒）内回最近刷新时刻、保留期外回下一次刷新时刻，使客户端两个分支永远可用。新增 50/9 处理：回角色所有台位的最高神牌等级。
3. `SteleType(config, fbId, index, now)`：以「刷新窗口起点 + 副本号 + 台号」做稳定散列取 1~4，并按 `WarGodPeakFbBase.floor` 限制下限（1~2 层 1 级起、3~4 层 2 级起、5~6 层 3 级起），于是每个整点窗口重算一次 —— 面板看到的牌子会随整点变化。
4. `Data/GameConfig.Monsters.cs` 新增 `AddWarGodPeakSeeds()`：按 `WarGodPeakFb` 的 `pos` 给 31601~31606 各摆 5 个台位怪（落点经可通行格就近校正、去重），`RespawnClockHours` 直接取 `refreshTime` 的整点表，与面板 50/6 使用同一套时间；日志「武道之巅台位补种：31601 台位怪 +5 只，整点刷新 […]」「武道之巅台位补种自检：6 层共 30 个台位怪。」
5. 资源镜像里 `res/monsterHead/monhead430001~430030.png` 全部 404，名字图 `wdzd_bossname1` 是美术占位图；新增 `WebRoot/wargod-panel-adapter.js`（`boot.js` 加载、`/local/{file}` 白名单放行）只补显示层：430001~430030 的头像改用确定存在的 `monhead5013`，把皮肤里字面「怪物名称名字」的文本字段替换成 `MonstersConfig` 的真实怪物名并收起占位名字图；不动协议、不伪造掉落。

验收：面板台位应显示 5 个各自不同的爆率（125%/150%/200%）、真实怪物名与非黑圈头像；「神牌」区每秒走动，整点后 30 分钟内显示「已刷新·保留中」并带当前最高品质，其余时间显示「距下次刷新」倒计时；进 31601~31606 应能看到 5 只台位怪，击杀后按 `WarGodPeakFb.reward` 发奖，日志有「武道之巅 50/4 fbId=31601 台位=5 神牌等级=[1:1,2:1,3:2,4:2,5:3]」「武道之巅 50/6 刷新时刻=…」。
