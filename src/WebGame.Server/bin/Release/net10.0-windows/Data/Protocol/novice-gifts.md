# 新手豪华礼包：协议与配置依据

本文只记录已经核对的固定客户端与历史通信。正式服物品 UID、角色属性和绝对时间仅作证据，不作为本地角色状态回放。

## 固定来源

- 主会话：`captures/session-20261122-192801-dc137c20/websocket.jsonl`，下文行号从 1 开始。
- 固定主包：`captures/objects/95/9589ea2b96a06fcff0190e214b810ad210505ecf9a4909e9cb911628e846cf03.js`。
- 原配置：`analysis/baidu-121549018/decoded-config/tables/*.json`。
- 客户端模块：`SmallFuncSys`（466969）、`OpenServerAwardPanel`（675676）、`OpenServerRwItem`（897419）、`UserTask`、`TaskState`（174964）、`ExperienceCardCC`、`RecycleCC`、`DropCC`。

## 新手任务与 NPC

`ChangeJobBaseConfig.firstMainTaskGiftId=1` 指向 `AchievementTaskConfig["1"]`：

| 字段 | 原配置 |
|---|---|
| achievementId / taskId | 1000 / 100001 |
| sysId | 1054 |
| name / desc | 领取豪华礼包 / 领取豪华大礼包 |
| type / achievementType | 32 / 0 |
| target / isFirst / isJobTaskFirst | 3 / 1 / 1 |
| control / controlTarget | `[10]` / `[[90080,0]]` |
| awardList | `[]` |

任务奖励为空；三份礼包通过独立领取协议发放，不能在任务领奖时重复发物。

`NpcBaseConfig[90080]`：名称“送福小仙”，`showSysId=1054`、`controlTarget=[220]`、`location=[50003,7003]`、`avatar=131159`。`OpenSystemConfig[1054]` 的开放等级为 1。

主会话初始化：

| 行号 | 协议 | 有效字段 |
|---|---|---|
| 1056、1057 | S0/40、S0/83 | 开放系统 1054 |
| 1269 | S0/68 | 全量开放系统列表包含 1054 |
| 1366 | S80/112 | 已领取位图 0 |
| 1406 | S9/5 | 成就列表包含 `[1000,100001,0,0]` |

## 三档领取协议

`SmallFuncSys.sysId=PackageID.SmallFunc=80`，注册 112：

- C80/112：`int32LE tier` + 游戏字符串 `code`。
- 字符串：`uint16LE UTF8字节数` + UTF8 字节 + 结尾 `00`；本次口令长度为 7，正文共 14 字节。
- 档位为 **1、2、3**；不是配置数组的 0、1、2。
- S80/112：单个 `int32LE openGiftState`；没有返回码字段。
- `isGetGift(tier)` 调用 `bitIsOne(state,tier)`，因此领取位是 `1 << tier`。
- 合法状态观测为 **0 → 2 → 6 → 14**。

| 请求行 | 请求 | 回复行 | 位图 |
|---|---|---|---|
| 2784 | tier=1，VIP6666 | 2791 | 2 |
| 2793 | tier=2，VIP7777 | 2799 | 6 |
| 2800 | tier=3，VIP8888 | 2806 | 14 |

`MiscConfig.openGiftCost=["VIP6666","VIP7777","VIP8888"]`。奖励从 `MiscConfig.openGift[tier-1]` 筛选：客户端 `filterAwardByJobAndSex` 使用当前角色职业与可选性别限制，不应将三个职业分支同时发放。

280310虽然名为“1000级直升丹”，真实useType8/useArg685开启在线泡点，
每秒十万经验到1000级停止；不是useType4的一次性直接设级，服务端复用已接通的泡点流程。

`OpenServerAwardPanel.showLeaveWarn()` 在关闭面板时可能自动补发所有尚未领取的档位请求，再发送任务领奖 C9/3。因此领礼包与任务领奖均须校验幂等。

重登 S80/112（例如行 77946、80485、95240）均为 14。现有会话没有“同账号不同新角色”的对照；本地按角色保存领取状态是本项目的明确选择，不能声称已证明原服账号级或角色级范围。

## 配置奖励与实录物品

| 档位 | 通用配置奖励 | 职业分支 |
|---|---|---|
| 1 | 270128×1、500009×128、100032×1、205001×1 | 三职业相同 |
| 2 | 270126×1、500009×328、280310×1、207001×1 | 三职业相同 |
| 3 | 270183×1、500009×648、技能书×1、204001×1 | 战士1260038；法师1260042；道士1260046 |

本次实录角色为战士、男性；新增道具均 `bag=1`、`bind=0`。

- 第 1 档行 2785—2789：270128、500009×128、**381229、381337**、205001。
- 第 2 档行 2794—2797：270126、500009 堆叠总数 456、280310、207001。
- 第 3 档行 2801—2804：270183、500009 堆叠总数 1104、1260038、204001。

100032 是“[福利]紫霄剑客”的展示模板，`useType=0`。实录没有直接发放 100032，而是展开为：

| 道具 | 名称 | ItemConfig.useArg | ZhuangBanId |
|---|---|---|---|
| 381229 | [福利]紫霄剑客々甲 | `{id:216}` | 216 |
| 381337 | [福利]紫霄剑客々剑 | `{id:259}` | 259 |

两件道具 `useType=37`，`ItemConfig` 与对应 `ZhuangBanId` 没有职业、性别限制；外观配置包含三攻属性与 `autowear=1`。其 `cost` 反向引用对应道具。没有证据把它们当成普通单职业装备。

对全部解码配置做严格数值等值检索，未发现 100032 到两件实物的通用展开表；固定主包也无这三个 ID 的硬编码。此映射只能记录为**有来源的礼包实录展开规则**，不可伪称通用配置算法。法师、道士实发是否完全相同没有独立实录；采用通用两件是依据现有配置无职业/性别限制的本地适配边界。

礼包奖励仍先交付实物；装扮道具后续通过统一道具入口激活衣柜，激活、幻化和属性已接通，
准确配置覆盖、获取依赖及未确认表现字段见[装扮清单](../../Game/Dress/APPEARANCE.md)。

S3/3 普通物品正文为 104 字节：外层 bag、ItemData、末尾三个 int。普通礼包奖励末尾 `[1,0,0]`，衣剑两件为 `[1,0,1]`。不要复用抓包 UID。

## 任务进度与结束

S9/7 格式为四个 int：`achievementId, taskId, state, value`。

| 行号 | 数据 |
|---|---|
| 2790 | `[1000,100001,0,1]` |
| 2798 | `[1000,100001,0,2]` |
| 2805 | `[1000,100001,1,3]` |
| 3062 | C9/3：`[1000,100001]` |
| 3063 | S9/7：`[1000,100001,2,3]` |
| 3064 | S9/7：`[1000,100001,3,3]` |
| 3065 | S9/7：`[2800,280001,0,0]` |
| 3066、3067 | S0/40、S0/83：951 |

客户端 `TaskState` 的真实定义：`ing=0`、`canGet=1`、`yetGet=2`、`finish=3`。

`UserTask.doUpdateData` 在 state=2 时从 `achievementList` 删除旧项；后续 state=3 会重新建立终结条目并更新主任务 `taskTrace`，`isAllMainTaskFinished()` 依赖 finish=3。必须根据上述实录处理状态，不能把 2 与 3 视为相同字节。

100001 配置没有 `nextId`。280001 是独立任务族：`achievementId=2800`、`sysId=951`、`isFirst=1`、`type=114`、`achievementType=61`、`param=92320`，名称“查看职业介绍”。上述后续开放只证明这条新手链的实际行为，不能据此实现所有任务 `id+1` 或通用自动开启。

重登 S9/5（行 77987、80528、95281）已不含 100001。首次全列表排除已领任务符合实录；全新客户端没有 `taskTrace` 时，`isAllMainTaskFinished()` 返回 true。状态 2、3 连续发送用于本次在线领奖的终结，不要求每次重登重新回放。

## 特权卡使用与属性

道具使用 C3/14 真实正文：

`double UID, double 扩展值, int count, int roleId, int bag, int 剩余批次`。

本次均 `count=1, roleId=0, bag=1, 剩余批次=0`。物品删除 S3/4 后发送 S3/36：

`int id, double endTime, int num`。

| 物品 | 实录行 | 特权 id | endTime | num |
|---|---|---|---|---|
| 270126 自动拾取 | 2809 | 5 | 1953027088 | 0 |
| 270128 自动回收 | 2820 | 7 | 1953027089 | 0 |
| 270183 五倍攻速 | 2833 | 391 | 2268387090 | 0 |

行 1261 S0/14 的 protobuf 时间为 1795347069；三次激活相距该服务器时间约 19、20、21 秒，以上期限分别等于激活时间加 **5×365天、5×365天、15×365天**。名称“永久”不代表 wire 发送 0 或无限值。绝对 endTime 不能固定回放。

`TeQuanConfig[5].specAttr=[{type:5,value:1},{type:8,value:1}]`；`TeQuanConfig[7].specAttr` 为 3、4、6 各 1。行 2811、2822 的 S0/62 对应这些特权属性汇总。

卡使用周边没有新增 S0/80 或 S0/81。两协议由 `EntitySys` 单独维护 `privilegeMap`，与 `specialAttrMap`、`ExperienceCardCC.dataMap` 是三套不同的客户端字段。当前固定主包中实际卡状态来自 `ExperienceCardCC.checkActive(id)`，直接检查 `dataMap[id]`；不能为卡 391 凭空补一个特殊属性，也不应将卡编号写入 S0/80 的特权属性映射。

`TeQuanConfig[391].specAttr=[]`，道具说明写攻速加成 500%。实录属性：

- 行 1916 S0/8：属性 73=2500、74=40000。
- 行 2834 S0/8：属性 73=5000、74=90000。
- 行 2835 S0/24：同图实体属性 73=5000。

这些是原服角色前后最终值，不是通用增加值或裸属性；不得直接将最终 5000 加到本地面板。攻速实现必须明确区分本地公式与实录证据。

本轮本地数值规则：391 作为唯一来源在完整重算时增加属性 73 的 2500、属性 74 的 50000，即采用本次激活前后差分；不补齐原服角色其余未知属性来源。这是证据支持的本地简化，未证明是所有原服角色的完整公式。重复使用、重登与换装必须按已激活状态重建该来源，不能在最终面板反复叠加。

客户端攻速依据：

- `AttributeType.atAttackSpeed=73`；当前固定主包的该枚举未给属性 74 命名，不能将 74 猜成攻速百分比。
- 实体 `getPublicCd()` 返回 `1000000/(属性73||1)` 毫秒。因此 2500 对应 400ms，5000 对应 200ms。
- `UserSkill.sendUseSkill` 在技能 `noPublicCD` 不为 1 时调用 `updatePubCd`；其截止时间为 `Date.now()+公共CD-1000/60`。
- `WaitPublicCd` 行为节点等到截止时间才继续；角色攻击动作播放速度取 `属性73/1000`。
- 属性 74 作为实录已确认但语义未确认的数值同步，不参与本地已确认的公共 CD 公式。
- `UserSkill.updateRoleSkillCd` 使用技能实例 `.cd`，缺少时使用 `SkillsDescConfig[desc].cd`，乘当前技能冷却缩减后直接计算 `Date.now()+cd`；没有秒转毫秒乘数。该专属冷却不减一帧。服务端公共冷却对齐客户端提前量时，应只调整公共分支，再与专属冷却取最大值。

## 自动拾取与回收前端链

`SpecialAttrType`：`autoRecycle=3`、`pick=5`、`recycle=6`、`store=8`。

- `DropCC.isCanAutoPick` 允许地图固定自动拾取，或 `specialAttr.pick>=1`；`autoPick → readyPick → delaySendPick → sendPick` 复用 C1/65：`ushort count` 后 `int` 地面编号列表。模块 556354 的 `sysId=PackageID.Guanqia=1`，不是默认系统 0。
- `RecycleCC.onSpecialAttrChange` 首次获得自动回收会发送 C3/10：`int 1`；行 2826 请求与 2831 回复均为该值。S3/10 读取 int，启动配置周期的前端检查。
- 真正自动回收还需要 `autoRecycle>=1` 与 `recycle>=1`，并按背包容量和筛选条件选择物品；不能把卡激活时直接删除所有装备当自动回收。
- `RecycleCC.sendRecycleToServer` 发 C3/9 protobuf：`{bagType,sort,items,param}`，每批最多 50 项；使用既有回收规则与服务端经济事务。
- 主会话行 52553、52554、52555 的实际 C3/9 都是 `bagType=1, sort=0, param=0`，每批 50 项。每项只含 `awardItemProto.uid`（field 1，double）与 `count=1`（field 4）；`type`、`id` 均未编码。必须按真实 UID 查询服务端物品，不能要求请求带配置编号，更不能把未出现的默认 id=0 当配置编号回收。
- S3/11 初始化回收筛选，S3/55 更新单项筛选；未知筛选或回收奖励应单独保留缺口，不猜字段。
