namespace WebGame.Server;

/// <summary>模块887750的分类充值额度与终身福利，所有领取均先保存候选再通知。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>登记原生终身福利领取及已接通的抵扣购买入口，不改变原客户端系统号。</summary>
    private void RegisterRechargeHandlers()
    {
        RegisterEmpty(27, 67, ClaimRealDailyAsync);
        RegisterEmpty(27, 68, ClaimRealBackfillAsync);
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
        total.Double(0); // realRecharge属于另一统计，普通卡与270331均不伪造。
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
        await SendRealRebateStateAsync(session, role);
        await SendRechargePurchaseStateAsync(session, role);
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
