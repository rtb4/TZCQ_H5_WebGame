# 全量怪物配置来源审计

扫描 1361 张表，匹配 85 张表、12740 条怪物引用记录，生成 19934 条候选；可启用固定点 5 条。

候选不等于刷新表。每条保留副本、场景、模板、坐标证据与禁用原因；未知坐标用 -1，未知重生用 0。缺证据的 count=1 仅为候选占位，不代表原服数量。

## 已确认来源

- BossPlazeConfig：19条固定点，副本261401—261404，type0/public1；261401的5点无cross，其余14点cross=1仍禁用。boosScenePos用于主包墓碑与寻路，reliveCD通过fmtBySec确认秒，原值2400—14400。pos及bossImgPos另属UI，不能使用。运行前仍需服务端按对应地图阻挡验证坐标。
- DragonGateConfig：40条bossPos，由NavDragonGateBossView的MoveCC.myMoveTo(x,y)确认地图坐标；缺死亡重生周期，禁用等待规则证据。
- NewLeadBossConfig / NewLeadEliteBossConfig：scene为[sceneId,fbId,npcId]，bossId/max/refeshTime可关联；pos被modelGroup.x/y使用，属于UI，不能当地图位置。refeshTime另有openDay/refeshTimeChange及活动折减分支。
- CityWelfareBossBaseConfig：50003/7003，39080—39082位于(404,330)，flushTime=120。NewCityCC通过actRount/actTime驱动阶段，不能把三只同时常驻。
- WorldLeaderFlushConfig、FiveRegionBossConfig、MonsterAtkRefConfig、PaTaFubenConfig、CrossPushTowerFbConfig等保留专属/跨服/波次/层数阻塞原因，未伪装成普通全天刷新。

## 地图二进制复核

maps.data 360张：353张网格后存在尾部，353张尾部全部为零，非零尾部0张。固定主包446988只保存MapData网格起点并按单字节读取，没有尾部实体消费者。尾部不存在可提取的怪物位置。

## 生命属性复核

MonstersConfig共7523条模板，按attrs中type=2求和，其中6270条超过Int32.MaxValue，18条没有正生命。缺正生命模板：50301、50302、50303、50304、50305、50306、50307、50308、50309、50310、50311、50312、50313、50314、99101、99201、99301、99401。运行模块必须拒绝缺正生命模板，不能用默认1点血或裁剪int代替原配置；内部decimal结算，发送仍保持客户端double线类型。

## 字段命中统计

| 来源表 | 怪物引用记录 |
|---|---:|
| CrossPushTowerFbConfig | 3000 |
| MonsterAtkRefConfig | 2016 |
| MonsterAtkRefEightConfig | 2016 |
| InstanceConfig | 1194 |
| WarGodPeakDrop | 720 |
| MonstersHpAwardConfig | 609 |
| PaTaFubenConfig | 430 |
| BossReminderConfig | 342 |
| SilentFbBossConfig | 300 |
| NewLeadBossConfig | 280 |
| SmiteTempleConfig | 225 |
| JourneyFbConfig | 200 |
| WindFireThunderConfig | 150 |
| ExclusiveBossCondConfig | 100 |
| CommonNpcFbConfig | 85 |
| GhostlyTribeConfig | 72 |
| DragonSoulFbBossConfig | 60 |
| PersonalFbConfig | 57 |
| SacredCondConfig | 55 |
| FiveRegionBossConfig | 50 |
| NationalWarEventConfig | 50 |
| ClientHolyRelicsConfig | 48 |
| CrossDigDragonHurtConfig | 48 |
| DragonGateConfig | 40 |
| NewLeadDhramaBossConfig | 40 |
| NewLeadEliteBossConfig | 38 |
| BossRevivePreviewConfig | 37 |
| CreateAndDestroyWorldFbConfig | 36 |
| SwordWallSubConfig | 36 |
| WarGodPeakFb | 30 |
| WildBeastFbConfig | 30 |
| FairylandBossConfig | 27 |
| CrossKillingFieldMonsterConfig | 21 |
| BossPlazeConfig | 19 |
| SummonArrayConfig | 17 |
| StunRingFbConfig | 16 |
| GuildCrossWarMonsterConfig | 14 |
| PersonalBossConfig | 13 |
| GuildBossInfoConfig | 12 |
| ActivityType59Config | 11 |
| GodTempleMonsterConfig | 11 |
| WelfareBossConfig | 11 |
| LandBossConfig | 10 |
| AscentTerraceConfig | 9 |
| AscentTerracePersonConfig | 9 |
| ReliveSysFbBase | 9 |
| WestJourneyFbConfig | 9 |
| CrossGuildBossRewardConfig | 8 |
| EChickenMonsterConfig | 8 |
| GuildFightMonsterConfig | 8 |
| ActivityType56_1Config | 6 |
| CityWelfareBossBaseConfig | 6 |
| CrossGuildBossFBConfig | 6 |
| SummonTaoistMonsterConfig | 6 |
| MythBossAwardsConfig | 5 |
| CrossGuildBossDecConfig | 4 |
| DivineForgeFbConfig | 4 |
| FairylandFbConfig | 4 |
| GodDeepBossBaseConfig | 4 |
| GuildFightBaseConfig | 4 |
| JiuXiaoLeiChiBaseConfig | 4 |
| JiuXiaoLeiChiRewardConfig | 4 |
| NationalWarSummonConfig | 4 |
| PkFuBenCloneConfig | 4 |
| ReliveSysPersonBase | 4 |
| VoidRealmConfig | 4 |
| ActivityType28Config | 3 |
| GuildAtkDefFBConfig | 3 |
| WorldLeaderFlushConfig | 3 |
| BurnPigFBConfig | 2 |
| CrossSeekDragonConfig | 2 |
| FairylandReviveConfig | 2 |
| GuildConfig | 2 |
| HellDivineFbConfig | 2 |
| MythBossReminderConfig | 2 |
| AncientRelicBase | 1 |
| CrossAtkDefBaseConfig | 1 |
| CrossAtkDefBaseEightConfig | 1 |
| DemonsLandConfig | 1 |
| GuildAtkDefBaseConfig | 1 |
| GuildCrossBaseConfig | 1 |
| GuildCrossBattleSecretBossConfig | 1 |
| GuildHelpConfig | 1 |
| MiscConfig | 1 |
| WorldBossConfig | 1 |

## 输出与限制

monster-config-sources.json保留递归命中的原始相关字段及最近父级约束；monster-config-spawn-candidates.json提供统一候选格式。显式怪物字段引用即使缺模板也保留并标记；奖励、展示、地图导航中的模板引用仍可能命中，因此只有明确证据记录启用。主包727368明确MonsterType：10领主、11精英、12守卫、24mtEidolon。守卫不得套普通可杀怪生命周期。未编译、启动或测试服务端。
