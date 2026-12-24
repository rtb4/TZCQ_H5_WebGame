# 行会协议（系统 37）

来源：固定主包模块 `72250`（`e.Guild`，`PackageID.Guild=37`）。
编码：`GameByteArray extends egret.ByteArray`，**小端顺序二进制**，不是 protobuf。
写入顺序即字段顺序：`writeByte`=uint8、`writeShort`=int16、`writeInt`=int32、`writeDouble`=float64、
`writeString`=`uint16 长度 + UTF8 + 0x00`。服务端用 `GameByteWriter` 对齐。

## 上行（客户端 → 服务端）

| 子号 | 客户端函数 | 正文 |
| --- | --- | --- |
| 1 | `sendGuildInfo` | 空 |
| 2 | `sendMembers` | 空 |
| 3 | `sendGuildList(keyword?)` | 空 或 `string keyword` |
| 4 | `sendCreate(icon, name, limitLv, isAuto, attrLimit)` | `byte icon`、`string name`、`int limitLv`、`int isAuto`、`int attrLimit` |
| 5 | `sendQuitGuild` | 空 |
| 6 | `sendJoin(guildId)` | `double guildId` |
| 7 | `sendApplyInfos` | 空 |
| 8 | `sendProcessJoin(roleId, agree)` | `double roleId`、`byte agree` |
| 9 | `sendChangeOffice(roleId, office)` | `double roleId`、`byte office` |
| 10 | `sendDemise` | 空 |
| 11 | `sendKick(roleId)` | `double roleId` |
| 14 | `sendChangeNotice(text)` | `string notice` |
| 15 | `sendSkillInfo` | 空 |
| 25 | `sendMyGuildInfo` | 空 |
| 31 | `sendChangeName` | `string name` |
| 66 | `sendBuildGuildCond` | 空 |

## 下行（服务端 → 客户端）

`37/1 postGuildInfo`
1. `byte inGuild`（0 = 未入会，客户端立刻返回）
2. `double guildId`、`string guildName`
3. `byte 建筑数 n` + `n × byte 等级`（`[0]` = 行会等级）
4. `int money`、`string notice`
5. `byte isAuto`、`int attrLimit`（`doAddGuildLimit`）
6. `int fireLv`、`int fireVal`（`postUpdateFire`）
7. `int changeNameNum`、`byte flagState`、`int flagIndex`、`int colorIndex`、`int logoIndex`
8. `string presidentName`
9. `SubRole`：`byte job`、`byte sex`、`int cloth`、`int sword`、`int wing`、`int wingFlag`、
   `int pos1`、`int pos2`、`int pos3`、`int deCirShow`、`byte thirteenEquipLv`
   （`wingFlag==0` 时客户端把 `wingLevel` 置 -1）

`37/2 postMembers`：`int count` + `count × GuildMemberInfo`
`GuildMemberInfo` = `double roleId`、`string name`、`double power`、`int office`、`int job`、`int sex`、
`int vipLevel`、`int monthCard`、`int contribution`、`int curContribution`、`int sevenContribution`、
`int downTime`（0 = 在线）、`int lv`、`int zsLevel`、`int locationFbId`、`int jobInherit`、`int ascensionLv`

`37/3 postGuildList`：`int count` + `count × GuildListInfo` + `byte isSearch`
`GuildListInfo` = `double guildId`、`byte guildLevel`、`byte commentLv`、`int memberCount`、`string name`、
`string president`、`int limitLv`、`int isAuto`、`int flagIndex`、`int colorIndex`、`int logoIndex`、
`int createTime`、`int power`、`int isOnline`、`int job`、`int jobInherit`

`37/4 postCreate`：`byte result`（0 成功）+ 成功时 `double guildId`
`37/6 postJoinGuild`：`double guildId`
`37/7 postApplyInfos`：`int count` + `count × {double roleId, double attack, int vipLevel, int job, int sex, string name}`
`37/8 postProcessJoin`：`double roleId`、`int result`（0 表示失败并从列表移除）
`37/9 doChangeOffice`：`double roleId`、`byte office`
`37/11 postQuit`：`double roleId`
`37/12 doUpdateGuildInfo`：`byte reason`（2 刷新总览、3 刷新成员、5 刷新申请）
`37/14 postChangeNotice`：`byte result`、`string notice`
`37/15 postSkillInfo`：`int count` + 技能项（当前下发 0）
`37/25 postMyGuildInfo`：`int myContribution`、`int myTotalContribution`、`int office`
`37/66 postBuildGuildCond`：`int bgRecTime`、`int bgNeedRch`

## 职位枚举（客户端 `GuildOffice`）

`MEMBER=0`、`JINGYING=1`、`TANGZHU=2`、`HUFA=3`、`ZHANGLAO=4`、`FUBANGZHU=5`、`BANGZHU=6`。

## 当前实现边界

- 已接通：总览、成员、列表、建会、申请、申请列表、审批、职位、踢人、退出、解散、公告、
  个人贡献、建会条件、技能空表。
- 未接通：行会技能（37/15~18）、建筑升级（17）、行会任务（19/20）、捐献（30~32、59）、
  宝库（60~62）、旗帜（64）、宣战/结盟（43~49）、跨服行会（33、75/76）。
- 建会暂不扣 `GuildCreateConfig.itemCost`（300003×1），入会申请队列只在内存保留，重启清空。
