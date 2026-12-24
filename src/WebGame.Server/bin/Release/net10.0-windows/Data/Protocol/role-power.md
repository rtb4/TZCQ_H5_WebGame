# 战斗力字段与同步

## 本服取值

不新增战斗力存档字段。使用唯一 `RoleAttrHelper.GetPower` 从重算面板提取：

| 职业 | 面板属性 | 含义 |
| --- | ---: | --- |
| 战士 | 5 | 最大攻击 |
| 法师 | 7 | 最大魔法攻击 |
| 道士 | 9 | 最大道术 |

角色列表先重建面板，因为 `RoleGameState.Attributes` 不写入 `StateJson`。
后续排行榜直接以职业对应属性排序，本次没有实现排行榜处理器或缓存。

## 通信依据

固定客户端主包：
`captures/objects/95/9589ea2b96a06fcff0190e214b810ad210505ecf9a4909e9cb911628e846cf03.js`。

| 方向 | 消息 | 字段和读取点 |
| --- | --- | --- |
| 服务端至客户端 | `255/4` | 模块425935 `loginActorProto.power`，Proto字段2、wire1、double |
| 服务端至客户端 | `0/2` | 445346 `SubRoles.postChange`调用642604 `SubRoleData.parser`；四个int后读取double power |
| 服务端至客户端 | `0/8` | 445346 `doAtt`读取角色索引、属性项后，读取尾随double赋给`SubRoleData.power` |

使用既有初始化和属性变更消息同步，不增加独立消息。历史会话
`captures/session-20261122-192801-dc137c20/websocket.jsonl`：

| 行 | 消息 | 证据 |
| --- | --- | --- |
| 66、77602、80130 | `0/2` | 单主角色、职业1，初始化power为0 |
| 1916 | `0/8` | 21项属性，5/7/9均1174，尾随power为1174 |
| 2525、2810、2821 | `0/8` | 属性项数量0，仍带尾随power 1174 |
| 2844 | `0/8` | 14项属性，5/7/9均1714，尾随power为1714 |

上述只作为布局证据；本服使用本地角色面板，不回放原服角色值。

## 客户端显示边界

模块699774定义 `atAtkMax=5`、`atMagicMax=7`、`atDaoismMax=9`。
445346 `SubRoles.getAtk`按职业选择上述属性，还累加
`RoleWinAttrConf[MiscConfig.roleAtk对应项].addAttr`；
当前 `roleAtk=[1002,1003,1004]`，三项 `addAttr` 均为 `[172]`，即神圣伤害。
850987主界面 `onChangePower`读取 `getAtk`，不是直接显示 `SubRoleData.power`。
5/7/9及相关附加属性变更通过 `postRoleAttrChange → postPowerChange`刷新。

神圣伤害172为0时，界面显示与本服职业攻击上限一致。本次保留客户端原有显示规则；
若角色存在非零172，需另外确认是否调整独立客户端适配，以保持纯职业攻击的排行榜口径。
不能把修改协议power字段当作已经改变主界面的附加计算。

## 后续排行榜依据

模块147682 `Rank`使用系统18的自定义二进制 `18/1`，请求short榜类型。
模块386020定义职业主攻击榜3、主道术榜5、主魔攻榜7；模块965666读取榜单人数、条目和自身名次。
模块512931 `RankDataAttr.parser`读取条目的double `rankVal`。
后续接入时该值直接取对应职业面板攻击上限，不需要另建战斗力字段。

本次仅静态核对源码及只读历史通信，没有编译、运行或连接数据库。
