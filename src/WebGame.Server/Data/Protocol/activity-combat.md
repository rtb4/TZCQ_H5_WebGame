# 首批活动依赖的战斗能力

更新日期：2026-11-24。依据为固定主包
`captures/objects/95/9589ea2b96a06fcff0190e214b810ad210505ecf9a4909e9cb911628e846cf03.js`
及已解出的SkillsConfig、EffectsConfig、SkillsDescConfig。
本记录区分客户端布局已确认与服务端玩法已实现；尚未经过编译或客户端运行验收。

## 本轮已接通

| 路径 | 准确配置 | 当前行为 |
| --- | --- | --- |
| 自身增益 | calcType0、castType3、单目标、免费成本且selfEff均支持 | 目标必须是本人，沿原生效果通知及角色实例时钟推进 |
| 治疗术及三个转职对应技能 | 1993000、89030000、87030000、88030000 | 效果同号；每秒恢复施法时道术属性8的2%，持续五秒 |
| 施毒术及三个转职对应技能 | 1994000、89040000、87040000、88040000 | 效果同号；每秒扣施法时道术属性8的5%，持续五秒 |
| 毒免疫 | 技能107030000及效果107031000 | 阻止已知毒；本人下一回调在结算前清除既有毒和毒减防 |

治疗/施毒范围均为SkillsDescConfig.castRange=5，治疗cd=1ms、施毒cd=5000ms，
继续受既有公共冷却约束。治疗不复活；毒跳不触发切割、暴击及刀刀毒被动。
同组重施覆盖，来源面板在施法时取快照；到期边界结算有效期内最后一次周期。
无周期的已支持恢复效果在施加时结算一次。
四个施毒技能均另有SkillsConfig.args.d=756，其含义、属性来源和计算规则尚未证实；
当前仅结算EffectsConfig明确的基础5%道术毒伤，不能视为施毒全部增强机制完成。
治疗连续重施会覆盖同组并重新计时；客户端AI是否避开已有恢复效果尚待验收，
频繁重施是否持续推迟首次恢复也应纳入观察。

主包342864定义CastType：Friend=1、Enemy=2、Self=3。
649190的getAtkTarByCastType对Friend只遍历同一master的角色，
Self返回本人，castSuccess以该实体handle发送请求。
当前只有主角色，因此治疗仅允许本人，不推断公会、队伍或其他玩家的友军关系。

206578的UserSkill.postDoBuff/postDoRemoveBuff确认：

| 消息 | 自定义小端正文 |
| --- | --- |
| S2/2 | double目标句柄、int效果号、int value、double来源句柄 |
| S2/3 | double目标句柄、int效果号 |

现有value保留零占位，未用猜测字段代替来源。战斗能力集合与攻击入口共用判定，
不支持的otherSkills、teleport、rev及复杂calcType不伪装成普通直伤。
学习技能及永久属性恢复不能等同该技能已能完整施放。

## 个人秘境与清理

三职业首次转职秘境的场景成员键为副本、场景、角色ActorId，公开地图归属为0。
协议仍使用真实副本和地图号；PK和战斗广播核对相同归属。
秘境没有已确认刷新规则，拒绝访问同号公共怪物及地物。

旅行道具先保存扣物与坐标，成功后再清临时效果、重算并进入新场景；
失败恢复旧场景及效果。普通切图在独立保存候选中清旧效果，成功才发布，
失败保持缓存效果；免费复活在清效果重算后恢复最终血蓝上限。
两种入口均保留技能及被动冷却。断线清理不向关闭连接发通知。
效果由所属角色时钟或怪物场景共享时钟推进，不增加全服效果扫描。

## 已确认但尚未实现

### 十步一杀

三个战士槽6技能83160000、82160000、81160000均配置teleport=9。
710081 MoveCC注册S0/13，787437 SyncPosState定义9=SMT_TenStepOneKill。
正文Protobuf为field1 handle(double)、field2 type(int32)、field3 posInfoProto、
field4 time(int32)、field5 delay(int32)。
doSyncPos case9从旧网格移除并更新坐标；它不同于普通停止移动包，
也不能只播伤害就声称实现位移。

主包未发现技能teleport字段自行选择落点，落点须服务端确定。
当前未采用未经确认的目标近邻选格规则，因此仍拒绝这些技能。
三分支神话书的永久属性已恢复，击杀刷新冷却也仍待接入。

### 分身

727368定义EntityType.cloneRole=4；589767定义RoleIdType.clone=10。
EntityData.isFenShenClone同时检查type4与configId10，RoleData.parser把entity.id读为configId。
masterHandle用于本人归属判定，actorId是独立字段，不能混用。

S0/4的entity字段：
1 type(int32)、2 handle(double)、3 id(double)、4 masterHandle(double)、
5/6 posX/posY(int32)、7 dir、8 attrs、9 buffs、10 masterRoleId、
11 masterName、12 belongName、13 propertyList、14 actorId(double)、
15 name(string)、16 serverId(int32)。
S0/10自定义正文仅一个double handle。
S2/20为double handle、int数量、多个int技能号；分身AI按自身句柄查技能，
并过滤calcType8以防递归召唤。

雷灵分身84130000、神话184130000为calcType8，args.a=5/10、b=1、c=1。
说明给出普通继承5%属性、全技能、10秒，以及神话提高属性、时长翻倍与10%切割；
权威继承模型与生命周期尚未接入。只发外观实体不构成完成。

### 组合及其他机制

七星杀伐81130000为calcType6、args.type2，关联81131000..81137000七个子技能；
神话炎魔重压185130000关联185131000..185133000。
715709枚举未命名calcType6；未找到可直接复用的组合权威执行规则。
子技能含passive、damageRate和rev，不能简单遍历执行并宣称完整。

召唤、分身、盾、位移、组合施法、群疗及部分职业被动仍不完整。
现有PK提交后先同步HP再发飘字，致死浮字存在客户端过滤风险，
本轮保留原存档发布顺序，列入手工验收，不声称表现已对齐。
