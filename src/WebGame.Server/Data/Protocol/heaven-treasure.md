# 天帝宝库（EmperorArmoryCC）本服实现

客户端面板：`EmperorArmoryPanel` / `EmperorArmoryRechargeProCom`；控制器 `EmperorArmoryCC`（`PackageID.Recharge`，即 27 系）；红点 `EmperorArmoryRpCC`。

## 协议

| 方向 | 系统/编号 | 消息 | 说明 |
| --- | --- | --- | --- |
| C→S | 27/101 | `c2sHeavenTreasureReq{index}` | `index>0` 领取该档；`index=0` 或空包体视为取状态 |
| S→C | 27/101 | `s2cHeavenTreasureInfo{activeIndex[],doubleValue,rechargeCnt,openTime}` | `activeIndex`=已领档位；其余三个是 required 字段，缺一个客户端 `ProtocolError` |
| S→C | 27/105 | `s2cHeavenTreasureResult{index}` | 只用于弹出 `EmperorArmoryAwardWin` |

客户端判定：`canReceive(t) = rechargeCnt >= HeavenTreasureConfig[t].recharge && !isReceived(t)`；面板只显示**第一个未领档位**，文案 `再充 toRMB(recharge - rechargeCnt) 可领取`，进度条 `rechargeCnt/recharge`。

## 额度口径（本项目最容易搞错的一处）

- `ChongZhiBaseConfig.rechargeRatio = 1000`，客户端 `toRMB(v) = trunc(v/1000)`，所以 `rechargeCnt` 单位是“元的千分之一（厘）”。
- 本服 `RechargeHelper.Add` 写入 `TotalCardAmount` / `TotalItemAmount` 的正是 `元 × 1000`，**与配置同口径，直接相加即可**，不要再乘/除任何系数。
- 本服无外部支付：黄金抵扣购买走 `RechargePurchaseHelper.Buy` → `AddPurchaseReal` → `TotalCardAmount`（真充卡）；道具充值卡进 `TotalItemAmount`。两者相加即“累计额度”。

首档 `HeavenTreasureConfig.index=1.recharge=1288000` 即 1288 元，最高第 45 档 390000000 即 390000 元，都是原服数值，未改动。

## 实现要点

- `Models/HeavenTreasureStateInfo.cs`：只持久化 `Claimed`（已领档位）与 `doubleValue` / `OpenTime` 两个展示字段；额度不落库，实时由充值累计推导，避免双份真相。
- `Game/Recharge/HeavenTreasureHelper.cs`：`RechargeCnt` 换算、`TryGetRow` 查档、`Claim` 校验并发放 `rewards`、手写 protobuf 编解码（未生成 message 类，27/101 直接按 `RegisterBinary` 收发）。
- `Game/Recharge/HeavenTreasureHandler.cs`：`RegisterBinary(27, 101, HeavenTreasureAsync)`；领取成功后回 27/105 再推一次 27/101（否则面板红点与已领状态不刷新）。
- 推送时机：`RechargeHandler.SendRechargeStateAsync` 末尾（登录、以及任何 `TotalCardAmount/TotalItemAmount` 变化后的 `SendRechargeChangesAsync` 都会走到）。面板打开时客户端还会自己发一次 101，服务端回同一份状态。
- 日志：面板请求与领取各留一行（`天帝宝库：累计额度 …，已领 N 档。`），用于确认额度随充值增长。

## 未做

- `doubleValue`（原服双倍累充档）恒 0，本服不售卖双倍，客户端对应标签隐藏。
- `openTime` 仅被帮助文本当作活动结束日展示，取“开服时间 + 30 天”。
- 领取不发邮件、不写购买流水，奖励直接进背包（与其它本服礼包一致）。
