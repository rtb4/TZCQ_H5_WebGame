using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>战力抽奖的抽中待领奖、原生确认及每日助力候选计算。</summary>
internal static class RedPacketPowerDrawHelper
{
    /// <summary>抽取尚未领取的槽位，重复请求恢复原结果，不重复抽随机数。</summary>
    /// <param name="role">待提交候选。</param><param name="config">固定战力奖池。</param>
    /// <returns>已保存候选中的奖池索引。</returns>
    public static int Draw(RoleInfo role, GameConfig config)
    {
        RedPacketActivityHelper.RequireOpen(role, config, 1907);
        RedPacketActivityHelper.Refresh(role, config);
        RedPacketActivityStateInfo state = role.Game.RedPacketActivities;
        if (state.PendingDrawIndex > 0) return state.PendingDrawIndex;
        JsonElement rule = DrawRule(role, config);
        if (RoleAttrHelper.GetPower(role) < rule.GetProperty("target").GetDouble())
            throw new GameplayException("战力未达标，无法抽奖。");
        JsonElement[] remaining = rule.GetProperty("pool").EnumerateArray()
            .Where(prize => (state.DrawRecord & (1 << (prize.GetProperty("index").GetInt32() - 1))) == 0).ToArray();
        if (remaining.Length == 0)
            throw new GameplayException("本轮奖励已全部领取，请进入下一轮。");
        var groups = remaining.GroupBy(prize => prize.GetProperty("type").GetInt32())
            .Select(group => (Type: group.Key, Prizes: group.ToArray(), Weight: group.Key switch
            {
                1 => 300, 2 => 1200, 3 => 8500,
                _ => throw new InvalidDataException("战力抽奖奖级无效。")
            })).ToArray();
        // 某奖级抽空后对剩余奖级重新归一，同一奖级内等概率且11槽不重复。
        int roll = FastRandom.GetRandomInt(1, groups.Sum(group => group.Weight));
        foreach (var group in groups)
        {
            roll -= group.Weight;
            if (roll > 0) continue;
            state.PendingDrawIndex = group.Prizes[FastRandom.GetRandomInt(0, group.Prizes.Length - 1)]
                .GetProperty("index").GetInt32();
            return state.PendingDrawIndex;
        }
        throw new InvalidDataException("战力抽奖权重未命中有效奖励。");
    }

    /// <summary>只发放先前持久保存的待领奖槽位，不在确认阶段重新抽取或信任客户端奖励。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="turn">客户端动画确认的一基轮次。</param>
    public static void Claim(RoleInfo role, GameConfig config, int turn)
    {
        RedPacketActivityHelper.RequireOpen(role, config, 1907);
        RedPacketActivityStateInfo state = role.Game.RedPacketActivities;
        if (turn != state.DrawTurn || state.PendingDrawIndex <= 0)
            throw new GameplayException("没有该轮已保存的待领奖结果。");
        JsonElement rule = DrawRule(role, config);
        JsonElement prize = rule.GetProperty("pool").EnumerateArray()
            .Single(item => item.GetProperty("index").GetInt32() == state.PendingDrawIndex);
        JsonElement reward = prize.GetProperty("item");
        RewardHelper.Apply(role, config, [new RewardInfo(reward.GetProperty("type").GetInt32(),
            reward.GetProperty("id").GetInt32(), reward.GetProperty("count").GetInt64())]);
        state.DrawRecord |= 1 << (state.PendingDrawIndex - 1);
        state.DrawCount++;
        state.PendingDrawIndex = 0;
    }

    /// <summary>领取真实配置的每日助力，日事实和奖励在同一候选中保存。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定每日奖励配置。</param>
    public static void ClaimDaily(RoleInfo role, GameConfig config)
    {
        RedPacketActivityHelper.RequireOpen(role, config, 1907);
        RedPacketActivityHelper.Refresh(role, config);
        if (role.Game.RedPacketActivities.DrawDailyClaimed) return;
        RewardHelper.Apply(role, config, RewardHelper.Read(config.Table("ActivityType73Config")
            .GetProperty("1907").GetProperty("dayReward")));
        role.Game.RedPacketActivities.DrawDailyClaimed = true;
    }

    /// <summary>仅允许全部11槽实际领取后进入下一轮，100轮结束不能回到首轮。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定100轮配置。</param>
    public static void NextTurn(RoleInfo role, GameConfig config)
    {
        RedPacketActivityHelper.RequireOpen(role, config, 1907);
        RedPacketActivityStateInfo state = role.Game.RedPacketActivities;
        if (state.PendingDrawIndex != 0 || state.DrawCount != 11 || state.DrawRecord != 2047)
            throw new GameplayException("请先领取本轮全部战力抽奖奖励。");
        if (state.DrawTurn >= 100 || !config.Table("ActivityType73_1Config").GetProperty("1907")
            .TryGetProperty((state.DrawTurn + 1).ToString(CultureInfo.InvariantCulture), out _))
            throw new GameplayException("战力抽奖全部轮次已经完成。");
        state.DrawTurn++;
        state.DrawCount = 0;
        state.DrawRecord = 0;
    }

    /// <summary>读取当前抽次的真实门槛与奖池，已抽完时只用于显示末档。</summary>
    /// <param name="role">角色活动事实。</param><param name="config">固定配置。</param>
    /// <returns>当前轮当前抽次配置。</returns>
    internal static JsonElement DrawRule(RoleInfo role, GameConfig config)
    {
        RedPacketActivityStateInfo state = role.Game.RedPacketActivities;
        return config.Table("ActivityType73_1Config").GetProperty("1907")
            .GetProperty(state.DrawTurn.ToString(CultureInfo.InvariantCulture))
            .GetProperty(Math.Min(11, state.DrawCount + 1).ToString(CultureInfo.InvariantCulture));
    }
}
