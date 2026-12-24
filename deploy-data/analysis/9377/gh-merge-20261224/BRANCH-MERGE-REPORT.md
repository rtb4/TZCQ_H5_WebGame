# local-20261222 分支源码融合与推送准备报告（2026-12-24）

## 1. 结论
- 已将 GitHub `rtb4/TZCQ_H5_WebGame` 分支 `local-20261222`（提交 `61e1c1029b215af3c70f3aad344d287706237481`，相对 `main` 领先 6 个提交、507 个源码变更）中本地缺失的源码合并进本地：
  - 阶段一应用 388 个 `src` 文件（353 个直接应用 + 35 个自动合并）；分支 60 个非源码文件（tools/analysis/根命令脚本等）未纳入源码合并。
  - 通过编译错误驱动补齐冲突文件共享成员（兼容文件/partial 类），并处理重复类型与重复协议注册。
  - 最终 `dotnet build src\WebGame.Server\WebGame.Server.csproj -c Release`：**0 错误，13 警告**（`build-stage2j.log`）。
- **未覆盖本地既有修复**：58 个冲突/重复/add-add 文件保留本地版本为主，仅追加上游缺失成员；本地 r221~r228 的玩法修复（太极图鉴 useType73、BossCard useType54、兽域、帝器、技能等）保留。
- 正式服务已启动：**PID 25516**，监听了 `127.0.0.1:18080`。`GET /` 200（978B），自动遍历全部 `/api/**` 路由 **37/37 HTTP 200**。
- DB 基线：`roleinfo` **3 行（Id=1/3/5）**，`StateJson` 总长度 **208010**（1:103156 / 3:51481 / 5:53373）；`localaccount` **4 行**。与合并前一致。
- 启动完成后日志无异常（`badCount=0`），无 9420/9510/9237 监听；watchdog 保持 Disabled。
- **未做全量玩法回归/延迟压测**；新分支 Handler 已注册并随服务启动，但未逐项登录实测表现。
- **推送待用户安装 GitHub Desktop 后执行**（当前无可用 GitHub 认证，未 push；仅准备本地仓库+补丁）。

## 2. 主要融合内容
### 2.1 新玩法源码（分支新增文件全部进入源码树，按分支功能分组成）
- 战斗/行会/跨服：`Game/BattlePass/CrossBattlePass*`、`Game/CountryWarGeneral/*`、`Game/CrossPlay/*`（CrossPlayState、GuildCrossBattle、CrossSpy、CrossSeekDragon、ContendersRivalry、AttackCities、FiveRegion、Wasteland 等）、`Game/Wargod/*`（WarGod、WuShen、Valhalla、SingleValhalla）、`Game/Starry/*`、`Game/PushTower/*`、`Game/Fury/*`、`Game/Rune/*`、`Game/HolyEquip/*`。
- 活动/充值/福利：`Game/Activity/ActivityType67*`、`ActivityType13/65Helper`、`Celebration*`、`DragonBlessing*`、`ReliveTreasure*`、`Game/Recharge/HeavenTreasure*`、`Game/Privilege/ChampionGift*`、`Game/Welfare/ZyDivination*` 等。
- 系统/装备/地图：`Game/AscentPlatform/*`、`Game/Equip/DragonSon*`、`TwinAwaking*`、`Game/Item/RecycleSet*`、`Game/Map/FbEntityInfo*`、`Game/SwordTower/SwordTowerCollectHandler.cs`、`Game/Activity/ReliveTreasureHandler.cs` 等。
- 新增 Header/Protobuf：`sacred-fb.proto`、`country-war-general.proto`、`ranking.proto`、`ascent-platform.proto`、`keyboard.proto` 等（`WebGame.Server.csproj` 已合并分支生成配置，并移除与本地重复的 `Data/Protocol/silent-fb.proto` 生成项）。

### 2.2 兼容/共享成员补齐（本地修复优先）
- 模型：`Models/RoleGameState.cs` 追加分支字段（`Guild`、`ChampionGift`、`CrossBattlePass`、`HeavenTreasure`、`BeastArea`、`CountryWarGeneral`、`CountryWarDraw` 等）及 Clone 去重；`Models/RechargeInfo.cs` 追加 `MultiDay*`、`DayRecharge*`、`PeriodRecharge`。
- Helper 兼容（partial 追加分支缺失成员，不覆盖本地方法）：
  - `BagHelper.BranchCompat.cs`（4 个包类归属判定）、`EquipHelper.BranchCompat.cs`（RankOf/IsDragonSonPosition/ItemRank）、`LevelGrowthHelper.BranchCompat.cs`（IsJumpItem/ForceLevel/UseJumpItem）、`ItemGiftHelper.BranchCompat.cs`（TryResolvePreview）、`RewardHelper.BranchCompat.cs`（Available/Relation）、`SilentFbHelper.BranchCompat.cs`（NearestWalkable）、`MapEntryHelper.BranchCompat.cs`（IsLocalFairyland）、`SwordTowerHelper.BranchCompat.cs`（采集/积分/奖励编码等）。
  - `Data/GameConfig.BranchCompat.cs`（ShouldWriteCoverageReport、SwordTowerSwordSlot/SwordTowerSwordMonsterId/AddSwordTowerSwordSlot）。
  - `NetworkEngine` 兼容：`ItemDropCompat`（DealOptions）、`MapTransferCompat`（StepTransferAsync）、`SilentFbOwnerCompat`（SilentFbOwnerActorId）、`RoleSaveCompat`（AccountGateHolder 方法）、`DailyLimitActivityCompat`（单参 125/1 状态），`Game/Guild/GuildStoreBridge.cs` 提供分支新玩法使用的 `guildStore` 字段。
- 调用适配：`DailyGiftPurchaseHelper.IsSupported(config,id)` 调用方（Activity/Recharge/ImperiumBounty）、`TaskHelper.TaskProgress(...,definition.Target)`、`CombatHandler.MonsterInfo.DragonHalfRolled` 字段。
- 接线：`PacketHandlerHelper` 新增注册 30+ 分支新玩法 Handler；`RoleHelper` 登录补发 S9/82 跨服战令；`RoleTimerHandler` 接入岁典通道/万界城池触达/跨服荒原/刺探/屠龙圣皇/世界BOSS/圣域自动退出/15-67 榜单结算；`GameplaySystemHelper` required 合并分支系统开放评估 ID（69 个，仍按真实 OpenSystemConfig 条件判定）。

### 2.3 未合并/按本地保留的重复项与原因
- add-add 6 文件保留本地版本：`BeastAreaHandler/Helper`、`GuildHandler`、`MineHandler/Helper`、`SwordTowerHandler`（本地均已有更新实现，本地文件更大且带 r1~r228 修复）。
- 删除分支重复副本（避免重复类型/重复协议/两套行会实现）：`Models/BeastAreaStateInfo.cs`、`Game/SilentSoul/SilentFbHelper.cs`、`Game/SilentSoul/SilentFbHandler.cs`、`Game/Role/RankingHandler.cs`、`Game/Setting/KeyboardHandler.cs`、`Data/Protocol/Generated/SilentFb.cs`、`Game/Guild/GuildWarehouseHandler.cs`、`Game/Guild/GuildRedBagHandler.cs`。
- 未注册的分支旧重复 Handler（与本地同协议号/本地更新实现冲突，源码文件保留但不注册）：
  - `RegisterAiAssistHandlers`（80/168~170 与本地 `RegisterAIAssistHandlers` 冲突）；
  - `RegisterFbEntityInfoHandlers`（1/100 与本地 ReliveSysFb 冲突）；
  - `RegisterReliveTreasureHandlers`（32/101~103 与本地 ReliveSysFb 冲突）；
  - `RegisterPushTowerHandlers`（94/* 与本地 CrossTower 冲突）；
  - `RegisterSwordTowerCollectHandlers`（1/84,1/86 与本地 WarSoulCollect 冲突）；
  - `RegisterOreHireHandlers`（49/6~9 与本地 DimensionLode 冲突）；
  - `RegisterLandGiftHandlers`（27/90 与本地 MainLandGift 冲突）；
  - `RegisterSwordTowerHandlers`（分支 add-add 旧版本地未采用）。

## 3. 验证证据
- 构建：`C:/Users/Administrator/AppData/Local/Temp/opencode/gh-merge-20261224/build-stage2j.log`（0 错误，13 警告）。
- 启动日志：`D:/Tianzun/src/WebGame.Server/bin/Release/net10.0-windows/Log/Log_20261224.txt`，11:10:44 “服务已启动：http://127.0.0.1:18080”；自启动后 badCount=0。
- 进程/端口：`WebGame.Server` PID 25516，监听 127.0.0.1:18080；MySQL 3306 监听（PID 11156）；9237/9420/9510 无监听。
- API：`check-api-merge.cjs` 输出 `{"total":37,"ok":37,"failed":[]}`。
- DB：见 `D:/Tianzun/analysis/9377/gh-merge-20261224/db-final.json`（3 行/208010 字节；4 账号）。
- 上传准备：
  - 源码补丁：`D:/Tianzun/analysis/9377/gh-merge-20261224/local-progress-20261224.patch`（7,895,432 字节，571 文件，+137783/-1356）。
  - 源码清单：`D:/Tianzun/analysis/9377/gh-merge-20261224/upload-manifest.json`。
  - 本地 Git 仓库：`D:/Tianzun/gh-upload-repo/TZCQ_H5_WebGame`（`main`=上游 42c2cca 快照，当前分支 `local-progress-20261224`；补丁已在独立 clone 上 `git am` 成功，结果树与分支一致）。
  - 不含 config.ini、bin/obj、captures/analysis、数据库存档、日志、游戏资源。

## 4. 已知限制与后续
- 未做全量玩法回归/延迟压测（用户明确要求暂停自动修复/线上挂机）。
- 共享冲突文件以本地修复为基底+兼容补齐，分支在冲突文件内重写的部分业务文案/UI逻辑未逐行融合；新玩法 Handler 已注册但未逐项协议实测。
- 公共状态表注意：首次启动因清空后重建公共状态表触发了 MySQL 首次建表重试（GuildPublicInfo 第 2 次、SilentFirstPublicInfo 第 3 次启动才初始化完成）；同时清除了一个过期 `ImperiumPublicInfo` 提交指针（其快照不匹配）。当前运行正常。后续若重启出现公共状态凭证不匹配，可按 `reset-guild-public-state.cjs` 清理 Guild/SilentFirst 公共表与提交、并删除过期 `ImperiumPublicInfo` 提交后重启。
- GitHub HTTPS 推送仍缺认证；待用户安装 GitHub Desktop 后，用 GitHub Desktop 添加 `D:\Tianzun\gh-upload-repo\TZCQ_H5_WebGame`（含 .git 的仓库根，不是 src/WebGame.Server），登录自己的 GitHub 账号，发布/推送到 fork 并创建 PR；或提供有 repo 权限的 PAT/SSH 后由脚本 push。
