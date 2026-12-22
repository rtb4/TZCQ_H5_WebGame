namespace WebGame.Server;

/// <summary>上古神龙（屠龙战场/诸天战场）击杀奖励的装配与回推，只被战斗结算调用。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>
    /// 在击杀候选上发放参与奖、排名奖与归属行会拍卖档，返回真正进包的部分。
    /// 单件失败只丢该件并留日志，不能让整次击杀回滚；原服由跨服框架逐条发奖，语义一致。
    /// </summary>
    /// <param name="candidate">本次击杀的角色候选。</param><param name="monsterId">神龙模板编号。</param>
    /// <returns>已发放的奖励，按参与奖、排名奖、归属拍卖档排列。</returns>
    private List<RewardInfo> ApplySlayDragonKillRewards(RoleInfo candidate, int monsterId)
    {
        List<RewardInfo> granted = [];
        // 跨服战令「获得N次圣龙归属」：击杀上古神龙并结算归属档即算一次。
        string ownerKey = $"dragon:owner:{ItemUseCountHelper.CurrentDay()}";
        candidate.Game.Counters[ownerKey] = candidate.Game.Counters.GetValueOrDefault(ownerKey) + 1;
        // 第三段是 rawardShow2：原服走行会拍卖，本地无行会与拍卖行，直接并入击杀者背包。
        foreach (RewardInfo reward in SlayDragonFieldHelper.JoinRewards(config)
                     .Concat(SlayDragonFieldHelper.RankRewards(config))
                     .Concat(SlayDragonFieldHelper.OwnerRewards(config)))
        {
            try
            {
                RewardHelper.Apply(candidate, config, [reward]);
                granted.Add(reward);
            }
            catch (GameplayException)
            {
                UIMessage.SendLogger($"上古神龙：{SlayDragonFieldHelper.BossName(config, monsterId)} " +
                    $"奖励 {reward.Type}/{reward.Id}×{reward.Count} 无法入库，已跳过。");
            }
        }
        return granted;
    }

    /// <summary>推送 133/58 屠龙结算窗，客户端据此显示参与奖与排名奖清单。</summary>
    /// <param name="session">领取角色会话。</param><param name="monsterId">神龙模板编号。</param>
    /// <param name="rewards">已发放的奖励。</param>
    /// <returns>下发完成的任务。</returns>
    private Task SendSlayDragonResultAsync(ClientSession session, int monsterId, IReadOnlyCollection<RewardInfo> rewards) =>
        SendAsync(session, SlayDragonFieldHelper.SystemId, SlayDragonFieldHelper.ResultMsg,
            SlayDragonFieldHelper.ResultBody(config, roles.Peek(session), monsterId, rewards));

    /// <summary>
    /// BOSS 血量首次跌到 50% 时的幸运ROLL点：原服在战场内玩家中随机一人得箱，
    /// 本服单角色直接发给本次伤害来源，并写日志留痕（每个怪物生命周期只触发一次）。
    /// </summary>
    /// <param name="session">造成本次伤害的会话。</param><param name="monster">刚扣血的怪物。</param>
    /// <returns>发放完成的任务；没有可发奖励时直接返回。</returns>
    private async Task SlayDragonHalfRollAsync(ClientSession session, MonsterInfo monster)
    {
        RewardInfo[] rewards = SlayDragonFieldHelper.RollRewards(config);
        if (rewards.Length == 0)
            return;
        await CommitGameplayAsync(session, candidate => RewardHelper.Apply(candidate, config, rewards));
        UIMessage.SendLogger($"上古神龙：{SlayDragonFieldHelper.BossName(config, monster.Spawn.MonsterId)} " +
            $"血量到 50%，幸运ROLL点奖励发给 {roles.Peek(session).Name}。");
    }
}
