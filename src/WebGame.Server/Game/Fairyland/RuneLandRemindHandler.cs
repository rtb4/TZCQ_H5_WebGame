using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 瑶池圣地/修罗战域面板的「已获得」标记（客户端 ClientDataKey.RuneLandBossReliveRemind2 = 324）。
/// 客户端只把它当成"背包里已有该BOSS归属奖励"的本地推导结果，并把整张 map 通过 0/61
/// clientData_324 回传；原服把该键持久化在角色设置里，本服原先只保存了 333，
/// 于是重启进程或重新登录后 map 被清空、面板三张卡片的绿色「已获得」全部消失。
/// 这里把"该角色已拿过该BOSS归属奖励"记成角色持久事实，登录时按原协议补发。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>客户端「已获得归属」设置键。</summary>
    private const string RuneLandRemindKey = "clientData_324";

    /// <summary>角色持久事实前缀：runeLandGot:&lt;BOSS编号&gt;。</summary>
    private const string RuneLandGotPrefix = "runeLandGot:";

    /// <summary>记录一次归属奖励获得事实，供登录补发「已获得」。</summary>
    /// <param name="role">正在提交的角色候选。</param><param name="bossId">被击杀的广场BOSS编号。</param>
    internal static void MarkRuneLandGot(RoleInfo role, int bossId)
    {
        if (bossId > 0)
            role.Game.Claims.Add(RuneLandGotPrefix + bossId.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>读取0/61带来的324设置并并入持久事实。</summary>
    /// <param name="role">角色候选。</param><param name="value">客户端回传的JSON，形如 {"282101":true}。</param>
    /// <returns>是否是本接口认领的键值。</returns>
    private bool TrySaveRuneLandRemind(RoleInfo role, string value)
    {
        JsonDocument document;
        try { document = JsonDocument.Parse(value); }
        catch (JsonException) { return true; }
        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                document.RootElement.EnumerateObject().Count() > 64)
                return true;
            // 只接受 BossPlazeConfig 类型6里真实存在的BOSS编号，拒绝任意业务编号写进角色存档。
            if (!config.TryEntry("BossPlazeConfig", 6, out JsonElement plaza))
                return true;
            HashSet<int> allowed = plaza.EnumerateObject()
                .SelectMany(instance => instance.Value.EnumerateObject())
                .Where(row => row.Value.TryGetProperty("bossId", out _))
                .Select(row => row.Value.GetProperty("bossId").GetInt32()).ToHashSet();
            foreach (JsonProperty entry in document.RootElement.EnumerateObject())
            {
                if (!int.TryParse(entry.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int bossId) ||
                    !allowed.Contains(bossId) || entry.Value.ValueKind != JsonValueKind.True)
                    continue;
                MarkRuneLandGot(role, bossId);
            }
        }
        return true;
    }

    /// <summary>登录/查询时补发324，让面板「已获得」不因重启而丢。</summary>
    /// <param name="session">角色会话。</param><param name="role">已提交的角色快照。</param>
    /// <returns>与原生0/61同一条链上的发送任务。</returns>
    private Task SendRuneLandRemindAsync(ClientSession session, RoleInfo role)
    {
        int[] got = role.Game.Claims
            .Where(key => key.StartsWith(RuneLandGotPrefix, StringComparison.Ordinal))
            .Select(key => int.TryParse(key.AsSpan(RuneLandGotPrefix.Length), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int bossId) ? bossId : 0)
            .Where(bossId => bossId > 0).Distinct().Order().ToArray();
        if (got.Length == 0)
            return Task.CompletedTask;
        using GameByteWriter writer = new();
        writer.String(RuneLandRemindKey);
        writer.String(JsonSerializer.Serialize(got.ToDictionary(
            bossId => bossId.ToString(CultureInfo.InvariantCulture), _ => true)));
        return SendAsync(session, 0, 61, writer.ToArray());
    }
}
