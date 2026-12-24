# 修复规则与迭代对齐流程（REPAIR-RULES）

## 1. 目标
持续把本地 1460 部署（`D:\Tianzun`，服务端源码 `src\WebGame.Server`，端口 18080，库 `tzcq_local`）与 9377 线上九霄30服（采集账号 `3820568 / 3820567`）对齐：入口图标、礼包/活动、主线推荐、支线、日常任务、属性叠加与下发、BUFF、道具、技能、转生/盘古/新职业/新系统等。

## 2. 每轮固定流程
1. **读取**：先读 `REPAIR-RULES.md`、`REPAIR-TARGETS.md`、`analysis\9377\repair-state.json`、`analysis\9377\COMPARE-1460-20261218.md`、`DEPLOY-LOCAL.md`，确认上一轮修复项与验证证据。
2. **选取目标**：按看板优先级选择本轮目标（先修“错误提示/入口不可用/任务不可完成”类，再补完整玩法与深度数值/BUFF 对照）。
3. **比对取证**：可复用/续采线上数据（`captures-9377`、`captures-9377-live`、`captures-9377-compare`）；线上采集器使用 profile `browser-profile-9377`、CDP 9228，并保持 `--mute-audio` 静音；截图/帧/摘要保存到 `captures-9377-compare` 或新目录并在报告登记。
4. **实现**：服务端改 `src\WebGame.Server\...`、客户端适配改 `src\WebGame.Server\WebRoot\...`（新脚本需加入 `WebServiceEngine.cs` `/local/{file}` 白名单并加到 `boot.js`）。
5. **构建与实测**：
   - 先停正式服务（`CloseMainWindow` 等待），`dotnet build src\WebGame.Server\WebGame.Server.csproj -c Release`，检查 `0 个错误`；
   - 以 `WEBGAME_AUTOSTART=1` 启动 `bin\Release\net10.0-windows\WebGame.Server.exe`，等待 `http://127.0.0.1:18080/` 返回 200；
   - 用静音无头 Edge（`--mute-audio`）登录测试账号（`testuser01/test123456` 或用户新账号）验证客户端状态/协议/截图；确认无 JS 异常、无错误提示、数据符合预期；
   - 测试脚本放临时目录并在结束清理，不污染 `runtime`（保留 `mysql-*`、`my.ini`、`edge-visible-profile`）。
6. **每轮收尾（连续模式）**：更新 `REPAIR-TARGETS.md`、`analysis\9377\repair-state.json`、`DEPLOY-LOCAL.md`（必要时追加对比报告）；关闭本轮临时无头浏览器/采集器/监听进程（保留用户可见 Edge）；**保持本地 `WebGame.Server.exe` 运行，禁止停下来等待用户**，立即读取看板剩余项进入下一轮。
7. **下一轮入口**：自动按 `REPAIR-TARGETS.md` 的“下一轮优先目标”与 `repair-state.json` 的 `nextRoundTargets` 继续，一轮接一轮，直到全部目标为 `已完成` 或明确记录阻塞原因；仅全部完成后做最终汇总并优雅关闭 `WebGame.Server.exe` 待机。
8. **外部自动续轮（必须保持）**：Windows 计划任务 `TianzunAutoRepairWatchdog` 每 1 分钟运行 `tools\auto-repair-watchdog.ps1`，锁文件 `analysis\9377\watchdog.lock`（PID 存活+90 分钟年龄校验），用 .NET Process 调用 `opencode-cli.exe run --standalone --auto --format default --model opencode-go/deepseek-v4.1-flash --title Auto-Repair-Round-N` 配合 `tools\auto-repair-prompt.txt` 启动全新独立 CLI 会话执行下一轮修复（`--standalone` 拥有独立服务进程，90 分钟超时杀进程树，异步读取 stdout/stderr 与真实退出码；禁止非 standalone 模式或多会话并发）；日志 `analysis\9377\watchdog.log` 与 `watchdog-last-run.log`。每轮**必须有实质交付**：至少修改/新增代码或配置并构建/实测验证，禁止以“仅服务确认/无代码改动/只更新文档”结束本轮；确实阻塞时写明阻塞并完成一个可独立验证的替代具体子项。测试统一静音（`--mute-audio`），测试后恢复账号备份并保持 `WebGame.Server.exe` 运行（WMI 启动脱离 shell）。全部看板完成后计划任务自动禁用，最终收尾关闭服务端待机。

## 3. 静音规则
- 本地客户端 `local-sdk.js` 仅对自动化/后台测试会话（无头/WebDriver 或 URL `?mute=1` 等显式参数）静音 HTML 媒体并截获 WebAudio 连接至零增益节点（`__localAudioMuted=true`）；**用户手动打开的可见前端保持正常声音**（`__localAudioMuted=false`）；后台若使用可见 Edge 测试须在 URL 加 `?mute=1`（并保留浏览器参数 `--mute-audio`）；
- 后台/测试用 Edge 启动参数必须含 `--mute-audio`；
- 线上采集器 `MainForm.cs` 默认携带 `--mute-audio`，环境变量 `WEBGAME_COLLECTOR_BROWSER_ARGS` 仅追加参数；
- 任何后台点击、打怪、任务/活动、挂机操作不得发出声音。

## 4. 验收与不虚报
- “已完成”必须有：源码修改 + 编译通过 + 实测数据/截图/日志证据（写入看板）。
- 未实测或仅完成部分入口/展示的，状态写“进行中”或“待处理”，并写明剩余点。
- 线上操作按用户 2026-12-19 授权：允许自动挂机做主线/任务、升级、转生、进入大陆、领取奖励、消耗现有稀有资源（等级丹等）继续推进；**禁止充值/内购/真实支付**，不执行删除角色/账号等破坏性动作；静音运行。
- 线上角色有等级丹且当前等级可提升时必须先自动使用等级丹至不可提升，再继续自动挂机/任务（`LevelSystemCC.ins().setAutoUse(数字id, upIndex, branchUpIndex)` + `sendUseDan`；转生门槛 `iLevelAttr.sendLevelUp(0,2,1,1)`，type=2/id=1）；规则与驱动见 `analysis/9377/ONLINE-AUTOMATION-STATUS-20261219.md`。
- **自动活动与道具装备规则（用户 2026-12-20 追加，必须执行）**：自动完成 **欢庆周年、沉默庆典、开服福利、开服活动、个人首爆、全服首爆** 等活动；有可领取奖励时自动领取，欢庆周年有可抽奖时自动抽奖；有可使用/可激活的装备、道具、充值卡等时自动使用与装备；**转生材料与等级丹不合成，只使用爆出的转生丹与升级丹**；**可穿戴装备优先佩戴“推荐使用”的装备，其次更高等级（`itemRank`）与更高属性（`rankCompare`/`attCompare` 等）优先**，只穿优于当前部位的候选；**无法进入最新地图时先读取 `ScenesConfig` 的 `cond/condDesc/preScenes` 与任务 `descRight` 进入条件：有材料则自动提升对应物品等级/穿戴要求装备/进入前置场景，无材料可立即升级时用可用转生/合成/等级丹等途径并在最新已解锁地图挂机获取材料、周期重试，满足后自动进入最新地图挂机**（仍禁止充值，转生材料与等级丹不合成、只使用爆出的转生丹与升级丹）；全程不充值/内购/真实支付，静音运行。
- **恢复自动轮与第 3 天活动优先（用户 2026-12-20 追加）**：恢复自动轮次修复（从 round 88 继续）与线上自动挂机；本地优先对齐线上开服第 3 天活动（线上今日 `openDayAddOne=3`：`CalendarOpenDayConfig` day3 新增 12 必爆神宝、2 沙城争霸；`ActivityConfig` 第 3 天新开放 32/1321/1602 超倍返利 type8 止第 7 天；按 `analysis/9377/unlocked-roadmap-by-openday-20261219.md` 与 day3 线上对比逐项实现并验证；第 4 天 1302 零元购/373 特权专场写入待办），再继续看板其余目标。

## 5. 服务与账号约定
- 本地正式服务端口 18080、MySQL 3306（root/123456，库 `tzcq_local`）；`config.ini` 指向 `captures-9377` 与 `analysis\9377`。
- 测试账号：`testuser01/test123456`（勇士3185，道士）、`testuser02/test123456`（勇士2787，战士）、用户账号 `3820569`；线上采集账号 `3820568 / 3820567`。
- 用户可见 Edge 窗口（`runtime\edge-visible-profile`，CDP 9226）不主动抢占，除非用户要求操作。
