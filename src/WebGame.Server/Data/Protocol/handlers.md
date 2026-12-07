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
| 1/65、69 | short数量及int地面编号列表；int复活方式 | Combat |
| 80/112 | int礼包编号及GameString兑换码 | Gift |
| 2/45、47 | 学习五int；神话学习roleId/index两int | Skill |
| 3/9 | c2sRecycle，重复awardItemProto物品引用 | Item/Recycle |
| 3/10、11 | int自动状态；flag/type/index三int选择 | Item/Recycle |
| 127/1、2、55 | 成长查询、四int升级请求、额外转生查询 | Rebirth/ChangeJob |
| 44/2、3、4、6、8、14、15、16；48/4 | 衣柜激活/幻化/成长及累计成长 | Dress |
| 38/4、5、6、7、8 | 称号佩戴、聊天展示、成长及升星 | Title |
| 27/67、68 | 无正文的终身福利日领、漏领补领 | Recharge |
| 25/7、2、123、124 | 活动查询、目标领奖、七日天档和最终奖 | Activity |
| 4/133、134 | int套装号或大陆号 | Collection |
| 27/95、98 | int档位；int卡类型/int档位 | Sponsor |
| 24/1、2 | job/subJob两int；无正文技能栏回执 | ChangeJob |
| 58/4 | npcId/dialog两int，验证当前任务目标和附近距离 | ChangeJob |
| 0/43 | int攻击模式，仅开放有权威判定依据的模式 | Combat/Pk |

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
