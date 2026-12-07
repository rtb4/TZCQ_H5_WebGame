# 刀荡乾坤

- 固定客户端 `DaoDaoQianKunCC`、`DaoDaoQianKunPanel` 和 `DaoDaoQianKunRp` 使用
  `C/S80/150` 查询/激活全量、`C80/151` 的 `id/way` 激活；没有 `S80/151`。
- `way=1` 按 `DaoDangQianKunConfig.cost` 消耗对应名刀物品；`way=2` 校验
  `enIndex` 对应官职的独立激活事实及 `recharge`（存在时）。
  第10把使用 `TotalCardAmount + TotalItemAmount`，与官职仅计游戏真充不同。
- 按用户确认的本地规则：十把名刀的普通属性及特殊属性16～19全部累加。
  特殊属性不能混入普通属性16～19所在的战斗命名空间。
- 激活键为 `blade:active:{id}`；收益键为 `blade:day`、
  `blade:daily-yuanbao`、`blade:daily-talisman`，继续保存于角色JSON。
- `BladeHelper.ApplyKill` 只在真实有效敌对怪物死亡的角色候选内调用，调用方负责排除
  图腾、召唤物、守卫等非正常击杀收益目标，并复用同一死亡代次的领取键。
  日累计和奖励一起保存，真人记入货币，机器人记入离线待领区。
- 杀怪范围依据：固定主包模块478040的面板只展示 `specAttr`，固定皮肤
  `0cb9ebc8a091f004ce7591592d1245bd1dc65eee96052bc40ffdb641ebdc107e.json`
  的 `DaoDaoQianKunPanelSkin` 没有额外怪物类别要求；
  `AttrPowerConfig[2][16..19]` 仅说明杀怪收益和每日上限，
  `DaoDangQianKunConfig` 没有怪物类别或场景筛选。因此普通怪、BOSS、精英、
  至尊及专属副本中的有效敌怪均纳入，不能仅按精英或至尊发放。
  排除图腾、守卫、召唤物、镖车及采集物是本地有效敌怪约束，不能视为UI明文。
- 类型依据：固定主包模块727368的 `MonsterType` 中，0普通、1BOSS、10首领、
  11精英、16神BOSS、21仙普通、22仙BOSS、24至尊、25场景PK怪属于敌怪；
  3召唤、6场景物、8灵体、9剑魂、12守卫、13镖车、14宠物、18采集不作为名刀收益目标。
  类型25是配置怪物而非真人角色，不能因名称含PK误排除；国战图腾须按准确配置另行排除。
- UTC+8自然日切换时，查询旧日账本得到零，下一次有效击杀才在候选内重置并保存；
  不新增全服日收益循环。日上限是累计所有已激活名刀的17/19，末次奖励裁剪至剩余额度。
- `S0/67` 为 `double entityHandle,int specialAttrType,int gained,int dayTotal`。
  类型16对应元宝1，类型18对应灵符33；登录实体就绪及既有跨日同步发送零新增的日累计。
  离线机器人个人发包沿统一入口跳过，不能将离线待领收益再次计入真人余额。

## 静态接线要求

- 注册 `RegisterBladeHandlers`。
- 登录/重登调用 `SendBladeStateAsync`，实体创建后调用 `SendBladeDailyStateAsync`。
- 提交通知调用 `SendBladeChangesAsync`；既有日界通知调用 `SendBladeDailyStateAsync`。
- 属性重建调用 `BladeHelper.Validate`、`Attributes`；特殊属性汇总调用 `SpecialAttributes`。
- 普通、特殊副本和离线机器人的真实有效敌怪死亡结算候选调用 `ApplyKill`，不可在
  恢复已提交死亡的客户端表现分支再调用。

## 手工验收

1. 十把逐项验证材料、对应官职和第10把充值门槛；重复激活不扣材料。
2. 每激活一把，核对常驻面板和特殊属性累计，重登保持。
3. 验证真实击杀即时收益、元宝/灵符飘字、末次截断及达到日上限后不再发奖。
4. UTC+8跨日及重登恢复日累计；机器人收益进入待领区，真人接管后可领取且不重发。
5. 验证非法编号/方式、PB缺少必填/重复标量、保存失败和结果不明时不重复结算。

未编译、运行、测试或连接数据库；日收益的真实死亡接线由主代理统一整合。
