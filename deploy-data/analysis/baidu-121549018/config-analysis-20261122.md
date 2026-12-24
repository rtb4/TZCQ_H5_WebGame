# 已采集客户端配置分析

分析日期：2026-11-22。对象为已采集的 h32/1402 主脚本和主配置快照。

## 结论

已确认取得物品、装备、怪物、技能、NPC、对话、商店、活动、场景、副本、传送和部分刷怪相关配置的实际内容，并导出可读取的 JSON。结论来自二进制解码和字段检查，不仅是配置名称匹配。

主配置包的 1,581 个分段全部完成结构解码，其中 1,361 份配置表、220 份字段复用映射。主包、每个解压分段和每个延迟记录均完整消费；按客户端规则恢复字段时，缺失映射引用为 0。结构完整不等于玩法语义、线上启用情况或服务端逻辑已经全部还原。

## 分类结果

数量按客户端 `GlobalConfig.keys` 指定的索引深度统计。多维表统计末层记录，单对象基础表算一条；数量不表示当前服务器全部启用，也不表示互不重复的玩法。

| 类别 | 已解码内容及数量 | 已见字段或证据 | 当前边界 |
| --- | --- | --- | --- |
| 道具 | `ItemConfig` 25,721 条 | `id`、`name`、`desc`、`quality`、`icon`、`overlayCount`、`useType`、`attrs`、`recycleRewards` 等 | 各道具字段不完全相同；物品使用的服务端处理尚未恢复 |
| 装备 | `EquipConfig` 19,192 条 | `id`、`appearanceId`、`baseAttr`、`partImg`；可按 ID 与物品表关联 | 强化、合成、套装等另有表；实际生成随机属性和结算规则需另查 |
| 怪物 | `MonstersConfig` 7,523 条 | 名称、等级、外观、属性数组、AI 编号、音效、奖励等 | 客户端属性和奖励配置不能直接当作服务端全部战斗与掉落规则 |
| 技能 | `SkillsConfig` 7,170 条，`SkillsDescConfig` 4,966 条 | 技能参数 `args`、目标类型、效果、消耗等；描述表含名称、CD、施法范围、动作、音效 | 参数表与描述表通过字段关联，条数不能相加当作独立技能数；部分单位与公式未解释 |
| 场景、副本 | `ScenesConfig` 1,418 条，`InstanceConfig` 2,152 条 | 场景名、地图文件名、进入条件、副本编号、场景列表、时限等 | 同一地图资源可供多个场景或副本复用 |
| 地图区域 | 独立 `ScenesAreaConfig.cfg` 解出 1,420 份场景区域记录 | `translator`、`born`、`safeArea`、`npc`、`scenesId` 等 | 字段并非每份记录都有；与场景表条数不同，不能据此断言缺文件 |
| 地图传送 | 区域中 135 条传送点记录；`TransferConf` 179 条规则；`NpcTransmitConfig` 32 条入口记录 | 门 ID、源场景/副本、目标场景/副本、目标坐标、入口描述 | 三种数量用途不同，不能相加视为唯一传送点数量；尚未逐门关联 |
| NPC | `NpcBaseConfig` 1,550 条；区域配置含 982 条 NPC 布置记录 | 名称、外观、描述、`controlTarget`、位置、传送参数等 | 模板数与场景布置数不是同一概念，NPC ID 可重复布置 |
| NPC 对话与界面 | `DialogConfig` 29 条；627 条 NPC 模板带非空 `desc`；`CommonNpcConfig` 581 条 | 对话正文、按钮文字、地图介绍、进入条件文案、界面跳转参数 | 已取得客户端文案和交互配置，未取得完整服务端 NPC 脚本 |
| NPC 副本入口 | `CommonNpcFbConfig` 1,976 条末层记录 | `btnText`、`fbId`、`sceneId`、`entryDesc`、`cond` 等 | 解锁与进入仍可能经过服务端验证 |
| 商店 | 16 份名称含 Shop/Store 的配置表 | 例如 `ItemStoreConfig` 16 条，`LimitStoreConfig` 215 条，`MysteryShopItemConfig` 47 条；含商品、价格、限购、消耗、刷新设置等 | 表名筛选用于定位；不能代表所有出售入口。实际库存、已购次数等为动态状态 |
| 活动 | 144 份名称以 Activity 开头的配置表；`ActivityConfig` 2,546 条 | 活动类型、入口、开放等级、起止设置、奖励、消耗等 | 数量不代表当前正在开放的活动；正式服开放与参与进度仍需服务端状态 |
| 刷怪、BOSS | 已取得多种位置、怪物编号及刷新相关配置 | 如 `FiveRegionBossConfig` 50 条、`CrossKillingFieldMonsterConfig` 21 条、`GuildFightMonsterConfig` 8 条、`BossPlazeConfig` 19 条 | 证明部分玩法的刷新信息存在，未证明取得全地图、全怪物的完整刷怪表 |
| AI、任务、掉落展示 | `AiCfgClient` 162 条；31 份名称含 Task 的配置表；另有掉落及奖励表 | 技能使用条件、任务要求、奖励、掉落展示、部分倍率等 | 展示奖励不能等同真实掉落概率；AI 配置不能替代全部服务端 AI |

## 实际样例

以下均为导出 JSON 中的实际数据；字段单位和未说明的枚举不额外推测。

### 物品与技能

- `ItemConfig[10081]`：名称“龙心残片”，`overlayCount=999999`，`quality=5`，描述用途为升级火龙之心。
- `ItemConfig[200003]`：名称“【三大陆】火龙之心々5阶”，包含 `attrs`、`addAttr`、回收奖励和表现资源。
- `SkillsConfig[10001].desc=107`，关联 `SkillsDescConfig[107]`：
  名称“普通攻击”，描述“挥动武器，造成一次物理伤害”，`cd=1`、`castRange=1`、`actionType="a"`。
- `MonstersConfig[3001]`：名称“神塔妖狮『神剑』”，`ai=12013`、`level=9999`，
  有 `attrs`、`award`、`avatar`、`bornSound`、`dieSound` 等字段。

### 场景、传送与 NPC

`ScenesConfig[7001]` 为“银杏村庄”，地图文件名 `map10076`。

`ScenesAreaConfig[7001]` 中包含：

```json
{
  "translator": [
    { "show": true, "noCreate": false, "id": 1, "posX": 14, "posY": 10 }
  ],
  "npc": [
    { "npcId": 70372, "dir": 4, "posX": 94, "posY": 64 }
  ]
}
```

这是该场景的字段摘录，只显示一个 NPC。未把原始坐标转换为像素坐标。

`NpcBaseConfig[70372]`：

```json
{
  "id": 70372,
  "name": "禁军统领",
  "desc": "新来的勇士吗？你接受了接待员的修炼了吗？\n修炼完后，赶紧前往比奇城吧！\n在那里你可以遇到大陆上的很多强者，快去吧，我还要镇守这里呢！",
  "controlTarget": ["MapEnterTipWin", 70372],
  "location": [50001, 7001],
  "transfer": [50002, 7002]
}
```

因此不仅有 NPC 图片，也有实际对白、客户端处理界面和传送参数。`controlTarget` 是客户端界面调用信息，不是服务端脚本文本。

`TransferConf[41003][41003][1]` 的目标配置：

```json
{
  "fbId": 41003,
  "doorId": 1,
  "sceneId": 41003,
  "name": "★苍穹神殿★",
  "trans": [{ "y": 81, "x": 52, "sceneId": 43003, "fbId": 43003 }]
}
```

该表是源、目标关系的证据；不是与前述银杏村庄传送点完成关联的结果。

### 商店和刷新

`ItemStoreConfig[1]` 包含 `itemId=200003`、`price=50`、`dailyCount=10`、
`viplv=0` 等字段。币种及实际购买验证尚未逐条追踪。

`FiveRegionBossConfig[31201][782001]` 包含：

- `fbId=31201`、`bossId=782001`。
- `refreshPos=[68,70]`。
- `refreshTime` 数组包含 `{week:2,time:0,round:1}`、
  `{week:2,time:600,round:2}` 等记录。暂不对星期编码和时间单位作额外解释。

`GuildFightMonsterConfig[99412]` 包含 `sceneId=12001`、`monsterId=99412`、
`x=192`、`y=169` 和 `killId` 数组。

区域配置另有 2,439 条 `born` 记录，其结构为出生点 ID、坐标等，不能直接当作怪物刷新点。

## 地图二进制

`maps.data` 成功解压并读取 360 份地图索引；每份地图分段均可解压并读取版本、格子尺寸、
地图尺寸、列数和行数。本快照地图版本字段均为 2017。

已导出 `map-index.json`。网格后续存在不同长度的扩展内容，尚未全面解释，
不能把“读出地图索引和尺寸”表述成“完整还原寻路、传送和刷怪规则”。

地图区域中的传送、NPC 和安全区来自独立的 `ScenesAreaConfig.cfg`，并非从图片猜测。

## 输出与依据

导出目录：[decoded-config](decoded-config/)。

- [inventory.json](decoded-config/inventory.json)：来源对象、每表记录数、字段集合、分段偏移和缺失引用。
- `tables/`：1,361 份恢复了字段引用的配置 JSON。
- `maps/`：220 份原始字段映射 JSON；这里不是场景地图目录。
- [ScenesAreaConfig.json](decoded-config/ScenesAreaConfig.json)：1,420 份区域记录。
- [map-index.json](decoded-config/map-index.json)：360 份地图索引与头信息。
- [extract-configs.mjs](extract-configs.mjs)：固定快照的独立提取脚本，只读取原采集对象，
  写入分析目录；使用 Node 标准库，不依赖采集器编译或联网下载。

数据导出约 172 MiB，不包含原始资源副本。每个表文件为紧凑 JSON，可使用编辑器格式化查看。

主配置源对象是 `captures/objects/8e/8e275d292b0a0a3d9b0bc625ecd69220c6d95fcaa6bdf488b7f25d52d74fdee6.cfg`，
大小 9,468,452 字节。解码依据来自主脚本模块：

- `692351`：AMF 读取、压缩包及延迟对象封装。
- `256031`：延迟记录读取。
- `353909`：配置目录、表索引深度和 `__字段` 引用恢复规则。
- `646757`：地图索引。
- `446988`：地图分段头信息。

脚本在提取前核对四个输入对象的 SHA256。全部分段解码未发生结构错误；
这不替代与正式客户端运行结果的逐项对照。导出未注入所有配置类构造器默认值，
例如 `ItemConfig` 的 `tipFrame=1`、`weight=1`、`lasting=10`、`bagType=0`；
后续用于服务端时应另行处理，不能把所有缺失字段都补成零。

本次没有执行采集器编译、启动或项目测试，没有修改原始采集数据。

## 后续可利用程度

可以以这些数据建立物品、装备、怪物、技能、场景、副本、NPC 和商店的基础数据库，
并进一步关联 NPC、区域传送点、传送目标和地图资源。

仍需单独还原：账号与角色状态、刷怪调度、实际战斗判定、完整掉落概率、
动态商店库存、活动开放与进度、NPC 交互后的服务端操作等。
当前未证明存在原服务端 NPC 脚本或一份覆盖全部地图的完整刷怪文件。
