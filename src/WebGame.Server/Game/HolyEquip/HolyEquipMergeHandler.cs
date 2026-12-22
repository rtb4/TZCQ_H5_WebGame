using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 荒古圣装的「神装打造」入口（客户端 RoleOldGodCC，系统号 83 = PackageID.shenwujindi）。
/// 客户端 HolyEquipMergePanel.onBtnMerge 只做消耗预检，真正的扣费与产出必须发 83/2
/// c2sHolyEquipMerge{index}；服务端此前没有任何 83 号处理器，面板点了没反应。
/// 配方表就是 HolyEquipMergeConfig：index → { cost[], reward[], itemId }。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>荒古圣装专用系统号（PackageID.shenwujindi）。</summary>
    private const int HolyEquipMergeSystemId = 83;

    /// <summary>绑定圣装信息与神装打造请求。</summary>
    private void RegisterHolyEquipMergeHandlers()
    {
        RegisterBinary(HolyEquipMergeSystemId, 1, SendHolyEquipMountInfoAsync);
        RegisterBinary(HolyEquipMergeSystemId, 2, MergeHolyEquipAsync);
        RegisterBinary(HolyEquipMergeSystemId, 5, SendHolyEquipStoneRankAsync);
    }

    /// <summary>荒古圣装宝石等级排行：本服没有跨服榜单，按“未上榜”回包，避免面板读到未定义字段。</summary>
    /// <param name="session">当前会话。</param><param name="body">c2sHolyEquipStoneLvRank 正文，携带档位编号。</param>
    /// <returns>83/5 发送完成的任务。</returns>
    private Task SendHolyEquipStoneRankAsync(ClientSession session, byte[] body)
    {
        _ = body;
        return SendAsync(session, HolyEquipMergeSystemId, 5, PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, 0); // pos：0 表示本服没有该宝石的排名记录
            PacketHelper.Int(output, 2, 0); // rank：同理置零
        }));
    }

    /// <summary>下发圣装展示列表；本地服没有任何已展示的坐骑式挂件，回空列表。</summary>
    /// <param name="session">当前会话。</param><param name="body">客户端正文，未使用。</param>
    /// <returns>83/1 发送完成的任务。</returns>
    private Task SendHolyEquipMountInfoAsync(ClientSession session, byte[] body) =>
        SendAsync(session, HolyEquipMergeSystemId, 1, []);

    /// <summary>按 HolyEquipMergeConfig 的配方扣除消耗并产出目标圣装。</summary>
    /// <param name="session">持有账号门的准确会话。</param>
    /// <param name="body">c2sHolyEquipMerge 正文，field1 = 配方index。</param>
    /// <returns>83/2 回执与背包差异同步完成的任务。</returns>
    private async Task MergeHolyEquipAsync(ClientSession session, byte[] body)
    {
        Dictionary<int, object> fields = PacketHelper.Read(body);
        int index = PacketHelper.Int(fields, 1);
        JsonElement table = config.Table("HolyEquipMergeConfig");
        if (index <= 0 || !table.TryGetProperty(index.ToString(CultureInfo.InvariantCulture),
                out JsonElement rule) || rule.ValueKind != JsonValueKind.Object)
            throw new GameplayException("该圣装的打造配方尚未开放。");
        if (!rule.TryGetProperty("cost", out JsonElement cost) || cost.ValueKind != JsonValueKind.Array ||
            cost.GetArrayLength() == 0)
            throw new GameplayException("该圣装的打造消耗配置缺失。");
        if (!rule.TryGetProperty("reward", out JsonElement reward) || reward.ValueKind != JsonValueKind.Array ||
            reward.GetArrayLength() == 0)
            throw new GameplayException("该圣装的打造产物配置缺失。");
        RewardInfo[] costs = RewardHelper.Read(cost);
        RewardInfo[] rewards = RewardHelper.Read(reward);
        // 融合/打造前留一份快照，提交后按槽位差异推送 127/12，客户端装备面板才会换成新阶。
        RoleInfo before = roles.Get(session);
        RoleInfo after = await CommitGameplayAsync(session, role =>
        {
            // 帝皇装备「融合」与「打造」共用 83/2：配方 cost[0] 是当前那件装备本体
            // （如荒古※帝皇◆斗笠·6阶 80206 → 80207 的配方 cost=[80206,80205,金币]）。
            // 客户端融合面板只校验 cost.slice(1)，因为 cost[0] 就是身上穿的那件；
            // 旧实现把 cost[0] 也从背包扣，背包里没有第二件同名装备就恒报“道具数量不足”，
            // 表现为帝皇融合/荒古升阶点了没反应。这里按“身上是否正穿着 cost[0]”分叉：
            // 穿着就只扣其余材料，并把同一件装备原位升阶；否则按普通打造整份扣费产出新件。
            ItemInfo? worn = costs.Length > 1 && costs[0].Type == 1
                ? role.Game.Items.FirstOrDefault(item => item.EquipSlot >= 0 && item.Count == 1 &&
                    item.ItemId == costs[0].Id)
                : null;
            if (worn is null)
            {
                RewardHelper.Consume(role, config, costs);
                RewardHelper.Apply(role, config, rewards);
            }
            else
            {
                RewardHelper.Consume(role, config, costs.Skip(1));
                // 原位换成高一阶同名装备：Uid/槽位保持不变，属性由 ItemId 重新计算。
                worn.ItemId = rewards[0].Id;
                worn.Attributes.Clear();
            }
        });
        // 先回 83/2 让融合动画与面板收尾，再按槽位差异推装备变更（融合是原位换阶，UID 不变）。
        await SendAsync(session, HolyEquipMergeSystemId, 2,
            PacketHelper.Write(output => PacketHelper.Int(output, 1, index)));
        // 荒古圣装「升阶/进阶」的打造件通常还在背包里（未穿戴）：旧实现只推了装备槽差异，
        // 背包没有收到 3/3、3/4，面板重开后仍是旧阶，表现为“提示进阶成功但实际没变化”。
        await SendItemChangesAsync(session, before, after);
        await SendEquipmentChangesAsync(session, before, after);
        // 荒古圣装的进阶材料（80205 荒古原石等）只有少量、常一次扣光；逐件差异包在客户端
        // 进阶面板里不会重算“拥有数量”，表现为“材料明明没有了，界面仍显示有，点进阶却说道具不够”。
        // 打造成功后额外推一次容器全量包，让面板按服务端真实数量刷新。
        foreach (int bag in new[] { 1, 2, 8 })
            await SendBagAsync(session, after, bag);
    }
}
