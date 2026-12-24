using System.Collections.Concurrent;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>本服独立S254/2同步缺少静态坐标的隐藏入口和准确原地复活次数。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>每个准确会话保留上次表现摘要；角色时钟只在变化时推送。</summary>
    private readonly ConcurrentDictionary<ClientSession, string> strongerTreasurePresentation = [];

    /// <summary>按当前门号验证真实传送点，不能用全图传送绕过地图资格。</summary>
    /// <param name="session">账号门内会话。</param><param name="body">UserFb2.sendTrans的单int门号。</param>
    /// <returns>已确认推荐地图传送门的进入任务。</returns>
    private async Task EnterStrongerTreasureDoorAsync(ClientSession session, byte[] body)
    {
        int door = ReadStrongerTreasureId(body);
        RoleInfo role = roles.Get(session);
        SceneInfo source = config.GetMap(role.InstanceId, role.MapId);
        // 打宝秘境之外的传送门（沙城城门→皇宫、皇宫→沙城）走通用 TransferConf 规则。
        if (!StrongerTreasureMapHelper.IsRecommendedFairylandMap(config, role.InstanceId, role.MapId))
        {
            await StepTransferAsync(session, body);
            return;
        }
        if (!StrongerTreasureMapHelper.IsRecommendedFairylandMap(config, role.InstanceId, role.MapId) ||
            !config.TryEntry("TransferConf", role.InstanceId, out JsonElement instance) ||
            !instance.TryGetProperty(role.MapId.ToString(), out JsonElement scene) ||
            !scene.TryGetProperty(door.ToString(), out JsonElement entry))
            throw new GameplayException("该传送门尚未接通。");
        JsonElement point = source.Area.GetProperty("translator").EnumerateArray()
            .FirstOrDefault(value => value.GetProperty("id").GetInt32() == door);
        if (point.ValueKind != JsonValueKind.Object || role.Hp <= 0 ||
            Math.Max(Math.Abs(role.X - point.GetProperty("posX").GetInt32()),
                Math.Abs(role.Y - point.GetProperty("posY").GetInt32())) > 1)
            throw new GameplayException("请先走到地图内的真实传送门。");
        JsonElement[] targets = entry.GetProperty("trans").EnumerateArray().Where(value =>
            StrongerTreasureMapHelper.IsRecommendedFairylandMap(config,
                value.GetProperty("fbId").GetInt32(), value.GetProperty("sceneId").GetInt32())).ToArray();
        if (targets.Length != 1)
            throw new GameplayException("该传送门缺少唯一明确的本服目标。");
        JsonElement target = targets[0];
        await EnterStrongerTreasureAsync(session, target.GetProperty("sceneId").GetInt32(), 0, 0,
            (target.GetProperty("x").GetInt32(), target.GetProperty("y").GetInt32()));
    }

    /// <summary>在角色时钟或初始化发送严格本地消息，不借用任何原生未知字段。</summary>
    /// <param name="session">当前连接。</param><param name="role">已提交的角色。</param>
    /// <returns>位置、开闭和复活次数的本地同步任务。</returns>
    private async Task SendStrongerTreasurePresentationAsync(ClientSession session, RoleInfo role)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        long[] closing = new long[3];
        lock (strongerTreasureEntranceGate)
            for (int i = 0; i < closing.Length; i++)
                if (strongerTreasureEntrances.TryGetValue(52005 + i, out var held) && held.Until > now)
                    closing[i] = held.Until;
        int revives = role.InstanceId == role.MapId && role.MapId is >= 52001 and <= 52017
            ? role.Game.Counters.GetValueOrDefault(StrongerTreasureMapHelper.Prefix + "revives:" + role.MapId) : 0;
        string stamp = $"{role.InstanceId}/{role.MapId}/{revives}/{closing[0]}/{closing[1]}/{closing[2]}";
        if (strongerTreasurePresentation.GetValueOrDefault(session) == stamp) return;
        using GameByteWriter writer = new();
        writer.Int(role.InstanceId); writer.Int(role.MapId); writer.Int(revives);
        bool show = role.InstanceId == 52004 && role.MapId == 52004;
        writer.Int(show ? 3 : 0);
        if (show)
        {
            SceneInfo map = config.GetMap(52004, 52004);
            (int ax, int ay) = StrongerTreasureMapHelper.Anchor(map);
            HashSet<(int X, int Y)> occupied = [(ax, ay)];
            for (int i = 0; i < 3; i++)
            {
                // 缺失原始坐标采用已登记的本服布置；不会改写原始区域资源。
                (int x, int y) = StrongerTreasureMapHelper.Nearest(map,
                    ax + StrongerTreasureMapHelper.LocalNumber("hiddenNpcOffsetX"), ay + i + 1, occupied);
                occupied.Add((x, y));
                writer.Int(92119 + i); writer.Int(x); writer.Int(y);
                writer.Int(closing[i] > now ? 0 : 1);
            }
        }
        await SendAsync(session, 254, 2, writer.ToArray());
        strongerTreasurePresentation[session] = stamp;
    }
}
