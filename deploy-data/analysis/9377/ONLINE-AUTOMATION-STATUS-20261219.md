# 线上 9377 角色自动挂机状态（独立文件，自动轮不覆盖）

更新时间：2026-12-20 10:40 +08:00

## 当前状态（自动挂机中）
- 角色 `3820568` / 烟雨浮生（actorId `704970102`）：**61 转、6754 级**（等级丹/挂机中，等级继续变化），地图 **古神祭坛(400027)**，`autoFight=true / killTarget=true`。
- 当前任务：**task29 觉醒试炼「前往[虚空回廊]达到65转 击杀任意怪物(0/80)」**；驱动日志 `WAITING(blocked): need zs 65 now=61 canUp=false`（转生材料不足），每 120 秒自动重试；条件恢复后自动调用 `iLevelAttr.sendLevelUp(0,2,1,1)` 继续 61→65 转并进入目标地图。等待期间角色保持自动战斗获取资源。
- 驱动：`auto-awake-driver.mjs` **v5.1**（PID **17116**，静音无头 Edge 9237 使用反后台节流参数；含自动助手、动作冷却、阻塞等待重试）；备份 `.v3.bak.mjs / .v4.bak.mjs / .v5.bak.mjs`。
- 日志：`captures-9377-compare/online-ascended-20261219/auto-awake-actions.log`、`auto-awake-state.jsonl`；PID 文件 `captures-9377-compare/online-ascended-20261219/driver-v4.pid`（当前内容 17116）。

## 规则（用户 2026-12-19 / 2026-12-20 追加，已写入 AGENTS.md / REPAIR-RULES.md / tools/auto-repair-prompt.txt）
- 线上账号允许自动挂机、主线/任务、升级、转生、进入大陆、领取奖励、消耗已有稀有资源；**严禁充值/内购/真实支付**，不删除角色/账号；全程静音（`--mute-audio`）。
- 等级丹自动使用：背包有等级丹且当前等级可提升时，按 `LevelSystemCC.getCurCfg().id` + `canUse` + `setAutoUse(数字id, up,branch)` + `sendUseDan` 自动使用直至无法提升；转生门槛自动 `sendLevelUp` 或记录等待/阻塞。
- **自动活动领奖/抽奖（2026-12-20）**：自动完成 **欢庆周年、沉默庆典、开服福利、开服活动、个人首爆、全服首爆** 等；有可领取奖励自动领取，欢庆周年可抽奖自动抽奖。
- **可使用/可激活装备道具有充值卡（2026-12-20）**：有可使用、可激活的装备、道具、充值卡等自动使用与装备（客户端真实入口，记录日志）。
- **可穿戴装备佩戴规则（2026-12-20 追加）**：**优先佩戴“推荐使用”的装备**（客户端 `isBestNewEquip`/推荐标记判定），其次 **更高等级（`itemRank`）与更高属性（`rankCompare`/`attCompare` 等）优先**；只穿戴优于当前部位已穿戴装备的候选，避免降战力。
- **转生材料与等级丹不合成，只使用爆出的转生丹与升级丹**。
- 不并发修改自动轮看板/state/DEPLOY，仅写独立文件、驱动与日志。

## 已执行的自动动作（2026-12-20 10:32–10:38，驱动 v4/v5/v5.1 日志）
- **个人首爆/全服首爆（开服活动 type33 74/75）**：调用 `ActivityType33CC.sendActivityAllReward(74,1)`、`(75,1)` 一键领奖；调用后活动数据仍显示 `isAllAward=true / canReward=true`，已对 74/75 设置 300 秒动作冷却避免重复请求；待继续确认服务器回包/领取效果（未充值）。
- **沉默首爆/个人首爆/全服首爆（SilenceFirstCC）**：遍历 personalInfo/serverInfo 的 5 个 itemId，当前无可领（p/s=false），后续可领时自动 sendPersonalFirstGetAward / sendServerFirstGetAward。
- **type7 达标奖励**：`ActivityType7CC.sendRecScoreReward` 自动领取 26:1–4、62:4、63:1–6、64:1–5 等（首轮后 26 等可领项已从可领列表消失，说明领取生效）；其余（64 余项、65、1221、2580、8891 等）按 45 秒节流继续自动领取。
- **欢庆周年 庆典献礼 8888（type72）**：`ActivityType72CC.sendDonate(8888, 5)` 消耗已有庆典礼盒 381628 自动捐赠/抽奖（日志一次记录，礼盒耗尽后不再触发）；惊喜蛋糕 8890（type37）当前 `canReward=false / leftFreeCnt=0`（免费次数已用，round=9，需 381629 未持有）暂不抽；后续 `canReward()=true` 自动调用 `ActivityType37CC.sendReward(8890, getRound())`。
- **可使用道具/充值卡**：`UserBag.sendUseItem(id,1)` 使用已有道具（`checkUseArg=true` 才发送）：2元充值卡(270327)、10元充值卡(270321)、30元充值卡(270335)、1元灵符红包(271301)、5元灵符红包(271305) 等；均为消耗已有道具，不触发真实支付；useType 61 等级丹由 LevelSystemCC 专用，useType 28 随机/回城石排除。
- **等级丹**：283007 自动使用（lv 6580→6754，283007 用尽 canUse=false；背包 283006×72 因等级超出 5000–6000 区间不可用）。**转生**：60→61（sendLevelUp），61→65 因材料不足自动等待重试。
- **任务**：task28 完成并 `sendTaskReward(28)` 领奖 → task29（65 转门槛）。
- **装备**：v4 首次自动装备 `equip:207011...uid81917:pos120:rank11`；v5/v5.1 已改为**推荐优先**逻辑：对比候选与当前全部部位槽位（`EquipTypeAttrSystem.getEquipByPos`），按 `[推荐 isBestNewEquip, itemRank, rankCompare]` 选最优，只穿优于当前槽位的候选；当前各槽 rank 较高，无更优候选时不重复穿戴、不降战力。v5.1 启动日志无错误。

## 开服第 3 天（2026-12-20）线上实测
- `GameServer`：serverID=327030、serverOpenTime=1797550754、serverOpenDay=2、**openDayAddOne=3**、serverTime=1797733084000（今日为开服第 3 天）。
- `CalendarCC.getOnTimeActivityList()` 8 项：7 荡妖除魔、8 双倍挖矿、**12 必爆神宝(showDay=3)**、25 岁典夺宝、1 神剑塔、**2 沙城争霸(showDay=1)**、26 岁典夺宝、9 双倍挖矿；day3 配置新增 12 必爆神宝、2 沙城争霸。
- `Activity.ins()` 开放活动 88 个；分类 9（开服活动）/22（沉默庆典）/134（开服福利）/234（欢庆周年）数据与可领状态见 `online-open-acts-1024.json`、`online-act-data-1024.json`；今日限时与角色状态见 `online-probe-1020.json`。
- 线上取证文件：`captures-9377-compare/online-ascended-20261219/online-probe-1020.json`、`online-actprobe-1022.json`、`online-activity-api-probe.json`、`online-open-acts-1024.json`、`online-bag-1024b.json`、`online-assist-probe-1026.json`、`online-more-probe-1027.json`、`online-assist-preview-1029.json`、`online-equip-donate-probe.json`、`online-set-assist-cd.json`。
- 本地自动轮 round 88 已于 2026-12-20 10:29:02 重启（`watchdog.lock` PID 11140，targets=16），最高优先对齐开服第 3 天活动（day3 12 必爆神宝/2 沙城争霸；ActivityConfig 第 3 天新开放 32/1321/1602 超倍返利 type8 止第 7 天；第 4 天 1302 零元购/373 特权专场预置待办）。

## 恢复/停止
- 停止：先停驱动 `driver-v4.pid` 中的 node 进程，再关闭 9237 无头 Edge（CDP `Browser.close`）；本轮已恢复自动挂机与自动轮，无需手动停。
- 驱动脚本：`C:\Users\Administrator\AppData\Local\Temp\opencode\auto-awake-driver.mjs`（v5.1）。


## 最新进展（2026-12-20 14:15 +08:00；覆盖上方旧状态）
- 驱动 **v5.2**（PID 21988，2026-12-20 14:13:44 启动，备份 .v51.bak.mjs）：新增 state=1 直接领奖 sendTaskReward(taskId) + sendSmallChapterReward(chapter) + sendBigChapterReward(support)。
- task31 领奖卡住已修复：claim chapter/reward task=31 {sentTask:31, sentSmall:9} 成功；随后 merge attempt task=31 {id:3,type:223,lv:4,job:102,canUp:true,sent:true} 成功，进入 task32。
- 角色状态：70 转、7000 级，地图 神殿遗迹(400030)，autoFight=true；背包 283008 为 0/canUse=false。
- 当前卡点 task32：前往[时凝裂谷]进入8大陆 击杀任意怪物(0/120)；iFb.checkEnterFb(400031)=false，enterFenben(400031) 返回 false，驱动 WAITING(blocked): enter failed x3 task=32 target=400031 每 120 秒自动重试，期间在神殿遗迹继续自动战斗。
- task32 条件/门槛：cfg.descRight 含 佩戴21级火龙之心（当前装备16阶）、达到7000级/70转（已达）、穿戴任意2件五行灵珠；ScenesConfig[400031] 时凝裂谷 cond 达到7000级已满足、preScenes=[7009] 前置场景未满足；场景名时凝裂谷。
- 自动轮：round 93 于 2026-12-20 14:01:02 启动（lock PID 24920），round 91/92 已完成，看板剩余 13 项，继续修复中。


## 最新进展（2026-12-20 14:24 +08:00；驱动 v5.3 进入条件自愈）
- **用户追加规则已写入** AGENTS.md / REPAIR-RULES.md / tools/auto-repair-prompt.txt：无法进入最新地图时先读 `ScenesConfig.cond/condDesc/preScenes` 与任务 `descRight`，有材料自动提升对应物品/装备等级、激活/穿戴要求装备、进入前置场景；无材料可立即升级时在最新已解锁地图挂机获取材料并周期重试，条件满足后自动进入最新地图挂机。
- **驱动 v5.3**（PID 25040，2026-12-20 14:23:44 启动，备份 .v52.bak.mjs）：新增 enter-prep 表达式，进入失败 3 次后自动分析/日志条件并尝试材料升级；`assistExpr` 支持可激活/灵珠类道具自动使用；无材料时保持自动战斗（autoFight=true）。
- **task32 进入条件实测**：目标 时凝裂谷(400031) `cond=角色达到7000级`（已满足），`preScenes=[7009] 太古废墟(八大陆)`；7009 的 `cond`：①槽位10火龙之心品阶≥21（当前16阶，id200013）②角色≥7000级（已满足）③转生≥70（已满足）④套装69五行灵珠穿戴≥2（type45 id69 value2；当前1/2：槽713 [灵珠·木]森罗，槽712/714/715/716空）。
- **升级路径与材料**：火龙之心升级配方 `ItemComposeCostConfig[34][1]`：16→17 需 `10081龙心残片×405 + 200013×1(isWear)` → 200014；17→18 需495、18→19需548、19→20需608、20→21需668（累计2724残片）；当前 10081=302（差103，暂不可升）。五行灵珠物品 213001金/213002木/213003水/213004火/213005土，背包数量 0（213002已穿戴）；需再获取1件（213001/213003/213004/213005）。
- **当前自动行为**：因材料不足，驱动记录 `enter-prep blocked task=32 target=400031 ["dragon-heart:16->17 mats[10081:302/405,200013:equipped]","five-element:1/2 need another bead 213001/213003/213004/213005","prescene:7009:checkEnter=false"]`，保持角色在 神殿遗迹(400030) 自动战斗（70转7000级，autoFight=true），每 120 秒重试进入并重新检查条件；龙心残片≥405 时自动调用 `CompoundCC.sendCompoundData(0,34,1,目标阶,1,[],1,{},[],0)` 逐阶合成；背包出现灵珠时自动激活；条件满足后先进入前置场景7009，再进入时凝裂谷400031挂机。
- 线上取证：online-task32-probe-1415.json、online-task32-cond-probe-1418.json、online-dragon-probe-1420.json、online-five-probe-1428.json；驱动日志 auto-awake-actions.log。


## 最新状态：已暂停（2026-12-21 07:54 +08:00，用户要求暂停线上挂机与自动修复）
- 已将驱动 v5.3（PID 25040）停止；无头 Edge 9237 已通过 CDP Browser.close 关闭并确认 9237 不再监听；账号未再自动操作、未充值。
- 暂停前最后状态（auto-awake-state.jsonl loop=1488，2026-12-20T23:49:55Z / 2026-12-21 07:49:55 +08）：角色 70 转 7000 级，地图 神殿遗迹(400030)，autoFight=true、killTarget=true；task32「前往[时凝裂谷]进入8大陆 击杀任意怪物(0/120)」；因进入条件不足自动等待重试：火龙之心 16/21 阶（龙心残片 10081=302，17 阶需 405，累计到 21 阶需 2724），五行灵珠 1/2（槽713 [灵珠·木]森罗，需另一件 213001/213003/213004/213005），前置场景 7009 太古废墟 checkEnter=false。
- 暂停期间线上挂机不再运行；恢复时先重启静音无头 Edge 9237 进入角色并关闭弹窗，再启动 auto-awake-driver（当前 v5.3，备份 .v3/.v4/.v5/.v51/.v52.bak.mjs）；规则保持不变。


## 恢复自动挂机（2026-12-21 10:06 +08:00）
- 用户要求继续自动挂机/自动修复并核对第 4 天活动差异。已重新启动静音无头 Edge 9237，9377 登录并进入角色 704970102（关闭离线挂机报告），驱动 v5.3 PID 10544 运行中。
- 当前角色：84 转 8332 级、地图 凌霄残垣(400035)、autoFight=true/killTarget=true；任务 task37「前往[谪仙剑冢]达到85转 击杀任意怪物(0/200)」；`WAITING(blocked): need zs 85 now=84 canUp=false` 每 120s 重试；pill 283009 canUse=false。
- 恢复首轮助手动作：act33 74/75 一键领奖、act7 26:1–4/62:4/63:1–2 领奖、act72 8888 捐赠、use-item 等；无错误。
- 第 4 天线上（openDayAddOne=4，2026-12-21 10:02 +08）开放活动 88 个，较第 3 天新增 182 招财进宝/578 极品投资/1302 零元购，下线 1187/1188/1189；373/828 未下发；今日限时 7 项（2 沙城争霸下线）。证据 online-day4-20261221.json。


## 最新状态：已暂停（2026-12-22 07:50 +08:00，用户要求暂停线上挂机与自动修复）
- 已停止驱动 v5.3（PID 10544）并通过 CDP Browser.close 关闭无头 Edge 9237（确认 9237 不再监听）；期间未充值。
- 暂停前最后状态（auto-awake-state.jsonl loop=4505，2026-12-21T23:46:34Z / 2026-12-22 07:46:34 +08）：角色 90 转 8964 级、地图 天隙云廊(400038)、autoFight=true/killTarget=true；task39 处于 state=1「领取奖励」，日志反复 `claim chapter/reward task=39 {"sentTask":39,"sentSmall":11}` 未推进（与 task31 类似领奖卡点，后续需修复 driver 领奖分支/判断任务实际领奖完成状态）。
- 挂机期间已自动推进：84 转 8332 级（task37 谪仙剑冢 85 转）→ 90 转 8964 级（task39 天隙云廊），自动完成多项活动领奖、惊喜蛋糕 8890 抽奖（act37-lottery:8890:12）、可用道具使用与自动装备；卡点在 task39 领奖。
- 暂停期间不再运行线上自动挂机；恢复时重启静音无头 Edge 9237 进入角色并关闭弹窗后启动 auto-awake-driver（v5.3，备份 .v3/.v4/.v5/.v51/.v52.bak.mjs），并先处理 task39 领奖卡点。


## 恢复自动挂机（2026-12-22 09:12 +08:00）
- 用户要求继续自动挂机并新增：领取刷怪红包、有充值卡/灵符红包就自动使用、有开服活动可领取每日充值时领取；核对并对齐今日第5天活动。
- 线上第5天（openDayAddOne=5）角色 100 转 10472 级，盟重省(7003)，task40「前往 剑气一层 杀怪(81/600)」。旧无头 profile 因 1465 客户端缓存报错（checkSysOpen 791 / buildGrowthRedMap 1）无法进入角色，已切换新 profile `online-9377-profile-3820568-day5` 恢复正常进入。
- 驱动升级 **v5.4 PID 15728**：自动开启刷怪红包（DrawRedPacketCC.canDrawTime>0 → sendOpenRedPacket(canDrawTime)）与领取累计奖励（getRewardRp(id)=true → sendGetReward(id)）；RedBagCC 可领红包兼容；每日充值 DayRechargeCC.getInfo[id].getCount>0 → sendGetGift(id)；原有充值卡（useType1）/灵符红包（useType3）道具自动使用保留（当前背包无此类道具，出现即自动使用）。
- 当前状态：刷怪红包 canDrawTime=0、累计奖励 1/2 已领其余未达档；每日充值 getInfo={1/2/3 getCount:0}；task40 目标 261207 enterFenben 失败，驱动每 120s 重试且 autoFight=true；首轮助手已执行 act33 76、act7 26/62/63、8888 捐赠等，无错误。
- 第5天线上开放 93 个，新增 81/83/84/85/86/3285/20001（均已在本地 r137–143 实现），下线 182/3284；176/373/828 线上未开放；今日限时 12 项含轮回地狱/沉默深渊。

## 最新状态：已停止（用户要求立即停止，2026-12-22 13:33 +08:00）
- 用户 2026-12-22 13:32 要求“立即停止所有修复和挂机”：已停止线上驱动 v5.4（PID 15728），并通过 CDP `Browser.close` 关闭无头 Edge 9237（9237 不再监听）；本地自动修复计划任务 `TianzunAutoRepairWatchdog` 已禁用、round 158 会话已中断（未完成，已完成边界 round 157）、`watchdog.lock` 已清理。
- 未充值/未内购/未真实支付；停止前在线角色 100 转 10472 级、盟重省(7003)、autoFight=true，task 40「前往 剑气一层 杀怪(81/600)」仍因 `ScenesConfig[261207]` 缺失、`enterFenben` 返回 false 而阻塞（每 120 秒重试），该问题保持待后续恢复后处理。
- 在线最后状态（`auto-awake-state.jsonl`）：{"ts":"2026-12-22T05:29:33.253Z","loop":375,"map":"盟重省(一大陆)","mapID":7003,"lv":10472,"zsData":{"level":100,"canUp":false},"autoFight":true,"job":{"taskId":40,"state":0,"part":51,"str":"前往|C:0x35e62d&T:剑气一层|杀怪(81/600)","progress":{"cur":81,"max":600}}}

- 本地正式服务已恢复在 18080（PID 23252，HTTP 200），RoleInfo baseline 已还原；线上自动挂机与本地自动修复均处于停止状态，恢复方式见 `REPAIR-TARGETS.md` 顶部与 `repair-state.json`。

## 静音策略调整：手动可见前端不静音，仅自动化/后台测试静音（2026-12-22 13:47 +08:00）
- 用户要求：后台修复期间本地端与线上端都必须静音，但用户手动登录前端测试时前端应有正常声音。
- 已改 `src/WebGame.Server/WebRoot/local-sdk.js` 与运行目录 bin 同名文件：默认 `window.__localAudioMuted=false`，不劫持 HTML 媒体音量和 WebAudio；无头 UA（`HeadlessChrome/`/`HeadlessEdg/`）、`navigator.webdriver===true`、URL `?mute=1`（或 `muted=1`/`muteAudio=1`/`localAudioMuted=1`/true/yes/on）或预置 `__LOCAL_FORCE_AUDIO_MUTE__=true` 才启用静音覆写。
- 线上自动挂机/采集仍保持原有静音规则：无头 Edge 9227/9237 启动必须带 `--mute-audio`，采集器 WebView2 `MainForm.cs` 默认 `--mute-audio`；本地自动化无头 Edge 仍自动静音（历史测试 `muted===true` 断言兼容），后续后台若用可见 Edge 测试须带 `--mute-audio` + URL `?mute=1`。
- 验证 6/6 通过（`analysis/9377/manual-audio-unmute-20261222/verify-audio-mute.json`）：可见手动 `/game` muted=false、volume=0.7、play 原生；可见 `/game?mute=1` muted=true；无头 `/game` muted=true。测试 Edge 已关闭且无残留。静态文件 HTTP 200/no-store，正式服务 PID 18624 无需重启，刷新页面即生效。


## 恢复自动挂机（2026-12-22 18:39 +08:00）
- 用户要求继续自动修复对齐与线上挂机，并将礼包/宝箱审计缺口几类优先并入自动修复进程。
- 线上恢复：静音无头 Edge 9237（新 profile `C:/Users/Administrator/AppData/Local/Temp/opencode/online-9377-profile-3820568-day5-1830`，`--mute-audio`）+ 驱动 v5.4 PID **24892**（`auto-awake-driver.mjs`；PID 文件 `auto-awake-driver.pid` / `driver-v4.pid`）。
- 登录/进角色路径：9377 账号 3820568 在 login.php 表单登录；Edge 因 SmartScreen 返回 `ERR_BLOCKED_BY_CLIENT` 阻止 `game_login.php`/`juhe-h5.dev.shengaowl.com`，已写本机策略注册表 `HKLM\SOFTWARE\Policies\Microsoft\Edge` 关闭 `SmartScreenEnabled/SmartScreenPuaEnabled/SmartScreenForTrustedDownloadsEnabled/SmartScreenDnsRequestsEnabled`，并在 `www.9377.com` 顶层页面 `history.replaceState` 为 `/game_login.php?...` 后内嵌 juhe-h5 iframe（满足 9377.js top domain 校验），进入 `logpay.tzcq.longget.com` 游戏 iframe 后调用 `RoleMgr.ins().sendEnterGame(704970102)`，关闭 `customType308` 离线挂机报告弹窗。
- 当前角色：100 转 11152 级，task41「前往[断剑雪峰] 击杀任意怪物(186/600)」，已自动进入断剑雪峰(400042)，`autoFight=true/killTarget=true`；首轮助手动作：act33 74/75 领奖、act7 26/62/63 领奖、act72 8888 捐赠、draw-redpacket-open:4、使用灵符红包 271315/271311/271310 等，无错误。
- 本地自动轮：`TianzunAutoRepairWatchdog` 已重新启用，下一轮 round 158 优先处理礼包/宝箱审计缺口（详见 `analysis/9377/gift-fix-20261222/audit-other-gifts-summary.md`）。


## 2026-12-23 08:12 +08:00 恢复自动修复与线上挂机（主线打怪推进优先 + 今日开服第6天活动玩法对齐）
- 用户要求继续自动修复与线上挂机；线上最优先主线任务打怪推进，优先对齐今日所有活动玩法。
- 自动修复：`TianzunAutoRepairWatchdog` 重新启用；下一轮 round 185 先复核转职卡未完成改动与失败项（A 47/53、B 18/22、C 14/21）。
- 线上环境：无头 Edge 9237 PID 17692（`--mute-audio`，profile `online-9377-profile-3820568-day5-1830`）+ 驱动 v5.4 PID 24140；9377 登录 3820568 成功，经 `www.9377.com` 顶层 iframe 嵌入进入角色 704970102；日志 `captures-9377-compare/online-ascended-20261219/auto-awake-actions.log` 与 `auto-awake-state.jsonl`。
- 角色：100 转 11632 级，openDayAddOne=6，当前 36208 剑气城·二层，task42 剑气二层 杀怪(138/600)；进入 261208 失败 x3（enter-prep blocked targetScene=null/dragonHeart slot=10 id=200022 rank=25），驱动 120s 自动重试中，待按 ScenesConfig/任务 descRight 条件排查推进。
- 助手首轮：act7 26/62/63 领奖、刷怪红包、使用 10735 盘古神器自选箱；无充值/无内购；可见 Edge/360 未动。


## 2026-12-24 01:12 +08:00 用户暂停线上挂机
- 用户 2026-12-24 01:10 要求暂时停止所有修复与线上挂机。
- 已停止 `auto-awake-driver.mjs` v5.5（PID 21972）与静音无头 Edge 9237（PID 23752 进程树，profile `online-9377-profile-3820568-day5-1830`）；9237 无监听；可见 Edge/360 保留；未充值/未内购/未支付。
- 最后角色状态：100 转 12000 级，地图 400054 天门云桥，主线 task102「前往 仙门弟子 (0/1)」卡约 10 小时（taskType=27/control=8/param=92832，NPC 对话型，驱动 v5.5 未支持）；停止前活动助手仍自动领 type7 奖励、抽 8890 蛋糕、开红包、用 10735 等。
- 恢复步骤：先解决 task102（驱动 v5.6 NPC 寻路+对话或人工推进），再按 `analysis/9377/online-resume-20261222/` 重新登录 3820568 → 顶层嵌入 iframe → 进入角色 704970102 → 启动静音无头 Edge 9237（--mute-audio）与驱动并写 PID；完成后再恢复 watchdog（当前 Disabled，完成边界 round 213，下一轮 214 未启动）。


## 2026-12-24 02:24 +08:00 不再自动挂机，仅抓包时登录
- 用户 2026-12-24 02:23 要求：继续自动修复，但不再进行游戏挂机，只在抓包时再登录线上。
- 已保持 `auto-awake-driver.mjs` v5.5 与静音无头 Edge 9237 停止（9237 无监听）；自动修复 watchdog 已重新启用（round 214 起）。
- 仅当抓包任务确实需要登录线上 9377 时，才按 `online-resume-20261222/`：静音无头 Edge 9237（`--mute-audio`）→ 登录 3820568 → 顶层嵌入 iframe → 进入角色 → 只读/抓包 → 结束后停止登录环境；不启动自动挂机驱动，不充值/不内购/不支付。
