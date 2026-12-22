# 排行榜协议（系统 18）

来源：固定主包模块 `147682`（`e.Rank`，`PackageID.Ranking=18`）。
18/1、18/2、18/4、18/5、18/8、18/15、18/16 是**小端顺序二进制**；只有 18/14 用 protobuf
（`Data/Protocol/ranking.proto`）。

## 上行

| 子号 | 客户端函数 | 正文 |
| --- | --- | --- |
| 1 | `sendGetRankingData(type)` | `short rankType` |
| 2 | `sendGetPraiseData(type)` | `short rankType` |
| 3 | `sendPraise(rankType, roleId)` | `int rankType`、`double roleId` |
| 6 | `sendFlower(type, a, b)` | `double type`、`int`、`int` |
| 14 | `sendBestPlayerData` | protobuf 空消息 |
| 15 | `sendGetLikeInfo` | 空 |
| 16 | `sendLike(id, count)` | `double id`、`int count` |

## 下行

`18/1 postRankingData` = `short rankType` + `RankModel`
`RankModel` = `short count` + `count × 数据项` + `short selfPos`（自身名次，0 表示未上榜）

数据项分两类，由 `getRankModel` 按 `RankType` 选择：

- `RankDataLevel`（type 1 等级榜）
  `short pos`、`double roleId`、`string player`、`int level`、`int job`、`int thunderLevel`、
  `int swordLv`、`int jobInherit`、`int zsLevel`、`int pfVip`、`string guildName`、
  `int createWorldLv`、`int destroyWorldLv`、`int ascensionLv`
- `RankDataAttr`（其余类型）
  `short pos`、`double roleId`、`string player`、`int level`、`int zsLevel`、`int serverId`、
  `int thunderLevel`、`string guildName`、`double rankVal`，
  且仅当 type ∈ {3,5,7,15} 时追加 `int swordLv`、`int jobInherit`、`int pfVip`、
  `int createWorldLv`、`int destroyWorldLv`、`int ascensionLv`

`18/2 postPraiseData`：`int rankType`、`int count` + `count × {int rank, int ownTimes}`
`18/4 postAllPraiseData`：`int groupCount` + 每组 `{int rankType, int count, ...}`
`18/5 postUpdateHunt`：`int lastHuntC`、`int state`
`18/8 doGetFlower`：`int type`、`string playerName`
`18/14 postBestPlayerData`：protobuf，只读 `name`（字段号按 1 处理，待实测确认）
`18/15 / 18/16`：`int count` + `count × {double id, int count}`

## RankType 取值（客户端枚举）

`1 MAIN_LEVEL`、`2 HERO_LEVEL`、`3 MAIN_ATK`、`4 HERO_ATK`、`5 MAIN_MPATk`、`6 HERO_MPATK`、
`7 MAIN_MAGIC`、`8 HERO_MAGIC`、`9 GUILD_WAR`、`10 GUILD_WAR_SCORE`、`11 CLIMB_TOWER`、
`15 BoundaryPosLv`、`18 popularity`、`20 QiLinArm`、`26 GodBossSchedule`、`27 CrossTower`。

## 当前实现边界

- 已接通：18/1 的主角等级榜与攻击/魔法/道术榜（数据取 `RoleInfo` 与 `RoleAttrHelper` 属性面板 5/7/9），
  以及客户端页签写「火龙之心」的 15（BoundaryPosLv，榜单值为装备合成 34 族阶位，
  取 `FireDragonChainHelper.HeartLevel`，0 阶不上榜，该页第四列由客户端自己渲染成「X阶」），
  18/14 最佳玩家，18/15/16 与 18/2 下发空表避免客户端报错。
- 表头：`RankSkin2` 第四列是静态字图（`rank_img1`），面板自己的 `lvName` 被它盖住；
  `WebRoot/rank-icon-adapter.js` 把该字图藏掉、同格补一行金色文字，按页签写等级/攻击/魔法/道术/阶位，
  并把 3/5/7 的第四列从「等级串」改成 rankVal 的万/亿显示。
- 未接通：英雄榜（本服无英雄实体，返回空）、点赞次数持久化、鲜花、跨服榜、行会战榜、
  各类玩法榜（镇魔/仙府/麒麟臂等）。
- 排行奖励未发放：`TianTiRankAwardConfig`、`MartialGodRankConfig`、`GuildBossRankConfig`
  等仍需按周期结算与邮件发放，下一阶段处理。
