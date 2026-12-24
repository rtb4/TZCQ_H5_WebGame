using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WebGame.Server;

/// <summary>
/// 神剑塔（系统 666，客户端 PackageID.SwordTower=51，旧二进制协议 S51/1～3）。
/// 对齐主包模块 272125 SwordTowerCC、738196 SwordTowerPanel、261524 NavSwordTowerView、
/// 777949 MapJumpTipWin、154058 SwordTowerExitTipsView 与 1460 decoded-config：
/// SwordTowerBaseConfig（time=1800/exTime=10/timeStr/每日[19:25-19:55]/fbList 38001..38010/nextNpc 92372..92380）、
/// SwordTowerFbConfig（每层 score 门槛与 killScore 击杀积分）、InstanceConfig 38001..38010（type=35）、
/// ScenesConfig/ScenesAreaConfig 38001..38010（born0 72,69、下一层 NPC 92372..92380）。
/// 仅实现已由配置与主包确认的开放状态、进入层资格、层记录、击杀积分累计与协议推送；
/// 塔顶采集拔剑奖励、跨服排行与真实刷怪未在配置中确认，保持未实现并在 Status 中登记。
/// </summary>
internal static partial class SwordTowerHelper
{
    internal const int SystemId = 666;
    internal const int PackageId = 51;
    /// <summary>仅测试进程用于强制开放/关闭活动窗口：1 强制开放，0 强制关闭；正式不设置则按配置时段。</summary>
    internal const string OpenEnvironment = "WEBGAME_SWORDTOWER_OPEN";
    internal const string ScoreKey = "sword-tower:score";
    internal const string LayerKey = "sword-tower:layer";
    internal const string SwordKey = "sword-tower:has-sword";
    internal const string EnterKey = "sword-tower:enter";

    /// <summary>读取固定层列表（1-based 层号即数组下标+1），配置缺失时为空，不猜测其他编号。</summary>
    internal static int[] FbList(GameConfig config)
    {
        if (!config.Table("SwordTowerBaseConfig").TryGetProperty("fbList", out JsonElement list) ||
            list.ValueKind != JsonValueKind.Array)
            return [];
        List<int> values = [];
        foreach (JsonElement item in list.EnumerateArray())
            if (item.TryGetInt32(out int id) && id > 0)
                values.Add(id);
        return values.ToArray();
    }

    /// <summary>识别神剑塔 38001..38010 的准确副本/场景组合（Instance 38001..38010 场景列表均为单场景）。</summary>
    internal static bool IsMap(GameConfig config, int instanceId, int sceneId) =>
        instanceId == sceneId && FbList(config).Contains(instanceId);

    /// <summary>按配置 flex 读取单层配置；未知层返回 false。</summary>
    internal static bool TryFbConfig(GameConfig config, int fbId, out JsonElement entry)
    {
        if (config.Table("SwordTowerFbConfig").TryGetProperty(fbId.ToString(CultureInfo.InvariantCulture), out entry) &&
            entry.ValueKind == JsonValueKind.Object)
            return true;
        entry = default;
        return false;
    }

    /// <summary>层号（1-based）；不属于层列表返回 0。</summary>
    internal static int LayerOf(GameConfig config, int fbId)
    {
        int index = Array.IndexOf(FbList(config), fbId);
        return index < 0 ? 0 : index + 1;
    }

    /// <summary>该层进入所需积分（SwordTowerFbConfig.score，对应客户端 checkEnter 与 Nav 进度）。</summary>
    internal static int LayerRequirement(GameConfig config, int fbId) =>
        TryFbConfig(config, fbId, out JsonElement entry) && entry.TryGetProperty("score", out JsonElement score) &&
        score.TryGetInt32(out int value) && value > 0 ? value : 0;

    /// <summary>该层击杀怪物单次积分（SwordTowerFbConfig.killScore；配置未声明时为 0 不虚构）。</summary>
    internal static int KillScore(GameConfig config, int fbId) =>
        TryFbConfig(config, fbId, out JsonElement entry) &&
        entry.TryGetProperty("killScore", out JsonElement score) &&
        score.TryGetInt32(out int value) && value > 0 ? value : 0;

    /// <summary>解析 timeStr「每日[19:25-19:55]」的起止时刻；解析失败视为未配置窗口（保持关闭）。</summary>
    internal static (TimeSpan Start, TimeSpan End)? Window(GameConfig config)
    {
        if (!config.Table("SwordTowerBaseConfig").TryGetProperty("timeStr", out JsonElement text) ||
            text.ValueKind != JsonValueKind.String)
            return null;
        string value = text.GetString() ?? "";
        Match match = Regex.Match(value, @"\[(\d{1,2}):(\d{2})-(\d{1,2}):(\d{2})\]");
        if (!match.Success)
            return null;
        int sh = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        int sm = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        int eh = int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
        int em = int.Parse(match.Groups[4].Value, CultureInfo.InvariantCulture);
        if (sh is < 0 or > 23 || eh is < 0 or > 23 || sm is < 0 or > 59 || em is < 0 or > 59)
            return null;
        return (new TimeSpan(sh, sm, 0), new TimeSpan(eh, em, 0));
    }

    /// <summary>当前是否处于神剑塔开放窗口：测试可用环境变量强制开/关，正式按 UTC+8 每日时段。</summary>
    internal static bool IsOpen(GameConfig config, DateTimeOffset? now = null)
    {
        string? force = Environment.GetEnvironmentVariable(OpenEnvironment)?.Trim();
        if (force == "1")
            return true;
        if (force == "0")
            return false;
        (TimeSpan Start, TimeSpan End)? window = Window(config);
        if (window is null)
            return false;
        DateTimeOffset shanghai = (now ?? DateTimeOffset.UtcNow).ToOffset(TimeSpan.FromHours(8));
        TimeSpan time = shanghai.TimeOfDay;
        return time >= window.Value.Start && time <= window.Value.End;
    }

    /// <summary>当前角色累计积分（Counters 持久化；负数按 0 处理）。</summary>
    internal static int Score(RoleInfo role) =>
        Math.Max(0, role.Game.Counters.GetValueOrDefault(ScoreKey));

    /// <summary>当前所在层：仅当角色确实位于神剑塔地图时返回地图对应层号，否则返回已记录层号。</summary>
    internal static int CurrentLayer(RoleInfo role, GameConfig config, int instanceId) =>
        IsMap(config, instanceId, instanceId) ? LayerOf(config, instanceId) :
        Math.Max(0, role.Game.Counters.GetValueOrDefault(LayerKey));

    /// <summary>是否已拔剑（配置与协议字段 hasSword；本地未实现塔顶采集流程，仅保留已确认持久化位）。</summary>
    internal static bool HasSword(RoleInfo role) => role.Game.Counters.GetValueOrDefault(SwordKey) > 0;

    /// <summary>
    /// 进入神剑塔任一层的专用校验（对齐客户端 SwordTowerCC.checkEnter 与活动入口条件）：
    /// 系统 666 开放（等级 60/个人开服日 1 已由 GameplaySystemHelper 评估）、活动时段开放、目标层积分门槛满足。
    /// 仅放行 38001..38010 的准确地图，不开放其他私有/跨服副本。
    /// </summary>
    /// <exception cref="GameplayException">未开放、时段未开或积分不足时拒绝，不改变角色状态。</exception>
    internal static void ValidateEntry(RoleInfo role, GameConfig config, SceneInfo map, int conditionIndex)
    {
        if (!IsMap(config, map.InstanceId, map.SceneId))
            throw new GameplayException("目标不是神剑塔副本。");
        if (!role.Game.OpenSystems.Contains(SystemId))
            throw new GameplayException("神剑塔活动尚未开放。");
        if (!IsOpen(config))
            throw new GameplayException("活动未开启。");
        int layer = LayerOf(config, map.InstanceId);
        if (layer <= 0)
            throw new GameplayException("神剑塔层数配置不存在。");
        int required = LayerRequirement(config, map.InstanceId);
        if (Score(role) < required)
            throw new GameplayException("当前积分不足。");
        _ = conditionIndex;
    }

    /// <summary>切图提交成功后记录当前神剑塔层与进入时刻；离开神剑塔时仅清除进行中的进入标记，保留积分/层历史。</summary>
    internal static void OnMapEntered(RoleInfo candidate, GameConfig config)
    {
        if (!IsMap(config, candidate.InstanceId, candidate.MapId))
        {
            if (candidate.Game.Counters.ContainsKey(EnterKey))
                candidate.Game.Counters.Remove(EnterKey);
            return;
        }
        candidate.Game.Counters[LayerKey] = LayerOf(config, candidate.InstanceId);
        candidate.Game.Counters[EnterKey] = checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    }

    /// <summary>
    /// 击杀怪物积分：仅在神剑塔地图、活动开放时段内，按当前层 SwordTowerFbConfig.killScore 累加积分。
    /// 由 CombatAttackHandler 的击杀候选（与真实死亡事实同候选保存）调用；返回本次新增积分用于 S51/1+S51/3 推送。
    /// </summary>
    internal static int OnMonsterKilled(RoleInfo candidate, GameConfig config, int instanceId, int sceneId, int monsterId)
    {
        _ = monsterId;
        if (!IsMap(config, instanceId, sceneId) || !IsOpen(config))
            return 0;
        int gain = KillScore(config, instanceId);
        if (gain <= 0)
            return 0;
        int updated = checked(Score(candidate) + gain);
        candidate.Game.Counters[ScoreKey] = updated;
        return gain;
    }

    /// <summary>二进制协议 S51/1 正文：3 个小端 int（layer, score, hasSword），对应客户端 readInts(3)。</summary>
    internal static byte[] InfoPayload(RoleInfo role, GameConfig config, int instanceId)
    {
        using GameByteWriter writer = new();
        writer.Int(CurrentLayer(role, config, instanceId));
        writer.Int(Score(role));
        writer.Int(HasSword(role) ? 1 : 0);
        return writer.ToArray();
    }

    /// <summary>只读诊断：真实配置摘要、协议/开放规则与未实现范围，不读取或修改任何角色数据。</summary>
    internal static object Status(GameConfig config)
    {
        JsonElement baseConfig = config.Table("SwordTowerBaseConfig");
        List<object> layers = [];
        foreach (int fbId in FbList(config))
        {
            int required = LayerRequirement(config, fbId);
            int kill = KillScore(config, fbId);
            List<object> rewards = [];
            if (TryFbConfig(config, fbId, out JsonElement fb) && fb.TryGetProperty("rewards", out JsonElement list) &&
                list.ValueKind == JsonValueKind.Array)
                foreach (JsonElement reward in list.EnumerateArray())
                    rewards.Add(new
                    {
                        type = reward.TryGetProperty("type", out JsonElement t) ? t.GetInt32() : 0,
                        id = reward.TryGetProperty("id", out JsonElement i) ? i.GetInt32() : 0,
                        count = reward.TryGetProperty("count", out JsonElement c) ? c.GetInt64() : 0
                    });
            layers.Add(new
            {
                layer = LayerOf(config, fbId),
                fbId,
                score = required,
                killScore = kill,
                rewards
            });
        }
        List<int> nextNpcs = [];
        if (baseConfig.TryGetProperty("nextNpc", out JsonElement npcs) && npcs.ValueKind == JsonValueKind.Array)
            foreach (JsonElement npc in npcs.EnumerateArray())
                if (npc.TryGetInt32(out int id))
                    nextNpcs.Add(id);
        return new
        {
            systemId = SystemId,
            packageId = "PackageID.SwordTower",
            packageValue = PackageId,
            implemented = true,
            protocols = new
            {
                c2s = Array.Empty<int>(),
                s2c = new[] { 1, 2, 3 },
                note = "主包 272125 SwordTowerCC 未定义 c2s 发送；服务端进入/登录推送 S51/2 isOpen(int) 与 S51/1 layer/score/hasSword(int[3])，击杀积分时推送 S51/1+S51/3 gain(int)。"
            },
            baseConfig = new
            {
                time = baseConfig.TryGetProperty("time", out JsonElement time) ? time.GetInt32() : 0,
                exTime = baseConfig.TryGetProperty("exTime", out JsonElement ex) ? ex.GetInt32() : 0,
                timeStr = baseConfig.TryGetProperty("timeStr", out JsonElement timeStr) ? timeStr.GetString() : null,
                fbList = FbList(config),
                nextNpc = nextNpcs,
                bestReward = baseConfig.TryGetProperty("bestReward", out JsonElement best) ? best : default
            },
            window = Window(config) is { } window
                ? new { start = window.Start.ToString(@"hh\:mm"), end = window.End.ToString(@"hh\:mm"), timezone = "UTC+8" }
                : null,
            openNow = IsOpen(config),
            openOverrideEnvironment = OpenEnvironment,
            layers,
            rules = new Dictionary<string, string>
            {
                ["layer"] = "层号 1..10 对应 fbList 38001..38010；进入层即记录角色当前层（Counters sword-tower:layer）。",
                ["entry"] = "对齐客户端 SwordTowerCC.checkEnter：需系统 666 开放（OpenSystemConfig 60级/个人第1天）、活动时段开放、当前积分 >= SwordTowerFbConfig[fbId].score；不足提示“当前积分不足。”，未开放提示“活动未开启。”。",
                ["score"] = "仅在神剑塔地图内且活动开放时段击杀怪物时，按当前层 SwordTowerFbConfig.killScore 累加 Counters sword-tower:score，并推送 S51/1 与 S51/3 本次新增积分。",
                ["protocols"] = "S51/2 int isOpen（进入任意场景时下发）、S51/1 int[3] layer/score/hasSword（神剑塔场景进入时下发）、S51/3 int score（击杀积分提示，客户端 SwordTowerTipsView 显示“获得积分：$”）。",
                ["persistence"] = "Counters sword-tower:layer/score/enter/has-sword 随角色存档；本轮未实现跨日自动清零（配置无明确重置字段，不臆造）。"
            },
            notImplemented = new[]
            {
                "塔顶第10层采集拔剑（CollectionCC 采集物与 hasSword=1/拔剑奖励）未在场景配置中确认采集物，未实现",
                "SwordTowerFbConfig.rewards 首次通关/层奖励发放未在客户端协议中确认触发协议，未自动发放",
                "跨服玩家对战积分、跨服排名（跨服副本 cross=1 由单服承载）未实现",
                "38001..38009 场景无已确认怪物刷新配置（monster-spawns 仅有禁用候选），积分仅接入真实击杀入口，未伪造刷怪"
            },
            onlineBasis = "本地 1460 decoded-config（SwordTowerBaseConfig/SwordTowerFbConfig/InstanceConfig/ScenesConfig/ScenesAreaConfig/NpcBaseConfig/OpenSystemConfig）与双端同版本主包模块 272125 SwordTowerCC、738196 SwordTowerPanel、261524 NavSwordTowerView、777949 MapJumpTipWin、154058 SwordTowerExitTipsView；未登录线上 9377 抓包。",
            verification = "round 189 静音无头 Edge 实测：开放推送、进入 38001、积分门槛拒绝/放行 38002、fixture 积分注入与持久化；详见 analysis/9377/sword-tower-r189-verification-20261223.json"
        };
    }
}
