# 变强攻略：推荐打宝

固定依据：主包 `captures/objects/95/9589ea2b96a06fcff0190e214b810ad210505ecf9a4909e9cb911628e846cf03.js` 与已解码的 `GainItemConfig`、`CustomWinConf`、`CommonNpcFbConfig`、`Fairyland*Config`、`AccHighClassConfig`、`GodWorldMapConfig`、`WestJourneyFbConfig`、`JourneyFbConfig`、`NpcBaseConfig`、`InstanceConfig`、`ScenesConfig`、`ScenesAreaConfig` 和 `TransferConf`。本文记录静态代码覆盖；用户实机验收尚未完成，不声称原服实测。

## 覆盖

| 攻略入口 | 已确认目标 | 静态实现 |
| --- | --- | --- |
| 失落仙域1434 | NPC92421 → CustomWinConf424/1 → CommonNpcFbConfig509；261301/36301、261302/36302、261303/36303 | 系统672、10/15个神宵宝鉴图鉴条件、公共实体和统一掉落；旧261001/261002不是当前攻略目标 |
| 轮回地狱1376 | 52001、52002、52003、52009 | 正常／门票／计时返回、跨层、个人归属、每日最多实际击杀一次、实体与统一掉落 |
| 血煞魔狱1377 | 52004..52008 | 免费／门票期限、公共怪、单人隐藏秘境、一小时停留、入口并发占用、动态NPC及真实传送门 |
| 幽冥鬼域1472 | 52010..52012 | 18点至次日6点免费、门票六小时、跨层条件、公共实体 |
| 封神大世界1468 | NPC92491 → CommonNpcFbConfig543 → 36600；国内36600..36607、36611..36616、36620 | 地图条件、封神装扮激活、明确模板与小怪绑定、共享实体及统一掉落 |
| 西游大世界1527 | NPC92515 → CommonNpcFbConfig558 → 37101大厅；国内37001..37005 | 货币33消费、每层1800秒资格、有效期返回不重复扣费、到期退出、120分钟BOSS刷新 |
| 异界征途1579 | NPC92538 → CustomWinConf474/1 → 原生YiJieZhengTuPanel；37301..37500实例、37201..37203场景 | 200层顺序挑战、成本、角色私有实体、真实杀清首通、奖励与永久层数同次保存、结果窗口和生命周期 |

西游37006..37009配置为跨服，按任务排除。失落、封神和国内西游按本服共享地图承载，`isPublic=0`不等同于个人挑战；公共怪物、刷新与掉落不按个人开服日拆分。

## 协议证据

- `FairylandCC`模块129238：C50/1和C50/27均为单个小端int `fbId`，分别表示门票和已有资格返回。
- `FairylandNpcWin.onTouch`、`GodWordNpcWin`沿`UserFb.sendEnterFb`发送C1/68：前四int为副本、场景、目标NPC、条件组；随后一个double和四个int，最后一int为来源NPC。仅放行固定窗口与准确目标配置，未知附加字段继续要求为零。
- S50/1按`postInfo`读取：int开放标记数、逐项int编号／byte标记；int资格数、逐项int编号／double UTC截止秒／int标记。开放标记目前发送合法空列表；末int使用固定解码接受的零，不追加自定义字段。
- S50/2使用固定Protobuf的`ChallengeInfo(id,value)`列表；52009发送当前业务日已提交击杀数。
- `UserFb2.sendTrans`明确C1/67为单int门号。52004真实`translator1`在(136,21)，`TransferConf/52004/52004/1`准确目标为52008的(34,34)。服务端要求角色活着且距门切比雪夫距离不超过1格，再复验父图资格。
- `PackageID.YiJieZhengTu=60`：C60/2为空Protobuf；S60/1为`curLayer`字段1、`free`字段2；S60/3为`winRewards`字段1、`dropRewards`字段2，奖励条目复用固定`rewardProto(type,id,count)`。协议源在`Data/Protocol/stronger-world.proto`，不添加未知原生字段。
- 本服独立S254/2不冒充原生协议。正文全为小端int：`instance, scene, reviveUsed, count`，随后每条`npcId, x, y, enabled`。仅52004发送NPC92119..92121三条，其余地图count=0。`stronger-world-adapter.js`校验长度、唯一编号和状态，复用原生`MapView.createNpcEntity`／`EntityManager.removeByHandle`，并更新`FairylandCC.reviveCount`。

## 事实与原子性

520xx资格、免费窗口、原地复活使用数与个人击杀存于角色`Counters`，前缀`stronger:treasure:`。国内西游资格使用同一高低int时间工具；异界当前挑战与永久层数使用`stronger:world:`。UTC截止秒拆高低int，角色现有深复制和`StateJson`同次保存，不增加表。

入场先用候选验证，实际保存候选再次检查系统、地图条件、前层、成本与期限。门票／货币、资格和位置同次保存，成功后发布实体及通知；保存结果不明时保留隐藏入口预留。重复在当前图入场不再扣费或重建已死亡私人怪物。

52009在真实死亡事务内登记每日次数，不在入场时扣。异界每层明确模板去重后各生成一只；全部真实死亡后，`passReward`、永久最高层数和完成标记同次保存；重复请求只恢复状态，不能重复领奖。普通怪物掉落继续走统一死亡流程。

切图清当前尝试、保留已提交奖励和永久层数。异界死亡／挑战到期返回主城；完成结果窗口按原客户端`startCountdownTimer/handleTimeout`保留60秒后退出。断线、重复登录与停服停止准确私人实体；重新登录不恢复失败尝试。未过期西游和普通打宝资格保留原截止，不会重新延长。

## 本地规则与资料边界

- `Data/stronger-treasure-rules.json`集中登记本服规则。每个明确模板一只，不把重复展示条目解释为密度；无坐标时从真实born取最近合法且同批不重叠格；无真实born明确拒绝。
- `FairylandBossConfig.refeshTime`与西游UI的120分钟优先。其余缺周期公共怪300秒，单人隐藏、个人禁地及异界挑战不复生。
- 52001、52002及部分小怪缺明确场景绑定，采用同大陆已确认模板的显式本服映射。掉落沿真实怪物模板概率执行，界面预览不直接当保证奖励入账。
- 血煞三个隐藏秘境各同时一名角色，入口关闭至本次一小时截止。缺入口刷新持久化依据，当前本服规则为进程重启重新开放入口。
- NPC92119..92121明确绑定52005..52007，但原区域没有坐标。本服以52004真实born向右3格、依次向下1..3格作为锚点，选择最近合法不同格。动态NPC及复活次数由本服S254/2同步，原始资源不修改。
- 异界缺独立挑战秒数，采用已登记本服300秒挑战；完成后60秒停留有原客户端`startCountdownTimer/handleTimeout`依据。未确认免费资格来源，S60/1的`free=0`，不虚构次数。`monReward`未确认概率和保证发奖语义，当前不额外保证发放，S60/3的`dropRewards`留空；真实怪物死亡掉落正常执行。
- `SceneBaseConfig.DRCost`是对象，固定金额为零；免费复活不交给仅接受正数数组的消费器。服务端按`FairylandFbConfig.relive`验证次数，客户端显示使用本地状态同步准确已用数。

## 公共挂点

1. 显式注册`RegisterStrongerTreasureMapHandlers()`，包含50/1、50/27、1/67与60/2。
2. C1/68使用`ValidateStrongerTreasureEntryArguments`校验附加布局，`TryEnterStrongerTreasureMapAsync`先接管本批地图。
3. `SceneOwnerActorId`使用`StrongerTreasureMapHelper.OwnerActorId`；`IsPrivateMap`包含异界。
4. `EnsureMonsters`为Fairyland、`StrongerWorldMapHelper.IsMap/IsJourney`分派`StrongerTreasureMapHelper.Spawns`。
5. 统一死亡事务调用`StrongerTreasureMapHelper.ApplyKill`及`ApplyStrongerWorldMonsterKill`，不跳过正常`CreateDrops`。
6. 初始化和玩法差分分别调用`SendStrongerTreasureStateAsync`及`SendStrongerTreasureChangesAsync`，包含异界与本服表现状态。
7. 角色100ms调用`AdvanceStrongerTreasureAsync`，内部检查期限及表现摘要；没有新Timer或全服遍历。
8. 正常切图调用`CleanupStrongerTreasureAsync`；断线／交接／停服以`force:true`精确清理。登录发布前调用`NormalizeStrongerTreasureLogin`。
9. C1/4退出和C1/69原地复活分别优先交给`TryExitStrongerTreasureAsync`／`TryReviveStrongerTreasureAsync`。
10. 外部JS由本地`boot.js`在原生主包之后、游戏初始化之前加载，HTTP使用固定`stronger-world-adapter.js`路由；原始主包只读。

## 用户手工验收

1. 三职业在个人系统开放前拒绝，成长条件不足拒绝；错误编号、附加参数、跨层和错误来源NPC拒绝。失落36302/36303分别验证10/15个图鉴，封神36620验证装扮471已激活。
2. 10:00、15:00、22:00十分钟边界领取免费资格；同窗口反复进出只领取一次。门票准确扣一张，期限按2／6小时延长；失败不扣费。
3. 幽冥17:59、18:00、05:59、06:00边界与付费跨日；免费窗口不能覆盖更长的付费期限。
4. 两角色在公共图看到同一怪和掉落；52009、隐藏秘境和异界互不见私人实体。第二人进入同一隐藏入口拒绝，原玩家离场后入口仍按原小时截止关闭。
5. 52004实际走到(136,21)触发1号门，进入52008(34,34)；远程伪造门号、无资格或跨地图请求拒绝。三隐藏NPC随占用消失／到期重现，原地复活剩余次数立即更新。
6. 西游首次入国内各层扣正确货币33，1800秒内返回不重复扣费，到期退出；重登不延长，最后一击超期不结算奖励。跨服层保持排除。
7. 异界只能下一层；重复挑战请求不重复收费。不同角色同层不互见；真实杀清全部模板只结算一次首通，结果窗口与永久层数同步，下一层不残留旧实体。
8. 验证背包满、保存失败、保存结果不明、死亡原地／回城、换图、断线、重复登录和停服恢复，不能重复扣费、领奖或泄漏私有实体。

代理未编译、启动、测试或连接数据库；当前为静态实现及调用链审查完成，用户尚未实机通过。
