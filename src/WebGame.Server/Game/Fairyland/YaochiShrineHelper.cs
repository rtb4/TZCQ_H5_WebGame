using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 瑶池圣地（BossPlazeConfig 类型6，副本261401~261403 / 场景36701~36703）。
/// 二层与三层在原服标记 cross=1 走跨服组队，本服按本地公开副本承载：
/// 只复用配置里的真实BOSS位与复活周期，不伪造跨服匹配或额外奖励。
/// </summary>
internal static class YaochiShrineHelper
{
    /// <summary>BossPlazeConfig 中瑶池圣地所属的广场类型。</summary>
    private const int PlazaType = 6;

    /// <summary>识别已核实的瑶池圣地三层，不放开同类型的其他广场副本。</summary>
    /// <param name="instance">副本编号。</param><param name="scene">场景编号。</param>
    /// <returns>属于261401~261403时返回真。</returns>
    internal static bool IsMap(int instance, int scene) =>
        instance is >= 261401 and <= 261403 && scene == instance - 261401 + 36701;

    /// <summary>本服按公开地图承载三层；只要配置有该副本的真实BOSS位即放行。</summary>
    /// <param name="config">固定客户端配置。</param><param name="map">准确副本场景。</param>
    /// <returns>不能进入的原因；空数组表示可传送。</returns>
    internal static string[] GetBlockers(GameConfig config, SceneInfo map)
    {
        if (!IsMap(map.InstanceId, map.SceneId))
            return ["不是瑶池圣地副本"];
        if (!config.Table("BossPlazeConfig").TryGetProperty(Key(PlazaType), out JsonElement plaza) ||
            !plaza.TryGetProperty(Key(map.InstanceId), out JsonElement bosses) ||
            bosses.EnumerateObject().All(pair => !pair.Value.TryGetProperty("bossId", out _)))
            return ["瑶池圣地缺少真实BOSS配置"];
        return [];
    }

    /// <summary>按广场配置的真实坐标生成五只BOSS固定点，不猜测相距或顺序。</summary>
    /// <param name="config">固定客户端配置。</param><param name="map">准确副本场景。</param>
    /// <returns>已核对模板与可达性的固定刷新点；范围外返回空列表。</returns>
    /// <exception cref="InvalidDataException">配置坐标或BOSS模板与已核实资料不符。</exception>
    internal static IReadOnlyList<MonsterSpawn> Spawns(GameConfig config, SceneInfo map)
    {
        if (!IsMap(map.InstanceId, map.SceneId))
            return [];
        if (!config.Table("BossPlazeConfig").TryGetProperty(Key(PlazaType), out JsonElement plaza) ||
            !plaza.TryGetProperty(Key(map.InstanceId), out JsonElement bosses))
            throw new InvalidDataException($"瑶池圣地 {map.InstanceId} 缺少广场BOSS配置。");
        HashSet<int> sceneBosses = map.InstanceDefinition.TryGetProperty("minMapShowIds", out JsonElement showIds)
            ? showIds.EnumerateArray().Select(value => value.GetInt32()).ToHashSet() : [];
        HashSet<(int X, int Y)> reachable = MonsterWarrantHelper.ReachableMapCells(map).ToHashSet();
        List<MonsterSpawn> result = [];
        foreach (JsonProperty entry in bosses.EnumerateObject())
        {
            JsonElement row = entry.Value;
            if (!row.TryGetProperty("bossId", out JsonElement bossValue) || !bossValue.TryInt32(out int monsterId))
                continue;
            // 广场里带 cond 的档位是需要额外资格的稀有层，与三层主线BOSS不同，不能一起放开。
            if (row.TryGetProperty("cond", out _) || sceneBosses.Count != 0 && !sceneBosses.Contains(monsterId))
                continue;
            int[] point = row.GetProperty("boosScenePos").EnumerateArray().Select(value => value.GetInt32()).ToArray();
            if (point.Length != 2)
                throw new InvalidDataException($"瑶池圣地 {map.InstanceId} 的BOSS {monsterId} 坐标无效。");
            JsonElement monster = config.Table("MonstersConfig").GetProperty(Key(monsterId));
            if (monster.GetProperty("type").GetInt32() != 10 || !reachable.Contains((point[0], point[1])))
                throw new InvalidDataException($"瑶池圣地BOSS {monsterId} 类型或固定刷新坐标无效。");
            _ = MonsterHelper.MaximumHp(config, monsterId);
            int respawn = row.TryGetProperty("reliveCD", out JsonElement cooldown) && cooldown.TryInt32(out int seconds)
                && seconds > 0 ? seconds : 3600;
            result.Add(new MonsterSpawn(monsterId, point[0], point[1], 0)
            {
                Key = $"yaochi-shrine:{map.InstanceId}:{monsterId}",
                Source = $"BossPlazeConfig/{PlazaType}/{map.InstanceId}/{monsterId}",
                SourceKind = "client-config", RespawnSeconds = respawn
            });
        }
        return result;
    }

    /// <summary>按归属奖励表取本职业的一件奖励；不在这两层广场配置里的怪物返回空。</summary>
    /// <remarks>BossPlazeConfig 每只BOSS的 belongAwardsShow 都按职业列了九本火龙铭纹，
    /// 客户端面板只显示 filterAwardByJobAndSex 过滤后的那一本，服务端按同一口径兑现。</remarks>
    /// <param name="config">固定客户端配置。</param><param name="instance">副本编号。</param>
    /// <param name="scene">场景编号。</param><param name="monsterId">被击杀的怪物编号。</param>
    /// <param name="owner">归属角色（击杀者）。</param><returns>最多一件可直接入包的归属奖励。</returns>
    internal static RewardInfo[] BelongAwards(GameConfig config, int instance, int scene, int monsterId,
        RoleInfo owner)
    {
        if (!IsMap(instance, scene))
            return [];
        if (!config.Table("BossPlazeConfig").TryGetProperty(Key(PlazaType), out JsonElement plaza) ||
            !plaza.TryGetProperty(Key(instance), out JsonElement bosses) ||
            !bosses.TryGetProperty(Key(monsterId), out JsonElement row) ||
            !row.TryGetProperty("belongAwardsShow", out JsonElement rewards) ||
            rewards.ValueKind != JsonValueKind.Array)
            return [];
        foreach (JsonElement reward in rewards.EnumerateArray())
        {
            if (reward.ValueKind != JsonValueKind.Object ||
                !reward.TryGetProperty("type", out JsonElement type) || !type.TryInt32(out int rewardType) ||
                !reward.TryGetProperty("id", out JsonElement id) || !id.TryInt32(out int itemId) ||
                !reward.TryGetProperty("count", out JsonElement count) || !count.TryInt32(out int amount) ||
                rewardType != 1 || amount < 1)
                continue;
            int job = 0;
            if (reward.TryGetProperty("job", out JsonElement jobValue) &&
                (jobValue.ValueKind != JsonValueKind.Number || !jobValue.TryInt32(out job)))
                continue;
            int sex = -1;
            if (reward.TryGetProperty("sex", out JsonElement sexValue) &&
                (sexValue.ValueKind != JsonValueKind.Number || !sexValue.TryInt32(out sex)))
                continue;
            // 未转职角色没有分支号，仍按本职业第一分支兑现，避免满级未转职时面板有奖励却一件不给。
            bool exact = DropRuleHelper.MatchesRole(owner, job, sex);
            bool baseJobFallback = !exact && owner.Game.SubJob == 0 && job != 0 && job / 100 == owner.Job &&
                (sex < 0 || sex == owner.Sex);
            if (exact || baseJobFallback)
                return [new RewardInfo(rewardType, itemId, amount)];
        }
        return [];
    }

    /// <summary>以固定区域性生成客户端JSON配置键，避免系统数字格式影响查表。</summary>
    /// <param name="value">配置编号。</param><returns>十进制配置键。</returns>
    private static string Key(int value) => value.ToString(CultureInfo.InvariantCulture);
}
