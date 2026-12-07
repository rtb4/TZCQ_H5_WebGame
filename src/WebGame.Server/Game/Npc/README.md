# 首阶段 NPC

固定客户端模块782189按当前场景的 `ScenesAreaConfig` 创建静态NPC；
当前新角色出生场景为盟重7003/map20018，银杏7001保留为开放地图。
服务端不再次广播 NPC 实体。出生点与地图通行性由 `Data/GameConfig.cs` 核验。

原第一阶段银杏场景NPC为70368、70369、70370、70371、70372；盟重使用7003的实际区域配置。
`WebRoot/client-adapter.js` 保留客户端到 NPC 的寻路和接近判定，
不再覆盖 `AiMgr.openNpcWin`，由原客户端按 `NpcBaseConfig.controlTarget`
打开游戏窗口；删除原第一阶段HTML对白和第二阶段试炼HTML传送面板。
商店窗口显示不代表购买逻辑已接入，未支持请求仍由服务端拒绝处理。

第二阶段由独立适配恢复已确认主线、按服务端全量目录开放的普通传送和普通攻击路径，未知引导继续暂停。
服务端只分发已实现的明确协议，未实现的传送、购买请求不会改变地图或角色状态，
也不会回复伪造成功。

模块35762原始入口将80001..80004分别路由到
`MapEnterNpcWin(npcId,266..269)`；模块570749使用 `MapNpcWinSkin`，
从 `CommonNpcFbConfig` 读取目标、条件和按钮，从 `TransNpcConfig`
读取掉落与怪物说明，从 `ScenesConfig` 加载地图 `small.jpg`。
原窗口按钮自行取得条件组，调用 `UserFb.sendEnterFb`，不再从任务记录重建面板。

详细来源见 `analysis/baidu-121549018/stage1-client-adapter-notes.md`。
本轮仅静态审查，没有运行确认 NPC 点击和对白。
