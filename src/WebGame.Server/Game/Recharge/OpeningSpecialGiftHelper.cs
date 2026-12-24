using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 开服特惠/直购礼包：ActivityType65Config 活动 1（开服特惠）与 7（直购礼包）。
/// 客户端按 RechargeType.activity(1) + param=1000*activityId+index 发起检查，
/// 索引 1 直购礼包1、2 直购礼包2、6 刀刀大攻；服务端此前 type1 只认
/// param/1000=18（材料礼包）与已登记的每日必买活动，活动 1/7 恒被
/// “该直购业务尚未开放”拒绝，表现为礼包无法购买。
/// </summary>
internal static class OpeningSpecialGiftHelper
{
    /// <summary>支持的活动编号：1 开服特惠、7 直购礼包。</summary>
    public static readonly int[] Activities = [1, 7];

    /// <summary>每个活动支持的礼包索引，超出配置范围的档位不降级为默认。</summary>
    public const int MinimumIndex = 1;
    public const int MaximumIndex = 14;

    private const string KeyPrefix = "opening-special:65:";

    /// <summary>识别 activity 类型下的开服特惠商品。</summary>
    /// <param name="type">客户端充值类型。</param><param name="param">1000*活动+档位。</param>
    /// <returns>属于本礼包时为true。</returns>
    public static bool IsProduct(int type, int param) =>
        type == 1 && Activities.Contains(param / 1000) &&
        param % 1000 is >= MinimumIndex and <= MaximumIndex;

    /// <summary>活动编号与档位。</summary>
    public static int Activity(int param) => param / 1000;
    public static int Index(int param) => param % 1000;

    private static string Key(int activity, int index) =>
        $"{KeyPrefix}{activity}:{index.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>读取精确的活动礼包行，缺失或支付类型不匹配时拒绝。</summary>
    /// <param name="config">固定配置。</param><param name="activity">活动编号。</param>
    /// <param name="index">档位。</param><returns>ActivityType65Config单档节点。</returns>
    private static JsonElement Row(GameConfig config, int activity, int index)
    {
        JsonElement table = config.Table("ActivityType65Config");
        if (!table.TryGetProperty(activity.ToString(CultureInfo.InvariantCulture), out JsonElement gifts) ||
            !gifts.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object)
            throw new GameplayException("开服特惠礼包档位不存在。");
        return row;
    }

    /// <summary>从 payId 字典读取 activity 实际支付编号。</summary>
    /// <param name="row">礼包配置。</param><returns>支付编号，零表示无需支付。</returns>
    private static int PayId(JsonElement row) =>
        row.TryGetProperty("payId", out JsonElement prices) && prices.TryGetProperty("1", out JsonElement pay)
            ? pay.GetInt32() : 0;

    /// <summary>支付编号校验，供Resolve核对客户端商品真伪。</summary>
    /// <param name="config">固定配置。</param><param name="activity">活动编号。</param>
    /// <param name="index">档位。</param><param name="payId">客户端支付编号。</param>
    public static void ValidatePayId(GameConfig config, int activity, int index, int payId)
    {
        int actual = PayId(Row(config, activity, index));
        if (actual <= 0 || actual != payId)
            throw new GameplayException("开服特惠礼包与支付编号不匹配。");
    }

    /// <summary>该活动是否由本类负责（配置里存在 ActivityType65Config 行）。</summary>
    /// <param name="config">固定配置。</param><param name="id">活动编号。</param>
    /// <returns>属于开服特惠/直购礼包时为真。</returns>
    public static bool IsActivity(GameConfig config, int id) =>
        Activities.Contains(id) &&
        config.TryEntry("ActivityType65Config", id, out JsonElement rows) &&
        rows.ValueKind == JsonValueKind.Object;

    /// <summary>
    /// 按客户端 ActivityType65Data 编码本活动全部档位的今日/终身购买数。
    /// 面板「每日限购 x/y」「终身限购 x/y」直接读这两个数，不重推就永远停在满次数。
    /// </summary>
    /// <param name="role">权威角色。</param><param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param><param name="writer">S25/7 正文。</param>
    public static void WriteState(RoleInfo role, GameConfig config, int id, GameByteWriter writer)
    {
        // 早前版本把次数写在 Counters 的 opening-special 键上，先并回活动进度再下发，
        // 否则老存档买过的次数在新面板里仍然显示为未购买。
        foreach (JsonProperty property in config.Entry("ActivityType65Config", id).EnumerateObject())
        {
            int index = RechargePurchaseHelper.Int(property.Value, "index");
            if (index > 0)
                MigrateLegacy(role, id, index);
        }
        ActivityType65Helper.WriteState(role, config, id, writer);
    }

    /// <summary>把旧 Counters 计数一次性并入活动进度，保持已有购买记录可见。</summary>
    /// <param name="role">角色。</param><param name="id">活动编号。</param><param name="index">档位。</param>
    private static void MigrateLegacy(RoleInfo role, int id, int index)
    {
        string prefix = $"{KeyPrefix}{id}:{index}";
        int oldTotal = role.Game.Counters.GetValueOrDefault(prefix + ":total");
        int oldDaily = role.Game.Counters.GetValueOrDefault(prefix + ":day:" + DayStamp());
        if (oldTotal <= 0 && oldDaily <= 0)
            return;
        if (role.Game.Activities.Progress.GetValueOrDefault(ActivityType65Helper.TotalKey(id, index)) < oldTotal)
            role.Game.Activities.Progress[ActivityType65Helper.TotalKey(id, index)] = oldTotal;
        if (role.Game.Activities.Progress.GetValueOrDefault(ActivityType65Helper.DailyKey(id, index)) < oldDaily)
            role.Game.Activities.Progress[ActivityType65Helper.DailyKey(id, index)] = oldDaily;
        role.Game.Activities.Progress[$"{id}:day"] = ActivityType65Helper.Day();
    }

    /// <summary>按开服日、终身/每日限购核对当前是否还能购买。</summary>
    /// <param name="role">权威角色或候选。</param><param name="config">固定配置。</param>
    /// <param name="activity">活动编号。</param><param name="index">档位。</param>
    public static void Validate(RoleInfo role, GameConfig config, int activity, int index)
    {
        JsonElement row = Row(config, activity, index);
        MigrateLegacy(role, activity, index);
        if (row.TryGetProperty("totalCnt", out JsonElement total) && total.GetInt32() > 0 &&
            ActivityType65Helper.PurchasedTotal(role, activity, index) >= total.GetInt32())
            throw new GameplayException("该开服特惠礼包已达终身限购。");
        if (row.TryGetProperty("dailyCnt", out JsonElement daily) && daily.GetInt32() > 0 &&
            ActivityType65Helper.PurchasedDaily(role, activity, index) >= daily.GetInt32())
            throw new GameplayException("该开服特惠礼包今日已达限购。");
        if (row.TryGetProperty("openDay", out JsonElement window) && window.ValueKind == JsonValueKind.Array &&
            window.GetArrayLength() == 2)
        {
            int day = Math.Max(1, role.PersonalOpenDay);
            if (day < window[0].GetInt32() || day > window[1].GetInt32())
                throw new GameplayException("该开服特惠礼包尚未开放或已结束。");
        }
    }

    /// <summary>发奖并记录限购事实，所有变更只作用于同一候选。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="activity">活动编号。</param><param name="index">档位。</param>
    public static void Buy(RoleInfo role, GameConfig config, int activity, int index)
    {
        Validate(role, config, activity, index);
        JsonElement row = Row(config, activity, index);
        if (!row.TryGetProperty("rewards", out JsonElement rewards) ||
            !rewards.TryGetProperty("1", out JsonElement selected) || selected.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("开服特惠礼包缺少奖励配置。");
        List<RewardInfo> granted = RechargePurchaseHelper.ReadRewards(role, selected).ToList();
        if (granted.Count == 0)
            throw new InvalidDataException("开服特惠礼包奖励为空。");
        RewardHelper.Apply(role, config, granted);
        // 次数写进活动进度（{id}:{index}:daily/total），与 S25/7 的 ActivityType65Data 同源。
        ActivityType65Helper.Record(role, config, activity, index);
        UIMessage.SendLogger($"开服特惠购买 活动{activity} 档{index} 今日{ActivityType65Helper.PurchasedDaily(role, activity, index)}" +
            $" 终身{ActivityType65Helper.PurchasedTotal(role, activity, index)}");
    }

    /// <summary>与服务端其他日账一致的UTC+8日戳。</summary>
    /// <returns>yyyyMMdd整数。</returns>
    private static int DayStamp()
    {
        DateTime date = DateTime.UtcNow.AddHours(8);
        return date.Year * 10000 + date.Month * 100 + date.Day;
    }
}
