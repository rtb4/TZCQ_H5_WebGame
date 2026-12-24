using System.Text.Json;

namespace WebGame.Server;

public sealed partial class NetworkEngine
{
    private async Task StepTransferAsync(ClientSession session, byte[] body)
    {
        if (body.Length < 4)
            return;
        int door = BitConverter.ToInt32(body, 0);
        RoleInfo role = roles.Get(session);
        SceneInfo source = config.GetMap(role.InstanceId, role.MapId);
        if (role.Hp <= 0)
            throw new GameplayException("死亡状态不能使用传送门。");
        if (!source.Area.TryGetProperty("translator", out JsonElement doors) ||
            doors.ValueKind != JsonValueKind.Array)
            throw new GameplayException("该地图没有传送门。");
        JsonElement point = doors.EnumerateArray()
            .FirstOrDefault(value => value.GetProperty("id").GetInt32() == door);
        if (point.ValueKind != JsonValueKind.Object ||
            Math.Max(Math.Abs(role.X - point.GetProperty("posX").GetInt32()),
                Math.Abs(role.Y - point.GetProperty("posY").GetInt32())) > 2)
            throw new GameplayException("请先走到地图内的真实传送门。");
        if (!config.TryEntry("TransferConf", role.InstanceId, out JsonElement instance) ||
            !instance.TryGetProperty(role.MapId.ToString(), out JsonElement scene) ||
            !scene.TryGetProperty(door.ToString(), out JsonElement entry) ||
            !entry.TryGetProperty("trans", out JsonElement targets) || targets.ValueKind != JsonValueKind.Array)
            throw new GameplayException("该传送门尚未接通。");
        JsonElement target = targets.EnumerateArray().FirstOrDefault();
        if (target.ValueKind != JsonValueKind.Object)
            throw new GameplayException("该传送门缺少明确目标。");
        int fbId = target.GetProperty("fbId").GetInt32();
        int sceneId = target.GetProperty("sceneId").GetInt32();
        SceneInfo destination = config.GetMap(fbId, sceneId);
        int x;
        int y;
        if (target.TryGetProperty("x", out JsonElement px) && target.TryGetProperty("y", out JsonElement py))
        {
            x = px.GetInt32();
            y = py.GetInt32();
        }
        else
        {
            (x, y) = MapEntryHelper.RandomEntry(destination);
        }
        if (!destination.IsWalkable(x, y))
            (x, y) = MapEntryHelper.RandomEntry(destination);
        UIMessage.SendLogger($"传送门 {role.InstanceId}/{role.MapId} 门{door} → {fbId}/{sceneId} {x},{y}。");
        await TransferSceneAsync(session, destination, false, (x, y));
    }
}
