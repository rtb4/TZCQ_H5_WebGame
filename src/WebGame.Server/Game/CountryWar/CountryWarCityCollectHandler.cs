namespace WebGame.Server;

/// <summary>
/// 万界争锋城池里的「战备物资」与「皇帝雕像」按“走到跟前即完成”结算日常任务。
/// </summary>
/// <remarks>
/// 这两个模板是 MonstersConfig.type=18 的交互物。把它们当普通怪刷出来，客户端能看见但没有任何
/// 采集/膜拜按钮；按 CollectionCC(1/81) 下发，城池属于非副本场景、且这两套 avatar 素材在本地资源库里
/// 404，客户端也创建不出实体（表现为“东西直接消失”）。原服这段交互由客户端本地负责，
/// 本服只能把“到位”当作完成：走进目标 2 格就记一次 121 族日常任务事件，并按天去重。
/// </remarks>
public sealed partial class NetworkEngine
{
    /// <summary>判断 uid 是否属于城池采集物（战备物资 784007、皇帝雕像 784006）。</summary>
    /// <param name="uid">采集物编号。</param>
    /// <returns>属于城池采集物时为真。</returns>
    private static bool IsCityCollectUid(int uid) => uid / 1000 is 784006 or 784007;

    /// <summary>角色时钟回调：站在城池任务目标旁边时记一次“收集/膜拜”，同一天同一个点只算一次。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>事务提交完成的任务。</returns>
    private async Task AdvanceCountryWarCityTouchAsync(ClientSession session)
    {
        RoleInfo role = roles.Peek(session);
        if (role.InstanceId is < 31401 or > 31407 || role.Hp <= 0)
            return;
        SceneInfo? scene = config.Maps.FirstOrDefault(map =>
            map.InstanceId == role.InstanceId && map.SceneId == role.MapId);
        if (scene is null)
            return;
        int day = ItemUseCountHelper.CurrentDay();
        MonsterSpawn? hit = null;
        string key = "";
        foreach (MonsterSpawn spawn in scene.Spawns)
        {
            if (spawn.MonsterId is not (784006 or 784007))
                continue;
            if (!spawn.Source.StartsWith("SystemTypeTaskConfig/121/", StringComparison.Ordinal) &&
                !spawn.Source.Contains("+country-war-align", StringComparison.Ordinal))
                continue;
            if (Math.Max(Math.Abs(spawn.X - role.X), Math.Abs(spawn.Y - role.Y)) > 2)
                continue;
            string candidate = $"cwcity:{day}:{role.InstanceId}:{spawn.MonsterId}:{spawn.X}:{spawn.Y}";
            if (role.Game.Counters.ContainsKey(candidate))
                continue;
            hit = spawn;
            key = candidate;
            break;
        }
        if (hit is null)
            return;
        MonsterSpawn target = hit;
        await CommitGameplayAsync(session, candidate =>
        {
            candidate.Game.Counters[key] = 1;
            GameplayEventHelper.OnEvent(candidate, config,
                new GameplayEvent("monster-kill", target.MonsterId, 1, candidate.MapId,
                    config.GetMap(candidate.InstanceId, candidate.MapId).InstanceType));
        });
        string action = target.MonsterId == 784006 ? "膜拜皇帝" : "收集战备物资";
        await SendNoticeAsync(session, $"{action}完成。");
        UIMessage.SendLogger($"万界争锋城池：{action} @{target.X},{target.Y}（{role.InstanceId}/" +
            $"{role.MapId}，任务 {target.MonsterId}）。");
    }
}
