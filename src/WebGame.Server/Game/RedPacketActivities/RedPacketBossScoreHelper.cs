using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>从固定客户端首领页和明确瑶池入口建立场景怪物积分白名单。</summary>
internal static class RedPacketBossScoreHelper
{
    private static readonly ConditionalWeakTable<GameConfig, Dictionary<(int Instance, int Scene, int Monster), int>> Scores = new();

    /// <summary>按准确副本、场景和怪物模板查询计分，不使用名字包含或怪物大类泛化。</summary>
    /// <param name="config">固定配置。</param><param name="instance">死亡副本。</param>
    /// <param name="scene">死亡场景。</param><param name="monster">死亡怪物模板。</param>
    /// <returns>5、10、20、30或100；不在白名单时为零。</returns>
    public static int Score(GameConfig config, int instance, int scene, int monster) =>
        Scores.GetValue(config, Build).GetValueOrDefault((instance, scene, monster));

    /// <summary>首次使用时由固定配置构造只读索引，后续每次击杀仅做字典查询。</summary>
    /// <param name="config">当前宿主的完整固定配置和统一刷新清单。</param>
    /// <returns>准确场景怪物到积分的映射。</returns>
    private static Dictionary<(int Instance, int Scene, int Monster), int> Build(GameConfig config)
    {
        Dictionary<(int Instance, int Scene, int Monster), int> result = [];
        // LeadFuBenPanel四页明确对应领主、至尊、火龙、剑神；group2是精英，不能算首领。
        foreach (JsonProperty property in config.Table("NewLeadBossConfig").GetProperty("1").EnumerateObject())
        {
            JsonElement row = property.Value;
            int score = row.GetProperty("pageIndex").GetInt32() switch { 0 => 10, 1 => 5, 2 => 20, 3 => 5, _ => 0 };
            if (score > 0) Add(result, row, score);
        }
        foreach (JsonProperty property in config.Table("NewLeadBossConfig").GetProperty("3").EnumerateObject())
            Add(result, property.Value, 100);
        foreach (JsonProperty group in config.Table("NewLeadDhramaBossConfig").EnumerateObject())
            foreach (JsonProperty property in group.Value.EnumerateObject())
                Add(result, property.Value, 100);

        // 当前瑶池使用gainItem270136的明确入口；FairylandBossConfig实际是轮回禁地，不能混入。
        JsonElement entries = config.Table("CommonNpcFbConfig");
        foreach (JsonProperty npc in config.Table("CommonNpcConfig").EnumerateObject())
        {
            JsonElement definition = npc.Value;
            if (!definition.TryGetProperty("gainItem", out JsonElement item) || item.GetInt32() != 270136)
                continue;
            int npcId = int.Parse(npc.Name, CultureInfo.InvariantCulture);
            if (!entries.TryGetProperty(npcId.ToString(CultureInfo.InvariantCulture), out JsonElement tabs))
                continue;
            // CommonNpcFbConfig按NPC分组后还包含按钮层，不能把整组误作单张地图。
            foreach (JsonProperty property in tabs.EnumerateObject())
            {
                JsonElement row = property.Value;
                if (row.TryGetProperty("isCross", out JsonElement cross) && cross.GetInt32() == 1) continue;
                int instance = row.GetProperty("fbId").GetInt32(), scene = row.GetProperty("sceneId").GetInt32();
                if (!config.IsOpenMap(instance, scene)) continue;
                SceneInfo map = config.GetMap(instance, scene);
                foreach (MonsterSpawn spawn in map.Spawns)
                {
                    JsonElement monster = config.Table("MonstersConfig").GetProperty(
                        spawn.MonsterId.ToString(CultureInfo.InvariantCulture));
                    // 瑶池小怪不按首领积分结算，仅接真实showHp首领模板。
                    if (monster.TryGetProperty("showHp", out JsonElement show) && show.GetInt32() == 1)
                        Set(result, (instance, scene, spawn.MonsterId), 30);
                }
            }
        }
        return result;
    }

    /// <summary>从首领行的真实scene三元组和bossId数组登记所有有效组合。</summary>
    /// <param name="result">正在构造的积分索引。</param><param name="row">固定首领行。</param>
    /// <param name="score">该页明确的积分。</param>
    private static void Add(Dictionary<(int Instance, int Scene, int Monster), int> result, JsonElement row, int score)
    {
        foreach (JsonElement scene in row.GetProperty("scene").EnumerateArray())
            foreach (int monster in row.GetProperty("bossId").EnumerateArray().Select(value => value.GetInt32()).Distinct())
                // 配置scene前三项是场景、副本和地图参数；积分索引按副本、场景键入表。
                Set(result, (scene[1].GetInt32(), scene[0].GetInt32(), monster), score);
    }

    /// <summary>拒绝同一准确怪物场景被两个类别赋予不同积分，避免隐式取最高奖励。</summary>
    /// <param name="result">索引。</param><param name="key">副本场景怪物键。</param><param name="score">积分。</param>
    private static void Set(Dictionary<(int Instance, int Scene, int Monster), int> result,
        (int Instance, int Scene, int Monster) key, int score)
    {
        if (result.TryGetValue(key, out int previous) && previous != score)
            throw new InvalidDataException("首领馈赠存在冲突的场景怪物积分配置。");
        result[key] = score;
    }
}
