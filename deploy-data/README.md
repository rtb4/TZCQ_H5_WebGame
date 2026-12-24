# deploy-data 说明

本目录为除游戏资源外的部署资料快照（对应分支 `已修复的部分玩法`）。

- `database/tzcq_local.sql`：当前 MySQL 逻辑导出（含表结构、账号、角色、公共状态）。
- `config/config.ini`：开发机 config.ini 参考副本（与 `src/WebGame.Server/config.ini` 一致）。
- `captures/`：`captures-9377`、`captures-9377-live`、`captures-9377-compare`、`captures` 的抓包会话/索引/对比文件；**已排除全部 `objects/` 游戏资源**。
- `analysis/9377/`：`decoded-config`（1460 解码配置，`ConfigRoot`）、`client-snapshot.json`、验证报告/状态文件、watchdog 日志、各轮日志文本、gh-merge 报告。
- `analysis/baidu-121549018/`：旧抓包配置/客户端快照/分析脚本（备用对照）。
- `analysis/local-account-purge-20261224/`：本地账号清理基线与报告。
- `project-status/`：修复/部署文档、启动脚本、工具副本。
- `SHA256SUMS.txt` / `verify-checksums.ps1` / `verification-manifest.json` / `VERIFICATION-CHECKLIST.md`：校验材料。

完整部署步骤见仓库根目录 `DEPLOYMENT.md`。
