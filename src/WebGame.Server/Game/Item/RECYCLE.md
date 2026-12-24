# 背包回收

## 协议与奖励

固定客户端 `RecycleCC` 使用 `C/S3/9` 处理回收；请求含容器、整理标志、参数及物品实例引用。客户端没有自动/手动来源字段，服务端按显式UID处理，不推断调用来源。普通回收仅接受配置开放的容器1（背包）和8（已激活乾坤袋）；`param=1` 还须验证系统924、仙玉配置物品、对应成长/图鉴激活事实和显示奖励一致。`param=1001` 仅用于容器18的周天星盘结果。

基础奖励取 `ItemConfig.recycleRewards`。普通回收的特权35有效时，额外组读取 `secRecycleRewards` 的配置原值并与普通奖励分开发送；没有从文案推导倍数或概率。刻印回收加成只作用于基础组元宝奖励，额外组保持原值。仙玉页使用独立140项目录，不要求其物品存在于普通回收选择目录中。扣物、发奖和可选整理在同一角色候选快照内完成。

## 快速回收选择同步

`C3/11` 正文为 `flag/type/index` 三个int，索引为 `ItemRecycleConfig.itemList` 一基位置，零表示整类。`S3/11` 全量及 `S3/55` 单项回包沿固定客户端 `Math.floor(index/33)` 分组、`bitIsOne(mask,index-1)` 的有符号位移规则编码，不能改成每32项一组。位图裁去尾部零，空类别只发送 `[0]`；客户端全量解码会把 `[0,0]` 误判为已选择，原先40项类别取消后重新勾选的问题来自这里。

固定主包模块418120 `BagRecycleSubItem.onTap` 在勾选回收整类后，无条件附带同编号的熔炼整类取消；模块310867反向操作相同。两份目录不完全相同，仅当 `flag=0、index=0` 且编号实际存在于对方目录时，本方不存在的类别取消作为幂等空操作接受。未知目录编号、未知类别勾选和未知单项仍拒绝；实际扣物、奖励及互斥物品规则保持不变。

手工验收：在快速回收中对低阶8项类别、40项阶数类别、其他装备及道具类别分别勾选和取消，关闭重开及重登后核对；展开逐项检查第1、31、32、33和末项；普通回收和熔炼互斥勾选后核对两侧显示，确认不再出现“熔炼类别配置不存在”。

## 自动候选保护

`RecycleHelper.CanAutoRecycle(role, config, item)` 是纯判定，不扣物，也不判断请求来源，供将来的自动候选路径复用。它检查回收类别、基础奖励、`recycleCond`、`retainNum` 任务保留及装备位置最高品阶保护。手动回收只受容器、实例、类别和奖励配置等基础校验；客户端对 `recycleCond` 的确认框允许用户坚持回收，服务端不能将其升级为手动硬拒绝。

固定客户端源码确认 `recycleCond` 未满足时从自动候选排除；`retainNum` 在其任务条件未完成时，按主背包同编号列表中前N个实例保留。未识别的保留任务条件采取保守保留。最高品阶保护是本地保守近似，尚未复刻客户端基于完整属性评分的 `isBestEquip`，也未复刻兵器图鉴、圣物未激活、兽域专属、星盘套装、宠物装备、神装优质属性等依赖专属客户端系统状态的全部筛选。

**当前缺口：**服务器没有自动提交来源标记，`CanAutoRecycle` 还未由服务端自动候选调度器调用；`C3/9` 里的显式UID请求不能可靠区分自动或手动。因此当前执行handler不会套用自动保护，也不会误拒用户手动提交。需要接通自动候选时，应在构造请求前调用该判定；若要在服务器执行期强制二次验证，协议还需有可信的来源边界，不能仅凭客户端可伪造标志区分。

协议依据：固定主包 `captures/objects/95/9589ea2b96a06fcff0190e214b810ad210505ecf9a4909e9cb911628e846cf03.js` 的 `RecycleCC.checkItemCanRecycle`、`checkItemSave`、`checkSaveCond`、`sendActAutoRecycle`；配置依据为固定快照 `ItemConfig`、`ItemRecycleConfig`、`BagCapacityConfig`、`XianYuRecycleConfig`。本说明不表示已完成编译或客户端实机验收。

## 2026-12-20 第87轮：魂印专用容器20回收/自动回收（PrimordialSoulRecycle）

- **客户端依据**：`RecycleCC`（模块344856）`sendRecycleToServer(items, bagType=20, param=0)`，`PrimordialSoulRecycle`（模块244303）`onRecycleTap` 调 `sendRecycleToServer(e, BagType.PrimordialSoul)`；`PrimordialTotemSys`（模块753308）`initLogin`/`setAutoRecycle` 读取客户端设置 `ClientDataKey.primordialSoulAutoRecycle=369`，以 `BagBaseConfig.autoRecycleCD=1s` 计时器每秒执行 `RecycleCC.sendActAutoRecycle(BagType.PrimordialSoul, false)`，遍历 bag20 后被选类别（`typeRecycleDataMap[type].flag` 由 S3/11 位图驱动）并发送 `C3/9 {bagType:20, sort:0, items, param:0}`。`RecycleCC.checkItemCanRecycle` 对 `EquipTypeEnum.tutengEquip=40`（魂印 ItemDescConfig.equipType=40）在类型判断前直接放行；`EquipRecycleType.TuTem=85` 不包含魂印类别。
- **配置依据**：`PrimordialBaseConfig.bagRecycleType=[4145,4146,4147,5151]`；`ItemRecycleConfig[4145]` 蓝色魂印 150103..150108、`[4146]` 紫色 150203..150208、`[4147]` 橙色 150303..150308、`[5151]` 红色 150401..150408，`cond=[[{type:3,value:1}]]`（个人开放日≥1）；对应 `ItemConfig.recycleRewards` 分别 150902×300/500/1000/8000；远古 150501..150508、永恒 150601..150608 无 `recycle`/`recycleRewards`，不在回收目录。
- **服务端改动**：`RecycleHelper.Apply` 允许 `bag=20` 且仅 `param=0`（`offline` 与 `param=1/1001` 仍拒绝），并在普通类别校验处要求 bag20 物品 `BagHelper.IsPrimordialSoulItem` 且类别属于 `PrimordialBaseConfig.bagRecycleType`；`StorageHelper.Sort` 新增 `RequireSortContainer` 允许魂印袋20整理（C3/9 sort=1），普通移动入口仍不放开容器20。`C3/11` 选择/取消、S3/11 全量、S3/55 单项与登录 `SendRecycleStateAsync` 已遍历全部 `ItemRecycleConfig`（含 4145/4146/4147/5151），复用现实现；`RecycleHandler` 同连接幂等与 S3/9 奖励发放不变。
- **范围说明**：`RecycleHelper.CanAutoRecycle` 仍仅用于离线挂机待领转换（bag 1/8），不把在线魂印袋20纳入离线自动回收；魂印自动回收由客户端 `primordialSoulAutoRecycle` 本地设置每秒驱动 `C3/9 bag=20`，服务端不读取客户端本地设置。实测证据见 `analysis/9377/primordial-r87-20261220/` 与 `analysis/9377/primordial-soul-recycle-r87-verification-20261220.json`。
