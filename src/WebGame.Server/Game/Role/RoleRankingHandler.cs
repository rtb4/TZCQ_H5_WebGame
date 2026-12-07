namespace WebGame.Server;

/// <summary>为飞升及每日福利提供包含离线角色的本服排行事实。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>在角色状态锁外读取角色行，再合并当前缓存，查询失败不伪造空榜。</summary>
    /// <returns>本服完整角色快照；不重算、不写存档或发放奖励。</returns>
    private async Task<RoleInfo[]> ReadRankingRolesAsync()
    {
        List<RoleInfo> persisted = await Task.Run(() => repository.GetRankingRoles(settings.ServerId))
            .ConfigureAwait(false);
        return roles.MergeRanking(persisted);
    }
}
