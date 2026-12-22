using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 火龙赐福入口：面板打开与登录都靠 80/11 下发状态，赐福(80/11)、领达标礼(80/12)、补签(80/13) 三个上行。
/// 客户端点“赐福”只发 {type}，服务端原本零注册，实机表现就是点了没反应（日志 80/11 尚未实现）。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>绑定火龙赐福的四个消息号。</summary>
    private void RegisterDragonBlessingHandlers()
    {
        // 80/11 双向：正文 {type} 是赐福请求，回包是 s2cDragonBlessingInfo。
        RegisterBinary(DragonBlessingHelper.SystemId, DragonBlessingHelper.BlessMsg, DragonBlessingBlessAsync);
        RegisterBinary(DragonBlessingHelper.SystemId, DragonBlessingHelper.ReachMsg, DragonBlessingReachAsync);
        RegisterBinary(DragonBlessingHelper.SystemId, DragonBlessingHelper.ResignMsg, DragonBlessingResignAsync);
    }

    /// <summary>下发火龙赐福状态，登录与每次操作后都推一遍。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    internal Task SendDragonBlessingInfoAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        return SendAsync(session, DragonBlessingHelper.SystemId, DragonBlessingHelper.BlessMsg,
            DragonBlessingHelper.InfoBody(role, config));
    }

    /// <summary>赐福：校验当天未赐福、扣材料、抽品级、发奖励，再推状态与结果。</summary>
    /// <param name="session">当前会话。</param>
    /// <param name="body">c2sDragonBlessingReq 正文。</param>
    /// <returns>提交与回推完成的任务。</returns>
    private async Task DragonBlessingBlessAsync(ClientSession session, byte[] body)
    {
        int type = DragonBlessingHelper.ReadInt(body);
        // 面板首次打开也可能只发空正文要状态，这时只回 s2cDragonBlessingInfo。
        if (type <= 0)
        {
            await SendDragonBlessingInfoAsync(session);
            return;
        }
        JsonElement types = config.Table("DragonBlessingTypeConfig");
        if (!types.TryGetProperty(type.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            !row.TryGetProperty("cost", out JsonElement costNode))
            throw new GameplayException("没有这个赐福档位。");
        RewardInfo[] cost = RewardHelper.Read(costNode);
        RoleInfo role = roles.Get(session);
        int round = DragonBlessingHelper.Round(config);
        if (DragonBlessingHelper.BlessIndex(role, type) > 0)
            throw new GameplayException("今天已经赐福过了，明天再来。");
        int index = DragonBlessingHelper.Roll(type);
        RewardInfo[] rewards = DragonBlessingHelper.Rewards(config, index);
        await CommitGameplayAsync(session, candidate =>
        {
            if (cost.Length > 0)
                RewardHelper.Consume(candidate, config, cost);
            if (rewards.Length > 0)
                RewardHelper.Apply(candidate, config, rewards);
            candidate.Game.Counters[DragonBlessingHelper.KeyOf(type)] = index;
            candidate.Game.Counters[DragonBlessingHelper.RoundKeyOf(round)] =
                DragonBlessingHelper.Count(candidate, round) + 1;
        });
        await SendDragonBlessingInfoAsync(session);
        await SendAsync(session, DragonBlessingHelper.SystemId, DragonBlessingHelper.ResultMsg,
            DragonBlessingHelper.ResultBody(type, index));
    }

    /// <summary>领累计达标礼：次数够且未领过才发。</summary>
    /// <param name="session">当前会话。</param>
    /// <param name="body">c2sDragonBlessingReach 正文。</param>
    /// <returns>提交与回推完成的任务。</returns>
    private async Task DragonBlessingReachAsync(ClientSession session, byte[] body)
    {
        int index = DragonBlessingHelper.ReadInt(body);
        int round = DragonBlessingHelper.Round(config);
        (int need, RewardInfo[] rewards) = DragonBlessingHelper.Reach(config, round, index);
        if (need < 0)
            throw new GameplayException("这一档达标礼不存在。");
        RoleInfo role = roles.Get(session);
        if (DragonBlessingHelper.Count(role, round) < need)
            throw new GameplayException("累计赐福次数不够，还不能领这一档。");
        if (DragonBlessingHelper.ReachClaimed(role, round, index))
            throw new GameplayException("这一档达标礼已经领过了。");
        await CommitGameplayAsync(session, candidate =>
        {
            if (rewards.Length > 0)
                RewardHelper.Apply(candidate, config, rewards);
            candidate.Game.Counters[DragonBlessingHelper.ReachStateKeyOf(round)] =
                DragonBlessingHelper.ReachState(candidate, round) | (1 << (index - 1));
        });
        await SendDragonBlessingInfoAsync(session);
    }

    /// <summary>补签：按已用次数取价，扣 270092，累计次数加一并记录已用补签数。</summary>
    /// <param name="session">当前会话。</param>
    /// <param name="body">c2sDragonBlessingReSign 正文（空）。</param>
    /// <returns>提交与回推完成的任务。</returns>
    private async Task DragonBlessingResignAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        int round = DragonBlessingHelper.Round(config);
        int used = DragonBlessingHelper.UsedResign(role, round);
        int limit = DragonBlessingHelper.ResignLimit(config, round);
        if (limit > 0 && used >= limit)
            throw new GameplayException("本轮补签次数已经用完了。");
        RewardInfo[] cost = DragonBlessingHelper.ResignCost(config, round, used);
        if (cost.Length == 0)
            throw new GameplayException("本轮没有可用的补签档位。");
        await CommitGameplayAsync(session, candidate =>
        {
            RewardHelper.Consume(candidate, config, cost);
            candidate.Game.Counters[DragonBlessingHelper.ResignKeyOf(round)] =
                DragonBlessingHelper.UsedResign(candidate, round) + 1;
            candidate.Game.Counters[DragonBlessingHelper.RoundKeyOf(round)] =
                DragonBlessingHelper.Count(candidate, round) + 1;
        });
        await SendDragonBlessingInfoAsync(session);
    }
}
