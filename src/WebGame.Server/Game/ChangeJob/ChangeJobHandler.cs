using System.Buffers.Binary;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>固定主包51854及NewCityCC的首次转职与NPC对话协议。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>只登记已恢复的免费首次转职、客户端回执、转职卡同分支换职、周期卡明确拒绝和NPC对话，不猜测体验/单职业转职协议。</summary>
    private void RegisterChangeJobHandlers()
    {
        RegisterBinary(24, 1, FirstChangeJobAsync);
        RegisterEmpty(24, 2, SendChangedSkillSlotsAsync);
        RegisterBinary(24, 3, ChangeJobByOneCostAsync);
        RegisterBinary(24, 4, ChangeJobByCycleCostAsync);
        RegisterBinary(58, 4, DialogTaskNpcAsync);
    }

    /// <summary>转职卡换职（C24/3 oneCost）：job/subJob 两 int，仅同基础职业内更换分支。</summary>
    /// <param name="session">持有账号门的当前会话。</param><param name="body">job及subJob两int。</param>
    /// <returns>提交、技能/属性同步与换职日志。</returns>
    private async Task ChangeJobByOneCostAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("转职卡换职请求长度无效。");
        int job = BinaryPrimitives.ReadInt32LittleEndian(body);
        int branch = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        RoleInfo before = roles.Get(session);
        RoleInfo after = await CommitGameplayAsync(session, role => ChangeJobHelper.CardChange(role, config, job, branch));
        int kept = after.Game.Skills.Values.Count(skill => skill.Level > 0);
        long cardLeft = after.Game.Items.Where(item => item.ItemId == 641001).Sum(item => (long)item.Count);
        UIMessage.SendLogger(
            $"转职卡换职：角色{after.ActorId} 分支{before.Job}/{before.Game.SubJob}→{after.Job}/{after.Game.SubJob} " +
            $"消耗641001×1 转职卡剩余{cardLeft} 保留技能{kept}个 " +
            $"换职次数{after.Game.Counters.GetValueOrDefault("change-job:card-count")}（r185 C24/3）");
    }

    /// <summary>周期卡换职（C24/4 cycleCost）：依赖无限转职卡/噬魂殿未恢复，明确拒绝且不消耗。</summary>
    /// <param name="session">当前会话。</param><param name="body">job及subJob两int。</param>
    /// <returns>抛出业务异常的任务结果。</returns>
    private Task ChangeJobByCycleCostAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("周期卡换职请求长度无效。");
        throw new GameplayException("周期卡转职尚未恢复，转职卡已保留。");
    }

    /// <summary>解析两个整数的基础职业及转职分支，持久成功后才通知客户端更换技能。</summary>
    /// <param name="session">持有账号门的当前会话。</param><param name="body">job及subJob。</param>
    /// <returns>转职保存及统一差异通知。</returns>
    private Task FirstChangeJobAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("首次转职请求长度无效。");
        int job = BinaryPrimitives.ReadInt32LittleEndian(body);
        int branch = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        return CommitGameplayAsync(session, role => ChangeJobHelper.FirstChange(role, config, job, branch));
    }

    /// <summary>按客户端roleSetAry规则发送主动技能group，不能将技能槽位置写入快捷栏。</summary>
    /// <param name="session">首次转职后的当前会话。</param><returns>24/2回执响应。</returns>
    private Task SendChangedSkillSlotsAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        // 快捷栏以每个已学位置的一级useId建立；装备附带技能和神话附加技能不能占据额外槽位。
        HashSet<int> normal = config.Table("MiscConfig").GetProperty("normalActIds").EnumerateArray()
            .Select(value => value.GetInt32()).ToHashSet();
        List<int> groups = [];
        foreach (RoleSkillInfo learned in role.Game.Skills.Values.OrderBy(value => value.Index))
        {
            if (learned.Level <= 0)
                continue;
            JsonElement entry = SkillHelper.LevelConfig(config, learned.Index, 1, role.Job, role.Game.SubJob);
            if (entry.TryGetProperty("transformForget", out JsonElement forgotten) && forgotten.GetInt32() == 1 ||
                !entry.TryGetProperty("skill", out JsonElement ordinary) ||
                !ordinary.EnumerateArray().Any(value => !IsPassiveShortcutSkill(value.GetInt32())))
                continue;
            int useId = 0;
            if (learned.IsGod > 0 && entry.TryGetProperty("godskill", out JsonElement godSkills))
                useId = godSkills.EnumerateArray().Select(value => value.GetInt32())
                    .FirstOrDefault(id => !IsPassiveShortcutSkill(id));
            if (useId == 0)
                useId = ordinary.EnumerateArray().Select(value => value.GetInt32())
                    .First(id => !IsPassiveShortcutSkill(id));
            JsonElement skill = config.Entry("SkillsConfig", useId);
            if (skill.TryGetProperty("desc", out JsonElement description) &&
                config.TryEntry("SkillsDescConfig", description.GetInt32(),
                    out JsonElement displayed) && displayed.TryGetProperty("show", out JsonElement show) &&
                show.GetInt32() == 0)
                continue;
            int group = normal.Contains(useId) ? useId : useId / 1000;
            if (!groups.Contains(group))
                groups.Add(group);
        }
        using GameByteWriter writer = new();
        writer.Int(groups.Count);
        foreach (int group in groups)
            writer.Int(group);
        return SendAsync(session, 24, 2, writer.ToArray());
    }

    /// <summary>按照客户端SkillsConfig.passive检查快捷栏主动技能，不把技能数组的所有编号写入。</summary>
    /// <param name="skillId">真实战斗技能编号。</param><returns>被动对象或非零被动标记存在时为true。</returns>
    private bool IsPassiveShortcutSkill(int skillId)
    {
        JsonElement skill = config.Entry("SkillsConfig", skillId);
        return skill.TryGetProperty("passive", out JsonElement passive) &&
            passive.ValueKind is not (JsonValueKind.Null or JsonValueKind.False) &&
            (passive.ValueKind != JsonValueKind.Number || passive.GetDouble() != 0);
    }

    /// <summary>验证NPC原始区域及附近距离后登记真实对话事件，不为客户端故事窗口捏造响应。</summary>
    /// <param name="session">当前角色会话。</param><param name="body">npcId及客户端对话参数。</param>
    /// <returns>任务进度和对话事实提交。</returns>
    private Task DialogTaskNpcAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("NPC对话请求长度无效。");
        int npcId = BinaryPrimitives.ReadInt32LittleEndian(body);
        int dialog = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        if (dialog != 1)
            throw new GameplayException("该NPC对话分支尚未恢复。");
        return CommitGameplayAsync(session, role =>
        {
            SceneInfo map = config.GetMap(role.InstanceId, role.MapId);
            JsonElement npc = map.Area.GetProperty("npc").EnumerateArray()
                .FirstOrDefault(value => value.GetProperty("npcId").GetInt32() == npcId);
            if (npc.ValueKind != JsonValueKind.Object ||
                Math.Max(Math.Abs(role.X - npc.GetProperty("posX").GetInt32()),
                    Math.Abs(role.Y - npc.GetProperty("posY").GetInt32())) > 10)
                throw new GameplayException("请先移动到该NPC附近。");
            // 基础转职资格只能在四阶试炼完成后取得，提前路过祭司不能跳过试炼。
            if (npcId == 92831 && ChangeJobHelper.TrialLevel(role) != 4)
                throw new GameplayException("请先完成四阶转职试炼。");
            if (!ChangeJobHelper.IsDialogAllowed(role, config, npcId))
                throw new GameplayException("该NPC不是当前任务或首次转职的对话目标。");
            role.Game.Counters[$"npc-dialog:{npcId}"] = 1;
            GameplayEventHelper.OnEvent(role, config, new GameplayEvent("npc-dialog", npcId, 1, role.MapId));
        });
    }

    /// <summary>登录发送本职业全部真实试炼分支，不发会重置客户端快捷栏的24/1。</summary>
    /// <param name="session">当前会话。</param><param name="role">已提交角色。</param>
    /// <returns>127/1基础及觉醒试炼列表。</returns>
    private Task SendChangeJobStateAsync(ClientSession session, RoleInfo role)
    {
        int type = 222 + role.Job;
        JsonProperty[] branches = config.Table($"LevelTemplate{type}").GetProperty(type.ToString())
            .EnumerateObject().ToArray();
        using GameByteWriter writer = new();
        writer.Int(0);
        writer.Int(type);
        writer.Int(branches.Length);
        foreach (JsonProperty branch in branches)
        {
            int id = int.Parse(branch.Name, System.Globalization.CultureInfo.InvariantCulture);
            int level = checked((int)GameplayConditionHelper.Level(role, type, id));
            writer.Int(id);
            writer.Int(level);
            writer.Int(10000);
            writer.Int(0);
            writer.Int(10000);
        }
        return SendAsync(session, 127, 1, writer.ToArray());
    }

    /// <summary>保存后发送真实试炼升级与职业变化；调用方须先于全量技能刷新调用本方法。</summary>
    /// <param name="session">当前会话。</param><param name="before">旧快照。</param>
    /// <param name="after">已提交快照。</param><returns>必要的协议通知。</returns>
    private async Task SendChangeJobChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        int type = 222 + after.Job;
        foreach (JsonProperty branch in config.Table($"LevelTemplate{type}").GetProperty(type.ToString())
            .EnumerateObject())
        {
            int id = int.Parse(branch.Name, System.Globalization.CultureInfo.InvariantCulture);
            if (GameplayConditionHelper.Level(before, type, id) != GameplayConditionHelper.Level(after, type, id))
                await SendAsync(session, 127, 2, Integers(1, 0, type, id,
                    checked((int)GameplayConditionHelper.Level(after, type, id)), 10000, 0, 10000));
        }
        if (before.Job != after.Job || before.Game.SubJob != after.Game.SubJob)
            await SendAsync(session, 24, 1, Integers(after.Job, after.Game.SubJob));
    }
}
