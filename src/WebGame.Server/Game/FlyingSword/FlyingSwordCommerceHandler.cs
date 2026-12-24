using System.Buffers.Binary;
using WebGame.Server.RechargePurchaseProtocol;

namespace WebGame.Server;

/// <summary>飞剑商业状态复用原生25与27协议，支付仍由统一充值意图完成。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>把投资双int请求转换为原生支付检查，不能通过活动购买入口绕过抵扣确认。</summary>
    /// <param name="session">账号门内准确会话。</param><param name="body">活动号和档位两个int。</param>
    /// <returns>原生27/110购买确认发送完成。</returns>
    private Task CheckFlyingSwordInvestmentAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("活动投资购买检查参数无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        int index = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        RoleInfo role = roles.Get(session);
        if (id == 578)
        {
            return CheckRechargePurchaseAsync(session, new RechargeCheckRequest
            {
                PayId = FlyingSwordCommerceHelper.InvestmentPayId(role, config, index),
                RechargeType = 1,
                Param = checked(578000 + index)
            });
        }
        // 超倍返利32/1321/1602与福星高照1604（ActivityType8CC.sendBuyAct8Award）：
        // 与客户端 showReCharge(payId, RechargeType.activity=1, 1000*id+index) 同一参数口径。
        if (Type8ReturnHelper.IsSupported(id))
        {
            return CheckRechargePurchaseAsync(session, new RechargeCheckRequest
            {
                PayId = Type8ReturnHelper.PayId(role, config, id, index),
                RechargeType = 1,
                Param = checked(id * 1000 + index)
            });
        }
        throw new GameplayException("该投资活动尚未开放。");
    }

    /// <summary>领取降临免费灵符，原包重传只恢复领取状态。</summary>
    /// <param name="session">账号门内准确会话。</param><param name="body">单int类型97。</param>
    /// <returns>提交及27/108原生状态完成。</returns>
    private async Task ClaimFlyingSwordArrivalFreeAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4 || BinaryPrimitives.ReadInt32LittleEndian(body) != 97)
            throw new InvalidDataException("飞剑降临免费奖励参数无效。");
        RoleInfo role = roles.Get(session);
        if (!FlyingSwordCommerceHelper.ArrivalOpen(role))
            throw new GameplayException("飞剑降临尚未开放。");
        if (!role.Game.Claims.Contains("97:free"))
            role = await CommitGameplayAsync(session, candidate =>
                FlyingSwordCommerceHelper.ClaimArrivalFree(candidate, config));
        // 客户端先要存在dataMap[97]，再接受freeStatus更新。
        await SendFlyingSwordArrivalAsync(session, role);
        await SendAsync(session, 27, 108, Integers(97, 1));
    }

    /// <summary>发送飞剑降临AddUp97的完整买、领和购买时间字典。</summary>
    /// <param name="session">准确会话。</param><param name="role">已提交角色。</param>
    /// <returns>开放时的S27/40完整正文发送完成。</returns>
    private Task SendFlyingSwordArrivalAsync(ClientSession session, RoleInfo role)
    {
        if (!FlyingSwordCommerceHelper.ArrivalOpen(role))
            return Task.CompletedTask;
        int[] bought = Enumerable.Range(1, 2).Where(index =>
            FlyingSwordCommerceHelper.ArrivalBought(role, index)).ToArray();
        using GameByteWriter writer = new();
        writer.Int(97);
        writer.Int(0);
        writer.Int(0);
        writer.Int(checked((int)role.CreatedAt));
        writer.Int(0);
        writer.Int(role.Game.Claims.Contains("97:free") ? 1 : 0);
        writer.Int(bought.Length);
        foreach (int index in bought)
        {
            writer.Int(index);
            writer.Int(1);
        }
        writer.Int(bought.Length);
        foreach (int index in bought)
        {
            writer.Int(index);
            writer.Int(role.Game.Claims.Contains($"97:get:{index}") ? 1 : 0);
        }
        writer.Int(bought.Length);
        foreach (int index in bought)
        {
            writer.Int(index);
            writer.Int(role.Game.Activities.Progress.GetValueOrDefault($"97:time:{index}"));
        }
        return SendAsync(session, 27, 40, writer.ToArray());
    }
}
