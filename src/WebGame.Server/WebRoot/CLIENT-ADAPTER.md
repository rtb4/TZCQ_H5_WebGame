# 本地客户端适配

固定主包为`9589ea2b96a06fcff0190e214b810ad210505ecf9a4909e9cb911628e846cf03.js`。
`client-adapter.js`在主包加载后、Egret启动前检查原方法并安装包装；
不修改原始资源对象，不另建一份解码器。

## 大陆主线与法象补正

- `GameGuider`模块271771仍负责NPC寻路及真实请求。任务46配置为
  `chapter=14/support=4/control=8/controlTarget=[92835]`；
  原适配只放行第二章support2，现增加support4且NPC所属地图已开放的导航。
  服务端仍验证当前分配任务与NPC附近位置，不以客户端导航代替完成事实。
- `LeadFuBenBossIntoWin`模块738508原本使用
  `NewLeadBossBaseConfig.fxSoloTQAttId=522`，并在双倍时固定显示两张普通票。
  按本服已确认规则使用特殊属性528，保留原Setting84及客户端设置332的选择同步；
  关闭开关后服务端也须按已保存的取消事实退回一轮奖励。
- 门票从当前`PersonalFbConfig[type][index].costs`读取，不放大奖励轮数对应的成本。
  普通type10使用10082并受普通奖励次数限制；高级type11使用10083，
  不因普通次数为零在前端被挡住。两者入口仍发送原C1/102两个int。
- `DragonSoulFbResultWin`模块344271原open没有读取`success`，无条件追加`passReward`。
  本地包装在失败时用`EuiUtils.setList`替换为实际`rewards`并隐藏解锁扫荡说明；
  成功时沿原通关奖励展示，不改配置、不重复发奖。

## 飞剑投资角标

- 活动578的档位状态每次都会下发；`OSATarget8Panel6`原数据适配把状态对象存在误当作已购买，
  导致新角色的三个档位显示绿色购买角标。客户端适配器只在对应档位`isBuy=1`时显示角标，
  其余type8活动保持原逻辑；服务端购买记录和底部已购数量不受影响。

## BOSS墓碑与小地图

- `boss-map-adapter.js`在Egret启动前安装，保留原生`S1/93`解码和`FbMonsterData`对象，仅将同副本同场景状态按完整快照替换；客户端缓存仍保留其他场景供既有预览查询，原始index不改写。
- 展开小地图的刷新链为`MiniMapView.initMap → C1/93 → UserFb.postBossReliveData(S1/93) → post观察事件 → createMapBoss → createBoss → MiniMapBossItem`；普通地图没有另一个专用绘制包。服务端入图主动推送及查询响应均发送`S1/93`，正文为三个int包头，每行四个int、一个double和一个int（28字节）。
- 原生`post`装饰器在类反射前生成事件名，首次构造时由`ObserveClass.repairPostName`修正。包装函数的`funcallname`必须双向转发原函数；仅复制初始值会使观察者订阅`UserFb.postBossReliveData`、原生闭包却派发`BaseSystem.postBossReliveData`，出现有回包但展开小地图不绘制的情况。不额外手动派发事件，避免重复刷新。
- 展开小地图在`childrenCreated`完成皮肤、尺寸及监听初始化后，立即按当前副本/场景绘制已收到的`S1/93`快照，不等待下一次网络回包；原生查询继续刷新存活、坐标与倒计时。没有快照时等待真实回包，寂灭与跨服伏魔仍沿专用规则。
- 当前场景内BOSS死亡时原生协议会创建墓碑，服务端完整状态变化会移除旧死亡点或更新复活后的坐标。服务端仅将BOSS写入`S1/93`，适配器保留原生墓碑创建逻辑。
- 小地图原生底图只含场景图；BOSS图标由`MiniMapView`根据服务器状态动态绘制。适配器保留配置预览名单并补入服务器实际下发的BOSS模板，按副本、场景和原index更新坐标、倒计时及死亡状态；全量快照移除的实体会清除对应旧图标。
- 原生西游、后土分支收到本服完整快照后复用通用绘制，保留真实scene/index和服务器复生时间。国内西游37001–37005本身为普通场景；异界征途37301–37500是另一个玩法，不与西游合并。寂灭与跨服伏魔保留原生专用显示规则，本轮不新增这些模式的玩法支持。
- 自动巡航的缓存按完整状态替换，选目标时限定当前场景存活BOSS，避免保留已消失目标或寻路到永久死亡墓碑。
- 客户端墓碑及小地图图标按坐标去重，同一坐标多个BOSS不能分别显示；雷达显示的是实时实体，不是墓碑清单。

## 战斗飘字与掉落表现

- 官方火龙会话`session-20261129-152201-8eb7b082`中的飞剑血字为`S0/32 flags=8, skill=0, isMainTarget=1`，当前服务端相同；普伤、切割与飞剑各次命中独立下发，不修改攻击或移动坐标校验。
- 原生飞剑与切割血字配置使用相同起点、轨迹，多柄飞剑同目标也会覆盖。本地按同目标250ms内连续命中分配两排三列共六条紧凑轨迹，横向最多错开72像素、纵向最多上移26像素，保留原数字、字体、配置动画及真实伤害。初版补丁逐条上移最多130像素，存在将原生高位飞剑血字进一步推离可见范围的风险，现已收紧；该初版补丁在本轮反馈后加入，不能作为先前漏字的原因。
- 原生FPS预算会降为50/10/5/0，并延后约五秒才重新评估。按本地表现规则，仅自己的实际伤害临时使用至少12条预算，仍复用原回收逻辑、飘字开关及目标筛选；其他伤害保留原生预算。静态代码没有“玩家移动就不显示伤害”的条件，移动场景改善仍需实机确认。
- 普通type0/20地图一秒展示后收取范围内全部合格掉落，取消每批件数/批间等待；沿用真实范围、灭霸响指、归属、拾取设置及背包检查，范围属性仍须满足原生`checkSpAttr(2,1)`门槛。原生范围查询逐格枚举，先按实际掉落目录做宽松范围及资格预检；没有成熟可拾取候选时跳过逐格扫描，不代替原生逐件背包容量检查。发送仍由原生入口按50件拆包，特殊地图沿原规则。
- `DropItem.refreshLightShow`先调用原`updateView`，按真实物品配置重建被屏蔽/性能设置回收的光柱，再沿原逻辑刷新。仍尊重`isLight`、`lightShowFbArr`、玩家显示设置与原生挂机隐藏条件；没有光柱配置的道具不补造光柱。
- 本轮复核全部本地适配：未发现既有适配替换`EntitySys.doBloodNumShow/postEntityHpChange`、`MessageCenter.dispatch/run`、Egret帧循环或Tween。固定原始主包SHA256仍与文件名相符。上述结论只排除了直接改写路径，不能由静态审查证明实际帧率、运行时异常或间接绘制负担均正常，也不能把原生低帧限量当成已确认的本地根因。
- 本地会话`session-20261129-152440-3ad656fd`记录于2026-11-30 10:14:00–10:15:09 UTC，共69.1秒。含6896条C0/11，其中主角色33条、两个召唤句柄1197和5666条；宝宝的回报均为`srcPos==tarPos`、`type=1`停止包。原服务端移动入口忽略宝宝，技能入口拒绝非主角句柄，实际依赖另一个服务端AI。现按用户确认改为客户端主驱动：C0/11接受自有宝宝路径、C2/1接受其当前技能池中的合法技能，坐标、目标、资源、冷却和伤害仍由服务端校验。移除了本轮尝试的客户端AI和发包阻断，不修改原始采集主包。
- 原生普通召唤实体`EntityData.getAtt(75)`缺值返回0，`Entity.moveTo`遇每格移动时间非正会执行`stopMove(true)`并回发C0/11；69000/70000模板缺少75。独立召唤面板为缺值提供本地300ms每格和1000攻速，原始正值保留；74/76只换算一次后发布有效73/75，服务端速度校验与补驱动使用相同口径。原始继承基数不回写换算值，避免Buff重建重复加速。
- 客户端宝宝移动批准只广播给其他玩家，不再向主人回发S0/11触发同一C0/11；首次停止正常校验，100ms内、无在途移动且权威位置相同的重复停止在收包序号和Protobuf校验后合并，不进入日志UI和账号门。其他句柄及真实位移不在此合并范围。
- 每个准确主人会话共用100ms召唤调度，实体生命、计数、冷却和异常退避独立；合法客户端指令、已批准路径结束、成功出手的冷却结束后保留1500ms交接余量，取最晚截止，期间服务端不自主寻敌、追击或出手。1500ms是本地容错调度规则；超时仅补缺失驱动，Buff、寿命、控制和已启动脚本始终维护。客户端与补驱动共用同一施法链和冷却，不能重复出手。无效果、无脚本且无需状态检查的客户端活跃回调只取主人账号门及场景门推进位置，不锁同图其他账号；需要结算时释放后按既有完整锁序执行。国战帮手保留赛期专属AI。
- 抓包中28条可按同目标最近未配对请求配对的飞剑结果，C2/101到S2/1间隔3–8145ms；S2/1到对应血字为335–588ms。该配对遇到同目标连续请求时存在歧义，102条飞剑请求不能据此认定未配对请求均被丢弃。飞剑技能结果与血字之间还可见25/7、81/1、0/67、66/7、0/41等通知；致命命中的击杀候选仍先保存确认，现把角色活动、成长等差分通知延到0/32和0/24之后，保存与奖励原子性不变。数据库提交本身仍在飘字前，失败或结果不明时不会提前展示未确认的伤害/死亡。主角对同一高血BOSS的一次普通命中在S2/1后约7ms收到普通和切割血字，不能把全部命中都解释为绘制缓慢。
- 上述改动不改变技能位置、目标、攻击距离、冷却和移动校验，也不改飘字范围。剩余命中慢仍可能来自角色提交耗时、场景锁竞争或客户端网络时间，须以实机复测确认；不能把本次抓包证明为纯客户端绘制问题或宣称所有延迟已消失。

## 手工验收

1. 当前主线到46后导航前往NPC92835；未分配或未到NPC附近的完成请求仍被服务端拒绝。
2. 法象普通票和高级票显示准确；双倍有无开启均只消耗当前类别的一张票。
3. 有528时开启、取消、重登后核对前后端选择与一轮/两轮奖励一致；
   未拥有528不得因客户端历史选择而开启。
4. 普通奖励次数为零时普通被挡，高级有票可进入，不消耗普通次数。
5. 龙魂死亡或超时失败不显示通关奖励与解锁扫荡；成功沿原配置展示，
   奖励总额以服务端实际入包为准。
6. 多BOSS地图分别验证原地死亡墓碑、复活回满血后墓碑消失、BOSS换坐标及完整快照移除；
   小地图项须同步位置、名称、复活时间和永久死亡状态，重登后不保留旧场景墓碑。
7. 新角色飞剑投资页顶部三个档位不显示“已购买”角标；真实购买任一档后，仅对应档位显示角标，
   底部购买数量与服务端状态保持一致。
8. 移动和站定攻击高血量火龙BOSS，分别观察普通、飞剑与切割血字；同目标连续命中应错位显示，宝宝停止回报不应阻塞主角移动和攻击，同目标连续命中应尽快收到血字。保存失败仍不得产生未确认伤害；关闭飘字设置仍不显示。
9. 普通地图附近多件掉落满一秒后应同轮发起拾取；超50件按原协议拆包，背包不足、他人保护及关闭拾取的道具仍保留。
10. 对配置含`isLight`的真实掉落屏蔽再恢复光柱，原地应重新显示；无光柱配置道具不增加特效。
11. 神兽、月灵及分身由客户端正常跟随和选目标；有效驱动时服务端不重复主动攻击。暂停客户端驱动且有效路径/技能冷却结束超过1500ms后补驱动，恢复指令后停止补驱动；同一技能不能重复扣资源或结算。宝宝跨图、定身、恐惧、击退后不得继续旧路径，下线或停服不残留调度。

本次只做静态源码与配置审查；未启动客户端或服务器、未执行项目编译或测试，
实际UI布局、协议交互和存档失败场景仍由用户验收。

## 活动日历与限时活动条

- `CustomWinConf[404]` 是“开服/跨服活动”窗口，3 号页签 `CalendarTipsPanel`（限时活动）、
  4 号页签 `CalendarShowPanel`（活动日历）。窗口入口是 `MainIconConf[252]`，sysId 694；
  4 号页签另有 `limitSysId 773`。两者由服务端 `GameplaySystemHelper` 按配置门槛开放。
- `MainIconConf[232]` 的 `windowType [358,1]` 在本版配置里没有对应窗口行（`CustomWinConf` 缺 358），
  属客户端残留配置，脚本不为其补窗口、也不开启 sysId 619。
- 右侧限时活动条由 `MainUI.updateCalendar` 读取 `CalendarCC.curActInfoArr`。适配脚本保留服务的
  次数/周开关/显示日与月度赛程判定，只把 `isSysOpen(sysId)` 这一道门放宽为按日程展示；
  自动弹窗仍走原 `checkBackInfo`，未开放活动不会弹提示。

## 合成/镶嵌预检回传（compound-diag-adapter.js）

- 合成的“点了没反应”发生在客户端本地预检：`SimpleCompoundPanel.onBtnCompound` 在
  `getCanCompoundNum` 返回 0 或背包无空格时静默返回，一个字节都不会发给服务端，
  服务端日志里连“尚未实现”都不会出现，只能靠页面回传判定过程。
- 适配脚本包装所有名字含 `Compound`/`Merge` 的原型方法：点击入口
  （`onBtnCompound`/`onTapCompound`/`onBth`/`onTapMerge`/`onBtnExchange`/`onBtnOk`）、
  `sendCompoundData`、以及点击路径的 `getCanCompoundNum(..., notify=true)`，
  连同 `error`/`unhandledrejection` 一起 POST 到 `/api/client-diag`。
- 服务端把正文写成日志行 `客户端预检：...`，与 `请求被拒绝/请求处理失败` 同一份日志，
  就能区分“客户端没发”和“发了被拒”。
- 该通道只写日志、不改角色状态；`/api/client-diag` 只拒绝显式跨源请求。

## 剑气长城进入回传（sword-wall-adapter.js）

- 剑气长城没有“点进入就发 1/68”的直连按钮：`SwordWallCampTabItem.onTap` 先算
  `iFnc.getPassCondIndex(scene)`，返回 0 时只在本地弹 `MainTaskJumpTipWin`；
  `sendEnterFb` 内部还会用同一判定再拦一次。两处都在客户端，服务端日志只有空白。
- 适配脚本包装该 `onTap`：把场景号、副本号、条件组与点击来源回传 `/api/client-diag`；
  本地预检通过时保持原生流程，返回 0 时临时放开该场景的 `getPassCondIndex` 后
  调用原生 `sendEnterFb`，由服务端 `SwordWallHelper.ValidateEntry` 复验资格。
  放开只在该次点击后 3 秒内有效，随后恢复，避免界面长期误显示为已解锁。
- 大卡片 `SwordWallItem.onTouchTap` 只记录点击目标与 `isLock`，不改行为；
  未解锁时原生会隐藏 `btnChallenge`，用于确认用户点的到底是哪个按钮。
- 服务端 `EnterMapAsync` 对剑气长城记录 `剑气长城进入请求 1/68`，
  `TryEnterSwordWallMapAsync` 记录进入完成或“已在该图重发场景快照”（旧实现此处静默 return，
  客户端收不到任何回包，表现为点进入没反应）。

## 装备部位缺配置不再抛异常（client-adapter.js）

- 报障现象：点背包里的「[天之四灵]东木の青龙·6阶」等装备，弹出
  `Uncaught TypeError: Cannot read properties of undefined (reading 'name')`，
  出错函数 `ItemUseCC.dealSpTypeUse`。
- 定位：`dealSpTypeUse` 的 `TYPE_0`（装备）分支在“部位未解锁”时直接读
  `iConf.EquipTypeConfig[部位].name`；`xianHuanCard(50)`/`equipCard(53)` 分支读
  `iConf.EquipTypeConfig[useArg.pos].name`。而固定配置 `EquipTypeConfig` 的键只有
  0~14、117~121、132~146、227~238、287、368、616~620、928~937、1001~1028、
  1601~1659、9900~9905、150101~151008，**没有 15~116 这一整段**。
- 实际道具：210106/210206/210306/210406/210506/210606（四灵/四瑞，`pos` 101~106）、
  270153~270155（仙环直升卡，`pos` 243）、270187~270189（麒麟臂直升卡，`pos` 369），
  这三组部位号在 `EquipTypeConfig` 里都不存在。角色6 背包当前持有 210206/210406/210606 各 1 件。
- 处理：适配器在 `ItemUseCC.comUse` 和 `ItemUseCC.dealSpTypeUse` 两层前置判断，
  只要道具要穿戴的部位在 `EquipTypeConfig` 里没有配置，就提示
  “装备部位N（道具名）在当前客户端配置里不存在，本版无法穿戴，道具已保留”并返回 false，
  **不发任何请求、不扣道具**。这是防崩，不是把该装备当已穿戴。
- 未做：真正让这三组部位可穿戴，需要补 `EquipTypeConfig[15~116/243/369]` 行、给这些部位
  下发 `127/11` 开启状态，并确认客户端有对应格子可显示；当前版本没有这些格子。

## 新增适配脚本必须同步白名单

`/local/{file}` 是**固定文件名白名单**，未列出的文件直接 404。新增脚本只写
`WebRoot/xxx-adapter.js` 并在 `boot.js` 里 `loadGameScript` 是不够的，还要在
`WebService/WebServiceEngine.cs` 的 `MapGet("/local/{file}")` 分支里加上文件名，
否则页面报“缺少或无法加载资源：/local/xxx-adapter.js”。由于 `boot.js` 的加载链是
`await` 串行且末尾才 `egret.runEgret()`，任一脚本 404 都会让整个游戏停在启动页。

## 2026-12-19 补：type3「开服天数」按全服天数判定

- `boot.js` 新增 `window.localServerOpenDay`（来自 `/api/client-settings` 的 `serverOpenDay`，即 `GameConfig.ServerOpenDay`）。
- `ensureWuxingCondPatch` 里的 `MapEnterCondData.checkCond` 补丁扩展为：五行地狱/混沌之地仍直接放行 type3；
  **其余场景**的 type3 一律用 `localServerOpenDay >= condition.value`，不再走 `GameServer.checkOpenDayAddOne`
  （那个值来自 0/23 下发的个人开服日，与服务端 `GameplayConditionHelper` 的口径不一致）。
- 影响面：所有带「开服N天」条件的面板/场景预检都改成全服口径；服务端本来就是全服口径，因此只消除
  「服务端放行、客户端隐藏」的不一致，不新开门。
- 验证：`node --check` 通过；页面刷新后 `/api/client-settings` 带 `serverOpenDay=26`。

## 2026-12-19 补：神兽装备十二槽（101~112）放开穿戴

- 事实更正：`EquipTypeBaseConfig.petEquipPosArr = [101..112]`，这十二个部位是**神兽装备槽**，
  210106夫诸/210206青龙/210306朱雀/210406白虎/210506玄武/210606貔貅 的 `ItemDescConfig.pos`
  正落在其中，`EquipConfig` 带完整 `baseAttr`。`EquipTypeConfig` 没有这十二行，所以双击必崩。
- 适配层 `ensurePetEquipSlots()`：给 `iConf.EquipTypeConfig` 补 101~112 合成行
  （`name` 青龙/朱雀/白虎/玄武/貔貅/夫诸/神兽装备N、`defaultImg=equip_shadow0`、
  `attackedDropWear=0`，不带 cost/taskLimit/fnopenLimit）。在装载时与 `missingEquipPos` 入口各调一次。
- 服务端 `EquipHelper`：`SupportedPositions` 加入 101~112；新增 `SlotConfig()` 对这十二槽返回合成行，
  `Change()` 与 `AutoEquipPosition()` 都改走它，`127/11` 因此把这十二槽标成已开放。
- **能力上限（必须知道）**：本版客户端没有神兽装备界面（`宠物`/`神兽装备` 关键字在主包里一处都没有），
  所以穿上后 **属性参与结算、但界面上看不到格子，也没有卸下入口**。这不是遗漏，是客户端没有该 UI。
- 验证：`node --check` 通过；编译 0 错误；18082 监听 pid 28416。

## 2020 时光甄选「强行全开」第二轮修正（2026-12-19）

第一轮把 `ActivityType43Config[2020]` 每行的 `showC` 置成 `[]`，实机货架仍为空——原因有两个：

1. **空数组不等于无条件**。`OSATarget43Panel.getCanShowGoods` 的判据是
   `!a.showC || 0!==iFnc.getPassCondIndex(a.showC)`；`getPassCondIndex` 对数组走
   `getEnterCondList` 循环后 **无命中就返回 0**，空数组照样被判成“条件不满足”。
2. **重试被提前终止**。旧 `patch()` 只要 `ActivityConfig[85]` 存在就 `return true`，
   而 `ActivityType43Config` 是懒加载表（首次打开面板才装载、还可能整体替换对象），
   于是清 `showC` 的那一步根本没跑，定时器也随即停掉。

本轮改法（纯客户端，`WebRoot/client-adapter.js` 末尾「火龙一条链」IIFE）：

- `dropShowCond(row)`：直接 `delete row.showC`（不可配置时退成 `null`），不再写 `[]`。
- `clearShowCond()`：仅在真的拿到 `ActivityType43Config` 时返回 true，供闸门判断。
- `hookPanel()`：包一层 `OSATarget43Panel.prototype.getCanShowGoods`，
  `this.activityID` 命中 `FORCE_SHOW_IDS` 时，调用原函数期间临时摘掉该宝库各行的 `showC`，
  `finally` 再补回——派发表、页签、其它宝库都不受影响。
- `pass()` 要求「档期改完 + showC 摘掉 + 面板挂钩」三件事都成立才停快速重试（500ms×1200 次）；
  另留 5s 一次的慢速守卫，守 10 分钟，防懒加载把表换回原样。

服务端不需要再改：`FireDragonChainHelper.ForcedOpenBanks=[2020]` 已跳过 `showC` 校验，
定时器由 `ServerDayOpenTo=90` 起算（全服第 26 天 → 面板显示剩 64 天，与实机一致）。

**验证**：`node --check` 通过；运行目录副本 167999B；F5 刷新即生效（无需重启服务）。
