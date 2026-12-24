using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 行会仓库（客户端 PackageID.GuildWarehouse=64，主包模块 533159 GuildWarehouseCC）配置读取、
/// 协议正文编码与 Status 诊断。r183 接入仓库数据/记录/回收偏好查询、显示与自动回收设置、
/// 回收偏好设置以及不限购特惠兑换（C64/1/2/6/7/8/9/10/11 → S64/1/2/6/7/11）；
/// r184 接入存入 C64/3、取出 C64/4、批量销毁 C64/5 与行会公共仓库物品/属性/记录存储
/// （S64/1 全量仓库物品、S64/2 操作记录、S64/3 存入物品、S64/4 取出删除、S64/5 销毁删除）。
/// </summary>
internal static class GuildWarehouseHelper
{
    /// <summary>固定客户端 PackageID.GuildWarehouse 的系统号。</summary>
    public const int SystemId = 64;

    /// <summary>角色 Counters：已购买不限购特惠次数（0..buyMaxCfgId）。</summary>
    public const string BuyTimeCounter = "guild-warehouse:buy-time";

    /// <summary>角色 Counters：是否仅显示可上架/推荐物品（0/1，对应 isShowUp）。</summary>
    public const string ShowUpCounter = "guild-warehouse:show-up";

    /// <summary>角色 Counters：单击是否直接存取（0/1，对应 isSingleStorage）。</summary>
    public const string SingleStorageCounter = "guild-warehouse:single-storage";

    /// <summary>角色 Counters：自动回收开关（0/1，对应 autoRecycle）。</summary>
    public const string AutoRecycleCounter = "guild-warehouse:auto-recycle";

    /// <summary>角色 Counters 前缀：回收偏好项，键为 guild-warehouse:recycle:{GuildDepotItemConfig.index}，值 0/1。</summary>
    public const string RecycleIndexPrefix = "guild-warehouse:recycle:";

    public const int DefaultBuyMaxCfgId = 15;
    public const int DefaultLimit = 999;
    public const int DefaultScoreId = 69;
    public const int DefaultMinGridNum = 20;

    /// <summary>每个行会保留的行会仓库操作记录上限（r184，超出裁剪最旧记录）。</summary>
    public const int HistoryLimit = 200;

    /// <summary>读取 GuildDepotBaseconfig（缺失/非法回退本地 1460 默认值）。</summary>
    public static (int BuyMaxCfgId, int Limit, int ScoreId, int MinGridNum) BaseSettings(GameConfig config)
    {
        JsonElement row = Table(config, "GuildDepotBaseconfig");
        int buyMax = Int(row, "buyMaxCfgId", DefaultBuyMaxCfgId);
        if (buyMax <= 0) buyMax = DefaultBuyMaxCfgId;
        int limit = Int(row, "limit", DefaultLimit);
        if (limit <= 0) limit = DefaultLimit;
        int scoreId = Int(row, "scoreId", DefaultScoreId);
        if (scoreId <= 0) scoreId = DefaultScoreId;
        int minGrid = Int(row, "minGridNum", DefaultMinGridNum);
        if (minGrid <= 0) minGrid = DefaultMinGridNum;
        return (buyMax, limit, scoreId, minGrid);
    }

    /// <summary>读取不限购特惠 GuildDepotFirstConfig[buyTime+1] 的消耗与奖励。</summary>
    public static bool TryFirstRow(GameConfig config, int cfgId, out RewardInfo[] costs, out RewardInfo[] rewards, out int count)
    {
        costs = [];
        rewards = [];
        count = 0;
        JsonElement root = Table(config, "GuildDepotFirstConfig");
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty(cfgId.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object)
            return false;
        count = Int(row, "count", cfgId);
        if (!row.TryGetProperty("cost", out JsonElement costArray) || costArray.ValueKind != JsonValueKind.Array ||
            costArray.GetArrayLength() == 0 ||
            !row.TryGetProperty("rewards", out JsonElement rewardArray) || rewardArray.ValueKind != JsonValueKind.Array ||
            rewardArray.GetArrayLength() == 0)
            return false;
        try
        {
            costs = RewardHelper.Read(costArray);
            rewards = RewardHelper.Read(rewardArray);
        }
        catch (Exception)
        {
            costs = [];
            rewards = [];
            return false;
        }
        return costs.Length > 0 && rewards.Length > 0;
    }

    /// <summary>读取角色计数器整数值。</summary>
    public static int Counter(RoleInfo role, string key, int fallback = 0) =>
        role.Game.Counters.TryGetValue(key, out int value) ? value : fallback;

    /// <summary>读取已购特惠次数并限制在 0..buyMaxCfgId。</summary>
    public static int BuyTime(RoleInfo role, GameConfig config)
    {
        (int buyMax, _, _, _) = BaseSettings(config);
        return Math.Clamp(Counter(role, BuyTimeCounter), 0, buyMax);
    }

    /// <summary>读取显示设置 isShowUp（0/1）。</summary>
    public static int ShowUp(RoleInfo role, GameConfig config) =>
        Counter(role, ShowUpCounter) != 0 ? 1 : 0;

    /// <summary>读取存储设置 isSingleStorage（0/1）。</summary>
    public static int SingleStorage(RoleInfo role, GameConfig config) =>
        Counter(role, SingleStorageCounter) != 0 ? 1 : 0;

    /// <summary>读取自动回收开关 autoRecycle（0/1）。</summary>
    public static int AutoRecycle(RoleInfo role, GameConfig config) =>
        Counter(role, AutoRecycleCounter) != 0 ? 1 : 0;

    /// <summary>写入 S64/6 postUpdateInfos：int[3] buyTime/isShowUp/isSingleStorage。</summary>
    public static void WriteInfo(GameByteWriter writer, RoleInfo role, GameConfig config)
    {
        writer.Int(BuyTime(role, config));
        writer.Int(ShowUp(role, config));
        writer.Int(SingleStorage(role, config));
    }

    /// <summary>写入 S64/11 doAutoRecycleState：int autoRecycle。</summary>
    public static void WriteAutoRecycle(GameByteWriter writer, RoleInfo role, GameConfig config) =>
        writer.Int(AutoRecycle(role, config));

    /// <summary>
    /// 读取 GuildDepotItemConfig[itemId] 的取出消耗 costs 与 mainLand 门槛（r184）。
    /// 本地 1460 配置 648 项均为装备（EquipConfig 存在）、mainLand=7、costs=[货币69 行会积分]。
    /// </summary>
    public static bool TryDepotItem(GameConfig config, int itemId, out RewardInfo[] costs, out int mainLand)
    {
        costs = [];
        mainLand = 0;
        if (itemId <= 0)
            return false;
        JsonElement root = Table(config, "GuildDepotItemConfig");
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty(itemId.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object)
            return false;
        mainLand = Int(row, "mainLand", 0);
        if (!row.TryGetProperty("costs", out JsonElement costArray) || costArray.ValueKind != JsonValueKind.Array)
            return false;
        try
        {
            costs = RewardHelper.Read(costArray);
        }
        catch (Exception)
        {
            costs = [];
            return false;
        }
        return true;
    }

    /// <summary>读取 WorldMapConfig[mainLand].btnText（客户端 Lang.guild61 的 $$ 文案，本地 7=第7大陆）。</summary>
    public static string WorldMapButtonText(GameConfig config, int mainLand)
    {
        JsonElement root = Table(config, "WorldMapConfig");
        if (root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty(mainLand.ToString(CultureInfo.InvariantCulture), out JsonElement row) &&
            row.ValueKind == JsonValueKind.Object &&
            row.TryGetProperty("btnText", out JsonElement text) && text.ValueKind == JsonValueKind.String)
        {
            string? value = text.GetString();
            if (!string.IsNullOrWhiteSpace(value))
                return value.Trim();
        }
        return $"第{mainLand}大陆";
    }

    /// <summary>
    /// 写入 S64/1 doWarehouseData：int flag=0（客户端清空 itemDataDict/itemNum 后全量重建）+
    /// int count + count×(double handle, int configID, int count)（r184 行会公共仓库物品）。
    /// </summary>
    public static void WriteWarehouse(GameByteWriter writer, IReadOnlyList<GuildPublicState.GuildWarehouseItem> items)
    {
        writer.Int(0);
        writer.Int(items.Count);
        foreach (GuildPublicState.GuildWarehouseItem item in items)
        {
            writer.Double(item.Handle);
            writer.Int(item.ItemId);
            writer.Int(item.Count);
        }
    }

    /// <summary>
    /// 写入 S64/2 postRecords：int count + count×(int optType, int itemId, double time, string name, int count)
    /// （客户端 GuildWarehouseRecordData 0 取出/1 存放/2 删除；r184 行会公共仓库操作记录）。
    /// </summary>
    public static void WriteRecords(GameByteWriter writer, IReadOnlyList<GuildPublicState.GuildWarehouseHistory> records)
    {
        writer.Int(records.Count);
        foreach (GuildPublicState.GuildWarehouseHistory record in records)
        {
            writer.Int(record.OptType);
            writer.Int(record.ItemId);
            writer.Double(record.Time);
            writer.String(record.Name ?? "");
            writer.Int(record.Count);
        }
    }

    /// <summary>
    /// 写入 S64/7 doUpdateRecycleStates：int count + count×(int key=ceil(index/32), double bitmask)。
    /// 仅汇总角色 Counters 中值为 1 的回收偏好项；客户端按 (index-1)%32 还原 recycleChbMap[itemId]。
    /// </summary>
    public static int WriteRecycleStates(GameByteWriter writer, RoleInfo role)
    {
        SortedDictionary<int, long> masks = [];
        foreach (KeyValuePair<string, int> pair in role.Game.Counters)
        {
            if (pair.Value == 0 || !pair.Key.StartsWith(RecycleIndexPrefix, StringComparison.Ordinal))
                continue;
            if (!int.TryParse(pair.Key[RecycleIndexPrefix.Length..], NumberStyles.None,
                    CultureInfo.InvariantCulture, out int index) || index < 1)
                continue;
            int key = (index + 31) / 32;
            int bit = (index - 1) % 32;
            masks.TryGetValue(key, out long mask);
            masks[key] = mask | (1L << bit);
        }
        writer.Int(masks.Count);
        foreach (KeyValuePair<int, long> pair in masks)
        {
            writer.Int(pair.Key);
            writer.Double(pair.Value);
        }
        return masks.Count;
    }

    /// <summary>回收偏好键。</summary>
    public static string RecycleKey(int index) => RecycleIndexPrefix + index.ToString(CultureInfo.InvariantCulture);

    /// <summary>GuildDepotItemConfig 配置索引统计（itemId→{index,...}，本地 648 项，index 1..648）。</summary>
    public static (int ItemCount, int IndexCount, int MaxIndex) ItemSummary(GameConfig config)
    {
        JsonElement root = Table(config, "GuildDepotItemConfig");
        if (root.ValueKind != JsonValueKind.Object)
            return (0, 0, 0);
        HashSet<int> indexes = [];
        foreach (JsonProperty pair in root.EnumerateObject())
        {
            if (pair.Value.ValueKind != JsonValueKind.Object)
                continue;
            int index = Int(pair.Value, "index", 0);
            if (index > 0)
                indexes.Add(index);
        }
        return (root.EnumerateObject().Count(), indexes.Count, indexes.Count == 0 ? 0 : indexes.Max());
    }

    /// <summary>校验 index 是否属于 GuildDepotItemConfig.index 集合。</summary>
    public static bool IsValidItemIndex(GameConfig config, int index)
    {
        if (index <= 0)
            return false;
        JsonElement root = Table(config, "GuildDepotItemConfig");
        if (root.ValueKind != JsonValueKind.Object)
            return false;
        foreach (JsonProperty pair in root.EnumerateObject())
        {
            if (pair.Value.ValueKind == JsonValueKind.Object && Int(pair.Value, "index", 0) == index)
                return true;
        }
        return false;
    }

    /// <summary>回收配置统计：页签数与分组条目数（GuildDepotRecycleConfig）。</summary>
    public static (int TabCount, int GroupCount, int ItemCount) RecycleSummary(GameConfig config)
    {
        JsonElement root = Table(config, "GuildDepotRecycleConfig");
        if (root.ValueKind != JsonValueKind.Object)
            return (0, 0, 0);
        int tabs = 0;
        int groups = 0;
        HashSet<int> items = [];
        foreach (JsonProperty tab in root.EnumerateObject())
        {
            if (tab.Value.ValueKind != JsonValueKind.Object)
                continue;
            tabs++;
            foreach (JsonProperty group in tab.Value.EnumerateObject())
            {
                if (group.Value.ValueKind != JsonValueKind.Object)
                    continue;
                groups++;
                if (group.Value.TryGetProperty("itemList", out JsonElement list) &&
                    list.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement entry in list.EnumerateArray())
                    {
                        if (entry.TryGetInt32(out int itemId))
                            items.Add(itemId);
                    }
                }
            }
        }
        return (tabs, groups, items.Count);
    }

    /// <summary>行会仓库 Status 诊断（挂载到 /api/guild/status 的 config.warehouse）。</summary>
    public static object Status(GameConfig config)
    {
        (int buyMax, int limit, int scoreId, int minGrid) = BaseSettings(config);
        (int itemCount, int indexCount, int maxIndex) = ItemSummary(config);
        (int recycleTabs, int recycleGroups, int recycleItems) = RecycleSummary(config);
        List<object> firstRows = [];
        for (int cfgId = 1; cfgId <= buyMax; cfgId++)
        {
            if (!TryFirstRow(config, cfgId, out RewardInfo[] costs, out RewardInfo[] rewards, out int count))
                continue;
            firstRows.Add(new
            {
                cfgId,
                count,
                cost = costs.Select(item => new { type = item.Type, id = item.Id, count = item.Count }).ToArray(),
                rewards = rewards.Select(item => new { type = item.Type, id = item.Id, count = item.Count }).ToArray()
            });
        }
        return new
        {
            implemented = true,
            systemId = SystemId,
            packageId = "PackageID.GuildWarehouse",
            dataClass = "GuildWarehouseCC（主包模块 533159；数据类 GuildWarehouseItemData 模块 923954、GuildWarehouseRecordData 模块 805557）",
            protocols = new
            {
                c2s = new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 },
                s2c = new[] { 1, 2, 3, 4, 5, 6, 7, 11 },
                notRegisteredC2s = Array.Empty<int>()
            },
            baseConfig = new
            {
                buyMaxCfgId = buyMax,
                limit,
                scoreId,
                scoreName = "行会积分",
                minGridNum = minGrid,
                itemCount,
                indexCount,
                maxIndex
            },
            recycleConfig = new
            {
                tabCount = recycleTabs,
                groupCount = recycleGroups,
                itemCount = recycleItems,
                keyRule = "客户端 C64/8 发送 GuildDepotItemConfig.index；服务端按 key=ceil(index/32)、bit=(index-1)%32 汇总后经 S64/7 返回 int key + double bitmask",
                storage = "角色 StateJson.Counters guild-warehouse:recycle:{index}=0/1（增量保存）"
            },
            firstRows,
            rules = new
            {
                c1 = "C64/1 空包（GuildWarehouseCC.reqServerData→sendWarehouseData）：校验已入会（否则「您尚未加入行会。」）→ 下发 S64/1 int flag=0 + int count + count×(double handle,int configID,int count)（r184 行会公共仓库当前全部物品，按 handle 升序；空仓 count=0），随后主动补发 S64/6 postUpdateInfos 与 S64/11 doAutoRecycleState",
                c2 = "C64/2 空包（sendReqRecords）：校验已入会 → 下发 S64/2 int count + count×(int optType,int itemId,double time,string name,int count)（r184 行会公共仓库最近操作记录，时间升序；optType 0 取出/1 存放/2 删除）",
                c3 = "C64/3（double handle + int count，12 字节；sendPushToWarehouse(uid,count)）：校验已入会、handle 为正整数、count>0、角色主背包存在该未穿戴物品且数量足够（否则「物品不存在或数量不足。」）、非绑定（否则「绑定物品无法存入行会仓库。」）、ItemId 属于 GuildDepotItemConfig 648 项（否则「该物品无法存入行会仓库。」）、仓库条目数<limit(999)（否则「行会仓库容量已满。」）；角色事务 BagHelper.Remove 扣背包，Gate 内 DepositWarehouse 写入公共仓库（保留完整实例属性/星数/绑定/投保等）与 optType=1 记录；成功向同会在线成员广播 S64/3(double handle,int configID,int count)",
                c4 = "C64/4（double handle + int count，12 字节；sendTakeOutItem(handle,count)）：校验已入会、handle 正整数、count>0、仓内存在该 handle 且数量足够（否则「行会仓库物品不存在。」「行会仓库物品数量不足。」）、GuildDepotItemConfig[itemId] 配置存在、mainLand(7) 门槛（MainlandHelper.DailyMainLandLevel < mainLand 时「达到第7大陆才能兑换。」对齐客户端 Lang.guild61+WorldMapConfig[7].btnText）；角色事务 RewardHelper.Consume 扣 costs（货币69 行会积分；不足「货币不足。」）并 BagHelper.AddInstance 返还完整实例（重新分配 UID、保留属性/绑定/星数），Gate 内 WithdrawWarehouse 删除/减量并写 optType=0 记录；成功后广播 S64/4(double handle,int count)，若部分取出剩余>0 补发 S64/3(handle,configID,remaining)",
                c5 = "C64/5（int count + count×double handles；sendRecycle→确认→sendRecycleToServer(handles)）：校验已入会、body 长度、count 1..limit(999)、handle 正整数、操作者 myOffice>MEMBER(0)（对齐客户端 GuildWarehousePanel.btnRecycle 仅 myOffice>0 可见；普通成员拒绝「只有精英及以上成员可以销毁行会仓库物品。」）；Gate 内 DestroyWarehouse 去重删除存在的仓内物品及其属性行（不存在的 handle 忽略，对齐客户端 doRecycleItems），每个实际删除物品写 optType=2 记录（count=物品数量），不返还任何物品或货币；成功后向同会在线成员广播 S64/5(int count + count×double handles，实际删除集合)",
                c6 = "C64/6 空包（sendNoLimitBuyItem）：校验已入会、已购次数 buyTime<GuildDepotBaseconfig.buyMaxCfgId(15)（否则「行会仓库特惠已全部购买。」）、GuildDepotFirstConfig[buyTime+1] 存在；角色事务 RewardHelper.Consume 扣 cost（第1档=货币69 行会积分 10,000,000，逐档翻倍）并 Apply rewards（每档货币33 灵符 200,000），Counters guild-warehouse:buy-time+1；成功回 S64/6 新 buyTime",
                c7 = "C64/7 空包（sendReqRecycleStates）：校验已入会 → 下发 S64/7 count + count×(int key, double bits)，仅包含值为1的回收偏好项",
                c8 = "C64/8（int count + count×(int index,int state)）：校验已入会、count 1..indexCount、每个 index 属于 GuildDepotItemConfig.index 集合（否则「行会仓库回收配置不存在。」）、state∈{0,1}（否则「回收设置无效。」）；写 Counters guild-warehouse:recycle:{index}=state；无下行回包",
                c9 = "C64/9（int 0/1）：校验已入会与取值（否则「显示设置无效。」）→ 保存 guild-warehouse:show-up → 回 S64/6",
                c10 = "C64/10（int 0/1）：校验已入会与取值（否则「存储设置无效。」）→ 保存 guild-warehouse:single-storage → 回 S64/6",
                c11 = "C64/11（int 0/1）：校验已入会与取值（否则「自动回收设置无效。」）→ 保存 guild-warehouse:auto-recycle → 回 S64/11",
                clientRule = "GuildWarehouseCC：C64/1 与 C64/7 由 reqServerData() 自动发送（2 秒客户端冷却，force 传 true 绕过）；GuildWarehousePanel.open 调 reqServerData 并消费 getBagItems/getWarehouseItems（getWarehouseItems 首位插入不限购项 handle=-1，isShowUp 时仅 isCanUp 物品显示）；GuildWarehouseBagIcon 双击 sendPushToWarehouse(e.uid,e.count)（C64/3），单击在 isSingleStorage 时同左否则 ItemShow.showTips；GuildWarehouseIcon 双击 sendTakeOutItem(e.handle,e.count)（C64/4），单击在回收窗口为勾选/取消否则 isSingleStorage 时同左；sendTakeOutItem 发包前本地校验背包未满、itemDataDict[handle] 存在、mainLand 门槛（iSubRoles.mainLandLv<mainLand 时提示 langF(Lang.guild61,WorldMapConfig[mainLand].btnText)）、isConsumeEnough(GuildDepotItemConfig[configID].costs,true)；doPushToWarehouse(S64/3) 调 addItem(double handle,int configID,int count) 更新 itemDataDict/itemNum；doTakeOutItem(S64/4) 读 double handle+int count 后无条件 delItem(handle)；sendRecycle 无选中提示 Lang.guild62，有选中弹 ComWarnWin Lang.guild63，确认后 sendRecycleToServer(handles) 发 C64/5；doRecycleItems(S64/5) 读 int count+count×double handle 逐个 delItem（不存在忽略）；sendReqRecords(C64/2) 后 postRecords 按 time 升序排序；GuildWarehouseRecordData.getEventStr 按 optType 0/1/2 取 Lang.guild59/58/69",
                storage = "行会公共存储：GuildPublicInfo_WarehouseItems（按 GuildId+Handle 唯一，含完整实例字段：ItemId/Count/Bind/CountryWarSeason/WhiteStar/GoldStar/SupId/Insured/AutoInsure/InsureFlag/DepositedByActorId/DepositedAt）、GuildPublicInfo_WarehouseAttrs（每属性一行 AttrKey/AttrValue，避免 VARCHAR(255) 截断）、GuildPublicInfo_WarehouseRecords（每行会保留最近 200 条）；角色个人设置/首购次数/回收偏好仍在角色 StateJson.Counters guild-warehouse:*（r183）"
            },
            clientContract = new
            {
                newNetMsg = "S64/1 doWarehouseData(int flag,int count,count×(double handle,int configID,int count))；S64/2 postRecords(int count,count×(int optType,int itemId,double time,string name,int count))；S64/3 doPushToWarehouse(double handle,int configID,int count)；S64/4 doTakeOutItem(double handle,int count)；S64/5 doRecycleItems(int count,count×double handle)；S64/6 postUpdateInfos(int[3] buyTime,isShowUp,isSingleStorage)；S64/7 doUpdateRecycleStates(int count,count×(int key,double bits))；S64/11 doAutoRecycleState(int autoRecycle)",
                sendWarehouseData = "C64/1 sendBaseProto(1)，由 reqServerData 调用",
                sendReqRecords = "C64/2 sendBaseProto(2)",
                sendPushToWarehouse = "C64/3：getBytes(3).writeDouble(uid/handle)+writeInt(count)，GuildWarehouseBagIcon 双击（uid）或单击 isSingleStorage（handle）调用",
                sendTakeOutItem = "C64/4：getBytes(4).writeDouble(handle)+writeInt(count)，GuildWarehouseIcon 双击或单击 isSingleStorage 调用",
                sendRecycle = "GuildWarehouseRecycleWin.btnRecycle→GuildWarehouseCC.sendRecycle()：校验 selectedItems 非空→showComWarn(Lang.guild63)→okFunc sendRecycleToServer(handles)",
                sendRecycleToServer = "C64/5：getBytes(5).writeInt(count)+count×writeDouble(handle)，确认后调用并清空 selectedItems",
                sendNoLimitBuyItem = "C64/6 sendBaseProto(6)，由 GuildWarehouseIcon 点击不限购格（handle=-1）且 isConsumeEnough(GuildDepotFirstConfig[buyTime+1].cost) 后调用",
                sendReqRecycleStates = "C64/7 sendBaseProto(7)，由 reqServerData 调用",
                sendSetRecycleStates = "C64/8：int count + count×(int GuildDepotItemConfig[itemId].index,int state)，由回收窗口勾选/取消调用",
                sendSetShowUpItem = "C64/9：getBytes(9).writeInt(isShowUp?1:0)，GuildWarehousePanel.onChbShowUp 调用",
                sendSetSingleGet = "C64/10：getBytes(10).writeInt(isSingleStorage?1:0)，GuildWarehousePanel.onChbStore 调用",
                sendSetAutoRecycle = "C64/11：getBytes(11).writeInt(this.autoRecycle)，GuildWarehouseRecycleWin.onBtnChbAuto 调用（先设置本地 autoRecycle）"
            },
            notImplemented = new[]
            {
                "行会仓库按行会公共共享物品/属性/记录（r184，对齐主包 GuildWarehouseCC 的 itemDataDict 仓库语义）；设置项 isShowUp/isSingleStorage/autoRecycle/buyTime/回收偏好仍按角色个人 Counters 持久化（原服是否行会共享未抓包确认）",
                "C64/5 销毁仅删除仓内物品并写 optType=2 记录，不返还任何物品/货币（主包 doRecycleItems 与回收窗口无返还处理）；权限按客户端 btnRecycle 可见条件 myOffice>MEMBER(0) 即精英及以上，无更细权限/管理层日志证据",
                "操作记录每行会保留最近 200 条（超出裁剪最旧）；原服记录上限/排序未抓包确认；记录时间使用服务器 UTC Unix 秒（double）",
                "存入 C64/3 仅允许角色主背包（BagType=1、未穿戴、非绑定）且 ItemId 属于 GuildDepotItemConfig 648 项（本地全部为装备、mainLand=7、costs 为货币69 行会积分）；取出 C64/4 校验大陆等级 MainlandHelper.DailyMainLandLevel>=mainLand 与 costs 余额；未做真实鼠标点击/截图，未验证跨服仓库（Lang.guild60 跨服无法查看）",
                "测试仅 testuser01(Id1)/testuser02(Id3) 单页顺序操作；未测并发存入/取出/销毁、多行会隔离压测、记录 200 条裁剪边界（代码已实现，未实测 201 条）、非空装备属性行往返（测试物品 Attributes 为空）"
            },
            onlineBasis = "本地 1460 decoded-config：GuildDepotBaseconfig={buyMaxCfgId:15,limit:999,minGridNum:20,scoreId:69,recycleTabName:[{tab:1,name:装备}]}；GuildDepotFirstConfig 15 档 cost=[{id:69,type:0,count:10000000×2^(n-1)}]、rewards=[{id:33,type:0,count:200000}]；GuildDepotItemConfig 648 项 itemId→{index:1..648,costs:[{id:69,type:0,count:10..500}],rewards:[货币69同值],mainLand:7,sort}，648 项全部在 EquipConfig 中（装备 overlay=1 不可堆叠），index1=1000551 costs=20、index33=1000591 costs=60、index34=1000592 costs=60；WorldMapConfig[7].btnText=第7大陆；LanguageConfig guild57=存储记录/guild58=存放/guild59=取出/guild60=跨服无法查看行会仓库/guild61=达到$$才能兑换/guild62=请选择需要销毁的物品/guild63=行会仓库物品销毁后将无法复原/guild69=删除；MoneyConfig[69]=行会积分。主包模块 533159 GuildWarehouseCC（sysId=PackageID.GuildWarehouse=64）：regNetMsg(1 doWarehouseData/2 postRecords/3 doPushToWarehouse/4 doTakeOutItem/5 doRecycleItems/6 postUpdateInfos/7 doUpdateRecycleStates/11 doAutoRecycleState)；sendPushToWarehouse(t,e)=getBytes(3).writeDouble(t)+writeInt(e)；sendTakeOutItem(t,e) 本地校验 !iBag.isFull(!0)、itemDataDict[t]、GuildDepotItemConfig[o].mainLand（iSubRoles.mainLandLv<mainLand 提示 langF(Lang.guild61,WorldMapConfig[mainLand].btnText)）、isConsumeEnough(n.costs,!0) 后 getBytes(4).writeDouble(t)+writeInt(e)；sendRecycleToServer(handles)=getBytes(5).writeInt(len)+len×writeDouble(handle)；addItem(t) 先 readDouble handle，已存在则 readInts(2)[1] 更新 count，否则 GuildWarehouseItemData.parser(t,handle) 读 int[2](configID,count)；doTakeOutItem(t) 读 double handle+int count 后无条件 delItem(handle)；doRecycleItems(t) 读 int count+count×double handle，存在则 delItem（不存在忽略）；GuildWarehouseRecordData(805557) 读 int[2](optType,itemId)+double time+string name+int count；GuildWarehouseBagIcon(305765) 双击 sendPushToWarehouse(e.uid,e.count)、单击 isSingleStorage 时 sendPushToWarehouse(e.handle,e.count)；GuildWarehouseIcon(468229) 双击 sendTakeOutItem(e.handle,e.count)；GuildWarehousePanel(8180000 区) btnRecycle.visible = iGuild.myOffice>GuildOffice.MEMBER(0)；GuildOffice 模块 601085：MEMBER=0/JINGYING=1/TANGZHU=2/HUFA=3/ZHANGLAO=4/FUBANGZHU=5/BANGZHU=6；GuildWarehouseRecycleWin(830336) btnRecycle→sendRecycle()；ItemData(462848) handle getter/setter 等同 uid，parser 读 double handle+int[5](configID,count,bagType,isBind,index)。r184 未登录线上 9377 抓包、未做 CDP 探针（只读 Edge 9237 与驱动日志未触碰）",
            verification = "analysis/9377/guild-warehouse-storage-r184-verification-20261223.json"
        };
    }

    private static JsonElement Table(GameConfig config, string name)
    {
        try { return config.Table(name); }
        catch (Exception) { return default; }
    }

    private static int Int(JsonElement row, string name, int fallback) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) ? number : fallback;
}
