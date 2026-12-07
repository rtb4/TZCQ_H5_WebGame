using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>神宵宝鉴和伏妖图鉴共享的原生AtlasType=1状态、成本及属性来源。</summary>
internal static class StrongerAtlasHelper
{
    /// <summary>读取单个图鉴等级；未激活为-1，不能与普通成长的零级状态混淆。</summary>
    /// <param name="role">角色事实。</param><param name="id">图鉴真实编号。</param><returns>-1或当前有效等级。</returns>
    internal static int Level(RoleInfo role, int id) =>
        role.Game.Counters.GetValueOrDefault(Key(id), -1);

    /// <summary>验证并激活或升级一个AtlasType=1图鉴，扣费和等级事实由外层快照同次保存。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定客户端配置。</param>
    /// <param name="id">真实图鉴编号。</param><returns>激活或升级后的等级。</returns>
    internal static int Upgrade(RoleInfo role, GameConfig config, int id)
    {
        if (!config.Table("TuJianConfig").TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out JsonElement levels))
            throw new GameplayException("该图鉴尚未开放。");
        int currentLevel = Level(role, id);
        if (!levels.TryGetProperty(currentLevel.ToString(CultureInfo.InvariantCulture), out JsonElement current) ||
            !levels.TryGetProperty((currentLevel + 1).ToString(CultureInfo.InvariantCulture), out JsonElement next))
            throw new GameplayException("图鉴已达等级上限或无法激活。");
        if (current.TryGetProperty("posRankLimit", out JsonElement rank) &&
            GameplayConditionHelper.EquippedRank(role, config, rank[0].GetInt32()) < rank[1].GetInt32())
            throw new GameplayException("尚未达到图鉴要求的装备品阶。");
        if (current.TryGetProperty("actSome", out JsonElement requirements) &&
            requirements.ValueKind == JsonValueKind.Array)
        {
            int active = requirements.EnumerateArray().Count(value => Level(role, value.GetInt32()) >= 0);
            if (active < CombatEffectHelper.Number(current, "actNum"))
                throw new GameplayException("尚未激活足够数量的关联图鉴。");
        }
        if (current.TryGetProperty("cond", out JsonElement conditions))
            GameplayConditionHelper.Require(role, config, conditions);
        if (current.TryGetProperty("cost1", out JsonElement costs) && costs.GetArrayLength() > 0)
            RewardHelper.Consume(role, config, RewardHelper.Read(costs));
        int nextLevel = currentLevel + 1;
        role.Game.Counters[Key(id)] = nextLevel;
        if (next.TryGetProperty("rewards", out JsonElement rewards))
            RewardHelper.Apply(role, config, RewardHelper.Read(rewards));
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("atlas", id, 1, role.MapId));
        return nextLevel;
    }

    /// <summary>汇总已激活图鉴的固定和特殊属性，排除未激活入口展示层。</summary>
    /// <param name="role">当前角色。</param><param name="config">图鉴和角色配置。</param>
    /// <returns>按真实职业展开的常驻属性来源。</returns>
    internal static IEnumerable<KeyValuePair<int, double>> Attributes(RoleInfo role, GameConfig config)
    {
        foreach (JsonProperty atlas in config.Table("TuJianConfig").EnumerateObject())
        {
            if (!int.TryParse(atlas.Name, out int id) || id < 1) continue;
            JsonElement levels = atlas.Value;
            int level = Level(role, id);
            if (level < 0 || !levels.TryGetProperty(level.ToString(CultureInfo.InvariantCulture), out JsonElement entry) ||
                !entry.TryGetProperty("attrs", out JsonElement attrs) || attrs.ValueKind != JsonValueKind.Object)
                continue;
            foreach (string job in new[] { "0", role.Job.ToString(CultureInfo.InvariantCulture) }.Distinct())
                if (attrs.TryGetProperty(job, out JsonElement rows))
                    foreach (JsonElement row in rows.EnumerateArray())
                        yield return new(CombatEffectHelper.Number(row, "type"), row.GetProperty("value").GetDouble());
        }
    }

    /// <summary>构造客户端127/6图鉴状态，并带入非神宵的伏妖子图鉴实际事实。</summary>
    /// <param name="role">已加载角色。</param><param name="config">固定图鉴目录。</param>
    /// <returns>准确id/level二元组，未激活记录同样下发以清除客户端旧缓存。</returns>
    internal static int[] States(RoleInfo role, GameConfig config)
    {
        return config.Table("TuJianConfig").EnumerateObject()
            .Select(pair => int.Parse(pair.Name, CultureInfo.InvariantCulture)).Where(id => id > 0).Order()
            .SelectMany(id => new[] { id, Level(role, id) }).ToArray();
    }

    /// <summary>生成图鉴角色事实键。</summary>
    /// <param name="id">图鉴编号。</param><returns>稳定的Counter键。</returns>
    private static string Key(int id) => $"atlas:1:{id}";
}
