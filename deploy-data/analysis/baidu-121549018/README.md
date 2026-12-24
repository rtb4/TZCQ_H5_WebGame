# 《天尊传奇》入口初步分析

分析日期：2026-11-22。

入口：https://wan.baidu.com/game?gameId=121549018&serverId=41943

## 当前结论

已确认游戏身份、平台入口接口和游戏嵌入方式，可以继续开展客户端采集分析。
尚未取得登录后的实际游戏入口，不能判断游戏引擎、资源完整性、协议格式或完整复刻工作量。

平台将本游戏标记为“H5页游”；该字段不能单独证明具体引擎，也不能排除客户端内部使用 WebAssembly 等技术。

## 已确认的事实

| 项目 | 观察结果 | 本地依据 |
| --- | --- | --- |
| 游戏名称 | 天尊传奇 | `game_detail.json` |
| 游戏 ID | 121549018 | `game_detail.json` |
| 入口指定服务器 ID | 41943 | 用户提供的 URL |
| 平台分类 | H5页游 | `checkentrygame.json` |
| 外层页面 | 使用 React 和 Webpack 的百度游戏平台 | `platform.html`、`platform-index.js`、`platform-runtime.js` |
| 实际游戏入口字段 | `cpLoginUrl`，由 `entrygame` 返回的数据进入页面状态 | `platform-index.js`、`platform-game-page.js` |
| 游戏承载元素 | `iframe`，ID 为 `baidu-cp-game-slot` | `platform-game-page.js` |
| 未登录时的入口响应 | `errorNo: 110008`，`message: "未登录"` | `entrygame.json` |
| 强制登录标记 | `forceLoginStatus: 1`，`isLogin: false`，`isVisitor: false` | `checkentrygame.json` |

服务器显示名称没有通过本次接口查询核实，不根据 ID 猜测区服名称。

## 已追踪的加载过程

1. 打开 `/game`，加载百度平台 HTML、公共脚本和游戏承载页脚本分块。
2. 页面读取 URL 参数，调用平台状态方法 `entryGameInfo`。
3. 该方法请求 `/gameapi?action=entrygame`，成功时把返回数据写入平台状态。
4. 游戏承载组件读取 `cpLoginUrl`，通常将其设为游戏 iframe 的 `src`；代码也支持特定情况下直接跳转。
5. iframe 后续的页面跳转、主程序、资源和游戏服务器连接尚未观测。

公开脚本中还有平台与 iframe 之间的 `postMessage` 交互，所检查片段用于支付对接。
这些交互和百度 `/gameapi` 接口不能当作游戏自身的战斗、背包、任务协议。

## 本次查询的接口

三个请求均未携带用户登录 Cookie。

| action | 响应 |
| --- | --- |
| `game_detail` | 成功，返回游戏名称、宣传素材、公告和部分区服信息 |
| `checkentrygame` | 成功，返回平台落地页路径及强制登录信息 |
| `entrygame` | 未登录，未获得 `cpLoginUrl` |

宣传素材不等同于游戏运行资源。当前保存的 JS 均属于百度平台，不能视为《天尊传奇》客户端代码。

## 对采集工具的具体要求

- 启动或连接真实浏览器，并保留用户正常登录后的会话。
- 从加载游戏前开始记录，覆盖顶层页面、子框架及其后续跳转。
- 保存资源响应正文、原始 URL、文件映射和失败信息。
- 同时观察 HTTP 请求和 WebSocket 连接，待实际流量出现后确认游戏采用哪种通信。
- 支持 HTTP 与 HTTPS；平台代码包含在游戏入口为 HTTP 时切换外层页面协议的处理，但本次未确认该游戏是否触发。
- 根据真实客户端的加载器和资源索引补齐资源，不能以一次浏览结束作为资源完整的证明。

上述为设计要求，尚未实现或验证采集工具。

## 继续分析需要的输入

需要在正常登录后读取以下任意一项：

- `baidu-cp-game-slot` 的 `src`，以及跳转后的游戏页面地址。
- 成功的 `entrygame` 响应中的 `cpLoginUrl`。
- 授权浏览器工具读取已经登录并打开游戏的 Edge 页面。

优先在本机已登录浏览器中继续分析，无需提交账号密码。
入口地址可能带有临时登录凭据，分析记录应保留在本机，分享报告时应去除这些参数。

本次浏览器工具返回 `Computer Use was not approved to use Microsoft Edge`，未读取 Edge 页面内容。
本次仅下载和分析公开页面及脚本，没有编写采集器或服务端，没有执行编译测试。
