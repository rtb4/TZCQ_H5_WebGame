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

财神日签899（线上 9377 第2~5天 openIds 实际编号；r143 由888切换）不使用上述通用真充日账，也不使用历史累计金额。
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

## 第99轮：大陆礼包 C27/90/S27/90 与成就任务 260001（type404）

### 客户端依据

- 模块 508196 `MainLandGiftPanel`：页签仅显示 `LandGiftConfig` 中 `iFnc.getPassCondIndex(n.cond)!=0` 的礼包；
  `onBuy` 对 `btnLf` 仅在 `iBag.isConsumeEnough(e.cost,true)` 时发 `Recharge.sendBuyMainLandGift(e.index,1)`，
  对 `btnRmb` 仅在 `getRealRecharge()>=e.recharge` 时发 `sendBuyMainLandGift(e.index,2)`，否则 `TipsFail("累计真充不足")`；
  已购（`buyCount>0`）隐藏购买按钮。
- 模块 829151 `Recharge`：`regNetMsg(90,postMainLandGift)` 读取 `int count` + 每条 `int[3]=index,buyType,buyCount`；
  `sendBuyMainLandGift(index,type)` 发 `sendInts(90,index,type)`（`sysId=PackageID.Recharge=27`，故为 C27/90/S27/90）；
  `getRealRecharge()=allRmb+allRmbCard`，本服 `allRmb=0`、`allRmbCard=S27/75 第六项 Recharge.TotalCardAmount`（元×1000）。
- `LandGiftConfig` 共 14 项（index 1..14）：第1大陆礼包 `cost=灵符33×40000`、`recharge=10000`、
  `cond=[[{limit:[{id:14,type:">=",value:1}],type:21}]]`、`properyLimit=[{id:165,type:">=",value:1}]`；
  奖励 `rewards`（未转职，10 项含 job1/2/3）与 `rewards2`（转职，16 项含 job101..303），
  客户端用 `filterAwardByJobAndSex`：`SubJob>0` 取 `rewards2`，否则取 `rewards`，按当前职业（含新职业）与性别过滤。
- 模块 13457120 任务状态计算：`type==emLandGiftAward(404)` 时取 `LandGiftConfig[param]`，
  `getRealRecharge()>=LandGiftConfig[param].recharge` 即置 `TaskState.canGet`。
  本地 `AchievementTaskConfig` 中 `260001`（achievementId=2600、index=118、type404、target=1、param=1、
  isFirst=1、showCond type3>=1、无 autoReceive）对应“领取第1大陆礼包”，奖励灵符33×1000；
  领取走原 C9/3（achievementId,taskId）与既有 TaskHelper.Claim。

### 本服实现口径

- `MainLandGiftHelper.Buy`：校验 index 存在于 `LandGiftConfig`、未购买（`Counters["land-gift:{index}"]` 缺失）、
  buyType∈{1,2}、`cond` 满足（`GameplayConditionHelper.Satisfied`，与客户端 `MapEnterCondData` 同源）；
  type=1 用 `RewardHelper.Consume` 扣 `cost`；type=2 校验 `Recharge.TotalCardAmount>=recharge`（不扣真充）；
  按 `SubJob>0 ? rewards2 : rewards` 使用 `RechargePurchaseHelper.ReadRewards` 过滤职业/性别后 `RewardHelper.Apply`；
  写入 `Counters["land-gift:{index}"]=buyType` 与角色 JSON 同事务保存。
  `properyLimit` 未被 `MainLandGiftPanel` 用于购买拦截，服务端亦不作为拒绝条件（仅客户端展示）。
- `MainLandGiftHandler`：注册 C27/90；购买提交后推送 S27/90 全量状态；
  `SendRechargeStateAsync` 末尾追加 S27/90，覆盖登录与充值/真充卡变更后的同步。
- 任务 260001：`TaskConfigCache.Classify` 识别 achievement type404 且 param 指向有效 `LandGiftConfig`
  （EventKind=`land-gift-award`）；`TaskHelper.Refresh` 按真实充值累计达标将进度置 target（可领取 state=1），
  未达标为 0；`TaskHelper.OnEvent` 跳过该绝对条件事件。其余成就任务判定（isFirst/showCond/Claim）沿用原链路。
