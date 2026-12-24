using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 每日充值面板（DayRechargeCC）下方的累计充值次数任务：
/// MiscConfig.dayRecharge=[91,1]；客户端 DayRechargeCC.getPerTaskIds(91,1)/getTaskIds(91,1)
/// 读取 SystemTypeTaskConfig[91][1]（type=341、index=1，id 1..236，desc“累计N次”=target），
/// 经 UserTask 的 S9/31/S9/33 与 C9/32 使用标准系统任务协议展示进度与领奖。
/// 进度唯一权威来源为角色累计成功充值次数 Recharge.PurchaseSequence（每次成功真充/黄金抵扣购买提交+1）。
/// id≥33 的 preCond 指向 id-32，客户端只在期限任务领取（state=2）后显示，因此同样要求前置已领取。
/// </summary>
internal static class DailyRechargeTaskHelper
{
    /// <summary>MiscConfig.dayRecharge=[91,1] 的任务组 taskType。</summary>
    public const int TaskGroup = 91;

    /// <summary>MiscConfig.dayRecharge=[91,1] 的 index。</summary>
    public const int TaskIndex = 1;

    /// <summary>该任务族所有条目的任务类型 type（客户端 TypeTaskData 进度 double）。</summary>
    public const int TaskType = 341;

    /// <summary>绝对进度型事件种类：TaskHelper.Refresh 按 Recharge.PurchaseSequence 直接重算。</summary>
    public const string RechargeCountEventKind = "recharge-count-total";

    /// <summary>客户端读取 MiscConfig.dayRecharge 指定的任务组前缀。</summary>
    public const string Protocol =
        "796874/935325：S9/31、33；C9/31、32；客户端 DayRechargeCC.getPerTaskIds(91,1) / DayRechargeView";

    private static readonly HashSet<string> AllowedFields = new(StringComparer.Ordinal)
    {
        "type", "index", "taskType", "id", "desc", "target", "awardList", "isBigTip", "preCond"
    };

    /// <summary>客户端 DayRechargeCC.processTaskItem 仅在前置任务 state&gt;=yetGet(2) 后显示后续任务，服务端分配保持一致。</summary>
    /// <param name="group">任务族 taskType。</param><returns>该任务族的前置必须已领取时为true。</returns>
    public static bool RequiresClaimedPrerequisite(int group) => group == TaskGroup;

    /// <summary>当前角色累计成功充值次数（Recharge.PurchaseSequence，持久化单调递增，不随跨日清零）。</summary>
    /// <param name="role">角色或候选。</param><returns>非负累计次数。</returns>
    public static long RechargeCount(RoleInfo role) => Math.Max(0L, role.Game.Recharge.PurchaseSequence);

    /// <summary>按目标封顶后的任务进度，供 S9/31/S9/33 的 double 字段下发。</summary>
    /// <param name="role">角色或候选。</param><param name="target">任务配置目标次数。</param><returns>0..target 的累计次数。</returns>
    public static int Progress(RoleInfo role, int target) =>
        (int)Math.Min(Math.Max(0, target), RechargeCount(role));

    /// <summary>
    /// 将 SystemTypeTaskConfig[91][1] 接入任务生命周期：逐项校验任务类型、目标/描述一致性、奖励、
    /// 显式前置与未识别字段；全部通过才标记为绝对进度事件，否则保留明确阻塞。
    /// </summary>
    /// <param name="task">91 族任务定义。</param>
    /// <param name="config">固定客户端配置。</param>
    public static void Classify(TaskDefinition task, GameConfig config)
    {
        task.Protocol = Protocol;
        if (task.Group != TaskGroup || task.Index != TaskIndex || task.Id <= 0)
            task.Blockers.Add("无效：91 每日充值任务缺少 taskType=91/index=1/id>0 复合键。");
        if (TaskConfigCache.Int(task.Raw, "type") != TaskType)
            task.Blockers.Add($"无效：91 每日充值任务 type 必须为 {TaskType}（累计充值次数）。");
        if (!MiscDayRecharge(config, out int miscGroup, out int miscIndex) ||
            miscGroup != TaskGroup || miscIndex != TaskIndex)
            task.Blockers.Add("无效：MiscConfig.dayRecharge 未指向 [91,1] 每日充值任务组。");
        if (task.Target <= 0)
            task.Blockers.Add("无效：91 每日充值任务缺少正数 target。");
        else if (!task.Raw.TryGetProperty("desc", out JsonElement desc) ||
            desc.ValueKind != JsonValueKind.String ||
            desc.GetString() != string.Create(CultureInfo.InvariantCulture, $"累计{task.Target}次"))
            task.Blockers.Add("无效：91 每日充值任务 desc 与 target 累计次数不一致。");
        if (!ValidAwardList(task.Raw))
            task.Blockers.Add("缺条件语义：91 每日充值任务缺少可确认的非空 awardList（type=0/1、id/count 正数、无职业性别过滤）。");
        if (!ValidPreCond(task, config))
            task.Blockers.Add("无效：91 每日充值任务 preCond 必须为单条 SystemTypeTaskConfig/91/1/{已存在id} 显式前置。");
        string[] unknown = task.Raw.ValueKind == JsonValueKind.Object
            ? task.Raw.EnumerateObject().Select(field => field.Name)
                .Where(name => !AllowedFields.Contains(name)).Distinct().ToArray()
            : [];
        if (unknown.Length > 0)
            task.Blockers.Add($"缺条件语义：91 每日充值任务包含尚未核对的配置字段 {string.Join(",", unknown)}。");
        // 前置、奖励与全部字段核对通过才允许运行；任何阻塞保留为空事件。
        if (task.Blockers.Count == 0)
            task.EventKind = RechargeCountEventKind;
    }

    /// <summary>读取 MiscConfig.dayRecharge 的 [taskType,index] 两元素整数数组。</summary>
    /// <param name="config">固定配置。</param>
    /// <param name="group">任务组 taskType。</param>
    /// <param name="index">任务 index。</param>
    /// <returns>配置为合法两元素数组时为 true。</returns>
    public static bool MiscDayRecharge(GameConfig config, out int group, out int index)
    {
        group = 0;
        index = 0;
        JsonElement timestamp = config.Table("MiscConfig");
        if (!timestamp.TryGetProperty("dayRecharge", out JsonElement value) ||
            value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != 2 ||
            value[0].ValueKind != JsonValueKind.Number || !value[0].TryGetInt32(out group) ||
            value[1].ValueKind != JsonValueKind.Number || !value[1].TryGetInt32(out index))
            return false;
        return group > 0 && index > 0;
    }

    /// <summary>奖励必须是非空数组，条目仅含 type(0/1)、正整数 id 与 count，且无 job/sex 过滤。</summary>
    /// <param name="raw">任务原始配置。</param>
    /// <returns>完整合法时为 true。</returns>
    private static bool ValidAwardList(JsonElement raw)
    {
        if (raw.ValueKind != JsonValueKind.Object ||
            !raw.TryGetProperty("awardList", out JsonElement awards) ||
            awards.ValueKind != JsonValueKind.Array || awards.GetArrayLength() == 0)
            return false;
        foreach (JsonElement award in awards.EnumerateArray())
        {
            if (award.ValueKind != JsonValueKind.Object ||
                award.EnumerateObject().Any(field => field.Name is not ("type" or "id" or "count")) ||
                TaskConfigCache.Int(award, "type") is not (0 or 1) ||
                TaskConfigCache.Int(award, "id") <= 0 || TaskConfigCache.Int(award, "count") <= 0)
                return false;
        }
        return true;
    }

    /// <summary>preCond 可缺席；存在时必须为单条 91/1/{id} 且该前置任务在固定配置中存在。</summary>
    /// <param name="task">当前任务。</param><param name="config">固定配置。</param>
    /// <returns>合法时为 true。</returns>
    private static bool ValidPreCond(TaskDefinition task, GameConfig config)
    {
        if (task.Raw.ValueKind != JsonValueKind.Object ||
            !task.Raw.TryGetProperty("preCond", out JsonElement requirements))
            return true;
        if (requirements.ValueKind != JsonValueKind.Array || requirements.GetArrayLength() != 1 ||
            requirements[0].ValueKind != JsonValueKind.Object)
            return false;
        JsonElement prerequisite = requirements[0];
        int group = TaskConfigCache.Int(prerequisite, "taskType");
        int index = TaskConfigCache.Int(prerequisite, "index");
        int id = TaskConfigCache.Int(prerequisite, "id");
        if (group != TaskGroup || index != TaskIndex || id <= 0 || id == task.Id)
            return false;
        JsonElement table = config.Table("SystemTypeTaskConfig");
        return table.ValueKind == JsonValueKind.Object &&
            table.TryGetProperty(TaskGroup.ToString(CultureInfo.InvariantCulture), out JsonElement groups) &&
            groups.ValueKind == JsonValueKind.Object &&
            groups.TryGetProperty(TaskIndex.ToString(CultureInfo.InvariantCulture), out JsonElement rows) &&
            rows.ValueKind == JsonValueKind.Object &&
            rows.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out _);
    }

    /// <summary>只读诊断 91 每日充值累计次数任务族的配置分类与协议，不写角色数据。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>可序列化为 /api/daily-recharge-task/status 的对象。</returns>
    public static object Status(GameConfig config)
    {
        TaskDefinition[] tasks = TaskConfigCache.For(config).Records
            .Where(task => task.Family == "system" && task.Group == TaskGroup)
            .OrderBy(task => task.Index).ThenBy(task => task.Id).ToArray();
        TaskDefinition[] h5 = tasks.Where(task => task.Variant == "h5").ToArray();
        TaskDefinition[] direct = h5.Where(task => !task.Raw.TryGetProperty("preCond", out _)).ToArray();
        TaskDefinition[] chained = h5.Where(task => task.Raw.TryGetProperty("preCond", out _)).ToArray();
        int[] targets = h5.Select(task => task.Target).Where(target => target > 0).Distinct().Order().ToArray();
        bool misc = MiscDayRecharge(config, out int miscGroup, out int miscIndex);
        return new
        {
            implemented = true,
            taskGroup = TaskGroup,
            taskIndex = TaskIndex,
            taskType = TaskType,
            eventKind = RechargeCountEventKind,
            miscConfig = new { dayRecharge = new[] { miscGroup, miscIndex }, valid = misc },
            config = new
            {
                total = h5.Length,
                executable = h5.Count(task => task.Executable),
                blocked = h5.Count(task => !task.Executable),
                directCount = direct.Length,
                chainedCount = chained.Length,
                minTarget = targets.Length > 0 ? targets[0] : 0,
                maxTarget = targets.Length > 0 ? targets[^1] : 0,
                firstBlockers = h5.Where(task => !task.Executable)
                    .GroupBy(task => task.Blockers.FirstOrDefault() ?? "").OrderByDescending(group => group.Count())
                    .Select(group => new { message = group.Key, count = group.Count() }).ToArray()
            },
            protocol = Protocol,
            prerequisiteRule = "preCond 必须已领取（TaskState.yetGet=2）后才分配与显示，与客户端 DayRechargeCC.processTaskItem 一致。",
            progressSource = "role.Game.Recharge.PurchaseSequence：每次真实充值/黄金抵扣购买成功提交后+1并随角色存档持久化；跨日不清零。",
            rewardSource = "awardList 由 TaskHelper.ClaimSystem（C9/32）真实发奖，领取事实键 task:SystemTypeTaskConfig/91/1/{id}。",
            note = "本轮已接入 91/1 累计充值次数任务族；只读诊断，不修改角色或配置。"
        };
    }
}
