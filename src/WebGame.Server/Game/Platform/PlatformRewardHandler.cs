using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>处理固定客户端平台奖励33号系统的状态同步、逐项领取以及盒子福利等级礼包。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>盒子福利等级礼包已领取标记的计数器前缀，随角色StateJson持久化。</summary>
    private const string LdsBoxLvCounterPrefix = "lds:box:lv:";

    /// <summary>注册C33/15平台奖励领取与C33/27盒子福利等级礼包领取。</summary>
    private void RegisterPlatformRewardHandlers()
    {
        RegisterBinary(33, 15, HandlePlatformRewardClaimAsync);
        RegisterBinary(33, 27, HandleLdsLvRewardAsync);
    }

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

    /// <summary>处理盒子福利等级礼包领取：按配置等级门槛发奖并持久化已领取事实，回发S33/27与S33/23状态。</summary>
    /// <param name="session">当前角色会话。</param><param name="body">等级礼包编号int。</param>
    /// <returns>领取事务及状态同步任务。</returns>
    private async Task HandleLdsLvRewardAsync(ClientSession session, byte[] body)
    {
        if (body.Length < 4)
            throw new InvalidDataException("等级礼包请求参数长度无效。");
        int index = BinaryPrimitives.ReadInt32LittleEndian(body);
        RoleInfo role = await CommitGameplayAsync(session, candidate => ClaimLdsLvReward(candidate, index));
        using (GameByteWriter result = new())
        {
            result.Int(index);
            result.Int(1);
            await SendAsync(session, 33, 27, result.ToArray());
        }
        await SendLdsStateAsync(session, role);
    }

    /// <summary>在候选角色上校验等级礼包配置并发放奖励，不直接保存或发送消息。</summary>
    /// <param name="role">独立候选角色。</param><param name="index">LdsLevelRewardsConfig 的礼包编号。</param>
    private void ClaimLdsLvReward(RoleInfo role, int index)
    {
        JsonElement table = config.Table("LdsLevelRewardsConfig");
        if (!table.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement entry) ||
            entry.ValueKind != JsonValueKind.Object)
            throw new GameplayException("等级礼包编号无效。");
        int requiredLevel = entry.TryGetProperty("lv", out JsonElement levelElement) ? levelElement.GetInt32() : 0;
        if (ExpHelper.DisplayLevel(role) < requiredLevel)
            throw new GameplayException($"等级不足{requiredLevel}级，无法领取该等级礼包。");
        string counterKey = LdsBoxLvCounterPrefix + index.ToString(CultureInfo.InvariantCulture);
        if (role.Game.Counters.GetValueOrDefault(counterKey) != 0)
            throw new GameplayException("该等级礼包已领取。");
        RewardInfo[] filtered = SponsorHelper.FilterRewards(role, entry.GetProperty("rewards"));
        if (filtered.Length == 0)
            throw new GameplayException("该等级礼包没有可领取内容。");
        RewardHelper.Apply(role, config, filtered);
        role.Game.Counters[counterKey] = 1;
    }

    /// <summary>发送S33/15全量领取状态；claimedId仅在此次成功领取时非零。</summary>
    /// <param name="session">目标角色会话。</param><param name="role">权威已保存角色。</param>
    /// <param name="claimedId">本次结果编号；登录初始化传零。</param><returns>平台奖励状态发送任务。</returns>
    private async Task SendPlatformRewardsAsync(ClientSession session, RoleInfo role, int claimedId = 0)
    {
        using (GameByteWriter writer = new())
        {
            int[] ids = PlatformRewardHelper.Entries(config).EnumerateObject()
                .Select(pair => int.Parse(pair.Name, CultureInfo.InvariantCulture))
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
            await SendAsync(session, 33, 15, writer.ToArray());
        }
        await SendLdsStateAsync(session, role);
    }

    /// <summary>发送S33/23盒子福利完整LdsData状态：vip/super/day为空，lvMap带上已领取的等级礼包编号。</summary>
    /// <param name="session">目标角色会话。</param><param name="role">权威已保存角色。</param>
    /// <returns>盒子福利状态发送任务。</returns>
    private async Task SendLdsStateAsync(ClientSession session, RoleInfo role)
    {
        using GameByteWriter writer = new();
        writer.Int(0); // vip
        writer.Int(0); // superVip
        writer.Int(0); // dayState
        writer.Int(0); // vipMap count
        writer.Int(0); // superMap count
        List<int> claimed = [];
        foreach (JsonProperty property in config.Table("LdsLevelRewardsConfig").EnumerateObject())
        {
            if (!int.TryParse(property.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int index))
                continue;
            if (role.Game.Counters.GetValueOrDefault(LdsBoxLvCounterPrefix + property.Name) != 0)
                claimed.Add(index);
        }
        claimed.Sort();
        writer.Int(claimed.Count);
        foreach (int index in claimed)
        {
            writer.Int(index);
            writer.Int(1);
        }
        await SendAsync(session, 33, 23, writer.ToArray());
    }
}
