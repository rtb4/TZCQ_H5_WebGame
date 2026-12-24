# 部署验收清单（VERIFICATION-CHECKLIST）

## A. 文件完整性
- [ ] 执行 `powershell -ExecutionPolicy Bypass -File .\deploy-data\verify-checksums.ps1`，结果 `bad=0`。
- [ ] 核对 `deploy-data/verification-manifest.json` 中文件分类与工作树大小（约 754.14 MB / 10913 文件）。
- [ ] 确认未把 `captures*/objects/**` 当作游戏资源上传；部署时按 `DEPLOYMENT.md` 3.3 补齐。

## B. 环境与数据库
- [ ] Windows x64、.NET 10 SDK（如需重建）、MySQL 8.x 已运行，`tzcq_local` 使用 `utf8mb4` + `InnoDB`。
- [ ] 导入 `deploy-data/database/tzcq_local.sql` 后核对：`roleinfo` 3 行（Id 1/3/5，StateJson 总长 208010）、`localaccount` 4 行；或使用空库自行建号。
- [ ] 核对 `publicstatecommitinfo` 与 `publicstatesnapshot` 一致性（如只建空库则首次启动自动生成）。

## C. 配置与资源路径
- [ ] 已同步修改 `src/WebGame.Server/config.ini` 与 `src/WebGame.Server/bin/Release/net10.0-windows/config.ini`。
- [ ] `ConfigRoot` 指向 `deploy-data/analysis/9377/decoded-config`（或本机复制后的实际路径）。
- [ ] `ClientSnapshotPath` 指向 `deploy-data/analysis/9377/client-snapshot.json`。
- [ ] `CaptureRoot` 指向 `deploy-data/captures/captures-9377`（或自备 `objects` 的路径）。
- [ ] 已知悉 `ResourceIndexPath` 在本快照中未提供可选项，或已用 `Import-Captures.cmd` 生成。
- [ ] 数据库账号/密码/端口与目标环境一致。

## D. 启动与接口
- [ ] 以 `WEBGAME_AUTOSTART=1` 或 GUI 启动服务，日志出现 `服务已启动：http://127.0.0.1:18080`。
- [ ] `http://127.0.0.1:18080/` 返回 HTTP 200。
- [ ] `/api/**` 路由可访问（参考：37/37 HTTP 200），无启动异常/协议重复注册。
- [ ] 无 9420/9510/9237 等测试端口残留监听；不需要夜间测试时 watchdog 处于禁用。

## E. 构建与版本对齐
- [ ] 修改源码后执行 `dotnet build src\WebGame.Server\WebGame.Server.csproj -c Release` 成功（基线：0 错误/13 警告）。
- [ ] 使用与 1460 快照一致的客户端/配置时，无需重新抓包修复；若客户端版本不同，按 `DEPLOYMENT.md` 第 4 节重新采集 + `Import-Captures.cmd` + 协议/配置对齐。
- [ ] 已知悉本包不含客户端游戏静态资源（objects），界面资源需从 CDN 补下载或另行提供；缺失时服务端 API/数据库仍可验证。

## F. 安全提醒
- [ ] `config.ini` 与数据库包含本地测试凭据/账号哈希，请勿直接暴露到公网；上线前更换数据库密码与测试账号。
- [ ] 历史日志/状态文件中包含本机路径与调试信息，仅用于部署复现与排错。
