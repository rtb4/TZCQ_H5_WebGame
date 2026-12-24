namespace WebGame.Server;

public sealed partial class NetworkEngine
{
    private long SilentFbOwnerActorId(RoleInfo role) =>
        SilentFbHelper.IsMap(config, role.InstanceId, role.MapId) ? role.ActorId : 0;
}
