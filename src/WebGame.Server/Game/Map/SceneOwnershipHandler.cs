namespace WebGame.Server;

/// <summary>让玩家、怪物和附属实体使用相同的场景隔离规则。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>按实际地图取得个人归属，不允许客户端指定其他玩家的副本。</summary>
    /// <param name="role">具有权威位置与角色标识的快照。</param>
    /// <returns>个人场景的角色标识，公共地图为零。</returns>
    private long SceneOwnerActorId(RoleInfo role)
    {
        if (AscensionRoadHelper.IsMap(config, role.InstanceId, role.MapId)) return role.ActorId;
        long changeJob = ChangeJobMapHelper.OwnerActorId(role);
        if (changeJob != 0) return changeJob;
        long dragon = DragonDungeonHelper.OwnerActorId(role);
        if (dragon != 0) return dragon;
        long treasure = StrongerTreasureMapHelper.OwnerActorId(role);
        if (treasure != 0) return treasure;
        // 剑魂秘境是限时清怪的个人副本，怪物与击杀进度只属于挑战者。
        long silent = SilentFbOwnerActorId(role);
        return silent != 0 ? silent : MainlandSupportHelper.OwnerActorId(role);
    }
}
