# 部署说明（DEPLOYMENT）

## 0. 分支与快照
- 仓库：`rtb4/TZCQ_H5_WebGame`
- 目标分支：`已修复的部分玩法`
- 起点提交：`42c2cca807690c31f9b827bd26bf2ecc6281d58d`（`main` 快照）
- 源码修复提交：`3490a1f`（合并 `local-20261222` 缺失源码并保留本地 r1~r228 修复；571 个源码文件）
- 数据资料提交：当前分支在 `3490a1f` 之后追加的“部署资料、数据库、抓包、日志、bin/obj、config.ini 与校验清单”提交
- 本资料快照生成时间：2026-12-24T04:08:02.152Z

## 1. 包含内容（本分支 = 源码 + 除游戏资源外的部署资料）
| 路径 | 内容 | 文件数 | 原始大小 |
| --- | --- | ---: | ---: |
| `src/` | 完整源码 + 本地 `config.ini` + `bin/obj` 构建产物 + 服务日志 | 1113 | 199.18 MB |
| `deploy-data/database/tzcq_local.sql` | MySQL 8.4 `tzcq_local` 逻辑导出（角色/账号/公共状态/表结构） | 1 | 0.34 MB |
| `deploy-data/captures/` | 抓包会话、索引（`captures-9377` / `live` / `compare` / `captures`，**不含 objects 游戏资源**） | 129 | 62.02 MB |
| `deploy-data/analysis/9377/decoded-config/` | 1460 解码配置表 (`ConfigRoot`) | 1640 | 193.74 MB |
| `deploy-data/analysis/9377/`（其余） | `client-snapshot.json`、状态/验证报告、`watchdog*` 日志、各轮日志文本、gh-merge 报告等 | 6318 | 109.85 MB |
| `deploy-data/analysis/baidu-121549018/` | 旧 baidu 抓包解码配置/脚本/客户端快照（备用对照） | 1613 | 172.76 MB |
| `deploy-data/analysis/local-account-purge-20261224/` | 本地账号清理基线与报告 | 5 | 0.68 MB |
| `deploy-data/config/config.ini` | 本机可用 `config.ini` 参考副本 | 1 | 0 MB |
| `deploy-data/project-status/` | 修复看板/部署历史/规则/启动脚本/工具 | 22 | 4.8 MB |
| 文档与校验 | 本说明、`deploy-data/README.md`、校验脚本/清单/JSON | - | - |

**bin/obj 分项**：Server bin 149.29 MB / Server obj 12.67 MB；Collector bin 2.44 MB / Collector obj 0.48 MB。  
**仓库工作树合计**：10913 文件，754.14 MB（不含 `.git`）。

## 2. 环境要求
- Windows 10/11 x64
- .NET 10 SDK（要重新编译时需要；仓库已带 Release `bin/obj` 可直接运行）
- MySQL 8.x：数据库 `tzcq_local`，`utf8mb4`，`InnoDB`（首次启动由服务自动创建表；需提前建空库）
- 可选：Node.js 18+（采集/分析脚本）、Microsoft Edge WebView2 Runtime（采集器）
- 固定版本 1460 H5 客户端/采集数据（当前源码按 1460 配置/协议对齐；客户端版本不同需重新抓包对齐）

## 3. 快速部署步骤
### 3.1 准备数据库
```sql
CREATE DATABASE IF NOT EXISTS tzcq_local CHARACTER SET utf8mb4 COLLATE utf8mb4_general_ci;
```
- 需要复现本机状态（含 3 个角色、4 个本地账号、公共状态/表结构）时导入 SQL：
```powershell
cd <仓库根>
& 'D:\Tianzun\runtime\mysql-8.4.3-winx64\bin\mysql.exe' -uroot -p123456 -h127.0.0.1 -P3306 --default-character-set=utf8mb4 tzcq_local < deploy-data\database\tzcq_local.sql
```
- 只需空库也可以：启动后自动建表，自行通过客户端/登录流程建号。SQL 中的本地测试账号密码哈希原样保留，未知密码时请重新建号或使用空库。

### 3.2 配置路径
运行时读取的是**可执行文件目录**下的 `config.ini`；本仓库同时包含：
- `src/WebGame.Server/config.ini`
- `src/WebGame.Server/bin/Release/net10.0-windows/config.ini`（当前为实际运行配置）

当前配置使用 `D:\Tianzun\...` 绝对路径。部署到其他目录时，**两份 `config.ini` 都要同步修改**：
```ini
[Resources]
CaptureRoot=<仓库根>\deploy-data\captures\captures-9377
ConfigRoot=<仓库根>\deploy-data\analysis\9377\decoded-config
ClientSnapshotPath=<仓库根>\deploy-data\analysis\9377\client-snapshot.json
; ResourceIndexPath 当前环境未提供 resource-download-index.jsonl，可留空或按 Import-Captures 生成
; AutoDownloadMissing=1 时允许从官方 CDN 补下载缺失资源
[Server]
Port=18080
[DBSetting]
Database=tzcq_local
DBIP=127.0.0.1
DBPT=3306
User=root
Pwd=123456
```
> 如果直接放在 `D:\Tianzun` 并保持现有目录结构，可少改路径；但建议按实际解压目录调整。

### 3.3 游戏静态资源（objects）说明
按“只上传非游戏资源”的要求，`captures*/objects/**` 未包含在仓库中。部署时三选一：
1. 将你自己的 `objects`（同版本 1460 客户端静态资源缓存，包含 png/jpg/js/cfg 等）放到 `CaptureRoot\objects`；
2. 保持 `AutoDownloadMissing=1` 并允许访问 `ResourceBaseUrl`，由服务端启动时按资源表/索引补下载；
3. 使用仓库采集器 `WebGame.Collector` 登录客户端重新采集，再执行 `Import-Captures.cmd` 生成/对齐配置与资源索引。

缺少 objects 时服务端/API/数据库仍可启动，但客户端地图图集、图标、部分脚本会缺失或显示异常。

### 3.4 启动与验证
```powershell
# 方式 A：直接运行已构建版本（建议设置自动启动环境变量）
$env:WEBGAME_AUTOSTART='1'
Start-Process 'src\WebGame.Server\bin\Release\net10.0-windows\WebGame.Server.exe' -WorkingDirectory (Resolve-Path 'src\WebGame.Server\bin\Release\net10.0-windows')
```
- 也可运行根目录 `Start-Server.cmd` / `deploy-data\project-status\一键启动工具.exe`；GUI 若未设置 `WEBGAME_AUTOSTART=1`，需在窗口点击“启动服务”。
- 启动成功日志：`服务已启动：http://127.0.0.1:18080`（或你修改的端口）。
- 冒烟：`Invoke-WebRequest http://127.0.0.1:18080/` 应返回 200；`/api/**` 路由应可访问（本机快照验证 37/37 HTTP 200）。
- 重新编译：`dotnet build src\WebGame.Server\WebGame.Server.csproj -c Release`（需要 NuGet 还原；源码中已包含新增协议生成文件）。

## 4. 抓包/版本对齐判断
- **同一 1460 快照**：使用本包 `deploy-data/analysis/9377/decoded-config`、`client-snapshot.json`、`captures` 对应数据并配置路径后，不需要重新做人工抓包修复；只是部署对齐（路径/端口/数据库/缺失 objects）。
- **客户端/配置版本不同**：必须用采集器重新抓包，执行 `Import-Captures.cmd`，并对照 `analysis/9377` 报告重新对齐配置 ID、协议字段/消息号和业务逻辑；仅换客户端而不对齐会出现配置缺失、协议拒绝或玩法数据不一致。
- 本次上传的 `captures` 为抓包会话/索引/对比记录；原始游戏静态资源（objects）按约定排除。

## 5. 排除项（未上传，避免仓库超限/敏感/游戏资源）
- 游戏资源：`captures-9377/objects`（约 580.6 MB）、`captures-9377-live/objects`（145.4 MB）、`captures-9377-compare/objects`（78.4 MB）、`captures/objects`（101.8 MB）——合计约 906 MB（png/jpg/js/cfg/mp3 等客户端素材）。
- 本机运行环境：`runtime/`（约 7.47 GB，含 MySQL 可执行/数据/binlog 与 Edge profile）；数据库改由 `deploy-data/database/tzcq_local.sql` 提供。
- 浏览器临时目录：`browser-profile-9377/`（约 188 MB）。
- 历史备份：`backup-before-gh-merge-20261224/`、`backup-before-local-branch-merge-20261224/`、`backup-1402-20261218/`、`gh-upload-repo/` 内构建中间快照。
- 历史轮次测试证据目录中未进入部署包的大体积截图/临时 profile/备份文件（`analysis/9377` 各轮子目录）；本包保留了所有解码配置、根级报告/验证 JSON、watchdog 日志、各轮 `.log/.txt` 日志文本、gh-merge 报告以及账号/数据库基线。
- 由于不含客户端游戏资源，界面素材完整性须按 3.3 处理；如需“连历史测试截图一起打包”可另行单独传输。

## 6. 校验清单与校验方法
- `deploy-data/SHA256SUMS.txt`：仓库工作树全部文件（除 `.git` 与校验文件自身）的 SHA256，共约 10913 条。
- `deploy-data/verification-manifest.json`：分类统计、排除规则、关键校验值与开发机验证结果。
- `deploy-data/VERIFICATION-CHECKLIST.md`：人工验收步骤。
- 一键校验（PowerShell）：
```powershell
powershell -ExecutionPolicy Bypass -File .\deploy-data\verify-checksums.ps1
```
预期输出末尾：`CHECKSUM_RESULT ok=<总数> bad=0 total=<总数>`。
- 开发机快照验证结果：Release 构建 0 错误/13 警告；正式服务 PID 25516、`127.0.0.1:18080` HTTP 200、`/api` 37/37 HTTP 200、启动后日志 0 异常；`roleinfo` 3 行（StateJson 总长 208010 字节）、`localaccount` 4 行；无 9420/9510/9237 监听；watchdog Disabled。
