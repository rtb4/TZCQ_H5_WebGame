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

    /// <summary>转职卡换职（客户端 sendChangJobByOneCost → C24/3）：仅同基础职业内更换分支，消耗 TransferBaseConfig.cost 指定转职卡。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="job">目标基础职业，须等于当前职业。</param><param name="subJob">目标转职分支 1..3，须与当前不同。</param>
    /// <exception cref="GameplayException">配置、首次转职、位置、转职卡或跨职业规则不满足时保留转职卡。</exception>
    public static void CardChange(RoleInfo role, GameConfig config, int job, int subJob)
    {
        if (job is < 1 or > 3 || subJob is < 1 or > 3 ||
            !config.Table("ChangeJobConfig").TryGetProperty(job.ToString(CultureInfo.InvariantCulture), out JsonElement jobs) ||
            !jobs.TryGetProperty(subJob.ToString(CultureInfo.InvariantCulture), out _))
            throw new GameplayException("目标职业配置不存在，转职卡已保留。");
        // 与客户端 Lang.ChangeJob8 对齐：未完成首次转职（subJob=0）不能使用转职卡更换职业。
        if (role.Game.SubJob == 0)
            throw new GameplayException("请先完成转职试炼，才能进行更换职业。");
        // 与客户端 Lang.ChangeJob10 对齐：目标是当前职业时客户端本地已拒绝。
        if (role.Job == job && role.Game.SubJob == subJob)
            throw new GameplayException("请选择不同的职业！");
        // 跨基础职业（战/法/道互换）的技能迁移与三职业装备规则缺少可核对配置，明确拒绝并保留转职卡。
        if (role.Job != job)
            throw new GameplayException("跨基础职业换职尚未恢复，转职卡已保留。");
        RewardInfo[] costs = RewardHelper.Read(config.Table("TransferBaseConfig").GetProperty("cost"));
        if (costs.Length != 1 || costs[0].Type != 1 || costs[0].Id != 641001 || costs[0].Count != 1)
            throw new InvalidDataException("转职卡成本配置与换职入口不一致。");
        long held = role.Game.Items.Where(item => item.EquipSlot < 0 && item.BagType is 1 or 8 or 20 &&
            item.ItemId == 641001).Sum(item => (long)item.Count);
        if (held < costs[0].Count)
            throw new GameplayException("转职卡数量不足，无法更换职业。");
        // 客户端 ChangeJobBaseConfig.changeJobCardLocation=[50003,7003]，isCurScene(50003,7003) 等价于 fubenID(InstanceId)=50003 且 mapID=7003。
        JsonElement location = config.Table("ChangeJobBaseConfig").GetProperty("changeJobCardLocation");
        if (location.ValueKind != JsonValueKind.Array || location.GetArrayLength() != 2 ||
            role.InstanceId != location[0].GetInt32() || role.MapId != location[1].GetInt32())
            throw new GameplayException("请返回盟重省的安全区内使用");
        RewardHelper.Consume(role, config, costs);
        // 同一基础职业内换分支：同槽位且新分支存在该等级配置的技能保留等级/神话事实，其余技能移除（不返还书）。
        Dictionary<int, RoleSkillInfo> mapped = [];
        foreach (RoleSkillInfo skill in role.Game.Skills.Values.OrderBy(value => value.Index))
            if (skill.Level > 0 && SkillHelper.TryLevelConfig(config, skill.Index, skill.Level, job, subJob, out _))
                mapped[skill.Index] = skill.Clone();
        role.Game.SubJob = subJob;
        role.Game.Skills = mapped;
        role.Game.Counters["change-job:card-count"] = role.Game.Counters.GetValueOrDefault("change-job:card-count") + 1;
    }

    /// <summary>转职/收费换职只读诊断（GET /api/change-job/status），不写角色数据。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>协议、目标职业、转职卡成本、规则、保留缺口与验证口径。</returns>
    public static object Status(GameConfig config)
    {
        JsonElement baseConfig = config.Table("ChangeJobBaseConfig");
        JsonElement transfer = config.Table("TransferBaseConfig");
        List<object> jobs = [];
        foreach (JsonProperty job in config.Table("ChangeJobConfig").EnumerateObject())
            foreach (JsonProperty branch in job.Value.EnumerateObject())
            {
                JsonElement def = branch.Value;
                jobs.Add(new Dictionary<string, object?>
                {
                    ["job"] = def.GetProperty("job").GetInt32(),
                    ["subJob"] = def.GetProperty("subJob").GetInt32(),
                    ["name"] = def.GetProperty("name").GetString(),
                    ["recommend"] = def.TryGetProperty("recommend", out JsonElement rec) ? rec.GetInt32() : 0
                });
            }
        JsonElement card = config.Entry("ItemConfig", 641001);
        JsonElement endlessCard = config.Entry("ItemConfig", 641005);
        return new
        {
            systemId = 24,
            packageId = "PackageID.changjob",
            implemented = true,
            protocols = new
            {
                c2s = new[] { 1, 2, 3, 4 },
                s2c = new[] { 1, 2 },
                supportedC2s = new[] { 1, 2, 3 },
                notImplementedC2s = new[] { 4, 5, 6 }
            },
            baseConfig = new
            {
                changeCd = baseConfig.GetProperty("changeCd").EnumerateArray().Select(v => v.GetInt32()).ToArray(),
                changeJobCardLocation = baseConfig.GetProperty("changeJobCardLocation").EnumerateArray().Select(v => v.GetInt32()).ToArray(),
                channelJobRange = baseConfig.GetProperty("channelJobRange").EnumerateArray()
                    .Select(v => v.EnumerateArray().Select(x => x.GetInt32()).ToArray()).ToArray(),
                jobChangeNpc = baseConfig.GetProperty("jobChangeNpc").GetInt32(),
                changeJobCardJumpId = baseConfig.GetProperty("changeJobCardJumpId").GetInt32(),
                changeJobCycleCardJumpId = baseConfig.GetProperty("changeJobCycleCardJumpId").GetInt32()
            },
            jobs,
            transferBase = new
            {
                cost = transfer.GetProperty("cost").EnumerateArray().Select(v => new
                {
                    id = v.GetProperty("id").GetInt32(), type = v.GetProperty("type").GetInt32(), count = v.GetProperty("count").GetInt64()
                }).ToArray(),
                cost2 = transfer.GetProperty("cost2").GetInt32(),
                openId = transfer.GetProperty("openId").GetInt32(),
                onOpenGoId = transfer.GetProperty("onOpenGoId").GetInt32(),
                onOpentxt = transfer.GetProperty("onOpentxt").GetString()
            },
            cards = new
            {
                card641001 = CardView(card),
                card641005 = CardView(endlessCard)
            },
            rules = new Dictionary<string, string>
            {
                ["c1"] = "C24/1：首次转职 sendChangJob(job,subJob)，沿用既有试炼4层/章节/使者对话/技能映射校验（未改动）。",
                ["c2"] = "C24/2：客户端回执 sendChangJobBack，返回 S24/2 技能组（未改动）。",
                ["c3"] = "C24/3：转职卡换职 sendChangJobByOneCost(job,subJob) 两 int；仅同基础职业内更换分支（subJob 1..3 互换），校验目标 ChangeJobConfig 存在、已完成首次转职（Lang.ChangeJob8）、非当前职业（Lang.ChangeJob10）、主城位置 changeJobCardLocation=[50003,7003]（Lang.ChangeJob7）、持有并消耗 TransferBaseConfig.cost 641001×1；成功置 SubJob、按新分支同槽保留存在等级的技能并移除新分支不存在的技能（不返还），写 Counters change-job:card-count；随后沿用 S24/1 + S2/44 + S0/8 属性重算与 S24/2 技能组。",
                ["c4"] = "C24/4：周期卡换职 sendChangJobByCycleCost(job,subJob) 两 int；依赖 641005 无限转职卡/系统476 噬魂殿解锁与周期规则未恢复，当前明确拒绝且不消耗。",
                ["c5"] = "C24/5 体验职业 PB 与 C24/6 9377 单职业转职：未注册，保留缺口。",
                ["location"] = "角色 InstanceId=50003 且 MapId=7003（客户端 GameMap.isCurScene(50003,7003)）；未细分主城安全区坐标。",
                ["skillMapping"] = "同基础职业换分支：SkillLevelConfig[index][level][job][subJob] 或通用 0/0 存在则保留该槽等级/IsGod，否则移除；不返还技能书。",
                ["storage"] = "角色存档 Job/SubJob/Skills 与 Counters change-job:card-count；无新增表或列。"
            },
            clientContract = new Dictionary<string, string>
            {
                ["sendChangJob"] = "ChangeJobCC.sendChangJob(job,subJob) → sendInts(1, job, subJob)，S24/1 postChangJob 读 job+subJob。",
                ["sendChangJobByOneCost"] = "ChangeJobCC.sendChangJobByOneCost(job,subJob=1) → sendInts(3, job, subJob)；JobChangeTaskProWin(type=oneCost=-1) 1 秒动画结束后发送；ChangeJobItemWin 传 costType=-1 并引导 changeJobCardJumpId=1338。",
                ["sendChangJobByCycleCost"] = "ChangeJobCC.sendChangJobByCycleCost(job,subJob=1) → sendInts(4, job, subJob)；type=cycleCost=-2，引导 changeJobCycleCardJumpId=1375；当前仅拒绝。",
                ["cardUse"] = "ItemConfig[641001] jumpUse={type:12 changeJob, jump:1336}；jumpUse.changeJob 校验 isChangeJob()、主城安全区 GameMap.isCurScene(50003,7003) 后进入转职卡选职；ChangeJobItemWarnWin 确认后 JobChangeTaskProWin 发送 C24/3。",
                ["skillTransfer"] = "RoleSkillCC.getTranSkillIndex/TransferSkillIndexConfig 用于角色面板跨职业技能对照；本轮同职业换分支按 SkillLevelConfig 同槽保留。"
            },
            onlineBasis = "本地 1460 decoded-config（ChangeJobConfig/ChangeJobBaseConfig/TransferBaseConfig/ItemConfig/LanguageConfig/SkillLevelConfig）与双端同源主包模块 51854 ChangeJobCC、470924 ChangeJobChannelPanel、473294 ChangeJobItemWin、67325 ChangeJobItemWarnWin、552551 JobChangeTaskProWin、3750706 jumpUse；未登录线上 9377 抓包。",
            notImplemented = new[]
            {
                "C24/4 周期卡转职：需先恢复 641005 无限转职卡 24 小时状态/系统476 噬魂殿解锁与免费无限换职规则，当前明确拒绝且不消耗。",
                "C24/5 体验职业 PB 与 C24/6 9377 单职业转职未注册，保留缺口。",
                "跨基础职业换职（job 变化，战/法/道互换）技能迁移与三职业装备规则未恢复，当前拒绝且保留转职卡；本轮仅支持同基础职业 subJob 1..3 互换。",
                "转职冷却 ChangeJobBaseConfig.changeCd=[8640000,9999] 语义未确认，未启用冷却限制；主城安全区未按坐标细分。"
            },
            verification = "r185：C24/3 转职卡同基础职业换分支（成功/重复/非法/缺卡/跨职业/位置/重启持久化）+ C24/4 明确拒绝 + 静音无头 Edge 与 DB 校验；证据 analysis/9377/changejob-card-r185-20261223/ 与 analysis/9377/changejob-card-r185-verification-20261223.json。"
        };
    }

    /// <summary>读取转职卡 641001/641005 的只读展示字段。</summary>
    private static Dictionary<string, object?> CardView(JsonElement card) => new()
    {
        ["id"] = card.GetProperty("id").GetInt32(),
        ["name"] = card.GetProperty("name").GetString(),
        ["desc"] = card.GetProperty("desc").GetString(),
        ["quality"] = card.TryGetProperty("quality", out JsonElement quality) ? quality.GetInt32() : 0,
        ["jumpUse"] = card.TryGetProperty("jumpUse", out JsonElement jump) ? jump.GetRawText() : null
    };

    /// <summary>取得准确职业的id1基础试炼表。</summary>
    /// <param name="config">固定配置。</param><param name="type">223至225。</param>
    /// <returns>按层索引的原始配置。</returns>
    private static JsonElement TrialConfig(GameConfig config, int type) =>
        config.Table($"LevelTemplate{type}").GetProperty(type.ToString(CultureInfo.InvariantCulture))
            .GetProperty("1");
}
