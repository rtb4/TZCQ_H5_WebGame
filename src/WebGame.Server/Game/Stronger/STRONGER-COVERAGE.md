# “我要变强”113条覆盖清单

## 状态与来源

本清单对应当前固定客户端“变强攻略”五个主页签：战力57、打宝7、福利4、合成20、PK25，共113条。
配置根目录为`analysis/baidu-121549018/decoded-config/tables`。`jump`是UI跳转键，不是协议编号。
每行的攻略键与名称构成验收索引；同一玩法在不同页签出现只引用同一份角色事实。

以下为静态实现及调用链核对清单，所有项目均待用户编译和实机验收。明确写为“核对中”的依赖尚不能认定完成。
代理不编译、启动、执行测试或连接数据库，不把配置存在、handler存在或接口注册当作用户验收通过。
实际成本、概率、奖励和期限使用当前有效UI、明确JSON及实录；本服补充规则见[LOCAL-RULES.md](LOCAL-RULES.md)。
手工验收见[STRONGER-ACCEPTANCE.md](STRONGER-ACCEPTANCE.md)。

## 战力提升：57条

准确攻略键为`BecomeStrongerPowerConf[1][大陆][条目]`，表中缩写为`大陆/条目`。
完整成长、属性去重和称号链说明见[Growth/STRONGER-GROWTH.md](Growth/STRONGER-GROWTH.md)。

| 攻略键 | 名称 | jump | 配置/事实 | 处理模块及依赖 |
|---|---|---:|---|---|
| 2/1 | 火龙之心 | 1170 | sysType15，sysParam10/51 | Compound/Equip，复用已有火龙链 |
| 2/2 | 不灭金身 | 1769 | LevelTemplate157/1 | LevelGrowth、自动复活与禁金身 |
| 2/3 | 天魔神器 | 1190 | LevelTemplate158/1 | LevelGrowth、属性及授予技能 |
| 2/4 | 幽冥之刃 | 77 | DressConfig487 | Dress、满血玩家/允许BOSS首刀 |
| 10/1 | 剑修 | 1418 | LevelTemplate155/1 | DragonSword、当前层与UI里程碑 |
| 10/2 | 剑魂 | 1335 | LevelTemplate180/1 | LevelGrowth、真实书籍与PK切割 |
| 10/3 | 圣器 | 1419 | LevelTemplate136/142/143/144/145 | LevelGrowth、分支、共鸣 |
| 10/4 | 上古圣体 | 1420 | LevelTemplate138..141 | LevelGrowth、清石/红名/缴械/和平 |
| 10/5 | 神宵宝鉴 | 1181 | sysType1，TuJianConfig | StrongerAtlas、激活与升级 |
| 10/6 | 装备强化 | 1421 | sysType2，EnhanceLevel/SuitConfig | EquipEnhance、53系列十部位与全身共鸣；与高级配饰11分离 |
| 10/7 | 哪吒魔装 | 1768 | sysType17，370706..371206 | EquipSuit73、合成与减伤 |
| 11/1 | 魔魂 | 1422 | LevelTemplate148..152 | LevelGrowth、圣体抵抗/斩杀/承伤上限 |
| 11/2 | 超值称号 | 1423 | SuperValueTitleConfig1..3 | StrongerGrowth、Title唯一属性来源 |
| 12/1 | 伏妖宝典 | 1427 | LevelTemplate156/1..4 | LevelGrowth、元素属性 |
| 12/2 | 斗盾淬炼 | 1428 | LevelTemplate153/1..3 | LevelGrowth、独立百分比 |
| 12/3 | 战甲吞噬 | 1429 | LevelTemplate154/1..4 | LevelGrowth、127/39真实UID吞噬 |
| 12/4 | 五绝 | 1430 | sysType4，FiveSupreme系列 | MainlandSupport、历史最高层与套装 |
| 12/5 | 神宠 | 1417 | sysType5 | Dress、神宠激活与骑乘 |
| 12/6 | 筋斗云 | 1435 | LevelTemplate164/1 | LevelGrowth、坐骑外观及西游资格 |
| 12/7 | 神妖灵 | 1446 | LevelTemplate176/1..8 | LevelGrowth、特殊属性与PK |
| 12/8 | 斗战神装 | 1713 | sysType20，EquipTypeSuit90 | EquipSuit、合成、伤害与免伤 |
| 12/9 | 斗战圣佛 | 1455 | LevelTemplate175/1..10 | LevelGrowth、外观奖励镜像去重 |
| 13/1 | 上古真气 | 1424 | LevelTemplate159/1 | LevelGrowth、真伤/绝防/绝对生命 |
| 13/2 | 天魔劫阵 | 1432 | LevelTemplate162/1..8 | LevelGrowth、共鸣与技能 |
| 13/3 | 生肖狂野 | 1431 | sysType6，EquipEngraving系列 | MainlandEngraving、继承与实穿技能 |
| 14/1 | 神圣之力 | 1425 | LevelTemplate160/1 | LevelGrowth、常驻属性与战斗 |
| 14/2 | 圣兽 | 1362 | LevelTemplate161/1 | LevelGrowth、爆装属性与地图前置 |
| 14/3 | 成就称号 | 1426 | SuperValueTitleConfig4..6 | StrongerGrowth、真实目标及Title |
| 14/4 | 本源之力 | 1433 | sysType7，OriginPower系列 | OriginPower、四系/大道/三种共鸣 |
| 14/5 | 神宠启灵 | 1388 | LevelTemplate163/1 | LevelGrowth、外观镜像与大陆前置 |
| 15/1 | 伏魔鼎 | 1447 | sysType9，DevourExp系列 | MainlandSupport、幽冥击杀及免费资格 |
| 15/2 | 铸龙 | 1461 | sysType11，dragon-equip:{slot}:id | 真实铸龙子装备及套装 |
| 15/3 | 伏妖图鉴 | 1452 | sysType12，TuJianConfig | StrongerAtlas，与神宵共用事实 |
| 15/4 | 神宠启灵 | 1389 | LevelTemplate163/2 | LevelGrowth、本分支678增幅 |
| 15/5 | 封神法宝 | 1492 | LevelTemplate168..172 | LevelGrowth、分支及当前共鸣 |
| 15/6 | 肉身重塑 | 1493 | LevelTemplate165/1..10，套装167 | MainlandSupport、部位成长与原地复活 |
| 15/7 | 血脉觉醒 | 2495 | sysType23，135..146/step4/12件 | 合成、EquipSuit、免沉默 |
| 15/8 | 装备狂野 | 1495 | EquipEngraving系列装备分组 | MainlandEngraving、刻印/继承/取消 |
| 15/9 | 幽冥魔装 | 1723 | sysType18，EquipTypeSuit89 | EquipSuit、易伤效果 |
| 15/10 | 幽冥仙装 | 1453 | LevelTemplate173/1..8 | LevelGrowth、外观及永久属性去重 |
| 15/11 | 封神圣装 | 1724 | sysType19，EquipTypeSuit88 | EquipSuit、临时增伤 |
| 15/12 | 仙神战甲 | 1454 | LevelTemplate174/1..8 | LevelGrowth、外观及永久属性去重 |
| 15/13 | 兵器谱 | 1583 | LevelTemplate181/1..32 | LevelGrowth、威望与军衔条件 |
| 15/14 | 诛仙剑阵 | 1670 | sysType16，EquipTypeSuit77 | 最高有效技能、首刀标记与威望控制 |
| 15/15 | 盘古淬灵 | 1496 | sysType13，EquipSpirit系列 | StrongerGrowth、尝试/成功率/上限 |
| 15/16 | 烈火斗战装 | 1538 | DressConfig471 | Dress、满血玩家首刀30%最大生命 |
| 16/1 | 九重天劫 | 1592 | sysType14，HeavenTribulation系列 | MainlandTrial、天雷/仙阶/技能 |
| 16/2 | 九霄雷盾 | 1605 | LevelTemplate182..190 | LevelGrowth、共鸣与PK属性 |
| 16/3 | 配饰强化 | 1771 | LevelTemplate11/12..16，附属207/1 | 五部位强化与战意沸腾共鸣成长 |
| 17/1 | 雷帝凝体 | 1714 | LevelTemplate199/1..4 | LevelGrowth、九霄雷池前置 |
| 17/2 | 雷帝炼身 | 1714 | sysType22，LevelTemplate200..203 | LevelGrowth、凝体阈值与共鸣 |
| 17/3 | 混世觉醒 | 2496 | sysType23，135..146/step5/12件 | 合成、EquipSuit、免沉默 |
| 18/1 | 生肖觉醒 | 2497 | sysType23，135..146/step6/12件 | 合成、EquipSuit、替换旧阶 |
| 18/2 | 镇狱神躯 | 2560 | LevelTemplate256/1 | LevelGrowth、真伤与绝防 |
| 18/3 | 创世神境 | 2572 | LevelTemplate257/1，附属258/259 | CreationGrowth/Combat、神命与融合 |
| 18/4 | 灭界神境 | 2572 | LevelTemplate257/2，附属258/259 | 独立分支、两系攻防与融合 |
| 18/5 | 飞升等级 | 2704 | sysType24，LevelTemplate265/1 | Ascension、飞升之路及法身成长/技能/形态/生命周期静态接通，待实机验收 |

“命格”按客户端实际归属核对为新手剧情名称，不用天命赐福伪造一个独立培养系统。
飞升之路的路线、层波、强化、排行与清理以[../Ascension/ASCENSION-ROAD.md](../Ascension/ASCENSION-ROAD.md)最终代码核对状态为准。

## 推荐打宝：7条

准确攻略键为`BecomeStrongerConf[1][条目]`。地图怪物共享和角色资格分离，公共实体不按个人日拆分。
详见[World/STRONGER-TREASURE-MAPS.md](World/STRONGER-TREASURE-MAPS.md)及`Data/stronger-treasure-rules.json`。

| 攻略键 | 名称 | jump | 准确配置/目标 | 处理模块及依赖 |
|---|---|---:|---|---|
| 1/1 | 失落仙域 | 1434 | CommonNpcFbConfig509，261301..261303/36301..36303 | StrongerWorldMap、资格与共享怪 |
| 1/2 | 轮回地狱 | 1376 | FairylandFbConfig52001..52003、52009 | StrongerTreasureMap、门票/时长/个人禁地 |
| 1/3 | 血煞魔狱 | 1377 | FairylandFbConfig52004..52008 | StrongerTreasureMap、隐藏入口及单人占用 |
| 1/4 | 幽冥鬼域 | 1472 | FairylandFbConfig52010..52012 | StrongerTreasureMap、18点至次日6点免费 |
| 1/5 | 封神大世界 | 1468 | GodWorldMapConfig，36600..36607/36611..36616/36620 | StrongerWorldMap、准确共享地图 |
| 1/6 | 西游大世界 | 1527 | AccHighClassConfig1，37001..37005/37101 | StrongerWorldMap、30分钟付费资格及真实刷新 |
| 1/7 | 异界征途 | 1579 | JourneyFbConfig1..200，37301..37500/37201..37203 | StrongerWorldMap、60/2私有挑战及首通 |

## 每日福利：4条

准确攻略键为`BecomeStrongerConf[2][条目]`，详见[Welfare/STRONGER-WELFARE.md](Welfare/STRONGER-WELFARE.md)。

| 攻略键 | 名称 | jump | 配置/协议 | 处理模块及依赖 |
|---|---|---:|---|---|
| 2/1 | 天师伏妖 | 1452 | TaoistDemon系列，80/162..167 | TaoistDemon、妖物/暂存/开盒/回收/提取 |
| 2/2 | 龙宫秘宝 | 1171 | 活动46..48及1311..1313，25/126、25/2、25/3 | StrongerActivity、层数/兑换/历史排行/800次保底；满盘付费奖后清盘 |
| 2/3 | 幸运金猪 | 1195 | 活动42/43，25/2、25/102 | StrongerActivity、每日12次且位置/奖项不重复 |
| 2/4 | 天命赐福 | 1184 | FateBlessing系列，80/153..156、173/174/181 | DivineBlessing、5000上限/保底/倍率/兑换 |

## 装备合成：20条

准确攻略键为`BecomeStrongerConf[3][条目]`。名称来自`ItemConfig[item].name`；
配方键来自`ItemComposeCostConfig[comType][tab][index]`。显示材料不能替代准确成本。
所有行由`CompoundHelper/Handler`处理，详见[../Compound/COMPOUND.md](../Compound/COMPOUND.md)。

| 攻略键 | 名称 | item / jump | 精确配方键 |
|---|---|---|---|
| 3/1 | [万劫成圣]斗战胜佛真髓 | 2100103 / 1527 | 58/1/1、88/1/21 |
| 3/2 | [天庭战神]显圣真君帝魄 | 2100102 / 1468 | 57/1/1、88/1/20 |
| 3/3 | [不死不灭]幽冥大帝魂珠 | 2100101 / 1472 | 56/1/1、88/1/19 |
| 3/4 | 『超越轮回·幽冥主宰』盘古神甲 | 2010730 / 1472 | 19/3/1、85/1/3 |
| 3/5 | 『血戮八荒·万骸归狱』盘古神鼎 | 2010725 / 1377 | 19/2/1、85/1/2 |
| 3/6 | 『不堕轮回·永生不灭』盘古神戒 | 2010719 / 1376 | 19/1/1、19/4/1、85/1/1 |
| 3/7 | [剑神]永恒〆玉佩 | 2050106 / 1416 | 39/1/14、88/1/14 |
| 3/8 | [剑神]九天帝尊〆靴 | 2050105 / 1415 | 39/1/13、88/1/13 |
| 3/9 | [剑神]九天帝尊〆带 | 2050104 / 1414 | 39/1/12、88/1/12 |
| 3/10 | [剑神]永恒〆神石 | 2050103 / 1413 | 39/1/11、88/1/11 |
| 3/11 | [剑神]九天帝尊〆链 | 2050102 / 1412 | 39/1/10、88/1/10 |
| 3/12 | [剑神]九天帝尊〆盔 | 2050101 / 1411 | 39/1/9、88/1/9 |
| 3/13 | [特殊沉默]灭世-吊坠 | 2030108 / 1410 | 39/1/8、88/1/8 |
| 3/14 | [特殊沉默]焚天-镯 | 2030107 / 1409 | 39/1/7、88/1/7 |
| 3/15 | [特殊沉默]焚天-护膝 | 2030106 / 1408 | 39/1/6、88/1/6 |
| 3/16 | [特殊沉默]焚天-靴 | 2030105 / 1407 | 39/1/5、88/1/5 |
| 3/17 | [特殊沉默]焚天-链 | 2030104 / 1406 | 39/1/4、88/1/4 |
| 3/18 | [特殊沉默]焚天-肩甲 | 2030103 / 1405 | 39/1/3、88/1/3 |
| 3/19 | [特殊沉默]焚天-带 | 2030102 / 1404 | 39/1/2、88/1/2 |
| 3/20 | [特殊沉默]焚天-盔 | 2030101 / 1403 | 39/1/1、88/1/1 |

## PK宝典：25条

准确攻略键为`BecomeStrongerPKConf[子页][条目]`。
处理模块包括`StrongerCombat`、`PermanentCombat`、`CreationCombat`、通用技能及效果执行器；
相关准确技能来源及公共挂点见[Combat/STRONGER-PK.md](Combat/STRONGER-PK.md)。

| 攻略键 | 名称 | jump | 配置/事实 | 战斗/属性依赖 |
|---|---|---:|---|---|
| 1/1 | 天魔神器 | 1190 | type158/1/50 | 当前成长，PK93/94 |
| 1/2 | 天魔劫阵 | 1432 | type162/1..8/20 | 当前分支与共鸣，PK93/94 |
| 1/3 | 哪吒魔装 | 1768 | sysType17，套装73/6 | 技能51161000，86减伤 |
| 1/4 | 斗战神装 | 1713 | sysType20，套装90/8、10 | 51173000伤害、51174000临时94 |
| 1/5 | 幽冥魔装 | 1723 | sysType18，套装89/8 | 51172000目标易伤 |
| 1/6 | 封神圣装 | 1724 | sysType19，套装88/8 | 51171000临时85 |
| 1/7 | 九霄雷盾 | 1605 | types182..190/1/100 | 当前成长/共鸣及PK93/94 |
| 1/8 | 火龙之心 | 1170 | sysType15，sysParam10/51 | 真实装备与PK93/94 |
| 1/9 | 配饰强化 | 1771 | type207/1/20 | 战意沸腾：11/12..16全体达到当前门槛后免费升共鸣 |
| 1/10 | 帝阶神宝 | 2192 | LevelTypeSuit145 | 5/10/15/20件各取当前最高needLv，93/94按当前档消费 |
| 2/1 | 不灭金身 | 1769 | type157/1/100 | 自动复活、独立冷却 |
| 2/2 | 天命敕令（来源：城主玉玺） | 1980 | type147/3/50，物品21103 | 按当前等级UI禁止目标全部复活，优先于攻略概述 |
| 2/3 | 等级压制（来源：虚天鼎） | 1981 | type147/5/10，物品21105 | 等级压制与概率冰冻 |
| 2/4 | 上古圣体 | 1420 | types138..141/1..3 | 清回城石、+200罪恶、缴械、和平 |
| 2/5 | 剑修境界 | 1172 | type155/1/36 | 境界压制与魔魂抵抗 |
| 2/6 | 剑魂 | 1335 | type180/1/9 | 真实玩家百分比斩杀 |
| 2/7 | 魔魂 | 1422 | types148..152/1/50 | 控制抵抗、生命损失上限、斩杀 |
| 2/8 | 肉身重塑 | 1493 | type165/1..10/8 | 每日手动原地复活次数 |
| 2/9 | 盘古淬灵 | 1496 | sysType13 | PK属性、麻痹抵抗、禁复活 |
| 2/10 | 天龙军衔 | 975 | type78/1/200 | 准确军衔等级压制 |
| 2/11 | 诛仙剑阵 | 1670 | sysType16，套装77 | 62001001..7最高档，标记与威望237 |
| 2/12 | 生肖狂野 | 1431 | sysType6 | 实穿刻印、格挡/抗麻痹/禁金身 |
| 2/13 | 九重天劫 | 1592 | sysType14，heaven-trial:level | 仙阶真伤256、61003xxx与定身 |
| 2/14 | 烈火斗战装 | 1538 | sysType21，Dress471 | 满血玩家首刀30%最大生命 |
| 2/15 | 幽冥之刃 | 77 | sysType21，Dress487 | 满血玩家/允许BOSS首刀15%最大生命 |

## 共享完成条件

各条完整验收须同时覆盖获取、消耗、成长、属性、战斗、存档、同步及生命周期。
同一份事实不能因两页签显示而重复授予属性或奖励。客户端`clientData_333`已查看标记、大陆筛选、
进度、满级与红黄点属于全局前端整合项，应与上述113个准确攻略键共同核对。
数据来源不足时采用已批准本地规则并保留来源；跨服和外部支付不在本轮范围。
