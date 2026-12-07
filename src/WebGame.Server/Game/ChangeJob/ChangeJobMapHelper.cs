using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>首次转职秘境的专属入口与个人归属，不将非公开地图开放为共享场景。</summary>
internal static class ChangeJobMapHelper
{
    /// <summary>识别固定客户端三职业转职秘境的准确副本场景对。</summary>
    /// <param name="instanceId">原始副本编号。</param><param name="sceneId">原始场景编号。</param>
    /// <returns>与首次转职配置一致的三对之一时为true。</returns>
    public static bool IsMap(int instanceId, int sceneId) =>
        Job(instanceId, sceneId) != 0;

    /// <summary>取得转职秘境的静态缺口，只有完整匹配专属配置才解除普通入口阻断。</summary>
    /// <param name="map">已加载网格与区域的准确副本场景。</param>
    /// <returns>专属配置异常原因；不对其他地图提供通行许可。</returns>
    public static string[] GetBlockers(SceneInfo map)
    {
        List<string> blockers = [];
        if (!IsMap(map.InstanceId, map.SceneId))
            return ["不是已恢复的首次转职秘境"];
        if (map.InstanceType != 1 || !HasNumber(map.InstanceDefinition, "isPublic", 0) ||
            map.InstanceDefinition.TryGetProperty("cross", out JsonElement cross) &&
            (cross.ValueKind != JsonValueKind.Number || cross.GetInt32() != 0))
            blockers.Add("转职秘境的私有副本配置不符");
        if (!map.HasDefaultBorn)
            blockers.Add("转职秘境缺少可通行born0");
        if (!map.Definition.TryGetProperty("cond", out JsonElement groups) ||
            groups.ValueKind != JsonValueKind.Array || groups.GetArrayLength() != 1 ||
            groups[0].ValueKind != JsonValueKind.Array || groups[0].GetArrayLength() != 1 ||
            !HasNumber(groups[0][0], "type", 3) || !HasNumber(groups[0][0], "value", 0))
            blockers.Add("转职秘境的开服日零条件与固定配置不符");
        // 本轮只恢复原生选择职业和采集NPC，不能把未知挑战实体共享给多个个人副本。
        if (map.Spawns.Count != 0)
            blockers.Add("转职秘境存在尚未恢复个人归属的怪物刷新");
        return blockers.ToArray();
    }

    /// <summary>核对职业、已完成试炼和祭司指引后进入本人的首次转职秘境。</summary>
    /// <param name="role">持有账号门的权威角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="map">准确目标地图。</param><param name="conditionIndex">原始一号条件组。</param>
    /// <param name="npcId">客户端寻路目标；零表示普通入口。</param>
    /// <exception cref="GameplayException">目标不属于本职业或前置尚未满足。</exception>
    public static void ValidateEntry(RoleInfo role, GameConfig config, SceneInfo map, int conditionIndex, int npcId)
    {
        string[] blockers = GetBlockers(map);
        if (blockers.Length != 0)
            throw new GameplayException("转职秘境未开放：" + string.Join("；", blockers));
        if (conditionIndex != 1 || role.Job != Job(map.InstanceId, map.SceneId) || role.Game.SubJob != 0)
            throw new GameplayException("请前往当前基础职业的首次转职秘境。");
        if (ChangeJobHelper.TrialLevel(role) != 4 ||
            !role.Game.Claims.Contains(TaskHelper.ChapterClaimKey(1, true)) ||
            role.Game.Counters.GetValueOrDefault("npc-dialog:92831") == 0)
            throw new GameplayException("请先完成四阶转职试炼和清禾祭司指引。");
        // 地图中只接受原配置NPC；职业选择窗口仍由入口NPC打开，采集对话由58/4近距验证。
        if (npcId != 0 && (!map.Area.TryGetProperty("npc", out JsonElement npcs) ||
            !npcs.EnumerateArray().Any(npc => HasNumber(npc, "npcId", npcId))))
            throw new GameplayException("该转职秘境没有请求的NPC。");
        foreach (JsonProperty branch in config.Table("ChangeJobChannelConfig")
                     .GetProperty(role.Job.ToString(CultureInfo.InvariantCulture)).EnumerateObject())
        {
            int collectNpc = branch.Value.GetProperty("collectNpcId").GetInt32();
            JsonElement location = config.Table("NpcBaseConfig")
                .GetProperty(collectNpc.ToString(CultureInfo.InvariantCulture)).GetProperty("location");
            if (location.GetArrayLength() != 2 || location[0].GetInt32() != map.InstanceId ||
                location[1].GetInt32() != map.SceneId)
                throw new GameplayException("职业采集使者与秘境配置不符。");
        }
    }

    /// <summary>为个人秘境返回角色归属键，公开地图返回零；归属不信任客户端额外参数。</summary>
    /// <param name="role">当前入场或广播发起角色。</param>
    /// <returns>供场景成员分组使用的角色标识；不是协议副本编号。</returns>
    public static long OwnerActorId(RoleInfo role) =>
        IsMap(role.InstanceId, role.MapId) ? role.ActorId : 0;

    /// <summary>从固定三对编号取得唯一基础职业，不按编号范围误开放其他专属地图。</summary>
    /// <param name="instanceId">原始副本编号。</param><param name="sceneId">原始场景编号。</param>
    /// <returns>战士一、法师二、道士三；其他地图为零。</returns>
    private static int Job(int instanceId, int sceneId) => (instanceId, sceneId) switch
    {
        (1225001, 407001) => 1,
        (1225002, 407002) => 2,
        (1225003, 407003) => 3,
        _ => 0
    };

    /// <summary>核对必须存在的原始整数，不能将缺失字段当作合法零条件。</summary>
    /// <param name="entry">原始配置对象。</param><param name="name">字段名。</param>
    /// <param name="expected">准确预期值。</param><returns>存在且数值完全一致时为true。</returns>
    private static bool HasNumber(JsonElement entry, string name, int expected) =>
        entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) && number == expected;
}
