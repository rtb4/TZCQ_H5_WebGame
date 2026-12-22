# 雷池禁地（26601 主城 + 26611~26614 守护兽房）

## 一、面板要的三样数据从哪来

客户端 `LeichijindiPanel` 打开后逐格渲染四只守护兽：

| 面板显示 | 数据来源 | 现状 |
| --- | --- | --- |
| `XX凝体阶数 0/20` | `LeichijindiConfig[1..4].levelTypeParam = [199, 分支1~4, 20]` + `iLevelAttr.getData(role,199,id).level` | 走 `LevelGrowthHelper.Types` 已有的 199，不需要新类型 |
| `已复活 / N秒后复活` | `iFb.getFbMonsterData(fbId,bossId).relieveTime`，由 `S1/16` 回包填充 | 本轮新注册，见下 |
| 场景里的 BOSS 数量与位置 | 服务端场景实体（小地图 / 自动挂机共用） | 本轮改成「一房一只、落房间中心」 |

## 二、协议 S1/16（`DemonsLandCC.regNetMsg(16)`）

请求：`sendInts(16, fbId, sceneId)`，正文 8 字节，两个 int。

回包：`S1/16`，正文

```
int  fbId
int  sceneId
int  count
count × { int bossId; int x; int y; int blood; double reviveSeconds; int index; }
```

- `reviveSeconds > 0` 且玩家在该场景时，客户端会画墓碑；`== 0` 表示存活，面板显示「已复活」。
- 服务端实现：`Game/Leichijindi/LeichijindiHandler.cs`，复用 `SceneMonsterStateRow`
  （`Revive = 现在 + (RespawnAt - Tick)/1000`），与 `S1/93` 自动挂机 BOSS 查询同源。
- 只回答 26611~26614 自身；其它副本回 `count=0`，不影响原有入口。

## 三、刷怪：每房一只守护兽

`InstanceConfig` 里 26601 与 26611~26614 的 `minMapShowIds` 都把四只守护兽列全了，
`OpenAllInstances` 下通用 `AddMinMapSeed` 会「每个实例铺全部 minMapShowIds」，
结果是每间房四只、主城也四只 —— 这就是面板/小地图数量对不上的根因。

修复：

1. `AddMinMapSeed` 遇到 26601 / 26611~26614 直接返回；
2. `GameConfig.Monsters.AddLeichijindiSeeds()` 对每间房只摆 `LeichijindiConfig.boss` 那一只，
   落点 `SilentFbHelper.NearestWalkable(map, 中心)`，`RespawnSeconds = InstanceConfig.reliveWait × 60 = 180 秒`；
3. 启动日志：`雷池禁地：守护兽补种 4/4 间（26611~26614 各 1 只，主城 26601 不放怪）。`

## 四、资源预取

`LeichijindiHelper.ResourceWarmupPaths` 把四只守护兽的头像（`monhead2011031/2011033/2011032/1000016`）
与 7 项奖励图标（`200114~200117 / 10315 / 270324 / 1000248 / 1000249 / 1330015 / 283013`）
并入 `ServerEngine` 的启动预取；启动日志从 321 个路径增到 335 个。

## 五、口径与已知限制

- 复活周期取 `InstanceConfig.reliveWait`（该表注释是分钟）= 3 分钟；表里没有单独的 BOSS 刷新 CD 字段，
  如果原服更长，需要另配。
- 「极品奖励」那 5 格是 `LeichijindiConfig[1].rewards` 的前几项，首格空白是 410010 图标首次打开时
  才去补下载，预取后不再空白。
- 本次未改动 `410001`（九霄雷池）实体与掉落。
