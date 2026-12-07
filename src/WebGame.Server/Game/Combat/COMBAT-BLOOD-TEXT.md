# 战斗飘字特效

## 数据链路
- 服务端统一用 `BloodResult(target, source, damage, skill, flags, effect)` 编码 `0/32` 血字包；`damage` 以负值写入，恢复类传负数使客户端显示加血。
- `flags` 是客户端 `BloodTypeConfig` 的 `type`，不是技能号；`skill` 是技能号，`effect` 是来源效果号（直接伤害填 0）。
- 客户端所有飘字帧都在图集 `resource/sheet/damageNum`，由 `BloodTypeConfig` 按伤害类型选择前缀、后缀和词条帧。
- 帧名拼接规则：`prefix + suffix + "_" + word`；没有 `suffix` 时是 `prefix + "_" + word`；`word` 为空时只显示数字。
- `prefix` 是数组，客户端按受击者体型/自己或他人选下标；`suffix` 的 `B/S` 对应性别帧。

## 客户端配置字段
- `prefix`：前缀帧组，例如 `role`、`hero`、`feijian`、`qiege`、`greenS`、`hero`（斩杀）。
- `suffix`：`B`/`S` 性别后缀，只有角色数字类使用。
- `word`：词条帧，例如 `bj`（暴击）、`fj`（飞剑）、`qg`（切割）、`fjms`（飞剑秒杀）、`zhansha`（斩杀）。
- `layer`：显示层级，2 为低位、3 为战斗常规、4 为高层、1000 为最高。
- `isMy`：客户端本人/他人表现标记，具体显示以客户端实现为准。
- `animation`：位移、缩放、停留和淡出参数，例如 `16` 为放大 1.2、上飘 55 像素后 1.8 秒淡出。
- `fromXY`、`scale`：飘字起点偏移与缩放。

## 类型清单
### 基础伤害
| type | 帧名 | 用途 |
|---|---|---|
| 1 | `role_B` / `hero_S` | 普通伤害数字 |
| 2 | `roleB_bj` / `heroS_bj` | 暴击 |
| 4 | `other_miss` | 未命中 |
| -1 | `role_B` / `hero_S` / `asura_*` | 受伤数字（多体型） |
| 128、512、4096、32768、65536 | 角色数字帧 | 特殊数字样式，词条为空 |

### 飞剑与切割
| type | 帧名 | 用途 |
|---|---|---|
| 8 | `feijian_fj` | 飞剑普通命中 |
| 2048 | `qiege_qg` | 切割伤害，单独一条飘字 |
| 16 | `roleB_fjms` / `roleS_fjms` | 飞剑秒杀，321×267，scale 1.2 |
| 536870912 | `roleB_ms` / `roleS_ms` | 通用秒杀词条，客户端配置保留，服务端当前未使用 |

### 斩杀与斩首
| type | 帧名 | 用途 |
|---|---|---|
| -3 | `hero_zhansha` | 击杀 BOSS 播报“斩杀”，174×101；由 `2/1 skill=73001` 触发 |
| -2 | `zhansha_zs` | 本人斩杀词条 |
| 8388608 | `zhanshou_zs` | 斩首词条 |

### 治疗与防护
| type | 帧名 | 用途 |
|---|---|---|
| 131072 | `greenS` | 治疗/恢复，必须用负伤害 |
| 4194304 | `shield_front` | 护盾吸收 |
| 33554432 | `wudi_front` | 无敌 |
| 262144 | `blueS` | 蓝色数字 |
| 16384 | `zhenshang_zs` | 真实伤害 |

### 神级与神兽
| type | 帧名 | 用途 |
|---|---|---|
| 32 | `csmj_shenming` | 神明伤害 |
| 256 | `shensheng_ss` | 神圣伤害 |
| 1073741824 | `shenlong_sl` | 神龙伤害，最高层 |
| 1024 | `mwyj_mwyj` | 魔王一击 |
| 8192 | `smbj_front` | 神魔暴击 |
| 2097152 | `roleB_yz` / `heroS_yz` | 压制 |
| 524288 | `roleB_gd` / `heroS_gd` | 固定伤害 |
| 67108864 | `roleB_sbbj` / `heroS_sbbj` | 神兵暴击 |
| 134217728 | `roleB_sb` / `heroS_sb` | 神兵 |
| 16777216 | `roleB_hj` / `heroS_hj` | 幻境，层级 1000 |
| 64 | `roleB_zz` / `heroS_zz` | 诅咒 |

### 反伤与属性伤害
| type | 帧名 | 用途 |
|---|---|---|
| -4、-5 | `arn_thunder_normal` / `arc_thunder_crit` | 雷系反伤普通/暴击 |
| -6、-7 | `arn_summon_normal` / `arc_summon_crit` | 召唤反伤 |
| -8、-9 | `arn_fire_normal` / `arc_fire_crit` | 火系 |
| -10、-11 | `arn_sword_normal` / `arc_sword_crit` | 剑系 |

### 提示类
| type | 帧名 | 用途 |
|---|---|---|
| -100 | `gold_front` | 金币提示 |
| -101 | `legend_front` | 传说提示 |
| -102 | `chargeN_front` | 充能提示 |
| -103 | `tongBao_front` | 通宝提示 |
| -104 | `shiwu_front` | 食物提示 |
| -105、-106 | `tunshi_text` / `tunshi2_text` | 吞食提示 |

## 服务端已使用映射
| 服务端来源 | flags / 特殊值 | 客户端帧 |
|---|---|---|
| 普通命中 | 1 | `role_B` / `hero_S` 数字 |
| 暴击命中 | 2 | `roleB_bj` / `heroS_bj` |
| 飞剑命中 | 8 | `feijian_fj` |
| 切割伤害 | 2048 | `qiege_qg` |
| 治疗/恢复 | 131072 + 负伤害 | `greenS` |
| 飞剑秒杀死亡 | `81/6 s2cHiddenWeaponInstantKill` | `roleB_fjms` / `roleS_fjms` |
| 击杀 BOSS 播报 | `2/1 skill=73001` | `hero_zhansha`（不能用于飞剑秒杀） |

## 斩杀与飞剑秒杀的区别
| 对比项 | 斩杀 | 飞剑秒杀 |
|---|---|---|
| 协议 | `2/1` 技能结果，`skill=73001` | `81/6 s2cHiddenWeaponInstantKill{Handle}` |
| 时机 | 收到技能结果即播放，不要求目标死亡 | 服务端确认目标死亡后发送 |
| 客户端类型 | `MiscConfig.HITType_KillBoss` 映射为 `-3` | `BloodTypeConfig[16]` |
| 帧名 | `hero_zhansha` | `roleB_fjms` / `roleS_fjms` |
| 尺寸/缩放 | 174×101，常规 | 321×267，scale 1.2 |
| 携带数据 | 只有技能号与目标句柄 | 只带目标句柄 |
| 语义 | 击杀 BOSS 播报 | 飞剑秒杀提示 |

## 发送顺序与约束
- 致死命中顺序：`0/32` 血字 → `0/24` 血量归零 → `81/6` 秒杀提示 → `0/10` 移除实体，保证客户端先显示伤害和秒杀飘字再移除目标。
- 非致死命中：`0/32` 血字 → `0/24` 当前血量，不发送秒杀或斩杀提示。
- `flags` 必须严格取 `BloodTypeConfig` 的 `type`；技能号、效果号不能直接当 `flags`。
- 治疗必须同时满足“负伤害 + 131072”，否则客户端会按普通伤害显示红色数字。
- 切割使用独立的 2048 飘字，不并入主伤害，避免客户端把两种数字合并。
- 飞剑秒杀只允许 `81/6`；发送 `73001` 会让客户端按 `-3` 显示“斩杀”，与秒杀表现冲突。
- `73001` 仅适用于击杀 BOSS 播报场景，且必须在确认目标死亡后按需发送。
- 图集与帧名以客户端资源为准，当前核对版本为 `resource/sheet/damageNum`；资源更新后需重新核对 `BloodTypeConfig` 与图集帧。
