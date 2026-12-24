# 登仙台（客户端系统1 Guanqia / 132·133·134）

## 现象
- 面板右下红字「今日剩余次数：undefined/NaN」。
- 右侧「BOSS信息」整块空白，没有「剩余血量 / 当前归属 / 上次归属」三行。
- 左侧 1~9 层页签只有黑圆，没有 BOSS 头像。

## 根因（客户端取证）
固定主包 `AscentPlatformCC`：

1. `initLogin()` 和面板 `open()` 都会 `sendAscentPlatformInfo()` → `sendPb(132,{})`；
   `postAscentPlatformInfo(t)` 只做 `this.belongCount=t.belongCount; this.itemCount=t.itemCount`，
   面板 `lblCount = belongCount + "/" + (itemCount + AscentTerraceBaseConfig.dailyCnt)`。
   服务端此前**从未注册 1/132**，两个字段恒为 undefined，所以拼出 `undefined/NaN`。
2. `requestBossRelive()` → `sendAscentPlatformBelong(index,bossId)` = `sendPb(133,{index,monsterId})`，
   回包 `postAscentPlatformBelongData` 存进 `belongData[index]`；
   `getMonsterDescData()` 开头 `if(!i) return []` —— 没有 133 回包就整块空白。
   有回包后按 `desc` 模板填：`$$[0]=hp%`（0 时显示「已死亡」）、`$$[1]=belongName`、
   `$$[2]=lastBelongName`、`$$[4]=openStr`。
3. 层页签头像：`AscentPlatformTab.dataChanged` 里
   `icon.source = RES_DIR_MONSTER_HEAD + t.icon + ".png"`，`RES_DIR="res/"`，
   即页面相对地址 `res/monsterHead/monhead5013.png`。采集索引里这些散图都在 `/h32/0/res/...`，
   本地没有 `/res/**` 路由 → 404，Image 取不到纹理，只剩圆形底框（黑圆）。
4. `sendPb(134,{index})` 是「购买次数」窗口确认后的个人专属层入口，服务端也没有注册。

## 改法
- 新建 `Data\Protocol\ascent-platform.proto`（proto2，命名空间 `WebGame.Server.AscentPlatformProtocol`），
  字段号逐条取自客户端静态编码区：`s2cAscentTerraceInfo{belongCount=1,itemCount=2}`、
  `c2sAscentTerraceBelong{index=1,monsterId=2}`、
  `s2cAscentTerraceBelongInfo{lastActorId=1,belongActorId=2,index=3,monsterId=4,hp=5,lastServerId=6,belongServerId=7,lastBelongName=8,belongName=9}`、
  `c2sAscentTerracePerson{index=1}`；`WebGame.Server.csproj` 按 ranking.proto 的写法接入生成。
- `Game\AscentPlatform\AscentPlatformHelper.cs`：
  - 次数口径与客户端一致：`Left = 免费剩余 + 个人专属令数`，`总数 = ItemCount + dailyCnt`，
    所以面板显示 `1/1`（每日 1 次、无令牌）。
  - 免费已用记在 `Counters["ascent-platform:public-used"]`，按 UTC+8 自然日（`ItemUseCountHelper.CurrentDay()`）滚动；
    免费次数用尽后，公共层入场改扣 1 枚 `10098 登仙台·个人专属`。
  - 令牌只统计主包/快捷栏/乾坤袋/万界（bagType 1/2/8/19）且未穿戴的堆。
- `Game\AscentPlatform\AscentPlatformHandler.cs`：
  - `1/132`：回包 + 日志 `登仙台次数[来源]：剩余 N（免费剩余 a/daily + 个人专属令 b）`。
  - `1/133`：按 index 取 `AscentTerraceConfig` 的 fbId/sceneId，从实体表取该 BOSS 实体，
    回 `hp = ceil(Hp*100/HpMax)`（无实体回 0=已死亡）；名字为空时客户端显示「无」。
  - `1/134`：校验层号 → 扣 1 枚 10098 → 传送到 `AscentTerracePersonConfig.fbId`（406101~406109，
    场景号取 `InstanceConfig.scenes[0]`）→ 重推 1/132。
  - `TryEnterAscentPlatformAsync`：公共 9 层（406001~406009 / 305001~305009）走通用 1/68 时拦截，
    校验条件、同图直接放行、扣次后传送并重推 1/132；挂在 `MapHandler` 的 `TryEnterSmiteTempleAsync` 之后。
- `Network\PacketHandlerHelper.cs` 增加 `RegisterAscentPlatformHandlers()`；
  `Game\Role\RoleHelper.cs` 登录串在 `SendSmiteTempleStateAsync` 之后补 `SendAscentPlatformStateAsync`。
- `Game\Item\ItemUseHelper.Registry.cs`：`useType 82` 由占位改为提示「请在登仙台面板选择层数后点击前往击杀」，
  避免双击 10098 时报「分支已预留」红字（真正扣令牌发生在 1/134 与公共层入场）。
- `WebService\WebServiceEngine.cs`：新增 `/res/{**file}` 与 `/map/{**file}` 两个同源路由，
  转发到 `/h32/0/res/**`、`/h32/0/map/**`，修掉 `RES.getResByUrl` 走页面相对地址时的散图 404（黑圆、地图图集）。

## 验证
- 编译 `dotnet build -c Release --no-restore`：0 错误、14 警告（基线）。
- 重启 pid 11940，`Get-NetTCPConnection -LocalPort 18082` 监听一致。
- 实机日志（`Log_20261220.txt`）：
  - `[02:53:37] 登仙台次数[登录]：剩余 1（免费剩余 1/1 + 个人专属令 0），角色 逍遥`
  - `[02:48:05] 登仙台次数[面板刷新]：剩余 1（免费剩余 1/1 + 个人专属令 0），角色 逍遥`
  → 面板应显示「今日剩余次数：1/1」。
- `Invoke-WebRequest http://127.0.0.1:18082/res/monsterHead/monhead5013.png`（带同源 Referer）返回
  `200`、`4226` 字节，与 `resource-table.json` 里 `/h32/0/res/monsterHead/monhead5013.png` 的对象长度一致。
- 刷怪：`OpenAllInstances` 下 `AddMinMapSeed` 已对 `InstanceConfig` 全量补种，
  406001~406009 有 44001~44009、406101~406109 有 44101~44109（60 秒本地重生）。

## 仍需实机确认
- 打开登仙台面板后右栏是否出现「剩余血量：100%」三行（对应日志 `登仙台层详情：第N层 … 血量100%`）。
- 左侧页签头像是否恢复（日志里 `/res/monsterHead/*.png` 应改为 200）。
- 「购买次数」→ 134 需要角色持有 10098；无令牌时应提示「缺少登仙台·个人专属」。
