# 协议处理器注册

`Network/PacketHandlerHelper.cs`维护启动后只读的路由表。
`NetworkEngine`构造时先调用各模块的`Register*Handlers`；玩家由会话时钟推进，怪物由场景共享时钟推进。
每条请求通过系统号/消息号查一次表，重复注册直接阻止启动。
业务handler不再判断消息号，不再通过`Task<bool>`逐模块试探。

## Protobuf绑定

`Data/Protocol/stage1.proto`保留固定客户端的消息名称、字段编号和required语义。
用户编译时由项目已有的Grpc.Tools生成C#消息；handler直接接收该类型。
真实生成源码固定为`Data/Protocol/Generated/Stage1.cs`，项目显式将其纳入Compile，
并设置`CompileOutputs=false`避免Grpc.Tools重复添加；Debug和Release使用相同源码。
仓库保留当前proto对应的真实生成文件，编辑器不必等待obj临时生成项才能识别协议类型。
项目将proto列入Visual Studio的最新状态检查输入；新增消息后需由用户执行一次构建，
由Grpc.Tools更新固定生成文件。不手改生成文件，也不手写同名消息类；
生成失败应先检查构建输出中的Grpc.Tools错误，不能将其他库的Protocol当作本项目协议。
例如地图模块：

```csharp
RegisterProtobuf(0, 11, Protocol.c2sEntityMove.Parser, MoveAsync);
```

对应方法为`Task MoveAsync(ClientSession session, Protocol.c2sEntityMove request)`。
新增协议先核对实录及固定主包，再补proto、强类型方法和模块注册。
不能为自定义二进制协议编造Protobuf类型。

生成Parser之外仍检查必填、原始wire类型、重复标量、int32范围、
有限double及严格UTF8/2048字节字符串上限，嵌套坐标递归检查。
回收请求的repeated物品消息按描述符完整保留并逐项递归校验；
每个字段最多200项，业务回收另限制每批50项；重复标量仍拒绝。
未接通packed或其他重复标量格式。等级丹、回收及原无正文PB请求拒绝未知字段。
移动的两个坐标对象和普通攻击七项虽含optional声明，已接通业务仍要求显式提供；
移动type缺失时保留原入口默认值1，不能改成生成类型的默认0。

## 已注册请求

| 路由 | 真实请求类型或正文格式 | 所属模块 |
| --- | --- | --- |
| 255/1 | c2sCheckPassWord | Login |
| 255/4 | c2sQueryList | Login |
| 255/6 | c2sRandomName | Login |
| 255/2 | c2sCreateActor | Login |
| 255/5 | c2sEnterGame | Login |
| 0/11 | c2sEntityMove | Map |
| 0/14 | c2sServerTime | Role |
| 0/91 | c2sMd5Req | Role |
| 0/92 | c2sAbsoluteLvInfo | Role |
| 0/76 | c2sUseUpDan | Exp |
| 2/1 | c2sUseSkill | Combat |
| 0/71、89、255；4/141 | 自定义无正文 | Role |
| 3/1、7、8、14、18 | 固定布局的背包查询、销毁、使用及自选礼包 | Item |
| 127/12 | 固定布局的穿脱及替换 | Equip |
| 30/1 | 频道、GameString及安全校验字段 | Chat |
| 9/3、31、32、69、70、74、75 | 各任务族固定布局 | Task |
| 1/68 | 40字节切图正文 | Map |
| 0/66 | 单int系统点击（doUpdateClickState）；996走始祖法象解锁事实，其余按OpenSystemConfig内任意系统号回执已点击/已开放 | Role/SystemClick |
| 1/65、69 | short数量及int地面编号列表；int复活方式 | Combat |
| 80/112 | int礼包编号及GameString兑换码 | Gift |
| 2/45、47 | 学习五int；神话学习roleId/index两int | Skill |
| 3/9 | c2sRecycle，重复awardItemProto物品引用 | Item/Recycle |
| 3/10、11 | int自动状态；flag/type/index三int选择；开启后服务端每秒兜底回收已勾选背包装备 | Item/Recycle |
| 127/1、2、55 | 成长查询、四int升级请求、额外转生查询 | Rebirth/ChangeJob |
| 44/2、3、4、6、8、14、15、16；48/4 | 衣柜激活/幻化/成长及累计成长 | Dress |
| 38/4、5、6、7、8 | 称号佩戴、聊天展示、成长及升星 | Title |
| 27/67、68 | 无正文的终身福利日领、漏领补领 | Recharge |
| 27/76、77、78 | S27/76六int唯一礼包状态；C27/77购买、C27/78免费领（无正文） | Recharge |
| 27/40、41、110；3/19 | RechargeRewardData状态查询/领取回执与Protobuf购买检查、四int抵扣确认；已接通AddUp66剑魂礼包九阶与RechargeType25通关特权直购(payId17/param1) | Recharge |
| 27/96、97 | C27/96真充达标领取通关特权(单int档位)；S27/96三int单条状态、S27/97 int数量+N×三int全量状态(RechargeWelfareGiftData)；已购事实同时激活无限传送特权66并放行MapEnterCond53 | Recharge |
| 27/11、12 | C27/11无正文领取开服活动"每日充值"当前连充档位(MultiDayRechargeConfig)；S27/12 int mRecNum/byte mReward/short mDayNum，登录与每次成功直购后按27/75同批推送，累计次数随AddPurchaseReal递增 | Recharge |
| 27/101、105 | C27/101 protobuf `c2sHeavenTreasureReq{index}`（0=取状态）；S27/101 `s2cHeavenTreasureInfo{activeIndex[],doubleValue,rechargeCnt,openTime}`，额度=TotalCardAmount+TotalItemAmount（同为元的千倍）；S27/105 `{index}` 领奖回执，领后重推101 | Recharge |
| 55/1、2、5 | 魂兽领域：55/1 `c2sWarPosOpen{warPos}` 幂等回执（26 战位默认全开）；55/2 `c2sWarPosUpLv{warPos}` 扣 LvConfig 下一级 cost；55/5 `c2sBeastAreaWar{warPos,id}` 出战并回 55/4+55/2；登录必发 55/1 全量，否则客户端 posMap 为空、恒提示“该战位未解锁” | BeastArea |
| 45/1 | 两int目标格(x,y)的地图内瞬移；校验transferScene=34、ScenesConfig.transferCd>0与可通行格，坐标与冷却同次提交，S45/1回执冷却结束时间戳 | Privilege |
| 25/7、2、123、124 | 活动查询、目标领奖、七日天档和最终奖 | Activity |
| 4/133、134 | int套装号或大陆号 | Collection |
| 27/95、98 | int档位；int卡类型/int档位 | Sponsor |
| 24/1、2 | job/subJob两int；无正文技能栏回执 | ChangeJob |
| 58/4 | npcId/dialog两int，验证当前任务目标和附近距离 | ChangeJob |
| 0/43 | int攻击模式，仅开放有权威判定依据的模式 | Combat/Pk |
| 1/136 | 无正文的天罚殿当日悬赏领取；下行S1/135为leftCount/huntIndex/state三int32 | Welfare/SmiteTemple |
| 9/82 | 首int为0时后接payId走黄金抵扣购买(387高级/388至尊)，否则为轮次+等级数+等级列表领奖；下行S9/82为round/level/exp/double截止/档位数与32级段位图 | BattlePass |

自定义布局的字段来源仍见各模块协议说明。
`c2sUseUpDan`和`c2sUseSkill`定义直接来自固定主包模块425935：
前者三项为required，后者七项为optional，未改变原线格式。

## 执行阶段

- `Authentication`：仅255/1；认证方法自行取得目标账号门，避免重复加锁。
- `Authenticated`：其余登录请求和0/255心跳，必须验证当前账号归属，允许尚未入图。
- `InGame`：其余玩法，统一验证账号归属、Ready及存档冻结，再推进移动和执行handler。

同账号门继续覆盖业务、保存及重复登录交接；旧连接迟到清理不能影响新连接。
多角色攻击入口标记 `ownsAccountLocks:true`，先验证准确会话归属，
再按账号编号升序取得参与者账号门，最后取得战斗场景门；分发器不预先锁攻击者。
玩家持续效果在自身账号门外进入同一锁序，不能形成攻击者和受击者的反向嵌套等待。
未实现请求只按连接登记一次，不回复伪造成功；入游未知玩法仍经过冻结和移动前置。
注册机制沿用既有角色保存和单连接发送约束，不用未知消息的空成功包补齐客户端依赖。

本次只做静态语法、路由集合和调用链审查；未编译、运行或连接数据库。
