# D:\Tianzun 项目级修复规则（自动加载）

## 最高优先级
- 所有内部思考、推理、工具调用前判断、任务恢复、排错与对外回复一律使用中文（代码/命令/路径/报错原文保持原样）。若出现英文思考，立即中止并用中文重写该段判断。

## 每轮开始必须先读取
1. `D:\Tianzun\REPAIR-RULES.md`（修复规则与迭代流程）
2. `D:\Tianzun\REPAIR-TARGETS.md`（任务目标看板）
3. `D:\Tianzun\analysis\9377\repair-state.json`（上一轮修复项目、验证证据与下一轮目标）
4. `D:\Tianzun\analysis\9377\COMPARE-1460-20261218.md`（线上/本地差异与待办）
5. `D:\Tianzun\DEPLOY-LOCAL.md`（本地部署/历史修复记录）

## 每轮结束必须更新
- 更新 `REPAIR-TARGETS.md` 与 `analysis\9377\repair-state.json`：记录本轮完成项、验证证据、未完成原因与下一轮优先目标。
- 更新 `DEPLOY-LOCAL.md`：追加本轮修复说明、测试数据、服务状态。
- 不虚报“全部完成”：没有实测证据的项必须保持待处理/进行中。

## 静音与夜间安全规则（必须执行）
- 本地客户端 `WebRoot/local-sdk.js` 仅在自动化/后台测试会话静音（无头/WebDriver 或 URL `?mute=1` 等显式静音参数时 `__localAudioMuted=true`，劫持 HTML 媒体与 WebAudio 输出）；**用户手动打开的可见前端默认不静音、保持正常声音**（`__localAudioMuted=false`）。源码 `src/WebGame.Server/WebRoot/local-sdk.js` 与运行目录 `src/WebGame.Server/bin/Release/net10.0-windows/WebRoot/local-sdk.js` 必须保持一致。
- 本地测试用无头/可见 Edge、线上 9377 采集器 WebView2 启动必须带 `--mute-audio`；采集器 `MainForm.cs` 已默认强制静音。
- 后台自动操作、抓包、打怪、切换界面一律不得发出声音；不影响用户戴耳机睡觉。
- 线上账号（采集账号 `3820568 / 3820567`）按用户 2026-12-19 最新授权：允许自动挂机、做主线/任务、升级、转生、进入对应大陆、领取奖励、消耗已有稀有资源以持续推进并抓取解锁内容；**禁止充值/内购/真实支付**，不执行删除角色/账号等破坏性操作；线上自动化必须静音（`--mute-audio`）。
- **等级丹自动使用规则（用户 2026-12-19 追加，必须执行）**：线上角色背包有等级丹/经验丹且当前等级可提升（`LevelSystemCC.ins().getCurCfg().id` + `canUse(id)`，内置 `autoUseLvDanTimer`）时，必须自动使用等级丹（`setAutoUse(数字id, upIndex, branchUpIndex)` + `sendUseDan`）直至当前等级无法再提升，再继续自动战斗/任务/副本；需要转生但不足时按任务条件自动 `iLevelAttr.sendLevelUp(0,2,1,1)`（转生 type=2,id=1）或记录阻塞；不充值。驱动与日志记录在 `analysis/9377/ONLINE-AUTOMATION-STATUS-20261219.md` 与 `captures-9377-compare/online-ascended-20261219/auto-awake-actions.log`。
- **自动活动领奖/抽奖与道具装备规则（用户 2026-12-20 追加，必须执行）**：线上自动挂机中自动完成 **欢庆周年、沉默庆典、开服福利、开服活动、个人首爆、全服首爆** 等活动；出现可领取奖励时自动领取，欢庆周年出现可抽奖时自动抽奖；背包出现可使用、可激活的装备、道具、充值卡等时自动使用与装备（走客户端真实使用/装备入口并记录日志）。**转生材料与等级丹不合成，只使用爆出的转生丹与升级丹**（禁止通过合成获得转生材料/等级丹）。规则同步记录在 `REPAIR-RULES.md`、`tools/auto-repair-prompt.txt` 与 `analysis/9377/ONLINE-AUTOMATION-STATUS-20261219.md`；如涉及自动助手脚本/日志放在 `captures-9377-compare/online-ascended-20261219/` 并记录动作日志。**可穿戴装备佩戴规则（用户 2026-12-20 追加，必须执行）**：自动装备遵循 **优先佩戴“推荐使用”的装备**（客户端 `isBestNewEquip`/推荐标记判定），其次 **更高等级（`itemRank`）与更高属性（`rankCompare`/`attCompare` 等）优先**；只穿戴优于当前部位已穿戴装备的候选，避免降战力。**无法进入最新地图的处理规则（用户 2026-12-20 追加，必须执行）**：当无法进入最新目标地图（`iFb.checkEnterFb` 为 false / 进入失败）时，先读取目标场景 `ScenesConfig` 的 `cond/condDesc/preScenes` 与任务 `descRight` 的进入条件；有材料时自动提升对应物品/装备等级（如火龙之心升至要求阶数）、激活/穿戴要求装备（如五行灵珠）、并先进入前置场景；无材料可立即升级时，使用可用的转生/合成/等级丹等途径或继续在**最新已解锁可进入的地图自动挂机**获取材料，周期重试，条件满足后自动进入最新地图挂机。仍遵守不充值/不内购/不真实支付，以及“转生材料与等级丹不合成，只使用爆出的转生丹与升级丹”。
- **恢复自动轮与开服第 3 天活动对齐（用户 2026-12-20 追加）**：恢复自动轮次修复（从 round 88 继续）与线上自动挂机；本地自动轮优先对齐开服第 3 天活动（线上今日 `openDayAddOne=3`；day3 日历新增 12 必爆神宝、2 沙城争霸；ActivityConfig 第 3 天新开放 32/1321/1602 超倍返利 type8 止第 7 天；按 `analysis/9377/unlocked-roadmap-by-openday-20261219.md` 与 day3 线上对比逐项实现并验证；第 4 天 1302 零元购/373 特权专场预置信待办），再继续看板其余目标。

## 服务与连续迭代约定
- 用户要求连续自动修复，禁止逐轮停下：每轮验证完成后**保持本地 `WebGame.Server.exe` 运行**并立即读取 `REPAIR-TARGETS.md` 与 `repair-state.json` 进入下一轮，直到看板全部目标完成且无待办。
- 仅在全部目标完成后的最终收尾阶段，才优雅关闭本地服务端待机；期间保留 MySQL 3306、存档与用户可见 Edge 窗口。
- 启动/关闭用 `一键启动工具.exe` 或 `CloseMainWindow` 优雅退出；不得强杀正在保存的进程；全程静音。
- **自动续轮监管（2026-12-18 已彻底外部化，取代仅靠会话内 prompt 的内置 automation）**：内置 automation `aut_287b05d13001ydqwNt8sAaTox1` 已暂停（它只向旧会话发提示，无法强制驱动新回合且旧会话上下文会耗尽空转）。现由 Windows 计划任务 **`TianzunAutoRepairWatchdog`**（每 1 分钟）执行 `D:\Tianzun\tools\auto-repair-watchdog.ps1`：读取 `analysis\9377\repair-state.json`（看板目标未完成时通过锁 `watchdog.lock` 防并发），用 .NET `System.Diagnostics.Process` 调用 `C:\Users\Administrator\AppData\Local\Programs\ai.opencode.desktop\resources\opencode-cli.exe run --standalone --auto --format default --model opencode-go/deepseek-v4.1-flash --title Auto-Repair-Round-N "<单行提示词>"` 以干净上下文启动**全新独立会话**执行下一轮（90 分钟超时则 `taskkill /T /F`；异步读取 stdout/stderr 与真实退出码；锁文件按 PID 存活+90 分钟年龄判断是否跳过；结束后检查 `repair-state.json` 是否更新并记录 `stateUpdated`）；提示词在 `tools\auto-repair-prompt.txt`（禁止只做服务确认/无代码改动空转，必须落地至少一个具体修复并验证、更新看板/状态/部署文档、恢复测试账号并保持 `WebGame.Server.exe` 运行）；运行日志 `analysis\9377\watchdog.log` 与 `watchdog-last-run.log`。**禁止并行多个自动会话或强杀正在执行的 watchdog**（2026-12-18 第31轮已修复非 standalone 模式在 desktop 后台异步执行导致多会话互相覆盖的根因；计划任务探针 exit=0 stdout=OK 已实测）。全部目标完成时脚本自动禁用计划任务，最终收尾才优雅关闭服务端待机并保留 MySQL 3306 与可见 Edge。每轮至少落地一个具体可验证修复项；阻塞必须写明技术原因并完成替代具体子项。
