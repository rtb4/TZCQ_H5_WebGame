# 装备协议依据

固定主包与会话路径同 `../Item/PROTOCOL.md`。
模块423854为`EquipTypeAttrSystem`，系统号为127；
模块555924为`EquipTypeSlotData.parserStructure`。
127装备穿脱不能用4/141替代。

| 消息 | 编码与含义 |
| --- | --- |
| C127/12 | 小端int角色ID、int槽位、double背包UID、int附加参数、int bag |
| S127/11 | Protobuf s2cEquipAllInfo：field1 index、field2 repeated equipBaseProto；index=1重置 |
| S127/12 | Protobuf s2cEquipOneInfo：field1 equipBaseProto |

`changeEquipFun`写入上述请求；`sendChangeEquip`默认bag=1、附加参数0。
UID=0的卸下路径有客户端静态依据；当前历史会话没有实际卸下样本。

`equipBaseProto`生成编解码完整字段：

| 字段 | 名称 | 类型 |
| --- | --- | --- |
| 1/2/3/4/5 | roleId/pos/equipId/supId/status | int32 |
| 6/7/8/9/10 | sceneId/monsterId/gainTime/isProtect/quality | int32 |
| 11 | actorName | string |
| 12 | bindType | int32 |
| 13 | magic | repeated int32 |
| 14/15/16/17 | blessLv/randAttrRate/summonStar/summonExp | int32 |
| 18/19/20 | isInsured/isAutoInsure/insureFlag | int32 |
| 21/22 | dwStar2/dwStar3 | int32 |

注意quality是field10，field15是randAttrRate。未实现来源、保险和培养时使用生成协议零默认值，
不拿正式服角色样本填充。基础随机品质采用普通实例的10000。

## 配置与本地范围

- `ItemDescConfig[ItemConfig[id].descIndex].pos`定义合法槽位。
- `EquipConfig[id]`确认装备身份，`baseAttr`职业键缺少时取通用键0。
- 1000001武器在槽0；1000002衣服在槽2；槽1是头盔。
- 1000005手镯允许4/5；1000006戒指允许6/7，不能按物品序号猜槽。
- 常规十槽0..9及无额外开放条件的117/118/120支持基础穿脱与静态属性；
  特装复活、治疗等战斗技能不由穿脱模块自动实现。
- 已接入生肖135..146、哪吒632..637、八奇技676..683、六艺731..736与神女928..937；
  六艺槽位使用配置系统657，神女槽位使用系统852，系统开放状态由角色玩法刷新维护。
- 龙装75必须依据`dragon-equip:{position}:id`判套；普通八奇技穿戴不计入龙装套装。
- 119含不可脱下与冷却规则，其他高级槽含任务、系统或收费解锁条件时本期保留未开放。
- 穿脱先在独立角色快照内完成，再由统一事务保存发布并重算属性。
- 换装在背包满时复用新装备腾出的原格；单纯卸下必须先有空格。
- 普通状态锁内没有数据库、网络或UI调用。差异同步由主代理统一按
  背包删除→127/12→外观0/42→面板0/8→实体0/24安排。

## 域兽骨与魂兽领域袋（1090..1271 / bag15）

- `EquipTypeConfig[1090..1271]`是二十六个「域」兽骨套装的七部位，每套连续七槽依次为兽魂/头骨/胸骨/手臂/脊椎/腿骨/尾骨（玄龟御域…混沌祖龙域）。道具700000起，`useType`87、`bagType`15，`ItemDescConfig.pos`列出该件可落的手臂或对应部位槽（如700003可落1093/1100/…/1268）。
- 该段槽位全部不含`fnopenLimit`/`taskLimit`/`cost`/`cdLimitLv`，因此没有系统或任务前置；旧区间到1089截止时登录`S127/11`不下发这些槽，客户端`checkUnLockByPos`读不到`dataMap`项，恒判未解锁，表现为“玄龟御域の手臂孔位暂未解锁”。
- `C127/12`的bag允许1/8/15/18：15只用于1090..1271，其他部位用15直接拒绝；星盘18仍按专用袋校验。客户端`putOnEquip`上报的容器就是道具所在容器，所以兽骨从魂兽领域袋穿戴时bag=15。
- 卸下与替换回包：兽骨回魂兽领域袋15（容量取`BagCapacityConfig[15].baseSize`=1000），袋满回主背包；普通装备仍优先乾坤袋8。
- 登录全量背包增加15；`C3/1`查询本就接受10..19，容器15按`BagCapacityConfig`自身格数返回。`BagHelper.Add`在目标为主背包且物品是兽骨时改投15，只收这一类的单件。
- 已知缺口：回收、熔炼、丢弃仍只认主背包/乾坤袋，袋15里的兽骨不能回收或丢地；魂兽领域的等级、套装激活和面板协议未接；属性按`EquipConfig.baseAttr`/`exclusiveAttr`（280/281）与`ItemConfig.attrs`/`addAttr`通用累加，环与套装的隐藏效果未实现。

## 特装效果与来源边界

- 套装属性和技能均由当前实穿装备重建；生肖9、六艺71、哪吒73、神女99使用各自配置的最高有效阶，低阶档不重复叠加。龍装75只读取铸龙子状态，普通八奇技不参与。
- 六艺技能只对真实玩家目标触发，触发率和效果值读取技能/效果配置；八奇技前四项按配置限制怪物目标，后四项按配置筛选目标。卸装会立即移除后续属性与被动资格；已触发的短时效果仍可能持续到其配置时长结束。
- 神女套装99为十件套，系统852按`OpenSystemConfig`校验开服第2日及等级3000。套装反射效果配置为受击后触发并持续1000ms，因此当前实现只影响随后有效期内的伤害，不反射触发当次伤害；若客户端期望当次反射，需补充时序协议或效果证据。
- `GainItemConfig[1749]`对应瑶池仙境；`[1750]`为神女装备入口，`[1753]`指向财神日签（线上 9377 第2~5天实际开放活动 899，本地 r143 由888切换为899；配置表888/899两套并存）。四层20图、100只神女BOSS由`CommonNpcFbConfig[593..596]`、`MonstersConfig.award`及`S1/93`核对。每怪原配置及已捕获预览均只证实四类高阶神女和宝石；按用户规则补齐每类低一阶，八个候选等概率必掉且只掉一件神女，双爆不复制，水域宝石独立判定。两阶必掉及等概率明确为本服规则，详见`Game/Fairyland/README.md`。
- `GainItemConfig[1186]`当前标注“每日充值”，不能作为“累计充值”的证据。六艺装备充值产出需由实际活动配置和已提交支付事实继续核对，不以客户端显示进度授予奖励。
- `4/141`与127穿脱协议分离，登录/零点请求当前只返回空历史状态。没有证据证明其列表对应装备槽位，因此不将127穿戴状态伪映射到该协议。

## 财神日签

- 活动899使用`C25/131`刷新、`C25/132`选大奖、通用`C25/2`发起抽奖；`S25/133`返回已保存的结果索引。个人轮次、所选大奖、已获奖项、每日资格及结果恢复凭据保存在`RoleInfo.StateJson`，经角色候选同次提交。线上 9377 第2~5天 `openIds` 均为 899 且不含 888（r143 已由 888 切换至 899）。
- 金额阈值、奖项、当前大奖层和概率读取活动配置/帮助说明；资格只读当天游戏内有效黄金购物日账`DayGoldShoppingAmount`，历史充值、充值卡和免费奖励不计入。重复请求重放当日同类型已保存结果，不重新抽奖或再次发奖；跨UTC+8日重置当日资格，保留轮次及已获奖项。大奖选择只替换配置指定层中`luck=1`的奖励行。
- 代理未编译、运行、测试或连接数据库；穿脱协议、入口显示、充值支付事实和各套装战斗时序仍需用户按客户端实机验收。

本轮仅静态审阅，卸下及特装显示仍待用户实际编译运行验证。


## 霸主神装（至尊装备257系统，2026-12-19 第76轮）

- 客户端 `UserEquip` 的 `sysId=PackageID.Equip=4`（**不是127**）：`sendSuperiorEquipMerge` 发送 C4/123：int pos + double handle + int bagType（固定16字节）；`sendSuperiorEquipSplit` 发送 C4/124：int pos（4字节）。客户端在 4/123、4/124 回包上分别执行 `doSuperiorEquipMerge`（关闭窗口/成功特效）与 `doSuperiorEquipSplit`（读取 int 槽位并清 mergeDMap）。服务端已注册 `RegisterBinary(4,123/124)` 并回 S4/123(Int pos)、S4/124(Int pos)。
- `equipBaseProto` field4=`supId`（ItemInfo.SupId 持久化于 StateJson，ItemInfo.Clone 复制）：`EquipTypeSlotData.parserStructure` 读取 `t.supId` 写入 `superiorEquipId`。127/11 登录与 127/12 变更均下发真实 supId；`SendEquipmentChangesAsync` 跳过条件已加入 `old?.SupId == current?.SupId`。**注意**：EquipmentState 末尾零字段循环不得再包含 field4（否则覆盖真实 supId 为0，曾实测复现并修复）。
- 配置依据：`EquipTypeBaseConfig.superiorEquipPosArr=[[0..9],[0..9],[0..9]]`、`superiorBaseEquipArr=[611151,611251,611351,611451,611551,611551,611651,611651,611751,611851]`；可融合装备为 `EquipConfig.type=2`（Superior）且 `ItemDescConfig[ItemConfig[id].descIndex].pos` 含目标槽位的物品，共 60 件 `633001..633096 龍御八荒※至尊套`（6阶×10部位，baseAttr 特殊属性 + exAttr + skills 63001000）；`EquipBaseConfig.sResolveCost=[]`（当前拆分无消耗）；`CustomWinConf[257]={cls:SuperiorEquipPanel,limitSysId:497}`；`OpenSystemConfig[497]={funName:至尊装备,openlevel:80,openday:1,openzs:0}`（GameplaySystemHelper.required 已加入 497）。
- 业务规则：融合要求目标槽位已穿基础装备、槽位 SupId=0、主背包(BagType=1)存在对应 handle 的单件 Super装备且部位匹配 → 消耗该背包实例，槽位 SupId=该装备ID；拆分要求槽位 SupId>0，扣除 sResolveCost（空）后将 SupId 装备作为绑定实例返还背包并清 SupId=0；底座装备卸下/替换时自动返还 SupId 装备（防丢失）。属性入口 EffectiveItemId 以 SupId 配置替代底座读取 baseAttr/exclusiveAttr/exAttr/skills；套装仍按底座计算（限制）。
- 验证：`analysis/9377/compound-overlord18-20261219/` Phase A（融合槽0←633001 1.456s、槽2←633021、错部位/非Superior/未知uid/bag8/空槽5/槽10/已融合再融合/无sup拆分拒绝、族18隐藏拒绝）、Phase C1/C2（融合后重登持久化 SupId、querySame、拆分还原）、DB/基线恢复与正式服务 PID 2952。


## 图腾魂印升阶随机属性 C/S127/80 与 Primordial 条件（2026-12-20 第85轮）

- `MapEnterCondType.Primordial=77`：客户端 `MapEnterCondData.checkEnter` 实现为 `equipIns.getEquipByPos(role,id).item.itemConfig.quality >= value`，描述为“刻印红色及以上魂印可升级”；用于升阶 242/245/248/251/254 与血祭 243/246/249/252/255 的 `cond=[[{id:槽位,type:77,value:5}]]`。服务端 `GameplayConditionHelper.Check` 新增 `case 77: return EquippedQuality(role,config,id)>=required`（`EquippedQuality` 读取 `ItemConfig.quality`，要求 `ItemInfo.EquipSlot==槽位`，背包持有不算）。实测未穿 150101 时客户端 `iFnc.getPassCondIndex([[{id:150101,type:77,value:5}]])=0`，穿 150501（远古 quality6，desc581 pos 含 150101）后=1。
- `EquipTypeAttrSystem`（`sysId=PackageID.LevelTypeAttr=127`）除 regPb(11/12)、regNetMsg(13/58) 外，还注册 `regNetMsg(80, postPrimordialAttrsBack)`；`sendPrimordiaAttrs(type)` 以 `getBytes(80)` 发送 C127/80（单 int 升阶类型）。回包 S127/80 结构：`type, count, [id, attrCount, index...]*count`，客户端 `postPrimordialAttrsBack` 写入 `primordialRandAttrMap[type][id][index]=1`。服务端 `EquipHandler.RegisterEquipHandlers` 注册 `RegisterBinary(127,80,QueryPrimordialRandAttrsAsync)`，固定 `count=8`（id1..8，可能 attrCount=0），仅接受 242/245/248/251/254。
- 魂印槽 150101..151008 的穿戴（bag=20，127/12 with bagType=20）与 `EquipSlot` 记录沿用第81轮实现；`RequireUpgrade` 的 `posLimit` 数字分支按 `EquipSlot==slot` 校验，穿 150501 到 150101/150201 后 241/242/243/244 才可升级。
- 实测 r85：C127/80(242) 初始空、升阶 0→10 每级长度=k、满级 [1..10]、重登恢复；C127/80(245) 8 分支空列表；C127/80(241) 拒绝“祖灵图腾升阶类型无效。”且客户端不建 map；详见 `analysis/9377/primordial-r85-verification-20261220.json`。


## 通灵套装技能永久效果（2026-12-20 第90轮）

- 依据 SkillsDescConfig[1534001..1534003] 三条永久说明，PrimordialTonglingHelper.ApplySkillEffects 仅在对应通灵档位（128..132 的 4/8、5/4、5/8）已激活且当前 8 槽魂印件数仍满足时生效，SkillIds 去重不叠加同名技能。
- 1534001（生命加成：生命永久提高40%；攻魔道永久提高40%）：生命→属性54（经 RoleAttrHelper.AddSource 作用于生命2），攻魔道→属性181（作用于4..9），单位万分比。
- 1534002（攻魔道加成：绝对防御永久提高10%；受到玩家的伤害永久降低6%）：绝防→最终乘区173/281各10%（覆盖旧/新绝防总值），受玩家伤害→PK减伤属性94增加600基点（与来源93差值结算）。
- 1534003（绝防加成：真实伤害永久提高12%；对玩家造成的伤害永久提高8%）：真伤→最终乘区172/280各12%，对玩家伤害→PK增伤属性93增加800基点。
- 卸下魂印导致件数不足时技能随档位失效并撤销属性，重装与重登恢复；说明配置缺失或无法严格匹配时拒绝重算（InvalidDataException），不静默跳过。


## 魂印装备 effAttr/showEffAttr 187/188（2026-12-20 第95轮）

- 配置依据：`ItemConfig[150501]`（[远古]主魂印·生）`effAttr`/`showEffAttr` 均为 `[{value:500,type:187}]`、`[150502]`（[远古]主魂印·死）`type:188 value:500`、`[150601]`（[永恒]主魂印·生）`type:187 value:1200`、`[150602]`（[永恒]主魂印·死）`type:188 value:1200`，`showEffAttrTitle="祖灵"`；`RoleWinAttrConf[187].attrName="最终增伤"`、`[188].attrName="最终减免"`。客户端角色面板 `updateView` 以 `mergeAttr(t, getAttrWithJob(c.effAttr))` 合并装备 effAttr；`PermanentCombatHelper.Apply` 使用 `source[187]`（最终增伤）与 `target[188]`（最终减免）作为万分比最终乘区。
- 修复：`EquipHelper.ConfiguredItemAttributes` 的字段循环由 `attrs/addAttr` 扩展为 `attrs/addAttr/effAttr`，使装备 `ItemConfig.effAttr` 进入 `EquipHelper.GetAttributes` 与 `RoleAttrHelper` 统一重算；`showEffAttr` 仅客户端 tips 展示字段，不重复计入。与 `EquipConfig.exclusiveAttr/exAttr` 同号同值镜像继续由 `duplicates` 抵扣（如 `621071` 的 exAttr 与 effAttr 均为 `187:100`、`621061` 的 `188:100`、`451061` 的 `587:5000` 不会双计）。
- 验证：修复前静音无头探测 4 件魂印穿戴/替换后角色 `getAtt(187/188)` 增量均为 0（其余 54/55/56/57/60/276/280 等正常变化）；修复后 Phase A/B 实测见 `analysis/9377/primordial-effattr-r95-verification-20261220.json`。


## 祖灵图腾解封顺序与成长前置（2026-12-20 第97轮）

- 依据：`HelpInfoConfig[278]`“5位祖灵…部分图腾需要先解封上一个图腾后，方可依次解封”；客户端 `PrimordialTabPanel`（bundle 模块内类，`PrimordialTabPanel.prototype`）的 `getUnlockableTotemIndex`（第一个未激活图腾）、`isUnlockableTotem`（仅该图腾可解封）、`canSelectTotem(t)=isTotemActivated(t) || index===getUnlockableTotemIndex()`（只能选择已解封图腾或下一个待解封图腾）；`PrimordialConfig[1..5].levelType` 固定映射：1 帝江→241/242/243、2 九婴→244/245/246、3 穷奇→247/248/249、4 乘黄→250/251/252、5 烛龙→253/254/255。
- 真实缺口：`PrimordialTotemHelper.RequireAccess` 原仅校验成长类型/分支与 1104 开放，未校验顺序解封与对应图腾已解封。修复前探测（旧 bin，day90/1104 开放/只有 240/1 自动解封）：`C127/2 240/3`（跳过未解封的 2 号图腾）成功扣 150901×3+灵符 1,000,000 并置 `level-system:240:3=1`；穿 150501 到 150201 后 `C127/2 244/1`（九婴成长）成功置 `level-system:244:1=1`（`gapObserved=true`）。
- 修复：`PrimordialTotemHelper.RequireAccess` 在 1104 校验后，对 `240/id (id>1)` 要求 `level-system:240:{id-1}` 已解封否则“请先按顺序解封前一个祖灵图腾。”；对 241..255 通过 `PrimordialConfig[totemId].levelType` 反查所属图腾并要求 `level-system:240:{totemId}` 已解封否则“请先解封对应的祖灵图腾。”（240/1 自动解封免 1104 的现状保持）。未改游戏配置/decoded-config/WebRoot/协议生成类型。
- 验证：静音无头 Phase A 实测（修复后，模块未变客户端请求）：跳过顺序 240/3、240/5 与未解封图腾的 244/1、253/1 均被拒且状态/资源不变；顺序解封 240/2 后 244/1 在穿 150501→150201 后成功（150902×1030 + 货币按配置、属性 280+37500/2+6250/10+50/179+250）；240/3 随后成功；详见 `analysis/9377/primordial-totem-unlock-r97-verification-20261220.json`。


## 装备投保（系统923 NewInsurePanel / C4/125 投保 / C4/126 自动续保 / 成就 type413 270000，2026-12-20 第100轮）

- 客户端依据：模块 235411 `NewInsureCC`（sysId=PackageID.Equip=4）`initPosList` 取 `EquipTypeConfig.insure==1` 共 13 槽（0..9/117/118/120）；`sendInsure(pos)=sendPb(125,{pos})`（`c2sPosInsure{required pos=1}`）；`sendInsureAuto(pos,isAutoRenew)=sendPb(126,{pos,isAutoRenew})`（`c2sPosInsureAutoRenew{required pos=1,isAutoRenew=2}`）。客户端对 125/126 无 regPb 回包，完全依赖 S127/11 登录全量与 S127/12 变更推送中的 `equipBaseProto` field18=`isInsured`、field19=`isAutoInsure`、field20=`insureFlag`。
- 消耗口径（与 `NewInsureCC.getCost` 一致）：`EquipTypeConfig[pos].insuranceCost` 两套方案——方案0 追魂玉（0/2 剑甲11126、1/3..9 饰品11127、117/118/120 神饰11128 各×1），方案1 货币 `MoneyConfig[2]` 流通灵符（0/2 1,000,000；1/3..9 300,000；117/118/120 100,000）。`PersonalOpenDay >= EquipTypeBaseConfig.insureTime(32)` 时同时消耗两套方案；否则方案0 足够用方案0，不足回退方案1。`insuranceFF=1 && !insureFlag` 时首次免费投保（不扣资源）。
- 服务端实现：`EquipInsureHelper`（`SystemId=923`、`TaskType=413`、`CounterKey=equip-insure:count`）校验部位 `insure==1`、已穿戴、未投保；`Insure` 成功后置 `ItemInfo.Insured=true/InsureFlag=true` 并累计 Counter；`SetAutoRenew` 仅已投保装备可设 0/1 写 `AutoInsure`。`ItemInfo` 三字段随 StateJson 持久化并由 `Clone` 复制。`EquipHandler` 注册 `RegisterProtobuf(4,125/126,rejectUnknownFields:true)`；`EquipmentState` 写 field18/19/20 真实值；`SendEquipmentChangesAsync` 差分条件包含三字段，提交后自动推送 S127/12 与背包/货币差量。
- 任务与系统：`AchievementTaskConfig[132]` 270000（achievementId=2700、type=413、target=1、isFirst=1、showCond 系统923、awardList 灵符33×1000）在 `TaskConfigCache` 识别为 `equip-insure`，`TaskHelper.Refresh` 按 `Counters[equip-insure:count]` 重算绝对进度（OnEvent 跳过）；领取走既有 C9/3。`GameplaySystemHelper.required` 追加 923（`OpenSystemConfig[923]` openlevel=0/openday=1/propLimitInfo 大陆165>=10/taskLimit [[92,1,10]]）。客户端 `isSysOpen(923)` 还会按需懒加载系统任务：需先由客户端入口发送 C9/31(92) 拉取 92 组，使 `getTaskData(92,1,10).isReceive()` 为真（服务端 S9/31 对 Claims/state>=2 的 92/1/10 返回 state=2）。
- 验证：`analysis/9377/equip-insure-r100-verification-20261220.json`（旧 bin Phase P 8/8 gapObserved=true；Phase A 30/30、B 17/17 重登持久化、C 19/19 第33天合并扣费）。
- 限制：自动续保仅保存开关与同步；`HelpInfoConfig[208]` 所述“投保失效时自动续保/材料不足爆出风险”依赖死亡爆装/失效机制，本地未实现；旧版 `InsureCC`（C4/120/121/122，CustomWinConf[86] limitSysId=340 且系统340 全9666未开放）与物品 isInsure 未接；槽4/5/7/8/120 未逐一投保。

## 霸主神装被动暴击条件 cond=2 与只读诊断（2026-12-21 第136轮）

- 依据：`SkillsConfig[63005000..63005005]`（至尊龙鼓，装备 `634011..634016` 槽118）`passive={rate:10000,cond:2}`，`selfEff=[6300500x]` type3 `args={i:0,a:0,b:234,d:234,c:2000..7000}` duration=2000ms isBuff=1，`SkillsDescConfig[desc=63005].cd=30000`。同条件 `56016000` 暴怒说明“暴击有概率触发双重暴击”、`56021000` 狂暴余震说明“造成暴击后下一刀攻击力提升”，确认顶层 `cond=2` 对应暴击后事件。客户端 `SkillsConfig.passive.cond/rate` 为原始配置；`SkillDamageHandler` 在真实暴击 `actual>0` 时已分发 `SkillEventKind.CriticalHit`。
- 缺口：`PassiveSkillHelper.TryCandidate` 的条件 switch 未登记 `cond=2`，导致至尊龙鼓 63005000..63005005 与暴怒/狂暴余震全部落入默认 false，暴击后不产生任何被动候选。
- 修复：`PassiveSkillHelper.cs` 条件映射新增 `2 => skillEvent.Kind == SkillEventKind.CriticalHit`（注释与 `IMPLEMENTATION.md` 同步）。该条件沿用各配置 `rate/subCond/冷却`，不臆造专属效果；`subCond=7`（63003000../63004000..）与 `cond=12`（治疗龙珠 63006000..05）未恢复原服语义，保持关闭不触发。
- 诊断：新增 `SuperiorEquipStatusHelper.Status(config)` 与 `GET /api/superior-equip/status`（只读配置：497 开放、60 可融合 633001..633096、24 直接穿戴 634001..634036、6 组至尊技能条件覆盖、顶装套装/缴械/属性来源规则与 notImplemented）。
- 验证：`analysis/9377/superior-equip-cond2-r136-verification-20261221.json`、`analysis/9377/superior-equip-cond2-r136-20261221/`：修复前旧 bin 穿 634011/暴击命中无 63005000 Buff；修复后命中暴击触发 Buff、属性234增量、2000ms 到期、30s 冷却内不重复、冷却后再触发；重登槽位持久化。未改配置/decoded-config/WebRoot/proto/Generated/DB schema。

## 族18诸神霸主槽位原位升阶 + SupId 保留（2026-12-22 第144轮）

- 依据：`ComposeConfig[18].unlockCond=[{value:1,type:1},{value:99999,type:2}]`；`ItemComposeCostConfig[18]` tab1..8 每页3条升级链，其中 `3/2`、`3/3` 成本顺序为基础S在前、上一阶在后（611351+611352→611353、611351+611353→611354）；`SuperiorEquip` 融合物品为 633xxx/634xxx（EquipConfig.type=2），`611xxx` 为普通诸神霸主装备（EquipConfig 无 type，不可作为 SupId）。
- 修复：`CompoundHelper.MergeEquipment` 新族 `isWear` 原位继承改为候选主材（首项 primary / 输出前一阶 outputId-1；18族允许成本内任一装备）槽位已穿戴优先继承；无槽位主材时背包优先前一阶；删除不可达的 `host.SupId==primary` 分支。同一 `ItemInfo` 换 ItemId，保留槽位 UID 与 `SupId`。新增测试进程环境变量 `WEBGAME_COMPOSE_OPEN_DAY_OVERRIDE`（仅合成解锁条件读取，未设置时使用真实 `PersonalOpenDay`；正式服务不设置）。
- 验证：`analysis/9377/overlord18-merge-r144-verification-20261222.json`：Phase A 25/25（测试服务进程 override=100000）实测 18/3/1、3/2、3/3、1/1、1/2、1/3、9/1 与背包路径及拒绝；DB A-final 槽0 611154 uid4194326 sup633001、槽2 611354 uid4194333 sup633021、bag611353 uid4194361；Phase B 7/7（正式门槛无 override）客户端隐藏且 18/3/1 拒绝无副作用。未改配置/decoded-config/WebRoot/proto/Generated/DB schema。
