using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>使用原始试炼配置和真实职业分支完成首次转职，不开放收费换职及体验职业。</summary>
internal static class ChangeJobHelper
{
    /// <summary>取得基础职业试炼的持久层数。</summary>
    /// <param name="role">角色快照。</param><returns>223至225的id1试炼层数。</returns>
    public static int TrialLevel(RoleInfo role) =>
        checked((int)role.Game.Counters.GetValueOrDefault($"level-system:{222 + role.Job}:1"));

    /// <summary>仅允许当前未领奖主线的实际对话NPC，或四阶试炼后本职业首次转职采集使者。</summary>
    /// <param name="role">当前角色候选。</param><param name="config">固定任务和职业配置。</param>
    /// <param name="npcId">当前区域已经验证存在的NPC。</param><returns>能够登记本次对话事实时为true。</returns>
    public static bool IsDialogAllowed(RoleInfo role, GameConfig config, int npcId)
    {
        TaskConfigCache catalog = TaskConfigCache.For(config);
        int chapter = TaskHelper.CurrentChapter(role, catalog);
        if (catalog.MainTasks.Values.Any(task => task.Executable && task.EventKind == "npc-dialog" &&
            task.Chapter == chapter && task.EventIds.Contains(npcId) &&
            TaskHelper.IsAssigned(role, config, task) &&
            !role.Game.Claims.Contains(TaskHelper.ClaimKey(task))))
            return true;
        if (catalog.Achievements.Values.Any(task => task.Executable && task.EventKind == "npc-dialog" &&
            task.EventIds.Contains(npcId) && TaskHelper.IsAssigned(role, config, task) &&
            !role.Game.Claims.Contains(TaskHelper.ClaimKey(task))))
            return true;
        if (role.Game.SubJob != 0 || TrialLevel(role) != 4 ||
            role.Game.Counters.GetValueOrDefault("npc-dialog:92831") == 0)
            return false;
        return config.Entry("ChangeJobChannelConfig", role.Job).EnumerateObject()
            .Any(branch => branch.Value.TryGetProperty("collectNpcId", out JsonElement collect) &&
                collect.GetInt32() == npcId);
    }

    /// <summary>按当前层成本和下一层真实奖励推进基础试炼，展示令牌不作为奖励发放。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="type">本职业223、224或225。</param><param name="id">基础试炼id1。</param>
    /// <param name="costType">原始cost1分支。</param>
    public static void UpgradeTrial(RoleInfo role, GameConfig config, int type, int id, int costType)
    {
        int level = checked((int)GameplayConditionHelper.Level(role, type, id));
        bool baseTrial = id == 1 && role.Game.SubJob == 0;
        bool awakeTrial = role.Game.SubJob > 0 && id == role.Game.SubJob + 1;
        bool advancedTrial = role.Game.SubJob > 0 && id == role.Game.SubJob + 4;
        if (type != 222 + role.Job || costType != 1 || !(baseTrial || awakeTrial || advancedTrial))
            throw new GameplayException("该职业试炼分支尚未开放或已完成。");
        JsonElement levels = config.Table($"LevelTemplate{type}").GetProperty(type.ToString())
            .GetProperty(id.ToString());
        if (!levels.TryGetProperty(level.ToString(), out JsonElement current) ||
            !levels.TryGetProperty((level + 1).ToString(), out JsonElement next))
            throw new GameplayException("当前职业试炼已达到最高阶。");
        // 主线章节领奖后才进入对应合成，持有材料不能跳过试炼任务。
        int chapter = baseTrial ? new[] { 1, 3, 4, 5 }[level] :
            awakeTrial ? level + 6 : level * 2 + 16;
        if (!baseTrial && !role.Game.Claims.Contains(TaskHelper.ChapterClaimKey(
            advancedTrial ? 5 : 2, true)))
            throw new GameplayException("请先完成上一阶段职业试炼。");
        if (!role.Game.Claims.Contains(TaskHelper.ChapterClaimKey(chapter, false)) ||
            current.GetProperty("rate").GetInt32() != 10000)
            throw new GameplayException("请先完成并领取当前转职试炼章节。");
        RewardHelper.Consume(role, config, RewardHelper.Read(current.GetProperty("cost1")));
        RewardHelper.Apply(role, config, SponsorHelper.FilterRewards(role, next.GetProperty("rewards")));
        role.Game.Counters[$"level-system:{type}:{id}"] = level + 1;
    }

    /// <summary>验证全部基础试炼和祭司任务后设置首次转职，并按准确分支重新建立技能事实。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="job">原基础职业，不在首次转职时跨职业。</param><param name="subJob">配置分支。</param>
    public static void FirstChange(RoleInfo role, GameConfig config, int job, int subJob)
    {
        if (role.Game.SubJob != 0 || job != role.Job || subJob is < 1 or > 3 ||
            !config.Entry("ChangeJobConfig", job)
                .TryGetProperty(subJob.ToString(CultureInfo.InvariantCulture), out _))
            throw new GameplayException("当前职业无法执行该首次转职。");
        if (TrialLevel(role) != 4 ||
            !role.Game.Claims.Contains(TaskHelper.ChapterClaimKey(1, true)) ||
            role.Game.Counters.GetValueOrDefault("npc-dialog:92831") == 0)
            throw new GameplayException("请先完成转职试炼和清禾祭司指引。");
        JsonElement channel = config.Entry("ChangeJobChannelConfig", job)
            .GetProperty(subJob.ToString(CultureInfo.InvariantCulture));
        int npc = channel.GetProperty("collectNpcId").GetInt32();
        if (role.Game.Counters.GetValueOrDefault($"npc-dialog:{npc}") == 0)
            throw new GameplayException("请先前往本职业转职使者处完成对话。");

        // 转职沿用已学技能位置，但仅保留新分支确实存在的等级；不能借转职免费学所有高级技能。
        Dictionary<int, RoleSkillInfo> mapped = [];
        foreach (RoleSkillInfo skill in role.Game.Skills.Values)
            if (SkillHelper.TryLevelConfig(config, skill.Index, skill.Level, job, subJob, out _))
                mapped.Add(skill.Index, skill.Clone());
            else
                throw new GameplayException($"技能位置{skill.Index}的转职映射尚未恢复，转职已取消。");
        foreach (JsonProperty slot in config.Table("SkillLevelConfig").EnumerateObject())
        {
            int index = int.Parse(slot.Name, CultureInfo.InvariantCulture);
            if (SkillHelper.TryLevelConfig(config, index, 1, job, subJob, out JsonElement entry) &&
                entry.TryGetProperty("studyStr", out JsonElement text) &&
                text.GetString() == "完成职业转职试炼自动学习" &&
                entry.GetProperty("cost").GetArrayLength() == 0 && !mapped.ContainsKey(index))
                mapped.Add(index, new RoleSkillInfo { Index = index, Level = 1 });
        }
        role.Game.SubJob = subJob;
        role.Game.Skills = mapped;
    }

    /// <summary>从首次转职attr1读取当前职业来源，不提前叠加觉醒attr2。</summary>
    /// <param name="role">角色快照。</param><param name="config">固定配置。</param>
    /// <returns>保留组合编号供唯一属性入口展开的属性来源。</returns>
    public static Dictionary<int, double> GetAttributes(RoleInfo role, GameConfig config)
    {
        Dictionary<int, double> result = [];
        if (role.Game.SubJob == 0)
            return result;
        JsonElement definition = config.Entry("ChangeJobConfig", role.Job)
            .GetProperty(role.Game.SubJob.ToString(CultureInfo.InvariantCulture));
        AddAttributes(result, role, definition.GetProperty("attr1"));
        if (role.Game.Claims.Contains(TaskHelper.ChapterClaimKey(3, true)))
            AddAttributes(result, role, definition.GetProperty("attr2"));
        return result;
    }

    /// <summary>累加当前职业对应的公共与职业属性，仅在对应觉醒事实完成后由调用方选择来源。</summary>
    /// <param name="result">待汇总来源。</param><param name="role">职业事实。</param>
    /// <param name="attrs">配置属性分支。</param>
    private static void AddAttributes(Dictionary<int, double> result, RoleInfo role, JsonElement attrs)
    {
        foreach (string branch in new[] { "0", role.Job.ToString(CultureInfo.InvariantCulture) })
            if (attrs.TryGetProperty(branch, out JsonElement values))
                foreach (JsonElement value in values.EnumerateArray())
                {
                    int type = value.GetProperty("type").GetInt32();
                    result[type] = result.GetValueOrDefault(type) + value.GetProperty("value").GetDouble();
                }
    }

    /// <summary>使用type6明确指定2/1目标层的直升丹，并补足30转丹说明要求的25转前置。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    /// <param name="entry">物品配置。</param><param name="count">单颗使用。</param>
    /// <exception cref="GameplayException">目标分支未确认、前置未满足或已达到目标时保留源物品。</exception>
    public static void UseTargetRebirth(RoleInfo role, GameConfig config, JsonElement entry, int count)
    {
        JsonElement args = entry.GetProperty("useArg");
        // 280102~280180 这批直升丹的 useArg 是两条分支：[[2,1,9],[3,1,90]]，
        // 第一项给转生层数，第二项给配套的角色等级（转数×10）。90转以下的丹绝大多数都带第二条，
        // 旧实现只认单分支长度1，于是9转丹一按使用就抛“目标分支未确认”，实机就是“无法使用”。
        if (count != 1 || args.ValueKind != JsonValueKind.Array || args.GetArrayLength() is < 1 or > 2)
            throw new GameplayException("该直升丹目标分支未确认，物品已保留。");
        int target = 0, levelTarget = 0;
        foreach (JsonElement branch in args.EnumerateArray())
        {
            if (branch.ValueKind != JsonValueKind.Array || branch.GetArrayLength() != 3 ||
                branch[1].GetInt32() != 1)
                throw new GameplayException("该直升丹目标分支未确认，物品已保留。");
            int kind = branch[0].GetInt32(), value = branch[2].GetInt32();
            if (kind == 2) target = value;
            else if (kind == 3) levelTarget = value;
            else throw new GameplayException("该直升丹目标分支未确认，物品已保留。");
        }
        if (target <= 0)
            throw new GameplayException("该直升丹目标分支未确认，物品已保留。");
        int current = checked(role.Game.RebirthLevel + role.Game.ExtraRebirthLevel);
        // 280130没有结构化前置，按其明确说明补足25转门槛，不能由低转直接跳到30转。
        if (entry.GetProperty("id").GetInt32() == 280130 && current < 25)
            throw new GameplayException("达到25转后才可以使用30转直升丹，物品已保留。");
        if (target > current &&
            !config.Entry("LevelTemplate2", 2).GetProperty("1")
                .TryGetProperty(target.ToString(CultureInfo.InvariantCulture), out _))
            throw new GameplayException("转生等级已超过该直升丹使用上限，物品已保留。");
        if (target <= current && levelTarget <= role.Level)
            throw new GameplayException("转生等级已超过该直升丹使用上限，物品已保留。");
        if (target > current)
            role.Game.RebirthLevel = target - role.Game.ExtraRebirthLevel;
        // 第二条分支承诺的等级只在当前等级不足时补齐，已有的更高等级不被降级。
        if (levelTarget > role.Level)
            ExpHelper.SetLevel(role, config, levelTarget);
    }

    /// <summary>取得准确职业的id1基础试炼表。</summary>
    /// <param name="config">固定配置。</param><param name="type">223至225。</param>
    /// <returns>按层索引的原始配置。</returns>
    private static JsonElement TrialConfig(GameConfig config, int type) =>
        config.Table($"LevelTemplate{type}").GetProperty(type.ToString(CultureInfo.InvariantCulture))
            .GetProperty("1");
}
