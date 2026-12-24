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


## 2026-12-20 第83轮：3/9 回收请求同连接幂等忽略

- `RecycleHandler.RecycleItemsAsync`：成功回收后记录本连接批次签名（`ClientSession.LastRecycleBatch`=bagType/sort/param+排序后的UID位型）。客户端自动回收计时器重复提交同一批已成功回收UID时（这些UID均已不在角色背包），服务端静默忽略，不再向客户端返回“回收物品不存在、数量不足或参数不符。”；未匹配的请求仍按原校验报错。实测见 `analysis/9377/beast-trial-r83-verification-20261220.json`（Phase F2 7条重发出站抓包、Phase F3 修复后手动重放静默与对照错误）。


## 2026-12-20 第84轮
- C3/8（按编号使用 itemId/count/argument）对 autoUse 道具增加同连接成功签名幂等静默：客户端 UserBag.checkAllAutoUse 重发同一批请求时不再回错误提示；不改变首轮成功扣物/发奖与 S3/14 回执。
