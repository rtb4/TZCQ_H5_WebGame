using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>五行礼包的原生27系状态、购买、抽奖和额外奖励协议。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>登记已确认的五行礼包请求，购买及领奖只经角色候选保存。</summary>
    private void RegisterFiveElementsGiftHandlers()
    {
        RegisterEmpty(27, 93, QueryFiveElementsGiftAsync);
        RegisterBinary(27, 91, BuyFiveElementsGiftAsync);
        // 客户端「抽奖」大按钮走 27/92（GiftCC.sendFiveElementGiftLottery→sendInts(92,组号)），
        // 27/109 是五行灵珠窗口的入口；两者语义都是抽一次，共用同一执行器。
        RegisterBinary(27, 92, LotteryFiveElementsGiftAsync);
        RegisterBinary(27, 109, LotteryFiveElementsGiftAsync);
        RegisterBinary(27, 113, ClaimFiveElementsGiftExtraAsync);
    }

    /// <summary>处理单档非充值礼包购买；扣费、礼包、抽奖次数和购买位一同保存。</summary>
    /// <param name="session">持账号门的当前会话。</param><param name="body">groupId与index两个小端int。</param>
    /// <returns>候选提交及27/93权威状态同步完成。</returns>
    private async Task BuyFiveElementsGiftAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("五行礼包购买请求长度无效。");
        int groupId = BinaryPrimitives.ReadInt32LittleEndian(body);
        int index = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
            FiveElementsGiftHelper.BuyWithCurrency(candidate, config, groupId, index));
        await SendFiveElementsGiftStateAsync(session, role);
    }

    /// <summary>执行一次五行礼包抽奖；命中、奖励和次数在同一角色候选中保存。</summary>
    /// <param name="session">持账号门的当前会话。</param><param name="body">礼包组号单个小端int。</param>
    /// <returns>候选提交及权威抽奖状态发送完成。</returns>
    private async Task LotteryFiveElementsGiftAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("五行礼包抽奖请求长度无效。");
        int groupId = BinaryPrimitives.ReadInt32LittleEndian(body);
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
            FiveElementsGiftHelper.Lottery(candidate, config, groupId));
        await SendFiveElementsGiftStateAsync(session, role);
    }

    /// <summary>领取本组已满足的额外奖励；领取事实与配置奖励一同保存。</summary>
    /// <param name="session">持账号门的当前会话。</param><param name="body">礼包组号单个小端int。</param>
    /// <returns>候选提交及权威奖励状态发送完成。</returns>
    private async Task ClaimFiveElementsGiftExtraAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("五行礼包额外奖励请求长度无效。");
        int groupId = BinaryPrimitives.ReadInt32LittleEndian(body);
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
            FiveElementsGiftHelper.ClaimExtraReward(candidate, config, groupId));
        await SendFiveElementsGiftStateAsync(session, role);
    }

    /// <summary>查询礼包状态不创建或修改在线角色状态。</summary>
    /// <param name="session">当前会话。</param><returns>27/93全量状态发送完成。</returns>
    private Task QueryFiveElementsGiftAsync(ClientSession session) =>
        SendFiveElementsGiftStateAsync(session, roles.Peek(session));

    /// <summary>按客户端LotteryData顺序恢复四组状态，包括尚未购买的空组。</summary>
    /// <param name="session">接收状态的当前会话。</param><param name="role">权威角色快照。</param>
    /// <returns>27/93状态发送任务。</returns>
    private Task SendFiveElementsGiftStateAsync(ClientSession session, RoleInfo role)
    {
        using GameByteWriter writer = new();
        writer.Int(4);
        for (int groupId = 1; groupId <= 4; groupId++)
        {
            FiveElementsGiftGroupStateInfo state = FiveElementsGiftHelper.ReadState(role, groupId);
            writer.Int(groupId);
            writer.Int(state.LotteryTime);
            writer.Double(state.EndTime);
            writer.Int(state.ComebackMarker);
            writer.Int(state.ExtraRewardState);
            writer.Int(state.LotteryIndexHistory.Count);
            foreach (int index in state.LotteryIndexHistory)
                writer.Int(index);
            writer.Int(state.Purchased.Count);
            foreach ((int index, int value) in state.Purchased.OrderBy(pair => pair.Key))
            {
                writer.Int(index);
                writer.Int(value);
            }
        }
        return SendAsync(session, 27, 93, writer.ToArray());
    }
}
