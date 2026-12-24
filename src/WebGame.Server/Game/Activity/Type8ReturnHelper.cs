using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 开服第3天起开放的单档多日付费投资活动（超倍返利32/1321/1602与福星高照1604）。
/// 客户端 ActivityType8Data / ActivityType8SingleData 与 OSATarget8Panel 消费：
/// S25/7 payload = int 档位数 + 每档 (int index, int isBuy, int nowDay, int isGet位图)；
/// C25/39 sendBuyAct8Award(id,index) 走统一充值检查与本地内购确认；
/// C25/2 领奖正文 = int活动号 + short档位 + short天档（Activity.handleAwardLogic t8分支）。
/// 购买事实沿用 Activities.Progress[id:buy:index]=1，领取事实沿用 Activities.Claimed id:index:day。
/// </summary>
internal static class Type8ReturnHelper
{
    /// <summary>ActivityType8Config 中与开服第3天配置同构的单档四天投资活动。</summary>
    public static readonly int[] Ids = [32, 1321, 1602, 1604];

    /// <summary>是否为本轮接入的付费多日投资活动（578 飞剑投资另有专用双表与免费合集逻辑）。</summary>
    public static bool IsSupported(int id) => id is 32 or 1321 or 1602 or 1604;

    /// <summary>读取活动在 ActivityType8Config 中按档位分组的全部天数配置。</summary>
    private static bool TryRows(GameConfig config, int id, out JsonElement rows)
    {
        rows = default;
        if (!IsSupported(id))
            return false;
        JsonElement table = config.Table("ActivityType8Config");
        return table.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out rows) &&
            rows.ValueKind == JsonValueKind.Object;
    }

    /// <summary>读取指定档位的 1..N 天配置对象（键为 day 的行）。</summary>
    private static bool TryTab(GameConfig config, int id, int index, out JsonElement tab)
    {
        tab = default;
        if (!TryRows(config, id, out JsonElement rows))
            return false;
        return rows.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out tab) &&
            tab.ValueKind == JsonValueKind.Object;
    }

    /// <summary>统计单档有效天数（配置含 day 字段的对象行）。</summary>
    private static int DayCount(JsonElement tab) => tab.EnumerateObject()
        .Count(pair => pair.Value.ValueKind == JsonValueKind.Object && pair.Value.TryGetProperty("day", out _));

    /// <summary>角色已进入该活动第几日（个人第3天为第1日），与客户端 nowDay 同源。</summary>
    public static int NowDay(RoleInfo role, GameConfig config, int id, int index) =>
        TryTab(config, id, index, out JsonElement tab) ? Math.Clamp(role.PersonalOpenDay - 2, 0, DayCount(tab)) : 0;

    /// <summary>读取该活动各档位的准确 payId（来自配置而非客户端请求）。</summary>
    public static bool TryPayId(RoleInfo role, GameConfig config, int id, int index, out int payId)
    {
        payId = 0;
        if (!TryTab(config, id, index, out JsonElement tab) ||
            !tab.TryGetProperty("1", out JsonElement first) ||
            first.ValueKind != JsonValueKind.Object ||
            !first.TryGetProperty("day", out JsonElement day) || day.ValueKind != JsonValueKind.Number ||
            day.GetInt32() != 1 ||
            !first.TryGetProperty("payId", out JsonElement pay) || pay.ValueKind != JsonValueKind.Number)
            return false;
        payId = pay.GetInt32();
        return payId > 0;
    }

    /// <summary>取得档位 payId，配置不存在时给出可读拒绝。</summary>
    public static int PayId(RoleInfo role, GameConfig config, int id, int index) =>
        TryPayId(role, config, id, index, out int payId) ? payId : throw new GameplayException("投资活动档位无效。");

    /// <summary>读取档位真实购买事实。</summary>
    public static bool Bought(RoleInfo role, int id, int index) =>
        role.Game.Activities.Progress.GetValueOrDefault($"{id}:buy:{index}") == 1;

    /// <summary>校验活动开放、档位配置与未重复购买（购买检查与最终确认共用）。</summary>
    public static void ValidatePurchase(RoleInfo role, GameConfig config, int id, int index)
    {
        if (!IsSupported(id) || !TryTab(config, id, index, out JsonElement tab) || DayCount(tab) < 1)
            throw new GameplayException("投资活动档位无效。");
        if (!ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("该投资活动尚未开放或已经结束。");
        if (Bought(role, id, index))
            throw new GameplayException("该投资档位已经购买。");
    }

    /// <summary>本地内购确认成交后登记该档位已购（奖励仍按面板逐天领取）。</summary>
    public static void Buy(RoleInfo role, GameConfig config, int id, int index)
    {
        ValidatePurchase(role, config, id, index);
        role.Game.Activities.Progress[$"{id}:buy:{index}"] = 1;
    }

    /// <summary>领取已购档位已开放天档的奖励，按客户端 getCanGet 规则校验并写领取事实。</summary>
    public static void Claim(RoleInfo role, GameConfig config, int id, int index, int day)
    {
        if (!IsSupported(id) || !TryTab(config, id, index, out JsonElement tab))
            throw new GameplayException("投资活动档位无效。");
        if (!ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("该投资活动尚未开放或已经结束。");
        if (!Bought(role, id, index))
            throw new GameplayException("请先购买该投资档位。");
        if (day < 1 || !tab.TryGetProperty(day.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object ||
            !row.TryGetProperty("day", out JsonElement dayValue) || !dayValue.TryGetInt32(out int configuredDay) ||
            configuredDay != day || !row.TryGetProperty("rewards", out _))
            throw new GameplayException("投资活动奖励天档无效。");
        if (day > NowDay(role, config, id, index))
            throw new GameplayException("该投资奖励尚未开放。");
        string key = $"{id}:{index}:{day}";
        if (role.Game.Activities.Claimed.Contains(key))
            throw new GameplayException("该投资奖励已经领取。");
        RewardHelper.Apply(role, config, RechargePurchaseHelper.ReadRewards(role, row.GetProperty("rewards")));
        role.Game.Activities.Claimed.Add(key);
    }

    /// <summary>编码 S25/7 type8 正文：档数 + 每档 (index, isBuy, nowDay, isGet位图)。</summary>
    public static void WriteState(RoleInfo role, GameConfig config, int id, GameByteWriter writer)
    {
        if (!TryRows(config, id, out JsonElement rows))
            throw new InvalidDataException("投资活动配置不存在。");
        var tabs = rows.EnumerateObject()
            .Where(pair => pair.Value.ValueKind == JsonValueKind.Object)
            .Select(pair => (Index: int.Parse(pair.Name, CultureInfo.InvariantCulture), Value: pair.Value))
            .OrderBy(item => item.Index).ToArray();
        writer.Int(tabs.Length);
        foreach (var (index, tab) in tabs)
        {
            int days = DayCount(tab);
            int mask = 0;
            for (int day = 1; day <= days; day++)
                if (role.Game.Activities.Claimed.Contains($"{id}:{index}:{day}"))
                    mask |= 1 << (day - 1);
            writer.Int(index);
            writer.Int(Bought(role, id, index) ? 1 : 0);
            writer.Int(Math.Clamp(role.PersonalOpenDay - 2, 0, days));
            writer.Int(mask);
        }
    }
}
