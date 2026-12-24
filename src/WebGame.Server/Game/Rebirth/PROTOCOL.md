# 转生与最终等级

固定客户端对象：`9589ea2b96a06fcff0190e214b810ad210505ecf9a4909e9cb911628e846cf03.js`。
通信依据：`session-20261122-192801-dc137c20/websocket.jsonl`。行号从1开始。

## 普通转生

- 模块364107 `LevelTypeAttrSystem`，模块717382读取成长层结构。
- C127/1无正文。S127/1为三个int：`roleIndex,type,count`，随后每项五int：
  `id,level,successRate,upTime,successRate2`。
- 主会话2120行初始项为`[0,2,1,1,0,10000,0,0]`。
- C127/2为四int：`roleIndex,type,id,costType`。
- S127/2为八int：`result,roleIndex,type,id,level,successRate,upTime,successRate2`。
  61679行请求`[0,2,1,1]`，61707行成功`[1,0,2,1,1,10000,0,10000]`。
- 普通转生限定主角色`type=2,id=1,costType=1`。其他已接通成长使用各自等级事实，
  不用普通转生状态冒充这些系统；未接通类型仍拒绝升级。
- `LevelTemplate2["2"]["1"][当前普通层]`的`cost1`为下一次升级消耗。
  当前层`cond`按组间OR、组内AND检查。当前实现有证据的装备品阶18及表现条件21；
  条件包含未知玩法时，该组不通过，其他已恢复OR组仍可通过。
- 每层`attrs`是该层完整来源，不能累加历史所有层。职业键不存在取`"0"`。
  客户端属性枚举699774中179/180分别为三攻最低/最高，14/15分别为双防最低/最高。
  本服把组合来源分别展开至4/6/8、5/7/9、10/12、11/13，再交统一属性入口求和。
  这是来源表示转换，不使用抓包最终面板。

## 周天首星登录初始化

- 固定主包模块733555 `ZhouTianXingCC.initLogin`每次登录必发`C127/2 [0,230,1,1]`；
  本地会话`session-20261126-174850-42c7dd4a`也确认了这条唯一成长升级请求。
- `LevelTemplate230["230"]["1"]`零级、一级均无消耗，且无属性、技能、奖励和成长前置；
  因此精确接通免费首星的0到1初始化，使用现有`level-system:230:1`键随角色JSON保存。
- 重登及重复请求只返回已保存的一级，仍使用真实`S127/2`八int；`S127/1`恢复这一分支。
  初始化不产生普通成长任务事件，不扣费；保存失败不会先向客户端报成功。
- 230类型未整体加入通用成长目录，其他星宿及套装业务未据此开放，防止将其零级配置中的
  属性预览误计入新角色常驻属性。

## 类型65、67

- `281201`：`useArg=[2,1,90,1]`；`281202`：`[2,1,90,2]`。
  直接提升普通转生，使用数量按总转生与90上限限制；直接丹不执行手动升级成本。
- `281113`虽然`useArg=[2,1,100,1]`，说明却写“超过90转回收100不灭龙魂”，
  且是`MiscConfig.notCalcUseCountZsLvItem`唯一例外。目前没有该道具实录，
  不擅自决定90与100的转换边界；该项保留并明确提示，不能假装完整支持。
- 类型67的12011、300197增加额外转生1，12012增加2。
  额外量持久保存在`ExtraRebirthLevel`，不覆盖`RebirthLevel`，也不改变普通层成本和属性来源。
- 模块704590 C127/55空正文，S127/55单int`zsExtLv`。
  主会话661行请求、2392行返回0；全会话11对均为0。
  本服按客户端读端实现非零额外量，尚无非零使用实包可核对。
- 表现属性33发送普通与额外转生之和；127/55只发额外量。

## 最终等级

- 模块9162：`Actor._level`是总等级，`_extraLevel`来自S0/92的`addLv`，
  `Actor.realLevel = _level - _extraLevel`。
- C0/92是空Protobuf，S0/92字段1为required int32 `addLv`。
- `300198`类型61、参数`[10,1000]`，说明“最终等级提升10级，不影响原等级消耗和升级”。
  普通`RoleInfo.Level`不变，额外量保存在`Game.ExtraLevel`；主入口负责显示、查询和同步。
- 批次开始按`properyLimit`检查属性14小于1000，允许数量按客户端通用`getUseCount`
  的`ceil((1000-realLevel)/10)`计算；每颗固定增加10到额外等级，不用`Math.Min`
  截断最后一颗的收益。总显示等级因此可以在本批超过1000，后续批次受属性14条件拒绝。
  这是根据客户端条件、数量算法和道具说明恢复的行为，仍缺少非零及999级附近使用实录，
  不能声称已经核对原服边界。

## 持久化与同步

普通转生、额外转生、额外等级均在`RoleGameState`深快照中计算，同角色JSON保存成功后发布。
`GetAttributes`只返回普通转生来源，额外量不冒充普通成长。
主代理统一接入登录、差异、表现属性、地图及穿戴条件；本目录不直接保存数据库或操作在线缓存。


## 祖灵图腾 240..255（122 图腾魂印，2026-12-20 第85轮）

- 客户端 `PrimordialConfig[1..5].levelType` 指向 `LevelTemplate` 240..255：240 为解封（id1..5 对应帝江/穷奇/乘黄/烛龙/九婴五图腾），241..243 帝江、244..246 对应 `PrimordialConfig[2]` suitType129/posType[150201..150208]（`LevelTypeBaseConfig[244..246]` 名称标为九婴，`PrimordialConfig[2]` 名称为穷奇——表间命名差异；服务端按 type 与 `posLimit` 配置实现）、247..249 穷奇、250..252 乘黄、253..255 烛龙（每类型强化/升阶/血祭，id1..8 对应 `posType` 槽位索引 1..8）。`LevelTypeBaseConfig[240..255]` 仅含 name/type，无 sysLimit/unLockLimit；`LevelTypeIdConfig` 无这些类型的分支。
- 通用 C127/2 `[roleIndex,type,id,costType]`：仅接受 `roleIndex=0,costType=1`；240/2..5 与 241..255 要求 `OpenSystems` 含皇图霸业 1104（240/1 除外，见下）；分支 id 范围 240:1..5、241..255:1..8，须存在于 `LevelTemplate{type}[type][id]`；`posLimit`（数字槽位 150101..151008）要求已穿戴该槽魂印装备（`ItemInfo.EquipSlot==posLimit`，由 `EquipHelper.Change` 设置）；`cond` 走 `MapEnterCondType.Primordial=77`（见 `Game/Equip/PROTOCOL.md`）；消耗只走 `cost1`。`level-system:{type}:{id}` 保存等级（240 最高 1 级；241..255 强化 1000 级、升阶 10 级、血祭 3 级）。
- 首个图腾 240/1 与客户端登录自动请求对齐：`PrimordialTotemSys.initLogin` 监听 `LevelTypeAttrSystem.postInit`，若 `getData(role,240,1).level<=0` 即发送 `C127/2 [0,240,1,1]`；`LevelTemplate240[240][1][0].cost1=[]` 免费。服务端 S127/1 按 type 分包发送，后续包到达时可能在本轮升级回包前重发同一请求；`RebirthHandler.UpgradeRebirthAsync` 对已解封的 240/1/cost1 幂等返回 S127/2 成功帧 `[1,0,240,1,1,10000,0,0]`（与 230 周天首星一致），避免重复请求弹“该成长已达当前配置上限。”。
- 升级成功沿用通用 S127/2 `[1,0,type,id,newLevel,rates.First,0,rates.Second]`（由 `CommitGameplayAsync→SendRebirthChangesAsync` 统一差分发送）；随机失败返回 result=0；满级/未满足条件拒绝为可读 GameplayException。每层 `attrs` 是当前层完整来源（非累加）：`DragonGrowthHelper.GetAttributes` 遍历 `LevelGrowthHelper.Types`（已包含 240..255），241/243 的 179/180/14/15 展开为 4..13，54/60/181 走统一百分比，280/281/276/93/216 等为原始键；241 强化 raw 键 280 为 37,500（lv1）/75,300（lv2）；243 血祭 raw 93/216=200/400/600、276=1000/2000/3000、280/281=12M/24M/42M（lv1/2/3）。
- 升阶 242/245/248/251/254 随机属性：`LevelTemplate{type}[type][id][nextLevel].randAttrWeight[0..9]` 为权重；`PrimordialTotemHelper.OnUpgraded` 在成功升级同一候选内从未点亮 `LevelTypeRandAttrConfig[type][id][1..10]` 中按权重随机点亮 1 条，写入 `primordial-rand:{type}:{id}` 位掩码（bit(index-1)，10 位）；`PrimordialTotemHelper.Validate`（`RoleAttrHelper.BuildPermanentLayers` 调用）校验键、类型、范围及 PopCount==当前等级；`PrimordialTotemHelper.RandAttributes` 在属性重算中叠加已点亮项 attrs（固定属性仍取当前层 `attrs`）。实测 242/1 0→10：150903×26+灵符2,000,000，点亮序列（最终构建）5,9,4,3,8,7,10,2,1,6，mask=1023。
- C127/80 升阶随机属性查询（`EquipTypeAttrSystem` sysId=127，`sendPrimordiaAttrs(type)` 发送）→ S127/80：`int type, int branchCount, repeated [int id, int indexCount, int index...]`；服务端在 `EquipHandler.QueryPrimordialRandAttrsAsync` 固定返回 8 个分支（id1..8；无点亮则 indexCount=0），只接受升阶类型，否则 `GameplayException("祖灵图腾升阶类型无效。")`。客户端 `postPrimordialAttrsBack` 建立 `primordialRandAttrMap[type][id][index]=1`，供 `PrimordialShengJiePanel`/`PrimordialShengJieShowWin` 的 `hasPrimordialRandAttr`/`getPrimordialRandAttrIndexes` 消费。
- 实测（r85 最终构建，静音无头 Edge）：A 15/15、B 29/29、C 13/13；证据 `analysis/9377/primordial-r85-20261220/` 与 `analysis/9377/primordial-r85-verification-20261220.json`。
