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
            throw new InvalidDataException("投资购买检查参数无效。");
        int activity = BinaryPrimitives.ReadInt32LittleEndian(body);
        int index = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        RoleInfo role = roles.Get(session);
        // 1930星域特权投资与578飞剑投资同走type8的25/39购买检查，参数都是活动号*1000+档。
        if (activity == StarryInvestmentHelper.Id)
            return CheckRechargePurchaseAsync(session, new RechargeCheckRequest
            {
                PayId = StarryInvestmentHelper.PayId(role, config, index),
                RechargeType = 1,
                Param = StarryInvestmentHelper.Param(index)
            });
        // 武神特权投资(1810)同走type8的25/39购买检查：前三档各付各的 payId，第4档是 payId 367 合集档。
        if (activity == WushenInvestmentHelper.Id)
            return CheckRechargePurchaseAsync(session, new RechargeCheckRequest
            {
                PayId = WushenInvestmentHelper.PayId(config, index),
                RechargeType = 1,
                Param = WushenInvestmentHelper.Param(index)
            });
        if (activity != 578)
            throw new InvalidDataException("投资购买检查参数无效。");
        return CheckRechargePurchaseAsync(session, new RechargeCheckRequest
        {
            PayId = FlyingSwordCommerceHelper.InvestmentPayId(role, config, index),
            RechargeType = 1,
            Param = checked(578000 + index)
        });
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
