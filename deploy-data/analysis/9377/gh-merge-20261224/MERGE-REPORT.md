# GitHub 性能/延迟更新合并报告（2026-12-24）

## 1. 合并来源与结果
- 仓库：`https://github.com/rtb4/TZCQ_H5_WebGame`（默认分支 `main`）
- 拉取到的最新提交：`42c2cca807690c31f9b827bd26bf2ecc6281d58d`（PR #5，2026-12-22 07:36Z 合并）
  - 其父提交 `54fcad0de4854527cd031e33890e441789bee960`：`2026.12.22【优化】全面优化网络、缓存、战斗与通知路径，降低技能和击杀拾取延迟`
- 对比基线：本地源码取自该仓库 `0ffb5bd7fcd0aa3268e3ee224b19991234e99a46`（Merge PR #4，2026-12-11）时的快照；上游 97 个变更文件与本地 119 个本地修改文件存在重叠。
- **合并结果：97 个上游变更文件全部纳入**：
  - `62` 个本地相对基线未修改 → 直接采用上游新版本（含 `NetworkEngine.cs` 大改、网络包处理、缓存、战斗、公告/通知等）。
  - `28` 个本地也修改但三方自动合并无冲突 → 采用合并结果。
  - `7` 个本地与上游同时改同一位置（12 个冲突块）→ 人工融合，保留本地全部游戏修复内容，并吸收上游可兼容的性能改动。
  - 无新增/删除的跟踪文件；本地额外 329 个源码/文档/数据文件不在上游跟踪树中，均保持不动。
- 本地源码备份：`D:\Tianzun\backup-before-gh-merge-20261224\`（src 源码 688 文件 33.5MB + tools + 根仓库跟踪文件 + analysis/baidu-121549018 + `manifest.json` 2320 文件 SHA256）。

## 2. 7 个冲突文件（12 处）解决说明
| 文件 | 冲突数 | 合并策略 |
|---|---:|---|
| `Game/Activity/ActivityHelper.cs` | 2 | 保留本地新增活动分支（CelebrationRechargeHelper/LoginRewardHelper/FireDragonTaskHelper、1702/8891/172 等 id）与 FortuneSign 泛化分支；同时采用上游 `config.Entry("ActivityConfig", id)`、`config.Entry("ActivityType7Config", id)` 查表优化 |
| `Game/Equip/EquipHelper.cs` | 1 | 保留本地 `EffectiveItemId(config, item)`（融合后有效装备 ID），改用上游 `config.Entry("EquipConfig", EffectiveItemId(config, item))` |
| `Game/FlyingSword/FlyingSwordHelper.cs` | 1 | 保留本地 r220 的 10 条飞剑经验道具 `AutomaticExperienceItemIds` 判断，表读取改用上游 `config.Entry("ItemConfig", id)` |
| `Game/Role/GameplayHandler.cs` | 4 | **保守强一致策略**：保留本地同步数据库提交、Imperium 公共预留与释放、SilentFirst.Revision 通知分支；恢复 `using MySql.Data.MySqlClient;` 与 `CommitGameplayAsync(..., bool deferPersistence = false)` 签名以兼容本地调用（上游延迟写回路径未在此文件采用，原因见 §5） |
| `Game/Role/RoleSaveHandler.cs` | 1 | 保留本地 `ImperiumTroops.LastDispatchOperation` 确认与冻结逻辑，放入上游新 `try/catch` 结构内；保留上游 `ApplyRoleSaveResults`/周期存档写回确认（public-state 缓存确认失败只记录） |
| `Game/Skill/SkillExecutionHandler.cs` | 2 | 保留本地 `castSkill`（魂兽领域/变身技能替换与日志），采用上游 `roles.Peek(session)` 只读权威缓存、减少整角色拷贝 |
| `Network/NetworkEngine.cs` | 1 | 保留本地 r? 行会成员下线同步 `SyncGuildMemberPresenceAsync`；采用上游同步 lambda `CompleteShutdownStepAsync(() => ...)`（减少异步状态机） |

## 3. 构建与运行验证
- 构建：`dotnet build src\WebGame.Server\WebGame.Server.csproj -c Release` → **退出码 0（0 错误，仅有既有警告）**；完整日志 `build-merge-2.log`（首次构建 4 个错误：已通过恢复本地 `using MySql.Data.MySqlClient;` 与 `deferPersistence` 参数修复）。
- 启动：`WebGame.Server` PID **27204**（2026-12-24 10:10:14 启动，wrapper 21376）；18080 监听、`GET /` HTTP **200**（root 978B）；服务端日志启动至“服务监听 http://127.0.0.1:18080”无异常。
- API：自动读取 `WebServiceEngine.cs` 的 37 条 `MapGet("/api/...")` 路由，全部 **200（37/37）**。
- 数据库（账号清理后基线保持）：
  - `localaccount` 4 行：`testuser01(1)`、`3820568(3)`、`testuser02(4)`、`testuser03(6)`；
  - `roleinfo` 3 行：Id1/Id3/Id5（103156 / 51481 / 53373 字符）；目标账号/角色无回写。
- 源配置：`src/WebGame.Server/config.ini` 合并后 `SaveIntervalSeconds=180`（上游提交调整）；**运行目录 `bin/Release/net10.0-windows/config.ini` 仍为 60**（上游提交本身注明“Existing output config.ini is preserved; update these two keys there manually”）。当前未修改运行目录，以避免与暂停中的自动轮测试存档节奏冲突；如需完全采用上游延迟写回，可在恢复自动修复前手动将该值改为 180 并重测。

## 4. 限制与未覆盖项（如实记录）
- 本次为源码合并 + 构建/启动/API/DB 基线冒烟；**未执行全量玩法回归、并发/延迟压测、自动修复轮次测试**（用户要求先暂停自动修复；watchdog 保持 Disabled，线上不挂机）。
- GameplayHandler 保留本地同步落库/公共预留强一致，不回退本地 r1–r228 的 Imperium/SilentFirst 等安全逻辑；因此该文件的“所有变更都改为内存发布、周期存档”部分未采用，其余 96 个文件（网络/缓存/战斗/通知等）均吸收上游优化。若后续决定全面采用上游内存发布，需要专项回归公共预留状态机（建议作为独立任务）。
- 合并期间 `git clone https://github.com/...` 直连失败（Connection was reset）；使用 GitHub API/codeload zip 下载上游 main 与 base 快照，并用便携 MinGit（`git merge-file`）完成离线三方合并。构建机不需要安装 git；临时 Git 位于 `C:\Users\Administrator\AppData\Local\Temp\opencode\gh-merge-20261224\git-min\`。

## 5. 暂停状态（合并期间保持）
- `TianzunAutoRepairWatchdog`：**Disabled**；round 229 在 PhaseB 中断（未完成），完成边界 round 228；修复现场在 `analysis/9377/deity-part-r229-20261224`。
- 线上挂机保持停止：9237 无监听、无 `auto-awake-driver`。
- 合并后本地正式服务 PID 27204 运行中；MySQL 3306 PID 11156 运行中。

## 6. 上传 GitHub 的方案与准备产物（仅源码）
**结论：可行，建议通过 fork + 新分支 + Pull Request，不要直接覆盖上游 main；不能上传游戏资源/抓包/运行数据。** 当前环境没有 GitHub 认证凭据，未执行 push；已准备好可直接提交/PR 的源码补丁：

- `local-progress-20261224.patch`（约 5.0MB，`git format-patch` 单提交）
- `upload-manifest.json` / `upload-files.txt`：238 个文件清单（`217 .cs + 11 .proto + 8 .js + 1 .csproj + 1 .json 规则`），全部位于 `src/`
- 本地准备仓库：`C:\Users\Administrator\AppData\Local\Temp\opencode\gh-merge-20261224\upload-repo\`
  - `main` = 上游 main 42c2cca 内容快照（本地 commit 89bf4ad）
  - `local-progress-20261224` = 合并后本地源码进度提交（本地 commit 3898c0e）
- **已包含**：本地相对上游的 91 个修改 `.cs` + 126 个新增 `.cs` + 7 个修改 `.js` + 1 个新增 `.js` + 3+8 个 `.proto` + `WebGame.Server.csproj` + `Data/server-calendar-rules.json`
- **明确排除**：`src/WebGame.Server/config.ini`（本机路径/端口配置，不应覆盖上游模板）、14 个修改 + 11 个新增 `.md` 文档（可选后续单独提交）、其余资源型 `.json` 大文件、`captures-9377*`、`captures*`、`analysis/9377` 审计/证据、`analysis/baidu-121549018` 资源派生数据、`runtime`、`launcher`、`bin/obj`、数据库存档、日志、浏览器 profile、自动修复脚本 `tools` 新增文件。
- **为什么排除**：用户要求只上传源码、不上传游戏资源；且 `config.ini` 含本机绝对路径，上传会破坏上游模板。

### 推荐操作步骤
1. 在 GitHub fork `rtb4/TZCQ_H5_WebGame` 到自己账号（或确认你有该仓库写权限）。
2. 在可访问 GitHub 的网络/凭据环境下：
   ```powershell
   git clone https://github.com/<你的账号>/TZCQ_H5_WebGame.git
   cd TZCQ_H5_WebGame
   git checkout -b local-progress-20261224
   git am D:\Tianzun\analysis\9377\gh-merge-20261224\local-progress-20261224.patch
   git push -u origin local-progress-20261224
   ```
   然后在 GitHub 对 `rtb4:main` 开 Pull Request，说明包含本地修复进度 + 已合并 42c2cca 性能优化。
3. 或者不需要补丁：直接将 `upload-repo` 的本地分支推送：
   ```powershell
   cd C:\Users\Administrator\AppData\Local\Temp\opencode\gh-merge-20261224\upload-repo
   git remote add fork https://github.com/<你的账号>/TZCQ_H5_WebGame.git
   git push -u fork local-progress-20261224
   ```
   （`upload-repo` 内 `main` 仍为上游快照，仅推送 `local-progress-20261224` 分支）
4. 认证方式：GitHub Desktop/凭据管理器、SSH key，或 Personal Access Token（HTTPS 密码位置使用 PAT；**不要把 token 写在公开聊天/提交记录里**）。若你希望我代为 push，需要先在本机配置好可用的 Git 凭据（或提供有 `repo` 权限的临时 PAT，使用完立即撤销）。没有授权/凭据时我保持本地分支与补丁，不擅自上传。

## 7. 证据文件（`D:/Tianzun/analysis/9377/gh-merge-20261224/`）
- `MERGE-REPORT.md`（本文件）
- `merge-report.json`、`resolved-report.json`、`applied.json`、`compare.json`、`conflicts-digest.txt`、`resolved/`（7 个解决后文件）
- `build-merge-2.log`
- `local-progress-20261224.patch`、`upload-manifest.json`、`upload-files.txt`
- 备份：`D:/Tianzun/backup-before-gh-merge-20261224/`（`manifest.json` SHA256 清单）
