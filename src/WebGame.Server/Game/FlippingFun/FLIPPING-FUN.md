# 翻翻乐中奖名单

固定客户端 `FlippingFunCC` 的 PB190 将 `keyValueIntString.key` 作为获奖时间，
`value` 作为公告正文；记录窗口按时间倒序显示。这里是全服最新十五条恰好十五点且
成功领取奖励的中奖记录，正文为“角色名翻到了15点幸运奖励”。同一角色不同真实中奖局
可以分别进入名单，重复请求同一局不能新增。个人最近局数历史已经删除。

完整牌局、冻结牌序、福运、结算状态和最新提交凭据保留在 `RoleInfo.StateJson`。
公共名单及待确认操作保存在独立数据库实体 `FlippingFunPublicInfo` 的 `Records`、
`Pending` 关联列表中，二者均为 `ListSafe<FlippingFunWinnerInfo>`，由 `SaveEntity` 自动保存关联子表、
`QueryEntity` 严格查回完整对象图。显式 `Sequence` 还原列表顺序，公共数据不保存长JSON，
也不读写本地公共状态文件。

十五点奖励先在角色候选内成功计算，再保存公共 pending；角色奖励与
`LastPublicOperation` 同次写角色行。写入成功后确认 pending 并加入名单，
角色行明确失败则撤销 pending，结果不明则保留。启动恢复和冻结角色保存确认均
根据数据库权威角色行检查同一操作键、局号、十五点及已结算状态，不重复发奖或发布。
名单新增与 pending 删除属于同一公共实体快照提交，始终只保留最新十五条。

公共实体串行门只用于该玩法状态及数据库提交；不在其中获取账号门或等待网络，
客户端协议发送发生在释放公共门后。

本轮只做静态语法、协议、深复制和调用链审查，未编译、未启动、未运行测试或连接数据库。

## 第101轮：开荒宝库·翻翻乐（SmallFunc80 PB228/229/230）

- **客户端/配置依据**：`KaiHuangBaoKuFanFanLeCC`（模块 554204，sysId=PackageID.SmallFunc=80）登录 `initLogin` 发 `C80/228 {status:0}` 与 `C80/230 {}`；`sendInfo(status)` 发 C228，`sendFlipCard(index)` 发 C229 `{index}`，`sendRecordInfo` 发 C230；回包 S228 `{status, points[], pointSum, drawCount}`、S229 `{index, value}`、S230 `{records[{key,value}]}`。`SNFlippingFunBaseConfig`：`openId=1156`、`cardCount=9`、`points=15`、`costs=[421110 开荒抽奖券×1]`、`recordCount=15`、`hideBtnTimes=4`；`SNFlippingFunRewardConfig` 10 档（15→421109 至尊打包卡、14→421108 传奇打包卡、13→421107 豪华打包卡、12→421106、11→421105、10→421104、9→421103、8→421102、1..7→421101、16..999→421101 真充抵扣卡）；`ItemConfig[421110]` 用途“在[开荒宝库]-[开荒翻翻乐]活动中参与翻牌”；`HelpInfoConfig[263]`“消耗道具开启翻牌；累计数字越靠近15点奖励越好；达到15点自动领取幸运大奖；超过15自动领取安慰奖”；线上 9377 只读 CDP 9237（`online-snflip-probe.json`）`isSysOpen(1156)=false`、CC 已收到空状态（status=0/totalPoint=0/drawCount=0/started=false/flipRecord=[]）。
- **真实缺口**：服务端原无 PB228/229/230 注册与任何 SN 翻翻乐状态（`SNFlippingFunBaseConfig`/`SNFlippingFunRewardConfig` 未读取，RoleGameState 无字段），登录 CC 自动请求 228/230 无响应。
- **本轮实现**：`flipping-fun.proto` 追加 `c2sSNFlippingFunInfo/s2cSNFlippingFunInfo/c2sSNFlippingFunPoint/s2cSNFlippingFunPoint/c2sSNFlippingFunRecord/s2cSNFlippingFunRecord`（Grpc.Tools 重新生成 `FlippingFun.cs`）；新增 `SnFlippingFunStateInfo.cs`（Round/Points[9]/Deck/Settled/RewardId/DrawCount/AwaitingSettlement/Records + Clone/Validate）；新增 `SnFlippingFunHelper.cs`（开放判定 1156∈OpenSystems；Flip：同牌位重复恢复原值不耗券、首次翻牌校验配置并 `RewardHelper.Consume` 421110×1、冻结 1..9 洗牌牌序按已翻张数取值、累计≥15 置 AwaitingSettlement；TryAutoSettle 背包不足保留待结算；Settle 按 pointRange 匹配唯一档位发奖、`DrawCount+1`、写最近 `recordCount=15` 条发奖记录；BuildState/BuildEmpty）；新增 `SnFlippingFunHandler.cs`（注册 80/228/229/230，`rejectUnknownFields:true`；C228 status0 未开放直接回空态 `{status:0,pointSum:0,drawCount:0}`，开放时已结算先 ResetSettled 再下发状态；status1 幂等结算并下发 S228；C229 翻牌后回 S229，已结算/背包不足时补下发 S228 或提示；C230 回角色最近发奖记录）；`RoleGameState.cs` 增加 `SnFlippingFun` 并 Clone；`GameRepository.cs` 判空与 `Validate()`；`PacketHandlerHelper.cs` 注册。
- **依赖说明与限制**：1156 在 1460/9377 配置带 `pf/openServers`，本地 `GameplaySystemHelper` 与线上一样不开放（线上只读 `isSysOpen(1156)=false`），玩法入口按配置保持关闭；协议与状态仍按线上空态响应。`drawCount` 客户端只用于 `checkHideBtn()=drawCount>=hideBtnTimes(4)`，因本局已翻数客户端可自行 `getFlippedCount()` 推导、跨局累计只能由服务端下发，本实现按“累计成功结算发奖次数”递增（每成功结算 +1）。`SNFlippingFunBaseConfig.blessingLimit/blessingValue1/blessingValue2` 客户端未引用且无行为说明，本轮未臆造祝福值机制。发奖记录保存在角色存档内最近 15 条（key=领奖 Unix 秒、value=发奖文本），未实现全服公共中奖名单（线上 1156 未开放无抓包证据）。
