# 本批合成与装备接入

## 固定来源

- 固定主包：`captures/objects/95/9589ea2b96a06fcff0190e214b810ad210505ecf9a4909e9cb911628e846cf03.js`。
- `CompoundCC`：`updateServerData`、`postOneServerData`、`sendCompoundData`、`postInvestData`、`postResetInvestData`。
- 协议生成模块425935和协议映射模块169746；规则读取当前解码的`ItemComposeCostConfig`、`ComposeBaseConfig`、`EquipTypeConfig`。
- 不使用旧Compose108觉醒入口；首个觉醒神格由大陆主线提供。

## 范围

以下表格记录此前已接通并保留的主动合成、投入与重置业务。只读`C3/26`状态查询接受固定
`ItemComposeCostConfig`中存在的全部合成族，逐配方返回角色已保存的次数、当前投入和完成状态；
未有事实的配方为真实零状态，不据此开放合成资格。

| 合成族/页 | 范围 | 事实 |
| --- | --- | --- |
| 34/1 | 66条火龙之心配方 | 个人日和材料按配置，配置9999日不提前开放 |
| 109/1 | 199条天道神格升级配方 | 消耗旧神格、材料及货币，准确已穿戴材料直接升级 |
| 110/1 | 1..10投入、11..14龙魂升级 | 投入先装备、再材料、最后货币；产物领取后可重置新一轮 |
| 48/3 | 1、2九五至尊 | 大陆12前置；两条途径共用组2的一次次数 |
| 19 | 4条盘古直接合成 | 原生完整材料同次扣除与发放 |
| 39 | 23条焚天、灭世及关联进阶投入配方 | 按各配方准确投入，不能把展示列表当成本 |
| 56、57、58 | 各1条神甲、仙环、西游关联最终产物 | 独立投入与当前轮次完成状态 |
| 85 | 4条盘古投入与关联神剑 | 与19族独立保存进度，引用同一奖励配置 |
| 88/1 | 全部83条，77条固定、6条随机 | 60条平面costItem2镜像只扣一次；随机权重按明确5/95 |

所有次数和当前轮次投入都使用`RoleInfo.Game.Counters`，候选角色内扣费、发奖和事实同次保存。
身上材料升级保留UID、绑定及实例属性；背包材料使用统一消费和发物入口。
重置仅清理已经产出的一轮投入，不返还材料，不清理累计成功次数。
统一角色提交通知只在对应配方计数、完成或投入变化时发送S3/27及S3/62，
共享组变化发送S3/61；合成S3/20与重置S3/63保留为独立动作回包，不重复发送状态。

## 变强攻略20条映射

逐项按`BecomeStrongerConf`的`item`与`ItemComposeCostConfig.giveItem.id`匹配；表内编号为
`comType/tab/index`。同一产物有多条独立规则时均列出，不把一种来源的进度或消耗合并到另一族。

| 攻略项 | 产物 | 精确配方映射 | 处理方式 |
| ---: | ---: | --- | --- |
| 1 | 2100103 | 58/1/1、88/1/21 | 投入、直接材料 |
| 2 | 2100102 | 57/1/1、88/1/20 | 投入、直接材料 |
| 3 | 2100101 | 56/1/1、88/1/19 | 投入、直接材料 |
| 4 | 2010730 | 19/3/1、85/1/3 | 直接材料、投入 |
| 5 | 2010725 | 19/2/1、85/1/2 | 直接材料、投入 |
| 6 | 2010719 | 19/1/1、19/4/1、85/1/1 | 直接材料 |
| 7 | 2050106 | 39/1/14、88/1/14 | 投入、直接材料 |
| 8 | 2050105 | 39/1/13、88/1/13 | 投入、直接材料 |
| 9 | 2050104 | 39/1/12、88/1/12 | 投入、直接材料 |
| 10 | 2050103 | 39/1/11、88/1/11 | 投入、直接材料 |
| 11 | 2050102 | 39/1/10、88/1/10 | 投入、直接材料 |
| 12 | 2050101 | 39/1/9、88/1/9 | 投入、直接材料 |
| 13 | 2030108 | 39/1/8、88/1/8 | 投入、直接材料 |
| 14 | 2030107 | 39/1/7、88/1/7 | 投入、直接材料 |
| 15 | 2030106 | 39/1/6、88/1/6 | 投入、直接材料 |
| 16 | 2030105 | 39/1/5、88/1/5 | 投入、直接材料 |
| 17 | 2030104 | 39/1/4、88/1/4 | 投入、直接材料 |
| 18 | 2030103 | 39/1/3、88/1/3 | 投入、直接材料 |
| 19 | 2030102 | 39/1/2、88/1/2 | 投入、直接材料 |
| 20 | 2030101 | 39/1/1、88/1/1 | 投入、直接材料 |

这20项的配方编号均存在于显式开放的族中，合成操作由3/20、投入由3/62、状态由3/26承载。
39族23条、85族4条及88族83条均保留关联进阶配方；同一产物的直接合成与投入来源各自支付、
各自记录次数，不能相互复制投入进度。本表说明静态配方闭环，不代表所有NPC、地图或实机流程已经通过验收。

## 88族镜像与随机规则

- 1..23为固定直接配方；24..83共60条均带`costItem2`。逐条比较后，这60条的第二成本是与
  `costItem`完全相同的平面资源数组，不是候选数组；服务器复核同值镜像，仅消费`costItem`一次。
  重复资源行仍由`RewardHelper.Consume`按type/id合并，五件相同装备必须确实扣五件。
- 固定主包`CompoundCC.sendCompoundData`把UI选材转换为`selectCosts[{slot,index}]`，
  `slot`与`index`均从1开始；协议`mergeCommonProto`还存在id/count/uid/bagType，但本批没有相应成本覆盖规则。
  本批只接受镜像槽位与唯一候选1，拒绝重复槽、越界、客户端指定资源及额外概率/补材字段。
- 费用`currency=1/2`沿原生枚举。方案2必须有准确`currency2`，或属于上述完全相同的镜像；
  镜像没有第二货币时仍采用原`currency`成本，不能免去独立货币。
- 48、54、60、66、72、78是六条武宗造气至武神造化随机配方，`randomShow`明确配置高阶权重5、
  原阶权重95，实际每次按5%/95%抽取并发放一件。不是只展示候选，也不一律成功发高阶。
  这些配方没有`rate`、`ensureTimes`、`rateItems`、`nTimesAward`或`supplement`，因此不编造保底；
  `ensureCount=-1`，完成次数按真实合成轮次增长。
- 随机结果、材料、奖励与次数属于同一候选，整个批次任一费用/背包/保存失败均不发布部分结果。
  原表给出权重时优先原值；全部候选没有权重时才采用用户批准的等权本地规则。
- 固定客户端把`costItem2`各行当候选数组读取；本地外部JS只对88族平面且完全同值的镜像去除该展示字段，
  保留`costItem`与原始对象。该适配防止材料足够却因`row.length`为空而无法触发合成，不改真实消耗。

## 原生协议

- 模块179939 `CompoundCC.initLogin`按`ComposeTabConfig`的0/10/9/18/19/11页以及装备入口
  无条件查询合成族，不能用主动合成白名单拒绝这一后台读取。
  `session-20261126-174850-42c7dd4a`中有45条`C3/26`，此前38条因此误报“该合成系统尚未开放”。
- `CompoundCC.updateServerData`逐记录更新缓存、不清空全表，因此全族状态可按协议长度分包。
  68族3240条按完整记录拆成两包，正文均不超过65533字节，投入键值对也计入长度。
  不存在的合成族仍拒绝；`C3/20、62、63`继续使用原主动业务白名单和成本、资格校验。

| 消息 | 正文 |
| --- | --- |
| C3/20 | PB `c2sMerge`，tab为required double；主角色、准确费用1/2、已校验selectCosts(slot/index)和配置明确的supplement；无rateItems配置时拒绝rateCosts |
| S3/20 | 六个required字段：roleId/type/tab/index/count/int编码bool isWear；可选clientFlag |
| C3/26 | 原生一个int，指定合成族 |
| S3/26 | int记录数；逐条八int(type/tab/index/mergeCount/ensureCount/isInvestMerged/nTimesCnt/investCount)，再跟investCount组两个int |
| S3/27 | PB type/tab/index/mergeCount/ensureCount/isInvestMerged/nTimesCnt |
| C3/61 | 空PB |
| S3/61 | field1 repeated mergeGroupProto(required group=1、count=2) |
| C3/62 | PB required type/tab/index/investIndex/count |
| S3/62 | PB required type=1/tab=2/index=3；field7 repeated keyValueProto(optional key=1、value=2) |
| C3/63 | PB required type/tab/index |
| S3/63 | PB required type/tab/index/isInvestMerged，字段1..4 |
| S3/50 | 原生int数量，再按comType/subType/id/failTimes/canTuCao五int发送概率配方全量状态 |
| S3/51 | 原生comType/subType/id/failTimes/canTuCao五int；仅概率失败状态改变时发送 |

## 38类操作扩展

本次将登录查询中原来只有状态、没有主动操作的38族全部接入`C3/20`，共5283条配方。
这些族没有`investment`，不伪造投入入口；原有合成族的投入和共享次数继续沿原规则。

静态字段覆盖：`giveItem`5255条、`randomShow`58条（部分同时出现）、`costItem`5271条、
`costItem2`12条、独立`currency`508条、`currency2`0条、`supplement`134条；
`baseRate`31条、`failCost`30条、`processGroup`75条、`nTimesAward`10条、
`properyLimit`12条、`openCond`127条、`hideCond`0条、`limitMerge`568条、`maxCompoundNum`2条。
本次38族不存在未解释的概率材料或投入字段。

| 族 | 类别 | 配方数 |
| --- | --- | ---: |
| 5、6 | 转生材料、麻痹戒指 | 12、49 |
| 22、30、31、32、35 | 哪吒魔装、等级材料、生肖、阴阳五行、八奇技进阶 | 30、15、36、35、32 |
| 36、37、38、40、41 | 盾牌、斗笠、四域命石、仙玉置换、锻造材料 | 127、127、4、7、6 |
| 43、44、45、47 | 圣体玄果、传承精粹、阴阳神装、盘古装备 | 4、4、2、78 |
| 49、50、54、55、61 | 仙环进阶、仙环锻造、天道祖师、龍装阴阳五行、龍装八奇技 | 7、3、72、42、32 |
| 68、70、71、73、76 | 技能纹章、龍御八荒、黄金圣衣、诛仙剑、雷帝材料 | 3240、70、108、7、8 |
| 78、79、80、81、82 | 剑坯、不朽神装、龙神面甲、龙神装备、龙神珍宝 | 105、40、441、32、32 |
| 83、84、86、90 | 飞剑、五行神装、次元兑换、武神至宝 | 4、266、9、8 |
| 102、103、113 | 周天星盘、冥王圣衣、镇狱神器 | 22、113、54 |

五行灵珠另有`ItemComposeCostConfig[33][1]`五条首阶配方，已纳入`C3/20`合成与`C3/26`查询；
更高品质使用已接通的55族，灵珠进阶仍使用32族。不得仅凭“五行”名称开放独立祭坛或副本配方。

### 成本、门槛及实例

- 配方成本和奖励均从固定配置读取，支持材料和货币混排、重复材料行、数量为10/20的产物。
  原生批量上限采用`ComposeBaseConfig.composeLimit`，配方有`maxCompoundNum`时同时受其限制。
- `ComposeConfig.unlockCond`按客户端等级/个人日类型解释；有`sysId`的族须满足真实系统入口；
  `day`、`properyLimit`、`openCond`、`hideCond`及`limitMerge`继续独立检查。
  `levelLimit`、`pointRange`、`supplementAutoCb`等显示/自动勾选字段不变成额外收费条件。
  68族`isJob=101..303`以客户端`ChangeJobCC.getRewardJobArr`规则匹配真实职业分支。
  76族虽无ComposeConfig类别行，仍按固定配方自身条件执行，不制造UI入口条件。
- 49/103族的12条`costItem2`二维记录逐槽处理；多候选槽必须提供一基`slot/index`，
  单候选槽无需提交；缺槽、重复槽、越界、额外资源ID/UID字段均拒绝。
- 134条带`supplement`的配方支持客户端`getCompoundMatArr1`生成的完整清单。
  该字段包含仍支付的原材、货币和替代物，服务端先按实际持有量预留所有原材，
  再按固定映射一比一抵扣真实缺口；替代物仅使用主背包剩余数量。
  货币不可替代；缺项、多付项、无关物品均拒绝。当前原生补材调用为单次，因此带补材请求只允许`count=1`。
- 已穿戴主材料成功升级保留UID、绑定、星数和实例属性；新族背包中的单件主材料同样继承。
  只有配置`isWear`允许且匹配原材料的实例参与；新族只授权第一种主材料，旧龙心保留原有非首项匹配。
  扣同ID辅材时排除准确主实例，防止消费顺序误扣继承对象。
- 102族中`AstrolabeHelper.IsItem`识别的星纹只从专属容器18消费，其他星空宝物和货币沿普通1/8消费；
  仓库不参与。产物由通用物品路由进入其正确容器，不把所有102族产物强制塞入18。

### 概率与本地规则

- 有`giveItem`且无概率定义的配方确定发放；有明确权重的随机表严格用原权重。
  49前六阶、50和76族没有权重的随机候选按用户批准的本地等权规则执行。
- 22族采用`min(10000,baseRate+failRate×本轮失败数)`；成功清零，失败加一。
  `failCost`是失败使用的一套完整替代成本，与正常`costItem`不重复扣除。
  失败时允许消费真实穿戴主材料，原生S3/50、51同步本轮失败数。
- 49/1/7按50%判断是否产出，成功再等权选择两种八重仙环之一；失败按已确认规则扣除完整成本，
  不返还主材料，不产生装备，也不伪造成功动画。
- 78族75条阶段配方虽有`giveItem`，但`processDesc`明确声明概率、`processGroup.times`声明保底。
  每页3..7均按序号使用100%、100%、50%×4、30%×2、20%×2、15%、10%×4；
  达到`times`的那次必定成功。失败保主，只扣辅材和货币；成功升级原主实例，本阶段保底归零。
  三层配方各自保存当前失败进度，客户端`mergeCount`读取该值供`times-progress`显示。
- 79族十条剑甲进阶按UI的5%高阶、95%保留原阶，`nTimesAward.n=20`时第20次必高阶。
  失败保主，只扣辅材和货币；成功将原实例换成`nTimesAward.award`的高阶装备并清零本轮进度。
  其余30条饰品配方为确定产物，继续按原配置执行。
- 所有配方终身成功次数`count`、完成尝试次数`attempts`、当前失败/阶段保底`fail`、投入、共享次数均在角色`Counters`深复制中，
  与扣材发奖同次提交；任何一轮材料、容量或保存失败，外层候选整批丢弃。
  `S3/20.count`只填写该请求真实成功次数；全失败不发成功动画，并通过现有提示及状态差量说明结果。
  吐槽补偿`canTuCao=0`，没有配置依据时不开放C3/52补偿经济。
- `CompoundHelper.Validate(role,config)`核对固定族/页/配方、计数后缀、非负数、成功及本轮失败不超过尝试总数、
  终身限次及必成边界，并核对旧投入位置、数量和完成标记的一致性。旧11族原有成功及投入事实保留，
  不回填其历史尝试次数；存档中不生成伪造的历史尝试。

### 扩展验收

1. 对照上表逐族选至少一条可达配方，覆盖5283条目录查询和成功后的状态更新，68族检查分包和职业分支。
2. 49/103按不同候选逐槽投入；测试同ID两槽、缺槽、重复槽、越界，以及单候选槽省略。
3. 22、31、47、61、81各取一条补材配方，验证原材+替代物+货币总支付量和伪造清单拒绝。
4. 22核对失败递增、成功清零及穿戴主材料失败消耗；49末阶核对失败完整扣费、不发产物。
5. 78覆盖100%、50%、30%、20%、15%、10%及times边界；失败/成功后重登核对同一主UID和阶段进度。
6. 79剑甲核对5%进阶、失败保主、第20次保底、成功后新一轮；其他30饰品不套剑甲概率。
7. 102同时具备容器18星纹和普通宝物，确认分别扣除，不读取仓库或误扣已装备星纹。
8. 同ID多件主辅材料、不同绑定和实例属性、满包、批量中途不足、保存失败均验证候选原子性。

## 装备与587

开放1296..1303、1475..1485；固定槽配置没有taskLimit、fnopenLimit、cost或属性门槛。
1475..1485需当前穿戴槽10的ItemDesc12觉醒神格，该规则来自9200101物品说明。
卸下时仍允许保留背包中的装备，不销毁已获得物品。

`EquipHelper.GetBaseRateBonus(role, config)`返回装备来源587。
调用方将其与衣柜、技能及其它常驻来源合计后传入
`EquipHelper.GetAttributes(role, config, dragonSoulBaseBonus)`。
仅龙魂装备`baseAttr`中的生命、三攻、双防固定值享受`1 + 587/10000`：
类型2、4..21、179、180。专属属性、实例属性、百分比属性、34、172、173及587本身不放大。
该限定范围按本次确认执行，不宣称已与原服战斗实测比对。

## 手工验收

1. 登录后检查本批配方次数、当前轮次投入、共享组状态均恢复。
2. 火龙之心和神格分别在背包、已穿戴两种状态升级，核对UID、材料、面板和外观同步。
3. 龙魂按投入顺序测试，重复投入超额和材料不足应拒绝；合成后重置只开启下一轮。
4. 两条九五至尊途径任一成功后，另一条不能继续合成；重登保持同一次数。
5. 未穿觉醒神格不能穿龙魂；穿戴后可装备11槽，卸下神格仍能卸下龙魂。
6. 对比587为0与20000时龙魂基础固定属性三倍，专属百分比、切割及587自身保持原值。
7. 保存失败后核对背包、次数和投入事实均未发布，成功保存后重登恢复。
8. 88/1/24等五件同材料配方只支付一次完整成本，不能双扣镜像；伪造方案2、重复槽或任意id/count不能少扣。
9. 88/1/48、54、60、66、72、78分别核对高阶/原阶两个真实产物及5/95权重，次数按完成轮次更新，
   不出现未配置的必成保底；批量操作中途材料或背包不足时整批不发布。
10. 39族关联进阶、85/1/4与88/1/22..83分别检查独立成本及投入，不能把攻略20条展示材料视作免费投入事实。

代理未编译、启动、生成协议C#、运行测试或连接数据库；用户构建时由项目原有Protobuf生成流程更新C#。

## 宝石族 8（2026-12-19 第65轮接入）

固定 `ComposeTabConfig[7]`（名称“宝石”）列出 `compTypes:[8]`，`ComposeConfig[8]` 为 `type=3/role=[0,1]/unlockCond=[等级1,个人日1]`，`ItemComposeCostConfig[8]` 共 5 页×11 条=55 条：
火域/水域/金域/木域/土域宝石 2..12 级。每条 `day=1`、`comType=8`，成本为同域低一级宝石×3（2..7级）/×2（8..12级）加 `currency`（index1..4 元宝×5000/10000/15000/20000；index5..11 灵符×3000/6000/10000/15000/20000/30000/50000），产物为 `giveItem` 下一等级宝石×1 且 `bindType=1`；无概率/失败/限购/补材/投资字段。

服务端 `CompoundHelper.Types` 已加入 `8`，复用通用 `Recipe/Costs/RequireRecipe/Merge/Validate` 与 `CompoundHandler` 的 C3/20、S3/20、S3/26、S3/27、登录全量状态与变更增量，不需要新增协议。静音无头实测（`--mute-audio`，客户端 `CompoundCC.sendCompoundData`/`sendServerData`）：tab1/2/3/4/5 五页均成功，含灵符档、批量 count=2、材料不足拒绝与重登持久化；DB `compound:8:*` 计数/扣料/绑定产物/货币全部一致。证据：`analysis/9377/compound-gem8-verification-20261219.json`、`analysis/9377/compound-gem8-20261219/`。

## 仙环图纸族 60（2026-12-19 第66轮接入）

固定 `ComposeTabConfig[14]`（名称“无相仙翁”）列出 `compTypes:[114,59,104,105,106,107,60]`，`ComposeConfig[60]` 为 `type=1/isJob=0/role=[0,1]/firstTab=仙环图纸/secTab=[混元图纸,天道图纸,鸿蒙图纸]/unlockCond=[等级1,个人日1]`（无 `sysId`）。`ItemComposeCostConfig[60]` 共 3 页×1 条=3 条，全部为 `costItem+currency(灵符33)+giveItem` 确定合成、无 `day/openCond/baseRate/failCost/randomShow/investment` 字段：

| 配方 | 成本 | 产物 |
| --- | --- | --- |
| 60/1/1 | 13601 大罗金仙々仙环锻造图×3 + 灵符×5,000,000 | 13602 混元金仙々仙环锻造图×1 |
| 60/2/1 | 13602×3 + 灵符×15,000,000 | 13603 天道准圣々仙环锻造图×1 |
| 60/3/1 | 13603×1 + 300014 仙玉×5000 + 300028 不灭龙魂×50000 + 灵符×30,000,000 | 13604 鸿蒙圣人々仙环锻造图×1 |

服务端 `CompoundHelper.Types` 已加入 `60`，复用通用 `Recipe/Costs/RequireRecipe/Merge/Validate` 与 `CompoundHandler` 的 C3/20、S3/20、S3/26、S3/27、登录全量状态与变更增量，不需要新增协议。静音无头双 Run 实测（`--mute-audio`，客户端 `CompoundCC.sendCompoundData`/`sendServerData`）：三条配方依次成功（含 count=2 批量：13601×9→13602 累计 3 堆→13603→13604）、灵符 80,000,000→20,000,000、元宝保持 60000、材料不足再次提交被拒无副作用；DB `compound:60:1:1 count=3/attempts=3`、`60:2:1=1/1`、`60:3:1=1/1`、13604×1 bind=true、种子全消耗；重登持久化恢复一致。证据：`analysis/9377/compound-ring60-verification-20261219.json`、`analysis/9377/compound-ring60-20261219/`。

## 仙环置换族 51 与充值卡族 107（2026-12-19 第67轮接入）

固定 `ComposeTabConfig[12]`（仙环置换）列出 `compTypes:[51]`，`ComposeConfig[51]` 为 `type=1/isJob=0/role=[0,1]/firstTab=仙环置换/secTab=[武帝→商皇,商皇→武帝]/unlockCond=[等级1,个人日1]`（无 `sysId`）。`ItemComposeCostConfig[51]` 共 2 页×4 条=8 条双向置换、`costItem` 为仙环×1 + 太初玄金 21102×5000/10000/20000/50000、无 `currency`，全部为确定合成、无 `day/openCond/limitMerge/baseRate/failCost/randomShow/supplement/investment` 字段；产物为下一阶仙环×1（默认绑定）：

| 页 | 配方（成本 → 产物） |
| --- | --- |
| 1（武帝→商皇） | 13509×1+21102×5000→13510；13511×1+21102×10000→13512；13513×1+21102×20000→13514；13515×1+21102×50000→13516 |
| 2（商皇→武帝） | 13510×1+21102×5000→13509；13512×1+21102×10000→13511；13514×1+21102×20000→13513；13516×1+21102×50000→13515 |

固定 `ComposeTabConfig[14]`（无相仙翁）`compTypes` 含 `107`，`ComposeConfig[107]` 为 `type=1/isJob=0/role=[0,1]/firstTab=充值卡/secTab=[充值卡,百元充值,千元充值,万元充值]/unlockCond=[等级1,个人日1]`（无 `sysId`）。`ItemComposeCostConfig[107]` 共 4 页 14 条，`costItem+currency+giveItem` 确定合成、无 `day/openCond/limitMerge/baseRate/failCost/randomShow/supplement/investment` 字段；`currency` 含三种资源：`type=1,id=21102` 太初玄金（作为物品由 `RewardHelper.Consume` 消耗，tab1 4 条）、`type=0,id=1` 元宝（tab2 8 条，每条 10000）、`type=0,id=33` 灵符（tab3/4 各 1 条：tab3 2,000,000、tab4 20,000,000）：

- tab1：300205/300206/300207/300208（先天丹/混沌丹/荒古丹/苍天丹）各×100 + 太初玄金×5 → 1 元充值卡 270320×1。
- tab2：270320×100→270326×1；270327×100→×2；270370×100→×3；270322×100→×5；270321×10→×1；270323×10→×2；270335×10→×3；270325×10→×5（均另耗元宝×10000）。
- tab3：270326×10 + 灵符×2,000,000 → 1000 元充值卡 270330×1。
- tab4：270330×10 + 灵符×20,000,000 → 10000 元充值卡 270380×1。

服务端 `CompoundHelper.Types` 已加入 `51`、`107`，复用通用 `Recipe/Costs/RequireRecipe/Merge/Validate` 与 `CompoundHandler` 的 C3/20、S3/20、S3/26、S3/27、登录全量状态与变更增量，不需要新增协议。静音无头双 Run 实测（`--mute-audio`，客户端 `CompoundCC.sendCompoundData`/`sendServerData`，testuser01 注入 13509/13510/13512/13514/13516 各 1、太初玄金 100000、300205/300208×100、270327×100、270326×8、270330×9，元宝 60000、灵符 22,000,000）：族 51 正向 51/1/1、反向 51/2/2 与 51/2/4 成功并扣太初玄金、材料不足拒绝无副作用；族 107 依次验证太初玄金 currency（tab1/1、tab1/4）、元宝 currency（tab2/2）、灵符 currency（tab3/1、tab4/1）全部成功、材料不足拒绝；DB `compound:51:1:1/51:2:2/51:2:4` 与 `compound:107:1:1/1:4/2:2/3:1/4:1` 各 count=1/attempts=1，产出 13510 新堆 bind=true、13511×1、13515×1、270320×2、270380×1 bind=true，种子全消耗、太初玄金余 34990、元宝 50000、灵符 0；重登持久化恢复一致且再次拒绝无副作用。证据：`analysis/9377/compound-ring51-107-verification-20261219.json`、`analysis/9377/compound-ring51-107-20261219/`。

仍未接入的 `ComposeConfig` 族（29 个，后续逐族核对入口/字段）：合成页 13 个编号 1401 条（3,18,26,94,95,96,97,98,99,100,101,112,122；其中族 26 因 51 个物品 ID 缺失暂缓）；非 `ComposeTabConfig` 独立入口 16 族 475 条（13,52,62,63,64,65,66,67,108,115,116,117,118,119,120,121）需先核对客户端入口/协议，不臆造开放。另 `ItemComposeCostConfig[89]` 有 12 条带 `cond` 配方（cond 含 type18 与 type70，当前 `GameplayConditionHelper` 未接入 type70）但不在当前 29 族 `ComposeConfig` 清单中，入口与条件语义待核对。

### 暂不接入：大陆探索专用族 26（配置源缺失核对）

`ComposeTabConfig[5]`（大陆探索专用）列出 `compTypes:[26]`，`ComposeConfig[26]`（type=2/role=[0,1]/secTab=[大陆神兵]/unlockCond 等级1/个人日1、无 sysId），`ItemComposeCostConfig[26]` 1 页 136 条（124 条 costItem + 12 条 costItem2 选材、day=1/limitMerge=1、全部 giveItem 确定合成）。核对时发现其成本与候选槽位引用了 51 个不在本地 `ItemConfig` 的 type=1 ID：`401505,401503,402005,1007112,1006112,1005112,1004112,1003112,1002112,402003,402505,1007114,1006114,1005114,1004114,1003114,1002114,402503,403205,1007117,1006117,1005117,1004117,1003117,1002117,403203,404005,1007120,1006120,1005120,1004120,1003120,1002120,1001120,1000120,404003,404505,1007123,1006123,1005123,1004123,1003123,1002123,404503,405005,1007126,1006126,1005126,1004126,1003126,1002126,405003`（例如 `26/1/30` 槽2 的 `1007112..1002112`、槽3 `402003`，`26/1/85` 单槽 `1007112..1000120` 类转装装备）。这些物品无法在本地背包正常持有/选取，因此本轮不开放 26 整族，待核对配置源/补齐物品后再评估；不臆造开放。

## 紫阳真人“稀有道具”族 75（2026-12-19 第68轮接入）

固定 `ComposeTabConfig[17]`（名称“紫阳真人”）列出 `compTypes:[75]`，`ComposeConfig[75]` 为 `type=1/isJob=0/role=[0,1]/firstTab=稀有道具/secTab=[稀有道具]/unlockCond=[等级1,个人日38]`（无 `sysId`）。`ItemComposeCostConfig[75]` 共 1 页 3 条，全部 `day=38/comType=75/isCompoundSelecte=1`、有 `giveItem` 确定产物；无 `randomShow/baseRate/failRate/failCost/supplement/investment/limitMerge/limitMergeGroup/openCond/hideCond/properyLimit` 字段，全部物品与货币在 `ItemConfig` 中可核对：

| 配方 | 成本 | 产物 |
| --- | --- | --- |
| 75/1/1 | 283017（30000级等级丹）×3 + 10020 九霄雷髓×200 | 283018（35000级等级丹）×1 |
| 75/1/2 | 281111（等级提升50级）×1 + 灵符(33)×500,000 | 283018（35000级等级丹）×1 |
| 75/1/3 | 281104（等级提升100级）×1 + 灵符(33)×1,000,000 | 283018（35000级等级丹）×2 |

服务端 `CompoundHelper.Types` 已加入 `75`，复用通用 `Recipe/Costs/RequireRecipe/Merge/Validate` 与 `CompoundHandler` 的 C3/20、S3/20、S3/26、S3/27、登录全量状态与变更增量，不需要新增协议。`RequireRecipe` 同时核对配方 `day=38` 与 `ComposeConfig[75].unlockCond`（等级1/个人日38），未达第 38 个人开服日时 C3/20 被拒且无任何副作用；达标后三条配方按确定成本/产物/灵符货币执行，重复在材料耗尽后拒绝，重登持久化。静音无头三阶段实测（`--mute-audio`，角色 `RoleInfo.CreatedAt` 注入个人第 38 天）覆盖未开放拒绝、三条配方成功与扣费、材料不足拒绝、DB 计数与重登持久化。证据：`analysis/9377/compound-t75-verification-20261219.json`、`analysis/9377/compound-t75-20261219/`。

## 无相仙翁“仙翁自选/鎏金仙玉/生肖觉醒/创灭材料”族 104/105/106/114（2026-12-19 第69轮接入）

固定 `ComposeTabConfig[14]`（无相仙翁）`compTypes:[114,59,104,105,106,107,60]`；四族 `ComposeConfig` 均为 `type=1/isJob=0/role=[0,1]/unlockCond=[等级1,个人日1]`（无 `sysId`），`ItemComposeCostConfig` 共 12 条确定合成（`giveItem` 固定产物、无概率/限购/补材/投资字段），全部物品与货币在本地 `ItemConfig`/`MoneyConfig` 可核对：

| 族 | 配方 | 成本 | 产物 | 门槛 |
| --- | --- | --- | --- | --- |
| 104 仙翁自选 | 104/1/1 | 13427 天道神装碎片×25 + 300014 仙玉×1000 | 13430×1 | openCond type21 物品165≥15 |
| 104 | 104/2/1 | 13427×50 + 300014×3000 | 13429×1 | openCond 物品165≥15 |
| 104 | 104/3/1 | 13427×30 + 300014×1200 | 13428×1 | openCond 物品165≥15 |
| 105 鎏金仙玉 | 105/1/1 | 300014×100 + 灵符(33)×100,000 | 300016 鎏金仙玉×1 | `day=8` + openCond type65 range[15,999]（165） |
| 106 生肖觉醒 | 106/1/1 | 616001 生肖宝玉×200 + 灵符×1,500,000 | 13451 化神丹×1 | 无附加条件 |
| 106 | 106/2/1 | 13451×10 + 灵符×1,000,000 | 21406 生肖觉醒石×1 | openCond 物品165≥18 |
| 114 创灭材料 | 114/1/1 | 320001 渡劫破妄符×8 + 灵符×100,000（costItem 内混合） | 800201 创世龙血×1 | openCond 物品165≥18 |
| 114 | 114/1/2 | 300016×2 + 灵符×100,000 | 800201×1 | openCond 物品165≥18 |
| 114 | 114/2/1 | 300032 封神々圣之本源×1000 + 灵符×100,000 | 800202 灭界龙血×1 | openCond 物品165≥18 |
| 114 | 114/2/2 | 300014×1 + 21102 太初玄金×2 | 300032×2 | openCond 物品165≥18 |
| 114 | 114/3/1 | 800204 创灭法则神石碎片×5 + 灵符×200,000 | 800203 创灭法则神石×1 | openCond 物品165≥18 |
| 114 | 114/3/2 | 300015 赤火仙玉×10 + 灵符×200,000 | 800203×1 | openCond 物品165≥18 |

`openCond` 的 type21（`Appearance(165)=max(1,Counters["mainland:land"])`）与 type65 range 由 `GameplayConditionHelper` 真实条件执行器判定；配方 `day=8` 由 `RequireRecipe` 个人开服日核对。服务端 `CompoundHelper.Types` 已加入 `104,105,106,114`，复用通用 `Recipe/Costs/RequireRecipe/Merge/Validate` 与 `CompoundHandler` 的 C3/20、S3/20、S3/26、S3/27、登录全量状态与变更增量，不需要新增协议。静音无头三阶段实测（`--mute-audio`）覆盖：个人日3/大陆1 时受条件限制的 11 条全部被拒且无副作用、106/1/1 无门槛成功；个人日8/大陆18 时 12 条全部成功并核对成本/产物/灵符；材料耗尽拒绝；重登持久化。证据：`analysis/9377/compound-sect104-114-verification-20261219.json`、`analysis/9377/compound-sect104-114-20261219/`。

## 无相仙翁“麻痹兑换”族 59（2026-12-19 第70轮接入）+ 麻痹特戒 119 槽支持

固定 `ComposeTabConfig[14]`（无相仙翁）`compTypes` 含 `59`；`ComposeConfig[59]={isJob:0,role:[0,1],unlockCond:[等级1,个人日1],firstTab:'麻痹兑换',secTab:['赤火仙玉','仙玉','邪灵结晶','修罗麻痹'],id:59,rpShow:0,type:1}`（无 `sysId`）。`ItemComposeCostConfig[59]` 共 4 页×1 条=4 条，全部 `giveItem` 固定产物、无随机/概率/失败/补材/投资/限购字段：

| 配方 | 成本 | 产物 | 门槛 |
| --- | --- | --- | --- |
| 59/1/1 | 206001 1阶麻痹戒指×1 + 21102 太初玄金×500 | 300015 赤火仙玉×8 | `day=15` |
| 59/2/1 | 206001×1 + 21102×500 | 300014 仙玉×500 | `day=15` |
| 59/3/1 | 206001×1 + 21102×1000 | 21144 大型邪灵结晶×1 | `day=15` |
| 59/4/1 | 206001×20 + 300014×5000 | 1111111 1阶·修罗々麻痹戒指×1 | `openCond [[{type:18,id:119,value:51}]]`、`dontCheckBetter=1`、`isRed=1`、无 day |

- `openCond` 的 type18=`MapEnterCondType.posRank`：客户端读取 `getEquipByPos(role,id).item.itemConfig.itemRank >= value`；服务端 `GameplayConditionHelper` 此前已按 `EquippedRank(role,config,id)` 实现。`EquipTypeConfig[119]={name:'麻痹特戒',pos:119,limitLv:50,cdLimitLv:50,limitName:'修罗麻痹戒指',cdLimitTip:'修罗麻痹戒指无法脱下且只能穿戴最高阶的戒指'}`；1111111 在 `ItemConfig` 中 `itemRank=51`（206001 为 `itemRank=1`），均属 `EquipConfig` 装备类（每实例 `count=1`）。
- 根因与补齐：服务端 `EquipHelper.SupportedPositions` 原先不含 119（`BagHelper.Validate` 会拒绝已穿戴槽 119，`EquipHandler` 也不下发该槽状态），且 `EquipHelper.Change` 对含 `cdLimitLv` 的槽位一律抛“该部位的解锁或穿脱规则尚未实现”。本轮补齐 `SupportedPositions` 加入 119，并在 `Change` 中按客户端 `checkCdMaxPos` 实现 cdLimitLv 规则：当前槽装备品阶 > `cdLimitLv` 时不可卸下，只允许换入品阶 >= 当前品阶的装备，否则抛出 `cdLimitTip`；`cost` 槽位仍拒绝。`CompoundHelper.Types` 新增 `59`。
- 静音无头三阶段实测（`--mute-audio`，testuser01 Id=1，测试服务临时 Port=9403，独立 profile；fixture `206001×25` 独立实例、`21102×2000`、`300014×5000`，元宝 60000、灵符 74000）：Phase A 个人日3 四条全部被拒无副作用；Phase B 个人日15 未穿戴 rank>=51 时 59/1/1、59/2/1、59/3/1 成功（1508/1491/1604ms），59/4/1 被 openCond 拒绝、材料耗尽再提交被拒无副作用（期间客户端 autowear 自动把 206001 穿入槽119，断言按持有量核对）；Phase C 在持久化状态上预置 1111111（itemRank=51）穿戴槽119 后重登，59/4/1 成功（1882ms，扣 206001×20 与 300014×5000，产出绑定 1111111），再提交材料耗尽被拒无副作用；DB 8 个计数键各 count=1/attempts=1、产出绑定、种子消耗、重登一致。证据：`analysis/9377/compound-sect59-verification-20261219.json`、`analysis/9377/compound-sect59-20261219/`。
- 未完成（不虚报）：未做 127/12 协议下 1111111 手动穿戴/卸下与 cdLimitLv 卸下拒绝/高阶替换的黑盒实测；1111111 `ItemConfig.cond=[[{id:56,type:48}]]` 需章节任务领取前置，未在正常穿戴路径验证；剩余 32 族未接入。

## 生肖化神族 53（4阶）/87（5阶）（2026-12-19 第71轮接入）

固定 `ComposeTabConfig[13]`（生肖化神）`compTypes:[53,87]`；`ComposeConfig[53]={type:2,isJob:0,role:[0,1],sysId:713,firstTab:'生肖化神',secTab:['[化神]·4阶'],unlockCond:[等级1,个人日1]}`、`ComposeConfig[87]` 同结构 `sysId:941`、`secTab:['[化神]·5阶']`。`ItemComposeCostConfig[53][1]`、`[87][1]` 各 12 条（子鼠..亥猪，槽位 135..146）：

| 族 | 配方 | 成本（costItem） | 失败成本（failCost） | 概率 | 门槛/产物 |
| --- | --- | --- | --- | --- | --- |
| 53 | 53/1/1..12 | 400301..400312（3阶）×1 重复两行 + 13451 化神丹×1 + 灵符×500,000 | 400301..400312×1 + 13451×1 + 灵符×500,000（消耗穿戴主装备1件） | `baseRate=1000`（10%），`failRate=500`（每失败+5%，第19次必成） | `day=1`、`isWear=1`、`cond=[[{type:18,id:135..146,value:3}]]`、`supplement={400301..400312:[280403,320803]}`、`supplementAutoCb={suitId:9,lv:3}` → `giveItem 400401..400412`（4阶） |
| 87 | 87/1/1..12 | 400401..400412（4阶）×1 + 13451×3 + 灵符×1,500,000 | 13451×3 + 灵符×1,500,000（不含主材料，失败保留主装备） | `baseRate=500`（5%），`failRate=100`（每失败+1%，第96次必成） | `day=1`、`isWear=1`、`cond=[[{type:18,id:135..146,value:4}]]` → `giveItem 400501..400512`（5阶） |

- 客户端依据：`ZodiacAwakeBasePanel.updateView` 用 `cond`（`getPassCondIndex`/`getEnterCondList`）检查槽位已穿戴品阶并显示 `condTipsImgArr`，`awakeImg.visible` 按槽位装备 `itemRank >= giveItem.itemRank` 判断；`CompoundCC.getCompoundMatArr1` 在 `ClientDataKey.compoundSupplement=336` 勾选时按 `supplement` 映射生成补材清单；`getCanCompoundNum`/`getHaveCount` 对 `ComposeConfig.type=2`（`CompoundType.BaseEquip`）把穿戴同 ID 装备计入持有量。
- 开放系统：`OpenSystemConfig[713]`（生肖化神，`openlevel=1/openday=1/propLimitInfo=[{id:165,type:">=",value:15}]`）与 `[941]`（同结构 `value:17`）；物品 165 为 `Appearance(165)=max(1,Counters["mainland:land"])`。`GameplaySystemHelper.Refresh` 已纳入 713/941 真实评估。
- 服务端改动：`CompoundHelper.Types` 新增 53、87；`RequireRecipe` 增加 `cond` 条件执行（已接入族仅 53/87 带 `cond`）；`FailCostKeepsMain` 判断 `failCost` 不含主材料时失败保主（87 保主，53 失败消耗穿戴主装备）；`FailureCosts`/`FailurePayment` 处理 53 勾选补材时客户端清单基于原成本而失败成本为子集的情况（先验证清单对原成本合法，再按失败成本原材优先+映射补材计算实际支付）。
- 静音无头四阶段实测（`--mute-audio`，testuser01 Id=1，测试服务临时 Port=9404，独立 profile；证据 `analysis/9377/compound-zodiac53-87-verification-20261219.json`、`analysis/9377/compound-zodiac53-87-20261219/`）：
  1. Phase A（land=1，个人日3）：`isSysOpen(713/941)=false`，53/87 提交均被拒且无副作用，DB 无 compound 键。
  2. Phase B（land=17，总持有 400301=1 仅穿戴）：未穿戴时 53/87 均被 `cond` 拒绝；穿戴 3 阶 400301 后 87 仍被 `cond`（rank3<4）拒绝；勾选补材 336 后 `getCompoundMatArr1` 生成 `[400301×1,280403×1,13451×1,灵符×500000]`，本次失败分支：消耗穿戴 400301×1 + 13451×1 + 灵符 500,000，补材 280403 不扣，失败次数 0→1、无成功次数；DB `compound:53:1:1:fail=1/attempts=1`、槽135 清空。
  3. Phase C（land=17，穿戴 400301+背包 31 件）：53 先失败 1 次（扣穿戴主装备+13451+灵符、fail 1）后重新穿戴下一件成功（槽135→400401 rank4、UID 保留、扣 400301×2+13451+灵符、count=1/fail 清零）；随后 87 连续失败 9 次（每次扣 13451×3+灵符 1,500,000、槽135 保持 400401 同 UID、fail 递增）后成功（槽135→400501 rank5、同 UID、count=1/fail 清零）；材料不足再提交 87 被拒无变化。
  4. Phase D 重登（保留 DB 新 profile）：`sendServerData(53/87)` 前后一致，槽135 400501、process 53/87 均 1、fail 均 0、400301×29、13451×368、灵符 284,000,000，与 Phase C final 完全一致；DB `compound:53:1:1 count=1/attempts=2`、`compound:87:1:1 count=1/attempts=10`，equipped135 `400501(uid4194352)`（初始穿戴 400301 uid4194351 在 53 首次失败时消耗；重新穿戴的 uid4194352 经 53→400401→87→400501 连续保留 UID），`400301` 余 29 件（uid4194354..4194382），OpenSystems 含 713/941。
- 未完成（不虚报）：53 补材路径仅实测到失败分支（成功分支由 Phase C 非补材成功覆盖，补材+成功组合未单独命中）；53/87 其余 11 条生肖配方共用同构配置仅核对配置未逐条提交；89 族（12 条 cond）入口待核对；剩余 32 族未接入。

## [剑神]永恒〆飞剑族 69/72/74（2026-12-19 第72轮接入）

固定 `ComposeTabConfig[16]`（名称“[剑神]永恒〆飞剑”，`compSkin=SimpleCompoundMakePanelSkin`）列出 `compTypes:[69,72,74]`，三族在 `ItemComposeCostConfig` 中各仅 1 条配方，共 3 条：

| 族 | 配方 | 门槛（ComposeConfig.unlockCond） | 成本 | 产物 |
| --- | --- | --- | --- | --- |
| 69 永恒〆飞剑 | 69/1/1 | 等级1、个人日1 | 2041004×1 + 2041005×1 + 2041006×1 + 300015×120 + 灵符(33)×28,880,000 | 2050108 [剑神]永恒〆飞剑×1 |
| 72 九天帝尊〆甲 | 72/1/2 | 等级27000、个人日1 | 2041101×1 + 2041102×1 + 2041103×1 + 2030109×1 + 300015×200 + 270330×2 | 2050109 [剑神]九天帝尊〆甲×1 |
| 74 永恒〆葫芦 | 74/1/2 | 等级1、个人日38 | 2041301×1 + 2041302×1 + 2041303×1 + 2030111×1 + 300015×300 + 270330×3 | 2050110 [剑神]永恒〆葫芦×1 |

- 三条均为 `giveItem` 确定合成，无 `baseRate/failRate/failCost/supplement/investment/limitMerge/limitMergeGroup/openCond/hideCond/properyLimit/randomShow/costItem2/currency2/currency/isWear` 字段；`chooseCostItemTxt`（分别“放入寂灭沉默十一阶神降盔.链.甲”“放入寂灭沉默十二阶圣耀戒.靴.带”“放入寂灭沉默十三阶渊龙剑.镯.护膝”）经固定主包核对仅作为展示提示（`sMergeDesc.textFlow`、`MainlandWeaponBaseWin.getCompoundConfig` 描述项），不生成选材槽，客户端 `selectCosts` 为空。
- 成本装备 2041004..2041006（剑仙 107 阶，pos 1089/1085/1084）、2041101..2041103（108 阶，pos 1083/1078,1079/1077）、2030109（特殊沉默灭世-戒 209 阶，pos 690,691）、2041301..2041303（109 阶，pos 1082/1088/1080,1081）、2030111（面罩 210 阶，pos 121）在 `EquipConfig` 中属装备类（每实例 count=1）；产物 2050108/2050109/2050110 为剑神 307/308/309 阶装备（EquipConfig 装备类），`RewardHelper.Apply` 默认绑定进主背包；300015 赤火仙玉、270330 1000元充值卡为可堆叠普通物品，灵符 type=0,id=33 货币。
- 服务端改动：`CompoundHelper.Types` 新增 `69,72,74`（注释说明）；复用 `Recipe/Costs/RequireRecipe/Merge/Validate` 与 `CompoundHandler` 的 C3/20/S3/20/S3/26/S3/27/登录全量状态/变更差量/存档校验，不需要新增协议或配置。`RequireRecipe` 的 `ComposeConfig.unlockCond` 已按 type1（`ExpHelper.DisplayLevel`）与 type2（`PersonalOpenDay`）评估；无 `baseRate` 走必成分支；无 `failCost` 无失败扣费；多件装备成本按 `RewardHelper.Consume` 合并后从主背包/乾坤袋（EquipSlot<0）扣除。
- 静音无头三阶段实测（`--headless=new --mute-audio --disable-gpu`，`__localAudioMuted=true`，testuser01 Id=1 1000级道士 Job=3，测试服务临时 Port=9405，PID 3808/22004/15376，profile r72-profile-9435/9436/9437）：
  1. Phase A（CreatedAt=1797504144 个人日3，ExtraLevel=0，PID 3808）：`tab16.compTypes=[69,72,74]`；初始背包 11 件装备各 1 + 300015=620 + 270330=5，元宝 60000/灵符 28,980,000；69/1/1 成功（1202ms，扣 2041004/5/6 + 300015 620→500 + 灵符→100,000，产绑定 2050108×1，process 69=1）；72/1/2 被等级 27000 门槛拒（2088ms）、74/1/2 被个人日 38 门槛拒（1811ms）、69 材料耗尽再提交被拒（1806ms）均无副作用；checks 全 true、exceptions/consoleErrors=[]（仅 favicon 404）；DB StateLen=98364、CreatedAt=1797504144、ExtraLevel=0、compound:69:1:1 count=1/attempts=1、2050108(uid4194364,idx19,bindtrue)、itemCount=43、NextItemUid=4194365、灵符100000/元宝60000。
  2. Phase B（CreatedAt=1794412800 个人日38、ExtraLevel=28000 显示等级29000，PID 22004）：`openDayAddOne=38`；69/1/1（1266ms）、72/1/2（1283ms）、74/1/2（1433ms）依次成功，2041004..2041303 与 2030109/2030111 全消耗、300015 620→0、270330 5→0、灵符→100,000、元宝60000 不变，产物 2050108/2050109/2050110 各 1，process 全 1；材料耗尽再提交 69/72/74 均拒（1809/1813/1826ms）无变化；checks 全 true、exceptions/consoleErrors=[]；DB StateLen=97487、CreatedAt=1794412800、ExtraLevel=28000、compound:69:1:1/72:1:2/74:1:2 各 count=1/attempts=1、产物 uid4194364/65/66 idx19/20/21 bindtrue、itemCount=35、NextItemUid=4194367、货币60000/100000。
  3. Phase C（停 PID 22004 → WMI 重启 PID 15376 保留 DB，新 profile r72-profile-9437）：`openDayAddOne=38`，产物各1、材料全0、灵符100000/元宝60000、process 69/72/74 全1、fail 均0；`sendServerData(69/72/74)` 前后快照一致；再次提交 69/72/74 均拒（1935/1934/1985ms）无副作用；checks 全 true、exceptions/consoleErrors=[]；DB 与 Phase B 完全一致。
- 未完成（不虚报）：未做 `SimpleCompoundMakePanelSkin` 原生面板人工点击（本轮为客户端协议+配置核对+静音无头实测）；未单独测试成本装备位于乾坤袋(BagType=8)或已穿戴槽位时的边界；族 89（12 条 cond，含 type18 与 type70，当前 `GameplayConditionHelper` 未接入 type70）入口/语义待核对；剩余 29 族未接入（合成页 13 个编号 1401 条：3,18,26,94,95,96,97,98,99,100,101,112,122，其中 26 因 51 物品 ID 缺失暂缓；非 ComposeTabConfig 16 族 475 条：13,52,62,63,64,65,66,67,108,115,116,117,118,119,120,121）。证据：`analysis/9377/compound-swordgod69-72-74-verification-20261219.json`、`analysis/9377/compound-swordgod69-72-74-20261219/`。


## 麻痹合成族 112（2026-12-19 第73轮接入）

固定 `ComposeTabConfig[24]={id:24,name:'麻痹合成',compTypes:[112]}`；`ComposeConfig[112]={isJob:0,role:[0,1],secTab:['麻痹合成'],unlockCond:[{value:1,type:1},{value:1,type:2}],id:112,rpShow:1,type:2,firstTab:'麻痹合成'}`（无 `sysId`）。

| 配方 | 成本 | 产物 | 字段 |
| --- | --- | --- | --- |
| 112/1/1 | 206001 1阶麻痹戒指×20 + 300014 仙玉×5000 | 1111111 1阶·修罗々麻痹戒指×1 | tab=1/index=1/comType=112/isWear=1/ypShow=0/needNextJump=1/isRed=1 |
| 112/1/2 | 1111111×1 + 1111111×1 + 300016 鎏金仙玉×50 | 1111112 2阶·修罗々麻痹戒指×1 | 同上（两条同 ID 主材由 RewardHelper.Consume 合并扣除） |
| 112/1/k（k=3..50） | 1111110+(k-1)（k-1 阶）×1 + 1111111×1 + 300016×50 | 1111110+k（k 阶，1111113..1111160）×1 | 同上；`openMap` 仅 index 3/6/10 带值 |

- 全部 50 条仅含字段 `tab/thirdTab/index/giveItem/costItem/comType/isWear/ypShow/needNextJump/isRed`（各 50 次）与 `openMap`（3 次：index3 `{jump:2466,desc:'修罗龙渊·抵抗'}`、index6 `{jump:2467,desc:'修罗龙渊·长效'}`、index10 `{jump:2468,desc:'修罗龙渊·韧性'}`），无 `randomShow/baseRate/failRate/failCost/supplement/investment/limitMerge/limitMergeGroup/openCond/cond/hideCond/properyLimit/costItem2/currency/day/showLevel/showZs/isJob` 字段。
- 客户端主包核对：`onPostCompound` 成功后取 `ItemComposeCostConfig[112][tab][_curId+1]`，若存在且 `needNextJump` 且 `cc.isMeetGoodShow(n)` 时把当前展示切到下一条（`nJump=true`），仅 UI 自动选中下一配方；`getUnlockInfo` 读取 `openMap.jump/desc` 作为解锁进度提示/跳转，不参与合成资格判定。
- 物品：1111111..1111160 在 `ItemConfig` 存在、`itemRank=51..100`、`descIndex=111112`、`ItemDescConfig[111112].pos` 含 119、`EquipConfig` 存在；1111111 另带 `cond=[[{id:56,type:48}]]`；`EquipTypeConfig[119]` 麻痹特戒 `pos=119/limitLv=50/cdLimitLv=50/cdLimitTip='修罗麻痹戒指无法脱下且只能穿戴最高阶的戒指'`；206001（1阶麻痹戒指 rank1）、300014/300016（仙玉/鎏金仙玉 overlay 99999999）均存在。
- 服务端改动：`CompoundHelper.Types` 新增 `112` 并补注释；复用 `Recipe/Costs/RequireRecipe/Merge/Validate` 与 `CompoundHandler` 的 C3/20/S3/20/S3/26/S3/27/登录全量状态/变更差量/存档校验，无新增协议/配置/类。`ComposeConfig.unlockCond` 等级1/个人日1 由 `ComposeRoleAllowed` 执行，无 `baseRate` 走必成分支；`isWear=1` 且装备产物走 `MergeEquipment` 主实例继承（保留 UID；槽119 1111111→1111112→1111113 与 1111159→1111160 已实测）。
- 静音无头两阶段实测（`--headless=new --mute-audio --disable-gpu`，`__localAudioMuted=true`，testuser01 Id=1 1000 级道士，测试服务临时 Port=9406，PID 21216/13012，profile r73-profile-9435/9436）：
  1. Phase A（个人日3/ExtraLevel=0，PID 21216）：50/50 配方与 1111111..1111160 物品/EquipTypeConfig[119] 核对通过；112/1/1 成功 1555ms（206001 20→0、300014 5000→0、1111111 背包 3→4、槽119 保持1111111 rank51）；112/1/2 成功 1289ms（槽119 1111111→1111112 rank52 保留 UID、背包1111111 4→3、300016 150→100）；112/1/3 成功 1191ms（槽119 1111112→1111113 rank53、背包1111111 3→2、300016 100→50）；112/1/5 与 112/1/1 材料不足拒绝（1910/1916ms）无副作用；checks 全 true、exceptions/consoleErrors=[]（仅 favicon 404）；DB StateLen=97374、compound:112:1:1/1:2/1:3 各 count=1/attempts=1、槽119=1111113(uid4194376 bindtrue)、1111111×2(uid4194374/75)、300016×50(uid4194372)、itemCount=36、NextItemUid=4194377、货币 60000/74000。
  2. Phase B 重登（保留 Phase A DB，槽119 预置 1111159 rank99 并把 1111113 移回背包 idx19，另注入 1111111×2+300016×50，PID 13012）：sendServerData(112) 前后一致；112/1/4 成功 2513ms（背包1111113→1111114 bindtrue、1111111 4→3、300016 100→50）；112/1/50 成功 1492ms（槽119 1111159→1111160 rank100 保留 UID、1111111 3→2、300016 50→0）；112/1/50 与 112/1/2 材料耗尽拒绝无副作用；checks 全 true、exceptions/consoleErrors=[]（仅 favicon 404）；DB StateLen=97490、compound:112:1:1/1:2/1:3/1:4/1:50 各 count=1/attempts=1、1111114 uid4194376 idx19 bindtrue、1111111×2 uid4194374/75、1111160 uid4194377 槽119 bindfalse、itemCount=36、NextItemUid=4194381、货币 60000/74000。
  3. 过程说明：首次 Phase B 夹具注入 300016×100 叠加 Phase A 余 50 共 150，脚本预期写错（期望 112/1/2 拒绝但实际合法成功，服务端行为正确）；留档 phaseB-firstrun-fixture-count-client.json/.png 不作验收，修正夹具注入 50（总量100）并恢复基线重跑两阶段全部通过。
- 未完成（不虚报）：50 条配置全核对但仅代表实测 5 条（112/1/1、1/2、1/3、1/4、1/50），其余 45 条同构未逐条提交；未做原生“麻痹合成”面板人工点击/截图；未单独实测 needNextJump 自动选中下一配方 UI 与 openMap 2466/2467/2468 跳转；1111111 cond 章节前置未走正常穿戴路径（夹具预置槽119）；127/12 下手动穿戴/卸下与 cdLimitLv 卸下拒绝/高阶替换黑盒实测仍待（原 59 族未完成项）；剩余 28 族未接入（合成页 12 个编号 1351 条：3,18,26,94,95,96,97,98,99,100,101,122，其中 26 因 51 物品 ID 缺失暂缓；非 ComposeTabConfig 16 族 475 条：13,52,62,63,64,65,66,67,108,115,116,117,118,119,120,121）；族 89（12 条 cond 含 type18/type70）入口待核对；下一轮优先 94-101 帝器炼制 1238 条。证据：`analysis/9377/compound-sect112-verification-20261219.json`、`analysis/9377/compound-sect112-20261219/`。

## 帝器炼制族 94-101（2026-12-19 第74轮接入）+ 极道帝器系统 986

固定 `ComposeTabConfig[21]={id:21,name:'帝器炼制',helpId:194,compSkin:'DiqiCompoundSkin',compTypes:[94,95,96,97,98,99,100,101]}`；8 族 `ComposeConfig` 均 `type=1/isJob=0/role=[0,1]/sysId=986/unlockCond=[{value:1,type:1},{value:8,type:2}]`（等级 1、个人日 8），`rpShow=0`。`ItemComposeCostConfig` 共 **1240 条**（94-99 各 200、100 共 38、101 共 2）：

| 族 | 页/条数 | 成本 | 产物 | 字段/门槛 |
| --- | --- | --- | --- | --- |
| 94 紫品帝器 | 20 页×10 = 200 | 每 tab index1/2：极道帝晶 3100012..3100031（按 tab20→tab1 顺序）×10 + 灵符 20,000；index3..10：帝晶 3100032..3100051（按 tab20→tab1）×10 + 灵符 10,000 | 3000001..3019010（1..20 阶紫品帝器装备，太皇斩道剑/九黎封天图/万物鼎/吞天罐/恒宇炉等） | `useServerDay=986`、`day` 阶梯 1,64,78,...,316（每阶 10 行）、`ypShow=2/isRed=1`；无概率/失败/补材/投资/限购/条件/货币字段 |
| 95 橙品 / 96 红品 / 97 金品 帝器 | 各 20 页×10 = 200 | `costItem2` 3 槽：槽1/2 各选 1 件前品质帝器装备（每族 40 行 2 候选槽×2 + 160 行 8 候选槽×2）；槽3 灵符 20,000/20,000/40,000 | 3019101../3019201../3019301..（同阶下一品质装备） | `chooseCostItemTxt` 仅 UI 提示、`helpId=242`；`useServerDay=986`、day 同 94 |
| 98 幻彩 / 99 绚彩 帝器 | 各 20 页×10 = 200 | `costItem2` 4 槽：槽1/2 同为前品质帝器装备候选（40 行 2 候选、160 行 8 候选）；槽3 普通物品（98=3100006 [极道]万物源气×20；99=3100010 [极道]混沌仙珍×20）；槽4 灵符 100,000/200,000 | 3019401../3019501..（同阶下一品质装备） | 同上；全部 `giveItem` 确定 |
| 100 帝晶互换 | 2 页×19 = 38 | 固定 `costItem` 单件帝晶：`100/1/1` 3100031(20阶极道帝晶)→3100030(19阶极道帝晶)…；`100/2/19` 3100033(2阶帝晶)→3100032(1阶帝晶) 等 | 下一阶帝晶（普通可堆叠） | `isCompoundSelecte=1/countShow=1` 仅客户端数量弹窗与显示；`useServerDay=986`、`day=1,64,...,302`（每值 2 行） |
| 101 源气合成 | 1 页×2 | `101/1/1` 3100008 [极道]万物源气碎片×5 + 灵符 1,000,000；`101/1/2` 3100009 万物源气碎片×5 + 灵符 500,000 | 3100006 [极道]万物源气×1 / 3100007 万物源气×1 | 无 `day/useServerDay`（ComposeConfig 个人日 8 + sysId986 约束）、`isRed=1` |

- 1240 条均无 `randomShow/baseRate/failRate/failCost/supplement/investment/limitMerge/limitMergeGroup/openCond/cond/hideCond/properyLimit/currency/currency2/processGroup/nTimesAward/costItem3`；全部 `giveItem` 与 `costItem/costItem2` 中 type=1 物品在本地 `ItemConfig` 存在，94-99 产物与装备候选均在 `EquipConfig`（装备类每实例 1 件），100/101 为可堆叠普通物品；缺失 0（客户端 Phase B `cfgCheck` 逐行核对 1240 条、`bad=0/itemBad=0/spotBad=[]`）。
- **系统 986 与客户端依据**：`OpenSystemConfig[986]={funName:'极道帝器',openlevel:1,openday:50,openzs:0,opencheck:0,fightServerMinDay:50,hdDays:[2026.3.6/3.11/3.18 固定日期已过],than:0}`。主包 `OpenSystem.checkFightServerMinDay(t,e)=!t||Setting.getOpenSysLfMinHdOpenDay(e)>=t`；`Setting` 105 `postLfMinHdOpenDay` 读取 int 数量 + 每对 int 写入 `lfMinHdOpenDayMap`；`getOpenSysLfMinHdOpenDay(id)=lfMinHdOpenDayMap[id]||0`、`getLfMinHdOpenDay(id)=lfMinHdOpenDayMap[id]||GameServer.openDayAddOne`；`isMeetGoodShow` 对 `useServerDay=l` 用 `getLfMinHdOpenDay(l)>=day`。`CompoundCC.getCanCompoundNum` 对 `costItem2` 逐槽按背包实有候选计数；`sendCompoundData` 发 C3/20（`selectCosts[{slot,item}]` 一基）、`sendServerData` 发 C3/26。
- **服务端改动**：`CompoundHelper.Types` 新增 `94..101`；`RequireRecipe` 增加 `useServerDay` 按 `GameplayCalendarHelper.LfMinHdOpenDay(role,useServerDay)` 与 `day` 比较（101 无 day/useServerDay 仍按 Max(1,0)+ComposeConfig 个人日 8）；`GameplaySystemHelper.required` 新增 `986`，`MeetsConditions` 将 `fightServerMinDay` 从无条件拒绝字段移出并按 `OpenSystemLfMinHdOpenDay(role,systemId)>=fightServerMinDay` 判定；`GameplayCalendarHelper` 新增 `LfMinHdOpenDaySystems=[986]`、`LfMinHdOpenDay`（回退个人开服日）、`OpenSystemLfMinHdOpenDay`（未下发映射返回 0）；`RoleHelper.InitializeGameAsync` 在 S0/23 后发送 `S0/105`（`LfMinHdOpenDayState`：int 1、int 986、int 个人开服日），`RoleTimerHandler.RefreshActivityCalendarAsync` 跨日同步重发。复用通用 `C3/20/S3/20/S3/26/S3/27`、`Recipe/Costs/RequireRecipe/Merge/Validate` 与多候选槽 `Costs`（49/103 已验证），无新增协议/类/配置。
- **静音无头四阶段实测（`--headless=new --mute-audio --disable-gpu`，`__localAudioMuted=true`，testuser01 Id=1 1000 级道士 Job=3，测试服务临时 Port=9407，PID A 24456 / B 重跑 17128 / C 11968 / D 19508，profile r74-profile-9435..9438）**：
  1. Phase A（个人日 49，986 未开放，fixture 19 件，元宝60000/灵符2,500,000）：`isSysOpen(986)=false`、`getOpenSysLfMinHdOpenDay(986)=49`、`getLfMinHdOpenDay(986)=49`；94/1/1、94/20/1、95/1/1（槽1/2=1/2）、100/2/19、101/1/1 全部拒绝且状态不变；DB StateLen=99859、openSystems 不含986、compoundCounters=[]、itemCount=51、NextItemUid=4194370；checks 全 true。
  2. Phase B（个人日 316，986 开放；fixture 同 A）：`isSysOpen(986)=true`、map=316；1240 条配置核对通过（rowCounts 94-99 各200/100=38/101=2；slotDist 每族 `2,2`=40、`8,8`=160；bad=0/itemBad=0/spotBad=[]）；成功 11 条全部差值断言通过：B1 94/20/1(1292ms)、B2 94/1/1(1241ms)、B3 95/1/1(1433ms)、B4 96/1/1(1283ms)、B5 97/1/1(1334ms)、B6 98/1/1(1105ms)、B7 99/1/1(1320ms)、B8 100/1/1(1202ms)、B9 100/2/19(1145ms)、B10 101/1/1(1268ms)、B11 101/1/2(1207ms)；拒绝 6 条（B12 95缺槽2、B13 重复槽1、B14 候选 index3 越界、B15 槽4越界、B16 99耗尽、B17 101耗尽）均 before==after；`sendServerData(94..101)` 前后 querySame=true；DB StateLen=100208、openSystems 含986、22 个计数键各 count=1/attempts=1、绑定产物 3000001(uid4194370)/3019001(uid4194371)/3019501(uid4194376)/3100030(uid4194377)/3100032(uid4194378)/3100006(uid4194379)/3100007(uid4194380)、注入余量 3019001(uid4194359)/3019002(uid4194361)/3019101(uid4194362)/3019201(uid4194366)/3019301(uid4194368)/3019401(uid4194369)、itemCount=45、NextItemUid=4194381、货币60000/580000；无异常（仅 favicon 404）。
  3. Phase C（个人日 64；fixture 3100012×10/3100013×10/3100014×10/3100031×10/3100033×1/3100008×5，灵符2,000,000）：C1 94/20/1 day1 成功 1781ms、C2 94/19/1 day64 成功 1329ms、C3 94/18/1 day78 拒绝、C4 94/1/1 day316 拒绝、C5 100/1/1 day302 拒绝、C6 100/2/19 day1 成功 1315ms、C7 101/1/1 无 day 成功 1449ms；最终 3100014/3100031 各余10、产物 3000001/3001001/3100032/3100006 各1、灵符960,000；DB StateLen=98262、openSystems 含986、compound 94:20:1/94:19:1/100:2:19/101:1:1 各1/1、itemCount=38、NextItemUid=4194361、货币60000/960000。
  4. Phase D 重登（保留 C DB，停11968→WMI重启19508，新 profile）：openDay=64、986 开放、map=64；process/bag/money/fail 持久化一致；sendServerData 前后 querySame；D1 94/1/1 day316 拒、D2 100/1/1 day302 拒、D3 101/1/1 耗尽拒；finalExact=true；DB 与 C 一致。
  5. 过程说明（不虚报）：Phase B 首次/第二次因测试脚本 cfgCheck 断言误设（95-99 行并非全部 2 候选槽；94 有极道帝晶×10+灵符20000 与 帝晶×10+灵符10000 两类成本）致 cfg1240=false，业务 B1..B17/querySame 均通过；留档 `phaseB-firstrun/secondrun-cfg-assert-*` 不作验收；第三次修正断言后全通过并作为验收结果。
- **未完成（不虚报）**：1240 条全配置核对，实测 12 条成功 + 8 条门槛/拒绝（95-99 仅实测 2 候选槽结构；8 候选槽 160 行/族仅配置核对，99/20/10 未实测）；未做 `DiqiCompoundSkin` 原生面板人工点击/截图与 `isCompoundSelecte/countShow/helpId` 弹窗；S0/105 仅登录下发实测，跨日重发未跨零点实测；986 hdDays/rangeSid 未逐分支覆盖；OpenSystemConfig[1033] 五域争霸未纳入。
- **剩余未接入 ComposeConfig 族 19 个**：合成页 3 个编号 172 条（18 诸神霸主 25 条 unlockCond 个人日99999 需核对入口、26 大陆探索专用 136 条因 51 物品 ID 缺失暂缓、122 图腾魂印 11 条 sysId=1104）；非 `ComposeTabConfig` 16 族 475 条（13,52,62,63,64,65,66,67,108,115,116,117,118,119,120,121）；族 89 的 12 条 cond（含 type18/type70）入口与语义待核对。**下一轮优先 18 诸神霸主 25 条（ComposeTabConfig[6] 霸主神装，ComposeConfig[18] type2/unlockCond 个人日99999 需先核对客户端入口与开放方式）→ 122 图腾魂印 11 条（ComposeTabConfig[0] compTypes 含122；ComposeConfig[122] sysId=1104/unlockCond 等级10000/个人日60；OpenSystemConfig[1104] 皇图霸业 openlevel10000/openday60/openzs100/物品165>=15）→ 89 族入口核对（12 条 cond 含 type18/type70，先确认 type70 语义）→ 127/12 手动穿戴/卸下与 cdLimitLv 边界复核。**

## 神格觉醒·斗战圣魂族 3（2026-12-19 第75轮接入）

固定 `ComposeTabConfig[2]={id:2,name:'元神兑换',compTypes:[3]}`；`ComposeConfig[3]={isJob:0,role:[0,1],secTab:['斗战圣魂'],unlockCond:[{value:1,type:1},{value:1,type:2}],id:3,rpShow:1,type:2,firstTab:'神格觉醒'}`（无 `sysId`）。`ItemComposeCostConfig[3][1][1..80]` 共 80 条（单页），全部字段仅 `tab/index/levelLimit/costItem/isRed/limitMerge/openCond/currency/day/comType/isWear/thirdTab/needNextJump/giveItem`：

| 配方 | 成本 | 货币 currency | 产物 | openCond |
| --- | --- | --- | --- | --- |
| 3/1/1 | 208001『王·斗战圣魂』1阶×1 + 208000 齐天斗战本源×8 | 300013 传奇币×500 | 208002 2阶×1 | 槽134品阶>=0 且 开服日>=1 |
| 3/1/2 | 208002×1 + 208000×20 | 传奇币×800 | 208003×1 | 槽134>=0 且 开服日>=1 |
| 3/1/3 | 208003×1 + 208000×32 | 传奇币×1000 | 208004×1 | 槽134>=0 且 开服日>=1 |
| 3/1/4 | 208004×1 + 208000×48 | 传奇币×10000 | 208005×1 | 槽134>=0 且 开服日>=1 |
| 3/1/20 | 208020×1 + 208000×1030 | 传奇币×5,150,000 | 208021×1 | 槽134>=0 且 开服日>=1 |
| 3/1/21 | 208021×1 + 208000×1120 | 传奇币×5,600,000 | 208022×1 | 槽134品阶>=20 且 开服日>=1 |
| 3/1/22 | 208022×1 + 208000×1210 | 传奇币×6,050,000 | 208023×1 | 槽134品阶>=21 且 开服日>=1 |
| 3/1/60 | 208060×1 + 208000×4630 | 传奇币×23,150,000 | 208061×1 | 槽134品阶>=59 且 开服日>=1 |
| 3/1/61 | 208061×1 + 208000×4720 | 传奇币×23,600,000 | 208062×1 | 槽134品阶>=60 且 开服日>=2 |
| 3/1/79 | 208079×1 + 208000×6340 | 传奇币×31,700,000 | 208080×1 | 槽134品阶>=78 且 开服日>=2 |
| 3/1/80 | 208080×1 + 208000×6430 | 传奇币×32,150,000 | 208081 81阶×1 | 槽134品阶>=79 且 开服日>=2 |

- **连锁关系**：`giveItem[i]==costItem[0][i+1]` 全程连续（208002..208081），208000 数量 8..6430 严格递增、传奇币 500..32,150,000 严格递增；全部 `giveItem` 确定，无 `randomShow/baseRate/failRate/failCost/supplement/investment/limitMergeGroup/cond/hideCond/properyLimit/currency2/processGroup/nTimesAward/costItem3` 字段；`tab=1/comType=3/day=1/isWear=1/limitMerge=1/needNextJump=1/isRed=1`。
- **客户端语义**：`levelLimit`（index1/80=3、其余=1）在主包 `getGoodListDataArr` 中仅列表显示折叠（`CompoundEqLimitType.base/noWearHideLast/allHideLast/checkMat`），不限制提交；`limitMerge=1` 为终身限购（`getIsCompoundLimit`/`getProcessNum>=limitMerge`，服务端 `RequireRecipe` 拒绝 `Count>=limitMerge`）；`needNextJump=1` 成功后自动切下一配方展示；`isWear=1` 走 `MergeEquipment` 主实例继承；`openCond` 为单组 AND：`type18`（posRank，槽134 穿戴装备 `itemRank>=value`）与 `type3`（openDay，主包 `GameServer.checkOpenDayAddOne(value)=openDayAddOne>=value`，服务端 `GameplayConditionHelper` `PersonalOpenDay>=required`）。
- **物品/装备**：208001..208081 全部存在于 `ItemConfig`（itemRank=1..81、descIndex=38）与 `EquipConfig`，`ItemDescConfig[38].pos=[134]`；208000 齐天斗战本源（descIndex 153，普通可堆叠 overlayCount=999999）；300013 传奇币（descIndex 100，普通可堆叠 overlayCount=99999999）；缺失 0。
- **服务端改动**：`CompoundHelper.Types` 新增 `3`；`EquipHelper.SupportedPositions` 新增 `134` 斗战圣魂槽（`EquipTypeConfig[134]={name:'斗战圣魂',pos:134,composeType:4,composeTab:1,无fnopenLimit/taskLimit/cost}`；登录127/11与变更127/12自动同步槽134，客户端 `sendChangeEquip(0,134,uid,1)` 可穿戴/替换/原位升阶）；复用通用 C3/20/S3/20/S3/26/S3/27/登录全量/变更差量/存档校验。
- **实测（静音无头四阶段+DB）**：Phase A 个人日3 配置80条全核对通过（bad=0/itemBad=0/spotBad=[]）+ 3/1/1(1029ms,UID继承)/3/1/2(1018ms)/3/1/3(1049ms)/3/1/4(1031ms,槽134 208004→208005 原位升级)+ 重复3/1/1 limitMerge拒 + 3/1/21/3/1/61 槽134空 type18拒；DB compound:3:1:1..4 各1/1、槽134=208005(uid4194353)、itemCount=38。Phase B 个人日3 穿208021→3/1/21(1541ms,type18≥20)→3/1/22(1418ms)→穿208061→3/1/61(1579ms,type18≥60+type3≥2)→穿208080→3/1/80(1631ms,type18≥79+type3≥2)→3/1/79缺主材拒；槽134=208081(uid4194355)、208023/208062回背包、208000×6520、300013×12,600,000、compound 3:1:21/22/61/80各1/1。Phase C 个人日1 穿208061→3/1/61 被 type3(openDay>=2)拒(1917ms)→3/1/1成功(1069ms,type3>=1满足)→3/1/3缺主材拒；槽134=208061(uid4194354)、compound:3:1:1 各1/1。Phase D 重登（保留C DB）：querySame=true、limitMerge/type3/缺主材三拒无副作用、finalExact=true、DB与C一致。四阶段 checks 全 true、exceptions/consoleErrors=[]（仅 favicon 404）。证据：`analysis/9377/compound-shenge3-verification-20261219.json`、`analysis/9377/compound-shenge3-20261219/`。
- **未完成（不虚报）**：80 条全配置核对，唯一成功配方 8 条（3/1/1、2、3、4、21、22、61、80），其余72条同构仅配置核对；未做原生面板人工点击/needNextJump UI切配方/levelLimit 列表折叠截图；未测试 isWear 乾坤袋主材继承与槽134 非圣魂装备拒绝分支。
- **剩余未接入 ComposeConfig 族 19 个**：合成页 3 个编号 172 条（18 诸神霸主 25 条 unlockCond 个人日99999 需核对入口、26 大陆探索专用 136 条因 51 物品 ID 缺失暂缓、122 图腾魂印 11 条 sysId=1104）；非 `ComposeTabConfig` 16 族 475 条（13,52,62,63,64,65,66,67,108,115,116,117,118,119,120,121）；族 89 的 12 条 cond（含 type18/type70）入口与语义待核对。**下一轮优先 18 诸神霸主 25 条（ComposeTabConfig[6] 霸主神装，ComposeConfig[18] type2/unlockCond 个人日99999 需先核对客户端入口与开放方式）→ 122 图腾魂印 11 条（ComposeTabConfig[0] compTypes 含122；ComposeConfig[122] sysId=1104/unlockCond 等级10000/个人日60；OpenSystemConfig[1104] 皇图霸业 openlevel10000/openday60/openzs100/物品165>=15）→ 89 族入口核对（12 条 cond 含 type18/type70，先确认 type70 语义）→ 127/12 手动穿戴/卸下与 cdLimitLv 边界复核。**


## 诸神霸主族 18（ComposeTabConfig[6] 霸主神装，2026-12-19 第76轮接入）

- **配置**：`ComposeTabConfig[6]={id:6,name:'霸主神装',compTypes:[18]}`；`ComposeConfig[18]={id:18,type:2,isJob:0,role:[0,1],firstTab:'诸神霸主',secTab:['至尊武器','至尊头盔','至尊铠甲','至尊项链','至尊手镯','至尊戒指','至尊腰带','至尊靴子','至尊饰品宝箱'],unlockCond:[{value:1,type:1},{value:99999,type:2}],rpShow:0}`（无 sysId）。
- **25 条**（`ItemComposeCostConfig[18]` 9 页）：tab1..8 每页 3 条升级链 —— `1/1` 611151×2→611152；`1/2` 611152+611151→611153；`1/3` 611153+611151→611154；2..8 页同构（基础 611251..611851，产物 611252..611854，共 8 部位×4 阶），其中 `3/2`、`3/3` 配置顺序为基础S在前（611351+611352→611353、611351+611353→611354）；全部 `isWear=1/isRed=1/day=1/comType=18/tab=1..8/index=1..3`、giveItem 确定、无随机/失败/补材/投资/限购/条件/货币字段；仅 1/1 有 `levelLimit=1`（其余缺省，仅客户端列表显示折叠）。`9/1`：20540 诸神·霸主饰品陨铁×50→320911 诸神·霸主※饰品※S·任选（普通物品，无 isWear，awardPreview 6 件饰品）。
- **解锁/入口**：客户端合成页 `getTabListDataArr/getTypeListDataArr/isMeetTypeShowCon` 以 `openDayAddOne>=99999` 过滤，页签6与类型18在常规个人日不显示；服务端 `RequireRecipe→ComposeRoleAllowed` 保留同门槛（个人日99999），当前为配置存在但隐藏不可达内容（与线上配置一致；本地 int32 CreatedAt 上限个人日约45600，无法实测达到门槛的成功分支）。
- **代码**：`CompoundHelper.Types` 新增 18 与注释；`MergeEquipment` 新增 18 族槽位 `SupId` 原位升阶分支（主材为槽位已融合 supId 时扣其余成本并替换 SupId，保留底座 UID/槽位；该分支未通过协议路径实测）。
- **实测**：Phase A（个人日3）25 条配置全量核对通过（total=25、tabCounts 1..8=3/9=1、fields/isWearDist{1:24,缺失:1}/bad=0/itemBad=0/spotBad=[]），`getTypeListDataArr(0,6)=[]`、`isMeetTypeShowCon(unlockCond)=false`、提交 18/1/1 被拒且背包/槽位/计数无副作用。剩余 ComposeConfig 18 族：26 大陆探索专用 136 条（51 物品 ID 缺失暂缓）、122 图腾魂印 11 条（sysId=1104）；非 ComposeTabConfig 16 族 475 条（13,52,62,63,64,65,66,67,108,115,116,117,118,119,120,121）；族 89 12 条 cond 含 type18/type70 入口待核对。
- **第144轮修复与实测（2026-12-22）**：发现并修复 `MergeEquipment` 的 isWear 原位继承缺陷——
  - 根因：旧逻辑按 `costItem` 顺序找 replacement 且 `!legacy` 仅允许首项 `primary`；18/3/2、18/3/3 的配置顺序为「基础S在前、上一阶在后」（611351+611352→611353、611351+611353→611354），槽位上的上一阶（611352/611353）不在候选中，会误选背包基础S作为替代实例；随后 `ConsumeExcluding` 将槽位上的上一阶当材料扣除，导致槽位装备与已融合的霸主神装 SupId=633xxx 丢失、输出落到背包。旧 `type==18` 的 `host.SupId==primary` 分支也是不可达死分支（SupId 为 633xxx，primary 为 611xxx）。
  - 修复：`CompoundHelper.MergeEquipment` 新族（非 legacy）主材候选 = 首项 primary、输出前一阶 `outputId-1`（18族允许成本内全部装备）；**槽位上对应部位且 ItemId 属于候选的已穿戴主材始终优先原位继承**（同一 ItemInfo 换配置，保留 UID/槽位/SupId）；槽位无主材时，背包中前一阶优先于基础材料（如 18/3/2 取 611352 而非 611351）；删除死分支。legacy 族保持原有槽位继承规则。
  - 测试放行：不修改任何配置与门槛；新增 `ComposeOpenDay()` 测试进程环境变量 `WEBGAME_COMPOSE_OPEN_DAY_OVERRIDE`（未设置/非法时仍返回 `role.PersonalOpenDay`）。仅测试服务进程以 `=100000` 放行服务端 18 族 unlockCond 个人日99999；正式服务不设置该变量，客户端 UI 仍按配置隐藏 18 族且服务端拒绝协议。
  - 实测（静音无头 CDP + DB）：Phase A 25/25 全绿——18/3/1 槽2 611351→611352 原位（UID 4194333 保持）；融合 633021 到槽2（SupId=633021）；18/3/2（S在前）槽2 611352→611353（UID 4194333、SupId 633021 保留、背包无新增产物，611351 4→3→2）；18/3/3 槽2 611353→611354（SupId 633021、UID 保持）；18/1/1/2/3 槽0 611151→611152→611153→611154（融合 633001，UID 4194326、SupId 633001 全程保留）；背包路径 18/3/2（槽2 已 611354 不参与）将背包 611352 实例（UID 4194361）升为 611353 且扣 611351，不误扣槽位；18/9/1 20540×50→320911×1；材料不足（18/3/3、18/1/1）与非法配方 18/9/9 均拒绝且快照无副作用；DB A-final：slot0=611154/uid4194326/sup633001、slot2=611354/uid4194333/sup633021、bag611353 uid=4194361、610/611 等计数与 compound counters（1/1,1/2,1/3,3/1,3/3,9/1=1；3/2=2）匹配，货币/充值不变。Phase B 7/7 全绿——正常个人日（无 override）：openDayAddOne=6、isMeetTypeShowCon(18)=false、getTypeListDataArr(0,6)=[]，提交 18/3/1 被拒且背包/槽位/计数无副作用（原门槛保留）。证据：`analysis/9377/overlord18-merge-r144-verification-20261222.json`、`analysis/9377/overlord18-merge-r144-20261222/`。未改配置/decoded-config/WebRoot/proto/Generated/DB schema。

## 图腾魂印族 122（ComposeTabConfig[0] 合成，2026-12-19 第77轮接入）

- **配置**：`ComposeTabConfig[0]={id:0,name:'合成',compTypes:[30,5,6,36,37,48,68,31,32,35,54,71,90,102,122]}`（15 项）；`ComposeConfig[122]={id:122,type:1,isJob:0,role:[0,1],sysId:1104,secTab:['红色主印','金色魂印','魂印材料'],unlockCond:[{value:10000,type:1},{value:60,type:2}],firstTab:'图腾魂印',rpShow:0}`。
- **11 条配方**（`ItemComposeCostConfig[122]` 3 页；每条仅含 `tab/thirdTab/index/comType/giveItem/currency/costItem/isRed` 字段，无概率/失败/补材/投资/限购/选材/条件/货币2/day 字段，`isRed=1`）：

| 配方 | thirdTab | 成本 costItem | 货币 currency | 产物 giveItem |
| --- | --- | --- | --- | --- |
| 1/1 | [传说]主魂印·生 | 150910 [传说]魂珀·碎片×10 | 灵符(type0,id33)×200,000 | 150401 [传说]主魂印·生 |
| 1/2 | [传说]主魂印·死 | 150910×10 | 灵符×200,000 | 150402 [传说]主魂印·死 |
| 2/1 | [远古]主魂印·生 | 150401×3 + 150908 [远古]混沌神珀×2 | 灵符×1,000,000 | 150501 [远古]主魂印·生 |
| 2/2 | [远古]主魂印·死 | 150402×3 + 150908×2 | 灵符×1,000,000 | 150502 [远古]主魂印·死 |
| 2/3 | [远古]辅魂印·灵 | 150403×3 + 150908×1 | 灵符×500,000 | 150503 [远古]辅魂印·灵 |
| 2/4 | [远古]辅魂印·识 | 150404×3 + 150908×1 | 灵符×500,000 | 150504 [远古]辅魂印·识 |
| 2/5 | [远古]辅魂印·命 | 150405×3 + 150908×1 | 灵符×500,000 | 150505 [远古]辅魂印·命 |
| 2/6 | [远古]辅魂印·运 | 150406×3 + 150908×1 | 灵符×500,000 | 150506 [远古]辅魂印·运 |
| 2/7 | [远古]辅魂印·魂 | 150407×3 + 150908×1 | 灵符×500,000 | 150507 [远古]辅魂印·魂 |
| 2/8 | [远古]辅魂印·魄 | 150408×3 + 150908×1 | 灵符×500,000 | 150508 [远古]辅魂印·魄 |
| 3/1 | [远古]混沌神珀 | 150911 [远古]神珀·碎片×5 | 灵符×500,000 | 150908 [远古]混沌神珀×1 |

- **物品**：150401..150408 为 `EquipConfig` 装备类（itemRank=4，descIndex=581..588，[传说]主/辅魂印，每实例 count=1）；150501..150508 为 `EquipConfig` 装备类（itemRank=5，descIndex=581..588，[远古]主/辅魂印）；150908/150910/150911 为普通可堆叠物品（overlayCount=9999、descIndex=100，无 EquipConfig），描述分别注明 10 个魂珀碎片合成红色主魂印、5 个神珀碎片合成混沌神珀。缺失 0。
- **系统 1104（皇图霸业）**：`OpenSystemConfig[1104]={funName:'皇图霸业',openlevel:10000,openday:90,openzs:100,propLimitInfo:[{id:165,type:'>=',value:15}],opencheck:0,than:0}`（**纠正此前记录：openday 实为 90，不是 60**）。1104 不在 `Data/server-calendar-rules.json systemIds`，按角色个人开服日；`GameplaySystemHelper.Refresh` 经 `ImperiumBountyHelper.TaskSystemId=1104` 已纳入评估：`ExpHelper.DisplayLevel(role)>=10000`、转生 `RebirthLevel+ExtraRebirthLevel>=100`、`PersonalOpenDay>=90`、表现属性 165（`GameplayConditionHelper.Appearance(role,165)=max(1,Counters["mainland:land"])`）>=15。
- **客户端消费/入口**：`CompoundCC.getTypeListDataArr(role,0)` 对 122 仅检查 `role` 与 `unlockCond`（`isMeetTypeShowCon`：`iActor.isSatisfyLv(10000,60)` = `roleLv>=10000` 且 `roleZsLv>=60`）；`getTypeSubDataArr(0,0)` 额外要求 `isSysOpen(sysId=1104)`、`getSubListDataArr` 非空与 `unlockCond`；`getSubListDataArr(122,0,0)` 按 secTab 产出 3 个分组（2/8/1 条）；`isMeetGoodShow` 逐条核对 `showLevel=1/showZs=0/day=0` 等，均不阻断。
- **修复的客户端-服务端不一致（本轮关键）**：客户端 `Actor.postLevelChange` 读取主角色实体属性 `getProp(14=level)`/`getProp(33=zsLevel)` 更新 `iActor.roleLv/roleZsLv`；登录时 `S0/2` 的 `SubRoleData.parser` 读取 `lv/exp/zsLv/zsExp`，但服务端 `SubRoleState` 曾把 `zsLv` 硬编码 0；且 `S0/4 EntityState` 属性按类型排序时 `level(14)/zsLevel(33)` 早于 `isMy`，`handleLevel/handleZsLevel` 被 `this.isMy` 跳过，实测登录后 `iActor.roleLv=0/roleZsLv=0`（客户端 `isSatisfyLv` 及依赖等级/转生的 UI 门槛全部失败）。修复：`RoleHelper.SubRoleState` 第 3 个 int 改为 `RebirthLevel+ExtraRebirthLevel`；新增 `RoleHelper.LoginLevelState`（S0/7 四字段：DisplayLevel、Exp、0、0）；`MapHandler.EnterSceneAsync` 在发送 `0/4 EntityState(role)` 之后补发一次 `0/7`，触发客户端 `SubRoles.updateLv→iActor.postLevelChange`，使 `iActor.roleLv=DisplayLevel`、`roleZsLv=总转生`、`iSubRoles.zsLevel=getProp(33)` 与服务端一致。
- **服务端改动**：`CompoundHelper.Types` 新增 `122` 及注释；复用通用 `Recipe/Costs/RequireRecipe/Merge/Validate` 与 `CompoundHandler` 的 C3/20、S3/20、S3/26、S3/27、登录全量状态、变更差量、存档校验（`RequireRecipe` 以 `ComposeRoleAllowed` 核对等级10000+个人日60并检查 `OpenSystems.Contains(1104)`）。
- **静音无头四阶段实测（`--headless=new --mute-audio --disable-gpu`，`__localAudioMuted=true`，testuser01 Id=1 Job=3；测试服务临时 Port=9410（`config.ini.bak` 备份，测后恢复 Port=18080）；CDP 9451..9455，profile r77-profile-*；DB 基线恢复后恢复）**：
  1. Phase A（个人日3/1000级/0转/land1；材料与灵符 10,000,000 充足；PID 24400）：`isSysOpen(1104)=false`、`getTypeListDataArr(0,0)=[]`、`getTypeSubDataArr(0,0)=[]`、`meetShowUnlock122=false`；11 条配置全核对通过（total=11、tabCounts{1:2,2:8,3:1}、fields 8 项各 11、bad=0/itemBad=0/spotBad=[]）；提交 122/1/1、2/1、3/1、非法 1/3 全部拒绝且快照无变化；DB openSystemsCount=54 has1104=false、compound122Counters=[]。
  2. Phase B（个人日90/ExtraLevel=9000→显示等级10000/ExtraRebirthLevel=0/land15；材料与灵符 10M；PID 11604，修复后重跑）：`isSysOpen(1104)=false`（openzs 0<100）、`meetShowUnlock122=true`、`getTypeListDataArr(0,0)` 含 122、`getTypeSubDataArr(0,0)` **不含 122**（sysId 未开）、`getSubListDataArr(122,0,0)` 返回 3 分组 2/8/1、`isMeetGoodShow` 11 条全 true、`iActor.roleLv=10000/roleZsLv=0`；提交 122/1/1、3/1、2/1 全部被拒无副作用；DB extraLevel=9000/extraRebirth=0/land=15/openSystemsCount=104 has1104=false、compound122Counters=[]。
  3. Phase C（个人日90/ExtraLevel=9000→10000/ExtraRebirthLevel=100/land15；灵符 10M、材料齐；PID 22300）：`isSysOpen(1104)=true`、`getTypeSubDataArr(0,0)` 含 122 且 `typeId=122 tabName='图腾魂印' subConfArr` 3 组（2/8/1）、`iActor.roleLv=10000/roleZsLv=100/iSubRoles.zsLevel=100`；**11 条配方全部成功一次**（C1 1/1 扣150910×10+灵符200k产150401 uid4194378；C2 1/2 产150402 uid4194379；C3 2/1 扣150401×3+150908×2+灵符1M产150501 uid4194380；C4 2/2 产150502 uid4194381；C5..C10 2/3..2/8 各扣对应150403..150408×3+150908×1+灵符500k产150503..150508 uid4194382..4194387；C11 3/1 扣150911×5+灵符500k产150908 uid4194388 bindtrue），逐条差值/计数/货币断言通过；`sendServerData(122)` 前后 querySame=true；拒绝 7 条无副作用（C12 1/1 耗尽、C13 1/2 耗尽、C14 2/2 缺150402、C15 3/1 耗尽、C16 1/3 非法index、C17 2/9 非法index、C18 4/1 非法tab）；最终 bag 150401/150402 各1、150403..150408=0、150501..150508 各1、150908=1、150910/150911=0，灵符 4,100,000、元宝 60000，process 11 条全1、fail全0；DB StateLen=100284、openSystemsCount=105 has1104=true、22 个 compound:122 键各 count=1/attempts=1（无 fail 键）、150501..150508 uid4194380..4194387 bindtrue、150908 uid4194388 bindtrue、150401 产物 uid4194378 bindtrue、150402 余注入件 uid4194359、itemCount=43、NextItemUid=4194389；checks 32 项全 true、exceptions/consoleErrors=[]（仅 favicon 404）。
  4. Phase D 重登（保留 Phase C DB，停 PID 22300→WMI 重启 PID 21916）：`openDayAddOne=90`、`isSysOpen(1104)=true`、`typeSub0_0` 含 122、3 组 2/8/1；初始状态与 Phase C final 完全一致（11 条 process=1、产物/余量/UID/灵符 4,100,000/元宝 60000、fail 全0）；`sendServerData(122)` 前后 querySame=true；D1 1/1 耗尽拒、D2 2/1 缺主材拒、D3 3/1 耗尽拒，均无副作用；finalExact=true；DB 与 Phase C 一致（StateLen=100284、compound122 22 键、itemCount=43、NextItemUid=4194389、货币 60000/4100000）；checks 15 项全 true、exceptions/consoleErrors=[]（仅 favicon 404）。
  5. 过程说明（不虚报）：首轮 Phase A/B 仅测试脚本 `cfgCheck` 将 150908 误判为应存在 EquipConfig（它实际是普通可堆叠物品）且 `subList122.count` 读取数组长度（实际 cfgArr 为对象）致 checks 局部 false，业务/服务端状态正常，修正脚本断言后重跑；首轮 Phase C `finalShape` 把 150908 期望写成 2（实际注入 10 在 tab2 全消耗、3/1 产出 1），业务全部成功、DB 正确，修正断言并重新 fixture C 重跑作为验收结果（旧留档可忽略，新 phaseC-client.json 为验收）。
- **恢复与清理**：停测试服务 PID 24400/20568/11604/6292/22300/21916（CloseMainWindow 均退出）；`restore.cjs` TRUNCATE RoleInfo + 导入 `baseline-roleinfo.sql`（313756 bytes）→ `restore-final-db.txt`：RowsCnt=5、SUM=276029、Id1 StateLen=64041 CreatedAt=1797504144 Level=1000 Job=3、Id2-5=50312/51481/56822/53373、TestMarkers=0/0/0/0/0；`post-restore-baseline` 一致（StateLen=64041、个人日3、ExtraLevel=0、ExtraRebirthLevel=0、openSystemsCount=54 has1104=false、compound122Counters=[]、itemCount=32、NextItemUid=4194351、货币 60000/74000、land=1）；bin config.ini 恢复 Port=18080；TEMP/opencode/r77 与 r77-profile-* 清理、r77 无头 Edge 残留0；未修改任何游戏配置/decoded-config/WebRoot；WMI 无 override 启动正式服务 **PID 1776**（2026-12-19 20:42:40 +08:00 启动；20:42:49“服务已启动：http://127.0.0.1:18080”；18080 HTTP 200；四个 status API 均200（privilege-gift 1317B / ai-assist 2248B / daily-recharge-task 946B / imperium-battle-pass 47745B））；MySQL 3306 PID 20796；9410 无监听；计划任务 `TianzunAutoRepairWatchdog` State=Running（PT1M/IgnoreNew；watchdog.log 20:12:02 启动 round 77），下一轮 round 78。
- **未完成（不虚报）**：122 的 11 条均已实测成功一次+7 条拒绝；但未做原生“合成/图腾魂印”面板人工点击与截图、未实测批量合成（count>1，ComposeBaseConfig.composeLimit 上限内）/连续多次、未测试成本装备/材料位于乾坤袋(BagType=8)或已穿戴时的边界、未测试 `isMeetGoodShow` 在转生不足 60 但等级≥10000 的客户端显示状态（“红色主印/上古魂印”无需即产品穿戴门槛）、未做产物装备穿戴至魂印槽位（ItemDescConfig pos 150101..151008 是否受本地槽位开放限制）的实测、未验证 1104 的皇图霸业实际玩法入口（仅系统 1104 开放与合成 122 解锁条件实测）；`S0/7` 登录等级同步修复对其它依赖客户端 `iActor.roleLv/roleZsLv` 的入口影响未逐项回归（仅本轮 122 unlockCond/openzs 已验证）；族 89 12 条 cond 含 type18/type70 入口/语义仍待核对；剩余 ComposeConfig 17 族：26 大陆探索专用 136 条（51 物品 ID 缺失暂缓）、非 ComposeTabConfig 16 族 475 条（13,52,62,63,64,65,66,67,108,115,116,117,118,119,120,121）。

## 生肖神相觉醒 [神相]6阶 族 89（2026-12-19 第78轮接入）

- **入口与类型**：族 89 不属于 `ComposeConfig`/`ComposeTabConfig` 记录，而是客户端 `ZodiacAwakeType.shenxiang=89`；入口面板 `ZodiacShenXiangAwakeningPanel`（名“神相觉醒”，继承 `ZodiacAwakeBasePanel`，`comType=89`）由 `canShow=isSysOpen(SystemType.ZodiacShenXiangAwakening=1068)` 控制，`ZodiacAwakeRedPoint.postShenXiang/postAwakeRp` 同样以 1068 开放为前置；`ElevateConf[171]={type:91,name:'神相觉醒',link:2497,extParam:{type:89}}`、`GainItemConfig[2497]={sysId:1068,gainWay:[1,13,3],id:2497,mainIconId:2,des:'神相觉醒'}` 佐证入口。`ZodiacAwakeBasePanel.updateList` 直接读取 `ItemComposeCostConfig[comType][1]`（不读 ComposeConfig），`updateView` 用 `getPassCondIndex(curCfg.cond)`/`getEnterCondList` 与 `condTipsImgArr` 显示缺条件提示。
- **系统 1068**：`OpenSystemConfig[1068]={funName:'生肖神相觉醒',openlevel:1,openday:1,openzs:0,propLimitInfo:[{id:165,type:'>=',value:18}],chapterIds:[[58,113]],jump:2497,resParam:...}`，不含 `server-calendar-rules` 全服日历，按个人日；`GameplaySystemHelper.required` 新增 `1068`，按真实大陆 `Appearance(165)=max(1,land)>=18` 与主线 58 章 113“神龙纪元-神相归元”已领取（`GodsTransformTaskConfig/113`）评估。
- **配方 12 条**（`ItemComposeCostConfig[89][1][1..12]`，全部字段 `tab,thirdTab,index,levelLimit,failRate,day,comType,costItem,dontCheckBetter,baseRate,condTipsImgArr,failCost,isRed,isWear,cond,ypShow,giveItem`，无 `currency` 字段，灵符在 `costItem[2]`）：
  - 子鼠..亥猪：`costItem=[400501..400512 [化神]5阶装备×1, 21406 生肖觉醒石×1, 33灵符(type0)×3,000,000]`，`currency` 不存在，`failCost=[21406×1, 33×3,000,000]`（不含主装备→失败保留主装备），`isWear=1`，`baseRate=500/failRate=100`（5%起步，每败+1%，最多96次必成），`day=1/levelLimit=0/dontCheckBetter=1/ypShow=2/isRed=1`，`giveItem=400601..400612 [神相]6阶装备`（ItemConfig itemRank=6、descIndex=2211..2222、EquipConfig、ItemDescConfig.pos=[135..146]）。
  - `cond=[[{id:135..146,type:18,value:5}]]`（槽位已穿戴 itemRank>=5），index3..12 前置 `{value:2..6,type:70}`：`MapEnterCondType.ShouZuShenShi` 在客户端 `FuncEnterCC`/`MapEnterCondData` 读取 `ShouZuShenShiSys.curChapterId>=value`；`condTipsImgArr` 与 condGroup 顺序对应（type70 缺章节图 `sxjx_tixingwenzi[2..5]`，type18 缺品阶图 `sxjx_tixingwenzi_hs3..12`）。
- **兽祖神试章节（type70 数据源）**：`ShouZuShenShiSys`（SmallFunc80，`regPb(196, postInfo)` / `regPb(197, postDrawResult)`）默认 `curChapterId=1`，`postInfo` 以 `s2cBeastTrialInfo.curlPool`（field1 int32；field2 repeated KeyKeyValueProto drawIndex）设置章节。本地此前未下发 S80/196；本轮 `RoleHelper.BeastTrialInfoState(role)` 编码 `curlPool=GameplayConditionHelper.ShouZuShenShiChapter(role)`（持久键 `beast-trial:chapter`，默认1）并在 `MapHandler.EnterSceneAsync`（S0/7 后）下发 `S80/196`，`GameplayConditionHelper.Check` 新增 `case 70: ShouZuShenShiChapter(role)>=required`，两端共用同一事实。未实现兽祖神试抽奖（C80/196 祭坛抽奖、S80/197 结果、BeastTrialConfig/PoolConfig 消耗与回收）与章节推进，保持默认1。
- **服务端改动**：`CompoundHelper.Types` 新增 `89` 及注释；`RequireRecipe` 对无 ComposeConfig 的 89 显式要求 `role.Game.OpenSystems.Contains(1068)`（对齐面板 canShow）；复用通用 `Recipe/Costs/RequireRecipe/Merge/Validate` 与 `CompoundHandler` C3/20、S3/20、S3/26、S3/27、登录全量/差量/存档校验（失败保主由 `FailCostKeepsMain` 判定 failCost 不含主材；成功由 `MergeEquipment` isWear 原位升阶保留 UID）。`GameplaySystemHelper.required` 加 1068；`GameplayConditionHelper` 加 `BeastTrialChapterKey`/`ShouZuShenShiChapter`/`case 70`；`RoleHelper` 加 `BeastTrialInfoState`；`MapHandler.EnterSceneAsync` 推送 S80/196。无新增配置/协议生成类型/WebRoot 改动。
- **验证（静音无头四阶段+DB；`--headless=new --mute-audio --disable-gpu`，`__localAudioMuted=true`，testuser01 Id=1 Job=3，临时 Port=9411，PID A 12576/B 22732/C 14920/D 21900，CDP 9457..9464，profile r78-profile-*，元宝60000）**：
  1. Phase A 个人日3/land1（无 claim58-113；槽135-137=400501..400503，21406×200，灵符200M；PID 12576）：`isSysOpen(1068)=false`、`ZodiacShenXiangAwakeningPanel.canShow()=false`、`ShouZuShenShiSys.curChapterId=1`、`ComposeConfig[89]` 不存在/`ComposeTabConfig` 无 89、配置 12 条全量核对（字段/成本/failCost/产物/cond/tips/ElevateConf[171]/GainItemConfig[2497]/OpenSystemConfig[1068]）通过；89/1/1、1/3 提交被拒且状态完全不变；DB `openSystemsCount=54 has1068=false`、无 compound:89 键。
  2. Phase B 个人日3/land18/无 claim（PID 22732）：`isSysOpen(713/941)=true`，但 `isSysOpen(1068)=false`（`chapterIds [[58,113]]` 主线未领取）、`canShowZX=false`；客户端 `cond1_1.pass=1`（槽135 rank5 满足 type18）但系统未开放，89/1/1、1/3 提交被拒无副作用；DB `openSystemsCount=87 has1068=false`、无 compound:89 键。
  3. Phase C land18+claim `task:GodsTransformTaskConfig/113`/chapter默认1（槽135..139=400501..400505，21406×500，灵符500M；PID 14920）：`isSysOpen(1068)=true`、`canShowZX=true`、`curChapterId=1`；cond 客户端：1/1 pass=1（仅 type18），1/3/1/5 pass=0（type70 value2/3 + type18，tips 对应 `sxjx_tixingwenzi/_hs3`、`sxjx_tixingwenzi2/_hs5`）；**89/1/1 概率 19 次尝试（18 败 1 成）**、**89/1/2 10 次尝试（9 败 1 成）**，每次失败断言槽位主装备保留（400501/400502 rank5）且扣 21406×1+灵符3,000,000，成功断言槽位原位升阶 400501→400601 / 400502→400602（rank6）、扣 21406×1+灵符3,000,000、count=1/fail=0（客户端槽位不显示UID；DB 验证 UID 保留 4194351/4194352）；`sendServerData(89)` 前后一致；89/1/3、89/1/5 被 type70 拒绝且 before==after；DB `compound:89:1:1 attempts=19/count=1`、`1:2 attempts=10/count=1`、无 1:3/1:5 键；21406 500→471、灵符 500M→413M、元宝60000；槽137/138/139 保持 400503..400505。
  4. Phase D 重登+注入 `Counters['beast-trial:chapter']=2`（保留 C DB；再注入21406×500、灵符置500M；PID 21900）：**客户端 `ShouZuShenShiSys.curChapterId=2/showChapterId=2`（S80/196 推送生效，默认值为1）**；cond 1/3 pass=1（chapter2>=2）、1/5 pass=0（chapter2<3）、1/1 pass=1（槽135 400601 rank6>=5）；C 状态持久（槽135/136 产物、process 1/1=1/1/2=1）；`sendServerData(89)` 前后一致；**89/1/3 10 次尝试（9 败 1 成）**成功槽137 400503→400603（rank6，DB UID 保留4194353），每次失败保主；89/1/5（type70 value3）拒绝无副作用；89/1/1 重复提交（主材 400501 已升级/缺失）拒绝无副作用；再次 `sendServerData(89)` 前后一致；DB `compound:89:1:3 attempts=10/count=1`、`beast-trial:chapter=2`、openSystemsCount=88 has1068=true、槽135/136/137 产物 uid4194351/4194352/4194353、槽138/139 仍 400504/400505、21406 总量 971→961、灵符 500M→470M；四阶段 exceptions/consoleErrors=[]（仅 favicon 404）。
  5. 过程留档（不虚报）：首轮 phaseA 测试脚本误将 89 当有 `currency` 字段（实际灵符在 `costItem[2]`、无 currency 键）且 `canShowZX` 读错 `viewClasses`（实际挂 `window.ZodiacShenXiangAwakeningPanel`），修正后重跑 A 全绿；首轮 phaseC 成功包判定误用 `dFail===0`（成功时 beforeFail>0 → afterFail=0，dFail=-N），修正为 `after.fail===0` 后重跑 C 全绿；首轮 phaseD `finalUnchanged` 误与成功前初始查询快照比较，修正为拒绝后再查询对比后重跑 D 全绿；phaseC 第二轮因登录初始化未完全稳定（服务端已记录一次失败尝试但客户端 10s 内未应用回包）失败留档 `phaseC-secondrun-initbusy-*`，步骤增加等待主角实体+地图进入与 6s 稳定期、响应等待延至25s 后重跑通过。
- **恢复与清理**：停测试服务 PID 12576/22732/14920/21900（CloseMainWindow 均退出）；`restore.cjs` TRUNCATE RoleInfo + 导入 `baseline-roleinfo.sql`（313756 bytes）→ RowsCnt=5、SUM=276029、Id1 StateLen=64041 CreatedAt=1797504144 Level=1000 Job=3、Id2-5=50312/51481/56822/53373、TestMarkers=0/0/0/0/0/0；`post-restore-baseline`：land=1、beastTrialChapter=null、claim58_113=false、openSystemsCount=54 has1068=false、compound89Counters=[]、itemCount=32、NextItemUid=4194351、货币60000/74000；bin config.ini 恢复 Port=18080；TEMP r78/profile/无头 Edge 残留0；未改游戏配置/decoded-config/WebRoot；WMI 无 override 启动正式服务 **PID 20532**（2026-12-19 21:23:12 +08:00；18080 HTTP 200；四个 status API 均200 1317/2248/946/47745B）；MySQL 3306 PID 20796；9411 无监听；计划任务 Running（PT1M/IgnoreNew）。
- **未完成（不虚报）**：兽祖神试完整系统（SmallFunc80 196/197 抽奖、祭坛抽奖 pos、BeastTrialConfig/PoolConfig/ShowConfig 消耗/图腾/奖励、章节推进与回收）未实现，`beast-trial:chapter` 仅由测试夹具注入验证，正常角色章节保持1，因此 index3..12 的 type70 value2..6 仅实测 index3（value2，注入章节2）成功与 index5/1/3 拒绝，未实测真实推进至章节3..6 与 index4/6..12 成功分支；89 未做原生“神相觉醒”面板人工点击/截图、未测非穿戴（背包）主材的 isWear 继承路径、未测乾坤袋(BagType=8)主材路径；概率 89/1/1、1/2、1/3 实测各成功一次（失败保主逐次断言），其余 9 条仅配置核对；C80/196 祭坛抽奖若被客户端触发本地无注册处理；`S80/196` 在登录入图时发送，未覆盖断线重连/跨日重发；ComposeConfig 剩余 17 族（26 大陆探索专用 136 条暂缓 + 非 ComposeTabConfig 16 族 475 条：13,52,62,63,64,65,66,67,108,115,116,117,118,119,120,121）；特权其余项、怪物刷新、BOSS刷新位置/时间、按天活动剩余(3284/32/1321/1602/19)、T15岁典夺宝剩余/T15其余/皇图霸业147剩余/126剩余/T08b/T11/T16/T12/T13 全部保留。下一轮优先：霸主神装(257)补充验证 → 127/12 边界复核 → 122 补充验证 → 兽祖神试/族89其余成功分支。

## 图腾魂印(122) 容器与槽位穿戴支持（2026-12-20 第81轮）

- **客户端依据**：客户端 BagType.PrimordialSoul=20；PrimordialWearPanel.refreshBagList 在 UserBag.itemDataDict[20] 中读取 ItemDescConfig.equipType===40(tutengEquip) 的魂印装备，wearItemAtPos 调 EquipTypeAttrSystem.sendChangeEquip(role,pos,uid,BagType.PrimordialSoul=20)，	akeOffEquip 传 sendChangeEquip(role,pos,0,20)；EquipTypeConfig 150101..151008 共80槽（10组×8属性，PrimordialConfig[1..5].posType 前5组），ItemDescConfig[581..588].pos 各含10个同属性槽位；ItemConfig 150103..150608 共42件魂印装备 agType=20；BagCapacityConfig[20].baseSize=1000。
- **服务端改动**：EquipHelper.PrimordialSoulPositions(80槽) 并入 SupportedPositions；Change 魂印槽仅接受 ag=20、普通槽拒绝 ag=20，魂印卸下/替换 ReturnToInventory(20)；EquipHandler 127/12 允许 ag=20 仅限魂印槽；BagHelper.IsPrimordialSoulItem（ItemConfig.bagType=20），Add/AddInstance 自动路由 bag20，RemoveById/Validate 支持 bag20 并校验仅魂印装备可入；RewardHelper.Consume 计入 bag20；ItemHandler 3/1 查询白名单与登录 SendInventoryAsync 纳入 bag 20；CompoundHelper.MergeEquipment 背包主材查找纳入 bag20。
- **实测（静音无头三阶段 A/B/C，checks 26/26、13/13、11/11；testuser01 Id=1，临时 Port=9414）**：122/1/1、1/2、2/1、2/2、3/1 及批量 count=2 成功，产物 150401/150402/150501/150502 自动落入 bag20（主包0）；bag1 材料 150908/150910/150911 与 bag20 主材混合扣除正确；sendChangeEquip(0,150101,uid,20) 穿 150501、(0,150102,uid,20) 穿 150502 成功（槽位 150101/150102 状态与 127/11 openState=true），属性 diff 含 280=+60,000,000/281=+60,000,000/276=+800/292=+800/baseAttr 2,4..9 与 ttrs 54/55/56/57/60；卸下回 bag20 保留原 UID 且属性回基线；raw 错误槽位/错误容器、普通槽 bag20、灵魂槽 bag1 均拒绝；重登持久化；已穿戴的 150402 不计入成本（背包不足时拒绝且已穿戴保留）；等级10000+转生0 中间态 iActor.roleLv=10000/roleZsLv=0、1104 关闭、122 不可见不可合。
- **未完成（不虚报）**：完整 Primordial 图腾系统（LevelTypeAttr 240 图腾解封/强化/升阶/血祭/通灵/抽奖 C80/196/C80/197、回收、商店、PrimordialPowerSuitConfig suitType128..132 套装、showEffAttr/effAttr 187/188 消费，客户端面板未解封时 PrimordialWearPanel.wearItemAtPos 会因 isTotemActivated=false 拦截点击，本轮用原生 sendChangeEquip(bag=20) 完成协议层穿戴）；未做原生面板点击截图；其余 38 件魂印装备未逐件穿戴。

## 兽祖神试完整系统（SmallFunc80 C80/196 + S80/196 + S80/197 + 章节推进；2026-12-20 第82轮补齐）

- **客户端协议与消费逻辑（主包 1460 main.min.js，模块 507274 ShouZuShenShiSys，sysId=PackageID.SmallFunc=80）**：
  - `regPb(196, postInfo)` / `regPb(197, postDrawResult)`；构造默认 `curChapterId=1 / canDraw=true / chapterDataMap={}`。
  - **C80/196 `c2sBeastTrialDraw { pos:int32 field1 }`**：客户端 `sendOpenAltar(pos)=canDraw&&sendPb(196,{pos})`；原生面板 `ShouZuShenShiWin.onItemTap` 在祭坛未开启（`chapterDataMap[showChapterId][id]` 为空）、条件列表全部 `satisfied`（`checkCond`：`BeastTrialPoolConfig[t].equipLimit [槽位,品阶]` 与 `engravingLimit [槽位,完美度]`，读 `EquipEngravingCC.getZodiacProByEquipPos` 与槽位装备 itemRank）、`isConsumeEnough(getCosts(showChapterId),true)` 后调用；`getCosts(t)=BeastTrialConfig[t][已抽数+1].costs`、`isOpenAll(t)=!BeastTrialConfig[t][已抽数+1]`。
  - **S80/196 `s2cBeastTrialInfo { curlPool:int32 field1, drawIndex:repeated KeyKeyValueProto field2{key:pool, value:repeated keyValueProto{key:pos,value:index}} }`**：`postInfo` 更新 `curChapterId=curlPool`、`chapterDataMap[pool][pos]=index` 并调用 `autoRecycle()`。
  - **S80/197 `s2cBeastTrialDrawResult { curPool:int32 field1, drawIndex:repeated keyValueProto field2{key:pos,value:index} }`**：`postDrawResult` 以 `curPool` 查 `BeastTrialConfig[curPool][value]`，若 `isTotem=1` 则 `canDraw=false` 1 秒后打开 `ShouZuShenShiResultWin`（返回 `[curPool,map]`），否则直接返回。
  - **autoRecycle**：`isSysOpen(1068)` 时遍历 `recycleMap`（21401..21405 对应池1..5），对 `pool < curChapterId` 已通关章节消耗品调用 `RecycleCC.sendRecycleTypeSelect(1,4133,s+1)`（`ItemRecycleConfig[4133]={tab:3,itemList:[21401..21405],cond limit id165>=18,typeName:'兽祖神试'}`），服务端 3/11 选择写入 `recycle:choice:4133:{1..5}=1`。
- **配置**：`BeastTrialConfig[1..5][1..12]`：`costs=[{type:1,id:2140pool,count:12}]`（21401..21405 bagType=8 乾坤袋/ringLv=1/recycle=4133/overlayCount=99999999）；`isTotem=1` 项发 `totemItemId`（池1位置3/4=21413/21414、池2位置5/6=21415/21416、池3位置7/8=21417/21418、池4位置9/10=21419/21420、池5位置11/12=21421/21422），其余发 `rewards`（21411子鼠..21422亥猪 各×1，普通可堆叠 quality6）。`BeastTrialPoolConfig[1..5]`：`equipLimit=[[137,5],[138,5]]/[[139,5],[140,5]]/[[141,5],[142,5]]/[[143,5],[144,5]]/[[145,5],[146,5]]` 与 `engravingLimit` 完美度 8000/9000/9000/9000/9000；`EquipEngravingAttrConfig` perfect18 attr10 showPre=8000（80%）、perfect19 attr10 showPre=9000（90%）；槽位名取自 `EquipTypeConfig[135..146]`（子鼠..亥猪）。`BeastTrialShowConfig[1..5][1..12]` 仅 UI 展示（titleImg/taskImg/jumpImg/unlockJump）。
- **服务端实现（未改游戏配置/decoded-config/WebRoot/协议生成类型）**：
  - 新增 `Game/Mainland/BeastTrialHelper.cs`：`ChapterKey="beast-trial:chapter"`（复用 GameplayConditionHelper.BeastTrialChapterKey，1..5 进行中/6 全部完成）；持久记录 `beast-trial:pool:{pool}:pos:{pos}=index`；`Chapter(role)=Max(1,Counters[chapter])?` 实际委托 `GameplayConditionHelper.ShouZuShenShiChapter`；`Draws(role,pool)` 读取 pos→index；`Validate(role)` 保存/加载校验（章节 1..6、每池 value 连续 1..N、`pool<chapter` 必须12条、`pool==chapter` 允许0..11条、`pool>chapter` 必须0条、未知 `beast-trial:` 键拒绝）；`RequirePoolUnlocked(role,config,pool)` 复刻客户端 `checkCond`（槽位已穿戴单件物品 itemRank>=equipLimit 且 `MainlandEngravingHelper.Get(role,pos,"zodiac")`>=engravingLimit，可读提示“{槽位名}品阶需达到{rank}阶（当前{rank}阶）”/“{槽位名}生肖刻印完美度需达到{limit/100}%（当前{x/100}%）”）；`Draw(role,config,pos)` 校验系统1068开放、章节<=5、位置1..12且未开启、池解锁条件，取 `BeastTrialConfig[pool][draws.Count+1]`，`RewardHelper.Consume(costs)`（计入 bagType 1/8/20）、`RewardHelper.Apply(isTotem?totemItemId:rewards)`（bind=true），写 DrawKey，第12抽将 `beast-trial:chapter` 推进为 `pool+1`（最大6）；`InfoState(role)` 编码 S80/196 全量 curlPool+各池 drawIndex；`DrawResultState(result)` 编码 S80/197 curPool+{key:pos,value:index}。
  - 新增 `Game/Mainland/BeastTrialHandler.cs`：`RegisterBeastTrialHandlers` 注册 `RegisterBinary(80,196,DrawBeastTrialAsync)`；请求体用 `PacketHelper.Read` 严格校验仅 field1 int32 pos（未知字段/重复标量/错误 wire 拒绝）；`CommitGameplayAsync->BeastTrialHelper.Draw` 后先发 S80/196 全量状态（更新客户端 curChapterId/chapterDataMap，供随后 197 的 postDrawResult/结果窗计算进度），再发 S80/197 本次结果。
  - `Network/PacketHandlerHelper.cs` `RegisterHandlers` 新增 `RegisterBeastTrialHandlers()`；`Game/Role/RoleHelper.cs` `BeastTrialInfoState(role)` 委托 `BeastTrialHelper.InfoState(role)`（登录入图 S80/196 从仅 curlPool 扩展为全量 drawIndex）；`Mysql/GameRepository.cs` `SaveRole` 校验链新增 `BeastTrialHelper.Validate(role)`。
- **静音无头三阶段实测（`--headless=new --mute-audio --disable-gpu`，`__localAudioMuted=true`，testuser01 Id=1 1000级道士 Job=3，临时 Port=9415，profile r82-profile-*，三阶段 exceptions=[]/consoleErrors=[] 仅既有 favicon 404）**：
  - **Phase A（PID 18924，CDP 9490，checks 15/15）**：land18+claim `task:GodsTransformTaskConfig/113`（system1068 开）+乾坤袋 level1；槽137=400603/槽138=400604（rank6）但刻印 zodiac=0 → 客户端 `checkCond(1)=false`、`engraving137/138=0`、`getCosts(1)=[{id:21401,count:12}]`；`sendOpenAltar(1)` → 服务端拒绝提示“兽祖神试解锁条件未满足：寅虎生肖刻印完美度需达到80%（当前0%）。”；`sendPb(196,{pos:13})`/`{pos:0}` → “祭坛位置无效。”；全程无副作用。
  - **Phase B（PID 11552，CDP 9491，checks 24/24）**：追加刻印 137/138 perfect18 attr10 skill1 zodiac=8000（客户端 zodiacPro=8000）与 bag8 21401×156/21402×24/21403×12 → `checkCond(1)=true`；通过客户端 `sendOpenAltar(1..12)` 完成池1 全部12抽，`GameSocket.PACK_HANDLER[80][196/197]` 捕获 12 帧 S80/197 均为 `{curPool:1,drawIndex:[{key:pos,value:pos}]}`、12 帧 S80/196 更新 `chapterDataMap[1]` 与 `curChapterId`（最终 curlPool=2、池1 12条）；每次扣 21401×12（156→12），奖励 21411..21422 各1（uid4194356..4194367 index19..30 bindtrue）；抽到图腾 index3/4 时 `canDraw` 翻转 false 约1s；第12抽后 `curChapterId=2/showChapterId=2/isOpenAll(1)=true/getCosts(1)=[]/getCosts(2)=[{id:21402,count:12}]`；89 cond index3(type70 value2+槽137 rank6) 由0变1、index5(value3) 仍0；客户端 autoRecycle 写 `recycle:choice:4133:1=1`；DB `beast-trial:chapter=2`、池1 pos1..12=1..12、奖励各1、bag8 21401×12、itemCount=49。
  - **Phase C（PID 16852，CDP 9493，checks 20/20）**：保留 B DB 追加槽139=400605/槽140=400606 与刻印 139/140 perfect19 zodiac=9000 后重登：S80/196 恢复 `curChapterId=2`、池1 12条、`chapterDataMap[2]={}`、奖励与消耗品持久；池2 `checkCond(2)=true`；乱序点 pos=5 → index=1（197 `{curPool:2,drawIndex:[{key:5,value:1}]}`、池2映射{5:1}、21402 24→12、21411 1→2）；重复 pos=5→“该祭坛已经开启。”；点 pos=1 → index=2（197 `{key:1,value:2}`、池2映射{5:1,1:2}、21402 12→0、21412 1→2）；21402 不足时 pos=3→“道具数量不足。”；pos=13/pos=0→“祭坛位置无效。”；已抽 pos=1→“该祭坛已经开启。”；DB `beast-trial:pool:2:pos:5=1`、`pos:1=2`、chapter=2、21411/21412 各2、21402 堆叠移除、货币60000/74000 不变。
- **过程留档（不虚报）**：① 首次 Phase B 失败：C80/196 已发送（GameSocket sys=80 msg=196）但 DB 未变；根因 `BeastTrialHelper.Validate` 误把 `pool>=chapter` 全判为0条，当前进行中池(pool==chapter)抽1次保存时抛 `InvalidDataException`；修正为 `pool<chapter` 12条、`pool==chapter` 0..11条、`pool>chapter` 0条后重新构建 Release（0错误10既有警告 99.89s）。② 二次 Phase B（`dbcheck-phaseB-firstrun`）第1抽已成功保存，但测试通过实例覆盖 `sz.postDrawResult` 无效（构造时 `regPb(197,e.postDrawResult)` 已捕获原型方法引用）；改用 `GameSocket.ins().PACK_HANDLER[80][196/197]` 包装真实解码回调后全绿。③ `diag-client.json/.png` 留档旧构建下 hook sendToServer 诊断（发送2次 80/196 均 ok、DB 未变）。
- **本轮未完成（不虚报）**：池3/4/5 与章节3..6 真实推进到 chapter=6、89 index4..12 成功分支仅配置核对（index3 value2 已在 chapter=2 实测 pass=1）；原生面板真实鼠标点击祭坛与 `ShouZuShenShiResultWin` 截图未做（脚本调用原生 `sendOpenAltar` 并尝试 `openWin('ShouZuShenShiWin')`，日志显示面板资源 shouzushenshi.json/szssTask_bg.png 等已加载）；池解锁条件通过夹具注入已继承刻印 counters（未走真实刻印 Roll/Replace）；自动回收仅验证选择写入，未开启特权提交 3/9 实际扣除；S80/196 断线重连/跨日重发未单独测试（登录入图已覆盖）；登录初始化既有提示“该任务分组尚无完整条件适配。”/“已完成自动治疗”未处理。
