using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 火龙任务礼包(82)：ActivityType2Config 四档，第1档为充值档(payId 313)，
/// 第2~4档用金币直接购买，每档终身限购 1 次。也是火龙任务(81)第16档
/// 「购买任意3档火龙任务礼包」的数据来源，产出剑神密钥10572。
/// </summary>
/// <remarks>
/// 第1档(payId)走充值直购：RechargePullGiftHelper.Grant 已按 param=82001 回查
/// ActivityType2Config[82][1].rewards 发货，这里只补记购买事实，面板才会显示已购买。
/// 第2~4档走 25/2 购买分支，按 cost(金币33) 扣费发奖。
/// 开放窗口沿用 FireDragonChainHelper 的本地口径(角色个人开服第1~6天)。
/// </remarks>
internal static class FireDragonPackHelper
{
    /// <summary>活动编号，也是25/2正文里的活动号。</summary>
    internal const int Id = FireDragonChainHelper.PackId;

    /// <summary>与其它活动隔离的计数键前缀。</summary>
    private const string Prefix = "fire-dragon-pack";

    internal static bool IsSupported(int id) => id == Id;

    /// <summary>读取82的四档配置对象；缺失时返回未定义值。</summary>
    internal static JsonElement Rows(GameConfig config) =>
        config.TryEntry("ActivityType2Config", Id,
            out JsonElement rows) && rows.ValueKind == JsonValueKind.Object ? rows : default;

    /// <summary>档位数量，客户端type2正文的档数short必须与之一致。</summary>
    internal static int TierCount(GameConfig config)
    {
        JsonElement rows = Rows(config);
        return rows.ValueKind == JsonValueKind.Object ? rows.EnumerateObject().Count() : 0;
    }

    /// <summary>局部开放判定，窗口与系统602统一由火龙一条链口径给出。</summary>
    internal static bool IsOpen(RoleInfo role, GameConfig config) =>
        FireDragonChainHelper.Open(role, config, Id) && TierCount(config) > 0;

    /// <summary>按档位购买金币档；充值档拒绝在此结算。</summary>
    internal static void Buy(RoleInfo role, GameConfig config, int index)
    {
        if (!IsOpen(role, config))
            throw new GameplayException("火龙任务礼包尚未开放。");
        JsonElement row = Row(config, index);
        int limit = CombatEffectHelper.Number(row, "count", 0);
        if (Purchased(role, index) >= Math.Max(1, limit))
            throw new GameplayException("该档位已达购买上限。");
        if (!row.TryGetProperty("cost", out JsonElement cost) || cost.ValueKind != JsonValueKind.Object)
        {
            if (CombatEffectHelper.Number(row, "payId", 0) > 0)
                throw new GameplayException("该档位为充值礼包，请通过充值入口购买。");
            throw new InvalidDataException("火龙任务礼包档位缺少可结算的货币消耗。");
        }
        int currency = CombatEffectHelper.Number(cost, "id", 0);
        int amount = CombatEffectHelper.Number(cost, "count", 0);
        if (currency <= 0 || amount <= 0)
            throw new InvalidDataException("火龙任务礼包档位缺少可结算的货币消耗。");
        if (!row.TryGetProperty("rewards", out JsonElement rewards) || rewards.ValueKind != JsonValueKind.Array ||
            rewards.GetArrayLength() == 0)
            throw new InvalidDataException("火龙任务礼包档位缺少奖励配置。");
        // 先整批扣费再发奖，同一候选内失败整体回滚。
        RewardHelper.Consume(role, config,
            [new RewardInfo(CombatEffectHelper.Number(cost, "type", 0), currency, amount)]);
        RewardHelper.Apply(role, config, RewardHelper.Read(rewards));
        role.Game.Activities.Progress[Key(index)] = Purchased(role, index) + 1;
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("activity-purchase", Id));
    }

    /// <summary>充值档重复购买校验：已买满即拒绝，避免重复扣款。</summary>
    internal static void ValidateRechargePurchase(RoleInfo role, GameConfig config, int param, int payId)
    {
        int index = param % 1000;
        if (param / 1000 != Id || index <= 0)
            return;
        if (!config.TryEntry("ActivityType2Config", Id,
                out JsonElement rows) || rows.ValueKind != JsonValueKind.Object ||
            !rows.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object)
            return;
        if (CombatEffectHelper.Number(row, "payId", 0) != payId)
            return;
        if (Purchased(role, index) >= Math.Max(1, CombatEffectHelper.Number(row, "count", 0)))
            throw new GameplayException("该档位已达购买上限。");
    }

    /// <summary>充值档发货后补记购买事实，供面板与81第16档读取。</summary>
    internal static void MarkRechargePurchase(RoleInfo role, GameConfig config, int param, int payId)
    {
        int index = param % 1000;
        if (param / 1000 != Id || index <= 0)
            return;
        if (!config.TryEntry("ActivityType2Config", Id,
                out JsonElement rows) || rows.ValueKind != JsonValueKind.Object ||
            !rows.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object)
            return;
        if (CombatEffectHelper.Number(row, "payId", 0) != payId)
            return;
        int limit = Math.Max(1, CombatEffectHelper.Number(row, "count", 0));
        if (Purchased(role, index) >= limit)
            return;
        role.Game.Activities.Progress[Key(index)] = Purchased(role, index) + 1;
    }

    /// <summary>编码type2初始正文：档数short + 每档七项 + 末尾两项汇总。</summary>
    internal static void WriteState(RoleInfo role, GameConfig config, GameByteWriter writer)
    {
        int tiers = TierCount(config);
        writer.Short((short)tiers);
        for (int index = 1; index <= tiers; index++)
        {
            writer.Int(Purchased(role, index));
            writer.Int(0);
            writer.Int(0);
            writer.Int(0);
            writer.Int(0);
            writer.Int(0);
            writer.Int(0);
        }
        // ActivityType2Data.init末尾读sumRMB与trueByIndex，四档无需额外汇总。
        writer.Int(0);
        writer.Int(0);
    }

    /// <summary>编码25/2回执：short档位 + 五项购买数。</summary>
    internal static void WriteChange(RoleInfo role, GameConfig config, GameByteWriter writer, int index)
    {
        _ = config;
        writer.Short((short)index);
        writer.Int(Purchased(role, index));
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
    }

    /// <summary>81第16档进度：四档中已购买的档数。</summary>
    internal static int BoughtCount(RoleInfo role, GameConfig config)
    {
        int tiers = TierCount(config);
        int bought = 0;
        for (int index = 1; index <= tiers; index++)
            if (Purchased(role, index) > 0) bought++;
        return bought;
    }

    /// <summary>终身购买数，跨日不清零。</summary>
    private static int Purchased(RoleInfo role, int index) =>
        Math.Max(0, role.Game.Activities.Progress.GetValueOrDefault(Key(index)));

    private static string Key(int index) => $"{Prefix}:{index}:total";

    /// <summary>读取准确档位；配置缺失时拒绝。</summary>
    private static JsonElement Row(GameConfig config, int index)
    {
        JsonElement rows = Rows(config);
        if (index <= 0 || rows.ValueKind != JsonValueKind.Object ||
            !rows.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object)
            throw new GameplayException("火龙任务礼包档位不存在。");
        return row;
    }
}
