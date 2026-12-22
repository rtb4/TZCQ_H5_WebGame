using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace WebGame.Server;

/// <summary>固定客户端任务协议适配；业务修改由宿主统一提交并通知。</summary>
public sealed partial class NetworkEngine
{
    private readonly ConditionalWeakTable<ClientSession, TaskSendState> taskSendStates = new();

    /// <summary>
    /// 客户端从不请求、但面板直接读取的系统任务族。
    /// </summary>
    /// <remarks>
    /// `UserTask.initLogin` 只用 9/31 请求0组，其余族靠 `getTaskByType` 就地按配置生成
    /// 默认 value=0 的条目且不会补发请求。每日充值面板的“累计奖励”正是
    /// `SystemTypeTaskConfig[91][1]`（MiscConfig.dayRecharge=[91,1]），因此服务端必须主动
    /// 推送该族，否则进度恒显示0、奖励也永远不会变成可领取。
    /// 92族是“进入第N大陆”的里程碑任务，`OpenSystem.checkSysTaskLimit` 用它判定
    /// 沉默秘境(741)等入口是否开放；不主动下发时客户端拿到的是 value/state 全 0 的
    /// 占位数据，即使服务端已置为已领取，点剑魂秘境仍只弹“进入第10大陆开启沉默秘境”。
    /// 神龙启示录的99/100族同样只由 `LoongTheRevelationCC.getStageCfg` 按配置就地取值，
    /// 客户端从不请求这两族；不整族下发时14章页签的进度与可领取状态恒为0。
    /// 95族是十倍充值六档首购奖励（包含12036影魅之刃），RechargePanel同样直读本地配置生成条目，
    /// 不主动下发时进度与领取状态恒为0，六档首购完成后也不会出现领奖入口。
    /// </remarks>
    private static readonly int[] AlwaysSystemGroups = [91, 92, 95, 99, 100, 120, 121, 122];

    /// <summary>保存当前连接最后成功发送的任务快照，不混入角色持久状态。</summary>
    private sealed class TaskSendState
    {
        public bool Initialized;
        public string ChapterSignature = "";
        public Dictionary<string, (int Progress, int State)> Values = [];
        public HashSet<int> SystemGroups = [];
        /// <summary>已发过完整9/31列表的族；其余只需按差异发9/33。</summary>
        public HashSet<int> FullGroups = [];
    }

    /// <summary>逐项注册有完整业务依据的任务协议，未支持任务继续由公共入口诊断。</summary>
    private void RegisterTaskHandlers()
    {
        RegisterBinary(9, 3, HandleAchievementRewardAsync);
        RegisterBinary(9, 31, HandleSystemTaskListAsync);
        RegisterBinary(9, 32, HandleSystemTaskRewardAsync);
        RegisterBinary(9, 69, HandleMainTaskRewardAsync);
        RegisterBinary(9, 70, HandleMainChapterRewardAsync);
        RegisterBinary(9, 74, HandleTaskSkipAsync);
        RegisterBinary(9, 75, HandleMainSupportRewardAsync);
        RegisterBinary(9, 76, HandleOpenLoongViewAsync);
    }

    /// <summary>
    /// 神龙启示录追踪条的“里程碑视图”开关(9/76)：客户端点开追踪条时请求，
    /// 只有回 1 才按当前最高章节算百分比，否则整条恒显示“里程碑已开启”且没有进度。
    /// </summary>
    /// <param name="session">已持账号门的当前连接。</param><param name="body">客户端请求的一个int。</param>
    /// <returns>该视图开关状态的发送完成任务。</returns>
    private async Task HandleOpenLoongViewAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("神龙启示录视图请求长度无效。");
        await SendAsync(session, 9, 76, Integers(1));
    }

    /// <summary>处理9/31系统任务列表请求，保留零组的真实初始化含义。</summary>
    /// <param name="session">已持账号门的当前连接。</param><param name="body">四字节任务族编号。</param>
    /// <returns>该族列表发送及连接订阅登记完成的任务。</returns>
    private async Task HandleSystemTaskListAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("系统任务列表参数长度无效。");
        int group = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (group < 0 || group != 0 && !config.TryEntry("SystemTypeTaskConfig", group, out _))
            throw new GameplayException("系统任务分组不存在。");
        TaskDefinition[] supported = TaskConfigCache.For(config).RuntimeTasks
            .Where(task => task.Family == "system" && task.Group == group).ToArray();
        if (group != 0 && supported.Length == 0)
            throw new GameplayException("该任务分组尚无完整条件适配。");
        // UserTask.initLogin 明确请求零分组；该快照无零分组任务，不能把零解释为全族激活。
        await SendSystemTasksAsync(session, roles.Get(session), group);
        taskSendStates.GetValue(session, _ => new()).SystemGroups.Add(group);
    }

    /// <summary>处理9/32系统任务领奖，使用完整复合键保护重复请求。</summary>
    /// <param name="session">已持账号门的当前连接。</param>
    /// <param name="body">依次包含taskType、index、id的十二字节正文。</param>
    /// <returns>奖励和领取事实统一提交完成的任务。</returns>
    private async Task HandleSystemTaskRewardAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 12)
            throw new InvalidDataException("系统任务领取参数长度无效。");
        int group = BinaryPrimitives.ReadInt32LittleEndian(body);
        int index = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        int id = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8));
        TaskDefinition? definition = TaskConfigCache.For(config).Find(
            $"SystemTypeTaskConfig/{group}/{index}/{id}");
        if (definition is null)
            throw new GameplayException("系统任务不存在。");
        await CommitGameplayAsync(session,
            role => TaskHelper.ClaimSystem(role, config, group, index, id),
            // 国战每日键须先在候选内跨日刷新，不能被昨日静态键在提交前短路。
            CountryWarPassHelper.IsTaskGroup(group) ? null : TaskHelper.ClaimKey(definition));
    }

    /// <summary>处理9/69主线单项领奖，不将小章或支持组请求混入同一入口。</summary>
    /// <param name="session">已持账号门的当前连接。</param><param name="body">四字节实际任务编号。</param>
    /// <returns>单项奖励和幂等领取事实提交完成的任务。</returns>
    private async Task HandleMainTaskRewardAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("主线领取参数长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        TaskDefinition? task = TaskConfigCache.For(config).MainTasks.GetValueOrDefault(id);
        if (task is null)
            throw new GameplayException("主线任务不存在。");
        await CommitGameplayAsync(session, role => TaskHelper.Claim(role, config, "main", id),
            TaskHelper.ClaimKey(task));
    }

    /// <summary>处理9/70小章领奖，明确选择小章的持久领取键。</summary>
    /// <param name="session">已持账号门的当前连接。</param><param name="body">四字节小章编号。</param>
    /// <returns>小章奖励提交完成的任务。</returns>
    private Task HandleMainChapterRewardAsync(ClientSession session, byte[] body) =>
        ClaimMainChapterAsync(session, body, false);

    /// <summary>处理9/75支持组领奖，明确选择支持组的持久领取键。</summary>
    /// <param name="session">已持账号门的当前连接。</param><param name="body">四字节支持组编号。</param>
    /// <returns>支持组奖励提交完成的任务。</returns>
    private Task HandleMainSupportRewardAsync(ClientSession session, byte[] body) =>
        ClaimMainChapterAsync(session, body, true);

    /// <summary>校验章节编号并提交对应奖励，不根据消息号判断章节类型。</summary>
    /// <param name="session">已持账号门的当前连接。</param><param name="body">四字节章或支持组编号。</param>
    /// <param name="support">支持组为真，小章为假；由各独立协议入口明确传入。</param>
    /// <returns>奖励与指定类型领取事实提交完成的任务。</returns>
    private async Task ClaimMainChapterAsync(ClientSession session, byte[] body, bool support)
    {
        if (body.Length != 4)
            throw new InvalidDataException("主线领取参数长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        await CommitGameplayAsync(session, role => TaskHelper.ClaimChapter(role, config, id, support),
            TaskHelper.ChapterClaimKey(id, support));
    }

    /// <summary>处理9/3旧成就领奖，保留成就分组校验和原任务领取键。</summary>
    /// <param name="session">已持账号门的当前连接。</param>
    /// <param name="body">依次包含achievementId、taskId的八字节正文。</param>
    /// <returns>成就奖励和领取事实提交完成的任务。</returns>
    private async Task HandleAchievementRewardAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("成就领取参数长度无效。");
        int group = BinaryPrimitives.ReadInt32LittleEndian(body);
        int id = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        TaskDefinition? task = TaskConfigCache.For(config).Achievements.GetValueOrDefault(id);
        if (task is null)
            throw new GameplayException("成就任务不存在。");
        await CommitGameplayAsync(session, role => TaskHelper.Claim(role, config, "achievement", id, group),
            TaskHelper.ClaimKey(task));
    }

    /// <summary>处理9/74材料跳过请求：按 GodsTransformTaskConfig.cost 真实扣材料并完成任务。</summary>
    /// <param name="session">已持账号门的当前连接。</param><param name="body">四字节目标任务编号。</param>
    /// <returns>材料扣除与任务完成已提交的任务。</returns>
    private async Task HandleTaskSkipAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("任务跳过参数长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        await CommitGameplayAsync(session, role => TaskHelper.FinishByCost(role, config, id));
        await SendTasksAsync(session, roles.Get(session));
    }

    /// <summary>首次发送完整列表，后续以真实单项更新同步；章节领取变化重新发送完整数组。</summary>
    /// <param name="session">目标连接。</param><param name="role">已提交的角色快照。</param>
    /// <returns>任务同步完成的任务。</returns>
    private async Task SendTasksAsync(ClientSession session, RoleInfo role)
    {
        TaskConfigCache catalog = TaskConfigCache.For(config);
        TaskSendState sent = taskSendStates.GetValue(session, _ => new());
        // 面板直读的族与客户端主动请求的族一样，先登记再排发完整列表。
        foreach (int group in AlwaysSystemGroups)
            sent.SystemGroups.Add(group);
        Dictionary<string, (int Progress, int State)> values = new(StringComparer.Ordinal);
        foreach (TaskDefinition definition in catalog.RuntimeTasks)
        {
            TaskInfo? task = role.Game.Tasks.GetValueOrDefault(definition.Key);
            values[definition.Key] = (task?.Progress ?? 0, task?.State ?? 0);
        }
        int[] chapters = catalog.Chapters.EnumerateObject().Select(property => int.Parse(property.Name))
            .Where(id => role.Game.Claims.Contains(TaskHelper.ChapterClaimKey(id, false))).ToArray();
        int[] supports = catalog.Supports.EnumerateObject().Select(property => int.Parse(property.Name))
            .Where(id => role.Game.Claims.Contains(TaskHelper.ChapterClaimKey(id, true))).ToArray();
        string signature = string.Join(",", chapters) + "|" + string.Join(",", supports);
        bool full = !sent.Initialized || sent.ChapterSignature != signature;
        if (full)
        {
            using GameByteWriter writer = new();
            writer.Int(catalog.MainTasks.Count);
            foreach (TaskDefinition definition in catalog.MainTasks.Values)
                WriteMainTask(writer, definition.Id, values[definition.Key]);
            writer.Int(chapters.Length);
            foreach (int id in chapters)
                writer.Int(id);
            writer.Int(supports.Length);
            foreach (int id in supports)
                writer.Int(id);
            await SendAsync(session, 9, 69, writer.ToArray());
        }
        else
        {
            foreach (TaskDefinition definition in catalog.MainTasks.Values)
            {
                if (sent.Values.TryGetValue(definition.Key, out var previous) && previous == values[definition.Key])
                    continue;
                using GameByteWriter writer = new();
                WriteMainTask(writer, definition.Id, values[definition.Key]);
                await SendAsync(session, 9, 70, writer.ToArray());
            }
        }
        TaskDefinition[] achievements = catalog.Achievements.Values.Where(task => task.Executable &&
            (TaskHelper.IsAssigned(role, config, task) || values[task.Key].State >= 2)).ToArray();
        if (!sent.Initialized)
        {
            using GameByteWriter writer = new();
            TaskDefinition[] visible = achievements.Where(task => values[task.Key].State < 2).ToArray();
            writer.Int(visible.Length);
            foreach (TaskDefinition definition in visible)
                WriteAchievement(writer, definition, values[definition.Key]);
            await SendAsync(session, 9, 5, writer.ToArray());
        }
        else
        {
            foreach (TaskDefinition definition in achievements)
            {
                if (sent.Values.TryGetValue(definition.Key, out var previous) && previous == values[definition.Key])
                    continue;
                if (definition.EventKind == "novice-gift" && values[definition.Key].State == 3)
                {
                    // 先删除可领奖条目，再按实录置finish；不能用一个空包代替引导结束。
                    using GameByteWriter received = new();
                    WriteAchievement(received, definition, (values[definition.Key].Progress, 2));
                    await SendAsync(session, 9, 7, received.ToArray());
                }
                using GameByteWriter writer = new();
                WriteAchievement(writer, definition, values[definition.Key]);
                await SendAsync(session, 9, 7, writer.ToArray());
            }
        }
        // 面板直读的族先补一次完整9/31（客户端不会自己请求），之后由下面的增量分支维护。
        foreach (int group in sent.SystemGroups.Where(group => !sent.FullGroups.Contains(group)).ToArray())
        {
            await SendSystemTasksAsync(session, role, group);
            sent.FullGroups.Add(group);
        }
        // 只向请求过该系统族列表的连接发送其增量，不让未知玩法被任务通知隐式分配。
        foreach (TaskDefinition definition in catalog.RuntimeTasks.Where(task =>
            task.Family == "system" && sent.SystemGroups.Contains(task.Group) &&
            (AlwaysSystemGroups.Contains(task.Group) ||
                TaskHelper.IsAssigned(role, config, task) || values[task.Key].State == 2)))
        {
            if (sent.Values.TryGetValue(definition.Key, out var previous) && previous == values[definition.Key])
                continue;
            using GameByteWriter writer = new();
            WriteSystemTask(writer, definition, values[definition.Key], true);
            await SendAsync(session, 9, 33, writer.ToArray());
        }
        // 仅在全部发送成功后推进连接快照，失败重试不会漏掉尚未送出的变化。
        sent.Values = values.Where(pair =>
        {
            TaskDefinition definition = catalog.Find(pair.Key)!;
            return definition.Family == "main" || definition.Family == "achievement" &&
                (TaskHelper.IsAssigned(role, config, definition) || pair.Value.State >= 2) ||
                definition.Family == "system" && sent.SystemGroups.Contains(definition.Group) &&
                (AlwaysSystemGroups.Contains(definition.Group) ||
                    TaskHelper.IsAssigned(role, config, definition) || pair.Value.State == 2);
        }).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        sent.ChapterSignature = signature;
        sent.Initialized = true;
    }

    /// <summary>按显式任务分组发送有完整条件处理的状态，未知任务保留客户端原始未完成默认。</summary>
    /// <param name="session">已认证并持账号门的连接。</param><param name="role">权威角色快照。</param>
    /// <param name="group">请求的 taskType，零组在固定配置中为空。</param>
    /// <returns>该族列表发送完成的任务。</returns>
    private async Task SendSystemTasksAsync(ClientSession session, RoleInfo role, int group)
    {
        // 面板直读的族必须整族下发：客户端从配置生成236档并读取最后一档的 value 作为显示值，
        // 只给已解锁档位会让最后一档保持0，进度条和“累充次数”永远不动。
        bool always = AlwaysSystemGroups.Contains(group);
        TaskDefinition[] definitions = TaskConfigCache.For(config).RuntimeTasks.Where(task =>
            task.Family == "system" && task.Group == group &&
            (always || TaskHelper.IsAssigned(role, config, task) ||
                role.Game.Claims.Contains(TaskHelper.ClaimKey(task)))).ToArray();
        using GameByteWriter writer = new();
        writer.Int(group);
        writer.Int(0);
        writer.Int(definitions.Length);
        foreach (TaskDefinition definition in definitions)
        {
            TaskInfo? task = role.Game.Tasks.GetValueOrDefault(definition.Key);
            WriteSystemTask(writer, definition, (task?.Progress ?? 0, task?.State ?? 0), false);
        }
        await SendAsync(session, 9, 31, writer.ToArray());
        if (group is 121 or 122)
            UIMessage.SendLogger($"9/31 任务族 {group}：下发 {definitions.Length} 条，" +
                string.Join("；", definitions.Take(6).Select(definition =>
                {
                    TaskInfo? sample = role.Game.Tasks.GetValueOrDefault(definition.Key);
                    return $"{definition.Index}/{definition.Id}={sample?.Progress.ToString() ?? "-"}/{definition.Target}";
                })));
        TaskSendState sent = taskSendStates.GetValue(session, _ => new());
        foreach (TaskDefinition definition in definitions)
        {
            TaskInfo? task = role.Game.Tasks.GetValueOrDefault(definition.Key);
            sent.Values[definition.Key] = (task?.Progress ?? 0, task?.State ?? 0);
        }
        sent.FullGroups.Add(group);
    }

    /// <summary>编码 TypeTaskData 的复合键和 double 进度；全量列表外层已包含 taskType。</summary>
    /// <param name="writer">消息正文。</param><param name="definition">原始系统任务。</param>
    /// <param name="value">进度与状态。</param><param name="includeGroup">单项消息需带 taskType。</param>
    private static void WriteSystemTask(GameByteWriter writer, TaskDefinition definition,
        (int Progress, int State) value, bool includeGroup)
    {
        if (includeGroup)
            writer.Int(definition.Group);
        writer.Int(definition.Index);
        writer.Int(definition.Id);
        writer.Double(value.Progress);
        writer.Int(value.State);
    }

    /// <summary>编码 GodTaskNewData.parse 的三个 int32 字段。</summary>
    /// <param name="writer">消息正文。</param><param name="id">实际任务 ID。</param>
    /// <param name="value">进度及该任务族状态。</param>
    private static void WriteMainTask(GameByteWriter writer, int id, (int Progress, int State) value)
    {
        writer.Int(id);
        writer.Int(value.Progress);
        writer.Int(value.State);
    }

    /// <summary>编码旧成就的实际 achievementId、taskId、状态和进度。</summary>
    /// <param name="writer">消息正文。</param><param name="definition">原始成就配置。</param>
    /// <param name="value">已提交的进度及状态。</param>
    private static void WriteAchievement(GameByteWriter writer, TaskDefinition definition,
        (int Progress, int State) value)
    {
        writer.Int(TaskConfigCache.Int(definition.Raw, "achievementId"));
        writer.Int(definition.Id);
        writer.Int(value.State);
        writer.Int(value.Progress);
    }
}
