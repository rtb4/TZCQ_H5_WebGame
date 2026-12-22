using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 终身无忧卡(cardType=1/payId363)与征服异界卡(cardType=2/payId386)的终身任务状态与领取。
/// 客户端 Recharge CC 的 S27/73(lifeBaseInfo) 与 S27/74(lifeSingleInfo) 读取 RechargeLifeData(taskId/value/state)，
/// 任务进度由 TaskConfigCache 把 LifetimeCardTaskConfig(type119) 接入真实 monster-kill 事件后
/// 累积到 RoleInfo.Game.Tasks；本 Helper 只做购买/每日领奖事实与原生协议编码。
/// </summary>
internal static class LifeCardHelper
{
    // TaskState: ing=0、canGet=1、yetGet=2、finish=3（固定客户端模块174964）。
    private const int TaskIng = 0;
    private const int TaskCanGet = 1;
    private const int TaskFinish = 3;

    /// <summary>终身卡购买事实键，购买直购档(type20/param0)时写入。</summary>
    internal static string BoughtKey(int payId) =>
        $"lifecard:bought:{payId.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>终身卡当日奖励领取事实键；每张卡每天一次。</summary>
    private static string DayKey(int cardType, int day) =>
        $"lifecard:day:{cardType.ToString(CultureInfo.InvariantCulture)}:{day.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>终身任务奖励领取事实键。</summary>
    private static string TaskKey(int taskId) =>
        $"lifecard:task:{taskId.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>由配置 payId 反查 cardType；不是终身卡时返回0。</summary>
    internal static int CardType(GameConfig config, int payId)
    {
        foreach (JsonProperty property in config.Table("LifetimeCardBaseConfig").EnumerateObject())
            if (property.Value.ValueKind == JsonValueKind.Object &&
                RechargePurchaseHelper.Int(property.Value, "payId") == payId)
                return RechargePurchaseHelper.Int(property.Value, "cardType");
        return 0;
    }

    /// <summary>读取配置行。</summary>
    private static JsonElement Row(GameConfig config, int cardType) =>
        config.Entry("LifetimeCardBaseConfig", cardType);

    /// <summary>是否已购买指定终身卡。</summary>
    internal static bool Bought(RoleInfo role, int cardType, GameConfig config) =>
        role.Game.Counters.GetValueOrDefault(BoughtKey(RechargePurchaseHelper.Int(Row(config, cardType), "payId"))) != 0;

    /// <summary>记录终身卡购买事实；在直购发货的同一候选内写入。</summary>
    internal static void MarkBought(RoleInfo role, GameConfig config, int payId)
    {
        int cardType = CardType(config, payId);
        if (cardType is 1 or 2)
            role.Game.Counters[BoughtKey(payId)] = 1;
    }

    /// <summary>领取当日奖励：未购卡、重复领取均拒绝，奖励来自 base.dailyReward。</summary>
    internal static RewardInfo[] ClaimDaily(RoleInfo role, GameConfig config, int cardType)
    {
        if (cardType is not (1 or 2) || !Bought(role, cardType, config))
            throw new GameplayException("尚未购买该终身卡。");
        int day = ItemUseCountHelper.CurrentDay();
        string key = DayKey(cardType, day);
        if (role.Game.Counters.GetValueOrDefault(key) != 0)
            throw new GameplayException("今日奖励已领取。");
        JsonElement row = Row(config, cardType);
        if (!row.TryGetProperty("dailyReward", out JsonElement items) || items.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("终身卡每日奖励配置无效。");
        RewardInfo[] rewards = RewardHelper.Read(items);
        if (rewards.Length == 0)
            throw new InvalidDataException("终身卡每日奖励为空。");
        RewardHelper.Apply(role, config, rewards);
        role.Game.Counters[key] = 1;
        return rewards;
    }

    /// <summary>领取终身任务奖励：需已购对应卡、进度达标且未重复领取。</summary>
    internal static RewardInfo[] ClaimTask(RoleInfo role, GameConfig config, int taskId)
    {
        JsonElement table = config.Table("LifetimeCardTaskConfig");
        if (!table.TryGetProperty(taskId.ToString(CultureInfo.InvariantCulture), out JsonElement row))
            throw new GameplayException("终身任务不存在。");
        int cardType = RechargePurchaseHelper.Int(row, "cardType");
        if (!Bought(role, cardType, config))
            throw new GameplayException("尚未购买该终身卡。");
        string key = TaskKey(taskId);
        if (role.Game.Counters.GetValueOrDefault(key) != 0)
            throw new GameplayException("该终身任务奖励已领取。");
        TaskDefinition definition = TaskConfigCache.For(config).Records.First(task =>
            task.Family == "lifetime-card" && task.Id == taskId);
        TaskInfo? info = role.Game.Tasks.GetValueOrDefault(definition.Key);
        if (info is null || info.Progress < definition.Target)
            throw new GameplayException("终身任务尚未完成。");
        if (!row.TryGetProperty("reward", out JsonElement items) || items.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("终身任务奖励配置无效。");
        RewardInfo[] rewards = RewardHelper.Read(items);
        RewardHelper.Apply(role, config, rewards);
        role.Game.Counters[key] = 1;
        return rewards;
    }

    /// <summary>单条终身任务状态：value 为已达成进度，state 按领取/购买事实推导。</summary>
    internal static (int TaskId, int Value, int State) TaskState(RoleInfo role, GameConfig config, TaskDefinition definition)
    {
        int value = Math.Clamp(role.Game.Tasks.GetValueOrDefault(definition.Key)?.Progress ?? 0, 0, int.MaxValue);
        int state = TaskIng;
        if (value >= definition.Target)
            state = role.Game.Counters.GetValueOrDefault(TaskKey(definition.Id)) != 0 ? TaskFinish : TaskCanGet;
        return (definition.Id, value, state);
    }

    /// <summary>终身卡当日领取标记，供 S27/73 头四个 int 使用。</summary>
    internal static int DayClaimed(RoleInfo role, int cardType) =>
        role.Game.Counters.GetValueOrDefault(DayKey(cardType, ItemUseCountHelper.CurrentDay())) != 0 ? 1 : 0;

    /// <summary>按配置的 cardType 分组列出全部终身任务定义。</summary>
    internal static TaskDefinition[] Tasks(GameConfig config, int cardType) =>
        [.. TaskConfigCache.For(config).Records.Where(task =>
            task.Family == "lifetime-card" && task.Executable &&
            RechargePurchaseHelper.Int(task.Raw, "cardType") == cardType)];
}
