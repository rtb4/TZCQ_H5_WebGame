## TZ传奇开源公约

> **本项目仅供学习交流，服务框架技术开发与研究。任何人不得擅自修改公开架设运营，由此产生的任何法律责任后果自负。**
>
> **本项目可自由复刻分支，可向主分支提交修改更新，并统一合并后发布。**

---

# WebGame · TZ传奇 H5 页游本地服务端

> 基于固定版本 H5 页游客户端的真实流量，重建 WebSocket / Protobuf 协议并在本地运行的 .NET 单服实现，配套资源采集器、配置解包脚本与 50 个玩法模块。

![.NET](https://img.shields.io/badge/.NET-10.0-512BD4)
![Platform](https://img.shields.io/badge/Platform-Windows%20x64-0078D4)
![MySQL](https://img.shields.io/badge/MySQL-8.x-4479A1)
![Protocol](https://img.shields.io/badge/Protocol-Protobuf%20%2B%20Binary-4B8BBE)
![Status](https://img.shields.io/badge/Status-Development-orange)

> [!WARNING]
> 本项目仅用于网络协议分析、服务端架构与游戏系统设计的学习研究，不得用于商业运营、私自牟利或侵犯第三方权益。

## 目录

- [项目简介](#项目简介)
- [免责声明](#免责声明)
- [快速开始](#快速开始)
- [项目状态](#项目状态)
- [技术框架](#技术框架)
- [整体架构](#整体架构)
- [项目结构](#项目结构)
  - [根目录](#根目录)
  - [框架组件](#框架组件)
  - [Game 玩法模块](#game-玩法模块)
  - [子模块与特色分支](#子模块与特色分支)
- [已实现内容](#已实现内容)
- [协议实现进度](#协议实现进度)
- [缺少的功能](#缺少的功能)
- [配置说明](#配置说明)
- [开发指南](#开发指南)
- [已知限制](#已知限制)
- [文档索引](#文档索引)
- [参与贡献](#参与贡献)
- [许可证](#许可证)

## 项目简介

本仓库包含两个可独立编译的 .NET 10 项目：

| 项目 | 作用 |
| --- | --- |
| `WebGame.Server` | 本地单服：HTTP 登录页、一次性票据、静态资源服务、WebSocket 游戏服、账号角色存档、地图战斗与 50 个玩法模块 |
| `WebGame.Collector` | 基于 WebView2 的桌面采集器：记录游戏页面 HTTP / WebSocket 流量，按内容哈希保存资源正文，支持清单统计与批量补下载 |

服务端以固定版本客户端主包和真实登录会话为协议依据，不修改原始客户端主包，只通过独立的前端适配脚本补齐本地入口、渠道 SDK、界面桥接和少数客户端显示修正。当前协议样本来自固定版本的《TZ传奇》H5 客户端，仓库不附带客户端本体与游戏素材。

当前源码已覆盖登录建角、初始化、地图移动、怪物战斗、背包装备、技能效果、任务活动、国战、挂机、飞剑、星盘、龙副本等大量系统，但仍不是完整还原原服的全部玩法。协议实现进度与明确缺口见下文。

### 项目亮点

- 自定义二进制协议完整编解码：盐值握手、CRC16、`0xCCEE` 包头、局部 XOR、WebSocket 分片与客户端序号校验。
- 258 条显式入站路由：Protobuf 使用真实生成类型与强类型处理器，固定布局消息保留独立二进制读写。
- 50 个玩法模块：账号、角色、地图、战斗、怪物、背包、装备、技能、任务、聊天、邮件、活动、国战、挂机等。
- 全量地图目录：1418 个场景、2152 个副本、2154 个关联组合、360 张共享网格；另有 3147 条任务、7170 个技能、7478 个效果配置。
- 存档与并发：`RoleInfo.StateJson` 角色聚合、独立公共实体、候选快照提交、账号门 / 场景门 / 保存门。
- 资源闭环：WebView2 采集器、按哈希对象库、资源表、缺失补下载、同源校验与原子提交。

## 免责声明

> [!WARNING]
> - 本项目不包含游戏客户端、游戏素材、账号、区服数据或任何在线服务，不提供私自运营能力与充值支付通道。
> - 游戏名称、客户端代码、美术资源、配置数据及相关商标归原权利人所有；本仓库不授予任何与游戏资产相关的权利。
> - 请仅在你合法获取并有权分析的客户端与数据上使用本项目，不要公开传播无权分发的游戏资源。
> - 如权利人认为本项目侵犯其权益，请提交 Issue，项目将及时删除相关内容。
> - 使用本项目产生的一切后果由使用者自行承担。

## 快速开始

> [!TIP]
> 首次运行顺序：准备数据库 → 用采集器采集一次游戏 → 运行 `Import-Captures.cmd` 生成配置和资源清单 → 启动服务端。仓库不附带解包配置、素材或账号数据。

### 环境要求

- Windows 10/11 x64。
- .NET 10 SDK（项目目标框架为 `net10.0-windows`）。
- Node.js 18+（一键导入脚本与 `analysis` 提取脚本使用；脚本会自动查找 PATH、常见安装目录和 Trae SDK）。
- MySQL 8.x，字符集 `utf8mb4`，数据表必须使用 `InnoDB` 引擎。
- Microsoft Edge WebView2 Runtime（仅采集器需要）。
- 首次还原依赖需要访问 NuGet。

### 1. 准备数据库

由你手动创建空数据库，程序不会自动建库：

```sql
CREATE DATABASE tzcq_local CHARACTER SET utf8mb4 COLLATE utf8mb4_general_ci;
```

MySQL 的存储引擎属于**表**，不属于数据库。项目建表时会显式使用 `ENGINE=InnoDB`，并在启动时通过 `information_schema` 校验；如果表不是 InnoDB，会直接报错“数据表 xxx 必须使用 InnoDB 引擎”。

建议先确认服务器默认引擎：

```sql
SHOW VARIABLES LIKE 'default_storage_engine';
-- 结果必须是 InnoDB
```

如果默认引擎不是 InnoDB，可在 `my.ini` 中设置并重启 MySQL：

```ini
[mysqld]
default-storage-engine=INNODB
```

已有表如果被改成 MyISAM，可以逐个转换：

```sql
ALTER TABLE `表名` ENGINE=InnoDB;
```

字符集也必须为 `utf8mb4`，否则部分中文和 emoji 会写入失败。

### 2. 修改配置

编辑 `src/WebGame.Server/config.ini`：

```ini
[Server]
ListenIP=127.0.0.1
Port=18080
ServerId=1
ServerName=Local Server
OpenTime=2026-11-24T00:00:00+08:00

[Resources]
ResourceBaseUrl=https://res.tzcq.longget.com
ResourceReferer=https://logpay.tzcq.longget.com/
AutoDownloadMissing=0
CaptureRoot=D:\YourPath\webGame\captures
ConfigRoot=D:\YourPath\webGame\analysis\baidu-121549018\decoded-config
ResourceIndexPath=D:\YourPath\webGame\analysis\baidu-121549018\resource-download-index.jsonl

[GameSetting]
SaveIntervalSeconds=60
FirstMapId=7003
FirstInstanceId=50003

[DBSetting]
Database=tzcq_local
DBIP=127.0.0.1
DBPT=3306
User=root
Pwd=你的数据库密码
```

要点：

- `OpenTime` 必须是带 `+08:00` 的固定上海时区时间，用于攻城、行会与赛季日历。
- 首次编译会把 `config.ini` 复制到输出目录；之后程序读取可执行文件旁的配置，源码模板不会覆盖已有运行配置。
- `Import-Captures.cmd` 会自动写入本机绝对路径。
- `Import-Captures.cmd` 还会从采集到的 `cache-index.jsonl` 识别资源站域名，自动更新 `ResourceBaseUrl`；识别失败时保留当前值。
- `AutoDownloadMissing=1` 时服务端会向 `ResourceBaseUrl` 补下载缺失静态文件；除非你确认有权使用这些资源，否则保持 0。
- `ResourceReferer` 是资源站要求的来源地址；官方更换 CDN 时可手动调整。
- 自动识别只更新站点根地址；如果官方同时修改 `/h32/` 路径前缀，需要同步调整静态资源的路径校验。

### 3. 使用采集器准备资源

> [!WARNING]
> 只在你有权访问和测试的环境中使用采集器；不要使用他人账号，不要把 `captures/`、账号票据或游戏素材公开。

```powershell
.\Start-Collector.cmd
```

> [!TIP]
> 采集器默认不记录 Network / WebSocket。只有需要做协议分析或更新刷怪数据时才在登录前勾选；日常资源采集保持关闭即可。

在采集器窗口中正常登录游戏，至少完成一次“进入场景、打开背包/任务面板”的简单游玩，让客户端加载主包、配置和首批静态资源。结束时应正常关闭窗口，等待保存完成。

工具栏说明：

- Network / WebSocket 详细日志默认关闭，避免长时间采集把 `network.jsonl`、`websocket.jsonl` 写到数 GB；关闭只影响这两个文件，资源对象和 `resources.jsonl` 仍照常采集。
- 只有需要协议分析或更新刷怪数据时才在登录前勾选“记录 Network / WebSocket”；采集完成后可以取消勾选。
- “统计清单”可以手动生成资源清单；`Import-Captures.cmd` 也会调用采集器的无界面模式自动生成，通常不需要手动点击。
- 如果自动生成失败，再回到采集器点击“统计清单”，等待“资源清单统计完成”。

采集输出位于 `captures/`，包括：

- `objects/`：按 SHA256 保存的资源正文。
- `session-*/`：单次采集会话。
- `cache-index.jsonl`：共享静态 URL 到对象文件的映射。

| 文件 | 用途 |
| --- | --- |
| `session.json` | 起止时间、统计、错误数量、丢失记录与结束状态 |
| `resources.jsonl` | 请求与响应元数据、保存状态、对象路径、哈希与正文长度 |
| `network.jsonl` | HTTP 网络事件、请求头、响应头与可取得的请求正文 |
| `websocket.jsonl` | WebSocket 握手、连接信息与收发帧 |
| `pages.jsonl` | 主页面与子框架导航地址 |
| `markers.jsonl` | 用户操作标记、暂停恢复及协议记录开关时间 |
| `errors.jsonl` | 网络、正文获取、子目标监听与浏览器操作异常 |

采集器支持按清单批量补下载、文件级续传、本地优先返回缓存资源。详细规则见 [采集报告](analysis/baidu-121549018/capture-report-20261122.md) 与 [平台入口分析](analysis/baidu-121549018/README.md)。

### 4. 一键导入配置与资源

关闭采集器后，在项目根目录运行：

```powershell
.\Import-Captures.cmd
```

脚本会依次：

1. 检查 Node.js 18+、.NET 10 SDK、PowerShell 与 `captures/session-*`。
2. 运行 `build-client-snapshot.mjs`，自动识别采集到的客户端版本，校验资源对象并生成 `analysis/baidu-121549018/client-snapshot.json`；协议差异只写入诊断报告，不阻断导入。
3. 调用采集器无界面模式，生成 `analysis/baidu-121549018/resource-download-index.jsonl`。
4. 运行 `extract-configs.mjs`，生成 `analysis/baidu-121549018/decoded-config/`。
5. 从 `cache-index.jsonl` 识别采集使用的资源站，更新 `ResourceBaseUrl`；识别失败时保留当前值。
6. 备份并更新 `src/WebGame.Server/config.ini` 的 `[Resources]`：
   - `AutoDownloadMissing=0`
   - `CaptureRoot=<项目>\captures`
   - `ConfigRoot=<项目>\analysis\baidu-121549018\decoded-config`
   - `ResourceIndexPath=<项目>\analysis\baidu-121549018\resource-download-index.jsonl`
   - `ClientSnapshotPath=<项目>\analysis\baidu-121549018\client-snapshot.json`
7. 校验关键输出是否存在。

成功后输出 `导入完成`，并在脚本窗口给出简要报告：资源校验与配置解包成功用绿色显示；配置引用未恢复、协议差异、无法分析、回退旧版资源或清单等问题用红色提示，并给出下一步建议。失败时红色报告会说明停止阶段及修复建议。首次导入会生成约 200 MB 的解包配置与资源清单，可能需要几分钟；这两个生成物已被 `.gitignore` 排除。

绿色表示对应导入检查通过，不代表服务端已适配该版本，也不代表已通过实机进游戏验收。主包结构或配置编码变化仍可能需要调整解包脚本。

> [!NOTE]
> 脚本会先执行 `dotnet build` 编译采集器。看到 `[2/4] 编译完成，开始生成资源清单...` 后，清单生成阶段可能持续几分钟且没有控制台输出，这是正常现象；详细日志在 `analysis/baidu-121549018/manifest-generation.log`。请不要关闭窗口。

常见失败原因：

- **没有采集会话**：先运行 `Start-Collector.cmd`，登录并进入首个场景。
- **缺少客户端对象**：登录或首图加载未完成，或当前版本资源对象没有完整采集；重新采集并等待首个地图加载完成。
- **导入完成但游戏异常**：协议差异不会阻止资源与配置解包；查看脚本末尾的红色诊断和 `analysis/baidu-121549018/protocol-diff.log`，再按实际登录/玩法问题完善服务端。
- **资源清单生成失败**：打开采集器点击“统计清单”，等待完成后重新运行脚本。

> [!NOTE]
> 如需根据新采集会话更新刷怪数据，运行 `.\Update-MonsterSpawns.cmd`。它会汇总所有会话、保留当前文件中未被覆盖的条目，并在写入前备份 `.bak`；运行前需在采集器中开启 Network / WebSocket。

### 5. 编译并启动服务端

```powershell
.\Start-Server.cmd
```

脚本会在 Release 配置下还原依赖、编译并启动管理窗口。也可以使用 Visual Studio 或 Rider 打开根目录的 `WebGame.slnx`，选择 `WebGame.Server` 编译运行。

在管理窗口内依次操作：

1. 停服状态下点击“重新生成资源表”，等待完成。
2. 点击“启动服务”。
3. 点击“打开游戏”，或访问 `http://127.0.0.1:18080`。
4. 在本地登录页注册账号，创建角色并进入游戏。

新增采集资源后，需要重新运行 `Import-Captures.cmd`，并在停服状态下重新生成资源表。

### 6. 数据准备说明

以下内容不应直接提交到公开仓库：

- `captures/`：采集资源正文，体积大且包含无权分发的游戏素材，已由 `.gitignore` 排除。
- `browser-profile/`：采集浏览器登录资料，已由 `.gitignore` 排除。
- `analysis/` 中的解包配置与统计结果：来源于游戏客户端，建议只保留脚本与说明，配置数据不要随仓库发布；如确需发布，请先评估版权与分发范围。

没有资源库和解包配置时，服务端无法独立提供完整客户端页面。`Import-Captures.cmd` 会使用你本机采集到的数据生成这些内容，仓库本身不附带游戏配置与素材。

## 项目状态

> [!NOTE]
> - 服务端与采集器均为**源码级实现**，开发过程中的静态审查不代表已通过编译、实机登录或完整玩法验收。
> - 当前采集版本记录在 `client-snapshot.json`。协议基准与 `protocol-diff.log` 仅用于诊断，不作为导入门槛；协议变化后的服务端适配和实机验收需另行处理。
> - 主通信依据为 `captures/session-20261122-192801-dc137c20`。
> - 更换客户端版本、资源版本或渠道入口后，协议字段、初始化顺序和资源路径都可能失效。
> - 仓库不包含 `captures/` 与 `browser-profile/`（已由 `.gitignore` 排除）。运行所需的客户端资源、解包配置需要自行采集与解包。

## 技术框架

| 层次 | 技术选型 |
| --- | --- |
| 运行时 | .NET 10（`net10.0-windows`）、Windows x64 |
| 宿主 | WinForms 单进程，管理窗口与服务生命周期同进程 |
| HTTP / WebSocket | ASP.NET Core Kestrel、`System.Net.WebSockets` |
| 协议 | Protobuf（Google.Protobuf 3.21.9、Grpc.Tools 2.50.0）加自定义二进制编解码 |
| 数据库 | MySQL 8.x、MySql.Data 8.2.0、自研实体映射与连接池 |
| JSON | Newtonsoft.Json 13.0.3 |
| 客户端入口 | 原生 `WebRoot` 页面、本地 SDK 适配、多个独立 `*-adapter.js` |
| 采集器 | WinForms、Microsoft Edge WebView2 1.0.4370.26、Chrome DevTools Protocol |
| 辅助脚本 | PowerShell、Node.js `.mjs`（配置解包、覆盖报告、资源清单生成） |

### 整体架构

```mermaid
flowchart TB
    subgraph C["浏览器客户端"]
        C1["本地登录页 / WebRoot"]
        C2["固定版本游戏主包 + adapter"]
    end

    subgraph S["WebGame.Server · .NET 10 / WinForms 单进程"]
        S1["WebServiceEngine<br/>HTTP 登录 / 票据 / 静态资源"]
        S2["NetworkEngine<br/>WebSocket 握手 / CRC / 包编解码"]
        S3["PacketHandlerHelper<br/>258 条显式路由 / 三阶段"]
        S4["Game 玩法模块 × 50"]
        S5["RoleCache + GameRepository<br/>候选提交 / 聚合存档"]
        S6["StaticResourceHelper<br/>资源表 / 缺失补下载"]
    end

    subgraph D["持久化与资源"]
        D1[("MySQL")]
        D2["captures/objects<br/>SHA256 对象库"]
    end

    C1 --> S1
    C2 <--> S2
    S1 --> S5
    S2 --> S3 --> S4 --> S5 --> D1
    S1 --> S6 --> D2
```

<details>
<summary>展开：握手与请求分发时序</summary>

```mermaid
sequenceDiagram
    autonumber
    participant C as 客户端
    participant N as NetworkEngine
    participant P as PacketHandlerHelper
    participant G as Game 模块

    C->>N: uint32 客户端盐
    N->>C: uint32 服务端盐
    C->>N: uint16 CRC 校验
    C->>N: 0xCCEE + 长度 + CRC + 系统号 + 消息号 + 正文
    N->>P: 按 (系统号, 消息号) 查表
    P->>G: 强类型 Protobuf / 固定二进制
    G->>N: 显式字段写入或 Protobuf 响应
    N->>C: 业务响应
```

</details>

### 核心设计

- **协议分层**：入站 Protobuf 使用真实生成类型的 `Parser` 绑定强类型处理器；固定布局消息使用独立二进制读写；发包使用显式字段写入器。未知路由只记录一次诊断，不伪造空成功包。
- **三阶段路由**：`Authentication` 只允许账号认证；`Authenticated` 允许角色列表、建角、选角与心跳；`InGame` 才进入玩法，并统一校验账号归属、角色就绪和存档冻结。
- **双时钟推进**：玩家由会话时钟推进，怪物由场景共享 100ms 时钟推进；不启动全服扫描循环，无人场景释放调度。
- **候选提交**：奖励、扣费、随机结果、领取事实先在独立候选中完成并深复制，数据库保存成功后才发布缓存与网络通知。
- **存档聚合**：角色私有玩法统一保存在 `RoleInfo.StateJson`，与基础字段同一条参数化 UPDATE 写入；公共数据使用独立 Model 与关联子实体，不使用本地文件或长 JSON 存档。
- **资源流水线**：采集器保存对象正文与共享索引；服务端生成 `Data/resource-table.json` 后按 URL 提供静态资源；缺失静态文件可按固定官方资源站补齐，并校验来源、长度与哈希。

## 项目结构

> [!NOTE]
> `Game/` 下每个玩法模块独立目录，统一使用 `*Handler`（协议入口）、`*Helper`（规则计算）、`*Cache`（只读配置与运行时缓存）命名；角色事实统一进入 `RoleInfo.StateJson`。

### 根目录

```text
webGame/
├─ src/
│  ├─ WebGame.Server/                本地服务端
│  └─ WebGame.Collector/             资源采集器
├─ analysis/                         采集分析、配置解包、协议清单、生成脚本
├─ captures/                         采集输出（未入库）
├─ browser-profile/                  采集器浏览器资料（未入库）
├─ tools/                            资源站识别、覆盖导出与 config.ini [Resources] 更新脚本
├─ Import-Captures.cmd               一键导入配置与资源并修正资源路径
├─ Test-Import-Captures.cmd          隔离测试导入，所有结果输出到 test/
├─ Update-MonsterSpawns.cmd          汇总所有采集会话并增量更新刷怪数据
├─ Start-Server.cmd                  编译并启动服务端
├─ Start-Collector.cmd               编译并启动采集器
├─ WebGame.slnx                      解决方案
└─ README.md
```

<details>
<summary>展开：服务端完整目录树</summary>

```text
src/WebGame.Server/
├─ Program.cs                          应用入口
├─ Form1.cs                            单进程管理窗口
├─ FormRoleTools.cs                    在线角色发物与通知工具
├─ UIMessage.cs                        UI 非阻塞消息与文件日志
├─ ServerEngine.cs                     资源、数据库、网络与保存生命周期
├─ config.ini                          运行配置模板
├─ Network/
│  ├─ NetworkEngine.cs                 WebSocket 会话与游戏包分发核心
│  ├─ GamePacket.cs                    应用层业务消息模型
│  ├─ PacketHelper.cs                  Protobuf/二进制显式字段读写
│  ├─ PacketHandlerHelper.cs           显式路由注册与阶段校验
│  ├─ ClientSession.cs                 真人/机器人连接身份与顺序执行
│  └─ CombatCapabilityHelper.cs        可执行战斗技能范围
├─ Models/
│  ├─ RoleInfo.cs                      角色主档 + StateJson
│  ├─ RoleGameState.cs                 玩法状态聚合根
│  ├─ Account.cs                       本地账号
│  ├─ ListSafe.cs                      并发安全列表
│  ├─ PublicStateInfo.cs               公共玩法实体根
│  ├─ SceneInfo.cs                     只读地图/区域配置
│  ├─ OfflineHangupInfo.cs             离线机器人池
│  ├─ RechargeInfo.cs                  真充/累充状态
│  └─ RoleCreationException.cs         建角结果码
├─ Mysql/
│  ├─ GameRepository.cs                账号/角色仓储与保存
│  ├─ MysqlHelper.cs                   实体建表/保存/查询
│  ├─ MySqlConnectionPool.cs           受限并发连接池
│  ├─ PublicStateRepository.cs         公共实体表
│  ├─ PublicStateStore.cs              公共实体图提交
│  └─ OfflineHangupRepository.cs       离线池参数化存取
├─ WebService/
│  ├─ WebServiceEngine.cs              登录页/票据/静态资源 HTTP 服务
│  ├─ LoginTicketHelper.cs             一次性短期票据
│  ├─ StaticResourceHelper.cs          资源表与静态文件
│  ├─ StaticResourceHelper.Download.cs 缺失资源补下载
│  └─ StaticResourceHelper.Persistence.cs 资源表持久化
├─ Config/
│  ├─ Config.cs                        INI 读取
│  └─ ServerSettings.cs                强类型配置与校验
├─ Logger/
│  └─ Logger.cs                        队列化按日落盘
├─ Tools/
│  └─ FastRandom.cs                    xoshiro256** 随机
├─ WebRoot/                            本地客户端入口与 adapter
├─ Data/
│  ├─ GameConfig.cs                    配置加载
│  ├─ GameConfig.Maps.cs               地图/场景索引
│  ├─ GameConfig.Monsters.cs           怪物索引
│  ├─ Protocol/                        协议说明、.proto 与 Generated
│  ├─ local-*.json                     本地规则
│  ├─ monster-spawns.json              刷怪快照
│  └─ manual-acceptance.md             手工验收清单
└─ Game/                               50 个玩法模块
```

</details>

### 框架组件

> 除特别标注 `WebGame.Collector/` 的组件外，服务端路径均相对 `src/WebGame.Server/`；`analysis/`、`tools/`、`Start-*.cmd` 相对仓库根目录。

| 组件 | 一句话简介 | 模块特色 |
| --- | --- | --- |
| `Program.cs` | 应用入口，初始化配置、日志、WinForms 与服务组件。 | 单进程启动、异常兜底与退出清理。 |
| `Form1.cs` | 单进程管理窗口，承载启停、保存、资源表、打开游戏和收发诊断。 | 运维面板与实时日志可视化。 |
| `FormRoleTools.cs` | 选择在线角色进行发物和通知。 | 操作仍经过正常业务事务，不直接改库。 |
| `UIMessage.cs` | UI 非阻塞消息投递与文件日志入口。 | 日志独立于窗体，避免 UI 阻塞。 |
| `ServerEngine.cs` | 管理资源、数据库、网络与保存生命周期。 | 启停有序、周期保存、停服最终保存。 |
| `Network/NetworkEngine.cs` | WebSocket 会话与游戏包分发核心。 | 握手 / CRC / 包头 / 分片 / 序号 / 三阶段。 |
| `Network/GamePacket.cs` | 应用层业务消息模型。 | 系统号、消息号、正文与单调接收时间。 |
| `Network/PacketHelper.cs` | Protobuf 与固定二进制的显式字段读写。 | 边界检查、异常包拒绝、显式字段顺序。 |
| `Network/PacketHandlerHelper.cs` | 显式路由注册与阶段校验。 | 258 条路由、强类型 Parser、未知路由诊断。 |
| `Network/ClientSession.cs` | 真人连接或离线机器人的身份与顺序执行状态。 | 账号归属、发送队列、重登清理。 |
| `Network/CombatCapabilityHelper.cs` | 暴露本地可执行的战斗技能范围。 | 与服务端攻击入口共用，不授予技能。 |
| `Models/RoleInfo.cs` | 角色主档，基础字段加 `StateJson` 聚合。 | `[IgnoreFieldMysql]` 运行时字段、深复制候选。 |
| `Models/RoleGameState.cs` | 各玩法子状态的聚合根。 | 统一序列化、未知来源读档拒绝。 |
| `Models/ListSafe.cs` | 并发安全列表。 | 增删同步、容量上限、序列化友好。 |
| `Models/Account.cs` | 本地账号实体。 | 认证秘密不进入会话返回对象。 |
| `Models/SceneInfo.cs` | 只读地图与区域配置。 | 共享网格只读、最低位通行标记。 |
| `Models/PublicStateInfo.cs` | 公共玩法实体图根。 | `SaveEntity` 自动生成多级关联表、提交读回确认。 |
| `Models/OfflineHangupInfo.cs` | 离线机器人池的账号级事实。 | 收益与经济仍归角色 JSON。 |
| `Models/RechargeInfo.cs` | 真充额度与普通累充卡。 | 日累计、业务日归一、分类对齐客户端。 |
| `Models/RoleCreationException.cs` | 建角业务拒绝异常。 | 明确客户端结果码，不依赖异常文案。 |
| `Mysql/GameRepository.cs` | 账号与角色仓储、保存和读回。 | 参数化 SQL、事务、候选读回确认。 |
| `Mysql/MysqlHelper.cs` | 实体建表、保存与查询。 | 反射列映射、嵌套子实体、`ListSafe`。 |
| `Mysql/MySqlConnectionPool.cs` | 受限并发连接池。 | 显式启动、连接归还、只连配置指定的现有库。 |
| `Mysql/PublicStateRepository.cs` | 公共玩法表初始化。 | 不手写公共玩法 DDL。 |
| `Mysql/PublicStateStore.cs` | 公共实体图提交。 | 复用实体工具、调用方持玩法公共门。 |
| `Mysql/OfflineHangupRepository.cs` | 离线池参数化存取。 | 与角色经济正文共同提交。 |
| `Config/Config.cs` | 沿用旧服接口读取 INI。 | 始终从可执行文件目录读取。 |
| `Config/ServerSettings.cs` | 强类型服务端配置。 | 启动时校验端口、路径与游戏参数。 |
| `Logger/Logger.cs` | 队列化日志。 | 按日文件、串行落盘、写失败保留数据。 |
| `Tools/FastRandom.cs` | xoshiro256** 伪随机数。 | 每线程独立播种，不用于安全密钥。 |
| `WebService/WebServiceEngine.cs` | 本地登录页、票据与静态资源 HTTP 服务。 | Kestrel 同端口、同源校验、客户端启动参数。 |
| `WebService/LoginTicketHelper.cs` | 一次性短期票据。 | 账号与区服绑定、过期清理。 |
| `WebService/StaticResourceHelper.cs` | 资源表与静态文件服务。 | 按 URL 查找对象、MIME 与缓存头、缺失统计。 |
| `WebService/StaticResourceHelper.Download.cs` | 缺失静态资源补下载。 | 使用配置的资源站与 Referer、来源与长度校验、失败记录。 |
| `WebService/StaticResourceHelper.Persistence.cs` | 资源表持久化。 | 原子写、临时文件替换、启动加载。 |
| `Data/GameConfig.cs` | 解包配置加载与校验。 | 原始配置只读、版本与路径校验。 |
| `Data/GameConfig.Maps.cs` | 地图、副本与场景索引。 | 共享网格缓存、入口条件与区域配置。 |
| `Data/GameConfig.Monsters.cs` | 怪物模板与刷怪索引。 | 组合、位置、模板与 AI 参数。 |
| `Data/Protocol/` | 协议说明、`.proto` 与 Grpc.Tools 生成代码。 | 与固定主包对照、生成文件不手改。 |
| `WebRoot/` | 本地客户端入口与适配脚本。 | 不改主包、独立 adapter、SDK 桩与界面桥接。 |
| `WebGame.Collector/Program.cs` | 采集器入口、WebView2 初始化与无界面资源清单生成。 | 独立进程、浏览器资料目录、`--manifest-only` 导入模式。 |
| `WebGame.Collector/MainForm.cs` | 采集器主窗口与操作面板。 | Network / WebSocket 开关（默认关闭）、统计清单、批量下载。 |
| `WebGame.Collector/NetworkRecorder.cs` | CDP 网络与 WebSocket 录制。 | 主页面/子框架、请求响应正文、握手与帧。 |
| `WebGame.Collector/CaptureStore.cs` | 会话目录与 SHA256 对象库。 | 原子写、索引、错误与标记 JSONL。 |
| `WebGame.Collector/ResourceCache.cs` | 本地优先资源缓存。 | URL 到对象映射、缓存命中与回退。 |
| `WebGame.Collector/ResourceManifest.cs` | 资源清单生成与读取。 | 共享静态 URL 映射、批量补下载清单。 |
| `WebGame.Collector/BatchDownloader.cs` | 按清单批量补下载。 | 文件级续传、失败记录、并发控制。 |
| `WebGame.Collector/CaptureModels.cs` | 采集数据模型。 | 资源、网络、WebSocket、页面、标记与错误。 |
| `WebGame.Collector/CollectorTheme.cs` | 采集器界面主题。 | 统一控件样式与状态颜色。 |
| `analysis/` | 采集分析、配置解包、协议清单与报告。 | JSONL 清单、静态覆盖、资源索引。 |
| `tools/` | 资源站识别、中文提示、技能覆盖导出与 `config.ini` 更新脚本。 | Node.js / PowerShell / 批处理辅助工具。 |
| `Import-Captures.cmd` | 一键导入采集数据，生成配置与资源清单并修正资源路径。 | 固定对象校验、无界面清单生成、自动更新资源站地址。 |
| `Test-Import-Captures.cmd` | 隔离测试导入流程。 | 读取真实 `captures/`，所有业务输出写入 `test/`，不改项目配置与 `analysis/`。 |
| `Update-MonsterSpawns.cmd` | 汇总所有采集会话，增量更新刷怪数据。 | 保留旧条目、写入前备份、不影响配置导入。 |
| `tools/Get-ResourceBaseUrl.ps1` | 从采集索引识别资源站根地址。 | 过滤非 h32 地址、按出现次数选择主站。 |
| `tools/Set-ServerResources.ps1` | 更新 `config.ini` 的 `[Resources]` 节。 | 自动备份、保留其他节、可选更新资源站地址。 |
| `tools/Show-Message.cmd` | 按 key 输出中文提示。 | 批处理保持 ASCII，消息集中维护。 |
| `tools/messages.zh.txt` | 三个 `.cmd` 的中文提示文本。 | UTF-8，按 `KEY=内容` 组织，GitHub 可直接查看。 |
| `Start-*.cmd` | 编译并启动服务端或采集器。 | Release 编译、双击可用。 |

### Game 玩法模块

> [!TIP]
> 50 个模块按职责分为五组。每个模块的一句话简介都包含该模块最值得关注的服务端特色，详细协议与边界见对应模块文档；下表模块名均相对 `Game/` 目录。

#### 账号与角色

| 模块 | 一句话简介 | 模块特色 |
| --- | --- | --- |
| `Login` | 处理 `255/1` 账号认证、角色列表、建角、选角与重登交接。 | PBKDF2-SHA256 独立盐、失败冷却、账号门阶段隔离。 |
| `Role` | 角色主档与登录初始化，聚合属性、货币、背包、装备、技能、任务等 `StateJson`。 | 候选快照提交、账号门 / 场景门 / 保存门、旧连接清理。 |
| `Exp` | 处理泡点、经验卷、普通/专用等级丹和 `0/76` 查询。 | 整次奖励可跨多级、升级回满、经验溢出保留。 |
| `Rebirth` | 转生与火龙成长，覆盖转生属性、火龙之心、法象、坐骑和龙魂等分支。 | 转生与火龙来源独立结算、永久次数防重。 |
| `Growth` | 普通/专属成长丹与随机丹的统一计算辅助。 | `GrowthPillHelper` 随机结果、永久次数、保存失败不发布。 |
| `Title` | 称号激活、成长属性、头顶称号和聊天称号。 | 衣柜独立、显示与属性解耦、重复获得不重复成长。 |
| `Dress` | 时装、坐骑、翅膀、永久激活、限时外观和当前幻化。 | 永久激活 / 历史获得 / 当前幻化三事实分离，限时 Buff 只撤销本来源。 |
| `Privilege` | 体验卡、自动拾取/回收、攻速等特权卡。 | 时效卡与功能开关持久化、按绝对期限提供属性。 |
| `Gift` | 新手送福小仙、三档兑换码、五行礼包和灭霸礼包分支。 | 终身限购、有序抽奖结果、未开放组拒绝操作。 |

#### 世界与战斗

| 模块 | 一句话简介 | 模块特色 |
| --- | --- | --- |
| `Map` | 加载全量场景与副本目录，处理 `0/11` 移动、`0/12` 校正、`1/68` 传送和副本入口。 | 1418 场景、2152 副本、2154 组合、360 网格，整段通行与同图广播。 |
| `Npc` | 按客户端 `ScenesAreaConfig` 创建静态 NPC，保留寻路与窗口路由。 | 不重复广播 NPC 实体、由客户端 `controlTarget` 打开原生窗口。 |
| `Monster` | 管理 7523 模板、66 组合、2010 位置、巡逻/追踪/归位和本地重生。 | 场景共享 100ms 时钟、无人场景释放、AI 追击与出生点回归。 |
| `Combat` | 普攻、技能伤害、暴击/切割/反伤/护盾/控制、死亡结算、掉落和拾取。 | 统一伤害入口、死亡幂等、候选保存后发布掉落。 |
| `Skill` | 加载 7170 技能 / 7478 效果，处理学习/神话、冷却/吟唱/中断、召唤/分身/领域/连击。 | `ISkillScript` 脚本框架、职业脚本目录、技能与效果分离。 |
| `Buff` | 维护 Base / 装备 / 时装 / 技能 / Buff 属性和绝对期限。 | 来源去重、宝宝/分身继承规则、到期只撤销本来源。 |
| `AutoPlay` | 挂机方案、选怪、开关和 `1/93` 首领查询。 | `140/14..17` 与 `17` 系列、跨图挂机状态同步。 |
| `OfflineHangup` | 离线 10 分钟后在第 5 大陆生成真实战斗机器人。 | 无 Socket 复用真实战斗、8 小时收益、200 格待领区、收费与真人接管。 |

#### 物品与经济

| 模块 | 一句话简介 | 模块特色 |
| --- | --- | --- |
| `Item` | 200 格背包、堆叠、使用/销毁、丢地/拾取、仓库和熔炼。 | 实例 UID double 精确发送、地面归属保护、满包失败不部分扣除。 |
| `Equip` | `127/12` 穿脱替换、槽位、条件、外观同步和属性重算。 | 同格替换、0..9/117/118/120 槽、装备变化即广播外观。 |
| `Collection` | 记录 80 套 / 8 大陆历史收集并发放套装与大陆奖励。 | 入包即登记、丢弃不撤销、领取防重。 |
| `RecycleBag` | `127/50` 空查询与四项货币状态。 | 零池状态、领取资格校验、不伪造非零经济。 |
| `Shop` | 75 条商品、日/周/月/终身限购与折扣。 | 权威刷新、限购周期、拒绝行会/排名/矿工等未接资格。 |
| `Recharge` | 真充/累充、充值卡、购买确认和去重。 | 真充与累充分类、订单确认后发货、重复回调防重。 |
| `Mail` | 列表、详情、删除、附件领取和 outbox 投递。 | 满包整批失败、附件防重、公共邮件与个人邮件分离。 |
| `PermanentItem` | 永久次数、一次性事实、随机丹结果和特权状态。 | 来源/扣物/特权同候选保存、未知来源读档拒绝。 |
| `Compound` | `3/20`、`3/26`、`3/61..63` 配方、投入和重置。 | 配方次数、产物校验、候选扣除与发放。 |

#### 任务与活动

| 模块 | 一句话简介 | 模块特色 |
| --- | --- | --- |
| `Task` | 35 张表 / 3608 条记录 / 3147 任务，处理 137 条条件处理器和领奖。 | 主线/成就/系统任务分类、配置驱动条件、领奖防重。 |
| `Activity` | 活动 62..66/1221 目标、七日登录 73、活动 18 仙玉页。 | 在线秒/击杀/充值达标、领取事实持久化。 |
| `Chat` | 世界频道、个人模式 2 和全服模式 16 通知。 | 纯文本与节流、发送者字段、系统通知统一出口。 |
| `FirstAchievement` | 活动 74..77 的首爆、BOSS 首杀和唯一赢家。 | 全服公共预留、结果不明恢复、首位特效先通知后列表。 |
| `Sponsor` | `27/95` 灵符赞助和 `27/98` 赞助卡前五档。 | 职业筛选、单卡/全卡补齐、付费军神不自动激活。 |
| `ChangeJob` | `24/1` 首次转职、`24/2` 技能槽回执和 `58/4` NPC 对话。 | 三职业秘境、四阶试炼、不开放收费换职。 |
| `Platform` | `33/15` 等级、个人日、周/月奖励。 | 211 项配置、逐项领取、外部平台资格本地化。 |
| `RedPacket` | `80/120..122` 自动/手动开启和红包组。 | 终身溢出、刷怪累计、空查询恢复状态。 |
| `RedPacketActivities` | `25/142..144` 战力抽奖、每日助力、下一轮。 | 活动 1906-1908/88901-88902、首领积分白名单、真人登录天数。 |
| `MarkSix` | `144/1..9` 下注、历史、开奖、领奖和奖池。 | 公共期次、固定奖池、跨角色结算。 |
| `FlippingFun` | `80/188..190` 牌局、福运和结算。 | 全服最新 15 条 15 点公告、牌局候选保存。 |
| `Thanos` | 六分支 1-20 级原石技能和属性。 | `LevelTemplate179` 配置、六分支独立升级、响指/手套依赖未接。 |

#### 国战与特色玩法

| 模块 | 一句话简介 | 模块特色 |
| --- | --- | --- |
| `CountryWar` | `143` 系列报名、阵营、城池图腾、每日事件、商人、排行、官职、日奖季奖和赛季清理。 | 赛季公共状态、机器人与真人混合、邮件结算。 |
| `CountryWarPass` | `9/83..85` 轮次、等级、免费奖励和日提示。 | 位图奖励、任务经验、轮次切换。 |
| `Mainland` | `66` 系列大陆、支援、试炼、刻印和创世装备。 | 大陆成长与公共信息、套装与刻印属性。 |
| `Ascension` | `80/205/206/216`、`146` 飞升之路、`145` 天族法相。 | 六路 36 层 Roguelike、法身属性与形态。 |
| `Astrolabe` | 星宿、强化、星盘、突破和星纹袋。 | 星宿装备专属容器、星盘属性。 |
| `SwordWall` | `1/125/126`、`3/53/54` 墓碑卷、BOSS 提醒和卡牌。 | 墓碑卷进度、BOSS 提醒、卡牌收集。 |
| `DragonDungeon` | 法象、个人法象、天穹龙阙和天道龙魂殿。 | 公共/个人法象、门票与龙魂殿入口。 |
| `Fairyland` | 四层二十图、个人日/等级和五只神女 BOSS。 | 四层二十图 BOSS 链、个人进度与提醒。 |
| `FlyingSword` | `81` 系列与 `2/101` 段位、经验球、奇遇、降临和投资。 | 五剑位、段位成长、奇遇与降临。 |
| `Strength` | 命石、成长、命中与 5% 触发。 | 命石分支、毒/冰冻触发、触发伤害。 |
| `Strengthen` | `27/94` 加官进爵、`80/150/151` 刀荡乾坤。 | 官职战斗/回收、刀系养成。 |
| `Stronger` | 113 条攻略、成长、福利、打宝和 PK。 | 113 条成长攻略、装备强化、龙宫秘宝、天师伏妖、PK 机制。 |

### 子模块与特色分支

| 子模块 | 所属 | 一句话简介 | 模块特色 |
| --- | --- | --- | --- |
| `Item/Storage` | Item | 仓库与乾坤袋容器，处理存取、格位与容量。 | 与背包共用实例 UID，容器操作不复制物品。 |
| `Item/Smelt` | Item | `127/25/26` 熔炼与配置产物。 | 产物与扣除同候选保存，失败不部分结算。 |
| `Skill/Framework` | Skill | `ISkillScript`、技能注册表与执行上下文。 | 脚本接口与执行过程分离，便于按技能编号扩展。 |
| `Skill/Effects` | Skill | 战斗效果规则与效果 UI 生命周期。 | Buff/控制/持续伤害统一效果表。 |
| `Skill/Scripts` | Skill | 通用、战士、法师、道士、巫师专属脚本。 | 职业脚本目录与组合施法。 |
| `Buff/Scripts` | Buff | 通用 Buff 脚本。 | 与技能效果执行器共用绝对期限。 |
| `Strength/Sweep` | Strength | 横扫千军成长、命石与触发。 | 四命石分支与 5% 触发。 |
| `Strengthen/Office` | Strengthen | `27/94` 加官进爵。 | 官职战斗、回收与属性。 |
| `Strengthen/Blades` | Strengthen | `80/150/151` 刀荡乾坤。 | 刀系养成与专属展示。 |
| `Stronger/Growth` | Stronger | 装备强化与本源之力。 | `53/1..3` 十部位强化、全身共鸣。 |
| `Stronger/Welfare` | Stronger | 福利、龙宫秘宝、天师伏妖与龙宫排行。 | 活动 154-165/173-181 等福利入口。 |
| `Stronger/World` | Stronger | 打宝地图、寻宝与展示。 | 地图生命周期与掉落展示。 |
| `Stronger/Combat` | Stronger | PK 机制与战斗规则。 | 与主战斗入口共用伤害和死亡结算。 |
| `Mainland/Support` | Mainland | 大陆支援进度与属性加成。 | 支援条目与公共大陆状态分离。 |
| `Mainland/Trial` | Mainland | 大陆试炼入口、层数与奖励。 | 试炼进度与地图资格联动。 |
| `Mainland/Engraving` | Mainland | `4/114..116` 大陆刻印、继承与取消。 | 刻印属性来源独立、继承保留强化。 |
| `Mainland/CreationEquipment` | Mainland | `4/151/152` 创世装备与成长。 | 创世装备独立属性与材料链。 |
| `Ascension/AscensionRoad` | Ascension | `146` 飞升之路六路 36 层。 | Roguelike 式层数推进与路线选择。 |
| `Ascension/CelestialDharmakaya` | Ascension | `145` 天族法相形态与属性。 | 法身形态切换与独立属性来源。 |
| `Rebirth/DragonGrowth` | Rebirth | 火龙之心、法象、坐骑与龙魂成长。 | 六页成长与永久次数。 |
| `RedPacketActivities/*` | RedPacketActivities | 战力抽奖、每日助力、首领积分与真人登录天数。 | 活动 1906-1908/88901-88902 的独立状态。 |
| `Game/*/Generated` | 各模块 | 模块专属固定协议生成代码。 | 由 Grpc.Tools 生成，不手改。 |

## 已实现内容

> [!NOTE]
> 以下“已实现”指源码入口、角色事实与协议同步已经接通，仍需按各模块验收文档在实机上确认。项目规模约为 369 个 C# 源文件、6.6 万行代码（不含生成代码），50 个玩法模块目录，显式注册 258 条入站路由。

### 基础与账号

| 模块 | 已实现内容 | 当前边界 |
| --- | --- | --- |
| 账号认证 | 注册、登录、PBKDF2-SHA256 独立盐哈希、账号唯一约束、失败冷却与并发限制 | 不接入外部平台账号 |
| 角色槽 | 双角色槽、建角、随机名、选角、重登交接、旧连接清理 | `255/3` 删除角色、`255/9` 跨服登录未接 |
| 登录初始化 | `255/1/2/4/5/6` 与 `0/1`、`0/2`、`0/23`、背包、装备、技能、任务、场景实体等初始化序列 | 英雄系统未开放 |
| 存档生命周期 | 周期保存、手动保存、断线保存、停服最终保存、保存失败保留待写状态 | 无旧档迁移，不兼容旧表结构 |
| 管理窗口 | 启动、停止、保存角色、重新生成资源表、打开游戏、角色工具、收发诊断 | 仅 Windows |
| HTTP 入口 | 本地登录页、一次性游戏票据、静态资源、同源校验、缺失资源补下载 | 需要本地资源库与解包配置 |

### 地图、移动与战斗

| 模块 | 已实现内容 | 当前边界 |
| --- | --- | --- |
| 地图目录 | 1418 个场景、2152 个副本、2154 个关联组合、360 张共享网格；按真实条件进入公开地图 | 私有、跨服、专属副本及未知条件按覆盖报告阻断 |
| 移动同步 | `0/11` 归属、场景、范围、整段通行校验；按单调时间提交已走完格子；同图广播；`0/12` 校正 | 本地 300ms/格为基础规则，不是原服职业速度公式 |
| NPC 与传送 | NPC 由客户端 `ScenesAreaConfig` 创建；`1/68` 目录入口；个人秘境隔离 | `1/67` 多目标传送格等路径未恢复 |
| 怪物 | 7523 个模板；66 个可运行组合、2010 个实体位置；巡逻、追踪、归位、反击；100ms 场景时钟；本地 15 秒重生 | 不是全图完整刷怪，仅覆盖已采集区域与配置证据 |
| 战斗 | 普攻、职业技能、暴击、切割、反伤、护盾、控制、持续伤害、死亡结算、掉落、地面拾取、免费回城复活 | 原服完整公式、概率与全部特殊效果未恢复 |
| PK | `0/43` 攻击模式、安全区与距离限制、和平/全体模式、PK 不触发切割 | 公会、队伍、阵营 PK 未接 |
| 死亡与拾取 | 归属保护、死亡幂等结算、地物生命周期、满包失败不产生部分扣除 | 地面物品不跨重启保存 |

### 物品、装备与经济

| 模块 | 已实现内容 | 当前边界 |
| --- | --- | --- |
| 背包 | 200 格、堆叠、增删同步、实例 UID、`double` 精确整数发送 | 部分高级容器只返回空状态 |
| 仓库/乾坤袋 | `3/5`、`3/12`、`3/13`、`3/66` 容器操作与存取 | 部分仓储规则未开放 |
| 使用/销毁 | `3/7`、`3/8`、`3/14`、`3/18`；配置效果分流；安全格、归属、数量与物品限制校验 | 投保、交易中状态未建模 |
| 丢地与拾取 | 未绑定可交易物品真实丢地；拾取保留整堆实例并重新分配 UID | 玩家交易未开放 |
| 回收 | `3/9`、`3/10`、`3/11`；自动回收开关与类别；回收钱袋 | 钱袋非零累计经济暂缓 |
| 熔炼 | `127/25`、`127/26` 熔炼与配置产物 | 部分产物依赖高级系统 |
| 装备 | `127/12` 穿脱、同格替换、条件与外观同步；槽位 0..9 与 117/118/120；属性完整重算 | 高级槽位、119 槽及部分培养未开放 |
| 强化/刻印 | `53/1..3` 十部位强化与全身共鸣；`4/114..116` 刻印、继承、取消 | 部分高级套装依赖未接 |
| 合成/图鉴 | `3/20`、`3/26`、`3/61..63` 配方合成；`4/133/134` 套装与大陆图鉴；80 套、8 大陆 | 后续大陆需要真实开放资格 |
| 外观/称号 | `38`、`44`、`48` 系列；衣柜、幻化、坐骑、翅膀、称号佩戴与成长 | 部分高级外观与被动未接通 |
| 充值/商店 | 真充与累充分类；`3/19`、`27` 系列充值购买；`16/13/14` 限购商店与 75 条商品 | 行会商店、武神殿排名、矿工等级、外部 PHP 支付拒绝 |
| 平台奖励 | `33/15` 全量状态与逐项领取；等级、个人日、周/月周期 | 外部平台资格使用本地显示等级规则 |
| 红包与宝彩 | `80/120..122` 刷怪红包；`25/142..144` 红包活动；`144` 灵符宝彩 | 部分奖池、保底与跨期规则为本地规则 |

### 成长与技能

| 模块 | 已实现内容 | 当前边界 |
| --- | --- | --- |
| 等级与经验 | 泡点、经验卷、普通/专用等级丹、`0/76`、升级回满与属性同步 | 未恢复完整原服经验曲线 |
| 属性重算 | 基础成长、装备、技能、称号、永久来源统一重算；固定值与独立百分比来源去重 | 本地基础数值不等于原服裸属性 |
| 转生/飞升 | `127` 转生系列、`80/205/206/216`、`146` 飞升之路、`145` 天族法相 | 部分支线资格与高级形态依赖未接 |
| 技能学习 | 7170 个技能、7478 个效果、235 个职业叶项目录；普通/神话学习、永久属性、来源去重 | 部分神话“大幅”类描述缺准确数值 |
| 技能执行 | 独立脚本框架、独立冷却、公共间隔、吟唱、中断、直伤、范围、持续伤害、毒、治疗、护盾、控制、召唤、分身、领域、连击、被动 | 神圣赞歌群疗、魔爆术准确编号等仍缺证据 |
| 召唤与宠物 | 道士宝宝跨图保留、雷灵/龙卫分身、召唤生命周期、AI 与清理 | 部分召唤模板、AI 等级偏移未解释 |
| 独立养成 | 大陆、星盘、剑壁、六颗原石、变强、官职、横扫千军等 | 各系统高级分支按模块文档保留缺口 |

### 任务、社交与运营

| 模块 | 已实现内容 | 当前边界 |
| --- | --- | --- |
| 任务 | 35 张任务表、3608 条原始记录、3147 条任务；137 条条件处理器（主线 42、旧成就 3、系统 92）；领奖防重与前置校验 | 3010 条缺事件、协议或条件语义；章节合成 223/224/225 未实现 |
| 聊天 | 世界频道纯文本、发送者字段、节流；个人模式 2 与全服模式 16 通知 | 无私聊、物品链接、行会或跨服 |
| 邮件 | `8/2..4` 列表、详情、删除、附件领取；国战 outbox；满包整批失败；投递去重 | 系统邮件可超过客户端显示容量 |
| 开服活动 | 活动 62..66/1221、七日登录 73、首领悬赏 67、灵符兑换 68..72 | 军神第六档未接 |
| 首杀首获 | 活动 74..77 首爆、BOSS 首杀、唯一赢家、公共预留与结果不明恢复 | 配置 `from` 来源枚举未完全确认 |
| 赞助与转职 | 前五档赞助、成长丹、首次转职、四阶试炼、三职业个人秘境 | 收费换职、觉醒、军神第六档未接 |
| 新手礼包 | 送福小仙、三档兑换码、职业书、特权卡、泡点丹、出生物品 | 部分外观被动与高级装备未接 |
| 国战 | `143/19..30`、`143/32/33/35`、`143/37..42` 报名、阵营、城池图腾、每日事件、云游商人、丰登神火、恩赐、南蛮王、排行官职、日奖季奖、赛季清理 | 南蛮士兵/战备物资刷新点缺；跨服与完整战将养成未接 |
| 国战战令 | `9/83..85` 轮次、等级、免费奖励、日提示、任务经验 | 付费战令未扩展 |
| 在线/离线挂机 | `140/14..17`、`17/1..4`、`17/7/8`、`1/93`；离线机器人、200 格待领区、收费、真人接管 | 跨服方案与未激活秘书槽位拒绝 |
| 飞剑 | `81` 系列与 `2/101`；段位、经验球、奇遇、降临、投资 | 第五柄剑平台资格缺证据 |
| 其他独立玩法 | 星盘、剑壁、龙副本、大陆、瑶池仙境、六颗原石、翻翻乐、灵符宝彩、红包活动 | 各自边界见对应模块文档 |

## 协议实现进度

> [!IMPORTANT]
> 一句话结论：主包共 630 条 Protobuf 映射，其中 c2s 321 条；服务端已显式注册 258 条入站路由，命中 118 条 c2s Protobuf 路由（36.8%），仍有 203 条未注册（63.2%），另有 483 条已观察未映射消息待分析。

协议清单来自固定客户端主包，统计基于 `analysis/baidu-121549018/protocol-inventory.json` 的快照与当前源码显式注册表的静态比对：

| 指标 | 数值 |
| --- | ---: |
| 固定客户端主包 SHA256 | `9589ea2b...46cf03` |
| 协议清单快照 | 2026-11-22 |
| 主包 Protobuf 路由映射 | 630 |
| 主包 c2s 路由映射 | 321 |
| 主包 s2c 路由映射 | 309 |
| 未匹配映射的观测消息 | 483（c2s 131、s2c 352） |
| 服务端显式注册入站路由 | 258 |
| 与 c2s Protobuf 路由命中 | 118 / 321（36.8%） |
| 仍未注册的 c2s Protobuf 路由 | 203（63.2%） |

说明：

- 258 条注册路由同时包含 Protobuf、固定二进制和无正文请求，因此不能直接与 321 条 c2s Protobuf 一一对应。
- 483 条“已观察未映射”消息（c2s 131、s2c 352）需要继续分析自定义二进制解码器，不全部是 Protobuf。
- 快照时间早于部分后续接入的协议，个别新恢复路由可能不在 118 条命中数内。
- 未注册不等于客户端完全不可用；这类请求只记录一次诊断，不返回伪造成功包。

## 缺少的功能

> [!WARNING]
> 按 2026-11-22 的完整协议清单，以下 c2s 系统仍有 203 条路由未注册。同一系统可能已实现部分消息，表中“未接入”只统计当前未注册的请求路由。

<details open>
<summary>展开 / 收起：203 条未接入 c2s 路由（按系统）</summary>

| 系统号 | 功能方向 | 未接入 c2s | 代表路由 |
| --- | --- | ---: | --- |
| 1 | 怪物查询、AscentTerrace、SmiteTemple | 6 | `1/63`、`1/132..136` |
| 3 | 充值卡信息与使用 | 2 | `3/69`、`3/70` |
| 4 | 物品投保、双生觉醒、神铸 | 10 | `4/125/126`、`4/142..149` |
| 6 | 灭霸手套响指 | 1 | `6/2` |
| 18 | 排行榜 | 1 | `18/14` |
| 24 | 职业试炼 | 1 | `24/5` |
| 26 | 召唤兽进阶、装备融合 | 3 | `26/11`、`26/12`、`26/20` |
| 27 | 天堂宝藏 | 1 | `27/101` |
| 33 | 抖音/可乐渠道奖励、邀请码 | 9 | `33/18..41` |
| 49 | 跨服矿脉 | 9 | `49/6..17` |
| 50 | 战神峰、天道龙魂殿、魔兽多掉 | 12 | `50/4..36` |
| 52 | 暗殿归属 | 1 | `52/3` |
| 55 | WarPos、BeastArea、属性与物品提醒 | 7 | `55/1..7` |
| 59 | 转服 | 4 | `59/1..4` |
| 61 | 沉默副本 | 6 | `61/2..8` |
| 63 | 圣域挑战 | 1 | `63/2` |
| 67 | 跨服 FR 战场（报名、副本、排行、赛季奖励） | 13 | `67/1..16` |
| 80 | AI 助手、龙子镶嵌、符文飞升、战魂、召唤兽印记等扩展养成 | 32 | `80/7..222` |
| 82 / 83 | 圣装抽奖、合成、宝石排行 | 13 | `82/1..8`、`83/1..5` |
| 94 | 爬塔 | 7 | `94/1..10` |
| 127 | 元婴等级 | 1 | `127/60` |
| 129 | 占卜 | 1 | `129/10` |
| 130 | 贡献与奖励分配（GCB 系列） | 4 | `130/41..44` |
| 140 | 客户端设置、引导、五地狱、十八大陆、国战入口等界面状态 | 27 | `140/1..34` |
| 141 | 数数/万鑫平台数据同步 | 2 | `141/1`、`141/2` |
| 142 | 领域探索 | 13 | `142/4..17` |
| 143 | 国战抽奖、将军养成、国战聊天 | 14 | `143/1..14`、`143/36` |
| 255 | 删除角色、跨服登录 | 2 | `255/3`、`255/9` |

</details>

### 非协议类明确缺口

- **社交与交易**：行会/公会、组队、好友、私聊、玩家交易、拍卖行尚未实现；商店中的行会资格、武神殿排名、矿工等级等商品会被拒绝。
- **英雄与跨服**：英雄系统未开放；跨服矿脉、跨服战场、转服、跨服登录、跨服方案均未接通。
- **任务覆盖**：3147 条任务中仅 137 条具备已确认的条件处理器，其余仍缺事件、协议或条件语义；章节合成 223/224/225 会阻塞后续主线。
- **地图与刷怪**：全量目录可加载，但私有、跨服、特殊副本和未知入口按报告阻断；刷怪只覆盖 66 个组合、2010 个位置，不代表原服全图刷新。
- **技能证据**：神圣赞歌群疗、魔爆术准确编号、部分神话“大幅提高”类数值、若干召唤模板与 AI 参数仍缺客户端证据，未按猜测实现。
- **经济与支付**：钱袋非零累计与领取经济暂停；外部 PHP 支付、平台身份认证、渠道奖励与邀请码未接。
- **客户端设置**：仅接受已核实的设置白名单，未知设置键拒绝；完整客户端设置持久化未恢复。
- **国战细节**：南蛮士兵、战备物资缺少可靠刷新点；`143/36` 国战聊天没有可靠客户端消费链；跨服与完整战将养成不在当前范围。
- **高级玩法**：军神第六档、独立 BOSS 广场、收费换职、觉醒、部分高级外观与神铸体系仍未接入。
- **运行验收**：仓库内文档均声明尚未执行编译、启动、连接数据库或完整客户端验收，需要按各模块手工清单逐项确认。

## 配置说明

| 配置节 | 关键项 | 说明 |
| --- | --- | --- |
| `DBSetting` | `Database`、`DBIP`、`DBPT`、`User`、`Pwd` | 只连接现有数据库，由实体工具建表；库和表需为 `utf8mb4`，表必须为 `InnoDB` |
| `Server` | `ListenIP`、`Port`、`ServerId`、`ServerName`、`OpenTime` | HTTP 与 WebSocket 共用端口 |
| `Resources` | `ResourceBaseUrl`、`ResourceReferer`、`CaptureRoot`、`ConfigRoot`、`ResourceIndexPath`、`AutoDownloadMissing` | 资源站地址、采集对象库与解包配置路径；`Import-Captures.cmd` 会自动写入 |
| `GameSetting` | `FirstMapId=7003`、`FirstInstanceId=50003`、`SaveIntervalSeconds=60` | 新角色出生与周期保存 |

补充说明：

- 端口范围为 1 至 63535；客户端 HTTP 启动参数的加 2000 / 连接时减 2000 分支保留。
- 默认只监听本机；浏览器入口会把通配 IP 转为回环地址。
- 新角色出生在盟重 `7003/50003`、`born1 (330,332)`；普通传送使用 `born0 (327,332)`。
- 数据库编号与协议实体句柄分别使用：角色实体 `ActorId * 2 + 1`，主控 `ActorId * 2`。

## 开发指南

```mermaid
flowchart LR
    A["固定主包定位 encode/decode"] --> B["真实抓包确认字段"]
    B --> C["补充 .proto 或二进制布局"]
    C --> D["Register*Handlers 显式注册"]
    D --> E["阶段 / 归属 / 字段校验"]
    E --> F["候选保存 + 读回"]
    F --> G["成功通知 / 失败回滚"]
```

### 新增一条协议

1. 在固定客户端主包中找到真实 `encode/decode`、处理函数和调用顺序。
2. 对照 `captures/session-20261122-192801-dc137c20` 的真实通信，确认方向、系统号、消息号、字段类型和必填语义。
3. 在 `Data/Protocol/*.proto` 或对应玩法目录的 `.proto` 中补充消息定义。
4. 编译一次，由 Grpc.Tools 更新 `Data/Protocol/Generated/*.cs`；不要手改生成文件。
5. 在模块的 `Register*Handlers()` 中显式注册，并实现强类型处理方法：

```csharp
RegisterProtobuf(0, 11, Protocol.c2sEntityMove.Parser, MoveAsync);
```

6. 补齐阶段、字段校验、账号归属、候选保存、成功通知与失败回滚。

### 新增一个玩法模块

- 在 `Game/<玩法>` 下建立 `*Handler`、`*Helper`、`*Cache`。
- 在 `Network/PacketHandlerHelper.cs` 的 `RegisterHandlers()` 中登记入口。
- 角色私有状态放入 `RoleInfo.StateJson`，运行时字段使用 `[IgnoreFieldMysql]`；公共数据使用独立 Model、`SaveEntity`、`QueryEntity` 与 `ListSafe<T>`。
- 所有方法必须有完整 XML `///` 注释；关键分支、循环、状态变更与清理位置添加简短意图注释。
- 不在本地文件、长 JSON 或二进制正文中保存公共玩法数据；不实现旧档兼容与迁移。

### 验证方式

项目约定由使用者负责编译、启动与实机验收。开发侧只做静态语法、协议布局、调用链、锁顺序、深复制与保存流程审查，不把静态审查结果当作运行通过。

## 已知限制

> [!WARNING]
> - 仅支持 Windows x64 与 .NET 10；未提供 Linux 部署方案。
> - 只适配固定客户端主包版本，不保证兼容其他版本、其他渠道或其他区服。
> - 未实现行会、组队、好友、交易、拍卖、英雄、跨服等系统。
> - 仍有 203 条 c2s Protobuf 路由未注册，另有 483 条已观察未映射消息待分析。
> - 仓库不附带解包配置、游戏素材、资源清单或账号数据；首次运行必须通过采集器与 `Import-Captures.cmd` 生成。
- 地图、刷怪、任务、技能和掉落均不是完整原服数据；本地规则在对应文档中单独标注。
> - 外部支付、平台身份认证、渠道奖励、邀请码与部分运营商品未接通。
> - 采集器只记录 CDP 可观察的 HTTP / WebSocket 流量，不覆盖 WebRTC、WebTransport、持续流等通道。
> - 采集器默认单响应正文上限 64 MiB，超过限制、正文被浏览器淘汰或目标关闭时记为失败。
> - `.cmd` 脚本本身保持 ASCII，中文提示来自 `tools/messages.zh.txt`（UTF-8），由 `tools/Show-Message.cmd` 按需读取；GitHub 可直接查看，运行时请使用支持 UTF-8 的控制台。
> - 项目尚未完成全量实机验收，数据库断开、保存失败、重复登录、停服重试等场景需要按手工清单验证。

## 文档索引

| 文档 | 内容 |
| --- | --- |
| [服务端启动与配置](src/WebGame.Server/README.md) | 服务端启动、资源表、数据库与缺失资源下载 |
| [第二阶段交付](src/WebGame.Server/STAGE2.md) | 背包装备、属性、经验、任务、地图战斗与本地数值 |
| [活动与玩法验收](src/WebGame.Server/ACTIVITIES.md) | 开服活动、图鉴、赞助、转职与技能进度 |
| [协议实现依据](src/WebGame.Server/Data/Protocol/README.md) | 握手、包头、登录初始化、移动与未恢复边界 |
| [处理器注册](src/WebGame.Server/Data/Protocol/handlers.md) | 显式路由、Protobuf 绑定与三阶段执行 |
| [全量地图](src/WebGame.Server/Data/Protocol/map-catalog.md) | 场景、副本、入口条件与覆盖缺口 |
| [地图战斗协议](src/WebGame.Server/Data/Protocol/stage2-map-combat.md) | 切图、怪物、普攻、死亡、掉落与拾取 |
| [技能清单](src/WebGame.Server/Game/Skill/SKILLS.md) | 学习、神话、永久属性、技能来源与效果边界 |
| [技能验收](src/WebGame.Server/Game/Skill/ACCEPTANCE.md) | 职业机制、召唤、效果、实例与清理验收 |
| [登录请求补全](src/WebGame.Server/Game/LOGIN-FEATURES.md) | 设置、商店、平台奖励、挂机、首杀、钱袋与国战 |
| [国战实现](src/WebGame.Server/Game/CountryWar/COUNTRY-WAR.md) | 赛期、阵营、图腾、事件、排行、结算与清理 |
| [离线机器人](src/WebGame.Server/Game/OfflineHangup/OFFLINE-HANGUP.md) | 离线池、机器人、待领区、收费与真人接管 |
| [客户端适配](src/WebGame.Server/WebRoot/CLIENT-ADAPTER.md) | 本地入口、SDK 适配与界面桥接 |
| [项目约定](AGENTS.md) | 代码、存档、并发与审查约定 |
| [协议清单快照](analysis/baidu-121549018/protocol-inventory.json) | 630 条映射与 483 条未映射观测 |
| [采集报告](analysis/baidu-121549018/capture-report-20261122.md) | 首次通信分析、资源、配置与 WebSocket 统计 |
| [服务端缺口评估](analysis/baidu-121549018/csharp-server-gap-analysis-20261122.md) | 技术选型、复用范围与开发顺序评估 |
| [采集入口分析](analysis/baidu-121549018/README.md) | 平台入口、采集需求与数据边界 |

## 参与贡献

> [!TIP]
> 欢迎协议恢复、缺失玩法、配置证据、性能与稳定性方面的 Issue 和 Pull Request；提交时请附固定客户端模块与可复现样本。

- 欢迎提交 Issue 与 Pull Request，重点包括协议恢复、缺失玩法、配置证据、性能与稳定性改进。
- 提交协议实现时，请附上固定客户端模块、真实抓包行号或可复现的请求样本。
- 不要提交游戏客户端正文、账号票据、`captures/`、`browser-profile/` 或无权分发的配置数据。
- 代码需遵循仓库现有命名、XML 注释、分支注释、候选保存与锁顺序约定。
- 本项目以学习研究为目的，不接受私自运营、支付通道、破解登录或规避授权相关的贡献。

## 许可证

本项目原创代码采用 [PolyForm Noncommercial License 1.0.0](LICENSE) 授权，仅允许非商业用途。该许可证不是 OSI 认可的开源许可证，GitHub 可能显示为 Other。

游戏名称、客户端代码、美术资源、配置数据与相关商标均归原权利人所有，本项目不授予任何与游戏资产相关的权利。
