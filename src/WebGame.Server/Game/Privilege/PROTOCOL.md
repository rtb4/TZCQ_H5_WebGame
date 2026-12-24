# 新手礼包特权与职业书依据

固定主包：`9589ea2b96a06fcff0190e214b810ad210505ecf9a4909e9cb911628e846cf03.js`。
主会话：`session-20261122-192801-dc137c20/websocket.jsonl`。
原始会话、对象和配置均只读。

## 特权卡

- 模块 `324251 ExperienceCardCC`、`69037 ExperienceCardData`：
  - `S3/35`：`int count`，重复 `int id, double endTime, int num`。
  - `S3/36`：`int id, double endTime, int num`。
- `TeQuanConfig[5].specAttr`：`5=1, 8=1`；来自自动拾取卡 `270126`。
- `TeQuanConfig[7].specAttr`：`3=1, 4=1, 6=1`；来自自动回收卡 `270128`。
- `TeQuanConfig[391].specAttr=[]`；来自五倍攻速卡 `270183`。
- `EntitySys` 实际注册 `S0/62 postSpecialAttr`，并非 `0/84`：
  `int roleId, int count`，重复 `int type, int value`。该功能属性不能混入普通属性 `0/8`。
- 首次使用的实录：
  - 第2809行：5，结束时间1953027088，num=0。
  - 第2820行：7，结束时间1953027089，num=0。
  - 第2833行：391，结束时间2268387090，num=0。
- 第1261行 `S0/14` 时间1795347069；卡包与该时间的经过秒数结合后，
  5/7持续157680000秒，391持续473040000秒，即365日历年的5年、15年。
  本地以实际使用时间加持续秒数，绝不回放上述官方绝对结束时间。
- 当前入口仅首次使用一张；已有效激活时拒绝重复消费，状态在角色事务中保存。

攻速的普通属性由独立本地来源规则控制。第1916行的73=2500、74=40000，
第2834行使用391后73=5000、74=90000；观测差分为73加2500、74加50000。
这只能证明该段实录变化，不能据此宣称完整恢复官方基础值或通用叠加公式。
本地重算配置将这一来源与基础值分开，反复重算不重复累加。
客户端明确73为`atAttackSpeed`，公共冷却为`1e6 / 73`毫秒；74在当前已确认枚举中没有名称，
不能标注为攻速百分比或攻速上限。

## 职业技能书

- 模块 `532652 RoleSkillCC`、`975677 RoleSkillInfo`：
  - `C2/45`：五个int，`roleId, index, level, job, subJob`。
  - `S2/43`：四个int，`roleId, index, level, isGod`。
  - `S2/44`：`int roleId, int groupCount`，每组`int skillCount`，
    再重复`int index, int level, int isGod`。
- 本轮只开放主角色0、index1、level1、subJob0；根据真实
  `SkillLevelConfig[1][1][job][0].cost`扣一本书：
  - 战士：1260038，技能1971000，刺杀剑术。
  - 法师：1260042，技能1981000，雷电术。
  - 道士：1260046，技能1991000，灵魂火符。
- 技能书没有普通useType；客户端直接发2/45，不能用3/8伪造学习。
- 登录先发送2/44建立技能字典，已学/未学槽来自真实复合配置；学习提交后发2/43，
  再同步2/20可用技能池。重登从持久化Skills事实恢复。
- 非本职业、重复学习、未知升级/神话分支拒绝且不扣书。
- 真实技能配置给出伤害引用、距离与冷却；服务端伤害仍采用单独标明的本地简单规则。
  当前只结算请求目标，刺杀配置中的双目标直线命中尚未实现。
  技能专属cd按毫秒及162/225减免计算；公共cd按73计算并遵循客户端一帧提前量，
  这项提前量不扣减技能专属冷却。
  两种截止值归入`RoleInfo`并用`[IgnoreFieldMysql]`排除落库；技能按客户端`skillId/1000`独立记录，
  切换技能不会覆盖其他技能的冷却，切图及同进程重登保留尚未结束的冷却。
  伤害使用实际`args.a`及`args.d`引用的751/752/753万分比增伤属性，
  本地按`随机攻击×args.a×(1+增伤/10000)`后扣防；新手一级学习配置无`attr`，不额外造增伤。
  `args.f=681`不是施法者增伤，未确认消费路径前不套用，详见地图战斗协议的数值边界。

## 基础回收

模块 `344856 RecycleCC`：

- `C3/9 c2sRecycle`：required int32 bagType=1，optional int32 sort=2，
  repeated awardItemProto items=3，optional int32 param=4。
- awardItemProto各字段均optional：double uid=1，int32 type=2，int32 id=3，int32 count=4。
  `ItemData.handle` setter保存到自有字段uid，count也是自有字段；
  物品配置id/type若未作为自有字段不由PB编码，服务端保留存在性。
- `S3/9 s2cRecycle`：普通奖励items=1、十倍奖励tenTimesItems=2、param=3。
- `C/S3/10`：一个int自动回收状态。客户端已有基于特权3/6和包空格的计时器，
  本地适配不添加另一个定时器。
- `C3/11`：int flag/type/index，index0为整类。
- `S3/11`：int类别数，逐类int type/int位图数/重复double位图。
- `S3/55`：int type/index/位图数，重复double位图。
- 选择位置来自`ItemRecycleConfig[type].itemList`一基索引，客户端原始规则是
  `Math.floor(index/33)`分组及JS32位`index-1`移位；保持其实际布局。
- 每个请求最多50个唯一实例；普通与仙玉回收开放主背包/乾坤袋、sort0/1、param0/1。
  奖励按真实`recycleRewards`乘消费数量，经同一角色事务扣物发奖，
  不相信请求中的物品类型/编号/数量作为奖励配置。
- 普通类别开放条件由统一条件执行器检查；客户端允许坚持继续的提醒不被升级为手动硬门槛。
  特权35的额外组按`secRecycleRewards`原值发放，不生成未经证实的倍率或概率；仙玉资格按独立目录核对。
  玩家选择单独持久化，未知玩法条件不自动视为达标。
  初始选择为空，玩家在原生回收设置中勾选；使用自动回收卡不会替玩家选择全部物品。

本次背包扩展的具体协议、自动保护边界及验收项见[背包交付](../Item/BACKPACK.md)和[回收说明](../Item/RECYCLE.md)。

未自行编译、运行或执行测试；需由用户实机验收。

## 智能辅助系统 AiAssistant（2026-12-19 第63轮接入）

- 协议：系统 80（`PackageID.SmallFunc`）/消息 168..170。`S80/168 s2cAIAssistInfo`：`required int32 actCnt=1; required int32 isDailyAwarded=2; optional double count=3`（生成 `Game/Privilege/Generated/AiAssist.cs`）；`C80/168 c2sAIAssistInfo`、`C80/169 c2sAIAssistActivate`、`C80/170 c2sAIAssistDailyAward` 均为空消息（RegisterEmpty 严格拒绝非空正文）。
- 客户端消费：`AiSecretaryCC(type=48, alipayType=118, id=1)` 的 `postAiAssistantInfo` 写 `actCnt/isDailyAwarded/renewCnt`；`getAiSecretaryActData()` 读 `AddUpConfig[getCfgType()][1].tequan` 对应 `ExperienceCardCC.dataMap[id]`（S3/35、S3/36：`int id, double endTime, int num`）未到期；`round=actCnt+1||1`。`AiAssistantPanel.updateTask` 依 `TeQuanMiscConfig.AITequanActive[round-1]||[last]` 检查任务 96/1/1 或 `freeLingFu`（`MoneyConst.sponsor=33` 灵符），并以 `filterAwardByDay(awards, GameServer.openDayAddOne)` 选每日奖励；`reChargePay=showReCharge(cfg.payId, RechargeType.addUpRecharge=12, 1e4*getCfgType()+1)`；`initView` 以 `isSysOpen(cfg.sysId=878)?reward:newReward`。
- 服务端规则（`AIAssistHelper`）：`OpenSystemConfig[738]` 真实条件评估（openlevel=1/openday=2/taskLimit=[[92,1,7]]，按个人开服日）；绑定特权 256 普通 10 天（`aiAssistantTips2`，“绑定持续10天”），支付宝渠道 118/447 30 天（`aiAssistantTips6`）仅配置解析；激活第 1 轮任务 96/1/1 累计登录 5 天（`RedPacketActivities.LoginDays`，登录时主动 S9/31(96) 并订阅 96 组），第 2/3 轮及以后消耗灵符 18880000/28880000；每日奖励 `mailId=685` 按个人开服日 `[0,15]/[16,25]/[26,999]` 投递邮件，投递键 `ai-assist:daily:{yyyyMMdd}`，同业务日重复幂等、键冲突明确抛错不静默吞奖；付费直购 48：`param=480001`、`payId=368`、`rmb=30`、`noLimit=1`、奖励 `381451×1 + 21502003×1 + 270360×1`（`21502003` 为 `useType=38/useArg=384/autoUse=2` 的飞剑多倍经验特权，经既有自动使用生效不入包），`RenewCount+1` 并绑定 +10 天。测试专用环境变量 `WEBGAME_AI_ASSIST_DAY_OVERRIDE=yyyyMMdd` 仅用于跨日验证，正式服务不设置时按真实 UTC+8 业务日。
- 只读诊断：`GET /api/ai-assist/status`。