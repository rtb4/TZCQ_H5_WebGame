using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>处理固定客户端平台奖励33号系统的状态同步及逐项领取。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>注册C33/15原生领取请求。</summary>
    private void RegisterPlatformRewardHandlers() => RegisterBinary(33, 15, HandlePlatformRewardClaimAsync);

    /// <summary>验证配置编号及可选参数，再原子保存奖励和周期次数。</summary>
    /// <param name="session">当前角色会话。</param><param name="body">配置编号int及固定客户端使用的零至一个double。</param>
    /// <returns>领取事务及S33/15权威状态同步。</returns>
    private async Task HandlePlatformRewardClaimAsync(ClientSession session, byte[] body)
    {
        if (body.Length is not (4 or 12))
            throw new InvalidDataException("平台奖励请求参数长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        double[] parameters = new double[(body.Length - 4) / 8];
        for (int index = 0; index < parameters.Length; index++)
        {
            parameters[index] = BitConverter.Int64BitsToDouble(
                BinaryPrimitives.ReadInt64LittleEndian(body.AsSpan(4 + index * 8)));
            if (!double.IsFinite(parameters[index]) || Math.Abs(parameters[index]) > 9007199254740991d)
                throw new InvalidDataException("平台奖励参数超出协议范围。");
        }
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
            PlatformRewardHelper.Claim(candidate, config, id, parameters));
        await SendPlatformRewardsAsync(session, role, id);
    }

    /// <summary>发送S33/15全量领取状态；claimedId仅在此次成功领取时非零。</summary>
    /// <param name="session">目标角色会话。</param><param name="role">权威已保存角色。</param>
    /// <param name="claimedId">本次结果编号；登录初始化传零。</param><returns>平台奖励状态发送任务。</returns>
    private Task SendPlatformRewardsAsync(ClientSession session, RoleInfo role, int claimedId = 0)
    {
        using GameByteWriter writer = new();
        int[] ids = PlatformRewardHelper.Entries(config).EnumerateObject()
            .Select(pair => int.Parse(pair.Name, System.Globalization.CultureInfo.InvariantCulture))
            .Order().ToArray();
        writer.Int(claimedId);
        writer.Int(ids.Length);
        foreach (int id in ids)
        {
            // 客户端不清空旧字典；跨周期必须显式发送零次数，不能只省略过期记录。
            int count = PlatformRewardHelper.Count(role, config, id);
            writer.Int(id);
            writer.Int(count);
            writer.Double(count > 0 ? role.Game.PlatformRewards.Claims[id].Param : 0);
        }
        return SendAsync(session, 33, 15, writer.ToArray());
    }
}
