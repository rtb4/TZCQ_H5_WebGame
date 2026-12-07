namespace WebGame.Server;

/// <summary>法象概率按根事件去重，通过所属角色缓存更新临时来源，不逐次命中写数据库。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>真实玩家有效攻击或承伤仅尝试一次概率，召唤和反伤不能替主人触发。</summary>
    /// <param name="session">已持账号门的真实角色。</param><param name="runtime">本次根去重边界。</param>
    /// <returns>附体属性差异通知完成任务。</returns>
    private async Task TryTriggerDragonDharmicAsync(ClientSession session, SkillCastRuntime runtime)
    {
        RoleInfo before = roles.Get(session);
        if (!runtime.DharmicAttempts.Add(before.ActorId) || before.Hp <= 0 ||
            LevelGrowthHelper.Level(before, 146, 1) <= 0 ||
            DragonDharmicHelper.IsPermanentMap(before) || Random.Shared.Next(10000) >= 1000)
            return;
        RoleInfo after = roles.Update(session, candidate =>
        {
            DragonDharmicHelper.Refresh(candidate, config, trigger: true);
            RoleAttrHelper.Recalculate(candidate, config);
        });
        await NotifyGameplayAsync(session, before, after);
    }
}
