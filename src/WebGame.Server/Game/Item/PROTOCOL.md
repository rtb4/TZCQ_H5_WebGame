# 背包协议依据

固定客户端为 `captures/objects/95/9589ea2b96a06fcff0190e214b810ad210505ecf9a4909e9cb911628e846cf03.js`。
历史实包只使用 `captures/session-20261122-192801-dc137c20/websocket.jsonl`，不访问正式服。

## 编解码与字段

- 模块59907：`sendBagData/doBagData`、`sendUseItem`、`sendUseItemByUid`、
  `sendDiscardItem`、`doAddItem/doItemCountChange/doDeleteItem`。
- 模块462848：`ItemData.parser/setAttData`，全部分支已阅读。
- 模块348301：Bag=1、QuickUse=2、Ring=8。
- 模块286905：`ItemConfig`没有`overlayCount`默认值；
  模块59907 `getItemBagIndex`明确在缺少该字段或为1时不合堆。

全部自定义数字采用小端：

| 方向/消息 | 正文 |
| --- | --- |
| C3/1 | int bag |
| S3/1 | byte阶段、byte bag、int数量、完整ItemData数组；阶段0清空旧容器 |
| S3/3 | int bag、完整ItemData、int提示、int来源、int首次 |
| S3/2 | double UID，12个int：bag/index/count/mergeItemId/jadeExp/isInsure/randQuality/deifyRate/isGodSkill/soulLv/rechargeNum/来源 |
| S3/4 | int bag、double UID、int提示 |
| C3/7 | int bag、double UID、int数量，共16字节 |
| C3/8 | int物品配置ID、int数量、int调用方参数（常规角色0，已核实充值卡批量窗为主背包1） |
| C3/14 | double UID、double附加参数、int数量、int角色ID、int bag、int剩余批次 |
| C3/18 | int物品配置ID、int数量、int原始选项索引、int剩余批次 |
| S3/14 | int剩余批次、int奖励数；每项四int：type、id、数量、effect |
| S3/22 | int数量；每项三int：itemId、used、group |
| S3/23 | 三int：itemId、used、group |

模块59907 `sendUseGift` 的选择编号为 `OptionalGiftConfig.options` 原始一基索引，
不是职业过滤后的新编号。模块119160 `BagGiftMoreWin2` 在职业过滤后用 `findIndex`
恢复原索引；`remaining` 仅是客户端批量领取的剩余请求数，不是角色编号或权限参数。
S3/14 的 `effect=0` 有历史实包依据；模块202729 `RewardData.create` 将其解释为表现效果。
自选成功必须回复 S3/14，客户端依此结束批次。其他入口仅在确有资源奖励时增加奖励展示，
等级、经验、特权和背包事实仍使用原有差异消息。

`ItemData`公共头为double UID、5个int（配置ID、数量、bag、绑定、index）、
6个int（msgType、合并ID、经验玉经验、保险、随机品质、神铸）。
msgType=1后为8对基础属性、8对扩展属性、int红装品质，共184字节。
其他分支为int神技标记、8个int（召唤等级/经验、过期时间、祝福、灵魂等级、
充值数、白星、金星）；只有神技标记为1才继续读取技能数量与技能ID数组。
当前普通道具神技标记为0，共88字节。实包1301..1308行新增1000001..1000008
基础装备也使用msgType=0；本地无实例词条的基础装备按此分支编码，
不能将所有EquipConfig物品一律输出msgType=1。

## 事务与本地约束

- 背包持久化真实空格Index；删除不会重新编号其余实例。
- 缺少叠加上限按1处理，装备始终单件；普通奖励默认绑定，并优先尝试符合条件的乾坤袋。
  新手初始化按实录显式指定容器和未绑定：两石bag2各51，八件装备bag1各1后自动穿戴。
  快捷容器容量来自BagCapacityConfig[2]的baseSize=5，不能套用主背包240格。
- UID采用主代理统一的角色编号块；穿脱沿用UID，新增不跨角色分配块且保持double整数精度。
- 按实例使用只消费准确 UID 与容器中的实例，允许主背包1、快捷容器2、乾坤袋8；
  按编号及自选请求先校验总量再扣除主背包与乾坤袋堆叠。
- 本服单次使用上限500，用于限制解析和发物工作量。客户端 C3/14 自动按500分包，
  C3/8、C3/18 未保证分包，超过上限会提示减少数量并保留物品。
  未知附加参数、次数约束、系统效果和高级条件拒绝并保留物品。
- 普通物品的`attrs/addAttr`并不自动成为角色永久属性。
- 背包索引使用一基`1..容量`；主包与仓库容量来自`BagCapacityConfig`，乾坤袋容量来自成长227当前特殊属性541。
  普通奖励优先进入已激活且`ringLv`达标的乾坤袋，无法完整容纳则回到主背包；仓库不参与材料消耗。
- 新增、删除、数量和格位变化使用差异消息；整理与移动追加全量3/1校正格位缓存。
- `ItemUseHelper` 将全部76种配置类型显式登记，已核实效果与预留玩法分开；
  固定奖励仅展开真实 `useArg`，自选读取真实 `options`，随机礼包仅接受文案与完整候选
  能唯一核对的概率。`jumpUse`、描述类别及附加属性会优先保留专属入口，不能只按类型发奖。
  具体支持边界见[使用架构](README.md)与[礼包解析](GIFTS.md)。
- 同时保留已证实的经验卷、直升丹、685开启道具及礼包特权卡270126/270128/270183；
  特权使用useType38，期限、属性与来源见[礼包依据](../../Data/Protocol/novice-gifts.md)。
  三职业技能书没有通用useType，独立走C2/45，不能把它们误放入C3/8分支。
  等级丹0/76见Exp目录。
- 请求由RegisterItemHandlers逐条注册，独立正文方法不再读取或分支判断消息号。
  未知3/1容器仍按每连接、每路由仅记录一次且不回包；日志较原LogUnsupported增加容器号
  和“不发送背包数据”的说明，不返回空背包或额外提示包。

## 丢弃与销毁边界

- 模块59907 `sendDiscardItem`按bag、UID、数量写入3/7；数量为0时客户端不发送。
  模块438347 `BagDiscardWin`的数量上限是该实例持有量，没有使用道具的500限制。
- 模块180028 `BagIconItem.dragDropOut`拒绝负数量、交易中、ItemDesc.type=74、
  投保实例、安全区物品；非可交易物品且ItemDesc.deal含7时提示“该物品不可销毁”。
  模块746987 `DealCC.isCanDeal`只检查ItemDesc.deal含1；
  模块495328中destruction=7。
- 可交易且未绑定的实例进入真实场景地物；绑定或不可交易实例按客户端确认分支直接销毁。
  固定LanguageConfig的bagtips1明确为“不可交易物品丢弃后会直接销毁，确认是否丢弃”。
  `ItemDescConfig.deal`缺省时不表示禁止销毁：客户端按“无交易、无禁止销毁”走确认后销毁，
  只有明确包含`7`且不包含`1`时才拒绝。
  主背包与乾坤袋均可发起丢弃。地物保留完整数量、绑定、星数和实例属性；拾取者获得新UID。
  一个地物代表整堆是本地规则，因为`sceneDropProto`没有数量字段。
- 玩家地物立即允许同场景近距拾取；自动拾取仍只允许物主。寿命沿用`CombatConfig`地物寿命。
  地物以自身到期任务清理，不依赖场景怪物时钟；停服时尚未拾取的地物不保证保留。
- 丢弃先登记不可见预留，再保存扣物；保存确认后才广播。结果不明时保持预留并由角色确认状态决定发布或撤销，避免重复生成。
- 模块545912 `Entity.isSafety`调用模块118524 `GameMap.checkSafety`；
  模块782189 `createSafeLightEff`将当前ScenesAreaConfig.safeArea的posX/posY逐格登记。
  本地按当前地图Area.safeArea和角色可信网格坐标检查，仅命中安全格时拒绝销毁。
- 本地物品模型尚无投保、交易中状态，生成的实例均未投保且当前未开放交易；
  后续引入这些状态时必须把限制接入同一提交路径。
- 销毁仅修改统一事务候选快照，成功提交后发送既有3/2或3/4差异；落地拾取使用同一候选保存链。
  主会话没有C3/7或S3/7样本；上述字段及销毁区分来自固定客户端静态调用链，
  不发送臆造的3/7返回码或空回包。

## 整理、存取、回收与熔炼

- `C3/5`整理及`C3/13`移动已按一基格位接通；整理按ItemConfig.sort降序、物品编号、原格位稳定排序，兼容实例才合堆。
  完整移动保留UID，拆堆分配新UID；格位变化后发送来源和目标容器全量，刷新客户端格位映射。
- 仓库容器3按特殊属性8或当前地图`StoreWin` NPC两格授权，并校验`depotLimit`；扩容请求返回固定容量且不扣材料。
- 普通回收读取`ItemConfig.recycleRewards`，特权35的额外组读取`secRecycleRewards`原值；刻印只对元宝追加配置加成。
  仙玉回收使用`param=1`并核验成长/图鉴资格与`XianYuRecycleConfig.reward`一致性。
- 熔炼独立使用`C/S127/25`及`PetSwallowConfig`选择协议，奖励仅读`ItemRecycleConf[2].awards`；与创灭吞噬分离。
  回收和熔炼选择按`ItemRecycleChooseMexConfig`互斥；自动熔炼使用设置208和原客户端计时器。
- `C3/9`及`127/25`没有可信的自动/手动来源字段。服务端不把配置提醒强加到显式UID操作；自动候选保护缺口见[回收说明](RECYCLE.md)。
- 完整范围、本地规则和验收项见[背包交付](BACKPACK.md)、[仓库与乾坤袋](Storage/STORAGE.md)、[回收](RECYCLE.md)和[熔炼](Smelt/SMELT.md)。文档不表示已编译或实机验收。

## 实包定位

- 2877行C3/8使用280310；2879行S3/4删除，随后0/40和0/83开放685。
- 8801行拾取后8812行S3/3新增612012；8821行C3/8；
  8826行S3/4删除；8851行S0/7增加1000000经验。
- 63176行999级使用612012两张，63178行扣物，63208/63209行达到1001级；
  不按1000级裁剪已通过使用前校验的整批经验。
- 116795行C3/8使用 `[1010041,1,0]`，116800行S3/14为
  `[0,1,1,1000441,1,0]`；117034/117041行存在同类实际奖励回执。
- 固定主包 `sendUseGift` 位于字符偏移3804711，`postUseItemBack` 位于3775021；
  自选界面读取配置位于3919155、恢复原数组索引位于3921903。

本轮仅静态审阅字段和调用链，未编译、启动或运行测试。

新手发放的完整行号、绑定、槽位及开服礼包区分见
[新角色出生](../../Data/Protocol/new-role-spawn.md)；
快捷两石已接入传送，详细落点、地图限制及本地随机规则见[旅行与药品](TRAVEL-MEDICINE.md)。
`useCount`是每日或永久使用次数，不是源道具消耗数量；无限石不扣物。
次数在候选中和效果一起保存，登录、传送及连续在线跨日刷新S3/22，普通变更发S3/23。
同次使用固定业务日，避免午夜读取和写入落在不同日期。

## 猎魔图鉴掉落口径修正（2026-12-20）

**现象**：仙魔谱/猎魔图鉴卡片（354054~354061「怒涛双斧」等 8 张，面板底部写「获取途径：13大陆以上怪物」）在任何地图都没掉过，日志 `猎魔图鉴掉落` 全为 0 条。

**根因（两条叠加）**
1. 权威口径是 `TuJianConfig[id]["0"].gainParam[2]` 指向的 `GainItemConfig`，不是 desc1 文案。id124~136 的 `gainParam=[13,7014,772]`，而 `GainItemConfig[772]={gainWay:[7,"LeadBoss2Panel",0,55],des:"55阶以上领主BOSS掉落"}`。即这 8 张卡是**55 阶以上领主BOSS**掉落，desc1 的「13大陆以上怪物」只是客户端展示文案。
2. 旧实现 `AtlasDropHelper` 用实例名里的「(N大陆)」判大陆、按大陆野怪均匀抽，与 gainItem 语义完全不同；而 13 大陆主城 `50014/7014` 在 `monster-spawns.json` 里 0 条刷新点（2~18 大陆场景 7004~7018 全是 0 条），所以哪怕按旧口径也永远不可能命中。

**改法（`Game\Combat\AtlasDropHelper.cs` 重写）**
- 逐条读 `gainParam[2]` → `GainItemConfig.gainWay`：
  - `[7,"LeadBoss2Panel",0,N]` → 领主BOSS 阶数门槛 N；
  - `[7,"LeadFuBenPanel",layer,index]` → 按 `NewLeadBossConfig["1"][index].tagLevel` 折算阶数（1067/1072/1078 = 67/72/78 阶）；
  - `[7,9,layer]` → 瑶池圣地分层；其余仍走 desc1 场景兜底；「N大陆礼包」不进怪物掉落。
- 阶数表取 `NewLeadBossConfig` 全部 395 个 `bossId → tagLevel`（最高 88 阶）。
- 击杀时逐条判定，命中后与装备同批落地（`RollDrops` 返回列表，`CombatHandler` 逐个加入候选）。
- 爆率改由 `Data\local-combat-rules.json` 的 `atlasDropRules.leadBossChanceBps` 控制，本机设 `10000`（必掉，每次击杀最多 3 张），瑶池分层仍为 1.5%/BOSS 8%。
- `ServerEngine` 启动时调 `AtlasDropHelper.WarmUp(config)`，启动日志即可核对来源统计。

**验证**
- 启动日志：`猎魔图鉴自检：可掉条目 99 件（领主阶42/指定领主0/场景57），领主100%，场景1.5%/BOSS8%，领主BOSS模板 395 个，最高88阶。`
- 可掉 55 阶的地图（`minMapShowIds` 内领主BOSS 阶数）：火龙圣地29层 402029（120167/120168，67/68 阶）、30~36 层逐层递进（36 层 402036 = 120185/120186/140134，85/86 阶）、摘星祭坛二层 401029/401044（120166，66 阶）、后魔神庙二层 401028/401043（120164，64 阶）等，共 27 张图 ≥55 阶。这些图的固定刷新点由 `FixedBossSpawnHelper` 按模板坐标生成，本次启动无「没有可达通行格」异常。
- 编译 0 错误，已重启（pid 17076，18082 监听）。

**未做**：13 大陆及 2~18 大陆主城仍然没有刷怪点，「N大陆以上怪物」文案与真实掉落来源不一致；是否给大陆图铺怪另行确认。

### 补充核查：荒野领主BOSS图（400087~400130）不需要再补怪

前一节写的「55 阶+ 领主BOSS 只存在 401/402 图」不准确。逐图核对后确认：
- 荒野领主BOSS图（逢魔山谷 400093、灵枢浮墟 400129、珊瑚夜宫 400087 等）`InstanceConfig.minMapShowIds` 里写着对应阶数的领主BOSS（如 400093→120155=55 阶、400129→120167=67 阶）。
- `OpenAllInstances=1` 时 `AddHighLandMinMapSeeds`（由 `AddPrivateInstanceMonsterSeeds` 内部调用，先于 `AddFixedBossSpawns`）会按 `minMapShowIds` 给每个实例补一颗 `local-highland-seed` 种子，落在中心连通区。启动日志实测：`400093 现有点 120155x1@93,93`、`400129 现有点 120167x1@56,56`，166 张荒野图都成立。
- 也就是说图鉴卡的领主BOSS 来源本来就有怪，之前打不到纯粹是 `AtlasDropHelper` 按「(N大陆)」判定的问题，与刷怪无关。

为防个别图漏种，`FixedBossSpawnHelper` 新增荒野分支 `WildLeadBossSpawns`：只对 `400001~400200`、`InstanceId==SceneId`、`minMapShowIds` 含 120101~120186 且该怪物尚无刷点的图补一个固定点（`local-wild-map-lead-boss-inference`），已有刷点的一律跳过不覆盖；`AddFixedBossSpawns` 在有新增时打一行汇总日志。本次启动新增 0 处（全部已有种子）。

**当前结论**：13 大陆 8 张卡（354054~354061）打开图鉴点「获取途径」→ 领主BOSS 面板 55 阶 → 逢魔山谷(400093) 打 120155 即可掉落，本机领主BOSS 100% 掉、每次最多 3 张。

### 掉落口径收紧（2026-12-20 二次调整，按用户要求）

用户反馈「卡片掉得有点多」，改为**只认各大陆BOSS**：
- `AtlasDropHelper.RollDrops` 增加 `mainlandBossMap = instanceId is >= 400001 and <= 400200` 门槛，领主阶/指定领主两类条目只在各大陆/荒野BOSS图（逢魔山谷400093、灵枢浮墟400129 一类，`InstanceId==SceneId` 且 `minMapShowIds` 指向该BOSS）掉落；**副本 401xxx/402xxx（火龙圣地、摘星祭坛、后魔神庙二层等）复用的同名领主BOSS 不再掉图鉴**，避免一张图连刷。
- 单次击杀只结算一张：命中即 `break`（原为最多 3 张）。
- 瑶池圣地分层（354018~354032）规则不变，仍按场景分层掉。
- 爆率仍由 `Data\local-combat-rules.json` 的 `atlasDropRules.leadBossChanceBps` 控制，现为 `10000`（每只大陆BOSS 必给 1 张）；要再稀一点只改这个数值即可。

编译 0 错误，已重启（pid 25844，18082 监听）。启动自检：`猎魔图鉴自检：可掉条目 99 件（领主阶42/指定领主0/场景57），领主100%，…`。

### 掉落源最终口径：只认「N阶『领主』BOSS」（2026-12-20 三次调整）

用户口径：各大陆只有领主BOSS掉，至尊BOSS、火龙BOSS、稀有不掉，其他不变。
- `BossTierMap` 只收 `bossId` 落在 `120101~120186`（`MonstersConfig` 名字为「N阶『领主』BOSS」）的行，阶数仍取 `tagLevel`。同表 group2（尸王/虹魔教主这类普通怪）、group3（法象BOSS 150xxx）以及至尊(130xxx)/火龙(140xxx) 全部排除，`bossTier==0` 时直接跳过。
- 叠加前一条的地图门槛：只有 `400001~400200` 各大陆BOSS图内的领主BOSS可掉，副本 401/402 复用的同名BOSS不掉；单次击杀最多 1 张。
- 瑶池圣地分层（354018~354032）与其他系统不变。
- 启动自检由 `领主BOSS模板 395 个，最高88阶` 变为 `领主BOSS模板 86 个，最高86阶`（pid 23072 实测），即普通怪/法象/至尊/火龙已全部出表。

## 荒野图（各大陆BOSS图）普通小怪补种 —— 珊瑚夜宫镜像只有领主没小怪

2026-12-20 01:12 / pid 29360

### 现象
珊瑚夜宫面板（1023x639 贴图）写「刷新首领：53阶『领主』BOSS / 刷新怪物：夜宫刺客」，按钮「进入镜像③」，用户实测镜像3只有一只BOSS、小怪一只不刷。

### 根因
`NewLeadBossConfig` 的 group"2"（普通怪，key 1~88）把 100055 夜宫刺客 / 101055 夜宫战士 挂在
`scene = [[400087,400087,80055],[400088,400088,80055],[400089,400089,80055]]`，`max=600`。
但 `Data\monster-spawns.json` 里这三张图的这些模板条目全是 `enabled:false`（抓包缺坐标），
`LoadMonsterSpawns` 只收 `blockers.Count==0` 的条目，所以进图只有 `AddHighLandMinMapSeeds` 补的那颗 120153 领主BOSS。

### 改法
`Data\GameConfig.Monsters.cs` 新增 `AddWildLeadBossMinionSeeds()`，在 `AddFixedBossSpawns()` 之后调用：
- 读 `NewLeadBossConfig["2"]` 每行 `bossId[]` + `scene[][]`，取每段前两个数为实例号；
- 只处理 `400001~400200` 且 `InstanceId == SceneId` 的大陆BOSS图；
- 用现成 `AddRealmDensitySeed(map, entries, "local-realm-density-seed")` 在最大连通可走区均匀铺点，每模板 8 只、15 秒重生；
- 已有同模板刷点的图由密度补种自身跳过（不覆盖抓包原有刷点）；
- 每图打一行 `荒野小怪补种：{实例} 怪[...] +N 只（本图怪物总数 M）`，末尾一行汇总。

### 实测（pid 29360 启动日志）
```
[01:12:40] 荒野小怪补种自检：114 张大陆BOSS图补 1800 只普通怪。
[01:12:40] 荒野小怪补种：400089 怪[100055,101055] +16 只（本图怪物总数 17）
[01:12:45] 猎魔图鉴自检：可掉条目 99 件（领主阶42/指定领主0/场景57），领主100%，场景1.5%/BOSS8%，领主BOSS模板 86 个，最高86阶。
```
- 珊瑚夜宫 400087 / 400088：各 +16 只（本图怪物总数 77，抓包原有怪多）；
- 珊瑚夜宫 400089（镜像③，用户所在这张）：+16 只（本图怪物总数 17 = 1 只 53 阶领主 + 8 夜宫刺客 + 8 夜宫战士）；
- 编译 0 错误，18082 唯一监听 pid 29360。

### 注意
- 小怪只是「进图有怪、可打」，图鉴卡仍只在 `120101~120186`（各大陆『领主』BOSS）身上掉，普通小怪不掉卡（口径未变）。
- 其它 111 张大陆BOSS图的补种清单同样已铺，各图最多 20 条日志已放开为全量，需要哪张图的明细直接 grep `荒野小怪补种：{实例号}`。

## 「买了回城石，快捷栏不加数量」

### 现象
快捷使用栏（容器 2，5 格）里的「回城」格子长期显示石头图标 + 黄色「＋」（= 数量 0，点了去商城买），商城买了回城石后该格子仍不变。

### 根因（两层）
- 客户端快捷栏只认容器 2：主包 `BagType` 枚举 `t[t.Bag=1]="Bag", t[t.QuickUse=2]="QuickUse"`，快捷栏取货走 `iBag.getGoodsByTypeAndId(QuickUse, SceneBaseConfig.backCityStone)`，回城石/随机石还有「count>1 才算有货」的附加判定。
- 服务端商店买东西走 `ShopHelper`（第 114 行）`RewardHelper.Apply(role, config, Scale(goods, count))`，`Apply` 的 `bagType` 默认 1 → `BagHelper.Add` 落**主包**。原 `Add` 里只有万界(19)/星盘(18)/飞升符文(21)/武神(17)/龙神(13,14)/魂兽(15)/乾坤袋(8) 的容器改写，**没有「按 ItemConfig.bagType 落位」的规则**，所以 13 件 `bagType=2` 的快捷道具全进主包。
- 实据（角色 6「逍遥」StateJson）：`300002` 一份 **1000 个在主包（BagType=1）**、只有 1 个在容器 2；其余 7 个角色回城石/随机石都在容器 2 —— 与「买了不加」完全对上。

### 改法
- `BagHelper.Add`：容器改写链之后新增一条独立判断 —— 入参 `bagType==1` 且 `ItemConfig.bagType==2` 时改写到 2。
- 新增 `BagHelper.NormalizeQuickUse(role, config)`：登录时把主包(1)/乾坤袋(8) 里散落的 `bagType==2` 道具 `Add(..., 2)` 成功后再 `Remove(老 uid)`；容器 2 满（`GameplayException`）则跳过保留原位；累计件数打一行日志。
- `LoginHandler` 登录提交块：`NormalizeBagPageLogin(candidate);` 之后调用 `BagHelper.NormalizeQuickUse(candidate, config);`。

### 参与落位的 13 件（ItemConfig.bagType=2）
`21152 灭霸手套`、`21286/100030 九霄剑阵·天罗`、`300001 随机石`、`300002 回城石`、`300004 组队召唤令`、`300005 行会召唤令`、`300023/300024 无限随机/无限回城`、`300025 军神召唤令`、`300027 大陆直飞`、`340001 万年雪霜`、`730100 唤龙灵珠`。
`overlayCount`：300001/300002 = 99999999，300004/300005 = 999999，340001 = 99999 —— 1000 个回城石只占容器 2 一格，5 格容量足够。

### 验证
- `dotnet build -c Release` 0 错误（14 警告基线不变）；重启后 18082 唯一监听 pid 15276。
- 关键日志：`快捷栏整理：{角色名} 把 {N} 件快捷道具挪进快捷使用栏。`（首次登录触发；角色 6 应报 1 件=1000 个回城石并入原 1 个）。
- 复测口径：角色 6 登录 → 快捷栏「回城」格子直接显示数量（1001），商城里再买一次应即时加进该格子。

## 「精锐兵/骁勇士/五虎将这三个图的卡片也没有掉落记录」

### 现象
图鉴第 5~7 页签（精锐兵 suitType8 / 骁勇士 suitType9  / 五虎将 suitType10）里的卡（如 `[精锐]无当军 354097`、`[精锐]飞熊军 354100`）0★ 未激活、8 件套 0/8，底栏「获取途径：封神试炼·一层」，实机一只不掉。

### 根因（两条）
1. **五虎将错挂到瑶池圣地**：`TuJianConfig[178..182][0].gainParam=[15,7016,1636..1640]`，`GainItemConfig.gainWay=[363,6,0..4]`。旧 `ParseEntry` 只要 gainWay[1] 是数字就当「瑶池圣地 gainWay=[7,9,层数]」，于是五虎将变成「瑶池圣地1~5层」——而 261401~261403 只有三层，181/182 两层根本不存在，178~180 也只在错误的图里。
2. **精锐兵/骁勇士虽然映射对，但地图没怪**：36601~36607（封神试炼一~七层）、36611~36616（封神战场）在本轮补种前是空图，`sceneChanceBps=150`(1.5%) 又没有可杀的怪，图鉴自然是 0。

### 改法（`Game\Combat\AtlasDropHelper.cs`）
- 数字型 gainWay 只认 `[7,9,N]` 才算瑶池圣地（`gainWay[0]==7 && gainWay[1]==9`），`[363,6,N]` 落到 desc1 兜底解析 → token 取 `々` 之后去尾「界」：`肉身成圣`(26401) / `风雷噬魂`(26403) / `业火轮回`(26404) / `八九玄虚`(26405)。
- `AtlasEntry` 增 `Suit` 标记（`TuJianConfig.suitType ∈ {8,9,10}`），这套「只挂 2~18 只怪」的场景卡单独一档爆率：普通怪 5%、BOSS 30%（`local-combat-rules.json` 的 `suitAtlasChanceBps` / `suitAtlasBossChanceBps`，两份配置一致）。
- 自检日志加「其中套装 N」与「套装场景x%/BOSSy%」。

### 18 张卡的实际落点（desc1 解析结果，已逐条核对 InstanceConfig 名字）
| 页签 | 卡 | 实例 |
|---|---|---|
| 精锐兵 | 虎豹骑165 / 陷阵营166 / 无当军167 | 36601 封神试炼·一层 |
| 精锐兵 | 丹阳兵168 / 西凉骑169 | 36604 封神试炼·四层 |
| 精锐兵 | 飞熊军170 / 先登士171 | 36606 封神试炼·六层 |
| 精锐兵 | 神射营172 | 36607 封神试炼·七层 |
| 骁勇士 | 夏侯惇173 / 许褚174 / 典韦175 / 庞德176 / 孙策177 | 36611/36612/36613/36615/36616 封神战场 |
| 五虎将 | 关羽178 / 张飞179 | 26401 肉身成圣々圣界 |
| 五虎将 | 赵云180 | 26403 风雷噬魂々圣界 |
| 五虎将 | 马超181 | 26404 业火轮回々圣界 |
| 五虎将 | 黄忠182 | 26405 八九玄虚々圣界 |

### 验证
- `dotnet build -c Release` 0 错误（14 警告基线）；重启后 18082 唯一监听 pid 29524。
- 新自检：`猎魔图鉴自检：可掉条目 99 件（领主阶42/指定领主0/场景57/其中套装18），领主100%，场景1.5%/BOSS8%，套装场景5%/BOSS30%，领主BOSS模板 86 个，最高86阶。`
- 怪源同时在位：封神试炼/战场 36~56 只/图（`封神大世界补种小怪` 日志），圣界五图各 10 只守护者（`AddPrivateInstanceMonsterSeeds`，单次挑战）。
- 命中日志沿用 `猎魔图鉴掉落：实例36601(封神试炼·一层) 怪42xxx 命中354097(无当军) 来源「封神试炼·一层」`。

## 武神碎片「无法使用」与武神装备随机箱打不开（2026-12-20）

### 现象
- 背包里 `武神碎片·沧澜神女(83002) ×11` 双击浮窗点「使用」报「无法使用」，碎片不消耗。
- `武神装备随机箱(83087) ×1` 同样打不开。

### 根因
1. `ItemConfig[83001~83008/83065]` 是武神召唤碎片，**没有 useType**；旧 `ResolveEffect` 落到 `useType=-1` 的保留分支，直接拒绝。碎片真正的去处是 `SummonStarUpConfig[武神id][星].shardItem`（1002 的召唤碎片就是 83002，每星 10 枚，第 1 星即「集齐10枚召唤」），但服务端此前**没有 26/3 升星协议**，面板点升星也走不通。
2. `ItemConfig[83087]` 是 `useType=48 / useArg=50`，全服没有任何以 50 为键的抽取表；旧逻辑落到 `FlippingFunHelper` 只认 12060/274601 → 抛「翻翻乐宝箱配置无效」。说明文与 `awardPreview` 一致：从 武宗3星(83048)/武宗4星(83049)/武宗5星(83050)/武神专属5星(83051) 四件自选箱里随机一件。

### 改法
- 新增 `Game/Wargod/WuShenStarUpHelper.cs`：星级存 `Counters["wushen:star:<武神id>"]`（0=未召唤）；`Up()` 按下一星配置扣 `costs`（灵符）+ `shardItem`（本尊碎片，缺口用 `replaceShard` 万能碎片补，与客户端 `WuShenData.checkUp` 同口径）。
- `WuShenHandler`：注册 **26/3 `sendUp(id)` → 回 `[id, level]`**（客户端 `postUpBack` 读 2 int）；`26/1` 的 dataMap 段由恒发 0 改为下发已召唤武神 `id + [星级, 部件数=0]`，面板能直接看到星级。
- `ItemUseHelper.Use()`：武神碎片先把数量按整星截断（双击只带 1 件时按 10 枚一次），再由 `Consume` 扣碎片；`ResolveEffect` 新增碎片分支，只补扣灵符并把星级 +N。
- `ItemUseHelper.Registry.cs`：`PreviewRollBoxIds` 加入 83087，按 4 项 `awardPreview` 等概率抽一件（抽到的自选箱是 useType7，可继续正常自选）。

### 验收
- 双击 83002：扣 10 枚碎片 + 200000 灵符，`Counters["wushen:star:1002"]=1`，武神面板「沧澜神女」显示 1 星。
- 打开 83087：得到 83048/83049/83050/83051 之一。
- 追加：至尊武神召唤卡 83057~83064（useType=1/dropId=1200002~1200009，`descIndex 8022~8029` 描述类别 270，旧入口报「该道具的描述类别需要独立玩法处理」，日志实录 83063 被拒）——`WuShenStarUpHelper.TryFindBySummonCard` 按 83057+n ↔ 武神 1001+n 映射，未召唤时使用即置 1 星，重复卡按该武神 `shardItem.count` 折算碎片返给背包。

## 双击武神碎片提示「武神降临未开启」（2026-12-20）

- 现象：背包双击 `83002 武神碎片·沧澜神女`，快捷使用面板点「使用」→ 弹窗「武神降临未开启」，碎片不扣、星级不动；服务端日志没有对应的道具使用拒绝记录。
- 根因：客户端在发包前先做「系统开启」判定。快捷使用的入口会走全局 `isSysOpen(973, true)`（`OpenSystem.checkSysOpenByTips` → `OpenSystem.checkSysOpen(973)`），`SystemType.WuShen = 973`。`OpenSystemConfig[973]` 带 `openTaskId = [40, 2900, 290003]`，要求主线任务 40/2900/290003 已完成；本服没有主线任务体系（角色 `StateJson.Tasks` 里只有 achievement / countrywar 等家族，没有任何 main 任务记录），该条件恒不满足，于是回落 `getNoOpenTips(973) = funName + "未开启"`，即「武神降临未开启」。
- 服务端并不缺东西：`OpenAllSystems=1` 已把 973/975/976/985/988/1002/1003 全部写进 `OpenSystems`（角色 1 共 758 项），`26/1` 面板、`26/3` 升星也早已接通。
- 改法（纯前端适配，不动主线任务数据）：新增 `WebRoot/wushen-open-adapter.js`，包装 `window.OpenSystem.checkSysOpen`，对 `funName = 武神降临` 的 973/975/976/985/988/1002/1003 直接返回 `true`；其余 id 原样透传（等级、转生、大陆、充值等条件不受影响）。脚本 500ms×240 次轮询补装，避免主包未加载完。`boot.js` 在 `compound-day-adapter.js` 之后注入，`WebServiceEngine.cs` 的 `/local/{file}` 白名单已加 `"wushen-open-adapter.js"`。
- 验证：`/local/wushen-open-adapter.js` 返回 200；`/local/boot.js` 已包含该脚本引用。客户端 `Ctrl+Shift+R` 强刷后，碎片「使用」应直接进入整星升星（10 枚碎片 + 对应灵符），不再弹「武神降临未开启」。

## 武神出战：面板弹「尚未解锁武神出战功能」（2026-12-21）

- 现象：武神碎片可用之后，点「武神出战」按钮直接弹窗「尚未解锁武神出战功能」，面板打不开。
- 根因：`WuShenFightPanel.openCheck` → `WuShenSys.isUnLockDeploy()` 只扫 `deployMap` 里 `isUnlocked` 为真的战位；而 `deployMap` 唯一的填充来源是 26/1 的第一段（每个战位 5 个 int + 2 个 double），服务端此前这一段恒发 0 条，所以 `isUnLockDeploy()` 永远为假。
- 协议口径（客户端 WuShenSys 实读）：
  - 26/1 第一段：战位条数 → 每项 `[pos, id, maxCD, leftTime, isCall]` + `double maxPower` + `double maxQiGe`，收到即 `isUnlocked=true`；
  - 26/2 `sendDeploy(pos,id)` → 回 `[pos,id]`（postDeploy 直接写 `deployMap[pos].id` 并置 isUnlocked）；
  - 26/5 `sendCallOrRecall(pos)` → 回 `[pos,maxCD,leftTime,isCall]`（postSummonBack）；
  - 26/10 `sendLockPos(pos)` → 回单个 `pos`（postUnlockPos），随后需要补发 26/1 才能让客户端拿到解锁态。
- 改法：新增 `Game/Wargod/WuShenDeployHelper.cs`（`wushen:deploy:<pos>` 上阵、`wushen:call:<pos>` 出战、`wushen:pos:<pos>` 付费解锁；战位开放按 `SummonBattleConfig[pos].openId` 查 `OpenSystems`，无 openId 且带 `costs` 的必须真付过，无 openId 无消耗的默认开放）；`WuShenHandler` 注册 26/2、26/5、26/10，并把 26/1 改写为 `GameByteWriter` 编码，第一段下发全部已解锁战位（本服 pos1 的 openId=988 已在 OpenSystems，pos2 需 83016×1 解锁）。
- 已验证：编译 0 错误、服务重启监听 18082；角色 1 当前 `wushen:star:1002=1`、`wushen:star:1007=1`（碎片使用已生效），战位 pos1 可上阵。
- 未接：武神本体作为战斗分身参战（`SummonArrayConfig[id].monsterId` 91001~91017、`summonCd/reliveCd`、`inheritDes 继承主角20%`）在服务端仍无召唤物实体，上阵只落事实与面板状态，战斗里暂时不会出现武神单位。

## 武神出战实体（26/5 出战 → 场景里的真实召唤物，2026-12-21）

- 背景：客户端把武神当“宠物实体”渲染——`Pet.isPet` 为真时，`getWuShenIdByMonsterId(EnProp.configId)` 会反查 `SummonArrayConfig` 拿 `lineEff / modelRes / nameShowImg`，还会画「武神连线」。也就是说服务端必须真的在场景里生成一只 `configId = SummonArrayConfig[id].monsterId`（1001~1017 → 91001~91017）的召唤物，面板状态本身不会让武神出现在战斗里。
- 复用既有技能召唤框架（`SkillSummonHandler`）：实体有独立生命、独立技能池、独立冷却，AI 主动攻击当前场景怪物、跟随主人、由主人的 100 毫秒调度推进，和道士宝宝同一套生命周期。
- 新增 `Game/Wargod/WuShenSummonHandler.cs`（partial NetworkEngine）：
  - `SyncWuShenSummonsAsync(session)`：按 `wushen:deploy:<pos>` + `wushen:call:<pos>` 对齐场景实体——该出战的补齐、召回/空位的移除、换武神或星级变了的重建；幂等，在 26/1、26/2、26/5 后都会调一次，所以服务端重启或换图后打开面板就能恢复。
  - `SpawnWuShenSummonOwnedAsync`：用 `SkillAction{ SummonTemplateId = monsterId, SummonSourceGroup = 260000 + pos, Count = 1, MaximumOwnedCount = 1, DurationMilliseconds = 0, AttributeRate = 0.2 }` 走 `CreateSkillSummonsAsync`；创建后把 `FollowsOwner` 置真（跨图随行），并记录 `SummonStar` 供同步判断。
  - `ApplyWuShenBattleAttributes`：用 `SummonStarUpConfig[id][星级].battleAttr` 覆盖实体战斗面板（攻击 179/180、生命 2、防御 14/15…），随后重算生命上限；`attr`（给主角的收集属性）不动。
  - 同步过程整体包了 try/catch，实体生成失败只写日志，不影响 26/2、26/5 的正常回包。
- `SkillSummonInfo` 增加 `SummonStar` 字段（武神实体星级，普通召唤为 0）。
- 继承口径：`SummonArrayConfig.inheritDes` = 继承主角 20%，对应 `SummonStarUpConfig.rateAttr` 的 2000（20.00%），所以 `AttributeRate = 0.2`，其余战斗数值取星级 `battleAttr`。
- 涉及技能：模板 91002 的 `AiCfgClient[410035].skills = [185000, 196000, 207000]`，与 `SummonStarUpConfig[1002][1].battleSkillIds` 一致，均为 calcType=1 的伤害技能，可直接被召唤框架执行。
- 注意：`maxPower / maxQiGe` 目前仍下发 0（客户端战力气泡靠 26 号的 `doPowerChange` 推送，本次没接），面板上武神战力显示可能为 0，但实体、伤害、生命都是真的。
## 至尊宝（武神至尊宝）直购只发元宝

- 现象：打开「至尊宝」面板（1998元购买，右侧专属技能 斗战圣心/碎天震/陨星坠世/大闹天宫，底部 时装/头像/坐骑），点购买后只到账元宝（`RechargeListConfig[1012].yb = 1998000`），召唤卡与出战位都没有。
- 根因：该面板是客户端 `WuShenGiftWin2`（`this.type = 102`），购买走 `Recharge_ins().showReCharge(1012, RechargeType.addUpRecharge = 12, 10000*102+1 = 1020001)`；真实奖励在 `AddUpConfig[102][1]`。服务端 `PullAddUpGiftHelper.Groups` 的直购组清单里没有 102，于是落到通用直购兜底，只发 `RechargeListConfig.yb`，同时 `27/40` 也不下发 `dataMap[102]`，面板买完仍显示可购买。
- 修复：`PullAddUpGiftHelper.Groups` 加入 102，改由 AddUp 分支解析/校验/发货并回写 `addup-pull:102:1`；`27/40` 的 `type == 0 || type == 102` 自动带出购买态（`SendPullAddUpGiftStateAsync` 按 SupportedGroups 枚举）。
- `AddUpConfig[102][1].reward`：`83097 神〤至尊宝`（召唤卡，1009）、`83016 武神出战位`、`270330 1000元充值卡×20`、`382700 武道之巅·社交装扮（聊天框 723）`、灵符（type 0 / id 2）19980000。
- 召唤卡映射：`WuShenStarUpHelper.SummonCardIds` 原为 83057~83064 → 1001~1008 的数组下标算法，83097 编号不连续，改为字典并补 `83097 → 1009`；否则双击至尊宝卡会被当成未知道具。
- 1009 口径：`SummonStarUpConfig[1009][1]` 碎片 `83065 × 1`、`battleSkillIds [192000, 203000, 214000]`、`skillIds [230000]`（与面板四技能一致）、`costs 灵符 500000`；召唤后 26/1 面板与后续升星、`WuShenSummonHandler` 的实体生成都用同一份星级事实。

## 武神权柄上阵（26/7，裁决权柄台位）

- 现象：打开「裁决权柄」（dominionId=2）面板，三个台位都是绿色「+」（左紫品/右橙品/下紫品），点「+」没有任何反应，武神永远上不去。
- 客户端口径：`WuShenDominionShowItem` 点台位开 `WuShenDominionPlayedWin` → 列表项 `WuShenDominionPlayedItem` 三种按钮状态 `PutOn/Replace/TakeOff`，`onPlayedBtn` 统一走 `WuShenSys.sendDominionPlayed(dominionId, pos, state===PutOn||Replace ? 武神id : 0)`，即 **26/7 裸三 int**；回包 `postDominionPlayed` 读 `[权柄, 台位, 武神]`，写 `dominionPlayedMap[权柄][台位]=武神`，首次上阵弹 `TipsSuc("上阵成功")`，台位数达到 `battleLimit` 时自动开 `WuShenDominionShowWin`。
- 根因：服务端 `WuShenHandler` 只注册了 1/2/3/5/6/8/9/10/13/15/16/20，**完全没有 26/7**，点击后没有回包；同时 26/1 每个权柄后面恒写「该权柄已出战记录条数 = 0」，所以就算上阵成功，重开面板也会全变回「+」。
- 配置：`SummonDominionBattleConfig[权柄][台位]` = `{dominionId, pos, qualityLimit, bgRes, condDes}`（紫品=2、橙品=3、红品=4、金品=5）；`SummonDominionSkillConfig[权柄]` = `{attr, battleLimit, skills:{0:[技能]}}`，`battleLimit` 是激活权柄技能所需台位数；一尊武神能同时占几个台位看 `SummonStarUpConfig[武神][星级].battleCnt`（当前 1002/1007 都是 1）。
- 改法：新增 `Game/Wargod/WuShenDominionHelper.cs`（事实计数器 `wushen:played:权柄:台位 = 武神编号`，0/缺省为空位）；`WuShenHandler` 注册 26/7 `PlayWuShenDominionAsync` 并回 `[权柄,台位,武神]`；26/1 的权柄段改成真实下发 `count + (pos,id)...`，与客户端 `postInfo` 的读取顺序一致。
- 校验：权柄必须已解锁（`wushen:dominion:<id> > 0`）；武神必须已召唤（`wushen:star:<id> > 0`）；品阶必须 ≥ 该台位 `qualityLimit`；同一权柄上不能重复放同一尊武神；已占用台位数必须 < `battleCnt`。
- 注意：26/2（武神战位上阵/替换）另加了入口与失败日志（`武神上阵 26/2` / `武神上阵失败 26/2`），用于确认「点替换不生效」到底是没收到包还是被校验拦下。

## 武神召唤面板：召唤卡等价碎片（26/3，1009 至尊宝）

- 现象：武神召唤面板（0→1 星）消耗槽是头像卡「0/1」+ 灵符 50万，点「召唤」完全没有反应；服务端日志里搜不到任何 26/3 请求。
- 客户端口径：`WuShenUpPanel.updateCost` 取 `SummonStarUpConfig[1009][1].shardItem = {id:83065, count:1}`，`needCount = count - iBag.getItemCount(BagType.Bag, 83065)`；`checkUp()` 为假时 `doUp()` 直接 return，连包都不发。`BagType.Bag = 1`（模块 348301）。
- 根因：`AddUpConfig[102]`（至尊宝 1998 直购面板）发的是 **83097 召唤卡**（`useType=1`、`useArg.dropId=1200010`），而 1009 的 `shardItem` 写的是 **83065 碎片**（`useType=0`、`jumpUse{id:1009,type:22,jump:2088}`）；两件同名「神〤至尊宝」，但背包里 83065 恒为 0，面板永远差 1 枚。
- 双编号对照：83057~83064 = 1001~1008 的召唤卡，83097 = 1009 的召唤卡（不连号，只能用字典反查，见 `WuShenStarUpHelper.SummonCards`）。
- 改法（前后端同口径，两条使用路径都通）：
  - 服务端 `Game/Wargod/WuShenStarUpHelper.cs`：新增 `TryFindSummonCardOf(config, id, out cardId)` 做召唤卡逆查；`AddShards` 在**未召唤（0 星）且本尊碎片不够**时允许用 1 张召唤卡顶替整星碎片（本尊碎片一张都不扣），已召唤后只认碎片与 `replaceShard`。26/3 `sendUp(id)` 与双击召唤卡 `Summon` 落到同一个 `wushen:star:<id>` 计数器。
  - 客户端 `WebRoot/wushen-summon-card-adapter.js`：包装 `window.UserBag.prototype.getItemCount`，在 `BagType.Bag` 下把 83097 的件数并入 83065 的计数，让面板消耗槽显示 1/1、`checkUp()` 通过；其它道具、其它背包页签口径不变。`boot.js` 在 `wushen-open-adapter.js` 之后注入，`WebServiceEngine.cs` 的 `/local/{file}` 白名单已加 `"wushen-summon-card-adapter.js"`。
- 验证：`/local/wushen-summon-card-adapter.js` 返回 200 且 `/local/boot.js` 已引用；客户端 `Ctrl+Shift+R` 强刷后，背包有 83097 时面板显示 1/1，点「召唤」发 26/3，回 `postUpBack=[1009,1]`，星级变 1★（=已召唤），同时扣 83097×1 与 50 万灵符。

## 礼包活动「每日已购次数」跨日口径（开服特惠第二天买不了 / 庆典礼包买一个全变已购）

- 现象：开服特惠（活动1）的光环/时装/灵符/生肖礼包第二天仍然显示已购买、点不动；庆典礼包（活动2424）买完第 1 档后，除金锤礼包（dayCount=30）外其余十几个礼包一起变「已购买」。
- 客户端口径：type65（`ActivityType65Data.getNowCfgArr`/`OSATarget65Item2.dataChanged`）用 `dailyCnt - dayBuy` 判可买；type2（`guoZhanGetPurchaseRemain`/`OSAGuoZhanDailyGiftItem`）用 `dayCount - dailyData[index]` 判 `soldOut`。两者都只认 25/7 下发的每日计数，本地不跨日刷新。
- 根因一（服务端，庆典礼包直接可见）：`CelebrationGiftHelper.MarkBought` 原顺序是「先写 `{id}:day = 今天`，再取 `Daily()+1`」。日键一旦被改成今天，`Daily()` 就不再按日键投影 0，而是读到**昨天残留**的每日计数（2424 实测 6/5/6/1/0/10/10/3/1），于是买第 1 档后其余档位全部按昨日次数判成已购买；`dayCount=30` 的金锤档 6<30 仍可买，与实机现象完全一致。`DragonPalaceGiftHelper`、`DirectGiftHelper`、`TreasureShopHelper`、`TrialTokenGiftHelper` 的 `Record` 是同一写法，同样会在跨日首次购买时复活旧计数。
- 改法一：新增 `Game/Activity/ActivityDailyReset.cs`，`Normalize(state, dayKey, dailyKeyPrefix)` 先按日键把该活动所有 `…:daily` 清零、再写今天日键；上述五个 helper 的写入顺序统一改成「先归零、再 `Daily()+1`」。`ActivityType65Helper.NormalizeDay` 本来就是正确写法，保持不变。
- 根因二（客户端）：跨日那一刻的 25/7 若没有落到面板（面板常开、或重连只补了部分活动包），`dataMap[].dayBuy` / `dailyData[]` 会一直停在昨天的值，面板恒显已购买，`onTapBuy` 里 `soldOut` 直接不发 25/2。
- 改法二：新增 `WebRoot/activity-day-reset-adapter.js`（boot.js 注入、`WebServiceEngine` `/local/` 白名单），包装 `ActivityType65Data` 与 `ActivityType2Data` 的 `init` / `getNowCfgArr` 及三个礼包 ItemRenderer 的 `dataChanged`/`onTapBuy`，在**本地日切后**把 `dayBuy`、`dailyData` 归零；购买仍由服务端按 UTC+8 日键复核，当日确实买过只会被服务端拒绝，不会多发奖励。
- 附带：`RoleHelper.HeartbeatAsync` 在跨日时补推一次礼包活动 25/7（`ActivityDailyReset.Today()` 每会话记一次），服务端角色时钟 `RefreshActivityCalendarAsync` 仍负责整包刷新。
- 验证：`/local/activity-day-reset-adapter.js` 200、`/local/boot.js` 已引用；清缓存强刷后，跨日重新打开开服特惠四个礼包显示 0/1 可买，庆典礼包只有已买档位置灰。

## 配置缺项编号（掉落 411711 停用 / 合成点了必失败）统一口径

- 现象一：五行地狱/混沌之地（350601~351x05 共 35 只）击杀时日志刷 `掉落 411711 停用：数量或物品配置无效。`
- 现象二：合成面板里点到某些配方（法器/后续档位）必失败，服务端抛“物品配置不存在”。
- 取证：把官方 `gameConfig/ItemConfig.json`（`https://res.tzcq.longget.com/h32/1447/...`，25873 行）拉下来比对，
  `411311/411411/411511/411611/411711`、`404101/404201/404301/404401`、`570046~570049`、`601601`、`370001`、`790102/790202/790302`、
  `5106001~5106020` **在官方表里同样没有行**，但它们仍被 `MonstersConfig` award、`ItemComposeCostConfig`、`GodDeepBossConfig` 等引用。
  即：这是官方配置自带的死引用，不是本服配置抄错，官方客户端也拿不到这些物品（官方靠 `day=999` 等条件把对应内容锁死）。
  顺带发现本服 `decoded ItemConfig` 比官方 1447 少 158 行（`780xxx/690xxx/4113xx` 等零星行），这类“本服少行、官方有行”的编号**不能**当成缺项处理。
- 改法一（数据）：新增 `analysis/baidu-121549018/decoded-config/tables/ItemMissingConfig.json`，
  内容 = 「官方 ItemConfig(1447) 里不存在、但被合成表/奖池引用的编号」共 843 个（生成脚本 z877.js）。
  只收官方也缺的编号，所以本服表少行不会误杀。
- 改法二（掉落）：`CombatHandler.RollDropRound` 在 `ItemConfig` 查不到编号时，先看 `GameConfig.IsMissingItem(id)`：
  命中缺项名单 → **静默跳过**（不再打“停用”告警）；不在名单里 → 仍按原逻辑告警（说明是真配错）。
- 改法三（合成）：`CompoundHelper.Referenced(config, recipe)` 在 `Recipes()`（列表下发）与 `RequireRecipe()`（提交/投入）两处执行，
  配方 `giveItem` 或任一 `costItem`（仅 type=1 物品行，货币如 33 灵符不校验）命中缺项名单 → 该配方视为未开放。
  与官方 `day=999` 锁死同样的内容，不新增产出。实测白名单 `Types` 里的族 **0 条被拦**（被拦的 820 条全在未开放的 10/11/12/13/14/16/17/25/26 族），
  即当前可玩内容零影响，只是把以后放开这些族时会踩的坑先堵上。
- 改法四（奖池）：`MonstersConfig` 里所有 award 指向官方也不存在的编号，统一删除（72 只怪 / 225 条：411311~411711 各 35、601601×6、
  404401/404301/570048/570049 各 3、404101/404201/570046/570047 各 2、370001/790102/790202/790302 各 1、5106001~5106020 各 1）。
  不改任何“能出货”的条目，删掉的全是原先就 100% 被跳过的死引用；备份 `MonstersConfig.json.bak-411711`。
- 生效：`GameConfig` 的 `ItemMissingConfig` 走既有 Lazy 表缓存，`IsMissingItem` 首次调用解析一次；改表/改码都要重启服务端。
- 遗留：官方 `EquipConfig` 里有 `790102/790202/790302`（神体装）却没有对应 `ItemConfig` 行，掉落/背包仍建不出物品；
  `GodDeepBossConfig` 奖励里的 `404101~404401` 同族缺表（神渊 BOSS 尚未接服务端，暂无影响）。
