using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>模块887750的分类充值额度与终身福利，所有领取均先保存候选再通知。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>登记原生终身福利领取及已接通的抵扣购买入口，不改变原客户端系统号。</summary>
    private void RegisterRechargeHandlers()
    {
        RegisterEmpty(27, 67, ClaimRealDailyAsync);
        RegisterEmpty(27, 68, ClaimRealBackfillAsync);
        // C27/11：开服活动"每日充值"(OSATarget0Panel4)的 sendMuchDayRecReward 无正文领取。
        RegisterEmpty(27, 11, ClaimMultiDayRechargeAsync);
        // C27/83：每日累充(DayRechargeCC)的 sendGetGift，正文只有一个int档位。
        RegisterBinary(27, 83, ClaimDailyRechargeAsync);
        // 终身无忧/征服异界：C27/71 领当日奖励、C27/72 领终身任务奖励，正文均为一个int编号。
        RegisterBinary(27, 71, ClaimLifeCardDailyAsync);
        RegisterBinary(27, 72, ClaimLifeCardTaskAsync);
        RegisterUniqueGiftHandlers();
        RegisterRechargePurchaseHandlers();
    }

    /// <summary>领取当前最高档当日福利，已领请求只重发权威状态，不重复保存或发奖。</summary>
    /// <param name="session">已认证并持账号门的准确角色会话。</param>
    /// <returns>候选提交及状态通知完成的任务。</returns>
    private async Task ClaimRealDailyAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        if (RechargeHelper.GetRealRebateState(role, config).TodayClaimed)
        {
            await SendRealRebateStateAsync(session, role);
            return;
        }
        // 统一提交会把新增实物、领取日及已发面值写入同一角色行，失败不发布。
        await CommitGameplayAsync(session, candidate => RechargeHelper.ClaimRealDaily(candidate, config));
    }

    /// <summary>补齐全部欠领和升档差额；没有欠领的重复请求只刷新原生面板。</summary>
    /// <param name="session">已认证并持账号门的准确角色会话。</param>
    /// <returns>候选提交及状态通知完成的任务。</returns>
    private async Task ClaimRealBackfillAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        if (RechargeHelper.GetRealRebateState(role, config).PendingAmount == 0)
        {
            await SendRealRebateStateAsync(session, role);
            return;
        }
        await CommitGameplayAsync(session, candidate => RechargeHelper.ClaimRealBackfill(candidate, config));
    }

    /// <summary>领取开服活动"每日充值"当前连充档位；未达标或已领只重发权威三元组状态。</summary>
    /// <param name="session">已认证并持账号门的准确角色会话。</param>
    /// <returns>候选提交及S27/12状态通知完成的任务。</returns>
    private async Task ClaimMultiDayRechargeAsync(ClientSession session)
    {
        bool claimed = false;
        // 成功时统一差异通知会因 MultiDay* 字段变化自动重发完整充值状态(含S27/12)。
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
            claimed = MultiDayRechargeHelper.Claim(candidate, config));
        if (!claimed)
            await SendMultiDayRechargeStateAsync(session, after);
    }

    /// <summary>领取每日累充的指定档位并回发权威可领取次数。</summary>
    /// <param name="session">已认证并持账号门的准确角色会话。</param>
    /// <param name="body">四字节档位编号。</param>
    /// <returns>候选提交与S27/82重发完成的任务。</returns>
    private async Task ClaimDailyRechargeAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("每日累充领取参数长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
            DailyRechargeHelper.Claim(candidate, config, id));
        await SendDailyRechargeStateAsync(session, after);
    }

    /// <summary>领取终身卡当日奖励（C27/71，正文一个int cardType：1终身无忧/2征服异界）。</summary>
    private async Task ClaimLifeCardDailyAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("终身卡每日奖励参数长度无效。");
        int cardType = BinaryPrimitives.ReadInt32LittleEndian(body);
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
            LifeCardHelper.ClaimDaily(candidate, config, cardType));
        await SendLifeCardStateAsync(session, after);
    }

    /// <summary>领取终身任务奖励（C27/72，正文一个int任务编号）。</summary>
    private async Task ClaimLifeCardTaskAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("终身任务奖励参数长度无效。");
        int taskId = BinaryPrimitives.ReadInt32LittleEndian(body);
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
            LifeCardHelper.ClaimTask(candidate, config, taskId));
        await SendLifeCardStateAsync(session, after);
    }

    /// <summary>
    /// 按 Recharge CC 原生布局发送终身卡状态：S27/73 四int头（lifeIsBuy/lifeDayGet/
    /// otherWorldIsBuy/otherWorldDayGet）+ 任务数 + 每条 RechargeLifeData(taskId/value/state)；
    /// 任务进度取终身任务族已接入的真实击杀事件，购买/领奖事实取角色 Counters。
    /// </summary>
    private Task SendLifeCardStateAsync(ClientSession session, RoleInfo role)
    {
        using GameByteWriter writer = new();
        writer.Int(LifeCardHelper.Bought(role, 1, config) ? 1 : 0);
        writer.Int(LifeCardHelper.DayClaimed(role, 1));
        writer.Int(LifeCardHelper.Bought(role, 2, config) ? 1 : 0);
        writer.Int(LifeCardHelper.DayClaimed(role, 2));
        (int TaskId, int Value, int State)[] tasks = LifeCardHelper.Tasks(config, 1)
            .Concat(LifeCardHelper.Tasks(config, 2))
            .Select(definition => LifeCardHelper.TaskState(role, config, definition))
            .OrderBy(task => task.TaskId).ToArray();
        writer.Int(tasks.Length);
        foreach ((int taskId, int value, int state) in tasks)
        {
            writer.Int(taskId);
            writer.Int(value);
            writer.Int(state);
        }
        return SendAsync(session, 27, 73, writer.ToArray());
    }

    /// <summary>按DayRechargeCC的原生布局发送档位与可领取次数。</summary>
    /// <param name="session">当前会话。</param><param name="role">已提交角色。</param>
    /// <returns>S27/82发送完成的任务。</returns>
    private Task SendDailyRechargeStateAsync(ClientSession session, RoleInfo role)
    {
        (int Id, int Count)[] rows = DailyRechargeHelper.State(role, config);
        using GameByteWriter writer = new();
        writer.Int(rows.Length);
        foreach ((int id, int count) in rows)
        {
            writer.Int(id);
            writer.Int(count);
        }
        return SendAsync(session, 27, 82, writer.ToArray());
    }

    /// <summary>按Recharge.postMuchDayRecReward的原生布局发送int/byte/short三元组。</summary>
    /// <param name="session">当前会话。</param><param name="role">已提交角色。</param>
    /// <returns>S27/12发送完成的任务。</returns>
    private Task SendMultiDayRechargeStateAsync(ClientSession session, RoleInfo role)
    {
        (int recNum, int reward, int dayNum) = MultiDayRechargeHelper.State(role);
        using GameByteWriter writer = new();
        writer.Int(recNum);
        writer.Byte(checked((byte)reward));
        writer.Short(checked((short)dayNum));
        return SendAsync(session, 27, 12, writer.ToArray());
    }

    /// <summary>同步累充总额、八double分类、终身福利和购买事实，普通卡和游戏真充分别填写item和card。</summary>
    /// <param name="session">当前会话。</param><param name="role">已提交角色。</param>
    /// <returns>原生额度、购买和附加礼包状态全部发送完成的任务。</returns>
    private async Task SendRechargeStateAsync(ClientSession session, RoleInfo role)
    {
        using GameByteWriter total = new();
        // 普通充值卡实录增加totalYB；270331仅加card，不增加这个累计，更不增加外部支付统计。
        total.Double(role.Game.Recharge.TotalItemAmount);
        total.Double(0); // monthMaxYB尚无本服支付事实。
        total.Double(0); // dayMaxYB尚无本服支付事实。
        // realRecharge 是客户端判断“累计充值是否达标”的唯一依据：冠名特权第二档这类
        // 数字型开通方式会先比 realRecharge 再决定是否发购买包，恒发0会让门槛永远不满足。
        total.Double(role.Game.Recharge.TotalItemAmount);
        await SendAsync(session, 27, 32, total.ToArray());
        using GameByteWriter writer = new();
        writer.Double(0); // dayRmb。
        writer.Double(RechargeHelper.DayRealAmount(role));
        writer.Double(RechargeHelper.DayAmount(role));
        writer.Double(0); // numOfRecharge。
        writer.Double(0); // allRmb。
        writer.Double(role.Game.Recharge.TotalCardAmount);
        writer.Double(role.Game.Recharge.TotalItemAmount);
        writer.Double(0); // allRealRmb不因本服游戏道具而伪造外部支付金额。
        await SendAsync(session, 27, 75, writer.ToArray());
        // RechargeData(type=0)是所有「按今日充值额判定」的面板前置数据：
        // 限时礼包 onTapBuy 第一句就是 this.rCC.getData(0).curDayPay，缺这条会直接抛异常，
        // 表现成「点购买毫无反应」，服务端连一条协议都收不到。
        await SendRechargeDataAsync(session, role);
        await SendUniqueGiftStateAsync(session, role);
        await SendRealRebateStateAsync(session, role);
        // 终身无忧/征服异界的购买事实、每日奖励与终身任务进度（S27/73）随充值状态登录下发。
        await SendLifeCardStateAsync(session, role);
        await SendRechargePurchaseStateAsync(session, role);
        // 开服活动"每日充值"的本日累计、已领与连充天数；登录与每次购买后同步。
        await SendMultiDayRechargeStateAsync(session, role);
        // 每日累充(DayRechargeView)的三档可领取次数；不发送时面板恒显示"可领取0次"。
        await SendDailyRechargeStateAsync(session, role);
        // 天帝宝库的已领档位与累计额度；额度取自上面两处充值事实，因此必须随同一批状态下发。
        await SendHeavenTreasureInfoAsync(session, role);
    }

    /// <summary>按 RechargeData 原生布局发送 type=0 的本日真实充值数据（S27/1）。</summary>
    /// <param name="session">接收本日充值事实的会话。</param><param name="role">已提交角色。</param>
    /// <returns>S27/1 发送完成的任务。</returns>
    private async Task SendRechargeDataAsync(ClientSession session, RoleInfo role)
    {
        // 客户端 RechargeData.parser：4个int(本日真实/本日道具/本日平台/已领位图)、
        // 1个double(气泡截止)、3个int(真实本日/轮次/轮次次数)、1个int(未用)、
        // 1个int(stateMap长度) 以及若干(int,int)。本服不维护 stateMap，长度固定 0。
        int day = checked((int)Math.Min(RechargeHelper.DayRealAmount(role), int.MaxValue));
        using GameByteWriter writer = new();
        writer.Int(day);
        writer.Int(0);
        writer.Int(0);
        // 「累计奖励已领」位图：与每日累充的领取记录同源，已领过的档置位，避免面板重复显示可领。
        int awards = 0;
        foreach ((int id, _) in DailyRechargeHelper.State(role, config))
        {
            if (id is >= 1 and <= 31 && role.Game.Recharge.DayRechargeClaimCount.GetValueOrDefault(id) > 0)
                awards |= 1 << (id - 1);
        }
        writer.Int(awards);
        writer.Double(0);
        writer.Int(day);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        await SendAsync(session, 27, 1, writer.ToArray());
    }

    /// <summary>按固定客户端布局发送真实真充累计与可补领总面值，不增加自定义协议。</summary>
    /// <param name="session">接收权威面板的当前会话。</param><param name="role">已提交角色。</param>
    /// <returns>S27/66发送完成的任务。</returns>
    private Task SendRealRebateStateAsync(ClientSession session, RoleInfo role)
    {
        var state = RechargeHelper.GetRealRebateState(role, config);
        using GameByteWriter writer = new();
        writer.Int(state.TodayClaimed ? 1 : 0);
        writer.Int(state.Day);
        writer.Int(checked((int)role.Game.Recharge.TotalCardAmount));
        writer.Int(state.PendingAmount > 0 ? 1 : 0);
        if (state.PendingAmount > 0)
        {
            // oldIndex不被UI读取，汇总欠领用0表示；nowIndex必须是实际达标档，misCount是元而非张数。
            writer.Int(0);
            writer.Int(state.Tier);
            writer.Int(state.PendingAmount);
        }
        return SendAsync(session, 27, 66, writer.ToArray());
    }

    /// <summary>在额度或福利领取事实变化后推送分类与返利；跨日由所属角色时钟复用完整同步。</summary>
    /// <param name="session">当前会话。</param><param name="before">提交前角色。</param>
    /// <param name="after">已提交角色。</param><returns>额度通知完成的任务。</returns>
    private Task SendRechargeChangesAsync(ClientSession session, RoleInfo before, RoleInfo after) =>
        before.Game.Recharge.TotalItemAmount == after.Game.Recharge.TotalItemAmount &&
        before.Game.Recharge.DayItemAmount == after.Game.Recharge.DayItemAmount &&
        before.Game.Recharge.ItemDayStamp == after.Game.Recharge.ItemDayStamp &&
        before.Game.Recharge.TotalCardAmount == after.Game.Recharge.TotalCardAmount &&
        before.Game.Recharge.DayCardAmount == after.Game.Recharge.DayCardAmount &&
        before.Game.Recharge.CardDayStamp == after.Game.Recharge.CardDayStamp &&
        before.Game.Recharge.RealClaimDay == after.Game.Recharge.RealClaimDay &&
        before.Game.Recharge.RealBackfillPaidAmount == after.Game.Recharge.RealBackfillPaidAmount &&
        before.Game.Recharge.PurchaseSequence == after.Game.Recharge.PurchaseSequence &&
        before.Game.Recharge.MultiDayStamp == after.Game.Recharge.MultiDayStamp &&
        before.Game.Recharge.MultiDayRecNum == after.Game.Recharge.MultiDayRecNum &&
        before.Game.Recharge.MultiDayNum == after.Game.Recharge.MultiDayNum &&
        before.Game.Recharge.MultiDayReward == after.Game.Recharge.MultiDayReward &&
        // 每日累充可领取次数随领取变化；漏比较会让领取后27/82不重发，
        // 客户端仍显示旧的可领次数，表现为“累充次数不增加、奖励领不了”。
        before.Game.Recharge.DayRechargeStamp == after.Game.Recharge.DayRechargeStamp &&
        before.Game.Recharge.DayRechargeClaimCount.OrderBy(pair => pair.Key)
            .SequenceEqual(after.Game.Recharge.DayRechargeClaimCount.OrderBy(pair => pair.Key)) &&
        before.Game.Recharge.NormalFirstPurchases.SetEquals(after.Game.Recharge.NormalFirstPurchases) &&
        before.Game.Recharge.GoldFirstPurchases.SetEquals(after.Game.Recharge.GoldFirstPurchases) &&
        before.Game.Recharge.NormalLimitGifts.OrderBy(pair => pair.Key)
            .Select(pair => (pair.Key, pair.Value.EndAtUnixSeconds, pair.Value.Claimed))
            .SequenceEqual(after.Game.Recharge.NormalLimitGifts.OrderBy(pair => pair.Key)
                .Select(pair => (pair.Key, pair.Value.EndAtUnixSeconds, pair.Value.Claimed))) &&
        before.Game.Claims.Contains(RechargeDailyFreeKey()) == after.Game.Claims.Contains(RechargeDailyFreeKey()) &&
        before.Game.Claims.Contains("97:free") == after.Game.Claims.Contains("97:free") &&
        before.Game.OpenSystems.Contains(955) == after.Game.OpenSystems.Contains(955)
            ? Task.CompletedTask : SendRechargeStateAsync(session, after);
}
