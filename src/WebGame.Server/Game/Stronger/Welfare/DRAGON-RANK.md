# 龙宫每日排行（48/1313）

## 依据

- 固定主包 `captures/objects/95/9589ea2b96a06fcff0190e214b810ad210505ecf9a4909e9cb911628e846cf03.js`：`ActivityType4CC` 用 C25/3 请求排行，参数为活动ID与页号（此窗口固定为0）；S25/3解码 `isDaBiao, indexCurrDabiao, myRankVal, rankType, count`，后接榜行。
- `DabiaoData.prase` 普通布局为 `short pos, double id, string name, int level, int zsLevel, string guildName, int numType, int sex, int job, int serverId, int ascensionLv`。
- `analysis/baidu-121549018/decoded-config/tables/ActivityType4Config.json`：榜型1015按层数；名次门槛为40、20、15、10、10、5、5、5、5、5。48与1313均为同一规则和各自奖励表。
- 固定皮肤 `captures/objects/ae/aec04cd9c7bf8031d28aa601ded8748932cb1e21b96915ec59818af2d21b82e6.json` 的 `ActType4Skin8` 明示“当日抽奖800次可无视排名，必定获得第一名奖励”；数字显示关联46/1311的每日探宝次数。
- 当前皮肤没有上期按钮或手动领奖入口。配置奖励按已结束业务日自动结算；同日普通名次奖励与800次第一名保底只发较高的一份，是避免重复发奖的本地规则。

## 实现与整合挂点

- `DragonTreasureRankHelper` 在已扣成本并写入当日次数/层数后归档每日最高层和次数到独立 `stronger:dragon-rank:{48|1313}:{yyyyMMdd}:*` 计数。`NormalizeDay` 不会删除它们。
- `DragonTreasureRankHandler` 提供 `RegisterDragonTreasureRankHandlers()` 和 `SettleDragonTreasureRanksAsync(session)`。网络宿主需在活动 handler 注册阶段调用注册方法；登录归属完成及角色日历跨日刷新后调用结算方法（持准确账号门）。背包不足时当前候选不提交，历史成绩和未结算状态保留，稍后重试。
- `DrawDragonTreasureAsync` 与结算共用单实例门，覆盖探宝存档发布与排行角色读取，避免跨日边界丢失在途抽取。
- 榜单按 `ReadRankingRolesAsync()` 获取本服持久角色并用角色缓存覆盖；只回传达到门槛且真实占据对应名次的至多十人，不将未满足档位条件者强行填入榜单。
- 领奖候选、背包奖励与 `RoleInfo.Game.Claims` 领取事实经同一角色行保存。未达到排名门槛且未触发800抽保底的角色也记录已结算，确保离线多日不会重复扫描旧日。

## 本地规则与边界

- 同层按当日探宝次数降序，再按持久ActorId升序决定先后；固定客户端未明确平手规则。
- 800次按配置的每日累计抽取计数；奖励独立于上榜门槛，但同日只结算一份更高奖励。
- 该页面配置给出活动窗 `0-0:0` 至 `1-1`，因此以UTC+8每日零点切日，次日首次上线或操作时补结算。没有邮箱系统，本地自动入包；背包不足时不吞奖。
- 本模块没有更改客户端资源或协议映射。静态实现完成不代表原服奖励时序或平手规则实测一致。

## 手工验收

1. 48与1313分别验证C25/3榜单字段、离线角色参与、在线缓存覆盖及层数门槛空位。
2. 同层分别改变抽取次数，确认排序稳定；精确检查5、10、15、20、40层边界。
3. 799次不触发保底，800次触发第一名奖；已有高于第一名的情况不存在，确保无重复奖励。
4. 零点前后提交抽取并跨日重登，验证历史名次、奖励领取幂等和日状态清理彼此独立。
5. 背包不足时结算失败，释放空间后重试；奖励与领取位同时出现，重登不重复领取。

代理只做代码静态审查，未编译、启动、执行测试或连接数据库。
