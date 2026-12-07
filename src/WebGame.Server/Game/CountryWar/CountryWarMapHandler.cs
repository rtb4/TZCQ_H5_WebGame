using System.Text.Json;

namespace WebGame.Server;

/// <summary>国战地图入口、配置NPC传送、场景瞬移及真实图腾死亡授权。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>验证普通入口是否指向国战，并约束报名、阶段和主城归属。</summary>
    /// <param name="role">权威角色。</param><param name="target">准确目标场景。</param><returns>目标属于国战地图。</returns>
    private bool ValidateCountryWarEntry(RoleInfo role, SceneInfo target)
    {
        bool war = CountryWarHelper.Cities(config, CountryWarHelper.Current(role, config).Story)
            .Contains(target.InstanceId);
        if (!war) return false;
        CountryWarStateInfo state = CountryWarHelper.Current(role, config);
        if (CountryWarHelper.Phase(role, config).Phase != 3 || state.Story == 0 || state.Camp == 0)
            throw new GameplayException("当前不能进入国战场景。");
        JsonElement camps = CountryWarHelper.Row(config, "NationalWarCampConfig", state.Story);
        foreach (JsonProperty camp in camps.EnumerateObject())
            if (CountryWarHelper.Int(camp.Value, "cityFb") == target.InstanceId && int.Parse(camp.Name) != state.Camp)
                throw new GameplayException("不能进入其他阵营主城。");
        return true;
    }

    /// <summary>在真实怪物死亡候选中写入夺城意图，最终归属由保存前共享门竞争。</summary>
    /// <param name="candidate">真实击杀者的独立候选。</param><param name="instanceId">死亡所在副本。</param><param name="monsterId">真实死亡模板编号。</param>
    private void CountryWarOnMonsterKilled(RoleInfo candidate, int instanceId, int monsterId)
    {
        CountryWarStateInfo state = CountryWarHelper.Current(candidate, config);
        if (state.Story == 0 || state.Camp == 0 || CountryWarHelper.Phase(candidate, config).Phase != 3 ||
            !CountryWarHelper.CaptureTime(config)) return;
        if (CountryWarHelper.MapRows(config, state.Story, instanceId).Any(row =>
                CountryWarHelper.Int(row, "type") == 1 && CountryWarHelper.Int(row, "param1") == monsterId))
            candidate.Game.CountryWar.PendingCapture = instanceId;
    }

    /// <summary>使用当前场景配置NPC传往相邻城池，校验准确标记和两格距离。</summary>
    /// <param name="session">当前会话。</param><param name="request">NationalWarMapConfig中的传送标记序号。</param><returns>完整场景转移任务。</returns>
    private async Task TransferCountryWarNpcAsync(ClientSession session, Protocol.c2sReqMapTransform request)
    {
        RoleInfo role = roles.Get(session); var state = CountryWarHelper.RequireCapture(role, config);
        JsonElement marker = CountryWarHelper.MapRows(config, state.Story, role.InstanceId)
            .FirstOrDefault(row => CountryWarHelper.Int(row, "index") == request.Index && CountryWarHelper.Int(row, "type") == 2);
        if (marker.ValueKind != JsonValueKind.Object) throw new GameplayException("国战NPC传送标记无效。");
        JsonElement outPos = CountryWarHelper.Prop(marker, "outPos"), targetPos = CountryWarHelper.Prop(marker, "targetPos");
        if (outPos.ValueKind != JsonValueKind.Array || targetPos.ValueKind != JsonValueKind.Array ||
            outPos.GetArrayLength() != 2 || targetPos.GetArrayLength() != 2 ||
            Math.Max(Math.Abs(role.X - outPos[0].GetInt32()), Math.Abs(role.Y - outPos[1].GetInt32())) > 2)
            throw new GameplayException("请靠近国战传送NPC。");
        int fb = CountryWarHelper.Int(marker, "targetFbId");
        JsonElement instance = CountryWarHelper.Row(config, "InstanceConfig", fb);
        int scene = CountryWarHelper.Prop(instance, "scenes")[0].GetInt32();
        ValidateCountryWarEntry(role, config.GetMap(fb, scene));
        await TransferCountryWarSceneAsync(session, fb, targetPos[0].GetInt32(), targetPos[1].GetInt32());
    }

    /// <summary>以真实特殊属性570及场景配置冷却执行同场景瞬移。</summary>
    /// <param name="session">当前会话。</param><param name="request">客户端目标格坐标。</param><returns>保存、移动与冷却回执。</returns>
    private async Task TransferCountryWarAsync(ClientSession session, Protocol.c2sCountryWarTransfer request)
    {
        RoleInfo role = roles.Get(session); CountryWarHelper.RequireCapture(role, config);
        if (PrivilegeHelper.SpecialAttributes(role, config).GetValueOrDefault(570) < 1)
            throw new GameplayException("尚未获得国战瞬移能力。");
        SceneInfo scene = config.GetMap(role.InstanceId, role.MapId); ValidateCountryWarEntry(role, scene);
        int cd = CountryWarHelper.Int(scene.Definition, "transferCd");
        if (cd <= 0 || !scene.IsWalkable(request.X, request.Y)) throw new GameplayException("国战瞬移坐标或场景冷却无效。");
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), until = checked(now + cd);
        await TransferCountryWarSceneAsync(session, role.InstanceId, request.X, request.Y, candidate =>
        {
            CountryWarStateInfo state = CountryWarHelper.RequireCapture(candidate, config);
            if (state.TransferUntil > now) throw new GameplayException("国战瞬移仍在冷却。");
            state.TransferUntil = until;
        });
        await SendAsync(session, 143, 33, PacketHelper.Write(output => PacketHelper.Double(output, 1, until)));
    }
}
