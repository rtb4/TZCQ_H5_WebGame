# 服务端审查复核及修复记录

日期：2026-11-26。对照用户提供的26项审查逐项复核当前源码、固定客户端及解包配置。
本次没有编译、启动、运行项目测试或连接数据库，也未修改原始客户端和采集对象。

## 逐项处理

| 编号 | 复核及处理 | 主要位置 |
| --- | --- | --- |
| S1 | 确认。龙魂每层配置免费机会改为首次入场一次；`SoulFreeAttemptsUsed`与挑战同次保存，退出、重登及跨日不重置。之后入场消耗每日次数，保留正常逐怪掉落。 | `Game/DragonDungeon/DragonDungeonHandler.cs`、`DragonDungeonStateInfo.cs` |
| S2 | 确认。飞升地图识别读取`InstanceConfig.scenes`，所有调用传入配置；路线1第2～36层为32007。已核对六路共216层实例关联。 | `Game/Ascension/AscensionRoadHelper.cs`及调用方 |
| G1 | 确认失败收尾缺失。归属绑定、登录提交及完整初始化纳入失败处理；部分入场先离场，再解除准确会话、清ActorId/Ready。技能/召唤清理故障时仍独立撤销场景成员并尝试移除广播；成功包之后初始化失败取消连接，重登重新初始化。初始化完整完成后才移除原离线池，失败初始化保留原等待轮次。 | `Game/Login/LoginHandler.cs`、`Game/Map/MapHandler.cs` |
| G2 | 确认。购买次数限制1～10000，累计次数先以long计算并检查协议范围；特权扩额和奖励放大也校验范围。 | `Game/Shop/ShopHelper.cs` |
| G3 | 确认。请求分发增加意外业务异常处理、消息号与异常摘要日志及通用提示，覆盖缺配置、溢出、JSON和数据库等待超时等；取消、WebSocket、IO及协议格式错误仍交连接层结束。 | `Network/NetworkEngine.cs` |
| G4 | 确认。`/h32`检查Origin/Referer/Fetch Metadata；关闭下载不落缺口记录；下载锁固定64段，缺口及失败冷却各限1024条，诊断文件轮转。正常主资源表排序、序列化和刷盘移至提交门外，门内核对版本后原子替换，保留pending恢复。 | `WebService/WebServiceEngine.cs`、`StaticResourceHelper*.cs` |
| G5 | 确认风险路径。已提交后的共享事实发布及缓存发布失败会冻结候选、阻止旧缓存写库，通过原有权威确认流程恢复；覆盖在线发布、离线发布及周期保存回填。 | `Game/Role/GameplayHandler.cs`、`RoleCache.cs` |
| G6 | 确认持锁范围过大。16账号批次缩为单账号批次，避免其他15个账号陪同等待；仍持账号门至数据库结果发布，不引入旧快照覆盖。单账号数据库延迟及手动保存生命周期等待仍存在。 | `Game/Role/RoleSaveHandler.cs` |
| G7 | 确认。角色目录改稳定并发字典，各条目独立锁；深复制不再持全服缓存锁。列表逐条取锁，盾反制中的跨角色查询移出Update委托。 | `Game/Role/RoleCache.cs`、`Game/Combat/CombatShieldSlowHandler.cs` |
| G8 | 确认。个人副本期限校验前移至统一怪物扣血入口，使用真实主人及场景归属；死亡结算跨截止只跳过副本奖励，不再抛超时异常。 | `Game/Combat/CombatAttackHandler.cs`、`Game/DragonDungeon/DragonDungeonHelper.cs`、`DragonDungeonHandler.cs` |
| G9 | 确认。系统邮件可超出客户端显示容量；单封包长在提交前校验。登录使用S8/1首包及S8/5追加，删除分包，领取回执在候选内检查包长，保留投递去重与附件原子领取。 | `Game/Mail/MailHelper.cs`、`MailHandler.cs` |
| L1 | 确认逐轮取整偏差。反击改绝对单调毫秒截止值并保留小数相位，神盾倍率调整当前周期；长停顿不补跑积压攻击。仍由原100ms实例时钟检查。 | `Game/Monster/MonsterTimerHandler.cs`、`Game/Combat/CombatHandler.cs` |
| L2 | 确认故障退出缺恢复。时钟自身异常在原登记任务内退避5秒后重建，保留怪物、地物及待确认结算，不产生第二份未跟踪任务。停服取消可打断退避。 | `Game/Monster/MonsterTimerHandler.cs` |
| L3 | 确认。已有账号只派生一次验证哈希，真实注册才生成新盐和哈希，并发注册仍验证实际落库认证数据。HTTP增加有界IP/账号窗口、失败冷却及4个并发校验名额。 | `Mysql/GameRepository.cs`、`WebService/WebServiceEngine.cs` |
| L4 | 按持久冷却要求调整。药品1秒共享冷却改为JSON中的`MedicineCooldownUntil` Unix毫秒事实，补深复制和时间范围校验，移除单调时钟旧字段。 | `Models/RoleGameState.cs`、`Models/RoleInfo.cs`、`Game/Item/ItemMedicineHelper.cs`、`Mysql/GameRepository.cs` |
| L5 | 确认。名字先Trim，再检查长度，拒绝Unicode控制/格式字符及无效UTF替换字符，保留中文姓名。选角同时明确拒绝非有限数值角色ID。 | `Game/Login/LoginHandler.cs` |
| L6 | 确认。按ID使用传入真实容器并准确消费；自选参数在赞助卡等专属分流前验证。原内部默认消费主包和乾坤袋的入口保持原语义。 | `Game/Item/ItemHandler.cs`、`ItemUseHelper.cs` |
| L7 | 确认。字符串按当前正文已用长度及两字节长度、末尾零字节检查65533字节正文边界，不再仅按UTF长度字段65535判断。 | `Network/GamePacket.cs` |
| L8 | 确认。先检查字段是否出现及required约束，再判断实际出现的repeated字段类型；未发送的可选字段不再触发类型拒绝。 | `Network/PacketHandlerHelper.cs` |
| L9 | 确认。`deal`缺失或格式异常时拒绝销毁、丢弃，保留物品。 | `Game/Item/ItemHandler.cs` |
| L10 | 确认。旧查询读取器与租约使用finally归还，SQL移交失败不双还。池关闭最多等30秒，超时保留停止状态和在途资源、输出租约数，禁止重新初始化覆盖旧池。 | `Mysql/Mysql.cs`、`MySqlConnectionPool.cs` |
| P1 | 排除误报。10040全部六个options都是真实选项，最后的150丹可选；“末项仅展示”指C3/18第四个字段remaining，并非options数组最后一项。未禁止合法选项。 | 固定客户端119160；`Game/Item/GIFTS.md` |
| P2 | 排除误报。283017是升级面板入口；客户端明确按所选`choice.cost`验证。前两分支用281104/281111，第三分支才用283017，不额外扣入口道具。 | 固定客户端480702、603181；`Game/Exp/PROTOCOL.md` |
| P3 | 部分排除，部分未决。96001说明“反弹受到伤害”且现有本地规则明确周期伤害参与反伤，不能整体禁用。成长说明“攻击时”是否包括毒跳缺进一步依据，保留现有命中/成长触发规则，不宣称已证明与原服一致。 | `SkillsDescConfig`96001/52000，`LevelTemplate`138～141/147，`Game/Skill/Effects/EFFECTS.md` |
| P4 | 确认补算突发风险。角色、怪物和召唤每个效果每次最多补两跳，跳过更早周期并从当前时刻重新等待，保留正常到期边界最后一跳。 | `Game/Combat/CombatEffectHandler.cs`、`Game/Skill/SkillSummonHandler.cs` |
| P5 | 预防性修正。入口、阵营PK及玩家国战伤害资格按角色当前Story识别。当前解包`NationalWarMapConfig`只有剧本1，无法复现“剧本2进不去”，也不新增不存在的剧本玩法配置。 | `Game/CountryWar/CountryWarMapHandler.cs`、`Game/Combat/PkHandler.cs`、`Game/Skill/SkillDamageHandler.cs` |

## 保留的约束和风险

- 固定客户端255/5成功会执行`initLogin`清空系统状态，不能把成功包挪到初始化状态包之后。
- 存档不新增数据库版本比较，也不在无版本保障时释放账号锁后写旧快照。本次减小阻塞范围，不声称已消除数据库慢查询。
- 缓存仍为整角色深复制，只消除全服共锁；未做运行负载测量。
- 单次反击仍受100ms时钟检查精度影响，修复的是长期向上取整偏差，不保证每次真实发包精确到1ms。
- 资源主表维持完整JSON和原子替换，仍有全表写盘成本；异常pending恢复仍串行执行。不引入第二套资源索引。
- `/h32`无来源的裸请求会拒绝；游戏同源脚本、图片及音频可由Referer或Fetch Metadata验证。
- IP每30秒10次、账号每30秒6次，失败冷却5秒；同一IP多个客户端共享IP配额，记录总量最多2048键。
- 系统邮件允许溢出，不自动删除未领附件；长期不清理邮箱会增加角色JSON和初始化消息量。
- 池关闭超时不会强行释放仍在使用的连接；租约归还后可再次关闭，真实泄漏需排查或重启进程。
- 龙魂原生信息包没有独立的“免费机会已用”字段，客户端仍可能显示首通免费文案，实际准入和次数以服务端持久事实为准。
- 不迁移旧档、不清库、不改变钱袋暂缓状态。新增事实均留在原角色JSON，没有增加数据库表。

## 静态验证

最终使用本机Roslyn 5.0 `CSharpSyntaxTree.ParseText`、Preview语法解析317个C#源文件，语法错误0。
未创建Compilation、未Emit，也未执行dotnet build/test或游戏进程。
另逐项检查IsMap签名调用、私有怪物类型边界、冷却字段旧引用、独立候选深复制、
缓存条目锁序、保存成功后的冻结恢复、邮件协议长度及资源pending发布顺序。

## 用户手工验收

1. 龙魂首次免费进入后只杀部分怪物退出，重登及跨日再进；确认免费不重置，每日次数正确。
2. 进入32101、32102、32136，核对32001/32007及飞升技能、怪物归属和退出恢复。
3. 在个人副本到期附近攻击，确认期限后不扣怪物生命，截止瞬间死亡不触发错误回滚或重复奖励。
4. 在初始化前后及技能清理中制造受控配置/发包失败，确认失败码或断开重连，场景无幽灵玩家、角色可再次登录。
5. 商店请求0、负数、10001及累计临界值；确认不扣费、不发物、不掉线。
6. 受控触发业务配置缺项、JSON异常、等待超时，检查请求提示和服务端诊断；非法CRC、Protobuf格式仍结束连接。
7. 并发移动、战斗及周期保存，确认不同账号不再因16账号存档批次整组停顿；测试已保存后发布故障冻结和权威确认。
8. 填满邮箱后投递国战奖励、重试投递、重登、批删及分批领取，核对附件幂等、满包整笔失败和超长回执拒绝。
9. 对照1050ms基础间隔、神盾10%减速长期观测攻击次数；故障退避后不补跑积压攻击，持续效果最多补两跳。
10. 同IP、不同IP及同账号连续登录，检查429、5秒冷却与窗口恢复；普通登录不再重复派生密码哈希。
11. 药品成功后立即重连/保存恢复，检查UTC冷却事实；控制符、零宽字符姓名被拒，正常中文可建角。
12. 按ID分别从主包和乾坤袋使用道具，确认不会误扣其他容器；非自选专属道具携带selection应拒绝。
13. 自选10040第六项正常领取；283017前两个替代方案只扣配置成本。
14. 关闭补下载后重复访问随机缺口，检查无缺口写盘；同源游戏资源正常，跨源资源请求拒绝，pending恢复后资源表一致。
15. 受控制造旧查询字段转换/reader关闭异常，确认租约归还；模拟未归还租约时停止等待有界，旧池不会被重新初始化覆盖。
