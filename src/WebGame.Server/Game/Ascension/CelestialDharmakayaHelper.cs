using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>飞升法身的六部位、最低星级与出战槽事实，复用角色JSON计数，不另设存档表。</summary>
internal static class CelestialDharmakayaHelper
{
    private const string SlotCountKey = "fashen:slots";

    /// <summary>读取准确法身配置；职业限制采用客户端奖励职业编号规则。</summary>
    /// <param name="role">当前职业事实。</param><param name="config">固定法身表。</param>
    /// <param name="id">真实法身编号。</param><returns>职业可用配置。</returns>
    internal static JsonElement RequireFaShen(RoleInfo role, GameConfig config, int id)
    {
        if (!role.Game.OpenSystems.Contains(1139) ||
            !config.Table("FaShenConfig").TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out JsonElement entry))
            throw new GameplayException("飞升法身尚未开放或编号无效。");
        if (entry.TryGetProperty("jobLimit", out JsonElement jobs) && jobs.GetArrayLength() > 0 &&
            !jobs.EnumerateArray().Any(job => job.GetInt32() == role.Job * 100 ||
                job.GetInt32() == role.Job * 100 + role.Game.SubJob))
            throw new GameplayException("该法身不属于当前职业。");
        return entry;
    }

    /// <summary>读取已保存部位等级；未激活为零，不将UI预览默认一级写回角色。</summary>
    /// <param name="role">角色事实。</param><param name="id">法身编号。</param>
    /// <param name="part">真实部位索引。</param><returns>部位等级。</returns>
    internal static int PartLevel(RoleInfo role, int id, int part) =>
        role.Game.Counters.GetValueOrDefault($"fashen:part:{id}:{part}");

    /// <summary>按六个真实部位中的最低等级确定星级，任一部位为零则未激活。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定部位表。</param>
    /// <param name="id">真实法身编号。</param><returns>已激活星级或零。</returns>
    internal static int Star(RoleInfo role, GameConfig config, int id)
    {
        if (!config.Table("FaShenPosLevelConfig").TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out JsonElement parts))
            return 0;
        int[] levels = parts.EnumerateObject()
            .Select(part => PartLevel(role, id, int.Parse(part.Name, CultureInfo.InvariantCulture))).ToArray();
        return levels.Length == 0 ? 0 : levels.Min();
    }

    /// <summary>将单个部位升到下一真实层，属性来源在统一重算时从新层重建。</summary>
    /// <param name="role">保存失败会整体丢弃的候选。</param><param name="config">固定成本和部位表。</param>
    /// <param name="id">法身编号。</param><param name="part">真实部位索引。</param>
    /// <returns>本次提交的新等级。</returns>
    internal static int Upgrade(RoleInfo role, GameConfig config, int id, int part)
    {
        RequireFaShen(role, config, id);
        int next = checked(PartLevel(role, id, part) + 1);
        if (!config.Table("FaShenPosLevelConfig").TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out JsonElement parts) ||
            !parts.TryGetProperty(part.ToString(CultureInfo.InvariantCulture), out JsonElement levels) ||
            !levels.TryGetProperty(next.ToString(CultureInfo.InvariantCulture), out JsonElement entry))
            throw new GameplayException("法身部位不存在或已满级。");
        // 原表cost是当前目标层的准确投入，不能把六件集齐奖励当成免费激活。
        RewardHelper.Consume(role, config, RewardHelper.Read(entry.GetProperty("cost")));
        role.Game.Counters[$"fashen:part:{id}:{part}"] = next;
        return next;
    }

    /// <summary>读取已解锁槽数，默认槽由FaShenSlotConfig.default明确给出。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定槽位表。</param>
    /// <returns>当前可用槽数。</returns>
    internal static int UnlockedSlots(RoleInfo role, GameConfig config) =>
        role.Game.Counters.GetValueOrDefault(SlotCountKey,
            config.Table("FaShenSlotConfig").EnumerateObject()
                .Count(slot => CombatEffectHelper.Number(slot.Value, "default") == 1));

    /// <summary>读取某槽真实出战法身，零表示未部署。</summary>
    /// <param name="role">角色事实。</param><param name="slot">出战槽。</param>
    /// <returns>准确法身编号。</returns>
    internal static int Deployed(RoleInfo role, int slot) =>
        role.Game.Counters.GetValueOrDefault("fashen:slot:" + slot);

    /// <summary>拒绝变身期间及出战技能冷却中的阵容替换，防替换刷新冷却。</summary>
    /// <param name="role">当前运行态与角色事实。</param><param name="config">真实法身技能表。</param>
    private static void RequireLineupChange(RoleInfo role, GameConfig config)
    {
        if (role.Combat.Effects.Values.Any(effect => effect.ExpiresAt > Environment.TickCount64 &&
                config.Table("EffectsConfig").TryGetProperty(effect.Id.ToString(CultureInfo.InvariantCulture),
                    out JsonElement row) && CombatEffectHelper.Number(row, "type") == 26))
            throw new GameplayException("变身期间不能调整法身出战。");
        long now = Environment.TickCount64;
        for (int slot = 1; slot <= UnlockedSlots(role, config); slot++)
        {
            int id = Deployed(role, slot), star = Star(role, config, id);
            if (id == 0 || star == 0) continue;
            JsonElement entry = config.Table("FaShenLevelConfig").GetProperty(id.ToString(CultureInfo.InvariantCulture))
                .GetProperty(star.ToString(CultureInfo.InvariantCulture));
            if (entry.GetProperty("battleSkillIds").EnumerateArray()
                .Any(skill => role.SkillCooldownEnds.GetValueOrDefault(skill.GetInt32() / 1000) > now))
                throw new GameplayException("法身技能冷却中不能调整出战。");
        }
    }

    /// <summary>设置或召回单槽法身，同一法身不能重复部署。</summary>
    /// <param name="role">候选事实。</param><param name="config">固定职业、部位和槽表。</param>
    /// <param name="slot">准确槽位。</param><param name="op">原生1部署、2召回。</param>
    /// <param name="id">部署时的真实法身编号。</param>
    internal static void SetBattle(RoleInfo role, GameConfig config, int slot, int op, int id)
    {
        if (!role.Game.OpenSystems.Contains(1139) || slot < 1 || slot > UnlockedSlots(role, config) || op is not (1 or 2))
            throw new GameplayException("法身出战槽或操作无效。");
        RequireLineupChange(role, config);
        if (op == 1)
        {
            RequireFaShen(role, config, id);
            if (Star(role, config, id) <= 0) throw new GameplayException("请先集齐六个法身部位。");
            for (int other = 1; other <= UnlockedSlots(role, config); other++)
                if (other != slot && Deployed(role, other) == id)
                    throw new GameplayException("同一法身不能重复出战。");
        }
        // 召回只清本槽，绝不清其它法身或保留旧技能池。
        role.Game.Counters["fashen:slot:" + slot] = op == 2 ? 0 : id;
    }

    /// <summary>顺序解锁下一出战槽，条件、材料与永久槽属性同次提交。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定槽配置。</param>
    /// <param name="slot">客户端目标槽。</param>
    internal static void UnlockSlot(RoleInfo role, GameConfig config, int slot)
    {
        if (!role.Game.OpenSystems.Contains(1139) || slot != UnlockedSlots(role, config) + 1 ||
            !config.Table("FaShenSlotConfig").TryGetProperty(slot.ToString(CultureInfo.InvariantCulture), out JsonElement entry))
            throw new GameplayException("法身出战槽解锁顺序无效。");
        if (entry.TryGetProperty("cond", out JsonElement cond))
            GameplayConditionHelper.Require(role, config, cond);
        RewardHelper.Consume(role, config, RewardHelper.Read(entry.GetProperty("warCountCost")));
        role.Game.Counters[SlotCountKey] = slot;
    }

    /// <summary>重建所有已升部位、已激活最低星级和已解锁槽的明确永久属性。</summary>
    /// <param name="role">已提交角色事实。</param><param name="config">固定法身表。</param>
    /// <returns>原始独立来源，不包含预览或变身Buff。</returns>
    internal static IEnumerable<KeyValuePair<int, double>> Attributes(RoleInfo role, GameConfig config)
    {
        foreach (JsonProperty faShen in config.Table("FaShenPosLevelConfig").EnumerateObject())
        {
            int id = int.Parse(faShen.Name, CultureInfo.InvariantCulture);
            foreach (JsonProperty part in faShen.Value.EnumerateObject())
            {
                int level = PartLevel(role, id, int.Parse(part.Name, CultureInfo.InvariantCulture));
                if (level > 0 && part.Value.TryGetProperty(level.ToString(CultureInfo.InvariantCulture), out JsonElement entry))
                    foreach (var attribute in LevelGrowthHelper.Attributes(role, entry)) yield return attribute;
            }
            int star = Star(role, config, id);
            if (star > 0)
                foreach (var attribute in LevelGrowthHelper.Attributes(role, config.Table("FaShenLevelConfig")
                             .GetProperty(faShen.Name).GetProperty(star.ToString(CultureInfo.InvariantCulture))))
                    yield return attribute;
        }
        foreach (JsonProperty slot in config.Table("FaShenSlotConfig").EnumerateObject())
            if (int.Parse(slot.Name, CultureInfo.InvariantCulture) <= UnlockedSlots(role, config))
                foreach (var attribute in LevelGrowthHelper.Attributes(role, slot.Value)) yield return attribute;
    }

    /// <summary>读取出战法身的当前星级主动和被动技能，撤回后从根源移除旧技能。</summary>
    /// <param name="role">当前阵容事实。</param><param name="config">固定法身技能表。</param>
    /// <returns>真实SkillsConfig编号。</returns>
    internal static IEnumerable<int> SkillIds(RoleInfo role, GameConfig config)
    {
        if (!role.Game.OpenSystems.Contains(1139)) yield break;
        for (int slot = 1; slot <= UnlockedSlots(role, config); slot++)
        {
            int id = Deployed(role, slot), star = Star(role, config, id);
            if (id == 0 || star == 0) continue;
            JsonElement entry = config.Table("FaShenLevelConfig").GetProperty(id.ToString(CultureInfo.InvariantCulture))
                .GetProperty(star.ToString(CultureInfo.InvariantCulture));
            foreach (string key in new[] { "skillIds", "battleSkillIds" })
                foreach (JsonElement skill in entry.GetProperty(key).EnumerateArray()) yield return skill.GetInt32();
        }
    }
}
