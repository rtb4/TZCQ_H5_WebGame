# 第一阶段客户端局部适配说明

日期：2026-11-22。适配文件为 `src/WebGame.Server/WebRoot/client-adapter.js`，
只在本地启动参数 `localServerStage === 1` 且页面为 `/game` 时生效。
原采集对象不修改；未编译、运行客户端或连接数据库。

固定依据是 h32/1402 主包：
`9589ea2b96a06fcff0190e214b810ad210505ecf9a4909e9cb911628e846cf03.js`。

## PC 界面入口

2026-11-23：`boot.js` 的 `ispc` 从 `0` 改为 `1`。
模块 `689389` 的 `LocationProperty.openPCPf` 实际条件为
`1 == +urlParam.ispc && DeviceUtils.IsPC`；模块 `452242` 的设备判断为
`!egret.Capabilities.isMobile`，因此桌面浏览器启用 PC 分支，移动设备仍由客户端判断。
此前本地入口明确关闭该分支，导致桌面浏览器也使用触屏布局。

模块 `259079` 的 `MainUICache.getMainUi/getMainUiStr` 据 `PCPf()` 选择
`PCMainUiWin`，模块 `263942` 使用 `PCMainUiSkin` 并在打开时设置
`StageScaleMode.NO_SCALE`；模块 `965797` 在 PC 模式跳过移动端缩放。
沿用这些原生布局和缩放路径，不额外修改 HTML 尺寸、CSS 或原始主包。
官方截图中角色等级、技能和活动开放状态与本地角色不同，切换布局不代表补齐这些玩法。
这里只做静态调用链核对，实际界面及键鼠交互待用户重新加载验收。

## 可选渠道上报

2026-11-23：模块 `240246` 的 `SDK.huaweiQuickGameReport` 先判断
`window.huaweiQuickGameReport`，存在时才求值缺失的 `__assign` helper。
`local-sdk.js` 不提供这一可选入口，使原判断直接短路；其他上报入口仍沿用原本地禁用方式。
不补全局 helper，不吞客户端异常，不修改原始采集对象。

04:17 反馈后进一步修正：不能依赖浏览器里的可选全局入口始终缺省。
本地 `client-adapter.js` 在主包加载后、`runEgret` 前检查并替换
`SDK.huaweiQuickGameReport`，明确禁用这项渠道上报。主包模块与 `window.SDK`
共享同一类对象，四个调用点均实时访问该静态方法，无方法装饰器。
模块 `914542` 的 `onResLoadFinish` 在调用上报事件 2 后才执行
`sendEnterGame`；截图中的异常会阻止这次真实入游请求，导致加载停留。
本次只改变渠道上报函数，保留原入游调用、参数和所有协议处理。

本地 HTML、适配 JS 及 API 响应使用 `Cache-Control: no-store`；
`/h32/` 资源缓存保持原策略。已打开页面仍需关闭重开或强制刷新，
磁盘文件更新时间不能证明浏览器已经加载新脚本。

## 引导及自动战斗

- 模块 `250345`：保留 `GuideUtils.init` 的实际配置初始化后暂停引导，
  关闭 `firstShow/show` 展示入口，避免剧情窗口重新取消暂停后启动强制链。
- 模块 `272737`：`GuideNormal.showGuid/showNormal` 不检查父类暂停标记，
  第一阶段同时关闭这两个入口。
- 模块 `271771`：关闭 `GameGuider.continueWelcome/taskGuidance/goAtkMonster`
  的任务自动行为；入图只保留目标清理。原 NPC 寻路函数保留。
- 模块 `35762`：阻止 `AiMgr.setAutoFindEnemy` 开启自动战斗。原方法即使接收
  false 也可能在强制副本恢复 true，因此本地不调用它；保留模块 `861286`
  装饰器使用的 `funcallname` 供其他 UI 正常注册观察。

## NPC 和切图

模块 `782189` 的 `createNpc/createNpcEntity` 根据
`GameMap.curAreaConfig.npc` 与 `GlobalConfig.NpcBaseConfig` 创建 NPC，
首地图无需服务端重复发送五份静态 NPC 实体。模块 `35762` 的 NPC 移动链
在到达两格范围后调用 `AiMgr.openNpcWin`。

| NPC | 原面板 | 坐标 |
| --- | --- | --- |
| 70372 禁军统领 | MapEnterTipWin | 94,64 |
| 70368 杂货店老板 | NpcShopWin，商店 11 | 109,75 |
| 70369 服装店老板 | NpcShopWin，商店 10 | 110,65 |
| 70370 铁匠 | NpcShopWin，商店 9 | 115,66 |
| 70371 屠夫 | NpcNormalWin | 116,55 |

模块 `651896` 的对白窗口读取 NPC 的 `funcName/desc`；`590649` 的传送按钮
调用 `UserFb.sendEnterFb`。模块 `247331` 的商店窗口进一步调用
`Shop.getGoodsList`；模块 `90995` 虽已初始化限购字典及缺省查询，商品筛选、
排序和购买仍依赖多个未实现玩法状态，不能把显示商品当作购买已实现。

本地仅替换上述五个 NPC 在 50001/7001 的面板，按原始配置现场读取名称和
对白，以 DOM 原生对话框呈现。商店按钮提示未开放；禁军统领的传送按钮提示
未开放；离开按钮关闭面板。对白不编造，不改客户端配置，不发送购买请求。
普通走路、原 NPC 寻路及其他 NPC 的原函数保持可调用。

切图有两条已确认路径：模块 `376196` 的 `UserFb.sendEnterFb` 发 `1/68`；
模块 `994795` 的 `UserFb2.sendTrans` 发 `1/67`，后者由主角色踏入
`GameMap.getTransId` 对应格触发。第一阶段均在发请求前提示
“第一阶段暂未开放跨地图传送”，不更新本地地图或角色位置。
服务端仍需独立拒绝不支持的切图请求，客户端适配不替代业务校验。

## 管理窗口及启动约定

`Form1` 启动/停止按钮使用 `ServerEngine.NeedsStop`，以便启动失败但尚有残留
组件时执行停止重试；打开游戏和手动保存仍要求 `IsRunning`。
窗口关闭串行等待在途管理操作、停止和日志落盘，失败保留窗口可重试。

`boot.js` 在加载适配脚本前设置 `localServerStage = 1`，之后检查
`localClientAdapterReady === true`；外部脚本的运行异常不能仅靠 `script.onload`
判定失败。适配器不注册全局错误拦截器，也不跳过系统 `initLogin`。
