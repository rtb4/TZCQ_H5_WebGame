# 9377 渠道《天尊传奇》采集与协议差异分析

采集日期：2026-12-18。

## 入口与实测结果

- 入口：`http://wvw.9377.com/game_login.php?game=tzcq&server=327030&username=3820568&46=0&new=0&registered=0`（9377 平台《天尊传奇》九霄30服，server=327030）。
- 未登录时该地址跳转 9377 统一登录页（`login.php?gourl=...`）；使用采集器内置 WebView2 登录后进入：
  - 外层：9377 游戏页（`wvw.9377.com/game_login.php`）
  - 聚合 H5 容器：`juhe-h5.dev.shengaowl.com/.../9377/03/index.html`
  - 登录服/游戏壳：`logpay.tzcq.longget.com/jsqqyysh/login/login?...channal=s9377...`（与本地项目 `ResourceReferer` 同一域名，渠道号 s9377）
  - 游戏客户端资源站：`res.tzcq.longget.com`（与本地部署 1402 版本同一 CDN）
  - 游戏服 WebSocket：`wss://gs14.tzcq.longget.com:11014/`

## 采集产物

- 采集目录：`D:\Tianzun\captures-9377\`（隔离目录，未动原 1402 的 `captures\`）
- 会话：`session-20261218-083140-3be05e5f`（正常关闭，`completed: true`）
- 统计：请求 493、保存响应 436、正文约 72.1 MB、对象 407 个（约 68.3 MB）、WebSocket 帧 2121、失败资源 2、错误 0、丢失记录 0
- 浏览器资料目录：`D:\Tianzun\browser-profile-9377\`（含 9377 登录态，请勿公开分发）
- 采集器修改：`src/WebGame.Collector/MainForm.cs` 增加 `WEBGAME_COLLECTOR_BROWSER_ARGS` 环境变量支持（可选远程调试参数，未设置时行为不变），用于本次自动化操作与抓包。

## 客户端版本对比（1402 vs 9377 的 1460）

| 项目 | 本地 1402 快照 | 9377 实测 1460 |
| --- | --- | --- |
| 客户端版本 | 1402 | **1460** |
| 主包 | `/h32/1402/main.min.js`（14,954,759 B） | `/h32/1460/main.min.js`（15,531,416 B，sha 2d0e0a348a3b…） |
| protoMd5 | `69d13be15819306f6a12ae7955bfbed3` | `650719c90123b8e801e0a79d434c553c` |
| 配置表 | `/h32/1402/resource/cfg/config.cfg` | `/h32/1458/resource/cfg/config.cfg`（10,348,489 B） |
| 区域配置 | `/h32/1400/resource/cfg/ScenesAreaConfig.cfg` | `/h32/1398/resource/cfg/ScenesAreaConfig.cfg` |
| 地图数据 | `/h32/1353/map/maps.data` | `/h32/1455/map/maps.data`（383,434 B） |
| default.res.json / gameEui.cfg | 1389 | 1458 |

生成的隔离分析产物：
- `analysis/9377/client-snapshot.json`（1460 快照，9 个 pins 对象齐全）
- `analysis/9377/protocol-diff.log`（与 1402 基线对比）
- `analysis/9377/decoded-config/`（用现有 `extract-configs.mjs` 解包 1460 配置，1,640 个文件约 193.7 MB）

## 协议差异结论（对比 1402 基线）

`build-client-snapshot.mjs --capture captures-9377` 结果：**差异 74 项，服务端待适配 0 项，全部为“提示”类新增**：

- 新增上行路由（示例）：
  - `9/87` ImperiumBattlePassReward
  - `80/223..230`：PrimordialDraw 原始抽奖 5 条、SNFlippingFun 翻牌 3 条
  - `140/35..37`：ImperiumFinalDay / SeasonFlag / SeasonTips
  - `147/1..30`：Imperium 系列 28 条（基业、派遣、联盟、赛季、排行、城池、奖励等）
- 新增下行路由：对应的 `9/86`、`80/223..230`、`140/35..37`、`147/1..30`（含 DispatchNotice、PosSync、TroopsChange 等）
- 新增字段：`loginActorProto#15` 新增 `banTime:double`；`s2cQueryList#7` 新增 `serverTime:double`
- **没有发现旧路由/旧字段的删除、改名或类型变更** → 1402 的旧协议路由在 1460 上保持兼容。

## 配置表差异结论

- 表数量：1402 共 1,361 张 → 1460 共 1,401 张；新增 40 张，没有删除表；101 张表条目数变化。
- 新增表主要为 1460 新系统：
  - `Imperium*`（11 张，帝国/势力战）
  - `WarSoul*`（5 张，战魂采集/熔炉/技能）
  - `Primordial*`（5 张，原始抽奖）
  - `SNFlippingFun*`（2 张，翻牌/点券）
  - `Pack9377Config`（9377 渠道礼包）
  - `LevelTemplate240..255`、`LevelTypeRandAttrConfig` 等
- 条目数变化示例：`ItemConfig` 25,721→25,905、`EquipConfig` 19,192→19,263、`EffectsConfig` 7,478→7,528、`ActivityConfig` 2,546→2,765、`ActivityBtnConfig` 2,436→2,653。
- 解包兼容：现有 `extract-configs.mjs` 可直接解包 1460 的 `config.cfg`，1637 节、1420 场景、362 地图文件、`missingReferences: 0`。
- 入口地图兼容：`ScenesConfig[7003]` 仍为盟重省（一大陆）/ map20018；`ScenesAreaConfig[7003][50003]` 的 `born[1]` 仍为 (330,332)，与本地服务端 `GameConfig.Load()` 的硬校验一致。

## 玩法匹配与适配评估

1. **资源抓包**：已跑通（本次即通过采集器完成 9377 入口登录、进入九霄30服并进入游戏场景，保存资源与 HTTP/WS 流量）。
2. **旧玩法兼容性（高）**：同游戏、同资源站、同资源路径规则；协议旧路由无破坏性差异；配置解包脚本直接可用；入口地图校验一致。已实现的 50 个玩法模块（登录建角、入图、战斗、背包装备、技能、任务、商店、国战、挂机、飞剑等）在接入 1460 数据后有较大概率直接运行。
3. **接入 1460 需要做的适配工作**：
   - 切换本地部署到 1460 数据：备份当前 1402 部署（`captures/`、`analysis/baidu-121549018/`、`config.ini` 等），将 `config.ini` 的 `CaptureRoot`/`ConfigRoot`/`ResourceIndexPath`/`ClientSnapshotPath` 指向 `captures-9377` 与 `analysis/9377`（`ResourceBaseUrl` 仍为 `https://res.tzcq.longget.com`），重新生成资源表并测试。
   - 本地客户端适配脚本（`WebRoot/*-adapter.js`、`boot.js`、`local-sdk.js`、`client-adapter.js`）：按 1402 主包内部方法/模块号编写，1460 主包（不同 hash/体积）需实机回归，出现差异要逐项修正。
   - 本地规则数据（`Data/local-*.json`、`monster-spawns.json`、`skill-rules.json`、`new-role-items.json` 等）：基于 1402 配置表，1460 有 101 张表条目变化，需要更新或验证引用仍有效。
   - 新职业：9377 已有角色“烟雨浮生”职业为“圣龙骑士”（1460 九职业版本之一）；1402 本地服的新手职业/技能/本地规则是否支持这些新职业需要专项核对与补齐。
4. **新玩法/新系统（需要新增开发）**：协议新增的 `147/*` Imperium（势力战/帝国）、`80/223..230`（原始抽奖/翻牌）、`9/86..87`（战令）、`140/35..37`（赛季标记）等路由与 40 张新配置表，本地服务端尚未实现，未知路由只会记录诊断不会返回成功；要完整适配 9377 的 1460 新玩法需要：
   - 为新路由实现服务端处理器和规则模块；
   - 补充采集对应玩法界面的操作流量（本次只采集到进入场景，未逐个打开新玩法界面）；
   - 处理 9377 渠道专属配置 `Pack9377Config`/平台活动（或按需忽略，本地登录已替代 9377 平台 SDK）。

## 建议下一步

先做“1460 试运行”（建议复制部署目录隔离测试）：接入上述 1460 快照/配置/资源，启动本地服并用同一 9377 客户端入口回归登录、建角、入图与基础玩法；跑通旧玩法后再按 `protocol-diff.log` 的新增路由分批补齐 Imperium、原始抽奖、翻牌、战魂等新玩法。如需新玩法协议样本，可继续用采集器（`browser-profile-9377` 已保存登录态）打开 9377 入口并逐个点开新玩法界面抓包。

## 隔离试运行结果（2026-12-18，D:\Tianzun-1460）

已在 `D:\Tianzun-1460` 完成 1460 客户端隔离试运行（不动本目录 1402 部署）：服务端监听 18081、数据库 `tzcq_1460`、只读引用 `captures-9377` 与 `analysis/9377`。

- 1460 客户端加载正常，1402 时期的 12 个本地客户端适配脚本在 1460 主包上均初始化通过；无 JS 异常、无未知路由报错。
- 修复了 1460 的 `OpenSystemConfig.mutualId` 从数字变为数组导致的建角保存失败（`GameplaySystemHelper.cs` 兼容数字与数组；`LoginHandler.cs` 补全建角失败堆栈日志）。
- 实测完成：登录 → 自动注册 → 建角 → 进入盟重省（一大陆，330,332）→ 打开面板；角色已写入 `tzcq_1460.roleinfo`，资源按需补下载正常。
- 详细说明见 `D:\Tianzun-1460\README-TRIAL.md`。

## 尚未适配（1460 新增玩法）

`147/*` Imperium 势力战/帝国、`80/223..230` 原始抽奖/翻牌、`9/86..87` 战令、`140/35..37` 赛季标记、战魂（WarSoul*）、`Pack9377Config` 9377 渠道礼包、新增职业（如圣龙骑士）等 1460 新系统尚未在本地服务端实现，需要补采对应界面流量并新增服务端模块；本地规则文件也仍按 1402 配置生成，需后续更新。
