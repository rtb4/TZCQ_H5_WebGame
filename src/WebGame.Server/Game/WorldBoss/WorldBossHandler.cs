using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 世界BOSS面板的复生倒计时。
/// 客户端 WorldBossPanel.updateRTime 只读 iFb.wbStateMap[curFbId]，
/// 而 wbStateMap 唯一的来源是 S80/169（postWorldBossState），171（postWorldBossStateChange）只改已有条目；
/// 客户端既不请求也从不发 c2s，原服由服务端主动推。本服此前两条都没发，
/// 面板两行「复活倒计时」就一直是皮肤默认文本 00:00:00。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>世界BOSS所属副本（302001 本服、302002 跨服同图）。</summary>
    internal static bool IsWorldLeaderMap(int instanceId) => instanceId is 302001 or 302002;

    /// <summary>登录时下发世界BOSS复生快照，并在入场后延后补推一次（客户端模块可能尚未就绪）。</summary>
    /// <param name="session">当前会话。</param><param name="role">已提交角色。</param>
    /// <returns>发送完成的任务。</returns>
    internal async Task SendWorldBossStateAsync(ClientSession session, RoleInfo role)
    {
        int fbId = WorldLeaderFbId(role);
        byte[]? body = fbId > 0 ? WorldBossStateBody(fbId) : null;
        if (body is null)
        {
            UIMessage.SendLogger($"世界BOSS：面板状态未下发（fbId={fbId} 配置缺失或该图无 BOSS 档）。");
            return;
        }
        await SendAsync(session, 80, 169, body);
        UIMessage.SendLogger($"世界BOSS：已下发 80/169 fbId={fbId}。");
    }

    /// <summary>入场约1.5秒后补推复生快照，避免登录那一包早于 FbCC 就绪被丢弃。</summary>
    /// <param name="session">当前会话。</param><returns>补推完成的任务。</returns>
    private async Task AdvanceWorldBossStateAsync(ClientSession session)
    {
        long due = session.WorldBossStatePushAt;
        if (due == 0 || Environment.TickCount64 < due)
            return;
        session.WorldBossStatePushAt = 0;
        await SendWorldBossStateAsync(session, roles.Get(session));
    }

    /// <summary>面板按个人开服日在本服图与跨服同图之间二选一，服务端用同一口径对齐。</summary>
    /// <param name="role">已提交角色。</param><returns>本次面板应显示的副本号；配置缺失返回零。</returns>
    private int WorldLeaderFbId(RoleInfo role)
    {
        JsonElement leader = config.Table("WorldLeaderConfig");
        int crossOpenDay = leader.TryGetProperty("crossOpenDay", out JsonElement cross) ? cross.GetInt32() : 3;
        // 客户端 GameServer.openDayAddOne 等于 0/23 的首个整数加一，也就是角色的个人开服日。
        string name = role.PersonalOpenDay >= crossOpenDay ? "crossId" : "fbId";
        return leader.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt32() : 0;
    }

    /// <summary>按 WorldLeaderFlushConfig 的档位序号构造 S80/169 正文。</summary>
    /// <param name="fbId">世界BOSS副本号。</param><returns>ints(2)[fbId,count] + count×ints(2)[index,rTime]；无档位返回 null。</returns>
    private byte[]? WorldBossStateBody(int fbId)
    {
        if (!config.TryEntry("WorldLeaderFlushConfig", fbId, out JsonElement entries) ||
            entries.ValueKind != JsonValueKind.Object)
            return null;
        var tiers = entries.EnumerateObject()
            .Where(entry => entry.Value.ValueKind == JsonValueKind.Object)
            .Select(entry => (Index: WorldBossInt(entry.Value, "index"), Boss: WorldBossInt(entry.Value, "bossId")))
            .Where(tier => tier.Index > 0 && tier.Boss > 0)
            .OrderBy(tier => tier.Index).ToArray();
        if (tiers.Length == 0)
            return null;
        int scene = WorldLeaderScene(fbId);
        if (scene <= 0)
            return null;
        SemaphoreSlim gate = CombatGate(fbId, scene);
        gate.Wait();
        try
        {
            using GameByteWriter writer = new();
            writer.Int(fbId); writer.Int(tiers.Length);
            long now = Environment.TickCount64;
            long unixNow = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            monsters.TryGetValue((fbId, scene, 0), out List<MonsterInfo>? active);
            foreach (var tier in tiers)
            {
                writer.Int(tier.Index);
                writer.Int(WorldBossReviveSeconds(active, tier.Boss, now, unixNow));
            }
            return writer.ToArray();
        }
        finally { gate.Release(); }
    }

    /// <summary>取世界BOSS图的实际场景号：InstanceConfig.scenes 首项。</summary>
    /// <param name="fbId">世界BOSS副本号。</param><returns>场景号；配置缺失返回零。</returns>
    private int WorldLeaderScene(int fbId)
    {
        if (!config.TryEntry("InstanceConfig", fbId, out JsonElement instance) ||
            !instance.TryGetProperty("scenes", out JsonElement scenes) ||
            scenes.ValueKind != JsonValueKind.Array || scenes.GetArrayLength() == 0)
            return 0;
        JsonElement first = scenes[0];
        return first.ValueKind == JsonValueKind.Number ? first.GetInt32() : 0;
    }

    /// <summary>复生时刻按客户端口径折算成绝对 Unix 秒；存活或已复活回零（客户端显示“已复活”）。</summary>
    /// <param name="active">该公共场景已激活的实体；未激活为 null。</param>
    /// <param name="bossId">档位模板编号。</param><param name="now">单调毫秒。</param><param name="unixNow">当前 Unix 秒。</param>
    /// <returns>复生 Unix 秒或零。</returns>
    private static int WorldBossReviveSeconds(List<MonsterInfo>? active, int bossId, long now, long unixNow)
    {
        MonsterInfo? boss = active?.FirstOrDefault(monster =>
            !monster.Removed && monster.Spawn.MonsterId == bossId);
        if (boss is null || boss.Hp > 0 || boss.RespawnAt <= now)
            return 0;
        return checked((int)(unixNow + (boss.RespawnAt - now) / 1000));
    }

    /// <summary>BOSS 死亡或复生时向在线玩家推 S80/171，面板开着也能立刻改倒计时。</summary>
    /// <param name="instanceId">副本号。</param><param name="sceneId">场景号。</param>
    /// <param name="monsterId">怪物模板号。</param><returns>广播完成的任务。</returns>
    internal async Task WorldBossReviveChangedAsync(int instanceId, int sceneId, int monsterId)
    {
        if (!IsWorldLeaderMap(instanceId) || sceneId != instanceId)
            return;
        int index = WorldBossIndex(instanceId, monsterId);
        if (index <= 0)
            return;
        SemaphoreSlim gate = CombatGate(instanceId, sceneId);
        int rTime;
        await gate.WaitAsync();
        try
        {
            monsters.TryGetValue((instanceId, sceneId, 0), out List<MonsterInfo>? active);
            rTime = WorldBossReviveSeconds(active, monsterId, Environment.TickCount64,
                DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        }
        finally { gate.Release(); }
        using GameByteWriter writer = new();
        // 客户端只取第 2 个 int 作为档位、第 4 个 int 作为 rTime，第 3 位忽略。
        writer.Int(instanceId); writer.Int(index); writer.Int(0); writer.Int(rTime);
        byte[] body = writer.ToArray();
        foreach (ClientSession recipient in ChatRecipients())
        {
            try { await SendAsync(recipient, 80, 171, body); }
            catch (Exception error) when (error is WebSocketException or OperationCanceledException or IOException)
            {
                UIMessage.SendLogger($"世界BOSS复生推送失败：{recipient.ActorId}，{error.GetType().Name}");
            }
        }
        UIMessage.SendLogger($"世界BOSS：{instanceId} 档位{index}（{monsterId}）复生时刻已推 80/171，rTime={rTime}。");
    }

    /// <summary>把怪物模板号换回 WorldLeaderFlushConfig 的档位序号。</summary>
    /// <param name="fbId">副本号。</param><param name="monsterId">怪物模板号。</param>
    /// <returns>档位序号；不是世界BOSS返回零。</returns>
    private int WorldBossIndex(int fbId, int monsterId)
    {
        if (!config.TryEntry("WorldLeaderFlushConfig", fbId, out JsonElement entries) ||
            entries.ValueKind != JsonValueKind.Object)
            return 0;
        foreach (JsonProperty tier in entries.EnumerateObject())
        {
            if (tier.Value.ValueKind == JsonValueKind.Object &&
                WorldBossInt(tier.Value, "bossId") == monsterId)
                return WorldBossInt(tier.Value, "index");
        }
        return 0;
    }

    /// <summary>读取 int 字段，缺失或类型不符回零。</summary>
    private static int WorldBossInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt32() : 0;
}
