# 普通装备强化

## 与高级配饰分离

攻略战力10/6“装备强化”跳1421，NPC90077指向`CustomWinConf[1][2]`的`EquipQHPanel`，
系统677。普通强化使用`EnhanceLevelConfig`的0..9十部位，每个部位100级；目标星级读取`costs`、
`proCosts`、`rate`和`attr`，不能使用`LevelTemplate11`代替。

攻略16/3“配饰强化”继续使用127系列`LevelTemplate11/12..16`和207战意沸腾共鸣。
两套系统有独立等级、费用、属性、共鸣、同步及称号依赖。

## 固定协议依据

主包`captures/objects/95/9589ea2b96a06fcff0190e214b810ad210505ecf9a4909e9cb911628e846cf03.js`：
`PackageID.EquipUp=53`，模块436872的`EquipUpLvCC`注册1/2/3；
`clt2srv`的真实编码和映射为下表。协议源`Data/Protocol/equip-enhance.proto`，
真实生成类型`EquipEnhanceProtocol`只用于三个请求，不增加原生字段。

| 方向 | 消息 | 字段 |
|---|---|---|
| C53/1 | c2sEnhanceInfo | 空PB |
| C53/2 | c2sEnhance | optional int32 pos=1，optional int32 protect=2 |
| C53/3 | c2sEnhanceSuitLv | 空PB |
| S53/1 | s2cEnhanceInfo | int32 suitLv=1；repeated enhanceProto enhances=2 |
| enhanceProto | 部位状态 | int32 pos=1，int32 level=2 |
| S53/2 | s2cEnhance | int32 pos=1，int32 level=2，int32 success=3 |
| S53/3 | s2cEnhanceSuitLv | int32 suitLv=1 |

部位0为真实武器槽，不能因值为零拒绝。请求保留原optional语义，未知字段、重复标量及wire不符仍由统一协议入口拒绝。
全量状态发送全部十部位，包括尚未强化的零级；客户端`getTotalUpLv`实际为全体最低值，不是总和。

## 业务与事实

- `EquipEnhanceHelper/Handler`在独立候选中校验系统、部位、星级、保护选项、目标层与全部费用；
  按目标层真实万分比随机一次。失败仍扣成本，结果、最终星级和进度同次保存。
- `EquipQHPanelSkin.chp`明确“消耗灵符，保护不降级”。皮肤来源
  `captures/objects/0c/0cb9ebc8a091f004ce7591592d1245bd1dc65eee96052bc40ffdb641ebdc107e.json`；
  `LanguageConfig.spstrengthTip5`为“成功率:$$%”。不把未绑定的旧HelpInfo74“必定成功”覆盖当前面板。
- `protect=1`只追加`proCosts`并阻止失败降级，不改成功率；配置中的零额保护费用跳过正数支付器，负费用拒绝。
  `notDown`有明确值时优先。固定表目前没有`notDown`字段。
- 未提供失败降级幅度与保底幅度，采用本服规则：未保护失败降一星，但不低于当前五的整倍数。
  目标1/6/11等层的零额保护成本与此安全点一致；该规律只是本服选择的依据，不宣称原服实测。
- 共鸣按十部位最低当前星级验证`EnhanceSuitConfig[next].needLv`，手动逐档激活。
  已激活共鸣是永久事实，后续普通强化失败不撤销已激活档；属性只读取唯一当前共鸣档，不累计旧档。
- 普通部位强化属于角色装备道具层的常驻部位事实，与装备UID分离；换装不重新升级、不复制等级。
  原生`getTotalAttr`不以当前是否穿戴过滤来源，统一面板同样从部位事实重建。
- 角色`Counters`键为`stronger:enhance:part:{pos}`及`stronger:enhance:suit`；
  使用原有深复制与`StateJson`保存，无新表、迁移或独立定时器。
- 称号337来自`SuperValueTitleConfig[2][1]`，真实UI在`EquipQHSuitPanel`按`suitLv`显示30星目标；
  `StrongerGrowthHelper.TitleProgress`读取本系统已激活共鸣，不再读取高级配饰11。

## 公共挂点

1. 注册`RegisterEquipEnhanceHandlers()`。
2. 登录发送`SendEquipEnhanceStateAsync(session, role)`，客户端查询复用同一编码。
3. 已保存玩法差分调用`SendEquipEnhanceChangesAsync(session, before, after)`。
4. `EquipEnhanceHelper.Attributes`进入角色装备道具层，再沿统一固定/独立百分比入口结算；
   配置`attr`为普通属性，UI的spec展示样式不代表特殊属性命名空间。
5. 项目显式登记`equip-enhance.proto`与生成的`EquipEnhance.cs`，沿现有Protobuf模式。

## 用户验收

1. 三职业核对十部位0到1、失败、保护、满级与未开放；高阶配饰等级不得代替普通强化。
2. 两项材料一起不足、保护灵符不足时不扣任何费用；保护零费用安全点可正常请求。
3. 对比失败的无保护/保护结果及五星保底；失败回包success=0，星级不变时也必须有一次准确操作结果。
4. 十部位缺一位达标时共鸣拒绝；全部达标后逐档激活，旧共鸣不叠加；称号337只有已激活普通共鸣30档才满足。
5. 反复换装、卸装、重登后重算普通部位及共鸣；等级、成本、属性和宝宝`WithoutBuff`继承不重复。
6. 重复操作、保存失败、跨日和停服恢复核对费用、结果与等级同次提交；不得发布未保存的随机结果。

本模块只完成静态实现和调用链审查，未编译、启动、执行测试或连接数据库；本地降级规则仍需用户实机验收。
